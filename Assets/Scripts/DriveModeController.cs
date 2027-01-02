using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Draftmaster.Controls;

// Driving vs Auto, the hand-off itself.
// - Driving ON  : the player drives their car normally (PlayerVehicleController).
// - Driving OFF : Auto. The car is handed to the AI (kinematic SplineDriver) and the camera stays on it. Watching
//                 the rest of the field is the crew chief's job (CrewChiefController).
// - Flipping Auto back OFF does not hand the car straight back: the AI keeps driving until the player taps the
//   accelerator or the brake (AutoHandBack), so control changes hands on a pedal the player chose to press, not
//   mid-corner with their thumbs off everything. Toggling again while it waits keeps Auto on. Only the player's
//   own toggle waits; a system putting them back in the car (SetDriving(true)) hands it over at once.
//
// Handing the car over is also what happens when the player steps out of it, so it is driven by whoever they
// step into — the crew chief's headset in the HUD corner (CrewChiefController), the TEAM panel, co-op
// possession — plus the keyboard shortcut below and an AUTO button: the touch controls' top row on a phone,
// and on PC one of its own, stacked above the headset (AUTO with an ON / OFF chip, green ON while the AI has the car).
//
// Auto is Draftmaster 2's lane controls (no setting: Auto or Manual, 2026-12-18). With Auto on from the seat, left /
// right do not steer the car: each press moves it a lane across the road (Draftmaster.Controls.LaneSelect): the inside
// line, the middle line or the outside line, which the AI then drives (AIRacingBehaviour.playerLane), speed and
// following its own. On a road course the three are Defend, Ideal and Attack instead (Draftmaster.Sim.RoadCourseTactics).
// The brake is a LIFT there: held, it eases the car off the gas and never brakes, to save fuel (and cool the engine)
// while Auto goes on steering and racing (SplineInputDriver.playerLift).
// Auto off, the player steers with the keys, pad, wheel or touch controls. V and the AUTO button switch between the
// two (the usual pedal-tap hand-back); nothing switches Auto on for the player.
public class DriveModeController : MonoBehaviour
{
    [Header("Refs (auto-found if empty)")]
    [Tooltip("The player's car. Auto-finds the GameObject named playerCarName.")]
    public GameObject playerCar;
    public string playerCarName = "PlayerCar";
    [Tooltip("CameraFollow to retarget. Auto-found on Camera.main.")]
    public CameraFollow cameraFollow;

    [Header("Auto")]
    [Tooltip("Start the scene with the AI driving the player's car rather than the player.")]
    public bool startInBroadcast = false;

    [Header("Input")]
    // Renamed from toggleKey when the shortcut moved from V to Tab (2026-12-04), so the V saved in the scenes is
    // dropped rather than winning over the new default.
    [Tooltip("Keyboard shortcut to hand the car to the AI and back.")]
    public Key autoKey = Key.Tab;
    [Tooltip("Keyboard shortcut for the PIT button: book a stop, or call off the one booked. Shares its key with the " +
             "tow (StrandedTow), which has it while a tow is on offer.")]
    public Key pitKey = Key.P;

    [Tooltip("When true, another system (e.g. CrewChiefController) owns the camera, so handing the car over won't retarget it.")]
    public bool suppressBroadcastCamera = false;

    [Header("HUD (PC)")]
    [Tooltip("Gap from the bottom-left corner of the screen to the AUTO button, in 640x360 UI pixels (the PIT " +
             "button stands to its right, the lane pick centred above it). 12 px in, as the on-foot objective " +
             "widget sits in the same corner - that only shows on foot, and this only in the car.")]
    public Vector2 buttonMarginLeft = new Vector2(12f, 12f);


    public bool IsDriving => _driving;
    // Auto has been switched off and the AI is still driving, waiting for the player to tap a pedal.
    public bool HandBackPending => _handBack.Waiting;
    public GameObject PlayerCar => playerCar;
    // The player's own car while Auto drives it for them from the seat. The AI input driver Auto bolts on means
    // PlayerVehicleController.Human no longer answers with it, and the race HUD - position, lap, speed, tyres - still
    // belongs to it (PlayerVehicleController.Local). Null while the player drives (Human has the car), on foot, from
    // the pit wall, or while the AI brings the car home at the end of a session. The controller can be switched off:
    // behind the safety car FormationController hands the car to its SplineDriver.
    public PlayerVehicleController AutoCar => !_driving && InSeat ? _pvc : null;

    PlayerVehicleController _pvc;
    SplineDriver _spline;
    PitLaneStart _zoom;      // owns the camera ortho lerp; null on scenes without the pit-start flow
    bool _driving = true;
    GameObject _inputAddedTo;   // the car Auto put a SplineInputDriver on, to take it off again on the way back

    bool _keyPrev;
    readonly AutoHandBack _handBack = new AutoHandBack();
    readonly LaneSelect _laneSelect = new LaneSelect();
    bool _laneActive;            // the lane controls have the player's lane on the car's brain
    AIRacingBehaviour _laneBrain;
    // The car was on Auto when it was towed in (TowedToPits): Auto goes back on once the driver is sat in it again.
    bool _autoAfterTow;

    // The Draftmaster 2 lane controls are driving the player's car: Auto on, left / right picking the lane.
    public bool LaneSteering => _laneActive;
    // The lane they have it in, by name (Inside / Middle / Outside, or Left / Right on a road course). "" when off.
    public string LaneName => _laneActive && _laneBrain != null ? _laneBrain.PlayerLaneName(_laneSelect.Lane) : "";
    // ...as the HUD shows it, with arrows for the way(s) a press can move it, or cycling <, <<, <<< the way the car is
    // waiting for a gap to move (LaneSelect.HudLabel). "" when off.
    public string LaneLabel => LaneSelect.HudLabel(LaneName, _laneSelect.Lane, _laneWaitToward, Time.time - _laneWaitSince);

    // The way the lane pick is waiting for a gap (-1 left, +1 right, 0 not), held LaneWaitHoldSeconds past the last
    // step the brain said so, so a car alongside that blocks one step and not the next does not blink the arrows.
    int _laneWaitToward;
    float _laneWaitSince, _laneWaitSeen;
    const float LaneWaitHoldSeconds = 0.3f;

    // The scene's one auto-drive switch, for the touch controls' AUTO button (a phone has no V).
    public static DriveModeController Current { get; private set; }
    void OnEnable() => Current = this;
    void OnDisable()
    {
        KeepScreenOn(false);
        if (Current == this) Current = null;
    }

    void Start()
    {
        if (playerCar == null) playerCar = GameObject.Find(playerCarName);
        if (playerCar != null)
        {
            _pvc = playerCar.GetComponent<PlayerVehicleController>();
            _spline = playerCar.GetComponent<SplineDriver>();
        }
        if (cameraFollow == null && Camera.main != null) cameraFollow = Camera.main.GetComponent<CameraFollow>();
        _zoom = FindFirstObjectByType<PitLaneStart>();

        if (startInBroadcast) SetDriving(false);
        // Broadcast mode (the TV button beside the crew chief's headset) rides along with the car hand-off it uses.
        if (GetComponent<BroadcastController>() == null) gameObject.AddComponent<BroadcastController>();
        // A phone has the touch controls' own AUTO button in its top row. Decided once: in the editor, start Play
        // in the view you mean to test (Device Simulator = phone, Game view = PC) and stay in it.
        if (!TouchDriveControls.TouchPlatform) BuildButton();
    }

    void Update()
    {
        if (Keyboard.current != null && autoKey != Key.None)
        {
            bool held = Keyboard.current[autoKey].isPressed;
            if (held && !_keyPrev) Toggle();
            _keyPrev = held;
        }

        // On a pad it is a face button that means "confirm" everywhere else, so only from the seat and only
        // with nothing open over the race.
        if (PadPressed) Toggle();
        UpdatePitKey();

        UpdateAutoAfterTow();
        UpdateHandBack();
        UpdateChiefFuelCall();
        UpdateDeadEnginePitCall();
        UpdateWreckDamagePitCall();
        // Lanes put the car on Auto on the grid, before GridSpawner has published the player's pit box, and the one try
        // at fitting the pit brain then gave up for the race (Daytona, 2026-11-21). Tried again until it sticks; once
        // fitted this returns at once.
        if (!_driving && InSeat && RaceStart.IsRunning) EnsureAutoPitBrain();
        UpdatePitHandBack();
        UpdateLanes();
        UpdateLift();
        UpdateButton();
        KeepScreenOn(!_driving && !RaceDirector.InResults && Time.timeScale > 0f);
    }

    // ---- Phone screen ----

    // On Auto nobody has to touch the screen, so a phone would dim and lock itself mid-race. The screen is held on
    // while the AI has the car; the phone's own timeout is back once the player drives, pauses, reaches the results or
    // leaves the scene, so a phone put down on one of those still goes to sleep. The power button always works.
    bool _screenHeldOn;

    void KeepScreenOn(bool on)
    {
        if (on == _screenHeldOn) return;
        _screenHeldOn = on;
        Screen.sleepTimeout = on ? SleepTimeout.NeverSleep : SleepTimeout.SystemSetting;
    }

    // ---- The tow ----

    // PitLaneStart.TowToPits is about to park the player's car in its box. On Auto, the AI is taken off it the way
    // V takes it off - Auto off, the brain and its pit stop dropped, the car the human's - rather than the tow
    // switching the brain off underneath this component. That left Auto "on" here with nobody driving: the car came
    // back from the repair under the player's controls while the HUD, the touch controls (pedals hidden) and the
    // lane controls all still read it as Auto. A car that was on Auto goes back on Auto once the driver is back in
    // it (UpdateAutoAfterTow), lane controls and all. A car the player had asked to take back (hand-back waiting)
    // stays theirs, and so does one PIT put on Auto from the wheel (a dead engine coasting in, stranded on the way).
    public void TowedToPits(GameObject car)
    {
        if (car == null || car != playerCar) return;
        _autoAfterTow = !_driving && !_handBack.Waiting && !_pitHandBack && InSeat;
        SetDriving(true);
    }

    // Back in the towed car with its controls live - climbed back in after the crew finished, or handed back by the
    // repair in a race with no on-foot body - and nothing over the race: Auto goes back on.
    void UpdateAutoAfterTow()
    {
        if (!_autoAfterTow) return;
        if (!_driving) { _autoAfterTow = false; return; }   // on Auto again some other way
        if (!InSeat || PadInput.ModalOpen || _pvc == null || !_pvc.enabled) return;
        if (_zoom != null && !_zoom.IsDriving) return;
        _autoAfterTow = false;
        SetDriving(false);
    }

    // ---- Draftmaster 2 lane controls ----

    // In the seat and the car theirs: not on foot, not running the race from the pit wall, not being brought home.
    // The pad's button (A). It is also Confirm, so it is left alone while the setup sheet, the results or a line of the
    // tutorial is waiting for one.
    static bool PadPressed => PadInput.PressedDriving(PadBindings.DriveBroadcast) && !CarSetupPanelUI.IsOpen
                              && !RaceDirector.ResultsOnScreen && !RaceTutorialDirector.WantsConfirm;

    bool InSeat => playerCar != null && !PadInput.OnFoot && !CrewChiefController.IsCrewChief &&
                   !PracticeDirector.BringingPlayerIn && !RaceEndPitIn.HandedOverAtLine;

    // Two ways to drive, and no setting between them (Josh, 2026-12-18): Manual - the player steers, with keys, pad,
    // wheel or the touch controls - or Auto, which is the lanes: the AI drives and left / right pick the lane. So the
    // lanes have the car whenever Auto does from the seat, and never while the player drives; nothing puts a manual
    // car on Auto for them. Not while Auto is waiting to hand the car back (the AI drives its own line until the
    // pedal tap), not out of the seat (the crew chief's headset, the AI bringing the car home), and not in an AI-only
    // race being watched, where the car is the AI's to race as it likes.
    // AIOnlyRaceWatch is editor-only (it compiles out of a build), so a build never watches one.
#if UNITY_EDITOR
    public static bool WatchingAIOnlyRace => AIOnlyRaceWatch.Active;
#else
    public static bool WatchingAIOnlyRace => false;
#endif
    void UpdateLanes()
    {
        if (_driving || _handBack.Waiting || !InSeat || WatchingAIOnlyRace) { StopLanes(); return; }

        var brain = playerCar.GetComponent<AIRacingBehaviour>();
        if (brain == null) return;
        float steer = ReadSteer();
        if (!_laneActive || brain != _laneBrain)
        {
            StopLanes();
            _laneBrain = brain;
            _laneActive = true;
            // Start in the lane the car is nearest, so taking over does not swerve it; a held turn has to be let go.
            _laneSelect.Reset(brain.NearestPlayerLane(), steer);
        }
        else if (!PadInput.ModalOpen) _laneSelect.Update(steer);
        // Lined up two-wide for the start or a restart: the pick follows the column - inside column the inside lane,
        // outside column the lane it lines up on (the middle where that is the ideal, else the outside) - once per
        // start, so the car is not sent back out wide once it is up to speed. The player can still move it after.
        // Lane-AI ovals say so through the start lanes; pack ovals (Daytona) and road courses only through the
        // formation's column, read on the grid, the pace lap and while a caution lasts. On a road course the pick
        // is a tactic, not a column, and every start is on the Ideal.
        var spline = playerCar.GetComponent<SplineDriver>();
        bool lining = RaceStart.IsPreGrid || RaceStart.IsFormation;
        int startSide = spline != null && (spline.RestartStartLanes || lining) ? spline.StartLaneSide : 0;
        bool startOval = true;
        if (startSide == 0 && (RaceStart.IsCaution || lining))
        {
            var formation = playerCar.GetComponent<FormationController>();
            if (formation != null && formation.enabled)
            {
                startSide = formation.ColumnSide;
                startOval = formation.ColumnOnOval;
            }
        }
        if (startSide != 0 && startSide != _restartLaneSide)
        {
            int lane;
            // A road course's picks are Defend / Ideal / Attack, not places across the road: the start is on the Ideal,
            // which holds the car's column until it is up to speed (SplineDriver's start lanes).
            if (!startOval) lane = Draftmaster.Sim.RoadCourseTactics.Ideal;
            else
            {
                float infield = spline.LaneInsideSide != 0f ? spline.LaneInsideSide : spline.InfieldSide;
                int inside = infield < 0f ? -1 : 1;
                var high = spline != null ? spline.StartHighLane : Draftmaster.Tracks.OvalLanes.Lane.Middle;
                bool highIsIdeal = high == Draftmaster.Tracks.OvalLanes.Lane.Ideal || high == Draftmaster.Tracks.OvalLanes.Lane.Middle;
                lane = startSide < 0 ? inside : highIsIdeal ? 0 : -inside;
            }
            _laneSelect.Reset(lane, steer);
            _startLanePick = lane;
        }
        // Held through the pace lap or caution (a step out of the columns - making way, settling - is not a new start),
        // and cleared once the start is over, so the next one sets the lane again.
        if (startSide != 0) _restartLaneSide = startSide;
        else if (!RaceStart.IsCaution && !lining) _restartLaneSide = 0;
        // What the line-up picked, for the brain to tell from the player's own pick at the green.
        if (RaceStart.IsCaution || lining)
            brain.playerStartLane = _restartLaneSide != 0 ? _startLanePick : AIRacingBehaviour.NoPlayerLane;
        brain.playerLane = _laneSelect.Lane;
        UpdateLaneWait(brain.PlayerLaneWaitingToward);
    }

    void UpdateLaneWait(int toward)
    {
        float now = Time.time;
        if (toward != 0)
        {
            // A new wait starts its arrows from one.
            if (toward != _laneWaitToward) { _laneWaitToward = toward; _laneWaitSince = now; }
            _laneWaitSeen = now;
        }
        else if (_laneWaitToward != 0 && now - _laneWaitSeen > LaneWaitHoldSeconds) _laneWaitToward = 0;
    }

    int _startLanePick;     // ...and the lane that was
    int _restartLaneSide;   // the restart start lane the lane pick was last set from (0 none)

    // The lane goes back to the brain to choose.
    void StopLanes()
    {
        if (!_laneActive) return;
        _laneActive = false;
        _laneWaitToward = 0;
        if (_laneBrain != null) _laneBrain.playerLane = AIRacingBehaviour.NoPlayerLane;
        _laneBrain = null;
    }

    // ---- LIFT: the brake pedal while Auto has the car ----

    // How far off the gas the player is holding the car (0..1), eased on and off so the car behind sees it coming.
    public float Lift01 { get; private set; }
    public bool Lifting => Lift01 > 0.05f;
    const float LiftEaseSeconds = 0.35f;
    SplineInputDriver _liftOn;

    void UpdateLift()
    {
        float ask = 0f;
        if (_laneActive && !PadInput.ModalOpen) ReadPedals(out _, out ask);
        Lift01 = _laneActive ? Mathf.MoveTowards(Lift01, Mathf.Clamp01(ask), Time.deltaTime / LiftEaseSeconds) : 0f;
        if (_liftOn == null || _liftOn.gameObject != playerCar)
        {
            if (_liftOn != null) _liftOn.playerLift = 0f;
            _liftOn = playerCar != null ? playerCar.GetComponent<SplineInputDriver>() : null;
        }
        if (_liftOn != null) _liftOn.playerLift = Lift01;
    }

    // Left / right, read the way PlayerVehicleController reads its steering when the human drives: the left stick,
    // the phone's steer buttons, A / D or the arrow keys - whatever the car's control scheme listens to. Not the
    // d-pad: from the seat its left and right open the tyre and rivalry panels.
    float ReadSteer()
    {
        float steer = 0f;
        var scheme = _pvc != null ? _pvc.controlScheme : PlayerVehicleController.ControlScheme.Auto;
        if (scheme != PlayerVehicleController.ControlScheme.Keyboard)
        {
            var gp = Gamepad.current;
            if (gp != null) steer = gp.leftStick.ReadValue().x;
        }
        if (scheme == PlayerVehicleController.ControlScheme.Auto && TouchDriveControls.Active && TouchDriveControls.Steer != 0f)
            steer = TouchDriveControls.Steer;
        if (scheme != PlayerVehicleController.ControlScheme.Gamepad)
        {
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) steer = -1f;
                if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) steer = 1f;
            }
        }
        return steer;
    }

    // ---- Hand-back on a pedal tap ----

    void UpdateHandBack()
    {
        if (!_handBack.Waiting) return;
        // Out of the seat (crew chief, on foot) or the car is being brought home: the wait is off and Auto stays on.
        if (_driving || PadInput.OnFoot || CrewChiefController.IsCrewChief ||
            PracticeDirector.BringingPlayerIn || RaceEndPitIn.HandedOverAtLine)
        {
            _handBack.Cancel();
            return;
        }
        ReadPedals(out float throttle, out float brake);
        // A menu over the race owns the pedals' keys; a pedal held through it is not a tap when it closes.
        if (PadInput.ModalOpen) { _handBack.Arm(throttle, brake); return; }
        if (_handBack.Update(throttle, brake)) SetDriving(true);
    }

    // The player's pedals, read the way PlayerVehicleController reads them when the human drives: pad triggers,
    // the phone's touch pedals, W/S or the arrow keys — whatever the car's control scheme listens to.
    void ReadPedals(out float throttle, out float brake)
    {
        throttle = 0f; brake = 0f;
        var scheme = _pvc != null ? _pvc.controlScheme : PlayerVehicleController.ControlScheme.Auto;
        if (scheme != PlayerVehicleController.ControlScheme.Keyboard)
        {
            var gp = Gamepad.current;
            if (gp != null)
            {
                throttle = gp.rightTrigger.ReadValue();
                brake = gp.leftTrigger.ReadValue();
            }
        }
        if (scheme == PlayerVehicleController.ControlScheme.Auto && TouchDriveControls.Active)
        {
            throttle = Mathf.Max(throttle, TouchDriveControls.Throttle);
            brake = Mathf.Max(brake, TouchDriveControls.Brake);
        }
        if (scheme != PlayerVehicleController.ControlScheme.Gamepad)
        {
            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.wKey.isPressed || kb.upArrowKey.isPressed) throttle = 1f;
                if (kb.sKey.isPressed || kb.downArrowKey.isPressed) brake = 1f;
            }
        }
    }

    // ---- PC button ----
    // Drawn as the Draftmaster3_UI_Unity design's RaceHUD_PC toggle (2026-11-11): a 72x26 dark plate with a 3px
    // green border outside it, "AUTO" in cream Silkscreen tracked 2px, and a state chip beside it - green with
    // dark "ON" while the AI has the car, slate with grey "OFF" while the player drives.

    // The design's measurements and colours, in kit pixels (the canvas is the kit's 640x360 grid).
    static readonly Vector2 ButtonSize = new Vector2(72f, 26f);
    const float ButtonBorder = 3f;
    const float ChipRight = 8f, ChipTop = 7f, ChipH = 12f, ChipMinW = 19f;
    static readonly Color ButtonPlate = new Color32(0x12, 0x14, 0x1c, 0xdd);
    static readonly Color ChipOffFill = DriveScoutStyle.Edge;
    static readonly Color ChipOnText = new Color32(0x0b, 0x0c, 0x11, 0xff);
    const float SilkscreenTrack2Px = 25f;   // TMP characterSpacing is 1/100 em: 2px at the 8px cell

    GameObject _buttonRoot;
    RectTransform _chip;
    Image _chipFill;
    TMP_Text _chipLabel;
    GameObject _hint;
    TMP_Text _hintText;
    RectTransform _hintPlate;
    // The plate over AUTO: 8 px caps with 4 px above and below, 3 px clear of the button's border.
    const float HintPlateH = 16f, HintGap = 3f, HintPadX = 4f;
    // The plate is not a button, so it has no edges: it fades out to the left and right (IronOvalUI.FadedPlate), starting
    // in the padding beside the text and running this far past HintPlateWidth each side.
    const float HintFade = PixelGUI.FadeEdgePx - HintPadX;

    // As wide as the AUTO button (its border included) - every lane label fits - or, for a message that does not,
    // the text and its padding, rounded up to a whole even pixel so it stays centred on the kit grid.
    public static float HintPlateWidth(float buttonW, float textW) =>
        Mathf.Max(buttonW, Mathf.Ceil((textW + HintPadX * 2f) * 0.5f) * 2f);
    int _chipShowsAuto = -1;   // -1 = not painted yet, else 0 / 1
    Button _autoButton;
    Image[] _border;           // the AUTO button's green border, pulsed while HighlightAuto is set
    bool _borderPulsing;

    // Draw the eye to the AUTO button: its green border pulses, on PC and on the phone's top row (TouchDriveControls).
    // The TUTORIAL race sets it while it asks the player to switch Auto on (RaceTutorialDirector).
    public static bool HighlightAuto { get; set; }

    // The AUTO button's border colour while HighlightAuto is set: the green swinging up towards white and back. On the
    // unscaled clock, as the tutorial stops the race (timeScale 0) while it waits for the press.
    public static Color AutoPulse(Color green)
    {
        float t = 0.5f - 0.5f * Mathf.Cos(Time.unscaledTime * Mathf.PI * 2f * AutoPulseHz);
        return Color.Lerp(green, Color.white, t * 0.8f);
    }
    const float AutoPulseHz = 1.25f;

    void UpdateBorderPulse()
    {
        if (_border == null || (!HighlightAuto && !_borderPulsing)) return;
        _borderPulsing = HighlightAuto;
        var c = HighlightAuto ? AutoPulse(DriveScoutStyle.Good) : DriveScoutStyle.Good;
        foreach (var img in _border) if (img != null) img.color = c;
    }

    void BuildButton()
    {
        var canvas = PixelUI.CreateCanvas("AutoDriveCanvas", 111);
        if (FindFirstObjectByType<UnityEngine.EventSystems.EventSystem>() == null)
        {
            var es = new GameObject("EventSystem");
            es.AddComponent<UnityEngine.EventSystems.EventSystem>();
            es.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
        }

        // The root is the border's outer edge, so buttonMarginLeft is the gap to the button's bottom-left corner.
        float b = ButtonBorder;
        var rootGo = new GameObject("AutoButton", typeof(RectTransform));
        rootGo.transform.SetParent(canvas.transform, false);
        var root = (RectTransform)rootGo.transform;
        root.anchorMin = root.anchorMax = root.pivot = Vector2.zero;
        root.sizeDelta = ButtonSize + new Vector2(b * 2f, b * 2f);
        root.anchoredPosition = buttonMarginLeft;

        // The border as four strips: the plate is see-through, so a solid green fill under it would tint it.
        _border = new[]
        {
            Strip(root, "BorderTop", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -b), Vector2.zero),
            Strip(root, "BorderBottom", Vector2.zero, new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, b)),
            Strip(root, "BorderLeft", Vector2.zero, new Vector2(0f, 1f), new Vector2(0f, b), new Vector2(b, -b)),
            Strip(root, "BorderRight", new Vector2(1f, 0f), Vector2.one, new Vector2(-b, b), new Vector2(0f, -b)),
        };

        var face = new GameObject("Face", typeof(RectTransform), typeof(Image), typeof(Button));
        face.transform.SetParent(root, false);
        var frt = (RectTransform)face.transform;
        frt.anchorMin = Vector2.zero;
        frt.anchorMax = Vector2.one;
        frt.offsetMin = new Vector2(b, b);
        frt.offsetMax = new Vector2(-b, -b);
        var faceImg = face.GetComponent<Image>();
        faceImg.color = ButtonPlate;
        var button = face.GetComponent<Button>();
        button.targetGraphic = faceImg;
        button.onClick.AddListener(Toggle);
        button.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.None };   // never left selected by a click: the pad's A would press it again

        var auto = IronOvalUI.Label(frt, "Label", "AUTO", IronOvalUI.Role.HeaderSmall, DriveScoutStyle.Text);
        auto.characterSpacing = SilkscreenTrack2Px;
        auto.alignment = TextAlignmentOptions.MidlineLeft;
        auto.textWrappingMode = TextWrappingModes.NoWrap;
        var art = auto.rectTransform;
        art.anchorMin = art.anchorMax = art.pivot = new Vector2(0f, 1f);
        art.anchoredPosition = new Vector2(8f, -8f);   // the 8px caps sit 9px down; the line box is 10 tall
        art.sizeDelta = new Vector2(36f, 10f);

        var chipGo = new GameObject("Chip", typeof(RectTransform), typeof(Image));
        chipGo.transform.SetParent(frt, false);
        _chip = (RectTransform)chipGo.transform;
        _chip.anchorMin = _chip.anchorMax = _chip.pivot = new Vector2(1f, 1f);
        _chip.anchoredPosition = new Vector2(-ChipRight, -ChipTop);
        _chip.sizeDelta = new Vector2(ChipMinW, ChipH);
        _chipFill = chipGo.GetComponent<Image>();
        _chipFill.raycastTarget = false;

        _chipLabel = IronOvalUI.Label(_chip, "State", "ON", IronOvalUI.Role.HeaderSmall, ChipOnText);
        _chipLabel.characterSpacing = 0f;
        _chipLabel.alignment = TextAlignmentOptions.Center;
        _chipLabel.textWrappingMode = TextWrappingModes.NoWrap;
        var crt = _chipLabel.rectTransform;
        crt.anchorMin = Vector2.zero;
        crt.anchorMax = Vector2.one;
        crt.offsetMin = new Vector2(0f, 0f);
        crt.offsetMax = new Vector2(0f, 0f);

        // Centred over the button while Auto is off but the AI still has the car: what takes it back (or, on Auto,
        // the lane pick). On a plate as wide as the button, border and all, so the lane reads over
        // the track and the two stack as one block (Josh, 2026-12-17); a message too long for it widens the plate
        // about the same centre (HintPlateWidth). Its ends fade out past that width (HintFade).
        var plateGo = new GameObject("HandBackHint", typeof(RectTransform), typeof(Image));
        plateGo.transform.SetParent(root, false);
        _hintPlate = (RectTransform)plateGo.transform;
        _hintPlate.anchorMin = _hintPlate.anchorMax = new Vector2(0.5f, 1f);
        _hintPlate.pivot = new Vector2(0.5f, 0f);
        _hintPlate.anchoredPosition = new Vector2(0f, HintGap);
        _hintPlate.sizeDelta = new Vector2(root.sizeDelta.x + HintFade * 2f, HintPlateH);
        var plateImg = plateGo.GetComponent<Image>();
        plateImg.sprite = IronOvalUI.FadedPlate;
        plateImg.type = Image.Type.Sliced;
        plateImg.color = ButtonPlate;
        plateImg.raycastTarget = false;

        // Empty until the first message, which sizes the plate (UpdateButton).
        var hint = IronOvalUI.Label(_hintPlate, "Label", "", IronOvalUI.Role.HeaderSmall, DriveScoutStyle.Text);
        hint.alignment = TextAlignmentOptions.Center;
        hint.textWrappingMode = TextWrappingModes.NoWrap;
        hint.raycastTarget = false;
        var hrt = hint.rectTransform;
        hrt.anchorMin = Vector2.zero;
        hrt.anchorMax = Vector2.one;
        hrt.offsetMin = hrt.offsetMax = Vector2.zero;
        _hint = plateGo;
        _hintText = hint;
        _hint.SetActive(false);

        _buttonRoot = rootGo;
        BuildPitButton(canvas.transform, root);
        _autoButton = button;
        _chipShowsAuto = -1;   // forces the first paint
        UpdateButton();
    }

    // ---- PIT button ----
    // Up whenever a race is being run and the player is in the seat - driving or on Auto - off pit road: on a phone in
    // the touch controls' top row, where LIMIT shows on pit road (TouchDriveControls), and on PC right of AUTO in the
    // same style - amber border. Tapping it books the stop (PitStopController.RequestStop), taken at the next pit entry
    // pit road allows, and it reads IN until the car turns in at the pit entry; tapped again before then - booked, or
    // already on the run in - the stop is called off and the car races on (PitStopController.CancelStop). From the wheel, the stop is Auto's to make: the car goes on Auto to be brought in, and once it is back
    // out on the circuit the usual hand-back is armed - a tap of gas or brake and it is the player's again.
    static readonly Vector2 PitButtonSize = new Vector2(44f, 26f);
    static readonly Color PitAmber = new Color32(0xe0, 0xa8, 0x3a, 0xff);
    GameObject _pitRoot;
    TMP_Text _pitLabel;
    // The PIT button put the car on Auto from the wheel: hand it back once the stop is made (or dropped).
    bool _pitHandBack;

    void BuildPitButton(Transform canvas, RectTransform autoRoot)
    {
        float b = ButtonBorder;
        var rootGo = new GameObject("PitButton", typeof(RectTransform));
        rootGo.transform.SetParent(canvas, false);
        var root = (RectTransform)rootGo.transform;
        root.anchorMin = root.anchorMax = root.pivot = Vector2.zero;
        root.sizeDelta = PitButtonSize + new Vector2(b * 2f, b * 2f);
        root.anchoredPosition = new Vector2(buttonMarginLeft.x + autoRoot.sizeDelta.x + 6f, buttonMarginLeft.y);

        foreach (var strip in new[] {
                     (n: "BorderTop", a: new Vector2(0f, 1f), c: new Vector2(1f, 1f), lo: new Vector2(0f, -b), hi: Vector2.zero),
                     (n: "BorderBottom", a: Vector2.zero, c: new Vector2(1f, 0f), lo: Vector2.zero, hi: new Vector2(0f, b)),
                     (n: "BorderLeft", a: Vector2.zero, c: new Vector2(0f, 1f), lo: new Vector2(0f, b), hi: new Vector2(b, -b)),
                     (n: "BorderRight", a: new Vector2(1f, 0f), c: Vector2.one, lo: new Vector2(-b, b), hi: new Vector2(0f, -b)) })
        {
            Strip(root, strip.n, strip.a, strip.c, strip.lo, strip.hi);
            root.Find(strip.n).GetComponent<Image>().color = PitAmber;
        }

        var face = new GameObject("Face", typeof(RectTransform), typeof(Image), typeof(Button));
        face.transform.SetParent(root, false);
        var frt = (RectTransform)face.transform;
        frt.anchorMin = Vector2.zero;
        frt.anchorMax = Vector2.one;
        frt.offsetMin = new Vector2(b, b);
        frt.offsetMax = new Vector2(-b, -b);
        var faceImg = face.GetComponent<Image>();
        faceImg.color = ButtonPlate;
        var button = face.GetComponent<Button>();
        button.targetGraphic = faceImg;
        button.onClick.AddListener(PressPit);
        button.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.None };   // never left selected by a click: the pad's A would press it again

        _pitLabel = IronOvalUI.Label(frt, "Label", "PIT", IronOvalUI.Role.HeaderSmall, DriveScoutStyle.Text);
        _pitLabel.characterSpacing = SilkscreenTrack2Px;
        _pitLabel.alignment = TextAlignmentOptions.Center;
        _pitLabel.textWrappingMode = TextWrappingModes.NoWrap;
        var lrt = _pitLabel.rectTransform;
        lrt.anchorMin = Vector2.zero;
        lrt.anchorMax = Vector2.one;
        lrt.offsetMin = lrt.offsetMax = Vector2.zero;

        _pitRoot = rootGo;
        _pitRoot.SetActive(false);
    }

    // Whether the PIT button is up: a race under way (green or caution, not practice or qualifying, the player's car
    // not past the chequer), the player in the seat, and the car off pit road - there the slot is LIMIT's, and a car
    // already turned in at the pit entry has nothing left to book or call off. Not where the player's car can have no pit brain (no reserved box).
    // Nor for a car too damaged to drive in: the tow is its only way back (PlayerVehicleController.TooDamagedToDrive).
    public bool PitButtonShown
    {
        get
        {
            if (playerCar == null || !InSeat) return false;
            if (_pvc != null && _pvc.TooDamagedToDrive) return false;
            if (!RaceStart.IsRunning || RaceWeekend.IsPracticeLike || RaceDirector.TookChequer(playerCar.transform)) return false;
            var pit = playerCar.GetComponent<PitStopController>();
            if (pit == null && (!PitLane.Configured || PitLane.PlayerBox < 0)) return false;
            var limiter = playerCar.GetComponent<PitLimiter>();
            if (limiter != null && limiter.InPitZone) return false;
            if (pit != null && pit.TurnedIn) return false;
            return true;
        }
    }

    // On Auto with the stop booked (or the car on its way in): the button reads IN. From the wheel it always reads
    // PIT - a booking left over from an earlier spell on Auto is only made once the car is on Auto again.
    public bool PitBooked
    {
        get
        {
            if (_driving || playerCar == null) return false;
            var pit = playerCar.GetComponent<PitStopController>();
            return PitRoad.IsStopping(pit);
        }
    }

    // The PIT button. From the wheel: the car goes on Auto with the stop booked. On Auto: book it, or call off the one
    // booked - still waiting, or with the car already on its way in but not yet turned in at the pit entry.
    public void PressPit()
    {
        if (!PitButtonShown) return;
        if (_driving)
        {
            // From the wheel: Auto just for the stop, then the car is handed back to the player who was driving it.
            SetDriving(false);
            if (_driving) return;
            _pitHandBack = true;
            EnsureAutoPitBrain();
            var booked = playerCar.GetComponent<PitStopController>();
            if (booked != null) booked.RequestStop();
            return;
        }
        EnsureAutoPitBrain();
        var pit = playerCar.GetComponent<PitStopController>();
        if (pit == null) return;
        if (pit.StopCancellable) pit.CancelStop();   // a hand-back waiting on this stop is armed next frame
        else if (!pit.IsPitting) pit.RequestStop();
    }

    // The PIT button from the keyboard (P) or the pad (PadBindings.Pit, the limiter's button - the PIT button is never up
    // on pit road, where that is the limiter's). A stranded car's P is the tow's, so the key stands down while one is on
    // offer; PressPit itself does nothing while the button is not up.
    void UpdatePitKey()
    {
        var kb = Keyboard.current;
        bool pressed = (kb != null && pitKey != Key.None && kb[pitKey].wasPressedThisFrame)
                       || PadInput.PressedDriving(PadBindings.Pit);
        if (!pressed || RacePauseMenu.IsPaused) return;
        if (StrandedTow.Instance != null && StrandedTow.Instance.Offering) return;
        PressPit();
    }

    // The car the PIT button took off the player is back out on the circuit, the stop made (or called off by the
    // player, or turned away at a green flag): Auto off, waiting for a pedal tap, as if they had pressed AUTO themselves.
    void UpdatePitHandBack()
    {
        if (!_pitHandBack) return;
        var pit = playerCar != null ? playerCar.GetComponent<PitStopController>() : null;
        if (_driving || !InSeat || pit == null) { _pitHandBack = false; return; }
        if (PitRoad.IsStopping(pit)) return;
        _pitHandBack = false;
        if (_handBack.Waiting) return;
        ReadPedals(out float throttle, out float brake);
        _handBack.Arm(throttle, brake);
    }

    // The PC button, with the AUTO button.
    void UpdatePitButton(bool autoShown)
    {
        if (_pitRoot == null) return;
        bool show = autoShown && PitButtonShown;
        if (_pitRoot.activeSelf != show) _pitRoot.SetActive(show);
        string label = PitBooked ? "IN" : "PIT";
        if (show && _pitLabel != null && _pitLabel.text != label) _pitLabel.text = label;
    }

    // On Auto the fuel stop is the player's call - the PIT button above - and that button is in the seat. On the pit wall
    // (CrewChiefController) there is none, and the Auto pit brain makes no call of its own short of a dry tank, so nobody made the call: the
    // tank ran dry under the chief, the engine cut and the car coasted to a stop on the circuit for the field to run
    // into (Daytona, 2026-11-25). Calling the stops is the chief's job, so while the player is the chief the call is
    // made for them, as the button would have (Draftmaster.Sim.FuelPlan.ChiefCallsStop). Back in the seat, the PIT
    // button is theirs again; a stop already booked stays booked and the button reads IN.
    void UpdateChiefFuelCall()
    {
        if (_driving || !CrewChiefController.IsCrewChief || playerCar == null) return;
        if (!RaceStart.IsRunning || RaceWeekend.IsPracticeLike || RaceDirector.TookChequer(playerCar.transform)) return;
        EnsureAutoPitBrain();
        var pit = playerCar.GetComponent<PitStopController>();
        var tank = playerCar.GetComponent<FuelTank>();
        if (pit == null || !pit.enabled || PitRoad.IsStopping(pit) || tank == null || !tank.Planned) return;
        var rd = RaceDirector.Instance;
        float progress = RaceDirector.Progress01;
        float lapsLeft = rd != null && rd.raceLaps > 0 && progress >= 0f ? rd.raceLaps * (1f - progress) : -1f;
        if (Draftmaster.Sim.FuelPlan.ChiefCallsStop(tank.fuelLitres, tank.LitresPerLapFull, lapsLeft,
                lapsToStageCaution: rd != null ? rd.LapsToStageCaution : -1f)) pit.RequestStop();
    }

    // The engine has quit - the race tank run dry (PlayerVehicleController.FuelDry) or the engine blown (EngineBlown) -
    // with the player in the seat: PIT is pressed for them, once, as the button would be (PressPit). From the wheel the
    // car goes on Auto to coast in for the stop, and is handed back once it is out again; on Auto the stop is booked.
    // Not on the last lap (PitStopController.LastLapOfRace), where a stop wins nothing back, and not twice for the same
    // failure: a player who calls the stop off or takes the car back keeps it that way. Out of the seat (the pit wall,
    // on foot) the Auto pit brain makes the same call itself (PitStopController.driverCallsStops).
    GameObject _deadEnginePitCalledFor;

    void UpdateDeadEnginePitCall()
    {
        bool dead = _pvc != null && (_pvc.FuelDry || _pvc.EngineBlown);
        if (!dead) { _deadEnginePitCalledFor = null; return; }
        if (_deadEnginePitCalledFor == playerCar || !PitButtonShown) return;
        _deadEnginePitCalledFor = playerCar;
        if (PitStopController.LastLapOfRace) return;
        if (_driving) { PressPit(); return; }
        EnsureAutoPitBrain();
        var pit = playerCar.GetComponent<PitStopController>();
        if (pit != null && pit.enabled && !PitRoad.IsStopping(pit)) pit.RequestStop();
    }

    // A wreck that has done the player's car more than 15% damage (Draftmaster.Sim.WreckDamageCall): PIT is pressed for
    // them, once a wreck, as the button would be - on Auto the stop is booked and the button reads IN; from the wheel the
    // car goes on Auto for the stop and is handed back once it is out again (Josh, 2026-12-21). Not on the last lap, and
    // not when the stop is already booked or under way. The player can still call it off with the button.
    Draftmaster.Sim.WreckDamageCall _wreckCall;
    GameObject _wreckCallCar;
    VehicleDamage _wreckCallBody;

    void UpdateWreckDamagePitCall()
    {
        if (playerCar == null || !RaceStart.IsRunning || RaceWeekend.IsPracticeLike) { _wreckCallCar = null; return; }
        if (_wreckCallCar != playerCar)
        {
            _wreckCallCar = playerCar;
            _wreckCallBody = playerCar.GetComponent<VehicleDamage>();
            _wreckCall = new Draftmaster.Sim.WreckDamageCall();
        }
        if (_wreckCallBody == null) return;
        if (!_wreckCall.Step(Time.time, _wreckCallBody.DamageLevel)) return;
        if (!PitButtonShown || PitStopController.LastLapOfRace) return;
        var pit = playerCar.GetComponent<PitStopController>();
        if (PitRoad.IsStopping(pit)) return;
        Debug.Log($"[Pit] {playerCar.name}: {_wreckCall.WreckDamage:P0} damage in the wreck - PIT set to IN");
        if (_driving) { PressPit(); return; }
        EnsureAutoPitBrain();
        pit = playerCar.GetComponent<PitStopController>();
        if (pit != null && pit.enabled && !PitRoad.IsStopping(pit)) pit.RequestStop();
    }

    // The fuel man's CALL IN (CrewChiefController): with the player out of the seat working the pit box and the car on
    // Auto, book its stop at the next pit entry, as the PIT button does from the seat. A race only - the Auto pit brain
    // is not fitted in practice or qualifying. False when there was nothing to book.
    public bool CallInForStop()
    {
        if (_driving || playerCar == null || !RaceStart.IsRunning) return false;
        EnsureAutoPitBrain();
        var pit = playerCar.GetComponent<PitStopController>();
        if (pit == null || !pit.enabled || PitRoad.IsStopping(pit)) return false;
        pit.RequestStop();
        return pit.StopRequested;
    }

    static Image Strip(RectTransform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = anchorMin;
        rt.anchorMax = anchorMax;
        rt.offsetMin = offsetMin;
        rt.offsetMax = offsetMax;
        var img = go.GetComponent<Image>();
        img.color = DriveScoutStyle.Good;
        img.raycastTarget = false;
        return img;
    }

    // Up while the player is sat in their car (or has handed it to the AI) with nothing modal over the race — the
    // same moments V answers in. Also up, locked on ON, while the AI brings the car home after the session (the
    // run done in practice or qualifying, the flag in the race): the car is not theirs to take back then, but it
    // is still being driven for them, and a hidden button left the player no way to tell.
    void UpdateButton()
    {
        if (_buttonRoot == null) return;
        bool broughtIn = PracticeDirector.BringingPlayerIn || RaceEndPitIn.HandedOverAtLine;
        // Not in broadcast mode: the picture is the race's, not the player's car (the keys still work).
        bool show = !PadInput.OnFoot && !PadInput.ModalOpen && !BroadcastController.IsBroadcasting &&
                    (broughtIn || PlayerVehicleController.Human != null || !_driving);
        if (_buttonRoot.activeSelf != show) _buttonRoot.SetActive(show);
        if (_autoButton != null && _autoButton.interactable == broughtIn) _autoButton.interactable = !broughtIn;
        UpdatePitButton(show && !broughtIn);
        UpdateBorderPulse();
        bool hintShown = _handBack.Waiting || _laneActive || broughtIn;
        if (_hint != null)
        {
            if (_hint.activeSelf != hintShown) _hint.SetActive(hintShown);
            // Over the button: what takes the car back, on Auto the lane it is in (an arrow each
            // way a press can move it, or the arrows counting up the way it is waiting to go) or that they are holding
            // it off the gas, or that the AI is
            // taking it home.
            string hintText = broughtIn ? "BRINGING YOU IN"
                            : Lifting ? "LIFTING" : _laneActive ? LaneLabel : "TAP GAS OR BRAKE";
            if (_hintText != null && _hintText.text != hintText)
            {
                _hintText.text = hintText;
                if (_hintPlate != null && _buttonRoot != null)
                    _hintPlate.sizeDelta = new Vector2(
                        HintPlateWidth(((RectTransform)_buttonRoot.transform).sizeDelta.x,
                                       _hintText.GetPreferredValues(hintText).x) + HintFade * 2f,
                        HintPlateH);
            }
        }
        // AUTO ON while the AI has the car: the green chip. Driving, the chip goes dark and reads OFF.
        bool on = !_driving || broughtIn;
        if (_chipShowsAuto == (on ? 1 : 0)) return;
        _chipShowsAuto = on ? 1 : 0;

        if (_chipFill != null) _chipFill.color = on ? DriveScoutStyle.Good : ChipOffFill;
        if (_chipLabel != null)
        {
            _chipLabel.text = on ? "ON" : "OFF";
            _chipLabel.color = on ? ChipOnText : DriveScoutStyle.Meta;
            // The chip grows left for the longer word, keeping the design's 8px to the button's right edge.
            if (_chip != null)
                _chip.sizeDelta = new Vector2(Mathf.Max(ChipMinW, Mathf.Ceil(_chipLabel.GetPreferredValues(_chipLabel.text).x) + 4f), ChipH);
        }
    }

    public void Toggle()
    {
        // The session is over and the AI is bringing the player's car home: it is not theirs to take back.
        if (PracticeDirector.BringingPlayerIn || RaceEndPitIn.HandedOverAtLine) return;
        if (_driving) { SetDriving(false); return; }
        // Auto off: the AI drives on until a pedal is tapped. Asked again while it waits: Auto stays on.
        if (_handBack.Waiting) { _handBack.Cancel(); return; }
        ReadPedals(out float throttle, out float brake);
        _handBack.Arm(throttle, brake);
    }

    // Team switching moved the human into a different chassis: auto/resume must now operate on THAT
    // car, or toggling V would disable the AI-driven old car and leave the new one uncontrolled.
    public void RetargetPlayerCar(GameObject car)
    {
        if (car == null) return;
        StopLanes();
        _autoAfterTow = false;
        // The car left behind is a field car again, its stops the AI's; the stops of the one taken over are the player's.
        if (playerCar != null && playerCar != car)
        {
            var oldPit = playerCar.GetComponent<PitStopController>();
            if (oldPit != null) oldPit.driverCallsStops = false;
        }
        var newPit = car.GetComponent<PitStopController>();
        if (newPit != null) newPit.driverCallsStops = true;
        playerCar = car;
        _pvc = car.GetComponent<PlayerVehicleController>();
        _spline = car.GetComponent<SplineDriver>();
    }

    // Team switching put the player in a teammate's car the AI is already racing: it is theirs now, on Auto. Nothing
    // is rewired - the team car keeps the brain, input driver and pit brain it was built with - so the AI drives on
    // undisturbed, and V / AUTO hands it over the usual way (Auto off, then a pedal tap).
    public void AdoptOnAuto(GameObject car)
    {
        if (car == null) return;
        RetargetPlayerCar(car);
        _handBack.Cancel();
        _driving = false;
        _inputAddedTo = null;   // not Auto's: the team car's own input driver stays on when the player takes it
    }

    public void SetDriving(bool driving)
    {
        _handBack.Cancel();   // set outright: nothing left to wait for
        if (driving == _driving) return;
        // Towed in and still with the crew: nobody drives it, Auto included, until they are done (PitCrewRepair).
        if (!driving && PitCrewRepair.HasCar(_pvc)) return;
        _driving = driving;
        if (_driving) ResumeDriving();
        else EnterAuto();
    }

    void EnterAuto()
    {
        if (_pvc != null && _spline != null)
        {
            // Driven the way the field is: the car's own dynamic model, steered by SplineInputDriver, with
            // AIRacingBehaviour's racecraft on top. A bare kinematic SplineDriver drove its speed profile blind —
            // no follow distance, no idea anything was in front of it — and from the green it ran into the back
            // of whatever was there. The brain is set up as GridSpawner sets up a field car's.
            var spawner = FindFirstObjectByType<GridSpawner>();
            if (spawner != null) _spline.cornerSpeedScale = spawner.aiCornerSpeedScale;
            if (playerCar.GetComponent<SplineInputDriver>() == null) _inputAddedTo = playerCar;
            AIHandover.ToAI(playerCar, spawner != null ? spawner.aiSteerGain : 1.5f, spawner != null ? spawner.aiSpeedGain : 2f);
            EnsureAutoPitBrain();

            // In the train behind the safety car (formation lap, cautions) like every other car, and handed to the
            // racing brain at the green.
            FormationController.TakeOver(_spline, _pvc.GridPosition, dynamicModel: true);
            PullOutIfInBox();
        }
        // The camera stays on the player's car, at driving zoom — the on-foot flow may have left the camera at
        // walking zoom if the player never climbed into the car this session.
        if (suppressBroadcastCamera) return;
        if (_zoom != null) _zoom.SetZoomTarget(_zoom.DrivingZoom);
        if (cameraFollow != null && playerCar != null) cameraFollow.target = playerCar.transform;
    }

    // The car on Auto needs a pit brain to make the stops the player books (the PIT button). The field gets its pit
    // brain from GridSpawner; the player's own car has none (the human calls their stops, PlayerPitService runs them),
    // so Auto fits one the first time it takes the car in a race, in the player's box. Auto does not choose when the
    // player pits: no damage, tyre or demo stops - unasked, it brings the car in only once the tank is completely dry
    // (PitStopController.driverCallsStops). A team car switched into keeps the pit brain it was built with, put on the
    // same rule. Not in practice or qualifying (the stint controller owns pit road there), not after the chequer
    // (RaceEndPitIn brings the car home), and not without a reserved box to stop in.
    void EnsureAutoPitBrain()
    {
        var pit = FitPitBrain(playerCar);
        if (pit != null) pit.driverCallsStops = true;
    }

    // The pit brain of a car the AI is taking over: its own, or for the player's car one fitted in the player's box. Null
    // where there is none to be had (above).
    public static PitStopController FitPitBrain(GameObject car)
    {
        if (car == null) return null;
        var pit = car.GetComponent<PitStopController>();
        if (pit != null) return pit;
        if (RaceWeekend.IsPracticeLike || RaceDirector.TookChequer(car.transform)) return null;
        // Its own box, not the one of whichever car the player is in by now (a tow left for a team-mate's car).
        if (!PitLane.Configured || PitLane.ReservedBox < 0) return null;
        pit = car.AddComponent<PitStopController>();
        pit.boxOverride = PitLane.ReservedBox;
        pit.forcedPit = false;
        pit.tyreStops = false;
        return pit;
    }

    // Auto taking the car where it stands in its box (practice and qualifying start there; in a race, after a stop
    // the player made): the pit brain takes it out the way a field car leaves after a stop. Left to the handover's
    // rejoin merge, the car crept across to the lane over ~100 m and drove into the car in the next box. Practice
    // and qualifying have no pit brain on the player's car, so one is fitted for the pull-out only.
    const float InBoxMaxMph = 3f;

    void PullOutIfInBox()
    {
        if (playerCar == null || _spline == null || _pvc == null) return;
        // Before the green (a pit start on the grid's formation) FormationController files the car out of the pits; the
        // pit brain only runs under green or a caution, so a pull-out started here held the car in its box for good.
        if (!RaceStart.IsRunning) return;
        if (!PitRoad.IsDrivingDown(_spline) || Mathf.Abs(_pvc.SpeedMph) > InBoxMaxMph) return;
        var pit = playerCar.GetComponent<PitStopController>();
        if (pit != null && pit.IsPitting) return;   // the AI is already partway through a stop of its own
        // The crew are on it: Auto stays for the rest of the stop.
        if (pit != null && PlayerPitService.HandOverStop(_pvc, out bool tyresOn))
        {
            pit.TakeOverOnPitRoad(crewOnIt: true, tyresOn);
            return;
        }
        if (pit == null)
        {
            pit = playerCar.AddComponent<PitStopController>();
            pit.pullOutOnly = true;
            pit.boxOverride = PitLane.ReservedBox;
            pit.forcedPit = false;
            pit.tyreStops = false;
            pit.greenRepairDamage = 0f;
            pit.parkAfterRace = false;
        }
        pit.PullOutOfBox();
    }

    void ResumeDriving()
    {
        StopLanes();
        if (_pvc != null && _spline != null)
        {
            FormationController.HandBack(_spline);
            // Taken back part-way through a stop the AI was making: drop it, rather than leave the car pinned in
            // the box or the crew working on a car that has gone.
            var pit = playerCar.GetComponent<PitStopController>();
            if (pit != null) pit.ReleaseForHuman();
            AIHandover.ToHuman(playerCar);
            // The input driver Auto added comes off again. A team car keeps the one it was built with, switched off
            // (PlayerVehicleController.IsHuman tells the two apart from an AI car).
            if (_inputAddedTo == playerCar)
            {
                var input = playerCar.GetComponent<SplineInputDriver>();
                if (input != null) Destroy(input);
            }
            _inputAddedTo = null;
        }
        if (cameraFollow != null && playerCar != null) cameraFollow.target = playerCar.transform;
    }
}
