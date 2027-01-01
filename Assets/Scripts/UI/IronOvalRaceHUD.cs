using System.Collections.Generic;
using Draftmaster.Controls;
using UnityEngine;
using RevDialScale = Draftmaster.Sim.RevDialScale;

// The in-race HUD from the Iron Oval design file's RACE HUD screen: lap ("LAP 12 /200") over position ("POS 7 /40")
// stacked top left in big numerals with a hard shadow and a smaller suffix, all white, with the flag as a small dot
// right of the lap (green racing, flashing yellow under caution), a rev counter scaled to the car's rev range
// bottom right (with road speed under the hub), and a tyre/draft/fuel meter plate on the right under the track map.
// A phone held upright puts the plate in the top-right corner.
//
// It replaces three older readouts rather than sitting on top of them — the authored speedometer dial,
// the "P x / N" position panel and RaceDirector's own lap counter all stand down while this is running,
// so nothing is drawn twice. Turn `enabled` off and they come back.
//
// Everything is read live: RacePositionTracker for the order, LapTimingManager and RaceDirector for the
// lap, the player car's speed readout, TireModel for wear and FuelTank for the tank. Draft is the car's own
// slipstream tow (PlayerVehicleController.TowFactor), shown in the design's telemetry blue.
public class IronOvalRaceHUD : MonoBehaviour
{
    public static IronOvalRaceHUD Instance { get; private set; }

    [Tooltip("Draw the HUD. Off hands the screen back to the older readouts.")]
    public bool show = true;
    [Tooltip("Rebind to the player car / track this often (s).")]
    public float rebindSeconds = 1f;

    [Header("Meters")]
    [Tooltip("Desktop only: the tyre/draft/fuel/temp plate is drawn one kit step smaller than the rest of the HUD " +
             "(3x -> 2x at 1080p, 4x -> 3x at 1440p), never below this many screen pixels per kit pixel. A phone " +
             "keeps the full size, which is what reads at arm's length; on a monitor it filled the right side.")]
    public int desktopMeterMinScale = 2;

    // Where the meter plate and the speed readout ended up on screen the last time they were drawn (screen
    // pixels; the plate's bottom edge from the top, the readout's top edge from the top). TrackMiniMap fits
    // itself between the two. 0 = not drawn.
    public static float MetersBottom { get; private set; }
    public static float SpeedTop { get; private set; }
    // The whole meter plate on screen as last drawn (screen pixels, after the monitor's scale-down), or null when it
    // was not drawn last frame. PracticeDirector's clock keeps left of it when both are in the top-right corner.
    public static Rect? MetersOnScreen => Time.frameCount - _metersDrawnFrame <= 1 ? MetersRect : (Rect?)null;
    static Rect MetersRect;
    static int _metersDrawnFrame = -10;
    // The rev counter's face on screen the last time it was drawn (screen pixels, IMGUI y-down); zero-sized when
    // it was not (no gearbox: the numeral readout stands in). Held upright, TrackMiniMap lines up over it.
    public static Rect DialRect { get; private set; }

    // A phone held landscape with the touch controls up: the rev counter (or the plain speed readout) stands at the
    // foot of the screen just left of the brake and gas pedals, the tyre/draft/fuel/temp plate at the foot just
    // right of the steering wheel or the left/right buttons, and TrackMiniMap takes the top-right corner at the
    // dial's width. Held upright, or with no touch controls (desktop, a pad on a phone), the corner layout stands -
    // and so it does on a screen too square to fit the plate and the dial side by side between the steering and the
    // pedals (a 4:3 tablet with the wheel up), rather than draw one over the other.
    public static bool LandscapeTouchLayout =>
        TouchDriveControls.Active && Screen.width >= Screen.height
        && TouchDriveControls.SteerControlsRight + PixelGUI.Px(3f * TouchControlGap + MeterPlateKitW + LandscapeDialKit)
           <= TouchDriveControls.BrakeRect.x;

    // Gap (kit px) between the foot-of-screen readouts and the touch controls they stand beside.
    const float TouchControlGap = 12f;
    // Kit px: the meter plate's width (ten cells, CellsWidth(10) = 98, plus its 10 px inset each side, as DrawMeters
    // sizes it) and the landscape rev counter's side.
    const float MeterPlateKitW = 118f;
    const float LandscapeDialKit = 104f;

    // Where the rev counter stands in the landscape touch layout: at the foot of the screen just left of the pedals, its
    // bottom level with theirs. Worked out rather than read off DialRect, so the buttons beside it hold their place
    // while the HUD is put away (the broadcast). Whole screen pixels, so a kit pixel never straddles two.
    static Rect LandscapeDialRect
    {
        get
        {
            var brake = TouchDriveControls.BrakeRect;
            float side = PixelGUI.Px(LandscapeDialKit);
            return new Rect(Mathf.Round(brake.x - PixelGUI.Px(TouchControlGap) - side), Mathf.Round(brake.yMax - side), side, side);
        }
    }

    // The crew chief's headset, the broadcast TV and the team swap buttons in the landscape touch layout: a row along the
    // foot of the screen from the rev counter leftwards, as far as the meter plate (TouchFootRow). `scale` is their
    // canvas's, `buttonSize` one button's side in its UI px. False when the layout is not up or there is no room for even
    // one of them: they then keep to the bottom-right corner, stood on the pedals. Filled headset, TV, team cars.
    public static bool LandscapeButtonRow(float scale, float buttonSize, out TouchFootRow row)
    {
        row = default;
        if (!LandscapeTouchLayout) return false;
        var dial = LandscapeDialRect;
        float gap = Mathf.Round(TouchFootRow.Gap * scale);
        float plateRight = Mathf.Round(TouchDriveControls.SteerControlsRight + PixelGUI.Px(TouchControlGap)) + PixelGUI.Px(MeterPlateKitW);
        row = new TouchFootRow(plateRight + gap, dial.x - gap, dial.yMax, gap);
        return row.Fits(buttonSize * scale);
    }

    // Each owner of buttons in that row says every frame where its own are, for what must keep off them: the steering
    // thumb, the lap timing strip and the prompts along the foot of the screen.
    public enum FootButton { Headset, Tv, Team }
    static readonly TouchRect[] _footButtons = new TouchRect[3];
    static readonly int[] _footButtonFrame = { -10, -10, -10 };

    public static void MarkFootButton(FootButton which, TouchRect at)
    {
        _footButtons[(int)which] = at;
        _footButtonFrame[(int)which] = Time.frameCount;
    }

    // Where they are, as of the last frame.
    public static void FootButtons(List<TouchRect> into)
    {
        into.Clear();
        for (int i = 0; i < _footButtons.Length; i++)
            if (Time.frameCount - _footButtonFrame[i] <= 1) into.Add(_footButtons[i]);
    }

    // The top (screen px from the top) of whichever of them spans any of xMin..xMax; null when none does.
    public static float? FootButtonsTop(float xMin, float xMax)
    {
        float? top = null;
        for (int i = 0; i < _footButtons.Length; i++)
        {
            if (Time.frameCount - _footButtonFrame[i] > 1) continue;
            var b = _footButtons[i];
            if (b.xMax > xMin && b.x < xMax) top = top.HasValue ? Mathf.Min(top.Value, b.y) : b.y;
        }
        return top;
    }

    // The top (screen px from the top) of whichever foot-of-screen readout - rev counter or meter plate, in the
    // landscape touch layout, or the buttons between them - spans any of xMin..xMax, as last drawn; null when none does
    // or the layout is not up. The lap timing strip, centred along the bottom, stands on top of them instead of running
    // under them.
    public static float? FootReadoutTop(float xMin, float xMax)
    {
        float? top = FootButtonsTop(xMin, xMax);
        if (Time.frameCount - _footDrawnFrame > 1) return top;
        if (_footDial.width > 0f && _footDial.xMax > xMin && _footDial.x < xMax)
            top = top.HasValue ? Mathf.Min(top.Value, _footDial.y) : _footDial.y;
        if (_footMeters.width > 0f && _footMeters.xMax > xMin && _footMeters.x < xMax)
            top = top.HasValue ? Mathf.Min(top.Value, _footMeters.y) : _footMeters.y;
        return top;
    }
    static Rect _footDial, _footMeters;
    static int _footDrawnFrame = -10;

    [Header("Caution flag")]
    [Tooltip("Diameter (kit px, even) of the flag dot right of the lap counter on desktop; a phone draws it 1.5x, as its numerals. " +
             "18 plus its 2 px ink ring stands a little taller than the lap's digits (~15 desktop, ~22 phone).")]
    public int flagDotKit = 18;
    [Tooltip("The flag dot's colour under green: a pure, saturated flag green, not the theme's teal Confirm.")]
    public Color greenFlagColor = new Color(0f, 0.8f, 0.1f, 1f);
    [Tooltip("The flag dot's colour under a caution.")]
    public Color cautionFlagColor = new Color(1f, 0.85f, 0.1f, 1f);
    [Tooltip("Blink period (s) of the caution flag.")]
    public float cautionBlinkSeconds = 0.6f;

    [Header("Draft meter")]
    [Tooltip("How fast (1/s) the draft bar eases toward the car's tow. Higher is twitchier.")]
    public float draftEaseRate = 4f;

    Transform _player;
    SplineDriver _spline;
    TireModel _tires;
    FuelTank _fuel;
    EngineGearbox _gearbox;
    PlayerVehicleController _pvc;
    float _rebindTimer;
    float _shownMph;
    float _shownRpm;
    float _shownDraft;
    bool _standDownApplied;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (Instance != null) return;
        var go = new GameObject("IronOvalRaceHUD");
        DontDestroyOnLoad(go);
        go.AddComponent<IronOvalRaceHUD>();
    }

    void Awake()
    {
        useGUILayout = false;   // No GUILayout here: skip IMGUI's layout pass - half the OnGUI calls and the GUILayout garbage each frame (profiled 2026-12-17).
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }

    void OnDestroy() { if (Instance == this) Instance = null; }

    void Update()
    {
        _rebindTimer -= Time.unscaledDeltaTime;
        if (_rebindTimer > 0f) return;
        _rebindTimer = Mathf.Max(0.25f, rebindSeconds);

        Rebind();
        if (show && _player != null) StandDownOlderReadouts();
    }

    // The player has just changed cars: show the new one's readings now rather than at the next rebind.
    public static void RebindNow()
    {
        if (Instance != null) Instance.Rebind();
    }

    void Rebind()
    {
        // The local player's car, driven by them or by Auto for them (PlayerVehicleController.Local). Human alone
        // dropped the car the moment Auto's AI input driver went on it: once the safety car switched its controller
        // off (formation lap, a caution) the HUD let go and never found it again, so POS, LAP and MPH were gone for
        // the rest of the Auto run. Off the registry rather than a scene search — on foot this rebind never latches,
        // so it would otherwise scan the whole paddock four times a second for the entire walk.
        // Asked every time, not only once the car bound is gone: after a swap into a team-mate's (TeamSwitchController) the
        // car left behind races on under the AI, and its tyres, fuel, draft and speed stayed on the screen.
        var local = PlayerVehicleController.Local;
        if (local != null) _pvc = local;
        else if (_pvc != null)
        {
            // Out of the seat (the headset): stay on the car, or the one swapped into from there.
            var swapped = RacePositionTracker.Instance != null ? RacePositionTracker.Instance.PlayerTransform : null;
            if (swapped != null && swapped != _pvc.transform) _pvc = swapped.GetComponent<PlayerVehicleController>();
            if (_pvc != null && !_pvc.isActiveAndEnabled) _pvc = null;
        }
        // The player has the fuel can (PitFuelMan): out of the seat, so Local has no car for them, but the plate is how
        // they watch the tank fill while the can is in - it stays on their car.
        if (_pvc == null && PitFuelMan.Current != null) _pvc = PitFuelMan.Current.CarController;

        _player = _pvc != null ? _pvc.transform : null;
        _spline = _pvc != null ? _pvc.GetComponent<SplineDriver>() : null;
        _tires = _pvc != null ? _pvc.GetComponent<TireModel>() : null;
        _fuel = _pvc != null ? _pvc.GetComponent<FuelTank>() : null;
        _gearbox = _pvc != null ? _pvc.GetComponent<EngineGearbox>() : null;
    }

    // The older readouts covered the same three numbers in three different visual languages. This owns
    // them now, so they're switched off once rather than fought with every frame.
    void StandDownOlderReadouts()
    {
        // The tracker and director are re-told every rebind: GridSpawner creates the director after the
        // player car exists, and this HUD outlives scene loads, so a one-shot stand-down missed both and
        // left RaceDirector's lap box drawn under the position numerals.
        var tracker = RacePositionTracker.Instance;
        if (tracker != null) tracker.showHud = false;

        var director = RaceDirector.Instance;
        if (director != null) director.drawLapCounter = false;

        if (_standDownApplied) return;
        _standDownApplied = true;

        var dial = FindFirstObjectByType<SpeedometerUI>();
        if (dial != null)
        {
            var canvas = dial.GetComponentInParent<Canvas>();
            if (canvas != null) canvas.gameObject.SetActive(false);
            else dial.gameObject.SetActive(false);
        }
    }

    // True while this HUD owns the speed readout, so the authored SpeedometerUI dial keeps itself hidden. Not gated on
    // a bound car: the dial must not flash up in the second before the first rebind finds one.
    public static bool ReplacesSpeedometer => Instance != null && Instance.isActiveAndEnabled && Instance.show;

    // True while this HUD is drawing its own lap count, so RaceDirector can hold its box back even in the
    // frames before the next rebind reaches it.
    public static bool DrawsLapCount =>
        Instance != null && Instance.isActiveAndEnabled && Instance.show && Instance._player != null;

    void OnGUI()
    {
        // Once the results are up the race is over, and none of its readouts belong over the classification.
        if (!show || _player == null || RaceDirector.InResults)
        { MetersBottom = SpeedTop = 0f; DialRect = default; return; }
        if (RacePauseMenu.IsPaused || PhoneUI.IsOpen) return;

        _footDial = _footMeters = default;
        _lapRect = _posRect = default;
        _lapLineRight = _lapLineMidY = 0f;
        if (LandscapeTouchLayout) _footDrawnFrame = Time.frameCount;

        _handheldColumnTop = HandheldColumnTop();
        DrawLapBlock();
        DrawPositionBlock();
        DrawSpeedBlock();
        DrawMeters();
        DrawCautionFlag();
    }

    // ------------------------------------------------------------------ blocks

    void DrawPositionBlock()
    {
        var tracker = RacePositionTracker.Instance;
        int pos = tracker != null ? tracker.PlayerPosition : 0;
        int field = tracker != null ? tracker.FieldSize : 0;
        if (pos <= 0) return;

        _posRect = DrawReadoutBlock(1, "POS", pos.ToString(), "/" + Mathf.Max(field, pos), out _, out _);
    }

    // The lap, over the position in the same layout: small "LAP" - "STAGE 1" or "STAGE 2" while one is being run - the lap in the big numerals, "/200" beside it, and
    // the flag dot after that (DrawCautionFlag). Practice and open-ended sessions have no total, so just the lap. A
    // race reads "-" until the green: the pace lap is not lap one. During a stage the lap is out of the one it ends on,
    // with the race distance after it: "14/18(67)".
    void DrawLapBlock()
    {
        int lap = CurrentLap(out int total);
        if (lap == 0) return;
        int stageEnd = RaceDirector.CurrentStage > 0 ? RaceDirector.Instance.StageEndLap : 0;
        // Over the line at the end of a stage, the stage is not closed until the main group is home: no "19/18" meanwhile.
        if (stageEnd > 0) lap = Mathf.Min(lap, stageEnd);
        _lapRect = DrawReadoutBlock(0, LapCaption, lap < 0 ? "-" : lap.ToString(), LapSuffix(stageEnd, total),
                                    out _lapLineRight, out _lapLineMidY);
    }

    static string LapSuffix(int stageEnd, int total) =>
        total <= 0 ? null : stageEnd > 0 ? $"/{stageEnd}({total})" : "/" + total;

    static string LapCaption => RaceDirector.CurrentStage switch { 1 => "STAGE 1", 2 => "STAGE 2", _ => "LAP" };

    // Where the LAP and POS readouts were drawn this frame (screen px; zero-sized when not drawn), for RacePromptBox to
    // clear the pair (UprightTopBottom); and the right end and middle of the lap's numerals line, where the flag dot goes.
    Rect _lapRect, _posRect;
    float _lapLineRight, _lapLineMidY;

    // A phone held upright (the swing camera): the tyre/draft/fuel/temp plate goes up in the top-right corner.
    static bool UprightPhone => PixelGUI.Handheld && Screen.height > Screen.width;

    // One of the two top-left readouts (row 0 = LAP, row 1 = POS). Caption, numerals and suffix are all pure white (not
    // the theme's cream text or its dim beige), each on the ink hard shadow so the small text still reads over pale
    // concrete. Returns the block's rect, caption to suffix; `lineRight` / `lineMidY` are the numerals line's right end
    // (suffix and shadow included) and the middle of its digits, screen px.
    //
    // Desktop: the caption sits in a column to the left, level with the numerals' cap tops.
    // Phone (PixelGUI.Handheld): everything is bigger — the 8 px Silkscreen caption was unreadable in the hand —
    // so the caption goes ABOVE the numerals instead of beside them, from the top-left corner down
    // (HandheldColumnTop).
    static Rect DrawReadoutBlock(int row, string caption, string numeral, string suffix, out float lineRight, out float lineMidY)
    {
        float x = PixelGUI.Px(10f);
        bool hasSuffix = !string.IsNullOrEmpty(suffix);
        if (!PixelGUI.Handheld)
        {
            // Measured off a 1080p frame, the big monogram digits' tops sit Px(4) into their rect and Silkscreen's
            // caps Px(3.7) into theirs, so drawing both at the same y puts them within a screen pixel of each other.
            float y = PixelGUI.Px(row == 0 ? 8f : 44f);
            Shadowed(x, y, caption, PixelGUI.HeadingSmall, PixelGUI.Px(1f));
            NumeralWithSuffix(x + LabelColumnW, y, numeral, suffix);
            lineRight = x + LabelColumnW + Measure(PixelGUI.Display, numeral) + PixelGUI.Px(2f)
                        + (hasSuffix ? PixelGUI.Px(2f) + Measure(PixelGUI.Row, suffix) : 0f);
            // Digits ~15 kit px tall (monogram at two cells), tops Px(4) in.
            lineMidY = y + PixelGUI.Px(DesktopDigitMid);
            return new Rect(x, y, lineRight - x, BlockH);
        }

        EnsureHandheldStyles();
        float top = _handheldColumnTop + PixelGUI.Px(row * HandheldRowPitch);
        Shadowed(x, top, caption, _phoneCaption, PixelGUI.Px(2f));
        NumeralWithSuffix(x, top + PixelGUI.Px(HandheldNumeralDrop), numeral, suffix,
                          _phoneNumerals, _phoneSuffix, HandheldSuffixDrop, 3f);
        lineRight = x + HandheldLineWidth(numeral, suffix);
        lineMidY = top + PixelGUI.Px(HandheldNumeralDrop + HandheldDigitMid);
        float w = Mathf.Max(Measure(_phoneCaption, caption) + PixelGUI.Px(2f), lineRight - x);
        return new Rect(x, top, w, PixelGUI.Px(HandheldBlockH));
    }

    // A phone's numerals line, numerals to the end of the suffix and its shadow, screen px.
    static float HandheldLineWidth(string numeral, string suffix) =>
        Measure(_phoneNumerals, numeral) + PixelGUI.Px(3f)
        + (string.IsNullOrEmpty(suffix) ? 0f : PixelGUI.Px(2f) + Measure(_phoneSuffix, suffix));

    // A phone's LAP / POS column top this frame (screen px), set before either is drawn.
    static float _handheldColumnTop;

    // Up in the top-left corner (Josh, 2026-12-16: "pushed up into the top corner as they were before"). Held upright
    // with the touch controls up, their top row (PIT / LIMIT, pause, Auto) runs across the top from ~112 kit px in, and a
    // three-digit lap with its "/200" and the flag dot can reach it: then, and only then, the column starts under the
    // row instead. Judged on the widest lap this race can show (every digit of the total, at least two), not the lap
    // now, so the column does not jump down at lap 100.
    float HandheldColumnTop()
    {
        float corner = PixelGUI.Px(8f);
        if (!PixelGUI.Handheld || !UprightPhone || !TouchDriveControls.Active) return corner;
        EnsureHandheldStyles();
        int lap = CurrentLap(out int total);
        int digits = Mathf.Max(2, Mathf.Max(total, lap).ToString().Length);
        int stageEnd = RaceDirector.HasStages ? RaceDirector.Instance.LastStageEndLap : 0;
        float right = PixelGUI.Px(10f) + HandheldLineWidth(new string('8', digits), LapSuffix(stageEnd, total))
                      + FlagDotGap + PixelGUI.Px(FlagDotKit + 2) + PixelGUI.Px(UprightUnderRowGap);
        if (RaceDirector.HasStages)
            right = Mathf.Max(right, PixelGUI.Px(10f + 2f + UprightUnderRowGap) + Measure(_phoneCaption, "STAGE 2"));
        if (right <= TouchDriveControls.TopRowLeft) return corner;
        return Mathf.Max(corner, Mathf.Ceil(TouchDriveControls.TvSlot.yMax + PixelGUI.Px(UprightUnderRowGap)));
    }

    // POS and LAP share one column, as wide as the wider of the two plus a gap, so the two numbers start at the
    // same x and read as a column. A race with stages keeps room for "STAGE 2" to the end, so they never move.
    static float LabelColumnW =>
        Mathf.Max(Measure(PixelGUI.HeadingSmall, "POS"),
                  Measure(PixelGUI.HeadingSmall, RaceDirector.HasStages ? "STAGE 2" : "LAP")) + PixelGUI.Px(3f);

    // Phone sizes, all whole multiples of each face's own cell so nothing is resampled soft: the Silkscreen
    // caption at two cells (16, the handheld body size — Docs/Type-Scale.md), the numerals at three cells of the
    // display face (1.5x the desktop's two), the suffix at two cells of the data face (2x the desktop's one).
    static GUIStyle _phoneCaption, _phoneNumerals, _phoneSuffix;
    static int _phoneStylesKey = -1;
    // Kit px, measured off the faces' glyph metrics (monogram 48: digits ~22 tall, baseline ~32 into the rect;
    // Silkscreen 16: caps ~11 tall, baseline ~16 into the rect): numerals start under the caption with ~6 px clear,
    // the suffix's baseline sits a touch below the numerals' (as on desktop), and the next block starts ~6 px below.
    const float HandheldNumeralDrop = 12f;
    const float HandheldSuffixDrop = 16f;
    const float HandheldRowPitch = 52f;
    // Kit px from a phone block's top to the foot of its suffix and shadows (numeral baseline ~44, shadow 3 under it),
    // plus a little: the prompts clear the column by it (UprightTopBottom).
    const float HandheldBlockH = 50f;
    // Kit px from the numerals' rect top to the middle of their digits, where the flag dot centres: phone (monogram 48,
    // digits ~22 tall from ~10 in) and desktop (monogram 32, digits ~15 tall from ~4 in).
    const float HandheldDigitMid = 21f;
    const float DesktopDigitMid = 11f;
    // Kit px: the room the readout column keeps from the touch controls' top row - below it, or left of it.
    const float UprightUnderRowGap = 8f;

    static void EnsureHandheldStyles()
    {
        var cap = PixelGUI.HeadingSmall;
        var num = PixelGUI.Display;
        var data = PixelGUI.Data;
        // Rebuilt whenever PixelGUI rebuilds its own (theme or scale change): its font sizes key the cache.
        int key = cap.fontSize * 1000003 ^ num.fontSize * 1009 ^ data.fontSize;
        if (_phoneCaption != null && _phoneStylesKey == key && _phoneCaption.font == cap.font
            && _phoneNumerals.font == num.font && _phoneSuffix.font == data.font) return;
        _phoneStylesKey = key;
        _phoneCaption = new GUIStyle(cap) { fontSize = cap.fontSize * 2, alignment = TextAnchor.UpperLeft, wordWrap = false };
        // Display is two cells of its face; three cells is the same face 1.5x up, still on its grid.
        _phoneNumerals = new GUIStyle(num) { fontSize = num.fontSize / 2 * 3, wordWrap = false };
        _phoneSuffix = new GUIStyle(data) { fontSize = data.fontSize * 2, alignment = TextAnchor.UpperLeft, wordWrap = false };
    }

    // ------------------------------------------------------------------ rev counter

    // A rev counter in the bottom-right corner, drawn in code rather than from a sprite so its numbering fits the
    // car: Draftmaster.Sim.RevDialScale turns the car's own VehicleInfo rev range (maxRpm, shiftUpRpm) into
    // numerals in thousands, a round top end and a red band, and the face is rasterised from that whenever the
    // range changes — a Cup car reads 0-10, a low-revving engine 0-3.5 in halves. The face and needle are drawn
    // into textures at the kit's own resolution (104 px landscape, 128 upright) and blown up by PixelGUI's whole
    // number scale with point filtering, so every edge lands on a screen pixel; the numerals are the kit's
    // Silkscreen face, sharp at any scale. Road speed stays as the readout under the hub (pit-lane limits are
    // in mph). A car with no gearbox falls back to the plain numeral speed readout.
    static readonly Color DialReadoutInk = new Color32(0x12, 0x14, 0x1C, 0xFF); // readout on the white face
    static readonly Color32 DialBezel = new Color32(0x1E, 0x22, 0x30, 0xFF);
    static readonly Color32 DialRim = new Color32(0x8A, 0x90, 0xA0, 0xFF);
    static readonly Color32 DialFace = new Color32(0xFF, 0xFF, 0xFF, 0xFF);
    static readonly Color32 DialTick = new Color32(0x12, 0x14, 0x1C, 0xFF);
    static readonly Color32 DialRed = new Color32(0xD8, 0x34, 0x2B, 0xFF);
    static readonly Color32 DialNeedle = new Color32(0xE8, 0x45, 0x2C, 0xFF);
    static readonly Color32 DialHub = new Color32(0x1E, 0x22, 0x30, 0xFF);
    static readonly Color32 DialClear = new Color32(0, 0, 0, 0);

    // How far (640x360 UI px) the corner buttons — headset, TV, Auto, team swaps — step left of where they were
    // authored (92 px in from the right) so they clear the 104 px dial at 12 px in, with a 6 px gap. Added at
    // placement rather than to the serialized corners, which RaceScene's saved values would override.
    // A landscape phone stands them beside the dial instead (LandscapeButtonRow).
    public const float DialCornerClearance = 32f;

    static Font _readoutFont;
    static GUIStyle _readoutStyle, _numeralStyle;
    static int _readoutPt, _numeralPt;

    // Face: rebuilt when the dial size or the car's rev range changes. Needle: rebuilt when its whole-degree
    // angle changes, on a clear canvas the same size as the face.
    static Texture2D _faceTex, _needleTex;
    static Color32[] _needlePixels;
    static int _faceKit;
    static RevDialScale _faceScale;
    static int _needleDeg = int.MinValue;

    // Speed and revs in the bottom-right corner, standing on top of the touch pedals on a phone as the headset does.
    void DrawSpeedBlock()
    {
        if (_pvc == null) return;

        float mph = SpeedMps() * 2.237f;
        _shownMph = Mathf.Lerp(_shownMph, mph, 1f - Mathf.Exp(-12f * Time.unscaledDeltaTime));

        var info = _gearbox != null ? (_gearbox.vehicleInfo != null ? _gearbox.vehicleInfo : _pvc.vehicleInfo) : null;
        if (info == null)
        {
            // No engine to read: the plain numeral readout, so speed never disappears.
            string text = Mathf.RoundToInt(_shownMph).ToString();
            float w = Measure(PixelGUI.Display, text) + PixelGUI.Px(2f) + Measure(PixelGUI.Row, "MPH");
            float tx = Screen.width - PixelGUI.Px(8f) - w;
            float ty = Screen.height - PixelGUI.Px(8f) - BlockH - TouchDriveControls.PedalsTopFromBottom;
            // Landscape phone: at the foot of the screen beside the pedals, where the dial would be.
            if (LandscapeTouchLayout)
            {
                var brake = TouchDriveControls.BrakeRect;
                tx = Mathf.Round(brake.x - PixelGUI.Px(TouchControlGap) - w);
                ty = Mathf.Round(brake.yMax - BlockH);
                _footDial = new Rect(tx, ty, w, BlockH);
            }
            SpeedTop = ty;
            DialRect = default;
            NumeralWithSuffix(tx, ty, text, "MPH");
            return;
        }

        _shownRpm = Mathf.Lerp(_shownRpm, _gearbox.Rpm, 1f - Mathf.Exp(-20f * Time.unscaledDeltaTime));

        bool upright = Screen.height > Screen.width;
        bool besidePedals = LandscapeTouchLayout;
        // Desktop: as wide as the tyre/draft/fuel/temp plate above it - the plate's own kit width, drawn one kit step
        // down the way the plate is (MeterScale), so the two are the same width to the screen pixel and stay crisp.
        bool desktop = !PixelGUI.Handheld && !upright && !besidePedals;
        int kit = desktop ? Mathf.RoundToInt(MeterPlateWidth() / PixelGUI.Scale) : upright ? 128 : 104;
        float k = desktop ? MeterScale() : 1f;
        var scale = RevDialScale.For(info.maxRpm, info.shiftUpRpm);
        EnsureFace(kit, scale);

        float side = PixelGUI.Px(kit);
        // Desktop: right edge in line with the plate's (Px(8) in).
        float x = Screen.width - PixelGUI.Px(desktop ? 8f : upright ? 16f : 12f) - side;
        float y = Screen.height - PixelGUI.Px(upright ? 12f : 10f) - side - TouchDriveControls.PedalsTopFromBottom;
        // Landscape phone: at the foot of the screen just left of the pedals, its bottom level with theirs, rather
        // than up in the corner on top of them.
        if (besidePedals)
        {
            var at = LandscapeDialRect;
            x = at.x;
            y = at.y;
        }
        // Whole screen pixels, so a kit pixel never straddles two.
        x = Mathf.Round(x); y = Mathf.Round(y);

        var rect = new Rect(x, y, side, side);
        // Scaled about its bottom-right corner, so it stays tucked in that corner.
        var savedMatrix = GUI.matrix;
        if (k < 1f) GUIUtility.ScaleAroundPivot(new Vector2(k, k), new Vector2(rect.xMax, rect.yMax));
        // Where it lands on screen, for the track map and the corner buttons to line up against.
        var onScreen = new Rect(rect.xMax - side * k, rect.yMax - side * k, side * k, side * k);
        SpeedTop = onScreen.y;
        DialRect = onScreen;
        if (besidePedals) _footDial = rect;
        var prevColour = GUI.color;

        // No drop shadow: the face stands on the track by its own bezel.
        GUI.color = Color.white;
        GUI.DrawTexture(rect, _faceTex);

        DrawNumerals(rect, kit, scale);
        DrawReadout(rect, kit, Mathf.RoundToInt(_shownMph).ToString());

        EnsureNeedle(kit, Mathf.RoundToInt(scale.Degrees(_shownRpm)));
        GUI.DrawTexture(rect, _needleTex);

        GUI.color = prevColour;
        GUI.matrix = savedMatrix;
    }

    // Dial geometry in kit px, all from the 104 px design: bezel 3, rim 1, red band 4 wide set 5 in, ticks
    // hanging off the inside of the band, numerals on a ring inside the ticks.
    static float DialK(int kit) => kit / 104f;
    static float RimOuter(int kit) => kit * 0.5f;
    static float TickOuter(int kit) => RimOuter(kit) - 5f * DialK(kit);
    static float NumeralRing(int kit) => TickOuter(kit) - 14f * DialK(kit);

    static void EnsureFace(int kit, RevDialScale scale)
    {
        if (_faceTex != null && _faceKit == kit && SameScale(_faceScale, scale)) return;
        _faceKit = kit;
        _faceScale = scale;
        if (_faceTex == null || _faceTex.width != kit)
        {
            if (_faceTex != null) Destroy(_faceTex);
            _faceTex = NewDialTexture(kit, "RevCounterFace");
        }

        float k = DialK(kit);
        float c = kit * 0.5f;
        float rOut = RimOuter(kit);
        float rBezel = rOut - 3f * k;
        float rRim = rBezel - 1f * k;
        float tickOut = TickOuter(kit);
        float bandIn = tickOut - 4f * k;
        float redFromDeg = scale.Degrees(scale.RedFromRpm);
        float redToDeg = scale.Degrees(scale.TopRpm);

        var px = new Color32[kit * kit];
        for (int row = 0; row < kit; row++)
        {
            float dy = c - (kit - 1 - row + 0.5f);   // up positive; texture row 0 is the bottom
            for (int col = 0; col < kit; col++)
            {
                float dx = col + 0.5f - c;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                Color32 col32;
                if (r > rOut) col32 = DialClear;
                else if (r > rBezel) col32 = DialBezel;
                else if (r > rRim) col32 = DialRim;
                else
                {
                    col32 = DialFace;
                    float deg = Mathf.Atan2(dx, dy) * Mathf.Rad2Deg;   // clockwise from up
                    if (r >= bandIn && r <= tickOut && deg >= redFromDeg && deg <= redToDeg) col32 = DialRed;
                }
                px[row * kit + col] = col32;
            }
        }

        // Ticks, stamped as pixel lines rather than tested per pixel: a thin ray sampled at pixel centres breaks
        // into dots on the diagonals. Every minor step; majors twice as long and two pixels wide.
        int tickCount = Mathf.RoundToInt(scale.TopRpm / scale.MinorStep) + 1;
        for (int i = 0; i < tickCount; i++)
        {
            float rpm = i * scale.MinorStep;
            bool major = Mathf.Abs(rpm / scale.MajorStep - Mathf.Round(rpm / scale.MajorStep)) < 1e-3f;
            float a = scale.Degrees(rpm) * Mathf.Deg2Rad;
            float s = Mathf.Sin(a), co = Mathf.Cos(a);
            float rIn = tickOut - (major ? 8f : 4f) * k;
            int width = Mathf.Max(1, Mathf.RoundToInt((major ? 2f : 1f) * k));
            for (float along = rIn; along <= tickOut - 0.25f; along += 0.25f)
                for (int wv = 0; wv < width; wv++)
                {
                    float off = wv - (width - 1) * 0.5f;
                    // Point in texture space (y up): along the ray, nudged sideways for width.
                    float fx = c + along * s + off * co;
                    float fy = c + along * co - off * s;
                    int ix = Mathf.FloorToInt(fx), iy = Mathf.FloorToInt(fy);
                    if (ix < 0 || iy < 0 || ix >= kit || iy >= kit) continue;
                    px[iy * kit + ix] = DialTick;
                }
        }
        _faceTex.SetPixels32(px);
        _faceTex.Apply(false);
    }

    static void EnsureNeedle(int kit, int deg)
    {
        if (_needleTex != null && _needleTex.width == kit && _needleDeg == deg) return;
        _needleDeg = deg;
        if (_needleTex == null || _needleTex.width != kit)
        {
            if (_needleTex != null) Destroy(_needleTex);
            _needleTex = NewDialTexture(kit, "RevCounterNeedle");
            _needlePixels = new Color32[kit * kit];
        }

        float k = DialK(kit);
        float c = kit * 0.5f;
        float a = deg * Mathf.Deg2Rad;
        float s = Mathf.Sin(a), co = Mathf.Cos(a);
        float tip = TickOuter(kit) - 1f * k;
        float tail = -7f * k;
        float halfW = 1.4f * k;
        float hub = 5f * k;
        float hubDot = 1.6f * k;

        for (int row = 0; row < kit; row++)
        {
            float dy = c - (kit - 1 - row + 0.5f);
            for (int col = 0; col < kit; col++)
            {
                float dx = col + 0.5f - c;
                float r2 = dx * dx + dy * dy;
                Color32 col32 = DialClear;
                float along = dx * s + dy * co;
                float perp = Mathf.Abs(dx * co - dy * s);
                // Tapers from full width at the hub to one pixel at the tip.
                float w = Mathf.Lerp(halfW, 0.75f, Mathf.Clamp01(along / tip));
                if (along >= tail && along <= tip && perp <= w) col32 = DialNeedle;
                if (r2 <= hub * hub) col32 = DialHub;
                if (r2 <= hubDot * hubDot) col32 = DialRim;
                _needlePixels[row * kit + col] = col32;
            }
        }
        _needleTex.SetPixels32(_needlePixels);
        _needleTex.Apply(false);
    }

    static bool SameScale(RevDialScale a, RevDialScale b) =>
        a.TopRpm == b.TopRpm && a.MajorStep == b.MajorStep && a.MinorStep == b.MinorStep && a.RedFromRpm == b.RedFromRpm;

    static Texture2D NewDialTexture(int kit, string name) =>
        new Texture2D(kit, kit, TextureFormat.RGBA32, false)
        {
            name = name,
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
            hideFlags = HideFlags.DontSave,
        };

    // The numerals, generated from the scale each frame: thousands on a ring inside the ticks, red from the
    // redline up, and "x1000" above the hub so the units are never a guess.
    static void DrawNumerals(Rect dial, int kit, RevDialScale scale)
    {
        int pt = PixelGUI.HeadingSmall.fontSize;
        if (_numeralStyle == null || _numeralPt != pt)
        {
            _numeralPt = pt;
            _numeralStyle = new GUIStyle(PixelGUI.HeadingSmall)
            {
                alignment = TextAnchor.MiddleCenter,
                clipping = TextClipping.Overflow,
                wordWrap = false,
                richText = false,
            };
        }

        float px = PixelGUI.Scale;
        float c = kit * 0.5f;
        float ring = NumeralRing(kit);
        float h = PixelGUI.LineH;
        float w = PixelGUI.Px(24f);
        for (int i = 0; i < scale.MajorCount; i++)
        {
            float rpm = i * scale.MajorStep;
            float a = scale.Degrees(rpm) * Mathf.Deg2Rad;
            // Centre on a whole kit pixel, so every numeral sits on the same pixel grid as the face.
            float kx = Mathf.Round(c + ring * Mathf.Sin(a));
            float ky = Mathf.Round(c - ring * Mathf.Cos(a));
            _numeralStyle.normal.textColor = rpm >= scale.RedFromRpm - 1f ? (Color)DialRed : DialReadoutInk;
            GUI.Label(new Rect(dial.x + kx * px - w * 0.5f, dial.y + ky * px - h * 0.5f, w, h),
                      DialLabel(scale, rpm), _numeralStyle);
        }

        _numeralStyle.normal.textColor = new Color(DialReadoutInk.r, DialReadoutInk.g, DialReadoutInk.b, 0.6f);
        float capY = Mathf.Round(kit * 0.36f);
        GUI.Label(new Rect(dial.x, dial.y + capY * px - h * 0.5f, dial.width, h), "x1000", _numeralStyle);
    }

    static void DrawReadout(Rect dial, float dialKit, string text)
    {
        // The kit's data face (monogram), not Pixelify Sans: Pixelify's 2, 5 and 8 are near enough the same shape at
        // this size that the speed was a guess. A bitmap face is drawn on its own pixel cell (monogram 16) and any
        // other size resamples it soft, so the nearest whole cell to the design's size, never less than one.
        var face = PixelGUI.Data.font;
        if (face == null) face = Resources.Load<Font>("Fonts/PixelifySans-Bold");
        int cell = PixelGUI.FontCell(face, 16);
        // A phone on a half step has no whole cell to land on: one cell at its own scale, the size 2x phones come to.
        float s = PixelGUI.Scale;
        int pt = s != Mathf.Floor(s) ? Mathf.RoundToInt(cell * s)
               : Mathf.Max(1, Mathf.RoundToInt(14f * dialKit / 100f * s / cell)) * cell;
        if (_readoutStyle == null || _readoutPt != pt || _readoutFont != face)
        {
            _readoutPt = pt;
            _readoutFont = face;
            _readoutStyle = new GUIStyle
            {
                font = face != null ? face : PixelGUI.Display.font,
                fontSize = pt,
                alignment = TextAnchor.MiddleCenter,
                clipping = TextClipping.Overflow,
            };
            _readoutStyle.normal.textColor = DialReadoutInk;
        }
        float h = pt * 1.4f;
        GUI.Label(new Rect(dial.x, dial.y + dial.height * 0.74f - h * 0.5f, dial.width, h), text, _readoutStyle);

        // "MPH" small under the readout, in the numerals' face.
        if (_numeralStyle == null) return;
        _numeralStyle.normal.textColor = new Color(DialReadoutInk.r, DialReadoutInk.g, DialReadoutInk.b, 0.6f);
        float lh = PixelGUI.LineH;
        float my = Mathf.Round(dialKit * 0.88f) * PixelGUI.Scale;
        GUI.Label(new Rect(dial.x, dial.y + my - lh * 0.5f, dial.width, lh), "MPH", _numeralStyle);
    }

    // Height of a numeral block: the big numerals' 30 px rect, with the smaller suffix sitting low beside them.
    static float BlockH => PixelGUI.Px(14f) + PixelGUI.DataLineH;

    // The HUD's one readout layout: big shadowed numerals, then a smaller suffix sitting low beside them, both
    // white. The desktop sizes by default; the phone's POS/LAP pass their own bigger styles.
    static void NumeralWithSuffix(float x, float y, string numeral, string suffix)
        // Row is middle-anchored: its rect keeps the DataLineH height it was laid out with.
        => NumeralWithSuffix(x, y, numeral, suffix, PixelGUI.Display, PixelGUI.Row, 14f, 2f, PixelGUI.DataLineH);

    static void NumeralWithSuffix(float x, float y, string numeral, string suffix,
                                  GUIStyle big, GUIStyle small, float suffixDropKit, float shadowKit,
                                  float suffixRectH = 0f)
    {
        float bigW = Measure(big, numeral);
        Shadowed(x, y, numeral, big, PixelGUI.Px(shadowKit));
        if (string.IsNullOrEmpty(suffix)) return;
        // Half the numerals' shadow: a thinner face wants a thinner shadow, but it still needs one in white.
        Shadowed(x + PixelGUI.Px(2f) + bigW, y + PixelGUI.Px(suffixDropKit), suffix, small,
                 PixelGUI.Px(Mathf.Max(1f, Mathf.Floor(shadowKit * 0.5f))), suffixRectH);
    }

    // Tyre life, draft, fuel and engine temperature, as the design's cell rows: alarm red for the rubber, telemetry blue for
    // the tow, gold for the tank. Sits on the right, under where the track map lives - or, on a landscape phone, at
    // the foot of the screen beside the steering.
    void DrawMeters()
    {
        // Sized from what goes in it rather than from a round number: a ten-cell row is CellsWidth(10)
        // across and the plate's frame and margin take Px(10) off each side, so a Px(92) plate was always
        // narrower than the rows drawn inside it.
        float inset = PixelGUI.Px(4f) + PixelGUI.Px(6f);
        float w = MeterPlateWidth();
        // The row labels a size up on a phone or tablet, as every prompt is (PixelGUI.MustRead); the plate and its
        // cells stay at the HUD's own scale. The style is the bigger scale's own GUIStyle, kept by PixelGUI, so it
        // holds its size once the scope closes. Desktop: the same style and line as ever.
        GUIStyle label;
        float labelH;
        using (PixelGUI.MustRead())
        {
            label = PixelGUI.HeadingSmall;
            labelH = PixelGUI.LineH;
        }
        // Four label + row sections, a Px(4) gap between each, and the same Px(2) of slack at the foot.
        float h = inset * 2f + 4f * labelH + 4f * PixelGUI.CellsHeight + PixelGUI.Px(14f);
        float x = Screen.width - w - PixelGUI.Px(8f);
        float y = PixelGUI.Px(96f);
        // On a desktop, up in the top-right corner as on a phone held upright (Josh, 2026-12-17): the caution flag it
        // stood under is a dot by the LAP readout now, so the corner is free. The practice clock moves left of it.
        if (!PixelGUI.Handheld) y = PixelGUI.Px(8f);
        bool inCorner = false;
        // Held upright (swing camera), lower: the touch controls' top row runs above this corner.
        if (Screen.height > Screen.width)
            y = Mathf.Round(Draftmaster.Controls.DriveOrientation.UprightMetersTop(
                y, TouchDriveControls.Active ? TouchDriveControls.TvSlot.yMax : 0f, PixelGUI.Scale));
        // On a phone, up in the top-right corner instead - the flag that held it is now a dot by the LAP readout - level with
        // the top row beside Auto wherever the plate clears it, and under the row where it would not.
        if (UprightPhone)
        {
            bool controls = TouchDriveControls.Active;
            var row = controls ? TouchDriveControls.TvSlot : default;
            y = Mathf.Round(Draftmaster.Controls.DriveOrientation.UprightCornerMetersTop(
                PixelGUI.Px(8f), x, controls, row.y, row.x, y, out inCorner));
        }
        // Landscape phone: at the foot of the screen just right of the steering (wheel or left/right buttons), its
        // bottom level with the pedals', leaving the top-right corner to the track map. A phone draws it at full
        // size (MeterScale 1), so nothing below scales it away from this spot.
        if (LandscapeTouchLayout)
        {
            x = Mathf.Round(TouchDriveControls.SteerControlsRight + PixelGUI.Px(TouchControlGap));
            y = Mathf.Round(TouchDriveControls.BrakeRect.yMax - h);
            _footMeters = new Rect(x, y, w, h);
        }

        // Smaller on a monitor, pinned at its top-right corner so it stays in the corner.
        float k = MeterScale();
        var savedMatrix = GUI.matrix;
        if (k < 1f) GUIUtility.ScaleAroundPivot(new Vector2(k, k), new Vector2(x + w, y));
        MetersBottom = y + h * k;
        MetersRect = new Rect(x + w - w * k, y, w * k, h * k);
        _metersDrawnFrame = Time.frameCount;
        if (UprightPhone) MarkUprightTop(inCorner ? MetersBottom : 0f);

        PixelGUI.Panel(new Rect(x, y, w, h));
        var c = PixelGUI.PanelContent(new Rect(x, y, w, h), 6f);

        float cy = c.y;
        var prev = label.normal.textColor;
        // The rows are the authored ten-cell width or whatever the plate has room for, whichever is
        // smaller — never simply the content box, which would stretch a row past its own boxes the day
        // the plate is sized off anything but the row.
        float rowW = Mathf.Min(c.width, PixelGUI.CellsWidth(10));

        label.normal.textColor = PixelGUI.Danger;
        GUI.Label(new Rect(c.x, cy, c.width, labelH), "Tire", label);
        cy += labelH;
        float life = _tires != null ? 1f - Mathf.Clamp01(Mathf.Max(_tires.FrontWear, _tires.RearWear)) : 1f;
        PixelGUI.Cells(new Rect(c.x, cy, rowW, PixelGUI.CellsHeight), Mathf.RoundToInt(life * 10f), 10,
                       life > 0.66f ? PixelGUI.Confirm : life > 0.33f ? PixelGUI.Gold : PixelGUI.Danger);
        cy += PixelGUI.CellsHeight + PixelGUI.Px(4f);

        label.normal.textColor = PixelGUI.Info;
        GUI.Label(new Rect(c.x, cy, c.width, labelH), "Draft", label);
        cy += labelH;
        PixelGUI.Cells(new Rect(c.x, cy, rowW, PixelGUI.CellsHeight),
                       Mathf.RoundToInt(Draft01() * 10f), 10, PixelGUI.Info);
        cy += PixelGUI.CellsHeight + PixelGUI.Px(4f);

        // Fuel left in the tank. A car without a FuelTank reads full, as a car without a TireModel reads
        // fresh rubber.
        label.normal.textColor = PixelGUI.Gold;
        // The litres beside the word: a practice load (CarSetup) can be only a cell or two of the 76 L tank,
        // and the number is what visibly counts down.
        string fuelCaption = _fuel != null ? $"Fuel {Mathf.CeilToInt(_fuel.fuelLitres)} L" : "Fuel";
        GUI.Label(new Rect(c.x, cy, c.width, labelH), fuelCaption, label);
        cy += labelH;
        float fuel = _fuel != null ? _fuel.Fraction : 1f;
        // A cell stays lit while any of its tenth is left, so the last one goes out when the tank is dry.
        int fuelCells = Mathf.Clamp(Mathf.CeilToInt(fuel * 10f - 1e-3f), 0, 10);
        // Alarm red: the last fifth of a race tank; in practice and qualifying, where a load is a few litres of
        // the 100 L tank from the start, the last 3 L.
        bool fuelLow = _fuel != null && !_fuel.Planned ? _fuel.fuelLitres <= 3f : fuel <= 0.2f;
        // Flashes from FuelFlashLitres down, at the Temp row's pinned-gauge cadence: time to think about pitting.
        bool fuelFlashOff = _fuel != null && _fuel.fuelLitres <= FuelFlashLitres
                            && Mathf.Repeat(Time.unscaledTime, 0.4f) >= 0.2f;
        PixelGUI.Cells(new Rect(c.x, cy, rowW, PixelGUI.CellsHeight), fuelFlashOff ? 0 : fuelCells, 10,
                       fuelLow ? PixelGUI.Danger : PixelGUI.Gold);
        cy += PixelGUI.CellsHeight + PixelGUI.Px(4f);

        // Engine temperature (EngineTemp): three bars idling in the box (already warm), climbing with how hard the
        // engine works, full at MaxC. Amber once it runs hot - back off the bumper or find clean air - and alarm red
        // when it is losing power. Pinned full it flashes: the throttle is now counting down to a blown engine
        // (EngineTemp.BlowSeconds). Blown, the row says so.
        bool live = _pvc != null && _pvc.isActiveAndEnabled;
        float tempC = live ? _pvc.EngineTempC : Draftmaster.Sim.EngineTemp.NormalC;
        bool blown = _pvc != null && _pvc.EngineBlown;
        bool pinned = !blown && tempC >= Draftmaster.Sim.EngineTemp.MaxC - 0.01f;
        var tempColour = blown || tempC >= Draftmaster.Sim.EngineTemp.OverheatC ? PixelGUI.Danger
                       : tempC >= Draftmaster.Sim.EngineTemp.HotC ? PixelGUI.Gold : PixelGUI.Confirm;
        bool flashOff = pinned && Mathf.Repeat(Time.unscaledTime, 0.4f) >= 0.2f;
        label.normal.textColor = tempColour;
        GUI.Label(new Rect(c.x, cy, c.width, labelH), blown ? "Blown" : "Temp", label);
        cy += labelH;
        int tempCells = blown ? 10 : Mathf.RoundToInt(Draftmaster.Sim.EngineTemp.Gauge01(tempC) * 10f);
        PixelGUI.Cells(new Rect(c.x, cy, rowW, PixelGUI.CellsHeight), flashOff ? 0 : tempCells, 10, tempColour);

        label.normal.textColor = prev;
        GUI.matrix = savedMatrix;
    }

    // Upright on a phone with the meter plate up in the top-right corner: the foot (screen px from the top) of the HUD's
    // top band - that plate and the LAP / POS column down the left - as last drawn; null otherwise. A race prompt
    // (RacePromptBox) is centred just under the touch controls' top row, and upright most of them run nearly the
    // screen's width, so it drops under the band rather than across the plate. Where the plate stays under the row
    // (it would have run under Auto) it is null and the prompts keep their place, which clears that plate.
    public static float? UprightTopBottom =>
        Time.frameCount - _uprightTopFrame <= 1 ? _uprightTop : (float?)null;
    static float _uprightTop;
    static int _uprightTopFrame = -10;

    void MarkUprightTop(float cornerMetersBottom)
    {
        if (cornerMetersBottom <= 0f) return;
        _uprightTop = Mathf.Max(cornerMetersBottom, Mathf.Max(_lapRect.yMax, _posRect.yMax));
        _uprightTopFrame = Time.frameCount;
    }

    // Litres in the tank at or under which the fuel row flashes.
    const float FuelFlashLitres = 10f;

    // The meter plate's width before MeterScale: a ten-cell row plus the frame and margin (Px(4) + Px(6)) each side.
    static float MeterPlateWidth() => PixelGUI.CellsWidth(10) + 2f * (PixelGUI.Px(4f) + PixelGUI.Px(6f));

    // Fraction of the HUD's size the meter plate is drawn at: 1 on a phone; on a desktop one whole kit step
    // down, so the pixel type lands on a whole screen-pixel scale (2/3 of 3x is exactly 2x) and stays crisp.
    float MeterScale()
    {
        if (PixelGUI.Handheld) return 1f;
        float full = PixelGUI.Scale;
        float small = Mathf.Max(desktopMeterMinScale, full - 1);
        return small >= full ? 1f : small / full;
    }

    // The flag: a dot right of the lap counter, a little taller than its digits (Josh, 2026-12-16 - it was a square in the
    // top-right corner, then upright a frame round the LAP; 2026-12-17 - grown from 8 to 14 kit px to match the digits; 2026-12-22 - to 18, and a stronger green). Green while racing; yellow, blinking, for a car stopped, spinning or just into the
    // wall within CautionWatch's look-ahead and for the whole of a full-course caution. Nothing before the green (the
    // pace laps, the lap reading "-"). A pixel disc on the ink edge, so yellow still reads over pale concrete; blinking,
    // its colour dims and the ink ring stays.
    void DrawCautionFlag()
    {
        if (_lapRect.width <= 0f) return;
        var watch = CautionWatch.Instance;
        // Up for a crash or a stopped car ahead (road courses only: CautionWatch), and for the whole of a full-course caution (FullCourseCaution).
        bool yellow = RaceStart.IsCaution || (watch != null && watch.CautionAhead);
        bool green = !yellow && RaceStart.IsGreen;
        if (!yellow && !green) return;

        Color c = green ? greenFlagColor : cautionFlagColor;
        // Two-thirds on, one-third off: an unmistakable blink that still leaves the flag up most of the time.
        if (yellow && Mathf.Repeat(Time.unscaledTime, cautionBlinkSeconds) > cautionBlinkSeconds * 0.66f) c.a *= 0.25f;

        int d = FlagDotKit;
        float cx = Mathf.Round(_lapLineRight + FlagDotGap + PixelGUI.Px(d * 0.5f + 1f));
        float cy = Mathf.Round(_lapLineMidY);
        PixelDisc(cx, cy, d + 2, PixelGUI.Ink);
        PixelDisc(cx, cy, d, c);
    }

    // The flag dot's diameter in kit px: flagDotKit, 1.5x on a phone as its numerals are, kept even so the disc is
    // symmetric on the kit grid.
    int FlagDotKit
    {
        get
        {
            float k = Mathf.Max(2, flagDotKit) * (PixelGUI.Handheld ? 1.5f : 1f);
            return Mathf.Max(2, Mathf.RoundToInt(k * 0.5f) * 2);
        }
    }

    // Screen px between the end of the lap's "/200" and the flag dot's ink ring.
    static float FlagDotGap => PixelGUI.Px(PixelGUI.Handheld ? 6f : 4f);

    // A filled circle `kitD` kit px across, centred on (cx, cy) screen px, drawn as one strip per kit-pixel row so it
    // sits on the HUD's pixel grid like the rest of the kit.
    static void PixelDisc(float cx, float cy, int kitD, Color c)
    {
        float u = PixelGUI.Px(1f);
        float r = kitD * 0.5f;
        float left = Mathf.Round(cx - r * u), top = Mathf.Round(cy - r * u);
        for (int i = 0; i < kitD; i++)
        {
            float yc = i + 0.5f - r;
            int half = Mathf.RoundToInt(Mathf.Sqrt(Mathf.Max(0f, r * r - yc * yc)));
            if (half <= 0) continue;
            PixelGUI.Fill(new Rect(left + (r - half) * u, top + i * u, half * 2f * u, u), c);
        }
    }

    // ------------------------------------------------------------------ data

    // The player's lap, 1-based, and the race distance (0 in practice or when there isn't one). 0 = no lap.
    int CurrentLap(out int total)
    {
        total = 0;
        var tracker = RacePositionTracker.Instance;
        if (tracker == null || _player == null) return 0;
        // A car that starts short of the line is on lap -1 until it crosses it (RaceLaps.FirstLap).
        int lap = Mathf.Max(1, tracker.LapOf(_player) + 1);

        var director = RaceDirector.Instance;
        int laps = director != null && director.isActiveAndEnabled ? director.raceLaps : 0;
        if (RaceWeekend.IsPracticeLike || laps <= 0) return lap;
        total = laps;
        // A race counts from the green (RaceDirector's racing laps), not the tracker's line crossings, which
        // include the pace lap's: -1 (drawn "-") before it.
        return director.TryPlayerLapNumber(out int racing) ? racing : -1;
    }

    // The car's speed from whatever is moving it. On Auto behind the safety car FormationController switches the
    // controller off and the SplineDriver writes the transform, and a switched-off controller's speed stays frozen
    // at the moment it stopped — so the spline's own speed is read then (as DrivingCameraFeel does).
    float SpeedMps()
    {
        if (_pvc.isActiveAndEnabled) return _pvc.SpeedMps;
        if (_spline != null && _spline.isActiveAndEnabled && !_spline.MovedByModel) return _spline.SpeedMps;
        return _pvc.SpeedMps;
    }

    // How much tow the player is getting, 0..1 — the same TowFactor the car's physics runs on. That is
    // already gated on speed (nothing below VehicleInfo.draftingMinSpeed less DraftAero.SpeedRampMph, full
    // from draftingMinSpeed up), needs the car ahead to be in our lane, and ignores pitted cars. The old
    // gauge read straight-line distance to the next car in the running order at any speed, so trundling
    // down the pit lane past parked cars made it pump up and down. Eased so a single physics step's
    // wobble doesn't flick a cell on and off.
    float Draft01()
    {
        float tow = _pvc != null && _pvc.isActiveAndEnabled ? Mathf.Clamp01(_pvc.TowFactor) : 0f;
        // OnGUI runs more than once a frame; ease on the repaint pass only so the rate holds.
        if (Event.current.type == EventType.Repaint)
            _shownDraft = Mathf.Lerp(_shownDraft, tow, 1f - Mathf.Exp(-draftEaseRate * Time.unscaledDeltaTime));
        return _shownDraft;
    }

    // ------------------------------------------------------------------ drawing helpers

    // The design's hard shadow under white text. Two labels, no blur — TMP's underlay and GUI's shadow both soften.
    // The rect is sized off the text, as wide as it measures and as tall as one line of it (whole, or a clipped
    // label drops the line), plus room for the shadow — or `height` when a middle-anchored style was laid out
    // against a fixed one.
    // The dial's numerals never change mid-race: formatted once per rpm, not every frame.
    static readonly System.Collections.Generic.Dictionary<float, string> _dialLabels = new System.Collections.Generic.Dictionary<float, string>();
    static string DialLabel(RevDialScale scale, float rpm)
    {
        if (!_dialLabels.TryGetValue(rpm, out var s)) _dialLabels[rpm] = s = scale.Label(rpm);
        return s;
    }

    // One GUIContent reused for every measurement: a new one per call was most of the HUD's garbage (profiled
    // 2026-12-17). CalcSize does not keep it, and IMGUI runs on the main thread only.
    static readonly GUIContent _measureContent = new GUIContent();
    static Vector2 CalcSize(GUIStyle style, string text)
    {
        _measureContent.text = text;
        return style.CalcSize(_measureContent);
    }

    static void Shadowed(float x, float y, string text, GUIStyle style, float shadow, float height = 0f)
    {
        var size = CalcSize(style, text);
        float h = height > 0f ? height : Mathf.Ceil(size.y) + shadow;
        var r = new Rect(x, y, Mathf.Ceil(size.x) + shadow + PixelGUI.Px(2f), h);
        var prev = style.normal.textColor;
        style.normal.textColor = PixelGUI.Ink;
        GUI.Label(new Rect(r.x + shadow, r.y + shadow, r.width, r.height), text, style);
        style.normal.textColor = Color.white;
        GUI.Label(r, text, style);
        style.normal.textColor = prev;
    }

    static float Measure(GUIStyle style, string text) => CalcSize(style, text).x;
}
