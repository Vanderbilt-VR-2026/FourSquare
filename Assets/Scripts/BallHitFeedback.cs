using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR;

// Offline hit feedback for the solo practice ball. Mirrors NetworkBallController:
// triangle burst, squash-and-stretch on the visual child, hit/bounce audio and controller haptics.
[DisallowMultipleComponent]
public sealed class BallHitFeedback : MonoBehaviour
{
    private const int TriangleCount = 12;
    private const float TriangleDuration = 0.32f;
    private const float TriangleExpansion = 0.14f;
    private const float TriangleLength = 0.065f;
    private const float TriangleWidth = 0.055f;
    private const float CompressionScale = 0.84f;
    private const float PerpendicularScale = 1.12f;
    private const float DeformDuration = 0.15f;
    private const float HapticDuration = 0.15f;
    private const float BounceCooldown = 0.12f;

    private Transform visual;
    private float ballRadius;
    private AudioSource audioSource;
    private AudioClip hitClip;
    private AudioClip bounceClip;
    private Vector3 restScale;
    private Quaternion restRotation;
    private Vector3 startScale;
    private Quaternion startRotation;
    private float deformElapsed;
    private bool deforming;

    private GameObject triangleObject;
    private Mesh triangleMesh;
    private Material triangleMaterial;
    private Vector3[] triangleVertices;
    private Vector3 triangleCenter;
    private float triangleStartRadius;
    private float triangleElapsed;
    private bool triangleAnimating;
    private float lastBounceSoundTime = float.NegativeInfinity;

    public void Initialize(Transform visualChild, float radius, AudioClip hit, AudioClip bounce, float volume)
    {
        visual = visualChild;
        ballRadius = radius;
        hitClip = hit;
        bounceClip = bounce;
        restScale = visual.localScale;
        restRotation = visual.localRotation;

        audioSource = gameObject.AddComponent<AudioSource>();
        audioSource.playOnAwake = false;
        audioSource.spatialBlend = 1f;
        audioSource.volume = volume;
        CreateTriangleVisual();
    }

    public void PlayHit(Vector3 ballCenter, Vector3 impactDirection, BallHandSide side, float hitSpeed)
    {
        ApplySquash(impactDirection);
        PlayTriangle(ballCenter);
        if (audioSource != null && hitClip != null)
            audioSource.PlayOneShot(hitClip);
        SendHaptic(side, Mathf.Lerp(0.45f, 1f, Mathf.InverseLerp(0.5f, 6f, hitSpeed)));
    }

    public void PlayBounce(float speed)
    {
        if (audioSource == null || bounceClip == null || speed < 0.5f ||
            Time.time - lastBounceSoundTime < BounceCooldown)
            return;
        lastBounceSoundTime = Time.time;
        audioSource.PlayOneShot(bounceClip);
    }

    private static void SendHaptic(BallHandSide side, float amplitude)
    {
        if (side == BallHandSide.Unknown)
            return;
        InputDevice device = InputDevices.GetDeviceAtXRNode(
            side == BallHandSide.Left ? XRNode.LeftHand : XRNode.RightHand);
        if (device.isValid && device.TryGetHapticCapabilities(out HapticCapabilities caps) && caps.supportsImpulse)
            device.SendHapticImpulse(0u, Mathf.Clamp01(amplitude), HapticDuration);
    }

    private void ApplySquash(Vector3 impactDirection)
    {
        if (visual == null)
            return;
        if (impactDirection.sqrMagnitude < 0.0001f)
            impactDirection = Vector3.up;
        Vector3 localAxis = transform.InverseTransformDirection(impactDirection.normalized).normalized;
        visual.localRotation = Quaternion.FromToRotation(restRotation * Vector3.up, localAxis) * restRotation;
        visual.localScale = Vector3.Scale(restScale,
            new Vector3(PerpendicularScale, CompressionScale, PerpendicularScale));
        startScale = visual.localScale;
        startRotation = visual.localRotation;
        deformElapsed = 0f;
        deforming = true;
    }

    private void CreateTriangleVisual()
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null)
        {
            Debug.LogError("Practice hit triangles require the URP Unlit shader.", this);
            return;
        }
        triangleMaterial = new Material(shader) { name = "Runtime Practice Hit Triangles" };
        if (triangleMaterial.HasProperty("_Surface"))
        {
            triangleMaterial.SetFloat("_Surface", 1f);
            triangleMaterial.SetFloat("_Blend", 0f);
            triangleMaterial.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            triangleMaterial.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            triangleMaterial.SetFloat("_ZWrite", 0f);
            triangleMaterial.SetFloat("_Cull", (float)CullMode.Off);
            triangleMaterial.SetOverrideTag("RenderType", "Transparent");
            triangleMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            triangleMaterial.renderQueue = (int)RenderQueue.Transparent;
        }
        SetAlpha(1f);

        triangleObject = new GameObject("Ball Hit Triangle Ring");
        triangleObject.layer = gameObject.layer;
        MeshRenderer meshRenderer = triangleObject.AddComponent<MeshRenderer>();
        meshRenderer.sharedMaterial = triangleMaterial;
        meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
        meshRenderer.receiveShadows = false;
        meshRenderer.allowOcclusionWhenDynamic = false;
        meshRenderer.sortingOrder = 30;

        triangleMesh = new Mesh { name = "Practice Hit Triangle Ring" };
        triangleMesh.MarkDynamic();
        triangleVertices = new Vector3[TriangleCount * 3];
        int[] indices = new int[TriangleCount * 3];
        for (int i = 0; i < indices.Length; i++)
            indices[i] = i;
        triangleMesh.vertices = triangleVertices;
        triangleMesh.triangles = indices;
        triangleObject.AddComponent<MeshFilter>().sharedMesh = triangleMesh;
        triangleObject.SetActive(false);
    }

    private void UpdateTriangleMesh(float radius)
    {
        float halfLength = TriangleLength * 0.5f;
        float halfWidth = TriangleWidth * 0.5f;
        for (int i = 0; i < TriangleCount; i++)
        {
            float angle = 2f * Mathf.PI * i / TriangleCount;
            Vector3 radial = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f);
            Vector3 tangent = new Vector3(-Mathf.Sin(angle), Mathf.Cos(angle), 0f);
            Vector3 baseCenter = radial * (radius + halfLength);
            int v = i * 3;
            triangleVertices[v] = radial * (radius - halfLength);
            triangleVertices[v + 1] = baseCenter - tangent * halfWidth;
            triangleVertices[v + 2] = baseCenter + tangent * halfWidth;
        }
        triangleMesh.vertices = triangleVertices;
        triangleMesh.RecalculateBounds();
    }

    private Quaternion FacingViewer()
    {
        Camera viewer = Camera.main;
        Vector3 toViewer = viewer != null ? viewer.transform.position - triangleCenter : Vector3.back;
        toViewer.y = 0f;
        if (toViewer.sqrMagnitude < 0.0001f)
            toViewer = Vector3.back;
        return Quaternion.LookRotation(toViewer.normalized, Vector3.up);
    }

    private void PlayTriangle(Vector3 center)
    {
        if (triangleObject == null)
            return;
        triangleCenter = center;
        triangleStartRadius = ballRadius + TriangleLength * 0.5f;
        triangleElapsed = 0f;
        triangleAnimating = true;
        triangleObject.transform.SetPositionAndRotation(center, FacingViewer());
        UpdateTriangleMesh(triangleStartRadius);
        triangleObject.SetActive(true);
        SetAlpha(1f);
    }

    private void SetAlpha(float alpha)
    {
        if (triangleMaterial == null)
            return;
        Color color = new Color(1f, 1f, 1f, alpha);
        if (triangleMaterial.HasProperty("_BaseColor"))
            triangleMaterial.SetColor("_BaseColor", color);
        if (triangleMaterial.HasProperty("_Color"))
            triangleMaterial.SetColor("_Color", color);
    }

    private void Update()
    {
        if (triangleAnimating && triangleObject != null)
        {
            triangleElapsed += Time.deltaTime;
            float progress = Mathf.Clamp01(triangleElapsed / TriangleDuration);
            float eased = 1f - Mathf.Pow(1f - progress, 3f);
            triangleObject.transform.SetPositionAndRotation(triangleCenter, FacingViewer());
            UpdateTriangleMesh(triangleStartRadius + TriangleExpansion * eased);
            SetAlpha(1f - Mathf.SmoothStep(0f, 1f, progress));
            if (progress >= 1f)
            {
                triangleAnimating = false;
                triangleObject.SetActive(false);
            }
        }

        if (deforming && visual != null)
        {
            deformElapsed += Time.deltaTime;
            float progress = Mathf.Clamp01(deformElapsed / DeformDuration);
            float eased = Mathf.SmoothStep(0f, 1f, progress);
            visual.localScale = Vector3.Lerp(startScale, restScale, eased);
            visual.localRotation = Quaternion.Slerp(startRotation, restRotation, eased);
            if (progress >= 1f)
                deforming = false;
        }
    }

    private void OnDestroy()
    {
        if (triangleObject != null) Destroy(triangleObject);
        if (triangleMesh != null) Destroy(triangleMesh);
        if (triangleMaterial != null) Destroy(triangleMaterial);
    }
}
