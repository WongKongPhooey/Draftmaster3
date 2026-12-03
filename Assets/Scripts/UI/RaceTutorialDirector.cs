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
// other prompt in the game), or a line from the crew chief as a PixelGUI.Speech plate drawn here. The first step
// is the crew chief's welcome, and PitLaneStart does not hand the car over until it is read (HoldingStart). The
// tutorial skips the setup sheet; control prompts would stand down behind one if anything opened it.
//
// It also brings TutorialLeaderCrash along: the leader wrecks on lap 2, and on Lanes the moment it hits the wall the
// wreck's prompts (RaceTutorialScript.Wreck - triple-tap to take the wheel) go up over whatever step is showing.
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
    bool _wreckSeen;       // the wreck's prompts have been offered (put up, or left out on Manual)

    public static RaceTutorialDirector Current { get; private set; }
    public RaceTutorialSequence Sequence => _sequence;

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

    void OnDestroy()
    {
        if (Current == this) Current = null;
        if (_shown != null) ControlHints.Hide(HintPrefix + _shown.id);
    }

    void Update()
    {
        if (!TutorialRace.Active) { Show(null); enabled = false; return; }

        if (!_wreckSeen && _wreck != null && _wreck.Crashed)
        {
            _wreckSeen = true;
            // Left out on Manual (they are steering already), and for a player not on Auto it is done on its
            // first frame and never shows.
            _sequence.Interject(RaceTutorialScript.Wreck());
        }

        var before = _sequence.Current;
        if (before != null && before.check == TutorialCheck.Choose) StepSelection(before);

        var input = Read();
        _tapped = false;
        _clicked = -1;
        if (_sequence.Tick(input) && before != null && before.check == TutorialCheck.Choose) Apply(_sequence.Choice);

        // A control prompt waits for the setup sheet to close; there is nothing to drive behind it.
        var step = _sequence.Current;
        bool sheetUp = CarSetupPanelUI.IsOpen || PitLaneStart.InSetup;
        Show(step != null && step.speaker == null && !sheetUp ? step : null);
        // Through the script, but the wreck may still be to come: stay up for its prompts.
        if (_sequence.Finished && (_wreckSeen || _wreck == null || _wreck.Over)) { Show(null); enabled = false; }
    }

    void OnGUI()
    {
        var step = _sequence != null ? _sequence.Current : null;
        if (step == null || step.speaker == null || !enabled) return;
        if (RacePauseMenu.IsPaused || ScreenFade.Busy) return;

        GUI.depth = -10;   // over the race HUD
        var theme = PixelUITheme.Instance;
        var icon = theme != null ? theme.Icon(step.speaker) : null;
        if (step.check == TutorialCheck.Choose && step.choices != null)
        {
            if (_selectedFor != step) return;   // Update sets the selection up first
            var labels = new string[step.choices.Length];
            var details = new string[step.choices.Length];
            for (int i = 0; i < labels.Length; i++) { labels[i] = step.choices[i].label; details[i] = step.choices[i].text; }
            PixelGUI.SpeechChoice(icon, step.text, labels, details, _selected, out int clicked, "ENTER", PadBindings.Confirm);
            if (clicked >= 0) { _selected = clicked; _clicked = clicked; }
            return;
        }

        var box = PixelGUI.Speech(icon, step.text, "ENTER", PadBindings.Confirm);
        if (box.width > 0f && TouchTaps.Button(box, GUIContent.none, GUIStyle.none)) _tapped = true;
    }

    // ------------------------------------------------------------------ questions

    // Left / right (keys, d-pad, a push of the stick) walk the answers. The highlight starts on whatever the
    // setting already is, so a player who has been here before sees their own answer.
    void StepSelection(TutorialStep step)
    {
        int n = step.choices != null ? step.choices.Length : 0;
        if (n == 0) return;
        if (_selectedFor != step)
        {
            _selectedFor = step;
            _selected = Mathf.Max(0, IndexOf(step, CurrentSetting(step)));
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

    static int IndexOf(TutorialStep step, string id)
    {
        for (int i = 0; i < step.choices.Length; i++) if (step.choices[i].id == id) return i;
        return -1;
    }

    // Which answer the game is already set to, for the questions that are a setting.
    static string CurrentSetting(TutorialStep step) =>
        step.id == "drivestyle" ? (LegacyLaneControls.Enabled ? RaceTutorialScript.Lanes : RaceTutorialScript.Manual) : null;

    // Act on an answer. "How do you want to drive?" IS the OPTIONS > Controls setting, so it is written there and
    // the race drives that way from now on, tutorial or not.
    static void Apply(string choice)
    {
        if (choice == RaceTutorialScript.Lanes) LegacyLaneControls.Enabled = true;
        else if (choice == RaceTutorialScript.Manual) LegacyLaneControls.Enabled = false;
        PlayerPrefs.Save();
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
            throttle = human != null ? human.ThrottleInput : 0f,
            brake = human != null ? human.BrakeInput : 0f,
            steer = human != null ? human.SteerInput : 0f,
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
        };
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

    static bool Confirmed()
    {
        var kb = Keyboard.current;
        if (kb != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame
                           || kb.spaceKey.wasPressedThisFrame || kb.eKey.wasPressedThisFrame)) return true;
        var pad = Gamepad.current;
        var control = pad != null ? PadInput.Control(pad, PadBindings.Confirm) : null;
        return control != null && control.wasPressedThisFrame;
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
        ControlHints.Show(HintPrefix + step.id, step.keyLabel, step.padLabel, step.text,
                          seconds: Mathf.Infinity, once: false, urgent: true,
                          touchText: string.IsNullOrEmpty(step.touchText) ? step.text : step.touchText);
    }
}
