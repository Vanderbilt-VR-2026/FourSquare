using System.Collections;
using System.Collections.Generic;
using Fusion;
using TMPro;
using UnityEngine;
using UnityEngine.Animations.Rigging;
using Unity.XR.CoreUtils;
using UnityEngine.XR;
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

    [Header("Controller Haptics")]
    [SerializeField, Range(0f, 1f)] private float normalHitHapticAmplitude = 1f;
    [SerializeField, Min(0f)] private float normalHitHapticDuration = 0.22f;
    [SerializeField, Range(0f, 1f)] private float outHapticAmplitude = 1f;
    [SerializeField, Min(0f)] private float outHapticDuration = 0.35f;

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

    [Header("Avatar Hand Position Offsets")]
    [Tooltip("Local position offset applied to the avatar's left hand target relative to the XR controller pose.")]
    [SerializeField] private Vector3 leftHandPositionOffset = new Vector3(0f, 0f, -0.04f);

    [Tooltip("Local position offset applied to the avatar's right hand target relative to the XR controller pose.")]
    [SerializeField] private Vector3 rightHandPositionOffset = new Vector3(0f, 0f, -0.04f);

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
    [Networked] public float NetworkMoveSpeed { get; set; }
    // 0 = unassigned; otherwise palette index + 1.
    [Networked] public int AvatarColorSlot { get; set; }

    private static readonly Color[] AvatarPalette =
    {
        new Color(0.12f, 0.31f, 0.86f), // Royal Blue
        new Color(0.86f, 0.08f, 0.24f), // Crimson Red
        new Color(0.08f, 0.70f, 0.38f), // Emerald Green
        new Color(1.00f, 0.75f, 0.00f), // Amber Gold
        new Color(0.56f, 0.27f, 0.90f), // Violet
        new Color(0.00f, 0.85f, 0.90f), // Cyan
        new Color(1.00f, 0.43f, 0.31f), // Coral Orange
        new Color(0.95f, 0.10f, 0.75f), // Magenta
    };

    private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorId = Shader.PropertyToID("_Color");
    private MaterialPropertyBlock colorBlock;
    private int appliedColorSlot = -1;
    private Renderer[] appliedColorRenderers;
    private Renderer appliedHeadRenderer;

    private void EnsureUniqueColorSlot()
    {
        int mySlot = AvatarColorSlot;
        var used = new HashSet<int>();
        bool conflict = false;
        foreach (FourSquareFusionPlayer other in FindObjectsByType<FourSquareFusionPlayer>(FindObjectsSortMode.None))
        {
            if (other == this || other.Object == null || !other.Object.IsValid) continue;
            int otherSlot = other.AvatarColorSlot;
            if (otherSlot == 0) continue;
            used.Add(otherSlot);
            if (otherSlot == mySlot && other.NetworkPlayerNumber < NetworkPlayerNumber)
                conflict = true;
        }

        if (mySlot != 0 && !conflict) return;

        for (int slot = 1; slot <= AvatarPalette.Length; slot++)
        {
            if (used.Contains(slot)) continue;
            AvatarColorSlot = slot;
            return;
        }

        AvatarColorSlot = (PlayerAuthority.RawEncoded % AvatarPalette.Length) + 1;
    }

    private void ApplyAvatarColor()
    {
        int slot = AvatarColorSlot;
        if (slot <= 0) return;
        if (slot == appliedColorSlot && appliedColorRenderers == avatarRenderers
            && appliedHeadRenderer == squareHeadRenderer)
            return;

        appliedColorSlot = slot;
        appliedColorRenderers = avatarRenderers;
        appliedHeadRenderer = squareHeadRenderer;

        Color color = AvatarPalette[(slot - 1) % AvatarPalette.Length];
        colorBlock ??= new MaterialPropertyBlock();
        if (avatarRenderers != null)
        {
            foreach (Renderer r in avatarRenderers)
                ApplyColorToRenderer(r, color);
        }
        ApplyColorToRenderer(squareHeadRenderer, color);
    }

    private void ApplyColorToRenderer(Renderer r, Color color)
    {
        // Skip nameplate/UI renderers parented under the player.
        if (r == null || r.GetComponentInParent<Canvas>() != null) return;
        r.GetPropertyBlock(colorBlock);
        colorBlock.SetColor(BaseColorId, color);
        colorBlock.SetColor(ColorId, color);
        r.SetPropertyBlock(colorBlock);
    }

    public bool IsLocallyOwned => HasLocalAuthority;
    public bool HasPlayerAuthority => PlayerAuthority != PlayerRef.None;
    public bool HasPlayerInputAuthority =>
        Object != null && Object.IsValid && Object.InputAuthority != PlayerRef.None;
    public string GetTrackingAuthorityDiagnostics()
    {
        if (Object == null || !Object.IsValid)
        {
            return $"fusionPlayerInstanceId={GetInstanceID()} networkObjectValid=false";
        }

        return $"fusionPlayerInstanceId={GetInstanceID()} networkObjectId={Object.Id} " +
            $"inputAuthority={Object.InputAuthority} stateAuthority={Object.StateAuthority} " +
            $"hasInputAuthority={Object.HasInputAuthority} hasStateAuthority={Object.HasStateAuthority} " +
            $"isLocallyOwned={HasLocalAuthority}";
    }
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
    public PlayerRef AuthorityPlayer => PlayerAuthority;
    public string DisplayName => HasPlayerAuthority
        ? $"Player {(NetworkPlayerNumber != 0 ? NetworkPlayerNumber : PlayerAuthority.PlayerId)}"
        : "Unknown Player";

    private BallHandMarker[] handMarkers;
    private Collider[] bodyColliders;
    private float nextBallCollisionLayerRefresh;
    private static readonly List<XRInputSubsystem> inputSubsystems = new List<XRInputSubsystem>();
    private Camera rigCamera;
    private Renderer squareHeadRenderer;
    private Material squareHeadMaterial;
    private int lastAppliedRole = int.MinValue;
    private GameStateManager registeredStateManager;
    private bool cityLobbyDisplayInitializationStarted;
    private bool cityLobbyDisplayCreated;
    private bool hapticWarningLogged;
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
    private AvatarLegScript avatarLegScript;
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

        if (avatarRenderers == null || avatarRenderers.Length == 0 || System.Array.TrueForAll(avatarRenderers, renderer => renderer == null))
        {
            avatarRenderers = GetComponentsInChildren<Renderer>(true);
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

        avatarLegScript = GetComponent<AvatarLegScript>();

        if (leftHand == null) Debug.LogError("FourSquareFusionPlayer could not find the XR Left Hand transform.", this);
        if (rightHand == null) Debug.LogError("FourSquareFusionPlayer could not find the XR Right Hand transform.", this);
        if (ikLeftHandTarget == null) Debug.LogError("FourSquareFusionPlayer could not find Stickman/IK_Rig/LeftHandTarget.", this);
        if (ikRightHandTarget == null) Debug.LogError("FourSquareFusionPlayer could not find Stickman/IK_Rig/RightHandTarget.", this);

        CreateSquareHead();
        rigCamera = head != null ? head.GetComponent<Camera>() : GetComponentInChildren<Camera>(true);
        handMarkers = GetComponentsInChildren<BallHandMarker>(true);
        foreach (BallHandMarker handMarker in handMarkers)
        {
            if (handMarker == null) continue;

            if (leftHand != null && (handMarker.transform == leftHand || handMarker.transform.IsChildOf(leftHand)))
                handMarker.SetHandSide(BallHandSide.Left);
            else if (rightHand != null && (handMarker.transform == rightHand || handMarker.transform.IsChildOf(rightHand)))
                handMarker.SetHandSide(BallHandSide.Right);
        }

        hasSpeedParameter = mixamoAnimator != null
            && System.Array.Exists(
                mixamoAnimator.parameters,
                parameter => parameter.name == "Speed"
                    && parameter.type == AnimatorControllerParameterType.Float);
        bodyColliders = GetComponents<Collider>();
        if (GetComponent<PlayerNameTag>() == null)
            gameObject.AddComponent<PlayerNameTag>();
        BallPhysicsTuning.ConfigurePlayerColliders(this);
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

    private void SetupFloatingHandsMesh()
    {
        if (!useFloatingHands || stickmanTransform == null || floatingMeshInitialized)
            return;

        SkinnedMeshRenderer bodyRenderer = null;
        foreach (SkinnedMeshRenderer renderer in stickmanTransform.GetComponentsInChildren<SkinnedMeshRenderer>(true))
        {
            if (renderer.gameObject.name.ToLowerInvariant().Contains("body") ||
                (renderer.sharedMesh != null &&
                 renderer.sharedMesh.name.ToLowerInvariant().Contains("mesh.002")))
            {
                bodyRenderer = renderer;
                break;
            }
        }

        if (bodyRenderer == null || bodyRenderer.sharedMesh == null)
            return;

        Mesh originalMesh = bodyRenderer.sharedMesh;
        if (!originalMesh.isReadable)
        {
            Debug.LogWarning(
                "FourSquareFusionPlayer: Stickman mesh is not readable on this platform. Preserving default avatar mesh.",
                this);
            return;
        }

        Mesh floatingMesh = Instantiate(originalMesh);
        floatingMesh.name = originalMesh.name + "_FloatingHands";
        Transform[] bones = bodyRenderer.bones;
        int boneCount = bones != null ? bones.Length : 0;
        if (boneCount == 0)
        {
            Destroy(floatingMesh);
            return;
        }

        int[] boneCategory = new int[boneCount];
        int leftHandIndex = -1;
        int rightHandIndex = -1;
        int leftShoulderIndex = -1;
        int rightShoulderIndex = -1;

        for (int i = 0; i < boneCount; i++)
        {
            if (bones[i] == null)
                continue;

            string boneName = bones[i].name;
            if (boneName.Contains("LeftHand"))
            {
                boneCategory[i] = 3;
                if (boneName == "mixamorig:LeftHand" || boneName.EndsWith(":LeftHand") ||
                    boneName == "LeftHand")
                {
                    leftHandIndex = i;
                }
            }
            else if (boneName.Contains("RightHand"))
            {
                boneCategory[i] = 4;
                if (boneName == "mixamorig:RightHand" || boneName.EndsWith(":RightHand") ||
                    boneName == "RightHand")
                {
                    rightHandIndex = i;
                }
            }
            else if (boneName.Contains("LeftArm") || boneName.Contains("LeftForeArm"))
            {
                boneCategory[i] = 1;
            }
            else if (boneName.Contains("RightArm") || boneName.Contains("RightForeArm"))
            {
                boneCategory[i] = 2;
            }
            else if (boneName.Contains("LeftShoulder"))
            {
                leftShoulderIndex = i;
            }
            else if (boneName.Contains("RightShoulder"))
            {
                rightShoulderIndex = i;
            }
        }

        BoneWeight[] weights = floatingMesh.boneWeights;
        int vertexCount = floatingMesh.vertexCount;
        int[] vertexCategory = new int[vertexCount];
        for (int vertex = 0; vertex < vertexCount; vertex++)
        {
            BoneWeight weight = weights[vertex];
            float armWeight = 0f;
            float handWeight = 0f;
            float bodyWeight = 0f;
            AccumulateWeightCategory(weight.boneIndex0, weight.weight0, boneCategory, ref armWeight, ref handWeight, ref bodyWeight);
            AccumulateWeightCategory(weight.boneIndex1, weight.weight1, boneCategory, ref armWeight, ref handWeight, ref bodyWeight);
            AccumulateWeightCategory(weight.boneIndex2, weight.weight2, boneCategory, ref armWeight, ref handWeight, ref bodyWeight);
            AccumulateWeightCategory(weight.boneIndex3, weight.weight3, boneCategory, ref armWeight, ref handWeight, ref bodyWeight);

            if (handWeight > armWeight)
            {
                vertexCategory[vertex] = 2;
                CleanHandBoneWeight(ref weight, boneCategory, leftHandIndex, rightHandIndex);
                weights[vertex] = weight;
            }
            else if (bodyWeight > armWeight)
            {
                CleanBodyBoneWeight(ref weight, boneCategory, leftShoulderIndex, rightShoulderIndex);
                weights[vertex] = weight;
            }
            else
            {
                vertexCategory[vertex] = 1;
            }
        }

        Vector3[] originalVertices = originalMesh.vertices;
        HashSet<int> leftWristIndices = new HashSet<int>();
        HashSet<int> rightWristIndices = new HashSet<int>();
        HashSet<int> leftShoulderIndices = new HashSet<int>();
        HashSet<int> rightShoulderIndices = new HashSet<int>();

        for (int subMesh = 0; subMesh < floatingMesh.subMeshCount; subMesh++)
        {
            int[] triangles = floatingMesh.GetTriangles(subMesh);
            List<int> cleanTriangles = new List<int>(triangles.Length);
            for (int i = 0; i < triangles.Length; i += 3)
            {
                int t0 = triangles[i];
                int t1 = triangles[i + 1];
                int t2 = triangles[i + 2];
                int c0 = vertexCategory[t0];
                int c1 = vertexCategory[t1];
                int c2 = vertexCategory[t2];

                if (c0 == 1 || c1 == 1 || c2 == 1)
                {
                    bool hasHand = c0 == 2 || c1 == 2 || c2 == 2;
                    bool hasBody = c0 == 0 || c1 == 0 || c2 == 0;
                    if (hasHand)
                    {
                        CollectBoundaryHandVertex(t0, c0, weights, boneCategory, leftWristIndices, rightWristIndices);
                        CollectBoundaryHandVertex(t1, c1, weights, boneCategory, leftWristIndices, rightWristIndices);
                        CollectBoundaryHandVertex(t2, c2, weights, boneCategory, leftWristIndices, rightWristIndices);
                    }
                    else if (hasBody)
                    {
                        CollectBoundaryBodyVertex(t0, c0, t0, t1, t2, weights, boneCategory, leftShoulderIndices, rightShoulderIndices, originalVertices);
                        CollectBoundaryBodyVertex(t1, c1, t0, t1, t2, weights, boneCategory, leftShoulderIndices, rightShoulderIndices, originalVertices);
                        CollectBoundaryBodyVertex(t2, c2, t0, t1, t2, weights, boneCategory, leftShoulderIndices, rightShoulderIndices, originalVertices);
                    }
                    continue;
                }

                if (c0 == c1 && c1 == c2)
                {
                    cleanTriangles.Add(t0);
                    cleanTriangles.Add(t1);
                    cleanTriangles.Add(t2);
                }
            }

            floatingMesh.SetTriangles(cleanTriangles.ToArray(), subMesh);
        }

        floatingMesh.boneWeights = weights;
        floatingMesh.RecalculateBounds();
        bodyRenderer.updateWhenOffscreen = true;
        bodyRenderer.sharedMesh = floatingMesh;
        floatingMeshInitialized = true;

        CreateVisualCaps(
            bodyRenderer,
            originalMesh,
            originalVertices,
            leftWristIndices,
            rightWristIndices,
            leftShoulderIndices,
            rightShoulderIndices,
            leftHandIndex,
            rightHandIndex,
            leftShoulderIndex,
            rightShoulderIndex);
    }

    private void CreateVisualCaps(
        SkinnedMeshRenderer bodyRenderer,
        Mesh originalMesh,
        Vector3[] originalVertices,
        HashSet<int> leftWristIndices,
        HashSet<int> rightWristIndices,
        HashSet<int> leftShoulderIndices,
        HashSet<int> rightShoulderIndices,
        int leftHandIndex,
        int rightHandIndex,
        int leftShoulderIndex,
        int rightShoulderIndex)
    {
        Material capMaterial = bodyRenderer.sharedMaterial;
        int capLayer = stickmanTransform.gameObject.layer;
        Matrix4x4[] bindposes = originalMesh.bindposes;
        List<Renderer> renderers = avatarRenderers != null
            ? new List<Renderer>(avatarRenderers)
            : new List<Renderer>();

        if (leftHandBone != null)
        {
            Matrix4x4 bindPose = leftHandIndex >= 0 && bindposes != null && leftHandIndex < bindposes.Length
                ? bindposes[leftHandIndex]
                : Matrix4x4.identity;
            ComputeOpeningBounds(leftWristIndices, originalVertices, bindPose, out Vector3 centroid, out Vector3 extents);
            GameObject cap = CreateCapObject("LeftWristCap", leftHandBone, centroid, extents, capMaterial, capLayer);
            if (cap != null)
                renderers.Add(cap.GetComponent<Renderer>());
        }

        if (rightHandBone != null)
        {
            Matrix4x4 bindPose = rightHandIndex >= 0 && bindposes != null && rightHandIndex < bindposes.Length
                ? bindposes[rightHandIndex]
                : Matrix4x4.identity;
            ComputeOpeningBounds(rightWristIndices, originalVertices, bindPose, out Vector3 centroid, out Vector3 extents);
            GameObject cap = CreateCapObject("RightWristCap", rightHandBone, centroid, extents, capMaterial, capLayer);
            if (cap != null)
                renderers.Add(cap.GetComponent<Renderer>());
        }

        Transform leftShoulderBone = FindChild(stickmanTransform, "mixamorig:LeftShoulder")
            ?? FindChild(stickmanTransform, "LeftShoulder");
        if (leftShoulderBone != null)
        {
            Matrix4x4 bindPose = leftShoulderIndex >= 0 && bindposes != null && leftShoulderIndex < bindposes.Length
                ? bindposes[leftShoulderIndex]
                : Matrix4x4.identity;
            ComputeOpeningBounds(leftShoulderIndices, originalVertices, bindPose, out Vector3 centroid, out Vector3 extents);
            leftShoulderCap = CreateCapObject("LeftShoulderCap", leftShoulderBone, centroid, extents, capMaterial, capLayer);
        }

        Transform rightShoulderBone = FindChild(stickmanTransform, "mixamorig:RightShoulder")
            ?? FindChild(stickmanTransform, "RightShoulder");
        if (rightShoulderBone != null)
        {
            Matrix4x4 bindPose = rightShoulderIndex >= 0 && bindposes != null && rightShoulderIndex < bindposes.Length
                ? bindposes[rightShoulderIndex]
                : Matrix4x4.identity;
            ComputeOpeningBounds(rightShoulderIndices, originalVertices, bindPose, out Vector3 centroid, out Vector3 extents);
            rightShoulderCap = CreateCapObject("RightShoulderCap", rightShoulderBone, centroid, extents, capMaterial, capLayer);
        }

        avatarRenderers = renderers.ToArray();
        bool isFusionRunning = Runner != null && Runner.IsRunning;
        bool isLocal = isFusionRunning
            ? HasLocalAuthority
            : (Object == null || !Object.IsValid || Object.HasInputAuthority);
        UpdateShoulderCapsVisibility(isLocal);
    }

    private static GameObject CreateCapObject(
        string objectName,
        Transform parentBone,
        Vector3 localPosition,
        Vector3 extents,
        Material material,
        int layer)
    {
        if (parentBone == null)
            return null;

        GameObject capObject = new GameObject(objectName);
        capObject.transform.SetParent(parentBone, false);
        capObject.transform.localPosition = localPosition;
        capObject.transform.localRotation = Quaternion.identity;
        capObject.transform.localScale = Vector3.one;
        capObject.layer = layer;
        capObject.AddComponent<MeshFilter>().sharedMesh =
            GenerateEllipsoidMesh(extents.x, extents.y, extents.z);
        capObject.AddComponent<MeshRenderer>().sharedMaterial = material;
        return capObject;
    }

    private static Mesh GenerateEllipsoidMesh(float radiusX, float radiusY, float radiusZ, int latitudeSegments = 8, int longitudeSegments = 12)
    {
        Mesh mesh = new Mesh { name = "CapMesh" };
        int vertexCount = (latitudeSegments + 1) * (longitudeSegments + 1);
        Vector3[] vertices = new Vector3[vertexCount];
        Vector3[] normals = new Vector3[vertexCount];
        Vector2[] uvs = new Vector2[vertexCount];
        List<int> triangles = new List<int>(latitudeSegments * longitudeSegments * 12);
        float inverseLatitude = 1f / latitudeSegments;
        float inverseLongitude = 1f / longitudeSegments;
        int vertexIndex = 0;

        for (int latitude = 0; latitude <= latitudeSegments; latitude++)
        {
            float theta = latitude * Mathf.PI * inverseLatitude;
            float sinTheta = Mathf.Sin(theta);
            float cosTheta = Mathf.Cos(theta);
            for (int longitude = 0; longitude <= longitudeSegments; longitude++)
            {
                float phi = longitude * 2f * Mathf.PI * inverseLongitude;
                float x = radiusX * sinTheta * Mathf.Cos(phi);
                float y = radiusY * cosTheta;
                float z = radiusZ * sinTheta * Mathf.Sin(phi);
                vertices[vertexIndex] = new Vector3(x, y, z);
                normals[vertexIndex] = new Vector3(
                    radiusX > 0.0001f ? x / (radiusX * radiusX) : 0f,
                    radiusY > 0.0001f ? y / (radiusY * radiusY) : 0f,
                    radiusZ > 0.0001f ? z / (radiusZ * radiusZ) : 0f).normalized;
                uvs[vertexIndex] = new Vector2(longitude * inverseLongitude, latitude * inverseLatitude);
                vertexIndex++;
            }
        }

        for (int latitude = 0; latitude < latitudeSegments; latitude++)
        {
            for (int longitude = 0; longitude < longitudeSegments; longitude++)
            {
                int current = latitude * (longitudeSegments + 1) + longitude;
                int next = current + longitudeSegments + 1;
                triangles.Add(current);
                triangles.Add(current + 1);
                triangles.Add(next);
                triangles.Add(next);
                triangles.Add(current + 1);
                triangles.Add(next + 1);
                triangles.Add(current);
                triangles.Add(next);
                triangles.Add(current + 1);
                triangles.Add(next);
                triangles.Add(next + 1);
                triangles.Add(current + 1);
            }
        }

        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.uv = uvs;
        mesh.triangles = triangles.ToArray();
        mesh.RecalculateBounds();
        return mesh;
    }

    private static void ComputeOpeningBounds(
        HashSet<int> vertexIndices,
        Vector3[] vertices,
        Matrix4x4 bindPose,
        out Vector3 localCentroid,
        out Vector3 extents)
    {
        if (vertexIndices == null || vertexIndices.Count == 0)
        {
            localCentroid = Vector3.zero;
            extents = new Vector3(0.045f, 0.045f, 0.045f);
            return;
        }

        Vector3 sum = Vector3.zero;
        Vector3 minimum = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
        Vector3 maximum = new Vector3(float.MinValue, float.MinValue, float.MinValue);
        foreach (int index in vertexIndices)
        {
            Vector3 boneLocal = bindPose.MultiplyPoint3x4(vertices[index]);
            sum += boneLocal;
            minimum = Vector3.Min(minimum, boneLocal);
            maximum = Vector3.Max(maximum, boneLocal);
        }

        localCentroid = sum / vertexIndices.Count;
        Vector3 size = (maximum - minimum) * 0.5f;
        extents = new Vector3(
            Mathf.Max(0.02f, size.x * 1.2f),
            Mathf.Max(0.02f, size.y * 1.2f),
            Mathf.Max(0.02f, size.z * 1.2f));
    }

    private static void CollectBoundaryHandVertex(
        int vertexIndex,
        int category,
        BoneWeight[] weights,
        int[] boneCategory,
        HashSet<int> leftSet,
        HashSet<int> rightSet)
    {
        if (category != 2)
            return;

        BoneWeight weight = weights[vertexIndex];
        bool isLeft = false;
        bool isRight = false;
        CheckHandSide(weight.boneIndex0, boneCategory, ref isLeft, ref isRight);
        CheckHandSide(weight.boneIndex1, boneCategory, ref isLeft, ref isRight);
        CheckHandSide(weight.boneIndex2, boneCategory, ref isLeft, ref isRight);
        CheckHandSide(weight.boneIndex3, boneCategory, ref isLeft, ref isRight);
        if (isRight)
            rightSet.Add(vertexIndex);
        else
            leftSet.Add(vertexIndex);
    }

    private static void CollectBoundaryBodyVertex(
        int vertexIndex,
        int category,
        int t0,
        int t1,
        int t2,
        BoneWeight[] weights,
        int[] boneCategory,
        HashSet<int> leftSet,
        HashSet<int> rightSet,
        Vector3[] originalVertices)
    {
        if (category != 0)
            return;

        bool isLeft = false;
        bool isRight = false;
        CheckArmSideInTriangle(t0, weights, boneCategory, ref isLeft, ref isRight);
        CheckArmSideInTriangle(t1, weights, boneCategory, ref isLeft, ref isRight);
        CheckArmSideInTriangle(t2, weights, boneCategory, ref isLeft, ref isRight);
        if (!isLeft && !isRight)
        {
            if (originalVertices[vertexIndex].x < 0f)
                isRight = true;
            else
                isLeft = true;
        }

        if (isRight)
            rightSet.Add(vertexIndex);
        else
            leftSet.Add(vertexIndex);
    }

    private static void CheckArmSideInTriangle(
        int vertexIndex,
        BoneWeight[] weights,
        int[] boneCategory,
        ref bool isLeft,
        ref bool isRight)
    {
        BoneWeight weight = weights[vertexIndex];
        CheckArmBoneSide(weight.boneIndex0, weight.weight0, boneCategory, ref isLeft, ref isRight);
        CheckArmBoneSide(weight.boneIndex1, weight.weight1, boneCategory, ref isLeft, ref isRight);
        CheckArmBoneSide(weight.boneIndex2, weight.weight2, boneCategory, ref isLeft, ref isRight);
        CheckArmBoneSide(weight.boneIndex3, weight.weight3, boneCategory, ref isLeft, ref isRight);
    }

    private static void CheckArmBoneSide(
        int boneIndex,
        float weight,
        int[] boneCategory,
        ref bool isLeft,
        ref bool isRight)
    {
        if (weight <= 0.001f || boneIndex < 0 || boneIndex >= boneCategory.Length)
            return;

        if (boneCategory[boneIndex] == 1)
            isLeft = true;
        else if (boneCategory[boneIndex] == 2)
            isRight = true;
    }

    private static void AccumulateWeightCategory(
        int boneIndex,
        float weight,
        int[] boneCategory,
        ref float armWeight,
        ref float handWeight,
        ref float bodyWeight)
    {
        if (weight <= 0f || boneIndex < 0 || boneIndex >= boneCategory.Length)
            return;

        int category = boneCategory[boneIndex];
        if (category == 1 || category == 2)
            armWeight += weight;
        else if (category == 3 || category == 4)
            handWeight += weight;
        else
            bodyWeight += weight;
    }

    private static void CleanHandBoneWeight(
        ref BoneWeight weight,
        int[] boneCategory,
        int fallbackLeftHand,
        int fallbackRightHand)
    {
        bool isLeft = false;
        bool isRight = false;
        CheckHandSide(weight.boneIndex0, boneCategory, ref isLeft, ref isRight);
        CheckHandSide(weight.boneIndex1, boneCategory, ref isLeft, ref isRight);
        CheckHandSide(weight.boneIndex2, boneCategory, ref isLeft, ref isRight);
        CheckHandSide(weight.boneIndex3, boneCategory, ref isLeft, ref isRight);
        if (IsArmBone(weight.boneIndex0, boneCategory)) weight.weight0 = 0f;
        if (IsArmBone(weight.boneIndex1, boneCategory)) weight.weight1 = 0f;
        if (IsArmBone(weight.boneIndex2, boneCategory)) weight.weight2 = 0f;
        if (IsArmBone(weight.boneIndex3, boneCategory)) weight.weight3 = 0f;

        float total = weight.weight0 + weight.weight1 + weight.weight2 + weight.weight3;
        if (total > 0.0001f)
        {
            float inverse = 1f / total;
            weight.weight0 *= inverse;
            weight.weight1 *= inverse;
            weight.weight2 *= inverse;
            weight.weight3 *= inverse;
            return;
        }

        int fallback = isRight ? fallbackRightHand : fallbackLeftHand;
        if (fallback < 0)
            fallback = fallbackLeftHand >= 0 ? fallbackLeftHand : fallbackRightHand;
        if (fallback >= 0)
        {
            weight.boneIndex0 = fallback;
            weight.weight0 = 1f;
        }
    }

    private static void CleanBodyBoneWeight(
        ref BoneWeight weight,
        int[] boneCategory,
        int fallbackLeftShoulder,
        int fallbackRightShoulder)
    {
        if (IsArmBone(weight.boneIndex0, boneCategory)) weight.weight0 = 0f;
        if (IsArmBone(weight.boneIndex1, boneCategory)) weight.weight1 = 0f;
        if (IsArmBone(weight.boneIndex2, boneCategory)) weight.weight2 = 0f;
        if (IsArmBone(weight.boneIndex3, boneCategory)) weight.weight3 = 0f;
        float total = weight.weight0 + weight.weight1 + weight.weight2 + weight.weight3;
        if (total > 0.0001f)
        {
            float inverse = 1f / total;
            weight.weight0 *= inverse;
            weight.weight1 *= inverse;
            weight.weight2 *= inverse;
            weight.weight3 *= inverse;
            return;
        }

        int fallback = fallbackLeftShoulder >= 0
            ? fallbackLeftShoulder
            : fallbackRightShoulder >= 0 ? fallbackRightShoulder : 0;
        weight.boneIndex0 = fallback;
        weight.weight0 = 1f;
    }

    private static void CheckHandSide(
        int boneIndex,
        int[] boneCategory,
        ref bool isLeft,
        ref bool isRight)
    {
        if (boneIndex < 0 || boneIndex >= boneCategory.Length)
            return;

        if (boneCategory[boneIndex] == 3)
            isLeft = true;
        else if (boneCategory[boneIndex] == 4)
            isRight = true;
    }

    private static bool IsArmBone(int boneIndex, int[] boneCategory)
    {
        if (boneIndex < 0 || boneIndex >= boneCategory.Length)
            return false;

        return boneCategory[boneIndex] == 1 || boneCategory[boneIndex] == 2;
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
        registeredStateManager = null;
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
            EnsureUniqueColorSlot();
            CaptureLocalPose();
        }

        if (HasLocalAuthority)
            UpdateCameraOffsetHeight();

        ConfigureRigForAuthority();
        if (HasLocalAuthority && !cityLobbyDisplayInitializationStarted)
        {
            cityLobbyDisplayInitializationStarted = true;
            StartCoroutine(InitializeCityLobbyDisplayWhenReady());
        }
        registeredStateManager = GameStateManager.Instance;
        registeredStateManager?.RegisterNetworkPlayer(this);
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
        if (Object.HasStateAuthority && HasPlayerAuthority && Runner.Tick % 32 == 0)
            EnsureUniqueColorSlot();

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
        NetworkMoveSpeed = avatarLegScript != null ? avatarLegScript.CurrentNormalizedSpeed : 0f;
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
            Vector3 worldPosition = leftHand.TransformPoint(leftHandPositionOffset);
            NetworkLeftHandPosition = transform.InverseTransformPoint(worldPosition);
            NetworkLeftHandRotation =
                Quaternion.Inverse(transform.rotation) * leftHand.rotation * Quaternion.Euler(leftHandRotationOffset);
        }

        if (ikRightHandTarget != null)
        {
            NetworkRightHandPosition = ikRightHandTarget.position;
            NetworkRightHandRotation = ikRightHandTarget.rotation;
        }
        else if (rightHand != null)
        {
            Vector3 worldPosition = rightHand.TransformPoint(rightHandPositionOffset);
            NetworkRightHandPosition = transform.InverseTransformPoint(worldPosition);
            NetworkRightHandRotation =
                Quaternion.Inverse(transform.rotation) * rightHand.rotation * Quaternion.Euler(rightHandRotationOffset);
        }
    }

    public override void Render()
    {
        if (Object == null || !Object.IsValid)
        {
            return;
        }

        if (HasPlayerAuthority && !ReferenceEquals(registeredStateManager, GameStateManager.Instance))
        {
            registeredStateManager = GameStateManager.Instance;
            registeredStateManager?.RegisterNetworkPlayer(this);
        }
        UpdateHandRoles();
        ApplyAvatarColor();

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

        if (head != null)
            UpdateBodyPositionAndRotation(head.position, head.rotation);
    }

    private void LateUpdate()
    {
        if (useFloatingHands)
            ApplyFloatingHandBones();

        if (Object != null && Object.IsValid)
            LogIkDiagnostics();
    }

    private void ApplyFloatingHandBones()
    {
        if (leftHandBone != null && ikLeftHandTarget != null)
            leftHandBone.SetPositionAndRotation(ikLeftHandTarget.position, ikLeftHandTarget.rotation);

        if (rightHandBone != null && ikRightHandTarget != null)
            rightHandBone.SetPositionAndRotation(ikRightHandTarget.position, ikRightHandTarget.rotation);
    }

    private void ApplyLocalHandTargets()
    {
        if (leftHand != null && ikLeftHandTarget != null)
        {
            Vector3 leftPosition = leftHand.TransformPoint(leftHandPositionOffset);
            Quaternion leftRotation = leftHand.rotation * Quaternion.Euler(leftHandRotationOffset);
            ikLeftHandTarget.SetPositionAndRotation(leftPosition, leftRotation);
        }

        if (rightHand != null && ikRightHandTarget != null)
        {
            Vector3 rightPosition = rightHand.TransformPoint(rightHandPositionOffset);
            Quaternion rightRotation = rightHand.rotation * Quaternion.Euler(rightHandRotationOffset);
            ikRightHandTarget.SetPositionAndRotation(rightPosition, rightRotation);
        }
    }

    private void ApplyRemoteHandTargets()
    {
        if (ikLeftHandTarget != null && NetworkLeftHandPosition != Vector3.zero)
            ikLeftHandTarget.SetPositionAndRotation(NetworkLeftHandPosition, NetworkLeftHandRotation);

        if (ikRightHandTarget != null && NetworkRightHandPosition != Vector3.zero)
            ikRightHandTarget.SetPositionAndRotation(NetworkRightHandPosition, NetworkRightHandRotation);
    }

    private void EnsureRigBuilt()
    {
        if (rigBuilder == null)
            return;

        if (mixamoAnimator != null && !mixamoAnimator.enabled)
            mixamoAnimator.enabled = true;

        if (!rigBuilder.enabled)
            rigBuilder.enabled = true;

        if (!rigBuilder.graph.IsValid() && !rigBuilder.Build())
            Debug.LogError("FourSquareFusionPlayer could not build the Animation Rigging graph.", this);
    }

    private void LogIkDiagnostics()
    {
        if (!logIkDiagnostics || Time.unscaledTime < nextIkDiagnosticTime)
            return;

        nextIkDiagnosticTime = Time.unscaledTime + Mathf.Max(0.01f, ikDiagnosticInterval);
        if (leftHand == null || ikLeftHandTarget == null ||
            rightHand == null || ikRightHandTarget == null)
        {
            Debug.LogWarning("IK diagnostic skipped because a hand or IK target is not assigned.", this);
            return;
        }

        Debug.Log(
            $"IK hands | left source: {leftHand.position}, left target: {ikLeftHandTarget.position}, " +
            $"right source: {rightHand.position}, right target: {ikRightHandTarget.position}",
            this);
    }

    private void UpdateBodyPositionAndRotation(Vector3 headPosition, Quaternion headRotation)
    {
        if (stickmanTransform == null)
            return;

        Vector3 bodyPosition = headPosition;
        bodyPosition.y = transform.position.y;
        stickmanTransform.position = bodyPosition;

        Vector3 forward = headRotation * Vector3.forward;
        forward.y = 0f;
        if (forward.sqrMagnitude > 0.001f)
            stickmanTransform.rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
    }

    private void UpdateLegLocomotion()
    {
        if (avatarLegScript != null) return;
        if (mixamoAnimator == null || !hasSpeedParameter)
            return;

        Vector3 displacement = transform.position - lastRootPosition;
        displacement.y = 0f;
        float speed = Time.deltaTime > 0f ? displacement.magnitude / Time.deltaTime : 0f;
        lastRootPosition = transform.position;
        mixamoAnimator.SetFloat("Speed", speed);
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
    public void RPC_PlayBallHaptic(int handSideValue, bool isOutHaptic)
    {
        if (!HasLocalAuthority)
            return;

        if (!System.Enum.IsDefined(typeof(BallHandSide), handSideValue))
        {
            Debug.LogWarning($"Ignoring haptic request with invalid hand side {handSideValue}.", this);
            return;
        }

        BallHandSide handSide = (BallHandSide)handSideValue;
        if (handSide == BallHandSide.Unknown)
        {
            Debug.LogWarning("Ignoring haptic request because the hitting hand side is unknown.", this);
            return;
        }

        XRNode node = handSide == BallHandSide.Left ? XRNode.LeftHand : XRNode.RightHand;
        InputDevice device = InputDevices.GetDeviceAtXRNode(node);
        if (!device.isValid ||
            !device.TryGetHapticCapabilities(out HapticCapabilities capabilities) ||
            !capabilities.supportsImpulse)
        {
            WarnHapticsUnavailable(handSide);
            return;
        }

        float amplitude = Mathf.Clamp01(isOutHaptic ? outHapticAmplitude : normalHitHapticAmplitude);
        float duration = Mathf.Max(0f, isOutHaptic ? outHapticDuration : normalHitHapticDuration);
        if (!device.SendHapticImpulse(0u, amplitude, duration))
            WarnHapticsUnavailable(handSide);
    }

    private void WarnHapticsUnavailable(BallHandSide handSide)
    {
        if (hapticWarningLogged) return;

        hapticWarningLogged = true;
        Debug.LogWarning(
            $"The local {handSide.ToString().ToLowerInvariant()} XR controller is unavailable or does not support impulse haptics.",
            this);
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
        CharacterController controller = GetComponent<CharacterController>();
        if (controller != null)
            controller.enabled = isLocal;
        else
            Debug.LogError("VR Player requires a CharacterController for locomotion.", this);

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
                || typeName == "ContinuousTurnProvider" || typeName == "LocomotionMediator"
                || typeName == "XRBodyTransformer")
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
        if (Time.time >= nextBallCollisionLayerRefresh)
        {
            BallPhysicsTuning.ConfigurePlayerColliders(this);
            nextBallCollisionLayerRefresh = Time.time + 0.5f;
        }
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

        UpdateCameraOffsetHeight();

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

    private void UpdateCameraOffsetHeight()
    {
        if (xrOrigin == null || xrOrigin.CameraFloorOffsetObject == null) return;

        float offsetHeight = xrOrigin.CameraYOffset;
        SubsystemManager.GetSubsystems(inputSubsystems);
        foreach (XRInputSubsystem inputSubsystem in inputSubsystems)
        {
            if (inputSubsystem == null || !inputSubsystem.running) continue;

            TrackingOriginModeFlags trackingOriginMode = inputSubsystem.GetTrackingOriginMode();
            if (trackingOriginMode == TrackingOriginModeFlags.Floor)
            {
                offsetHeight = 0f;
                break;
            }

            if (trackingOriginMode == TrackingOriginModeFlags.Device
                || trackingOriginMode == TrackingOriginModeFlags.Unbounded)
            {
                break;
            }
        }

        Transform offsetTransform = xrOrigin.CameraFloorOffsetObject.transform;
        Vector3 localPosition = offsetTransform.localPosition;
        if (Mathf.Approximately(localPosition.y, offsetHeight)) return;

        localPosition.y = offsetHeight;
        offsetTransform.localPosition = localPosition;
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
