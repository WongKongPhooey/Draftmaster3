using Draftmaster.Sim;
using UnityEngine;

// Services the human player's car when they stop in their pit box: a glowing rectangle marks the
// player's reserved box while they're in the pit lane, and the stop only begins once the car has
// stopped FULLY inside it. Hold still while the crew fit fresh tyres — the pair furthest from the paddock, then
// the other pair after they run round the car — and then straighten the bodywork, which takes longer the more of
// it is bent (PitBodyRepair). The tyres and fuel are the driver's as soon as they are in: driving off part-way through
// the bodywork takes the car out with the rest of its dents. Re-arms once the car leaves the pit. If the session gave the player no
// reserved box (PitLane.PlayerBox = -1, e.g. multiplayer), falls back to the old anywhere-in-the-lane
// behaviour.
public class PlayerPitService : MonoBehaviour
{
    // No GUILayout here: skip IMGUI's layout pass - half the OnGUI calls and the GUILayout garbage each frame (profiled 2026-12-17).
    void Awake() => useGUILayout = false;

    public TrackBuilder track;
    public PlayerVehicleController playerCar;
    [Tooltip("Shortest time (s) stationary on pit road before the stop completes. The car also waits for its crew to change all four tyres — one side, run round, the other side — so a stop runs to whichever is longer.")]
    public float serviceSeconds = 6f;
    [Tooltip("Longest (s) past serviceSeconds the stop waits for the crew to finish the tyres, so a crew that cannot finish never strands the player in the box.")]
    public float crewWaitSeconds = 6f;
    [Tooltip("Speed (m/s) below which the car counts as stopped for service.")]
    public float stopSpeedMps = 1.5f;
    [Tooltip("Tell the crew the player is coming once the car is this close (m) to their box, so the sign man is out with the board down before it arrives — the board is what marks the stop.")]
    public float signCallM = 35f;

    public bool repairDamage = true;
    public bool refuel = true;

    // A stop has just been completed on this car: tyres, bodywork and fuel done, car still sat in the box.
    // PitLaneStart offers the setup sheet here in practice and qualifying.
    public static event System.Action<PlayerVehicleController> Serviced;

    TireModel _tires;
    VehicleDamage _bodywork;
    FuelTank _fuel;
    PlayerPitBoxMarker _marker;
    PitCrewBox _activeCrew;
    float _timer;
    bool _serviced;
    bool _tyresOn;       // this visit's tyres and fuel are in; the rest of the stop is bodywork
    readonly PitBodyRepair _repair = new PitBodyRepair();
    bool _crewWorking;
    float _msgTimer;
    bool _showBoxHint;
    bool _beenInBox;     // the car has been fully inside its box since it last came onto pit road
    PitStopController _autoStop;   // the stop Auto is making in the player's car, or null
    VehicleDamage _autoBody;

    static PlayerPitService _current;
    void OnEnable() => _current = this;
    void OnDisable() { if (_current == this) _current = null; }

    // The crew are on this car, for a stop the player is making themselves.
    public static bool WorkingOn(PlayerVehicleController car) =>
        _current != null && car != null && _current.playerCar == car && _current._crewWorking;

    // The AI is taking this car over with the crew part-way through its stop: they are stood down here, and its own pit
    // brain carries the stop on (PitStopController.TakeOverOnPitRoad). `tyresOn`: this stop's tyres and fuel are already
    // in. False when there is no stop under way on it.
    public static bool HandOverStop(PlayerVehicleController car, out bool tyresOn)
    {
        tyresOn = false;
        if (!WorkingOn(car)) return false;
        var s = _current;
        tyresOn = s._tyresOn;
        s._repair.Stop();
        s.EndCrew(car.transform.position);
        s._timer = 0f;
        s._tyresOn = false;
        return true;
    }

    void Start()
    {
        if (track == null) track = FindFirstObjectByType<TrackBuilder>();
        _marker = PlayerPitBoxMarker.Ensure();
    }

    void Update()
    {
        FindAutoStop();
        if (playerCar == null) playerCar = FindPlayer();
        else FollowTheSwitch();
        if (playerCar == null || track == null) return;
        if (_tires == null) _tires = playerCar.GetComponent<TireModel>();
        if (_bodywork == null) _bodywork = playerCar.GetComponentInChildren<VehicleDamage>();
        if (_fuel == null) _fuel = playerCar.GetComponent<FuelTank>();

        bool onPit = OnPitLane(playerCar.transform.position);
        bool slow = playerCar.SpeedMps < stopSpeedMps;
        float wear = _tires != null ? 0.5f * (_tires.FrontWear + _tires.RearWear) : 0f;
        // Auto has brought the car in for a stop of its own (PitStopController): that brain calls the crew and
        // runs the stop, so this one stays out of it rather than servicing the car a second time.
        var aiStop = playerCar.GetComponent<PitStopController>();
        bool aiStopping = aiStop != null && aiStop.RunningServiceStop;
        // Towed in: the car is the tow crew's until its hold is served and their repair is done.
        bool needs = !aiStopping && !PitCrewRepair.HasCar(playerCar) && (_repair.Running || wear > 0.05f
                     || (repairDamage && _bodywork != null && _bodywork.DamageLevel > 0.05f)
                     || (refuel && _fuel != null && _fuel.Fraction < 0.999f));

        // Glowing box marker: shown while the player drives the pit lane. The stop only arms once the
        // car is stopped fully inside it. No reserved box this session → the whole lane counts.
        if (_marker != null)
        {
            _marker.UpdateFor(track);
            // Only while there is a session to pit out of. Between sessions the player's car is parked in
            // its box, which lit the glow permanently and read as an invitation to get in it.
            // The box's objective marker counts down from the car, and only while somebody is driving it: a car
            // parked in its box with the player walking about must not take the marker slot off their objective.
            _marker.SetVisible(onPit && RaceWeekend.SessionLive,
                               PlayerVehicleController.IsHuman(playerCar) ? playerCar.transform : null);
        }
        bool hasBox = _marker != null && _marker.IsBuilt;
        // Strict: when the pit-box system is live, ONLY the player's own box services them — stopping in
        // another car's box does nothing. The lane-wide fallback exists solely for sessions that have no
        // pit boxes at all (PitLane never configured, e.g. legacy/multiplayer scenes).
        bool inBox = hasBox ? _marker.CarFullyInside(playerCar.transform, CarHalfExtents())
                            : !PitLane.Configured;
        // The hint is for a car coming in to stop, so not once it has sat in its box this visit — rolling out
        // of it at the start of a session, or after a stop, is leaving, not missing the box — and not while
        // pit road is closed (pre-green, the pace lap), when there is no stop to make.
        if (!onPit) _beenInBox = false;
        else if (inBox) _beenInBox = true;
        _showBoxHint = hasBox && onPit && slow && needs && !inBox && !_serviced && !_beenInBox && RaceStart.IsRunning;

        // Coming down the lane with a stop to make: call the crew so their sign man is out and the board is
        // down over the box before the car gets there. Only ever the player's OWN box — a sign man waving at
        // every box driven past would be worse than none. SignalApproach ignores the repeats.
        if (hasBox && onPit && needs && !_serviced && RaceStart.IsRunning)
        {
            var crew = PitCrewRegistry.ForBox(PitLane.PlayerBox);
            if (crew != null &&
                (crew.transform.position - playerCar.transform.position).sqrMagnitude < signCallM * signCallM)
                crew.SignalApproach(playerCar.transform);
        }

        if (onPit && inBox && slow && needs && !_serviced && RaceStart.IsRunning)
        {
            if (!_crewWorking)
            {
                // The car is in its own box, so use its own crew; Nearest is the no-reserved-box fallback.
                _activeCrew = hasBox ? PitCrewRegistry.ForBox(PitLane.PlayerBox) : null;
                if (_activeCrew == null) _activeCrew = PitCrewRegistry.Nearest(playerCar.transform.position);
                _activeCrew?.BeginService(playerCar.transform);
                var hist = playerCar.GetComponent<PitHistory>();
                if (hist == null) hist = playerCar.gameObject.AddComponent<PitHistory>();
                hist.Record(RacePositionTracker.Instance != null ? RacePositionTracker.Instance.LapOf(playerCar.transform) : 0);
                _crewWorking = true;
            }
            _timer += Time.deltaTime;
            // Done once the floor has passed AND the crew have both sides on — the car waits for the left-hand
            // pair rather than leaving the crew running round to a car that has gone.
            if (!_tyresOn && PitCrewBox.StopComplete(_activeCrew, _timer, serviceSeconds, crewWaitSeconds))
            {
                playerCar.PitResetTyres();
                if (refuel && _fuel != null) _fuel.FillFull();
                _tyresOn = true;
            }
            if (_tyresOn && (!repairDamage || _repair.Step(_bodywork, _activeCrew, playerCar.transform, Time.deltaTime)))
            {
                _serviced = true;
                _msgTimer = 3f;
                EndCrew(playerCar.transform.position);
                Serviced?.Invoke(playerCar);
            }
        }
        else
        {
            _timer = 0f;
            _repair.Stop();
            if (_crewWorking) EndCrew(playerCar.transform.position);
            if (!onPit) _serviced = _tyresOn = false; // re-arm after leaving the pit
        }

        if (_msgTimer > 0f) _msgTimer -= Time.deltaTime;
    }

    // Auto (or the pit wall) has the car in its box: its own brain runs that stop, and all this does is say how it is
    // going (OnGUI).
    void FindAutoStop()
    {
        var drive = DriveModeController.Current;
        var car = drive != null ? drive.PlayerCar : null;
        if (car == null && playerCar != null) car = playerCar.gameObject;
        var stop = car != null ? car.GetComponent<PitStopController>() : null;
        if (stop != null && !stop.InServiceStop) stop = null;
        if (stop == _autoStop) return;
        _autoStop = stop;
        _autoBody = stop != null ? stop.GetComponentInChildren<VehicleDamage>() : null;
    }

    // Into a team-mate's car (TeamSwitchController): the stops made by hand are that car's now, in its box. A stop under
    // way on the one left has been handed on already (HandOverStop). Left on the player's own car, a team car driven
    // into its box by hand got nothing (Josh, 2026-12-31).
    void FollowTheSwitch()
    {
        var drive = DriveModeController.Current;
        if (drive == null || drive.PlayerCar == null || drive.PlayerCar == playerCar.gameObject) return;
        var car = drive.PlayerCar.GetComponent<PlayerVehicleController>();
        if (car == null) return;
        _repair.Stop();
        if (_crewWorking) EndCrew(playerCar.transform.position);
        playerCar = car;
        _tires = null;
        _bodywork = null;
        _fuel = null;
        _timer = _msgTimer = 0f;
        _serviced = _tyresOn = _beenInBox = false;
    }

    void EndCrew(Vector3 worldPos)
    {
        if (_activeCrew == null) _activeCrew = PitCrewRegistry.Nearest(worldPos);
        _activeCrew?.EndService();
        _activeCrew = null;
        _crewWorking = false;
    }

    // Car footprint for the fully-inside-the-box test (VehicleCollision convention: x = half-width,
    // y = half-length).
    Vector2 CarHalfExtents()
    {
        var vc = playerCar != null ? playerCar.GetComponent<VehicleCollision>() : null;
        return vc != null ? vc.halfExtents : new Vector2(1.25f, 2.5f);
    }

    // On the pit ribbon or the box lane, and NOT on the racing surface. A plain distance from the pit centreline
    // also took in the track running alongside pit road and the entry/exit blends, so the box lit up and its
    // YOUR BOX marker came on with the car still out on track.
    bool OnPitLane(Vector3 worldPos) => PitRoad.IsUnder(track, worldPos);

    // Registry read, not a scene search. This is asked every frame until it answers, and it answers with
    // nothing for the whole time the player is walking around the paddock.
    PlayerVehicleController FindPlayer() => PlayerVehicleController.Human;

    void OnGUI()
    {
        // Pit-stop callouts, centred over the car: a framed strip rather than floating text, so a message
        // that lands over a light piece of pit lane is still readable.
        if (_autoStop != null)
            DrawAutoStop();
        else if (_timer > 0f && !_serviced && _repair.Running)
            RepairReadout.Working(RepairReadout.Y, _repair);
        else if (_timer > 0f && !_serviced && !_tyresOn && repairDamage && RepairReadout.WorthSaying(_bodywork))
            RepairReadout.ToCome(RepairReadout.Y, PittingText(), _bodywork.DamageLevel);
        else if (_timer > 0f && !_serviced)
            Callout(PittingText(), PixelGUI.Gold, 1f);
        else if (_msgTimer > 0f)
            Callout("Fresh Tyres", PixelGUI.Confirm, Mathf.Clamp01(_msgTimer));
        else if (_showBoxHint)
            Callout("Stop fully inside your pit box", PixelGUI.Gold, 1f);
    }

    // A damaged car in its box with Auto at the wheel: what is wrong with it and how long it will be there, the same as
    // for a driver who brought it in themselves. A stop with nothing to repair is over in seconds and says nothing.
    void DrawAutoStop()
    {
        if (RacePauseMenu.IsPaused || PhoneUI.IsOpen || BroadcastController.IsBroadcasting) return;
        float y = RepairReadout.Y;
        // The fuel man's own callout has the strip above it; the chief's consoles are in the middle of the screen.
        if (PitFuelMan.Current != null) y = Mathf.Max(y, CalloutY + PixelGUI.Px(CalloutH + 4f));
        else if (CrewChiefController.IsCrewChief) y = PixelGUI.Px(40f);

        var job = PitBodyRepair.On(_autoStop.transform);
        if (job != null)
            RepairReadout.Working(y, job);
        else if (_autoStop.FittingTyres && _autoStop.repairDamage && RepairReadout.WorthSaying(_autoBody))
            RepairReadout.ToCome(y, _autoStop.Crew != null && _autoStop.Crew.WorkingLeftSide ? "PITTING…  Left side tyres"
                                                                                             : "PITTING…  Right side tyres",
                                 _autoBody.DamageLevel);
    }

    // Which side the crew are on while they have tyres to fit; the stop's own countdown once they are done (or with no
    // crew to watch). The bodywork after that has its own readout (RepairReadout).
    string PittingText()
    {
        if (_activeCrew != null && _activeCrew.IsServicing && !_activeCrew.TyresDone && _timer < serviceSeconds + crewWaitSeconds)
            return _activeCrew.WorkingLeftSide ? "PITTING…  Left side tyres" : "PITTING…  Right side tyres";
        return $"PITTING…  {Mathf.Max(0f, serviceSeconds - _timer):0.0}s";
    }

    const float CalloutH = 26f;
    static float CalloutY => Mathf.Round(Screen.height * 0.28f);

    static void Callout(string text, Color colour, float alpha)
    {
        float w = PixelGUI.Px(240f), h = PixelGUI.Px(CalloutH);
        float x = Mathf.Round((Screen.width - w) * 0.5f);
        float y = CalloutY;

        var prevGui = GUI.color;
        GUI.color = new Color(1f, 1f, 1f, alpha);
        PixelGUI.Panel(new Rect(x, y, w, h));

        var style = PixelGUI.Heading;
        var prevAlign = style.alignment;
        var prevColour = style.normal.textColor;
        style.alignment = TextAnchor.MiddleCenter;
        style.normal.textColor = new Color(colour.r, colour.g, colour.b, alpha);
        GUI.Label(new Rect(x, y, w, h), text, style);
        style.alignment = prevAlign;
        style.normal.textColor = prevColour;
        GUI.color = prevGui;
    }
}
