using System.Collections.Generic;
using Draftmaster.Controls;
using UnityEngine;
using UnityEngine.InputSystem;

// Skip the pace lap. A formation lap at Daytona or Pocono is two-plus minutes of following the safety car, and with
// the AI driving the player's car (Auto) there is nothing for the player to do in it. While Auto is on, a prompt
// along the bottom of the screen offers to skip it: pressing it fast-forwards the game (Time.timeScale) until the
// field is closing up into rows for the start (FormationDirector.FieldClosingUp) and the green is stopBeforeGreenSeconds
// away, then drops back to normal speed for the run to it. (It used to stop as the close-up began - the safety car 500 m
// short of pit road, at Texas 42 s of trundling before the green.)
//
// Fast-forward rather than a teleport on purpose: the whole field is driven by the dynamic car model, part of it is
// still filing out of the pit lane, and every pace-lap system (safety car lead-off, the train, the close-up rows)
// carries state built up over the lap. Running the same simulation faster arrives at the start exactly as
// watching it would have; moving forty cars round the track by hand would not.
//
// The same skip covers the laps behind the safety car under a full-course caution (FullCourseCaution), offered once
// the safety car has picked up the leader (SafetyCar.PickingUp off) and the player has crossed the start/finish line
// since the caution came out. It fast-forwards through the pits-open lap (on Auto the AI makes the pit call) and
// stops in the same place: the field closing up for the restart, the green that close. A close-up with a lap still to
// run (SafetyCar.ClosingUp reads true from pit road to the line on a lap added to the caution) doesn't stop it. If the race ends under that caution
// there is no restart to stop at, so it stops as the player takes the chequered flag (RaceDirector.TookChequer).
//
// Not under a caution while broadcast mode is up (BroadcastController): that is the time the wreck is being replayed.
// Switching to the broadcast mid-skip stops the skip, on the pace lap too; there it can be pressed again from the
// broadcast, under a caution it is on offer again on the way back.
//
// Press again to stop skipping. Switching Auto off stops it too - but while the AI drives on waiting for the pedal tap
// that hands the car back (DriveModeController.HandBackPending), the skip is still on offer: that is how a player who was
// driving comes back from the broadcast, or out of a stop the PIT button made for them. The tap itself ends it. Single player only: a co-op guest
// cannot be fast-forwarded by the host's clock. Added by FormationDirector at Start, so no scene wiring.
public class FormationSkip : MonoBehaviour
{
    // No GUILayout here: skip IMGUI's layout pass - half the OnGUI calls and the GUILayout garbage each frame (profiled 2026-12-17).
    void Awake() => useGUILayout = false;

    [Tooltip("Game speed while skipping. The physics step is unchanged, so this is how many fixed steps run per " +
             "rendered frame's worth of time; a machine that can't keep up just skips more slowly (Time.maximumDeltaTime " +
             "caps the steps per frame).")]
    public float skipTimeScale = 8f;
    [Tooltip("How long (s) before the green the skip drops back to normal speed, the field closing up for it.")]
    public float stopBeforeGreenSeconds = 15f;
    [Tooltip("Keyboard shortcut. The pad button is PadBindings.SkipPaceLap.")]
    public Key skipKey = Key.N;

    // True while the game is being fast-forwarded through the pace lap or a caution. AIOnlyRaceWatch reads this so
    // its own game speed doesn't fight the skip.
    public static bool Skipping { get; private set; }

    bool _skipping;
    bool _pressed;          // the prompt was clicked or tapped in OnGUI; acted on in Update
    bool _restorePending;   // the skip ended while the game was paused; put the clock back once it runs again
    readonly List<Sprite> _icons = new List<Sprite>();

    // Whether the player has crossed the line since the current caution came out, whichever car they are in now.
    readonly Draftmaster.Sim.CautionLineCrossing<Transform> _line = new Draftmaster.Sim.CautionLineCrossing<Transform>();
    bool _inCaution;
    bool _handBackWasPending;
    bool _wasBroadcasting;

    // Is the skip on offer? On the formation lap, until the green is near (the field closing up for it); or under a
    // caution once the safety car has the leader and the player has crossed the line since it came out, until the
    // restart is near. Either way only with the AI driving the player's car and the player sat in it rather than
    // out on foot, and never once the player has taken the chequered flag (a race that ends under caution). Not
    // while the player's car is on pit road under a caution: the stop is the player's to watch, so a skip running
    // when the car turns in stops there, and is on offer again once it is back out on the track. Nor under a caution
    // while the player is watching it in broadcast mode.
    public static bool Offered(bool multiplayer, RaceStart.Phase phase, bool greenNear, bool auto, bool onFoot,
                               bool leaderCaught, bool playerCrossedLine, bool playerFinished = false,
                               bool onPitRoad = false, bool broadcasting = false)
    {
        if (multiplayer || greenNear || !auto || onFoot || playerFinished) return false;
        if (phase == RaceStart.Phase.Formation) return true;
        return phase == RaceStart.Phase.Caution && leaderCaught && playerCrossedLine && !onPitRoad && !broadcasting;
    }

    bool OfferedNow()
    {
        var drive = DriveModeController.Current;
        // The AI has the car, whether or not it is waiting for the player to tap a pedal and take it back.
        bool auto = drive != null && !drive.IsDriving;
        var director = FormationDirector.Instance;
        bool greenNear = director != null && director.FieldClosingUp && director.SecondsToGreen() <= stopBeforeGreenSeconds;
        var phase = RaceStart.Current;
        bool leaderCaught = false, finished = false, onPitRoad = false;
        if (phase == RaceStart.Phase.Caution)
        {
            // On pit road: in the limiter's zone, or the pit brain has the car on its way in, in its box or out.
            var car = drive != null ? drive.PlayerCar : null;
            if (car != null)
            {
                var limiter = car.GetComponent<PitLimiter>();
                var pit = car.GetComponent<PitStopController>();
                onPitRoad = (limiter != null && limiter.InPitZone) || (pit != null && pit.IsPitting);
            }
            var sc = director != null ? director.SafetyCarInstance : null;
            leaderCaught = sc != null && sc.CautionLap && !sc.PickingUp;
            // The restart close-up is the one with pit road shut (the safety car only closes up on the pass it pits
            // on, but a stray close-up blip with pit road still open must not cut the skip short).
            greenNear = greenNear && !FullCourseCaution.PitRoadOpen;
            var rt = RacePositionTracker.Instance;
            // The race ended under this caution: no restart close-up is coming, so the line is where it stops.
            finished = rt != null && RaceDirector.TookChequer(rt.PlayerTransform);
        }
        return Offered(GameSession.IsMultiplayer, phase, greenNear, auto, PadInput.OnFoot, leaderCaught, _line.Crossed,
                       finished, onPitRoad, BroadcastController.IsBroadcasting);
    }

    // Notes every car's lap as a caution comes out, then watches the player's car for the line.
    void TrackCautionLap()
    {
        if (!RaceStart.IsCaution)
        {
            if (_inCaution) _line.Reset();
            _inCaution = false;
            return;
        }
        var rt = RacePositionTracker.Instance;
        if (rt == null) return;
        if (!_inCaution)
        {
            _inCaution = true;
            _line.Reset();
            var cars = rt.Order;
            for (int i = 0; i < cars.Count; i++) if (cars[i].tf != null) _line.Note(cars[i].tf, cars[i].lap);
        }
        var player = rt.PlayerTransform;
        if (player != null) _line.Step(player, rt.PlayerLap);
    }

    void Update()
    {
        TrackCautionLap();
        bool offered = OfferedNow();

        // Auto switched off mid-skip: back to normal speed for the player to take the wheel. Only as it is switched off -
        // they can press the skip again while the AI is still waiting for the tap.
        var drive = DriveModeController.Current;
        bool handBack = drive != null && drive.HandBackPending;
        if (handBack && !_handBackWasPending) SetSkipping(false);
        _handBackWasPending = handBack;

        // Gone to the broadcast mid-skip: that is to watch, so back to normal speed.
        bool broadcasting = BroadcastController.IsBroadcasting;
        if (broadcasting && !_wasBroadcasting) SetSkipping(false);
        _wasBroadcasting = broadcasting;

        bool asked = _pressed;
        _pressed = false;
        if (offered && !PadInput.ModalOpen)
        {
            var kb = Keyboard.current;
            if (kb != null && skipKey != Key.None && kb[skipKey].wasPressedThisFrame) asked = true;
            if (PadInput.PressedDriving(PadBindings.SkipPaceLap)) asked = true;
        }
        if (asked && offered) SetSkipping(!_skipping);
        if (_skipping && !offered) SetSkipping(false);   // nearly green, green, or the player took the wheel

        // Paused (timeScale 0): leave the clock alone. The pause menu puts back whatever it found.
        if (Time.timeScale > 0f)
        {
            if (_skipping && !Mathf.Approximately(Time.timeScale, skipTimeScale)) Time.timeScale = skipTimeScale;
            if (_restorePending)
            {
                _restorePending = false;
                if (!_skipping && Mathf.Approximately(Time.timeScale, skipTimeScale)) Time.timeScale = 1f;
            }
        }
    }

    void SetSkipping(bool on)
    {
        if (_skipping == on) return;
        _skipping = on;
        Skipping = on;
        if (on)
        {
            if (Time.timeScale > 0f) Time.timeScale = skipTimeScale;
            return;
        }
        if (Time.timeScale > 0f) Time.timeScale = 1f;
        else _restorePending = true;
    }

    void OnDisable()
    {
        if (_skipping)
        {
            _skipping = false;
            Skipping = false;
            Time.timeScale = 1f;   // a scene change mid-skip must not hand the next scene a fast clock
        }
    }

    void OnGUI()
    {
        if (!OfferedNow() || PadInput.ModalOpen || RacePauseMenu.IsPaused) return;
        using var big = PixelGUI.MustRead();   // a size up on a phone or tablet, as every prompt is

        string text = _skipping ? "Skipping..." : RaceStart.IsCaution ? "Skip caution" : "Skip pacing";
        string key = skipKey != Key.None ? skipKey.ToString() : null;
        _icons.Clear();
        if (InputGlyphs.UsingGamepad)
        {
            var icon = InputGlyphs.Icon(PadBindings.SkipPaceLap);
            if (icon != null) _icons.Add(icon);
            else key = InputGlyphs.PadName(PadBindings.SkipPaceLap);
        }
        float bottomMargin = PixelGUI.PromptBottomMargin, maxWidth = 0f;
        if (TouchDriveControls.Active) PlaceClearOfTouchControls(key, text, out bottomMargin, out maxWidth);
        if (PixelGUI.PromptButton(key, text, _icons, PixelGUI.ActionIcon.Next, bottomMargin, maxWidth)) _pressed = true;
    }

    // Kit px between the plate and anything it steps up over.
    const float ClearGap = 6f;
    readonly List<Draftmaster.Controls.TouchRect> _obstacles = new List<Draftmaster.Controls.TouchRect>();

    // On a phone the prompt strip along the foot of the screen is the touch controls': the plate sat across the faded
    // wheel and pedals and, upright, the lane pick and the headset / TV / teammates buttons over the steering. Held
    // landscape it keeps to the gap between the steering and the pedals (wrapping if it has to); held upright it is
    // on one line, over the controls. Either way it then stands clear above every control
    // and foot-of-screen readout its span crosses (TouchPromptPlace). Called inside OnGUI's MustRead scope, so the
    // plate is measured at the size it is drawn.
    void PlaceClearOfTouchControls(string key, string text, out float bottomMargin, out float maxWidth)
    {
        float gap = PixelGUI.Px(ClearGap);
        bool upright = Screen.height > Screen.width;
        if (upright)
        {
            // On one line wherever the plate fits across the screen (Josh, 2026-12-27); two only on a narrower one.
            float oneLine = PixelGUI.PromptButtonOneLineWidth(key, text, _icons, PixelGUI.ActionIcon.Next);
            maxWidth = oneLine <= Screen.width - 2f * gap ? oneLine
                     : PixelGUI.PromptButtonTwoLineWidth(key, text, _icons, PixelGUI.ActionIcon.Next);
        }
        else
        {
            float room = Draftmaster.Controls.TouchPromptPlace.LandscapeMaxWidth(
                Screen.width, TouchDriveControls.SteerControlsRight, TouchDriveControls.BrakeRect.x, gap);
            // Too square a screen for the plate to fit the gap even on two lines: full width, and it steps up over the
            // controls instead.
            float twoLines = PixelGUI.PromptButtonTwoLineWidth(key, text, _icons, PixelGUI.ActionIcon.Next);
            maxWidth = room >= twoLines ? room : 0f;
        }

        var size = PixelGUI.PromptButtonSize(key, text, _icons, PixelGUI.ActionIcon.Next, maxWidth);
        float xMin = Mathf.Round((Screen.width - size.x) * 0.5f), xMax = xMin + size.x;

        _obstacles.Clear();
        TouchDriveControls.BottomControls(_obstacles);
        // The rev counter: over the pedals upright, beside them landscape.
        var dial = IronOvalRaceHUD.DialRect;
        if (dial.width > 0f) _obstacles.Add(new Draftmaster.Controls.TouchRect(dial.x, dial.y, dial.width, dial.height));
        // The lap timing strip, centred along the foot: under any centred plate.
        var strip = LapTimingManager.StripTop;
        if (strip.HasValue) _obstacles.Add(new Draftmaster.Controls.TouchRect(0f, strip.Value, Screen.width, Screen.height - strip.Value));

        float bottom = Screen.height - PixelGUI.Px(PixelGUI.PromptBottomMargin);
        bottom = Draftmaster.Controls.TouchPromptPlace.Bottom(xMin, xMax, bottom, gap, _obstacles);
        // Landscape, the rev counter and the meter plate at the foot beside the controls.
        var foot = IronOvalRaceHUD.FootReadoutTop(xMin - gap, xMax + gap);
        if (foot.HasValue) bottom = Mathf.Min(bottom, foot.Value - gap);

        bottomMargin = (Screen.height - bottom) / PixelGUI.Scale;
    }
}
