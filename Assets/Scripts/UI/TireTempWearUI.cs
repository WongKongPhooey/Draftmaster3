using UnityEngine;
using Draftmaster.Controls;

// On-screen 2×2 tyre readout for the player's car: each corner shows its temperature and the life left in
// the tyre (100 fresh, counting down to 0).
//
// Drawn with the Iron Oval kit. Temperature is a continuous bar because it is a continuous reading, and
// life is a ten-cell segmented bar because that is a quantity the driver counts rather than reads — the
// same split the kit's own HUD block makes. Colour carries meaning, not decoration: telemetry blue while
// the tyre is cold, gain green in the window, alarm red once it is over temperature or nearly worn out.
public class TireTempWearUI : MonoBehaviour
{
    // No GUILayout here: skip IMGUI's layout pass - half the OnGUI calls and the GUILayout garbage each frame (profiled 2026-12-17).
    void Awake() => useGUILayout = false;

    [Tooltip("Tyre model to display. Auto-found from the player's car if left empty.")]
    public TireModel tires;
    public bool autoFindPlayer = true;
    [Tooltip("Key toggling the tyre readout (iRacing-style F6).")]
    public KeyCode toggleKey = KeyCode.F6;
    public bool visible = true;

    [Header("Layout (UI pixels, before PixelGUI.Scale)")]
    [Tooltip("Minimum width of one corner's block. The real width is the larger of this, the life row and " +
             "the corner label plus its temperature, so the board never crops what it is asked to show.")]
    public float cellW = 48f;
    [Tooltip("Minimum height of one corner's block. The real height is whatever the label, the temperature bar and the life cells need, so a bigger type cell grows the board instead of spilling out of it.")]
    public float cellH = 30f;
    public float gap = 4f;
    public Vector2 margin = new Vector2(10f, 14f);

    // Life is shown in five cells per corner, not ten. Four corners at ten cells each is a board wider than
    // the speed block, and the number a driver reads off a corner is "most of it", "half of it" or "it's
    // gone" — the ten-cell row on the main HUD is the one they count.
    const int LifeCells = 5;

    // The corner label and its temperature share one row, and they are set in different faces: the label
    // in the kit's 8pt display face, the temperature in the 16pt data face. Sized on the label's line
    // height alone, that row was half the height of the digits standing in it and the temperatures were
    // clipped through the middle. The row is the taller of the two.
    static float HeadRow => Mathf.Max(PixelGUI.LineH, PixelGUI.DataLineH);

    // The same in the other direction: whatever a corner's label and a three-digit temperature need side
    // by side, so a narrow board pushes the two apart rather than cutting the reading off.
    static float HeadWidth =>
        PixelGUI.Label.CalcSize(PixelGUI.TempContent("RR")).x + PixelGUI.Px(6f) +
        PixelGUI.Data.CalcSize(PixelGUI.TempContent("888°")).x;

    // What one corner actually needs: a line of label, the temperature bar under it, then the life cells.
    static float BlockHeight(float authoredMin) =>
        PixelGUI.SnapUp(Mathf.Max(PixelGUI.Px(authoredMin),
                                  HeadRow + PixelGUI.Px(7f) + PixelGUI.CellsHeight + PixelGUI.Px(2f)));

    // The width of a corner's two meters. Both are drawn to this, so the temperature bar sits exactly
    // over the life cells rather than reaching past them to the edge of the block.
    static float MeterWidth(float block) => Mathf.Min(block, PixelGUI.CellsWidth(LifeCells));

    void Update()
    {
        if ((toggleKey != KeyCode.None && LegacyKeys.Down(toggleKey)) || PadInput.PressedDriving(PadBindings.Tyres))
            visible = !visible;
        if (tires == null && autoFindPlayer) tires = FindPlayerTires();
    }

    // Registry read rather than a scene search — this is asked every frame until it finds something, and
    // on foot there is nothing to find.
    static TireModel FindPlayerTires()
    {
        var car = PlayerVehicleController.Local;   // the player's car, on Auto too
        return car != null ? car.GetComponent<TireModel>() : null;
    }

    void OnGUI()
    {
        if (!visible || tires == null) return;
        if (RaceDirector.InResults) return;   // the race is over; the results table has the screen

        // Snapped up to a whole UI pixel: the corner label and the temperature are measured text, so the
        // width they ask for is fractional, and the plate built on it used to put its frame between screen
        // pixels with the meters inside sitting a smeared pixel from the border.
        float cw = PixelGUI.SnapUp(
            Mathf.Max(Mathf.Max(PixelGUI.Px(cellW), PixelGUI.CellsWidth(LifeCells)), HeadWidth));
        float ch = BlockHeight(cellH);
        float g = PixelGUI.Px(gap);
        // Eight rather than six, so the meters clear the frame's own four-pixel border by four rather
        // than by two — at two they read as touching it.
        float pad = PixelGUI.Px(8f);
        float boardW = cw * 2f + g, boardH = ch * 2f + g;
        float x0 = PixelGUI.Px(margin.x) + pad;
        float y0 = Screen.height - boardH - PixelGUI.Px(margin.y) - pad;

        var plate = new Rect(x0 - pad, y0 - pad, boardW + pad * 2f, boardH + pad * 2f);
        PixelGUI.Panel(plate);
        if (PixelGUI.KeyTab(plate, toggleKey == KeyCode.None ? "" : toggleKey.ToString(), PadBindings.Tyres))
        {
            visible = false;
            return;
        }

        DrawTyre("FL", TireModel.FL, x0, y0, cw, ch);
        DrawTyre("FR", TireModel.FR, x0 + cw + g, y0, cw, ch);
        DrawTyre("RL", TireModel.RL, x0, y0 + ch + g, cw, ch);
        DrawTyre("RR", TireModel.RR, x0 + cw + g, y0 + ch + g, cw, ch);
    }

    void DrawTyre(string label, int i, float x, float y, float w, float h)
    {
        float t = tires.tempC[i];
        float life = 1f - Mathf.Clamp01(tires.wear[i]);

        float line = HeadRow;
        // Corner and temperature on one row, then the temperature bar, then the life cells. The row height
        // comes from the taller of the two faces, so a bigger cell moves the bar down with it instead of
        // trimming the digits.
        GUI.Label(new Rect(x, y, w, line), label, PixelGUI.Label);
        var tempLabel = PixelGUI.Data;
        var prevAlign = tempLabel.alignment;
        tempLabel.alignment = TextAnchor.MiddleRight;
        GUI.Label(new Rect(x, y, w, line), $"{t:F0}°", tempLabel);
        tempLabel.alignment = prevAlign;

        // The two meters share a width. The bar used to run the whole width of the block — wider than the
        // life cells under it and out to the edge of the plate — so the corner read as a coloured band
        // that had overflowed the readout it belongs to.
        float meterW = MeterWidth(w);
        PixelGUI.Bar(new Rect(x, y + line, meterW, PixelGUI.Px(5f)), TempFill(t), TempColour(t));

        // Life in five cells, red once a third of the tyre is gone — the point at which the lap time is
        // already going away, rather than the point at which the tyre is finished.
        int cells = Mathf.CeilToInt(life * LifeCells);
        var wearColour = life > 0.66f ? PixelGUI.Confirm : life > 0.33f ? PixelGUI.Gold : PixelGUI.Danger;
        PixelGUI.Cells(new Rect(x, y + line + PixelGUI.Px(7f), meterW, PixelGUI.CellsHeight),
                       cells, LifeCells, wearColour);
    }

    // How full the temperature bar reads: empty at cold, full at the overheat threshold.
    float TempFill(float t) => Mathf.Clamp01(Mathf.InverseLerp(tires.coldC, tires.overheatC, t));

    Color TempColour(float t)
    {
        if (t < tires.optimalC)
        {
            // Cold to in-window. Stepped rather than a gradient: the kit's palette has three states here
            // and a continuous blend would land on colours that are in neither.
            return Mathf.InverseLerp(tires.coldC, tires.optimalC, t) > 0.75f ? PixelGUI.Confirm : PixelGUI.Info;
        }
        return Mathf.InverseLerp(tires.optimalC, tires.overheatC, t) > 0.75f ? PixelGUI.Danger : PixelGUI.Confirm;
    }
}
