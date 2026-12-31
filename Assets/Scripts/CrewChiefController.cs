using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using Draftmaster.Controls;
using Draftmaster.Sim;

// The crew chief's headset icon, bottom right of the HUD (career and single race) — or, on a phone held upright for the
// swing camera, small in the top row beside the TV button. Tapping it drops the player into
// an on-foot crew-chief character at the pit wall. It is the first of the team controls: one square glyph per
// person you can hand the car to, so the corner grows a face rather than another caption when the team gains
// somebody.
//
// Only during the player's own session. Standing on the pit wall calling a race is a job that only exists
// while there is a session to call: outside their hour the paddock is walkable but the car is not theirs to
// take out, so the headset is not on the HUD at all (RaceWeekend.SessionLive, the same gate the TEAM panel
// uses). If the session settles while the player is acting as chief, they are put back the way they came.
//
// Whether the car changes hands depends on where the player was standing. Stepping OUT of the car hands it to
// the AI (via DriveModeController) and climbing back in resumes driving; but a player who was already on foot
// — walking up pit road, stood beside the car after a tow — never got in it, so the car is left exactly as it
// was and their walking body is simply parked until they stop being the chief.
//
// As crew chief the player gets the TIMING button beside the headset, which opens the timing screen.
// Tap the headset again to go back to whoever they were.
//
// On the headset the camera comes down into the team's pit box: it zooms in on the chief, and the cart's roof fades
// away as it does (PitBoxStand.SetRoof), leaving him stood inside at a desk of three consoles - fuel and tyres, pace,
// damage - one in front of each chair, each of which opens a screen (CrewChiefConsole).
//
// The chief can also watch the cars rather than the pit wall: , and . (d-pad left/right on a pad) step the
// camera through the field in running order and back round to the chief. The chief stands still while the
// camera is away from them.
//
// Camera + car hand-off are reused from DriveModeController; this component just owns the on-foot avatar, the
// camera target while on foot, and the duty buttons.
//
// The same body can take the fuel can instead of the headset (F, or the FUEL MAN button on the chief's stack): the
// fuel man is free to walk the pit box, and when the car stops he runs to a marker at its left rear and fuels it
// for as long as he keeps the can in (PitFuelMan). CHIEF on his stack hands him the headset back; the headset or
// F again puts the player back the way they came. IsCrewChief stays true in both jobs - it means the player is out
// of the seat working the pit box, which is what everything outside asks it for; IsFuelMan says which job.
public class CrewChiefController : MonoBehaviour
{
    [Header("Refs (auto-found if empty)")]
    public DriveModeController driveMode;
    public CameraFollow cameraFollow;
    [Tooltip("PlayerControl asset (Assets/Input/PlayerControl). Feeds the on-foot avatar's OnFoot/Movement action.")]
    public InputActionAsset controls;

    [Header("Crew chief avatar")]
    [Tooltip("On-foot player prefab (TaylorEmerson) — the animated pixel character with the walk cycle. If null, it's borrowed from the scene's PitLaneStart; the sprite fallbacks below only apply when neither exists.")]
    public GameObject onFootPrefab;
    [Tooltip("Paper-doll outfit library. Fallback when no on-foot prefab is available.")]
    public NPCPartLibrary crewLibrary;
    [Tooltip("Fallback single sprite when no library is set.")]
    public Sprite crewChiefSprite;
    [Tooltip("Where the crew chief stands. If null, he stands inside the player's own pit-box cart " +
             "(PitBoxStand), or beside the box when the cart is not built yet — never wherever the car happens to be. " +
             "He is planted there: he does not walk.")]
    public Transform spawnPoint;
    public float avatarScale = 1f;

    [Header("Inside the pit box")]
    [Tooltip("Camera size (half the view's height, m) inside the pit box. The cart is 2.5 m long.")]
    public float insideZoom = 1.9f;
    [Tooltip("The roof starts to fade once the camera is in to this size, and is gone by a little over the inside size.")]
    public float roofFadesFrom = 8f;
    [Tooltip("Longest (s) the roof takes to fade or come back, for a camera that was already close.")]
    public float roofFadeSeconds = 0.5f;

    [Header("Input")]
    public Key toggleKey = Key.C;
    [Tooltip("While crew chief: point the camera at the car ahead of the watched one in the running order " +
             "(or last place, from the pit wall). Past the leader it comes back to the chief.")]
    public Key watchPrevKey = Key.Comma;
    [Tooltip("While crew chief: point the camera at the next car down the running order (the leader, from " +
             "the pit wall). Past last place it comes back to the chief.")]
    public Key watchNextKey = Key.Period;

    [Tooltip("Straight to the fuel can (PitFuelMan) from the car or the headset; pressed again as the fuel man, back " +
             "the way the player came.")]
    public Key fuelManKey = Key.F;

    [Header("HUD")]
    [Tooltip("Side of the square icon button, in 640x360 UI pixels.")]
    public float buttonSize = 32f;
    [Tooltip("Gap from the bottom-right corner to the button, in 640x360 UI pixels. The x default clears " +
             "the speedometer dial, which is anchored to the same corner on its own canvas.")]
    public Vector2 buttonCorner = new Vector2(92f, 12f);
    [Tooltip("Icon on the button. Defaults to the kit's headset glyph.")]
    public Sprite buttonIcon;

    // "Is the player on the pit wall right now?", asked from outside. Field-wide HUD notices that belong to
    // the chief rather than the driver (RivalryFeed's rivalry toasts) read this.
    public static bool IsCrewChief { get; private set; }
    // ...and of the two pit-box jobs, has the fuel can (PitFuelMan) rather than the headset.
    public static bool IsFuelMan { get; private set; }

    bool _active;
    bool _fuelMan;           // the job is the fuel can, not the headset
    PitFuelMan _fuelJob;
    bool _fuelKeyPrev;
    GameObject _avatar;
    GameObject _playerCar;
    Image _face;
    Image _icon;
    GameObject _buttonRoot;
    GameObject _timingBtn;
    Canvas _canvas;
    float _lift;             // UI pixels the corner controls are raised by, to stand clear of the touch pedals
    bool _keyPrev;
    bool _prevHeld, _nextHeld;
    bool _watchLocked;       // this component froze the chief while the camera is away
    Transform _watching;     // the car the camera is on; null = the chief at the pit wall
    Material _unlit;

    // Shown in the one-off hint.
    string WatchKeys => $"{KeyName(watchPrevKey)} {KeyName(watchNextKey)}";
    static string WatchPad => InputGlyphs.Pad(PadBindings.WatchPrevCar) + "/" + InputGlyphs.Pad(PadBindings.WatchNextCar);

    // Captured the moment the headset is tapped, because taking the job changes both answers: the crew
    // chief avatar is itself a walking body, so "was the player on foot" cannot be asked again afterwards.
    bool _wasInCar;          // they were sat in the car rather than walking the paddock
    bool _wasDriving;        // ...and had the controls, rather than having handed them to the AI on Auto
    GameObject _parkedBody;  // their walking body, hidden for the duration when they were already on foot
    GameObject _standIn;     // the pit-box chief NPC, stood aside while the player is him

    PitLaneStart _zoom;      // owns the camera's zoom; null in a scene without it, where the zoom is left alone
    float _zoomBack;         // where the zoom was before the headset went on
    PitBoxStand _stand;      // the cart the chief is stood in; null when he is not in one
    PitBoxStand _openStand;  // the cart whose roof is off, or on its way back on
    float _roof = 1f;
    CrewChiefConsole _console;

    void Start()
    {
        // Crew chief mode stands the player on the pit wall as a walking body. A single race otherwise never
        // puts a body on the ground, but the headset is the exception there too: the player can hand the car
        // to the AI and call the race from the pit box exactly as in the career. A Master Draft race keeps
        // the driver in the car start to finish, so neither the button nor its key exists there.
        if (!GameSession.OnFootAllowed && !GameSession.IsSingleRace) { enabled = false; return; }

        if (driveMode == null) driveMode = FindFirstObjectByType<DriveModeController>();
        if (cameraFollow == null && Camera.main != null) cameraFollow = Camera.main.GetComponent<CameraFollow>();
        _playerCar = GameObject.Find("PlayerCar");
        _zoom = FindFirstObjectByType<PitLaneStart>();
        _console = gameObject.AddComponent<CrewChiefConsole>();
        BuildButton();
        UpdateButton();
    }

    // Static state has to die with the scene (and with a component switched off), or the next race starts
    // believing the player is still stood on the pit wall.
    void OnDisable()
    {
        IsCrewChief = false;
        IsFuelMan = false;
        if (_openStand != null) _openStand.SetRoof(1f);
        _openStand = null;
        _roof = 1f;
        if (_console != null) _console.Off();
    }

    // The view from the headset, after everything that moves the zoom has had its say: in on the chief with the roof
    // off, out at driving distance while a car is being watched, the roof back on whenever nobody is looking in.
    void LateUpdate()
    {
        bool chief = _active && !_fuelMan;
        bool inside = chief && _watching == null && _stand != null;
        if (chief && _zoom != null)
            _zoom.SetZoomTarget(inside ? insideZoom : _watching != null ? _zoom.DrivingZoom : _zoomBack);

        if (inside && _openStand != _stand)
        {
            if (_openStand != null) _openStand.SetRoof(1f);
            _openStand = _stand;
            _roof = 1f;
        }
        var cam = Camera.main;
        float want = inside && cam != null
            ? PitWallBoard.RoofAlpha(cam.orthographicSize, insideZoom * 1.25f, roofFadesFrom) : 1f;
        _roof = Mathf.MoveTowards(_roof, want, Time.unscaledDeltaTime / Mathf.Max(0.05f, roofFadeSeconds));
        if (_openStand != null)
        {
            _openStand.SetRoof(_roof);
            if (_roof >= 1f && !inside) _openStand = null;
        }

        if (chief) FaceTheDesk();

        if (_console == null) return;
        if (!chief) _console.Off();
        else _console.On(inside && _roof < 0.35f ? _stand : null);
    }

    void Update()
    {
        // The job only exists while the player's own session is running. Read every frame rather than at
        // Start: the session ends inside the scene (RaceDirector settles the race) and the paddock stays
        // walkable afterwards, so the headset has to come off the HUD without a reload.
        bool available = Available;
        if (_buttonRoot != null && _buttonRoot.activeSelf != available) _buttonRoot.SetActive(available);
        KeepClearOfTouchPedals();
        if (!available)
        {
            // Chequered flag while stood on the pit wall: put them back in the car (or back on their feet)
            // rather than stranding them as a chief with no session to call.
            if (_active) Exit();
            _keyPrev = Keyboard.current != null && toggleKey != Key.None && Keyboard.current[toggleKey].isPressed;
            _fuelKeyPrev = Keyboard.current != null && fuelManKey != Key.None && Keyboard.current[fuelManKey].isPressed;
            return;
        }

        if (Keyboard.current != null && toggleKey != Key.None)
        {
            bool held = Keyboard.current[toggleKey].isPressed;
            if (held && !_keyPrev) Toggle();
            _keyPrev = held;
        }
        if (Keyboard.current != null && fuelManKey != Key.None)
        {
            bool held = Keyboard.current[fuelManKey].isPressed;
            if (held && !_fuelKeyPrev && !PadInput.ModalOpen && !RacePauseMenu.IsPaused) ToggleFuelMan();
            _fuelKeyPrev = held;
        }

        // The pad's headset button is a fight's shove, so it stands down while one is on.
        if (!DriverFight.IsActive && PadInput.Pressed(PadBindings.CrewChief)) Toggle();

        if (_active && !_fuelMan)
        {
            UpdateWatchInput();
            KeepAtPitBox();
        }

        // Keep the camera glued to the avatar — or the car being watched — while on the pit wall
        // (DriveModeController is told to leave it alone). A watched car that despawns hands it back.
        if (_active && _watchLocked && _watching == null) Watch(null);
        Transform camTarget = _watching != null ? _watching : (_avatar != null ? _avatar.transform : null);
        if (_active && camTarget != null && cameraFollow != null && cameraFollow.target != camTarget)
            cameraFollow.target = camTarget;
    }

    void UpdateWatchInput()
    {
        var kb = Keyboard.current;
        bool prev = kb != null && watchPrevKey != Key.None && kb[watchPrevKey].isPressed;
        bool next = kb != null && watchNextKey != Key.None && kb[watchNextKey].isPressed;
        int dir = 0;
        if (prev && !_prevHeld) dir = -1;
        if (next && !_nextHeld) dir = +1;
        _prevHeld = prev;
        _nextHeld = next;
        if (PadInput.PressedOnFoot(PadBindings.WatchPrevCar)) dir = -1;
        if (PadInput.PressedOnFoot(PadBindings.WatchNextCar)) dir = +1;
        if (dir != 0) StepWatch(dir);
    }

    // One press of , or . — next/previous car in the running order, round through the chief.
    void StepWatch(int dir)
    {
        var rt = RacePositionTracker.Instance;
        var order = rt != null ? rt.Order : null;
        int count = order != null ? order.Count : 0;
        int current = PitWallWatch.Self;
        for (int i = 0; _watching != null && i < count; i++)
            if (order[i] != null && order[i].tf == _watching) { current = i; break; }

        // Skip any empty rows, and cars crashed out and parked, rather than stopping on them.
        int next = current;
        for (int tries = 0; tries <= count; tries++)
        {
            next = PitWallWatch.Step(next, count, dir);
            if (next == PitWallWatch.Self
                || (order[next] != null && order[next].tf != null && !AIRetirement.IsOutOfRace(order[next].tf))) break;
        }
        Watch(next == PitWallWatch.Self ? null : order[next].tf);
    }

    // Point the pit-wall camera at a car, or back at the chief (null).
    public void Watch(Transform car)
    {
        _watching = car;
        SetLocked(car != null);
        if (cameraFollow == null) return;
        if (car != null) cameraFollow.target = car;
        else if (_avatar != null) cameraFollow.target = _avatar.transform;
    }

    // The chief stays put while the camera is off watching somebody — walking a body nobody can see is how a
    // player cuts back to find the chief stood in the pit lane.
    // Only ever undoes its own lock, so a fight or cutscene that froze the chief is left in charge of that.
    void SetLocked(bool locked)
    {
        if (locked == _watchLocked) return;
        _watchLocked = locked;
        var foot = _avatar != null ? _avatar.GetComponent<OnFootController>() : null;
        if (foot != null) foot.MovementLocked = locked;
    }

    static string KeyName(Key k)
    {
        switch (k)
        {
            case Key.None: return "";
            case Key.Comma: return ",";
            case Key.Period: return ".";
            case Key.LeftBracket: return "[";
            case Key.RightBracket: return "]";
            default: return k.ToString().ToUpperInvariant();
        }
    }

    // Practice, qualifying and the race all count — the timing screen is most of the point of a practice
    // session. What does not count is the rest of the weekend, when no series of the player's is on track.
    public bool Available => RaceWeekend.SessionLive;

    // The headset is on the HUD at all, wherever it stands.
    public bool ButtonShown => _buttonRoot != null && _buttonRoot.activeInHierarchy;
    // The headset is on the HUD in its bottom-right corner spot (not in a phone's upright bottom-left row, nor beside a
    // landscape phone's rev counter), so anything else in that row (TeamSwitchController's swap buttons) lines up to
    // the left of it.
    public bool CornerButtonShown => ButtonShown && !_slotted;

    public void Toggle() { if (_active) Exit(); else Enter(fuelMan: false); }

    // F: take the fuel can - from the car, or off the headset - or, as the fuel man already, go back the way they came.
    public void ToggleFuelMan()
    {
        if (!Available) return;
        if (!_active) Enter(fuelMan: true);
        else if (_fuelMan) Exit();
        else SetJob(fuelMan: true);
    }

    void Enter(bool fuelMan)
    {
        if (_playerCar == null) _playerCar = GameObject.Find("PlayerCar");

        // Off the broadcast first (BroadcastController): one camera away from the car at a time. The car stays with
        // the AI through the switch, and if the player had been driving before the broadcast took it, coming off
        // the headset gives it back to them as it would have from the seat.
        bool broadcastWasDriving = false;
        bool fromBroadcast = BroadcastController.Current != null &&
                             BroadcastController.Current.HandOverToCrewChief(out broadcastWasDriving);

        if (_zoom != null) _zoomBack = _zoom.ZoomTarget;

        // Where the player is standing, asked BEFORE the chief's body exists — that body is an
        // OnFootController too, and would answer for them a frame later. No walking body means they are sat
        // in the car; PitLaneStart deactivates it when they climb in and hands it back after a tow.
        var body = OnFootController.Current;
        _wasInCar = body == null;
        // Driving is not the same as being in the car: Auto (V) already gave the AI the wheel, and
        // exiting must not hand it back to a player who chose to watch.
        _wasDriving = _wasInCar && driveMode != null && (driveMode.IsDriving || (fromBroadcast && broadcastWasDriving));

        if (driveMode != null)
        {
            // Tell the Auto hand-off not to fight us for the camera either way.
            driveMode.suppressBroadcastCamera = true;
            // The car only changes hands if there was a driver in it to get out. A player still walking up
            // pit road never started it, so handing their parked car to the AI would drive it away from
            // under them.
            if (_wasDriving) driveMode.SetDriving(false);
        }

        // Their walking body stays exactly where it was standing, switched off for the duration, so coming
        // off the headset puts them back on the same patch of tarmac rather than beside the car.
        if (!_wasInCar)
        {
            _parkedBody = body.gameObject;
            _parkedBody.SetActive(false);
        }

        // The driver tracks fuel only as crew chief — make sure their own car has a tank to report.
        if (_playerCar != null && _playerCar.GetComponent<FuelTank>() == null)
            _playerCar.AddComponent<FuelTank>();

        EnsureAvatar();
        _avatar.SetActive(true);
        _active = true;
        IsCrewChief = true;
        _fuelMan = !fuelMan;   // so SetJob does the whole of it
        SetJob(fuelMan);
    }

    // Which of the two pit-box jobs the body is doing. Switching between them keeps the car where it is (on Auto) and
    // only moves the body, swaps who stands aside for the player, and changes the buttons.
    void SetJob(bool fuelMan)
    {
        if (!_active || _avatar == null || _fuelMan == fuelMan) return;
        _fuelMan = fuelMan;
        IsFuelMan = fuelMan;
        Watch(null);

        if (fuelMan)
        {
            // The chief is the chief again: the player is not him.
            if (_standIn != null) _standIn.SetActive(true);
            _standIn = null;

            // Back out to the view of the box there was before the headset.
            _stand = null;
            if (_zoom != null) _zoom.SetZoomTarget(_zoomBack);

            // Free to walk round the car, starting where the crew's own fueller waits on the wall; he stands aside.
            Unplant();
            PlaceAvatar(FuelManStandPoint());
            if (_fuelJob == null) _fuelJob = _avatar.GetComponent<PitFuelMan>();
            if (_fuelJob == null) _fuelJob = _avatar.AddComponent<PitFuelMan>();
            _fuelJob.Begin(PlayerCarNow());

            ControlHints.Show("fuelman", "E", InputGlyphs.Pad(PadBindings.Interact),
                              "When the car stops, run to the marker at its left rear to fuel it; E pulls the can",
                              seconds: 7f, touchText: "When the car stops, run to the marker at its left rear to fuel it");
        }
        else
        {
            if (_fuelJob != null) _fuelJob.End();

            // He is stood at the pit box, every time the headset goes on — not wherever the car is on the circuit,
            // and not wherever the player last walked him to. The pit-box chief NPC steps out of the way so there
            // is only one of him (CrewChiefPresence keeps it that way until the headset comes off).
            var chief = PitBoxChief();
            _standIn = chief != null && chief.gameObject.activeSelf && !chief.IsTalking ? chief.gameObject : null;
            if (_standIn != null) _standIn.SetActive(false);

            Plant();
            PlaceAvatar(PitBoxStandPoint());
            _repinAt = Time.unscaledTime + RepinSeconds;
            _prevHeld = _nextHeld = true;   // a key already down when the headset goes on is not a press

            ControlHints.Show("crewchiefconsole", "1-3", InputGlyphs.Pad(PadBindings.Interact),
                              "Open the pit box screens: fuel and tyres, pace, damage",
                              touchText: "Tap a screen in the pit box to open it");
            ControlHints.Show("crewchiefwatch", WatchKeys, WatchPad, "Watch the cars on track",
                              touchText: "PREV CAR / NEXT CAR to watch the cars on track");
        }

        ShowDutyButtons(true);
        UpdateButton();
    }

    // The car the player is working on: whichever DriveModeController has as theirs (a team switch moves it).
    GameObject PlayerCarNow()
    {
        if (driveMode != null && driveMode.PlayerCar != null) return driveMode.PlayerCar;
        if (_playerCar == null) _playerCar = GameObject.Find("PlayerCar");
        return _playerCar;
    }

    // Where the fuel man starts: where the crew's own fueller waits on the wall of the player's box, else beside the
    // box as the chief would stand.
    Vector3 FuelManStandPoint()
    {
        var crew = PitLane.Configured && PitLane.PlayerBox >= 0 ? PitCrewRegistry.ForBox(PitLane.PlayerBox) : null;
        Vector3 pos = crew != null ? crew.FuellerStandby : PitBoxStandPoint();
        pos.z = -0.1f;
        return pos;
    }

    // The broadcast button was pressed on the pit wall: off the headset without giving the car back (the broadcast
    // keeps it with the AI), answering whether the player had been driving it so the broadcast can give it back
    // when it ends. False when the player was not the chief.
    public bool HandOverToBroadcast(out bool wasDriving)
    {
        wasDriving = false;
        if (!_active) return false;
        wasDriving = _wasDriving;
        Exit(giveCarBack: false);
        return true;
    }

    void Exit() => Exit(giveCarBack: true);

    void Exit(bool giveCarBack)
    {
        Watch(null);
        if (_fuelJob != null) _fuelJob.End();
        if (_avatar != null) _avatar.SetActive(false);

        // The pit-box chief back where he was. If the session has just ended, CrewChiefPresence sends him off
        // to his venue on its next poll.
        if (_standIn != null) _standIn.SetActive(true);
        _standIn = null;

        // They come off the pit wall as whoever they were when they got on it, seen from where they were seen from.
        _stand = null;
        if (_zoom != null)
            _zoom.SetZoomTarget(_parkedBody != null ? _zoomBack
                              : OnFootController.Current != null ? _zoom.OnFootZoom : _zoom.DrivingZoom);
        if (_parkedBody != null)
        {
            _parkedBody.SetActive(true);
            if (cameraFollow != null) cameraFollow.target = _parkedBody.transform;
            _parkedBody = null;
        }
        else if (driveMode != null)
        {
            // Climb back in only if they got out of a car they were driving — DriveModeController retargets
            // the camera back to it. Someone who handed the wheel to the AI first is left watching.
            // Behind the safety car the AI drives on until they tap a pedal, as coming back from the broadcast does:
            // given the wheel outright, a player who had been round the other views lost "Skip caution" (FormationSkip
            // is only on offer while the AI has the car).
            if (giveCarBack && _wasDriving && !driveMode.IsDriving)
            {
                if (!RaceStart.UnderSafetyCar) driveMode.SetDriving(true);
                else if (!driveMode.HandBackPending) driveMode.Toggle();
            }
            // The car they are in now, which a team switch may have moved them into.
            var car = PlayerCarNow();
            if (cameraFollow != null && car != null) cameraFollow.target = car.transform;
        }
        else if (cameraFollow != null && _playerCar != null)
        {
            cameraFollow.target = _playerCar.transform;
        }

        if (driveMode != null) driveMode.suppressBroadcastCamera = false;

        _active = false;
        _fuelMan = false;
        IsCrewChief = false;
        IsFuelMan = false;
        _wasInCar = false;
        _wasDriving = false;
        ShowDutyButtons(false);
        if (TimingScreenUI.Instance != null) TimingScreenUI.Instance.Hide();
        UpdateButton();
    }

    // The pit-box chief NPC's body (PlacedNPC, role CrewChief), if one was built this session.
    static NPCInteractable PitBoxChief()
    {
        var marker = PlacedNPC.Find(PlacedNPC.Role.CrewChief);
        return marker != null ? marker.Interactable : null;
    }

    // Where the chief stands: at the player's pit box, every time, read off the box itself.
    //
    // First choice is inside the team's own pit-box cart (PitBoxStand, the one painted in the car's colours).
    // Failing that (the crews have not been built yet), the spot beside the box the
    // pit-box chief NPC is anchored to. The NPC's own body is the next-to-last resort, not the first: he is
    // placed where the car was last PARKED (which can be the grid, or the spot a tow dropped it) and is then
    // pushed out to the nearest walkable paddock ground, up to tens of metres off pit road — that is how the
    // headset used to put the player in the middle of nowhere. The car only when the scene knows of no box.
    Vector3 PitBoxStandPoint()
    {
        Vector3 pos;
        _stand = null;
        if (spawnPoint != null) pos = spawnPoint.position;
        else if ((_stand = PlayerPitBoxStand()) != null) return _stand.ChiefSpot();
        else if (PitLaneStart.TryPlayerBoxSide(ChiefAlong, ChiefLateral, out pos)) { }
        else
        {
            var chief = PitBoxChief();
            if (chief != null) pos = chief.transform.position;
            else pos = _playerCar != null ? _playerCar.transform.position : transform.position;
        }
        pos.z = -0.1f;
        return pos;
    }

    // The pit-box chief NPC's own offset from the parked car (PlacedNPCDefaults.CreateChief).
    const float ChiefAlong = -1.5f;
    const float ChiefLateral = -3f;

    // The cart over the player's own box, or null when there is none to stand by (no box this session, or
    // the crews are still being built). Never the pit-stop challenge's lone box.
    static PitBoxStand PlayerPitBoxStand()
    {
        int box = PitLane.PlayerBox;
        if (!PitLane.Configured || box < 0) return null;
        foreach (var s in FindObjectsByType<PitBoxStand>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            if (s != null && s.boxIndex == box) return s;
        return null;
    }

    // While on the headset, look again now and then: the box can be fitted, or its cart built, after he was
    // put down, and he belongs in it rather than wherever the fallback guessed.
    const float RepinSeconds = 0.5f;
    float _repinAt;

    void KeepAtPitBox()
    {
        if (_avatar == null || Time.unscaledTime < _repinAt) return;
        _repinAt = Time.unscaledTime + RepinSeconds;
        Vector3 stand = PitBoxStandPoint();
        Vector3 at = _avatar.transform.position;
        if (((Vector2)(stand - at)).sqrMagnitude > 0.25f * 0.25f) PlaceAvatar(stand);
    }

    // Out over the desk at the car, or at the console whose screen is up.
    void FaceTheDesk()
    {
        var foot = _stand != null && _avatar != null ? _avatar.GetComponent<OnFootController>() : null;
        if (foot != null) foot.HoldFacing(_stand.ChiefFacing(_console != null ? _console.Open : -1));
    }

    // He stands at the box and does not walk: no stick, no paddock-boundary clamp (the pit box is outside the
    // walkable paddock, and the clamp dragged him off it), and a kinematic body so nobody bumping into him moves
    // him. The camera and the watch keys are how the player looks around from there.
    void Plant()
    {
        var foot = _avatar.GetComponent<OnFootController>();
        if (foot != null) foot.Planted = true;
        var rb = _avatar.GetComponent<Rigidbody2D>();
        if (rb != null)
        {
            rb.bodyType = RigidbodyType2D.Kinematic;
            rb.linearVelocity = Vector2.zero;
        }
    }

    // The fuel man walks: the stick back, a dynamic body again. The box keeps him (PitFuelMan's leash), not the
    // paddock boundary.
    void Unplant()
    {
        var foot = _avatar.GetComponent<OnFootController>();
        if (foot != null) foot.Planted = false;
        var rb = _avatar.GetComponent<Rigidbody2D>();
        if (rb != null)
        {
            rb.bodyType = RigidbodyType2D.Dynamic;
            rb.linearVelocity = Vector2.zero;
        }
        var anim = _avatar.GetComponent<Animator>();
        if (anim != null) anim.speed = 1f;   // planting froze the walk cycle
    }

    // Teleport through the body as well as the transform, or the physics pose drags him back.
    void PlaceAvatar(Vector3 pos)
    {
        var rb = _avatar.GetComponent<Rigidbody2D>();
        if (rb != null)
        {
            rb.position = pos;
            rb.linearVelocity = Vector2.zero;
        }
        _avatar.transform.position = pos;
    }

    void EnsureAvatar()
    {
        if (_avatar != null) return;

        Vector3 pos = PitBoxStandPoint();

        // Preferred look: the player's on-foot rig (TaylorEmerson) — animated pixel character whose
        // walk cycle OnFootController already drives via the Animator's Horizontal/Vertical/Speed
        // params. Same sanitisation as PitLaneStart.SpawnPlayer. Prefab and controls are borrowed
        // from the scene's PitLaneStart when not wired here, so no scene setup is needed.
        var pit = FindAnyObjectByType<PitLaneStart>();
        GameObject prefab = onFootPrefab != null ? onFootPrefab : (pit != null ? pit.onFootPrefab : null);
        if (controls == null && pit != null) controls = pit.controls;

        if (prefab != null)
        {
            _avatar = Instantiate(prefab, pos, Quaternion.identity);
            _avatar.name = "CrewChief";
            // The prefab is authored at true world scale (its sprite is imported at the project pixel
            // standard, so scale 1 is a 0.625m figure) — avatarScale multiplies it, never replaces it.
            if (avatarScale > 0f && !Mathf.Approximately(avatarScale, 1f))
                _avatar.transform.localScale *= avatarScale;

            // Legacy components depend on RaceManager/InputManager which aren't active here.
            var legacy = _avatar.GetComponent<MovementOnFoot>();
            if (legacy != null) legacy.enabled = false;
            var pi = _avatar.GetComponent<PlayerInput>();
            if (pi != null) pi.enabled = false;

            // 3D URP renderer: Sprite-Lit-Default gets no Light2D and renders black — swap to unlit.
            var sprite = _avatar.GetComponent<SpriteRenderer>();
            if (sprite != null) sprite.sharedMaterial = UnlitSprite();

            var body = _avatar.GetComponent<Rigidbody2D>();
            if (body == null) body = _avatar.AddComponent<Rigidbody2D>();
            body.gravityScale = 0f;
            body.freezeRotation = true;

            var walk = _avatar.GetComponent<OnFootController>();
            if (walk == null) walk = _avatar.AddComponent<OnFootController>();
            walk.controlsAsset = controls;
            return;
        }

        _avatar = new GameObject("CrewChief");
        _avatar.transform.position = pos;
        _avatar.transform.localScale = Vector3.one * avatarScale;

        var rb = _avatar.AddComponent<Rigidbody2D>();
        rb.gravityScale = 0f;
        rb.freezeRotation = true;

        // Look: paper-doll if a library is set, else a single sprite / placeholder.
        bool built = false;
        if (crewLibrary != null)
        {
            var layered = _avatar.AddComponent<NPCLayeredAppearance>();
            layered.library = crewLibrary;
            layered.layerMaterial = UnlitSprite();
            layered.sortingLayerName = "Vehicles";
            layered.baseSortingOrder = 30;
            built = layered.Build();
            if (!built) Destroy(layered);
        }
        if (!built)
        {
            var sr = _avatar.AddComponent<SpriteRenderer>();
            sr.sprite = crewChiefSprite != null ? crewChiefSprite : Placeholder(new Color(0.95f, 0.8f, 0.2f));
            sr.sharedMaterial = UnlitSprite();
            sr.sortingLayerName = "Vehicles";
            sr.sortingOrder = 30;
            _avatar.transform.localScale = Vector3.one * (avatarScale > 0f ? avatarScale : 1f);
        }

        var ofc = _avatar.AddComponent<OnFootController>();
        ofc.controlsAsset = controls;     // built lazily after assignment
    }

    // ---- UI ----

    void BuildButton()
    {
        EnsureEventSystem();

        // The team controls sit in the bottom-right corner as square glyphs on the kit's 640x360 canvas.
        // The speedometer dial owns the corner itself, so buttonCorner.x steps in far enough to clear it.
        var canvas = PixelUI.CreateCanvas("TeamControlsCanvas", 111);
        _canvas = canvas;
        _scaler = canvas.GetComponent<CanvasScaler>();
        if (_scaler != null) _scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
        FitCanvasToShortSide();

        var theme = PixelUITheme.Instance;
        Sprite icon = buttonIcon != null ? buttonIcon : (theme != null ? theme.iconHeadset : null);
        var button = IronOvalUI.IconButton(canvas.transform, "CrewChiefButton", icon, buttonSize);
        var shadow = (RectTransform)button.transform.parent;   // IconButton returns the face; its root is the shadow
        Corner(shadow, buttonCorner);
        button.onClick.AddListener(Toggle);
        button.navigation = new UnityEngine.UI.Navigation { mode = UnityEngine.UI.Navigation.Mode.None };   // never left selected by a click: the pad's A would press it again
        _buttonRoot = shadow.gameObject;
        _buttonRoot.SetActive(Available);
        _face = button.GetComponent<Image>();
        var glyph = button.transform.Find("Icon");
        _icon = glyph != null ? glyph.GetComponent<Image>() : null;
        if (_icon != null) _iconSize = _icon.rectTransform.sizeDelta;

        // "Timing" sits above the headset — only while acting as crew chief. Opens the full-field timing
        // screen (lap times from LapTimingManager).
        var timing = IronOvalUI.TabButton(canvas.transform, "TimingButton", "Timing", new Vector2(56f, Draftmaster.Controls.UIButton.KitPx));
        var timingRoot = (RectTransform)timing.transform.parent;
        Corner(timingRoot, new Vector2(buttonCorner.x, buttonCorner.y + buttonSize + 6f));
        timing.onClick.AddListener(() => TimingScreenUI.Ensure().Toggle());
        _timingBtn = timingRoot.gameObject;
        _timingBtn.SetActive(false);

        // PREV / NEXT CAR above TIMING: the , and . keys for a phone, which has neither. Same visibility.
        _nextCarBtn = WatchButton(canvas, "NextCarButton", "Next Car", +1);
        _prevCarBtn = WatchButton(canvas, "PrevCarButton", "Prev Car", -1);

        // The other pit-box job: FUEL MAN on the chief's stack takes the can, CHIEF on the fuel man's gives it back.
        // CALL IN brings the car in for a stop at the next pit entry, so the fuel man has something to fuel.
        _fuelManBtn = DutyButton(canvas, "FuelManButton", "Fuel Man", () => { if (_active) SetJob(fuelMan: true); });
        _chiefBtn = DutyButton(canvas, "ChiefButton", "Chief", () => { if (_active) SetJob(fuelMan: false); });
        _callInBtn = DutyButton(canvas, "CallInButton", "Call In", CallCarIn);
        PlaceTimingStack(buttonCorner);
    }

    GameObject _nextCarBtn, _prevCarBtn;
    GameObject _fuelManBtn, _chiefBtn, _callInBtn;
    Vector2 _stackCorner;

    GameObject DutyButton(Canvas canvas, string name, string caption, UnityEngine.Events.UnityAction onClick)
    {
        var b = IronOvalUI.TabButton(canvas.transform, name, caption, new Vector2(56f, Draftmaster.Controls.UIButton.KitPx));
        b.onClick.AddListener(onClick);
        var root = b.transform.parent.gameObject;
        root.SetActive(false);
        return root;
    }

    // The fuel man's CALL IN: book the car's stop (on Auto, at the next pit entry), the way the PIT button would.
    void CallCarIn()
    {
        if (!_active || !_fuelMan || driveMode == null) return;
        driveMode.CallInForStop();
    }

    GameObject WatchButton(Canvas canvas, string name, string caption, int dir)
    {
        var b = IronOvalUI.TabButton(canvas.transform, name, caption, new Vector2(56f, Draftmaster.Controls.UIButton.KitPx));
        b.onClick.AddListener(() => { if (_active) StepWatch(dir); });
        var root = b.transform.parent.gameObject;
        root.SetActive(false);
        return root;
    }

    // TIMING, then NEXT CAR, then PREV CAR, then FUEL MAN, stacked up from the headset - or, for the fuel man,
    // CALL IN then CHIEF. Only the buttons that are up take a place.
    void PlaceTimingStack(Vector2 corner)
    {
        _stackCorner = corner;
        // Stepped by the buttons' own height: a phone grows them to fit its bigger caption face.
        float y = corner.y + buttonSize + 6f;
        foreach (var btn in new[] { _timingBtn, _nextCarBtn, _prevCarBtn, _fuelManBtn, _callInBtn, _chiefBtn })
        {
            if (btn == null || !btn.activeSelf) continue;
            var rt = (RectTransform)btn.transform;
            Corner(rt, new Vector2(corner.x, y));
            y += rt.sizeDelta.y + 6f;
        }
    }

    void ShowDutyButtons(bool on)
    {
        bool chief = on && !_fuelMan, fuel = on && _fuelMan;
        if (_timingBtn != null) _timingBtn.SetActive(chief);
        if (_nextCarBtn != null) _nextCarBtn.SetActive(chief);
        if (_prevCarBtn != null) _prevCarBtn.SetActive(chief);
        if (_fuelManBtn != null) _fuelManBtn.SetActive(chief);
        if (_callInBtn != null) _callInBtn.SetActive(fuel);
        if (_chiefBtn != null) _chiefBtn.SetActive(fuel);
        PlaceTimingStack(_stackCorner);
    }

    // On a phone the on-screen pedals sit in this corner while the player drives. Held landscape, the headset goes along
    // the foot of the screen, just left of the rev counter, the TV and the team swap buttons on from it
    // (IronOvalRaceHUD.LandscapeButtonRow); the TIMING stack stays in the corner on top of the pedals, where it covers
    // neither the counter nor the lap timing strip. On a screen with no room for the row the headset stands on the
    // pedals too, under the stack. All of it drops back into the corner when the pedals are put away.
    //
    // Held upright for the swing camera, the headset goes to the bottom-left corner instead, the same size as pause,
    // at the head of the button row above the steering (and above the lane pick, with the lane controls on), the TV
    // and the teammates button after it (TouchLayout's upright rows).
    void KeepClearOfTouchPedals()
    {
        if (_buttonRoot == null || _canvas == null) return;
        float scale = FitCanvasToShortSide();
        var root = (RectTransform)_buttonRoot.transform;

        float lift = Mathf.Ceil(TouchDriveControls.PedalsTopFromBottom / scale);
        bool upright = TouchDriveControls.Upright;
        if (IronOvalRaceHUD.LandscapeButtonRow(scale, buttonSize, out var row) || upright)
        {
            Rect slot;
            if (upright) slot = TouchDriveControls.UprightHeadset;
            else
            {
                var at = row.Next(buttonSize * scale, buttonSize * scale);
                slot = new Rect(at.x, at.y, at.width, at.height);
                if (ButtonShown) IronOvalRaceHUD.MarkFootButton(IronOvalRaceHUD.FootButton.Headset, at);
            }
            if (_slotted && slot == _slot && scale == _slotScale && lift == _lift) return;
            _slotted = true;
            _slot = slot;
            _slotScale = scale;
            _lift = lift;

            // The stack stands on the pedals; held landscape, right down on them, in the place the headset has left.
            PlaceTimingStack(new Vector2(buttonCorner.x, buttonCorner.y + lift - (upright ? 0f : buttonSize + 6f)));

            root.anchorMin = root.anchorMax = new Vector2(0f, 1f);
            root.pivot = new Vector2(0f, 1f);
            root.anchoredPosition = new Vector2(slot.x / scale, -slot.y / scale);
            SizeButton(slot.width / scale);
            return;
        }

        if (!_slotted && lift == _lift) return;
        _slotted = false;
        _lift = lift;

        SizeButton(buttonSize);
        var corner = new Vector2(buttonCorner.x, buttonCorner.y + lift);
        Corner(root, corner);
        PlaceTimingStack(corner);
    }

    // PixelUI's canvases match the screen's height, which is the long side once the phone is turned upright
    // for the swing camera: every grid pixel here came out at the screen's aspect times its landscape size,
    // and the headset whenever it was left in the corner (pedals put away, a pad picked up, the pause menu
    // open, the beat before the screen turns back) was a slab. Scaled off the short side instead, as the
    // kit's IMGUI half is — the same as the height match in landscape, the same size in the hand upright.
    // Returns the factor, set here rather than read back off the canvas, which CanvasScaler only updates
    // on its own Update.
    //
    // Measured off Screen, the surface the canvas actually draws to (what the Auto button's CanvasScaler reads),
    // not UnityEngine.Device.Screen: in the editor with a Device Simulator open, Device.Screen reports the simulated
    // phone (2960x1440) while the Game view renders 1920x1080, which drew the headset at x4 beside Auto's x3 —
    // a third bigger than the button it stands under. On a device the two are the same.
    float FitCanvasToShortSide()
    {
        float scale = DriveOrientation.CanvasScale(Screen.width, Screen.height, PixelUITheme.ReferenceHeight, PixelGUI.HandheldDpi);
        if (_scaler != null && !Mathf.Approximately(_scaler.scaleFactor, scale)) _scaler.scaleFactor = scale;
        return scale;
    }

    CanvasScaler _scaler;
    bool _slotted;       // out of the corner: in the upright row, or beside a landscape phone's rev counter
    Rect _slot;
    float _slotScale;
    Vector2 _iconSize;   // the glyph's size at buttonSize, as IconButton built it

    // The plate, its 3px drop shadow and the glyph, all scaled together from the size they were built at.
    void SizeButton(float size)
    {
        float k = buttonSize > 0f ? size / buttonSize : 1f;
        ((RectTransform)_buttonRoot.transform).sizeDelta = new Vector2(size, size);
        if (_face != null)
        {
            var face = _face.rectTransform;
            face.offsetMin = face.offsetMax = new Vector2(-3f * k, 3f * k);
        }
        if (_icon != null) _icon.rectTransform.sizeDelta = _iconSize * k;
    }

    // Pin a control to the bottom-right corner, `margin` UI pixels in from it.
    // margin.x is stepped past the HUD's speed dial (IronOvalRaceHUD.DialCornerClearance).
    static void Corner(RectTransform rt, Vector2 margin)
    {
        rt.anchorMin = new Vector2(1f, 0f);
        rt.anchorMax = new Vector2(1f, 0f);
        rt.pivot = new Vector2(1f, 0f);
        rt.anchoredPosition = new Vector2(-(margin.x + IronOvalRaceHUD.DialCornerClearance), margin.y);
    }

    // On duty the plate goes alarm red, the same way the kit marks a selected tab; off duty it is the
    // ordinary panel colour with the glyph dimmed.
    void UpdateButton()
    {
        if (_face != null) _face.color = _active ? PixelGUI.Danger : PixelGUI.PlateDeep;
        if (_icon != null) _icon.color = _active ? PixelGUI.Text : PixelGUI.TextDim;
    }

    static void EnsureEventSystem()
    {
        if (FindObjectOfType<UnityEngine.EventSystems.EventSystem>() != null) return;
        var es = new GameObject("EventSystem");
        es.AddComponent<UnityEngine.EventSystems.EventSystem>();
        es.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
    }

    Material UnlitSprite()
    {
        if (_unlit != null) return _unlit;
        Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
        if (sh == null) sh = Shader.Find("Sprites/Default");
        _unlit = new Material(sh);
        return _unlit;
    }

    static Sprite Placeholder(Color color)
    {
        int s = 32;
        var tex = new Texture2D(s, s, TextureFormat.RGBA32, false);
        var px = new Color32[s * s];
        Vector2 c = new(s * 0.5f, s * 0.5f);
        for (int yy = 0; yy < s; yy++)
            for (int xx = 0; xx < s; xx++)
                px[yy * s + xx] = Vector2.Distance(new Vector2(xx, yy), c) < s * 0.45f ? (Color32)color : new Color32(0, 0, 0, 0);
        tex.SetPixels32(px); tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, s, s), new Vector2(0.5f, 0.5f), s);
    }
}
