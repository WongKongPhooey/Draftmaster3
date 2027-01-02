using System.Collections.Generic;
using Draftmaster.Controls;
using UnityEngine;

// The Iron Oval widget set for IMGUI, mirroring IronOvalUI (which does the same job for uGUI Canvases).
//
// Several panels in this project are IMGUI on purpose: the spline scenes use the 3D URP renderer, where
// a Canvas needs wiring and a font asset, while OnGUI just works with no prefab and no scene setup. That
// convenience is why they all ended up looking like the Unity default skin. These styles and helpers give
// them the kit's plate, palette and three type roles without giving up the zero-setup part.
//
// Two things IMGUI cannot do natively that the kit needs, both solved here:
//
//  * Scaling. IMGUI draws in raw screen pixels, and a 9-slice drawn from a 12x12 source keeps 1px borders
//    no matter how big the display is. So every kit sprite is point-upscaled once to the current integer
//    Scale (Up()) and the styles' borders are scaled to match. One source pixel then covers Scale screen
//    pixels, exactly as it does on the 640x360 canvas.
//  * Tiling. GUIStyle backgrounds always stretch, and a stretched 8x8 dither is a flat wash. Tile() draws
//    the repeat tiles with DrawTextureWithTexCoords instead, at their authored pixel size.
//
// Type roles follow Docs/IronOvalKit.md: Silkscreen for headings, labels and buttons (8pt cell), VT323
// for dense readouts (16pt), Pixelify Sans for prose (20pt). Sizes are whole multiples of those cells.
public static class PixelGUI
{
    // One GUIContent for measuring text: `style.CalcSize(PixelGUI.TempContent(text))`. `new GUIContent(text)` per
    // measurement was most of the IMGUI HUD's per-frame garbage (profiled 2026-12-17). CalcSize / CalcHeight do not
    // keep the content, and IMGUI runs on the main thread, so one shared instance is safe - but only for measuring:
    // never hand it to a call that stores it.
    static readonly GUIContent _tempContent = new GUIContent();
    public static GUIContent TempContent(string text)
    {
        _tempContent.text = text;
        _tempContent.image = null;
        _tempContent.tooltip = null;
        return _tempContent;
    }

    static PixelUITheme _builtFor;
    static float _builtAtScale;
    static bool _builtHandheld;
    static float _buttonLineH;
    static GUIStyle _display;
    static GUIStyle _window, _focusedWindow, _heading, _headingSmall, _row, _rowSelected, _footer,
                    _cursor, _body, _data, _dataDim, _button, _buttonDisabled, _tab, _tabSelected, _label, _labelDim;
    static Texture2D _flat, _fadeEdges;
    static int _promptFrame = -1;          // prompt stacking, reset per OnGUI event pass
    static EventType _promptEvent = EventType.Ignore;
    static float _promptStack;
    static readonly Dictionary<SpriteScale, Texture2D> _upscaled = new Dictionary<SpriteScale, Texture2D>();
    static readonly Dictionary<Color, Texture2D> _solids = new Dictionary<Color, Texture2D>();
    static readonly HashSet<Sprite> _warnedUnreadable = new HashSet<Sprite>();

    struct SpriteScale : System.IEquatable<SpriteScale>
    {
        public Sprite sprite;
        public float scale;
        public bool Equals(SpriteScale other) => sprite == other.sprite && scale == other.scale;
        public override bool Equals(object o) => o is SpriteScale s && Equals(s);
        public override int GetHashCode() => (sprite == null ? 0 : sprite.GetHashCode()) * 397 ^ scale.GetHashCode();
    }

    public static PixelUITheme Theme => PixelUITheme.Instance;

    // The 640x360 grid the whole UI is authored on. The Canvas half of it says so itself — every kit canvas
    // carries a CanvasScaler with this reference resolution, matching on height — and the IMGUI half has to
    // agree or the two drift apart on the way up.
    public const float DesignHeight = 360f;

    // IMGUI draws in raw screen pixels, unlike the Canvas UI which is authored on the grid above and scaled
    // up. Left unscaled, a 16px row that reads fine on a 720p monitor is tiny on a 4K one. This steps the
    // whole panel up in whole numbers, so glyphs stay on the pixel grid rather than being resampled to a
    // fractional size.
    //
    // Divided by the DESIGN HEIGHT, not by some number of its own. This used to read Screen.height / 540,
    // which is a grid one and a half times the authored one, so every IMGUI panel came out two thirds the
    // size of the Canvas UI around it — and the gap widened with the display, because the two rounded to
    // whole numbers at different rates: at 1080p the canvas ran at 3x against IMGUI's 2x, at 1440p 4x
    // against 2x, at 4K 6x against 4x. The pause menu on a big monitor was the visible end of that.
    // Whole on a desktop and a tablet; a phone may be on a half step (1.5x), so that the UI covers the same share of
    // a 750-line phone as of a 1170-line one (HandheldScale.PhoneHudScale). Type sizes and paddings have to be whole
    // screen pixels: take those from Pt().
    public static float Scale => _scaleOverride > 0 ? _scaleOverride : KitScale;

    // The kit's own scale for this screen, whatever a MustRead scope has it drawing at.
    public static float KitScale
    {
        get
        {
            var t = Theme;
            if (t != null && t.imguiScaleOverride > 0) return t.imguiScaleOverride;
            // From the short side, which is the height on any landscape screen: a phone turned upright for
            // the swing camera (Draftmaster.Controls.DriveOrientation) keeps its panels the same size in the
            // hand, rather than doubling them on a screen half as wide. On a tablet it is also held to a
            // phone's size in the hand (HandheldDpi, Draftmaster.Controls.HandheldScale).
            return Draftmaster.Controls.DriveOrientation.KitScale(Screen.width, Screen.height, DesignHeight, HandheldDpi);
        }
    }

    // While a MustRead scope is open, everything PixelGUI draws - plates, type, keycaps, icons - is drawn at this
    // scale instead of the kit's. 0 = none open.
    static float _scaleOverride;

    // Draw a prompt bigger on a phone or tablet (HandheldType.MustReadScale); on a desktop it changes nothing. Every
    // prompt the player reads while racing or on foot is drawn in one - control hints, the TUTORIAL's plates, Skip the
    // pace lap, the pace-lap / caution box, out of position, the grandstand and the fuel man's prompts. Everything drawn
    // through PixelGUI inside the scope is at the bigger scale:
    //     using (PixelGUI.MustRead()) PixelGUI.Speech(...);
    // `on` false leaves the scale as it is, for a caller that only sometimes wants it.
    public static ScaleScope MustRead(bool on = true) =>
        new ScaleScope(on ? Draftmaster.Controls.HandheldType.MustReadScale(Handheld, KitScale) : _scaleOverride);

    public readonly struct ScaleScope : System.IDisposable
    {
        readonly float _previous;
        public ScaleScope(float scale)
        {
            _previous = _scaleOverride;
            _scaleOverride = scale;
        }
        public void Dispose() => _scaleOverride = _previous;
    }

    // The screen's dots per inch on a phone or tablet, for HandheldScale's tablet cap; 0 anywhere else, which
    // leaves the scale uncapped. Read from UnityEngine.Device so the editor's Device Simulator reports the
    // simulated device's dpi — but only while Handheld says the Simulator is the view being played in, since a
    // Simulator tab left open behind the Game view keeps reporting a phone. Every in-game scale rule (the kit,
    // the HUD canvases on DriveOrientation.CanvasScale, the touch controls) takes its dpi from here so they
    // shrink together. Full-screen menus don't: see HandheldScale.
    //
    // Never 0 on a handheld: Unity reports 0 for an iPhone newer than its own list, and 0 is how the scale rules are
    // told "a desktop". UnknownDpi still sorts phones from tablets by their size in pixels.
    const float UnknownDpi = 326f;
    static int _dpiFrame = -1;
    static float _dpi;
    public static float HandheldDpi
    {
        get
        {
            if (!Handheld) return 0f;
            // Once a frame: every PixelGUI size asks, and on Android the answer is a call into Java.
            if (_dpiFrame != Time.frameCount) { _dpiFrame = Time.frameCount; _dpi = UnityEngine.Device.Screen.dpi; }
            return _dpi > 0f ? _dpi : UnknownDpi;
        }
    }

    // Played on a phone or tablet (or the editor's Device Simulator), where every surface is held to the
    // same two sizes of type — see Draftmaster.Controls.HandheldType. Read at runtime rather than behind
    // #if UNITY_ANDROID so the simulator shows the real sizing, and deliberately blind to the input device:
    // a pad plugged into a phone is still a phone-sized screen.
    //
    // In the editor it is whichever view the game is played in (EditorPlayView): the Simulator tab is the
    // phone and the Game tab the PC, whatever the build target — so the project can stay on Android for Patch
    // And Run. UnityEngine.Device alone can't be trusted there: a Simulator tab left open keeps reporting a
    // phone to the Game view. Everything that asks "is this a phone?" asks here, so the touch controls, the
    // type sizes and the prompts can never disagree about it.
    public static bool Handheld
    {
        get
        {
#if UNITY_EDITOR
            return EditorPlayView.SimulatorShowing;
#else
            var p = Application.platform;
            return p == RuntimePlatform.Android || p == RuntimePlatform.IPhonePlayer;
#endif
        }
    }

    // Scales a pixel measurement authored at 1x.
    public static float Px(float baseline) => baseline * Scale;

    // The same as a whole number of screen pixels, for font sizes, paddings and fixed widths.
    public static int Pt(float baseline) => Mathf.RoundToInt(baseline * Scale);

    // A 9-slice border: rounded up, so on a half step it still takes in the last of the frame's pixels (see Up).
    static int BorderPx(int baseline) => Mathf.CeilToInt(baseline * Scale);

    // Rounds a measurement UP to a whole UI pixel. Sizes taken from measured text come back fractional
    // (a two-letter Silkscreen label is 36.01 wide at 3x, not 36), and a plate sized off one lands its
    // frame between screen pixels, where the border smears and the content inside it looks like it has
    // burst the edge. Anything that becomes a box's width or height goes through this first.
    public static float SnapUp(float pixels)
    {
        float s = Scale;
        return Mathf.Ceil(Mathf.Ceil(pixels / s) * s);
    }

    // One line of label/heading text at the current face and scale, plus its leading — the height a row
    // of text actually needs. Panels lay their rows out with this rather than a literal, so swapping the
    // theme onto a face drawn on a bigger cell (Silkscreen 8 -> VT323 16) pushes rows apart instead of
    // drawing them over each other.
    public static float LineH { get { Ensure(); return _label.fontSize + Px(2f); } }

    // The same for the fixed-advance data face, which is what rows, columns and readouts are set in.
    public static float DataLineH { get { Ensure(); return _data.fontSize + Px(2f); } }

    // The height of a Button or Tab. Pass the height the panel was laid out with; the caption is the
    // dialogue/quest face (see Ensure), so the plate grows to fit one line of it with the button's own
    // padding above and below whenever the height asked for is shorter than that.
    public static float ButtonH(float desktopPx)
    {
        Ensure();
        return HandheldType.ButtonHeight(true, desktopPx, _buttonLineH, _button.padding.top, Scale);
    }

    // The kit's standard menu button: one line of caption plus its plate padding, with MenuButtonPad more
    // above and below so a stack of them doesn't read cramped — UIButton.KitPx on a desktop. Panels with a
    // column of buttons use this rather than their own number, so every menu's buttons come out the same height.
    public const float MenuButtonPad = 2f;
    public static float MenuButtonH => ButtonH(0f) + Px(MenuButtonPad * 2f);

    // ---- palette ------------------------------------------------------------------------------------
    // Shortcuts, so a panel does not have to null-check the theme on every colour it draws.
    public static Color Text => Theme != null ? Theme.text : Color.white;
    public static Color TextDim => Theme != null ? Theme.textDim : new Color(0.73f, 0.68f, 0.60f);
    public static Color TextDisabled => Theme != null ? Theme.textDisabled : new Color(0.43f, 0.46f, 0.56f);
    public static Color Gold => Theme != null ? Theme.gold : new Color(0.91f, 0.69f, 0.24f);
    public static Color Danger => Theme != null ? Theme.danger : new Color(0.77f, 0.27f, 0.18f);
    public static Color Info => Theme != null ? Theme.info : new Color(0.35f, 0.60f, 0.84f);
    public static Color Confirm => Theme != null ? Theme.confirm : new Color(0.44f, 0.66f, 0.35f);
    public static Color Plate => Theme != null ? Theme.plate : new Color(0.09f, 0.13f, 0.21f);
    public static Color PlateDeep => Theme != null ? Theme.plateDeep : new Color(0.07f, 0.08f, 0.11f);
    public static Color PlateLight => Theme != null ? Theme.plateLight : new Color(0.17f, 0.19f, 0.27f);
    public static Color Ink => Theme != null ? Theme.ink : new Color(0.02f, 0.02f, 0.04f);
    public static Color ScreenBase => Theme != null ? Theme.screenBase : new Color(0.04f, 0.04f, 0.06f);

    // ---- styles -------------------------------------------------------------------------------------
    // The 9-sliced window plate, for GUI.Box and GUILayout areas. Panel() is the richer version: it adds
    // the dithered interior, which a GUIStyle background cannot tile.
    public static GUIStyle Window { get { Ensure(); return _window; } }
    // Fixedsys, gold, one 16pt cell — section headers. Fixedsys rather than Silkscreen because Silkscreen has
    // no lower case, and headings are Title Case (Docs/Type-Scale.md, "Letter case").
    public static GUIStyle Heading { get { Ensure(); return _heading; } }
    // Silkscreen at its native 8pt — the small label over a readout. The one tier still in Silkscreen: no face
    // with lower case draws cleanly at 8, so it reads as small caps.
    public static GUIStyle HeadingSmall { get { Ensure(); return _headingSmall; } }
    // VT323 list row, dim until selected.
    public static GUIStyle Row { get { Ensure(); return _row; } }
    public static GUIStyle RowSelected { get { Ensure(); return _rowSelected; } }
    public static GUIStyle Footer { get { Ensure(); return _footer; } }
    public static GUIStyle Cursor { get { Ensure(); return _cursor; } }
    // Pixelify Sans prose, for dialogue and quest copy.
    public static GUIStyle Body { get { Ensure(); return _body; } }
    // VT323 columns: timing, running order, telemetry.
    public static GUIStyle Data { get { Ensure(); return _data; } }
    // Big numerals: the HUD's position and speed. Pixelify at 40 — on its 20px grid, so it stays hard.
    public static GUIStyle Display { get { Ensure(); return _display; } }
    public static GUIStyle DataDim { get { Ensure(); return _dataDim; } }
    // Silkscreen caption that is not a row in a list.
    public static GUIStyle Label { get { Ensure(); return _label; } }
    public static GUIStyle LabelDim { get { Ensure(); return _labelDim; } }
    // The red confirm plate and the flat nav tab.
    public static GUIStyle ButtonStyle { get { Ensure(); return _button; } }
    public static GUIStyle TabStyle { get { Ensure(); return _tab; } }
    public static GUIStyle TabSelectedStyle { get { Ensure(); return _tabSelected; } }

    // A 1x1 white texture, for tint fills (selection bands, dimmers).
    public static Texture2D Flat
    {
        get
        {
            if (_flat == null)
            {
                _flat = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
                _flat.SetPixel(0, 0, Color.white);
                _flat.Apply();
            }
            return _flat;
        }
    }

    // A white strip that fades out to nothing at its left and right ends, for the plate under something that is only
    // read, not pressed: with no edges it doesn't pass for a button. The fades are FadeEdgePx of its FadeEdgesWidth
    // texels each, a quarter of the strip when it is stretched whole.
    public const int FadeEdgesWidth = 64, FadeEdgePx = 16;
    public static Texture2D FadeEdges
    {
        get
        {
            if (_fadeEdges != null) return _fadeEdges;
            _fadeEdges = new Texture2D(FadeEdgesWidth, 1, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.HideAndDontSave,
            };
            for (int x = 0; x < FadeEdgesWidth; x++)
            {
                float fromEnd = Mathf.Min(x, FadeEdgesWidth - 1 - x) + 0.5f;
                _fadeEdges.SetPixel(x, 0, new Color(1f, 1f, 1f, Mathf.SmoothStep(0f, 1f, fromEnd / FadeEdgePx)));
            }
            _fadeEdges.Apply();
            return _fadeEdges;
        }
    }

    static void Ensure()
    {
        var t = Theme;
        float scale = Scale;
        bool handheld = Handheld;
        if (_window != null && _builtFor == t && _builtAtScale == scale && _builtHandheld == handheld) return;

        // A MustRead plate drawn over the HUD flips the scale back and forth every GUI pass: keep each scale's
        // styles and swap them in, rather than building twenty GUIStyles on every flip.
        if (_window != null && (!_styleSets.TryGetValue(_builtAtScale, out var was)
                                || was.window != _window || was.focusedWindow != _focusedWindow))
            _styleSets[_builtAtScale] = Capture();
        if (_styleSets.TryGetValue(scale, out var kept) && kept.theme == t && kept.handheld == handheld)
        {
            Restore(kept);
            _builtFor = t;
            _builtAtScale = scale;
            _builtHandheld = handheld;
            return;
        }

        _builtFor = t;
        _builtAtScale = scale;
        _builtHandheld = handheld;
        _focusedWindow = null;

        // Faces fall back to the one guaranteed IMGUI font, so a half-configured theme still reads.
        Font display = t != null && t.imguiDisplayFont != null ? t.imguiDisplayFont : (t != null ? t.imguiFont : null);
        Font data = t != null ? t.imguiFont : null;
        Font prose = t != null && t.imguiBodyFont != null ? t.imguiBodyFont : data;

        // Sizes follow the FACE, not the role — a bitmap face resampled off its own cell loses its
        // stems. Silkscreen is drawn on an 8pt cell, VT323 on 16, Pixelify Sans on 20, so each style
        // asks its face which cell it wants. With the theme on one typeface throughout (VT323) this
        // collapses to 16 for text and 32 for headings.
        int labelPt = Pt(CellOf(display, 8));
        int vt = Pt(16);
        // Headings are the type scale's Heading size (16) in the data face, on its own cell.
        int headingPt = Pt(Mathf.Max(1, Mathf.RoundToInt(16f / CellOf(data, 16))) * CellOf(data, 16));
        int prosePt = Pt(CellOf(prose, 20));

        _window = new GUIStyle();
        var frame = t != null ? t.frameCream : null;
        if (frame != null)
        {
            _window.normal.background = Up(frame);
            // Must match the sprite's authored 9-slice border (4px), scaled with the art.
            _window.border = new RectOffset(BorderPx(4), BorderPx(4), BorderPx(4), BorderPx(4));
        }
        _window.padding = new RectOffset(Pt(12), Pt(12), Pt(10), Pt(10));

        _heading = Style(data, headingPt, Gold, TextAnchor.UpperLeft, wordWrap: true, rich: true);
        _headingSmall = Style(display, labelPt, Gold, TextAnchor.UpperLeft, rich: true);
        _label = Style(display, labelPt, Text, TextAnchor.MiddleLeft, rich: true);
        _labelDim = Style(display, labelPt, TextDim, TextAnchor.MiddleLeft, rich: true);

        _row = Style(data, vt, TextDim, TextAnchor.MiddleLeft, rich: true);
        _row.hover.textColor = Text;
        _rowSelected = new GUIStyle(_row);
        _rowSelected.normal.textColor = Text;
        _rowSelected.hover.textColor = Text;

        _data = Style(data, vt, Text, TextAnchor.MiddleLeft, rich: true);
        _dataDim = Style(data, vt, TextDim, TextAnchor.MiddleLeft, rich: true);
        _body = Style(prose, prosePt, Text, TextAnchor.UpperLeft, wordWrap: true, rich: true);
        _display = Style(prose, prosePt * 2, Text, TextAnchor.UpperLeft);
        _footer = Style(display, labelPt, TextDisabled, TextAnchor.MiddleLeft);
        _cursor = Style(display, labelPt, Gold, TextAnchor.MiddleCenter);

        // The confirm plate. Its highlight and shade are baked into the sprite, so there is no second
        // drawing for hover or press — the kit asks for the pressed state to come from a 2px offset,
        // which Button() below applies to the label.
        // Buttons and tabs are set in the data face at one cell (Fixedsys 16) — the same face and size as the
        // dialogue and quest descriptions, and one with lower case for the Title Case captions. This was the
        // phone's caption first (the 8pt display face is too small to read in the hand); desktop took it too
        // when the game moved off all caps. ButtonH() sizes the plate around it.
        Font buttonFace = data;
        int buttonPt = vt;

        _button = Style(buttonFace, buttonPt, Text, TextAnchor.MiddleCenter);
        var plate = t != null ? t.buttonRed : null;
        if (plate != null)
        {
            var tex = Up(plate);
            _button.normal.background = tex;
            _button.hover.background = tex;
            _button.active.background = tex;
            _button.focused.background = tex;
            _button.onNormal.background = tex;
            _button.border = new RectOffset(BorderPx(3), BorderPx(3), BorderPx(3), BorderPx(3));
        }
        // 2px above and below the caption: Fixedsys's own line already carries its leading.
        _button.padding = new RectOffset(Pt(6), Pt(6), Pt(2), Pt(2));
        _buttonDisabled = Style(buttonFace, buttonPt, TextDisabled, TextAnchor.MiddleCenter);

        // Flat nav tab: solid plate, no 9-slice — Tab() draws the plate and its hard shadow itself.
        _tab = Style(buttonFace, buttonPt, TextDim, TextAnchor.MiddleCenter);
        _tabSelected = Style(buttonFace, buttonPt, Text, TextAnchor.MiddleCenter);

        // Measured, not fontSize: clipped IMGUI text drops any line that does not fit its rect whole, and a
        // line needs ~1.28x its font size.
        _buttonLineH = Mathf.Ceil(_tab.CalcSize(PixelGUI.TempContent("Ag")).y);
    }

    // One scale's worth of built styles, kept by Ensure.
    sealed class StyleSet
    {
        public PixelUITheme theme;
        public bool handheld;
        public float buttonLineH;
        public GUIStyle display, window, focusedWindow, heading, headingSmall, row, rowSelected, footer, cursor,
                        body, data, dataDim, button, buttonDisabled, tab, tabSelected, label, labelDim;
    }

    static readonly Dictionary<float, StyleSet> _styleSets = new Dictionary<float, StyleSet>();

    static StyleSet Capture() => new StyleSet
    {
        theme = _builtFor, handheld = _builtHandheld, buttonLineH = _buttonLineH,
        display = _display, window = _window, focusedWindow = _focusedWindow, heading = _heading,
        headingSmall = _headingSmall, row = _row, rowSelected = _rowSelected, footer = _footer, cursor = _cursor,
        body = _body, data = _data, dataDim = _dataDim, button = _button, buttonDisabled = _buttonDisabled,
        tab = _tab, tabSelected = _tabSelected, label = _label, labelDim = _labelDim,
    };

    static void Restore(StyleSet s)
    {
        _buttonLineH = s.buttonLineH;
        _display = s.display; _window = s.window; _focusedWindow = s.focusedWindow; _heading = s.heading;
        _headingSmall = s.headingSmall; _row = s.row; _rowSelected = s.rowSelected; _footer = s.footer;
        _cursor = s.cursor; _body = s.body; _data = s.data; _dataDim = s.dataDim; _button = s.button;
        _buttonDisabled = s.buttonDisabled; _tab = s.tab; _tabSelected = s.tabSelected; _label = s.label;
        _labelDim = s.labelDim;
    }

    // The pixel cell a bitmap face is drawn for, exposed so a panel that wants a *smaller* face than the
    // kit's default — the phone, which is a screen drawn inside the screen — can still land on a whole
    // multiple of the cell rather than resampling the face down to a fractional size.
    public static int FontCell(Font font, int fallback = 16) => CellOf(font, fallback);

    // The pixel cell a bitmap face is drawn for. Sizes must be whole multiples of it or the glyphs
    // are resampled and go soft — the one thing this whole UI exists to avoid.
    static int CellOf(Font font, int fallback)
    {
        if (font == null) return fallback;
        string n = font.name;
        if (n.IndexOf("VT323", System.StringComparison.OrdinalIgnoreCase) >= 0) return 16;
        if (n.IndexOf("Silkscreen", System.StringComparison.OrdinalIgnoreCase) >= 0) return 8;
        if (n.IndexOf("Pixelify", System.StringComparison.OrdinalIgnoreCase) >= 0) return 20;
        if (n.IndexOf("monogram", System.StringComparison.OrdinalIgnoreCase) >= 0) return 16;
        return fallback;
    }

    static GUIStyle Style(Font font, int size, Color colour, TextAnchor anchor,
                          bool wordWrap = false, bool rich = false)
    {
        var style = new GUIStyle
        {
            font = font,
            fontSize = size,
            alignment = anchor,
            wordWrap = wordWrap,
            richText = rich,
        };
        style.normal.textColor = colour;
        style.hover.textColor = colour;
        style.active.textColor = colour;
        style.focused.textColor = colour;
        style.onNormal.textColor = colour;
        style.onHover.textColor = colour;
        style.onActive.textColor = colour;
        return style;
    }

    // ---- art ----------------------------------------------------------------------------------------

    // Point-upscales a kit sprite to the current Scale, so a 12x12 frame drawn on a 1080p screen has 2px
    // borders rather than 1px hairlines. Cached per sprite and scale — the copies are tiny (a 16x16 tile
    // at 4x is 64x64) and are rebuilt only when the display scale changes.
    public static Texture2D Up(Sprite sprite)
    {
        if (sprite == null) return null;
        float scale = Scale;
        var key = new SpriteScale { sprite = sprite, scale = scale };
        if (_upscaled.TryGetValue(key, out var cached) && cached != null) return cached;

        var src = sprite.texture;
        if (src == null) return null;
        var r = sprite.textureRect;
        int w = Mathf.RoundToInt(r.width), h = Mathf.RoundToInt(r.height);
        if (w <= 0 || h <= 0) return null;

        Color[] pixels;
        try
        {
            pixels = src.GetPixels(Mathf.RoundToInt(r.x), Mathf.RoundToInt(r.y), w, h);
        }
        catch (System.Exception)
        {
            // Not readable: GetPixels needs Read/Write on the importer, which IronOvalKitSetup sets for the
            // kit but a texture swapped in by hand may not have. Falling back to the unscaled source keeps
            // the panel drawing (thin borders, but drawing) instead of throwing every frame out of OnGUI.
            if (_warnedUnreadable.Add(sprite))
                Debug.LogWarning($"[PixelGUI] '{src.name}' is not Read/Write enabled, so it cannot be scaled " +
                                 "to the display. Run Draftmaster > Art > Set Up Iron Oval Kit.");
            _upscaled[key] = src;
            return src;
        }

        // On a half step (1.5x) the source pixels come out alternately 2 and 1 wide: uneven, but still hard-edged.
        int sw = Mathf.RoundToInt(w * scale), sh = Mathf.RoundToInt(h * scale);
        var tex = new Texture2D(sw, sh, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = src.wrapMode,
            hideFlags = HideFlags.HideAndDontSave,
        };
        var scaled = new Color[sw * sh];
        for (int y = 0; y < sh; y++)
            for (int x = 0; x < sw; x++)
                scaled[y * sw + x] = pixels[Mathf.Min(h - 1, (int)(y / scale)) * w + Mathf.Min(w - 1, (int)(x / scale))];
        tex.SetPixels(scaled);
        tex.Apply();

        _upscaled[key] = tex;
        return tex;
    }

    // A 1x1 texture in a flat colour, for the IMGUI styles that need a background image rather than a
    // draw call — sliders, scroll bars, selection bands. Cached per colour.
    public static Texture2D Solid(Color colour)
    {
        if (_solids.TryGetValue(colour, out var cached) && cached != null) return cached;
        var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            hideFlags = HideFlags.HideAndDontSave,
        };
        tex.SetPixel(0, 0, colour);
        tex.Apply();
        _solids[colour] = tex;
        return tex;
    }

    // A line with letter spacing, `trackPx` kit pixels between characters. IMGUI has no tracking of its own,
    // so the line is set a character at a time. The design's small Silkscreen captions are all tracked
    // (2px for labels, 1px for footnotes).
    public static void LabelTracked(Rect r, string text, GUIStyle style, float trackPx)
    {
        if (string.IsNullOrEmpty(text)) return;
        float x = r.x, track = Px(trackPx);
        for (int i = 0; i < text.Length; i++)
        {
            var c = new GUIContent(text[i].ToString());
            float w = style.CalcSize(c).x;
            GUI.Label(new Rect(x, r.y, w + track, r.height), c, style);
            x += w + track;
        }
    }

    // How wide LabelTracked draws a line.
    public static float TrackedWidth(string text, GUIStyle style, float trackPx)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        float w = 0f;
        for (int i = 0; i < text.Length; i++) w += style.CalcSize(PixelGUI.TempContent(text[i].ToString())).x;
        return w + Px(trackPx) * (text.Length - 1);
    }

    // Fills a rect with a flat tint. Used for selection bands, which read better over the plate than a
    // second sprite would.
    public static void Fill(Rect r, Color c)
    {
        var prev = GUI.color;
        GUI.color = c;
        GUI.DrawTexture(r, Flat);
        GUI.color = prev;
    }

    // Fill, with the left and right quarters fading out to nothing (FadeEdges).
    public static void FillFaded(Rect r, Color c)
    {
        var prev = GUI.color;
        GUI.color = c;
        GUI.DrawTexture(r, FadeEdges);
        GUI.color = prev;
    }

    // Repeats a kit tile at its authored pixel size (times Scale) across the rect. Never stretched: the
    // dither, the hatch and the scanline all depend on their pixel period.
    public static void Tile(Rect r, Sprite sprite, Color? tint = null)
    {
        var tex = Up(sprite);
        if (tex == null)
        {
            Fill(r, tint ?? Plate);
            return;
        }
        var prev = GUI.color;
        if (tint.HasValue) GUI.color = tint.Value;
        GUI.DrawTextureWithTexCoords(r, tex, new Rect(0f, 0f, r.width / tex.width, r.height / tex.height));
        GUI.color = prev;
    }

    // One kit sprite drawn once, filling the rect. For the cell sheet and the cursor, which are sub-rects
    // of a larger texture.
    public static void DrawSprite(Rect r, Sprite sprite, Color? tint = null)
    {
        var tex = Up(sprite);
        if (tex == null) return;
        var prev = GUI.color;
        if (tint.HasValue) GUI.color = tint.Value;
        GUI.DrawTexture(r, tex);
        GUI.color = prev;
    }

    // ---- surfaces -----------------------------------------------------------------------------------

    // A window: 9-sliced frame with the dithered interior tiled inside it. `focused` swaps the cream
    // frame for the gold one, which is how the kit shows focus.
    public static void Panel(Rect r, bool focused = false)
    {
        var t = Theme;
        float scale = Scale;
        var frame = t == null ? null : (focused ? t.frameGold : t.frameCream);
        if (frame == null)
        {
            Fill(r, Plate);
            return;
        }

        // The frame's own centre is the plate colour, so it is drawn first and the dither goes over the
        // area inside the border. Both are opaque, so there is no double-darkening.
        var style = focused ? FocusedWindow() : Window;
        // GUIStyle.Draw throws on anything but a repaint, and an exception here aborts the rest of OnGUI -
        // which means the panel paints but no control below it is ever created on the mouse events, so every
        // button on the screen is dead. Repaint-only, and the frame is the only thing that needs the guard:
        // GUI.DrawTexture (Fill/Tile) already no-ops off-repaint.
        if (Event.current == null || Event.current.type == EventType.Repaint)
            style.Draw(r, GUIContent.none, false, false, false, false);

        float inset = 4f * scale;
        var inner = new Rect(r.x + inset, r.y + inset, r.width - inset * 2f, r.height - inset * 2f);
        if (inner.width > 0f && inner.height > 0f && t.panelFill != null) Tile(inner, t.panelFill);
    }

    // The key that closes this panel, on a tab poking out of its top-left corner like the divider in a
    // filofax. Every in-race panel is toggled by a function key and none of them said which, so a player
    // who opened one had to guess their way back out of it.
    //
    // Out of the TOP-LEFT rather than the top-right: the right-hand corner is where a panel's own readout
    // usually ends up (the tyre board's temperatures, the timing plate's best lap), and the left is dead
    // space under every heading in the kit. The tab overlaps the frame by a pixel so it reads as part of
    // the panel rather than a label floating beside it, and it tucks inside the panel when there is no
    // room above — a panel at the top of the screen would otherwise hang its tab off the edge.
    //
    // Pass the key the way the player would say it: "F6", "ESC", "C". `pad` is the button that does the same
    // job on a pad; while the pad is the device in use the tab carries that button's icon instead.
    //
    // A phone has no F-keys, so on touch the tab is a close: it reads X and returns true when tapped, and
    // the caller hides the panel. Otherwise a panel something else opened (the crew chief's timing board)
    // stayed on screen with nothing a thumb could do about it.
    public static bool KeyTab(Rect panel, string key, PadButton pad = PadButton.None)
    {
        bool touch = InputGlyphs.UsingTouch;
        if (touch) key = "X";
        var icon = !touch && pad != PadButton.None && InputGlyphs.UsingGamepad ? InputGlyphs.Icon(pad) : null;
        if (icon == null && string.IsNullOrEmpty(key)) return false;
        Ensure();

        var content = new GUIContent((key ?? "").ToUpperInvariant());
        float h = _labelDim.fontSize + Px(4f);
        float iconSize = Mathf.Min(Px(IconPx), h);
        float w = icon != null ? iconSize + Px(4f) : Mathf.Ceil(_labelDim.CalcSize(content).x) + Px(8f);
        float x = panel.x + Px(6f);
        float y = panel.y - h + Px(1f);          // overlapping the frame's top edge by one scaled pixel

        // No room above: sit the tab inside the panel's top-left instead of off the top of the screen.
        if (y < 0f) y = panel.y + Px(1f);

        var r = new Rect(Mathf.Round(x), Mathf.Round(y), Mathf.Round(w), Mathf.Round(h));
        float b = Px(1f);
        Fill(new Rect(r.x - b, r.y - b, r.width + b * 2f, r.height + b * 2f), Ink);
        Fill(r, PlateLight);

        if (icon != null)
        {
            DrawSprite(new Rect(Mathf.Round(r.x + (r.width - iconSize) * 0.5f),
                                Mathf.Round(r.y + (r.height - iconSize) * 0.5f), iconSize, iconSize), icon);
            return false;
        }

        var prevAlign = _labelDim.alignment;
        var prevColour = _labelDim.normal.textColor;
        _labelDim.alignment = TextAnchor.MiddleCenter;
        _labelDim.normal.textColor = Gold;
        GUI.Label(r, content, _labelDim);
        _labelDim.normal.textColor = prevColour;
        _labelDim.alignment = prevAlign;

        // The tab is a few scaled pixels across; the hit area is padded so a fingertip finds it.
        if (!touch) return false;
        float slop = Px(6f);
        return TouchTaps.Button(new Rect(r.x - slop, r.y - slop, r.width + slop * 2f, r.height + slop * 2f),
                                GUIContent.none, GUIStyle.none);
    }

    // A prompt for the button that does the thing in front of you, sat at the bottom of the screen: the
    // keycap, then the line. Same furniture as every other panel in the kit — gold frame, dithered plate —
    // because a prompt drawn in a plainer style than the HUD around it reads as debug text rather than as
    // part of the game.
    //
    // Sized to the text and drawn at the kit's own scale, so it grows with the rest of the UI instead of
    // staying a small grey strip while everything else is twice the size.
    //
    // Returns the rect it drew into, for anything that wants to stack something above it.
    // Where every on-screen prompt sits: one strip above the bottom edge, whatever is prompting. Control
    // hints, the seat in the grandstand and anything else that teaches a button all come through here, so
    // they are the same box in the same place rather than each screen inventing its own.
    public const float PromptBottomMargin = 12f;

    // Pass as `bottomMargin` to put a prompt or speech plate in the middle of the screen instead of the bottom
    // strip: for a prompt the player must not miss (the TUTORIAL race's). Centred across, and a little above the
    // middle down, so a plate up while the race runs sits over the road ahead rather than on the player's car.
    public const float Centre = -1f;
    // Where a centred plate's middle sits, as a share of the screen height from the top.
    const float CentreHeight = 0.4f;

    static float _centreStack;

    // Where a prompt-strip plate of this size goes. Two up at once (a control hint while the grandstand seat is
    // still telling you how to leave) stack instead of drawing on top of each other: upwards from the bottom
    // strip, downwards from a centred one. The stacks are cleared per event pass, not per frame: OnGUI runs
    // Layout and Repaint separately and both draw every prompt.
    // Widest a mid-screen prompt plate grows (kit px) before its line wraps.
    const float CentrePromptMaxW = 360f;

    static Rect PromptRect(float w, float h, float bottomMargin)
    {
        var ev = Event.current != null ? Event.current.type : EventType.Ignore;
        if (Time.frameCount != _promptFrame || ev != _promptEvent)
        {
            _promptFrame = Time.frameCount;
            _promptEvent = ev;
            _promptStack = 0f;
            _centreStack = 0f;
        }

        float x = Mathf.Round((Screen.width - w) * 0.5f);
        if (bottomMargin < 0f)
        {
            // Held on screen: a tall plate (a question with its answer cards, at MustRead's size on a short phone)
            // slides up off the middle rather than running off the bottom.
            float margin = Px(8f);
            float top = Mathf.Clamp(Screen.height * CentreHeight - h * 0.5f + _centreStack,
                                    margin, Mathf.Max(margin, Screen.height - h - margin));
            _centreStack += h + Px(4f);
            return new Rect(x, Mathf.Round(top), w, h);
        }
        float foot = Screen.height - Px(bottomMargin);
        // Over the headset, TV and team swap buttons where they stand along the foot of a landscape phone: one tap
        // must not land on both.
        float clear = Px(6f);
        var buttons = IronOvalRaceHUD.FootButtonsTop(x - clear, x + w + clear);
        if (buttons.HasValue) foot = Mathf.Min(foot, buttons.Value - clear);
        var box = new Rect(x, Mathf.Round(foot - h - _promptStack), w, h);
        _promptStack += h + Px(4f);
        return box;
    }

    // Button icons are 16x16 Kenney tiles, drawn pixel for pixel at the kit's scale.
    const float IconPx = 16f;

    // The gold-framed prompt and speech plates' padding (kit px). PlateMarginPx is what PanelContent takes off inside
    // the frame's 4 px border, so the content sits PlateInsetPx in from the plate's edge - 3 px of blue between the
    // gold line and the text. It was 4 (8 in from the edge), which with the line's own leading read as a fat empty
    // border round a one-line prompt. PromptSlackPx is spare width past a measured line, so a rounding difference
    // never wraps it; it was 8, all of it showing as extra blue down the right-hand side.
    const float PlateMarginPx = 2f;
    const float PlateInsetPx = 4f + PlateMarginPx;
    const float PromptSlackPx = 2f;

    static readonly List<Sprite> _promptIcons = new List<Sprite>();

    public static Rect Prompt(string key, string text, float bottomMargin = PromptBottomMargin)
        => Prompt(key, text, null, bottomMargin);

    // The prompt for a shortcut with a keyboard key and a pad button: the keycap while the player is on the
    // keyboard, the button's icon while they are on a pad.
    public static Rect Prompt(string key, PadButton pad, string text, float bottomMargin = PromptBottomMargin)
    {
        _promptIcons.Clear();
        if (pad != PadButton.None && InputGlyphs.UsingGamepad)
        {
            var icon = InputGlyphs.Icon(pad);
            if (icon != null) _promptIcons.Add(icon);
            else key = InputGlyphs.PadName(pad);
        }
        return Prompt(key, text, _promptIcons, bottomMargin);
    }

    // `icons`, when there are any, are drawn in place of the keycap — one or more pad buttons side by side.
    public static Rect Prompt(string key, string text, IList<Sprite> icons, float bottomMargin = PromptBottomMargin)
        => Prompt(key, text, icons, null, bottomMargin);

    // The same prompt as a button. A prompt that says "press E to get in the car" is a button with the key
    // printed on it, and on a touch screen — where there is no E — it has to be one: tapping it does what the
    // key does. `touchIcon` is the picture drawn in the keycap's place on a touch screen; the keycap stays on
    // a keyboard and the pad's button icon on a pad. True on the frame it is pressed.
    //
    // `maxWidth` (screen px, 0 for none) narrows the plate further than the screen does, the line wrapping to fit:
    // a caller that has to keep the plate out of something's way (FormationSkip, between a phone's touch controls).
    public static bool PromptButton(string key, string text, IList<Sprite> icons, ActionIcon touchIcon,
                                    float bottomMargin = PromptBottomMargin, float maxWidth = 0f)
    {
        var box = Prompt(key, text, icons, touchIcon, bottomMargin, maxWidth);
        return box.width > 0f && TouchTaps.Button(box, GUIContent.none, GUIStyle.none);
    }

    // The size (screen px) PromptButton would draw this plate at, measured without drawing it - at the scale in force,
    // so measure inside the same MustRead scope the prompt is drawn in. Zero for no text.
    public static Vector2 PromptButtonSize(string key, string text, IList<Sprite> icons, ActionIcon touchIcon,
                                           float maxWidth = 0f)
    {
        if (!MeasurePrompt(key, text, icons, touchIcon, PromptBottomMargin, maxWidth, out var m)) return Vector2.zero;
        return new Vector2(m.w, m.h);
    }

    // The plate width (screen px) that holds this prompt's line without breaking it, whatever the screen's own width.
    public static float PromptButtonOneLineWidth(string key, string text, IList<Sprite> icons, ActionIcon touchIcon)
    {
        if (!MeasurePrompt(key, text, icons, touchIcon, PromptBottomMargin, 0f, out var m)) return 0f;
        return Mathf.Ceil(m.chrome + Mathf.Ceil(Body.CalcSize(PixelGUI.TempContent(text)).x));
    }

    // The plate width (screen px) at which this prompt's line breaks over two lines as evenly as its words allow:
    // pass it as PromptButton's maxWidth to squeeze a prompt into a narrower column (a phone held upright). Zero for
    // no text; a single word can't break, so it is the one-line width.
    public static float PromptButtonTwoLineWidth(string key, string text, IList<Sprite> icons, ActionIcon touchIcon)
    {
        if (!MeasurePrompt(key, text, icons, touchIcon, PromptBottomMargin, 0f, out var m)) return 0f;
        var body = Body;
        float line = Draftmaster.Controls.TouchPromptPlace.TwoLineWidth(text, s => body.CalcSize(PixelGUI.TempContent(s)).x);
        // A space's width of slack, so the wrap never pushes the break's last word down for the space after it.
        line = Mathf.Ceil(line + body.CalcSize(PixelGUI.TempContent(" ")).x);
        return Mathf.Min(m.w, m.chrome - Px(PromptSlackPx) + line);
    }

    // A prompt plate's measurements: what stands in the keycap's place, the line beside it, and the plate round both.
    struct PromptMetrics
    {
        public bool pictures, drawn;
        public string key;
        public float iconSize, iconGap, capW, capH, gap, inset, chrome, w, h;
    }

    static bool MeasurePrompt(string key, string text, IList<Sprite> icons, ActionIcon? touchIcon, float bottomMargin,
                              float maxWidth, out PromptMetrics m)
    {
        m = default;
        if (string.IsNullOrEmpty(text)) return false;
        Ensure();

        m.pictures = icons != null && icons.Count > 0;
        if (m.pictures) key = null;
        m.drawn = !m.pictures && touchIcon.HasValue && InputGlyphs.UsingTouch;
        if (m.drawn) key = null;
        m.key = key;
        var keyContent = new GUIContent((key ?? "").ToUpperInvariant());
        var body = Body;

        m.iconSize = Px(IconPx); m.iconGap = Px(2f);
        m.capW = m.pictures ? icons.Count * m.iconSize + (icons.Count - 1) * m.iconGap
               : m.drawn ? m.iconSize
               : string.IsNullOrEmpty(key) ? 0f : Mathf.Ceil(_label.CalcSize(keyContent).x) + Px(10f);
        m.capH = m.pictures || m.drawn ? m.iconSize : _label.fontSize + Px(6f);
        float textW = Mathf.Ceil(body.CalcSize(PixelGUI.TempContent(text)).x);
        m.gap = m.capW > 0f ? Px(8f) : 0f;

        m.inset = Px(PlateInsetPx);
        m.chrome = m.capW + m.gap + m.inset * 2f + Px(PromptSlackPx);
        float w = Mathf.Min(m.chrome + textW, Screen.width - Px(16f));
        // A mid-screen prompt (the tutorial's) keeps to a readable column: a long line wraps rather than stretching
        // the plate into a strip across the screen.
        if (bottomMargin < 0f) w = Mathf.Min(w, Px(CentrePromptMaxW));
        // The caller's own cap, never so narrow the keycap has no line beside it.
        if (maxWidth > 0f) w = Mathf.Min(w, Mathf.Max(maxWidth, m.chrome + Px(16f)));
        m.w = Mathf.Ceil(w);
        // A line too long for the screen (a phone held upright, or a MustRead plate's bigger type) wraps onto
        // more lines - Body wraps - and the plate grows to hold them, rather than the text spilling off it.
        // lineW is the width the line is drawn in below: the plate's content (PanelContent's inset) less the keycap.
        float lineW = m.w - m.inset * 2f - m.capW - m.gap;
        bool wraps = textW > lineW;
        float textH = wraps ? Mathf.Ceil(body.CalcHeight(PixelGUI.TempContent(text), lineW)) : body.fontSize + Px(4f);
        float rowH = Mathf.Max(m.capH, textH);
        m.h = rowH + m.inset * 2f;
        return true;
    }

    static Rect Prompt(string key, string text, IList<Sprite> icons, ActionIcon? touchIcon, float bottomMargin,
                       float maxWidth = 0f)
    {
        if (!MeasurePrompt(key, text, icons, touchIcon, bottomMargin, maxWidth, out var m)) return default;
        key = m.key;
        bool pictures = m.pictures, drawn = m.drawn;
        var keyContent = new GUIContent((key ?? "").ToUpperInvariant());
        var body = Body;
        float iconSize = m.iconSize, iconGap = m.iconGap, capW = m.capW, capH = m.capH, gap = m.gap;

        var box = PromptRect(m.w, m.h, bottomMargin);

        Panel(box, focused: true);
        var c = PanelContent(box, PlateMarginPx);

        float x = c.x;
        if (pictures)
        {
            float iy = Mathf.Round(c.y + (c.height - iconSize) * 0.5f);
            for (int i = 0; i < icons.Count; i++)
                DrawSprite(new Rect(Mathf.Round(x + i * (iconSize + iconGap)), iy, iconSize, iconSize), icons[i]);
            x += capW + gap;
        }
        else if (drawn)
        {
            DrawActionIcon(new Rect(Mathf.Round(x), Mathf.Round(c.y + (c.height - iconSize) * 0.5f), iconSize, iconSize),
                           touchIcon.Value);
            x += capW + gap;
        }
        else if (capW > 0f)
        {
            var cap = new Rect(Mathf.Round(x), Mathf.Round(c.y + (c.height - capH) * 0.5f), capW, capH);
            float b = Px(1f);
            Fill(new Rect(cap.x - b, cap.y - b, cap.width + b * 2f, cap.height + b * 2f), Ink);
            Fill(cap, PlateLight);

            var prevAlign = _label.alignment;
            var prevColour = _label.normal.textColor;
            _label.alignment = TextAnchor.MiddleCenter;
            _label.normal.textColor = Gold;
            GUI.Label(cap, keyContent, _label);
            _label.normal.textColor = prevColour;
            _label.alignment = prevAlign;

            x += capW + gap;
        }

        var line = new Rect(x, c.y, c.xMax - x, c.height);
        var wasAlign = body.alignment;
        body.alignment = TextAnchor.MiddleLeft;
        GUI.Label(line, text, body);
        body.alignment = wasAlign;

        return box;
    }

    // ---- speech --------------------------------------------------------------------------------------

    static GUIStyle _speechBody, _choiceHead, _choiceBody;
    static int _speechBodySize = -1;

    static void EnsureSpeechStyles()
    {
        if (_speechBody != null && _speechBodySize == _body.fontSize) return;
        _speechBody = new GUIStyle(_body) { wordWrap = true, alignment = TextAnchor.UpperLeft, clipping = TextClipping.Overflow };
        _choiceBody = new GUIStyle(_speechBody);
        _choiceHead = new GUIStyle(_headingSmall) { alignment = TextAnchor.UpperLeft, wordWrap = false };
        _speechBodySize = _body.fontSize;
    }

    // Speech plates share the prompt strip (or the middle of the screen, with Centre): stacked with any prompt
    // already drawn there this pass.
    static Rect SpeechBox(float w, float h, float bottomMargin) => PromptRect(w, h, bottomMargin);

    const float SpeakerButtonPx = 32f, SpeakerShadowPx = 3f, SpeakerGapPx = 10f;

    // Who is talking: the HUD button that stands for them - 32 px, ink shadow down-right like IronOvalUI.IconButton.
    static void SpeakerButton(Vector2 topLeft, Sprite speaker)
    {
        float button = Px(SpeakerButtonPx), shadow = Px(SpeakerShadowPx);
        var face = new Rect(Mathf.Round(topLeft.x), Mathf.Round(topLeft.y), button, button);
        Fill(new Rect(face.x + shadow, face.y + shadow, button, button), Ink);
        Fill(face, PlateDeep);
        if (speaker == null) return;
        float native = speaker.rect.width > 0f ? speaker.rect.width : 16f;
        float size = native * Mathf.Max(1f, Mathf.Floor((button - Px(8f)) / native));
        DrawSprite(new Rect(Mathf.Round(face.center.x - size * 0.5f), Mathf.Round(face.center.y - size * 0.5f), size, size),
                   speaker, Text);
    }

    // How to move on, right-aligned on a row: a keycap on a keyboard ("ENTER"), the button's icon on a pad, "TAP" on
    // a phone - then the verb. Returns the row's height; `measureOnly` lays out without drawing.
    static float MoveOnRow(Rect row, string verb, string key, PadButton pad, bool measureOnly)
    {
        bool touch = InputGlyphs.UsingTouch;
        var padIcon = !touch && pad != PadButton.None && InputGlyphs.UsingGamepad ? InputGlyphs.Icon(pad) : null;
        if (touch) key = "TAP";
        else if (padIcon == null && InputGlyphs.UsingGamepad && pad != PadButton.None) key = InputGlyphs.PadName(pad);
        var keyContent = new GUIContent((key ?? "").ToUpperInvariant());
        float capH = padIcon != null ? Px(IconPx) : _label.fontSize + Px(6f);
        if (measureOnly) return capH;

        float capW = padIcon != null ? Px(IconPx) : Mathf.Ceil(_label.CalcSize(keyContent).x) + Px(10f);
        var verbContent = new GUIContent(verb);
        float verbW = Mathf.Ceil(_labelDim.CalcSize(verbContent).x);
        float y = Mathf.Round(row.y);
        float verbX = row.xMax - verbW;
        float capX = Mathf.Round(verbX - Px(6f) - capW);
        if (padIcon != null) DrawSprite(new Rect(capX, y, capW, capH), padIcon);
        else
        {
            var cap = new Rect(capX, y, capW, capH);
            float b = Px(1f);
            Fill(new Rect(cap.x - b, cap.y - b, cap.width + b * 2f, cap.height + b * 2f), Ink);
            Fill(cap, PlateLight);
            var prevAlign = _label.alignment;
            var prevColour = _label.normal.textColor;
            _label.alignment = TextAnchor.MiddleCenter;
            _label.normal.textColor = Gold;
            GUI.Label(cap, keyContent, _label);
            _label.normal.textColor = prevColour;
            _label.alignment = prevAlign;
        }
        var dimAlign = _labelDim.alignment;
        _labelDim.alignment = TextAnchor.MiddleLeft;
        GUI.Label(new Rect(verbX, y, verbW, capH), verbContent, _labelDim);
        _labelDim.alignment = dimAlign;
        return capH;
    }

    // A line someone says to the player rather than a control to learn: the prompt plate, in the same place,
    // with who is talking drawn on the left as the HUD button that stands for them (the crew chief's headset),
    // the line wrapped beside it, and how to move on under it. Returns the plate's rect; the caller decides what
    // a press on it does.
    public static Rect Speech(Sprite speaker, string text, string continueKey, PadButton continuePad,
                              float bottomMargin = PromptBottomMargin)
    {
        if (string.IsNullOrEmpty(text)) return default;
        Ensure();
        EnsureSpeechStyles();

        float inset = Px(PlateInsetPx);
        float w = Mathf.Min(SnapUp(Px(400f)), Screen.width - Px(16f));
        float textX = Px(SpeakerButtonPx) + Px(SpeakerShadowPx) + Px(SpeakerGapPx);
        float textW = w - inset * 2f - textX;
        float textH = Mathf.Ceil(_speechBody.CalcHeight(PixelGUI.TempContent(text), textW));
        float rowH = MoveOnRow(default, null, continueKey, continuePad, measureOnly: true);
        float contentH = SnapUp(Mathf.Max(Px(SpeakerButtonPx) + Px(SpeakerShadowPx), textH + Px(6f) + rowH));

        var box = SpeechBox(w, contentH + inset * 2f, bottomMargin);
        Panel(box, focused: true);
        var c = PanelContent(box, PlateMarginPx);
        SpeakerButton(c.position, speaker);
        GUI.Label(new Rect(c.x + textX, c.y, textW, textH), text, _speechBody);
        MoveOnRow(new Rect(c.x, c.yMax - rowH, c.width, rowH), "Continue", continueKey, continuePad, measureOnly: false);
        return box;
    }

    // A question: the speech plate with the answers as cards under the line, side by side, the selected one in the
    // gold frame. `clicked` is the card clicked or tapped this event, else -1; moving the selection and confirming
    // it from the keys are the caller's. Returns the plate's rect.
    public static Rect SpeechChoice(Sprite speaker, string text, IList<string> labels, IList<string> details,
                                    int selected, out int clicked, string confirmKey, PadButton confirmPad,
                                    float bottomMargin = PromptBottomMargin)
    {
        clicked = -1;
        int n = labels != null ? labels.Count : 0;
        if (string.IsNullOrEmpty(text) || n == 0) return default;
        Ensure();
        EnsureSpeechStyles();

        float inset = Px(PlateInsetPx), cardGap = Px(8f), cardPad = Px(4f) + Px(6f);
        float w = Mathf.Min(SnapUp(Px(440f)), Screen.width - Px(16f));
        float textX = Px(SpeakerButtonPx) + Px(SpeakerShadowPx) + Px(SpeakerGapPx);
        float textW = w - inset * 2f - textX;
        float textH = Mathf.Ceil(_speechBody.CalcHeight(PixelGUI.TempContent(text), textW));

        float cardW = Mathf.Floor((textW - cardGap * (n - 1)) / n);
        float innerW = cardW - cardPad * 2f;
        float headH = _choiceHead.fontSize + Px(4f);
        float cardH = 0f;
        for (int i = 0; i < n; i++)
        {
            string d = details != null && i < details.Count ? details[i] : "";
            float dh = string.IsNullOrEmpty(d) ? 0f : Mathf.Ceil(_choiceBody.CalcHeight(PixelGUI.TempContent(d), innerW));
            cardH = Mathf.Max(cardH, SnapUp(headH + Px(4f) + dh + cardPad * 2f));
        }

        float rowH = MoveOnRow(default, null, confirmKey, confirmPad, measureOnly: true);
        float contentH = SnapUp(Mathf.Max(Px(SpeakerButtonPx) + Px(SpeakerShadowPx),
                                          textH + Px(8f) + cardH + Px(8f) + rowH));

        var box = SpeechBox(w, contentH + inset * 2f, bottomMargin);
        Panel(box, focused: true);
        var c = PanelContent(box, PlateMarginPx);
        SpeakerButton(c.position, speaker);
        float x0 = c.x + textX;
        GUI.Label(new Rect(x0, c.y, textW, textH), text, _speechBody);

        float cardY = Mathf.Round(c.y + textH + Px(8f));
        for (int i = 0; i < n; i++)
        {
            var card = new Rect(Mathf.Round(x0 + i * (cardW + cardGap)), cardY, cardW, cardH);
            bool on = i == selected;
            Panel(card, focused: on);
            var inner = new Rect(card.x + cardPad, card.y + cardPad, innerW, card.height - cardPad * 2f);
            var prev = _choiceHead.normal.textColor;
            _choiceHead.normal.textColor = on ? Gold : TextDim;
            GUI.Label(new Rect(inner.x, inner.y, inner.width, headH), (labels[i] ?? "").ToUpperInvariant(), _choiceHead);
            _choiceHead.normal.textColor = prev;
            string d = details != null && i < details.Count ? details[i] : "";
            if (!string.IsNullOrEmpty(d))
            {
                var bodyPrev = _choiceBody.normal.textColor;
                _choiceBody.normal.textColor = on ? Text : TextDim;
                GUI.Label(new Rect(inner.x, inner.y + headH + Px(4f), inner.width, inner.height - headH - Px(4f)), d, _choiceBody);
                _choiceBody.normal.textColor = bodyPrev;
            }
            if (TouchTaps.Button(card, GUIContent.none, GUIStyle.none)) clicked = i;
        }

        MoveOnRow(new Rect(c.x, c.yMax - rowH, c.width, rowH), "Choose", confirmKey, confirmPad, measureOnly: false);
        return box;
    }

    // ---- action buttons ------------------------------------------------------------------------------

    // A shortcut that is also a button: the same thing on every device, so a phone player is not missing a
    // control the keyboard has. The glyph on the left says how to press it on the device in hand — the key
    // on a keyboard (E, F11), the button's icon on a pad, and a drawn picture on a touch screen, where there
    // is no key to name. Tapping or clicking it works everywhere.
    public enum ActionIcon { Cross, Clipboard, Next, Car, Limiter, Tow, Phone, Shove, HookLeft, HookRight, Walk }

    const float ActionGlyphPx = 16f;

    // Clear space between the button's frame and the glyph, so the keycap's ink border doesn't sit on it.
    static float ActionLeadPx() => Px(4f);

    // How wide a button with this label is, so a caller can lay a row of them out before drawing any.
    public static Vector2 ActionButtonSize(string key, string label)
    {
        Ensure();
        float inset = Px(6f);
        float glyph = Mathf.Max(Px(ActionGlyphPx), InputGlyphs.UsingTouch || InputGlyphs.UsingGamepad
            ? 0f : Mathf.Ceil(_label.CalcSize(PixelGUI.TempContent(key ?? "")).x) + Px(10f));
        float text = Mathf.Ceil(Body.CalcSize(PixelGUI.TempContent(label)).x);
        float h = Mathf.Max(Px(ActionGlyphPx), Body.fontSize + Px(4f)) + inset * 2f + Px(8f);
        return new Vector2(inset * 2f + Px(8f) + ActionLeadPx() + glyph + Px(6f) + text, h);
    }

    public static bool ActionButton(Rect r, ActionIcon icon, string key, PadButton pad, string label)
    {
        Ensure();
        Panel(r, focused: true);
        var c = PanelContent(r, 2f);

        float size = Px(ActionGlyphPx);
        float gy = Mathf.Round(c.y + (c.height - size) * 0.5f);
        float x = c.x + ActionLeadPx();

        Sprite padIcon = pad != PadButton.None && InputGlyphs.UsingGamepad ? InputGlyphs.Icon(pad) : null;
        if (padIcon != null)
        {
            DrawSprite(new Rect(Mathf.Round(x), gy, size, size), padIcon);
            x += size;
        }
        else if (InputGlyphs.UsingTouch)
        {
            DrawActionIcon(new Rect(Mathf.Round(x), gy, size, size), icon);
            x += size;
        }
        else
        {
            // The keycap, drawn exactly as the bottom-of-screen prompts draw theirs.
            var content = new GUIContent((key ?? "").ToUpperInvariant());
            float capW = Mathf.Max(size, Mathf.Ceil(_label.CalcSize(content).x) + Px(10f));
            float capH = _label.fontSize + Px(6f);
            var cap = new Rect(Mathf.Round(x), Mathf.Round(c.y + (c.height - capH) * 0.5f), capW, capH);
            float b = Px(1f);
            Fill(new Rect(cap.x - b, cap.y - b, cap.width + b * 2f, cap.height + b * 2f), Ink);
            Fill(cap, PlateLight);
            var prevAlign = _label.alignment;
            var prevColour = _label.normal.textColor;
            _label.alignment = TextAnchor.MiddleCenter;
            _label.normal.textColor = Gold;
            GUI.Label(cap, content, _label);
            _label.normal.textColor = prevColour;
            _label.alignment = prevAlign;
            x += capW;
        }

        x += Px(6f);
        var body = Body;
        var wasAlign = body.alignment;
        body.alignment = TextAnchor.MiddleLeft;
        GUI.Label(new Rect(x, c.y, c.xMax - x, c.height), label, body);
        body.alignment = wasAlign;

        return TouchTaps.Button(r, GUIContent.none, GUIStyle.none);
    }

    // The touch pictures, drawn on a 16x16 pixel grid in the kit's colours rather than imported, so they sit
    // at exactly the scale and palette of everything around them.
    static void DrawActionIcon(Rect r, ActionIcon icon)
    {
        float p = r.width / 16f;
        void Px16(int x, int y, int w, int h, Color col) =>
            Fill(new Rect(r.x + x * p, r.y + y * p, w * p, h * p), col);

        switch (icon)
        {
            case ActionIcon.Cross:
                // Two 2px diagonals, with an ink shadow a pixel down-right so it reads on the gold frame.
                for (int i = 0; i < 10; i++)
                {
                    Px16(3 + i + 1, 3 + i + 1, 2, 2, Ink);
                    Px16(12 - i + 1, 3 + i + 1, 2, 2, Ink);
                }
                for (int i = 0; i < 10; i++)
                {
                    Px16(3 + i, 3 + i, 2, 2, Danger);
                    Px16(12 - i, 3 + i, 2, 2, Danger);
                }
                break;

            case ActionIcon.Clipboard:
                Px16(3, 2, 10, 13, Ink);           // board edge
                Px16(4, 3, 8, 11, PlateLight);     // the sheet
                Px16(6, 1, 4, 3, Gold);            // the clip
                Px16(7, 1, 2, 1, Ink);
                for (int row = 0; row < 4; row++)  // timing lines
                    Px16(5, 6 + row * 2, row % 2 == 0 ? 6 : 4, 1, Ink);
                break;

            case ActionIcon.Next:
                // A solid play triangle: "carry on".
                for (int i = 0; i < 6; i++) Px16(4 + i, 2 + i, 2, 12 - i * 2, Ink);
                for (int i = 0; i < 6; i++) Px16(3 + i, 2 + i, 2, 12 - i * 2, Gold);
                break;

            case ActionIcon.Car:
                // A steering wheel: rim, hub and three spokes.
                Px16(4, 2, 8, 2, Gold); Px16(4, 12, 8, 2, Gold);
                Px16(2, 4, 2, 8, Gold); Px16(12, 4, 2, 8, Gold);
                Px16(3, 3, 2, 2, Gold); Px16(11, 3, 2, 2, Gold); Px16(3, 11, 2, 2, Gold); Px16(11, 11, 2, 2, Gold);
                Px16(4, 7, 8, 2, Gold);             // cross spoke
                Px16(7, 7, 2, 5, Gold);             // lower spoke
                Px16(6, 6, 4, 4, Ink);              // hub
                break;

            case ActionIcon.Limiter:
                // A gauge with its needle pinned low — the speed held back.
                Px16(3, 4, 10, 2, Gold); Px16(2, 6, 2, 6, Gold); Px16(12, 6, 2, 6, Gold);
                Px16(4, 12, 8, 1, Gold);
                for (int i = 0; i < 4; i++) Px16(7 - i, 10 - i / 2, 2, 1, Danger);
                Px16(7, 10, 2, 2, Ink);
                break;

            case ActionIcon.Tow:
                // A hook on a line.
                Px16(7, 1, 2, 7, Text);
                Px16(5, 8, 6, 2, Gold); Px16(4, 10, 2, 3, Gold); Px16(10, 10, 2, 2, Gold);
                Px16(5, 13, 5, 2, Gold); Px16(9, 12, 2, 2, Gold);
                break;

            case ActionIcon.Phone:
                // The handset the phone button draws.
                Px16(4, 1, 8, 14, Ink);
                Px16(5, 3, 6, 9, Gold);
                Px16(7, 13, 2, 1, PlateLight);
                break;

            case ActionIcon.Shove:
                // Two flat palms pushing right.
                Px16(3, 3, 5, 4, Gold); Px16(8, 4, 2, 2, Gold);
                Px16(3, 9, 5, 4, Gold); Px16(8, 10, 2, 2, Gold);
                Px16(11, 5, 2, 6, Danger); Px16(13, 7, 1, 2, Danger);
                break;

            case ActionIcon.HookLeft:
            case ActionIcon.HookRight:
                // A fist and the arc it swings on.
                bool left = icon == ActionIcon.HookLeft;
                int fx = left ? 2 : 9;
                Px16(fx, 5, 5, 5, Gold); Px16(fx, 5, 5, 1, Ink);
                int ax = left ? 8 : 3;
                Px16(ax, 3, 5, 1, Danger); Px16(left ? 12 : 3, 4, 1, 6, Danger); Px16(ax, 10, 5, 1, Danger);
                break;

            case ActionIcon.Walk:
                // A figure mid-stride, facing right: head, leaning body, one arm forward and one back, and
                // the legs split. Ink first, a pixel down-right, so it reads on the gold frame like the Cross.
                for (int pass = 0; pass < 2; pass++)
                {
                    int o = pass == 0 ? 1 : 0;
                    Color col = pass == 0 ? Ink : Gold;
                    Px16(8 + o, 1 + o, 3, 3, col);      // head
                    Px16(7 + o, 5 + o, 3, 5, col);      // body
                    Px16(10 + o, 6 + o, 2, 1, col);     // front arm
                    Px16(12 + o, 7 + o, 1, 2, col);
                    Px16(5 + o, 6 + o, 2, 1, col);      // back arm
                    Px16(4 + o, 7 + o, 1, 2, col);
                    Px16(9 + o, 10 + o, 2, 2, col);     // front leg
                    Px16(10 + o, 12 + o, 2, 3, col);
                    Px16(6 + o, 10 + o, 2, 2, col);     // back leg
                    Px16(5 + o, 12 + o, 2, 2, col);
                    Px16(3 + o, 14 + o, 3, 1, col);
                }
                break;
        }
    }

    // Inner rect of a Panel — where its content goes, one frame border plus the kit's 12px margin in.
    public static Rect PanelContent(Rect r, float margin = 12f)
    {
        float inset = Px(4f) + Px(margin);
        return new Rect(r.x + inset, r.y + inset, r.width - inset * 2f, r.height - inset * 2f);
    }

    static GUIStyle FocusedWindow()
    {
        Ensure();
        var t = Theme;
        if (_focusedWindow == null)
        {
            _focusedWindow = new GUIStyle(_window);
            if (t != null && t.frameGold != null) _focusedWindow.normal.background = Up(t.frameGold);
        }
        return _focusedWindow;
    }

    // The modal scrim: the deep dither over the whole screen, so a frozen race reads as background. The
    // kit asks for 85% rather than a black wash, which keeps the scene legible underneath.
    public static void Scrim(float alpha = 0.85f)
    {
        var t = Theme;
        var r = new Rect(0f, 0f, Screen.width, Screen.height);
        if (t == null || t.panelFillDeep == null)
        {
            Fill(r, new Color(0f, 0f, 0f, alpha));
            return;
        }
        Tile(r, t.panelFillDeep, new Color(1f, 1f, 1f, alpha));
    }

    // The kerb band, for results headers and screen dividers. UI furniture only — not the track.
    public static void Kerb(Rect r)
    {
        var t = Theme;
        if (t == null || t.kerbStripe == null) { Fill(r, Danger); return; }
        Tile(r, t.kerbStripe);
    }

    // A 1px rule at the current scale.
    public static void Rule(float x, float y, float width, Color? colour = null) =>
        Fill(new Rect(x, y, width, Px(1f)), colour ?? PlateLight);

    // A hollow rectangle, one scaled pixel thick. Used to outline a control — a typed-into field, a
    // selected cell — so it reads as an edge rather than as text sitting on the plate.
    public static void Frame(Rect r, Color? colour = null, float thickness = 1f)
    {
        var c = colour ?? PlateLight;
        float t = Px(thickness);
        Fill(new Rect(r.x, r.y, r.width, t), c);                 // top
        Fill(new Rect(r.x, r.yMax - t, r.width, t), c);          // bottom
        Fill(new Rect(r.x, r.y, t, r.height), c);                // left
        Fill(new Rect(r.xMax - t, r.y, t, r.height), c);         // right
    }

    // Hatched placeholder for art that is not drawn yet — reads as pending rather than broken.
    public static void Hatch(Rect r)
    {
        var t = Theme;
        if (t == null || t.hatchSlot == null) { Fill(r, PlateLight); return; }
        Tile(r, t.hatchSlot);
    }

    // ---- data ---------------------------------------------------------------------------------------

    // Width of a `max`-cell segmented bar, so a caller can lay one out before drawing it.
    public static float CellsWidth(int max) => Px(max * 10f - 2f);
    public static float CellsHeight => Px(10f);

    // Segmented bar from the stat-cell sheet: `max` cells, the first `value` filled. A tint draws the
    // cell by hand instead of using the sheet's gold one — tinting the drawn cell is a multiply and
    // cannot reach another hue, so the HUD's red tyre and blue draft bars are flat colour, as the kit
    // draws them.
    public static void Cells(Rect r, int value, int max, Color? fillTint = null)
    {
        if (max <= 0) return;

        var t = Theme;
        float gap = Px(2f);
        float pitch = Px(10f);

        // The rect is the room the caller has, not a suggestion. Ten cells at full pitch are CellsWidth(10)
        // across, which is wider than several of the HUD plates they are drawn on — and a row that ignored
        // its rect simply carried on past the panel edge. Closing the pitch up keeps the row inside the box
        // it was given; a row with room to spare is drawn at the authored pitch as before.
        float natural = max * pitch - gap;
        if (r.width > 0f && r.width < natural) pitch = (r.width + gap) / max;

        float cell = Mathf.Max(1f, pitch - gap);
        float h = r.height > 0f ? Mathf.Min(r.height, CellsHeight) : CellsHeight;
        float rim = Px(1f);
        float bottom = Mathf.Round(r.y + h);
        // Rounding a squeezed pitch outwards can put the last cell a pixel past the rect. The rect is the
        // box, so the row stops there.
        float right = r.width > 0f ? Mathf.Round(r.xMax) : float.MaxValue;
        for (int i = 0; i < max; i++)
        {
            // Whole screen pixels. A squeezed pitch is fractional, and a cell straddling half a pixel
            // bleeds colour into the gap beside it — which is what made a part-full row read as one
            // smeared block wider than the boxes it was drawn in.
            float x0 = Mathf.Round(r.x + i * pitch);
            float y0 = Mathf.Round(r.y);
            float x1 = Mathf.Min(Mathf.Round(x0 + cell), right);
            if (x1 <= x0) break;
            var cr = new Rect(x0, y0, x1 - x0, bottom - y0);
            bool on = i < value;
            if (!on)
            {
                if (t != null && t.statCellEmpty != null) DrawSprite(cr, t.statCellEmpty);
                else Fill(cr, PlateLight);
            }
            else if (fillTint.HasValue) TintedCell(cr, fillTint.Value, rim);
            else if (t != null && t.statCellFilled != null) DrawSprite(cr, t.statCellFilled);
            else Fill(cr, Gold);
        }
    }

    // A hand-drawn cell in an arbitrary hue, built the way the sheet builds its gold one: a darker rim
    // one pixel thick with the colour inside it.
    //
    // It used to be a flat fill of the whole cell. That is a pixel bigger in every direction than the
    // empty cells it sits next to — those spend their outer pixel on the rim — so a coloured row looked
    // swollen and its segments ran together where the sheet's cells would have shown a seam.
    static void TintedCell(Rect r, Color colour, float rim)
    {
        var edge = new Color(colour.r * 0.6f, colour.g * 0.6f, colour.b * 0.6f, colour.a);
        Fill(r, edge);
        var inner = new Rect(r.x + rim, r.y + rim, r.width - rim * 2f, r.height - rim * 2f);
        if (inner.width > 0f && inner.height > 0f) Fill(inner, colour);
    }

    // Continuous meter, for values that are not naturally segmented (fuel, a wear percentage). Trough in
    // the inner-shade colour, flat fill, 1px ink outline so it holds an edge over any backdrop.
    public static void Bar(Rect r, float fill01, Color fill)
    {
        // Snapped to whole screen pixels first. A caller sizing a bar off measured text hands in a
        // fractional rect, and the outline then lands on half-lit pixels either side of where it should
        // be — which reads as the colour leaking out past its own frame rather than as a hard edge.
        float x0 = Mathf.Round(r.x), y0 = Mathf.Round(r.y);
        r = new Rect(x0, y0, Mathf.Round(r.xMax) - x0, Mathf.Round(r.yMax) - y0);

        Fill(r, Ink);
        float b = Px(1f);
        var inner = new Rect(r.x + b, r.y + b, r.width - b * 2f, r.height - b * 2f);
        Fill(inner, PlateLight);
        float w = Mathf.Round(inner.width * Mathf.Clamp01(fill01));
        if (w > 0f) Fill(new Rect(inner.x, inner.y, w, inner.height), fill);
    }

    // ---- controls -----------------------------------------------------------------------------------

    // The red confirm plate. Pressed shifts the label 2px down rather than swapping to a second sprite,
    // so there is only ever one drawing of the button to keep in sync.
    // `key` puts a keycap naming the key that presses it in front of the label, the two centred as one group.
    public static bool Button(Rect r, string label, string key = null)
    {
        Ensure();
        label = UIButton.RedCaption(label);
        bool held = GUI.enabled && Event.current != null && GUIUtility.hotControl != 0 &&
                    r.Contains(Event.current.mousePosition);
        bool clicked = TouchTaps.Button(r, GUIContent.none, _button);
        var labelRect = held ? new Rect(r.x, r.y + Px(2f), r.width, r.height) : r;
        var style = GUI.enabled ? _button : _buttonDisabled;
        if (!string.IsNullOrEmpty(key))
        {
            float capW = SnapUp(_label.CalcSize(PixelGUI.TempContent(key)).x) + Px(8f), capH = Px(10f);
            float lead = capW + Px(6f);
            float textW = style.CalcSize(PixelGUI.TempContent(label)).x - style.padding.horizontal;
            Keycap(new Rect(Mathf.Round(labelRect.x + (labelRect.width - lead - textW) * 0.5f),
                            Mathf.Round(labelRect.y + (labelRect.height - capH) * 0.5f + Px(1f)), capW, capH), key);
            labelRect.xMin += lead;        // centred in what the cap leaves = the pair is centred
        }
        var prevAlign = style.alignment;
        var prevBg = style.normal.background;
        style.alignment = TextAnchor.MiddleCenter;
        style.normal.background = null;    // the plate is already drawn; this pass is the label only
        GUI.Label(labelRect, label, style);
        style.normal.background = prevBg;
        style.alignment = prevAlign;
        return clicked;
    }

    // A keycap: the key in the label face, ink on cream, over a 2px slate drop (IronOvalUI's, for IMGUI).
    static void Keycap(Rect cap, string key)
    {
        Fill(new Rect(cap.x, cap.y + Px(2f), cap.width, cap.height), DriveScoutStyle.KeyShadow);
        Fill(cap, Text);
        var align = _label.alignment;
        var colour = _label.normal.textColor;
        var clip = _label.clipping;
        _label.alignment = TextAnchor.MiddleCenter;
        _label.normal.textColor = Ink;
        _label.clipping = TextClipping.Overflow;   // clipped IMGUI text drops a line taller than its rect
        GUI.Label(cap, key, _label);
        _label.alignment = align;
        _label.normal.textColor = colour;
        _label.clipping = clip;
    }

    // The flat nav tab: solid plate with a 3px hard drop shadow, alarm red when selected. Used for the
    // DRIVE / TEAM / CHIEF row and anywhere else a mode is picked.
    public static bool Tab(Rect r, string label, bool selected)
    {
        Ensure();
        float shadow = Px(3f);
        Fill(new Rect(r.x + shadow, r.y + shadow, r.width, r.height), Ink);
        Fill(r, selected ? Danger : PlateDeep);
        bool clicked = TouchTaps.Button(r, GUIContent.none, GUIStyle.none);
        GUI.Label(r, label, selected ? _tabSelected : _tab);
        return clicked;
    }

    // Draws the selection cursor sprite at the left of a row.
    public static void DrawCursor(Rect row, float size = 12f)
    {
        var t = Theme;
        var sprite = t == null ? null : (t.cursorArrow != null ? t.cursorArrow : t.cursor);
        if (sprite == null) return;
        // The arrow is 6x8; keep that ratio so it does not smear when a caller asks for a square.
        float h = size, w = size * 0.75f;
        DrawSprite(new Rect(row.x, row.y + (row.height - h) * 0.5f, w, h), sprite, Gold);
    }
}
