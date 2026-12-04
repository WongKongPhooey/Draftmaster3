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
    GUIStyle _label;
    GUIStyle _labelFrom;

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

    public static float Steer => Active ? _state.Steer : 0f;
    public static float Throttle => Active ? _state.Throttle : 0f;
    public static float Brake => Active ? _state.Brake : 0f;
    // Which way the left thumb is tapping, on Auto too (where Steer stays 0): DriveModeController counts these for the
    // quick exit - triple-tap a direction to take the car straight back.
    public static float TapSteer => Active ? _state.TapSteer : 0f;

    const string SteerButtonsPref = "TouchSteerButtons";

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
    // put away. The crew chief's headset button shares that corner and stands on top of the pedals while
    // they show.
    public static float PedalsTopFromBottom =>
        Active ? UnityEngine.Device.Screen.height - (_layout.brake.y - TouchLayout.Slop * _layout.unit) : 0f;

    // How far up from the bottom of the screen any of the controls reach — the pedals or, when it is the one
    // steering, the wheel, which stands taller than them. What a strip centred along the bottom edge clears.
    public static float ControlsTopFromBottom =>
        Active && !SteerButtons
            ? Mathf.Max(PedalsTopFromBottom, UnityEngine.Device.Screen.height - _layout.wheel.y)
            : PedalsTopFromBottom;

    // Where the crew chief's headset sits while the phone is held upright: in the top row, right of the TV
    // button and the size of pause. Screen pixels, top-left origin; only meaningful while Active.
    public static Rect CrewChiefSlot => ToRect(_layout.crewChief);

    // What the race HUD lays itself out against on a landscape phone (IronOvalRaceHUD.LandscapeTouchLayout): the
    // brake, the left pedal of the pair, which the rev counter stands beside; the right edge of whichever steering
    // control is in use (the wheel, or the left/right buttons), which the meter plate stands beside; and the safe
    // area, which the track map's top-right corner keeps inside. Screen pixels, top-left origin; only meaningful
    // while Active.
    public static Rect BrakeRect => ToRect(_layout.brake);
    public static float SteerControlsRight =>
        _state.SteerMode == TouchSteerMode.Buttons ? _layout.steerRight.xMax : _layout.wheel.xMax;
    public static Rect SafeRect => ToRect(_layout.safe);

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
        _state.Reset();
    }

    static bool ShouldShow =>
        TouchPlatform &&
        !InputGlyphs.UsingGamepad &&
        !PadInput.OnFoot &&
        !PadInput.ModalOpen &&
        (PlayerVehicleController.Human != null || Broadcasting);

    // On Auto: the AI has the car, so there is no human car to steer, but the AUTO button has to stay up (as
    // DRIVE) or a phone could never take the car back.
    static bool Broadcasting => DriveModeController.Current != null && !DriveModeController.Current.IsDriving;

    // Draftmaster 2's lane controls have the car on Auto: the steer buttons stay up to pick the lane, the pedals fade,
    // and the AUTO button's place shows the lane (still the AUTO button: tapping it takes the car back).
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
        if (!ShouldShow)
        {
            if (Active)
            {
                Active = false;
                _state.Reset();
            }
            return;
        }

        _layout = CurrentLayout();
        ReadTouches();
        var limiter = Limiter;
        // Auto switched off but waiting for a pedal tap to hand the car back: the pedals (and wheel) come up so
        // there is something to tap; the AUTO button stays, and tapping it keeps Auto on.
        bool lanes = LaneSteering;
        _state.ButtonsOnly = Broadcasting && !DriveModeController.Current.HandBackPending && !lanes;
        _state.LimiterShown = limiter != null && !Broadcasting;
        // Off pit road while a race is on, the limiter's place is the PIT button's.
        var drive = DriveModeController.Current;
        _state.PitShown = !_state.LimiterShown && drive != null && drive.PitButtonShown;
        _state.BroadcastShown = DriveModeController.Current != null;
        _state.SteerMode = SteerButtons || lanes ? TouchSteerMode.Buttons : TouchSteerMode.Wheel;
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
        if (!Active || Event.current.type != EventType.Repaint) return;
        GUI.depth = -10;   // over the race HUD's panels

        bool lanes = LaneSteering;
        if (lanes)
        {
            DrawPedal(_layout.steerLeft, "<", _state.SteerLeftHeld, PixelGUI.Gold);
            DrawPedal(_layout.steerRight, ">", _state.SteerRightHeld, PixelGUI.Gold);
            // The pedals are not the player's while the lanes drive (AUTO, then a pedal tap, takes the car back), but
            // they still draw, faded, as on plain Auto: an empty corner read as the controls having gone missing.
            DrawPedal(_layout.brake, "Brake", false, PixelGUI.Danger, disabled: true);
            DrawPedal(_layout.throttle, "Gas", false, PixelGUI.Confirm, disabled: true);
        }
        else
        {
            // On Auto the wheel and pedals take no finger (TouchDriveState.ButtonsOnly) but still draw, faded, so
            // the bottom of the screen keeps its shape and reads as "not yours right now" rather than empty.
            bool off = _state.ButtonsOnly;
            if (_state.SteerMode == TouchSteerMode.Buttons)
            {
                // Faded on Auto, but a held button still lights: its taps count towards the quick exit.
                bool leftOff = off && !_state.SteerLeftHeld, rightOff = off && !_state.SteerRightHeld;
                DrawPedal(_layout.steerLeft, "<", _state.SteerLeftHeld, PixelGUI.Gold, leftOff);
                DrawPedal(_layout.steerRight, ">", _state.SteerRightHeld, PixelGUI.Gold, rightOff);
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
        if (_state.BroadcastShown)
        {
            string label = lanes ? DriveModeController.Current.LaneName : _state.ButtonsOnly ? "Drive" : "Auto";
            DrawTopButton(_layout.broadcast, label, lanes, PixelGUI.Confirm);
        }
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
            Label(new Rect(wheel.x, wheel.y - PixelGUI.LineH, wheel.width, PixelGUI.LineH), "Steer", 0.7f);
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
            Label(rect, text, DisabledAlpha + 0.05f);
            return;
        }
        PixelGUI.Fill(rect, pressed ? Fade(tint, 0.75f) : Fade(PixelGUI.PlateDeep, 0.45f));
        PixelGUI.Frame(rect, pressed ? Fade(PixelGUI.Text, 0.9f) : Fade(tint, 0.7f));
        Label(rect, text, pressed ? 1f : 0.8f);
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

    void Label(Rect r, string text, float alpha)
    {
        // A centred copy of the kit's data face — the size dialogue and quest text are set in, which every
        // button on a phone matches — remade whenever the kit rebuilds its styles (scale change).
        var from = PixelGUI.Data;
        if (_label == null || _labelFrom != from)
        {
            _label = new GUIStyle(from) { alignment = TextAnchor.MiddleCenter, clipping = TextClipping.Overflow };
            _labelFrom = from;
        }
        _label.normal.textColor = Fade(PixelGUI.Text, alpha);
        GUI.Label(r, text, _label);
    }

    static Rect ToRect(TouchRect r) => new Rect(r.x, r.y, r.width, r.height);

    static Color Fade(Color c, float alpha) => new Color(c.r, c.g, c.b, c.a * alpha);
}
