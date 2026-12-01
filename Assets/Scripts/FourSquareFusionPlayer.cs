using System.Collections;
using System.Collections.Generic;
using Fusion;
using TMPro;
using UnityEngine;
using UnityEngine.Animations.Rigging;
using Unity.XR.CoreUtils;
#if UNITY_EDITOR
using UnityEngine.XR.Interaction.Toolkit.Inputs.Simulation;
#endif

[DefaultExecutionOrder(-100)]
[RequireComponent(typeof(NetworkObject))]
public class FourSquareFusionPlayer : NetworkBehaviour
{
    [Header("XR Rig")]
    [SerializeField] private XROrigin xrOrigin;
    [SerializeField] private Transform head;
    [SerializeField] private Transform leftHand;
    [SerializeField] private Transform rightHand;

    [Header("Remote Rig")]
    [SerializeField] private Renderer[] avatarRenderers;
    [SerializeField] private bool showLocalAvatar;
    [SerializeField] private Material headVisualMaterial;


    [Header("Mixamo Avatar & IK Setup")]
    [SerializeField] private Transform stickmanTransform;
    [SerializeField] private Transform ikLeftHandTarget;
    [SerializeField] private Transform ikRightHandTarget;
    [SerializeField] private Animator mixamoAnimator;
    [SerializeField] private Renderer[] headMeshRenderers;
    [SerializeField] private bool logIkDiagnostics;
    [SerializeField] private float ikDiagnosticInterval = 0.25f;

    [Header("Avatar Hand Rotation Offsets")]
    [Tooltip("Local rotation offset applied to the avatar's left hand target relative to the XR controller rotation.")]
    [SerializeField] private Vector3 leftHandRotationOffset = new Vector3(90f, 0f, 0f);

    [Tooltip("Local rotation offset applied to the avatar's right hand target relative to the XR controller rotation.")]
    [SerializeField] private Vector3 rightHandRotationOffset = new Vector3(90f, 0f, 0f);

    [Header("Floating Hands Settings")]
    [Tooltip("If true, removes arm geometry to create clean floating hands with no wrist distortion.")]
    [SerializeField] private bool useFloatingHands = true;

    [Header("Lobby UI Style")]
    [SerializeField] private TMP_FontAsset lobbyTitleFont;
    [SerializeField] private Material lobbyTitleMaterial;
    [SerializeField] private TMP_FontAsset lobbyBodyFont;
    [SerializeField] private Material lobbyBodyMaterial;
    [SerializeField] private TMP_FontAsset lobbyEmphasisFont;
    [SerializeField] private Material lobbyEmphasisMaterial;
    [SerializeField] private Sprite lobbyPanelSprite;
    [SerializeField] private Sprite lobbyPanelOutlineSprite;

    [Networked] public Vector3 NetworkRootPosition { get; set; }
    [Networked] public Quaternion NetworkRootRotation { get; set; }
    [Networked] public Vector3 NetworkHeadPosition { get; set; }
    [Networked] public Quaternion NetworkHeadRotation { get; set; }
    [Networked] public Vector3 NetworkLeftHandPosition { get; set; }
    [Networked] public Quaternion NetworkLeftHandRotation { get; set; }
    [Networked] public Vector3 NetworkRightHandPosition { get; set; }
    [Networked] public Quaternion NetworkRightHandRotation { get; set; }
    [Networked] public bool NetworkHasXRTracking { get; set; }
    [Networked] public int NetworkRole { get; set; }
    [Networked] public int NetworkPlayerNumber { get; set; }

    public bool IsLocallyOwned => HasLocalAuthority;
    public bool HasPlayerAuthority => PlayerAuthority != PlayerRef.None;
    public bool HasPlayerInputAuthority =>
        Object != null && Object.IsValid && Object.InputAuthority != PlayerRef.None;
    public bool IsLocalCameraReady =>
        Object != null
        && Object.IsValid
        && HasLocalAuthority
        && rigCamera != null
        && rigCamera.isActiveAndEnabled;
    public Transform HeadTransform => head;
    public int JoinOrder => HasPlayerAuthority ? PlayerAuthority.PlayerId : int.MaxValue;
    public int ConnectedPlayerCount
    {
        get
        {
            if (Object == null || !Object.IsValid || Runner == null) return 0;
            int count = 0;
            foreach (PlayerRef _ in Runner.ActivePlayers) count++;
            return count;
        }
    }

    public SquareRole PlayerRole => System.Enum.IsDefined(typeof(SquareRole), NetworkRole)
        ? (SquareRole)NetworkRole
        : SquareRole.Spectator;
    public string PlayerId => HasPlayerAuthority ? PlayerAuthority.ToString() : string.Empty;
    public string DisplayName => HasPlayerAuthority
        ? $"Player {(NetworkPlayerNumber != 0 ? NetworkPlayerNumber : PlayerAuthority.PlayerId)}"
        : "Unknown Player";

    private BallHandMarker[] handMarkers;
    private Collider[] bodyColliders;
    private Camera rigCamera;
    private Renderer squareHeadRenderer;
    private Material squareHeadMaterial;
    private int lastAppliedRole = int.MinValue;
    private bool cityLobbyDisplayInitializationStarted;
    private bool cityLobbyDisplayCreated;
    private bool HasLocalAuthority =>
        Object != null
        && Object.IsValid
        && (Runner != null && Runner.GameMode == GameMode.Shared
            ? Object.HasStateAuthority
            : Object.HasInputAuthority);
    private PlayerRef PlayerAuthority =>
        Object == null || !Object.IsValid
            ? PlayerRef.None
            : Runner != null && Runner.GameMode == GameMode.Shared
                ? Object.StateAuthority
                : Object.InputAuthority;
    private Vector3 lastRootPosition;
    private bool hasSpeedParameter;
    private RigBuilder rigBuilder;
    private float nextIkDiagnosticTime;
    private Transform leftHandBone;
    private Transform rightHandBone;
    private bool floatingMeshInitialized;
    private GameObject leftShoulderCap;
    private GameObject rightShoulderCap;

    private void Awake()
    {
        if (xrOrigin == null) xrOrigin = GetComponent<XROrigin>();
        if (head == null && xrOrigin != null && xrOrigin.Camera != null) head = xrOrigin.Camera.transform;
        if (leftHand == null) leftHand = FindChild(transform, "Left Hand");
        if (rightHand == null) rightHand = FindChild(transform, "Right Hand");

        // Auto-find Stickman components if not set in Inspector
        if (stickmanTransform == null)
        {
            Transform foundStickman = FindChild(transform, "Stickman");
            if (foundStickman != null) stickmanTransform = foundStickman;
        }

        if (stickmanTransform != null)
        {
            if (mixamoAnimator == null) mixamoAnimator = stickmanTransform.GetComponent<Animator>();
            SetupIKConstraints();
            if (useFloatingHands)
            {
                SetupFloatingHandsMesh();
            }
        }

        if (leftHand == null) Debug.LogError("FourSquareFusionPlayer could not find the XR Left Hand transform.", this);
        if (rightHand == null) Debug.LogError("FourSquareFusionPlayer could not find the XR Right Hand transform.", this);
        if (ikLeftHandTarget == null) Debug.LogError("FourSquareFusionPlayer could not find Stickman/IK_Rig/LeftHandTarget.", this);
        if (ikRightHandTarget == null) Debug.LogError("FourSquareFusionPlayer could not find Stickman/IK_Rig/RightHandTarget.", this);

        CreateSquareHead();
        if (avatarRenderers == null || avatarRenderers.Length == 0 || System.Array.TrueForAll(avatarRenderers, renderer => renderer == null))
        {
            avatarRenderers = GetComponentsInChildren<Renderer>(true);
        }

        rigCamera = head != null ? head.GetComponent<Camera>() : GetComponentInChildren<Camera>(true);
        handMarkers = GetComponentsInChildren<BallHandMarker>(true);
        hasSpeedParameter = mixamoAnimator != null
            && System.Array.Exists(
                mixamoAnimator.parameters,
                parameter => parameter.name == "Speed"
                    && parameter.type == AnimatorControllerParameterType.Float);
        bodyColliders = GetComponents<Collider>();
        if (GetComponent<PlayerNameTag>() == null)
            gameObject.AddComponent<PlayerNameTag>();
    }

    private void Start()
    {
        bool isFusionRunning = Runner != null && Runner.IsRunning;
        if (!isFusionRunning && (Object == null || !Object.IsValid))
        {
            ConfigureRigForAuthority();
            EnsureRigBuilt();
        }
    }

    private void SetupIKConstraints()
    {
        if (stickmanTransform == null) return;

        rigBuilder = stickmanTransform.GetComponent<RigBuilder>()
            ?? stickmanTransform.GetComponentInChildren<RigBuilder>(true);
        if (rigBuilder == null)
        {
            rigBuilder = stickmanTransform.gameObject.AddComponent<RigBuilder>();
        }

        Transform ikRigTransform = FindChild(stickmanTransform, "IK_Rig");
        if (ikRigTransform == null)
        {
            GameObject ikRigObj = new GameObject("IK_Rig");
            ikRigTransform = ikRigObj.transform;
            ikRigTransform.SetParent(stickmanTransform, false);
        }

        Rig ikRig = ikRigTransform.GetComponent<Rig>();
        if (ikRig == null) ikRig = ikRigTransform.gameObject.AddComponent<Rig>();
        ikRig.weight = 1f;

        if (ikLeftHandTarget == null) ikLeftHandTarget = FindChild(stickmanTransform, "LeftHandTarget");
        if (ikLeftHandTarget == null)
        {
            GameObject leftTargetObj = new GameObject("LeftHandTarget");
            ikLeftHandTarget = leftTargetObj.transform;
            ikLeftHandTarget.SetParent(ikRigTransform, false);
        }
        else if (ikLeftHandTarget.parent != ikRigTransform)
        {
            ikLeftHandTarget.SetParent(ikRigTransform, true);
        }

        if (ikRightHandTarget == null) ikRightHandTarget = FindChild(stickmanTransform, "RightHandTarget");
        if (ikRightHandTarget == null)
        {
            GameObject rightTargetObj = new GameObject("RightHandTarget");
            ikRightHandTarget = rightTargetObj.transform;
            ikRightHandTarget.SetParent(ikRigTransform, false);
        }
        else if (ikRightHandTarget.parent != ikRigTransform)
        {
            ikRightHandTarget.SetParent(ikRigTransform, true);
        }

        // Locate bones on the skeleton
        Transform leftArm = FindChild(stickmanTransform, "mixamorig:LeftArm")
            ?? (mixamoAnimator != null ? mixamoAnimator.GetBoneTransform(HumanBodyBones.LeftUpperArm) : null);
        Transform leftForeArm = FindChild(stickmanTransform, "mixamorig:LeftForeArm")
            ?? (mixamoAnimator != null ? mixamoAnimator.GetBoneTransform(HumanBodyBones.LeftLowerArm) : null);
        leftHandBone = FindChild(stickmanTransform, "mixamorig:LeftHand")
            ?? (mixamoAnimator != null ? mixamoAnimator.GetBoneTransform(HumanBodyBones.LeftHand) : null);

        Transform rightArm = FindChild(stickmanTransform, "mixamorig:RightArm")
            ?? (mixamoAnimator != null ? mixamoAnimator.GetBoneTransform(HumanBodyBones.RightUpperArm) : null);
        Transform rightForeArm = FindChild(stickmanTransform, "mixamorig:RightForeArm")
            ?? (mixamoAnimator != null ? mixamoAnimator.GetBoneTransform(HumanBodyBones.RightLowerArm) : null);
        rightHandBone = FindChild(stickmanTransform, "mixamorig:RightHand")
            ?? (mixamoAnimator != null ? mixamoAnimator.GetBoneTransform(HumanBodyBones.RightHand) : null);

        float ikWeight = useFloatingHands ? 0f : 1f;

        // Configure Left Hand IK
        TwoBoneIKConstraint leftConstraint = ikLeftHandTarget.GetComponent<TwoBoneIKConstraint>();
        if (leftConstraint == null) leftConstraint = ikLeftHandTarget.gameObject.AddComponent<TwoBoneIKConstraint>();
        leftConstraint.weight = ikWeight;
        if (leftArm != null) leftConstraint.data.root = leftArm;
        if (leftForeArm != null) leftConstraint.data.mid = leftForeArm;
        if (leftHandBone != null) leftConstraint.data.tip = leftHandBone;
        leftConstraint.data.target = ikLeftHandTarget;
        leftConstraint.data.targetPositionWeight = 1f;
        leftConstraint.data.targetRotationWeight = 1f;

        // Configure Right Hand IK
        TwoBoneIKConstraint rightConstraint = ikRightHandTarget.GetComponent<TwoBoneIKConstraint>();
        if (rightConstraint == null) rightConstraint = ikRightHandTarget.gameObject.AddComponent<TwoBoneIKConstraint>();
        rightConstraint.weight = ikWeight;
        if (rightArm != null) rightConstraint.data.root = rightArm;
        if (rightForeArm != null) rightConstraint.data.mid = rightForeArm;
        if (rightHandBone != null) rightConstraint.data.tip = rightHandBone;
        rightConstraint.data.target = ikRightHandTarget;
        rightConstraint.data.targetPositionWeight = 1f;
        rightConstraint.data.targetRotationWeight = 1f;

        // Clean up any extraneous constraints on other objects
        foreach (TwoBoneIKConstraint constraint in stickmanTransform.GetComponentsInChildren<TwoBoneIKConstraint>(true))
        {
            if (constraint != leftConstraint && constraint != rightConstraint)
            {
                Destroy(constraint);
            }
        }

        // Ensure RigBuilder layer is configured
        bool hasRigLayer = false;
        for (int i = 0; i < rigBuilder.layers.Count; i++)
        {
            if (rigBuilder.layers[i].rig == ikRig)
            {
                hasRigLayer = true;
                break;
            }
        }
        if (!hasRigLayer)
        {
            rigBuilder.layers.Clear();
            rigBuilder.layers.Add(new RigLayer(ikRig, true));
        }

        EnsureRigBuilt();
    }

    private void CreateSquareHead()
    {
        if (head == null)
        {
            Debug.LogWarning("Cannot create the placeholder square head because the XR head transform is not assigned.", this);
            return;
        }

        GameObject headObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
        headObject.name = "Placeholder Square Head";
        headObject.transform.SetParent(head, false);
        headObject.transform.localPosition = Vector3.zero;
        headObject.transform.localRotation = Quaternion.identity;
        headObject.transform.localScale = Vector3.one * 0.22f;

        int localHeadLayer = LayerMask.NameToLayer("LocalHead");
        if (localHeadLayer != -1)
        {
            headObject.layer = localHeadLayer;
        }

        Collider headCollider = headObject.GetComponent<Collider>();
        if (headCollider != null) Destroy(headCollider);

        squareHeadRenderer = headObject.GetComponent<Renderer>();
        squareHeadRenderer.enabled = false;

        if (headVisualMaterial != null
            && headVisualMaterial.shader != null
            && headVisualMaterial.shader.isSupported)
        {
            squareHeadRenderer.sharedMaterial = headVisualMaterial;
        }
        else
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Unlit/Color");
            if (shader == null) shader = Shader.Find("Standard");
            if (shader == null)
            {
                Debug.LogError("Could not find a shader for the placeholder square head.", this);
                return;
            }

            squareHeadMaterial = new Material(shader)
            {
                color = new Color(0.95f, 0.75f, 0.35f, 1f)
            };
            squareHeadRenderer.sharedMaterial = squareHeadMaterial;
        }
    }

    public override void Spawned()
    {
        EnsureRigBuilt();

        if (!HasPlayerAuthority)
        {
            Debug.LogWarning(
                "FourSquareFusionPlayer has no player authority. It will remain a non-controllable network proxy. " +
                "Ensure this object is spawned from the VR Player prefab and is not placed directly in a scene.",
                this);
            ConfigureRigForAuthority();
            return;
        }

        if (Object.HasStateAuthority)
        {
            NetworkRole = (int)SquareRole.Spectator;
            NetworkPlayerNumber = PlayerAuthority.PlayerId;
            CaptureLocalPose();
        }

        ConfigureRigForAuthority();
        if (HasLocalAuthority && !cityLobbyDisplayInitializationStarted)
        {
            cityLobbyDisplayInitializationStarted = true;
            StartCoroutine(InitializeCityLobbyDisplayWhenReady());
        }
        GameStateManager.Instance?.RegisterNetworkPlayer(this);
        lastRootPosition = transform.position;
        if (stickmanTransform != null)
        {
            var rigBuilder = stickmanTransform.GetComponent<UnityEngine.Animations.Rigging.RigBuilder>();
            if (rigBuilder != null)
            {
                // Re-evaluate and rebuild IK hierarchy after network instantiation
                rigBuilder.Build();
            }
        }
    }

    public override void FixedUpdateNetwork()
    {
        if (!HasLocalAuthority) return;

        CaptureLocalPose();
    }

    private void CaptureLocalPose()
    {
        if (Object == null || !Object.IsValid || !Object.HasStateAuthority)
            return;

        NetworkHasXRTracking = HasXRTracking();
        NetworkRootPosition = transform.position;
        NetworkRootRotation = transform.rotation;
        if (head != null)
        {
            WriteLocalPose(head, out Vector3 position, out Quaternion rotation);
            NetworkHeadPosition = position;
            NetworkHeadRotation = rotation;
        }
        if (ikLeftHandTarget != null)
        {
            NetworkLeftHandPosition = ikLeftHandTarget.position;
            NetworkLeftHandRotation = ikLeftHandTarget.rotation;
        }
        else if (leftHand != null)
        {
            WriteLocalPose(leftHand, out Vector3 position, out Quaternion rotation);
            NetworkLeftHandPosition = position;
            NetworkLeftHandRotation = rotation * Quaternion.Euler(leftHandRotationOffset);
        }

        if (ikRightHandTarget != null)
        {
            NetworkRightHandPosition = ikRightHandTarget.position;
            NetworkRightHandRotation = ikRightHandTarget.rotation;
        }
        else if (rightHand != null)
        {
            WriteLocalPose(rightHand, out Vector3 position, out Quaternion rotation);
            NetworkRightHandPosition = position;
            NetworkRightHandRotation = rotation * Quaternion.Euler(rightHandRotationOffset);
        }
    }

    public override void Render()
    {
        if (Object == null || !Object.IsValid)
        {
            return;
        }

        UpdateHandRoles();

        bool isLocal = HasLocalAuthority;
        if (squareHeadRenderer != null)
        {
            squareHeadRenderer.enabled = !isLocal;
        }

        UpdateShoulderCapsVisibility(isLocal);

        if (isLocal)
        {
            if (head != null)
            {
                UpdateBodyPositionAndRotation(head.position, head.rotation);
            }

            ApplyLocalHandTargets();

            UpdateLegLocomotion();
            return;
        }

        foreach (BallHandMarker handMarker in handMarkers)
        {
            if (handMarker != null) handMarker.SetTrackingActive(true);
        }

        transform.SetPositionAndRotation(NetworkRootPosition, NetworkRootRotation);
        ReadLocalPose(head, NetworkHeadPosition, NetworkHeadRotation);
        ReadLocalPose(leftHand, NetworkLeftHandPosition, NetworkLeftHandRotation);
        ReadLocalPose(rightHand, NetworkRightHandPosition, NetworkRightHandRotation);
    }

    public void RequestRole(SquareRole role)
    {
        if (!System.Enum.IsDefined(typeof(SquareRole), role) || role == SquareRole.Spectator) return;

        if (Object == null || !Object.IsValid)
        {
            NetworkRole = (int)role;
            return;
        }

        if (Object.HasStateAuthority)
        {
            NetworkRole = (int)role;
            ApplyRoleToLocalRig(role);
        }
        else
        {
            RPC_SetRole((int)role);
        }
    }

    public void RequestGameStart()
    {
        if (Object == null || !Object.IsValid)
        {
            GameStateManager.Instance?.StartGame();
            return;
        }

        if (Runner == null || !Runner.IsSharedModeMasterClient)
        {
            Debug.LogWarning("Only the Shared Mode Master Client can request the game to start.", this);
            return;
        }

        RPC_RequestGameStart();
    }

    public void IgnoreBallBodyCollision(NetworkBallController networkBall)
    {
        if (networkBall == null)
            return;

        if (bodyColliders == null || bodyColliders.Length == 0)
            bodyColliders = GetComponents<Collider>();

        foreach (Collider bodyCollider in bodyColliders)
        {
            if (bodyCollider != null)
                networkBall.IgnorePlayerBodyCollision(bodyCollider);
        }
    }

    public void TeleportLocalRig(Vector3 position, Quaternion rotation)
    {
        if (!HasLocalAuthority || xrOrigin == null)
            return;

        CharacterController characterController = xrOrigin.GetComponent<CharacterController>();
        bool characterControllerWasEnabled =
            characterController != null && characterController.enabled;

        try
        {
            if (characterController != null)
                characterController.enabled = false;

            xrOrigin.transform.SetPositionAndRotation(position, rotation);
            Physics.SyncTransforms();
        }
        finally
        {
            if (characterController != null)
                characterController.enabled = characterControllerWasEnabled;
        }
    }

    [Rpc(RpcSources.All, RpcTargets.All)]
    public void RPC_RequestGameStart(RpcInfo info = default)
    {
        if (Runner != null &&
            Runner.IsSharedModeMasterClient &&
            info.Source == Runner.LocalPlayer)
        {
            GameStateManager.Instance?.StartGameAsAuthority(Runner);
        }
    }

    [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
    public void RPC_SetRole(int role)
    {
        if (System.Enum.IsDefined(typeof(SquareRole), role) && role != (int)SquareRole.Spectator)
        {
            NetworkRole = role;
            ApplyRoleToLocalRig((SquareRole)role);
        }
    }

    private void ApplyRoleToLocalRig(SquareRole role)
    {
        if (HasLocalAuthority && xrOrigin != null)
        {
            PlayerJoinCourt.MoveJoinedPlayerToRole(xrOrigin, role);
        }
    }

    private void ConfigureRigForAuthority()
    {
        bool isFusionRunning = Runner != null && Runner.IsRunning;
        bool isLocal = isFusionRunning
            ? HasLocalAuthority
            : (Object == null || !Object.IsValid || Object.HasInputAuthority);
        if (rigCamera != null) rigCamera.enabled = isLocal;

        foreach (AudioListener listener in GetComponentsInChildren<AudioListener>(true))
        {
            listener.enabled = isLocal;
        }

        foreach (UnityEngine.Behaviour behaviour in GetComponentsInChildren<UnityEngine.Behaviour>(true))
        {
            if (behaviour == this || behaviour is PlayerNameTag
                || behaviour is XROrigin || behaviour is Camera || behaviour is AudioListener)
            {
                continue;
            }

            string typeName = behaviour.GetType().Name;
            if (typeName == "TrackedPoseDriver" || typeName == "InputActionManager"
                || typeName == "ContinuousMoveProvider" || typeName == "SnapTurnProvider"
                || typeName == "ContinuousTurnProvider" || typeName == "LocomotionMediator")
            {
                behaviour.enabled = isLocal;
            }
        }

        bool showTrackedHands = isLocal ? HasXRTracking() : NetworkHasXRTracking;
        bool renderAvatar = isLocal ? showLocalAvatar : true;
        foreach (Renderer avatarRenderer in avatarRenderers)
        {
            if (avatarRenderer == null) continue;

            bool isHandVisual = avatarRenderer.GetComponentInParent<BallHandMarker>() != null;
            avatarRenderer.enabled = !isHandVisual && renderAvatar;
        }

        foreach (BallHandMarker handMarker in handMarkers)
        {
            if (handMarker != null)
            {
                handMarker.SetVisualVisible(false);
                handMarker.SetTrackingActive(showTrackedHands);
            }
        }

        if (squareHeadRenderer != null)
        {
            squareHeadRenderer.enabled = !isLocal;
        }

        int localHeadLayer = LayerMask.NameToLayer("LocalHead");
        int defaultLayer = LayerMask.NameToLayer("Default");
        if (localHeadLayer == -1)
        {
            Debug.LogError("FourSquareFusionPlayer requires a layer named 'LocalHead'.", this);
            localHeadLayer = defaultLayer;
        }

        if (headMeshRenderers != null)
        {
            foreach (Renderer headRenderer in headMeshRenderers)
            {
                if (headRenderer != null) headRenderer.gameObject.layer = isLocal ? localHeadLayer : defaultLayer;
            }
        }

        UpdateShoulderCapsVisibility(isLocal);
    }

    private void UpdateShoulderCapsVisibility(bool isLocal)
    {
        int localHeadLayer = LayerMask.NameToLayer("LocalHead");
        int defaultLayer = LayerMask.NameToLayer("Default");
        if (localHeadLayer == -1) localHeadLayer = defaultLayer;

        if (leftShoulderCap != null)
        {
            leftShoulderCap.layer = isLocal ? localHeadLayer : defaultLayer;
            Renderer r = leftShoulderCap.GetComponent<Renderer>();
            if (r != null) r.enabled = !isLocal;
        }

        if (rightShoulderCap != null)
        {
            rightShoulderCap.layer = isLocal ? localHeadLayer : defaultLayer;
            Renderer r = rightShoulderCap.GetComponent<Renderer>();
            if (r != null) r.enabled = !isLocal;
        }
    }

    private void Update()
    {
        bool isFusionRunning = Runner != null && Runner.IsRunning;
        bool isLocal = isFusionRunning
            ? HasLocalAuthority
            : (Object == null || !Object.IsValid || Object.HasInputAuthority);

        if (isLocal)
        {
            ApplyLocalHandTargets();
            if (!isFusionRunning)
            {
                if (head != null)
                {
                    UpdateBodyPositionAndRotation(head.position, head.rotation);
                }
                UpdateLegLocomotion();
            }
        }
        else
        {
            ApplyRemoteHandTargets();
        }

        if (!isLocal) return;

        bool showTrackedHands = HasXRTracking();
        foreach (BallHandMarker handMarker in handMarkers)
        {
            if (handMarker != null)
            {
                handMarker.SetVisualVisible(false);
                handMarker.SetTrackingActive(showTrackedHands);
            }
        }
    }

    private IEnumerator InitializeCityLobbyDisplayWhenReady()
    {
        float deadline = Time.realtimeSinceStartup + 10f;
        float cameraReadySince = -1f;
        while (Time.realtimeSinceStartup < deadline)
        {
            if (Object == null || !Object.IsValid || !HasLocalAuthority)
                yield break;

            RefreshRigReferences();
            if (head != null && rigCamera != null && rigCamera.gameObject.activeInHierarchy)
            {
                if (!rigCamera.enabled)
                    rigCamera.enabled = true;

                if (rigCamera.isActiveAndEnabled)
                {
                    if (cameraReadySince < 0f)
                        cameraReadySince = Time.realtimeSinceStartup;

                    if (Time.realtimeSinceStartup - cameraReadySince >= 0.1f &&
                        CreateCityLobbyDisplay())
                    {
                        yield break;
                    }
                }
                else
                {
                    cameraReadySince = -1f;
                }
            }
            else
            {
                cameraReadySince = -1f;
            }

            yield return null;
        }

        Debug.LogError(
            $"Could not initialize the City lobby display within 10 seconds. " +
            $"XR Origin={xrOrigin != null}, head={head != null}, camera={rigCamera != null}, " +
            $"camera active={rigCamera != null && rigCamera.isActiveAndEnabled}.",
            this);
    }

    private void RefreshRigReferences()
    {
        if (xrOrigin == null)
            xrOrigin = GetComponent<XROrigin>();

        Camera originCamera = null;
        if (xrOrigin != null)
        {
            originCamera = xrOrigin.Camera;
            if (originCamera == null)
                originCamera = xrOrigin.GetComponentInChildren<Camera>(true);
        }

        if (head == null && originCamera != null)
            head = originCamera.transform;

        if (rigCamera == null && head != null)
            rigCamera = head.GetComponent<Camera>();

        if (rigCamera == null)
            rigCamera = originCamera;

        if (rigCamera == null)
            rigCamera = GetComponentInChildren<Camera>(true);
    }

    private bool CreateCityLobbyDisplay()
    {
        if (cityLobbyDisplayCreated)
            return true;

        GameObject displayObject = new GameObject("City Lobby Status");
        CityLobbyDisplay display = displayObject.AddComponent<CityLobbyDisplay>();
        display.Initialize(
            head,
            rigCamera,
            lobbyTitleFont,
            lobbyTitleMaterial,
            lobbyBodyFont,
            lobbyBodyMaterial,
            lobbyEmphasisFont,
            lobbyEmphasisMaterial,
            lobbyPanelSprite,
            lobbyPanelOutlineSprite,
            this);

        if (!display.isActiveAndEnabled)
        {
            Destroy(displayObject);
            return false;
        }

        cityLobbyDisplayCreated = true;
        return true;
    }

    private static bool HasXRTracking()
    {
        var devices = new System.Collections.Generic.List<UnityEngine.XR.InputDevice>();
        UnityEngine.XR.InputDevices.GetDevicesWithCharacteristics(
            UnityEngine.XR.InputDeviceCharacteristics.Controller | UnityEngine.XR.InputDeviceCharacteristics.TrackedDevice,
            devices);
        if (devices.Count > 0) return true;

        if (UnityEngine.XR.XRSettings.isDeviceActive)
            return true;

#if UNITY_EDITOR
        XRInteractionSimulator interactionSimulator =
            FindAnyObjectByType<XRInteractionSimulator>();
        if (interactionSimulator != null && interactionSimulator.isActiveAndEnabled)
            return true;

        XRDeviceSimulator simulator =
            FindAnyObjectByType<XRDeviceSimulator>();
        if (simulator != null && simulator.isActiveAndEnabled)
            return true;

        return false;
#else
        return false;
#endif
    }

    private void UpdateHandRoles()
    {
        if (lastAppliedRole == NetworkRole) return;
        lastAppliedRole = NetworkRole;

        SquareRole role = PlayerRole;
        foreach (BallHandMarker marker in handMarkers)
        {
            if (marker != null) marker.SetPlayerRole(role);
        }

        GameStateManager.Instance?.UpdateNetworkPlayerRole(this);
    }

    private void WriteLocalPose(Transform target, out Vector3 position, out Quaternion rotation)
    {
        position = transform.InverseTransformPoint(target.position);
        rotation = Quaternion.Inverse(transform.rotation) * target.rotation;
    }

    private void ReadLocalPose(Transform target, Vector3 position, Quaternion rotation)
    {
        if (target == null) return;

        target.SetPositionAndRotation(
            transform.TransformPoint(position),
            transform.rotation * rotation);
    }

    private static Transform FindChild(Transform root, string childName)
    {
        foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
        {
            if (child.name == childName) return child;
        }

        return null;
    }

    private void OnDestroy()
    {
        if (squareHeadMaterial != null)
        {
            Destroy(squareHeadMaterial);
        }
    }
}
