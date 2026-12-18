using UnityEngine;
using UnityEngine.InputSystem;

// One app on the player's phone (PhoneUI). An app owns a tile on the home screen and draws its own
// content into the phone's screen rect; the device handles the frame, the slide, scrolling and input.
//
// Adding an app is one subclass plus a line in PhoneUI.BuildApps — the home grid has six slots, all six
// taken. An app can also be a page inside another tile (STATS holds POINTS and DRIVERS that way): the
// subclass is the drawing vocabulary, and only BuildApps decides what gets a tile.
//
// Drawing vocabulary is the Iron Oval kit (PixelGUI). Every helper takes a top-left corner and a width
// and returns the height it used, so an app's Draw() is a running `y += Something(...)` and the device
// gets a content height it can scroll.
public abstract class PhoneApp
{
    // Stable id, used for the "last app open" preference and by other systems asking for a badge.
    public abstract string Id { get; }
    // Name on the tile and in the app's title bar.
    public abstract string TileName { get; }
    // One line under the tile name. Keep it to about 16 characters.
    public virtual string TileSubtitle => "";
    // The app's one colour: tile frame, title bar, meters. Everything else stays kit-neutral.
    public virtual Color Accent => PixelGUI.Info;
    // Unread count. > 0 draws a badge on the tile; the device shows a dot on the phone when any app has one.
    public virtual int Badge => 0;

    public virtual void OnOpen() { }

    // Keys while this app is open, after the device has taken Esc/Backspace (back) and the up/down arrows
    // (scroll). Left/right, A/D and the rest are the app's — the STATS tabs use them.
    public virtual void HandleKeys(Keyboard kb) { }

    // The pad's turn, after the device has taken its back button and the d-pad / stick up and down (scroll).
    public virtual void HandlePad(Gamepad pad) { }

    // Put the device's scroll back to the top: an app that swaps what it is showing (a tab, a thread) would
    // otherwise open the new page part-way down, wherever the last one was left.
    protected static void ScrollToTop() => PhoneUI.ResetScroll();

    // A click or a tap on this rect. Use this, not GUI.Button: a touch only reaches IMGUI if the platform
    // turns it into a mouse event, and PhoneUI.Pressed reads the finger itself.
    protected static bool Pressed(Rect r) => PhoneUI.Pressed(r);

    // Draw into a column `width` wide starting at (x, y). Return the total height used.
    public abstract float Draw(float x, float y, float width);

    // Something open over the app's page — a detail card, a confirm. Drawn after Draw, over the visible
    // window and not scrolled with it; `view` is that window in the same space Draw draws in. While one is up
    // the app should stop its page taking taps, because the page is drawn (and so asked) first.
    public virtual void DrawOverlay(Rect view) { }

    // Back was pressed (Esc, the pad's back button, the title bar's chevron) with this app open. Return true
    // when the app used it — closing its own overlay — so the device does not also leave the app.
    public virtual bool Back() => false;

    // ------------------------------------------------------------------ shared drawing

    // Small gold section rule with a Silkscreen label above it.
    protected static float Section(float x, float y, float w, string label)
    {
        float h = RowH;
        GUI.Label(new Rect(x, y, w, h), label, PhoneStyles.Heading);
        PixelGUI.Rule(x, y + h, w, new Color(PixelGUI.Gold.r, PixelGUI.Gold.g, PixelGUI.Gold.b, 0.5f));
        return h + PixelGUI.Px(3f);
    }

    // One text row on the phone: the phone's own face plus its leading, not the kit's full-size row.
    public static float RowH => PhoneStyles.LineH;

    // A left label with an optional right-aligned readout on one VT323 row.
    protected static float Row(float x, float y, float w, string left, string right = "", Color? colour = null, bool dim = false)
    {
        float h = RowH;
        var style = dim ? PhoneStyles.DataDim : PhoneStyles.Data;
        var prev = style.normal.textColor;
        if (colour.HasValue) style.normal.textColor = colour.Value;

        GUI.Label(new Rect(x, y, w, h), left, style);
        if (!string.IsNullOrEmpty(right))
        {
            var prevAlign = style.alignment;
            style.alignment = TextAnchor.MiddleRight;
            GUI.Label(new Rect(x, y, w, h), right, style);
            style.alignment = prevAlign;
        }

        style.normal.textColor = prev;
        return h;
    }

    // Wrapped prose. Measured, so the caller's running y stays right however long the text is.
    protected static float Body(float x, float y, float w, string text, Color? colour = null)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        var style = PhoneStyles.Body;
        var prev = style.normal.textColor;
        if (colour.HasValue) style.normal.textColor = colour.Value;

        float h = style.CalcHeight(PixelGUI.TempContent(text), w);
        GUI.Label(new Rect(x, y, w, h), text, style);

        style.normal.textColor = prev;
        return h + PixelGUI.Px(2f);
    }

    // A labelled 0..1 meter with its value written on the right — fan appeal, deal progress, a stat bar.
    protected static float Meter(float x, float y, float w, string label, float fill01, string readout, Color fill)
    {
        float h = Row(x, y, w, label, readout);
        float bar = PixelGUI.Px(4f);
        PixelGUI.Bar(new Rect(x, y + h, w, bar), Mathf.Clamp01(fill01), fill);
        return h + bar + PixelGUI.Px(3f);
    }

    // A plate to sit content on: a post, a note, a driver card. Draw it first, then write inside it.
    public static void Plate(Rect r, Color? edge = null)
    {
        PixelGUI.Fill(r, PixelGUI.Plate);
        var c = edge ?? PixelGUI.PlateLight;
        PixelGUI.Fill(new Rect(r.x, r.y, r.width, PixelGUI.Px(1f)), c);
        PixelGUI.Fill(new Rect(r.x, r.yMax - PixelGUI.Px(1f), r.width, PixelGUI.Px(1f)), c);
        PixelGUI.Fill(new Rect(r.x, r.y, PixelGUI.Px(1f), r.height), c);
        PixelGUI.Fill(new Rect(r.xMax - PixelGUI.Px(1f), r.y, PixelGUI.Px(1f), r.height), c);
    }

    // "Nothing here yet" — every app needs one and they should all read the same.
    protected static float Empty(float x, float y, float w, string text)
    {
        return Body(x, y, w, text, PixelGUI.TextDisabled);
    }

    protected static string Trim(string s, int len) =>
        string.IsNullOrEmpty(s) ? "" : (s.Length <= len ? s : s.Substring(0, len));
}
