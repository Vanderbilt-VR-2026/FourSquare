using System;
using System.Collections;
using System.Collections.Generic;
using Fusion;
using UnityEngine;

public enum FoursquareGameState
{
    WaitingToStart,
    Playing,
    RoundOver,
    WaitingToServe
}

public enum FoursquareFault
{
    None,
    OutOfBounds,
    DoubleBounce,
    MissedBall,
    EarlyHit,
    OwnSquare
}

[DisallowMultipleComponent]
public sealed class FoursquareGameManager : MonoBehaviour
{
    private const float FaultDisplayDuration = 4f;
    private const float PlayerTeleportTimeout = 5f;
    private const float PlayerTeleportPollInterval = 0.1f;

    public static FoursquareGameManager Instance { get; private set; }

    [Header("Gameplay References")]
    [SerializeField] private GameStateManager gameStateManager;
    [SerializeField] private FoursquareCourt court;
    [SerializeField] private FoursquareBall ball;
    [SerializeField] private NetworkBallController networkBall;
    [SerializeField] private CourtTargetManager courtTargetManager;

    private readonly List<FourSquarePlayer> rankingSnapshot = new List<FourSquarePlayer>();
    private readonly List<PlayerRef> queuedPlayersForNextRound = new List<PlayerRef>();
    private FoursquareGameState currentState = FoursquareGameState.WaitingToStart;
    private SquareRole lastBouncedRole = SquareRole.Spectator;
    private SquareRole lastPlayerRole = SquareRole.King;
    private int bounceCount;
    private int lastTrackedSquareIndex = -1;
    private int lastEliminationFrame = -1;
    private bool isPreparingNextServe;
    private bool isDisplayingFault;

    public event Action<FoursquareGameState> OnStateChanged;
    public event Action<SquareRole> OnPlayerEliminated;

    public FoursquareGameState CurrentState => currentState;
    public bool IsDisplayingFault => isDisplayingFault;
    public IReadOnlyList<FourSquarePlayer> Players =>
        gameStateManager != null ? gameStateManager.Players : Array.Empty<FourSquarePlayer>();
    public IReadOnlyList<FourSquarePlayer> CurrentRanking => rankingSnapshot;
    public SquareRole LastPlayerRole => lastPlayerRole;
    public SquareRole ServingRole => SquareRole.King;

    private bool HasGameplayAuthority =>
        networkBall == null || !networkBall.IsNetworked || networkBall.HasGameplayAuthority;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogError("A second FoursquareGameManager was found; destroying the duplicate.", this);
            Destroy(gameObject);
            return;
        }

        Instance = this;
        ResolveReferences();
    }

    private void OnEnable()
    {
        ResolveReferences();
        if (gameStateManager != null)
            gameStateManager.OnGameStarted += HandleGameStarted;
        if (court != null)
            court.OnBallOutOfBounds += ReportOutOfBounds;
        if (ball != null)
        {
            ball.OnGroundBounce += RegisterBallBounce;
            ball.OnBallEnteredSquare += RegisterBallEnteredSquare;
            ball.OnOutOfBounds += ReportOutOfBounds;
            ball.PlayerHitRequested += RegisterPlayerHit;
        }
    }

    private void Start()
    {
        ResolveReferences();
        if (gameStateManager == null)
        {
            Debug.LogError(
                "FoursquareGameManager has no GameStateManager reference. Configure City with " +
                "FourSquare > Configure Fusion Gameplay.",
                this);
            return;
        }

        if (court == null || ball == null || networkBall == null)
        {
            Debug.LogError(
                $"Foursquare runtime wiring is incomplete (court={court != null}, " +
                $"rule ball={ball != null}, network ball={networkBall != null}). " +
                "Run FourSquare > Configure Fusion Gameplay in the Unity Editor.",
                this);
        }

        if (gameStateManager.HasGameStarted)
        {
            gameStateManager.EnsureSoloPlayerKing();
            CaptureRankingSnapshot();
            ResetRuleState();
            SetState(FoursquareGameState.WaitingToServe);
        }
    }

    private void OnDisable()
    {
        if (gameStateManager != null)
            gameStateManager.OnGameStarted -= HandleGameStarted;
        if (court != null)
            court.OnBallOutOfBounds -= ReportOutOfBounds;
        if (ball != null)
        {
            ball.OnGroundBounce -= RegisterBallBounce;
            ball.OnBallEnteredSquare -= RegisterBallEnteredSquare;
            ball.OnOutOfBounds -= ReportOutOfBounds;
            ball.PlayerHitRequested -= RegisterPlayerHit;
        }

    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    public void StartGame()
    {
        ResolveReferences();
        if (gameStateManager == null)
        {
            Debug.LogError("FoursquareGameManager requires a GameStateManager.", this);
            return;
        }

        gameStateManager.StartGame();
    }

    public bool TryQueuePlayerForNextRound(PlayerRef playerRef)
    {
        if (!HasGameplayAuthority ||
            playerRef == PlayerRef.None ||
            gameStateManager == null ||
            !gameStateManager.HasGameStarted ||
            currentState == FoursquareGameState.WaitingToStart ||
            isPreparingNextServe)
        {
            return false;
        }

        FourSquareFusionPlayer joiningPlayer = FindNetworkPlayer(playerRef);
        if (joiningPlayer == null || joiningPlayer.PlayerRole != SquareRole.Spectator)
            return false;

        if (!queuedPlayersForNextRound.Contains(playerRef))
            queuedPlayersForNextRound.Add(playerRef);

        return true;
    }

    public void RemoveQueuedPlayer(PlayerRef playerRef)
    {
        if (HasGameplayAuthority)
            queuedPlayersForNextRound.Remove(playerRef);
    }

    private static FourSquareFusionPlayer FindNetworkPlayer(PlayerRef playerRef)
    {
        FourSquareFusionPlayer[] players =
            FindObjectsByType<FourSquareFusionPlayer>(FindObjectsSortMode.None);
        foreach (FourSquareFusionPlayer player in players)
        {
            if (player != null && player.PlayerId == playerRef.ToString())
                return player;
        }

        return null;
    }

    public void RegisterBallBounce(SquareRole role)
    {
        if (currentState != FoursquareGameState.Playing || !HasGameplayAuthority)
            return;

        if (role < SquareRole.Peasant || role > SquareRole.King)
        {
            Debug.LogWarning($"Ignoring a bounce in invalid square role {role}.", this);
            return;
        }

        lastTrackedSquareIndex = (int)role - 1;
        if (lastBouncedRole == role)
        {
            bounceCount++;
        }
        else
        {
            lastBouncedRole = role;
            bounceCount = 1;
        }

        if (bounceCount > 1)
        {
            int squareIndex = (int)role - 1;
            string squareName = GetSquareName(squareIndex);
            if (TryGetPlayerInSquare(squareIndex, role, out FourSquarePlayer player, out SquareRole playerRole))
            {
                string playerName = string.IsNullOrWhiteSpace(player.playerName)
                    ? string.IsNullOrWhiteSpace(player.playerId) ? "Unknown Player" : player.playerId
                    : player.playerName;
                Debug.Log(
                    $"[FourSquare] Player {playerName}/{player.playerId} in {squareName} " +
                    "got eliminated due to a double bounce!");
                EliminateForFault(playerRole, FoursquareFault.DoubleBounce, "The ball bounced twice in the same square.");
            }
            else
            {
                HandleEmptySquareDoubleBounce(squareName);
            }
        }
    }

    private void RegisterBallEnteredSquare(int squareIndex)
    {
        if (currentState != FoursquareGameState.Playing || !HasGameplayAuthority)
            return;

        if (squareIndex < 0 || squareIndex >= FoursquareCourt.SquareCount)
        {
            lastTrackedSquareIndex = -1;
            return;
        }

        if (lastTrackedSquareIndex >= 0 && lastTrackedSquareIndex != squareIndex)
        {
            lastBouncedRole = SquareRole.Spectator;
            bounceCount = 0;
        }

        lastTrackedSquareIndex = squareIndex;
    }

    public bool RegisterPlayerHit(SquareRole hitterRole, int targetSquareIndex)
    {
        if (currentState != FoursquareGameState.Playing || !HasGameplayAuthority)
            return false;

        Debug.Log(
            $"[FourSquare] Hit attempt: hitter={hitterRole}, lastBounce={lastBouncedRole}, " +
            $"bounceCount={bounceCount}, targetSquare={targetSquareIndex}.",
            this);

        if (!IsActiveRole(hitterRole))
        {
            Debug.LogWarning($"Ignoring a hit from unoccupied square role {hitterRole}.", this);
            return false;
        }

        if (lastBouncedRole != hitterRole || bounceCount != 1)
        {
            EliminateForFault(hitterRole, FoursquareFault.EarlyHit, "The player hit the ball before it bounced once in their square.");
            return false;
        }

        if (targetSquareIndex < 0 || targetSquareIndex >= FoursquareCourt.SquareCount)
        {
            if (EliminateForFault(hitterRole, FoursquareFault.OutOfBounds, "The player hit the ball out of bounds."))
                networkBall?.NotifyOutOfBoundsHaptic(hitterRole);
            return false;
        }

        SquareRole targetRole = (SquareRole)(targetSquareIndex + 1);
        if (targetRole == hitterRole)
        {
            EliminateForFault(hitterRole, FoursquareFault.OwnSquare, "The player hit the ball into their own square.");
            return false;
        }

        lastPlayerRole = hitterRole;
        lastBouncedRole = SquareRole.Spectator;
        bounceCount = 0;
        lastTrackedSquareIndex = -1;
        return true;
    }

    public bool TryBeginServe(SquareRole serverRole)
    {
        if (currentState != FoursquareGameState.WaitingToServe ||
            !HasGameplayAuthority ||
            serverRole != ServingRole ||
            !IsActiveRole(serverRole))
        {
            return false;
        }

        ResetRuleState();
        lastPlayerRole = serverRole;
        SetState(FoursquareGameState.Playing);
        BroadcastState(FoursquareGameState.Playing);
        return true;
    }

    public void PrepareForServe()
    {
        if (!HasGameplayAuthority ||
            gameStateManager == null ||
            !gameStateManager.HasGameStarted)
        {
            return;
        }

        ResetRuleState();
        SetState(FoursquareGameState.WaitingToServe);
        BroadcastState(FoursquareGameState.WaitingToServe);
    }

    public void ReportOutOfBounds()
    {
        if (currentState != FoursquareGameState.Playing || !HasGameplayAuthority)
            return;

        SquareRole responsibleRole = IsActiveRole(lastPlayerRole)
            ? lastPlayerRole
            : lastBouncedRole;
        if (EliminateForFault(responsibleRole, FoursquareFault.OutOfBounds, "The ball left the court."))
            networkBall?.NotifyOutOfBoundsHaptic(responsibleRole);
    }

    public bool ReportMissedBall()
    {
        if (currentState != FoursquareGameState.Playing || !HasGameplayAuthority ||
            bounceCount != 1 || lastBouncedRole == SquareRole.Spectator)
            return false;

        int squareIndex = (int)lastBouncedRole - 1;
        if (TryGetPlayerInSquare(squareIndex, lastBouncedRole, out _, out SquareRole playerRole))
            return EliminateForFault(playerRole, FoursquareFault.MissedBall, "The ball was missed.");

        BeginFault(FoursquareFault.MissedBall, SquareRole.Spectator, null);
        return true;
    }

    public void ApplyNetworkFault(int faultValue)
    {
        if (!Enum.IsDefined(typeof(FoursquareFault), faultValue))
        {
            Debug.LogError($"Received invalid Four Square fault value {faultValue}.", this);
            return;
        }

        ShowFault((FoursquareFault)faultValue);
    }

    public void ApplyNetworkState(int stateValue)
    {
        if (!Enum.IsDefined(typeof(FoursquareGameState), stateValue))
        {
            Debug.LogError($"Received invalid Foursquare game state value {stateValue}.", this);
            return;
        }

        SetState((FoursquareGameState)stateValue);
        if (currentState == FoursquareGameState.Playing ||
            currentState == FoursquareGameState.WaitingToServe)
            ResetRuleState();
    }

    public void ResetRuleState()
    {
        lastBouncedRole = SquareRole.Spectator;
        lastPlayerRole = SquareRole.King;
        bounceCount = 0;
        lastTrackedSquareIndex = -1;
    }

    private void HandleGameStarted()
    {
        gameStateManager?.EnsureSoloPlayerKing();
        CaptureRankingSnapshot();
        ResetRuleState();
        SetState(FoursquareGameState.WaitingToServe);
        court?.TeleportAllPlayersToAssignedQuadrants();
    }

    private bool EliminateForFault(SquareRole role, FoursquareFault fault, string reason)
    {
        if (currentState != FoursquareGameState.Playing ||
            Time.frameCount == lastEliminationFrame ||
            !HasGameplayAuthority ||
            !IsActiveRole(role) ||
            gameStateManager == null)
        {
            if (!IsActiveRole(role) || gameStateManager == null)
                Debug.LogWarning($"Cannot apply Four Square fault: {reason} Responsible role={role}.", this);
            return false;
        }

        lastEliminationFrame = Time.frameCount;
        Debug.LogWarning($"[FourSquare] RULE VIOLATION: {reason} Eliminating role {role}.", this);
        string playerId = null;
        foreach (FourSquarePlayer player in gameStateManager.Players)
        {
            if (player != null && player.currentRole == role)
            {
                playerId = player.playerId;
                break;
            }
        }

        BeginFault(fault, role, playerId);
        return true;
    }

    private void HandleEmptySquareDoubleBounce(string squareName)
    {
        if (currentState != FoursquareGameState.Playing ||
            Time.frameCount == lastEliminationFrame || !HasGameplayAuthority)
            return;

        lastEliminationFrame = Time.frameCount;
        Debug.Log($"[FourSquare] {squareName} rank got eliminated (empty square)!");
        BeginFault(FoursquareFault.DoubleBounce, SquareRole.Spectator, null);
    }

    private void BeginFault(FoursquareFault fault, SquareRole role, string playerId)
    {
        isDisplayingFault = true;
        ShowFault(fault);
        if (networkBall != null && networkBall.IsNetworked && networkBall.HasGameplayAuthority)
            networkBall.RPC_NotifyFault((int)fault);

        SetState(FoursquareGameState.RoundOver);
        BroadcastState(FoursquareGameState.RoundOver);
        networkBall?.PauseForFault();
        StartCoroutine(CompleteFaultAfterDelay(role, playerId));
    }

    private IEnumerator CompleteFaultAfterDelay(SquareRole role, string playerId)
    {
        yield return new WaitForSecondsRealtime(FaultDisplayDuration);

        if (currentState != FoursquareGameState.RoundOver || !HasGameplayAuthority)
            yield break;

        if (role != SquareRole.Spectator)
        {
            bool samePlayer = false;
            foreach (FourSquarePlayer player in gameStateManager.Players)
            {
                if (player != null && player.currentRole == role && player.playerId == playerId)
                {
                    samePlayer = true;
                    break;
                }
            }

            if (!samePlayer)
                Debug.LogWarning($"Cannot complete the fault: the player in {role} changed during the delay.", this);
            else if (!gameStateManager.EliminatePlayer(role))
                Debug.LogWarning($"Could not eliminate {role} after the fault display.", this);
            else
                OnPlayerEliminated?.Invoke(role);
        }

        isDisplayingFault = false;
        ShowFault(FoursquareFault.None);
        if (networkBall != null && networkBall.IsNetworked && networkBall.HasGameplayAuthority)
            networkBall.RPC_NotifyFault((int)FoursquareFault.None);
        CaptureRankingSnapshot();
        court?.TeleportAllPlayersToAssignedQuadrants();
        ResetRuleState();
        StartNextServeAfterRound();
    }

    private void ShowFault(FoursquareFault fault)
    {
        if (courtTargetManager == null)
            courtTargetManager = FindFirstObjectByType<CourtTargetManager>();
        if (courtTargetManager == null)
        {
            Debug.LogError("Cannot display a Four Square fault without a CourtTargetManager.", this);
            return;
        }

        string message;
        switch (fault)
        {
            case FoursquareFault.None: message = string.Empty; break;
            case FoursquareFault.OutOfBounds: message = "OUT OF BOUNDS!"; break;
            case FoursquareFault.DoubleBounce: message = "DOUBLE BOUNCE!"; break;
            case FoursquareFault.MissedBall: message = "MISSED BALL!"; break;
            case FoursquareFault.EarlyHit: message = "HIT BEFORE BOUNCE!"; break;
            case FoursquareFault.OwnSquare: message = "HIT INTO OWN SQUARE!"; break;
            default:
                Debug.LogError($"Cannot display unknown Four Square fault {fault}.", this);
                return;
        }
        courtTargetManager.ShowFault(message);
    }

    private void StartNextServeAfterRound()
    {
        if (isPreparingNextServe)
            return;

        List<QueuedPlayerPromotion> promotions = AssignQueuedPlayers();
        if (promotions.Count == 0)
        {
            networkBall?.ResetBall();
            return;
        }

        isPreparingNextServe = true;
        StartCoroutine(CompleteRoundTransition(promotions));
    }

    private List<QueuedPlayerPromotion> AssignQueuedPlayers()
    {
        List<QueuedPlayerPromotion> promotions = new List<QueuedPlayerPromotion>();
        HashSet<SquareRole> reservedRoles = new HashSet<SquareRole>();
        PlayerRef[] queuedSnapshot = queuedPlayersForNextRound.ToArray();

        foreach (PlayerRef queuedPlayer in queuedSnapshot)
        {
            FourSquareFusionPlayer joiningPlayer = FindNetworkPlayer(queuedPlayer);
            if (joiningPlayer == null)
            {
                queuedPlayersForNextRound.Remove(queuedPlayer);
                networkBall?.BroadcastJoinQueueStatus(queuedPlayer, false, false);
                continue;
            }

            if (joiningPlayer.PlayerRole != SquareRole.Spectator)
            {
                queuedPlayersForNextRound.Remove(queuedPlayer);
                networkBall?.BroadcastJoinQueueStatus(queuedPlayer, false, true);
                continue;
            }

            if (gameStateManager.TryAssignLateJoinRole(
                    joiningPlayer, reservedRoles, out SquareRole assignedRole))
            {
                reservedRoles.Add(assignedRole);
                promotions.Add(new QueuedPlayerPromotion(queuedPlayer, joiningPlayer, assignedRole));
            }
        }

        return promotions;
    }

    private IEnumerator CompleteRoundTransition(List<QueuedPlayerPromotion> promotions)
    {
        float elapsed = 0f;
        bool playersReady = false;
        while (elapsed < PlayerTeleportTimeout)
        {
            if (!HasGameplayAuthority)
            {
                isPreparingNextServe = false;
                yield break;
            }

            if (ArePromotedPlayersAtAssignedSquares(promotions))
            {
                playersReady = true;
                break;
            }

            yield return new WaitForSecondsRealtime(PlayerTeleportPollInterval);
            elapsed += PlayerTeleportPollInterval;
        }

        if (!playersReady)
        {
            Debug.LogWarning(
                $"Queued player teleport did not finish within {PlayerTeleportTimeout:F0} seconds; " +
                "continuing to the next serve.",
                this);
        }

        foreach (QueuedPlayerPromotion promotion in promotions)
        {
            queuedPlayersForNextRound.Remove(promotion.PlayerRef);
            networkBall?.BroadcastJoinQueueStatus(promotion.PlayerRef, false, true);
        }

        networkBall?.ResetBall();
        ResetRuleState();
        isPreparingNextServe = false;
    }

    private static bool ArePromotedPlayersAtAssignedSquares(
        List<QueuedPlayerPromotion> promotions)
    {
        foreach (QueuedPlayerPromotion promotion in promotions)
        {
            if (promotion.Player == null || promotion.Player.PlayerRole != promotion.Role)
                return false;
        }

        FourSquareFusionPlayer[] players =
            FindObjectsByType<FourSquareFusionPlayer>(FindObjectsSortMode.None);
        return PlayerJoinCourt.ArePlayersAtAssignedSquares(players, out _);
    }

    private readonly struct QueuedPlayerPromotion
    {
        public readonly PlayerRef PlayerRef;
        public readonly FourSquareFusionPlayer Player;
        public readonly SquareRole Role;

        public QueuedPlayerPromotion(
            PlayerRef playerRef,
            FourSquareFusionPlayer player,
            SquareRole role)
        {
            PlayerRef = playerRef;
            Player = player;
            Role = role;
        }
    }

    private bool TryGetPlayerInSquare(
        int squareIndex,
        SquareRole squareRole,
        out FourSquarePlayer player,
        out SquareRole playerRole)
    {
        player = null;
        playerRole = SquareRole.Spectator;
        if (gameStateManager == null)
            return false;

        CaptureRankingSnapshot();
        foreach (FourSquarePlayer rankedPlayer in rankingSnapshot)
        {
            if (rankedPlayer.currentRole != squareRole)
                continue;

            player = rankedPlayer;
            playerRole = rankedPlayer.currentRole;
            return true;
        }

        if (court == null)
            return false;

        FourSquareFusionPlayer[] networkPlayers =
            FindObjectsByType<FourSquareFusionPlayer>(FindObjectsSortMode.None);
        foreach (FourSquareFusionPlayer networkPlayer in networkPlayers)
        {
            if (networkPlayer == null || networkPlayer.PlayerRole == SquareRole.Spectator)
                continue;

            Vector3 position = networkPlayer.Object != null && networkPlayer.Object.IsValid
                ? networkPlayer.NetworkRootPosition
                : networkPlayer.transform.position;
            if (!court.TryGetSquareIndex(position, out int occupiedSquareIndex) ||
                occupiedSquareIndex != squareIndex)
            {
                continue;
            }

            foreach (FourSquarePlayer rankedPlayer in rankingSnapshot)
            {
                if (rankedPlayer.playerId != networkPlayer.PlayerId)
                    continue;

                player = rankedPlayer;
                playerRole = rankedPlayer.currentRole;
                return true;
            }
        }

        return false;
    }

    private string GetSquareName(int squareIndex)
    {
        CourtSquare[] squares = FindObjectsByType<CourtSquare>(FindObjectsSortMode.None);
        foreach (CourtSquare square in squares)
        {
            if (square != null && square.squareID == squareIndex + 1)
                return square.name;
        }

        return $"Square {squareIndex + 1}";
    }

    private bool IsActiveRole(SquareRole role)
    {
        if (role < SquareRole.Peasant || role > SquareRole.King ||
            gameStateManager == null)
        {
            return false;
        }

        CaptureRankingSnapshot();
        foreach (FourSquarePlayer player in rankingSnapshot)
        {
            if (player != null && player.currentRole == role)
                return true;
        }

        return false;
    }

    private void CaptureRankingSnapshot()
    {
        rankingSnapshot.Clear();
        if (gameStateManager == null)
            return;

        foreach (FourSquarePlayer player in gameStateManager.Players)
        {
            if (player == null ||
                player.currentRole < SquareRole.Peasant ||
                player.currentRole > SquareRole.King)
            {
                continue;
            }

            rankingSnapshot.Add(new FourSquarePlayer(
                player.playerId,
                player.playerName,
                player.currentRole)
            {
                score = player.score,
                eliminationsCount = player.eliminationsCount
            });
        }

        rankingSnapshot.Sort(
            (left, right) => right.currentRole.CompareTo(left.currentRole));
    }

    private void SetState(FoursquareGameState newState)
    {
        if (currentState == newState)
            return;

        currentState = newState;
        OnStateChanged?.Invoke(currentState);
    }

    private void BroadcastState(FoursquareGameState state)
    {
        if (networkBall != null && networkBall.IsNetworked && networkBall.HasGameplayAuthority)
            networkBall.RPC_NotifyGamePhase((int)state);
    }

    private void ResolveReferences()
    {
        if (gameStateManager == null)
            gameStateManager = GameStateManager.Instance;
        if (court == null)
            court = FindFirstObjectByType<FoursquareCourt>();
        if (ball == null)
            ball = FindFirstObjectByType<FoursquareBall>();
        if (networkBall == null)
            networkBall = FindFirstObjectByType<NetworkBallController>();
    }
}
