using System;
using Draftmaster.Controls;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

// Runs the TUTORIAL race's control prompts (RaceTutorialScript) over the race HUD.
//
// Self-installing: any scene that loads while TutorialRace.Active and has a race in it (a PitLaneStart) gets one,
// so nothing is wired into RaceScene. It lives and dies with the scene — RACE AGAIN reloads it and the tutorial
// starts over, QUIT TO TITLE ends it (the title screen clears TutorialRace.Active).
//
// Each frame it reads the car and the keys into a RaceTutorialInput, steps the pure sequence, and keeps the
// current step on screen: a control prompt through ControlHints (the same plate, keycaps and pad icons as every
// other prompt in the game), or a line from the crew chief as a PixelGUI.Speech plate drawn here - both in the
// middle of the screen (PixelGUI.Centre), not the bottom strip other prompts use, and a size up on a phone or
// tablet (PixelGUI.MustRead). The first step
// is the crew chief's welcome, and PitLaneStart does not hand the car over until it is read (HoldingStart). The
// tutorial skips the setup sheet; control prompts would stand down behind one if anything opened it.
//
// Auto is the lane controls (DriveModeController). The car starts in its box with Auto off, and the first prompt has
// the player switch Auto on to get out of the box; the race stands still until they do. They then learn to drive it on the pace lap, and hand it back to Auto once they are back in place in the
// pack (RaceTutorialInput.inPlace), or as the field closes up for the start (TutorialCloseUp) at the latest.
//
// It also brings TutorialLeaderCrash along: the leader wrecks on lap 2, and Auto drives the player round it. Once
// past it with the caution out, a prompt points at the broadcast view's replay of it (UpdateReplayCall).
// Under the caution that follows, as the car runs up to the pit entry with pit road open, it goes on Auto and the
// pit-stop prompt goes up (UpdatePitCall).
//
// A prompt that asks for an action (TutorialStep.pauses) stops the race while it is up - the clock at 0, the sound
// paused, as the pause menu does - until the player starts doing it, so there is time to read it. The car reads its pedals in FixedUpdate, which a stopped clock never runs,
// so while frozen the keys, pad and touch pedals are read here instead.
public class RaceTutorialDirector : MonoBehaviour
{
    const string HintPrefix = "tutorial.";

    RaceTutorialSequence _sequence;
    TutorialStep _shown;
    bool _tapped;          // the speech plate was tapped or clicked in OnGUI; read by the next Update
    int _selected = -1;    // the highlighted answer on a question step (-1 = not set up for this step yet)
    int _clicked = -1;     // an answer card clicked or tapped in OnGUI; read by the next Update
    TutorialStep _selectedFor;
    float _lastStickX;
    TrackBuilder _turnTwoTrack;     // the road _turnTwo was read off
    TurnTwoWindow _turnTwo;
    bool _hasTurnTwo;
    TutorialLeaderCrash _wreck;
    bool _clearOfWreck;    // the player's car has been past where the leader hit the wall (latched)
    bool _replayOffered;   // the wreck's replay prompt has been up, or the player found the broadcast view first
    float _wreckAtM;       // where on the lap the leader hit the wall
    bool _wreckSeen;       // the leader has hit the wall

    // The pit stop under the first caution (UpdatePitCall).
    enum PitCall { Waiting, Called, Done }
    PitCall _pitCall;
    bool _pitTookWheel;    // the player was driving it themselves: the car is handed back once the stop is made
    bool _pitBookedForThem;
    bool _pitSeenPitting;
    float _wreckOverAt = -1f;   // unscaled time the staged wreck finished, for a caution that never comes

    // The race stopped for a prompt (ApplyFreeze), and the clock to put back when the player gets on with it.
    bool _frozen;
    float _resumeScale = 1f;

    public static RaceTutorialDirector Current { get; private set; }
    public RaceTutorialSequence Sequence => _sequence;

    // A crew chief line is up, waiting to be pressed on (Enter / A).
    public static bool WantsConfirm =>
        Current != null && Current.enabled && Current._sequence.Current?.speaker != null;

    // PitLaneStart waits on this before it hands the car over: the tutorial's step on screen has to be read first.
    public static bool HoldingStart
    {
        get
        {
            var d = Current;
            if (d == null || !d.enabled || !TutorialRace.Active || d._sequence.Finished) return false;
            var steps = d._sequence.Steps;
            return d._sequence.Index < steps.Count && steps[d._sequence.Index].holdsStart;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Install()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (!TutorialRace.Active || Current != null) return;
        if (FindFirstObjectByType<PitLaneStart>() == null) return;
        var go = new GameObject("RaceTutorialDirector");
        SceneManager.MoveGameObjectToScene(go, scene);
        go.AddComponent<RaceTutorialDirector>();
    }

    void Awake()
    {
        Current = this;
        _sequence = new RaceTutorialSequence(RaceTutorialScript.Default());
        _wreck = gameObject.AddComponent<TutorialLeaderCrash>();
    }

    void OnDisable() => ApplyFreeze(false, force: true);

    void OnDestroy()
    {
        ApplyFreeze(false, force: true);
        DriveModeController.HighlightAuto = BroadcastController.HighlightButton = false;
        if (Current == this) Current = null;
        if (_shown != null) ControlHints.Hide(HintPrefix + _shown.id);
    }

    void Update()
    {
        if (!TutorialRace.Active) { Show(null); DriveModeController.HighlightAuto = BroadcastController.HighlightButton = false; enabled = false; return; }

        if (!_wreckSeen && _wreck != null && _wreck.Crashed)
        {
            _wreckSeen = true;
            var road = TrackPackage.ActiveTrack;
            if (road != null && _wreck.Leader != null) _wreckAtM = road.NearestCenterlineDistance(_wreck.Leader.position);
        }
        UpdateReplayCall();
        UpdatePitCall();

        var before = _sequence.Current;
        if (before != null && before.check == TutorialCheck.Choose) StepSelection(before);

        var input = Read();
        _tapped = false;
        _clicked = -1;
        _sequence.Tick(input);

        // A control prompt waits for the setup sheet to close; there is nothing to drive behind it.
        var step = _sequence.Current;
        bool sheetUp = CarSetupPanelUI.IsOpen || PitLaneStart.InSetup;
        bool prompt = step != null && step.speaker == null && !sheetUp;
        Show(prompt ? step : null);
        ApplyFreeze(prompt && _sequence.Frozen);
        // A step asking for Auto on lights the AUTO button up: its border pulses until the car is on Auto.
        DriveModeController.HighlightAuto = prompt && step.check == TutorialCheck.AutoOn;
        BroadcastController.HighlightButton = prompt && step.check == TutorialCheck.BroadcastOn;
        // Through the script, but the wreck - and the caution's pit stop - may still be to come: stay up for them.
        if (_sequence.Finished && (_wreckSeen || _wreck == null || _wreck.Over) && _pitCall == PitCall.Done)
        {
            Show(null);
            DriveModeController.HighlightAuto = BroadcastController.HighlightButton = false;
            enabled = false;
        }
    }

    // ------------------------------------------------------------------ stopping the race for a prompt

    // Hold the race still while a pausing prompt waits for the player, and let it go once they start. Asserted every
    // frame while on: the pause menu, closed over a frozen race, puts the clock back to 1 and the sound back on.
    // While the menu is open it owns both. `force` lets go whatever the menu says (the director going away).
    void ApplyFreeze(bool on, bool force = false)
    {
        if (on)
        {
            if (!_frozen)
            {
                _frozen = true;
                _resumeScale = Time.timeScale > 0f ? Time.timeScale : 1f;
            }
            if (RacePauseMenu.IsPaused) return;
            Time.timeScale = 0f;
            AudioListener.pause = true;
            return;
        }

        if (!_frozen) return;
        _frozen = false;
        if (RacePauseMenu.IsPaused && !force) return;   // Resume puts back what the menu found
        Time.timeScale = _resumeScale;
        AudioListener.pause = false;
    }

    // ------------------------------------------------------------------ the wreck's replay

    // Clear of the wreck with its caution out: point the player at the broadcast view, which loops the wreck until the
    // green (RaceTutorialScript.Replay). Waits for the replay to be cut, and for the
    // pit stop if that is under way. Only while the TV button is there to press - the race stands still for it. Once.
    void UpdateReplayCall()
    {
        if (_replayOffered || !_wreckSeen) return;
        if (!_clearOfWreck)
        {
            var road = TrackPackage.ActiveTrack;
            var car = DriveModeController.Current != null ? DriveModeController.Current.PlayerCar : null;
            if (road == null || road.track == null || car == null) return;
            _clearOfWreck = TutorialReplayCall.PastWreck(road.NearestCenterlineDistance(car.transform.position), _wreckAtM,
                                                         LapLength(road)) >= TutorialReplayCall.ClearM;
        }
        if (BroadcastController.IsBroadcasting && RaceStart.IsCaution) { _replayOffered = true; return; }

        var recorder = WreckReplayRecorder.Instance;
        bool ready = recorder != null && recorder.Clip != null && !RaceDirector.StageCaution;
        if (!TutorialReplayCall.ShouldPrompt(_clearOfWreck, RaceStart.IsCaution, ready)) return;
        if (_pitCall == PitCall.Called) return;
        var tv = BroadcastController.Current;
        if (tv == null || !tv.ButtonShown) return;
        _replayOffered = _sequence.Interject(RaceTutorialScript.Replay());
    }

    // ------------------------------------------------------------------ the caution's pit stop

    // The first full-course caution (the staged wreck's, as a rule), on the pass with pit road open: as the player's
    // car runs up to the pit entry it is put on Auto if it is not already, and the pit-stop prompt goes up
    // (RaceTutorialScript.PitStop) - the PIT button on a phone, P on a keyboard. A player who has not booked the stop
    // by the time the car has to decide on it has it booked for them, so the stop is always made (TutorialPitCall).
    // A car the tutorial took off a player driving it themselves is handed back once it is out of the pits, as the PIT
    // button does from the wheel (a tap of gas or brake and it is theirs). Once per race.
    void UpdatePitCall()
    {
        if (_pitCall == PitCall.Done) return;
        var drive = DriveModeController.Current;
        var car = drive != null ? drive.PlayerCar : null;
        var road = TrackPackage.ActiveTrack;
        if (drive == null || car == null || road == null || road.track == null) return;
        var pit = car.GetComponent<PitStopController>();

        if (_pitCall == PitCall.Waiting)
        {
            if (!RaceStart.IsCaution) return;
            float toEntry = MetresToPitEntry(road, car.transform.position);
            float decide = pit != null ? pit.DecideWithinM : DefaultDecideWithinM;
            float window = pit != null ? pit.pitEntryWindow : DefaultEntryWindowM;
            if (!TutorialPitCall.ShouldPrompt(true, FullCourseCaution.PitRoadOpen, toEntry,
                                              FullCourseCaution.PitRoadOpenMetresLeft, decide, window)) return;
            if (!drive.PitButtonShown) return;   // not in the seat, on pit road already, or no box to stop in

            bool booked = PitRoad.IsStopping(pit);
            // One event at a time: behind the wreck's prompts, wait for them to go (the run in is long enough).
            if (!booked && !_sequence.Interject(RaceTutorialScript.PitStop())) return;

            _pitCall = PitCall.Called;
            // The broadcast view has no PIT button to hit, and the player may well be there: the replay prompt sent them.
            if (!booked && BroadcastController.IsBroadcasting) BroadcastController.Current.Toggle();
            _pitTookWheel = drive.IsDriving || drive.HandBackPending;
            if (drive.IsDriving || drive.HandBackPending) drive.SetDriving(false);   // Auto makes the stop
            Debug.Log($"[TutorialPit] caution pit call {toEntry:0} m from the pit entry" +
                      (_pitTookWheel ? " - car put on Auto" : "") + (booked ? " - stop already booked" : ""));
            return;
        }

        // Called: book it for them in time, then wait for the car to be back out.
        if (pit == null) return;   // Auto fits the pit brain (DriveModeController); next frame
        if (pit.IsPitting) _pitSeenPitting = true;
        bool waiting = PitRoad.IsStopping(pit);
        if (!waiting && !_pitSeenPitting && !_pitBookedForThem && RaceStart.IsCaution
            && TutorialPitCall.MustBook(MetresToPitEntry(road, car.transform.position), pit.DecideWithinM, pit.pitEntryWindow))
        {
            pit.RequestStop();
            _pitBookedForThem = true;
            Debug.Log("[TutorialPit] stop not booked by the run in - booked for the player");
            return;
        }

        // Out of the pits again - or the caution over with no stop in hand.
        bool over = _pitSeenPitting ? !pit.IsPitting : !waiting && !RaceStart.IsCaution;
        if (!over) return;
        _pitCall = PitCall.Done;
        if (_pitTookWheel && !drive.IsDriving && !drive.HandBackPending) drive.Toggle();   // arm the hand-back
    }

    // PitStopController's defaults, for a car with no pit brain yet (it is fitted when Auto takes the car).
    const float DefaultDecideWithinM = 350f;
    const float DefaultEntryWindowM = 25f;

    // Road (m) from `pos` to the pit entry, round the lap.
    static float MetresToPitEntry(TrackBuilder road, Vector3 pos)
    {
        float lap = LapLength(road);
        if (lap <= 0f) return float.MaxValue;
        return Mathf.Repeat(road.track.PitEntryDistanceOnLap - road.NearestCenterlineDistance(pos), lap);
    }

    static float LapLength(TrackBuilder road)
    {
        var segs = road.track.segments;
        float lap = 0f;
        if (segs != null) foreach (var s in segs) lap += Mathf.Max(0f, s.length);
        return lap;
    }

    void OnGUI()
    {
        var step = _sequence != null ? _sequence.Current : null;
        if (step == null || step.speaker == null || !enabled) return;
        if (RacePauseMenu.IsPaused || ScreenFade.Busy) return;

        GUI.depth = -10;   // over the race HUD
        var theme = PixelUITheme.Instance;
        var icon = theme != null ? theme.Icon(step.speaker) : null;
        // Bigger on a phone or tablet, as the control prompts are (ControlHints' mustRead).
        using var big = PixelGUI.MustRead();
        if (step.check == TutorialCheck.Choose && step.choices != null)
        {
            if (_selectedFor != step) return;   // Update sets the selection up first
            var labels = new string[step.choices.Length];
            var details = new string[step.choices.Length];
            for (int i = 0; i < labels.Length; i++) { labels[i] = step.choices[i].label; details[i] = step.choices[i].text; }
            PixelGUI.SpeechChoice(icon, step.text, labels, details, _selected, out int clicked, "ENTER", PadBindings.Confirm,
                                  PixelGUI.Centre);
            if (clicked >= 0) { _selected = clicked; _clicked = clicked; }
            return;
        }

        var box = PixelGUI.Speech(icon, step.text, "ENTER", PadBindings.Confirm, PixelGUI.Centre);
        if (box.width > 0f && TouchTaps.Button(box, GUIContent.none, GUIStyle.none)) _tapped = true;
    }

    // ------------------------------------------------------------------ questions

    // For a step that asks the player to choose (TutorialCheck.Choose; the shipped script has none since the drive-style
    // question went): left / right (keys, d-pad, a push of the stick) walk the answers, from the first.
    void StepSelection(TutorialStep step)
    {
        int n = step.choices != null ? step.choices.Length : 0;
        if (n == 0) return;
        if (_selectedFor != step)
        {
            _selectedFor = step;
            _selected = 0;
        }

        int move = 0;
        var kb = Keyboard.current;
        if (kb != null)
        {
            if (kb.leftArrowKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame) move--;
            if (kb.rightArrowKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame) move++;
        }
        var pad = Gamepad.current;
        if (pad != null)
        {
            if (pad.dpad.left.wasPressedThisFrame) move--;
            if (pad.dpad.right.wasPressedThisFrame) move++;
            float x = pad.leftStick.ReadValue().x;
            if (x <= -0.6f && _lastStickX > -0.6f) move--;
            if (x >= 0.6f && _lastStickX < 0.6f) move++;
            _lastStickX = x;
        }
        if (move != 0) _selected = Mathf.Clamp(_selected + move, 0, n - 1);
    }

    RaceTutorialInput Read()
    {
        var human = PlayerVehicleController.Human;
        var drive = DriveModeController.Current;
        var mine = PlayerVehicleController.Local;
        var limiter = mine != null ? mine.GetComponent<PitLimiter>() : null;
        var step = _sequence.Current;

        return new RaceTutorialInput
        {
            dt = Time.deltaTime,   // a paused race (timeScale 0) teaches nothing
            driving = human != null && !PitLaneStart.InSetup,
            auto = drive != null && drive.AutoCar != null,
            // The car's own reading, refreshed in FixedUpdate - which a frozen race does not run, so then the controls
            // are read directly, as the car would read them.
            throttle = _frozen ? RawPedal(throttle: true) : human != null ? human.ThrottleInput : 0f,
            brake = _frozen ? RawPedal(throttle: false) : human != null ? human.BrakeInput : 0f,
            steer = _frozen ? RawSteer() : human != null ? human.SteerInput : 0f,
            steerRaw = RawSteer(),
            onPitRoad = limiter != null && limiter.InPitZone,
            green = RaceStart.IsGreen,
            pressed = step != null && Pressed(step),
            confirmed = step != null && step.speaker != null && (_tapped || Confirmed()),
            picked = step != null && step.check == TutorialCheck.Choose && _selectedFor == step
                     && (_clicked >= 0 || Confirmed()),
            chosen = _clicked >= 0 ? _clicked : _selected,
            touch = InputGlyphs.UsingTouch,
            inTurnTwo = RaceStart.IsGreen && !_sequence.ReachedTurnTwo && InTurnTwo(mine),
            broadcasting = BroadcastController.IsBroadcasting,
            pitBooked = drive != null && drive.PitBooked,
            eventsOver = EventsOver(),
            inPlace = mine != null && RaceStart.IsFormation && mine.TryGetComponent(out PaceLapAssist pace) && pace.InPlace,
            closingUp = ClosingUp(),
        };
    }

    // The pace lap's field is closing up for the start, or about to (TutorialCloseUp): the driving lessons end and the
    // car goes back to Auto. Only on the pace lap - a caution's close-up is not the start.
    static bool ClosingUp()
    {
        if (!RaceStart.IsFormation) return false;
        var formation = FormationDirector.Instance;
        if (formation == null) return false;
        var sc = formation.SafetyCarInstance;
        return TutorialCloseUp.Due(formation.FieldClosingUp, sc != null ? sc.MetresToPitIn : -1f,
                                   formation.closeUpDistanceM);
    }

    // How long after the wreck a caution has to come for its pit stop to be waited for.
    const float CautionWaitSeconds = 20f;

    // The race part of the lesson - the wreck and the pit stop under its caution - is done, so the closing lines
    // ("pause any time", "that's the basics") can come up without telling the player they are finished before the
    // pit stop. Also done when it is never coming: no wreck staged, or a wreck the race never threw a caution for.
    bool EventsOver()
    {
        if (_pitCall == PitCall.Done || _wreck == null) return true;
        if (_pitCall == PitCall.Called || !_wreck.Over) return false;
        if (!_wreck.Crashed) return true;   // the wreck was never staged (no leader, no turn 2)
        if (RaceStart.IsCaution) return false;   // the pit call follows on the run to the entry
        if (_wreckOverAt < 0f) _wreckOverAt = Time.unscaledTime;
        return Time.unscaledTime - _wreckOverAt >= CautionWaitSeconds;
    }

    // Whether the player's own car (driving it or on Auto) is in turn 2. Only asked from the green until the
    // sequence has seen it once. A track with no turn named 2 counts as there, so a step waiting on it still
    // comes up after the green rather than never.
    bool InTurnTwo(PlayerVehicleController car)
    {
        var road = TrackPackage.ActiveTrack;
        if (car == null || road == null || road.track == null || road.track.segments == null) return false;
        if (road != _turnTwoTrack)
        {
            _turnTwoTrack = road;
            var segs = road.track.segments;
            var labels = new string[segs.Length];
            var lengths = new float[segs.Length];
            var angles = new float[segs.Length];
            for (int i = 0; i < segs.Length; i++) { labels[i] = segs[i].label; lengths[i] = segs[i].length; angles[i] = segs[i].angle; }
            _hasTurnTwo = TurnTwoWindow.Find(labels, lengths, angles, out _turnTwo);
        }
        return !_hasTurnTwo || _turnTwo.Contains(road.NearestCenterlineDistance(car.transform.position));
    }

    // The steering as the player is pushing it, whoever has the car: on Lanes the AI drives and the push picks the lane.
    static float RawSteer()
    {
        float steer = 0f;
        var pad = Gamepad.current;
        if (pad != null) steer = pad.leftStick.ReadValue().x;
        if (TouchDriveControls.Steer != 0f) steer = TouchDriveControls.Steer;
        var kb = Keyboard.current;
        if (kb != null)
        {
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) steer = -1f;
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) steer = 1f;
        }
        return steer;
    }

    // A pedal as PlayerVehicleController reads it: pad trigger, the phone's touch pedal, W/S or the arrow keys.
    static float RawPedal(bool throttle)
    {
        float v = 0f;
        var pad = Gamepad.current;
        if (pad != null) v = (throttle ? pad.rightTrigger : pad.leftTrigger).ReadValue();
        if (TouchDriveControls.Active) v = Mathf.Max(v, throttle ? TouchDriveControls.Throttle : TouchDriveControls.Brake);
        var kb = Keyboard.current;
        if (kb != null && (throttle ? kb.wKey.isPressed || kb.upArrowKey.isPressed
                                    : kb.sKey.isPressed || kb.downArrowKey.isPressed)) v = 1f;
        return v;
    }

    static bool Confirmed()
    {
        var kb = Keyboard.current;
        if (kb != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame
                           || kb.spaceKey.wasPressedThisFrame || kb.eKey.wasPressedThisFrame)) return true;
        var pad = Gamepad.current;
        var control = pad != null ? PadInput.Control(pad, PadBindings.Confirm) : null;
        if (control == null || !control.wasPressedThisFrame) return false;
        PadInput.Consume();   // the line's own press: not the Auto button's as well
        return true;
    }

    static bool Pressed(TutorialStep step)
    {
        var kb = Keyboard.current;
        if (kb != null && !string.IsNullOrEmpty(step.pressKey)
            && Enum.TryParse(step.pressKey, true, out Key key) && key != Key.None
            && kb[key].wasPressedThisFrame) return true;

        var pad = Gamepad.current;
        if (pad != null && step.pressPad != PadButton.None)
        {
            var control = PadInput.Control(pad, step.pressPad);
            if (control != null && control.wasPressedThisFrame) return true;
        }
        return false;
    }

    // Keep exactly one tutorial prompt up: the current step's, or none between steps.
    void Show(TutorialStep step)
    {
        if (step == _shown) return;
        if (_shown != null) ControlHints.Hide(HintPrefix + _shown.id);
        _shown = step;
        if (step == null) return;

        // On a touch screen there is no keycap to show, so every step has phone text (its own, else the same line).
        // Centred and, on a phone, bigger: the tutorial's prompts are the point of the race, not a side note.
        ControlHints.Show(HintPrefix + step.id, step.keyLabel, step.padLabel, step.text,
                          seconds: Mathf.Infinity, once: false, urgent: true,
                          touchText: string.IsNullOrEmpty(step.touchText) ? step.text : step.touchText,
                          mustRead: true);
    }
}
