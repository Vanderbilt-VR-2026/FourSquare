using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class SoloPracticeCourt : MonoBehaviour
{
    private static readonly List<SoloPracticeCourt> activeCourts = new List<SoloPracticeCourt>();
    [Header("Court")]
    [SerializeField, Min(2f)] private float courtSize = 5f;
    [SerializeField, Range(1, 3)] private int playerSquare = 3;
    [SerializeField, Min(0f)] private float insideLineTolerance = 0.04f;
    [SerializeField, Min(0f)] private float perimeterTolerance = 0.05f;
    [Tooltip("For a solo session only: move the local Fusion rig to the green square once it spawns.")]
    [SerializeField] private bool moveLocalPlayerToPracticeOnStart;
    [Header("Auto Serve")]
    [SerializeField, Min(0f)] private float firstServeDelay = 2f;
    [SerializeField, Min(0.1f)] private float pointResetDelay = 1.5f;
    [SerializeField, Min(0.5f)] private float minimumFlightTime = 1.1f;
    [SerializeField, Min(0.5f)] private float maximumFlightTime = 1.5f;
    [Header("Hand Hits")]
    [SerializeField, Min(0f)] private float minimumHandSpeed = 1f;
    [SerializeField, Min(0.01f)] private float hitRadius = 0.32f;
    [SerializeField, Min(0f)] private float hitCooldown = 0.25f;

    private Rigidbody ball;
    private SphereCollider ballCollider;
    private Collider floorCollider;
    private TextMeshPro status;
    private Material courtMaterial;
    private Material playerSquareMaterial;
    private Material lineMaterial;
    private Material ballMaterial;
    private PhysicsMaterial bounceMaterial;
    private Vector3 previousBallPosition;
    private bool hasSweepPosition;
    private bool rallyActive;
    private bool bouncedSinceHit;
    private int lastHitterSquare;
    private int receiverSquare;
    private float nextServeTime;
    private float nextHitTime;
    private float lastBounceTime = float.NegativeInfinity;
    private const float BallRadius = 0.225f;

    private void Start()
    {
        if (maximumFlightTime < minimumFlightTime)
            maximumFlightTime = minimumFlightTime;
        if (Mathf.Abs(Physics.gravity.y) < 0.001f)
        {
            Debug.LogError("Solo practice requires vertical gravity.", this);
            enabled = false;
            return;
        }
        BuildCourt();
        nextServeTime = Time.time + firstServeDelay;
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
            bounciness = 0.8f,
            bounceCombine = PhysicsMaterialCombine.Maximum,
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
        ballObject.GetComponent<Renderer>().sharedMaterial = ballMaterial;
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
        if (!rallyActive && Time.time >= nextServeTime)
            Serve();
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
        if (hasSweepPosition && bouncedSinceHit && receiverSquare == playerSquare &&
            Time.time >= nextHitTime)
        {
            foreach (BallHandMarker hand in BallHandMarker.ActiveHands)
            {
                if (hand == null || !hand.CanDetectHits || hand.SweepVelocity.magnitude < minimumHandSpeed)
                    continue;
                FourSquareFusionPlayer owner = hand.GetComponentInParent<FourSquareFusionPlayer>();
                if (owner != null && !owner.IsLocallyOwned)
                    continue;
                if (hand.IntersectsSweep(previousBallPosition, position, hitRadius, out _, out _))
                {
                    ReturnHit(hand);
                    break;
                }
            }
        }
        previousBallPosition = ball.transform.position;
        hasSweepPosition = true;
    }

    private void FixedUpdate()
    {
        if (!rallyActive || ball == null)
            return;
        Vector3 local = transform.InverseTransformPoint(ball.position);
        float half = courtSize * 0.5f + perimeterTolerance;
        bool outside = Mathf.Abs(local.x) > half || Mathf.Abs(local.z) > half;
        if (outside && (bouncedSinceHit || local.y <= BallRadius))
            EndPoint("Out: Out of Bounds");
        else if (local.y < -4f)
            EndPoint("Out: Out of Bounds");
    }

    private void Serve()
    {
        IgnoreOtherCollisions();
        Vector3 origin = SquareCenter(4);
        origin.y = 1.25f;
        Vector3 target = SquareCenter(playerSquare);
        float variation = courtSize * 0.14f;
        target.x += Random.Range(-variation, variation);
        target.z += Random.Range(-variation, variation);
        target.y = BallRadius;
        Vector3 worldOrigin = transform.TransformPoint(origin);
        Vector3 worldTarget = transform.TransformPoint(target);
        float serveSpeed = Random.Range(0.8f, 7.5f);
        if (!CourtTargetManager.TryCalculateLaunchVelocity(worldOrigin, worldTarget, serveSpeed, 0.8f, 7.5f,
                minimumFlightTime, maximumFlightTime, out Vector3 velocity))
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
        ball.linearVelocity = velocity;
        ball.angularVelocity = Vector3.zero;
        lastHitterSquare = 4;
        receiverSquare = 0;
        bouncedSinceHit = false;
        rallyActive = true;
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
        if (!CourtTargetManager.TrySelectGuidedTarget(localBounds, BallRadius, 0.08f, 0.8f, 7.5f,
                48f, playerSquare - 1, transform.InverseTransformPoint(origin),
                transform.InverseTransformDirection(hand.SweepVelocity), speed, true, 15,
                out CourtTargetManager.TargetSelection selection))
        {
            Debug.LogError($"Cannot select practice return target: {selection.failureReason}", this);
            return;
        }
        Vector3 target = transform.TransformPoint(selection.position);
        if (!CourtTargetManager.TryCalculateLaunchVelocity(origin, target, speed, 0.8f, 7.5f,
                0.85f, 2.5f, out Vector3 velocity))
        {
            Debug.LogError("Cannot calculate a practice return arc; check gravity and court settings.", this);
            return;
        }
        ball.linearVelocity = velocity;
        ball.angularVelocity = Vector3.zero;
        lastHitterSquare = playerSquare;
        receiverSquare = 0;
        bouncedSinceHit = false;
        nextHitTime = Time.time + hitCooldown;
        SetStatus("Return Hit Registered");
    }

    public void OnBallFloorContact(Collision collision)
    {
        if (!rallyActive || collision.collider != floorCollider ||
            Mathf.Approximately(lastBounceTime, Time.fixedTime))
            return;
        lastBounceTime = Time.fixedTime;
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
        if (lastHitterSquare == playerSquare)
            EndPoint("Valid Bounce");
        else
            SetStatus("Valid Bounce");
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
        ball.isKinematic = true;
        nextServeTime = Time.time + pointResetDelay;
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
