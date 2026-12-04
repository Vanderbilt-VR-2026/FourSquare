using System;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR;

[DisallowMultipleComponent]
public sealed class SoloPracticeTuningPanel : MonoBehaviour
{
    private const float CanvasWidth = 1500f;
    private const float CanvasHeight = 1250f;
    private const float Padding = 48f;
    private const float CellHeight = 120f;
    private const float Gap = 24f;
    private const float WorldScale = 0.0012f;

    private static readonly Color PanelColor = new Color(0.035f, 0.055f, 0.085f, 0.96f);
    private static readonly Color OutlineColor = new Color(0.22f, 0.74f, 0.97f, 0.7f);
    private static readonly Color CardColor = new Color(0.07f, 0.11f, 0.16f, 1f);
    private static readonly Color BadgeColor = new Color(0.045f, 0.15f, 0.21f, 1f);
    private static readonly Color ButtonColor = new Color(0.22f, 0.58f, 0.78f, 1f);
    private static readonly Color AccentColor = new Color(0.22f, 0.74f, 0.97f, 1f);
    private static readonly Color LightText = new Color(0.9f, 0.93f, 0.97f, 1f);
    private static readonly Color MutedText = new Color(0.62f, 0.73f, 0.82f, 1f);

    private readonly List<PanelButton> buttons = new List<PanelButton>();
    private readonly List<Material> materials = new List<Material>();
    private readonly List<Texture2D> textures = new List<Texture2D>();
    private readonly List<Sprite> sprites = new List<Sprite>();
    private readonly List<TextMeshProUGUI> valueTexts = new List<TextMeshProUGUI>();
    private readonly List<Func<string>> valueGetters = new List<Func<string>>();
    private SoloPracticeCourt court;
    private Sprite panelSprite;
    private Sprite outlineSprite;
    private TMP_FontAsset bodyFont;
    private TMP_FontAsset emphasisFont;
    private TextMeshProUGUI readout;
    private LineRenderer leftPointer;
    private LineRenderer rightPointer;
    private PanelButton leftHover;
    private PanelButton rightHover;
    private bool leftPressed;
    private bool rightPressed;
    private float nextReadoutTime;

    private sealed class PanelButton
    {
        public BoxCollider collider;
        public Image image;
        public Color normal;
        public Color hover;
        public Action action;
    }

    public void Initialize(SoloPracticeCourt owner, Sprite panel, Sprite outline,
        TMP_FontAsset body, TMP_FontAsset emphasis)
    {
        court = owner;
        panelSprite = panel;
        outlineSprite = outline;
        bodyFont = body;
        emphasisFont = emphasis != null ? emphasis : body;
        BuildPanel();
    }

    private void BuildPanel()
    {
        Shader pointerShader = Shader.Find("Universal Render Pipeline/Unlit");
        if (court == null || pointerShader == null)
        {
            Debug.LogError("Practice tuning panel requires a practice court and the URP Unlit shader.", this);
            enabled = false;
            return;
        }
        if (panelSprite == null)
            panelSprite = CreateRoundedSprite(false);
        if (outlineSprite == null)
            outlineSprite = CreateRoundedSprite(true);

        GameObject root = new GameObject("Practice Tuning Panel", typeof(RectTransform), typeof(Canvas));
        root.transform.SetParent(transform, false);
        root.transform.localPosition = new Vector3(court.CourtSize * 0.5f + 1f, 1.45f, 0f);
        root.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
        root.transform.localScale = Vector3.one * WorldScale;
        Canvas canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.sortingOrder = 100;
        RectTransform rootRect = (RectTransform)root.transform;
        rootRect.sizeDelta = new Vector2(CanvasWidth, CanvasHeight);

        Material pointerMaterial = new Material(pointerShader) { color = Color.cyan };
        materials.Add(pointerMaterial);
        leftPointer = CreatePointer(root.transform, "Left Pointer", pointerMaterial);
        rightPointer = CreatePointer(root.transform, "Right Pointer", pointerMaterial);

        RectTransform card = CreateImage(rootRect, "Background", panelSprite, PanelColor, Image.Type.Sliced);
        Stretch(card);
        RectTransform outline = CreateImage(card, "Panel Outline", outlineSprite, OutlineColor, Image.Type.Sliced);
        Stretch(outline);

        float innerWidth = CanvasWidth - Padding * 2f;
        RectTransform header = CreateImage(card, "Header", panelSprite, CardColor, Image.Type.Sliced);
        Place(header, Padding, Padding, innerWidth, 100f);
        RectTransform accent = CreateImage(header, "Accent", panelSprite, AccentColor, Image.Type.Sliced);
        Place(accent, 0f, 0f, 10f, 100f);
        CreateText(header, "Title", "SOLO PRACTICE TUNING", 44f, AccentColor, TextAlignmentOptions.MidlineLeft,
            emphasisFont, 40f, 0f, 700f, 100f);
        CreateText(header, "Hint", "Point a controller at a button, then pull the trigger", 24f, MutedText,
            TextAlignmentOptions.MidlineRight, bodyFont, innerWidth - 600f - 32f, 0f, 600f, 100f);

        float cellWidth = (innerWidth - Gap) * 0.5f;
        float gridTop = Padding + 100f + 32f;
        AddRow(card, 0, gridTop, cellWidth, "Bounce Restitution", () => court.BounceRestitution.ToString("0.00", CultureInfo.InvariantCulture),
            () => court.BounceRestitution -= 0.05f, () => court.BounceRestitution += 0.05f);
        AddRow(card, 1, gridTop, cellWidth, "Flight Speed", () => court.FlightMultiplier.ToString("0.00", CultureInfo.InvariantCulture) + "x",
            () => court.FlightMultiplier -= 0.05f, () => court.FlightMultiplier += 0.05f);
        AddRow(card, 2, gridTop, cellWidth, "Arc Apex Height", () => court.ArcApexHeight.ToString("0.00", CultureInfo.InvariantCulture) + " m",
            () => court.ArcApexHeight -= 0.05f, () => court.ArcApexHeight += 0.05f);
        AddRow(card, 3, gridTop, cellWidth, "Gravity Scale", () => court.GravityScale.ToString("0.00", CultureInfo.InvariantCulture) + "x",
            () => court.GravityScale -= 0.05f, () => court.GravityScale += 0.05f);
        AddRow(card, 4, gridTop, cellWidth, "Hand Sweep Radius", () => court.HitRadius.ToString("0.00", CultureInfo.InvariantCulture) + " m",
            () => court.HitRadius -= 0.01f, () => court.HitRadius += 0.01f);
        AddRow(card, 5, gridTop, cellWidth, "Swing-to-Aim", () => court.SwingAimSensitivity.ToString("0.0", CultureInfo.InvariantCulture),
            () => court.SwingAimSensitivity -= 0.1f, () => court.SwingAimSensitivity += 0.1f);
        AddRow(card, 6, gridTop, cellWidth, "Target Edge Margin", () => court.TargetEdgeMargin.ToString("0.00", CultureInfo.InvariantCulture) + " m",
            () => court.TargetEdgeMargin -= 0.05f, () => court.TargetEdgeMargin += 0.05f);
        AddRow(card, 7, gridTop, cellWidth, "Auto-Serve Interval", () => court.AutoServeInterval.ToString("0.00", CultureInfo.InvariantCulture) + " s",
            () => court.AutoServeInterval -= 0.25f, () => court.AutoServeInterval += 0.25f);
        AddRow(card, 8, gridTop, cellWidth, "Target Spread", () => court.TargetSpread.ToString(),
            () => court.TargetSpread = (PracticeTargetSpread)(((int)court.TargetSpread + 2) % 3),
            () => court.TargetSpread = (PracticeTargetSpread)(((int)court.TargetSpread + 1) % 3));
        AddRow(card, 9, gridTop, cellWidth, "Auto Rally Return", () => court.AutoRallyReturn ? "On" : "Off",
            () => court.AutoRallyReturn = !court.AutoRallyReturn, () => court.AutoRallyReturn = !court.AutoRallyReturn);

        float footerTop = gridTop + 5 * CellHeight + 4 * Gap + 36f;
        RectTransform divider = CreateImage(card, "Footer Divider", panelSprite, new Color(0.22f, 0.74f, 0.97f, 0.8f), Image.Type.Simple);
        Place(divider, Padding, footerTop - 18f, innerWidth, 3f);

        float presetWidth = (innerWidth - Gap * 3f) * 0.25f;
        AddButton(card, "ARCADE", Padding, footerTop, presetWidth, 76f, 28f, ButtonColor, () => Preset(0));
        AddButton(card, "FLOAT", Padding + (presetWidth + Gap), footerTop, presetWidth, 76f, 28f, ButtonColor, () => Preset(1));
        AddButton(card, "SLOW-MO", Padding + (presetWidth + Gap) * 2f, footerTop, presetWidth, 76f, 28f, ButtonColor, () => Preset(2));
        AddButton(card, "RESET", Padding + (presetWidth + Gap) * 3f, footerTop, presetWidth, 76f, 28f, ButtonColor, () => Preset(3));
        float actionTop = footerTop + 76f + Gap;
        AddButton(card, "SERVE NOW / RESET BALL", Padding, actionTop, cellWidth, 84f, 30f,
            new Color(0.2f, 0.62f, 0.32f, 1f), () => court.ServeNow());
        AddButton(card, "COPY / LOG VALUES", Padding + cellWidth + Gap, actionTop, cellWidth, 84f, 30f, ButtonColor, CopyValues);

        float readoutTop = actionTop + 84f + Gap;
        RectTransform readoutBack = CreateImage(card, "Readout", panelSprite, BadgeColor, Image.Type.Sliced);
        Place(readoutBack, Padding, readoutTop, innerWidth, CanvasHeight - readoutTop - Padding);
        readout = CreateText(readoutBack, "Readout Text", "", 22f, MutedText, TextAlignmentOptions.Center,
            bodyFont, 24f, 8f, innerWidth - 48f, CanvasHeight - readoutTop - Padding - 16f);
        readout.textWrappingMode = TextWrappingModes.Normal;
        UpdateReadout();
    }

    private void AddRow(RectTransform parent, int index, float gridTop, float cellWidth, string title,
        Func<string> value, Action decrease, Action increase)
    {
        int column = index % 2;
        int row = index / 2;
        float x = Padding + column * (cellWidth + Gap);
        float y = gridTop + row * (CellHeight + Gap);
        RectTransform cell = CreateImage(parent, title + " Row", panelSprite, CardColor, Image.Type.Sliced);
        Place(cell, x, y, cellWidth, CellHeight);
        CreateText(cell, "Label", title, 28f, LightText, TextAlignmentOptions.MidlineLeft, bodyFont,
            28f, 10f, cellWidth - 280f, 46f);
        RectTransform badge = CreateImage(cell, "Value Badge", panelSprite, BadgeColor, Image.Type.Sliced);
        Place(badge, 28f, 62f, 230f, 44f);
        TextMeshProUGUI text = CreateText(badge, "Value", "", 30f, AccentColor, TextAlignmentOptions.Center,
            emphasisFont, 0f, 0f, 230f, 44f);
        text.textWrappingMode = TextWrappingModes.NoWrap;
        valueTexts.Add(text);
        valueGetters.Add(value);
        AddButton(cell, "-", cellWidth - 24f - 96f * 2f - 16f, 18f, 96f, 84f, 48f, ButtonColor, decrease);
        AddButton(cell, "+", cellWidth - 24f - 96f, 18f, 96f, 84f, 48f, ButtonColor, increase);
    }

    private void AddButton(RectTransform parent, string text, float x, float y, float width, float height,
        float fontSize, Color color, Action action)
    {
        RectTransform rect = CreateImage(parent, text + " Button", panelSprite, color, Image.Type.Sliced);
        Place(rect, x, y, width, height);
        CreateText(rect, "Label", text, fontSize, Color.white, TextAlignmentOptions.Center, emphasisFont,
            0f, 0f, width, height).textWrappingMode = TextWrappingModes.NoWrap;
        GameObject hit = new GameObject("Hit", typeof(RectTransform), typeof(BoxCollider));
        hit.transform.SetParent(rect, false);
        RectTransform hitRect = (RectTransform)hit.transform;
        hitRect.anchorMin = hitRect.anchorMax = hitRect.pivot = new Vector2(0.5f, 0.5f);
        hitRect.anchoredPosition3D = Vector3.zero;
        hitRect.sizeDelta = new Vector2(width, height);
        BoxCollider collider = hit.GetComponent<BoxCollider>();
        collider.isTrigger = true;
        collider.size = new Vector3(width, height, 24f);
        int layer = LayerMask.NameToLayer("UI");
        if (layer >= 0)
            hit.layer = layer;
        buttons.Add(new PanelButton
        {
            collider = collider,
            image = rect.GetComponent<Image>(),
            normal = color,
            hover = Color.Lerp(color, Color.white, 0.3f),
            action = action
        });
    }

    private static RectTransform CreateImage(RectTransform parent, string name, Sprite sprite, Color color, Image.Type type)
    {
        GameObject go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        Image image = go.GetComponent<Image>();
        image.sprite = sprite;
        image.type = type;
        image.color = color;
        image.raycastTarget = false;
        return (RectTransform)go.transform;
    }

    private static TextMeshProUGUI CreateText(RectTransform parent, string name, string text, float fontSize,
        Color color, TextAlignmentOptions alignment, TMP_FontAsset font, float x, float y, float width, float height)
    {
        GameObject go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        Place((RectTransform)go.transform, x, y, width, height);
        TextMeshProUGUI result = go.AddComponent<TextMeshProUGUI>();
        if (font != null)
            result.font = font;
        result.text = text;
        result.fontSize = fontSize;
        result.alignment = alignment;
        result.color = color;
        result.raycastTarget = false;
        return result;
    }

    // Top-left based placement in canvas units.
    private static void Place(RectTransform rect, float x, float y, float width, float height)
    {
        rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(width, height);
        rect.anchoredPosition = new Vector2(x + width * 0.5f, -(y + height * 0.5f));
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private Sprite CreateRoundedSprite(bool outlineOnly)
    {
        const int size = 64;
        const float radius = 20f;
        const float border = 3f;
        Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear
        };
        Color[] pixels = new Color[size * size];
        for (int py = 0; py < size; py++)
        {
            for (int px = 0; px < size; px++)
            {
                float cx = Mathf.Clamp(px + 0.5f, radius, size - radius);
                float cy = Mathf.Clamp(py + 0.5f, radius, size - radius);
                float distance = Vector2.Distance(new Vector2(px + 0.5f, py + 0.5f), new Vector2(cx, cy));
                float alpha = Mathf.Clamp01(radius - distance + 0.5f);
                if (outlineOnly)
                    alpha *= Mathf.Clamp01(distance - (radius - border) + 0.5f);
                pixels[py * size + px] = new Color(1f, 1f, 1f, alpha);
            }
        }
        texture.SetPixels(pixels);
        texture.Apply();
        textures.Add(texture);
        Sprite sprite = Sprite.Create(texture, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f, 0,
            SpriteMeshType.FullRect, new Vector4(radius, radius, radius, radius));
        sprites.Add(sprite);
        return sprite;
    }

    private static LineRenderer CreatePointer(Transform parent, string name, Material material)
    {
        GameObject pointer = new GameObject(name);
        pointer.transform.SetParent(parent, false);
        LineRenderer line = pointer.AddComponent<LineRenderer>();
        line.sharedMaterial = material;
        line.useWorldSpace = true;
        line.positionCount = 2;
        line.startWidth = line.endWidth = 0.005f;
        line.enabled = false;
        return line;
    }

    private void Update()
    {
        if (court == null)
            return;
        if (leftPointer != null) leftPointer.enabled = false;
        if (rightPointer != null) rightPointer.enabled = false;
        PanelButton newLeftHover = null;
        PanelButton newRightHover = null;
        foreach (BallHandMarker hand in BallHandMarker.ActiveHands)
        {
            if (hand == null || !hand.CanDetectHits || hand.HandSide == BallHandSide.Unknown)
                continue;
            FourSquareFusionPlayer player = hand.GetComponentInParent<FourSquareFusionPlayer>();
            if (player != null && !player.IsLocallyOwned)
                continue;
            bool left = hand.HandSide == BallHandSide.Left;
            XRNode node = left ? XRNode.LeftHand : XRNode.RightHand;
            InputDevice device = InputDevices.GetDeviceAtXRNode(node);
            bool pressed = (device.TryGetFeatureValue(CommonUsages.triggerButton, out bool down) && down) ||
                (device.TryGetFeatureValue(CommonUsages.trigger, out float trigger) && trigger > 0.5f);
            bool wasPressed = left ? leftPressed : rightPressed;
            Ray ray = new Ray(hand.transform.position, hand.transform.forward);
            PanelButton button = FindButton(ray, out Vector3 hitPoint);
            LineRenderer pointer = left ? leftPointer : rightPointer;
            if (button != null && pointer != null)
            {
                pointer.enabled = true;
                pointer.SetPosition(0, ray.origin);
                pointer.SetPosition(1, hitPoint);
                if (left) newLeftHover = button; else newRightHover = button;
                if (pressed && !wasPressed)
                {
                    button.action();
                    UpdateReadout();
                }
            }
            if (left) leftPressed = pressed; else rightPressed = pressed;
        }
        SetHover(ref leftHover, newLeftHover);
        SetHover(ref rightHover, newRightHover);
        if (Time.unscaledTime >= nextReadoutTime)
        {
            UpdateReadout();
            nextReadoutTime = Time.unscaledTime + 0.25f;
        }
    }

    private static void SetHover(ref PanelButton current, PanelButton next)
    {
        if (current == next)
            return;
        if (current != null)
            current.image.color = current.normal;
        current = next;
        if (current != null)
            current.image.color = current.hover;
    }

    private PanelButton FindButton(Ray ray, out Vector3 hitPoint)
    {
        PanelButton nearest = null;
        hitPoint = default;
        float distance = 5f;
        foreach (PanelButton button in buttons)
        {
            if (button.collider.Raycast(ray, out RaycastHit hit, distance))
            {
                nearest = button;
                distance = hit.distance;
                hitPoint = hit.point;
            }
        }
        return nearest;
    }

    private void Preset(int index)
    {
        court.BounceRestitution = index == 0 ? 0.5f : index == 1 ? 0.6f : 0.55f;
        court.FlightMultiplier = index == 0 ? 1.15f : index == 1 ? 0.85f : index == 2 ? 0.4f : 1f;
        court.ArcApexHeight = index == 0 ? 0.5f : index == 1 ? 0.9f : 0.6f;
        court.GravityScale = index == 1 ? 0.8f : 1f;
        court.HitRadius = 0.32f;
        court.SwingAimSensitivity = 0.7f;
        court.TargetEdgeMargin = 0.9f;
        court.TargetSpread = PracticeTargetSpread.Continuous;
        court.AutoServeInterval = 1.5f;
        court.AutoRallyReturn = false;
    }

    private string FormatValues()
    {
        return string.Format(CultureInfo.InvariantCulture,
            "Bounce restitution: {0:0.00}   Flight multiplier: {1:0.00}   Arc apex height: {2:0.00} m   Gravity scale: {3:0.00}   Hand sweep radius: {4:0.00} m\nAim sensitivity: {5:0.00}   Edge margin: {6:0.00} m   Serve interval: {7:0.00} s   Target spread: {8}   Auto rally: {9}",
            court.BounceRestitution, court.FlightMultiplier, court.ArcApexHeight, court.GravityScale,
            court.HitRadius, court.SwingAimSensitivity, court.TargetEdgeMargin, court.AutoServeInterval,
            court.TargetSpread, court.AutoRallyReturn ? "On" : "Off");
    }

    private void UpdateReadout()
    {
        for (int i = 0; i < valueTexts.Count; i++)
            valueTexts[i].text = valueGetters[i]();
        if (readout != null)
            readout.text = FormatValues();
    }

    private void CopyValues()
    {
        string text = FormatValues();
        Debug.Log("[Solo Practice Tuning]\n" + text, court);
        if (Application.platform != RuntimePlatform.Android)
            GUIUtility.systemCopyBuffer = text;
    }

    private void OnDestroy()
    {
        foreach (Material material in materials)
            if (material != null) Destroy(material);
        foreach (Sprite sprite in sprites)
            if (sprite != null) Destroy(sprite);
        foreach (Texture2D texture in textures)
            if (texture != null) Destroy(texture);
    }
}
