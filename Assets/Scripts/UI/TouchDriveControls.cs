using System.Collections.Generic;
using Draftmaster.Controls;
using UnityEngine;
using UnityEngine.InputSystem;

// On-screen steering and pedals for a phone or tablet: a steering wheel under the left thumb, brake and
// throttle under the right, and a pause button at the top of the screen (a phone has no Esc, and its back
// gesture is easy to miss mid-race).
//
// Up only while it is the way the player is driving: on a touch device, sat in their own car, nothing modal
// open, and the pad not the device they touched last. Picking up a pad puts the controls away and prompts
// switch to its buttons (InputGlyphs); touching the screen brings them back. PlayerVehicleController reads
// Steer / Throttle / Brake while Active.
//
// In broadcast mode only the pause button is drawn and takes a finger (OnAir). Active stays on, so the headset and TV
// buttons that are laid out against the controls keep their places.
//
// Rules — who each finger belongs to and what it is pressing — are TouchDriveState in Draftmaster.Controls,
// where the EditMode tests read them. This reads the fingers and draws.
//
// To try it without a phone, open the Device Simulator (Window > General > Device Simulator) and play: the
// simulator reports a mobile platform and turns mouse clicks into touches.
[DefaultExecutionOrder(-900)]
public class TouchDriveControls : MonoBehaviour
{
    static TouchDriveControls _instance;
    static readonly TouchDriveState _state = new TouchDriveState();
    static TouchLayout _layout;

    readonly List<TouchPoint> _touches = new List<TouchPoint>();
    GUIStyle _label, _bigLabel;
    GUIStyle _labelFrom, _bigLabelFrom;

    // The wheel: a round rim with a crossbar and a red top-centre stripe, so the lock reads at a glance. All of
    // it shows, standing on the bottom margin beside the pedals. Loaded from Resources because this
    // component wires itself up and has no inspector to hold a sprite.
    const string WheelResource = "UI/steering-wheel";
    static Texture2D _wheelArt;
    static bool _wheelLoaded;

    // Null when the art is missing — the wheel then draws as a plain plate with a marker for the lock.
    static void LoadWheel()
    {
        if (_wheelLoaded) return;
        _wheelLoaded = true;
        _wheelArt = Resources.Load<Texture2D>(WheelResource);
        if (_wheelArt == null)
            Debug.LogWarning($"TouchDriveControls: no art at Resources/{WheelResource} — the wheel draws as a plain plate.");
    }

    // The controls are up and the player's car should read them.
    public static bool Active { get; private set; }

    // Only the pause button is up: a one-off race with the car's controls off (TouchDriveRules.Show).
    static bool _pauseOnly;

    // Something of the top row is on screen, so a prompt at the top centre goes under it (TvSlot's foot).
    public static bool TopRowUp => Active || _pauseOnly;

    public static float Steer => Active ? _state.Steer : 0f;
    public static float Throttle => Active ? _state.Throttle : 0f;
    public static float Brake => Active ? _state.Brake : 0f;

    public const string SteerButtonsPref = "TouchSteerButtons";

    // Steer with a left and a right button instead of the wheel. A pause-menu toggle, kept across runs; buttons
    // until the player picks the wheel there.
    public static bool SteerButtons
    {
        get => Draftmaster.Weekend.FramePrefs.GetInt(SteerButtonsPref, 1) == 1;   // read every frame
        set
        {
            PlayerPrefs.SetInt(SteerButtonsPref, value ? 1 : 0);
            Draftmaster.Weekend.FramePrefs.Invalidate();
            _state.Reset();   // a thumb held across the switch is placed again under the new rules
        }
    }

    // How far up from the bottom of the screen the pedals reach, in screen pixels; 0 while the controls are
    // put away. The crew chief's button stack shares that corner and stands on top of the pedals while they show,
    // as the headset, TV and team swap buttons do on a screen with no room for them beside the rev counter.
    public static float PedalsTopFromBottom =>
        Active ? UnityEngine.Device.Screen.height - (_layout.brake.y - TouchLayout.Slop * _layout.unit) : 0f;

    // How far up from the bottom of the screen any of the controls reach — the pedals or, when it is the one
    // steering, the wheel, which stands taller than them. What a strip centred along the bottom edge clears.
    public static float ControlsTopFromBottom =>
        Active && !SteerButtons
            ? Mathf.Max(PedalsTopFromBottom, UnityEngine.Device.Screen.height - _layout.wheel.y)
            : PedalsTopFromBottom;

    // The top row's last spot, right of the Auto button and the size of pause: its foot is the top row's, which the
    // HUD under it clears. Screen pixels, top-left origin; only meaningful while TopRowUp.
    public static Rect TvSlot => ToRect(_layout.tv);
    // The top row's left edge (the pit limiter's spot, which the PIT button takes in turn): a HUD readout up in the
    // top-left corner keeps left of it. Screen pixels; only meaningful while Active.
    public static float TopRowLeft => ToRect(_layout.limiter).x;

    // Held upright for the swing camera, with the controls up, the bottom-left corner above the steering stacks
    // (TouchLayout's upright rows): the lane pick as wide as the steering, then the headset, the TV and the
    // teammates button, then - while that is open - a button per teammate. Screen pixels, top-left origin; only
    // meaningful while Upright.
    public static bool Upright => Active && UnityEngine.Device.Screen.height > UnityEngine.Device.Screen.width;
    public static Rect UprightHeadset => UprightButton(TouchLayout.UprightHeadsetSlot);
    public static Rect UprightTv => UprightButton(TouchLayout.UprightTvSlot);
    public static Rect UprightTeam => UprightButton(TouchLayout.UprightTeamSlot);
    public static float UprightTeammatesBottom => _layout.UprightTeammatesBottom(_state.SteerMode, UprightLaneRow);
    public static float UprightLeft => _layout.SteerLeft(_state.SteerMode);
    public static float UprightButtonGap => _layout.UprightButtonGap(_state.SteerMode);
    // TeamSwitchController's teammates button is open: their row is up, and a tap on it is not a steer.
    public static bool UprightTeammatesOpen { get; set; }
    static Rect UprightButton(int slot) => ToRect(_layout.UprightButton(_state.SteerMode, UprightLaneRow, slot));
    // The lane has its row always: Auto is the lane controls (no Steer / Lanes setting since 2026-12-18), so the row is
    // kept whether the lanes have the car right now or not, and the layout does not jump as Auto goes on and off.
    static bool UprightLaneRow => true;

    // What the race HUD lays itself out against on a landscape phone (IronOvalRaceHUD.LandscapeTouchLayout): the
    // brake, the left pedal of the pair, which the rev counter stands beside; the right edge of whichever steering
    // control is in use (the wheel, or the left/right buttons), which the meter plate stands beside; and the safe
    // area, which the track map's top-right corner keeps inside. Screen pixels, top-left origin; only meaningful
    // while Active.
    public static Rect BrakeRect => ToRect(_layout.brake);
    public static float SteerControlsRight =>
        _state.SteerMode == TouchSteerMode.Buttons ? _layout.steerRight.xMax : _layout.wheel.xMax;
    public static Rect SafeRect => ToRect(_layout.safe);

    // Everything the controls stand along the foot of the screen, for a prompt that has to keep off them
    // (TouchPromptPlace): the steering (wheel, or left/right buttons), the brake and gas, the lane pick while the lane
    // controls are on and, held upright, the band of headset / TV / teammates rows over the steering. Drawn faded on
    // Auto, but drawn. Screen pixels, top-left origin; adds nothing while the controls are put away.
    public static void BottomControls(List<TouchRect> into)
    {
        if (!Active) return;
        var mode = _state.SteerMode;
        if (!OnAir)
        {
            if (mode == TouchSteerMode.Buttons) { into.Add(_layout.steerLeft); into.Add(_layout.steerRight); }
            else into.Add(_layout.wheel);
            into.Add(_layout.brake);
            into.Add(_layout.throttle);
            if (LaneSteering || UprightLaneRow) into.Add(_layout.UprightLane(mode));
        }
        if (Upright) into.Add(_layout.UprightRow(mode, UprightLaneRow, UprightTeammatesOpen));
    }

    // A device the player drives with their thumbs: a phone or tablet, or the editor's Device Simulator
    // pretending to be one.
    public static bool TouchPlatform =>
        PixelGUI.Handheld && Touchscreen.current != null;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Install()
    {
        if (_instance != null) return;
        var go = new GameObject("TouchDriveControls");
        DontDestroyOnLoad(go);
        _instance = go.AddComponent<TouchDriveControls>();
    }

    void Awake()
    {
        if (_instance != null && _instance != this) { Destroy(gameObject); return; }
        _instance = this;
        useGUILayout = false;   // every control is placed by hand, and this runs on every platform
    }

    void OnDestroy()
    {
        if (_instance != this) return;
        _instance = null;
        Active = false;
        _pauseOnly = false;
        _state.Reset();
    }

    static TouchDriveShow Showing => TouchDriveRules.Show(
        InSeat,
        carToDrive: PlayerVehicleController.Human != null || Broadcasting,
        noBody: !GameSession.OnFootAllowed && RacePauseMenu.CanPause && !ScreenFade.Busy &&
                !CarSetupPanelUI.IsOpen && !SponsorOfferPopup.IsOpen && !TutorialPopup.IsOpen);

    static bool InSeat =>
        TouchPlatform &&
        !InputGlyphs.UsingGamepad &&
        !PadInput.OnFoot &&
        !PadInput.ModalOpen &&
        // The results table's buttons are the only thing to press while it is up; the controls come back for a
        // victory lap, which folds it away.
        !RaceDirector.ResultsOnScreen;

    // On Auto: the AI has the car, so there is no human car to steer, but the AUTO button has to stay up (as
    // DRIVE) or a phone could never take the car back.
    static bool Broadcasting => DriveModeController.Current != null && !DriveModeController.Current.IsDriving;

    // The TV view (BroadcastController), not the AI having the car: nothing of the player's car is on screen.
    static bool OnAir => BroadcastController.IsBroadcasting;

    // Draftmaster 2's lane controls have the car on Auto: the steer buttons stay up to pick the lane, with the lane
    // shown on a plate over them, the brake reads Lift, the gas fades, and the AUTO button reads Auto, lit (tapping it takes the car back).
    static bool LaneSteering => DriveModeController.Current != null && DriveModeController.Current.LaneSteering;

    // The limiter button only while there is something to toggle: in the pit lane, with a hand toggle allowed.
    static PitLimiter Limiter
    {
        get
        {
            var car = PlayerVehicleController.Human;
            var limiter = car != null ? car.GetComponent<PitLimiter>() : null;
            return limiter != null && limiter.driverCanToggle && limiter.InSpeedZone ? limiter : null;
        }
    }

    void Update()
    {
        var show = Showing;
        bool controls = show == TouchDriveShow.Controls, pauseOnly = show == TouchDriveShow.PauseOnly;
        // Fingers already down are placed afresh under whatever is up now: a thumb waiting on the gas when the
        // crew hand the car back presses it.
        if ((Active && !controls) || (_pauseOnly && !pauseOnly)) _state.Reset();
        _pauseOnly = pauseOnly;
        if (!controls) Active = false;
        if (show == TouchDriveShow.Nothing) return;

        _layout = CurrentLayout();
        ReadTouches();
        if (pauseOnly)
        {
            _state.ButtonsOnly = true;
            _state.LimiterShown = _state.PitShown = _state.BroadcastShown = _state.UprightRowShown = false;
            _state.Update(_touches, _layout);
            if (_state.PauseTapped) RacePauseMenu.TogglePause();
            return;
        }
        var limiter = Limiter;
        // Auto switched off but waiting for a pedal tap to hand the car back: the pedals (and wheel) come up so
        // there is something to tap; the AUTO button stays, and tapping it keeps Auto on.
        bool lanes = LaneSteering;
        bool onAir = OnAir;
        _state.ButtonsOnly = onAir || (Broadcasting && !DriveModeController.Current.HandBackPending && !lanes);
        _state.LimiterShown = limiter != null && !Broadcasting && !onAir;
        // Off pit road while a race is on, the limiter's place is the PIT button's.
        var drive = DriveModeController.Current;
        _state.PitShown = !onAir && !_state.LimiterShown && drive != null && drive.PitButtonShown;
        _state.BroadcastShown = !onAir && DriveModeController.Current != null;
        _state.SteerMode = SteerButtons || lanes ? TouchSteerMode.Buttons : TouchSteerMode.Wheel;
        _state.UprightRowShown = UnityEngine.Device.Screen.height > UnityEngine.Device.Screen.width;
        _state.UprightLaneRow = UprightLaneRow;
        _state.UprightTeammatesOpen = UprightTeammatesOpen;
        IronOvalRaceHUD.FootButtons(_state.FootButtons);
        _state.Update(_touches, _layout);
        Active = true;

        if (_state.PauseTapped) RacePauseMenu.TogglePause();
        if (_state.LimiterTapped && limiter != null) limiter.SetArmed(!limiter.Armed);
        if (_state.PitTapped && drive != null) drive.PressPit();
        if (_state.BroadcastTapped && DriveModeController.Current != null) DriveModeController.Current.Toggle();
    }

    static TouchLayout CurrentLayout()
    {
        float w = UnityEngine.Device.Screen.width, h = UnityEngine.Device.Screen.height;
        // Screen.safeArea has its origin bottom-left; the layout is in IMGUI's top-left space.
        var sa = UnityEngine.Device.Screen.safeArea;
        if (sa.width <= 0f || sa.height <= 0f) sa = new Rect(0f, 0f, w, h);
        var safe = new TouchRect(sa.x, h - sa.yMax, sa.width, sa.height);
        return new TouchLayout(safe, TouchLayout.UnitFor(w, h, PixelGUI.HandheldDpi));
    }

    void ReadTouches()
    {
        _touches.Clear();
        var screen = Touchscreen.current;
        if (screen == null) return;

        float h = UnityEngine.Device.Screen.height;
        var touches = screen.touches;
        for (int i = 0; i < touches.Count; i++)
        {
            var t = touches[i];
            if (!t.isInProgress) continue;
            var p = t.position.ReadValue();
            _touches.Add(new TouchPoint(t.touchId.ReadValue(), p.x, h - p.y));
        }
    }

    // ------------------------------------------------------------------ drawing

    void OnGUI()
    {
        if (!TopRowUp || Event.current.type != EventType.Repaint) return;
        GUI.depth = -10;   // over the race HUD's panels
        if (_pauseOnly || OnAir)
        {
            if (!RacePauseMenu.IsPaused) DrawPause();
            return;
        }

        bool lanes = LaneSteering;
        if (lanes)
        {
            DrawPedal(_layout.steerLeft, "<", _state.SteerLeftHeld, PixelGUI.Gold);
            DrawPedal(_layout.steerRight, ">", _state.SteerRightHeld, PixelGUI.Gold);
            // The brake is a LIFT while the lanes drive: off the gas for as long as it is held, to save fuel
            // (DriveModeController.UpdateLift). The gas is not the player's (AUTO, then a pedal tap, takes the car back),
            // but still draws, faded, as on plain Auto: an empty corner read as the controls having gone missing.
            DrawPedal(_layout.brake, "Lift", _state.Brake > 0f, PixelGUI.Gold);
            DrawPedal(_layout.throttle, "Gas", false, PixelGUI.Confirm, disabled: true);
        }
        else
        {
            // On Auto the wheel and pedals take no finger (TouchDriveState.ButtonsOnly) but still draw, faded, so
            // the bottom of the screen keeps its shape and reads as "not yours right now" rather than empty.
            bool off = _state.ButtonsOnly;
            if (_state.SteerMode == TouchSteerMode.Buttons)
            {
                DrawPedal(_layout.steerLeft, "<", !off && _state.SteerLeftHeld, PixelGUI.Gold, off);
                DrawPedal(_layout.steerRight, ">", !off && _state.SteerRightHeld, PixelGUI.Gold, off);
            }
            else DrawSteering(off);
            DrawPedal(_layout.brake, "Brake", !off && _state.Brake > 0f, PixelGUI.Danger, off);
            DrawPedal(_layout.throttle, "Gas", !off && _state.Throttle > 0f, PixelGUI.Confirm, off);
        }
        DrawPause();

        if (_state.LimiterShown)
        {
            var limiter = Limiter;
            DrawTopButton(_layout.limiter, "LIMIT", limiter != null && limiter.Armed, PixelGUI.Gold);
        }
        else if (_state.PitShown)
        {
            // Lit, reading IN, once the stop is booked.
            bool booked = DriveModeController.Current != null && DriveModeController.Current.PitBooked;
            DrawTopButton(_layout.limiter, booked ? "IN" : "PIT", booked, PixelGUI.Gold);
        }
        // Upright or landscape, the lane goes in the row just above the steering, as wide as the left/right buttons
        // that pick it, as it stands over the AUTO button on PC; the button itself then reads Auto, lit. In landscape
        // that corner is free: the headset, TV and teammates stand beside the rev counter.
        if (_state.BroadcastShown)
        {
            string label = _state.ButtonsOnly && !lanes ? "Drive" : "Auto";
            DrawTopButton(_layout.broadcast, label, lanes, PixelGUI.Confirm);
            // The tutorial asking for Auto: a pulsing green frame round the button (DriveModeController.HighlightAuto).
            if (DriveModeController.HighlightAuto)
                PixelGUI.Frame(ToRect(_layout.broadcast), DriveModeController.AutoPulse(PixelGUI.Confirm), 2f);
        }
        if (lanes) DrawLane(_layout.UprightLane(_state.SteerMode), DriveModeController.Current.LaneLabel);
    }

    // The lane pick as the PC HUD shows it over the AUTO button: "INSIDE >", "< MIDDLE >", or "<<< MIDDLE" while it
    // waits for a gap (DriveModeController.LaneLabel), on a plate so it reads over the track. Not a button - the steer
    // buttons under it pick the lane - so the plate has no edges: it fades out to the left and right.
    void DrawLane(TouchRect r, string label)
    {
        if (string.IsNullOrEmpty(label)) return;
        var rect = ToRect(r);
        PixelGUI.FillFaded(rect, Fade(PixelGUI.PlateDeep, 0.55f));
        Label(rect, label, 1f, big: true);
    }

    void DrawTopButton(TouchRect r, string text, bool on, Color tint)
    {
        var rect = ToRect(r);
        PixelGUI.Fill(rect, on ? Fade(tint, 0.75f) : Fade(PixelGUI.PlateDeep, 0.55f));
        PixelGUI.Frame(rect, on ? Fade(PixelGUI.Text, 0.9f) : Fade(PixelGUI.Text, 0.5f));
        Label(rect, text, on ? 1f : 0.85f);
    }

    // Faded, centred and with no label while Auto has the car.
    void DrawSteering(bool disabled)
    {
        LoadWheel();
        var wheel = ToRect(_layout.wheel);
        float alpha = disabled ? DisabledAlpha : _state.Steering ? 0.95f : 0.7f;

        // The whole wheel, turned about its hub.
        var saved = GUI.matrix;
        GUIUtility.RotateAroundPivot(disabled ? 0f : _state.WheelAngle, wheel.center);
        var was = GUI.color;
        if (_wheelArt != null)
        {
            GUI.color = new Color(1f, 1f, 1f, alpha);
            GUI.DrawTexture(wheel, _wheelArt, ScaleMode.ScaleToFit);
        }
        else
        {
            PixelGUI.Fill(wheel, Fade(PixelGUI.PlateDeep, 0.55f));
            float u = _layout.unit;
            PixelGUI.Fill(new Rect(wheel.center.x - 2f * u, wheel.y, 4f * u, wheel.height * 0.15f), Fade(PixelGUI.Gold, alpha));
        }
        GUI.color = was;
        GUI.matrix = saved;

        if (!_state.Steering && !disabled)
        {
            float lineH;
            using (PixelGUI.MustRead()) lineH = PixelGUI.LineH;   // the label's own line, a size up as it is
            Label(new Rect(wheel.x, wheel.y - lineH, wheel.width, lineH), "Steer", 0.7f, big: true);
        }
    }

    // How strongly a control Auto has taken off the player still shows: there, but plainly not live.
    const float DisabledAlpha = 0.25f;

    void DrawPedal(TouchRect r, string text, bool pressed, Color tint, bool disabled = false)
    {
        var rect = ToRect(r);
        if (disabled)
        {
            // Grey frame instead of the pedal's colour, so it doesn't read as live at a glance.
            PixelGUI.Fill(rect, Fade(PixelGUI.PlateDeep, 0.2f));
            PixelGUI.Frame(rect, Fade(PixelGUI.Text, DisabledAlpha));
            Label(rect, text, DisabledAlpha + 0.05f, big: true);
            return;
        }
        PixelGUI.Fill(rect, pressed ? Fade(tint, 0.75f) : Fade(PixelGUI.PlateDeep, 0.45f));
        PixelGUI.Frame(rect, pressed ? Fade(PixelGUI.Text, 0.9f) : Fade(tint, 0.7f));
        Label(rect, text, pressed ? 1f : 0.8f, big: true);
    }

    void DrawPause()
    {
        var rect = ToRect(_layout.pause);
        PixelGUI.Fill(rect, Fade(PixelGUI.PlateDeep, 0.55f));
        PixelGUI.Frame(rect, Fade(PixelGUI.Text, 0.5f));

        // Two bars, drawn rather than typed: the pixel faces don't all carry a pause glyph.
        float u = _layout.unit;
        float barW = 3f * u, barH = rect.height - 10f * u;
        float y = rect.y + 5f * u;
        PixelGUI.Fill(new Rect(rect.center.x - barW - 1.5f * u, y, barW, barH), Fade(PixelGUI.Text, 0.85f));
        PixelGUI.Fill(new Rect(rect.center.x + 1.5f * u, y, barW, barH), Fade(PixelGUI.Text, 0.85f));
    }

    void Label(Rect r, string text, float alpha, bool big = false)
    {
        // A centred copy of the kit's data face — the size dialogue and quest text are set in, which every
        // button on a phone matches — remade whenever the kit rebuilds its styles (scale change).
        // `big`: a size up, as every prompt is (PixelGUI.MustRead) - the steer buttons, pedals, wheel and lane pick,
        // read at a glance mid-corner. Not the top row's LIMIT / PIT / Auto: LIMIT would overrun its button.
        GUIStyle from;
        using (PixelGUI.MustRead(big)) from = PixelGUI.Data;
        ref var style = ref big ? ref _bigLabel : ref _label;
        ref var styleFrom = ref big ? ref _bigLabelFrom : ref _labelFrom;
        if (style == null || styleFrom != from)
        {
            style = new GUIStyle(from) { alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Overflow };
            styleFrom = from;
        }
        style.normal.textColor = Fade(PixelGUI.Text, alpha);
        GUI.Label(r, text, style);
    }

    static Rect ToRect(TouchRect r) => new Rect(r.x, r.y, r.width, r.height);

    static Color Fade(Color c, float alpha) => new Color(c.r, c.g, c.b, c.a * alpha);
}
