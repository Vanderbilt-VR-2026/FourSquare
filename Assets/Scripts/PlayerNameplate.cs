using TMPro;
using UnityEngine;

[DisallowMultipleComponent]
public sealed class PlayerNameplate : MonoBehaviour
{
    [SerializeField] private TMP_Text label;
    [SerializeField, Min(0.1f)] private float billboardTurnSpeed = 12f;
    [SerializeField, Min(0.1f)] private float worldScale = 1.75f;
    [SerializeField, Min(1f)] private float fontSize = 48f;

    private Camera viewCamera;

    private void Awake()
    {
        if (label == null)
            label = GetComponentInChildren<TMP_Text>(true);
    }

    public void Initialize(
        Transform head,
        string playerName,
        Camera playerCamera,
        Vector3 localOffset,
        bool hidden)
    {
        if (head == null)
        {
            Debug.LogError("PlayerNameplate needs a head transform.", this);
            return;
        }

        if (label == null)
            label = GetComponentInChildren<TMP_Text>(true);
        if (label == null)
        {
            Debug.LogError("PlayerNameplate needs a TextMeshPro component.", this);
            return;
        }

        transform.SetParent(head, false);
        transform.localPosition = localOffset;
        viewCamera = playerCamera;
        label.text = playerName;
        transform.localScale = Vector3.one * worldScale;
        label.fontSize = fontSize;
        label.fontStyle = FontStyles.Bold;
        label.color = Color.white;
        label.outlineWidth = 0.25f;
        label.outlineColor = Color.black;
        gameObject.SetActive(!hidden);
    }

    private void LateUpdate()
    {
        Camera cam = Camera.main;
        if (cam == null || !cam.isActiveAndEnabled)
            cam = viewCamera != null && viewCamera.isActiveAndEnabled ? viewCamera : null;
        if (cam == null)
            return;

        // TMP text reads correctly when its forward points away from the viewer.
        Vector3 awayFromViewer = transform.position - cam.transform.position;
        if (awayFromViewer.sqrMagnitude <= 0.0001f)
            return;

        Quaternion targetRotation = Quaternion.LookRotation(awayFromViewer, Vector3.up);
        float blend = 1f - Mathf.Exp(-billboardTurnSpeed * Time.deltaTime);
        transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, blend);
    }
}
