using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class CourtLeaderboardBillboard : MonoBehaviour
{
    private const float RefreshInterval = 1f;
    private const float CanvasScale = 0.0032f;
    private const float SideBoardCanvasScale = 0.0013f;
    private const float SideBoardGroundClearance = 0.25f;
    private const float SideBoardCourtOffset = 0.75f;
    private const float TopBoardTurnSharpness = 8f;
    private const float StandingEyeHeight = 1.6f;
    private const int BoardWidth = 2000;
    private const int BoardHeight = 1400;
    public const float WorldWidth = BoardWidth * CanvasScale;
    public const float WorldHeight = BoardHeight * CanvasScale;
    private const int MaximumPlayerNameLength = 20;
    private const int MaximumSlots = 4;

    private static readonly float[] ColumnWeights = { 1.7f, 4f, 1.8f, 1.1f };

    private readonly Dictionary<string, RoleTimer> roleTimers = new Dictionary<string, RoleTimer>();
    private readonly Dictionary<string, float> fractionalScorePoints = new Dictionary<string, float>();
    private readonly Dictionary<string, FourSquareFusionPlayer> networkPlayers =
        new Dictionary<string, FourSquareFusionPlayer>();
    private readonly List<BoardView> boardViews = new List<BoardView>();
    private BoxCollider courtBounds;
    private Transform anchor;
    private Transform[] squareSpawnPoints;
    private Transform boardTransform;
    private Transform sideBoardTransform;
    private float heightOffset;
    private float nextRefreshTime;
    private bool previousGameStarted;
    private TMP_FontAsset titleFont;
    private Material titleMaterial;
    private TMP_FontAsset bodyFont;
    private Material bodyMaterial;
    private TMP_FontAsset emphasisFont;
    private Material emphasisMaterial;
    private Sprite panelSprite;
    private Sprite panelOutlineSprite;

    public Transform BoardTransform => boardTransform;

    private struct RoleTimer
    {
        public SquareRole role;
        public float startedAt;
    }

    private struct LeaderboardEntry
    {
        public string slot;
        public string player;
        public string status;
        public string score;
        public Color slotColor;
        public bool isKing;
        public bool isLocal;
        public bool isOpen;
    }

    private sealed class BoardView
    {
        public Transform transform;
        public TMP_Text caption;
        public TMP_Text[] columnHeaders;
        public readonly List<RowView> rows = new List<RowView>();
    }

    private sealed class RowView
    {
        public Image background;
        public Image accent;
        public TMP_Text[] cells;
    }

    public void Initialize(
        BoxCollider bounds,
        Transform[] spawnPoints,
        float verticalOffset,
        TMP_FontAsset titleFont,
        Material titleMaterial,
        TMP_FontAsset bodyFont,
        Material bodyMaterial,
        TMP_FontAsset emphasisFont,
        Material emphasisMaterial,
        Sprite panelSprite,
        Sprite panelOutlineSprite)
    {
        courtBounds = bounds;
        squareSpawnPoints = spawnPoints;
        anchor = GetBoardAnchor(transform, bounds);
        heightOffset = verticalOffset;
        this.titleFont = titleFont;
        this.titleMaterial = titleMaterial;
        this.bodyFont = bodyFont;
        this.bodyMaterial = bodyMaterial;
        this.emphasisFont = emphasisFont;
        this.emphasisMaterial = emphasisMaterial;
        this.panelSprite = panelSprite;
        this.panelOutlineSprite = panelOutlineSprite;

        if (titleFont == null || titleMaterial == null || bodyFont == null ||
            bodyMaterial == null || emphasisFont == null || emphasisMaterial == null ||
            panelSprite == null || panelOutlineSprite == null)
        {
            Debug.LogError(
                "Leaderboard style is incomplete. Assign the Start Scene TMP fonts, material presets, and rounded panel sprites on PlayerJoinCourt.",
                this);
        }

        Debug.Log(
            $"[CourtLeaderboard] Initialize on '{name}' in scene '{gameObject.scene.name}': " +
            $"offset={heightOffset:F3}, bounds={(courtBounds != null ? courtBounds.name : "NULL")}, " +
            $"spawnArray={(squareSpawnPoints != null ? squareSpawnPoints.Length.ToString() : "NULL")}, " +
            $"anchor={(anchor != null ? anchor.name : "NULL")}.",
            this);
        CreateBoard();
    }

    private static bool IsGameStarted()
    {
        GameStateManager manager = GameStateManager.Instance;
        return manager != null && manager.HasGameStarted;
    }

    private void ApplyLeaderboardVisibility(bool gameStarted)
    {
        bool showTopBoard = !gameStarted;
        if (boardTransform != null && boardTransform.gameObject.activeSelf != showTopBoard)
            boardTransform.gameObject.SetActive(showTopBoard);
        if (sideBoardTransform != null && sideBoardTransform.gameObject.activeSelf != gameStarted)
            sideBoardTransform.gameObject.SetActive(gameStarted);
    }

    public static Transform GetBoardAnchor(Transform owner, BoxCollider bounds)
    {
        return bounds != null && bounds.transform.parent != null
            ? bounds.transform.parent
            : owner;
    }

    public static Vector3 GetBoardPosition(
        Transform anchor, BoxCollider bounds, Transform[] spawnPoints, float verticalOffset)
    {
        Vector3 spawnCenter = Vector3.zero;
        float courtTop = float.NegativeInfinity;
        int spawnCount = 0;
        if (spawnPoints != null)
        {
            foreach (Transform spawnPoint in spawnPoints)
            {
                if (spawnPoint == null) continue;

                Vector3 spawnPosition = spawnPoint.position;
                spawnCenter += spawnPosition;
                courtTop = Mathf.Max(courtTop, spawnPosition.y);
                spawnCount++;
            }
        }

        if (spawnCount > 0)
        {
            spawnCenter /= spawnCount;
            return new Vector3(
                spawnCenter.x,
                courtTop + verticalOffset + WorldHeight * 0.5f,
                spawnCenter.z);
        }

        if (bounds != null)
        {
            Bounds court = bounds.bounds;
            return new Vector3(
                court.center.x,
                court.max.y + verticalOffset + WorldHeight * 0.5f,
                court.center.z);
        }

        return anchor.position + Vector3.up * (verticalOffset + WorldHeight * 0.5f);
    }

    public static void GetBoardPose(
        Transform anchor, BoxCollider bounds, Transform[] spawnPoints, float verticalOffset,
        out Vector3 position, out Quaternion rotation)
    {
        position = GetBoardPosition(anchor, bounds, spawnPoints, verticalOffset);
        Vector3 forward = anchor != null
            ? Vector3.ProjectOnPlane(anchor.forward, Vector3.up)
            : Vector3.forward;
        if (forward.sqrMagnitude < 0.0001f)
            forward = Vector3.forward;
        rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
    }

    private void OnEnable()
    {
        ApplyLeaderboardVisibility(IsGameStarted());
    }

    private void OnDisable()
    {
        if (boardTransform != null) boardTransform.gameObject.SetActive(false);
        if (sideBoardTransform != null) sideBoardTransform.gameObject.SetActive(false);
    }

    private void OnDestroy()
    {
        if (boardTransform != null) Destroy(boardTransform.gameObject);
        if (sideBoardTransform != null) Destroy(sideBoardTransform.gameObject);
    }

    private void Update()
    {
        GameStateManager manager = GameStateManager.Instance;
        if (manager == null)
        {
            ApplyLeaderboardVisibility(false);
            if (Time.unscaledTime >= nextRefreshTime)
            {
                nextRefreshTime = Time.unscaledTime + RefreshInterval;
                RefreshNetworkPlayers();
                RenderBoard(null, false);
            }
            return;
        }

        bool gameStarted = manager.HasGameStarted;
        ApplyLeaderboardVisibility(gameStarted);
        if (gameStarted && !previousGameStarted)
        {
            roleTimers.Clear();
            nextRefreshTime = 0f;
        }
        previousGameStarted = gameStarted;

        NetworkBallController ball = NetworkBallController.Instance;
        if (gameStarted && (ball == null || !ball.IsNetworked || ball.HasGameplayAuthority))
        {
            AccrueRoleScores(manager);
        }

        if (Time.unscaledTime < nextRefreshTime) return;

        nextRefreshTime = Time.unscaledTime + RefreshInterval;
        RefreshNetworkPlayers();
        UpdateRoleTimers(manager, gameStarted);
        RenderBoard(manager, gameStarted);
    }

    private void LateUpdate()
    {
        UpdateBoardPosition();
    }

    private void UpdateRoleTimers(GameStateManager manager, bool gameStarted)
    {
        if (!gameStarted) return;

        HashSet<string> currentPlayers = new HashSet<string>();
        foreach (FourSquarePlayer player in manager.Players)
        {
            if (player == null || string.IsNullOrEmpty(player.playerId)) continue;
            currentPlayers.Add(player.playerId);
            SquareRole role = GetPlayerRole(player);
            if (!IsRank(role))
            {
                roleTimers.Remove(player.playerId);
                continue;
            }

            if (!roleTimers.TryGetValue(player.playerId, out RoleTimer timer)
                || timer.role != role)
            {
                roleTimers[player.playerId] = new RoleTimer
                {
                    role = role,
                    startedAt = Time.unscaledTime
                };
            }
        }

        List<string> departedPlayers = new List<string>();
        foreach (string playerId in roleTimers.Keys)
        {
            if (!currentPlayers.Contains(playerId)) departedPlayers.Add(playerId);
        }
        foreach (string playerId in departedPlayers)
        {
            roleTimers.Remove(playerId);
        }
    }

    private void AccrueRoleScores(GameStateManager manager)
    {
        float elapsed = Time.unscaledDeltaTime;
        if (elapsed <= 0f) return;

        foreach (FourSquarePlayer player in manager.Players)
        {
            if (player == null || string.IsNullOrEmpty(player.playerId) || !IsRank(player.currentRole))
            {
                continue;
            }

            fractionalScorePoints.TryGetValue(player.playerId, out float fractionalPoints);
            fractionalPoints += elapsed * (int)player.currentRole;

            int wholePoints = Mathf.FloorToInt(fractionalPoints);
            if (wholePoints > 0)
            {
                player.score += wholePoints;
                manager.PublishMatchScore(player);
                fractionalPoints -= wholePoints;
            }

            fractionalScorePoints[player.playerId] = fractionalPoints;
        }
    }

    private void RefreshNetworkPlayers()
    {
        networkPlayers.Clear();
        FourSquareFusionPlayer[] players =
            FindObjectsByType<FourSquareFusionPlayer>(FindObjectsSortMode.None);
        foreach (FourSquareFusionPlayer player in players)
        {
            if (player != null && !string.IsNullOrEmpty(player.PlayerId))
            {
                networkPlayers[player.PlayerId] = player;
            }
        }
    }

    private void RenderBoard(GameStateManager manager, bool gameStarted)
    {
        List<FourSquarePlayer> players = new List<FourSquarePlayer>();
        if (manager != null)
        {
            foreach (FourSquarePlayer player in manager.Players)
            {
                if (player != null) players.Add(player);
            }
        }

        if (gameStarted)
        {
            players.Sort((left, right) => GetPlayerRole(right).CompareTo(GetPlayerRole(left)));
        }
        else
        {
            players.Sort((left, right) =>
            {
                int orderComparison = GetJoinOrder(left).CompareTo(GetJoinOrder(right));
                return orderComparison != 0
                    ? orderComparison
                    : string.Compare(left.playerId, right.playerId, System.StringComparison.Ordinal);
            });
        }

        List<LeaderboardEntry> entries = BuildEntries(players, gameStarted);
        foreach (BoardView board in boardViews)
        {
            UpdateBoardView(board, entries, gameStarted);
        }
    }

    private List<LeaderboardEntry> BuildEntries(List<FourSquarePlayer> players, bool gameStarted)
    {
        List<LeaderboardEntry> entries = new List<LeaderboardEntry>(MaximumSlots);
        if (!gameStarted)
        {
            for (int i = 0; i < MaximumSlots; i++)
            {
                if (i < players.Count)
                {
                    FourSquarePlayer player = players[i];
                    entries.Add(new LeaderboardEntry
                    {
                        slot = $"SLOT {i + 1}",
                        player = GetPlayerName(player),
                        status = "READY",
                        score = player.score.ToString(),
                        slotColor = new Color(0.9f, 0.93f, 0.97f, 1f),
                        isLocal = IsLocalPlayer(player),
                        isOpen = false
                    });
                }
                else
                {
                    entries.Add(new LeaderboardEntry
                    {
                        slot = $"SLOT {i + 1}",
                        player = "OPEN SLOT",
                        status = "WAITING",
                        score = "-",
                        slotColor = new Color(0.5f, 0.58f, 0.66f, 1f),
                        isOpen = true
                    });
                }
            }

            return entries;
        }

        for (int i = 0; i < MaximumSlots; i++)
        {
            SquareRole role = (SquareRole)((int)SquareRole.King - i);
            FourSquarePlayer player = players.Find(candidate =>
                candidate != null && GetPlayerRole(candidate) == role);
            if (player == null)
            {
                entries.Add(new LeaderboardEntry
                {
                    slot = role.ToString().ToUpperInvariant(),
                    player = "OPEN SLOT",
                    status = "WAITING",
                    score = "-",
                    slotColor = new Color(0.5f, 0.58f, 0.66f, 1f),
                    isOpen = true
                });
                continue;
            }

            string duration = roleTimers.TryGetValue(player.playerId, out RoleTimer timer)
                ? FormatDuration(Time.unscaledTime - timer.startedAt)
                : "00:00";
            entries.Add(new LeaderboardEntry
            {
                slot = role.ToString().ToUpperInvariant(),
                player = GetPlayerName(player),
                status = duration,
                score = player.score.ToString(),
                slotColor = GetRoleColor(role),
                isKing = role == SquareRole.King,
                isLocal = IsLocalPlayer(player)
            });
        }

        return entries;
    }

    private SquareRole GetPlayerRole(FourSquarePlayer player)
    {
        return player != null
            && !string.IsNullOrEmpty(player.playerId)
            && networkPlayers.TryGetValue(player.playerId, out FourSquareFusionPlayer networkPlayer)
            ? networkPlayer.PlayerRole
            : player != null ? player.currentRole : SquareRole.Spectator;
    }

    private int GetJoinOrder(FourSquarePlayer player)
    {
        return player != null
            && !string.IsNullOrEmpty(player.playerId)
            && networkPlayers.TryGetValue(player.playerId, out FourSquareFusionPlayer networkPlayer)
                ? networkPlayer.JoinOrder
                : int.MaxValue;
    }

    private bool IsLocalPlayer(FourSquarePlayer player)
    {
        return player != null
            && !string.IsNullOrEmpty(player.playerId)
            && networkPlayers.TryGetValue(player.playerId, out FourSquareFusionPlayer networkPlayer)
            && networkPlayer.IsLocallyOwned;
    }

    private string GetPlayerName(FourSquarePlayer player)
    {
        if (player == null)
            return "Unknown Player";

        string playerName;
        if (!string.IsNullOrEmpty(player.playerId)
            && networkPlayers.TryGetValue(player.playerId, out FourSquareFusionPlayer networkPlayer))
        {
            playerName = networkPlayer.DisplayName;
        }
        else
        {
            playerName = string.IsNullOrWhiteSpace(player.playerName)
                ? "Player " + player.playerId
                : player.playerName;
        }

        if (string.IsNullOrWhiteSpace(playerName))
            playerName = "Player";
        return playerName.Length <= MaximumPlayerNameLength
            ? playerName
            : playerName.Substring(0, MaximumPlayerNameLength - 3) + "...";
    }

    private void CreateBoard()
    {
        BoardView topBoard = CreateBoardCanvas("Top Lobby Leaderboard");
        boardViews.Add(topBoard);
        boardTransform = topBoard.transform;
        ApplyBoardPose();

        GetBoardPose(anchor, courtBounds, squareSpawnPoints, heightOffset,
            out Vector3 targetPosition, out Quaternion targetRotation);
        Debug.Log(
            $"[CourtLeaderboard] Created '{boardTransform.name}': parent='{boardTransform.parent?.name}', " +
            $"offset={heightOffset:F3}, targetPosition={targetPosition}, actualPosition={boardTransform.position}, " +
            $"targetRotation={targetRotation.eulerAngles}, actualRotation={boardTransform.rotation.eulerAngles}, " +
            $"localPosition={boardTransform.localPosition}, " +
            $"lossyScale={boardTransform.lossyScale}, " +
            $"bounds={(courtBounds != null ? courtBounds.bounds.ToString() : "NULL")}, " +
            $"spawnPositions={GetSpawnPositionsForLog()}.",
            this);

        if (courtBounds != null)
        {
            BoardView groundBoard = CreateBoardCanvas("Ground Court Leaderboard");
            boardViews.Add(groundBoard);
            sideBoardTransform = groundBoard.transform;
            sideBoardTransform.localScale = Vector3.one * SideBoardCanvasScale;
            ApplySideBoardPose();
        }

        ApplyLeaderboardVisibility(IsGameStarted());
    }

    private BoardView CreateBoardCanvas(string objectName)
    {
        GameObject canvasObject = new GameObject(objectName, typeof(RectTransform));
        // Parent to the scene root: the court root is scaled non-uniformly, which would stretch the canvas.
        canvasObject.transform.SetParent(null, false);
        canvasObject.transform.localScale = Vector3.one * CanvasScale;
        RectTransform canvasRect = canvasObject.GetComponent<RectTransform>();

        Canvas canvas = canvasObject.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 90;
        CanvasScaler scaler = canvasObject.AddComponent<CanvasScaler>();
        scaler.dynamicPixelsPerUnit = 4f;
        scaler.referencePixelsPerUnit = 100f;

        canvasRect.sizeDelta = new Vector2(BoardWidth, BoardHeight);

        GameObject panelObject = new GameObject("Leaderboard Background", typeof(RectTransform));
        panelObject.transform.SetParent(canvasObject.transform, false);
        RectTransform panelRect = panelObject.GetComponent<RectTransform>();
        panelRect.anchorMin = Vector2.zero;
        panelRect.anchorMax = Vector2.one;
        panelRect.offsetMin = Vector2.zero;
        panelRect.offsetMax = Vector2.zero;
        Image background = panelObject.AddComponent<Image>();
        background.sprite = panelSprite;
        background.type = Image.Type.Sliced;
        background.color = new Color(0.035f, 0.055f, 0.085f, 0.96f);
        background.raycastTarget = false;

        GameObject outlineObject = new GameObject(
            "Leaderboard Outline", typeof(RectTransform), typeof(Image));
        outlineObject.transform.SetParent(canvasObject.transform, false);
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

        GameObject contentObject = new GameObject("Leaderboard Content", typeof(RectTransform));
        contentObject.transform.SetParent(canvasObject.transform, false);
        RectTransform contentRect = (RectTransform)contentObject.transform;
        contentRect.anchorMin = Vector2.zero;
        contentRect.anchorMax = Vector2.one;
        contentRect.offsetMin = new Vector2(70f, 60f);
        contentRect.offsetMax = new Vector2(-70f, -60f);
        VerticalLayoutGroup contentLayout = contentObject.AddComponent<VerticalLayoutGroup>();
        contentLayout.childAlignment = TextAnchor.UpperCenter;
        contentLayout.childControlWidth = true;
        contentLayout.childControlHeight = true;
        contentLayout.childForceExpandWidth = true;
        contentLayout.childForceExpandHeight = false;
        contentLayout.spacing = 12f;

        BoardView board = new BoardView
        {
            transform = canvasObject.transform,
            columnHeaders = new TMP_Text[4]
        };
        CreateBoardHeader(contentObject.transform, board);
        CreateDivider(contentObject.transform);
        CreateColumnHeader(contentObject.transform, board);
        for (int i = 0; i < MaximumSlots; i++)
            board.rows.Add(CreateRow(contentObject.transform));
        return board;
    }

    private void CreateBoardHeader(Transform parent, BoardView board)
    {
        GameObject headerObject = new GameObject(
            "Header", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(LayoutElement));
        headerObject.transform.SetParent(parent, false);
        LayoutElement headerLayoutElement = headerObject.GetComponent<LayoutElement>();
        headerLayoutElement.preferredHeight = 160f;

        VerticalLayoutGroup headerLayout = headerObject.GetComponent<VerticalLayoutGroup>();
        headerLayout.childAlignment = TextAnchor.MiddleCenter;
        headerLayout.childControlWidth = true;
        headerLayout.childControlHeight = true;
        headerLayout.childForceExpandWidth = true;
        headerLayout.childForceExpandHeight = false;
        headerLayout.spacing = 0f;

        TMP_Text title = CreateLabel(
            "Leaderboard Title",
            headerObject.transform,
            "LEADERBOARD",
            titleFont,
            titleMaterial,
            108f,
            new Color(0.9f, 0.93f, 0.97f, 1f),
            TextAlignmentOptions.Center);
        title.gameObject.AddComponent<LayoutElement>().preferredHeight = 108f;

        board.caption = CreateLabel(
            "Leaderboard Caption",
            headerObject.transform,
            "LOBBY / PRE-GAME",
            bodyFont,
            bodyMaterial,
            44f,
            new Color(0.62f, 0.73f, 0.82f, 1f),
            TextAlignmentOptions.Center);
        board.caption.gameObject.AddComponent<LayoutElement>().preferredHeight = 48f;
    }

    private static void CreateDivider(Transform parent)
    {
        GameObject dividerObject = new GameObject(
            "Header Divider", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
        dividerObject.transform.SetParent(parent, false);
        Image divider = dividerObject.GetComponent<Image>();
        divider.color = new Color(0.22f, 0.74f, 0.97f, 0.8f);
        divider.raycastTarget = false;
        dividerObject.GetComponent<LayoutElement>().preferredHeight = 6f;
    }

    private void CreateColumnHeader(Transform parent, BoardView board)
    {
        GameObject headerObject = new GameObject(
            "Column Headers",
            typeof(RectTransform),
            typeof(Image),
            typeof(HorizontalLayoutGroup),
            typeof(LayoutElement));
        headerObject.transform.SetParent(parent, false);
        Image background = headerObject.GetComponent<Image>();
        background.sprite = panelSprite;
        background.type = Image.Type.Sliced;
        background.color = new Color(0.07f, 0.11f, 0.16f, 1f);
        background.raycastTarget = false;

        LayoutElement height = headerObject.GetComponent<LayoutElement>();
        height.preferredHeight = 96f;
        ConfigureColumns(headerObject.GetComponent<HorizontalLayoutGroup>(), 22);
        string[] labels = { "SLOT", "PLAYER", "STATUS", "SCORE" };
        for (int i = 0; i < labels.Length; i++)
        {
            board.columnHeaders[i] = CreateColumnLabel(
                headerObject.transform, labels[i], ColumnWeights[i], true);
        }
    }

    private RowView CreateRow(Transform parent)
    {
        GameObject rowObject = new GameObject(
            "Leaderboard Row",
            typeof(RectTransform),
            typeof(Image),
            typeof(HorizontalLayoutGroup),
            typeof(LayoutElement));
        rowObject.transform.SetParent(parent, false);

        Image background = rowObject.GetComponent<Image>();
        background.sprite = panelSprite;
        background.type = Image.Type.Sliced;
        background.color = new Color(0.055f, 0.08f, 0.12f, 1f);
        background.raycastTarget = false;

        LayoutElement rowHeight = rowObject.GetComponent<LayoutElement>();
        rowHeight.preferredHeight = 200f;
        rowHeight.flexibleHeight = 1f;
        HorizontalLayoutGroup rowLayout = rowObject.GetComponent<HorizontalLayoutGroup>();
        ConfigureColumns(rowLayout, 22);

        GameObject accentObject = new GameObject(
            "Row Accent", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
        accentObject.transform.SetParent(rowObject.transform, false);
        RectTransform accentRect = (RectTransform)accentObject.transform;
        accentRect.anchorMin = new Vector2(0f, 0f);
        accentRect.anchorMax = new Vector2(0f, 1f);
        accentRect.offsetMin = Vector2.zero;
        accentRect.offsetMax = new Vector2(9f, 0f);
        Image accent = accentObject.GetComponent<Image>();
        accent.color = new Color(0.22f, 0.74f, 0.97f, 1f);
        accent.raycastTarget = false;
        LayoutElement accentLayout = accentObject.GetComponent<LayoutElement>();
        accentLayout.ignoreLayout = true;

        RowView row = new RowView
        {
            background = background,
            accent = accent,
            cells = new TMP_Text[4]
        };
        TextAlignmentOptions[] alignments =
        {
            TextAlignmentOptions.MidlineLeft,
            TextAlignmentOptions.MidlineLeft,
            TextAlignmentOptions.Center,
            TextAlignmentOptions.MidlineRight
        };
        for (int i = 0; i < row.cells.Length; i++)
        {
            row.cells[i] = CreateColumnLabel(
                rowObject.transform, string.Empty, ColumnWeights[i], false, alignments[i]);
        }
        return row;
    }

    private static void ConfigureColumns(HorizontalLayoutGroup layout, int horizontalPadding)
    {
        layout.childAlignment = TextAnchor.MiddleLeft;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = true;
        layout.spacing = 18f;
        layout.padding = new RectOffset(horizontalPadding, horizontalPadding, 0, 0);
    }

    private TMP_Text CreateColumnLabel(
        Transform parent,
        string value,
        float widthWeight,
        bool isHeader,
        TextAlignmentOptions alignment = TextAlignmentOptions.MidlineLeft)
    {
        TMP_Text text = CreateLabel(
            isHeader ? "Column Label" : "Leaderboard Cell",
            parent,
            value,
            isHeader ? emphasisFont : bodyFont,
            isHeader ? emphasisMaterial : bodyMaterial,
            isHeader ? 48f : 72f,
            isHeader
                ? new Color(0.22f, 0.74f, 0.97f, 1f)
                : new Color(0.82f, 0.87f, 0.93f, 1f),
            alignment);
        LayoutElement layout = text.gameObject.AddComponent<LayoutElement>();
        layout.flexibleWidth = widthWeight;
        layout.minWidth = 0f;
        return text;
    }

    private TMP_Text CreateLabel(
        string objectName,
        Transform parent,
        string value,
        TMP_FontAsset font,
        Material material,
        float fontSize,
        Color color,
        TextAlignmentOptions alignment)
    {
        GameObject textObject = new GameObject(objectName, typeof(RectTransform));
        textObject.transform.SetParent(parent, false);
        TextMeshProUGUI text = textObject.AddComponent<TextMeshProUGUI>();
        text.text = value;
        text.fontSize = fontSize;
        text.color = color;
        text.alignment = alignment;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Ellipsis;
        text.raycastTarget = false;
        if (font != null)
            text.font = font;
        if (material != null)
            text.fontSharedMaterial = material;
        return text;
    }

    private void UpdateBoardView(BoardView board, List<LeaderboardEntry> entries, bool gameStarted)
    {
        board.caption.text = gameStarted ? "LIVE COURT / MATCH RANKINGS" : "LOBBY / PRE-GAME";
        string[] columnLabels = gameStarted
            ? new[] { "RANK", "PLAYER", "TIME", "SCORE" }
            : new[] { "SLOT", "PLAYER", "STATUS", "SCORE" };

        for (int i = 0; i < board.columnHeaders.Length; i++)
            board.columnHeaders[i].text = columnLabels[i];

        for (int i = 0; i < board.rows.Count; i++)
        {
            RowView row = board.rows[i];
            LeaderboardEntry entry = entries[i];
            bool alternate = i % 2 == 1;
            row.background.color = entry.isKing
                ? new Color(0.2f, 0.15f, 0.07f, 1f)
                : entry.isLocal
                    ? new Color(0.045f, 0.15f, 0.21f, 1f)
                    : entry.isOpen
                        ? new Color(0.065f, 0.075f, 0.09f, 1f)
                        : alternate
                            ? new Color(0.065f, 0.095f, 0.14f, 1f)
                            : new Color(0.05f, 0.075f, 0.11f, 1f);
            row.accent.color = entry.isKing
                ? new Color(0.88f, 0.63f, 0.16f, 1f)
                : entry.isLocal
                    ? new Color(0.22f, 0.74f, 0.97f, 1f)
                    : entry.isOpen
                        ? new Color(0.4f, 0.5f, 0.58f, 1f)
                        : new Color(0.22f, 0.58f, 0.78f, 1f);

            row.cells[0].text = entry.slot;
            row.cells[0].color = entry.slotColor;
            row.cells[1].text = entry.player;
            row.cells[1].color = entry.isLocal
                ? new Color(0.22f, 0.74f, 0.97f, 1f)
                : entry.isOpen
                    ? new Color(0.62f, 0.73f, 0.82f, 1f)
                    : new Color(0.82f, 0.87f, 0.93f, 1f);
            row.cells[2].text = entry.status;
            row.cells[2].color = entry.isOpen
                ? new Color(0.62f, 0.73f, 0.82f, 1f)
                : new Color(0.7f, 0.78f, 0.85f, 1f);
            row.cells[3].text = entry.score;
            row.cells[3].color = entry.isOpen
                ? new Color(0.62f, 0.73f, 0.82f, 1f)
                : new Color(0.82f, 0.87f, 0.93f, 1f);
        }
    }

    private void UpdateBoardPosition()
    {
        if (boardTransform != null && anchor != null)
        {
            boardTransform.position = GetBoardPosition(
                anchor, courtBounds, squareSpawnPoints, heightOffset);
            ApplyTopBoardFacing();
        }

        ApplySideBoardPose();
    }

    private void ApplyTopBoardFacing()
    {
        if (boardTransform == null) return;

        Camera viewerCamera = Camera.main;
        if (viewerCamera == null) return;

        Vector3 awayFromViewer = Vector3.ProjectOnPlane(
            boardTransform.position - viewerCamera.transform.position,
            Vector3.up);
        if (awayFromViewer.sqrMagnitude < 0.0001f) return;

        Quaternion targetRotation = Quaternion.LookRotation(
            awayFromViewer.normalized, Vector3.up);
        float blend = 1f - Mathf.Exp(-TopBoardTurnSharpness * Time.unscaledDeltaTime);
        boardTransform.rotation = Quaternion.Slerp(
            boardTransform.rotation, targetRotation, blend);
    }

    private void ApplyBoardPose()
    {
        if (boardTransform == null || anchor == null) return;

        GetBoardPose(anchor, courtBounds, squareSpawnPoints, heightOffset,
            out Vector3 position, out Quaternion rotation);
        boardTransform.SetPositionAndRotation(position, rotation);
    }

    private void ApplySideBoardPose()
    {
        if (sideBoardTransform == null || courtBounds == null) return;

        Transform boundsTransform = courtBounds.transform;
        Vector3 outward = boundsTransform.forward;
        Vector3 center = boundsTransform.TransformPoint(courtBounds.center);
        float halfDepth = courtBounds.size.z * Mathf.Abs(boundsTransform.lossyScale.z) * 0.5f;
        center += outward * (halfDepth + SideBoardCourtOffset);
        float groundHeight = GetCourtGroundHeight();
        center.y = groundHeight
            + SideBoardGroundClearance
            + BoardHeight * SideBoardCanvasScale * 0.5f;
        Vector3 eyeLevelTarget = courtBounds.bounds.center;
        eyeLevelTarget.y = groundHeight + StandingEyeHeight;
        // Keep the readable side toward the court while eliminating any pitch or roll.
        Vector3 canvasForward = Vector3.ProjectOnPlane(
            center - eyeLevelTarget, Vector3.up);
        if (canvasForward.sqrMagnitude < 0.0001f)
            canvasForward = Vector3.ProjectOnPlane(outward, Vector3.up);
        if (canvasForward.sqrMagnitude < 0.0001f)
            canvasForward = Vector3.forward;
        sideBoardTransform.SetPositionAndRotation(
            center,
            Quaternion.LookRotation(canvasForward.normalized, Vector3.up));
    }

    private float GetCourtGroundHeight()
    {
        if (squareSpawnPoints != null)
        {
            float lowestSpawnHeight = float.PositiveInfinity;
            foreach (Transform spawnPoint in squareSpawnPoints)
            {
                if (spawnPoint != null)
                    lowestSpawnHeight = Mathf.Min(lowestSpawnHeight, spawnPoint.position.y);
            }

            if (!float.IsPositiveInfinity(lowestSpawnHeight))
                return lowestSpawnHeight;
        }

        return courtBounds != null
            ? courtBounds.bounds.min.y
            : transform.position.y;
    }

    private string GetSpawnPositionsForLog()
    {
        if (squareSpawnPoints == null) return "NULL";

        StringBuilder positions = new StringBuilder("[");
        for (int i = 0; i < squareSpawnPoints.Length; i++)
        {
            if (i > 0) positions.Append(", ");
            Transform spawnPoint = squareSpawnPoints[i];
            if (spawnPoint == null)
            {
                positions.Append("NULL/DESTROYED");
                continue;
            }

            Vector3 spawnPosition = spawnPoint.position;
            positions.Append(spawnPosition);
        }
        return positions.Append(']').ToString();
    }

    private static bool IsRank(SquareRole role)
    {
        int rank = (int)role;
        return rank >= (int)SquareRole.Peasant && rank <= (int)SquareRole.King;
    }

    private static Color GetRoleColor(SquareRole role)
    {
        switch (role)
        {
            case SquareRole.King:
                return new Color(0.95f, 0.72f, 0.24f, 1f);
            case SquareRole.Queen:
                return new Color(0.78f, 0.84f, 0.9f, 1f);
            case SquareRole.Jack:
                return new Color(0.95f, 0.55f, 0.32f, 1f);
            case SquareRole.Peasant:
                return new Color(0.56f, 0.75f, 0.9f, 1f);
            default:
                return Color.white;
        }
    }

    private static string FormatDuration(float elapsedSeconds)
    {
        int totalSeconds = Mathf.Max(0, Mathf.FloorToInt(elapsedSeconds));
        int minutes = totalSeconds / 60;
        int seconds = totalSeconds % 60;
        return minutes.ToString("00") + ":" + seconds.ToString("00");
    }

}
