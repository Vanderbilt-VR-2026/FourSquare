using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.Rendering;
using TMPro;
using Fusion;

public struct NetworkMatchStats : INetworkStruct
{
    public int Score;
    public int TimesEliminated;
    public int Knockouts;
}

/// <summary>
/// Authoritative networked ball controller for Photon Fusion Shared Mode.
/// State Authority (Shared Mode Master Client) simulates dynamic Rigidbody physics,
/// calculates parabolic court trajectory launches, runs out-of-bounds and ground-settled timers,
/// and handles resets.
/// Remote proxies run kinematic Rigidbody physics to follow NetworkTransform smoothly,
/// and forward local VR hand strikes and desktop test inputs to State Authority via RPC.
/// </summary>
[RequireComponent(typeof(NetworkObject))]
[RequireComponent(typeof(Rigidbody))]
[DefaultExecutionOrder(10000)]
public class NetworkBallController : NetworkBehaviour
{
    public static NetworkBallController Instance { get; private set; }

    [Networked] public NetworkBool NetworkGameStarted { get; set; }
    [Networked] public int NetworkGamePhase { get; set; }
    [Networked] public Vector3 NetworkServeAnchorPosition { get; set; }
    [Networked] public NetworkBool NetworkPreServeNudgeActive { get; set; }
    [Networked] private TickTimer NetworkTargetTimer { get; set; }
    [Networked] private int NetworkTargetRevision { get; set; }
    [Networked] private Vector3 NetworkTargetPosition { get; set; }
    [Networked] private int NetworkTargetSquare { get; set; }
    [Networked] private int NetworkTargetColumn { get; set; }
    [Networked] private int NetworkTargetRow { get; set; }
    [Networked] private float NetworkTargetSpeed { get; set; }
    [Networked] private PlayerRef NetworkAcceptedHitPlayer { get; set; }
    [Networked] private int NetworkAcceptedHitSequence { get; set; }
    [Networked] private int NetworkHitRevision { get; set; }
    [Networked] private int NetworkVisualTransitionRevision { get; set; }
    [Networked] private int NetworkBounceRevision { get; set; }
    [Networked, Capacity(16)] private NetworkDictionary<PlayerRef, NetworkMatchStats> MatchStats => default;

    [Header("Court & Physics References")]
    [SerializeField] private CourtTargetManager courtTargetManager;
    [SerializeField] private Rigidbody ballRigidbody;
    [SerializeField] private SphereCollider handHitZone;
    [SerializeField] private SphereCollider physicalCollider;
    [SerializeField] private NetworkTransform networkTransform;
    [SerializeField] private FoursquareBall foursquareBall;
    [SerializeField] private Transform ballVisual;

    [Header("Ball Audio")]
    [SerializeField] private AudioSource ballAudioSource;
    [SerializeField] private AudioClip ballHitClip;
    [SerializeField] private AudioClip ballBounceClip;
    [SerializeField, Min(0f)] private float bounceCooldown = 0.12f;
    [SerializeField, Min(0f)] private float minimumBounceSpeed = 0.5f;

    [Header("Ball Reset")]
    [SerializeField] private Transform ballSpawnPoint;
    [SerializeField] private Vector3 fallbackDropPosition = new Vector3(-1.28f, 2.08f, 39.38f);
    [SerializeField] private float autoResetYThreshold = -4f;
    [SerializeField, Min(0.1f)] private float preServeNudgeRadius = 0.5f;
    [SerializeField, Min(0f)] private float preServeNudgeSpeed = 2.5f;
    [SerializeField, Min(0f)] private float preServeFloorClearance = 0.02f;
    [SerializeField, Min(0.01f)] private float preServeNudgeRequestInterval = 0.05f;

    [Header("Ball Hit Triangle Effect")]
    [SerializeField, Range(0.75f, 0.95f)] private float impactCompressionScale = 0.84f;
    [SerializeField, Range(1f, 1.2f)] private float impactPerpendicularScale = 1.12f;
    [SerializeField, Min(0.01f)] private float impactDeformDuration = 0.15f;

    [Header("Serve Zone Visual")]
    [SerializeField] private Material serveZoneMaterial;
    [SerializeField] private Color serveZoneIdleColor = new Color(1f, 1f, 1f, 0.8f);
    [SerializeField] private Color serveZoneActiveColor = new Color(1f, 0.08f, 0.08f, 0.9f);
    [SerializeField, Min(0f)] private float serveZoneVisualHeight = 0.03f;
    [SerializeField, Min(0f)] private float serveZoneIdleRotationSpeed = 14f;
    [SerializeField, Min(0f)] private float serveZoneNudgeRotationSpeed = 24f;
    [SerializeField, Range(0f, 0.1f)] private float serveZoneIdlePulseAmplitude = 0.02f;
    [SerializeField, Range(0f, 0.1f)] private float serveZoneNudgePulseAmplitude = 0.04f;
    [SerializeField, Min(0f)] private float serveZoneIdlePulseFrequency = 0.8f;
    [SerializeField, Min(0f)] private float serveZoneNudgePulseFrequency = 1.25f;

    [Header("Automatic Respawn")]
    [Tooltip("Delay in seconds after leaving the playable court area before the ball automatically respawns.")]
    [SerializeField, Min(0.5f)] private float outOfBoundsRespawnDelay = 3.0f;

    [Tooltip("Continuous duration in seconds the ball must remain stationary on the ground before respawning.")]
    [SerializeField, Min(0.2f)] private float groundSettledDuration = 1.0f;

    [Tooltip("Linear speed threshold (m/s) below which the ball is considered stopped.")]
    [SerializeField, Min(0.01f)] private float restLinearSpeedThreshold = 0.15f;

    [Tooltip("Angular speed threshold (rad/s) below which the ball is considered stopped.")]
    [SerializeField, Min(0.01f)] private float restAngularSpeedThreshold = 0.6f;

    [Tooltip("Vertical clearance above the bottom of the ball to check for ground contact.")]
    [SerializeField, Min(0.01f)] private float groundCheckTolerance = 0.08f;

    private float outOfBoundsTimer;
    private float groundSettledTimer;
    private bool hasGroundContact;
    private bool preServeActive;
    private Vector3 preServePosition;
    private Vector3 preServeTargetPosition;
    private Vector3 localServeAnchorPosition;
    private float serveFloorHeight;
    private BallHandMarker preServeGrabHand;
    private Vector3 preServeGrabOffset;
    private Vector3 lastRequestedPreServePosition;
    private float nextPreServeNudgeRequestTime;
    private float lastPreServeNudgeTime;
    private bool hasRequestedPreServePosition;
    private bool localPreServeNudgeActive;
    private GameObject serveZoneVisual;
    private MeshRenderer serveZoneRenderer;
    private Mesh serveZoneMesh;
    private Material serveZoneRuntimeMaterial;
    private GameObject hitTriangleVisual;
    private MeshFilter hitTriangleMeshFilter;
    private MeshRenderer hitTriangleRenderer;
    private Mesh hitTriangleMesh;
    private Material hitTriangleRuntimeMaterial;
    private Vector3[] hitTriangleVertices;
    private Vector3 hitTriangleCenter;
    private float hitTriangleStartRadius;
    private float hitTriangleElapsed;
    private bool isHitTriangleAnimating;
    private Vector3 ballVisualRestScale;
    private Quaternion ballVisualRestRotation;
    private Vector3 ballVisualImpactStartScale;
    private Quaternion ballVisualImpactStartRotation;
    private float ballVisualImpactElapsed;
    private bool isBallVisualDeforming;
    private bool hasBallVisualRestPose;
    private Vector3 ballVisualRestPosition;
    private const float PredictionTimeout = 0.45f;
    private const float TargetReconciliationDuration = 0.15f;
    private const float ReconciliationPositionTolerance = 0.002f;
    private const float BounceReconciliationDuration = 0.25f;
    private const float BounceApproachClearance = 0.2f;
    private const float ReconciliationVelocityHandoff = 0.12f;
    private const float ReconciliationBlendTime = 0.1f;
    private const float MaximumHandoffVelocity = 12f;
    private int nextHitSequence;
    private int predictedHitSequence;
    private bool predictingVisual;
    private bool reconcilingVisual;
    private bool predictionAccepted;
    private int acceptedLaunchTick;
    private float predictionStartedAt;
    private float predictionStartedRealtime;
    private Vector3 predictionOrigin;
    private Vector3 predictionVelocity;
    private Vector3 predictedVisualVelocity;
    private Vector3 predictionGravity;
    private float predictionFlightLimit;
    private Vector3 independentVisualPosition;
    private Vector3 previousReconciliationAuthorityPosition;
    private Vector3 reconciliationCarryVelocity;
    private Vector3 renderedAuthorityVelocity;
    private Vector3 lastRenderedAuthorityPosition;
    private bool hasRenderedAuthorityPosition;
    private float reconciliationStartedAt;
    private int reconciliationStartedFrame;
    private float bounceReconciliationBlend;
    private float previousAuthorityVerticalDelta;
    private float bounceReconciliationUntil;
    private bool hasRenderedEventState;
    private int renderedTransitionRevision;
    private int renderedBounceRevision;
    private bool hasPredictionHitRevision;
    private int predictionHitRevision;
    private bool hasTeleportKey;
    private int lastTeleportKey;
    private PropertyReader<int> hitRevisionReader;
    private PropertyReader<int> transitionRevisionReader;
    private PropertyReader<int> bounceRevisionReader;
    private PropertyReader<PlayerRef> acceptedHitPlayerReader;
    private PropertyReader<int> acceptedHitSequenceReader;
    private PropertyReader<TickTimer> targetTimerReader;
    private PropertyReader<int> targetRevisionReader;
    private PropertyReader<Vector3> targetPositionReader;
    private PropertyReader<int> targetSquareReader;
    private PropertyReader<int> targetColumnReader;
    private PropertyReader<int> targetRowReader;
    private PropertyReader<float> targetSpeedReader;
    private bool reconcileTargetIndicator;
    private int displayedTargetRevision = -1;
    private bool displayedNetworkTarget;
    private Camera serveZoneViewerCamera;
    private FourSquareFusionPlayer localServeZonePlayer;
    private float nextLocalServeZonePlayerSearchTime;
    private float serveZoneRotationAngle;
    private int lastServeZoneAnimationFrame = -1;
    private float lastBounceSoundTime = -100f;
    private bool hasAppliedGameStartedState;
    private bool lastAppliedGameStartedState;
    private bool hasLoggedServeZoneStatus;
    private bool lastLoggedServeZoneVisible;
    private bool lastLoggedServeZoneNudging;
    private bool lastLoggedServeZoneLocalKing;
    private int lastLoggedServeZonePhase = int.MinValue;
    private bool hasLoggedServeZonePhaseMismatch;

    [Header("Trajectory Arc & Bounce")]
    [Tooltip("Arc apex above the higher of the launch and landing points.")]
    [SerializeField, Min(0.1f)] private     float arcApexHeight = 0.6f;
        [SerializeField, Range(0f, 1f)] private float bounceRestitution = 0.9f;
    [SerializeField, Min(0.1f)] private float gravityScale = 1f;
    [SerializeField, Min(0.1f)] private float flightMultiplier = 1f;
    [SerializeField, Min(0.05f)] private float minimumFlightTime = 0.2f;
    [SerializeField, Min(0.5f)] private float maximumFlightTime = 10f;

    [Header("Test Strike")]
    [SerializeField, Range(0, 3)] private int sourceSquare = 3;
    [SerializeField] private Vector3 horizontalStrikeDirection = Vector3.forward;
    [SerializeField, Min(0f)] private float swingSpeed = 2.5f;

    [Header("Keyboard Test Input")]
    [SerializeField, Min(0f)] private float directionTurnSpeed = 90f;
    [SerializeField] private KeyCode keyboardHandStrikeKey = KeyCode.F;

    [Header("Hand Test Input")]
    [SerializeField, Min(0.01f)] private float handHitRadius = 0.32f;
    [Tooltip("Minimum hand speed required for a deliberate strike; slow touches do not count as hits.")]
    [SerializeField, Min(0f)] private float minimumHandSpeed = 0.45f;
    [Tooltip("Minimum part of the hand velocity that must be moving toward the ball.")]
    [SerializeField, Min(0f)] private float minimumHandApproachSpeed = 0.2f;
    private const float HandHitCooldown = 0.1f;
    private readonly Dictionary<BallHandMarker, int> handHitFrames =
        new Dictionary<BallHandMarker, int>();
    private readonly Dictionary<BallHandMarker, float> lastHandHitTimes =
        new Dictionary<BallHandMarker, float>();
    private readonly Dictionary<BallHandMarker, PendingLocalHandHit> pendingLocalHandHits =
        new Dictionary<BallHandMarker, PendingLocalHandHit>();
    private readonly List<BallHandMarker> expiredLocalHands = new List<BallHandMarker>();
    private int localFeedbackSequence;
    private readonly Dictionary<(PlayerRef, BallHandSide), float> lastRemoteHandHitTimes =
        new Dictionary<(PlayerRef, BallHandSide), float>();
    private readonly Dictionary<SquareRole, int> authoritativeHitFrames =
        new Dictionary<SquareRole, int>();
    private readonly HashSet<BallHandMarker> handsWithTriangleHitEffect =
        new HashSet<BallHandMarker>();
    private PlayerRef pendingHitterPlayer = PlayerRef.None;
    private SquareRole pendingHitterRole = SquareRole.Spectator;
    private BallHandSide pendingHitterHand;
    private PlayerRef lastHitterPlayer = PlayerRef.None;
    private SquareRole lastHitterRole = SquareRole.Spectator;
    private BallHandSide lastHitterHand;
    private const float ReturnOrderingGrace = 0.15f;
    private PendingReturn pendingReturn;

    private struct PendingReturn
    {
        public bool Active;
        public Vector3 Direction;
        public float Speed;
        public int LaunchingSquare;
        public SquareRole Role;
        public PlayerRef Player;
        public BallHandSide Hand;
        public float Deadline;
        public int Sequence;
        public Vector3 EffectCenter;
        public Vector3 EffectDirection;
    }

    private struct PendingLocalHandHit
    {
        public int Sequence;
        public float Deadline;
    }

    public bool HasGameplayAuthority =>
        Object == null || !Object.IsValid || Object.HasStateAuthority;
    public bool IsNetworked => Object != null && Object.IsValid;
    public Vector3 VisualPosition => ballVisual != null ? ballVisual.position : transform.position;

    public void SetMatchScore(PlayerRef player, int score)
    {
        if (!IsNetworked || !HasGameplayAuthority || player == PlayerRef.None)
            return;

        NetworkMatchStats stats = GetMatchStats(player);
        stats.Score = score;
        SaveMatchStats(player, stats);
    }

    public void RecordElimination(PlayerRef victim, PlayerRef attacker)
    {
        if (!IsNetworked || victim == PlayerRef.None)
            return;

        if (HasGameplayAuthority)
            RecordEliminationAsAuthority(victim, attacker);
        else
            RPC_RequestRecordElimination(victim);
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_RequestRecordElimination(PlayerRef victim, RpcInfo info = default)
    {
        if (info.Source != victim)
        {
            Debug.LogWarning("Ignoring an elimination request for another player.", this);
            return;
        }

        RecordEliminationAsAuthority(victim, PlayerRef.None);
    }

    private void RecordEliminationAsAuthority(PlayerRef victim, PlayerRef attacker)
    {
        NetworkMatchStats victimStats = GetMatchStats(victim);
        victimStats.TimesEliminated++;
        SaveMatchStats(victim, victimStats);
        if (attacker != PlayerRef.None && attacker != victim)
        {
            NetworkMatchStats attackerStats = GetMatchStats(attacker);
            attackerStats.Knockouts++;
            SaveMatchStats(attacker, attackerStats);
        }
    }

    private NetworkMatchStats GetMatchStats(PlayerRef player)
    {
        return MatchStats.TryGet(player, out NetworkMatchStats stats) ? stats : default;
    }

    private void SaveMatchStats(PlayerRef player, NetworkMatchStats stats)
    {
        if (!MatchStats.ContainsKey(player) && MatchStats.Count >= MatchStats.Capacity)
        {
            Debug.LogError("Cannot record match stats: the network scoreboard is full.", this);
            return;
        }

        MatchStats.Set(player, stats);
        GameStateManager.Instance?.ApplyMatchStats(player, stats.Score, stats.TimesEliminated, stats.Knockouts);
    }

    public void RequestJoinNextRound()
    {
        if (!IsNetworked || Runner == null || !Runner.IsRunning)
        {
            CityLobbyDisplay localDisplay = FindFirstObjectByType<CityLobbyDisplay>();
            localDisplay?.SetJoinQueueStatus(false, false);
            return;
        }

        if (HasGameplayAuthority)
        {
            HandleJoinQueueRequest(Runner.LocalPlayer);
            return;
        }

        RPC_RequestJoinNextRound();
    }

    public void BroadcastJoinQueueStatus(
        PlayerRef playerRef,
        bool queued,
        bool requestAccepted)
    {
        if (!HasGameplayAuthority || !IsNetworked)
            return;

        RPC_NotifyJoinQueueStatus(playerRef, queued, requestAccepted);
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_RequestJoinNextRound(RpcInfo info = default)
    {
        if (!HasGameplayAuthority)
            return;

        HandleJoinQueueRequest(info.Source);
    }

    private void HandleJoinQueueRequest(PlayerRef playerRef)
    {
        FoursquareGameManager gameManager = FoursquareGameManager.Instance;
        bool accepted = playerRef != PlayerRef.None &&
            gameManager != null &&
            gameManager.TryQueuePlayerForNextRound(playerRef);
        RPC_NotifyJoinQueueStatus(playerRef, accepted, accepted);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_NotifyJoinQueueStatus(
        PlayerRef playerRef,
        bool queued,
        bool requestAccepted)
    {
        if (Runner == null || Runner.LocalPlayer != playerRef)
            return;

        CityLobbyDisplay localDisplay = FindFirstObjectByType<CityLobbyDisplay>();
        if (localDisplay != null)
            localDisplay.SetJoinQueueStatus(queued, requestAccepted);
    }

    public bool StartGameFromManager(bool startingRolesAssigned)
    {
        if (IsNetworked && !HasGameplayAuthority)
            return false;

        ResetBall();
        SetGameStarted(true);
        return true;
    }

    public void SetGameStarted(bool started)
    {
        if (IsNetworked && !HasGameplayAuthority)
        {
            RPC_RequestGameStarted(started);
            return;
        }

        if (IsNetworked)
        {
            NetworkGameStarted = started;
            NetworkGamePhase = (int)(started
                ? FoursquareGameState.WaitingToServe
                : FoursquareGameState.WaitingToStart);
        }

        GameStateManager.Instance?.ApplyNetworkGameState(started);
        if (started)
            FoursquareGameManager.Instance?.ApplyNetworkState((int)FoursquareGameState.WaitingToServe);
        else
            FoursquareGameManager.Instance?.ApplyNetworkState((int)FoursquareGameState.WaitingToStart);

        if (IsNetworked)
        {
            RPC_NotifyGamePhase((int)(started
                ? FoursquareGameState.WaitingToServe
                : FoursquareGameState.WaitingToStart));
        }
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_RequestGameStarted(NetworkBool started)
    {
        if (HasGameplayAuthority)
            SetGameStarted(started);
    }

    private void Awake()
    {
        BallPhysicsTuning.ConfigureBallLayer(gameObject);
        Instance = this;

        if (ballRigidbody == null)
            ballRigidbody = GetComponent<Rigidbody>();

        if (courtTargetManager == null)
            courtTargetManager = FindFirstObjectByType<CourtTargetManager>();

        if (networkTransform == null)
            networkTransform = GetComponent<NetworkTransform>();
        if (foursquareBall == null)
            foursquareBall = GetComponent<FoursquareBall>();
        if (ballVisual == null)
        {
            Transform visualChild = transform.Find("BallVisual");
            if (visualChild == null)
            {
                MeshRenderer childRenderer = GetComponentInChildren<MeshRenderer>(true);
                if (childRenderer != null && childRenderer.transform != transform)
                    visualChild = childRenderer.transform;
            }

            ballVisual = visualChild;
        }
        if (ballVisual != null)
        {
            ballVisualRestPosition = ballVisual.localPosition;
            ballVisualRestScale = ballVisual.localScale;
            ballVisualRestRotation = ballVisual.localRotation;
            hasBallVisualRestPose = true;
        }
        else
        {
            Debug.LogWarning("Ball impact squash requires a visual mesh child; the physics root will not be scaled.", this);
        }

        if (ballAudioSource == null)
            ballAudioSource = GetComponent<AudioSource>();

        ConfigureColliders();
        SoloPracticeCourt.IgnoreMainBall(this);
        FindSpawnPointReference();
        CreateServeZoneIndicator();
        CreateHitTriangleVisual();
    }

    private void OnEnable()
    {
        if (Instance == null)
            Instance = this;
    }

    private void OnDisable()
    {
        if (Instance == this)
            Instance = null;
        handHitFrames.Clear();
        lastHandHitTimes.Clear();
        pendingLocalHandHits.Clear();
        expiredLocalHands.Clear();
        localFeedbackSequence = 0;
        lastRemoteHandHitTimes.Clear();
        authoritativeHitFrames.Clear();
        hasSweepPosition = false;
        handsWithTriangleHitEffect.Clear();
        if (hitTriangleVisual != null)
            hitTriangleVisual.SetActive(false);
        isHitTriangleAnimating = false;
        predictingVisual = false;
        reconcilingVisual = false;
        hasRenderedEventState = false;
        hasTeleportKey = false;
        if (ballVisual != null)
            ballVisual.localPosition = ballVisualRestPosition;
        ResetBallVisualDeform();
        if (serveZoneVisual != null)
            serveZoneVisual.SetActive(false);
        UpdateServeCollisionState();
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
        if (serveZoneVisual != null)
            Destroy(serveZoneVisual);
        if (serveZoneMesh != null)
            Destroy(serveZoneMesh);
        if (serveZoneRuntimeMaterial != null)
            Destroy(serveZoneRuntimeMaterial);
        if (hitTriangleVisual != null)
            Destroy(hitTriangleVisual);
        if (hitTriangleMesh != null)
            Destroy(hitTriangleMesh);
        if (hitTriangleRuntimeMaterial != null)
            Destroy(hitTriangleRuntimeMaterial);
    }

    public override void Spawned()
    {
        hitRevisionReader = GetPropertyReader<int>(nameof(NetworkHitRevision));
        transitionRevisionReader = GetPropertyReader<int>(nameof(NetworkVisualTransitionRevision));
        bounceRevisionReader = GetPropertyReader<int>(nameof(NetworkBounceRevision));
        acceptedHitPlayerReader = GetPropertyReader<PlayerRef>(nameof(NetworkAcceptedHitPlayer));
        acceptedHitSequenceReader = GetPropertyReader<int>(nameof(NetworkAcceptedHitSequence));
        targetTimerReader = GetPropertyReader<TickTimer>(nameof(NetworkTargetTimer));
        targetRevisionReader = GetPropertyReader<int>(nameof(NetworkTargetRevision));
        targetPositionReader = GetPropertyReader<Vector3>(nameof(NetworkTargetPosition));
        targetSquareReader = GetPropertyReader<int>(nameof(NetworkTargetSquare));
        targetColumnReader = GetPropertyReader<int>(nameof(NetworkTargetColumn));
        targetRowReader = GetPropertyReader<int>(nameof(NetworkTargetRow));
        targetSpeedReader = GetPropertyReader<float>(nameof(NetworkTargetSpeed));
        ConfigurePhysicsForAuthority();
        IgnorePlayerBodyCollisions();

        if (Object.HasStateAuthority)
        {
            ResetBall();
        }
        UpdateServeCollisionState();
    }

    public override void Render()
    {
        UpdateServeCollisionState();
        UpdateServeZoneIndicator();
        UpdateNetworkTargetIndicator();

        GameStateManager manager = GameStateManager.Instance;
        if (manager == null)
            return;

        foreach (var entry in MatchStats)
            manager.ApplyMatchStats(entry.Key, entry.Value.Score, entry.Value.TimesEliminated, entry.Value.Knockouts);

        bool gameStarted = NetworkGameStarted;
        if (hasAppliedGameStartedState && lastAppliedGameStartedState == gameStarted)
            return;

        hasAppliedGameStartedState = true;
        lastAppliedGameStartedState = gameStarted;
        manager.ApplyNetworkGameState(gameStarted);
        if (!gameStarted)
            FoursquareGameManager.Instance?.ApplyNetworkState((int)FoursquareGameState.WaitingToStart);
    }

    private void ShowAuthoritativeTarget(CourtTargetManager.TargetSelection selection, float speed)
    {
        courtTargetManager.ShowTargetIndicator(
            selection.position, selection.targetSquare, selection.column, selection.row, speed);
        if (!IsNetworked)
            return;

        NetworkTargetPosition = selection.position;
        NetworkTargetSquare = selection.targetSquare;
        NetworkTargetColumn = selection.column;
        NetworkTargetRow = selection.row;
        NetworkTargetSpeed = speed;
        NetworkTargetTimer = TickTimer.CreateFromSeconds(Runner, 3f);
        NetworkTargetRevision++;
    }

    private void UpdateNetworkTargetIndicator()
    {
        if (predictingVisual)
            return;
        if (courtTargetManager == null)
            courtTargetManager = FindFirstObjectByType<CourtTargetManager>();
        if (courtTargetManager == null || Runner == null)
            return;

        TickTimer timer;
        int revision;
        Vector3 position;
        int square, column, row;
        float speed;
        float remaining;
        if (HasGameplayAuthority)
        {
            timer = NetworkTargetTimer;
            revision = NetworkTargetRevision;
            position = NetworkTargetPosition;
            square = NetworkTargetSquare;
            column = NetworkTargetColumn;
            row = NetworkTargetRow;
            speed = NetworkTargetSpeed;
            remaining = timer.RemainingTime(Runner) ?? 0f;
        }
        else
        {
            if (!TryGetSnapshotsBuffers(out NetworkBehaviourBuffer snapshot, out _, out _))
                return;
            timer = targetTimerReader.Read(snapshot);
            revision = targetRevisionReader.Read(snapshot);
            position = targetPositionReader.Read(snapshot);
            square = targetSquareReader.Read(snapshot);
            column = targetColumnReader.Read(snapshot);
            row = targetRowReader.Read(snapshot);
            speed = targetSpeedReader.Read(snapshot);
            remaining = timer.TargetTick.HasValue
                ? (float)(timer.TargetTick.Value * (double)Runner.DeltaTime - Runner.RemoteRenderTime)
                : 0f;
        }
        if (remaining <= 0f)
        {
            if (displayedNetworkTarget || reconcileTargetIndicator)
                courtTargetManager.HideTargetIndicator(clearFeedback: true);
            displayedNetworkTarget = false;
            reconcileTargetIndicator = false;
            return;
        }

        if (!displayedNetworkTarget || displayedTargetRevision != revision)
        {
            courtTargetManager.ShowTargetIndicator(position, square, column, row, speed, remaining,
                reconcileTargetIndicator ? TargetReconciliationDuration : 0f);
            displayedTargetRevision = revision;
            displayedNetworkTarget = true;
            reconcileTargetIndicator = false;
        }
    }

    public void IgnorePlayerBodyCollision(Collider bodyCollider)
    {
        if (physicalCollider == null || bodyCollider == null || bodyCollider == physicalCollider)
            return;

        Physics.IgnoreCollision(physicalCollider, bodyCollider, true);
    }

    private void IgnorePlayerBodyCollisions()
    {
        FourSquareFusionPlayer[] players =
            FindObjectsByType<FourSquareFusionPlayer>(FindObjectsSortMode.None);
        foreach (FourSquareFusionPlayer player in players)
        {
            if (player != null)
                player.IgnoreBallBodyCollision(this);
        }
    }

    private void ConfigurePhysicsForAuthority()
    {
        if (ballRigidbody == null)
            ballRigidbody = GetComponent<Rigidbody>();

        if (Object != null && Object.IsValid && Object.HasStateAuthority)
        {
            if (!ballRigidbody.isKinematic)
            {
                ballRigidbody.linearVelocity = Vector3.zero;
                ballRigidbody.angularVelocity = Vector3.zero;
            }
            ballRigidbody.isKinematic = true;
            ballRigidbody.useGravity = false;
            ballRigidbody.interpolation = RigidbodyInterpolation.None;
            ballRigidbody.collisionDetectionMode = CollisionDetectionMode.Discrete;
            ballRigidbody.linearDamping = 0f;
            ballRigidbody.angularDamping = 0.05f;
        }
        else
        {
            // Proxy: disable local dynamic physics so it never fights NetworkTransform
            if (!ballRigidbody.isKinematic)
            {
                ballRigidbody.linearVelocity = Vector3.zero;
                ballRigidbody.angularVelocity = Vector3.zero;
            }
            ballRigidbody.isKinematic = true;
            ballRigidbody.useGravity = false;
            ballRigidbody.interpolation = RigidbodyInterpolation.None;
        }
    }

    private void FindSpawnPointReference()
    {
        if (ballSpawnPoint != null)
            return;

        GameStateManager stateManager = GameStateManager.Instance;
        if (stateManager != null && stateManager.BallSpawnPoint != null)
        {
            ballSpawnPoint = stateManager.BallSpawnPoint;
            return;
        }

        GameObject foundSpawn = GameObject.Find("Ball Spawn Point");
        if (foundSpawn != null)
        {
            ballSpawnPoint = foundSpawn.transform;
        }
    }

    private const int ServeZoneDotCount = 40;
    private const float FallbackServeHeightOffset = 1.15f;
    private const float PreServeNudgeFeedbackTimeout = 0.18f;
    private const int HitTriangleCount = 12;
    private const float HitTriangleDuration = 0.32f;
    private const float HitTriangleExpansionDistance = 0.14f;
    private const float HitTriangleLength = 0.065f;
    private const float HitTriangleWidth = 0.055f;

    private void CreateServeZoneIndicator()
    {
        Shader shader = serveZoneMaterial != null ? serveZoneMaterial.shader : null;
        if (!IsSupportedServeZoneShader(shader))
            shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (!IsSupportedServeZoneShader(shader))
            shader = Shader.Find("Sprites/Default");
        if (!IsSupportedServeZoneShader(shader))
        {
            Debug.LogError(
                "Could not create the serve-zone visual: neither URP/Unlit nor Sprites/Default is supported.",
                this);
            return;
        }

        if (serveZoneMaterial != null && serveZoneMaterial.shader != shader)
        {
            Debug.LogWarning(
                "The assigned serve-zone material shader is unsupported; using " + shader.name + " instead.",
                this);
        }

        serveZoneRuntimeMaterial = serveZoneMaterial != null && serveZoneMaterial.shader == shader
            ? new Material(serveZoneMaterial)
            : new Material(shader);
        ConfigureServeZoneMaterial(serveZoneRuntimeMaterial);
        SetServeZoneMaterialColor(serveZoneIdleColor);

        serveZoneVisual = new GameObject("Serve Zone Radius");
        serveZoneVisual.layer = gameObject.layer;
        serveZoneVisual.transform.localScale = Vector3.one;
        MeshFilter meshFilter = serveZoneVisual.AddComponent<MeshFilter>();
        serveZoneRenderer = serveZoneVisual.AddComponent<MeshRenderer>();
        serveZoneRenderer.sharedMaterial = serveZoneRuntimeMaterial;
        serveZoneRenderer.shadowCastingMode = ShadowCastingMode.Off;
        serveZoneRenderer.receiveShadows = false;
        serveZoneRenderer.allowOcclusionWhenDynamic = false;
        serveZoneRenderer.enabled = true;
        serveZoneRenderer.sortingOrder = 20;
        serveZoneMesh = CreateServeZoneMesh();
        meshFilter.sharedMesh = serveZoneMesh;
        serveZoneVisual.SetActive(false);
        Debug.Log(
            $"Serve-zone indicator created: shader={shader.name}, layer={serveZoneVisual.layer}, " +
            $"radius={preServeNudgeRadius:0.00}m, meshVertices={serveZoneMesh.vertexCount}.",
            this);
    }

    private void CreateHitTriangleVisual()
    {
        if (serveZoneRuntimeMaterial == null)
        {
            Debug.LogError(
                "Could not create the ball-hit triangle effect because the serve-zone material is unavailable.",
                this);
            return;
        }

        hitTriangleRuntimeMaterial = new Material(serveZoneRuntimeMaterial)
        {
            name = "Runtime Ball Hit Triangles"
        };
        ConfigureServeZoneMaterial(hitTriangleRuntimeMaterial);
        if (hitTriangleRuntimeMaterial.HasProperty("_BaseMap"))
            hitTriangleRuntimeMaterial.SetTexture("_BaseMap", Texture2D.whiteTexture);
        if (hitTriangleRuntimeMaterial.HasProperty("_MainTex"))
            hitTriangleRuntimeMaterial.SetTexture("_MainTex", Texture2D.whiteTexture);
        SetHitTriangleAlpha(1f);

        hitTriangleVisual = new GameObject("Ball Hit Triangle Ring");
        hitTriangleVisual.layer = gameObject.layer;
        hitTriangleVisual.transform.localScale = Vector3.one;
        hitTriangleMeshFilter = hitTriangleVisual.AddComponent<MeshFilter>();
        hitTriangleRenderer = hitTriangleVisual.AddComponent<MeshRenderer>();
        hitTriangleRenderer.sharedMaterial = hitTriangleRuntimeMaterial;
        hitTriangleRenderer.shadowCastingMode = ShadowCastingMode.Off;
        hitTriangleRenderer.receiveShadows = false;
        hitTriangleRenderer.allowOcclusionWhenDynamic = false;
        hitTriangleRenderer.sortingOrder = 30;
        hitTriangleRenderer.enabled = true;

        hitTriangleMesh = new Mesh { name = "Reusable Ball Hit Triangle Ring" };
        hitTriangleMesh.MarkDynamic();
        hitTriangleVertices = new Vector3[HitTriangleCount * 3];
        hitTriangleMesh.vertices = hitTriangleVertices;
        int[] triangles = new int[HitTriangleCount * 3];
        for (int i = 0; i < HitTriangleCount; i++)
        {
            int vertex = i * 3;
            triangles[vertex] = vertex;
            triangles[vertex + 1] = vertex + 1;
            triangles[vertex + 2] = vertex + 2;
        }

        hitTriangleMesh.triangles = triangles;
        hitTriangleMeshFilter.sharedMesh = hitTriangleMesh;
        UpdateHitTriangleMesh(GetBallRadius() + HitTriangleLength * 0.5f);
        hitTriangleMesh.RecalculateNormals();
        hitTriangleVisual.SetActive(false);
        Debug.Log(
            $"Initialized reusable ball-hit triangle effect: triangles={HitTriangleCount}, " +
            $"rendererEnabled={hitTriangleRenderer.enabled}, layer={hitTriangleVisual.layer}.",
            this);
    }

    private void UpdateHitTriangleMesh(float radius)
    {
        float halfLength = HitTriangleLength * 0.5f;
        float halfWidth = HitTriangleWidth * 0.5f;
        for (int i = 0; i < HitTriangleCount; i++)
        {
            float angle = 2f * Mathf.PI * i / HitTriangleCount;
            Vector3 radial = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f);
            Vector3 tangent = new Vector3(-Mathf.Sin(angle), Mathf.Cos(angle), 0f);
            Vector3 apex = radial * (radius - halfLength);
            Vector3 baseCenter = radial * (radius + halfLength);
            int vertex = i * 3;
            hitTriangleVertices[vertex] = apex;
            hitTriangleVertices[vertex + 1] = baseCenter - tangent * halfWidth;
            hitTriangleVertices[vertex + 2] = baseCenter + tangent * halfWidth;
        }

        hitTriangleMesh.vertices = hitTriangleVertices;
        hitTriangleMesh.RecalculateBounds();
    }

    private void PlayHitTriangleAnimation(Vector3 ballCenter)
    {
        if (hitTriangleVisual == null)
            return;

        hitTriangleCenter = ballCenter;
        hitTriangleStartRadius = GetBallRadius() + HitTriangleLength * 0.5f;
        hitTriangleElapsed = 0f;
        isHitTriangleAnimating = true;
        hitTriangleVisual.transform.SetPositionAndRotation(
            hitTriangleCenter,
            GetServeZoneFacingRotation(hitTriangleCenter));
        UpdateHitTriangleMesh(hitTriangleStartRadius);
        hitTriangleVisual.SetActive(true);
        SetHitTriangleAlpha(1f);
        Debug.Log($"[BallHitTriangle] Animation started at ball center {ballCenter}.", this);
    }

    private void UpdateHitTriangleAnimation()
    {
        if (!isHitTriangleAnimating || hitTriangleVisual == null)
            return;

        hitTriangleElapsed += Time.deltaTime;
        float progress = Mathf.Clamp01(hitTriangleElapsed / HitTriangleDuration);
        float easedExpansion = 1f - Mathf.Pow(1f - progress, 3f);
        float radius = hitTriangleStartRadius + HitTriangleExpansionDistance * easedExpansion;
        hitTriangleVisual.transform.SetPositionAndRotation(
            hitTriangleCenter,
            GetServeZoneFacingRotation(hitTriangleCenter));
        UpdateHitTriangleMesh(radius);
        SetHitTriangleAlpha(1f - Mathf.SmoothStep(0f, 1f, progress));

        if (progress >= 1f)
        {
            isHitTriangleAnimating = false;
            hitTriangleVisual.SetActive(false);
            SetHitTriangleAlpha(1f);
        }
    }

    private void SetHitTriangleAlpha(float alpha)
    {
        if (hitTriangleRuntimeMaterial == null)
            return;

        Color color = new Color(1f, 1f, 1f, alpha);
        if (hitTriangleRuntimeMaterial.HasProperty("_BaseColor"))
            hitTriangleRuntimeMaterial.SetColor("_BaseColor", color);
        if (hitTriangleRuntimeMaterial.HasProperty("_Color"))
            hitTriangleRuntimeMaterial.SetColor("_Color", color);
    }

    private Mesh CreateServeZoneMesh()
    {
        Mesh mesh = new Mesh { name = "Dotted Serve Radius" };
        Vector3[] vertices = new Vector3[ServeZoneDotCount * 4];
        int[] triangles = new int[ServeZoneDotCount * 6];
        Vector2[] uvs = new Vector2[vertices.Length];
        float segmentLength = 2f * Mathf.PI * preServeNudgeRadius / ServeZoneDotCount;
        float halfLength = segmentLength * 0.24f;
        float halfWidth = Mathf.Max(0.015f, preServeNudgeRadius * 0.035f);

        for (int i = 0; i < ServeZoneDotCount; i++)
        {
            float angle = 2f * Mathf.PI * i / ServeZoneDotCount;
            Vector3 radial = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f);
            Vector3 tangent = new Vector3(-Mathf.Sin(angle), Mathf.Cos(angle), 0f);
            Vector3 center = radial * preServeNudgeRadius;
            int vertex = i * 4;
            vertices[vertex] = center - tangent * halfLength - radial * halfWidth;
            vertices[vertex + 1] = center - tangent * halfLength + radial * halfWidth;
            vertices[vertex + 2] = center + tangent * halfLength + radial * halfWidth;
            vertices[vertex + 3] = center + tangent * halfLength - radial * halfWidth;
            uvs[vertex] = new Vector2(0f, 0f);
            uvs[vertex + 1] = new Vector2(0f, 1f);
            uvs[vertex + 2] = new Vector2(1f, 1f);
            uvs[vertex + 3] = new Vector2(1f, 0f);
            int triangle = i * 6;
            triangles[triangle] = vertex;
            triangles[triangle + 1] = vertex + 1;
            triangles[triangle + 2] = vertex + 2;
            triangles[triangle + 3] = vertex;
            triangles[triangle + 4] = vertex + 2;
            triangles[triangle + 5] = vertex + 3;
        }

        mesh.vertices = vertices;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    private static bool IsSupportedServeZoneShader(Shader shader)
    {
        return shader != null && shader.isSupported &&
            (shader.name.StartsWith("Universal Render Pipeline/") ||
             shader.name == "Sprites/Default");
    }

    private static void ConfigureServeZoneMaterial(Material material)
    {
        if (!material.HasProperty("_Surface"))
            return;

        material.SetFloat("_Surface", 1f);
        material.SetFloat("_Blend", 0f);
        material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        material.SetFloat("_ZWrite", 0f);
        if (material.HasProperty("_Cull"))
            material.SetFloat("_Cull", (float)CullMode.Off);
        material.SetOverrideTag("RenderType", "Transparent");
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        material.renderQueue = (int)RenderQueue.Transparent;
    }

    private bool IsWaitingToServeState()
    {
        FoursquareGameManager gameManager = FoursquareGameManager.Instance;
        int managerPhase = gameManager != null ? (int)gameManager.CurrentState : -1;
        int phase = IsNetworked ? NetworkGamePhase : managerPhase;
        bool managerWaitingToServe = managerPhase == (int)FoursquareGameState.WaitingToServe;
        bool networkWaitingToServe = IsNetworked &&
            phase == (int)FoursquareGameState.WaitingToServe;
        return IsNetworked
            ? networkWaitingToServe ||
              (phase == (int)FoursquareGameState.WaitingToStart && managerWaitingToServe)
            : managerWaitingToServe;
    }

    private void UpdateServeCollisionState()
    {
        if (physicalCollider == null)
            return;

        bool shouldEnablePhysicalCollider = !IsWaitingToServeState();
        if (physicalCollider.enabled != shouldEnablePhysicalCollider)
            physicalCollider.enabled = shouldEnablePhysicalCollider;
    }

    private void UpdateServeZoneIndicator()
    {
        if (serveZoneVisual == null || serveZoneRenderer == null)
            return;

        FoursquareGameManager gameManager = FoursquareGameManager.Instance;
        int managerPhase = gameManager != null ? (int)gameManager.CurrentState : -1;
        int phase = IsNetworked ? NetworkGamePhase : managerPhase;
        bool managerWaitingToServe = managerPhase == (int)FoursquareGameState.WaitingToServe;
        bool networkWaitingToServe = IsNetworked &&
            phase == (int)FoursquareGameState.WaitingToServe;
        bool show = IsNetworked
            ? networkWaitingToServe ||
              (phase == (int)FoursquareGameState.WaitingToStart && managerWaitingToServe)
            : managerWaitingToServe;
        bool localKing = IsLocalKing();
        show &= localKing;
        bool nudging = IsPreServeNudgeActive;
        bool phaseMismatch = IsNetworked && gameManager != null && managerPhase != phase;

        if (phaseMismatch != hasLoggedServeZonePhaseMismatch)
        {
            if (phaseMismatch)
            {
                Debug.LogWarning(
                    $"Serve-zone phase mismatch: NetworkGamePhase={phase}, " +
                    $"FoursquareGameManager={gameManager.CurrentState}.",
                    this);
            }
            hasLoggedServeZonePhaseMismatch = phaseMismatch;
        }

        if (serveZoneVisual.activeSelf != show)
            serveZoneVisual.SetActive(show);

        if (show)
        {
            Vector3 anchor = GetServeAnchorPosition();
            Vector3 visualPosition = anchor + Vector3.up * serveZoneVisualHeight;
            bool animationFrame = lastServeZoneAnimationFrame != Time.frameCount;
            if (animationFrame)
            {
                float rotationSpeed = nudging
                    ? serveZoneNudgeRotationSpeed
                    : serveZoneIdleRotationSpeed;
                serveZoneRotationAngle = Mathf.Repeat(
                    serveZoneRotationAngle + rotationSpeed * Time.deltaTime,
                    360f);
                lastServeZoneAnimationFrame = Time.frameCount;
            }

            float pulseAmplitude = nudging
                ? serveZoneNudgePulseAmplitude
                : serveZoneIdlePulseAmplitude;
            float pulseFrequency = nudging
                ? serveZoneNudgePulseFrequency
                : serveZoneIdlePulseFrequency;
            float pulse = 1f + Mathf.Sin(Time.time * pulseFrequency * Mathf.PI * 2f) *
                pulseAmplitude;
            Quaternion facingRotation = GetServeZoneFacingRotation(visualPosition);
            serveZoneVisual.transform.SetPositionAndRotation(
                visualPosition,
                facingRotation * Quaternion.AngleAxis(serveZoneRotationAngle, Vector3.forward));
            serveZoneVisual.transform.localScale = Vector3.one * pulse;
        }
        else
            serveZoneVisual.transform.localScale = Vector3.one;

        Color targetColor = nudging
            ? serveZoneActiveColor
            : serveZoneIdleColor;
        if (show)
            SetServeZoneMaterialColor(targetColor);

        if (!hasLoggedServeZoneStatus || phase != lastLoggedServeZonePhase ||
            show != lastLoggedServeZoneVisible || nudging != lastLoggedServeZoneNudging ||
            localKing != lastLoggedServeZoneLocalKing)
        {
            Camera viewer = GetServeZoneViewerCamera();
            bool cameraSeesLayer = viewer != null &&
                (viewer.cullingMask & (1 << serveZoneVisual.layer)) != 0;
            string phaseName = System.Enum.IsDefined(typeof(FoursquareGameState), phase)
                ? ((FoursquareGameState)phase).ToString()
                : phase.ToString();
            Debug.Log(
                $"Serve-zone status: phase={phaseName}, localKing={localKing}, " +
                $"visible={show}, nudging={nudging}, " +
                $"activeInHierarchy={serveZoneVisual.activeInHierarchy}, " +
                $"rendererEnabled={serveZoneRenderer.enabled}, " +
                $"camera={(viewer != null ? viewer.name : "missing")}, " +
                $"cameraSeesLayer={cameraSeesLayer}, position={serveZoneVisual.transform.position}.",
                this);
            hasLoggedServeZoneStatus = true;
            lastLoggedServeZonePhase = phase;
            lastLoggedServeZoneVisible = show;
            lastLoggedServeZoneNudging = nudging;
            lastLoggedServeZoneLocalKing = localKing;
        }
    }

    private bool IsLocalKing()
    {
        if (localServeZonePlayer != null &&
            localServeZonePlayer.isActiveAndEnabled &&
            localServeZonePlayer.IsLocallyOwned)
            return localServeZonePlayer.PlayerRole == SquareRole.King;

        localServeZonePlayer = null;
        if (Time.unscaledTime < nextLocalServeZonePlayerSearchTime)
            return false;

        nextLocalServeZonePlayerSearchTime = Time.unscaledTime + 0.1f;
        FourSquareFusionPlayer[] players =
            FindObjectsByType<FourSquareFusionPlayer>(FindObjectsSortMode.None);
        foreach (FourSquareFusionPlayer player in players)
        {
            if (player == null || !player.isActiveAndEnabled || !player.IsLocallyOwned)
                continue;

            localServeZonePlayer = player;
            return player.PlayerRole == SquareRole.King;
        }

        return false;
    }

    private Quaternion GetServeZoneFacingRotation(Vector3 visualPosition)
    {
        Camera viewer = GetServeZoneViewerCamera();
        Vector3 towardViewer = viewer != null
            ? viewer.transform.position - visualPosition
            : transform.forward;
        towardViewer.y = 0f;
        if (towardViewer.sqrMagnitude < 0.0001f)
            towardViewer = Vector3.forward;
        return Quaternion.LookRotation(towardViewer.normalized, Vector3.up);
    }

    private Camera GetServeZoneViewerCamera()
    {
        if (serveZoneViewerCamera == null || !serveZoneViewerCamera.isActiveAndEnabled)
            serveZoneViewerCamera = Camera.main;
        return serveZoneViewerCamera;
    }

    private void SetServeZoneMaterialColor(Color color)
    {
        if (serveZoneRuntimeMaterial.HasProperty("_BaseColor"))
            serveZoneRuntimeMaterial.SetColor("_BaseColor", color);
        if (serveZoneRuntimeMaterial.HasProperty("_Color"))
            serveZoneRuntimeMaterial.SetColor("_Color", color);
    }

    private bool IsPreServeNudgeActive =>
        IsNetworked ? NetworkPreServeNudgeActive : localPreServeNudgeActive;

    private void SetPreServeNudgeActive(bool active)
    {
        bool wasActive = IsPreServeNudgeActive;
        if (IsNetworked)
        {
            if (!HasGameplayAuthority)
                return;
            NetworkPreServeNudgeActive = active;
        }
        else
        {
            localPreServeNudgeActive = active;
        }

        if (active)
            lastPreServeNudgeTime = Time.time;
        else if (wasActive && preServeActive && HasGameplayAuthority)
            HoldBallAtCurrentPreServePosition();
    }

    private Vector3 GetServeAnchorPosition()
    {
        return IsNetworked ? NetworkServeAnchorPosition : localServeAnchorPosition;
    }

    private void RequestPreServeNudge(BallHandMarker hand)
    {
        if (preServeGrabHand != hand)
        {
            preServeGrabHand = hand;
            preServeGrabOffset = transform.position - hand.transform.position;
            hasRequestedPreServePosition = false;
        }

        Vector3 requestedPosition = hand.transform.position + preServeGrabOffset;
        if (hasRequestedPreServePosition &&
            (requestedPosition - lastRequestedPreServePosition).sqrMagnitude < 0.0004f)
        {
            return;
        }

        if (HasGameplayAuthority)
        {
            SetPreServeTargetPosition(requestedPosition);
        }
        else if (IsNetworked && Time.time >= nextPreServeNudgeRequestTime)
        {
            RPC_RequestPreServeNudge(requestedPosition);
            nextPreServeNudgeRequestTime = Time.time + preServeNudgeRequestInterval;
        }

        lastRequestedPreServePosition = requestedPosition;
        hasRequestedPreServePosition = true;
    }

    private void SetPreServeTargetPosition(Vector3 requestedPosition)
    {
        FoursquareGameManager gameManager = FoursquareGameManager.Instance;
        if (!HasGameplayAuthority || !preServeActive ||
            gameManager == null ||
            gameManager.CurrentState != FoursquareGameState.WaitingToServe ||
            !IsFinite(requestedPosition))
        {
            return;
        }

        preServeTargetPosition = ClampPreServePosition(requestedPosition);
        SetPreServeNudgeActive(true);
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_RequestPreServeNudge(Vector3 requestedPosition, RpcInfo info = default)
    {
        if (!HasGameplayAuthority ||
            !IsPlayerAuthorizedForRole(info.Source, SquareRole.King))
        {
            return;
        }

        SetPreServeTargetPosition(requestedPosition);
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    private void RPC_ReleasePreServeNudge(RpcInfo info = default)
    {
        if (!HasGameplayAuthority ||
            !IsPlayerAuthorizedForRole(info.Source, SquareRole.King))
        {
            return;
        }

        SetPreServeNudgeActive(false);
    }

    private Vector3 ClampPreServePosition(Vector3 requestedPosition)
    {
        Vector3 anchor = GetServeAnchorPosition();
        float radius = Mathf.Max(0.1f, preServeNudgeRadius);
        Vector3 offset = Vector3.ClampMagnitude(requestedPosition - anchor, radius);
        float minimumY = serveFloorHeight + GetBallRadius() + preServeFloorClearance;
        float verticalOffset = Mathf.Clamp(
            Mathf.Max(offset.y, minimumY - anchor.y), -radius, radius);
        Vector3 horizontalOffset = Vector3.ProjectOnPlane(offset, Vector3.up);
        float horizontalLimit = Mathf.Sqrt(Mathf.Max(
            0f, radius * radius - verticalOffset * verticalOffset));
        horizontalOffset = Vector3.ClampMagnitude(horizontalOffset, horizontalLimit);
        return anchor + horizontalOffset + Vector3.up * verticalOffset;
    }

    private static bool IsFinite(Vector3 value)
    {
        return !float.IsNaN(value.x) && !float.IsInfinity(value.x)
            && !float.IsNaN(value.y) && !float.IsInfinity(value.y)
            && !float.IsNaN(value.z) && !float.IsInfinity(value.z);
    }

    private Vector3 preCollisionVelocity;
    private Vector3 previousSweepPosition;
    private bool hasSweepPosition;

    private void FixedUpdate()
    {
        UpdateServeCollisionState();

        if (ballRigidbody != null)
        {
            preCollisionVelocity = ballRigidbody.linearVelocity;
            if (HasGameplayAuthority)
                BallPhysicsTuning.ApplyGravity(ballRigidbody, gravityScale, flightMultiplier);
        }

        if (!HasGameplayAuthority || !preServeActive || ballRigidbody == null)
            return;

        if (!ballRigidbody.isKinematic)
        {
            ballRigidbody.linearVelocity = Vector3.zero;
            ballRigidbody.angularVelocity = Vector3.zero;
            ballRigidbody.isKinematic = true;
        }
        ballRigidbody.useGravity = false;

        if (!IsPreServeNudgeActive)
        {
            HoldBallAtCurrentPreServePosition();
            return;
        }

        preServePosition = Vector3.MoveTowards(
            preServePosition,
            preServeTargetPosition,
            preServeNudgeSpeed * Time.fixedDeltaTime);
        preServePosition = ClampPreServePosition(preServePosition);
        ballRigidbody.MovePosition(preServePosition);
    }

    private void HoldBallAtCurrentPreServePosition()
    {
        preServePosition = transform.position;
        preServeTargetPosition = preServePosition;
        if (ballRigidbody == null)
            return;

        if (!ballRigidbody.isKinematic)
        {
            ballRigidbody.linearVelocity = Vector3.zero;
            ballRigidbody.angularVelocity = Vector3.zero;
            ballRigidbody.isKinematic = true;
        }
        ballRigidbody.useGravity = false;
    }

    private void LateUpdate()
    {
        TrackRenderedAuthorityMotion();
        UpdateRenderedBallEvents();
        ExpireLocalHandHits();
        SweepLocalHands();
        UpdateVisualPrediction();
        UpdateServeZoneIndicator();
        UpdateHitTriangleAnimation();
    }

    private void SweepLocalHands()
    {
        Vector3 position = transform.position;
        if (hasSweepPosition && handHitZone != null)
        {
            Vector3 scale = handHitZone.transform.lossyScale;
            float radius = handHitZone.radius * Mathf.Max(
                Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
            foreach (BallHandMarker hand in BallHandMarker.ActiveHands)
            {
                if (hand == null)
                    continue;
                if (!hand.CanDetectHits || hand.HitCollider == null)
                {
                    handHitFrames.Remove(hand);
                    continue;
                }
                BallPhysicsTuning.IgnorePhysicalHandCollision(physicalCollider, hand.HitCollider);
                bool intersects = hand.IntersectsSweep(previousSweepPosition, position, radius,
                    out Vector3 handContact, out Vector3 ballContact);
                float contactRadius = radius + hand.HitRadius;
                // Rearm only after the previous sample was clear, not during the exit sweep.
                if (handHitFrames.TryGetValue(hand, out int hitFrame) &&
                    hitFrame != Time.frameCount &&
                    (hand.PreviousPosition - previousSweepPosition).sqrMagnitude > contactRadius * contactRadius)
                {
                    handHitFrames.Remove(hand);
                    handsWithTriangleHitEffect.Remove(hand);
                }
                if (intersects)
                {
                    TryHitWithHand(hand.HitCollider, handContact, ballContact, true);
                }
            }
        }
        previousSweepPosition = transform.position;
        hasSweepPosition = true;
    }

    private void Update()
    {
        UpdateBallVisualDeform();

        if (HasGameplayAuthority && IsPreServeNudgeActive &&
            Time.time - lastPreServeNudgeTime > PreServeNudgeFeedbackTimeout)
        {
            SetPreServeNudgeActive(false);
        }

        // 1. Authoritative simulation updates (Master Client only)
        if (HasGameplayAuthority)
        {
            ProcessPendingReturn();
            if (preServeActive)
            {
                HandleKeyboardInput();
                return;
            }

            if (transform.position.y < autoResetYThreshold)
            {
                if (AreRulesActive() && FoursquareGameManager.Instance.CurrentState == FoursquareGameState.Playing)
                    FoursquareGameManager.Instance.ReportBallFellOffCourt();
                else
                    ResetBall();
                return;
            }

            if (!AreRulesActive() || FoursquareGameManager.Instance.CurrentState != FoursquareGameState.Playing)
                UpdateAutomaticRespawn();
        }

        // 2. Keyboard test controls (works on State Authority and forwards via RPC on Proxies)
        HandleKeyboardInput();
    }

    private void HandleKeyboardInput()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null)
            return;

        if (keyboard.rKey.wasPressedThisFrame)
        {
            RequestReset();
        }

        if (keyboard.digit1Key.wasPressedThisFrame || keyboard.numpad1Key.wasPressedThisFrame) sourceSquare = 0;
        if (keyboard.digit2Key.wasPressedThisFrame || keyboard.numpad2Key.wasPressedThisFrame) sourceSquare = 1;
        if (keyboard.digit3Key.wasPressedThisFrame || keyboard.numpad3Key.wasPressedThisFrame) sourceSquare = 2;
        if (keyboard.digit4Key.wasPressedThisFrame || keyboard.numpad4Key.wasPressedThisFrame) sourceSquare = 3;

        float turnInput = 0f;
        if (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed) turnInput -= 1f;
        if (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed) turnInput += 1f;
        float turn = turnInput * directionTurnSpeed * Time.deltaTime;
        if (Mathf.Abs(turn) > 0f)
        {
            horizontalStrikeDirection = Quaternion.AngleAxis(turn, Vector3.up) * horizontalStrikeDirection;
        }

        if (keyboard.spaceKey.wasPressedThisFrame)
        {
            RequestStrikeTestBall();
        }

        if (WasPressed(keyboard, keyboardHandStrikeKey))
        {
            RequestHit(transform.position, horizontalStrikeDirection, swingSpeed, sourceSquare);
        }
    }

    private static bool WasPressed(Keyboard keyboard, KeyCode key)
    {
        KeyControl control = key switch
        {
            KeyCode.F => keyboard.fKey,
            _ => null
        };
        return control != null && control.wasPressedThisFrame;
    }

    public void RequestReset()
    {
        if (HasGameplayAuthority)
        {
            ResetBall();
        }
        else if (Object != null && Object.IsValid)
        {
            RPC_RequestReset();
        }
    }

    [ContextMenu("Reset Ball")]
    public void ResetBall()
    {
        if (!HasGameplayAuthority)
        {
            RequestReset();
            return;
        }

        outOfBoundsTimer = 0f;
        if (pendingReturn.Active)
            SendHitResolution(pendingReturn.Player, pendingReturn.Sequence, false);
        pendingReturn.Active = false;
        groundSettledTimer = 0f;
        hasGroundContact = false;
        preServeActive = false;
        preServeGrabHand = null;
        hasRequestedPreServePosition = false;
        localPreServeNudgeActive = false;
        lastPreServeNudgeTime = 0f;
        if (IsNetworked)
        {
            NetworkPreServeNudgeActive = false;
            NetworkTargetTimer = default;
            NetworkTargetRevision++;
            NetworkVisualTransitionRevision++;
        }
        courtTargetManager?.HideTargetIndicator(clearFeedback: true);

        Vector3 spawnPosition = GetSpawnPosition();
        Quaternion spawnRotation = GetSpawnRotation();
        localServeAnchorPosition = spawnPosition;
        FoursquareCourt court = FoursquareCourt.Instance;
        serveFloorHeight = court != null
            ? court.GetKingSquareFloorHeight()
            : spawnPosition.y - FallbackServeHeightOffset;
        if (IsNetworked)
            NetworkServeAnchorPosition = spawnPosition;

        if (ballRigidbody != null)
        {
            if (!ballRigidbody.isKinematic)
            {
                ballRigidbody.linearVelocity = Vector3.zero;
                ballRigidbody.angularVelocity = Vector3.zero;
            }
            ballRigidbody.isKinematic = true;
            ballRigidbody.useGravity = false;
            ballRigidbody.constraints = RigidbodyConstraints.None;
            transform.SetPositionAndRotation(spawnPosition, spawnRotation);
        }
        else
        {
            transform.SetPositionAndRotation(spawnPosition, spawnRotation);
        }

        if (networkTransform != null)
        {
            networkTransform.Teleport(spawnPosition, spawnRotation);
        }

        preServePosition = spawnPosition;
        preServeTargetPosition = spawnPosition;
        preServeActive = true;
        previousSweepPosition = spawnPosition;
        hasSweepPosition = false;
        handHitFrames.Clear();
        lastHandHitTimes.Clear();
        lastRemoteHandHitTimes.Clear();
        authoritativeHitFrames.Clear();
        Physics.SyncTransforms();
        FoursquareGameManager.Instance?.PrepareForServe();
        UpdateServeCollisionState();
        Debug.Log($"[NetworkBallController] Ball reset to {spawnPosition}.", this);
    }

    private Vector3 GetSpawnPosition()
    {
        FoursquareCourt court = FoursquareCourt.Instance;
        if (court != null && court.TryGetKingServePose(out Vector3 servePosition, out _))
            return servePosition;

        FindSpawnPointReference();
        if (ballSpawnPoint != null)
            return ballSpawnPoint.position;

        return fallbackDropPosition;
    }

    private Quaternion GetSpawnRotation()
    {
        FoursquareCourt court = FoursquareCourt.Instance;
        if (court != null && court.TryGetKingServePose(out _, out Quaternion serveRotation))
            return serveRotation;

        FindSpawnPointReference();
        if (ballSpawnPoint != null)
            return ballSpawnPoint.rotation;

        return Quaternion.identity;
    }

    public void RequestStrikeTestBall()
    {
        if (courtTargetManager == null)
            courtTargetManager = FindFirstObjectByType<CourtTargetManager>();

        int currentSquare = courtTargetManager != null
            ? courtTargetManager.GetSquareFromPosition(transform.position)
            : sourceSquare;

        RequestHit(transform.position, horizontalStrikeDirection, swingSpeed, currentSquare);
    }

    public void RequestHit(Vector3 strikeOrigin, Vector3 strikeDirection, float strikeSpeed, int launchingSquare)
    {
        if (!BallPhysicsTuning.TryNormalizeStrike(strikeOrigin, ref strikeDirection, ref strikeSpeed))
        {
            Debug.LogWarning("Cannot request a ball hit with invalid strike data.", this);
            return;
        }
        SquareRole hitterRole = GetLocalPlayerRole(launchingSquare);
        if (HasGameplayAuthority)
        {
            TryLaunchAuthoritative(
                strikeOrigin, strikeDirection, strikeSpeed, launchingSquare, hitterRole,
                isPhysicalHandStrike: false,
                hitterPlayer: PlayerRef.None,
                hitterHand: BallHandSide.Unknown);
        }
        else if (Object != null && Object.IsValid)
        {
            PlayBallHitSound();
            int sequence = StartVisualPrediction(strikeOrigin, strikeDirection, strikeSpeed,
                launchingSquare, hitterRole, false);
            RPC_RequestHit(
                strikeOrigin, strikeDirection, strikeSpeed, launchingSquare, (int)hitterRole,
                isPhysicalHandStrike: false,
                hitterHand: (int)BallHandSide.Unknown, sequence: sequence,
                effectDirection: Vector3.zero);
        }
    }

    private int StartVisualPrediction(Vector3 origin, Vector3 direction, float speed,
        int launchingSquare, SquareRole role, bool physicalHand)
    {
        nextHitSequence = nextHitSequence == int.MaxValue ? 1 : nextHitSequence + 1;
        int sequence = nextHitSequence;
        if (!BallPhysicsTuning.TryNormalizeStrike(origin, ref direction, ref speed))
        {
            Debug.LogWarning("Cannot predict a ball hit with invalid strike data.", this);
            BeginVisualReconciliation();
            return sequence;
        }
        if (courtTargetManager == null)
            courtTargetManager = FindFirstObjectByType<CourtTargetManager>();
        if (ballVisual == null || courtTargetManager == null)
        {
            Debug.LogWarning("Cannot predict ball hit without a visual mesh and court target manager.", this);
            BeginVisualReconciliation();
            return sequence;
        }

        Vector3 visualOrigin = predictingVisual || reconcilingVisual
            ? independentVisualPosition : ballVisual.position;
        if (!BallPhysicsTuning.IsFinite(visualOrigin))
        {
            Debug.LogWarning("Cannot predict a ball hit from an invalid visual position.", this);
            BeginVisualReconciliation();
            return sequence;
        }
        origin = visualOrigin;
        FoursquareGameManager manager = FoursquareGameManager.Instance;
        bool isReturn = AreRulesActive() && manager.CurrentState == FoursquareGameState.Playing;
        if (isReturn)
            launchingSquare = (int)role - 1;
        int targetMask = isReturn ? manager.GetReturnTargetMask() : 15;
        bool found = courtTargetManager.TryGetTarget(launchingSquare, origin, direction, speed,
            out CourtTargetManager.TargetSelection selection, isReturn, targetMask, showFeedback: false);
        Vector3 velocity;
        if (found)
        {
            if (!BallPhysicsTuning.TryCalculateGuidedHit(origin, selection.position, direction, speed,
                    courtTargetManager.MinimumSwingSpeed, courtTargetManager.MaximumSwingSpeed,
                    minimumFlightTime, maximumFlightTime, arcApexHeight, Physics.gravity, gravityScale, flightMultiplier,
                    physicalHand, out velocity, out _))
            {
                Debug.LogWarning("Cannot predict ball hit: invalid trajectory settings.", this);
                BeginVisualReconciliation();
                return sequence;
            }
            courtTargetManager.ShowTargetIndicator(selection.position, selection.targetSquare,
                selection.column, selection.row, speed);
        }
        else
        {
            if (isReturn)
            {
                Debug.LogWarning($"Cannot predict return: {selection.failureReason}", this);
                BeginVisualReconciliation();
                return sequence;
            }
            velocity = CalculateOutOfBoundsVelocity(direction.normalized * speed + Vector3.up * 2f);
            courtTargetManager.HideTargetIndicator();
            courtTargetManager.ShowTargetFailure(selection.failureReason);
        }

        float flightLimit = PredictionTimeout;
        if (found && visualOrigin.y > selection.position.y + GetBallRadius())
        {
            float height = visualOrigin.y - selection.position.y - GetBallRadius();
            float downGravity = -Physics.gravity.y * gravityScale * flightMultiplier * flightMultiplier;
            if (downGravity > 0f)
            {
                float impactTime = (velocity.y + Mathf.Sqrt(velocity.y * velocity.y +
                    2f * downGravity * height)) / downGravity;
                flightLimit = Mathf.Min(flightLimit, impactTime);
            }
        }
        predictedHitSequence = sequence;
        if (TryGetSnapshotsBuffers(out NetworkBehaviourBuffer snapshot, out _, out _))
        {
            predictionHitRevision = hitRevisionReader.Read(snapshot);
            hasPredictionHitRevision = true;
        }
        else
            hasPredictionHitRevision = false;
        predictionOrigin = visualOrigin;
        independentVisualPosition = visualOrigin;
        predictionVelocity = velocity;
        predictedVisualVelocity = velocity * Time.timeScale;
        predictionGravity = Physics.gravity * (gravityScale * flightMultiplier * flightMultiplier);
        predictionFlightLimit = flightLimit;
        predictionStartedAt = Time.time;
        predictionStartedRealtime = Time.unscaledTime;
        predictionAccepted = false;
        predictingVisual = true;
        reconcilingVisual = false;
        return predictedHitSequence;
    }

    private void UpdateVisualPrediction()
    {
        if (ballVisual == null)
            return;

        if (predictingVisual)
        {
            if (predictionFlightLimit > 0f)
                AdvanceVisualPrediction();

            if (HasGameplayAuthority || Time.unscaledTime - predictionStartedRealtime >= PredictionTimeout ||
                Time.time - predictionStartedAt >= predictionFlightLimit ||
                (predictionAccepted && HasRenderedAcceptedHit()))
                BeginVisualReconciliation();
        }

        if (reconcilingVisual)
        {
            Vector3 authorityPosition = transform.TransformPoint(ballVisualRestPosition);
            float verticalDelta = authorityPosition.y - previousReconciliationAuthorityPosition.y;
            FoursquareCourt court = FoursquareCourt.Instance;
            float floorClearance = court != null
                ? authorityPosition.y - GetBallRadius() - court.FloorHeight
                : float.PositiveInfinity;
            bool nearFloor = floorClearance >= -0.1f && floorClearance <= BounceApproachClearance;
            if (nearFloor && (verticalDelta < -0.0001f ||
                (verticalDelta > 0.0001f && previousAuthorityVerticalDelta < -0.0001f)))
                bounceReconciliationUntil = Time.unscaledTime + BounceReconciliationDuration;
            float deltaTime = Time.unscaledDeltaTime;
            bounceReconciliationBlend = Mathf.MoveTowards(bounceReconciliationBlend,
                Time.unscaledTime < bounceReconciliationUntil ? 1f : 0f, deltaTime / ReconciliationBlendTime);
            Vector3 carriedDelta = Vector3.zero;
            if (Time.frameCount != reconciliationStartedFrame)
            {
                float decay = Mathf.Exp(-deltaTime / ReconciliationVelocityHandoff);
                carriedDelta = reconciliationCarryVelocity * (ReconciliationVelocityHandoff * (1f - decay));
                reconciliationCarryVelocity *= decay;
            }
            float correctionWeight = Mathf.Clamp01(
                (Time.unscaledTime - reconciliationStartedAt) / ReconciliationBlendTime);
            independentVisualPosition = BallPhysicsTuning.ReconcileVisualPosition(
                independentVisualPosition, previousReconciliationAuthorityPosition, authorityPosition,
                deltaTime, carriedDelta: carriedDelta, bounceBlend: bounceReconciliationBlend,
                correctionWeight: correctionWeight);
            previousReconciliationAuthorityPosition = authorityPosition;
            previousAuthorityVerticalDelta = verticalDelta;
            ballVisual.position = independentVisualPosition;
            if ((independentVisualPosition - authorityPosition).sqrMagnitude <=
                ReconciliationPositionTolerance * ReconciliationPositionTolerance &&
                reconciliationCarryVelocity.sqrMagnitude < 0.01f)
            {
                ballVisual.localPosition = ballVisualRestPosition;
                reconcilingVisual = false;
            }
        }
    }

    private void AdvanceVisualPrediction()
    {
        float flightTime = Mathf.Clamp(Time.time - predictionStartedAt, 0f, predictionFlightLimit);
        independentVisualPosition = predictionOrigin + predictionVelocity * flightTime +
            0.5f * predictionGravity * flightTime * flightTime;
        predictedVisualVelocity = (predictionVelocity + predictionGravity * flightTime) * Time.timeScale;
        ballVisual.position = independentVisualPosition;
    }

    private void TrackRenderedAuthorityMotion()
    {
        if (ballVisual == null)
            return;
        Vector3 position = transform.TransformPoint(ballVisualRestPosition);
        float deltaTime = Time.unscaledDeltaTime;
        if (hasRenderedAuthorityPosition && deltaTime > 0f)
        {
            Vector3 delta = position - lastRenderedAuthorityPosition;
            Vector3 velocity = delta.sqrMagnitude > 9f ? Vector3.zero : delta / deltaTime;
            renderedAuthorityVelocity = Vector3.Lerp(renderedAuthorityVelocity, velocity,
                1f - Mathf.Exp(-deltaTime / 0.06f));
        }
        lastRenderedAuthorityPosition = position;
        hasRenderedAuthorityPosition = true;
    }

    private void BeginVisualReconciliation()
    {
        if (!predictingVisual || ballVisual == null)
            return;

        if (predictionFlightLimit > 0f)
            AdvanceVisualPrediction();
        previousReconciliationAuthorityPosition = transform.TransformPoint(ballVisualRestPosition);
        // Fade only the predicted velocity relative to the rendered authority motion.
        reconciliationCarryVelocity = Vector3.ClampMagnitude(
            predictedVisualVelocity - renderedAuthorityVelocity, MaximumHandoffVelocity);
        reconciliationStartedAt = Time.unscaledTime;
        reconciliationStartedFrame = Time.frameCount;
        previousAuthorityVerticalDelta = 0f;
        ballVisual.position = independentVisualPosition;
        predictingVisual = false;
        reconcilingVisual = true;
        bounceReconciliationUntil = 0f;
        bounceReconciliationBlend = 0f;
        displayedNetworkTarget = false;
        reconcileTargetIndicator = true;
    }

    private void SendHitResolution(PlayerRef player, int sequence, bool accepted)
    {
        if (!IsNetworked || !player.IsValid || sequence <= 0)
            return;

        RPC_ResolvePredictedHit(player, sequence, accepted, Runner.Tick.Raw);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_ResolvePredictedHit([RpcTarget] PlayerRef player, int sequence,
        bool accepted, int launchTick)
    {
        ResolveLocalHandHit(sequence, accepted);
        if (!predictingVisual || sequence != predictedHitSequence)
            return;

        if (!accepted)
            BeginVisualReconciliation();
        else
        {
            predictionAccepted = true;
            acceptedLaunchTick = launchTick;
        }
    }

    private void ResolveLocalHandHit(int sequence, bool accepted)
    {
        BallHandMarker matchedHand = null;
        foreach (var entry in pendingLocalHandHits)
        {
            if (entry.Value.Sequence == sequence)
            {
                matchedHand = entry.Key;
                break;
            }
        }

        if (matchedHand == null)
            return;

        pendingLocalHandHits.Remove(matchedHand);
        if (!accepted)
        {
            // Keep the contact latch until separation, so a rejected overlap cannot retrigger.
            lastHandHitTimes.Remove(matchedHand);
            if (localFeedbackSequence == sequence)
                CancelLocalHitVisual();
        }
    }

    private void ExpireLocalHandHits()
    {
        expiredLocalHands.Clear();
        foreach (var entry in pendingLocalHandHits)
        {
            if (entry.Key == null || Time.unscaledTime >= entry.Value.Deadline)
                expiredLocalHands.Add(entry.Key);
        }
        foreach (BallHandMarker hand in expiredLocalHands)
        {
            if (hand == null)
            {
                pendingLocalHandHits.Remove(hand);
                lastHandHitTimes.Remove(hand);
                handHitFrames.Remove(hand);
                handsWithTriangleHitEffect.Remove(hand);
                continue;
            }
            if (pendingLocalHandHits.TryGetValue(hand, out PendingLocalHandHit hit))
                ResolveLocalHandHit(hit.Sequence, false);
        }
        expiredLocalHands.Clear();
    }

    private void CancelLocalHitVisual()
    {
        localFeedbackSequence = 0;
        ResetBallVisualDeform();
        isHitTriangleAnimating = false;
        if (hitTriangleVisual != null)
            hitTriangleVisual.SetActive(false);
    }

    private bool HasRenderedAcceptedHit()
    {
        if (Runner == null || !TryGetSnapshotsBuffers(out NetworkBehaviourBuffer from, out _, out _))
            return false;

        // The source snapshot must contain this launch, not merely a newer local clock.
        return from.Tick.Raw > acceptedLaunchTick &&
            acceptedHitPlayerReader.Read(from) == Runner.LocalPlayer &&
            acceptedHitSequenceReader.Read(from) == predictedHitSequence;
    }

    private void UpdateRenderedBallEvents()
    {
        if (!IsNetworked || HasGameplayAuthority)
            return;

        if (networkTransform != null)
        {
            int teleportKey = networkTransform.Data.TeleportKey;
            if (hasTeleportKey && teleportKey != lastTeleportKey)
                SnapVisualToAuthority();
            lastTeleportKey = teleportKey;
            hasTeleportKey = true;
        }

        if (!TryGetSnapshotsBuffers(out NetworkBehaviourBuffer snapshot, out _, out _))
            return;

        int hitRevision = hitRevisionReader.Read(snapshot);
        int transitionRevision = transitionRevisionReader.Read(snapshot);
        int bounceRevision = bounceRevisionReader.Read(snapshot);
        PlayerRef hitPlayer = acceptedHitPlayerReader.Read(snapshot);
        int hitSequence = acceptedHitSequenceReader.Read(snapshot);
        ProcessRenderedBallEvents(hitRevision, hitPlayer, hitSequence, Runner.LocalPlayer,
            transitionRevision, bounceRevision);
    }

    private void ProcessRenderedBallEvents(int hitRevision, PlayerRef hitPlayer, int hitSequence,
        PlayerRef localPlayer, int transitionRevision, int bounceRevision)
    {
        if (!hasRenderedEventState)
        {
            hasRenderedEventState = true;
            renderedTransitionRevision = transitionRevision;
            renderedBounceRevision = bounceRevision;
            if (predictingVisual && !hasPredictionHitRevision)
            {
                predictionHitRevision = hitRevision;
                hasPredictionHitRevision = true;
            }
            return;
        }

        if (predictingVisual && !hasPredictionHitRevision)
        {
            predictionHitRevision = hitRevision;
            hasPredictionHitRevision = true;
        }

        bool newerHit = predictingVisual && hasPredictionHitRevision &&
            unchecked(hitRevision - predictionHitRevision) > 0;
        bool matchingHit = newerHit && hitPlayer == localPlayer && hitSequence == predictedHitSequence;
        if (transitionRevision != renderedTransitionRevision)
        {
            if (matchingHit)
                BeginVisualReconciliation();
            else
                SnapVisualToAuthority();
        }
        if (newerHit && !matchingHit)
        {
            ResolveLocalHandHit(predictedHitSequence, false);
            BeginVisualReconciliation();
        }

        if (bounceRevision != renderedBounceRevision)
        {
            if (matchingHit)
                BeginVisualReconciliation();
            if (reconcilingVisual)
                bounceReconciliationUntil = Time.unscaledTime + BounceReconciliationDuration;
        }

        renderedTransitionRevision = transitionRevision;
        renderedBounceRevision = bounceRevision;
    }

    private void SnapVisualToAuthority()
    {
        if (!predictingVisual && !reconcilingVisual)
            return;

        predictingVisual = false;
        reconcilingVisual = false;
        predictionAccepted = false;
        bounceReconciliationUntil = 0f;
        bounceReconciliationBlend = 0f;
        reconciliationCarryVelocity = Vector3.zero;
        hasRenderedAuthorityPosition = false;
        renderedAuthorityVelocity = Vector3.zero;
        if (ballVisual != null)
        {
            ballVisual.localPosition = ballVisualRestPosition;
            independentVisualPosition = ballVisual.position;
        }
        displayedNetworkTarget = false;
        reconcileTargetIndicator = true;
    }

    private void RecordAuthoritativeHit(PlayerRef player, int sequence)
    {
        if (!IsNetworked)
            return;

        NetworkAcceptedHitPlayer = sequence > 0 ? player : PlayerRef.None;
        NetworkAcceptedHitSequence = sequence;
        NetworkHitRevision++;
    }

    private bool TryLaunchAuthoritative(
        Vector3 strikeOrigin,
        Vector3 strikeDirection,
        float strikeSpeed,
        int launchingSquare,
        SquareRole hitterRole,
        bool isPhysicalHandStrike,
        PlayerRef hitterPlayer,
        BallHandSide hitterHand,
        bool allowReturnDeferral = true,
        int sequence = 0,
        Vector3 effectCenter = default,
        Vector3 effectDirection = default)
    {
        if (courtTargetManager == null)
            courtTargetManager = FindFirstObjectByType<CourtTargetManager>();

        if (courtTargetManager == null)
        {
            Debug.LogError("NetworkBallController requires a CourtTargetManager reference.", this);
            return false;
        }

        if (ballRigidbody == null)
        {
            Debug.LogError("NetworkBallController requires a Rigidbody to launch the ball.", this);
            return false;
        }
        if (!BallPhysicsTuning.TryNormalizeStrike(strikeOrigin, ref strikeDirection, ref strikeSpeed))
        {
            Debug.LogWarning("Cannot launch a ball with invalid strike data.", this);
            return false;
        }
        strikeOrigin = ballRigidbody.position;
        if (!BallPhysicsTuning.IsFinite(strikeOrigin))
        {
            Debug.LogWarning("Cannot launch a ball from an invalid Rigidbody position.", this);
            return false;
        }

        FoursquareGameManager gameManager = FoursquareGameManager.Instance;
        bool rulesActive = AreRulesActive();

        if (rulesActive && isPhysicalHandStrike && allowReturnDeferral &&
            gameManager.IsAwaitingBounceFor(hitterRole))
        {
            if (pendingReturn.Active)
                return false;
            pendingReturn = new PendingReturn
            {
                Active = true,
                Direction = strikeDirection,
                Speed = strikeSpeed,
                LaunchingSquare = launchingSquare,
                Role = hitterRole,
                Player = hitterPlayer,
                Hand = hitterHand,
                Deadline = Time.time + ReturnOrderingGrace,
                Sequence = sequence,
                EffectCenter = effectCenter,
                EffectDirection = effectDirection
            };
            return true;
        }

        if (hitterRole == SquareRole.Spectator)
        {
            hitterRole = GetLocalPlayerRole(launchingSquare);
            if (hitterRole == SquareRole.Spectator &&
                (GameStateManager.Instance == null || GameStateManager.Instance.Players.Count <= 1))
            {
                hitterRole = SquareRole.King;
            }
        }

        bool isReturn = rulesActive && gameManager.CurrentState == FoursquareGameState.Playing;
        if (isReturn)
            launchingSquare = (int)hitterRole - 1;
        int targetMask = isReturn ? gameManager.GetReturnTargetMask() : 15;
        CourtTargetManager.TargetSelection selection;
        bool targetFound = courtTargetManager.TryGetTarget(
            launchingSquare, strikeOrigin, strikeDirection, strikeSpeed, out selection, isReturn, targetMask,
            showFeedback: false);
        if (!targetFound)
            courtTargetManager.ShowTargetFailure(selection.failureReason);
        if (isReturn && !targetFound)
        {
            Debug.LogError($"Cannot guide return shot: {selection.failureReason}", this);
            return false;
        }
        Vector3 launchVelocity = Vector3.zero;
        Vector3 spin = Vector3.zero;
        if (targetFound &&
            !BallPhysicsTuning.TryCalculateGuidedHit(strikeOrigin, selection.position, strikeDirection, strikeSpeed,
                courtTargetManager.MinimumSwingSpeed, courtTargetManager.MaximumSwingSpeed,
                minimumFlightTime, maximumFlightTime, arcApexHeight, Physics.gravity, gravityScale, flightMultiplier,
                isPhysicalHandStrike, out launchVelocity, out spin))
        {
            Debug.LogError("Cannot calculate a ballistic arc; check Rigidbody, gravity, target and flight settings.", this);
            return false;
        }

        bool isServe = rulesActive && gameManager.CurrentState == FoursquareGameState.WaitingToServe;
        if (rulesActive)
        {
            if (isServe)
            {
                if (!isPhysicalHandStrike ||
                    hitterRole != gameManager.ServingRole ||
                    strikeSpeed < minimumHandSpeed)
                {
                    Debug.LogWarning(
                        $"[NetworkBallController] Serve hit rejected: physical={isPhysicalHandStrike}, " +
                        $"hitterRole={hitterRole}, servingRole={gameManager.ServingRole}.",
                        this);
                    return false;
                }

            }
            else if (gameManager.CurrentState != FoursquareGameState.Playing)
            {
                Debug.LogWarning(
                    $"[NetworkBallController] Hit rejected: game state is {gameManager.CurrentState}.",
                    this);
                return false;
            }

            if (authoritativeHitFrames.TryGetValue(hitterRole, out int hitFrame) &&
                hitFrame == Time.frameCount)
            {
                Debug.Log(
                    $"[NetworkBallController] Ignored duplicate hit from {hitterRole} in the same frame.",
                    this);
                return false;
            }

            authoritativeHitFrames[hitterRole] = Time.frameCount;

            if (foursquareBall == null)
                foursquareBall = GetComponent<FoursquareBall>();
            if (foursquareBall == null)
            {
                Debug.LogError(
                    "FoursquareGameManager is active, but the network ball has no FoursquareBall rule tracker.",
                    this);
                return false;
            }

            if (isPhysicalHandStrike)
            {
                pendingHitterPlayer = hitterPlayer;
                pendingHitterRole = hitterRole;
                pendingHitterHand = hitterHand;
            }

            if (isServe)
            {
                if (!gameManager.TryBeginServe(hitterRole))
                {
                    ClearPendingHitter();
                    return false;
                }
            }
            else if (!foursquareBall.RegisterPlayerHit(
                         hitterRole, targetFound ? selection.targetSquare : -1))
            {
                ClearPendingHitter();
                return false;
            }
        }

        if (isPhysicalHandStrike)
        {
            lastHitterPlayer = hitterPlayer;
            lastHitterRole = hitterRole;
            lastHitterHand = hitterHand;
            PlayBallHaptic(lastHitterPlayer, lastHitterHand, isOutHaptic: false);
            if (IsNetworked)
                ShowTriangleHitEffect(effectCenter, effectDirection, hitterPlayer);
            ClearPendingHitter();
        }
        else
        {
            ClearLastHitter();
        }

        if (targetFound)
        {
            LaunchAt(selection.position, strikeOrigin, strikeSpeed, launchVelocity, spin);
            RecordAuthoritativeHit(hitterPlayer, sequence);
            if (isServe && IsNetworked)
                NetworkVisualTransitionRevision++;
            ShowAuthoritativeTarget(selection, strikeSpeed);
            PlayBallHitSound();
            Debug.Log($"[NetworkBallController] Launched toward square {selection.targetSquare}, column {selection.column}, row {selection.row}.", this);
            return true;
        }

        Vector3 wildVelocity = strikeDirection.normalized * strikeSpeed + Vector3.up * 2f;
        LaunchOutOfBounds(wildVelocity);
        courtTargetManager.HideTargetIndicator();
        if (IsNetworked)
        {
            NetworkTargetTimer = default;
            NetworkTargetRevision++;
        }
        RecordAuthoritativeHit(hitterPlayer, sequence);
        if (isServe && IsNetworked)
            NetworkVisualTransitionRevision++;
        PlayBallHitSound();
        Debug.LogWarning($"[NetworkBallController] Strike marked Out of Bounds: {selection.failureReason}. Ball flying off with physics.", this);
        return true;
    }

    private void ProcessPendingReturn()
    {
        if (!pendingReturn.Active)
            return;
        FoursquareGameManager manager = FoursquareGameManager.Instance;
        if (manager == null || manager.CurrentState != FoursquareGameState.Playing)
        {
            SendHitResolution(pendingReturn.Player, pendingReturn.Sequence, false);
            pendingReturn.Active = false;
            return;
        }
        if (!manager.CanReturn(pendingReturn.Role) && Time.time < pendingReturn.Deadline)
            return;

        PendingReturn hit = pendingReturn;
        pendingReturn.Active = false;
        bool accepted = TryLaunchAuthoritative(transform.position, hit.Direction, hit.Speed, hit.LaunchingSquare,
            hit.Role, true, hit.Player, hit.Hand, allowReturnDeferral: false, sequence: hit.Sequence,
            effectCenter: hit.EffectCenter, effectDirection: hit.EffectDirection);
        SendHitResolution(hit.Player, hit.Sequence, accepted);
    }

    private void OnTriggerEnter(Collider other)
    {
        TryHitWithHand(other);
    }

    private void OnTriggerStay(Collider other)
    {
        TryHitWithHand(other);
    }

    private void OnTriggerExit(Collider other)
    {
        BallHandMarker hand = other.GetComponentInParent<BallHandMarker>();
        if (hand != null)
            handsWithTriangleHitEffect.Remove(hand);
        if (hand == preServeGrabHand)
        {
            preServeGrabHand = null;
            hasRequestedPreServePosition = false;
            if (HasGameplayAuthority)
                SetPreServeNudgeActive(false);
            else if (IsNetworked)
                RPC_ReleasePreServeNudge();
        }
    }

    private void TryHitWithHand(Collider other)
    {
        TryHitWithHand(other, other.transform.position, transform.position, false);
    }

    private void TryHitWithHand(Collider other, Vector3 handPosition, Vector3 ballPosition, bool swept)
    {
        BallHandMarker hand = other.GetComponentInParent<BallHandMarker>();
        if (hand == null || !hand.CanDetectHits)
            return;

        FourSquareFusionPlayer handOwner =
            hand.GetComponentInParent<FourSquareFusionPlayer>();
        if (IsNetworked && (handOwner == null || !handOwner.IsLocallyOwned))
            return;
        if (IsNetworked && AreRulesActive() && hand.PlayerRole == SquareRole.Spectator)
            return;

        Vector3 handVel = swept ? hand.SweepVelocity : hand.Velocity;
        if (!BallPhysicsTuning.IsFinite(handVel) || !BallPhysicsTuning.IsFinite(handPosition) ||
            !BallPhysicsTuning.IsFinite(ballPosition) || !BallPhysicsTuning.IsFinite(transform.position))
        {
            Debug.LogWarning("Ignoring a hand hit with invalid tracking data.", hand);
            return;
        }
        float handSpeed = handVel.magnitude;
        Vector3 toBall = ballPosition - handPosition;
        if (!BallPhysicsTuning.IsFinite(toBall))
        {
            Debug.LogWarning("Ignoring a hand hit with an invalid contact offset.", hand);
            return;
        }
        if (swept && Vector3.Dot(handVel, toBall) <= 0f)
            toBall = previousSweepPosition - hand.PreviousPosition;
        float approachSpeed = toBall.sqrMagnitude > 0.0001f
            ? Vector3.Dot(handVel, toBall.normalized)
            : 0f;
        FoursquareGameManager gameManager = FoursquareGameManager.Instance;
        bool waitingToServe = gameManager != null
            && gameManager.CurrentState == FoursquareGameState.WaitingToServe;
        if (waitingToServe && hand.PlayerRole == SquareRole.King
            && handSpeed < minimumHandSpeed)
        {
            float serveNudgeRadius = GetBallRadius();
            if ((hand.transform.position - transform.position).sqrMagnitude <=
                serveNudgeRadius * serveNudgeRadius)
            {
                RequestPreServeNudge(hand);
            }
            return;
        }

        if (handSpeed < minimumHandSpeed || (!swept && approachSpeed < minimumHandApproachSpeed))
            return;

        Vector3 handVelHorizontal = Vector3.ProjectOnPlane(handVel, Vector3.up);
        Vector3 handToBall = Vector3.ProjectOnPlane(toBall, Vector3.up);
        Vector3 contactNormal = other.ClosestPoint(transform.position) - transform.position;
        if (!BallPhysicsTuning.IsFinite(contactNormal) || contactNormal.sqrMagnitude < 0.0001f)
            contactNormal = -toBall;
        if (contactNormal.sqrMagnitude < 0.0001f)
            contactNormal = Vector3.up;
        contactNormal.Normalize();
        Vector3 strikeDirection;
        if (handVelHorizontal.sqrMagnitude > 0.04f)
        {
            strikeDirection = handToBall.sqrMagnitude > 0.001f
                ? (handVelHorizontal.normalized * 0.7f + handToBall.normalized * 0.3f).normalized
                : handVelHorizontal.normalized;
        }
        else
        {
            strikeDirection = handToBall.sqrMagnitude > 0.001f ? handToBall.normalized : Vector3.forward;
        }

        float strikeSpeed = handSpeed;
        if (!BallPhysicsTuning.TryNormalizeStrike(ballPosition, ref strikeDirection, ref strikeSpeed))
        {
            Debug.LogWarning("Ignoring a hand hit with invalid strike data.", hand);
            return;
        }

        if (courtTargetManager == null)
            courtTargetManager = FindFirstObjectByType<CourtTargetManager>();

        int currentSquare = courtTargetManager != null
            ? courtTargetManager.GetSquareFromPosition(transform.position)
            : sourceSquare;

        SquareRole hitterRole = hand.PlayerRole != SquareRole.Spectator
            ? hand.PlayerRole
            : GetLocalPlayerRole(currentSquare);

        if (handHitFrames.ContainsKey(hand) ||
            (lastHandHitTimes.TryGetValue(hand, out float lastHitTime) &&
             Time.time < lastHitTime + HandHitCooldown))
        {
            return;
        }

        handHitFrames[hand] = Time.frameCount;
        lastHandHitTimes[hand] = Time.time;
        EmitTriangleHitEffectForContact(hand, transform.position, -contactNormal);
        Debug.Log(
            $"[NetworkBallController] Intentional hand strike detected: role={hitterRole} (handRole={hand.PlayerRole}), " +
            $"speed={handSpeed:F2} m/s, approach={approachSpeed:F2} m/s, square={currentSquare}.",
            this);

        if (HasGameplayAuthority)
        {
            bool accepted = TryLaunchAuthoritative(
                transform.position, strikeDirection, strikeSpeed, currentSquare, hitterRole,
                isPhysicalHandStrike: true,
                hitterPlayer: handOwner != null ? handOwner.AuthorityPlayer : PlayerRef.None,
                hitterHand: hand.HandSide, effectCenter: transform.position,
                effectDirection: -contactNormal);
            if (!accepted)
            {
                lastHandHitTimes.Remove(hand);
                CancelLocalHitVisual();
            }
        }
        else if (Object != null && Object.IsValid)
        {
            PlayBallHitSound();
            int sequence = StartVisualPrediction(transform.position, strikeDirection, strikeSpeed,
                currentSquare, hitterRole, true);
            pendingLocalHandHits[hand] = new PendingLocalHandHit
            {
                Sequence = sequence,
                Deadline = Time.unscaledTime + PredictionTimeout
            };
            localFeedbackSequence = sequence;
            RPC_RequestHit(
                transform.position, strikeDirection, strikeSpeed, currentSquare, (int)hitterRole,
                isPhysicalHandStrike: true,
                hitterHand: (int)hand.HandSide, sequence: sequence, effectDirection: -contactNormal);
        }
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    public void RPC_RequestHit(
        Vector3 strikeOrigin,
        Vector3 strikeDirection,
        float strikeSpeed,
        int launchingSquare,
        int hitterRole,
        bool isPhysicalHandStrike,
        int hitterHand,
        int sequence,
        Vector3 effectDirection,
        RpcInfo info = default)
    {
        if (!HasGameplayAuthority)
            return;

        if (!IsFinite(strikeOrigin) || !IsFinite(strikeDirection) || !IsFinite(effectDirection) ||
            float.IsNaN(strikeSpeed) || float.IsInfinity(strikeSpeed) || strikeSpeed < 0f)
        {
            Debug.LogWarning("Ignoring ball-hit request with invalid strike data.", this);
            SendHitResolution(info.Source, sequence, false);
            return;
        }

        if (!System.Enum.IsDefined(typeof(SquareRole), hitterRole) ||
            hitterRole == (int)SquareRole.Spectator ||
            !IsPlayerAuthorizedForRole(info.Source, (SquareRole)hitterRole, launchingSquare))
        {
            Debug.LogWarning($"Ignoring ball-hit request with invalid player role {hitterRole}.", this);
            SendHitResolution(info.Source, sequence, false);
            return;
        }

        BallHandSide handSide = (BallHandSide)hitterHand;
        if (isPhysicalHandStrike &&
            (handSide != BallHandSide.Left && handSide != BallHandSide.Right))
        {
            Debug.LogWarning($"Ignoring physical hit with invalid hand side {hitterHand}.", this);
            SendHitResolution(info.Source, sequence, false);
            return;
        }

        if (isPhysicalHandStrike)
        {
            var handKey = (info.Source, handSide);
            if (lastRemoteHandHitTimes.TryGetValue(handKey, out float lastHitTime) &&
                Time.time < lastHitTime + HandHitCooldown)
            {
                SendHitResolution(info.Source, sequence, false);
                return;
            }
            lastRemoteHandHitTimes[handKey] = Time.time;
        }

        bool accepted = TryLaunchAuthoritative(
            strikeOrigin, strikeDirection, strikeSpeed, launchingSquare, (SquareRole)hitterRole,
            isPhysicalHandStrike, info.Source, handSide, sequence: sequence,
            effectCenter: strikeOrigin, effectDirection: effectDirection);
        if (!accepted || !pendingReturn.Active || pendingReturn.Player != info.Source ||
            pendingReturn.Sequence != sequence)
            SendHitResolution(info.Source, sequence, accepted);
    }

    public void NotifyOutOfBoundsHaptic(SquareRole responsibleRole)
    {
        if (!HasGameplayAuthority)
            return;

        PlayerRef hitterPlayer;
        BallHandSide hitterHand;
        if (pendingHitterPlayer.IsValid && pendingHitterRole == responsibleRole)
        {
            hitterPlayer = pendingHitterPlayer;
            hitterHand = pendingHitterHand;
        }

        else if (lastHitterPlayer.IsValid && lastHitterRole == responsibleRole)
        {
            hitterPlayer = lastHitterPlayer;
            hitterHand = lastHitterHand;
        }
        else
        {
            return;
        }

        PlayBallHaptic(hitterPlayer, hitterHand, isOutHaptic: true);
        ClearLastHitter();
        ClearPendingHitter();
    }

    public void NotifyServeFault()
    {
        if (!HasGameplayAuthority)
            return;
        if (IsNetworked)
            RPC_ShowServeFault();
        else
            ShowServeFault();
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_ShowServeFault()
    {
        ShowServeFault();
    }

    private void ShowServeFault()
    {
        GameObject cue = new GameObject("Second Serve Cue");
        cue.transform.position = transform.position + Vector3.up * 0.6f;
        Camera viewer = Camera.main;
        if (viewer != null)
        {
            Vector3 direction = cue.transform.position - viewer.transform.position;
            if (direction.sqrMagnitude > 0.001f)
                cue.transform.rotation = Quaternion.LookRotation(direction, Vector3.up);
        }
        TextMeshPro text = cue.AddComponent<TextMeshPro>();
        text.text = "Fault - 2nd Serve";
        text.fontSize = 3f;
        text.alignment = TextAlignmentOptions.Center;
        text.color = Color.yellow;
        text.rectTransform.sizeDelta = new Vector2(3f, 0.5f);
        Destroy(cue, 2.5f);
    }

    private void PlayBallHaptic(PlayerRef hitterPlayer, BallHandSide hitterHand, bool isOutHaptic)
    {
        if (!hitterPlayer.IsValid ||
            (hitterHand != BallHandSide.Left && hitterHand != BallHandSide.Right))
        {
            return;
        }

        FourSquareFusionPlayer[] players =
            FindObjectsByType<FourSquareFusionPlayer>(FindObjectsSortMode.None);
        foreach (FourSquareFusionPlayer player in players)
        {
            if (player != null && player.AuthorityPlayer == hitterPlayer)
            {
                player.RPC_PlayBallHaptic((int)hitterHand, isOutHaptic);
                return;
            }
        }

        Debug.LogWarning(
            $"Could not find the player for a {(isOutHaptic ? "out" : "hit")} haptic (player {hitterPlayer}).",
            this);
    }

    private void ClearPendingHitter()
    {
        pendingHitterPlayer = PlayerRef.None;
        pendingHitterRole = SquareRole.Spectator;
        pendingHitterHand = BallHandSide.Unknown;
    }

    private void ClearLastHitter()
    {
        lastHitterPlayer = PlayerRef.None;
        lastHitterRole = SquareRole.Spectator;
        lastHitterHand = BallHandSide.Unknown;
    }

    private void EmitTriangleHitEffectForContact(
        BallHandMarker hand,
        Vector3 ballCenter,
        Vector3 impactDirection)
    {
        if (!handsWithTriangleHitEffect.Add(hand))
            return;

        ApplyBallImpactSquash(impactDirection);
        PlayHitTriangleAnimation(ballCenter);
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    private void RPC_PlayTriangleHit(Vector3 ballCenter, Vector3 impactDirection, PlayerRef originator)
    {
        if (!IsFinite(ballCenter) || !IsFinite(impactDirection))
            return;
        if (Runner != null && originator.IsValid && Runner.LocalPlayer == originator)
            return;

        localFeedbackSequence = 0;
        ApplyBallImpactSquash(impactDirection);
        PlayHitTriangleAnimation(ballCenter);
    }

    private void ShowTriangleHitEffect(Vector3 ballCenter, Vector3 impactDirection, PlayerRef originator)
    {
        if (IsNetworked)
            RPC_PlayTriangleHit(ballCenter, impactDirection, originator);
        else
        {
            ApplyBallImpactSquash(impactDirection);
            PlayHitTriangleAnimation(ballCenter);
        }
    }

    private void ApplyBallImpactSquash(Vector3 impactDirection)
    {
        if (ballVisual == null || !hasBallVisualRestPose)
            return;

        if (impactDirection.sqrMagnitude < 0.0001f)
            impactDirection = Vector3.up;

        Vector3 localImpactAxis = transform.InverseTransformDirection(impactDirection.normalized).normalized;
        Vector3 restLocalAxis = ballVisualRestRotation * Vector3.up;
        ballVisual.localRotation =
            Quaternion.FromToRotation(restLocalAxis, localImpactAxis) * ballVisualRestRotation;
        ballVisual.localScale = Vector3.Scale(
            ballVisualRestScale,
            new Vector3(impactPerpendicularScale, impactCompressionScale, impactPerpendicularScale));
        ballVisualImpactStartScale = ballVisual.localScale;
        ballVisualImpactStartRotation = ballVisual.localRotation;
        ballVisualImpactElapsed = 0f;
        isBallVisualDeforming = true;
    }

    private void UpdateBallVisualDeform()
    {
        if (!isBallVisualDeforming || ballVisual == null)
            return;

        ballVisualImpactElapsed += Time.deltaTime;
        float progress = Mathf.Clamp01(ballVisualImpactElapsed / impactDeformDuration);
        float easedProgress = Mathf.SmoothStep(0f, 1f, progress);
        ballVisual.localScale = Vector3.Lerp(
            ballVisualImpactStartScale,
            ballVisualRestScale,
            easedProgress);
        ballVisual.localRotation = Quaternion.Slerp(
            ballVisualImpactStartRotation,
            ballVisualRestRotation,
            easedProgress);

        if (progress >= 1f)
        {
            ballVisual.localScale = ballVisualRestScale;
            ballVisual.localRotation = ballVisualRestRotation;
            isBallVisualDeforming = false;
        }
    }

    private void ResetBallVisualDeform()
    {
        if (ballVisual == null || !hasBallVisualRestPose)
            return;

        ballVisual.localScale = ballVisualRestScale;
        ballVisual.localRotation = ballVisualRestRotation;
        isBallVisualDeforming = false;
    }

    [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
    public void RPC_NotifyGamePhase(int stateValue)
    {
        if (Object != null && Object.IsValid && Object.HasStateAuthority)
        {
            if (System.Enum.IsDefined(typeof(FoursquareGameState), stateValue))
            {
                if (stateValue == (int)FoursquareGameState.RoundOver && NetworkGamePhase != stateValue)
                    NetworkVisualTransitionRevision++;
                NetworkGameStarted = stateValue != (int)FoursquareGameState.WaitingToStart;
                NetworkGamePhase = stateValue;
            }
            return;
        }

        FoursquareGameManager.Instance?.ApplyNetworkState(stateValue);
        if (stateValue == (int)FoursquareGameState.Playing ||
            stateValue == (int)FoursquareGameState.WaitingToServe)
            GameStateManager.Instance?.ApplyNetworkGameState(true);
        else if (stateValue == (int)FoursquareGameState.WaitingToStart)
            GameStateManager.Instance?.ApplyNetworkGameState(false);
    }

    private static bool AreRulesActive()
    {
        return FoursquareGameManager.Instance != null &&
               GameStateManager.Instance != null &&
               GameStateManager.Instance.HasGameStarted &&
               FoursquareGameManager.Instance.CurrentState != FoursquareGameState.WaitingToStart;
    }

    private static bool IsPlayerAuthorizedForRole(PlayerRef source, SquareRole role, int launchingSquare)
    {
        FourSquareFusionPlayer[] players =
            FindObjectsByType<FourSquareFusionPlayer>(FindObjectsSortMode.None);
        foreach (FourSquareFusionPlayer player in players)
        {
            if (player != null && player.PlayerId == source.ToString())
            {
                return player.PlayerRole == role ||
                    (player.PlayerRole == SquareRole.Spectator &&
                     !AreRulesActive() &&
                     role == FoursquareCourt.GetRoleForSquare(launchingSquare));
            }
        }

        return false;
    }

    private static bool IsPlayerAuthorizedForRole(PlayerRef source, SquareRole role)
    {
        FourSquareFusionPlayer[] players =
            FindObjectsByType<FourSquareFusionPlayer>(FindObjectsSortMode.None);
        foreach (FourSquareFusionPlayer player in players)
        {
            if (player != null && player.AuthorityPlayer == source)
                return player.PlayerRole == role;
        }

        return false;
    }

    private static SquareRole GetLocalPlayerRole(int fallbackSquare)
    {
        FourSquareFusionPlayer[] players =
            FindObjectsByType<FourSquareFusionPlayer>(FindObjectsSortMode.None);
        foreach (FourSquareFusionPlayer player in players)
        {
            if (player != null && player.IsLocallyOwned &&
                player.PlayerRole != SquareRole.Spectator)
            {
                return player.PlayerRole;
            }
        }

        return FoursquareCourt.GetRoleForSquare(fallbackSquare);
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    public void RPC_RequestReset()
    {
        if (!HasGameplayAuthority)
            return;

        ResetBall();
    }

    public void LaunchOutOfBounds(Vector3 strikeVelocity)
    {
        if (ballRigidbody == null) return;
        if (!BallPhysicsTuning.IsFinite(strikeVelocity) ||
            float.IsInfinity(strikeVelocity.sqrMagnitude))
        {
            Debug.LogWarning("Cannot launch out of bounds with invalid velocity.", this);
            return;
        }

        EndPreServe();
        ballRigidbody.useGravity = true;
        ballRigidbody.isKinematic = false;
        ballRigidbody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        ballRigidbody.constraints = RigidbodyConstraints.None;
        ballRigidbody.WakeUp();

        ballRigidbody.linearVelocity = CalculateOutOfBoundsVelocity(Vector3.ClampMagnitude(strikeVelocity, 12f));

        Debug.Log(
            $"[BallHitDebug] OUT OF BOUNDS HIT | strikeVelocity={strikeVelocity} | " +
            $"ballVelocityBefore={preCollisionVelocity} | ballVelocityAfter={ballRigidbody.linearVelocity} | " +
            $"HasStateAuthority={HasGameplayAuthority} | HasInputAuthority={(Object != null && Object.IsValid && Object.HasInputAuthority)}", this);
    }

    private Vector3 CalculateOutOfBoundsVelocity(Vector3 impulse)
    {
        float maxSmashSpeed = courtTargetManager != null ? courtTargetManager.MaximumSwingSpeed : 7.5f;
        float minTapSpeed = courtTargetManager != null ? courtTargetManager.MinimumSwingSpeed : 0.8f;
        if (impulse.magnitude > maxSmashSpeed)
        {
            Vector3 smashDir = impulse.normalized;
            if (smashDir.y < 0.2f) smashDir.y = 0.3f;
            return BallPhysicsTuning.LimitWildLaunch(smashDir.normalized * (impulse.magnitude * 1.3f));
        }
        if (impulse.magnitude < minTapSpeed)
        {
            Vector3 weakDir = impulse.sqrMagnitude > 0.01f ? impulse.normalized : Vector3.forward;
            return BallPhysicsTuning.LimitWildLaunch(weakDir * 0.9f + Vector3.up * 0.7f);
        }

        Vector3 wildDir = impulse.normalized;
        if (wildDir.y < 0.3f) wildDir.y = 0.45f;
        return BallPhysicsTuning.LimitWildLaunch(wildDir.normalized * (impulse.magnitude * 1.15f));
    }

    private void LaunchAt(Vector3 target, Vector3 origin, float strikeSpeed, Vector3 launchVelocity,
        Vector3 spin = default)
    {
        if (ballRigidbody == null)
        {
            Debug.LogError("NetworkBallController requires a Rigidbody.", this);
            return;
        }

        EndPreServe();
        ballRigidbody.useGravity = true;
        ballRigidbody.isKinematic = false;
        ballRigidbody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        ballRigidbody.constraints = RigidbodyConstraints.None;

        Vector3 ballVelocityBefore = preCollisionVelocity;
        bool ballKinematicBefore = ballRigidbody.isKinematic;

        ballRigidbody.WakeUp();
        ballRigidbody.linearVelocity = launchVelocity;
        ballRigidbody.angularVelocity = spin;

        Debug.Log(
            $"[BallHitDebug] HAND HIT | handVelocity={strikeSpeed:F2} m/s | " +
            $"ballVelocityBefore={ballVelocityBefore} | calculatedBallVelocity={launchVelocity} | " +
            $"HasStateAuthority={HasGameplayAuthority} | HasInputAuthority={(Object != null && Object.IsValid && Object.HasInputAuthority)} | " +
            $"ballIsKinematicBefore={ballKinematicBefore} | ballVelocityAfter={ballRigidbody.linearVelocity} | " +
            $"targetMethod=CourtTargetManager.ShowTargetIndicator", this);

        Debug.Log($"[NetworkBallController] Launch: origin {origin}, target {target}, speed {strikeSpeed:0.#} m/s, vel {launchVelocity}.", this);
    }

    private void EndPreServe()
    {
        preServeActive = false;
        preServeGrabHand = null;
        hasRequestedPreServePosition = false;
        SetPreServeNudgeActive(false);
        if (serveZoneVisual != null)
            serveZoneVisual.SetActive(false);
        UpdateServeCollisionState();
    }

    private void OnCollisionEnter(Collision collision)
    {
        EvaluateGroundCollision(collision);
        TryPlayBounceSound(collision);
        ApplyGroundBounceElasticity(collision);
    }

    private void OnCollisionStay(Collision collision)
    {
        EvaluateGroundCollision(collision);
    }

    private void OnCollisionExit(Collision collision)
    {
        hasGroundContact = false;
    }

    private void EvaluateGroundCollision(Collision collision)
    {
        for (int i = 0; i < collision.contactCount; i++)
        {
            ContactPoint contact = collision.GetContact(i);
            if (contact.normal.y > 0.5f)
            {
                hasGroundContact = true;
                return;
            }
        }
    }

    private void ApplyGroundBounceElasticity(Collision collision)
    {
        if (!HasGameplayAuthority && IsNetworked)
            return;

        if (ballRigidbody == null || ballRigidbody.isKinematic)
            return;

        bool isGroundContact = false;
        for (int i = 0; i < collision.contactCount; i++)
        {
            ContactPoint contact = collision.GetContact(i);
            if (contact.normal.y > 0.5f)
            {
                isGroundContact = true;
                break;
            }
        }

        if (!isGroundContact)
            return;

        if (IsNetworked && preCollisionVelocity.y < -0.05f)
            NetworkBounceRevision++;
        BallPhysicsTuning.ApplyBounce(ballRigidbody, preCollisionVelocity, bounceRestitution);
    }

    private void TryPlayBounceSound(Collision collision)
    {
        if (ballAudioSource == null || ballBounceClip == null)
            return;

        if (Time.time - lastBounceSoundTime < bounceCooldown)
            return;

        if (collision.relativeVelocity.magnitude < minimumBounceSpeed)
            return;

        lastBounceSoundTime = Time.time;
        ballAudioSource.PlayOneShot(ballBounceClip);
    }

    private void PlayBallHitSound()
    {
        if (ballAudioSource != null && ballHitClip != null)
        {
            ballAudioSource.PlayOneShot(ballHitClip);
        }
    }

    public bool IsOutsidePlayableCourt()
    {
        if (courtTargetManager == null)
            courtTargetManager = FindFirstObjectByType<CourtTargetManager>();

        if (courtTargetManager != null)
            return !courtTargetManager.IsPositionInsideCourt(transform.position);

        return false;
    }

    public float BallRadius => GetBallRadius();
    public Vector3 CurrentVelocity => ballRigidbody != null ? ballRigidbody.linearVelocity : Vector3.zero;

    private float GetBallRadius()
    {
        if (physicalCollider != null)
        {
            float maxScale = Mathf.Max(transform.lossyScale.x, Mathf.Max(transform.lossyScale.y, transform.lossyScale.z));
            return physicalCollider.radius * maxScale;
        }

        return 0.225f;
    }

    private bool CheckIsOnGround()
    {
        if (hasGroundContact)
            return true;

        float radius = GetBallRadius();
        float rayDistance = radius + groundCheckTolerance;

        if (Physics.Raycast(transform.position, Vector3.down, out RaycastHit hit, rayDistance, ~0, QueryTriggerInteraction.Ignore))
        {
            if (hit.collider != null && hit.collider.transform != transform && !hit.collider.transform.IsChildOf(transform))
            {
                return true;
            }
        }

        return false;
    }

    private void UpdateAutomaticRespawn()
    {
        if (ballRigidbody == null)
            return;

        // Condition 1: Ball outside playable four-square court (3-second respawn timer)
        bool isOutsideCourt = IsOutsidePlayableCourt();
        if (isOutsideCourt)
        {
            outOfBoundsTimer += Time.deltaTime;
            if (outOfBoundsTimer >= outOfBoundsRespawnDelay)
            {
                Debug.Log($"[NetworkBallController] Ball outside playable court for {outOfBoundsTimer:0.#}s. Respawning.", this);
                ResetBall();
                return;
            }
        }
        else
        {
            outOfBoundsTimer = 0f;
        }

        // Condition 2: Ball settled stationary on the ground (1-second respawn timer)
        bool isOnGround = CheckIsOnGround();
        bool isNearlyStopped = ballRigidbody.IsSleeping() ||
            (ballRigidbody.linearVelocity.sqrMagnitude < (restLinearSpeedThreshold * restLinearSpeedThreshold)
             && ballRigidbody.angularVelocity.sqrMagnitude < (restAngularSpeedThreshold * restAngularSpeedThreshold));

        if (isOnGround && isNearlyStopped)
        {
            groundSettledTimer += Time.deltaTime;
            if (groundSettledTimer >= groundSettledDuration)
            {
                Debug.Log($"[NetworkBallController] Ball settled on ground for {groundSettledTimer:0.#}s. Respawning.", this);
                ResetBall();
                return;
            }
        }
        else
        {
            groundSettledTimer = 0f;
        }
    }

    private void ConfigureColliders()
    {
        SphereCollider[] colliders = GetComponents<SphereCollider>();
        foreach (SphereCollider col in colliders)
        {
            if (col.isTrigger)
            {
                if (handHitZone == null) handHitZone = col;
            }
            else
            {
                if (physicalCollider == null) physicalCollider = col;
            }
        }

        if (handHitZone != null)
        {
            handHitZone.isTrigger = true;
            handHitZone.radius = handHitRadius;
        }
    }

    private void OnValidate()
    {
        handHitRadius = Mathf.Max(0.01f, handHitRadius);
        minimumHandSpeed = Mathf.Max(0f, minimumHandSpeed);
        minimumHandApproachSpeed = Mathf.Max(0f, minimumHandApproachSpeed);
        preServeNudgeRadius = Mathf.Max(0.1f, preServeNudgeRadius);
        preServeNudgeSpeed = Mathf.Max(0f, preServeNudgeSpeed);
        preServeFloorClearance = Mathf.Max(0f, preServeFloorClearance);
        preServeNudgeRequestInterval = Mathf.Max(0.01f, preServeNudgeRequestInterval);
        serveZoneVisualHeight = Mathf.Max(0f, serveZoneVisualHeight);
        serveZoneIdleRotationSpeed = Mathf.Max(0f, serveZoneIdleRotationSpeed);
        serveZoneNudgeRotationSpeed = Mathf.Max(0f, serveZoneNudgeRotationSpeed);
        serveZoneIdlePulseAmplitude = Mathf.Clamp(serveZoneIdlePulseAmplitude, 0f, 0.1f);
        serveZoneNudgePulseAmplitude = Mathf.Clamp(serveZoneNudgePulseAmplitude, 0f, 0.1f);
        serveZoneIdlePulseFrequency = Mathf.Max(0f, serveZoneIdlePulseFrequency);
        serveZoneNudgePulseFrequency = Mathf.Max(0f, serveZoneNudgePulseFrequency);
        arcApexHeight = Mathf.Max(0.1f, arcApexHeight);
        minimumFlightTime = Mathf.Max(0.05f, minimumFlightTime);
        maximumFlightTime = Mathf.Max(minimumFlightTime, maximumFlightTime);
        ConfigureColliders();
    }
}
