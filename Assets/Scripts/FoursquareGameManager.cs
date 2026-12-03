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

[DisallowMultipleComponent]
public sealed class FoursquareGameManager : MonoBehaviour
{
    private const float PlayerTeleportTimeout = 5f;
    private const float PlayerTeleportPollInterval = 0.1f;

    public static FoursquareGameManager Instance { get; private set; }

    [Header("Gameplay References")]
    [SerializeField] private GameStateManager gameStateManager;
    [SerializeField] private FoursquareCourt court;
    [SerializeField] private FoursquareBall ball;
    [SerializeField] private NetworkBallController networkBall;

    private readonly List<FourSquarePlayer> rankingSnapshot = new List<FourSquarePlayer>();
    private readonly List<PlayerRef> queuedPlayersForNextRound = new List<PlayerRef>();
    private FoursquareGameState currentState = FoursquareGameState.WaitingToStart;
    private SquareRole lastHitterSquare = SquareRole.King;
    private SquareRole currentBallSquare = SquareRole.Spectator;
    private int bounceCountInCurrentSquare;
    private bool hasBouncedSinceLastHit;
    private bool serveInFlight;
    private int serveFaultCount;
    private int lastEliminationFrame = -1;
    private bool isPreparingNextServe;
    private float groundedSinceBounce;
    private const float RollingGraceSeconds = 0.3f;
    private const float GroundedHeight = 0.03f;

    public event Action<FoursquareGameState> OnStateChanged;
    public event Action<SquareRole> OnPlayerEliminated;

    public FoursquareGameState CurrentState => currentState;
    public IReadOnlyList<FourSquarePlayer> Players =>
        gameStateManager != null ? gameStateManager.Players : Array.Empty<FourSquarePlayer>();
    public IReadOnlyList<FourSquarePlayer> CurrentRanking => rankingSnapshot;
    public SquareRole LastPlayerRole => lastHitterSquare;
    public SquareRole ServingRole => SquareRole.King;
    public bool IsAwaitingBounceFor(SquareRole role) =>
        currentState == FoursquareGameState.Playing && !hasBouncedSinceLastHit &&
        role != lastHitterSquare && IsActiveRole(role);
    public bool CanReturn(SquareRole role) =>
        currentState == FoursquareGameState.Playing && hasBouncedSinceLastHit &&
        (IsSoloPractice || (currentBallSquare == role && bounceCountInCurrentSquare == 1));

    public bool IsSoloPractice
    {
        get
        {
            if (gameStateManager == null)
                return false;
            int count = 0;
            foreach (FourSquarePlayer player in gameStateManager.Players)
            {
                if (player != null && player.currentRole >= SquareRole.Peasant &&
                    player.currentRole <= SquareRole.King)
                    count++;
            }
            return count == 1;
        }
    }

    public int GetReturnTargetMask()
    {
        if (gameStateManager == null)
            return 0;
        int mask = 0;
        int count = 0;
        foreach (FourSquarePlayer player in gameStateManager.Players)
        {
            if (player == null || player.currentRole < SquareRole.Peasant ||
                player.currentRole > SquareRole.King)
                continue;
            mask |= 1 << ((int)player.currentRole - 1);
            count++;
        }
        if (count == 1)
            return 15;
        return mask;
    }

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

    public void RegisterBallBounce(Vector3 position)
    {
        if (currentState != FoursquareGameState.Playing || !HasGameplayAuthority)
            return;

        if (IsSoloPractice)
        {
            if (court == null)
            {
                Debug.LogError("Cannot classify a bounce without the court.", this);
                return;
            }
            if (!court.TryClassifyLanding(position, out int soloSquare, out _))
            {
                EndSoloRally();
                return;
            }
            currentBallSquare = FoursquareCourt.GetRoleForSquare(soloSquare);
            if (hasBouncedSinceLastHit)
            {
                Debug.Log("[FourSquare] Solo double bounce; resetting the ball.", this);
                EndSoloRally();
                return;
            }
            bounceCountInCurrentSquare++;
            hasBouncedSinceLastHit = true;
            serveInFlight = false;
            serveFaultCount = 0;
            return;
        }

        if (hasBouncedSinceLastHit)
        {
            bounceCountInCurrentSquare++;
            EliminateForFault(currentBallSquare, "The receiver missed the second bounce.");
            return;
        }

        if (court == null)
        {
            Debug.LogError("Cannot classify a bounce without the court.", this);
            return;
        }

        if (!court.TryClassifyLanding(position, out int squareIndex, out bool insideLine))
        {
            HandleShotFault("The ball landed out of bounds.");
            return;
        }
        if (insideLine)
        {
            HandleShotFault("The ball landed on an inside line.");
            return;
        }
        SquareRole role = FoursquareCourt.GetRoleForSquare(squareIndex);
        if (!IsActiveRole(role))
        {
            HandleShotFault("The ball landed in an inactive square.");
            return;
        }
        if (role == lastHitterSquare)
        {
            HandleShotFault("The ball landed in the hitter's own square.");
            return;
        }

        currentBallSquare = role;
        bounceCountInCurrentSquare = 1;
        hasBouncedSinceLastHit = true;
        if (serveInFlight)
            serveFaultCount = 0;
        serveInFlight = false;
        Debug.Log($"[FourSquare] Valid bounce in {role}.", this);
    }

    private void FixedUpdate()
    {
        if (currentState != FoursquareGameState.Playing || !HasGameplayAuthority ||
            networkBall == null || court == null ||
            !hasBouncedSinceLastHit || bounceCountInCurrentSquare != 1)
        {
            groundedSinceBounce = 0f;
            return;
        }

        // Failsafe for a ball that rolls or settles after its one valid bounce without a second impact event.
        float height = networkBall.transform.position.y - court.FloorHeight - networkBall.BallRadius;
        bool nearFloor = height <= GroundedHeight ||
            (Mathf.Abs(networkBall.CurrentVelocity.y) < 0.05f && height <= GroundedHeight + 0.09f);
        groundedSinceBounce = nearFloor ? groundedSinceBounce + Time.fixedDeltaTime : 0f;
        if (groundedSinceBounce <= RollingGraceSeconds)
            return;

        groundedSinceBounce = 0f;
        if (IsSoloPractice)
        {
            EndSoloRally();
            return;
        }
        bounceCountInCurrentSquare = 2;
        EliminateForFault(currentBallSquare, "Double bounce: the ball stayed on the floor after its first bounce.");
    }

    public bool RegisterPlayerHit(SquareRole hitterRole, int targetSquareIndex)
    {
        if (currentState != FoursquareGameState.Playing || !HasGameplayAuthority)
            return false;

        Debug.Log(
            $"[FourSquare] Hit attempt: hitter={hitterRole}, lastBounce={currentBallSquare}, " +
            $"bounceCount={bounceCountInCurrentSquare}, targetSquare={targetSquareIndex}.",
            this);

        if (!IsActiveRole(hitterRole))
        {
            Debug.LogWarning($"Ignoring a hit from unoccupied square role {hitterRole}.", this);
            return false;
        }

        if (!hasBouncedSinceLastHit ||
            (!IsSoloPractice && (currentBallSquare != hitterRole || bounceCountInCurrentSquare != 1)))
        {
            EliminateForFault(hitterRole, "The player hit the ball before it bounced once in their square.", false);
            return false;
        }

        lastHitterSquare = hitterRole;
        currentBallSquare = SquareRole.Spectator;
        bounceCountInCurrentSquare = 0;
        hasBouncedSinceLastHit = false;
        serveInFlight = false;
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
        lastHitterSquare = serverRole;
        serveInFlight = true;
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

        if (!hasBouncedSinceLastHit)
            return;

        if (IsSoloPractice)
        {
            EndSoloRally();
            return;
        }

        SquareRole receiver = currentBallSquare;
        if (EliminateForFault(receiver, "The receiver missed the ball and it left the court."))
            networkBall?.NotifyOutOfBoundsHaptic(receiver);
    }

    public void ReportBallFellOffCourt()
    {
        if (currentState != FoursquareGameState.Playing || !HasGameplayAuthority)
            return;
        if (IsSoloPractice)
        {
            EndSoloRally();
            return;
        }
        if (hasBouncedSinceLastHit)
            ReportOutOfBounds();
        else
            HandleShotFault("The ball fell out of bounds.");
    }

    private void EndSoloRally()
    {
        SetState(FoursquareGameState.RoundOver);
        BroadcastState(FoursquareGameState.RoundOver);
        ResetRuleState();
        StartNextServeAfterRound();
    }

    private void HandleShotFault(string reason)
    {
        if (serveInFlight && lastHitterSquare == SquareRole.King)
        {
            serveFaultCount++;
            if (serveFaultCount == 1)
            {
                Debug.LogWarning($"[FourSquare] {reason} Fault - 2nd Serve.", this);
                networkBall?.ResetBall();
                networkBall?.NotifyServeFault();
                return;
            }
        }

        SquareRole hitter = lastHitterSquare;
        if (EliminateForFault(hitter, reason, false))
            networkBall?.NotifyOutOfBoundsHaptic(hitter);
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
        currentBallSquare = SquareRole.Spectator;
        lastHitterSquare = SquareRole.King;
        bounceCountInCurrentSquare = 0;
        hasBouncedSinceLastHit = false;
        serveInFlight = false;
    }

    private void HandleGameStarted()
    {
        serveFaultCount = 0;
        gameStateManager?.EnsureSoloPlayerKing();
        CaptureRankingSnapshot();
        ResetRuleState();
        SetState(FoursquareGameState.WaitingToServe);
        court?.TeleportAllPlayersToAssignedQuadrants();
    }

    private bool EliminateForFault(SquareRole role, string reason, bool creditLastHitter = true)
    {
        if (Time.frameCount == lastEliminationFrame ||
            !HasGameplayAuthority ||
            !IsActiveRole(role) ||
            gameStateManager == null)
        {
            if (!IsActiveRole(role) || gameStateManager == null)
                Debug.LogWarning($"Cannot apply Four Square fault: {reason} Responsible role={role}.", this);
            return false;
        }

        lastEliminationFrame = Time.frameCount;
        serveFaultCount = 0;
        Debug.LogWarning($"[FourSquare] RULE VIOLATION: {reason} Eliminating role {role}.", this);
        if (!gameStateManager.EliminatePlayer(role, creditLastHitter ? lastHitterSquare : SquareRole.Spectator))
            return false;

        CaptureRankingSnapshot();
        OnPlayerEliminated?.Invoke(role);
        SetState(FoursquareGameState.RoundOver);
        BroadcastState(FoursquareGameState.RoundOver);
        court?.TeleportAllPlayersToAssignedQuadrants();
        ResetRuleState();
        StartNextServeAfterRound();
        if (networkBall != null)
        {
            Debug.Log(
                $"[FourSquare] Elimination complete. Remaining players were repositioned; " +
                $"the ball is reset for the King serve at {networkBall.transform.position}.",
                networkBall);
        }

        return true;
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
                eliminationsCount = player.eliminationsCount,
                knockoutsCount = player.knockoutsCount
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
