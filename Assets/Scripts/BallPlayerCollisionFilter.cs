using UnityEngine;

public sealed class BallPlayerCollisionFilter : MonoBehaviour
{
    private float nextRefresh;

    private void Awake()
    {
        BallPhysicsTuning.ConfigurePlayerColliders(this);
    }

    private void Update()
    {
        if (Time.time < nextRefresh)
            return;
        BallPhysicsTuning.ConfigurePlayerColliders(this);
        nextRefresh = Time.time + 0.5f;
    }
}
