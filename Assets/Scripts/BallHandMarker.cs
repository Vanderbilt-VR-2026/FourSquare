using System.Collections.Generic;
using UnityEngine;
using Unity.XR.CoreUtils;

public enum BallHandSide
{
    Unknown,
    Left,
    Right
}

[DefaultExecutionOrder(10001)]
public class BallHandMarker : MonoBehaviour
{
    private static readonly List<BallHandMarker> activeHands = new List<BallHandMarker>();
    [SerializeField] private float handColliderRadius = 0.08f;
    [SerializeField, Min(0.01f)] private float visualCubeSize = 0.12f;
    [SerializeField] private GameObject handVisualPrefab;
    [SerializeField] private Material visualMaterial;
    [SerializeField] private SquareRole playerRole = SquareRole.Spectator;
    [SerializeField, Min(1f)] private float maximumTrackingSpeed = 8f;

    public SquareRole PlayerRole => playerRole;
    public BallHandSide HandSide { get; private set; }
    public Vector3 Velocity { get; private set; }
    public Vector3 SweepVelocity { get; private set; }
    public static IReadOnlyList<BallHandMarker> ActiveHands => activeHands;
    public Collider HitCollider => handCollider;
    public bool CanDetectHits => trackingActive && handCollider != null && handCollider.enabled;
    public Vector3 PreviousPosition { get; private set; }
    public Vector3 SamplePosition { get; private set; }
    public float HitRadius
    {
        get
        {
            Vector3 scale = transform.lossyScale;
            float maxScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
            return (handCollider != null ? handCollider.radius : handColliderRadius) * maxScale;
        }
    }

    public void SetHandSide(BallHandSide side)
    {
        HandSide = side;
    }

    private Vector3 lastUpdatePosition;
    private float lastUpdateTime;
    private int lastSampleFrame = -1;
    private readonly Vector3[] recentVelocities = new Vector3[4];
    private int velocityIndex;
    private int velocitySampleCount;
    private Renderer[] visualRenderers;
    private SphereCollider handCollider;
    private bool visualVisible = false;
    private bool trackingActive = true;
    private bool hasValidVisual;
    private bool invalidTrackingSample;

    public void SetPlayerRole(SquareRole role)
    {
        playerRole = role;
    }

    private void Awake()
    {
        XROrigin origin = GetComponentInParent<XROrigin>();
        if (origin != null && origin.GetComponent<FourSquareFusionPlayer>() == null &&
            origin.GetComponent<BallPlayerCollisionFilter>() == null)
            origin.gameObject.AddComponent<BallPlayerCollisionFilter>();
        CreateHandVisual();

        handCollider = GetComponent<SphereCollider>();
        if (handCollider == null)
        {
            handCollider = gameObject.AddComponent<SphereCollider>();
        }

        handCollider.isTrigger = true;
        handCollider.radius = handColliderRadius;

        Rigidbody handBody = GetComponent<Rigidbody>();
        if (handBody == null)
        {
            handBody = gameObject.AddComponent<Rigidbody>();
        }

        handBody.isKinematic = true;
        handBody.useGravity = false;
        lastUpdatePosition = transform.position;
        lastUpdateTime = Time.time;
        PreviousPosition = SamplePosition = transform.position;
    }

    private void OnEnable()
    {
        if (!activeHands.Contains(this))
            activeHands.Add(this);
    }

    private void OnDisable()
    {
        activeHands.Remove(this);
    }

    public bool IntersectsSweep(Vector3 ballFrom, Vector3 ballTo, float ballRadius,
        out Vector3 handContact, out Vector3 ballContact)
    {
        SampleTracking();
        Vector3 relativeStart = PreviousPosition - ballFrom;
        Vector3 relativeDelta = (SamplePosition - PreviousPosition) - (ballTo - ballFrom);
        float denominator = relativeDelta.sqrMagnitude;
        float t = denominator > 0.000001f
            ? Mathf.Clamp01(-Vector3.Dot(relativeStart, relativeDelta) / denominator)
            : 0f;
        handContact = Vector3.Lerp(PreviousPosition, SamplePosition, t);
        ballContact = Vector3.Lerp(ballFrom, ballTo, t);
        float radius = ballRadius + HitRadius;
        return CanDetectHits && (handContact - ballContact).sqrMagnitude <= radius * radius;
    }

    private void CreateHandVisual()
    {
        if (handVisualPrefab != null)
        {
            Renderer[] previousRenderers = GetComponentsInChildren<Renderer>(true);
            foreach (Renderer existingRenderer in previousRenderers)
            {
                if (existingRenderer.transform != transform)
                    existingRenderer.gameObject.SetActive(false);
            }

            GameObject handVisual = Instantiate(handVisualPrefab, transform, false);
            handVisual.name = handVisualPrefab.name;
            foreach (Behaviour behaviour in handVisual.GetComponentsInChildren<Behaviour>(true))
            {
                behaviour.enabled = false;
            }

            visualRenderers = handVisual.GetComponentsInChildren<Renderer>(true);
            hasValidVisual = visualRenderers.Length > 0 && IsSupportedUrpMaterial(visualMaterial);
            if (!hasValidVisual)
            {
                foreach (Renderer renderer in visualRenderers)
                {
                    if (renderer != null) renderer.enabled = false;
                }

                Debug.LogError(
                    "Hand visual requires a supported Universal Render Pipeline Lit or Unlit material.",
                    this);
                return;
            }

            foreach (Renderer renderer in visualRenderers)
            {
                if (renderer == null) continue;

                renderer.sharedMaterial = visualMaterial;
                renderer.enabled = false;
            }
            return;
        }

        bool isNetworkedPlayer = GetComponentInParent<FourSquareFusionPlayer>() != null;
        Renderer[] existingRenderers = GetComponentsInChildren<Renderer>(true);
        Renderer visualRenderer = null;
        foreach (Renderer childRenderer in existingRenderers)
        {
            if (childRenderer.transform == transform) continue;

            visualRenderer = childRenderer;
            visualRenderer.transform.localPosition = Vector3.zero;
            visualRenderer.transform.localRotation = Quaternion.identity;
            visualRenderer.transform.localScale = Vector3.one * visualCubeSize;
            break;
        }

        if (visualRenderer == null)
        {
            if (isNetworkedPlayer)
            {
                visualRenderers = System.Array.Empty<Renderer>();
                return;
            }

            GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Cube);
            visual.name = "Hand Cube";
            visual.transform.SetParent(transform, false);
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;
            visual.transform.localScale = Vector3.one * visualCubeSize;

            Collider visualCollider = visual.GetComponent<Collider>();
            if (visualCollider != null) Destroy(visualCollider);

            visualRenderer = visual.GetComponent<Renderer>();
        }

        visualRenderers = new[] { visualRenderer };
        if (!IsSupportedUrpMaterial(visualMaterial))
        {
            Debug.LogError(
                "Hand marker visual requires a supported Universal Render Pipeline Lit or Unlit material.",
                this);
            visualRenderer.enabled = false;
            return;
        }

        hasValidVisual = true;
        visualRenderer.sharedMaterial = visualMaterial;
        visualRenderer.enabled = visualVisible && hasValidVisual;
        visualRenderer.gameObject.SetActive(true);
    }

    private static bool IsSupportedUrpMaterial(Material material)
    {
        if (material == null || material.shader == null || !material.shader.isSupported)
            return false;

        string shaderName = material.shader.name;
        return shaderName == "Universal Render Pipeline/Lit"
            || shaderName == "Universal Render Pipeline/Unlit";
    }

    public void SetTrackingActive(bool active)
    {
        if (trackingActive != active)
        {
            trackingActive = active;
            if (active)
                ResetVelocityHistory();
        }

        if (visualRenderers != null)
        {
            foreach (Renderer renderer in visualRenderers)
            {
                if (renderer != null) renderer.enabled = active && visualVisible && hasValidVisual;
            }
        }
        if (handCollider != null) handCollider.enabled = active;
    }

    public void SetVisualVisible(bool visible)
    {
        visualVisible = visible;
        if (visualRenderers != null)
        {
            foreach (Renderer renderer in visualRenderers)
            {
                if (renderer != null) renderer.enabled = visualVisible && hasValidVisual;
            }
        }
    }

    private void LateUpdate()
    {
        SampleTracking();
    }

    private void SampleTracking()
    {
        if (lastSampleFrame == Time.frameCount)
            return;
        lastSampleFrame = Time.frameCount;

        float dt = Time.time - lastUpdateTime;
        if (dt <= 0.0001f)
            return;

        Vector3 instantVelocity = (transform.position - lastUpdatePosition) / dt;
        PreviousPosition = lastUpdatePosition;
        SamplePosition = transform.position;
        lastUpdatePosition = transform.position;
        lastUpdateTime = Time.time;

        if (!BallPhysicsTuning.IsFinite(instantVelocity) || float.IsNaN(maximumTrackingSpeed) ||
            float.IsInfinity(maximumTrackingSpeed) || maximumTrackingSpeed <= 0f)
        {
            if (!invalidTrackingSample)
                Debug.LogWarning("Discarding invalid hand tracking velocity or speed limit.", this);
            invalidTrackingSample = true;
            ResetVelocityHistory();
            return;
        }
        invalidTrackingSample = false;
        if (dt > 0.1f || instantVelocity.magnitude > maximumTrackingSpeed * 2f)
        {
            ResetVelocityHistory();
            return;
        }

        instantVelocity = Vector3.ClampMagnitude(instantVelocity, maximumTrackingSpeed);
        SweepVelocity = instantVelocity;
        recentVelocities[velocityIndex] = instantVelocity;
        velocityIndex = (velocityIndex + 1) % recentVelocities.Length;
        velocitySampleCount = Mathf.Min(velocitySampleCount + 1, recentVelocities.Length);

        Vector3 sum = Vector3.zero;
        for (int i = 0; i < velocitySampleCount; i++)
            sum += recentVelocities[i];
        Velocity = sum / velocitySampleCount;
    }

    private void ResetVelocityHistory()
    {
        System.Array.Clear(recentVelocities, 0, recentVelocities.Length);
        velocityIndex = 0;
        velocitySampleCount = 0;
        Velocity = Vector3.zero;
        SweepVelocity = Vector3.zero;
        lastUpdatePosition = transform.position;
        lastUpdateTime = Time.time;
        PreviousPosition = SamplePosition = transform.position;
        lastSampleFrame = Time.frameCount;
    }
}
