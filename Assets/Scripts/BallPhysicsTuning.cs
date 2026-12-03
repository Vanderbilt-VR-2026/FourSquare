using UnityEngine;

public static class BallPhysicsTuning
{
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
