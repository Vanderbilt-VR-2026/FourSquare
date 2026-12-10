#if UNITY_EDITOR && UNITY_INCLUDE_TESTS
using NUnit.Framework;
using System.Reflection;
using Unity.XR.CoreUtils;
using UnityEngine;

public sealed class CourtGameplayTests
{
    [Test]
    public void SquareColorsFollowOccupiedRolesAndRestoreExistingPropertyBlocks()
    {
        GameObject root = new GameObject("Test court occupancy");
        root.SetActive(false);
        const BindingFlags instanceFlags = BindingFlags.Instance | BindingFlags.NonPublic;
        FieldInfo singleton = typeof(GameStateManager).GetField("<Instance>k__BackingField",
            BindingFlags.Static | BindingFlags.NonPublic);
        object previousSingleton = singleton.GetValue(null);
        FoursquareCourt court = null;
        try
        {
            GameStateManager state = root.AddComponent<GameStateManager>();
            singleton.SetValue(null, state);
            court = root.AddComponent<FoursquareCourt>();
            Renderer[] renderers = new Renderer[4];
            for (int i = 0; i < renderers.Length; i++)
            {
                GameObject square = new GameObject("Square " + (i + 1));
                square.transform.SetParent(root.transform, false);
                renderers[i] = square.AddComponent<MeshRenderer>();
            }

            int colorId = Shader.PropertyToID("_BaseColor");
            int extraId = Shader.PropertyToID("_OccupancyTestValue");
            MaterialPropertyBlock block = new MaterialPropertyBlock();
            block.SetColor(colorId, Color.red);
            block.SetFloat(extraId, 0.75f);
            renderers[3].SetPropertyBlock(block);
            typeof(FoursquareCourt).GetField("squareRenderers", instanceFlags).SetValue(court, renderers);
            typeof(FoursquareCourt).GetMethod("BindOccupancyState", instanceFlags).Invoke(court, null);

            renderers[3].GetPropertyBlock(block);
            Assert.That(block.GetColor(colorId), Is.EqualTo(new Color(0.22f, 0.22f, 0.22f, 1f)));
            Assert.That(block.GetFloat(extraId), Is.EqualTo(0.75f));

            Fusion.PlayerRef player = Fusion.PlayerRef.FromIndex(0);
            state.RegisterPlayer(player.ToString(), SquareRole.King);
            state.RegisterPlayer("other", SquareRole.King);
            renderers[3].GetPropertyBlock(block);
            Assert.That(block.GetColor(colorId), Is.EqualTo(Color.red));
            Assert.That(block.GetFloat(extraId), Is.EqualTo(0.75f));
            Assert.That(state.OccupiedSquareMask, Is.EqualTo(0b1000));

            state.RegisterPlayer(player.ToString(), SquareRole.Queen);
            state.UnregisterNetworkPlayer(player);
            Assert.That(state.OccupiedSquareMask, Is.EqualTo(0b1000));
            renderers[3].GetPropertyBlock(block);
            Assert.That(block.GetColor(colorId), Is.EqualTo(Color.red));
            renderers[2].GetPropertyBlock(block);
            Assert.That(block.GetColor(colorId), Is.EqualTo(new Color(0.22f, 0.22f, 0.22f, 1f)));

            state.RegisterPlayer("other", SquareRole.Peasant);
            Assert.That(state.OccupiedSquareMask, Is.EqualTo(0b0001));
            renderers[3].GetPropertyBlock(block);
            Assert.That(block.GetColor(colorId), Is.EqualTo(new Color(0.22f, 0.22f, 0.22f, 1f)));
            renderers[0].GetPropertyBlock(block);
            Assert.That(block.isEmpty, Is.True);

            state.ClearNetworkPlayers();
            Assert.That(state.OccupiedSquareMask, Is.Zero);
            renderers[0].GetPropertyBlock(block);
            Assert.That(block.GetColor(colorId), Is.EqualTo(new Color(0.22f, 0.22f, 0.22f, 1f)));

            state.RegisterPlayer("king", SquareRole.King);
            state.RegisterPlayer("queen", SquareRole.Queen);
            Assert.That(state.EliminatePlayer(SquareRole.King), Is.True);
            Assert.That(state.OccupiedSquareMask, Is.EqualTo(0b1100));
            renderers[3].GetPropertyBlock(block);
            Assert.That(block.GetColor(colorId), Is.EqualTo(Color.red));
            renderers[2].GetPropertyBlock(block);
            Assert.That(block.isEmpty, Is.True);

            state.RegisterPlayer("jack", SquareRole.Jack);
            state.RegisterPlayer("peasant", SquareRole.Peasant);
            Assert.That(state.OccupiedSquareMask, Is.EqualTo(0b1111));
            for (int i = 0; i < 3; i++)
            {
                renderers[i].GetPropertyBlock(block);
                Assert.That(block.isEmpty, Is.True);
            }

            typeof(FoursquareCourt).GetMethod("OnDisable", instanceFlags).Invoke(court, null);
            renderers[3].GetPropertyBlock(block);
            Assert.That(block.GetColor(colorId), Is.EqualTo(Color.red));
        }
        finally
        {
            if (court != null)
                typeof(FoursquareCourt).GetMethod("OnDisable", instanceFlags).Invoke(court, null);
            singleton.SetValue(null, previousSingleton);
            Object.DestroyImmediate(root);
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
