using UnityEngine;
using Unity.XR.CoreUtils;
using System;

[DisallowMultipleComponent]
public sealed class FoursquareCourt : MonoBehaviour
{
    public const int SquareCount = 4;

    public static FoursquareCourt Instance { get; private set; }

    [Header("Court Geometry")]
    [SerializeField] private BoxCollider courtBounds;
    [Tooltip("Ordered Square 1 through Square 4. Square 4 is the King's square.")]
    [SerializeField] private Transform[] squareSpawnPoints = new Transform[SquareCount];
    [SerializeField, Min(0f)] private float kingServeForwardOffset = 0.4375f;
    [SerializeField, Min(0.1f)] private float kingServeHeightOffset = 1.15f;
    [SerializeField, Min(0f)] private float kingServeBoundaryInset = 0.4375f;
    [Tooltip("Half-width of the interior lines in metres, including a small contact tolerance.")]
    [SerializeField, Min(0f)] private float insideLineTolerance = 0.05f;
    [Tooltip("Extra distance outside the outer edge that still counts as in, in metres.")]
    [SerializeField, Min(0f)] private float perimeterTolerance = 0.0625f;

    [Header("Square Ball Colors")]
    [Tooltip("Fallback colors ordered by the scene's Square 1 through Square 4 IDs.")]
    [SerializeField] private Color[] squareColors =
    {
        new Color(0.20f, 0.55f, 1.00f),
        new Color(1.00f, 0.78f, 0.18f),
        new Color(1.00f, 0.28f, 0.24f),
        new Color(0.30f, 0.85f, 0.38f)
    };
    [Tooltip("Optional floor renderers ordered Square 1 through Square 4.")]
    [SerializeField] private Renderer[] squareRenderers = new Renderer[SquareCount];
    [SerializeField] private bool useFloorMaterialColors = true;

    [Header("Unoccupied Squares")]
    [SerializeField] private Color unoccupiedColor = new Color(0.22f, 0.22f, 0.22f, 1f);

    public event Action OnBallOutOfBounds;

    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private readonly MaterialPropertyBlock[] originalSquareBlocks = new MaterialPropertyBlock[SquareCount];
    private readonly bool[] squareGrayed = new bool[SquareCount];
    private MaterialPropertyBlock grayBlock;
    private GameStateManager subscribedState;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Debug.LogError("A second FoursquareCourt was found; destroying the duplicate.", this);
            Destroy(this);
            return;
        }

        Instance = this;
        ResolveReferences();
    }

    private void OnEnable()
    {
        BindOccupancyState();
    }

    private void Update()
    {
        if (!ReferenceEquals(subscribedState, GameStateManager.Instance))
            BindOccupancyState();
    }

    private void OnDisable()
    {
        if (subscribedState != null)
            subscribedState.OnSquareOccupancyChanged -= RefreshOccupancyColors;
        subscribedState = null;
        for (int i = 0; i < SquareCount; i++)
            RestoreSquareColor(i);
    }

    private void BindOccupancyState()
    {
        if (subscribedState != null)
            subscribedState.OnSquareOccupancyChanged -= RefreshOccupancyColors;
        subscribedState = GameStateManager.Instance;
        if (subscribedState != null)
            subscribedState.OnSquareOccupancyChanged += RefreshOccupancyColors;
        RefreshOccupancyColors();
    }

    private void RefreshOccupancyColors()
    {
        if (squareRenderers == null)
            return;

        int occupiedMask = subscribedState != null ? subscribedState.OccupiedSquareMask : 0;
        for (int i = 0; i < SquareCount && i < squareRenderers.Length; i++)
        {
            Renderer floorRenderer = squareRenderers[i];
            bool gray = (occupiedMask & (1 << i)) == 0;
            if (floorRenderer == null || squareGrayed[i] == gray)
                continue;

            if (!gray)
            {
                RestoreSquareColor(i);
                continue;
            }

            if (originalSquareBlocks[i] == null)
                originalSquareBlocks[i] = new MaterialPropertyBlock();
            floorRenderer.GetPropertyBlock(originalSquareBlocks[i]);
            if (grayBlock == null)
                grayBlock = new MaterialPropertyBlock();
            floorRenderer.GetPropertyBlock(grayBlock);
            grayBlock.SetColor(BaseColorId, unoccupiedColor);
            grayBlock.SetColor(ColorId, unoccupiedColor);
            floorRenderer.SetPropertyBlock(grayBlock);
            squareGrayed[i] = true;
        }
    }

    private void RestoreSquareColor(int squareIndex)
    {
        if (!squareGrayed[squareIndex] || squareRenderers == null ||
            squareIndex >= squareRenderers.Length)
            return;

        Renderer floorRenderer = squareRenderers[squareIndex];
        if (floorRenderer != null)
        {
            MaterialPropertyBlock original = originalSquareBlocks[squareIndex];
            floorRenderer.SetPropertyBlock(original == null || original.isEmpty ? null : original);
        }
        squareGrayed[squareIndex] = false;
    }

    private void OnDestroy()
    {
        if (Instance == this)
            Instance = null;
    }

    public bool TryGetSquareIndex(Vector3 worldPosition, out int squareIndex)
    {
        squareIndex = -1;
        if (courtBounds == null)
        {
            Debug.LogError("FoursquareCourt requires a court bounds BoxCollider.", this);
            return false;
        }

        Vector3 localPosition = courtBounds.transform.InverseTransformPoint(worldPosition);
        Vector3 center = courtBounds.center;
        Vector3 halfSize = courtBounds.size * 0.5f;
        if (localPosition.x < center.x - halfSize.x || localPosition.x > center.x + halfSize.x ||
            localPosition.z < center.z - halfSize.z || localPosition.z > center.z + halfSize.z)
        {
            return false;
        }

        bool isEast = localPosition.x >= center.x;
        bool isNorth = localPosition.z >= center.z;
        // King is northwest, Queen northeast, Jack southwest, and Peasant southeast.
        squareIndex = isEast
            ? (isNorth ? 2 : 0)
            : (isNorth ? 3 : 1);
        return true;
    }

    public bool TryClassifyLanding(Vector3 worldPosition, out int squareIndex, out bool insideLine)
    {
        squareIndex = -1;
        insideLine = false;
        if (courtBounds == null)
        {
            Debug.LogError("FoursquareCourt requires a court bounds BoxCollider.", this);
            return false;
        }

        Vector3 local = courtBounds.transform.InverseTransformPoint(worldPosition) - courtBounds.center;
        Vector3 scale = courtBounds.transform.lossyScale;
        float x = local.x * Mathf.Abs(scale.x);
        float z = local.z * Mathf.Abs(scale.z);
        float halfX = courtBounds.size.x * Mathf.Abs(scale.x) * 0.5f;
        float halfZ = courtBounds.size.z * Mathf.Abs(scale.z) * 0.5f;
        if (Mathf.Abs(x) > halfX + perimeterTolerance || Mathf.Abs(z) > halfZ + perimeterTolerance)
            return false;

        insideLine = Mathf.Abs(x) <= insideLineTolerance || Mathf.Abs(z) <= insideLineTolerance;
        bool east = local.x >= 0f;
        bool north = local.z >= 0f;
        squareIndex = east ? (north ? 2 : 0) : (north ? 3 : 1);
        return true;
    }

    public float FloorHeight => courtBounds != null
        ? courtBounds.bounds.center.y
        : transform.position.y;

    public static SquareRole GetRoleForSquare(int squareIndex)
    {
        return squareIndex >= 0 && squareIndex < SquareCount
            ? (SquareRole)(squareIndex + 1)
            : SquareRole.Spectator;
    }

    public Transform GetSpawnPoint(SquareRole role)
    {
        int index = (int)role - (int)SquareRole.Peasant;
        if (squareSpawnPoints == null || index < 0 || index >= squareSpawnPoints.Length)
            return null;

        return squareSpawnPoints[index];
    }

    public bool TryGetSquareColor(int squareIndex, out Color color)
    {
        color = Color.white;
        if (squareIndex < 0 || squareIndex >= SquareCount)
            return false;

        if (useFloorMaterialColors &&
            squareRenderers != null &&
            squareIndex < squareRenderers.Length &&
            TryGetRendererColor(squareRenderers[squareIndex], out color))
        {
            return true;
        }

        if (squareColors != null && squareIndex < squareColors.Length)
        {
            color = squareColors[squareIndex];
            return true;
        }

        return false;
    }

    public bool TryGetKingServePose(out Vector3 position, out Quaternion rotation)
    {
        Transform kingSpawnPoint = GetSpawnPoint(SquareRole.King);
        if (kingSpawnPoint == null)
        {
            Debug.LogError("FoursquareCourt requires the King square spawn point to anchor serves.", this);
            position = default;
            rotation = Quaternion.identity;
            return false;
        }

        Vector3 courtCenter = courtBounds != null
            ? courtBounds.bounds.center
            : transform.position;
        Vector3 kingSquareCenter = kingSpawnPoint.position;
        Vector3 toCourtCenter = courtCenter - kingSquareCenter;
        toCourtCenter.y = 0f;
        if (toCourtCenter.sqrMagnitude < 0.0001f)
        {
            toCourtCenter = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
            if (toCourtCenter.sqrMagnitude < 0.0001f)
                toCourtCenter = Vector3.forward;
        }
        toCourtCenter.Normalize();

        position = kingSquareCenter
            + toCourtCenter * kingServeForwardOffset
            + Vector3.up * kingServeHeightOffset;
        rotation = Quaternion.LookRotation(toCourtCenter, Vector3.up);

        ClampServePositionToKingSquare(ref position);
        return true;
    }

    public float GetKingSquareFloorHeight()
    {
        Transform kingSpawnPoint = GetSpawnPoint(SquareRole.King);
        return kingSpawnPoint != null ? kingSpawnPoint.position.y : transform.position.y;
    }

    private void ClampServePositionToKingSquare(ref Vector3 position)
    {
        Transform kingSpawnPoint = GetSpawnPoint(SquareRole.King);
        if (courtBounds == null || kingSpawnPoint == null)
            return;

        Vector3 localPosition = courtBounds.transform.InverseTransformPoint(position);
        Vector3 kingLocalPosition = courtBounds.transform.InverseTransformPoint(kingSpawnPoint.position);
        Vector3 center = courtBounds.center;
        Vector3 halfSize = courtBounds.size * 0.5f;
        Vector3 boundsScale = courtBounds.transform.lossyScale;
        float insetX = Mathf.Min(
            kingServeBoundaryInset / Mathf.Max(0.0001f, Mathf.Abs(boundsScale.x)),
            halfSize.x * 0.45f);
        float insetZ = Mathf.Min(
            kingServeBoundaryInset / Mathf.Max(0.0001f, Mathf.Abs(boundsScale.z)),
            halfSize.z * 0.45f);
        bool kingSquareIsEast = kingLocalPosition.x >= center.x;
        bool kingSquareIsNorth = kingLocalPosition.z >= center.z;

        localPosition.x = Mathf.Clamp(
            localPosition.x,
            kingSquareIsEast ? center.x + insetX : center.x - halfSize.x + insetX,
            kingSquareIsEast ? center.x + halfSize.x - insetX : center.x - insetX);
        localPosition.z = Mathf.Clamp(
            localPosition.z,
            kingSquareIsNorth ? center.z + insetZ : center.z - halfSize.z + insetZ,
            kingSquareIsNorth ? center.z + halfSize.z - insetZ : center.z - insetZ);
        position = courtBounds.transform.TransformPoint(localPosition);
    }

    public void TeleportAllPlayersToAssignedQuadrants()
    {
        PlayerJoinCourt.TeleportJoinedPlayersToAssignedRoles();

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
                PlayerJoinCourt.MoveJoinedPlayerToRole(origin, player.PlayerRole);
        }
    }

    private void OnTriggerExit(Collider other)
    {
        FoursquareBall departingBall = other.GetComponentInParent<FoursquareBall>();
        if (departingBall == null || courtBounds == null)
            return;

        if (TryGetSquareIndex(departingBall.transform.position, out _))
            return;

        OnBallOutOfBounds?.Invoke();
    }

    private void ResolveReferences()
    {
        if (courtBounds == null)
            courtBounds = GetComponent<BoxCollider>();

        if (squareRenderers == null)
            squareRenderers = new Renderer[SquareCount];
        if (squareRenderers.Length != SquareCount)
            System.Array.Resize(ref squareRenderers, SquareCount);

        CourtSquare[] courtSquares =
            FindObjectsByType<CourtSquare>(FindObjectsSortMode.None);
        foreach (CourtSquare square in courtSquares)
        {
            int squareIndex = square.squareID - 1;
            if (squareIndex < 0 ||
                squareIndex >= SquareCount ||
                squareRenderers[squareIndex] != null)
            {
                continue;
            }

            squareRenderers[squareIndex] = square.GetComponentInChildren<Renderer>(true);
        }
    }

    private static bool TryGetRendererColor(Renderer floorRenderer, out Color color)
    {
        color = Color.white;
        if (floorRenderer == null)
            return false;

        Material material = floorRenderer.sharedMaterial;
        if (material == null)
            return false;

        if (material.HasProperty("_BaseColor"))
        {
            color = material.GetColor("_BaseColor");
            return true;
        }

        if (material.HasProperty("_Color"))
        {
            color = material.GetColor("_Color");
            return true;
        }

        return false;
    }

    private void OnValidate()
    {
        if (squareSpawnPoints == null || squareSpawnPoints.Length != SquareCount)
            System.Array.Resize(ref squareSpawnPoints, SquareCount);
        if (squareColors == null || squareColors.Length != SquareCount)
            System.Array.Resize(ref squareColors, SquareCount);
        if (squareRenderers == null || squareRenderers.Length != SquareCount)
            System.Array.Resize(ref squareRenderers, SquareCount);
    }
}
