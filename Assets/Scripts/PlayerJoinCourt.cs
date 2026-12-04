using System.Collections.Generic;
using System.Linq;
using Fusion;
using TMPro;
using Unity.XR.CoreUtils;
using UnityEngine;

#if UNITY_EDITOR
using UnityEditor;
#endif

[DisallowMultipleComponent]
public sealed class PlayerJoinCourt : MonoBehaviour
{
    [Header("Court Setup")]
    [Tooltip("Index 0 is Square 1 and index 3 is Square 4.")]
    [SerializeField] private Transform[] squareSpawnPoints;
    [Tooltip("BoxCollider covering the playable court area.")]
    [SerializeField] private BoxCollider courtBounds;

    [Header("Start Rules")]
    [SerializeField, Min(1)] private int minimumPlayersToStart = 1;
    [SerializeField, Min(0f)] private float leaderboardHeightOffset = 2f;

    [Header("Leaderboard Style")]
    [SerializeField] private TMP_FontAsset leaderboardTitleFont;
    [SerializeField] private Material leaderboardTitleMaterial;
    [SerializeField] private TMP_FontAsset leaderboardBodyFont;
    [SerializeField] private Material leaderboardBodyMaterial;
    [SerializeField] private TMP_FontAsset leaderboardEmphasisFont;
    [SerializeField] private Material leaderboardEmphasisMaterial;
    [SerializeField] private Sprite leaderboardPanelSprite;
    [SerializeField] private Sprite leaderboardPanelOutlineSprite;

    private const float PlayerSpawnTolerance = 1f;
    private static readonly List<PlayerJoinCourt> activeCourts = new List<PlayerJoinCourt>();
    private CourtLeaderboardBillboard leaderboardBillboard;
    private bool boundaryWarningLogged;

    public static bool CanStartGame
    {
        get
        {
            int minimumPlayers = activeCourts.Count > 0
                ? Mathf.Max(1, activeCourts[0].minimumPlayersToStart)
                : 1;
            return ConnectedPlayerCount >= minimumPlayers
                && GameStateManager.Instance != null
                && !GameStateManager.Instance.HasGameStarted;
        }
    }

    public static int ConnectedPlayerCount => GetPlayerCount();

    private void Awake()
    {
        leaderboardBillboard = gameObject.AddComponent<CourtLeaderboardBillboard>();
        leaderboardBillboard.Initialize(
            courtBounds,
            squareSpawnPoints,
            leaderboardHeightOffset,
            leaderboardTitleFont,
            leaderboardTitleMaterial,
            leaderboardBodyFont,
            leaderboardBodyMaterial,
            leaderboardEmphasisFont,
            leaderboardEmphasisMaterial,
            leaderboardPanelSprite,
            leaderboardPanelOutlineSprite);
    }

    private void OnEnable()
    {
        if (!activeCourts.Contains(this))
            activeCourts.Add(this);
    }

    private void OnDisable()
    {
        activeCourts.Remove(this);
    }

#if UNITY_EDITOR
    private void OnDrawGizmos()
    {
        if (Application.isPlaying)
            return;

        Transform boardAnchor = CourtLeaderboardBillboard.GetBoardAnchor(transform, courtBounds);
        CourtLeaderboardBillboard.GetBoardPose(
            boardAnchor,
            courtBounds,
            squareSpawnPoints,
            leaderboardHeightOffset,
            out Vector3 position,
            out Quaternion rotation);

        Vector3 right = rotation * Vector3.right * (CourtLeaderboardBillboard.WorldWidth * 0.5f);
        Vector3 up = rotation * Vector3.up * (CourtLeaderboardBillboard.WorldHeight * 0.5f);
        Vector3[] corners =
        {
            position - right - up,
            position - right + up,
            position + right + up,
            position + right - up
        };
        Handles.color = new Color(0.2f, 0.75f, 1f, 0.75f);
        Handles.DrawAAPolyLine(3f, corners[0], corners[1], corners[2], corners[3], corners[0]);
    }
#endif

    public static bool IsBallOutsideCourt(Vector3 worldPosition)
    {
        foreach (PlayerJoinCourt court in activeCourts)
        {
            if (court == null || court.courtBounds == null)
                continue;

            Transform boundsTransform = court.courtBounds.transform;
            Vector3 localPosition = boundsTransform.InverseTransformPoint(worldPosition);
            Vector3 halfSize = court.courtBounds.size * 0.5f;
            Vector3 center = court.courtBounds.center;
            bool outside = localPosition.x < center.x - halfSize.x
                || localPosition.x > center.x + halfSize.x
                || localPosition.z < center.z - halfSize.z
                || localPosition.z > center.z + halfSize.z;
            if (outside)
            {
                Debug.LogWarning(
                    $"[FourSquare] Ball left court '{court.name}': world={worldPosition}, local={localPosition}.",
                    court);
            }

            return outside;
        }

        return false;
    }

    public static bool TryGetKingBallSpawnPose(out Vector3 position, out Quaternion rotation)
    {
        FoursquareCourt court = FoursquareCourt.Instance;
        if (court != null)
            return court.TryGetKingServePose(out position, out rotation);

        position = default;
        rotation = Quaternion.identity;
        return false;
    }

    public static void MoveJoinedPlayerToRole(XROrigin xrOrigin, SquareRole role)
    {
        if (xrOrigin == null || role == SquareRole.Spectator)
            return;

        int spawnIndex = GetSpawnIndex(role);
        PlayerJoinCourt court = activeCourts.Find(activeCourt =>
            activeCourt != null
            && activeCourt.squareSpawnPoints != null
            && spawnIndex >= 0
            && spawnIndex < activeCourt.squareSpawnPoints.Length
            && activeCourt.squareSpawnPoints[spawnIndex] != null);
        if (court == null)
        {
            Debug.LogError($"No court spawn point is available for the {role} role.", xrOrigin);
            return;
        }

        Transform spawnPoint = court.squareSpawnPoints[spawnIndex];
        if ((xrOrigin.transform.position - spawnPoint.position).sqrMagnitude >
            PlayerSpawnTolerance * PlayerSpawnTolerance)
        {
            TeleportPlayer(xrOrigin, spawnPoint, court.courtBounds);
        }
    }

    public static void TeleportJoinedPlayersToAssignedRoles()
    {
        FourSquareFusionPlayer[] players =
            FindObjectsByType<FourSquareFusionPlayer>(FindObjectsSortMode.None);
        foreach (FourSquareFusionPlayer player in players)
        {
            if (player == null || !player.IsLocallyOwned ||
                player.PlayerRole == SquareRole.Spectator)
            {
                continue;
            }

            XROrigin origin = player.GetComponent<XROrigin>();
            if (origin != null)
                MoveJoinedPlayerToRole(origin, player.PlayerRole);
        }
    }

    public static bool ArePlayersAtAssignedSquares(
        FourSquareFusionPlayer[] players,
        out int playersNotAtSquare)
    {
        playersNotAtSquare = 0;
        int rankedPlayers = 0;
        foreach (FourSquareFusionPlayer player in players)
        {
            if (player == null || player.PlayerRole == SquareRole.Spectator)
                continue;

            rankedPlayers++;
            int spawnIndex = GetSpawnIndex(player.PlayerRole);
            bool atAssignedSquare = false;
            foreach (PlayerJoinCourt court in activeCourts)
            {
                if (court == null || court.squareSpawnPoints == null
                    || spawnIndex < 0
                    || spawnIndex >= court.squareSpawnPoints.Length
                    || court.squareSpawnPoints[spawnIndex] == null)
                {
                    continue;
                }

                Vector3 target = court.squareSpawnPoints[spawnIndex].position;
                Vector3 playerPosition = player.NetworkRootPosition;
                Vector2 horizontalOffset = new Vector2(
                    playerPosition.x - target.x,
                    playerPosition.z - target.z);
                if (horizontalOffset.sqrMagnitude <= PlayerSpawnTolerance * PlayerSpawnTolerance
                    && Mathf.Abs(playerPosition.y - target.y) <= PlayerSpawnTolerance)
                {
                    atAssignedSquare = true;
                    break;
                }
            }

            if (!atAssignedSquare)
                playersNotAtSquare++;
        }

        return rankedPlayers > 0 && playersNotAtSquare == 0;
    }

    private static int GetPlayerCount()
    {
        NetworkRunner runner = MultiplayerRoomManager.Instance != null
            ? MultiplayerRoomManager.Instance.Runner
            : null;
        if ((runner == null || !runner.IsRunning) && FourSquareFusionSession.Instance != null)
            runner = FourSquareFusionSession.Instance.Runner;

        if (runner != null && runner.IsRunning)
            return runner.ActivePlayers.Count();

        return FindObjectsByType<XROrigin>(FindObjectsSortMode.None).Length;
    }

    private static int GetSpawnIndex(SquareRole role)
    {
        return (int)role - (int)SquareRole.Peasant;
    }

    private static void TeleportPlayer(
        XROrigin xrOrigin,
        Transform targetSpawn,
        BoxCollider courtBounds)
    {
        Vector3 facingDirection = courtBounds != null
            ? courtBounds.bounds.center - targetSpawn.position
            : targetSpawn.forward;
        facingDirection.y = 0f;
        if (facingDirection.sqrMagnitude < 0.0001f)
        {
            facingDirection = targetSpawn.forward;
            facingDirection.y = 0f;
        }

        Quaternion targetRotation = facingDirection.sqrMagnitude >= 0.0001f
            ? Quaternion.LookRotation(facingDirection.normalized, Vector3.up)
            : targetSpawn.rotation;

        FourSquareFusionPlayer networkPlayer =
            xrOrigin.GetComponent<FourSquareFusionPlayer>();
        if (networkPlayer != null && networkPlayer.IsLocallyOwned)
        {
            networkPlayer.TeleportLocalRig(targetSpawn.position, targetRotation);
            return;
        }

        CharacterController characterController =
            xrOrigin.GetComponent<CharacterController>();
        bool wasEnabled = characterController != null && characterController.enabled;
        try
        {
            if (characterController != null)
                characterController.enabled = false;
            xrOrigin.transform.SetPositionAndRotation(targetSpawn.position, targetRotation);
            Physics.SyncTransforms();
        }
        finally
        {
            if (characterController != null)
                characterController.enabled = wasEnabled;
        }
    }

    private void LateUpdate()
    {
        if (activeCourts.Count == 0 || activeCourts[0] != this ||
            GameStateManager.Instance == null || !GameStateManager.Instance.HasGameStarted)
        {
            return;
        }

        FourSquareFusionPlayer[] players =
            FindObjectsByType<FourSquareFusionPlayer>(FindObjectsSortMode.None);
        foreach (FourSquareFusionPlayer player in players)
        {
            if (player == null || !player.IsLocallyOwned ||
                player.PlayerRole == SquareRole.Spectator)
            {
                continue;
            }

            int spawnIndex = GetSpawnIndex(player.PlayerRole);
            if (squareSpawnPoints == null || spawnIndex < 0 ||
                spawnIndex >= squareSpawnPoints.Length ||
                squareSpawnPoints[spawnIndex] == null)
            {
                continue;
            }

            XROrigin origin = player.GetComponent<XROrigin>();
            if (origin != null)
                ClampPlayerToSquare(origin, squareSpawnPoints[spawnIndex]);
        }
    }

    private void ClampPlayerToSquare(XROrigin xrOrigin, Transform squareSpawnPoint)
    {
        if (courtBounds == null || squareSpawnPoint == null)
            return;

        Transform boundsTransform = courtBounds.transform;
        Vector3 localSpawnPosition = boundsTransform.InverseTransformPoint(squareSpawnPoint.position);
        Vector3 halfSize = courtBounds.size * 0.5f;
        CharacterController characterController = xrOrigin.GetComponent<CharacterController>();
        if (characterController == null || xrOrigin.Camera == null)
        {
            if (!boundaryWarningLogged)
            {
                Debug.LogError("Cannot constrain the court player without a CharacterController and XR camera.", xrOrigin);
                boundaryWarningLogged = true;
            }
            return;
        }

        Vector3 scale = boundsTransform.lossyScale;
        if (Mathf.Abs(scale.x) < 0.0001f || Mathf.Abs(scale.z) < 0.0001f)
        {
            if (!boundaryWarningLogged)
            {
                Debug.LogError("Cannot constrain the court player with zero-sized court bounds.", courtBounds);
                boundaryWarningLogged = true;
            }
            return;
        }
        float radius = characterController.radius * Mathf.Max(
            Mathf.Abs(xrOrigin.transform.lossyScale.x), Mathf.Abs(xrOrigin.transform.lossyScale.z));
        float insetX = radius / Mathf.Abs(scale.x);
        float insetZ = radius / Mathf.Abs(scale.z);

        bool soloPractice = FoursquareGameManager.Instance != null &&
            FoursquareGameManager.Instance.IsSoloPractice;
        float minX = soloPractice || localSpawnPosition.x < courtBounds.center.x
            ? courtBounds.center.x - halfSize.x
            : courtBounds.center.x;
        float maxX = !soloPractice && localSpawnPosition.x < courtBounds.center.x
            ? courtBounds.center.x
            : courtBounds.center.x + halfSize.x;
        float minZ = soloPractice || localSpawnPosition.z < courtBounds.center.z
            ? courtBounds.center.z - halfSize.z
            : courtBounds.center.z;
        float maxZ = !soloPractice && localSpawnPosition.z < courtBounds.center.z
            ? courtBounds.center.z
            : courtBounds.center.z + halfSize.z;

        Vector3 headInOrigin = xrOrigin.transform.InverseTransformPoint(xrOrigin.Camera.transform.position);
        Vector3 center = characterController.center;
        if (!Mathf.Approximately(center.x, headInOrigin.x) || !Mathf.Approximately(center.z, headInOrigin.z))
        {
            center.x = headInOrigin.x;
            center.z = headInOrigin.z;
            characterController.center = center;
        }

        Vector3 cameraPosition = boundsTransform.InverseTransformPoint(xrOrigin.Camera.transform.position);
        Vector3 controllerPosition = boundsTransform.InverseTransformPoint(
            xrOrigin.transform.TransformPoint(characterController.center));
        float minCorrectionX = minX + insetX - Mathf.Min(cameraPosition.x, controllerPosition.x);
        float maxCorrectionX = maxX - insetX - Mathf.Max(cameraPosition.x, controllerPosition.x);
        float minCorrectionZ = minZ + insetZ - Mathf.Min(cameraPosition.z, controllerPosition.z);
        float maxCorrectionZ = maxZ - insetZ - Mathf.Max(cameraPosition.z, controllerPosition.z);
        if (minCorrectionX > maxCorrectionX || minCorrectionZ > maxCorrectionZ)
        {
            if (!boundaryWarningLogged)
            {
                Debug.LogError("The tracked player and controller cannot both fit inside the assigned square.", xrOrigin);
                boundaryWarningLogged = true;
            }
            return;
        }

        Vector3 localCorrection = new Vector3(
            Mathf.Clamp(0f, minCorrectionX, maxCorrectionX),
            0f,
            Mathf.Clamp(0f, minCorrectionZ, maxCorrectionZ));
        if (localCorrection.sqrMagnitude < 0.00000001f)
            return;

        Vector3 worldCorrection = boundsTransform.TransformVector(localCorrection);
        worldCorrection.y = 0f;
        xrOrigin.transform.position += worldCorrection;
    }
}
