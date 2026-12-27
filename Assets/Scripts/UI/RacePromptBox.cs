using UnityEngine;

// A race-time instruction drawn in the career quest box's style (WeekendObjectiveHUD): the kit's dark blue panel
// and border, centred at the top of the screen, a coloured heading over the instruction in cream. An
// optional status joins the heading on its line.
//
// PaceLapAssist draws its caution and pace-lap prompts in it ("Pace lap, stay behind car #41" on one line; "Caution -
// Pit Road Closed" over "Hold station behind car #41"); the status is FullCourseCaution.StatusLine, a third line of its
// own until 2026-12-06 and a full-width banner before that.
// Out of position keeps its flashing red OutOfPositionBox — an alarm, not an instruction.
public static class RacePromptBox
{
    // Kit pixels from the top of the screen to the panel: the out-of-position box's top, so the two prompts
    // swap in place rather than jumping as the player drifts in and out of line.
    const float Top = 12f;
    // Kit pixels between the foot of the touch controls' top row and the panel.
    const float UnderTopRowGap = 6f;

    // Screen pixels from the top of the screen to the panel, at the current PixelGUI scale. On a phone, upright or
    // landscape, the touch controls' top row (PIT / LIMIT, pause, Auto, TV) is centred right where the panel would go,
    // and the prompt covered the buttons it is often telling the player to press: the panel drops to just under that
    // row. With no touch controls up (desktop, a pad on a phone) it stays at the top.
    public static float TopPx
    {
        get
        {
            float top = PixelGUI.Px(Top);
            if (TouchDriveControls.TopRowUp)
                top = Mathf.Max(top, Mathf.Ceil(TouchDriveControls.TvSlot.yMax + PixelGUI.Px(UnderTopRowGap)));
            // Upright, the HUD's tyre/draft/fuel/temp plate can stand in the top-right corner beside that row, running
            // well below it, with LAP over POS down the left: the panel goes under them rather than across them.
            var hud = IronOvalRaceHUD.UprightTopBottom;
            if (hud.HasValue) top = Mathf.Max(top, Mathf.Ceil(hud.Value + PixelGUI.Px(UnderTopRowGap)));
            return top;
        }
    }

    static GUIStyle _title, _detail, _footer;
    static Color _footerDefault;
    static float _builtAt;

    // Draws the box and returns its rect. Any of the three texts may be null or empty and is then left out.
    // `status` is drawn on the heading's line, after " - "; only a heading too long for the screen to carry both (the
    // penalty ones, upright on a phone) sends it to a footer line. statusColour tints it (pit road open green / closed
    // red); null keeps the heading's colour.
    public static Rect Draw(string title, Color titleColour, string detail, string status, Color? statusColour = null)
    {
        using var big = PixelGUI.MustRead();   // a size up on a phone or tablet, as every prompt is
        EnsureStyles();
        string footer = status;
        Color? footerColour = statusColour;
        if (!string.IsNullOrEmpty(title) && !string.IsNullOrEmpty(status))
        {
            string joined = $"{title} - <color=#{ColorUtility.ToHtmlStringRGB(statusColour ?? titleColour)}>{status}</color>";
            if (Width(_title, joined) <= Screen.width - PixelGUI.Px(16f + 8f + 16f)) { title = joined; footer = null; }
        }
        _title.normal.textColor = titleColour;
        _footer.normal.textColor = footerColour ?? _footerDefault;

        bool hasTitle = !string.IsNullOrEmpty(title);
        bool hasDetail = !string.IsNullOrEmpty(detail);
        bool hasFooter = !string.IsNullOrEmpty(footer);

        // Rows measured off their own faces, as the quest box does: the heading, data and footer faces differ in
        // size, and striding them by one line height drew each through the next.
        float titleH = hasTitle ? RowH(_title) : 0f;
        float detailH = hasDetail ? RowH(_detail) : 0f;
        float footerH = hasFooter ? RowH(_footer) : 0f;
        float textH = titleH + detailH + footerH;
        float textW = Mathf.Max(Width(_title, hasTitle ? title : null),
                                Mathf.Max(Width(_detail, hasDetail ? detail : null), Width(_footer, hasFooter ? footer : null)));

        float inset = PixelGUI.Px(8f);   // what PanelContent(box, 4f) takes off each side
        // Sized to its longest line, so a long instruction widens the box rather than spilling out of it.
        float w = Mathf.Clamp(textW + inset * 2f + PixelGUI.Px(8f), PixelGUI.Px(180f), Screen.width - PixelGUI.Px(16f));
        w = PixelGUI.Px(Mathf.Ceil(w / PixelGUI.Px(1f)));   // whole kit pixels, so the centring stays on the grid
        float h = textH + inset * 2f;

        var box = new Rect(Mathf.Round((Screen.width - w) * 0.5f), TopPx, w, h);
        PixelGUI.Panel(box, focused: false);
        var c = PixelGUI.PanelContent(box, 4f);

        float y = Mathf.Round(c.y + (c.height - textH) * 0.5f);
        if (hasTitle) { GUI.Label(new Rect(c.x, y, c.width, titleH), title, _title); y += titleH; }
        if (hasDetail) { GUI.Label(new Rect(c.x, y, c.width, detailH), detail, _detail); y += detailH; }
        if (hasFooter) GUI.Label(new Rect(c.x, y, c.width, footerH), footer, _footer);
        return box;
    }

    static float RowH(GUIStyle s) => s.fontSize + PixelGUI.Px(3f);

    static float Width(GUIStyle s, string text) =>
        string.IsNullOrEmpty(text) ? 0f : s.CalcSize(PixelGUI.TempContent(text)).x;

    static void EnsureStyles()
    {
        if (_title != null && _builtAt == PixelGUI.Scale) return;
        _builtAt = PixelGUI.Scale;
        // The quest box's three faces, centred: there is no button beside the text here to left-align against.
        _title = new GUIStyle(PixelGUI.Heading)
        {
            alignment = TextAnchor.UpperCenter, wordWrap = false, clipping = TextClipping.Overflow, richText = true,   // the status's colour
        };
        _detail = new GUIStyle(PixelGUI.Data)
        {
            alignment = TextAnchor.UpperCenter, wordWrap = false, clipping = TextClipping.Overflow, richText = false,
        };
        _footer = new GUIStyle(PixelGUI.Footer)
        {
            alignment = TextAnchor.UpperCenter, wordWrap = false, clipping = TextClipping.Overflow, richText = false,
        };
        _footerDefault = _footer.normal.textColor;
    }
}
