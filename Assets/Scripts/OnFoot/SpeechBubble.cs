using System.Collections;
using System.Text;
using Draftmaster.Sim;
using TMPro;
using UnityEngine;

// World-space speech bubble that hovers above an actor and reveals its line letter-by-letter (typewriter),
// reproducing the original Phoenix dialogue feel. Built from a TextMesh + a 9-sliced sprite so it renders
// reliably under this scene's 3D URP renderer (a world-space UI Canvas is finicky here). It is an independent
// object (not parented to the actor) so the actor's scale or facing rotation never distorts it.
//
// The box is sized to the FULL line up front (not auto-grown while typing) and the text is left-aligned
// inside it, dialogue-box style. The background sprite is loaded from Resources/OnFoot/SpeechBox.png when
// present — texture that PNG to restyle every bubble (keep its 9-slice border import settings; regenerate
// a fresh placeholder via Draftmaster > UI > Build Speech Box Texture). Without it, a procedural rounded
// rect is used.
public class SpeechBubble : MonoBehaviour
{
    public float charInterval = 0.04f;             // seconds per character
    public float headHeight = 0.75f;               // world metres above the actor's position
    public int wrapChars = 34;                     // soft word-wrap width (characters per line)
    public Vector2 padding = new Vector2(0.18f, 0.12f); // box border around the text block, per side
    [Tooltip("Gap (world m) between the top of the box and the speaker's name sat above it.")]
    public float nameGap = 0.045f;
    [Tooltip("Colour of the speaker-name line above the box. Only a fallback — with a theme loaded the name is the kit's gold, like an objective marker's caption.")]
    public Color nameColor = new Color(1f, 0.83f, 0.42f, 1f);
    [Tooltip("Speaker-name size as a fraction of the dialogue text. The marker captions this is matched to are set one cell smaller than body copy.")]
    public float nameSizeFactor = 0.75f;
    [Tooltip("Border (world m) between the speaker's name and the edge of the plate behind it, per side. " +
             "The plate is the dialogue box's own window sprite, so this is how much of its cream frame " +
             "shows around the letters — too little and the name sits on the border rather than inside it.")]
    public Vector2 namePlatePadding = new Vector2(0.11f, 0.05f);
    [Tooltip("Ink drop shadow under the speaker name, as a fraction of the name's own height. An objective " +
             "marker's caption is offset one pixel of an eight-pixel cell, which is where 0.125 comes from. Zero = no shadow.")]
    public float nameShadowOffset = 0.125f;
    [Tooltip("How far in front of the actor (negative z, toward the camera) the bubble sits. Must clear whatever the actor is standing on — the opaque z=0 ground depth-tests the box away without this.")]
    public float zLift = 0.6f;
    [Tooltip("Dialogue text size in world units. The bubble floats above a 0.625m-tall character, so it " +
             "is deliberately smaller than the world's own pixel scale — it is a UI element in the scene, " +
             "not painted onto it.")]
    public float textSize = 0.22f;

    [Header("Phones and tablets")]
    [Tooltip("Characters per line on a mobile build. On a phone the text is sized to the screen rather " +
             "than the world (see ScreenTextSize), so this is a fixed share of the screen's width whatever " +
             "the camera's zoom. The box is sized to the text, and a box wider than the view has nowhere to " +
             "be put (KeepOnScreen can only slide it, not shrink it).")]
    public int mobileWrapChars = 28;

    // Which numbers this build uses. Read at runtime rather than behind #if UNITY_ANDROID, so the editor's
    // Device Simulator shows the real mobile sizing — the same call the on-screen controls decide by.
    static bool Mobile => PixelGUI.Handheld;

    // On a desktop, a fixed world size. On a phone, whatever size puts a line of dialogue on screen at the
    // same height as the kit's body line — the objective strip's detail line, the button prompts, a quest's
    // progress — so a conversation reads at the size of everything around it. A world size could not do that:
    // it doubled on phones, and then grew again every time the camera zoomed in indoors.
    float TextSize => Mobile ? ScreenTextSize() : textSize;
    int WrapChars => Mobile ? mobileWrapChars : wrapChars;

    // The world height of one line of the kit's data face, seen through the camera the bubble is drawn for.
    // Falls back to twice the desktop size (the old phone sizing) when there is no orthographic camera to
    // measure through.
    float ScreenTextSize()
    {
        float fallback = textSize * 2f;
        var cam = Camera.main;
        if (cam == null || !cam.orthographic) return fallback;
        float metres = Draftmaster.Controls.HandheldType.WorldLineMetres(
            PixelGUI.Data.lineHeight, Screen.height, cam.orthographicSize);
        return metres > 0f ? metres : fallback;
    }

    Transform _actor;
    TextMeshPro _label, _nameLabel, _nameShadow;
    MeshRenderer _labelRenderer;
    SpriteRenderer _bg;
    SpriteRenderer _namePlate;                      // the same window plate, behind the speaker's name
    Vector2 _namePlateSize;
    Sprite _plateSprite;                            // what both plates are drawn from
    bool _plateAuthored;                            // themed/hand-textured art, as opposed to the fallback
    Coroutine _reveal;
    string _full = "";
    Vector2 _boxSize = new Vector2(0.55f, 0.4f);
    float _labelScale = 1f, _nameScale = 1f;        // TMP local units -> world metres, measured in Build
    float _fittedSize;                              // the TextSize the labels were last fitted to

    public bool IsRevealing { get; private set; }

    // How much of the screen edge the box keeps clear of, as a fraction of the view. The name line sits
    // above the box, so the top margin is the larger of the two.
    const float EdgeMarginX = 0.02f;
    const float EdgeMarginTop = 0.06f;
    const float EdgeMarginBottom = 0.03f;

    // Set while this bubble holds the screen, so Hide can hand it back.
    bool _holdsScreen;

    // Whether the current line is clamped inside the view. Ambient chatter is not — see SpeechQueue.KeepsOnScreen.
    bool _keepOnScreen = true;

    public static SpeechBubble Attach(Transform actor)
    {
        var go = new GameObject("SpeechBubble (" + actor.name + ")");
        RuntimeHierarchy.Adopt(go, HierarchyGroup.UI); // world-space, but it is UI - keep it out of the scene root
        var sb = go.AddComponent<SpeechBubble>();
        sb._actor = actor;
        sb.Build();
        go.SetActive(false);
        return sb;
    }

    void Build()
    {
        var theme = PixelUITheme.Instance;

        // Prefer the shared pixel-UI window so a paddock conversation is framed in the same plate as
        // every menu, instead of a one-off bubble that only this system knows about.
        var themed = theme != null ? theme.window : null;
        var custom = themed != null ? themed : Resources.Load<Sprite>("OnFoot/SpeechBox");
        _plateSprite = custom != null ? custom : BubbleSprite();
        _plateAuthored = custom != null;

        _bg = BuildPlate("BG", 60, warn: true);

        var labelGo = new GameObject("Text");
        labelGo.transform.SetParent(transform, false);
        labelGo.transform.localPosition = new Vector3(0f, 0f, -0.01f);
        // TextMeshPro rather than TextMesh: TextMesh can only take a dynamic Font, which renders
        // anti-aliased and fights the pixel art. TMP can carry the RASTER bitmap font from the theme,
        // so dialogue is drawn from the same pixel grid as everything else.
        _label = labelGo.AddComponent<TextMeshPro>();
        ApplyFont(_label, theme != null ? theme.body : null);
        _label.alignment = TextAlignmentOptions.TopLeft;
        _label.enableWordWrapping = false;   // wrapping is done up front so the box can be pre-sized
        _label.color = theme != null ? theme.text : Color.white;
        _labelRenderer = labelGo.GetComponent<MeshRenderer>();
        _labelRenderer.sortingLayerName = "Vehicles";
        _labelRenderer.sortingOrder = 61;
        float size = TextSize;
        _labelScale = FitToMetres(_label, size);

        // Who's talking, in a smaller face sat above the box — so a paddock full of named drivers
        // reads at a glance without a UI panel. Positioned in Speak, once the box is sized.
        //
        // Set the way an objective marker's caption is (SpawnIntroUI.DrawCaption): the DISPLAY face
        // (Silkscreen, the kit's heading font) in gold, over a one-pixel ink drop shadow — the pair is
        // what makes those labels legible against paddock tarmac, grass and crowd alike, and a name
        // floating over the same ground has the same job. The shadow is a second copy of the label, so
        // it picks up whatever face and scale the name is set in.
        // The name gets the same plate the box does — blue field, cream border — rather than being left
        // as bare letters over the paddock. Gold on tarmac, on grass and on a crowd all at once is a
        // colour the shadow alone could not carry, and reusing the window sprite ties the name to the box
        // it is sat on instead of introducing a second piece of furniture.
        _namePlate = BuildPlate("NamePlate", 60, warn: false);
        _namePlate.gameObject.SetActive(false);   // no speaker, no plate

        _nameShadow = BuildNameLabel(theme, "NameShadow", theme != null ? theme.ink : Color.black, 61);
        _nameLabel = BuildNameLabel(theme, "Name", theme != null ? theme.gold : nameColor, 62);
        _nameScale = FitToMetres(_nameLabel, size * nameSizeFactor);
        FitToMetres(_nameShadow, size * nameSizeFactor);
        _fittedSize = size;

        BuildContinueRow();
    }

    // ------------------------------------------------------------------ the "your move" row

    // JRPG furniture, drawn as the Draftmaster3_UI_Unity design has it (Liaison_PC, 2026-11-11): a row under
    // the line, right-aligned, that appears once the line has finished typing — the key that moves it on, an
    // E keycap (cream cap on a 2px slate shadow), and a small gold down-arrow that bobs. The keycap is for a
    // keyboard only: a phone has no E (the design's mobile frame shows the arrow alone), and a pad player
    // isn't holding one either.
    //
    // Laid out in the design's own pixels, converted through the size one line of dialogue is drawn at, so
    // the row scales with the text on a desktop and on a phone alike.
    const float RowPx = 10f;        // the row's height
    const float RowGapPx = 2f;      // between the last line of text and the row
    const float KeyWidthPx = 14f;
    const float KeyToArrowPx = 6f;
    const float ArrowWidthPx = 5f;
    const float BobPx = 2f;         // how far the arrow drops on its off beat
    const float BobPeriod = 0.8f;
    // One line of monogram is 13 of the design's pixels (PixelFontBake rounds its line to 13).
    const float LinePx = 13f;

    Transform _continue, _keycap, _arrow;
    bool _continueShown;
    float _kp = 0.017f;            // world metres per design pixel, set per line

    void BuildContinueRow()
    {
        _continue = new GameObject("Continue").transform;
        _continue.SetParent(transform, false);

        // The key, its right edge KeyToArrowPx short of the arrow.
        _keycap = new GameObject("Key").transform;
        _keycap.SetParent(_continue, false);
        float keyLeft = -ArrowWidthPx - KeyToArrowPx - KeyWidthPx;
        Pixel(_keycap, "Shadow", keyLeft, -2f, KeyWidthPx, RowPx, DriveScoutStyle.KeyShadow, 62);
        Pixel(_keycap, "Cap", keyLeft, 0f, KeyWidthPx, RowPx, DriveScoutStyle.Text, 63);
        // The E, a 4x5 Silkscreen capital: stem, top, middle (one short), bottom.
        float ex = keyLeft + 5f;
        Pixel(_keycap, "E_Stem", ex, 3f, 1f, 5f, DriveScoutStyle.PickerPlate, 64);
        Pixel(_keycap, "E_Top", ex, 7f, 4f, 1f, DriveScoutStyle.PickerPlate, 64);
        Pixel(_keycap, "E_Mid", ex, 5f, 3f, 1f, DriveScoutStyle.PickerPlate, 64);
        Pixel(_keycap, "E_Bottom", ex, 3f, 4f, 1f, DriveScoutStyle.PickerPlate, 64);

        // The arrow: rows 5, 3 and 1 wide, centred in the row.
        _arrow = new GameObject("Arrow").transform;
        _arrow.SetParent(_continue, false);
        Pixel(_arrow, "Row0", -5f, 6f, 5f, 1f, DriveScoutStyle.Gold, 63);
        Pixel(_arrow, "Row1", -4f, 5f, 3f, 1f, DriveScoutStyle.Gold, 63);
        Pixel(_arrow, "Row2", -3f, 4f, 1f, 1f, DriveScoutStyle.Gold, 63);

        _continue.gameObject.SetActive(false);
    }

    // A solid rectangle in design pixels, (x, y) its bottom-left with y up, under `parent`. Scaled to world
    // metres by the parent's own scale, which ScaleContinueRow sets per line.
    static void Pixel(Transform parent, string name, float x, float y, float w, float h, Color colour, int order)
    {
        var sr = new GameObject(name).AddComponent<SpriteRenderer>();
        sr.transform.SetParent(parent, false);
        sr.sprite = WhitePixel();
        sr.color = colour;
        sr.sortingLayerName = "Vehicles";
        sr.sortingOrder = order;
        sr.transform.localPosition = new Vector3(x + w * 0.5f, y + h * 0.5f, 0f);
        sr.transform.localScale = new Vector3(w, h, 1f);
        SetUnlit(sr);
    }

    static Sprite _whitePixel;
    static Sprite WhitePixel()
    {
        if (_whitePixel != null) return _whitePixel;
        var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
        tex.SetPixel(0, 0, Color.white);
        tex.Apply();
        _whitePixel = Sprite.Create(tex, new Rect(0, 0, 1, 1), new Vector2(0.5f, 0.5f), 1f);
        return _whitePixel;
    }

    // The keycap only means something to whoever is holding a keyboard.
    static bool KeyShows => !Mobile && !InputGlyphs.UsingGamepad;

    void ShowContinue(bool show)
    {
        _continueShown = show && _keepOnScreen;   // ambient chatter is nobody's to move on
        if (_continue != null) _continue.gameObject.SetActive(_continueShown);
    }

    // One plate of the dialogue furniture: the kit's window sprite, 9-sliced so it can be stretched to
    // whatever it is framing. The box and the name plate are the same thing at two sizes, built here once
    // so a restyle (or the procedural fallback) can never reach one of them and miss the other.
    SpriteRenderer BuildPlate(string name, int sortingOrder, bool warn)
    {
        var sr = new GameObject(name).AddComponent<SpriteRenderer>();
        sr.transform.SetParent(transform, false);
        sr.transform.localPosition = new Vector3(0f, 0f, 0.01f);   // just behind the text
        sr.sprite = _plateSprite;

        // Sliced draw needs a 9-slice border on the sprite; without one the renderer ignores `size` and
        // draws at the sprite's native world size, which for a 24px plate is a fingernail-sized box.
        if (sr.sprite != null && sr.sprite.border.sqrMagnitude > 0f) sr.drawMode = SpriteDrawMode.Sliced;
        else
        {
            sr.drawMode = SpriteDrawMode.Simple;
            if (warn)
                Debug.LogWarning($"SpeechBubble: '{(sr.sprite != null ? sr.sprite.name : "null")}' has no " +
                                 "9-slice border, so the dialogue plate cannot stretch. Re-run " +
                                 "Draftmaster > Art > Set Up Pixel UI Kit.", this);
        }

        // A hand-textured box is shown as authored; the procedural fallback gets the dark tint.
        sr.color = _plateAuthored ? Color.white : new Color(0.06f, 0.06f, 0.09f, 0.92f);
        sr.sortingLayerName = "Vehicles";
        sr.sortingOrder = sortingOrder;
        SetUnlit(sr);
        return sr;
    }

    // Stretch a plate to a size in metres, whichever way it is able to be drawn.
    static void SizePlate(SpriteRenderer plate, Vector2 size)
    {
        if (plate == null || plate.sprite == null) return;
        if (plate.drawMode == SpriteDrawMode.Sliced) { plate.size = size; return; }

        // Simple draw ignores `size`, so stretch the transform instead — ugly corners, but a readable
        // box beats an unreadable one.
        var s = plate.sprite;
        float nw = s.rect.width / s.pixelsPerUnit;
        float nh = s.rect.height / s.pixelsPerUnit;
        plate.transform.localScale = new Vector3(
            nw > 0.0001f ? size.x / nw : 1f, nh > 0.0001f ? size.y / nh : 1f, 1f);
    }

    // One line of the speaker name: the display face, no wrap, drawn on the given sorting order. The
    // shadow and the name itself are identical but for colour and depth, so they cannot drift apart.
    TextMeshPro BuildNameLabel(PixelUITheme theme, string name, Color colour, int sortingOrder)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var label = go.AddComponent<TextMeshPro>();
        // Display first, body as the fallback — the same order PixelGUI resolves its heading face in,
        // so a half-configured theme still reads rather than rendering nothing.
        ApplyFont(label, theme != null && theme.display != null ? theme.display
                                                                : (theme != null ? theme.body : null));
        label.alignment = TextAlignmentOptions.TopLeft;
        label.enableWordWrapping = false;
        label.color = colour;
        var r = go.GetComponent<MeshRenderer>();
        r.sortingLayerName = "Vehicles";
        r.sortingOrder = sortingOrder;
        return label;
    }

    static void ApplyFont(TextMeshPro label, TMP_FontAsset font)
    {
        if (font == null) return;
        label.font = font;
        // The theme's font ships a point-filtered bitmap material; using it directly keeps glyph edges
        // hard. Without this TMP would fall back to the SDF material and soften every letter.
        if (font.material != null) label.fontSharedMaterial = font.material;
    }

    // Sizes a label so one line comes out `metres` tall, and returns the transform scale used.
    //
    // TMP's fontSize is NOT world metres -- the 3D component applies its own factor on top of the font
    // asset's point size, so setting fontSize to a metre value renders text far too small to see. Rather
    // than hard-code that factor (it differs between the 3D and UGUI components and across TMP versions),
    // this renders a probe line at the font's native point size and measures what it actually came out at.
    //
    // Native point size also matters for crispness: a RASTER bitmap font sampled at its authored size maps
    // one atlas texel to one glyph pixel, and the transform scale then enlarges it in whole steps.
    static float FitToMetres(TextMeshPro label, float metres)
    {
        float pointSize = label.font != null && label.font.faceInfo.pointSize > 0
            ? label.font.faceInfo.pointSize
            : 16f;
        label.fontSize = pointSize;

        string previous = label.text;
        label.text = "Ag";
        label.ForceMeshUpdate();
        float measured = label.GetPreferredValues().y;
        label.text = previous;
        label.ForceMeshUpdate();

        float scale = measured > 0.0001f ? metres / measured : 1f;
        label.transform.localScale = new Vector3(scale, scale, 1f);
        return scale;
    }

    // Re-measure all three labels for a new line height. Cheap enough per line, and skipped when nothing
    // has changed.
    void Refit(float size)
    {
        if (Mathf.Abs(size - _fittedSize) < 0.0001f) return;
        _labelScale = FitToMetres(_label, size);
        if (_nameLabel != null) _nameScale = FitToMetres(_nameLabel, size * nameSizeFactor);
        if (_nameShadow != null) FitToMetres(_nameShadow, size * nameSizeFactor);
        _fittedSize = size;
    }

    // speaker names the actor talking; empty hides the name line entirely.
    //
    // Everything asks SpeechDirector first: one bubble is up at a time, and a line that cannot have the
    // screen right now is either queued behind the current one or dropped, depending on what it is. False
    // = this bubble is not speaking (yet), and the caller should behave as though it never started.
    public bool Speak(string text, string speaker = null,
                      SpeechPriority priority = SpeechPriority.Conversation, object owner = null)
    {
        if (!SpeechDirector.Request(this, text, speaker, priority, owner)) return false;
        SpeakNow(text, speaker, priority);
        return true;
    }

    // Say it, having already been granted the screen. Only SpeechDirector calls this directly, when a
    // queued line's turn comes round.
    public void SpeakNow(string text, string speaker = null,
                         SpeechPriority priority = SpeechPriority.Conversation)
    {
        _holdsScreen = true;
        _keepOnScreen = SpeechQueue.KeepsOnScreen(priority);
        gameObject.SetActive(true);
        // On a phone the size follows the camera, which may have zoomed since the last line (walking
        // indoors pulls it in), so the labels are refitted per line rather than once in Build.
        if (Mobile) Refit(TextSize);
        _full = WordWrap(text, WrapChars);
        SetSpeaker(speaker);

        // Size the box to the finished line once, so it doesn't pulse while the text types in.
        _label.text = _full;
        // A TMP object aligns its text inside its RectTransform, which defaults to 20x5 world units --
        // far bigger than the bubble. Fitting the rect to the text makes TopLeft alignment mean "the top
        // left of the text block" and centres that block on the label's transform.
        Vector2 local = _label.GetPreferredValues();
        _label.rectTransform.sizeDelta = local;
        _label.ForceMeshUpdate();

        Vector2 b = local * _labelScale;   // preferred values are pre-scale, so convert to metres

        // A line the player moves on gets the continue row under it (BuildContinueRow), and the box grows
        // by the row so it never sits over the last line of text; the text keeps to the top.
        _kp = _fittedSize / LinePx;
        float row = _keepOnScreen ? (RowGapPx + RowPx) * _kp : 0f;
        _boxSize = new Vector2(Mathf.Max(0.55f, b.x + padding.x * 2f), Mathf.Max(0.4f, b.y + row + padding.y * 2f));
        _label.transform.localPosition = new Vector3(0f, row * 0.5f, -0.01f);

        if (_continue != null)
        {
            ShowContinue(false);
            _continue.localPosition = new Vector3(_boxSize.x * 0.5f - padding.x, -_boxSize.y * 0.5f + padding.y, -0.02f);
            _continue.localScale = new Vector3(_kp, _kp, 1f);
        }

        // Name hangs off the box's top-left corner, so it stays glued to the box however wide the line is.
        if (_nameLabel != null && _nameLabel.gameObject.activeSelf)
        {
            Vector2 nameLocal = _nameLabel.GetPreferredValues();
            _nameLabel.rectTransform.sizeDelta = nameLocal;
            _nameLabel.ForceMeshUpdate();
            Vector2 nameSize = nameLocal * _nameScale;

            // The plate is sized to the name and hung off the box's own left edge, so the two line up
            // down the side like a tab on a folder rather than stepping in and out; the name is then
            // centred in it. Everything is derived from the measured name, so a long one simply grows
            // the plate and no second layout pass is needed.
            _namePlateSize = nameSize + namePlatePadding * 2f;
            float nameX = -_boxSize.x * 0.5f + _namePlateSize.x * 0.5f;

            var nameAt = new Vector3(nameX, _boxSize.y * 0.5f + nameGap + nameSize.y * 0.5f, -0.01f);
            _nameLabel.transform.localPosition = nameAt;

            if (_namePlate != null && _namePlate.gameObject.activeSelf)
            {
                _namePlate.transform.localPosition = new Vector3(nameAt.x, nameAt.y, 0.01f);
                SizePlate(_namePlate, _namePlateSize);
            }

            // Down and to the right of the name, and a hair behind it, exactly as the marker captions
            // lay their shadow. Offset off the name's drawn height so it holds at any text size.
            if (_nameShadow != null && _nameShadow.gameObject.activeSelf)
            {
                _nameShadow.rectTransform.sizeDelta = nameLocal;
                _nameShadow.ForceMeshUpdate();
                float d = _fittedSize * nameSizeFactor * nameShadowOffset;
                _nameShadow.transform.localPosition = nameAt + new Vector3(d, -d, 0.005f);
            }
        }

        if (_reveal != null) StopCoroutine(_reveal);
        _reveal = StartCoroutine(Reveal());
    }

    void SetSpeaker(string speaker)
    {
        if (_nameLabel == null) return;
        bool show = !string.IsNullOrEmpty(speaker);
        _nameLabel.gameObject.SetActive(show);
        if (_namePlate != null) _namePlate.gameObject.SetActive(show);
        if (_nameShadow != null) _nameShadow.gameObject.SetActive(show && nameShadowOffset > 0f);
        if (!show) return;
        _nameLabel.text = speaker;
        if (_nameShadow != null) _nameShadow.text = speaker;
        // Keep the theme's gold set in Build — reassigning nameColor here would undo it.
        var theme = PixelUITheme.Instance;
        _nameLabel.color = theme != null ? theme.gold : nameColor;
        if (_nameShadow != null) _nameShadow.color = theme != null ? theme.ink : Color.black;
    }

    // First press while typing fills the line instantly (instead of advancing the conversation).
    public void CompleteInstantly()
    {
        if (_reveal != null) { StopCoroutine(_reveal); _reveal = null; }
        if (_label != null)
        {
            _label.text = _full;
            _label.maxVisibleCharacters = int.MaxValue;   // clear the typewriter's reveal clamp
        }
        IsRevealing = false;
        ShowContinue(true);
    }

    public void Hide()
    {
        HideNow();
        SpeechDirector.Release(this);   // whatever was waiting behind this line can have the screen
    }

    // Off the screen without handing the floor on — what the director calls when something outranks this
    // bubble and is about to speak over it.
    public void HideNow()
    {
        if (_reveal != null) { StopCoroutine(_reveal); _reveal = null; }
        IsRevealing = false;
        _holdsScreen = false;
        ShowContinue(false);
        gameObject.SetActive(false);
    }

    void OnDestroy()
    {
        if (_holdsScreen) SpeechDirector.Release(this);
    }

    // A bubble half off the screen is a line you cannot read, and the camera is following the player, not
    // whoever is speaking — so a speaker at the edge of the view, or one talking from off to the side, puts
    // their box past the border every time.
    //
    // Preference order: above the speaker's head (where it belongs), below them (when there is no room
    // above — the camera is looking down at somebody near the top of the frame), and failing that slid
    // along the edge until it fits. Measured in viewport space so it works whichever projection the scene's
    // camera happens to use.
    Vector3 KeepOnScreen(Vector3 wanted)
    {
        var cam = Camera.main;
        if (cam == null) return wanted;
        Vector3 view = cam.WorldToViewportPoint(wanted);
        if (view.z <= 0f) return wanted;    // behind the camera; nothing sensible to clamp to

        // The box's half-size in viewport units, measured rather than assumed.
        Vector3 edge = cam.WorldToViewportPoint(wanted + new Vector3(_boxSize.x * 0.5f, _boxSize.y * 0.5f, 0f));
        float halfX = Mathf.Abs(edge.x - view.x);
        float halfY = Mathf.Abs(edge.y - view.y);

        // Talking pulls the cinematic letterbox in, and a bar sits exactly where a bubble likes to: over
        // the head of a speaker high in the frame, or under one down at the bottom. Fold the bars' current
        // coverage into the margins so the box is framed between them rather than typed behind one.
        float bars = CinematicBars.BarCoverFraction;
        float top = 1f - EdgeMarginTop - bars - halfY;
        float bottom = EdgeMarginBottom + bars + halfY;

        // No room above the speaker? Put it under them instead, which reads as the same speaker rather
        // than as a box that has drifted off on its own.
        if (view.y > top)
        {
            Vector3 below = wanted - Vector3.up * (_boxSize.y + headHeight * 2f);
            Vector3 belowView = cam.WorldToViewportPoint(below);
            if (belowView.z > 0f && belowView.y >= bottom) view = belowView;
        }

        view.x = Mathf.Clamp(view.x, EdgeMarginX + halfX, 1f - EdgeMarginX - halfX);
        view.y = bottom > top ? 0.5f : Mathf.Clamp(view.y, bottom, top);   // a box taller than the view: centre it

        return cam.ViewportToWorldPoint(view);
    }

    IEnumerator Reveal()
    {
        IsRevealing = true;
        // The whole line is set once and revealed with TMP's maxVisibleCharacters, so the mesh is built
        // a single time instead of re-laid-out on every character.
        _label.text = _full;
        _label.maxVisibleCharacters = 0;
        _label.ForceMeshUpdate();
        int total = _label.textInfo.characterCount;

        for (int i = 1; i <= total; i++)
        {
            _label.maxVisibleCharacters = i;
            yield return new WaitForSeconds(charInterval);
        }
        _label.maxVisibleCharacters = int.MaxValue;
        IsRevealing = false;
        _reveal = null;
        ShowContinue(true);
    }

    void LateUpdate()
    {
        if (_actor == null) { Destroy(gameObject); return; } // actor despawned — clean up

        Vector3 above = _actor.position
            + Vector3.up * (headHeight + _boxSize.y * 0.5f)
            + Vector3.back * zLift; // in front of the ground/actor so the box isn't depth-culled
        transform.position = _keepOnScreen ? KeepOnScreen(above) : above;
        transform.rotation = Quaternion.identity;            // stay upright even if the actor turns to face
        transform.localScale = Vector3.one;

        SizePlate(_bg, _boxSize);
        if (_namePlate != null && _namePlate.gameObject.activeSelf) SizePlate(_namePlate, _namePlateSize);

        // The arrow bobs in whole design pixels (down BobPx on the off beat), so a finished line reads as
        // "your move" at a glance; the keycap follows the device in hand.
        if (_continueShown)
        {
            bool down = Mathf.Repeat(Time.unscaledTime, BobPeriod) >= BobPeriod * 0.5f;
            _arrow.localPosition = new Vector3(0f, down ? -BobPx : 0f, 0f);
            bool key = KeyShows;
            if (_keycap.gameObject.activeSelf != key) _keycap.gameObject.SetActive(key);
        }
    }

    // Greedy word wrap so multi-word lines don't run off the side (TextMesh has no auto-wrap).
    static string WordWrap(string text, int width)
    {
        if (string.IsNullOrEmpty(text) || width <= 0) return text;
        var words = text.Split(' ');
        var sb = new StringBuilder();
        int lineLen = 0;
        foreach (var w in words)
        {
            if (lineLen > 0 && lineLen + 1 + w.Length > width) { sb.Append('\n'); lineLen = 0; }
            else if (lineLen > 0) { sb.Append(' '); lineLen++; }
            sb.Append(w); lineLen += w.Length;
        }
        return sb.ToString();
    }

    static void SetUnlit(SpriteRenderer sr)
    {
        Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
        if (sh == null) sh = Shader.Find("Sprites/Default");
        if (sh != null) sr.sharedMaterial = new Material(sh);
    }

    // Procedural rounded-rect with a 9-slice border, so SpriteDrawMode.Sliced scales it without distorting corners.
    static Sprite _bubble;
    static Sprite BubbleSprite()
    {
        if (_bubble != null) return _bubble;
        int s = 64, r = 16;
        var tex = new Texture2D(s, s, TextureFormat.RGBA32, false);
        var px = new Color32[s * s];
        for (int y = 0; y < s; y++)
            for (int x = 0; x < s; x++)
            {
                int dx = Mathf.Max(Mathf.Max(r - x, x - (s - 1 - r)), 0);   // two-arg Max: no params array a pixel
                int dy = Mathf.Max(Mathf.Max(r - y, y - (s - 1 - r)), 0);
                bool inside = (dx * dx + dy * dy) <= r * r;
                px[y * s + x] = inside ? new Color32(255, 255, 255, 255) : new Color32(0, 0, 0, 0);
            }
        tex.SetPixels32(px); tex.Apply();
        tex.filterMode = FilterMode.Bilinear;
        _bubble = Sprite.Create(tex, new Rect(0, 0, s, s), new Vector2(0.5f, 0.5f), s,
                                0, SpriteMeshType.FullRect, new Vector4(r, r, r, r));
        return _bubble;
    }
}
