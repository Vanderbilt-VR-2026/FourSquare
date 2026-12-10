#if UNITY_EDITOR && UNITY_INCLUDE_TESTS
using NUnit.Framework;
using System.Reflection;
using PlayerRef = Fusion.PlayerRef;
using Unity.XR.CoreUtils;
using UnityEngine;

public sealed class CourtGameplayTests
{
    [Test]
    public void GuidedHitLimitsSteepLaunchWhileStillReachingTarget()
    {
        Vector3 origin = new Vector3(0f, 1.2f, 0f);
        Vector3 target = new Vector3(0.1f, 0.02f, 0f);
        Assert.That(BallPhysicsTuning.TryCalculateGuidedHit(origin, target, Vector3.right, 4f,
            0.45f, 7.5f, 0.2f, 10f, 0.6f, new Vector3(0f, -9.81f, 0f), 1f, 1f,
            false, out Vector3 velocity, out _), Is.True);
        Assert.That(velocity.y, Is.LessThanOrEqualTo(5.001f));
        Assert.That(velocity.y, Is.LessThanOrEqualTo(velocity.x * 2.747477f + 0.001f));
        float flightTime = target.x / velocity.x;
        Assert.That(origin.y + velocity.y * flightTime - 4.905f * flightTime * flightTime,
            Is.EqualTo(target.y).Within(0.001f));
    }

    [Test]
    public void StrikeValidationRejectsInvalidInputsAndBoundsSpeed()
    {
        Vector3 direction = new Vector3(2f, 100f, 0f);
        float speed = 100f;
        Assert.That(BallPhysicsTuning.TryNormalizeStrike(Vector3.zero, ref direction, ref speed), Is.True);
        Assert.That(direction, Is.EqualTo(Vector3.right));
        Assert.That(speed, Is.EqualTo(8f));
        direction = new Vector3(float.NaN, 0f, 1f);
        Assert.That(BallPhysicsTuning.TryNormalizeStrike(Vector3.zero, ref direction, ref speed), Is.False);
        Vector3 wild = BallPhysicsTuning.LimitWildLaunch(new Vector3(0.1f, 100f, 0f));
        Assert.That(wild.y, Is.LessThanOrEqualTo(wild.x * 2.747477f + 0.001f));
        Assert.That(wild.magnitude, Is.LessThanOrEqualTo(12f));
        Assert.That(BallPhysicsTuning.TryCalculateGuidedHit(Vector3.zero, Vector3.up * 10f + Vector3.right,
            Vector3.right, 4f, 0.45f, 7.5f, 0.2f, 10f, 0.6f, new Vector3(0f, -9.81f, 0f),
            1f, 1f, false, out _, out _), Is.False);
    }

    [Test]
    public void ReconciliationCarriesVelocityWithoutUnboundedBounceCorrection()
    {
        Vector3 carried = Vector3.down * 0.24f;
        Vector3 authority = Vector3.up * 0.01f;
        Vector3 next = BallPhysicsTuning.ReconcileVisualPosition(Vector3.up, Vector3.zero,
            authority, 0.02f, carriedDelta: carried, bounceBlend: 1f, correctionWeight: 0f);
        Assert.That(next.y, Is.EqualTo(1f + authority.y + carried.y).Within(0.0001f));
        next = BallPhysicsTuning.ReconcileVisualPosition(Vector3.up, Vector3.zero,
            authority, 0.02f, carriedDelta: carried, bounceBlend: 1f);
        Assert.That(Mathf.Abs(next.y - (1f + authority.y + carried.y)), Is.LessThanOrEqualTo(0.1201f));
    }

    [Test]
    public void ReconciliationDoesNotReverseSlowAuthoritativeMotion()
    {
        Vector3 visual = Vector3.right;
        Vector3 next = BallPhysicsTuning.ReconcileVisualPosition(visual, Vector3.zero,
            Vector3.right * 0.001f, 0.02f);
        Assert.That(next.x, Is.GreaterThanOrEqualTo(visual.x));
    }

    [Test]
    public void MatchingServeReconcilesInsteadOfSnappingPrediction()
    {
        GameObject root = new GameObject("Test network ball");
        root.SetActive(false);
        GameObject visual = new GameObject("BallVisual");
        visual.transform.SetParent(root.transform, false);
        try
        {
            NetworkBallController controller = root.AddComponent<NetworkBallController>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            System.Type type = typeof(NetworkBallController);
            type.GetField("ballVisual", flags).SetValue(controller, visual.transform);
            type.GetField("hasRenderedEventState", flags).SetValue(controller, true);
            type.GetField("hasPredictionHitRevision", flags).SetValue(controller, true);
            type.GetField("predictionHitRevision", flags).SetValue(controller, 1);
            type.GetField("predictedHitSequence", flags).SetValue(controller, 2);
            type.GetField("predictingVisual", flags).SetValue(controller, true);
            type.GetField("independentVisualPosition", flags).SetValue(controller, Vector3.right);
            PlayerRef local = PlayerRef.FromIndex(0);

            type.GetMethod("ProcessRenderedBallEvents", flags).Invoke(controller,
                new object[] { 2, local, 2, local, 1, 0 });
            Assert.That(type.GetField("reconcilingVisual", flags).GetValue(controller), Is.EqualTo(true));
            Assert.That(visual.transform.position, Is.EqualTo(Vector3.right));
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void SharedGuidedHitPreservesExistingLaunchMath(bool physicalHand)
    {
        Vector3 origin = new Vector3(0f, 1.2f, 0f);
        Vector3 target = new Vector3(2f, 0.02f, 3f);
        Vector3 direction = new Vector3(1f, 0f, 1f);
        const float speed = 4f;
        bool expectedSuccess = CourtTargetManager.TryCalculateLaunchVelocity(origin, target, speed,
            0.45f, 7.5f, 0.2f, 10f, out Vector3 expected, 0.6f, 1f, 1f);
        Vector3 expectedSpin = Vector3.zero;
        if (physicalHand)
            expected = BallPhysicsTuning.BlendSwingVelocity(expected, direction, speed, out expectedSpin);

        bool success = BallPhysicsTuning.TryCalculateGuidedHit(origin, target, direction, speed,
            0.45f, 7.5f, 0.2f, 10f, 0.6f, Physics.gravity, 1f, 1f, physicalHand,
            out Vector3 actual, out Vector3 spin);

        Assert.That(expectedSuccess, Is.True);
        Assert.That(success, Is.True);
        Assert.That(Vector3.Distance(actual, expected), Is.LessThan(0.0001f));
        Assert.That(Vector3.Distance(spin, expectedSpin), Is.LessThan(0.0001f));
    }

    [Test]
    public void SharedGuidedHitRejectsZeroGravity()
    {
        Assert.That(BallPhysicsTuning.TryCalculateGuidedHit(Vector3.zero, Vector3.forward,
            Vector3.forward, 2f, 0.45f, 7.5f, 0.2f, 10f, 0.6f, Vector3.zero, 1f, 1f,
            true, out _, out _), Is.False);
    }

    [Test]
    public void ReconciliationStartsAtLastIndependentVisualPosition()
    {
        GameObject root = new GameObject("Test network ball");
        root.SetActive(false);
        GameObject visual = new GameObject("BallVisual");
        visual.transform.SetParent(root.transform, false);
        try
        {
            NetworkBallController controller = root.AddComponent<NetworkBallController>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(NetworkBallController).GetField("ballVisual", flags).SetValue(controller, visual.transform);
            typeof(NetworkBallController).GetField("predictingVisual", flags).SetValue(controller, true);
            typeof(NetworkBallController).GetField("independentVisualPosition", flags)
                .SetValue(controller, new Vector3(2f, 0f, 0f));
            root.transform.position = new Vector3(10f, 0f, 0f);

            typeof(NetworkBallController).GetMethod("BeginVisualReconciliation", flags).Invoke(controller, null);

            Assert.That(visual.transform.position.x, Is.EqualTo(2f).Within(0.01f));
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void ReconciliationDoesNotReverseAnAheadVisualOrOvershootAStationaryBall()
    {
        const float deltaTime = 0.02f;
        Vector3 visual = Vector3.right * 2f;
        Vector3 previousAuthority = Vector3.zero;
        for (int i = 0; i < 50; i++)
        {
            Vector3 authority = previousAuthority + Vector3.right * 0.1f;
            Vector3 next = BallPhysicsTuning.ReconcileVisualPosition(visual, previousAuthority, authority, deltaTime);
            Assert.That(next.x, Is.GreaterThanOrEqualTo(visual.x));
            Assert.That(next.x, Is.GreaterThanOrEqualTo(authority.x - 0.001f));
            visual = next;
            previousAuthority = authority;
        }

        visual = previousAuthority + Vector3.right;
        for (int i = 0; i < 500; i++)
        {
            Vector3 next = BallPhysicsTuning.ReconcileVisualPosition(
                visual, previousAuthority, previousAuthority, deltaTime);
            Assert.That(next.x, Is.InRange(previousAuthority.x, visual.x));
            Assert.That(visual.x - next.x, Is.LessThanOrEqualTo(0.5f * deltaTime + 0.0001f));
            visual = next;
        }
        Assert.That(Vector3.Distance(visual, previousAuthority), Is.LessThan(0.002f));
    }

    [Test]
    public void ReconciliationTracksFastAuthorityWithoutCappingItsMovement()
    {
        const float deltaTime = 0.02f;
        Vector3 visual = Vector3.right;
        Vector3 authority = Vector3.right * 0.4f;
        Vector3 next = BallPhysicsTuning.ReconcileVisualPosition(visual, Vector3.zero, authority, deltaTime);
        Assert.That(next.x, Is.GreaterThan(visual.x + 12f * deltaTime));
        Assert.That(visual.x + authority.x - next.x, Is.LessThanOrEqualTo(2f * deltaTime + 0.0001f));
    }

    [Test]
    public void BounceCorrectionConvergesFasterWithoutOvershooting()
    {
        const float deltaTime = 0.02f;
        Vector3 visual = Vector3.right;
        Vector3 normal = BallPhysicsTuning.ReconcileVisualPosition(visual, Vector3.zero, Vector3.zero, deltaTime);
        Vector3 bounce = BallPhysicsTuning.ReconcileVisualPosition(visual, Vector3.zero, Vector3.zero, deltaTime, true);
        Assert.That(bounce.x, Is.InRange(0f, normal.x));
        Assert.That(visual.x - bounce.x, Is.LessThanOrEqualTo(6f * deltaTime + 0.0001f));
    }

    [Test]
    public void BounceCorrectionDoesNotContinueDownwardAfterAuthorityRises()
    {
        Vector3 visual = Vector3.up;
        Vector3 next = BallPhysicsTuning.ReconcileVisualPosition(visual, Vector3.zero,
            Vector3.up * 0.01f, 0.02f, true);
        Assert.That(next.y, Is.GreaterThanOrEqualTo(visual.y));
    }

    [Test]
    public void RejectedHitClearsOnlyItsCooldownAndRetainsContactLatch()
    {
        GameObject root = new GameObject("Test network ball");
        root.SetActive(false);
        GameObject handObject = new GameObject("Test hand");
        handObject.SetActive(false);
        GameObject visual = new GameObject("BallVisual");
        visual.transform.SetParent(root.transform, false);
        try
        {
            NetworkBallController controller = root.AddComponent<NetworkBallController>();
            BallHandMarker hand = handObject.AddComponent<BallHandMarker>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            System.Type type = typeof(NetworkBallController);
            type.GetField("ballVisual", flags).SetValue(controller, visual.transform);
            type.GetField("hasBallVisualRestPose", flags).SetValue(controller, true);
            type.GetField("ballVisualRestScale", flags).SetValue(controller, Vector3.one);
            type.GetField("ballVisualRestRotation", flags).SetValue(controller, Quaternion.identity);
            type.GetField("localFeedbackSequence", flags).SetValue(controller, 2);
            visual.transform.localScale = Vector3.one * 0.8f;
            var pending = (System.Collections.IDictionary)type.GetField("pendingLocalHandHits", flags).GetValue(controller);
            var cooldowns = (System.Collections.IDictionary)type.GetField("lastHandHitTimes", flags).GetValue(controller);
            var latches = (System.Collections.IDictionary)type.GetField("handHitFrames", flags).GetValue(controller);
            System.Type pendingType = type.GetNestedType("PendingLocalHandHit", BindingFlags.NonPublic);
            object hit = System.Activator.CreateInstance(pendingType);
            pendingType.GetField("Sequence").SetValue(hit, 2);
            pending[hand] = hit;
            cooldowns[hand] = 1f;
            latches[hand] = 1;
            MethodInfo resolve = type.GetMethod("ResolveLocalHandHit", flags);

            resolve.Invoke(controller, new object[] { 1, false });
            Assert.That(pending.Contains(hand), Is.True);
            Assert.That(cooldowns.Contains(hand), Is.True);
            resolve.Invoke(controller, new object[] { 2, false });
            Assert.That(pending.Contains(hand), Is.False);
            Assert.That(cooldowns.Contains(hand), Is.False);
            Assert.That(latches.Contains(hand), Is.True);
            Assert.That(visual.transform.localScale, Is.EqualTo(Vector3.one));

            pendingType.GetField("Sequence").SetValue(hit, 3);
            pendingType.GetField("Deadline").SetValue(hit, Time.unscaledTime - 1f);
            pending[hand] = hit;
            cooldowns[hand] = 2f;
            type.GetMethod("ExpireLocalHandHits", flags).Invoke(controller, null);
            Assert.That(pending.Contains(hand), Is.False);
            Assert.That(cooldowns.Contains(hand), Is.False);
            Assert.That(latches.Contains(hand), Is.True);
        }
        finally
        {
            Object.DestroyImmediate(handObject);
            Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void BallColorTracksPredictedVisualSquare()
    {
        GameObject courtObject = new GameObject("Test court");
        courtObject.SetActive(false);
        GameObject ballObject = new GameObject("Test network ball");
        ballObject.SetActive(false);
        GameObject visual = new GameObject("BallVisual");
        visual.transform.SetParent(ballObject.transform, false);
        try
        {
            BoxCollider bounds = courtObject.AddComponent<BoxCollider>();
            bounds.size = new Vector3(6f, 1f, 6f);
            FoursquareCourt court = courtObject.AddComponent<FoursquareCourt>();
            NetworkBallController controller = ballObject.AddComponent<NetworkBallController>();
            FoursquareBall ball = ballObject.AddComponent<FoursquareBall>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(FoursquareCourt).GetField("courtBounds", flags).SetValue(court, bounds);
            typeof(NetworkBallController).GetField("ballVisual", flags).SetValue(controller, visual.transform);
            typeof(FoursquareBall).GetField("court", flags).SetValue(ball, court);
            typeof(FoursquareBall).GetField("networkBall", flags).SetValue(ball, controller);
            ballObject.transform.position = new Vector3(-1f, 1f, -1f);
            visual.transform.position = new Vector3(1f, 1f, 1f);

            typeof(FoursquareBall).GetMethod("LateUpdate", flags).Invoke(ball, null);
            Assert.That(typeof(FoursquareBall).GetField("currentSquareIndex", flags).GetValue(ball), Is.EqualTo(2));
        }
        finally
        {
            Object.DestroyImmediate(ballObject);
            Object.DestroyImmediate(courtObject);
        }
    }

    [Test]
    public void NewerOtherPlayerHitSupersedesPredictionAndTransitionSnaps()
    {
        GameObject root = new GameObject("Test network ball");
        root.SetActive(false);
        GameObject visual = new GameObject("BallVisual");
        visual.transform.SetParent(root.transform, false);
        try
        {
            NetworkBallController controller = root.AddComponent<NetworkBallController>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            System.Type type = typeof(NetworkBallController);
            type.GetField("ballVisual", flags).SetValue(controller, visual.transform);
            type.GetField("hasRenderedEventState", flags).SetValue(controller, true);
            type.GetField("hasPredictionHitRevision", flags).SetValue(controller, true);
            type.GetField("predictionHitRevision", flags).SetValue(controller, 10);
            type.GetField("predictedHitSequence", flags).SetValue(controller, 100);
            type.GetField("predictingVisual", flags).SetValue(controller, true);
            type.GetField("independentVisualPosition", flags).SetValue(controller, Vector3.right);
            MethodInfo process = type.GetMethod("ProcessRenderedBallEvents", flags);
            PlayerRef local = PlayerRef.FromIndex(0);
            PlayerRef other = PlayerRef.FromIndex(1);

            process.Invoke(controller, new object[] { 10, other, 1, local, 0, 0 });
            Assert.That(type.GetField("predictingVisual", flags).GetValue(controller), Is.EqualTo(true));
            process.Invoke(controller, new object[] { 11, local, 100, local, 0, 0 });
            Assert.That(type.GetField("predictingVisual", flags).GetValue(controller), Is.EqualTo(true));
            process.Invoke(controller, new object[] { 12, other, 1, local, 0, 0 });
            Assert.That(type.GetField("predictingVisual", flags).GetValue(controller), Is.EqualTo(false));
            Assert.That(type.GetField("reconcilingVisual", flags).GetValue(controller), Is.EqualTo(true));

            visual.transform.localPosition = Vector3.right;
            process.Invoke(controller, new object[] { 12, other, 1, local, 0, 1 });
            Assert.That(type.GetField("reconcilingVisual", flags).GetValue(controller), Is.EqualTo(true));
            Assert.That(visual.transform.localPosition, Is.EqualTo(Vector3.right));
            process.Invoke(controller, new object[] { 12, other, 1, local, 1, 0 });
            Assert.That(type.GetField("reconcilingVisual", flags).GetValue(controller), Is.EqualTo(false));
            Assert.That(visual.transform.localPosition, Is.EqualTo(Vector3.zero));
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    [Test]
    public void LandingIndicatorStartsCorrectionAtPredictedPosition()
    {
        GameObject court = new GameObject("Test target court");
        GameObject indicator = new GameObject("Test indicator");
        try
        {
            CourtTargetManager manager = court.AddComponent<CourtTargetManager>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(CourtTargetManager).GetField("targetIndicatorObject", flags).SetValue(manager, indicator);
            manager.ShowTargetIndicator(Vector3.zero, 0, 0, 0, 2f);
            Vector3 predicted = indicator.transform.position;

            manager.ShowTargetIndicator(Vector3.right, 1, 0, 0, 2f, 3f, 0.15f);
            Assert.That(indicator.transform.position, Is.EqualTo(predicted));
            typeof(CourtTargetManager).GetField("indicatorMoveStart", flags)
                .SetValue(manager, Time.unscaledTime - 1f);
            typeof(CourtTargetManager).GetMethod("Update", flags).Invoke(manager, null);
            Assert.That(indicator.transform.position.x, Is.EqualTo(1f).Within(0.001f));
        }
        finally
        {
            Object.DestroyImmediate(indicator);
            Object.DestroyImmediate(court);
        }
    }

    [TestCase(-1f, -1f)]
    [TestCase(-1f, 1f)]
    [TestCase(1f, -1f)]
    [TestCase(1f, 1f)]
    public void AssignedSquareClampKeepsHeadAndControllerInsideScaledCourt(float xSide, float zSide)
    {
        GameObject courtObject = new GameObject("Test court");
        GameObject boundsObject = new GameObject("Test bounds");
        GameObject spawnObject = new GameObject("Test square");
        GameObject rigObject = new GameObject("Test rig");
        try
        {
            courtObject.SetActive(false);
            PlayerJoinCourt court = courtObject.AddComponent<PlayerJoinCourt>();
            boundsObject.transform.localScale = new Vector3(3f, 1f, 4f);
            BoxCollider bounds = boundsObject.AddComponent<BoxCollider>();
            bounds.size = new Vector3(2f, 1f, 2f);
            typeof(PlayerJoinCourt).GetField("courtBounds", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(court, bounds);
            spawnObject.transform.position = new Vector3(xSide, 0f, zSide);

            rigObject.SetActive(false);
            XROrigin origin = rigObject.AddComponent<XROrigin>();
            CharacterController controller = rigObject.AddComponent<CharacterController>();
            controller.radius = 0.4f;
            GameObject cameraObject = new GameObject("Camera");
            cameraObject.transform.SetParent(rigObject.transform, false);
            cameraObject.transform.localPosition = new Vector3(0.7f * xSide, 1.6f, 0.5f * zSide);
            origin.Camera = cameraObject.AddComponent<Camera>();
            rigObject.transform.position = new Vector3(3.5f * xSide, 2f, 4.5f * zSide);

            typeof(PlayerJoinCourt).GetMethod("ClampPlayerToSquare", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(court, new object[] { origin, spawnObject.transform });

            Vector3 head = origin.Camera.transform.position;
            Vector3 capsule = rigObject.transform.TransformPoint(controller.center);
            Assert.That(head.x * xSide, Is.EqualTo(2.6f).Within(0.001f));
            Assert.That(head.z * zSide, Is.EqualTo(3.6f).Within(0.001f));
            Assert.That(capsule.x, Is.EqualTo(head.x).Within(0.001f));
            Assert.That(capsule.z, Is.EqualTo(head.z).Within(0.001f));
            Assert.That(rigObject.transform.position.y, Is.EqualTo(2f).Within(0.001f));
        }
        finally
        {
            Object.DestroyImmediate(rigObject);
            Object.DestroyImmediate(spawnObject);
            Object.DestroyImmediate(boundsObject);
            Object.DestroyImmediate(courtObject);
        }
    }

    [TestCase(0.1f)]
    [TestCase(20f)]
    public void GuidedReturnSelectsAnOccupiedOpponentDespiteSwingSpeedAndAim(float speed)
    {
        Bounds bounds = new Bounds(Vector3.zero, new Vector3(5f, 0f, 5f));
        bool found = CourtTargetManager.TrySelectGuidedTarget(bounds, 0.02f, 0.08f,
            0.8f, 7.5f, 48f, 3, new Vector3(-1.25f, 1f, 1.25f),
            Vector3.left, speed, true, 0b1100, out var selection);

        Assert.That(found, Is.True);
        Assert.That(selection.targetSquare, Is.EqualTo(2));
        Assert.That(selection.position.x, Is.GreaterThan(0f));
        Assert.That(selection.position.z, Is.GreaterThan(0f));
    }

    [Test]
    public void GuidedReturnRejectsMissingOpponent()
    {
        Bounds bounds = new Bounds(Vector3.zero, new Vector3(5f, 0f, 5f));
        bool found = CourtTargetManager.TrySelectGuidedTarget(bounds, 0.02f, 0.08f,
            0.8f, 7.5f, 48f, 3, new Vector3(-1.25f, 1f, 1.25f),
            Vector3.right, 2f, true, 0b1000, out _);
        Assert.That(found, Is.False);
    }

    [Test]
    public void BallProxyDoesNotRunRigidbodyInterpolation()
    {
        GameObject ball = new GameObject("Test network ball");
        ball.SetActive(false);
        try
        {
            Rigidbody body = ball.AddComponent<Rigidbody>();
            body.interpolation = RigidbodyInterpolation.Interpolate;
            NetworkBallController controller = ball.AddComponent<NetworkBallController>();

            typeof(NetworkBallController).GetMethod("ConfigurePhysicsForAuthority",
                BindingFlags.Instance | BindingFlags.NonPublic).Invoke(controller, null);

            Assert.That(body.isKinematic, Is.True);
            Assert.That(body.useGravity, Is.False);
            Assert.That(body.interpolation, Is.EqualTo(RigidbodyInterpolation.None));
        }
        finally
        {
            Object.DestroyImmediate(ball);
        }
    }

    [Test]
    public void TargetSelectionCanSuppressIndicatorUntilExplicitlyShown()
    {
        GameObject courtObject = new GameObject("Test target court");
        GameObject indicator = new GameObject("Test target indicator");
        try
        {
            BoxCollider bounds = courtObject.AddComponent<BoxCollider>();
            bounds.size = new Vector3(5f, 0.1f, 5f);
            CourtTargetManager manager = courtObject.AddComponent<CourtTargetManager>();
            typeof(CourtTargetManager).GetField("courtBoundsCollider", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(manager, bounds);
            typeof(CourtTargetManager).GetField("targetIndicatorObject", BindingFlags.Instance | BindingFlags.NonPublic)
                .SetValue(manager, indicator);
            indicator.SetActive(false);
            Physics.SyncTransforms();

            bool found = manager.TryGetTarget(3, new Vector3(-1.25f, 1f, 1.25f),
                Vector3.right, 2f, out var selection, true, 0b1100, showFeedback: false);
            Assert.That(found, Is.True);
            Assert.That(indicator.activeSelf, Is.False);

            manager.ShowTargetIndicator(selection.position, selection.targetSquare,
                selection.column, selection.row, 2f);
            Assert.That(indicator.activeSelf, Is.True);
            Assert.That(indicator.transform.position.x, Is.EqualTo(selection.position.x).Within(0.001f));
            manager.HideTargetIndicator();
            Assert.That(indicator.activeSelf, Is.False);
        }
        finally
        {
            Object.DestroyImmediate(indicator);
            Object.DestroyImmediate(courtObject);
        }
    }

    [Test]
    public void BallisticLaunchReachesSelectedTarget()
    {
        Vector3 origin = new Vector3(-1f, 1.2f, 1f);
        Vector3 target = new Vector3(1f, 0.225f, -1f);
        Assert.That(CourtTargetManager.TryCalculateLaunchVelocity(origin, target, 4f, 0.8f, 7.5f,
            0.85f, 2.5f, out Vector3 velocity), Is.True);
        Vector3 horizontal = Vector3.ProjectOnPlane(target - origin, Vector3.up);
        float duration = horizontal.magnitude / Vector3.ProjectOnPlane(velocity, Vector3.up).magnitude;
        Vector3 landing = origin + velocity * duration + 0.5f * Physics.gravity * duration * duration;
        Assert.That(Vector3.Distance(landing, target), Is.LessThan(0.001f));
    }

    [TestCase(0.5f, 0.25f, 0.35f)]
    [TestCase(1f, 1f, 0.75f)]
    [TestCase(1.5f, 1.25f, 1.3f)]
    public void TunedFlightReachesTargetAndSpecifiedApex(float gravityScale, float speed, float apexHeight)
    {
        Vector3 origin = new Vector3(-1f, 1.25f, 0f);
        Vector3 target = new Vector3(1f, 0.225f, 0f);
        Assert.That(CourtTargetManager.TryCalculateLaunchVelocity(origin, target, 2.5f, 0.45f, 7.5f,
            0.05f, 10f, out Vector3 velocity, apexHeight, gravityScale, speed), Is.True);
        float gravity = -Physics.gravity.y * gravityScale * speed * speed;
        float flightTime = (target.x - origin.x) / velocity.x;
        float landingY = origin.y + velocity.y * flightTime - 0.5f * gravity * flightTime * flightTime;
        float apexY = origin.y + velocity.y * velocity.y / (2f * gravity);
        Assert.That(landingY, Is.EqualTo(target.y).Within(0.001f));
        Assert.That(apexY, Is.EqualTo(origin.y + apexHeight).Within(0.001f));
    }

    [Test]
    public void DefaultServeAndRestitutionProduceWaistHeightRebound()
    {
        Vector3 origin = new Vector3(-1f, 1.25f, 0f);
        Vector3 target = new Vector3(1f, 0.225f, 0f);
        Assert.That(CourtTargetManager.TryCalculateLaunchVelocity(origin, target, 2.5f, 0.45f, 7.5f,
            0.05f, 10f, out Vector3 velocity, 0.75f, 1f, 1f), Is.True);
        float gravity = -Physics.gravity.y;
        float flightTime = (target.x - origin.x) / velocity.x;
        float impactSpeed = gravity * flightTime - velocity.y;
        float reboundApex = target.y + Mathf.Pow(impactSpeed * 0.6f, 2f) / (2f * gravity);
        Assert.That(reboundApex, Is.InRange(0.85f, 1.3f));
    }
}
#endif
