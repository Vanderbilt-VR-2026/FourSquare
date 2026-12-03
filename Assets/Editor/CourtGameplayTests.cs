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
}
#endif
