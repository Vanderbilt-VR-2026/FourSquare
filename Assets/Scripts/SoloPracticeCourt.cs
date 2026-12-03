using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

public enum PracticeTargetSpread { FourPoint, NinePoint, Continuous }

[DisallowMultipleComponent]
public sealed class SoloPracticeCourt : MonoBehaviour
{
    private static readonly List<SoloPracticeCourt> activeCourts = new List<SoloPracticeCourt>();
    [Header("Court")]
    [SerializeField, Min(2f)] private float courtSize = 7.5f;
    [SerializeField, Range(1, 3)] private int playerSquare = 3;
    [SerializeField, Min(0f)] private float insideLineTolerance = 0.04f;
    [SerializeField, Min(0f)] private float perimeterTolerance = 0.05f;
    [Tooltip("For a solo session only: move the local Fusion rig to the green square once it spawns.")]
    [SerializeField] private bool moveLocalPlayerToPracticeOnStart;
    [Header("Tuning Panel Style (optional, same assets as the Room Code UI)")]
    [SerializeField] private Sprite panelSprite;
    [SerializeField] private Sprite panelOutlineSprite;
    [SerializeField] private TMP_FontAsset panelBodyFont;
    [SerializeField] private TMP_FontAsset panelEmphasisFont;
    [Header("Hit Feedback (same clips as the main Ball prefab)")]
    [SerializeField] private AudioClip practiceHitClip;
    [SerializeField] private AudioClip practiceBounceClip;
    [Header("Auto Serve")]
    [Tooltip("Auto-serve only runs while the headset is within this distance of the court. Serve Now ignores it.")]
    [SerializeField, Min(1f)] private float autoServeRadius = 15f;
    [SerializeField, Min(0f)] private float firstServeDelay = 2f;
    [SerializeField, Range(1f, 5f)] private float autoServeInterval = 1.5f;
    [SerializeField] private bool autoRallyReturn;
    [Header("Ball Tuning")]
    [SerializeField, Range(0.3f, 0.85f)] private float bounceRestitution = 0.55f;
    [SerializeField, Range(0.25f, 1.25f)] private float flightMultiplier = 1f;
    [SerializeField, Range(0.35f, 1.3f)] private float arcApexHeight = 0.6f;
    [SerializeField, Range(0.5f, 1.5f)] private float gravityScale = 1f;
    [SerializeField] private PracticeTargetSpread targetSpread = PracticeTargetSpread.Continuous;
    [SerializeField, Range(0.05f, 1.5f)] private float targetEdgeMargin = 0.9f;
    [SerializeField, Range(0f, 1f)] private float swingAimSensitivity = 0.7f;
    [Header("Hand Hits")]
    [SerializeField, Min(0f)] private float minimumHandSpeed = 0.45f;
    [SerializeField, Range(0.08f, 0.35f)] private float hitRadius = 0.32f;
    [SerializeField, Min(0f)] private float hitCooldown = 0.25f;

    private Rigidbody ball;
    private BallHitFeedback feedback;
    private SphereCollider ballCollider;
    private Collider floorCollider;
    private TextMeshPro status;
    private Material courtMaterial;
    private Material playerSquareMaterial;
    private Material lineMaterial;
    private Material ballMaterial;
    private PhysicsMaterial bounceMaterial;
    private float nextCameraCheckTime;
    private float nextRejectLogTime;
    private Vector3 previousBallPosition;
    private bool hasSweepPosition;
    private bool rallyActive;
    private bool bouncedSinceHit;
    private int lastHitterSquare;
    private int receiverSquare;
    private float nextServeTime;
    private float lastPointEndTime;
    private bool waitingAfterPoint;
    private float nextHitTime;
    private float lastBounceTime = float.NegativeInfinity;
    private const float BallRadius = 0.225f;
    private Vector3 preCollisionVelocity;
    private float activeGravityScale = 1f;
    private float activeFlightMultiplier = 1f;

    public float BounceRestitution { get => bounceRestitution; set => bounceRestitution = Mathf.Clamp(value, 0.3f, 0.85f); }
    public float FlightMultiplier { get => flightMultiplier; set => flightMultiplier = Mathf.Clamp(value, 0.25f, 1.25f); }
    public float ArcApexHeight { get => arcApexHeight; set => arcApexHeight = Mathf.Clamp(value, 0.35f, 1.3f); }
    public float GravityScale { get => gravityScale; set => gravityScale = Mathf.Clamp(value, 0.5f, 1.5f); }
    public float HitRadius { get => hitRadius; set => hitRadius = Mathf.Clamp(value, 0.08f, 0.35f); }
    public float SwingAimSensitivity { get => swingAimSensitivity; set => swingAimSensitivity = Mathf.Clamp01(value); }
    public float AutoServeInterval
    {
        get => autoServeInterval;
        set
        {
            autoServeInterval = Mathf.Clamp(value, 1f, 5f);
            if (waitingAfterPoint)
                nextServeTime = lastPointEndTime + autoServeInterval;
        }
    }
    public float TargetEdgeMargin { get => targetEdgeMargin; set => targetEdgeMargin = Mathf.Clamp(value, 0.05f, Mathf.Min(1.5f, courtSize * 0.25f - 0.01f)); }
    public PracticeTargetSpread TargetSpread { get => targetSpread; set => targetSpread = value; }
    public bool AutoRallyReturn { get => autoRallyReturn; set => autoRallyReturn = value; }
    public float CourtSize => courtSize;

    private void Start()
    {
        if (Mathf.Abs(Physics.gravity.y) < 0.001f)
        {
            Debug.LogError("Solo practice requires vertical gravity.", this);
            enabled = false;
            return;
        }
        BuildCourt();
        if (enabled)
            gameObject.AddComponent<SoloPracticeTuningPanel>().Initialize(this, panelSprite,
                panelOutlineSprite, panelBodyFont, panelEmphasisFont);
        nextServeTime = Time.time + firstServeDelay;
        if (ball != null)
            ParkBall();
        SetStatus("Waiting for auto-serve");
        if (enabled && moveLocalPlayerToPracticeOnStart)
            StartCoroutine(MoveLocalPlayerWhenReady());
    }

    private IEnumerator MoveLocalPlayerWhenReady()
    {
        float deadline = Time.realtimeSinceStartup + 15f;
        while (Time.realtimeSinceStartup < deadline)
        {
            FourSquareFusionPlayer[] players = FindObjectsByType<FourSquareFusionPlayer>(FindObjectsSortMode.None);
            foreach (FourSquareFusionPlayer player in players)
            {
                if (player == null || !player.IsLocallyOwned)
                    continue;
                Vector3 position = transform.TransformPoint(SquareCenter(playerSquare));
                Vector3 facing = Vector3.ProjectOnPlane(transform.position - position, Vector3.up);
                player.TeleportLocalRig(position, Quaternion.LookRotation(facing, Vector3.up));
                yield break;
            }
            yield return new WaitForSecondsRealtime(0.1f);
        }
        Debug.LogError("Solo practice could not find a locally owned Fusion player within 15 seconds.", this);
    }

    private void BuildCourt()
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
        {
            Debug.LogError("Solo practice requires the URP Lit shader.", this);
            enabled = false;
            return;
        }
        courtMaterial = new Material(shader) { color = new Color(0.22f, 0.35f, 0.48f) };
        playerSquareMaterial = new Material(shader) { color = new Color(0.2f, 0.65f, 0.3f) };
        lineMaterial = new Material(shader) { color = Color.white };
        ballMaterial = new Material(shader) { color = new Color(1f, 0.75f, 0.15f) };
        bounceMaterial = new PhysicsMaterial("Solo Practice Bounce")
        {
            bounciness = 0f,
            bounceCombine = PhysicsMaterialCombine.Minimum,
            dynamicFriction = 0f,
            staticFriction = 0f
        };

        GameObject floor = CreateBox("Practice Floor", new Vector3(0f, -0.05f, 0f),
            new Vector3(courtSize + perimeterTolerance * 2f, 0.1f,
                courtSize + perimeterTolerance * 2f), courtMaterial);
        floorCollider = floor.GetComponent<Collider>();
        floorCollider.sharedMaterial = bounceMaterial;
        Vector3 playerCenter = SquareCenter(playerSquare);
        playerCenter.y = 0.002f;
        GameObject playerMark = CreateBox("Player Square", playerCenter,
            new Vector3(courtSize * 0.5f, 0.004f, courtSize * 0.5f), playerSquareMaterial);
        Destroy(playerMark.GetComponent<Collider>());
        CreateLine("Inside X Line", new Vector3(0f, 0.006f, 0f), new Vector3(0.06f, 0.012f, courtSize));
        CreateLine("Inside Z Line", new Vector3(0f, 0.006f, 0f), new Vector3(courtSize, 0.012f, 0.06f));
        float edge = courtSize * 0.5f;
        CreateLine("West Edge", new Vector3(-edge, 0.006f, 0f), new Vector3(0.05f, 0.012f, courtSize));
        CreateLine("East Edge", new Vector3(edge, 0.006f, 0f), new Vector3(0.05f, 0.012f, courtSize));
        CreateLine("North Edge", new Vector3(0f, 0.006f, edge), new Vector3(courtSize, 0.012f, 0.05f));
        CreateLine("South Edge", new Vector3(0f, 0.006f, -edge), new Vector3(courtSize, 0.012f, 0.05f));

        GameObject ballObject = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        ballObject.name = "Practice Ball";
        ballObject.transform.SetParent(transform, false);
        ballObject.transform.localScale = Vector3.one * (BallRadius * 2f);
        BallPhysicsTuning.ConfigureBallLayer(ballObject);
        // The physics root keeps the collider; squash-and-stretch only scales this visual child.
        Destroy(ballObject.GetComponent<MeshRenderer>());
        Destroy(ballObject.GetComponent<MeshFilter>());
        GameObject visual = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        visual.name = "BallVisual";
        visual.transform.SetParent(ballObject.transform, false);
        visual.layer = ballObject.layer;
        Destroy(visual.GetComponent<Collider>());
        visual.GetComponent<Renderer>().sharedMaterial = ballMaterial;
        EnsureCameraRendersLayer(ballObject.layer);
        feedback = ballObject.AddComponent<BallHitFeedback>();
        feedback.Initialize(visual.transform, BallRadius, practiceHitClip, practiceBounceClip, 0.8f);
        ballCollider = ballObject.GetComponent<SphereCollider>();
        ballCollider.sharedMaterial = bounceMaterial;
        ball = ballObject.AddComponent<Rigidbody>();
        ball.isKinematic = true;
        ball.interpolation = RigidbodyInterpolation.Interpolate;
        SoloPracticeBall detector = ballObject.AddComponent<SoloPracticeBall>();
        detector.Initialize(this);
        activeCourts.Add(this);

        GameObject board = new GameObject("Practice Status");
        board.transform.SetParent(transform, false);
        board.transform.localPosition = new Vector3(0f, 1.8f, -edge - 0.7f);
        status = board.AddComponent<TextMeshPro>();
        status.rectTransform.sizeDelta = new Vector2(4f, 1f);
        status.fontSize = 2.4f;
        status.alignment = TextAlignmentOptions.Center;
        status.color = Color.white;
        IgnoreOtherCollisions();
    }

    private GameObject CreateBox(string objectName, Vector3 position, Vector3 scale, Material material)
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.name = objectName;
        box.transform.SetParent(transform, false);
        box.transform.localPosition = position;
        box.transform.localScale = scale;
        box.GetComponent<Renderer>().sharedMaterial = material;
        return box;
    }

    private void CreateLine(string objectName, Vector3 position, Vector3 scale)
    {
        GameObject line = CreateBox(objectName, position, scale, lineMaterial);
        Destroy(line.GetComponent<Collider>());
    }

    private void IgnoreOtherCollisions()
    {
        Collider[] colliders = FindObjectsByType<Collider>(FindObjectsSortMode.None);
        foreach (Collider other in colliders)
        {
            if (other == null || !other.enabled || !other.gameObject.activeInHierarchy ||
                other == ballCollider || other == floorCollider)
                continue;
            Physics.IgnoreCollision(ballCollider, other);
            if (other.GetComponentInParent<FoursquareBall>() != null)
                Physics.IgnoreCollision(floorCollider, other);
        }

    }

    public static void IgnoreMainBall(NetworkBallController mainBall)
    {
        if (mainBall == null)
            return;
        Collider[] colliders = mainBall.GetComponentsInChildren<Collider>(true);
        foreach (SoloPracticeCourt practice in activeCourts)
        {
            if (practice == null || practice.ballCollider == null || practice.floorCollider == null)
                continue;
            foreach (Collider other in colliders)
            {
                if (other == null || !other.enabled || !other.gameObject.activeInHierarchy)
                    continue;
                Physics.IgnoreCollision(practice.ballCollider, other);
                Physics.IgnoreCollision(practice.floorCollider, other);
            }
        }
    }

    private void Update()
    {
        if (ball == null)
            return;
        if (Time.unscaledTime >= nextCameraCheckTime)
        {
            nextCameraCheckTime = Time.unscaledTime + 1f;
            EnsureCameraRendersLayer(ball.gameObject.layer);
            EnsureCameraRendersLayer(LayerMask.NameToLayer("FourSquarePlayer"));
        }
        if (!rallyActive && Time.time >= nextServeTime)
        {
            if (HeadsetNearCourt())
                Serve();
            else
                nextServeTime = Time.time + 0.5f;
        }
        if (status != null && Camera.main != null)
        {
            Vector3 direction = status.transform.position - Camera.main.transform.position;
            if (direction.sqrMagnitude > 0.001f)
                status.transform.rotation = Quaternion.LookRotation(direction, Vector3.up);
        }
    }

    private void LateUpdate()
    {
        if (!rallyActive || ball == null)
            return;
        Vector3 position = ball.transform.position;
        if (hasSweepPosition && lastHitterSquare != playerSquare && Time.time >= nextHitTime)
        {
            foreach (BallHandMarker hand in BallHandMarker.ActiveHands)
            {
                if (hand == null)
                    continue;
                FourSquareFusionPlayer owner = hand.GetComponentInParent<FourSquareFusionPlayer>();
                if (owner != null && !owner.IsLocallyOwned)
                    continue;
                bool near = hand.IntersectsSweep(previousBallPosition, position, hitRadius, out _, out _);
                if (!near)
                    continue;
                if (!hand.CanDetectHits || hand.SweepVelocity.magnitude < minimumHandSpeed)
                {
                    if (Time.time >= nextRejectLogTime)
                    {
                        nextRejectLogTime = Time.time + 1f;
                        Debug.Log($"[Solo Practice] Hand near ball but rejected: canDetect={hand.CanDetectHits}, " +
                            $"speed={hand.SweepVelocity.magnitude:0.00} (min {minimumHandSpeed:0.00}).", this);
                    }
                    continue;
                }
                ReturnHit(hand);
                break;
            }
        }
        previousBallPosition = ball.transform.position;
        hasSweepPosition = true;
    }

    private void FixedUpdate()
    {
        if (!rallyActive || ball == null)
            return;
        preCollisionVelocity = ball.linearVelocity;
        BallPhysicsTuning.ApplyGravity(ball, activeGravityScale, activeFlightMultiplier);
        Vector3 local = transform.InverseTransformPoint(ball.position);
        float half = courtSize * 0.5f + perimeterTolerance;
        bool outside = Mathf.Abs(local.x) > half || Mathf.Abs(local.z) > half;
        if (outside && (bouncedSinceHit || local.y <= BallRadius))
            EndPoint("Out: Out of Bounds");
        else if (local.y < -4f)
            EndPoint("Out: Out of Bounds");
    }

    public void ServeNow()
    {
        if (ball == null || !enabled)
            return;
        if (rallyActive)
            EndPoint("Ball reset");
        Serve();
    }

    private bool HeadsetNearCourt()
    {
        Camera camera = Camera.main;
        return camera == null ||
            (camera.transform.position - transform.position).sqrMagnitude <= autoServeRadius * autoServeRadius;
    }

    // Keeps the ball visible and hovering above the King square between serves.
    private void ParkBall()
    {
        Vector3 origin = SquareCenter(4);
        origin.y = 1.25f;
        ball.isKinematic = true;
        ball.position = transform.TransformPoint(origin);
        ball.rotation = Quaternion.identity;
        ball.transform.position = ball.position;
    }

    private void EnsureCameraRendersLayer(int layer)
    {
        foreach (Camera camera in Camera.allCameras)
        {
            if (layer < 0 || camera == null || camera.targetTexture != null ||
                (camera.cullingMask & (1 << layer)) != 0)
                continue;
            Debug.LogWarning($"Camera '{camera.name}' did not render layer {LayerMask.LayerToName(layer)}; enabling it so the practice ball is visible.", camera);
            camera.cullingMask |= 1 << layer;
        }
    }

    private void Serve()
    {
        IgnoreOtherCollisions();
        Vector3 origin = SquareCenter(4);
        origin.y = 1.25f;
        Vector3 target = ChooseTarget(playerSquare, Vector3.zero, false);
        Vector3 worldOrigin = transform.TransformPoint(origin);
        Vector3 worldTarget = transform.TransformPoint(target);
        float serveSpeed = Random.Range(0.8f, 7.5f);
        if (!CourtTargetManager.TryCalculateLaunchVelocity(worldOrigin, worldTarget, serveSpeed, 0.8f, 7.5f,
                0.05f, 10f, out Vector3 velocity, arcApexHeight, gravityScale, flightMultiplier))
        {
            Debug.LogError("Cannot calculate a practice serve arc; check gravity and court settings.", this);
            enabled = false;
            return;
        }
        ball.isKinematic = true;
        ball.position = worldOrigin;
        ball.rotation = Quaternion.identity;
        ball.isKinematic = false;
        ball.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        ball.useGravity = true;
        activeGravityScale = gravityScale;
        activeFlightMultiplier = flightMultiplier;
        ball.linearVelocity = velocity;
        ball.angularVelocity = Vector3.zero;
        lastHitterSquare = 4;
        receiverSquare = 0;
        bouncedSinceHit = false;
        rallyActive = true;
        waitingAfterPoint = false;
        hasSweepPosition = false;
        SetStatus("Auto-serve");
    }

    private Vector3 SquareCenter(int square)
    {
        float offset = courtSize * 0.25f;
        switch (square)
        {
            case 1: return new Vector3(offset, 0f, -offset);
            case 2: return new Vector3(-offset, 0f, -offset);
            case 3: return new Vector3(offset, 0f, offset);
            default: return new Vector3(-offset, 0f, offset);
        }
    }

    private void ReturnHit(BallHandMarker hand)
    {
        float speed = hand.SweepVelocity.magnitude;
        Bounds localBounds = new Bounds(Vector3.zero, new Vector3(courtSize, 0f, courtSize));
        Vector3 origin = ball.position;
        Vector3 localOrigin = transform.InverseTransformPoint(origin);
        Vector3 handDirection = Vector3.ProjectOnPlane(transform.InverseTransformDirection(hand.SweepVelocity), Vector3.up);
        Vector3 automaticDirection = Vector3.ProjectOnPlane(SquareCenter(4) - localOrigin, Vector3.up);
        Vector3 targetDirection = Vector3.Lerp(automaticDirection.normalized, handDirection.normalized, swingAimSensitivity);
        if (!CourtTargetManager.TrySelectGuidedTarget(localBounds, BallRadius, 0.08f, 0.8f, 7.5f,
                48f, playerSquare - 1, localOrigin, targetDirection, speed, true, 15,
                out CourtTargetManager.TargetSelection selection))
        {
            Debug.LogError($"Cannot select practice return target: {selection.failureReason}", this);
            return;
        }
        Vector3 target = transform.TransformPoint(ChooseTarget(selection.targetSquare + 1,
            handDirection, true));
        if (!CourtTargetManager.TryCalculateLaunchVelocity(origin, target, speed, 0.8f, 7.5f,
                0.05f, 10f, out Vector3 velocity, arcApexHeight, gravityScale, flightMultiplier))
        {
            Debug.LogError("Cannot calculate a practice return arc; check gravity and court settings.", this);
            return;
        }
        activeGravityScale = gravityScale;
        activeFlightMultiplier = flightMultiplier;
        ball.linearVelocity = velocity;
        ball.angularVelocity = Vector3.zero;
        lastHitterSquare = playerSquare;
        receiverSquare = 0;
        bouncedSinceHit = false;
        nextHitTime = Time.time + hitCooldown;
        if (feedback != null)
            feedback.PlayHit(origin, ball.linearVelocity, hand.HandSide, speed);
        SetStatus("Return Hit Registered");
    }

    public void OnBallFloorContact(Collision collision)
    {
        if (!rallyActive || collision.collider != floorCollider ||
            Mathf.Approximately(lastBounceTime, Time.fixedTime))
            return;
        lastBounceTime = Time.fixedTime;
        BallPhysicsTuning.ApplyBounce(ball, preCollisionVelocity, bounceRestitution);
        if (feedback != null)
            feedback.PlayBounce(preCollisionVelocity.magnitude);
        if (bouncedSinceHit)
        {
            EndPoint("Out: Double Bounce");
            return;
        }
        Vector3 local = transform.InverseTransformPoint(collision.GetContact(0).point);
        float half = courtSize * 0.5f;
        if (Mathf.Abs(local.x) > half + perimeterTolerance || Mathf.Abs(local.z) > half + perimeterTolerance)
        {
            EndPoint("Out: Out of Bounds");
            return;
        }
        if (Mathf.Abs(local.x) <= insideLineTolerance || Mathf.Abs(local.z) <= insideLineTolerance)
        {
            EndPoint("Out: Inside Line");
            return;
        }
        int square = local.x >= 0f ? (local.z >= 0f ? 3 : 1) : (local.z >= 0f ? 4 : 2);
        if (square == lastHitterSquare)
        {
            EndPoint("Out: Self Bounce");
            return;
        }
        receiverSquare = square;
        bouncedSinceHit = true;
        if (lastHitterSquare == playerSquare && autoRallyReturn)
            LaunchOpponentReturn(square);
        else if (lastHitterSquare == playerSquare)
            EndPoint("Valid Bounce");
        else
            SetStatus("Valid Bounce");
    }

    private Vector3 ChooseTarget(int square, Vector3 direction, bool useAim)
    {
        Vector3 center = SquareCenter(square);
        if (!useAim)
            center = Vector3.Lerp(center, new Vector3(0f, center.y, 0f), 0.15f);
        float extent = Mathf.Max(0.01f, courtSize * 0.25f - targetEdgeMargin);
        Vector2 random = new Vector2(Random.Range(-extent, extent), Random.Range(-extent, extent));
        Vector2 aim = new Vector2(direction.x, direction.z);
        if (aim.sqrMagnitude > 0.0001f)
            aim = aim.normalized * extent;
        Vector2 point = useAim ? Vector2.Lerp(random, aim, swingAimSensitivity) : random;
        if (targetSpread != PracticeTargetSpread.Continuous)
        {
            if (targetSpread == PracticeTargetSpread.FourPoint)
                point = new Vector2(point.x < 0f ? -extent : extent, point.y < 0f ? -extent : extent);
            else
                point = new Vector2(Mathf.Round(point.x / extent) * extent, Mathf.Round(point.y / extent) * extent);
        }
        return center + new Vector3(point.x, BallRadius, point.y);
    }

    private void LaunchOpponentReturn(int opponentSquare)
    {
        Vector3 target = transform.TransformPoint(ChooseTarget(playerSquare, Vector3.zero, false));
        // Launch from hand height so the return gets a full upward arc instead of skimming the floor.
        Vector3 returnOrigin = ball.position;
        returnOrigin.y = Mathf.Max(returnOrigin.y, transform.position.y + 1.1f);
        ball.position = returnOrigin;
        ball.transform.position = returnOrigin;
        if (!CourtTargetManager.TryCalculateLaunchVelocity(returnOrigin, target, Random.Range(2.5f, 5f), 0.8f, 7.5f,
                0.05f, 10f, out Vector3 velocity, arcApexHeight, gravityScale, flightMultiplier))
        {
            Debug.LogError("Cannot calculate the practice opponent return.", this);
            EndPoint("Out: Return launch failed");
            return;
        }
        activeGravityScale = gravityScale;
        activeFlightMultiplier = flightMultiplier;
        ball.linearVelocity = velocity;
        ball.angularVelocity = Vector3.zero;
        lastHitterSquare = opponentSquare;
        receiverSquare = 0;
        bouncedSinceHit = false;
        SetStatus("Opponent Return");
    }

    public void OnBallFloorStay(Collision collision)
    {
        if (rallyActive && ball != null && !ball.isKinematic &&
            ball.linearVelocity.sqrMagnitude <= 0.04f &&
            Time.fixedTime - lastBounceTime >= 0.3f)
            OnBallFloorContact(collision);
    }

    private void EndPoint(string message)
    {
        if (!rallyActive)
            return;
        rallyActive = false;
        ball.linearVelocity = Vector3.zero;
        ball.angularVelocity = Vector3.zero;
        ParkBall();
        lastPointEndTime = Time.time;
        waitingAfterPoint = true;
        nextServeTime = lastPointEndTime + autoServeInterval;
        SetStatus(message);
    }

    private void SetStatus(string message)
    {
        if (status != null)
            status.text = "SOLO PRACTICE (GREEN SQUARE)\n" + message;
        Debug.Log("[Solo Practice] " + message, this);
    }

    private void OnDestroy()
    {
        activeCourts.Remove(this);
        if (courtMaterial != null) Destroy(courtMaterial);
        if (playerSquareMaterial != null) Destroy(playerSquareMaterial);
        if (lineMaterial != null) Destroy(lineMaterial);
        if (ballMaterial != null) Destroy(ballMaterial);
        if (bounceMaterial != null) Destroy(bounceMaterial);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.cyan;
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.DrawWireCube(Vector3.zero, new Vector3(courtSize, 0.1f, courtSize));
    }
}

public sealed class SoloPracticeBall : MonoBehaviour
{
    private SoloPracticeCourt court;

    public void Initialize(SoloPracticeCourt owner) => court = owner;

    private void OnCollisionEnter(Collision collision)
    {
        if (court != null && collision.contactCount > 0)
            court.OnBallFloorContact(collision);
    }

    private void OnCollisionStay(Collision collision)
    {
        if (court != null && collision.contactCount > 0)
            court.OnBallFloorStay(collision);
    }
}
