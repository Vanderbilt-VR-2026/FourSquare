using System;
using System.Linq;
using Fusion;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using UnityEngine.XR;
using Keyboard = UnityEngine.InputSystem.Keyboard;

[DisallowMultipleComponent]
public sealed class CityLobbyDisplay : MonoBehaviour
{
    private const float RefreshInterval = 0.5f;
    private const float PlacementDistance = 1.4f;
    private const float VerticalOffset = -0.25f;
    private const float HoldConfirmDuration = 1.1f;
    private const float ExitHoldDuration = 2f;

    private TMP_Text roomCodeLabelText;
    private TMP_Text roomCodeText;
    private TMP_Text playerCountText;
    private TMP_Text statusText;
    private TMP_Text actionPromptText;
    private Image holdProgressRing;
    private GameObject exitHoldDisplay;
    private Image exitHoldProgress;
    private Transform holdBadgeTransform;
    private FourSquareFusionPlayer localPlayer;
    private Transform viewTransform;
    private Canvas displayCanvas;
    private Color defaultStatusColor;
    private float nextRefreshTime;
    private float startRequestDeadline;
    private float queueRequestDeadline;
    private float transientStatusDeadline;
    private float holdTimer;
    private float exitHoldTimer;
    private float confirmationFlashDeadline;
    private string transientStatus;
    private bool displayVisible = true;
    private bool toggleButtonWasPressed;
    private bool holdMustRelease;
    private bool startRequestPending;
    private bool queueRequestPending;
    private bool queuedForNextRound;
    private bool exitRequested;
    private bool exitHoldMustRelease;

    public void Initialize(
        Transform head,
        Camera playerCamera,
        TMP_FontAsset titleFont,
        Material titleMaterial,
        TMP_FontAsset bodyFont,
        Material bodyMaterial,
        TMP_FontAsset emphasisFont,
        Material emphasisMaterial,
        Sprite panelSprite,
        Sprite panelOutlineSprite,
        FourSquareFusionPlayer owningPlayer)
    {
        if (owningPlayer == null || !owningPlayer.IsLocallyOwned)
        {
            Debug.LogError("City lobby UI can only be initialized for the locally owned player.", this);
            enabled = false;
            return;
        }

        if (head == null)
        {
            Debug.LogError("CityLobbyDisplay requires the local XR head transform.", this);
            enabled = false;
            return;
        }

        Camera eventCamera = playerCamera != null
            ? playerCamera
            : head.GetComponent<Camera>();
        if (eventCamera == null || !eventCamera.isActiveAndEnabled)
        {
            Debug.LogError(
                "City lobby display requires an enabled XR camera for world-space placement.",
                this);
            enabled = false;
            return;
        }

        viewTransform = eventCamera.transform;
        localPlayer = owningPlayer;
        if (titleFont == null || titleMaterial == null || bodyFont == null ||
            bodyMaterial == null || emphasisFont == null || emphasisMaterial == null ||
            panelSprite == null || panelOutlineSprite == null)
        {
            Debug.LogError(
                "City lobby display style is incomplete. Assign the Start Scene fonts, material presets, and rounded panel sprites on the VR Player prefab.",
                this);
        }

        transform.SetParent(null, true);
        transform.localScale = Vector3.one * 0.0012f;

        displayCanvas = gameObject.AddComponent<Canvas>();
        displayCanvas.renderMode = RenderMode.WorldSpace;
        displayCanvas.worldCamera = eventCamera;
        displayCanvas.sortingOrder = 110;

        RectTransform canvasRect = (RectTransform)transform;
        canvasRect.sizeDelta = new Vector2(760f, 360f);

        GameObject backgroundObject = new GameObject("Background", typeof(RectTransform), typeof(Image));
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

        Image outline = CreateImage("Panel Outline", backgroundObject.transform);
        outline.sprite = panelOutlineSprite;
        outline.type = Image.Type.Sliced;
        outline.color = new Color(0.22f, 0.74f, 0.97f, 0.7f);

        GameObject contentObject = new GameObject("Content", typeof(RectTransform));
        contentObject.transform.SetParent(backgroundObject.transform, false);
        RectTransform contentRect = (RectTransform)contentObject.transform;
        contentRect.anchorMin = new Vector2(0.065f, 0.055f);
        contentRect.anchorMax = new Vector2(0.935f, 0.945f);
        contentRect.offsetMin = Vector2.zero;
        contentRect.offsetMax = Vector2.zero;
        Transform contentRoot = contentObject.transform;

        roomCodeLabelText = CreateText(
            "Room Code Label", contentRoot,
            new Vector2(0.04f, 0.85f), new Vector2(0.96f, 0.97f),
            28f, new Color(0.9f, 0.93f, 0.97f, 1f), titleFont, titleMaterial);
        roomCodeLabelText.text = "ROOM CODE";

        roomCodeText = CreateText(
            "Room Code", contentRoot,
            new Vector2(0.04f, 0.62f), new Vector2(0.96f, 0.83f),
            54f, new Color(0.22f, 0.74f, 0.97f, 1f), emphasisFont, emphasisMaterial);

        playerCountText = CreateText(
            "Player Count", contentRoot,
            new Vector2(0.04f, 0.46f), new Vector2(0.96f, 0.57f),
            30f, new Color(0.93f, 0.95f, 0.98f, 1f), bodyFont, bodyMaterial);

        statusText = CreateText(
            "Lobby Status", contentRoot,
            new Vector2(0.04f, 0.36f), new Vector2(0.96f, 0.43f),
            20f, new Color(0.62f, 0.73f, 0.82f, 1f), bodyFont, bodyMaterial);
        statusText.textWrappingMode = TextWrappingModes.NoWrap;
        defaultStatusColor = statusText.color;

        CreateHoldConfirmPrompt(
            contentRoot,
            bodyFont,
            bodyMaterial,
            emphasisFont,
            emphasisMaterial);

        ControllerButtonPromptUI.Create(
            contentRoot,
            "PRESS",
            "B",
            "TO HIDE OR SHOW",
            bodyFont,
            bodyMaterial,
            emphasisFont,
            emphasisMaterial,
            21f,
            40f,
            new Vector2(0.04f, 0.015f),
            new Vector2(0.96f, 0.15f));

        CreateExitHoldDisplay(eventCamera, bodyFont, bodyMaterial, emphasisFont, emphasisMaterial);
        PlaceInFrontOfViewer();
        UpdateStatus();
    }

    private void CreateExitHoldDisplay(
        Camera camera,
        TMP_FontAsset bodyFont,
        Material bodyMaterial,
        TMP_FontAsset emphasisFont,
        Material emphasisMaterial)
    {
        exitHoldDisplay = new GameObject("Local Exit Hold Progress", typeof(RectTransform), typeof(Canvas));
        exitHoldDisplay.transform.localScale = Vector3.one * 0.0012f;
        Canvas canvas = exitHoldDisplay.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = camera;
        canvas.sortingOrder = 111;
        RectTransform rect = (RectTransform)exitHoldDisplay.transform;
        rect.sizeDelta = new Vector2(400f, 80f);

        Image background = CreateImage("Exit Background", exitHoldDisplay.transform);
        background.color = new Color(0.035f, 0.055f, 0.085f, 0.95f);
        ControllerButtonPromptUI.CreateHoldPrompt(
            exitHoldDisplay.transform, "HOLD", "B", "TO EXIT",
            bodyFont, bodyMaterial, emphasisFont, emphasisMaterial,
            24f, 45f, Vector2.zero, Vector2.one,
            out exitHoldProgress, out _, out _);
        exitHoldDisplay.SetActive(false);
    }

    private void OnDestroy()
    {
        if (exitHoldDisplay != null)
            Destroy(exitHoldDisplay);
    }

    private void OnDisable()
    {
        exitHoldTimer = 0f;
        if (exitHoldDisplay != null)
            exitHoldDisplay.SetActive(false);
    }

    private static Image CreateImage(string objectName, Transform parent)
    {
        GameObject imageObject = new GameObject(objectName, typeof(RectTransform), typeof(Image));
        imageObject.transform.SetParent(parent, false);
        RectTransform imageRect = (RectTransform)imageObject.transform;
        imageRect.anchorMin = Vector2.zero;
        imageRect.anchorMax = Vector2.one;
        imageRect.offsetMin = Vector2.zero;
        imageRect.offsetMax = Vector2.zero;
        Image image = imageObject.GetComponent<Image>();
        image.raycastTarget = false;
        return image;
    }

    private static TMP_Text CreateText(
        string objectName,
        Transform parent,
        Vector2 anchorMin,
        Vector2 anchorMax,
        float fontSize,
        Color color,
        TMP_FontAsset font,
        Material material)
    {
        GameObject textObject = new GameObject(objectName, typeof(RectTransform));
        textObject.transform.SetParent(parent, false);
        RectTransform textRect = (RectTransform)textObject.transform;
        textRect.anchorMin = anchorMin;
        textRect.anchorMax = anchorMax;
        textRect.offsetMin = Vector2.zero;
        textRect.offsetMax = Vector2.zero;

        TextMeshProUGUI text = textObject.AddComponent<TextMeshProUGUI>();
        text.alignment = TextAlignmentOptions.Center;
        text.fontSize = fontSize;
        text.color = color;
        text.raycastTarget = false;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        if (font != null)
            text.font = font;
        if (material != null)
            text.fontSharedMaterial = material;
        return text;
    }

    private void CreateHoldConfirmPrompt(
        Transform parent,
        TMP_FontAsset bodyFont,
        Material bodyMaterial,
        TMP_FontAsset font,
        Material material)
    {
        GameObject promptObject = new GameObject(
            "Lobby Hold Confirm Prompt",
            typeof(RectTransform));
        promptObject.transform.SetParent(parent, false);

        RectTransform promptRect = (RectTransform)promptObject.transform;
        promptRect.anchorMin = new Vector2(0.12f, 0.18f);
        promptRect.anchorMax = new Vector2(0.88f, 0.34f);
        promptRect.offsetMin = Vector2.zero;
        promptRect.offsetMax = Vector2.zero;

        ControllerButtonPromptUI.CreateHoldPrompt(
            promptObject.transform,
            "HOLD",
            "A",
            "TO START GAME",
            bodyFont,
            bodyMaterial,
            font,
            material,
            23f,
            46f,
            Vector2.zero,
            Vector2.one,
            out holdProgressRing,
            out holdBadgeTransform,
            out actionPromptText);
    }

    private void PerformEligibleAction()
    {
        NetworkRunner runner = GetRunner();
        if (runner == null || !runner.IsRunning || localPlayer == null)
            return;

        bool gameInProgress = IsGameInProgress();
        if (!gameInProgress)
        {
            if (!runner.IsSharedModeMasterClient)
                return;
            if (!PlayerJoinCourt.CanStartGame)
            {
                transientStatus = "WAITING FOR PLAYERS";
                transientStatusDeadline = Time.unscaledTime + 2f;
                UpdateStatus();
                return;
            }

            startRequestPending = true;
            startRequestDeadline = Time.unscaledTime + 5f;
            localPlayer.RequestGameStart();
            SetConfirmationFlash();
            UpdateStatus();
            return;
        }

        if (localPlayer.PlayerRole != SquareRole.Spectator ||
            queuedForNextRound || queueRequestPending)
        {
            return;
        }

        NetworkBallController networkBall = FindFirstObjectByType<NetworkBallController>();
        if (networkBall == null)
        {
            Debug.LogError("Cannot queue for the next round because the network ball is unavailable.", this);
            transientStatus = "JOIN REQUEST UNAVAILABLE";
            transientStatusDeadline = Time.unscaledTime + 2f;
            UpdateStatus();
            return;
        }

        queueRequestPending = true;
        queuedForNextRound = true;
        queueRequestDeadline = Time.unscaledTime + 5f;
        networkBall.RequestJoinNextRound();
        SetConfirmationFlash();
        UpdateStatus();
    }

    private void SetConfirmationFlash()
    {
        confirmationFlashDeadline = Time.unscaledTime + 0.35f;
    }

    private void UpdateHoldInput(bool aButtonPressed)
    {
        if (!IsDisplayVisible())
        {
            if (aButtonPressed)
                holdMustRelease = true;
            ResetHoldProgress();
            return;
        }

        if (!CanConfirmAction())
        {
            if (aButtonPressed)
                holdMustRelease = true;
            ResetHoldProgress();
            return;
        }

        if (holdMustRelease)
        {
            if (!aButtonPressed)
                holdMustRelease = false;
            ResetHoldProgress();
            return;
        }

        if (aButtonPressed)
        {
            holdTimer = Mathf.Min(HoldConfirmDuration, holdTimer + Time.unscaledDeltaTime);
            if (holdTimer >= HoldConfirmDuration)
            {
                holdMustRelease = true;
                PerformEligibleAction();
            }
        }
        else
        {
            ResetHoldProgress();
        }

        UpdateHoldVisuals();
    }

    private bool CanConfirmAction()
    {
        if (!IsDisplayVisible() || localPlayer == null)
            return false;

        NetworkRunner runner = GetRunner();
        if (runner == null || !runner.IsRunning)
            return false;

        if (!IsGameInProgress())
        {
            return runner.IsSharedModeMasterClient && !startRequestPending;
        }

        return localPlayer.PlayerRole == SquareRole.Spectator &&
            !queuedForNextRound &&
            !queueRequestPending;
    }

    private bool IsDisplayVisible()
    {
        return displayVisible &&
            displayCanvas != null &&
            displayCanvas.enabled &&
            gameObject.activeInHierarchy;
    }

    private void UpdateHoldVisuals()
    {
        float progress = Mathf.Clamp01(holdTimer / HoldConfirmDuration);
        if (holdProgressRing != null)
            holdProgressRing.fillAmount = progress;
        if (holdBadgeTransform != null)
            holdBadgeTransform.localScale = Vector3.one * (1f + progress * 0.08f);

        if (actionPromptText != null)
            actionPromptText.color = Color.Lerp(
                new Color(0.91f, 0.95f, 0.98f, 1f),
                new Color(0.42f, 0.83f, 1f, 1f),
                progress);
    }

    private void ResetHoldProgress()
    {
        holdTimer = 0f;
        UpdateHoldVisuals();
    }

    private void Update()
    {
        bool secondaryPressed = InputDevices.GetDeviceAtXRNode(XRNode.RightHand)
            .TryGetFeatureValue(CommonUsages.secondaryButton, out bool secondaryButtonPressed)
            && secondaryButtonPressed;
        bool primaryPressed = InputDevices.GetDeviceAtXRNode(XRNode.RightHand)
            .TryGetFeatureValue(CommonUsages.primaryButton, out bool primaryButtonPressed)
            && primaryButtonPressed;

        if (secondaryPressed && !toggleButtonWasPressed)
        {
            displayVisible = !displayVisible;
            if (displayVisible)
                PlaceInFrontOfViewer();
            displayCanvas.enabled = displayVisible;
            if (primaryPressed)
                holdMustRelease = true;
        }
        toggleButtonWasPressed = secondaryPressed;

        Keyboard keyboard = Keyboard.current;
        UpdateExitHold(secondaryPressed || (keyboard != null && keyboard.bKey.isPressed));
        UpdateHoldInput(primaryPressed);
        if (actionPromptText != null &&
            actionPromptText.transform.parent.gameObject.activeSelf &&
            IsGameInProgress() &&
            localPlayer != null &&
            localPlayer.PlayerRole != SquareRole.Spectator)
        {
            UpdateStatus();
        }

        if (Time.unscaledTime < nextRefreshTime)
            return;

        nextRefreshTime = Time.unscaledTime + RefreshInterval;
        UpdateStatus();
    }

    private void UpdateExitHold(bool held)
    {
        if (exitRequested || exitHoldDisplay == null)
            return;

        if (!held)
        {
            exitHoldTimer = 0f;
            exitHoldMustRelease = false;
            exitHoldProgress.fillAmount = 0f;
            exitHoldDisplay.SetActive(false);
            return;
        }

        if (exitHoldMustRelease)
            return;

        exitHoldTimer = Mathf.Min(ExitHoldDuration, exitHoldTimer + Time.unscaledDeltaTime);
        exitHoldProgress.fillAmount = exitHoldTimer / ExitHoldDuration;
        exitHoldDisplay.SetActive(true);
        if (viewTransform != null)
        {
            Vector3 forward = Vector3.ProjectOnPlane(viewTransform.forward, Vector3.up);
            if (forward.sqrMagnitude < 0.0001f)
                forward = Vector3.forward;
            forward.Normalize();
            Vector3 position = viewTransform.position + forward * PlacementDistance +
                Vector3.up * (VerticalOffset - 0.38f);
            exitHoldDisplay.transform.SetPositionAndRotation(
                position, Quaternion.LookRotation(forward, Vector3.up));
        }

        if (exitHoldTimer >= ExitHoldDuration)
        {
            exitRequested = true;
            exitHoldMustRelease = true;
            exitHoldDisplay.SetActive(false);
            LeaveSessionAndLoadEndScene();
        }
    }

    private async void LeaveSessionAndLoadEndScene()
    {
        try
        {
            const string endScenePath = "Assets/Scenes/EndScene.unity";
            int sceneIndex = SceneUtility.GetBuildIndexByScenePath(endScenePath);
            if (sceneIndex < 0)
            {
                Debug.LogError($"End scene '{endScenePath}' is not enabled in Build Settings.", this);
                exitRequested = false;
                return;
            }

            MultiplayerRoomManager roomManager = MultiplayerRoomManager.Instance;
            if (roomManager != null && roomManager.IsConnected)
                await roomManager.LeaveRoom();
            else if (FourSquareFusionSession.Instance != null)
                await FourSquareFusionSession.Instance.DisconnectAsync();

            SceneManager.LoadScene(sceneIndex);
        }
        catch (Exception exception)
        {
            Debug.LogException(exception);
            if (this != null)
                exitRequested = false;
        }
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
            + forward * PlacementDistance
            + Vector3.up * VerticalOffset;

        Vector3 awayFromViewer = transform.position - viewTransform.position;
        if (awayFromViewer.sqrMagnitude > 0.0001f)
            transform.rotation = Quaternion.LookRotation(awayFromViewer, Vector3.up);
    }

    private void UpdateStatus()
    {
        if (statusText == null || roomCodeText == null || playerCountText == null)
            return;

        MultiplayerRoomManager roomManager = MultiplayerRoomManager.Instance;
        NetworkRunner runner = GetRunner();

        string roomCode = roomManager != null ? roomManager.CurrentRoomCode : null;
        if (string.IsNullOrEmpty(roomCode) && runner != null && runner.IsRunning)
            roomCode = runner.SessionInfo.Name;

        if (runner == null || !runner.IsRunning)
        {
            int disconnectedPlayerCount = roomManager != null ? roomManager.PlayerCount : 0;
            int disconnectedMaximumPlayers = roomManager != null ? roomManager.MaximumPlayers : 4;
            roomCodeText.text = string.IsNullOrEmpty(roomCode) ? "----" : roomCode;
            playerCountText.text = $"PLAYERS : {disconnectedPlayerCount}/{disconnectedMaximumPlayers}";
            statusText.text = "STATUS: RECONNECTING";
            statusText.gameObject.SetActive(true);
            if (actionPromptText != null)
                actionPromptText.transform.parent.gameObject.SetActive(false);
            ApplyStatusColor();
            return;
        }

        int playerCount = roomManager != null
            ? roomManager.PlayerCount
            : runner.ActivePlayers.Count();
        int maximumPlayers = roomManager != null ? roomManager.MaximumPlayers : 4;
        roomCodeText.text = string.IsNullOrEmpty(roomCode) ? "----" : roomCode;
        playerCountText.text = $"PLAYERS : {playerCount}/{maximumPlayers}";

        bool gameInProgress = IsGameInProgress();
        bool localPlayerIsActive = localPlayer != null &&
            localPlayer.PlayerRole != SquareRole.Spectator;
        if (startRequestPending && Time.unscaledTime >= startRequestDeadline)
            startRequestPending = false;
        if (queueRequestPending && Time.unscaledTime >= queueRequestDeadline)
        {
            queueRequestPending = false;
            queuedForNextRound = false;
            transientStatus = "JOIN REQUEST TIMED OUT";
            transientStatusDeadline = Time.unscaledTime + 2f;
        }

        bool showActionPrompt = false;
        string actionLabel = string.Empty;
        string status;

        if (!gameInProgress)
        {
            if (runner.IsSharedModeMasterClient)
            {
                showActionPrompt = true;
                actionLabel = "TO START GAME";
                status = startRequestPending
                    ? "STARTING GAME"
                    : PlayerJoinCourt.CanStartGame
                        ? "LOBBY READY"
                        : "WAITING FOR PLAYERS";
            }
            else
            {
                status = "WAITING FOR HOST TO START";
            }
        }
        else if (localPlayerIsActive)
        {
            queuedForNextRound = false;
            queueRequestPending = false;
            status = "IN GAME";
        }
        else if (queuedForNextRound)
        {
            status = "QUEUED FOR NEXT ROUND";
        }
        else
        {
            showActionPrompt = true;
            actionLabel = "TO JOIN GAME";
            status = queueRequestPending ? "REQUESTING NEXT ROUND" : "MATCH IN PROGRESS";
        }

        if (!localPlayerIsActive && !queuedForNextRound &&
            !string.IsNullOrEmpty(transientStatus) &&
            Time.unscaledTime < transientStatusDeadline)
        {
            status = transientStatus;
        }
        else if (Time.unscaledTime >= transientStatusDeadline)
        {
            transientStatus = null;
        }

        if (actionPromptText != null)
        {
            actionPromptText.text = actionLabel;
            actionPromptText.transform.parent.gameObject.SetActive(showActionPrompt);
        }
        statusText.text = status;
        statusText.gameObject.SetActive(!string.IsNullOrEmpty(status));
        ApplyStatusColor();
    }

    private void ApplyStatusColor()
    {
        if (statusText == null)
            return;

        statusText.color = Time.unscaledTime < confirmationFlashDeadline
            ? new Color(0.35f, 0.9f, 1f, 1f)
            : defaultStatusColor;
    }

    public void SetJoinQueueStatus(bool queued, bool requestAccepted)
    {
        queueRequestPending = false;
        queuedForNextRound = queued;
        if (requestAccepted)
        {
            transientStatus = null;
            transientStatusDeadline = 0f;
        }
        else
        {
            transientStatus = "JOIN REQUEST UNAVAILABLE";
            transientStatusDeadline = Time.unscaledTime + 2f;
        }

        UpdateStatus();
    }

    private NetworkRunner GetRunner()
    {
        MultiplayerRoomManager roomManager = MultiplayerRoomManager.Instance;
        NetworkRunner runner = roomManager != null ? roomManager.Runner : null;
        if ((runner == null || !runner.IsRunning) && FourSquareFusionSession.Instance != null)
            runner = FourSquareFusionSession.Instance.Runner;
        return runner;
    }

    private bool IsGameInProgress()
    {
        return (GameStateManager.Instance != null && GameStateManager.Instance.HasGameStarted)
            || (FoursquareGameManager.Instance != null &&
                FoursquareGameManager.Instance.CurrentState != FoursquareGameState.WaitingToStart);
    }
}

public static class ControllerButtonPromptUI
{
    private static Sprite circleSprite;

    public static RectTransform Create(
        Transform parent,
        string prefix,
        string buttonLabel,
        string suffix,
        TMP_FontAsset bodyFont,
        Material bodyMaterial,
        TMP_FontAsset buttonFont,
        Material buttonMaterial,
        float fontSize,
        float badgeSize,
        Vector2 anchorMin,
        Vector2 anchorMax)
    {
        return CreateInternal(
            parent,
            prefix,
            buttonLabel,
            suffix,
            bodyFont,
            bodyMaterial,
            buttonFont,
            buttonMaterial,
            fontSize,
            badgeSize,
            anchorMin,
            anchorMax,
            out _,
            out _,
            out _);
    }

    public static RectTransform CreateHoldPrompt(
        Transform parent,
        string prefix,
        string buttonLabel,
        string suffix,
        TMP_FontAsset bodyFont,
        Material bodyMaterial,
        TMP_FontAsset buttonFont,
        Material buttonMaterial,
        float fontSize,
        float badgeSize,
        Vector2 anchorMin,
        Vector2 anchorMax,
        out Image progressRing,
        out Transform badgeTransform,
        out TMP_Text suffixLabel)
    {
        return CreateInternal(
            parent,
            prefix,
            buttonLabel,
            suffix,
            bodyFont,
            bodyMaterial,
            buttonFont,
            buttonMaterial,
            fontSize,
            badgeSize,
            anchorMin,
            anchorMax,
            out progressRing,
            out badgeTransform,
            out suffixLabel);
    }

    private static RectTransform CreateInternal(
        Transform parent,
        string prefix,
        string buttonLabel,
        string suffix,
        TMP_FontAsset bodyFont,
        Material bodyMaterial,
        TMP_FontAsset buttonFont,
        Material buttonMaterial,
        float fontSize,
        float badgeSize,
        Vector2 anchorMin,
        Vector2 anchorMax,
        out Image progressRing,
        out Transform badgeTransform,
        out TMP_Text suffixLabel)
    {
        GameObject rowObject = new GameObject(
            "Controller Button Prompt",
            typeof(RectTransform),
            typeof(HorizontalLayoutGroup));
        rowObject.transform.SetParent(parent, false);

        RectTransform rowRect = (RectTransform)rowObject.transform;
        rowRect.anchorMin = anchorMin;
        rowRect.anchorMax = anchorMax;
        rowRect.offsetMin = Vector2.zero;
        rowRect.offsetMax = Vector2.zero;

        HorizontalLayoutGroup layout = rowObject.GetComponent<HorizontalLayoutGroup>();
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;
        layout.spacing = 10f;

        CreateLabel(rowObject.transform, "Prompt Prefix", prefix, bodyFont, bodyMaterial, fontSize);
        badgeTransform = CreateBadge(
            rowObject.transform,
            buttonLabel,
            buttonFont,
            buttonMaterial,
            badgeSize,
            out progressRing);
        suffixLabel = CreateLabel(
            rowObject.transform,
            "Prompt Suffix",
            suffix,
            bodyFont,
            bodyMaterial,
            fontSize);
        return rowRect;
    }

    private static TMP_Text CreateLabel(
        Transform parent,
        string objectName,
        string text,
        TMP_FontAsset font,
        Material material,
        float fontSize)
    {
        GameObject labelObject = new GameObject(objectName, typeof(RectTransform));
        labelObject.transform.SetParent(parent, false);

        TextMeshProUGUI label = labelObject.AddComponent<TextMeshProUGUI>();
        label.text = text;
        label.fontSize = fontSize;
        label.color = new Color(0.82f, 0.87f, 0.93f, 1f);
        label.alignment = TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.raycastTarget = false;
        ApplyFont(label, font, material);
        return label;
    }

    private static Transform CreateBadge(
        Transform parent,
        string buttonLabel,
        TMP_FontAsset font,
        Material material,
        float badgeSize,
        out Image progressRing)
    {
        GameObject badgeObject = new GameObject(
            "Button Badge",
            typeof(RectTransform),
            typeof(Image),
            typeof(LayoutElement));
        badgeObject.transform.SetParent(parent, false);

        LayoutElement layout = badgeObject.GetComponent<LayoutElement>();
        layout.preferredWidth = badgeSize;
        layout.preferredHeight = badgeSize;
        layout.minWidth = badgeSize;
        layout.minHeight = badgeSize;

        Image ring = badgeObject.GetComponent<Image>();
        ring.sprite = GetCircleSprite();
        ring.color = new Color(0.22f, 0.74f, 0.97f, 1f);
        ring.raycastTarget = false;

        GameObject progressObject = new GameObject(
            "Hold Progress Ring",
            typeof(RectTransform),
            typeof(Image));
        progressObject.transform.SetParent(badgeObject.transform, false);
        RectTransform progressRect = (RectTransform)progressObject.transform;
        progressRect.anchorMin = Vector2.zero;
        progressRect.anchorMax = Vector2.one;
        progressRect.offsetMin = Vector2.zero;
        progressRect.offsetMax = Vector2.zero;
        progressRing = progressObject.GetComponent<Image>();
        progressRing.sprite = ring.sprite;
        progressRing.type = Image.Type.Filled;
        progressRing.fillMethod = Image.FillMethod.Radial360;
        progressRing.fillOrigin = (int)Image.Origin360.Top;
        progressRing.fillClockwise = true;
        progressRing.fillAmount = 0f;
        progressRing.color = new Color(0.48f, 0.88f, 1f, 1f);
        progressRing.raycastTarget = false;

        GameObject centerObject = new GameObject(
            "Badge Center",
            typeof(RectTransform),
            typeof(Image));
        centerObject.transform.SetParent(badgeObject.transform, false);

        RectTransform centerRect = (RectTransform)centerObject.transform;
        centerRect.anchorMin = new Vector2(0.12f, 0.12f);
        centerRect.anchorMax = new Vector2(0.88f, 0.88f);
        centerRect.offsetMin = Vector2.zero;
        centerRect.offsetMax = Vector2.zero;

        Image center = centerObject.GetComponent<Image>();
        center.sprite = ring.sprite;
        center.color = new Color(0.035f, 0.055f, 0.085f, 1f);
        center.raycastTarget = false;

        GameObject labelObject = new GameObject("Button Letter", typeof(RectTransform));
        labelObject.transform.SetParent(centerObject.transform, false);
        RectTransform labelRect = (RectTransform)labelObject.transform;
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = Vector2.zero;
        labelRect.offsetMax = Vector2.zero;

        TextMeshProUGUI label = labelObject.AddComponent<TextMeshProUGUI>();
        label.text = buttonLabel;
        label.fontSize = badgeSize * 0.48f;
        label.color = Color.white;
        label.alignment = TextAlignmentOptions.Center;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.raycastTarget = false;
        ApplyFont(label, font, material);
        return badgeObject.transform;
    }

    private static void ApplyFont(TMP_Text text, TMP_FontAsset font, Material material)
    {
        if (font != null)
            text.font = font;
        if (material != null)
            text.fontSharedMaterial = material;
    }

    public static Sprite GetCircleSprite()
    {
        if (circleSprite != null)
            return circleSprite;

        const int textureSize = 64;
        const int samplesPerAxis = 4;
        const float radius = 30f;
        Texture2D texture = new Texture2D(textureSize, textureSize, TextureFormat.RGBA32, false);
        texture.name = "Controller Button Badge Circle";
        texture.filterMode = FilterMode.Bilinear;
        texture.wrapMode = TextureWrapMode.Clamp;

        Color[] pixels = new Color[textureSize * textureSize];
        for (int y = 0; y < textureSize; y++)
        {
            for (int x = 0; x < textureSize; x++)
            {
                int coveredSamples = 0;
                for (int sampleY = 0; sampleY < samplesPerAxis; sampleY++)
                {
                    for (int sampleX = 0; sampleX < samplesPerAxis; sampleX++)
                    {
                        float px = x + (sampleX + 0.5f) / samplesPerAxis - textureSize * 0.5f;
                        float py = y + (sampleY + 0.5f) / samplesPerAxis - textureSize * 0.5f;
                        if (px * px + py * py <= radius * radius)
                            coveredSamples++;
                    }
                }

                float alpha = coveredSamples / (float)(samplesPerAxis * samplesPerAxis);
                pixels[y * textureSize + x] = new Color(1f, 1f, 1f, alpha);
            }
        }

        texture.SetPixels(pixels);
        texture.Apply(false, false);
        circleSprite = Sprite.Create(
            texture,
            new Rect(0f, 0f, textureSize, textureSize),
            new Vector2(0.5f, 0.5f),
            textureSize);
        circleSprite.name = "Controller Button Badge Circle";
        return circleSprite;
    }
}
