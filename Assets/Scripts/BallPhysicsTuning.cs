using UnityEngine;

public static class BallPhysicsTuning
{
    private const float SwingRefSpeedLow = 2f;
    private const float SwingRefSpeedHigh = 6f;
    private const float SwingHorizontalScaleMin = 0.97f;
    private const float SwingHorizontalScaleMax = 1.12f;
    private const float SwingYawInfluence = 0.3f;
    private const float SwingMaxYawDegrees = 10f;
    private const float SwingTopspinPerMps = 0.8f;
    private const float SwingMaxSpin = 10f;
    private const float MaximumStrikeSpeed = 8f;
    private const float MaximumLaunchSpeed = 12f;
    private const float MaximumUpwardSpeed = 5f;
    private const float MaximumUpwardSlope = 2.747477f; // tan(70 degrees)

    public static bool IsFinite(Vector3 value)
    {
        return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
    }

    private static bool IsFinite(float value)
    {
        return !float.IsNaN(value) && !float.IsInfinity(value);
    }

    public static bool TryNormalizeStrike(Vector3 origin, ref Vector3 direction, ref float speed)
    {
        if (!IsFinite(origin) || !IsFinite(direction) || !IsFinite(speed) || speed < 0f)
            return false;

        direction.y = 0f;
        if (direction.sqrMagnitude < 0.0001f || !IsFinite(direction.sqrMagnitude))
            return false;
        direction.Normalize();
        speed = Mathf.Min(speed, MaximumStrikeSpeed);
        return true;
    }

    public static Vector3 LimitWildLaunch(Vector3 velocity)
    {
        Vector3 horizontal = new Vector3(velocity.x, 0f, velocity.z);
        velocity.y = Mathf.Min(velocity.y, MaximumUpwardSpeed, horizontal.magnitude * MaximumUpwardSlope);
        return Vector3.ClampMagnitude(velocity, MaximumLaunchSpeed);
    }

    public static Vector3 ReconcileVisualPosition(Vector3 visualPosition, Vector3 previousAuthorityPosition,
        Vector3 authorityPosition, float deltaTime, bool afterBounce = false,
        Vector3 carriedDelta = default, float bounceBlend = -1f, float correctionWeight = 1f)
    {
        if (deltaTime <= 0f)
            return visualPosition;

        float bounce = bounceBlend < 0f ? (afterBounce ? 1f : 0f) : Mathf.Clamp01(bounceBlend);
        float dampingTime = Mathf.Lerp(0.35f, 0.1f, bounce);
        float minCorrectionSpeed = Mathf.Lerp(0.5f, 2f, bounce);
        float maxCorrectionSpeed = Mathf.Lerp(2f, 6f, bounce);
        Vector3 authorityDelta = authorityPosition - previousAuthorityPosition;
        Vector3 offset = visualPosition - previousAuthorityPosition + carriedDelta;
        float correctionSpeed = Mathf.Clamp(authorityDelta.magnitude / deltaTime * 0.5f,
            minCorrectionSpeed, maxCorrectionSpeed);
        float damping = 1f - Mathf.Exp(-deltaTime / dampingTime);
        float maxCorrection = correctionSpeed * deltaTime;
        Vector3 correction = -offset * (damping * Mathf.Clamp01(correctionWeight));
        if (bounce > 0f)
        {
            float verticalCorrection = Mathf.Clamp(correction.y, -maxCorrection, maxCorrection);
            float horizontalLimit = Mathf.Sqrt(Mathf.Max(0f,
                maxCorrection * maxCorrection - verticalCorrection * verticalCorrection));
            Vector3 horizontalCorrection = Vector3.ClampMagnitude(
                new Vector3(correction.x, 0f, correction.z), horizontalLimit);
            Vector3 prioritized = horizontalCorrection + Vector3.up * verticalCorrection;
            correction = Vector3.Lerp(Vector3.ClampMagnitude(correction, maxCorrection), prioritized, bounce);
        }
        else
            correction = Vector3.ClampMagnitude(correction, maxCorrection);
        if (bounce > 0f && authorityDelta.y > 0f && authorityDelta.y + carriedDelta.y >= 0f)
            correction.y = Mathf.Lerp(correction.y,
                Mathf.Max(correction.y, -authorityDelta.y - carriedDelta.y), bounce);
        Vector3 motion = authorityDelta + carriedDelta;
        float motionSquared = motion.sqrMagnitude;
        float alongMotion = Vector3.Dot(correction, motion);
        if (motionSquared > 0.00000001f && alongMotion < -motionSquared)
            correction -= motion * ((alongMotion + motionSquared) / motionSquared);
        return visualPosition + motion + correction;
    }

    public static bool TryCalculateGuidedHit(
        Vector3 origin, Vector3 target, Vector3 strikeDirection, float strikeSpeed,
        float minSpeed, float maxSpeed, float minFlightTime, float maxFlightTime,
        float apexHeight, Vector3 gravity, float gravityScale, float flightMultiplier, bool physicalHand,
        out Vector3 velocity, out Vector3 spin)
    {
        spin = Vector3.zero;
        velocity = Vector3.zero;
        if (!TryNormalizeStrike(origin, ref strikeDirection, ref strikeSpeed) || !IsFinite(target) ||
            !IsFinite(gravity) || !IsFinite(minSpeed) || !IsFinite(maxSpeed) ||
            !IsFinite(minFlightTime) || !IsFinite(maxFlightTime) || !IsFinite(apexHeight) ||
            !IsFinite(gravityScale) || !IsFinite(flightMultiplier))
            return false;

        float downwardGravity = -gravity.y * gravityScale * flightMultiplier * flightMultiplier;
        if (!CourtTargetManager.TryCalculateLaunchVelocityForGravity(origin, target,
                minSpeed, maxSpeed, minFlightTime, maxFlightTime, apexHeight,
                downwardGravity,
                gravityScale, flightMultiplier, out velocity))
            return false;

        float distance = Vector3.ProjectOnPlane(target - origin, Vector3.up).magnitude;
        float guidedHorizontalSpeed = new Vector3(velocity.x, 0f, velocity.z).magnitude;
        if (physicalHand)
            velocity = BlendSwingVelocity(velocity, strikeDirection, strikeSpeed, out spin);
        if (!IsFinite(velocity) || !IsFinite(spin) || !IsFinite(downwardGravity))
            return false;

        Vector3 horizontal = new Vector3(velocity.x, 0f, velocity.z);
        float horizontalSpeed = horizontal.magnitude;
        if (!IsFinite(horizontalSpeed) || !IsFinite(guidedHorizontalSpeed) || !IsFinite(distance) ||
            horizontalSpeed < 0.0001f || guidedHorizontalSpeed < 0.0001f)
            return false;

        if (velocity.y > MaximumUpwardSpeed || velocity.y > horizontalSpeed * MaximumUpwardSlope)
        {
            // Shorten the flight while retaining the ballistic landing height.
            float height = target.y - origin.y;
            float speedDiscriminant = MaximumUpwardSpeed * MaximumUpwardSpeed - 2f * downwardGravity * height;
            float oldFlightTime = distance / guidedHorizontalSpeed;
            float slopeTimeSquared = 2f * (horizontalSpeed * oldFlightTime * MaximumUpwardSlope -
                height) / downwardGravity;
            if (!IsFinite(speedDiscriminant) || !IsFinite(slopeTimeSquared) ||
                speedDiscriminant < 0f || slopeTimeSquared <= 0f)
                return false;

            float speedTime = (MaximumUpwardSpeed + Mathf.Sqrt(speedDiscriminant)) / downwardGravity;
            float slopeTime = Mathf.Sqrt(slopeTimeSquared);
            float flightTime = Mathf.Min(oldFlightTime, speedTime, slopeTime);
            if (!IsFinite(flightTime) || flightTime < minFlightTime)
                return false;
            velocity = horizontal * (oldFlightTime / flightTime) +
                Vector3.up * ((height + 0.5f * downwardGravity * flightTime * flightTime) / flightTime);
        }
        return IsFinite(velocity) && velocity.magnitude <= MaximumLaunchSpeed;
    }

    // Keeps the guided vertical arc (bounce height) and target, then lets the real swing
    // nudge horizontal direction/speed and add topspin so harder swings feel punchier.
    public static Vector3 BlendSwingVelocity(
        Vector3 guided, Vector3 swingDirection, float swingSpeed, out Vector3 spin)
    {
        spin = Vector3.zero;
        Vector3 guidedHorizontal = Vector3.ProjectOnPlane(guided, Vector3.up);
        Vector3 swingHorizontal = Vector3.ProjectOnPlane(swingDirection, Vector3.up);
        if (guidedHorizontal.sqrMagnitude < 0.01f || swingHorizontal.sqrMagnitude < 0.01f)
            return guided;

        float yaw = Mathf.Clamp(
            Vector3.SignedAngle(guidedHorizontal, swingHorizontal, Vector3.up) * SwingYawInfluence,
            -SwingMaxYawDegrees, SwingMaxYawDegrees);
        float scale = Mathf.Lerp(SwingHorizontalScaleMin, SwingHorizontalScaleMax,
            Mathf.InverseLerp(SwingRefSpeedLow, SwingRefSpeedHigh, swingSpeed));
        Vector3 horizontal = Quaternion.AngleAxis(yaw, Vector3.up) * guidedHorizontal * scale;

        spin = Vector3.ClampMagnitude(
            Vector3.Cross(Vector3.up, swingHorizontal.normalized) * (swingSpeed * SwingTopspinPerMps),
            SwingMaxSpin);
        return horizontal + Vector3.up * guided.y;
    }

    public static void ConfigureBallLayer(GameObject ball)
    {
        int ballLayer = LayerMask.NameToLayer("FourSquareBall");
        int playerLayer = LayerMask.NameToLayer("FourSquarePlayer");
        if (ballLayer < 0 || playerLayer < 0)
        {
            Debug.LogError("FourSquareBall and FourSquarePlayer layers are required for ball collision filtering.", ball);
            return;
        }
        ball.layer = ballLayer;
        Physics.IgnoreLayerCollision(ballLayer, playerLayer);
        foreach (string layerName in new[] { "UI", "Head", "LocalHead" })
        {
            int layer = LayerMask.NameToLayer(layerName);
            if (layer >= 0)
                Physics.IgnoreLayerCollision(ballLayer, layer);
        }
    }

    public static void ConfigurePlayerColliders(Component player)
    {
        int layer = LayerMask.NameToLayer("FourSquarePlayer");
        if (layer < 0)
        {
            Debug.LogError("FourSquarePlayer layer is missing.", player);
            return;
        }

        foreach (Collider collider in player.GetComponentsInChildren<Collider>(true))
        {
            if (collider.GetComponent<BallHandMarker>() != null ||
                collider.gameObject.layer == LayerMask.NameToLayer("UI") ||
                collider.gameObject.layer == LayerMask.NameToLayer("Head") ||
                collider.gameObject.layer == LayerMask.NameToLayer("LocalHead"))
                continue;
            collider.gameObject.layer = layer;
        }
    }

    public static void ApplyGravity(Rigidbody body, float gravityScale, float flightMultiplier)
    {
        if (body != null && !body.isKinematic && body.useGravity)
            body.AddForce(Physics.gravity * (gravityScale * flightMultiplier * flightMultiplier - 1f),
                ForceMode.Acceleration);
    }

    public static void IgnorePhysicalHandCollision(Collider ball, Collider hand)
    {
        if (ball != null && hand != null && ball.enabled && hand.enabled &&
            ball.gameObject.activeInHierarchy && hand.gameObject.activeInHierarchy &&
            !Physics.GetIgnoreCollision(ball, hand))
            Physics.IgnoreCollision(ball, hand);
    }

    public static void ApplyBounce(Rigidbody body, Vector3 beforeCollision, float restitution)
    {
        if (body == null || body.isKinematic || beforeCollision.y >= -0.25f)
            return;
        Vector3 velocity = body.linearVelocity;
        velocity.y = -beforeCollision.y * Mathf.Clamp01(restitution);
        body.linearVelocity = velocity;
    }
}
