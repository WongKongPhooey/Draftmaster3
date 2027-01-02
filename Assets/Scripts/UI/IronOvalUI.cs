using Draftmaster.Controls;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// The Iron Oval widget set: windows, buttons, the three type roles, segmented stat cells, the blinking
// cursor and the spotter/NPC dialogue window. Everything reads PixelUITheme, so this is the layer that
// turns the imported kit (Docs/IronOvalKit.md) into things a screen can actually be built out of.
//
// Sizing rules baked in here, from the handoff sheet:
//  * Type only ever asks for a size on its face's crisp ladder — Silkscreen 8/16/24, Pixelify 16/32/48,
//    VT323 16/32. A bitmap atlas resamples badly downward, so off-ladder sizes are not offered.
//  * Tiled interiors are Image.Type.Tiled, never Stretched — a stretched 8x8 dither is a flat wash.
//  * Buttons have no pressed sprite: the content shifts 2px down instead (IronOvalPressOffset).
//  * Nothing rotates, scales or fades. Blinks are steps, not curves.
public static class IronOvalUI
{
    public static PixelUITheme Theme => PixelUITheme.Instance;

    // Type roles. Header is the uppercase Silkscreen voice, Body is Pixelify Sans prose, Data is the
    // fixed-advance VT323 used for anything that has to line up in columns.
    public enum Role { Header, HeaderSmall, Body, BodyLarge, Display, Data }

    public static TextMeshProUGUI Label(Transform parent, string name, string content,
                                        Role role = Role.Body, Color? colour = null)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var label = go.AddComponent<TextMeshProUGUI>();
        label.text = content;
        Apply(label, role, colour);
        return label;
    }

    public static void Apply(TMP_Text label, Role role = Role.Body, Color? colour = null)
    {
        var t = Theme;
        if (t == null) return;

        TMP_FontAsset font;
        int size;
        Color defaultColour;
        switch (role)
        {
            // Sizes are locked to each face's measured ladder (Docs/IronOvalKit.md). Pixelify Sans in
            // particular has a 20px design grid — 16 lands every glyph between pixels and the text
            // renders as overlapping mush, which is not obvious until you look at it at 1:1.
            // Header / HeaderSmall / Data / Body are the shared type scale (Draftmaster.Controls.UIType) —
            // this canvas is the kit's own 640x360 grid, so its kit sizes go in as they are.
            // Headings are Fixedsys: Title Case needs lower case, which Silkscreen does not have. Only the
            // 8px HeaderSmall tier stays Silkscreen — nothing with lower case draws cleanly that small.
            case Role.Header:      font = t.data;    size = UIType.KitPx(TypeRole.Heading); defaultColour = t.gold; break;
            case Role.HeaderSmall: font = t.display; size = UIType.KitPx(TypeRole.Label);   defaultColour = t.gold; break;
            case Role.BodyLarge:   font = t.body;    size = 40; defaultColour = t.text; break;
            // The title-screen voice. 60 is the top of Pixelify's 20-grid ladder — the sheet's 62px
            // wordmark rounded onto it, so the logo stays hard-edged.
            case Role.Display:     font = t.body;    size = 60; defaultColour = t.text; break;
            case Role.Data:        font = t.data;    size = UIType.KitPx(TypeRole.Data); defaultColour = t.textDim; break;
            // Body's 16 lands on Pixelify's 20-grid as 20 (Snap, below), which is what it was authored at.
            default:               font = t.body;    size = UIType.KitPx(TypeRole.Body); defaultColour = t.text; break;
        }
        if (font == null) font = t.body;
        if (font != null)
        {
            label.font = font;
            if (font.material != null) label.fontSharedMaterial = font.material;
        }

        label.fontSize = Snap(font, size);
        label.color = colour ?? defaultColour;
        // Silkscreen is drawn to be tracked out; the sheet asks for +1 to +3px on labels. TMP's
        // characterSpacing is in font units (1/100 em), so 12.5 at 16px is 2px.
        label.characterSpacing = role == Role.HeaderSmall ? 12.5f : 0f;
        label.enableAutoSizing = false;
        label.raycastTarget = false;
    }

    // The pixel cell a bitmap face is drawn for, and the nearest whole multiple of it to a size that
    // was authored for some other face. Retargeting the theme onto one typeface (VT323 everywhere)
    // would otherwise ask for Silkscreen's 8 and Pixelify's 20 and 60 off VT323's 16-grid, which is
    // exactly the half-pixel mush the ladder exists to prevent. Faces keep their own sizes: with the
    // original three-face theme every role snaps back to the number it was authored with.
    static int Cell(TMP_FontAsset font, int fallback)
    {
        if (font == null) return fallback;
        string n = font.name;
        if (n.IndexOf("VT323", System.StringComparison.OrdinalIgnoreCase) >= 0) return 16;
        if (n.IndexOf("Silkscreen", System.StringComparison.OrdinalIgnoreCase) >= 0) return 8;
        if (n.IndexOf("Pixelify", System.StringComparison.OrdinalIgnoreCase) >= 0) return 20;
        if (n.IndexOf("monogram", System.StringComparison.OrdinalIgnoreCase) >= 0) return 16;
        return fallback;
    }

    public static int Snap(TMP_FontAsset font, int designSize)
    {
        int cell = Cell(font, designSize);
        if (cell <= 0) return designSize;
        return Mathf.Max(cell, Mathf.RoundToInt(designSize / (float)cell) * cell);
    }

    // ---- surfaces ----------------------------------------------------------------------------------

    // A window: 9-sliced frame over a tiled interior. `focused` swaps the cream frame for the gold one,
    // which is how the sheet wants focus shown — cheaper and calmer than tinting the text inside.
    // The root carries no Image of its own: uGUI draws a parent BEFORE its children, so a frame on the
    // root would be painted over by the interior tile. Fill and frame are both children instead, in that
    // order, and callers still parent their content to the returned root (drawn last, on top of both).
    public static RectTransform Window(Transform parent, string name, Vector2 size, bool focused = false)
    {
        var t = Theme;
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.sizeDelta = size;

        var fill = Tile(rt, "Fill", t == null ? null : t.panelFill);
        if (fill.sprite == null && t != null) fill.color = t.plate;

        var frameGo = new GameObject("Frame", typeof(RectTransform), typeof(Image));
        frameGo.transform.SetParent(rt, false);
        var frt = (RectTransform)frameGo.transform;
        frt.anchorMin = Vector2.zero;
        frt.anchorMax = Vector2.one;
        frt.offsetMin = frt.offsetMax = Vector2.zero;

        var frame = frameGo.GetComponent<Image>();
        frame.sprite = t == null ? null : (focused ? t.frameGold : t.frameCream);
        frame.type = Image.Type.Sliced;
        frame.fillCenter = false;              // the tile below is the centre; don't paint over it
        frame.pixelsPerUnitMultiplier = 1f;
        frame.raycastTarget = false;
        return rt;
    }

    // Full-bleed tiled sprite (panel fill, hatch slot, kerb, asphalt). Stretch-to-fit on the rect,
    // tiled rather than scaled so the dither keeps its authored pixel size.
    public static Image Tile(Transform parent, string name, Sprite sprite, Color? colour = null)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;

        var img = go.GetComponent<Image>();
        img.sprite = sprite;
        img.type = Image.Type.Tiled;
        img.pixelsPerUnitMultiplier = 1f;
        img.raycastTarget = false;
        if (colour.HasValue) img.color = colour.Value;
        if (sprite == null && Theme != null) img.color = Theme.plate;
        return img;
    }

    // Hatched placeholder for portraits, sponsor logos and car renders that aren't drawn yet. The sheet
    // is explicit that this ships in the build: an empty slot reads as a bug, a hatched one as pending.
    public static RectTransform ArtSlot(Transform parent, string name, Vector2 size,
                                        string caption = null, bool keyline = false)
    {
        var t = Theme;
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.sizeDelta = size;

        var img = go.GetComponent<Image>();
        img.raycastTarget = false;

        if (keyline)
        {
            // 2px cream border, as the sheet draws the dialogue portrait: this Image is the border and
            // the hatch goes inside it. A child would draw over a border on the same Image.
            img.color = t == null ? Color.white : t.text;
            var inner = Tile(rt, "Hatch", t == null ? null : t.hatchSlot);
            inner.rectTransform.offsetMin = new Vector2(2f, 2f);
            inner.rectTransform.offsetMax = new Vector2(-2f, -2f);
        }
        else
        {
            img.sprite = t == null ? null : t.hatchSlot;
            img.type = Image.Type.Tiled;
            img.pixelsPerUnitMultiplier = 1f;
        }

        if (!string.IsNullOrEmpty(caption))
        {
            var cap = Label(rt, "Caption", caption, Role.Data, t == null ? Color.grey : t.textDisabled);
            var crt = cap.rectTransform;
            crt.anchorMin = new Vector2(0f, 0f);
            crt.anchorMax = new Vector2(1f, 0f);
            crt.pivot = new Vector2(0.5f, 0f);
            crt.offsetMin = new Vector2(0f, 2f);
            crt.offsetMax = new Vector2(0f, 18f);
            cap.alignment = TextAlignmentOptions.Bottom;
        }
        return rt;
    }

    // ---- buttons -----------------------------------------------------------------------------------

    // The confirm button. One sprite for every state: the sheet bakes the highlight and shade in and
    // asks for the pressed look to come from offsetting the content 2px, so there is no second drawing
    // to keep in sync. Disabled tints the whole plate to the inner-shade colour.
    //
    // Every button is the game's one height (UIButton, the pause menu's) whatever `size.y` asks for — only the
    // width is the caller's, and it grows if the caption needs more — and its caption is ButtonCaption's.
    public static Button Button(Transform parent, string name, string content, Vector2 size) =>
        Button(parent, name, content, size, null);

    // With `key`, a keycap naming the key that presses it goes in front of the caption (InputGlyphs.ConfirmCap
    // for a panel's confirm button), the two centred as one group. Null or empty = no keycap.
    public static Button Button(Transform parent, string name, string content, Vector2 size, string key)
    {
        var t = Theme;
        content = UIButton.RedCaption(content);
        var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(parent, false);
        size.y = UIButton.KitPx;
        ((RectTransform)go.transform).sizeDelta = size;

        var img = go.GetComponent<Image>();
        img.sprite = t == null ? null : t.buttonRed;
        img.type = Image.Type.Sliced;
        img.pixelsPerUnitMultiplier = 1f;
        if (img.sprite == null && t != null) img.color = t.danger;

        var button = go.GetComponent<Button>();
        button.transition = Selectable.Transition.ColorTint;
        var colours = button.colors;
        colours.normalColor = Color.white;
        colours.highlightedColor = Color.white;
        colours.pressedColor = Color.white;
        colours.selectedColor = Color.white;
        colours.disabledColor = t == null ? Color.grey : t.plateLight;
        colours.fadeDuration = 0f;             // no fades on pixel art
        button.colors = colours;

        var content_ = new GameObject("Content", typeof(RectTransform));
        content_.transform.SetParent(go.transform, false);
        var crt = (RectTransform)content_.transform;
        crt.anchorMin = Vector2.zero;
        crt.anchorMax = Vector2.one;
        crt.offsetMin = crt.offsetMax = Vector2.zero;

        var label = Label(crt, "Label", content);
        ButtonCaption(label, t == null ? Color.white : t.text);
        var lrt = label.rectTransform;
        lrt.anchorMin = Vector2.zero;
        lrt.anchorMax = Vector2.one;
        lrt.offsetMin = lrt.offsetMax = Vector2.zero;
        label.alignment = TextAlignmentOptions.Center;
        // A button caption that wraps has outgrown its plate; let it overflow so the mistake is visible
        // at author time rather than silently splitting a word across two lines.
        label.textWrappingMode = TextWrappingModes.NoWrap;
        bool hasKey = !string.IsNullOrEmpty(key);
        var cap = hasKey ? Keycap(crt, key) : null;
        float lead = hasKey ? cap.sizeDelta.x + KeycapGap : 0f;
        float captionW = Mathf.Ceil(label.GetPreferredValues(content).x);
        if (hasKey) size.x = Mathf.Max(size.x, lead + captionW + 20f);
        GrowForHandheld((RectTransform)go.transform, label, content, size);
        if (hasKey)
        {
            lrt.offsetMin = new Vector2(lead, 0f);   // centred in what the cap leaves = the pair is centred
            float plateW = ((RectTransform)go.transform).sizeDelta.x;
            // The caption's capitals are centred 1px below the plate's middle, and the cap's face 2px above this rect's.
            cap.anchoredPosition = new Vector2(Mathf.Round((plateW - lead - captionW) * 0.5f), -3f);
        }

        go.AddComponent<IronOvalPressOffset>().content = crt;
        return button;
    }

    // The same button on a grey plate, for the way back: BACK next to a red NEXT.
    public static Button GreyButton(Transform parent, string name, string content, Vector2 size, string key = null)
    {
        var button = Button(parent, name, content, size, key);
        var img = button.GetComponent<Image>();
        img.sprite = GreyPlate;
        img.color = Color.white;
        return button;
    }

    static Sprite _greyPlate;

    // buttonRed's drawing (12x12, border 3: 1px ink outline, 2px highlight along the top, 2px shade along the
    // foot) in the race-flow design's slate.
    static Sprite GreyPlate
    {
        get
        {
            if (_greyPlate != null) return _greyPlate;
            Color32 ink = new Color32(0x05, 0x06, 0x0a, 0xff), light = new Color32(0x44, 0x4b, 0x66, 0xff),
                    face = new Color32(0x2c, 0x31, 0x45, 0xff), shade = new Color32(0x1f, 0x23, 0x31, 0xff);
            const int n = 12;
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)      // y up, as textures are
                for (int x = 0; x < n; x++)
                    px[y * n + x] = x == 0 || y == 0 || x == n - 1 || y == n - 1 ? ink
                                  : y <= 2 ? shade : y >= n - 3 ? light : face;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            tex.SetPixels32(px);
            tex.Apply();
            _greyPlate = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f, 0,
                                       SpriteMeshType.FullRect, new Vector4(3f, 3f, 3f, 3f));
            _greyPlate.hideFlags = HideFlags.HideAndDontSave;
            return _greyPlate;
        }
    }

    static Sprite _fadedPlate;

    // PixelGUI.FadeEdges for a canvas, sliced: the left and right PixelGUI.FadeEdgePx units of the Image fade out to
    // nothing, however wide it is.
    public static Sprite FadedPlate
    {
        get
        {
            if (_fadedPlate != null && _fadedPlate.texture != null) return _fadedPlate;
            var tex = PixelGUI.FadeEdges;
            _fadedPlate = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f),
                                        PixelUITheme.ReferencePixelsPerUnit, 0, SpriteMeshType.FullRect,
                                        new Vector4(PixelGUI.FadeEdgePx, 0f, PixelGUI.FadeEdgePx, 0f));
            _fadedPlate.hideFlags = HideFlags.HideAndDontSave;
            return _fadedPlate;
        }
    }

    const float KeycapGap = 6f;

    // A keycap: the key in Silkscreen 8, ink on cream, over a 2px slate drop. Anchored to its parent's left edge,
    // half way up.
    static RectTransform Keycap(Transform parent, string key)
    {
        var t = Theme;
        RectTransform Box(Transform under, string name, Color colour)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(under, false);
            var img = go.GetComponent<Image>();
            img.color = colour;
            img.raycastTarget = false;
            return (RectTransform)go.transform;
        }

        // The drop is the parent, so it draws first; the cap is the same size, 2px higher.
        var drop = Box(parent, "Key_" + key, DriveScoutStyle.KeyShadow);
        var face = Box(drop, "Face", t == null ? Color.white : t.text);
        var label = Label(face, "KeyText", key, Role.HeaderSmall, t == null ? Color.black : t.ink);
        label.characterSpacing = 0f;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.alignment = TextAlignmentOptions.Center;

        drop.anchorMin = drop.anchorMax = drop.pivot = new Vector2(0f, 0.5f);
        drop.sizeDelta = new Vector2(Mathf.Ceil(label.GetPreferredValues(key).x) + 8f, 10f);
        drop.anchoredPosition = Vector2.zero;
        face.anchorMin = Vector2.zero;
        face.anchorMax = Vector2.one;
        face.offsetMin = face.offsetMax = new Vector2(0f, 2f);
        var lrt = label.rectTransform;
        lrt.anchorMin = Vector2.zero;
        lrt.anchorMax = Vector2.one;
        lrt.offsetMin = lrt.offsetMax = Vector2.zero;
        return drop;
    }

    // The flat tab/nav button from the screen designs: solid plate, hard 1px outline, 3px hard drop
    // shadow, no 9-slice. Selected fills with alarm red, unselected with the panel colour.
    public static Button TabButton(Transform parent, string name, string content, Vector2 size, bool selected = false)
    {
        var t = Theme;
        var shadow = new GameObject(name, typeof(RectTransform), typeof(Image));
        shadow.transform.SetParent(parent, false);
        size.y = UIButton.KitPx;   // one button height, as Button
        ((RectTransform)shadow.transform).sizeDelta = size;
        var srt = (RectTransform)shadow.transform;
        var simg = shadow.GetComponent<Image>();
        simg.color = t == null ? Color.black : t.ink;
        simg.raycastTarget = false;

        var face = new GameObject("Face", typeof(RectTransform), typeof(Image), typeof(Button));
        face.transform.SetParent(srt, false);
        var frt = (RectTransform)face.transform;
        frt.anchorMin = Vector2.zero;
        frt.anchorMax = Vector2.one;
        // The shadow is the parent offset down-right by 3px, so the face sits back up-left over it.
        frt.offsetMin = new Vector2(-3f, 3f);
        frt.offsetMax = new Vector2(-3f, 3f);

        var fimg = face.GetComponent<Image>();
        fimg.color = selected ? (t == null ? Color.red : t.danger) : (t == null ? Color.grey : t.plateDeep);

        var label = Label(frt, "Label", content);
        ButtonCaption(label, selected ? (t == null ? Color.white : t.text) : (t == null ? Color.grey : t.textDim));
        var lrt = label.rectTransform;
        lrt.anchorMin = Vector2.zero;
        lrt.anchorMax = Vector2.one;
        lrt.offsetMin = lrt.offsetMax = Vector2.zero;
        label.alignment = TextAlignmentOptions.Center;
        GrowForHandheld(srt, label, content, size);

        return face.GetComponent<Button>();
    }

    // A button's caption, the same on every button in the game and matching the IMGUI panels'
    // (PixelGUI.ButtonStyle): the data face at the Data size, regular weight, no extra tracking.
    public static void ButtonCaption(TMP_Text label, Color colour)
    {
        Apply(label, Role.Data, colour);
        label.characterSpacing = 0f;
        label.fontStyle = FontStyles.Normal;
    }

    // The same caption for a legacy uGUI Text on a canvas authored `referenceHeight` tall (the 1920x1080
    // runtime panels): the data face at the Data size.
    public static void ButtonCaption(Text label, Color colour, float referenceHeight = 1080f)
    {
        label.font = BrandFonts.Body;
        label.fontSize = UIType.CanvasPx(UIButton.CaptionRole, referenceHeight, 16);
        label.fontStyle = FontStyle.Normal;
        label.color = colour;
    }

    // Brings a button authored in a prefab or scene onto the standard: the plate to ButtonHeight (unless it
    // stretches with its parent, which then owns its height) and the caption to ButtonCaption, keeping the
    // caption's colour, which is usually carrying state. For a binder to call once it has found its parts.
    // `referenceHeight` is the canvas's authored height; 0 reads it off the button's CanvasScaler.
    public static void StandardiseButton(Button button, float referenceHeight = 0f)
    {
        if (button == null) return;
        if (referenceHeight <= 0f)
        {
            var scaler = button.GetComponentInParent<CanvasScaler>(true);
            referenceHeight = scaler != null && scaler.uiScaleMode == CanvasScaler.ScaleMode.ScaleWithScreenSize
                              && scaler.referenceResolution.y > 0f ? scaler.referenceResolution.y : 1080f;
        }
        if (button.transform is RectTransform rt && Mathf.Approximately(rt.anchorMin.y, rt.anchorMax.y))
            rt.sizeDelta = new Vector2(rt.sizeDelta.x, ButtonHeight(referenceHeight));
        // In a layout group the group sets the height, from this.
        if (button.TryGetComponent<LayoutElement>(out var le) && le.preferredHeight > 0f)
            le.minHeight = le.preferredHeight = ButtonHeight(referenceHeight);
        // The red plate's bevel at the kit's scale, as thick as the pause menu's.
        if (Theme != null && button.TryGetComponent<Image>(out var plate) && plate.sprite != null
            && plate.sprite == Theme.buttonRed)
            plate.pixelsPerUnitMultiplier = UIType.KitHeight / (float)referenceHeight;

        var tmp = button.GetComponentInChildren<TMP_Text>(true);
        if (tmp != null)
        {
            var colour = tmp.color;
            var alignment = tmp.alignment;
            ButtonCaption(tmp, colour);
            tmp.fontSize = UIType.CanvasPx(UIButton.CaptionRole, referenceHeight, 16);
            tmp.alignment = alignment;
            return;
        }
        var text = button.GetComponentInChildren<Text>(true);
        if (text != null) ButtonCaption(text, text.color, referenceHeight);
    }

    // A button's height on a canvas authored `referenceHeight` tall: UIButton's, and on a phone the IMGUI
    // panels' grown plate (PixelGUI.MenuButtonH) carried across, so the two families still match there.
    public static float ButtonHeight(float referenceHeight = 1080f)
    {
        float shortSide = Mathf.Min(Screen.width, Screen.height);
        if (!PixelGUI.Handheld || shortSide <= 0f) return UIButton.CanvasPx(referenceHeight);
        return Mathf.Ceil(PixelGUI.MenuButtonH * referenceHeight / shortSide);
    }

    // On a phone the plate grows to hold the bigger caption with its padding above and below, as
    // PixelGUI.MenuButtonH does for the IMGUI panels.
    static void GrowForHandheld(RectTransform plate, TMP_Text label, string content, Vector2 size)
    {
        var fit = label.GetPreferredValues(content);
        if (!PixelGUI.Handheld)
        {
            // A desktop plate keeps the standard height; only a caption wider than the plate widens it.
            plate.sizeDelta = new Vector2(Mathf.Max(size.x, Mathf.Ceil(fit.x) + 12f), size.y);
            return;
        }
        plate.sizeDelta = new Vector2(Mathf.Max(size.x, Mathf.Ceil(fit.x) + 12f),
                                      Mathf.Max(size.y, Mathf.Ceil(fit.y) + 8f + PixelGUI.MenuButtonPad * 2f));
    }

    // The square icon tab: TabButton's plate and hard drop shadow carrying one of the kit's 16x16 icons
    // instead of a caption. A HUD corner can only spare so many words, so the controls that stand for a
    // person — the crew chief on his headset, whoever else the team gains — are a row of glyphs.
    //
    // The icon is drawn at a whole multiple of its own pixel size, never at whatever fraction of the
    // plate would centre it: half a pixel of scale on a 16x16 bitmap is exactly the mush the ladder in
    // Apply() exists to prevent. The icon Image is the child named "Icon", so a caller that tints it by
    // state can find it without holding a second reference.
    public static Button IconButton(Transform parent, string name, Sprite icon, float size,
                                    bool selected = false)
    {
        var t = Theme;
        var shadow = new GameObject(name, typeof(RectTransform), typeof(Image));
        shadow.transform.SetParent(parent, false);
        var srt = (RectTransform)shadow.transform;
        srt.sizeDelta = new Vector2(size, size);
        var simg = shadow.GetComponent<Image>();
        simg.color = t == null ? Color.black : t.ink;
        simg.raycastTarget = false;

        var face = new GameObject("Face", typeof(RectTransform), typeof(Image), typeof(Button));
        face.transform.SetParent(srt, false);
        var frt = (RectTransform)face.transform;
        frt.anchorMin = Vector2.zero;
        frt.anchorMax = Vector2.one;
        // Same 3px offset as TabButton: the shadow is the parent, the face sits back up-left over it.
        frt.offsetMin = new Vector2(-3f, 3f);
        frt.offsetMax = new Vector2(-3f, 3f);

        var fimg = face.GetComponent<Image>();
        fimg.color = selected ? (t == null ? Color.red : t.danger) : (t == null ? Color.grey : t.plateDeep);

        var glyph = new GameObject("Icon", typeof(RectTransform), typeof(Image));
        glyph.transform.SetParent(frt, false);
        var grt = (RectTransform)glyph.transform;
        grt.anchorMin = grt.anchorMax = new Vector2(0.5f, 0.5f);
        grt.pivot = new Vector2(0.5f, 0.5f);
        grt.anchoredPosition = Vector2.zero;
        grt.sizeDelta = Vector2.one * IconDrawSize(icon, size);

        var gimg = glyph.GetComponent<Image>();
        gimg.sprite = icon;
        gimg.color = t == null ? Color.white : t.text;
        gimg.raycastTarget = false;
        gimg.enabled = icon != null;

        return face.GetComponent<Button>();
    }

    // The largest whole multiple of the icon's own pixels that still leaves a margin inside the plate.
    static float IconDrawSize(Sprite icon, float plate, float margin = 4f)
    {
        float native = icon != null ? icon.rect.width : 16f;
        if (native <= 0f) native = 16f;
        float room = plate - margin * 2f;
        float steps = Mathf.Floor(room / native);
        return steps >= 1f ? native * steps : Mathf.Max(room, 1f);
    }

    // The dropdown from the garage sheet's top bar: a plate carrying the current value and a gold caret,
    // with the list dropping out of the bottom of it and the kit's selection arrow marking the chosen row.
    //
    // Built from TMP's own default control and then repainted, rather than assembled part by part:
    // TMP_Dropdown validates its template when the list opens — item toggle, viewport, content and scroll
    // rect all in the parentage it expects — and a hand-built one that is a level out fails at the click,
    // which is the single thing an EditMode test cannot press. So the structure is TMP's and the kit only
    // owns the paint: colours, faces, and a row height that follows the label face like every other metric.
    //
    // `visibleItems` is how many rows the list shows before it scrolls; a 38-car field gets a scrollbar.
    public static TMP_Dropdown Dropdown(Transform parent, string name, Vector2 size, int visibleItems = 8)
    {
        var t = Theme;
        float rowH = Snap(t == null ? null : t.data, 16) + 4f;

        var go = TMP_DefaultControls.CreateDropdown(new TMP_DefaultControls.Resources());
        go.name = name;
        go.transform.SetParent(parent, false);

        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.sizeDelta = size;

        var dropdown = go.GetComponent<TMP_Dropdown>();
        dropdown.options.Clear();
        dropdown.alphaFadeSpeed = 0f;          // the kit's rule: things appear, they don't fade in

        // ---- the closed control -------------------------------------------------------------------
        // ColorTint multiplies the image, so the plate stays white and its colour lives in the block.
        var plate = go.GetComponent<Image>();
        plate.sprite = null;
        plate.type = Image.Type.Simple;
        plate.color = Color.white;

        var colours = dropdown.colors;
        colours.normalColor = t == null ? Color.grey : t.plateDeep;
        colours.highlightedColor = t == null ? Color.grey : t.plate;
        colours.pressedColor = t == null ? Color.grey : t.plateLight;
        colours.selectedColor = t == null ? Color.grey : t.plate;
        colours.disabledColor = t == null ? Color.grey : t.plateDeep;
        colours.fadeDuration = 0f;
        dropdown.colors = colours;

        var caption = dropdown.captionText;
        caption.text = "";
        Apply(caption, Role.Data, t == null ? Color.white : t.text);
        Line(caption);
        // The text box is deliberately taller than the plate: a truncating label whose box is shorter
        // than one line of its face renders NOTHING, and every face here draws taller than its cell.
        Stretch(caption.rectTransform, new Vector2(6f, -4f), new Vector2(-12f, 4f));

        // The caret is type, not art: the kit ships no triangle, and nothing here is allowed to rotate
        // the selection arrow into one.
        var arrow = go.transform.Find("Arrow") as RectTransform;
        if (arrow != null)
        {
            var arrowImage = arrow.GetComponent<Image>();
            if (arrowImage != null) Discard(arrowImage);

            var caret = arrow.gameObject.AddComponent<TextMeshProUGUI>();
            caret.text = "v";
            Apply(caret, Role.Data, t == null ? Color.white : t.gold);
            caret.alignment = TextAlignmentOptions.Center;
            arrow.anchorMin = arrow.anchorMax = new Vector2(1f, 0.5f);
            arrow.pivot = new Vector2(1f, 0.5f);
            arrow.sizeDelta = new Vector2(10f, size.y);
            arrow.anchoredPosition = new Vector2(-2f, 0f);
        }

        // ---- the list -----------------------------------------------------------------------------
        // The template plate is the ink surround; the viewport inset by a pixel is what the rows sit on.
        var template = dropdown.template;
        var templateImage = template.GetComponent<Image>();
        templateImage.sprite = null;
        templateImage.type = Image.Type.Simple;
        templateImage.color = t == null ? Color.black : t.ink;
        template.sizeDelta = new Vector2(0f, Mathf.Max(1, visibleItems) * rowH + 2f);

        var viewport = template.Find("Viewport") as RectTransform;
        if (viewport != null)
        {
            var viewportImage = viewport.GetComponent<Image>();
            if (viewportImage != null)
            {
                viewportImage.sprite = null;
                viewportImage.type = Image.Type.Simple;
                viewportImage.color = t == null ? Color.grey : t.plateDeep;
            }
            // A pixel of ink on three sides, and the scrollbar's strip reserved on the fourth. The
            // scrollbar hides itself when the list fits, so this is the only place its width is spent.
            viewport.offsetMin = new Vector2(1f, 1f);
            viewport.offsetMax = new Vector2(-7f, -1f);
        }

        var item = template.Find("Viewport/Content/Item") as RectTransform;
        if (item != null)
        {
            item.sizeDelta = new Vector2(0f, rowH);

            var background = item.Find("Item Background");
            if (background != null)
            {
                var image = background.GetComponent<Image>();
                image.sprite = null;
                image.type = Image.Type.Simple;
                image.color = Color.white;
            }

            var toggle = item.GetComponent<Toggle>();
            if (toggle != null)
            {
                toggle.transition = Selectable.Transition.ColorTint;
                var rows = toggle.colors;
                rows.normalColor = t == null ? Color.grey : t.plate;
                rows.highlightedColor = t == null ? Color.grey : t.plateLight;
                rows.pressedColor = t == null ? Color.grey : t.plateLight;
                rows.selectedColor = t == null ? Color.grey : t.plateLight;
                rows.disabledColor = t == null ? Color.grey : t.plate;
                rows.fadeDuration = 0f;
                toggle.colors = rows;
            }

            // The tick is the kit's gold selection arrow, the same one that marks a menu row.
            var checkmark = item.Find("Item Checkmark") as RectTransform;
            if (checkmark != null)
            {
                var image = checkmark.GetComponent<Image>();
                image.sprite = t == null ? null : t.cursorArrow;
                image.type = Image.Type.Simple;
                if (image.sprite == null) image.color = t == null ? Color.yellow : t.gold;
                checkmark.sizeDelta = new Vector2(6f, 8f);
                checkmark.anchoredPosition = new Vector2(6f, 0f);
            }
        }

        var itemText = dropdown.itemText;
        if (itemText != null)
        {
            itemText.text = "";
            Apply(itemText, Role.Data, t == null ? Color.white : t.text);
            Line(itemText);
            Stretch(itemText.rectTransform, new Vector2(12f, -2f), new Vector2(-6f, 2f));
        }

        var scrollbar = template.Find("Scrollbar") as RectTransform;
        if (scrollbar != null)
        {
            scrollbar.anchorMin = new Vector2(1f, 0f);
            scrollbar.anchorMax = new Vector2(1f, 1f);
            scrollbar.pivot = new Vector2(1f, 1f);
            scrollbar.sizeDelta = new Vector2(6f, -2f);
            scrollbar.anchoredPosition = new Vector2(-1f, -1f);

            var track = scrollbar.GetComponent<Image>();
            track.sprite = null;
            track.type = Image.Type.Simple;
            track.color = t == null ? Color.grey : t.plate;

            var area = scrollbar.Find("Sliding Area") as RectTransform;
            if (area != null) area.sizeDelta = Vector2.zero;

            var handle = scrollbar.Find("Sliding Area/Handle") as RectTransform;
            if (handle != null)
            {
                handle.sizeDelta = Vector2.zero;
                var image = handle.GetComponent<Image>();
                image.sprite = null;
                image.type = Image.Type.Simple;
                image.color = t == null ? Color.yellow : t.gold;
            }

            var bar = scrollbar.GetComponent<Scrollbar>();
            var handleColours = bar.colors;
            handleColours.normalColor = Color.white;
            handleColours.highlightedColor = Color.white;
            handleColours.pressedColor = Color.white;
            handleColours.selectedColor = Color.white;
            handleColours.fadeDuration = 0f;
            bar.colors = handleColours;
        }

        var scroll = template.GetComponent<ScrollRect>();
        scroll.inertia = false;                // no glide on a list of eight rows
        scroll.scrollSensitivity = rowH;
        // AutoHide, not AutoHideAndExpandViewport: expanding rewrites the viewport's width every frame
        // and takes the ink border off with it.
        scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        scroll.verticalScrollbarSpacing = 0f;

        return dropdown;
    }

    // One line of type in a box the caller has sized: centred on the box, never wrapped, cut off at the
    // edge rather than spilling. What every field in a strip of furniture wants.
    static void Line(TMP_Text label)
    {
        label.alignment = TextAlignmentOptions.Left;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        // Truncate, not Ellipsis: the ellipsis glyph is not in every face the theme can be pointed at.
        label.overflowMode = TextOverflowModes.Truncate;
    }

    static void Stretch(RectTransform rt, Vector2 offsetMin, Vector2 offsetMax)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = offsetMin;
        rt.offsetMax = offsetMax;
    }

    static void Discard(Object victim)
    {
        if (Application.isPlaying) Object.Destroy(victim);
        else Object.DestroyImmediate(victim);
    }

    // ---- data ---------------------------------------------------------------------------------------

    // Segmented bar built from the stat-cell sheet: `max` cells, the first `value` of them filled.
    // Returns the row so a caller can re-run SetCells on it as the value changes.
    public static RectTransform StatCells(Transform parent, string name, int value, int max, Color? fillTint = null)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(HorizontalLayoutGroup));
        go.transform.SetParent(parent, false);
        var layout = go.GetComponent<HorizontalLayoutGroup>();
        layout.spacing = 2f;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;
        layout.childAlignment = TextAnchor.MiddleLeft;

        var rt = (RectTransform)go.transform;
        rt.sizeDelta = new Vector2(max * 10f - 2f, 10f);
        SetCells(rt, value, max, fillTint);
        return rt;
    }

    public static void SetCells(RectTransform row, int value, int max, Color? fillTint = null)
    {
        var t = Theme;
        // Rebuild rather than tint-in-place: the two cells are different drawings, not one recoloured.
        for (int i = row.childCount - 1; i >= 0; i--)
        {
            var child = row.GetChild(i).gameObject;
            if (Application.isPlaying) Object.Destroy(child); else Object.DestroyImmediate(child);
        }
        for (int i = 0; i < max; i++)
        {
            var cell = new GameObject($"Cell{i}", typeof(RectTransform), typeof(Image));
            cell.transform.SetParent(row, false);
            ((RectTransform)cell.transform).sizeDelta = new Vector2(8f, 10f);
            var img = cell.GetComponent<Image>();
            img.raycastTarget = false;
            bool on = i < value;

            if (!on)
            {
                img.sprite = t == null ? null : t.statCellEmpty;
                if (img.sprite == null && t != null) img.color = t.plateLight;
            }
            else if (fillTint.HasValue)
            {
                // The filled cell in the sheet is drawn in the accent gold with a baked shade, so tinting
                // it is a multiply and cannot reach another hue — gold x telemetry blue comes out olive.
                // The design's own HUD draws its tyre and draft cells as flat colour, so do that: a solid
                // cell in the asked-for colour, no sprite.
                img.color = fillTint.Value;
            }
            else
            {
                img.sprite = t == null ? null : t.statCellFilled;
                if (img.sprite == null && t != null) img.color = t.gold;
            }
        }
    }

    // ---- furniture ----------------------------------------------------------------------------------

    // The gold selection arrow. Blinks 0.45s on / 0.45s off and is moved in whole rows by the caller.
    public static Image Cursor(Transform parent, string name = "Cursor")
    {
        var t = Theme;
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        ((RectTransform)go.transform).sizeDelta = new Vector2(6f, 8f);
        var img = go.GetComponent<Image>();
        img.sprite = t == null ? null : t.cursorArrow;
        img.raycastTarget = false;
        if (img.sprite == null && t != null) img.color = t.gold;
        go.AddComponent<IronOvalBlink>();
        return img;
    }

    // The dialogue window from section 04 of the sheet: portrait slot, name plate + status readout,
    // body copy, and the blinking advance caret. This is the shape the NPC/spotter/crew-chief lines use.
    public static IronOvalDialogue Dialogue(Transform parent, Vector2 size)
    {
        var t = Theme;
        var root = Window(parent, "IronOvalDialogue", size);
        var d = root.gameObject.AddComponent<IronOvalDialogue>();

        int pad = t == null ? 12 : t.panelPadding;
        int gap = t == null ? 8 : t.rowGap;

        var portrait = ArtSlot(root, "Portrait", new Vector2(48f, size.y - pad * 2f), null, keyline: true);
        portrait.anchorMin = new Vector2(0f, 0f);
        portrait.anchorMax = new Vector2(0f, 1f);
        portrait.pivot = new Vector2(0f, 0.5f);
        portrait.offsetMin = new Vector2(pad, pad);
        portrait.offsetMax = new Vector2(pad + 48f, -pad);

        var body = new GameObject("Body", typeof(RectTransform));
        body.transform.SetParent(root, false);
        var brt = (RectTransform)body.transform;
        brt.anchorMin = Vector2.zero;
        brt.anchorMax = Vector2.one;
        brt.offsetMin = new Vector2(pad + 48f + gap, pad);
        brt.offsetMax = new Vector2(-pad, -pad);

        var nameRow = new GameObject("NameRow", typeof(RectTransform));
        nameRow.transform.SetParent(brt, false);
        var nrt = (RectTransform)nameRow.transform;
        nrt.anchorMin = new Vector2(0f, 1f);
        nrt.anchorMax = new Vector2(1f, 1f);
        nrt.pivot = new Vector2(0f, 1f);
        nrt.offsetMin = new Vector2(0f, -10f);
        nrt.offsetMax = Vector2.zero;

        d.speaker = Label(nrt, "Speaker", "Ray — Crew Chief", Role.HeaderSmall);
        var srt = d.speaker.rectTransform;
        srt.anchorMin = new Vector2(0f, 0f);
        srt.anchorMax = new Vector2(0.7f, 1f);
        srt.offsetMin = srt.offsetMax = Vector2.zero;
        d.speaker.alignment = TextAlignmentOptions.Left;

        d.status = Label(nrt, "Status", "TRUST 3/5", Role.Data, t == null ? Color.grey : t.textDisabled);
        var strt = d.status.rectTransform;
        strt.anchorMin = new Vector2(0.7f, 0f);
        strt.anchorMax = new Vector2(1f, 1f);
        strt.offsetMin = strt.offsetMax = Vector2.zero;
        d.status.alignment = TextAlignmentOptions.Right;

        d.line = Label(brt, "Line", "", Role.Body);
        var lrt = d.line.rectTransform;
        lrt.anchorMin = Vector2.zero;
        lrt.anchorMax = Vector2.one;
        lrt.offsetMin = new Vector2(0f, 0f);
        lrt.offsetMax = new Vector2(0f, -14f);
        d.line.alignment = TextAlignmentOptions.TopLeft;
        d.line.textWrappingMode = TextWrappingModes.Normal;
        // Page rather than overflow. A line longer than the window is the normal case, not an error, and
        // the blinking caret below already means "there is more" — so the copy breaks into pages the
        // player advances through instead of running out through the bottom of the frame.
        d.line.overflowMode = TextOverflowModes.Page;
        d.line.pageToDisplay = 1;

        d.caret = Label(brt, "Caret", "▼", Role.Header);
        var crt2 = d.caret.rectTransform;
        crt2.anchorMin = new Vector2(1f, 0f);
        crt2.anchorMax = new Vector2(1f, 0f);
        crt2.pivot = new Vector2(1f, 0f);
        crt2.sizeDelta = new Vector2(12f, 12f);
        crt2.anchoredPosition = Vector2.zero;
        d.caret.alignment = TextAlignmentOptions.Center;
        d.caret.gameObject.AddComponent<IronOvalBlink>().interval = 0.5f;

        return d;
    }
}
