#if UNITY_EDITOR && UNITY_INCLUDE_TESTS
using NUnit.Framework;
using UnityEngine;

public sealed class CourtGameplayTests
{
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
