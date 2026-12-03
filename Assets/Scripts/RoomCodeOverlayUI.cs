using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;

[RequireComponent(typeof(Canvas))]
public class RoomCodeOverlayUI : MonoBehaviour
{
    [SerializeField] private TMP_Text roomCodeText;
    [SerializeField] private TMP_Text playerCountText;
    [SerializeField] private TMP_FontAsset bodyFont;
    [SerializeField] private Material bodyMaterial;
    [SerializeField] private TMP_FontAsset emphasisFont;
    [SerializeField] private Material emphasisMaterial;
    [SerializeField] private Sprite panelSprite;
    [SerializeField] private Sprite panelOutlineSprite;
    [SerializeField, Min(0.1f)] private float placementDistance = 1.4f;
    [SerializeField] private float verticalOffset = -0.25f;

    private Canvas canvas;
    private MultiplayerRoomManager multiplayerRoomManager;
    private Transform viewTransform;
    private string displayedRoomCode;
    private int displayedPlayerCount = -1;
    private int displayedMaximumPlayers = -1;
    private bool isVisible;
    private bool toggleButtonWasPressed;
    private RectTransform togglePromptRow;

    public void Initialize(Camera viewerCamera, string roomCode)
    {
        if (viewerCamera == null || !viewerCamera.isActiveAndEnabled)
        {
            Debug.LogError("Cannot initialize the lobby code canvas without an enabled XR camera.", this);
            return;
        }

        gameObject.SetActive(true);
        viewTransform = viewerCamera.transform;
        ConfigureCanvas(viewerCamera);
        EnsureRoomCodeText();
        SetRoomCode(roomCode);
        isVisible = true;
        canvas.enabled = true;
        PlaceInFrontOfViewer();
    }

    public void AttachToHead(Transform head)
    {
        if (head == null)
        {
            Debug.LogError("Cannot attach the player overlay without a headset transform.", this);
            return;
        }

        Camera headCamera = head.GetComponent<Camera>();
        if (headCamera == null)
        {
            Debug.LogError("Cannot attach the player overlay without a headset camera.", this);
            return;
        }

        viewTransform = headCamera.transform;
        ConfigureCanvas(headCamera);
        EnsureRoomCodeText();
        PlaceInFrontOfViewer();
        SetVisible(true);
    }

    public void SetVisible(bool isVisible)
    {
        if (this.isVisible == isVisible)
            return;

        if (isVisible && !this.isVisible)
            PlaceInFrontOfViewer();

        this.isVisible = isVisible;
        if (canvas != null)
            canvas.enabled = isVisible;
    }

    public void SetRoomCode(string roomCode)
    {
        if (roomCodeText == null)
            return;

        string displayCode = string.IsNullOrWhiteSpace(roomCode) ? "----" : roomCode;
        roomCodeText.text = $"ROOM CODE:\n<color=#38BDF8>{displayCode}</color>";
        displayedRoomCode = displayCode;
    }

    private void ConfigureCanvas(Camera viewerCamera)
    {
        if (canvas == null)
            canvas = GetComponent<Canvas>();

        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = viewerCamera;
        canvas.sortingOrder = 110;

        transform.SetParent(null, true);
        transform.localScale = Vector3.one * 0.0012f;
        RectTransform canvasRect = transform as RectTransform;
        if (canvasRect != null)
            canvasRect.sizeDelta = new Vector2(700f, 270f);
    }

    private void EnsureRoomCodeText()
    {
        Transform contentRoot = transform;
        if (roomCodeText == null)
        {
            GameObject backgroundObject = new GameObject(
                "Background", typeof(RectTransform), typeof(Image));
            backgroundObject.transform.SetParent(transform, false);
            RectTransform backgroundRect = (RectTransform)backgroundObject.transform;
            backgroundRect.anchorMin = Vector2.zero;
            backgroundRect.anchorMax = Vector2.one;
            backgroundRect.offsetMin = Vector2.zero;
            backgroundRect.offsetMax = Vector2.zero;

            Image background = backgroundObject.GetComponent<Image>();
            background.sprite = panelSprite;
            background.type = Image.Type.Sliced;
            background.color = new Color(0.035f, 0.055f, 0.085f, 0.96f);
            background.raycastTarget = false;

            contentRoot = backgroundObject.transform;
            GameObject outlineObject = new GameObject(
                "Panel Outline", typeof(RectTransform), typeof(Image));
            outlineObject.transform.SetParent(contentRoot, false);
            RectTransform outlineRect = (RectTransform)outlineObject.transform;
            outlineRect.anchorMin = Vector2.zero;
            outlineRect.anchorMax = Vector2.one;
            outlineRect.offsetMin = Vector2.zero;
            outlineRect.offsetMax = Vector2.zero;
            Image outline = outlineObject.GetComponent<Image>();
            outline.sprite = panelOutlineSprite;
            outline.type = Image.Type.Sliced;
            outline.color = new Color(0.22f, 0.74f, 0.97f, 0.7f);
            outline.raycastTarget = false;

            GameObject textObject = new GameObject("Room Code", typeof(RectTransform));
            textObject.transform.SetParent(contentRoot, false);
            RectTransform textRect = (RectTransform)textObject.transform;
            textRect.anchorMin = new Vector2(0.04f, 0.36f);
            textRect.anchorMax = new Vector2(0.96f, 0.96f);
            textRect.offsetMin = Vector2.zero;
            textRect.offsetMax = Vector2.zero;

            roomCodeText = textObject.AddComponent<TextMeshProUGUI>();
            roomCodeText.alignment = TextAlignmentOptions.Center;
            roomCodeText.fontSize = 48f;
            roomCodeText.color = Color.white;
            roomCodeText.raycastTarget = false;
        }
        else if (roomCodeText.transform.parent != null)
        {
            contentRoot = roomCodeText.transform.parent;
        }

        roomCodeText.richText = true;
        ApplyFont(roomCodeText, emphasisFont, emphasisMaterial);

        if (playerCountText == null)
        {
            GameObject countObject = new GameObject("Player Count", typeof(RectTransform));
            countObject.transform.SetParent(contentRoot, false);
            RectTransform countRect = (RectTransform)countObject.transform;
            countRect.anchorMin = new Vector2(0.04f, 0.19f);
            countRect.anchorMax = new Vector2(0.96f, 0.34f);
            countRect.offsetMin = Vector2.zero;
            countRect.offsetMax = Vector2.zero;

            playerCountText = countObject.AddComponent<TextMeshProUGUI>();
            playerCountText.alignment = TextAlignmentOptions.Center;
            playerCountText.fontSize = 30f;
            playerCountText.color = Color.white;
            playerCountText.raycastTarget = false;
        }
        ApplyFont(playerCountText, bodyFont, bodyMaterial);

        if (togglePromptRow == null)
        {
            togglePromptRow = ControllerButtonPromptUI.Create(
                contentRoot,
                "PRESS",
                "B",
                "TO HIDE OR REOPEN",
                bodyFont,
                bodyMaterial,
                emphasisFont,
                emphasisMaterial,
                21f,
                40f,
                new Vector2(0.04f, 0.02f),
                new Vector2(0.96f, 0.16f));
        }
    }

    private static void ApplyFont(TMP_Text text, TMP_FontAsset font, Material material)
    {
        if (font != null)
            text.font = font;
        if (material != null)
            text.fontSharedMaterial = material;
    }

    private void PlaceInFrontOfViewer()
    {
        if (viewTransform == null)
            return;

        Vector3 forward = Vector3.ProjectOnPlane(viewTransform.forward, Vector3.up);
        if (forward.sqrMagnitude < 0.0001f)
            forward = Vector3.forward;
        forward.Normalize();

        transform.position = viewTransform.position
            + forward * placementDistance
            + Vector3.up * verticalOffset;

        Vector3 awayFromViewer = transform.position - viewTransform.position;
        if (awayFromViewer.sqrMagnitude > 0.0001f)
            transform.rotation = Quaternion.LookRotation(awayFromViewer, Vector3.up);
    }

    private void Awake()
    {
        canvas = GetComponent<Canvas>();
    }

    private void Start()
    {
        UpdateRoomCode();
    }

    private void Update()
    {
        bool pressed = InputDevices.GetDeviceAtXRNode(XRNode.RightHand)
            .TryGetFeatureValue(CommonUsages.secondaryButton, out bool secondaryButtonPressed)
            && secondaryButtonPressed;
        if (pressed && !toggleButtonWasPressed)
            SetVisible(!isVisible);
        toggleButtonWasPressed = pressed;

        UpdateRoomCode();
    }

    private void UpdateRoomCode()
    {
        if (multiplayerRoomManager == null)
            multiplayerRoomManager = MultiplayerRoomManager.Instance;

        if (multiplayerRoomManager == null)
            return;

        string roomCode = multiplayerRoomManager.CurrentRoomCode ?? string.Empty;
        string displayCode = string.IsNullOrWhiteSpace(roomCode) ? "----" : roomCode;
        if (displayedRoomCode != displayCode)
            SetRoomCode(roomCode);

        int playerCount = multiplayerRoomManager.PlayerCount;
        int maximumPlayers = multiplayerRoomManager.MaximumPlayers;
        if (playerCountText != null &&
            (playerCount != displayedPlayerCount || maximumPlayers != displayedMaximumPlayers))
        {
            playerCountText.text = $"PLAYERS : {playerCount}/{maximumPlayers}";
            displayedPlayerCount = playerCount;
            displayedMaximumPlayers = maximumPlayers;
        }
    }
}
