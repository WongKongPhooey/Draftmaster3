using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Draftmaster.Controls;
using Draftmaster.Sim;

// Broadcast mode: watch the race the way it goes out on TV. A square TV glyph sits in the HUD's bottom-right row,
// left of the crew chief's headset (CrewChiefController) and built the same way; tap it (or B) and the camera
// leaves the player's car to follow the race.
//
// - The camera cuts between cars on its own: a shot every `shotSeconds`, chosen by Draftmaster.Sim.BroadcastShots —
//   close battles first, the leader often, the rest of the field in turn.
// - A big hit (a car into the wall, or two cars together, at `bigHitMps` closing speed or more) cuts straight to the
//   car that took it and holds there for `incidentHoldSeconds`.
// - Every `tracksideEvery`-th cut is a trackside shot: rather than riding with the car it picked, the camera is planted
//   at a fixed spot on the track a moment up the road from it (`tracksideLeadSeconds` at its speed) and stays put for
//   `tracksideSeconds` while that car - and whoever is with it - comes into frame, flies past and is gone. Done the way
//   FinishLineCamera holds the line: CameraFollow is given a plain transform to follow, so the ears (AudioEars) stand
//   there too and hear the field swell and fall away, and a swing camera unwinds to square. Never for a car on pit
//   road (the spot up the road would be on the track, not where it is going).
// - Along the top runs the broadcast ticker: a flag-coloured LAP x / y plate and the race clock, then the running
//   order crawling past — position, number, driver and their gap to the leader (or laps down). The car on camera
//   is picked out in it, and a caption under it says who that is. The driver's own HUD (IronOvalRaceHUD — POS, LAP,
//   speed) stands down while the ticker is up, since it would sit under it.
//
// The car changes hands the way the headset does it: a player driving when they switch over hands the car to Auto
// (DriveModeController), and on the way back Auto keeps it until they tap a pedal (DriveModeController.Toggle) —
// not mid-corner with the camera just back on them. A player already on Auto stays on Auto. A player on foot is
// stood still until the broadcast ends. Taking the car back some other way (V and a pedal) ends the broadcast.
//
// Under a full-course caution, once the wreck that brought it out has been recorded (WreckReplayRecorder - a few
// seconds after the flag), the director stands down and the wreck plays on a loop, at full speed and then in slow
// motion (WreckReplayPlayer), with REPLAY under the ticker and the car that started it named, until the race goes
// green again. Live hits don't cut away from it.
//
// A team-mate going out of the race is replayed the same way for about a minute (WreckReplayRecorder.RetireClip), caution or
// not; the caution's wreck comes first when there are both (Draftmaster.Sim.ReplayOnAir). While either is there to be seen -
// on air or waiting for the player to switch over - the TV button wears the prompts' gold frame, gently pulsing.
//
// Only during the player's own race (RaceWeekend.SessionLive, race session): practice and qualifying have no running
// order to broadcast. Broadcast and the pit wall are both a camera away from the car, so one at a time: each hands
// over to the other without giving the car back in between.
public class BroadcastController : MonoBehaviour
{
    [Header("Refs (auto-found if empty)")]
    public DriveModeController driveMode;
    public CameraFollow cameraFollow;

    [Header("Input")]
    public Key toggleKey = Key.B;

    [Header("Director")]
    [Tooltip("Seconds on each car before the camera cuts to another.")]
    public float shotSeconds = 8f;
    [Tooltip("A car within this many seconds of the car ahead is in a battle, and the camera favours it.")]
    public float battleGapSeconds = 1f;
    [Tooltip("Seconds before a car the camera has just shown is worth showing again in full.")]
    public float revisitSeconds = 40f;
    [Tooltip("Closing speed (m/s) of a contact - wall or car - big enough to cut straight to it. Full-severity " +
             "damage is 18 m/s (VehicleCollision.damageSpeedFull).")]
    public float bigHitMps = 8f;
    [Tooltip("Seconds the camera stays on a car after cutting to its hit.")]
    public float incidentHoldSeconds = 8f;
    [Tooltip("A new hit never cuts away from a shot younger than this (s), so a pile-up doesn't ping the camera " +
             "between the cars in it.")]
    public float minShotSeconds = 2.5f;

    [Header("Trackside shots")]
    [Tooltip("Every this many cuts, the camera is planted at a fixed spot on the track up the road from the car it " +
             "picked instead of following it, and the cars fly past the still camera. 0 = never.")]
    public int tracksideEvery = 4;
    [Tooltip("Seconds a trackside shot holds the fixed spot.")]
    public float tracksideSeconds = 6f;
    [Tooltip("The camera is planted where the car will be this many seconds from now at its current speed.")]
    public float tracksideLeadSeconds = 1.5f;
    [Tooltip("Nearest (m) up the road the trackside camera goes, so a slow car (a caution) still arrives from off screen.")]
    public float tracksideMinLead = 30f;
    [Tooltip("Furthest (m) up the road the trackside camera goes, so a flat-out car is not long in arriving.")]
    public float tracksideMaxLead = 250f;

    [Header("Ticker")]
    [Tooltip("How fast the running order crawls past, in 640x360 UI pixels per second.")]
    public float tickerSpeed = 36f;
    [Tooltip("Put the driver's own HUD (position, lap, speed) away while broadcasting; the ticker covers it.")]
    public bool hideDriverHud = true;

    [Header("HUD button")]
    [Tooltip("Side of the square icon button, in 640x360 UI pixels. Matches the crew chief's headset.")]
    public float buttonSize = 32f;
    [Tooltip("Gap from the bottom-right corner to the button, in 640x360 UI pixels: left of the headset " +
             "(CrewChiefController.buttonCorner.x + its buttonSize + 6). Where the headset is not offered, the " +
             "button takes the headset's own spot.")]
    public Vector2 buttonCorner = new Vector2(130f, 12f);

    public static bool IsBroadcasting { get; private set; }
    public static BroadcastController Current { get; private set; }
    // The tutorial asking for the button: its glyph pulses green while this is set (as DriveModeController.HighlightAuto).
    public static bool HighlightButton { get; set; }
    bool _pulsing;

    bool _active;
    bool _keyPrev;
    bool _wasInCar;              // sat in the car (not walking) when the broadcast started
    bool _wasDriving;            // ...and driving it, rather than on Auto
    OnFootController _heldBody;  // the walking body this component froze for the duration
    bool _hudWasShown;
    bool _hudHidden;

    Transform _watching;
    float _shotTime;
    bool _showingHit;
    float _hitMps;
    bool _trackside;             // the camera is on _tracksideSpot, waiting for _watching to come past
    Transform _tracksideSpot;
    int _carShotsSinceTrackside;
    readonly Dictionary<Transform, float> _lastShown = new();
    readonly List<float> _gapAhead = new();
    readonly List<float> _sinceShown = new();
    readonly List<Transform> _shotCars = new();

    float _raceClock;            // seconds the race has been running (green or caution), from this scene's start
    float _tickerOffset;         // UI px

    void OnEnable()
    {
        Current = this;
        VehicleCollision.AnyBarrierHit += OnBarrierHit;
        VehicleCollision.AnyCarHit += OnCarHit;
    }

    void OnDisable()
    {
        VehicleCollision.AnyBarrierHit -= OnBarrierHit;
        VehicleCollision.AnyCarHit -= OnCarHit;
        if (_active) Exit(giveCarBack: true);
        DropTracksideSpot();
        IsBroadcasting = false;
        if (Current == this) Current = null;
    }

    void Start()
    {
        if (driveMode == null) driveMode = GetComponent<DriveModeController>();
        if (driveMode == null) driveMode = FindFirstObjectByType<DriveModeController>();
        if (cameraFollow == null && Camera.main != null) cameraFollow = Camera.main.GetComponent<CameraFollow>();
        // With no headset on the HUD (a Master Draft race), the TV takes its corner spot.
        _headsetOffered = GameSession.OnFootAllowed || GameSession.IsSingleRace;
        if (!_headsetOffered) buttonCorner.x = 92f;
        // The caution replay records from the start of the race whether anyone is watching yet.
        if (GetComponent<WreckReplayRecorder>() == null) gameObject.AddComponent<WreckReplayRecorder>();
        if (GetComponent<WreckReplayPlayer>() == null) gameObject.AddComponent<WreckReplayPlayer>();
        BuildButton();
        UpdateButton();
    }

    // The player's own race, while it runs.
    public bool Available => RaceWeekend.SessionLive && RaceWeekend.IsRaceSession && driveMode != null;

    // The TV is on the HUD at all, wherever it stands.
    public bool ButtonShown => _buttonRoot != null && _buttonRoot.activeInHierarchy;
    // The TV is on the HUD in its bottom-right corner spot (not in a phone's upright rows, nor beside a landscape
    // phone's rev counter), so anything else in that row (TeamSwitchController's swap buttons) lines up to the left of it.
    public bool CornerButtonShown => ButtonShown && !_onTopRow;

    void Update()
    {
        if (RaceStart.IsRunning) _raceClock += Time.deltaTime;

        bool available = Available;
        if (_buttonRoot != null && _buttonRoot.activeSelf != available) _buttonRoot.SetActive(available);
        KeepClearOfTouchPedals();
        if (HighlightButton || _pulsing)
        {
            _pulsing = HighlightButton;
            UpdateButton();
            if (_pulsing && _icon != null) _icon.color = DriveModeController.AutoPulse(PixelGUI.Confirm);
        }
        UpdateReplayFrame();
        if (!available)
        {
            if (_active) Exit(giveCarBack: true);
            _keyPrev = Keyboard.current != null && toggleKey != Key.None && Keyboard.current[toggleKey].isPressed;
            return;
        }

        if (Keyboard.current != null && toggleKey != Key.None)
        {
            bool held = Keyboard.current[toggleKey].isPressed;
            if (held && !_keyPrev && !PadInput.ModalOpen) Toggle();
            _keyPrev = held;
        }
        if (PadPressed) Toggle();

        if (!_active) return;

        // The player took the car back (V, then a pedal): they are driving, so the camera goes back to them.
        if (_wasInCar && driveMode != null && driveMode.IsDriving) { Exit(giveCarBack: false); return; }
        // Something else put them on the pit wall without asking us first.
        if (CrewChiefController.IsCrewChief) { Exit(giveCarBack: false); return; }

        if (!UpdateReplay())
        {
            _shotTime += Time.deltaTime;
            // A car that has retired is parked out of the race: nothing to watch. One due to retire is only held for
            // the end of its own crash shot - the camera staying on it is what keeps it from being moved.
            bool lost = _watching == null || !_watching.gameObject.activeInHierarchy
                        || AIRetirement.IsRetired(_watching) || (!_showingHit && AIRetirement.IsOutOfRace(_watching));
            float hold = _showingHit ? incidentHoldSeconds : _trackside ? tracksideSeconds : shotSeconds;
            if (lost || _shotTime >= hold) NextShot();

            Transform subject = _trackside && _tracksideSpot != null ? _tracksideSpot : _watching;
            if (cameraFollow != null && subject != null && cameraFollow.target != subject)
                cameraFollow.target = subject;
        }

        _tickerOffset = BroadcastShots.Scroll(_tickerOffset, tickerSpeed, Time.deltaTime, _stripWidthUi);
        _tickerItemsAge += Time.unscaledDeltaTime;
    }

    // The pad's button (B), from the seat only: on foot and on the pit wall it is theirs.
    static bool PadPressed => PadInput.PressedDriving(PadBindings.Broadcast) && !CrewChiefController.IsCrewChief
                              && !CarSetupPanelUI.IsOpen && !RaceDirector.ResultsOnScreen;

    public void Toggle() { if (_active) Exit(giveCarBack: true); else Enter(); }

    void Enter()
    {
        if (!Available) return;

        // Off the pit wall first, keeping the car where it is (with the AI if the chief had given it to them).
        bool chiefWasDriving = false;
        bool fromChief = false;
        if (CrewChiefController.IsCrewChief)
        {
            var chief = FindFirstObjectByType<CrewChiefController>();
            if (chief != null) fromChief = chief.HandOverToBroadcast(out chiefWasDriving);
        }

        var body = OnFootController.Current;
        _wasInCar = body == null;
        _wasDriving = _wasInCar && driveMode != null && (driveMode.IsDriving || (fromChief && chiefWasDriving));

        if (driveMode != null)
        {
            driveMode.suppressBroadcastCamera = true;
            // A car parked where it was put - towed in and held in its box (ParkedCarPin) - stays parked: handed to
            // the AI it was driven off the moment the safety car took the field, while the pin put it back in the box
            // every frame (two cars on screen, the camera and HUD flickering between them, 2026-11-25).
            bool parked = driveMode.PlayerCar != null && driveMode.PlayerCar.GetComponent<ParkedCarPin>() != null;
            if (_wasInCar && driveMode.IsDriving && !parked) driveMode.SetDriving(false);
            else if (parked) _wasDriving = false;   // nothing to give back on the way out: it never left the box
        }

        // Someone walking the paddock stands still while the camera is away, rather than wandering off unseen.
        _heldBody = null;
        if (body != null && !body.MovementLocked)
        {
            body.MovementLocked = true;
            _heldBody = body;
        }

        var zoom = FindFirstObjectByType<PitLaneStart>();
        if (zoom != null) zoom.SetZoomTarget(zoom.DrivingZoom);

        var hud = IronOvalRaceHUD.Instance;
        _hudHidden = false;
        if (hideDriverHud && hud != null)
        {
            _hudWasShown = hud.show;
            hud.show = false;
            _hudHidden = true;
        }

        _active = true;
        IsBroadcasting = true;
        _lastShown.Clear();
        _watching = null;
        _showingHit = false;
        _trackside = false;
        _carShotsSinceTrackside = 0;
        _tickerItemsAge = float.PositiveInfinity;   // rebuild the crawl on the first draw
        NextShot();
        UpdateButton();
    }

    // Back to the player. `giveCarBack`: a player who was driving when the broadcast started gets their car back
    // on the next pedal tap (Auto's usual hand-back). Off when the car is already theirs, or is going to the pit
    // wall with the AI still driving it.
    void Exit(bool giveCarBack)
    {
        StopReplay();
        _active = false;
        IsBroadcasting = false;
        _watching = null;
        _showingHit = false;
        _trackside = false;
        DropTracksideSpot();

        if (_hudHidden && IronOvalRaceHUD.Instance != null) IronOvalRaceHUD.Instance.show = _hudWasShown;
        _hudHidden = false;

        var zoom = FindFirstObjectByType<PitLaneStart>();
        if (_heldBody != null)
        {
            _heldBody.MovementLocked = false;
            if (cameraFollow != null) cameraFollow.target = _heldBody.transform;
            if (zoom != null) zoom.SetZoomTarget(zoom.OnFootZoom);
            _heldBody = null;
        }
        else if (OnFootController.Current != null)
        {
            // On foot but held by something else (a conversation, a cutscene): still their body the camera goes to.
            if (cameraFollow != null) cameraFollow.target = OnFootController.Current.transform;
            if (zoom != null) zoom.SetZoomTarget(zoom.OnFootZoom);
        }
        else if (driveMode != null)
        {
            if (giveCarBack && _wasDriving && !driveMode.IsDriving && !driveMode.HandBackPending) driveMode.Toggle();
            if (cameraFollow != null && driveMode.PlayerCar != null) cameraFollow.target = driveMode.PlayerCar.transform;
        }
        if (driveMode != null && !CrewChiefController.IsCrewChief) driveMode.suppressBroadcastCamera = false;

        _wasInCar = false;
        _wasDriving = false;
        UpdateButton();
    }

    // The crew chief's headset was tapped mid-broadcast. The broadcast ends without handing the car back - the
    // chief keeps it on the AI - and answers whether the player had been driving it, so the chief gives it back
    // when the headset comes off. False when there was no broadcast to end.
    public bool HandOverToCrewChief(out bool wasDriving)
    {
        wasDriving = false;
        if (!_active) return false;
        wasDriving = _wasDriving;
        Exit(giveCarBack: false);
        return true;
    }

    // ---- The replays: a caution's wreck, a team-mate's retirement ----

    WreckReplayClip _replayFailed;   // a clip that would not play, so it is not retried every frame

    int _replayPass;                 // the pass a retirement's replay was on when it was last on offer

    bool Replaying => WreckReplayPlayer.Instance != null && WreckReplayPlayer.Instance.Playing;

    // What there is to show instead of the usual round of the cars: under a caution, the wreck that brought it out once
    // that is recorded (a stage caution has none); otherwise a team-mate just out of the race. Null for neither.
    WreckReplayClip ReplayOnOffer()
    {
        var recorder = WreckReplayRecorder.Instance;
        if (recorder == null || WreckReplayPlayer.Instance == null || !RaceStart.IsRunning || RaceDirector.InResults) return null;
        var wreck = recorder.Clip != _replayFailed ? recorder.Clip : null;
        var retired = recorder.RetireClip != _replayFailed ? recorder.RetireClip : null;
        return ReplayOnAir.Pick(RaceStart.IsCaution && !RaceDirector.StageCaution, wreck != null, retired != null) switch
        {
            ReplayOnAir.Kind.Caution => wreck,
            ReplayOnAir.Kind.Retirement => retired,
            _ => null,
        };
    }

    // With something to replay: keep it looping (starting it if need be) and answer true, so the director leaves the
    // camera alone. Otherwise end any replay - the green is out, or a retirement has had its minute and finished the
    // pass it was on - and answer false.
    bool UpdateReplay()
    {
        var player = WreckReplayPlayer.Instance;
        var clip = ReplayOnOffer();
        if (Replaying && player.Clip.retirement && RaceStart.IsRunning && !RaceDirector.InResults)
        {
            if (clip == null && ReplayOnAir.KeepPlaying(false, player.Pass, _replayPass)) clip = player.Clip;
            _replayPass = player.Pass;
        }
        if (clip == null)
        {
            if (Replaying) { StopReplay(); NextShot(); }
            return false;
        }
        if (player.Clip != clip)
        {
            DropTracksideSpot();
            _trackside = false;
            if (!player.Play(clip, cameraFollow)) { _replayFailed = clip; return false; }
            _replayPass = 0;
        }
        _watching = player.FocusSource;   // the ticker and caption name the car the replay follows
        _showingHit = player.HitOnScreen;
        return true;
    }

    void StopReplay()
    {
        if (!Replaying) return;
        WreckReplayPlayer.Instance.Stop();
        _showingHit = false;
    }

    // ---- The director ----

    void NextShot()
    {
        var rt = RacePositionTracker.Instance;
        var order = rt != null ? rt.Order : null;
        _gapAhead.Clear();
        _sinceShown.Clear();
        _shotCars.Clear();
        int current = BroadcastShots.None;
        float now = Time.time;
        int prevUsable = -1;
        for (int i = 0; order != null && i < order.Count; i++)
        {
            var e = order[i];
            var tf = e != null ? e.tf : null;
            // Crashed and parked out of the race (or about to be): never a shot.
            bool usable = tf != null && tf.gameObject.activeInHierarchy && !AIRetirement.IsOutOfRace(tf);
            // The gap to the car ahead that is still racing, not to a wreck parked laps down between them.
            float gap = i == 0 || !usable ? 0f
                      : prevUsable < 0 ? float.PositiveInfinity   // nobody racing ahead of it: no battle
                      : Mathf.Max(0f, e.gapToLeaderSec - order[prevUsable].gapToLeaderSec);
            if (usable) prevUsable = i;
            _shotCars.Add(usable ? tf : null);
            _gapAhead.Add(i == 0 ? 0f : (usable ? gap : float.PositiveInfinity));
            // A car that cannot be shown is "just shown", so it is only ever picked when nothing else is left.
            _sinceShown.Add(!usable ? 0f : (_lastShown.TryGetValue(tf, out float t) ? now - t : float.PositiveInfinity));
            if (tf != null && tf == _watching) current = i;
        }

        int pick = BroadcastShots.Pick(_gapAhead, _sinceShown, current, battleGapSeconds, revisitSeconds);
        Transform car = pick >= 0 && pick < _shotCars.Count ? _shotCars[pick] : null;
        if (car != null && BroadcastShots.TracksideDue(_carShotsSinceTrackside, tracksideEvery)
            && ShowTrackside(order[pick], rt.track))
            return;
        if (car == null && driveMode != null && driveMode.PlayerCar != null) car = driveMode.PlayerCar.transform;
        Show(car, hit: false, mps: 0f);
        _carShotsSinceTrackside++;
    }

    // Plant the camera on the track up the road from this car and hold it there. False (and nothing changed) when
    // there is no spot to be had: no track, or the car is on pit road, where the track ahead is not where it goes.
    bool ShowTrackside(RacePositionTracker.Entry e, TrackBuilder track)
    {
        var car = e != null ? e.tf : null;
        if (car == null || track == null || track.track == null || cameraFollow == null) return false;
        if (e.spline != null && e.spline.enabled && PitRoad.IsDrivingDown(e.spline)) return false;
        var stop = car.GetComponent<PitStopController>();
        if (stop != null && stop.IsPitting) return false;
        var limiter = car.GetComponent<PitLimiter>();
        if (limiter != null && limiter.InPitZone) return false;

        float lead = BroadcastShots.TracksideLead(e.speedMps, tracksideLeadSeconds, tracksideMinLead, tracksideMaxLead);
        var s = track.SampleAt(e.trackDistance + lead);
        Vector3 spot = track.transform.TransformPoint(new Vector3(s.position.x, s.position.y, 0f));
        spot.z = car.position.z;

        if (_tracksideSpot == null) _tracksideSpot = new GameObject("BroadcastTracksideCamera").transform;
        _tracksideSpot.position = spot;

        Show(car, hit: false, mps: 0f);
        _trackside = true;
        _carShotsSinceTrackside = 0;
        cameraFollow.target = _tracksideSpot;
        return true;
    }

    void DropTracksideSpot()
    {
        if (_tracksideSpot != null) Destroy(_tracksideSpot.gameObject);
        _tracksideSpot = null;
    }

    void Show(Transform car, bool hit, float mps)
    {
        _watching = car;
        _shotTime = 0f;
        _showingHit = hit;
        _trackside = false;
        _hitMps = hit ? mps : 0f;
        if (car != null) _lastShown[car] = Time.time;
        if (cameraFollow != null && car != null) cameraFollow.target = car;
    }

    void OnBarrierHit(Transform car, float closingMps) => ConsiderHit(car, closingMps);
    void OnCarHit(Transform car, Transform other, float closingMps) => ConsiderHit(car, closingMps);

    void ConsiderHit(Transform car, float closingMps)
    {
        if (!_active || car == null || !RaceStart.IsRunning) return;
        if (closingMps < bigHitMps) return;
        if (Replaying) return;   // the wreck on replay holds the screen until the green   // the cheap test first: contacts fire every physics step
        // The same incident, still going: remember how hard it got, but stay on it.
        if (_showingHit && car == _watching) { _hitMps = Mathf.Max(_hitMps, closingMps); return; }
        if (!BroadcastShots.CutToHit(closingMps, bigHitMps, _shotTime, minShotSeconds, _showingHit, _hitMps)) return;
        if (!InRunningOrder(car)) return;   // the safety car, a parked car in the paddock
        if (AIRetirement.IsRetired(car)) return;   // a wreck already parked out of the race, being nudged
        Show(car, hit: true, mps: closingMps);
    }

    static bool InRunningOrder(Transform car)
    {
        var rt = RacePositionTracker.Instance;
        if (rt == null) return false;
        var order = rt.Order;
        for (int i = 0; i < order.Count; i++)
            if (order[i] != null && order[i].tf == car) return true;
        return false;
    }

    // ---- The ticker (IMGUI, the race HUD's own front end) ----

    struct TickerItem
    {
        public string pos, num, name, gap;
        public float wPos, wNum, wName, wGap, width;   // screen px at the scale they were measured at
        public Transform tf;
    }

    readonly List<TickerItem> _tickerItems = new();
    float _tickerItemsAge = float.PositiveInfinity;
    float _stripWidthUi;          // one full copy of the crawl, in UI px (Scroll works in UI px)
    GUIStyle _sData, _sLabel;
    float _stylesForScale;
    const float TickerRebuildSeconds = 0.5f;

    void OnGUI()
    {
        if (!_active) return;
        if (RacePauseMenu.IsPaused || PhoneUI.IsOpen) return;
        if (RaceDirector.InResults) return;   // the running-order ticker would sit over the results table
        EnsureStyles();

        float scale = Mathf.Max(1, PixelGUI.Scale);
        float pad = PixelGUI.Px(4f);
        float barH = PixelGUI.SnapUp(_sData.CalcSize(PixelGUI.TempContent("0")).y + PixelGUI.Px(2f));
        // On a phone the touch controls' top row (pause, Auto, the TV) owns the top edge; the ticker goes under it.
        float top = 0f;
        if (TouchDriveControls.TopRowUp)
        {
            var slot = TouchDriveControls.TvSlot;
            top = Mathf.Ceil(slot.yMax + PixelGUI.Px(4f));
        }

        var bar = new Rect(0f, top, Screen.width, barH);
        PixelGUI.Fill(bar, new Color(PixelGUI.PlateDeep.r, PixelGUI.PlateDeep.g, PixelGUI.PlateDeep.b, 0.92f));
        PixelGUI.Fill(new Rect(0f, bar.yMax, Screen.width, PixelGUI.Px(1f)), PixelGUI.Ink);

        // The flag plate: LAP x / y on the colour of the flag that is out.
        var rt = RacePositionTracker.Instance;
        string lap = LapText(rt);
        Color flag = RaceStart.IsCaution ? PixelGUI.Gold : RaceStart.IsGreen ? PixelGUI.Confirm : PixelGUI.TextDim;
        float lapW = PixelGUI.SnapUp(_sData.CalcSize(PixelGUI.TempContent(lap)).x + pad * 2f);
        var lapRect = new Rect(0f, top, lapW, barH);
        PixelGUI.Fill(lapRect, flag);
        DrawText(new Rect(lapRect.x + pad, top, lapW, barH), lap, PixelGUI.Ink);

        // The race clock beside it.
        string clock = BroadcastShots.Clock(_raceClock);
        float clockW = PixelGUI.SnapUp(_sData.CalcSize(PixelGUI.TempContent("0:00:00")).x + pad * 2f);
        var clockRect = new Rect(lapRect.xMax, top, clockW, barH);
        PixelGUI.Fill(clockRect, PixelGUI.Ink);
        DrawText(new Rect(clockRect.x + pad, top, clockW, barH), clock, PixelGUI.Text);

        // The crawl, clipped to the rest of the bar. Re-measured a couple of times a second (the gaps tick over), on
        // the layout pass so every pass of a frame draws the same strip.
        if (Event.current.type == EventType.Layout && _tickerItemsAge >= TickerRebuildSeconds)
        {
            RebuildTicker(rt);
            _tickerItemsAge = 0f;
        }

        var crawl = new Rect(clockRect.xMax, top, Mathf.Max(0f, Screen.width - clockRect.xMax), barH);
        float strip = _stripWidthUi * scale;
        if (strip > 0f && crawl.width > 0f)
        {
            GUI.BeginGroup(crawl);
            float x = -_tickerOffset * scale;
            while (x < crawl.width)
            {
                for (int i = 0; i < _tickerItems.Count && x < crawl.width; i++)
                {
                    var it = _tickerItems[i];
                    if (x + it.width > 0f) DrawItem(it, x, barH, pad);
                    x += it.width;
                }
            }
            GUI.EndGroup();
        }

        DrawOnCameraCaption(rt, bar.yMax + PixelGUI.Px(3f), pad);
    }

    void DrawItem(TickerItem it, float x, float h, float pad)
    {
        bool onCamera = it.tf != null && it.tf == _watching;
        if (onCamera)
            PixelGUI.Fill(new Rect(x + pad * 0.5f, PixelGUI.Px(1f), it.width - pad, h - PixelGUI.Px(2f)),
                          _showingHit ? PixelGUI.Danger : PixelGUI.Info);
        float cx = x + pad * 2f;
        DrawText(new Rect(cx, 0f, it.wPos, h), it.pos, PixelGUI.Gold); cx += it.wPos + pad;
        DrawText(new Rect(cx, 0f, it.wNum, h), it.num, PixelGUI.TextDim); cx += it.wNum + pad;
        DrawText(new Rect(cx, 0f, it.wName, h), it.name, PixelGUI.Text); cx += it.wName + pad;
        DrawText(new Rect(cx, 0f, it.wGap, h), it.gap, onCamera ? PixelGUI.Text : PixelGUI.TextDim);
    }

    // Under the ticker, left: who the camera is on, and CONTACT while it is on a hit.
    void DrawOnCameraCaption(RacePositionTracker rt, float y, float pad)
    {
        if (_watching == null || rt == null) return;
        RacePositionTracker.Entry e = null;
        var order = rt.Order;
        for (int i = 0; i < order.Count; i++)
            if (order[i] != null && order[i].tf == _watching) { e = order[i]; break; }
        if (e == null) return;

        string who = "P" + e.position + "  #" + e.carNumber + "  " + DisplayName(e).ToUpperInvariant();
        float h = PixelGUI.SnapUp(_sLabel.CalcSize(PixelGUI.TempContent("P")).y + pad);
        float w = PixelGUI.SnapUp(_sLabel.CalcSize(PixelGUI.TempContent(who)).x + pad * 2f);
        var plate = new Rect(PixelGUI.Px(8f), y, w, h);
        PixelGUI.Fill(plate, new Color(PixelGUI.PlateDeep.r, PixelGUI.PlateDeep.g, PixelGUI.PlateDeep.b, 0.92f));
        DrawText(new Rect(plate.x + pad, y, w, h), who, PixelGUI.Text, _sLabel);

        // On a replay: a steady REPLAY plate after the name.
        if (Replaying)
        {
            string replay = WreckReplayPlayer.Instance.SlowMotion ? "REPLAY  SLOW MOTION" : "REPLAY";
            float rw = PixelGUI.SnapUp(_sLabel.CalcSize(PixelGUI.TempContent(replay)).x + pad * 2f);
            var replayRect = new Rect(plate.xMax, y, rw, h);
            PixelGUI.Fill(replayRect, PixelGUI.Gold);
            DrawText(new Rect(replayRect.x + pad, y, rw, h), replay, PixelGUI.Ink, _sLabel);
            plate.xMax = replayRect.xMax;
        }
        if (!_showingHit) return;

        const string tag = "CONTACT";
        float tw = PixelGUI.SnapUp(_sLabel.CalcSize(PixelGUI.TempContent(tag)).x + pad * 2f);
        // Blinks, like the HUD's caution flag.
        if (Mathf.Repeat(Time.unscaledTime, 0.6f) > 0.4f) return;
        var tagRect = new Rect(plate.xMax, y, tw, h);
        PixelGUI.Fill(tagRect, PixelGUI.Danger);
        DrawText(new Rect(tagRect.x + pad, y, tw, h), tag, PixelGUI.Text, _sLabel);
    }

    void RebuildTicker(RacePositionTracker rt)
    {
        _tickerItems.Clear();
        var order = rt != null ? rt.Order : null;
        if (order == null || order.Count == 0) { _stripWidthUi = 0f; return; }
        float scale = Mathf.Max(1, PixelGUI.Scale);
        float pad = PixelGUI.Px(4f);
        float lead = order[0] != null ? order[0].progress : 0f;
        float width = 0f;
        for (int i = 0; i < order.Count; i++)
        {
            var e = order[i];
            if (e == null || e.tf == null) continue;
            var it = new TickerItem
            {
                pos = e.position.ToString(),
                num = "#" + e.carNumber,
                name = Surname(DisplayName(e)).ToUpperInvariant(),
                gap = BroadcastShots.Gap(e.position, e.gapToLeaderSec,
                                         BroadcastShots.LapsDown(lead, e.progress, rt.TrackLength)),
                tf = e.tf,
            };
            it.wPos = Mathf.Ceil(_sData.CalcSize(PixelGUI.TempContent(it.pos)).x);
            it.wNum = Mathf.Ceil(_sData.CalcSize(PixelGUI.TempContent(it.num)).x);
            it.wName = Mathf.Ceil(_sData.CalcSize(PixelGUI.TempContent(it.name)).x);
            it.wGap = Mathf.Ceil(_sData.CalcSize(PixelGUI.TempContent(it.gap)).x);
            // Two pads each side of the entry, one between its four pieces.
            it.width = PixelGUI.SnapUp(it.wPos + it.wNum + it.wName + it.wGap + pad * 7f);
            width += it.width;
            _tickerItems.Add(it);
        }
        float newStrip = width / scale;
        // Keep the crawl where it was in the strip when the strip changes length (gaps tick over every rebuild).
        if (_stripWidthUi > 0f && newStrip > 0f) _tickerOffset = _tickerOffset % newStrip;
        _stripWidthUi = newStrip;
    }

    // The player's car is "You" in the tracker; on TV it has their name like everyone else.
    static string DisplayName(RacePositionTracker.Entry e)
    {
        if (e.isPlayer && e.tf != null)
        {
            var label = e.tf.GetComponent<DriverLabel>();
            if (label != null && !string.IsNullOrEmpty(label.driverName)) return label.driverName;
        }
        return string.IsNullOrEmpty(e.name) ? "?" : e.name;
    }

    static string Surname(string name)
    {
        name = name.Trim();
        int sp = name.LastIndexOf(' ');
        return sp >= 0 && sp < name.Length - 1 ? name.Substring(sp + 1) : name;
    }

    // LAP 12/200, from the leader. No race distance (or none known yet): LAP 12.
    static string LapText(RacePositionTracker rt)
    {
        int lap = 1;
        if (rt != null && rt.Order.Count > 0 && rt.Order[0] != null) lap = Mathf.Max(1, rt.Order[0].lap + 1);
        var director = RaceDirector.Instance;
        int total = director != null ? director.raceLaps : 0;
        if (!RaceStart.IsRunning) return total > 0 ? "LAP 0/" + total : "LAP 0";
        return total > 0 ? "LAP " + Mathf.Min(lap, total) + "/" + total : "LAP " + lap;
    }

    void EnsureStyles()
    {
        float scale = PixelGUI.Scale;
        if (_sData != null && _stylesForScale == scale && _sData.fontSize == PixelGUI.Data.fontSize) return;
        _sData = Flat(PixelGUI.Data);
        _sLabel = Flat(PixelGUI.Label);
        _stylesForScale = scale;
        _tickerItemsAge = float.PositiveInfinity;   // widths were measured at the old size
    }

    static GUIStyle Flat(GUIStyle from)
    {
        var s = new GUIStyle(from)
        {
            alignment = TextAnchor.MiddleLeft,
            clipping = TextClipping.Overflow,   // Clip drops a line that doesn't fit whole; the bar bounds it anyway
            wordWrap = false,
            padding = new RectOffset(0, 0, 0, 0),
            margin = new RectOffset(0, 0, 0, 0),
        };
        return s;
    }

    void DrawText(Rect r, string text, Color colour, GUIStyle style = null)
    {
        style ??= _sData;
        var prev = style.normal.textColor;
        style.normal.textColor = colour;
        GUI.Label(r, text, style);
        style.normal.textColor = prev;
    }

    // ---- The HUD button (uGUI, alongside the crew chief's headset) ----

    GameObject _buttonRoot;
    Canvas _canvas;
    CanvasScaler _scaler;
    Image _face, _icon;
    Vector2 _iconSize;
    float _lift = -1f;
    Image _replayFrame;            // the prompts' gold frame round the plate, while there is a replay to see
    const float ReplayFrameHz = 0.8f;
    bool _headsetOffered = true;   // the crew chief's headset is on this race's HUD, so its place in the row is kept
    bool _onTopRow;                // out of the corner: in the upright rows, or beside a landscape phone's rev counter
    Rect _topSlot;
    float _topScale;

    void BuildButton()
    {
        if (FindFirstObjectByType<UnityEngine.EventSystems.EventSystem>() == null)
        {
            var es = new GameObject("EventSystem");
            es.AddComponent<UnityEngine.EventSystems.EventSystem>();
            es.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
        }

        _canvas = PixelUI.CreateCanvas("BroadcastCanvas", 111);
        _scaler = _canvas.GetComponent<CanvasScaler>();
        if (_scaler != null) _scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
        FitCanvasToShortSide();

        var button = IronOvalUI.IconButton(_canvas.transform, "BroadcastButton", TvGlyph(), buttonSize);
        var shadow = (RectTransform)button.transform.parent;   // IconButton returns the face; its root is the shadow
        Corner(shadow, buttonCorner);
        button.onClick.AddListener(Toggle);
        // Never left selected by a click: the UI would press it again on the pad's A.
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        _buttonRoot = shadow.gameObject;
        _buttonRoot.SetActive(Available);
        _face = button.GetComponent<Image>();
        var glyph = button.transform.Find("Icon");
        _icon = glyph != null ? glyph.GetComponent<Image>() : null;
        if (_icon != null) _iconSize = _icon.rectTransform.sizeDelta;
        _replayFrame = GoldFrame(button.transform);
    }

    // The focused panel's frame (PixelGUI.Panel, IronOvalUI.Window) laid over the plate. Off until there is a replay.
    static Image GoldFrame(Transform face)
    {
        var go = new GameObject("ReplayFrame", typeof(RectTransform), typeof(Image));
        go.transform.SetParent(face, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;
        var img = go.GetComponent<Image>();
        img.sprite = IronOvalUI.Theme != null ? IronOvalUI.Theme.frameGold : null;
        img.type = Image.Type.Sliced;
        img.fillCenter = false;
        img.raycastTarget = false;
        img.enabled = false;
        return img;
    }

    // Lit whether or not the player is on the broadcast: it says what is on, not only that there is something to miss.
    void UpdateReplayFrame()
    {
        if (_replayFrame == null) return;
        bool on = _replayFrame.sprite != null && (Replaying || ReplayOnOffer() != null);
        if (_replayFrame.enabled != on) _replayFrame.enabled = on;
        if (!on) return;
        float t = 0.5f - 0.5f * Mathf.Cos(Time.unscaledTime * Mathf.PI * 2f * ReplayFrameHz);
        _replayFrame.color = new Color(1f, 1f, 1f, Mathf.Lerp(0.5f, 1f, t));
    }

    // Like the headset: on air the plate goes alarm red; off air it is the panel colour with the glyph dimmed.
    void UpdateButton()
    {
        if (_face != null) _face.color = _active ? PixelGUI.Danger : PixelGUI.PlateDeep;
        if (_icon != null) _icon.color = _active ? PixelGUI.Text : PixelGUI.TextDim;
    }

    // As CrewChiefController.KeepClearOfTouchPedals: on a phone held landscape, along the foot of the screen beside the
    // rev counter, left of the headset; held upright, in the bottom-left button row above the steering, right of the
    // headset (TouchLayout's upright rows); stood on top of the pedals on a screen with no room for either.
    void KeepClearOfTouchPedals()
    {
        if (_buttonRoot == null || _canvas == null) return;
        float scale = FitCanvasToShortSide();
        var root = (RectTransform)_buttonRoot.transform;

        bool upright = TouchDriveControls.Upright;
        if (IronOvalRaceHUD.LandscapeButtonRow(scale, buttonSize, out var row) || upright)
        {
            Rect slot;
            if (upright) slot = TouchDriveControls.UprightTv;
            else
            {
                float side = buttonSize * scale;
                if (_headsetOffered) row.Next(side, side);
                var at = row.Next(side, side);
                slot = new Rect(at.x, at.y, at.width, at.height);
                if (ButtonShown) IronOvalRaceHUD.MarkFootButton(IronOvalRaceHUD.FootButton.Tv, at);
            }
            if (_onTopRow && slot == _topSlot && scale == _topScale) return;
            _onTopRow = true;
            _topSlot = slot;
            _topScale = scale;
            _lift = -1f;

            root.anchorMin = root.anchorMax = new Vector2(0f, 1f);
            root.pivot = new Vector2(0f, 1f);
            root.anchoredPosition = new Vector2(slot.x / scale, -slot.y / scale);
            SizeButton(slot.width / scale);
            return;
        }

        float lift = Mathf.Ceil(TouchDriveControls.PedalsTopFromBottom / scale);
        if (!_onTopRow && lift == _lift) return;
        _onTopRow = false;
        _lift = lift;
        SizeButton(buttonSize);
        Corner(root, new Vector2(buttonCorner.x, buttonCorner.y + lift));
    }

    float FitCanvasToShortSide()
    {
        float scale = DriveOrientation.CanvasScale(Screen.width, Screen.height, PixelUITheme.ReferenceHeight, PixelGUI.HandheldDpi);
        if (_scaler != null && !Mathf.Approximately(_scaler.scaleFactor, scale)) _scaler.scaleFactor = scale;
        return scale;
    }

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
        if (_replayFrame != null && k > 0f) _replayFrame.pixelsPerUnitMultiplier = 1f / k;   // as thick for the button's size
    }

    // margin.x is stepped past the HUD's speed dial (IronOvalRaceHUD.DialCornerClearance).
    static void Corner(RectTransform rt, Vector2 margin)
    {
        rt.anchorMin = new Vector2(1f, 0f);
        rt.anchorMax = new Vector2(1f, 0f);
        rt.pivot = new Vector2(1f, 0f);
        rt.anchoredPosition = new Vector2(-(margin.x + IronOvalRaceHUD.DialCornerClearance), margin.y);
    }

    // A 16x16 television, drawn here rather than imported so the kit's icon set needs no new slot: white on clear,
    // tinted by the button like the headset glyph. Rows top to bottom.
    static readonly string[] TvRows =
    {
        "................",
        "...#.......#....",
        "....#.....#.....",
        ".....#...#......",
        "......#.#.......",
        ".##############.",
        ".#............#.",
        ".#.#######..#.#.",
        ".#.#######....#.",
        ".#.#######..#.#.",
        ".#.#######....#.",
        ".#.#######....#.",
        ".#............#.",
        ".##############.",
        "..##........##..",
        "................",
    };

    static Sprite _tvGlyph;

    static Sprite TvGlyph()
    {
        if (_tvGlyph != null) return _tvGlyph;
        const int n = 16;
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
            name = "BroadcastTvGlyph",
        };
        var px = new Color32[n * n];
        for (int row = 0; row < n; row++)
            for (int col = 0; col < n; col++)
                px[(n - 1 - row) * n + col] = TvRows[row][col] == '#' ? new Color32(255, 255, 255, 255) : new Color32(0, 0, 0, 0);
        tex.SetPixels32(px);
        tex.Apply();
        _tvGlyph = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), n);
        _tvGlyph.name = "BroadcastTvGlyph";
        return _tvGlyph;
    }
}
