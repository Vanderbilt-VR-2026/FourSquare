
using UnityEngine;

public class AvatarLegScript : MonoBehaviour
{
    [Header("Tracking")]
    public Animator animator;
    public Transform trackedHead;

    public float walkSpeed = 0.8f;
    public float movementDeadZone = 0.08f;

    [Header("Diagnostics")]
    public bool logDiagnostics = true;
    [Min(0.1f)] public float diagnosticInterval = 1f;

    private static readonly int SpeedParameter = Animator.StringToHash("Speed");
    private Vector3 lastHeadPosition;
    private Vector3 lastRootPosition;
    private bool hasSpeedParameter;
    private float nextDiagnosticTime;
    private FourSquareFusionPlayer fusionPlayer;

    public float CurrentNormalizedSpeed { get; private set; }

    void Awake()
    {
        fusionPlayer = GetComponent<FourSquareFusionPlayer>();
        ResolveRuntimeAnimator();

        if (animator != null)
        {
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            hasSpeedParameter = System.Array.Exists(
                animator.parameters,
                parameter => parameter.nameHash == SpeedParameter
                    && parameter.type == AnimatorControllerParameterType.Float);
        }

        if (animator == null)
        {
            Debug.LogError("AvatarLegScript could not find a runtime Animator on this player.", this);
        }
        else if (!hasSpeedParameter)
        {
            Debug.LogError(
                "AvatarLegScript requires a float Animator parameter named 'Speed'.",
                this);
        }

        if (trackedHead == null)
        {
            Debug.LogError("AvatarLegScript requires this player's tracked head Transform.", this);
        }
    }

    private void ResolveRuntimeAnimator()
    {
        if (animator != null && animator.gameObject.scene.IsValid())
            return;

        Animator runtimeAnimator = null;
        foreach (Animator candidate in GetComponentsInChildren<Animator>(true))
        {
            if (candidate != null && candidate.isHuman)
            {
                runtimeAnimator = candidate;
                break;
            }
        }

        if (runtimeAnimator == null)
            runtimeAnimator = GetComponentInChildren<Animator>(true);

        if (runtimeAnimator != null)
        {
            if (animator != null)
            {
                Debug.LogWarning(
                    $"AvatarLegScript.animator pointed to non-scene asset '{animator.name}'. " +
                    $"Rebinding to runtime Animator '{runtimeAnimator.name}'.",
                    this);
            }
            animator = runtimeAnimator;
        }
    }

    void Start()
    {
        if (trackedHead != null)
        {
            lastHeadPosition = trackedHead.localPosition;
        }

        lastRootPosition = transform.position;
    }

    void Update()
    {
        float deltaTime = Time.deltaTime;
        bool isRemoteNetworkPlayer = fusionPlayer != null
            && fusionPlayer.Object != null
            && fusionPlayer.Object.IsValid
            && !fusionPlayer.IsLocallyOwned;

        Vector3 headMovement = Vector3.zero;
        Vector3 rootMovement = Vector3.zero;
        float headSpeed = 0f;
        float rootSpeed = 0f;
        float speed = 0f;
        float normalizedSpeed;

        if (isRemoteNetworkPlayer)
        {
            normalizedSpeed = Mathf.Clamp01(fusionPlayer.NetworkMoveSpeed);
        }
        else
        {
            if (trackedHead == null)
                return;

            Vector3 currentPosition = trackedHead.localPosition;
            headMovement = currentPosition - lastHeadPosition;
            headMovement.y = 0f;

            rootMovement = transform.position - lastRootPosition;
            rootMovement.y = 0f;

            headSpeed = deltaTime > 0f ? headMovement.magnitude / deltaTime : 0f;
            rootSpeed = deltaTime > 0f ? rootMovement.magnitude / deltaTime : 0f;
            speed = Mathf.Max(headSpeed, rootSpeed);

            lastHeadPosition = currentPosition;
            lastRootPosition = transform.position;

            if (speed < movementDeadZone)
            {
                speed = 0f;
            }

            normalizedSpeed = walkSpeed > 0f ? Mathf.Clamp01(speed / walkSpeed) : 0f;
        }

        CurrentNormalizedSpeed = normalizedSpeed;

        if (animator != null && hasSpeedParameter)
        {
            animator.SetFloat(SpeedParameter, normalizedSpeed, 0.1f, deltaTime);
        }

        if (logDiagnostics && Time.unscaledTime >= nextDiagnosticTime)
        {
            nextDiagnosticTime = Time.unscaledTime + Mathf.Max(0.1f, diagnosticInterval);
            LogDiagnostics(
                headMovement,
                headSpeed,
                rootMovement,
                rootSpeed,
                speed,
                normalizedSpeed);
        }
    }

    private void LogDiagnostics(
        Vector3 headMovement,
        float headSpeed,
        Vector3 rootMovement,
        float rootSpeed,
        float speed,
        float normalizedSpeed)
    {
        string headReference = trackedHead != null
            ? $"{trackedHead.name}#{trackedHead.GetInstanceID()} (cameraEnabled={GetHeadCameraEnabled()}, trackedPoseDriverEnabled={GetTrackedPoseDriverEnabled()})"
            : "null";
        string playerHeadReference = fusionPlayer != null && fusionPlayer.HeadTransform != null
            ? $"{fusionPlayer.HeadTransform.name}#{fusionPlayer.HeadTransform.GetInstanceID()}"
            : "null";
        string authority = fusionPlayer != null
            ? fusionPlayer.GetTrackingAuthorityDiagnostics()
            : "FourSquareFusionPlayer=missing";
        string animatorValue = animator != null && hasSpeedParameter
            ? animator.GetFloat(SpeedParameter).ToString("F3")
            : "unavailable";
        string animationState = animator != null && hasSpeedParameter
            ? GetAnimationStateDiagnostics()
            : "unavailable";

        Debug.Log(
            $"[AvatarLegTrace] player={name}#{GetInstanceID()} {authority}; " +
            $"trackedHead={headReference}; playerHead={playerHeadReference}; " +
            $"sameHeadReference={fusionPlayer != null && trackedHead == fusionPlayer.HeadTransform}; " +
            $"animator={(animator != null ? animator.name + "#" + animator.GetInstanceID() + " inScene=" + animator.gameObject.scene.IsValid() + " enabled=" + animator.enabled + " culling=" + animator.cullingMode : "null")}; " +
            $"headDelta={headMovement} headSpeed={headSpeed:F3}m/s; " +
            $"rootDelta={rootMovement} rootSpeed={rootSpeed:F3}m/s; " +
            $"speedAfterDeadZone={speed:F3}m/s normalizedSpeedSet={normalizedSpeed:F3}; " +
            $"animatorSpeed={animatorValue}; {animationState}",
            this);
    }

    private string GetAnimationStateDiagnostics()
    {
        AnimatorStateInfo state = animator.GetCurrentAnimatorStateInfo(0);
        AnimatorClipInfo[] clips = animator.GetCurrentAnimatorClipInfo(0);
        var clipWeights = new System.Text.StringBuilder();
        for (int i = 0; i < clips.Length; i++)
        {
            if (i > 0) clipWeights.Append(", ");
            clipWeights.Append(clips[i].clip != null ? clips[i].clip.name : "null");
            clipWeights.Append(':');
            clipWeights.Append(clips[i].weight.ToString("F2"));
        }

        string controllerName = animator.runtimeAnimatorController != null
            ? animator.runtimeAnimatorController.name
            : "null";
        return $"controller={controllerName} stateHash={state.shortNameHash} " +
            $"inTransition={animator.IsInTransition(0)} clips=[{clipWeights}]";
    }

    private bool GetHeadCameraEnabled()
    {
        Camera headCamera = trackedHead != null ? trackedHead.GetComponent<Camera>() : null;
        return headCamera != null && headCamera.enabled;
    }

    private bool GetTrackedPoseDriverEnabled()
    {
        if (trackedHead == null) return false;

        foreach (Behaviour behaviour in trackedHead.GetComponents<Behaviour>())
        {
            if (behaviour.GetType().Name == "TrackedPoseDriver")
                return behaviour.enabled;
        }

        return false;
    }
}
