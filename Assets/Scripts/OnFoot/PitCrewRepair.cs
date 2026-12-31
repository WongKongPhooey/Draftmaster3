using UnityEngine;

// The crew straightening a wrecked car in its box, over seconds rather than in a frame.
//
// A pit stop straightens a car too (PitBodyRepair), but quickly, and the driver never gets out: four tyres, a fuel can
// and twenty seconds at most with a hammer. This is the other thing that happens to a damaged car — it gets
// dragged in, the driver climbs out, and the crew stand round it beating the panels back out — five
// seconds for a scuffed wing, half a minute for a car that has been destroyed. Being able to watch that
// happen is the point: the dents come out a little every frame (VehicleDamage.Repair), not all at once. A tow that returned a straight car would make putting
// it in the wall free, and the player would take the wall over the lap time every time.
//
// Before any of that, in a race, the car is impounded (impoundSeconds, a minute and a half by default): the crew stay on
// the wall and the driver cannot get back in, with a countdown on screen. Only then does the repair start.
// Practice and qualifying run against a session clock instead, so there the hold is not served standing in the
// box: the same time comes straight off the session clock (PracticeDirector.SpendSessionTime) and the crew go
// to work at once.
//
// A blown engine is a destroyed car, however straight the bodywork: the crew take as long over it as over 100%
// damage, and the driver cannot get back in until the new one is in.
//
// Self-installing: PitLaneStart.TowToPits calls Begin(car) and this attaches itself. Nothing to wire.
public class PitCrewRepair : MonoBehaviour
{
    [Tooltip("Seconds the crew take on the lightest damage worth a repair. Even a scuff gets the crew out " +
             "round the car for long enough to be seen doing it.")]
    public float minRepairSeconds = 5f;

    [Tooltip("Seconds the crew take to bring a completely destroyed car (damage 1) back to straight. In " +
             "between, the wait scales with how hard the car was hit (RepairSeconds).")]
    public float maxRepairSeconds = 30f;

    [Tooltip("Damage level at or below which the car counts as repaired and the crew stand down.")]
    public float doneBelow = 0.02f;

    [Tooltip("Stop work while the player is sat in the car. Nobody welds around a driver, and a car being " +
             "repaired while it is being driven would repair itself on the way down the back straight.")]
    public bool pauseWhileDriven = true;

    [Tooltip("Seconds a towed car is held in its box before the crew start on it and before the driver can " +
             "get back in (StrandedTowRule.ImpoundLeft). The repair itself runs after this.")]
    public float impoundSeconds = Draftmaster.Sim.StrandedTowRule.DefaultImpoundSeconds;

    PlayerVehicleController _car;

    // When the tow landed, for the impound hold. -1 = not held.
    float _towedAt = -1f;
    VehicleDamage _bodywork;

    // The blown engine still to be replaced, as damage: 1 when the crew start on it, 0 with no engine to change.
    float _engine;

    // Everything the crew have left to put right, 0-1.
    float DamageLeft => Mathf.Max(_engine, _bodywork != null ? _bodywork.DamageLevel : 0f);

    // How long this job takes, fixed when it starts (RepairSeconds of the damage then).
    float _jobSeconds;

    // Set when the driver never got out (no on-foot body): the car is held parked with its controls off
    // while the crew work, and handed back to the driver the moment they are done.
    bool _handBackWhenDone;

    // Set when the player has gone to a team-mate's car (LeaveWithCrew): the car serves the rest of its hold and repair
    // all the same, and goes to whoever this gives it to - the AI - instead of back to the driver.
    System.Action<GameObject> _leftTo;

    // How bad it was when they started, so the readout can say how far through they are rather than just
    // how bad it still is.
    float _startedAt;

    // The box crew stood round the car while the work runs, so the repair is something you can see
    // happening rather than a number going down. Null while they are on the wall.
    PitCrewBox _crew;

    // The last car towed in. There can be two on the go: one the player left with the crew, and the team-mate's car
    // they then wrecked as well.
    public static PitCrewRepair Active { get; private set; }

    bool _onJob;   // from the tow until Finish

    static PitCrewRepair JobOn(PlayerVehicleController car)
    {
        var job = car != null ? car.GetComponent<PitCrewRepair>() : null;
        return job != null && job._onJob ? job : null;
    }

    // Towed in and not finished with, whether or not the driver has got back in it.
    public static bool OnJob(PlayerVehicleController car) => JobOn(car) != null;

    // Fraction of the job done, 0 to 1. -1 when no crew are working on anything.
    public static float Progress01
    {
        get
        {
            var r = Active;
            if (r == null || r._startedAt <= 0f) return -1f;
            return Mathf.Clamp01(1f - r.DamageLeft / r._startedAt);
        }
    }

    // Seconds of impound left on the car the crew are on; 0 when nothing is held.
    public static float ImpoundLeft => Active != null ? Active.ImpoundRemaining : 0f;

    float ImpoundRemaining => Draftmaster.Sim.StrandedTowRule.ImpoundLeft(_towedAt, Time.time, impoundSeconds);

    // True while this car is held after a tow, or has no engine in it: the driver may not get back in it yet.
    public static bool Impounds(PlayerVehicleController car)
    {
        var job = JobOn(car);
        return job != null && (job.ImpoundRemaining > 0f || job._engine > 0f);
    }

    // The tow crew have this car, held or being repaired: an ordinary pit stop keeps off it (PlayerPitService). It is
    // stopped in its own box with the race running, which is all a stop looks for, and the car was straightened with
    // new tyres while the hold was still counting down.
    public static bool HasCar(PlayerVehicleController car)
    {
        var job = JobOn(car);
        return job != null && Draftmaster.Sim.StrandedTowRule.CrewHaveCar(true, job.ImpoundRemaining, car.enabled);
    }

    // Put a crew on this car. Calling it again on a car already being worked on restarts the estimate
    // against whatever the damage is now, which is what a second trip into the wall should do.
    //
    // handBackWhenDone: the driver is still sat in the car (a single race has no on-foot body). Pass the car
    // with its controls OFF; it is pinned in the box while the crew work and its controls come back on when
    // they finish. Without it the controls were switched straight back on, which is "being driven", so the
    // crew never came out and the car never straightened.
    //
    // A tow is the only caller, and every call starts the impound hold again: a second trip into the wall
    // serves a second sentence.
    public static PitCrewRepair Begin(PlayerVehicleController car, bool handBackWhenDone = false)
    {
        if (car == null) return null;

        var repair = car.GetComponent<PitCrewRepair>();
        if (repair == null) repair = car.gameObject.AddComponent<PitCrewRepair>();

        repair._car = car;
        // A blown engine is changed by the end of the job (Finish); a cooked one has cooled down by now.
        repair._engine = car.EngineBlown ? 1f : 0f;
        if (!car.EngineBlown) car.RepairEngine();
        repair._bodywork = car.GetComponentInChildren<VehicleDamage>();
        repair._startedAt = repair.DamageLeft;
        repair._jobSeconds = RepairSeconds(repair._startedAt, repair.minRepairSeconds, repair.maxRepairSeconds);
        repair._handBackWhenDone = handBackWhenDone;
        repair._leftTo = null;
        repair._towedAt = Time.time;
        // Practice and qualifying: the hold comes off the session clock rather than being waited out in the box,
        // said for a few seconds in the strip the hold's countdown uses.
        if (RaceWeekend.IsPracticeLike || PracticeDirector.TimedSessionRunning)
        {
            repair._towedAt = -1f;
            float lost = PracticeDirector.SpendSessionTime(repair.impoundSeconds);
            if (lost >= 1f)
            {
                int s = Mathf.RoundToInt(lost);
                TowClockNotice.Show($"Towed in - {s / 60}:{s % 60:00} off the session clock");
            }
        }
        if (handBackWhenDone) ParkedCarPin.Hold(car);
        repair.enabled = repair._onJob = true;
        // Already out round it from an earlier tow: re-measure, because the car may have landed elsewhere.
        if (repair._crew != null && !repair._crew.BeginRepair(car.transform)) repair._crew = null;
        Active = repair;
        return repair;
    }

    // The player is leaving this car, towed in and still with the crew, for a team-mate's (TeamSwitchController). It stays
    // where it is until they are done with it, then `whenDone` takes it. Handed to the AI there and then, it was driven
    // straight out of its box, with the hold not served and the damage not repaired.
    public static void LeaveWithCrew(PlayerVehicleController car, System.Action<GameObject> whenDone)
    {
        if (!HasCar(car)) return;
        JobOn(car)._leftTo = whenDone;
        ParkedCarPin.Hold(car);
    }

    // How long the crew take over a car this badly damaged (DamageLevel, 0-1): minSeconds for the lightest
    // knock, maxSeconds for a destroyed car, straight-line in between.
    public static float RepairSeconds(float damage01, float minSeconds, float maxSeconds)
    {
        float lo = Mathf.Max(0f, minSeconds);
        return Mathf.Lerp(lo, Mathf.Max(lo, maxSeconds), Mathf.Clamp01(damage01));
    }

    void OnDestroy() { if (Active == this) Active = null; StandCrewDown(); }

    void OnDisable() => StandCrewDown();

    void Update()
    {
        // Impounded: nobody touches the car and (PitLaneStart) nobody gets in it until the hold is served.
        // Checked before anything that could Finish, so even an undamaged car is held the full time.
        if (ImpoundRemaining > 0f) { StandCrewDown(); return; }

        if (DamageLeft <= doneBelow) { Finish(); return; }

        // The driver is back in it. Work stops until they are out again — which also means a driver who
        // climbs in early and goes back out is taking a bent car with them, exactly as they should.
        if (pauseWhileDriven && _car != null && _car.enabled && !_handBackWhenDone) { StandCrewDown(); return; }

        CallCrewOut();

        // A fixed fraction of what is LEFT each second would approach straight without ever arriving, so
        // the rate is set against the damage the crew started with. That makes the wait proportional to
        // how hard the car was hit, which is the honest version of this.
        float perSecond = Mathf.Max(0.0001f, _startedAt) / Mathf.Max(1f, _jobSeconds);
        float share = Mathf.Clamp01(perSecond * Time.deltaTime / Mathf.Max(0.0001f, DamageLeft));
        if (_bodywork != null) _bodywork.Repair(share);
        _engine -= _engine * share;
    }

    // Seconds of the crew's work left, at the steady rate they go at (Update).
    float SecondsLeft => _startedAt > 0f ? _jobSeconds * Mathf.Clamp01(DamageLeft / _startedAt) : 0f;

    // The hold's countdown, top centre, so the wait reads as a rule rather than a car that will not start - with how
    // bad the car is and how long the crew will want after it. Then the crew's progress while they work.
    void OnGUI()
    {
        if (Event.current.type != EventType.Repaint) return;
        if (Active != this || RacePauseMenu.IsPaused || PhoneUI.IsOpen) return;
        if (_leftTo != null) return;          // the player is in another car: this one's wait is not theirs
        if (TowClockNotice.Showing) return;   // the session-clock notice has the strip for its few seconds

        bool damaged = _startedAt > doneBelow;
        float left = ImpoundRemaining;
        if (left > 0f)
        {
            int s = Mathf.CeilToInt(left);
            string text = $"Towed in - car held for {s / 60}:{s % 60:00}";
            if (damaged) RepairReadout.ToCome(RepairReadout.Y, text, DamageLeft, SecondsLeft);
            else DrawStrip(text);
        }
        // Not while the driver is back in it: the work has stopped (Update).
        else if (damaged && !(pauseWhileDriven && _car != null && _car.enabled && !_handBackWhenDone))
            RepairReadout.Working(RepairReadout.Y, Progress01, DamageLeft, SecondsLeft);
    }

    // One line top centre on a deep plate: the hold on an undamaged car, the session-clock notice.
    static void DrawStrip(string text)
    {
        var style = PixelGUI.Label;
        var size = style.CalcSize(PixelGUI.TempContent(text));
        float pad = PixelGUI.Px(6f);
        var r = new Rect(Mathf.Round((Screen.width - size.x) * 0.5f), PixelGUI.Px(40f), size.x, size.y);
        PixelGUI.Fill(new Rect(r.x - pad, r.y - pad * 0.5f, r.width + pad * 2f, r.height + pad), PixelGUI.PlateDeep);
        GUI.Label(r, text, style);
    }

    // What a practice or qualifying tow cost, up for a few seconds. Its own object rather than the repair's
    // OnGUI: an undamaged car finishes its repair (and switches the component off) the frame after the tow.
    sealed class TowClockNotice : MonoBehaviour
    {
        const float Seconds = 4f;
        static TowClockNotice _instance;
        string _text;
        float _until;

        public static bool Showing => _instance != null && Time.time < _instance._until;

        public static void Show(string text)
        {
            if (_instance == null) _instance = new GameObject("TowClockNotice").AddComponent<TowClockNotice>();
            _instance._text = text;
            _instance._until = Time.time + Seconds;
        }

        void OnGUI()
        {
            if (Event.current.type != EventType.Repaint || Time.time >= _until) return;
            if (RacePauseMenu.IsPaused || PhoneUI.IsOpen) return;
            DrawStrip(_text);
        }

        void OnDestroy() { if (_instance == this) _instance = null; }
    }

    void Finish()
    {
        if (_bodywork != null) _bodywork.RepairFull();
        if (_engine > 0f && _car != null) _car.RepairEngine();
        _engine = 0f;
        _towedAt = -1f;
        if (Active == this) Active = null;
        _onJob = false;
        StandCrewDown();
        enabled = false;
        // The driver who never got out gets the controls back (which also lifts the box pin), on fresh tyres and a full
        // tank: on Auto the car leaves at once, with no time for a stop of its own. A driver who did get out leaves the
        // car in its box, and the ordinary stop sees to those. A car the player has left goes to the AI the same way.
        var leftTo = _leftTo;
        _leftTo = null;
        if ((_handBackWhenDone || leftTo != null) && _car != null)
        {
            _car.PitResetTyres();
            var fuel = _car.GetComponent<FuelTank>();
            if (fuel != null) fuel.FillFull();
            if (leftTo != null) leftTo(_car.gameObject);
            else _car.enabled = true;
        }
        _handBackWhenDone = false;
    }

    // The car's own box crew, or whichever is nearest when the session has none.
    void CallCrewOut()
    {
        if (_crew != null && _crew.IsRepairing) return;
        if (_car == null) return;
        int box = PitLane.Configured ? PitLane.BoxOf(_car.gameObject) : -1;
        var crew = box >= 0 ? PitCrewRegistry.ForBox(box) : null;
        if (crew == null) crew = PitCrewRegistry.Nearest(_car.transform.position);
        // A box mid-stop says no; ask again next frame rather than pull its men off somebody else's car.
        if (crew != null && crew.BeginRepair(_car.transform)) _crew = crew;
    }

    void StandCrewDown()
    {
        if (_crew != null) _crew.EndRepair();
        _crew = null;
    }
}
