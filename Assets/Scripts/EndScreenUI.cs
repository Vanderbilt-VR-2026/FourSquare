using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

public class EndScreenUI : MonoBehaviour
{
    [Header("Buttons")]
    [SerializeField] private Button playAgainButton;
    [SerializeField] private Button quitButton;

    [Header("Panels")]
    [SerializeField] private GameObject endScreenPanel;

    [Header("Scoreboard Style")]
    [SerializeField] private TMP_FontAsset bodyFont;
    [SerializeField] private Material bodyMaterial;
    [SerializeField] private TMP_FontAsset emphasisFont;
    [SerializeField] private Material emphasisMaterial;
    [SerializeField] private Sprite panelOutlineSprite;

    [Header("VR Menu Placement")]
    [SerializeField] private Transform playerCamera;
    [SerializeField] private Transform menuCanvas;

    // Distance of the menu from the player's headset.
    [SerializeField] private float menuDistance = 2f;

    // Moves the menu slightly above eye level.
    [SerializeField] private float menuHeightOffset = 0.15f;

    private IEnumerator Start()
    {
        BuildScoreboard();
        // Hide all UI panels while XR tracking initializes.
        // This prevents the menu from briefly appearing
        // backwards before it is positioned correctly.
        if (endScreenPanel != null)
            endScreenPanel.SetActive(false);

        // Give Quest/XR tracking time to establish
        // the correct headset position and direction.
        yield return new WaitForSeconds(0.5f);

        // Position the canvas once in front of the player.
        CenterMenuInFrontOfPlayer();

        // Show only the main End Screen.
        ShowEndScreen();
    }

    private void BuildScoreboard()
    {
        if (endScreenPanel == null || bodyFont == null || bodyMaterial == null ||
            emphasisFont == null || emphasisMaterial == null || panelOutlineSprite == null)
        {
            Debug.LogError("End scoreboard requires its panel, Room Code fonts, materials, and outline sprite.", this);
            return;
        }

        GameObject outlineObject = new GameObject("Panel Outline", typeof(RectTransform), typeof(Image));
        outlineObject.transform.SetParent(endScreenPanel.transform, false);
        outlineObject.transform.SetAsFirstSibling();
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

        CreateScoreText("Player Header", "PLAYER", -255f, 155f, 205f, 48f, 23f, true);
        CreateScoreText("Score Header", "SCORE", -95f, 155f, 110f, 48f, 23f, true);
        CreateScoreText("Times Eliminated Header", "TIMES\nELIMINATED", 65f, 155f, 170f, 58f, 21f, true);
        CreateScoreText("Knockouts Header", "ELIMINATIONS /\nKNOCKOUTS", 250f, 155f, 190f, 58f, 21f, true);

        List<FourSquarePlayer> players = new List<FourSquarePlayer>(MatchResults.Players);
        players.Sort((left, right) =>
        {
            int scoreOrder = right.score.CompareTo(left.score);
            return scoreOrder != 0 ? scoreOrder : string.CompareOrdinal(left.playerName, right.playerName);
        });

        if (players.Count == 0)
        {
            CreateScoreText("No Results", "NO MATCH RESULTS AVAILABLE", 0f, 35f, 680f, 60f, 26f, false);
            return;
        }

        for (int i = 0; i < players.Count; i++)
        {
            FourSquarePlayer player = players[i];
            float y = 95f - i * 58f;
            CreateScoreText("Player", player.playerName, -255f, y, 205f, 48f, 26f, false);
            CreateScoreText("Score", player.score.ToString(), -95f, y, 110f, 48f, 29f, true);
            CreateScoreText("Times Eliminated", player.eliminationsCount.ToString(), 65f, y, 170f, 48f, 29f, true);
            CreateScoreText("Knockouts", player.knockoutsCount.ToString(), 250f, y, 190f, 48f, 29f, true);
        }
    }

    private void CreateScoreText(string objectName, string value, float x, float y,
        float width, float height, float size, bool emphasis)
    {
        GameObject textObject = new GameObject(objectName, typeof(RectTransform), typeof(TextMeshProUGUI));
        textObject.transform.SetParent(endScreenPanel.transform, false);
        RectTransform rect = (RectTransform)textObject.transform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = new Vector2(x, y);
        rect.sizeDelta = new Vector2(width, height);
        TMP_Text text = textObject.GetComponent<TMP_Text>();
        text.font = emphasis ? emphasisFont : bodyFont;
        text.fontSharedMaterial = emphasis ? emphasisMaterial : bodyMaterial;
        text.fontSize = size;
        text.enableAutoSizing = true;
        text.fontSizeMin = 14f;
        text.fontSizeMax = size;
        text.color = emphasis ? new Color(0.22f, 0.74f, 0.97f, 1f) : Color.white;
        text.alignment = TextAlignmentOptions.Center;
        text.raycastTarget = false;
        text.richText = false;
        text.text = value;
    }

    private void OnEnable()
    {
        if (playAgainButton != null)
            playAgainButton.onClick.AddListener(OnPlayAgainClicked);

        if (quitButton != null)
            quitButton.onClick.AddListener(OnQuitClicked);

    }

    private void OnDisable()
    {
        if (playAgainButton != null)
            playAgainButton.onClick.RemoveListener(OnPlayAgainClicked);

        if (quitButton != null)
            quitButton.onClick.RemoveListener(OnQuitClicked);
    }


    private void ShowEndScreen()
    {
        // Only change which panel is visible.
        // Do NOT reposition the canvas here.

        if (endScreenPanel != null)
            endScreenPanel.SetActive(true);

     
    }

    private void CenterMenuInFrontOfPlayer()
    {
        if (playerCamera == null || menuCanvas == null)
            return;

        // Get the horizontal direction the headset is facing.
        // Removing the vertical component keeps the menu upright.
        Vector3 forward = Vector3.ProjectOnPlane(
            playerCamera.forward,
            Vector3.up
        );

        if (forward.sqrMagnitude < 0.001f)
            forward = Vector3.forward;

        forward.Normalize();

        // Position the menu directly in front of the headset.
        Vector3 targetPosition =
            playerCamera.position + (forward * menuDistance);

        // Position the menu slightly above eye level.
        targetPosition.y =
            playerCamera.position.y + menuHeightOffset;

        menuCanvas.position = targetPosition;

        // Orient the canvas correctly so the text is readable.
        menuCanvas.rotation = Quaternion.LookRotation(
            forward,
            Vector3.up
        );
    }

    private async void OnPlayAgainClicked()
    {
        MultiplayerRoomManager roomManager = MultiplayerRoomManager.Instance;
        if (roomManager != null)
            await roomManager.LeaveRoom();

        FourSquareFusionSession fusionSession = FourSquareFusionSession.Instance;
        if (fusionSession != null)
            await fusionSession.DisconnectAsync();

        SceneManager.LoadScene("StartScene");
    }

    private void OnQuitClicked()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }
}