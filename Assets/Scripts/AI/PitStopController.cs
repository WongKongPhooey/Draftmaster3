using System.Collections.Generic;
using Draftmaster.Sim;
using UnityEngine;

// AI pit strategy: once the tyres are worn past a threshold, the car peels into the pit lane at the entry node,
// drives to its box, holds for a service stop (fresh tyres, then as long as the bodywork takes - PitBodyRepair), then rejoins. The racing brain
// is parked while on pit road so it doesn't try to race down the lane. Under a full-course caution pit road is open
// for one pass only (FullCourseCaution.PitRoadOpen) - the field's one chance to stop - and a damaged car comes in then
// for repairs (cautionRepairDamage). Around a caution (Draftmaster.Sim.CautionPitGate): a car stops once under it and
// not again until after the restart, and once the green is signalled nobody pits until over the restart line - except a
// damaged car, which always pits before it takes the restart (MustPitBeforeRestart).
//
// The player's car carries one while Auto drives it (DriveModeController.EnsureAutoPitBrain): the stops are the
// player's to call (driverCallsStops) - it comes in when they book a stop on the PIT button, and unasked only once the
// engine has quit: the tank run completely dry, or the engine blown (EngineDead; the stop changes a blown engine) - and
// stops in the player's box. Nobody comes in on the last lap (LastLapOfRace). A booked stop can be called off until
// the car turns in at the pit entry (CancelStop). Handing the car back mid-stop calls ReleaseForHuman.
//
// When the race is over (RaceDirector.TookChequer) the car runs its cool-down lap, then comes in the same way
// and parks in its box for good — no service, no rejoin.
[RequireComponent(typeof(SplineDriver))]
public class PitStopController : MonoBehaviour
{
    [Tooltip("Pit when average tyre wear exceeds this (0..1). A small random spread is added per car so the field doesn't all stop together.")]
    [Range(0.2f, 0.95f)] public float wearThreshold = 0.6f;
    [Tooltip("Shortest time (s) stationary in the box being serviced. The car also waits for its crew to change all four tyres — the pair furthest from the paddock, then the other pair after they run round the car — so a stop runs to whichever is longer.")]
    public float serviceSeconds = 6f;
    // How long the last car to be serviced was stopped in its box: what the crew chief quotes for a stop. 0 = none yet.
    public static float LastStopSeconds { get; private set; }
    [Tooltip("Longest (s) past serviceSeconds the car waits for the crew to finish the tyres, so a crew that cannot finish never keeps the car in the box for good.")]
    public float crewWaitSeconds = 6f;
    [Tooltip("Where the service box sits along the pit lane (0..1).")]
    [Range(0.1f, 0.9f)] public float serviceFrac = 0.5f;
    [Tooltip("Commit to the pit lane when within this distance (m) of the pit-entry node.")]
    public float pitEntryWindow = 25f;
    [Tooltip("Braking rate (m/s^2) for the run-in to pit road: the car is capped at the speed it can still slow to the pit limit from by the entry node.")]
    public float pitApproachDecel = 7f;
    [Tooltip("How far (m) before the entry node the car starts drifting across to the pit lane's side of the track.")]
    public float pitApproachLeadM = 200f;
    [Tooltip("Gentlest path angle (deg) the car takes between the pit-lane centerline (the driving line) and the wall-side box lane, in to its box and back out. Cars drive the centerline and only cut across at their own box, so a car being serviced never blocks the lane. The move is an S-curve over the distance the car rolls (Draftmaster.Sim.PitBoxPath), as the formation pull-out is, so the body points the same way at any speed and squares up on the strip and on the line; it is tightened past this angle only as far as clearing the cars in the neighbouring boxes needs.")]
    [Range(2f, 30f)] public float boxPathAngleDeg = 12f;
    [Tooltip("Shortest run (m) over which the car moves between the centerline and the box lane, for a ladder packed too tight to fit the curve between the cars either side.")]
    public float boxPathMinLength = 8f;
    [Tooltip("Margin (m) on top of a car's width that the car must be across from the car in the next box while it is alongside it, going in and coming out.")]
    public float boxPathClearance = 0.5f;
    [Tooltip("Shortest run (m) over which a car leaving its box gets back across to its lane - shorter than boxPathMinLength, so a car can turn out sharply round a car stopped close in front of it (the player, who parks wherever they stop) instead of meeting its tail and waiting there.")]
    public float exitPathMinLength = 5f;
    [Tooltip("Margin (m) a car's flank keeps inside the edge of the paving as it pulls out of its box - the box strip ends (tapering back into pit road) a few metres past the last boxes (TrackBuilder.FitPullOutToPaving).")]
    public float pullOutPavingMargin = 0.4f;
    [Tooltip("Leaving the box, be across past the car parked ahead (boxPathClearance) this far (m) before the nose reaches its tail - a margin for a car that lags its path, and for a car stopped short of its box.")]
    public float exitClearAheadM = 1f;
    [Tooltip("Dynamic car leaving its box with a car stopped close in front of it: light up the rear tyres and slide the tail round until the car points out past it, then drive out at that angle (Draftmaster.Sim.PitSpinOut). Off = it turns out on grip alone, and waits behind a car it cannot get round.")]
    public bool exitWheelspin = true;
    [Tooltip("...turned at least this far (deg from pit road), and only as much further as getting past the car in front takes...")]
    public float exitSpinMinDeg = 30f;
    [Tooltip("...up to this.")]
    public float exitSpinMaxDeg = 60f;
    [Tooltip("...at up to this rate (deg/s).")]
    public float exitSpinYawDeg = 130f;
    [Tooltip("...leaving this much room (m) to the car in front.")]
    public float exitSpinClearanceM = 0.4f;
    [Tooltip("Dynamic car leaving its box: once it is pointing out at its exit angle it is hard on the throttle, and straightens up onto its lane as it accelerates, on up to this much sideways grip (m/s^2)...")]
    public float exitLateralAccel = 8f;
    [Tooltip("...aimed this many seconds down its lane (never less than 6 m).")]
    public float exitAimSeconds = 0.6f;
    [Tooltip("Braking rate (m/s^2) used to size the approach to the box. The car is capped at the speed it can still stop from, so it arrives AT its own box instead of sailing through it into the next car's.")]
    public float boxApproachDecel = 5f;
    [Tooltip("Speed (mph) the car keeps creeping at over the last few metres into the box.")]
    public float boxCrawlMph = 5f;
    [Tooltip("Dynamic car (driven by the physics, as the race field and the player's car on Auto are): this far (m) from its box it moves from the box-side lane up to the edge of the box strip - a car's width and boxApproachEdgeClearance off the cars parked there - so the cut into the box is short enough to steer.")]
    public float boxApproachEdgeM = 45f;
    [Tooltip("Dynamic car: room (m) between its side and a car parked square in its box, running up the strip's edge. More than boxPathClearance: a dynamic car parks nose-in a few degrees, its tail out towards the lane.")]
    public float boxApproachEdgeClearance = 1.2f;
    [Tooltip("Dynamic car: tightest bend (m radius) in the S-curve into its box. The curve is lengthened to keep to it - a Cup car's full-lock circle is about 5.3 m, and it has to get there from a lane's worth of lag.")]
    public float boxCutTurnRadius = 8f;
    [Tooltip("Dynamic car: sideways grip (m/s^2) the cut into the box is driven at; with boxCutTurnRadius it sets the speed of the cut (about 13 mph).")]
    public float boxCutLateralAccel = 4f;
    [Tooltip("Dynamic car: the cut into the box is finished this far (m) short of the stop line; negative = past it, so the car stops just before the curve is done, a few degrees nose-in. Finished early, the car followed the curve in while still alongside the car parked in the box before its own, and touched it.")]
    public float boxCutEndMargin = -1f;
    [Tooltip("Tell the crew the car is coming this far (m) up the lane from the box, so their sign man is out with the board down before it arrives — the board is what marks the stop.")]
    public float signCallM = 35f;
    [Tooltip("After service, hold in the box while another moving pit-lane car is within this many metres behind the box — pull out into a gap, not into traffic. On a two-lane pit road this is the shortest gap behind, per lane (exitYieldSeconds can make it longer).")]
    public float exitYieldBehindM = 14f;
    [Tooltip("Two-lane pit road: a moving car behind in a lane counts as in that lane's way if it would reach the box within this many seconds at its speed (never less than exitYieldBehindM). The car pulls out into the far lane if that is clear, the box-side lane if only the far one is taken, and waits in the box while both are.")]
    public float exitYieldSeconds = 2f;
    [Tooltip("Pit-lane ACC: stop this far (m, centre to centre, measured off the cars themselves) behind a stationary car in the lane ahead.")]
    public float pitFollowStopGap = 6f;
    [Tooltip("Pit-lane ACC: braking (m/s^2) a car following another down pit road is held to: it is never faster than it can still slow to the car ahead's speed from by pitFollowStopGap. A linear gap-to-speed rule here was far too late at pit speed, and with the whole field coming in to park after the race cars ran into the ones braking for their boxes.")]
    public float pitFollowDecel = 3.5f;
    [Tooltip("Pit-lane ACC: how far ahead (m) a car in my lane still paces me.")]
    public float pitFollowHorizonM = 60f;
    [Tooltip("Pit-lane ACC, the safety bound on top of pitFollowDecel: the car ahead may stop at this rate (m/s^2) at any moment, and I must still stop pitFollowStopGap behind it braking as hard myself after pitFollowReactionS. pitFollowDecel alone credits the car ahead with slowing as gently as I would, and with the whole field coming in after the race at the apron's 100 mph, 0.4 s apart, a car behind one that stood on the brakes was 20 mph quicker than it 17 m back and ran into it.")]
    public float pitFollowHardDecel = 8f;
    [Tooltip("Pit-lane ACC: how long (s) a car takes to answer the car ahead braking - the throttle-to-brake handover of a dynamic car, and its lag behind its brain.")]
    public float pitFollowReactionS = 0.35f;
    [Tooltip("Box-side lane: a car waiting in the far lane to cross to its box ahead of me is let in - I drop back to this far (m, centre to centre) behind it, out of the stretch it waits on (BoxLaneCarBeside) - so it is not left standing in the far lane, with the far lane piling up behind it.")]
    public float crossYieldGapM = 12f;
    [Tooltip("Reset bodywork damage during the stop too.")]
    public bool repairDamage = true;
    [Tooltip("Refuel to full during the stop.")]
    public bool refuel = true;

    [Header("Two-lane pit road")]
    [Tooltip("Pit road runs as two lanes side by side (Draftmaster.Sim.PitLanes) where it is wide enough: lane 0 beside the boxes, lane 1 the far side. A car coming in alongside another takes the far lane and moves across once there is room; a car leaving its box pulls out into the far lane, clear of cars still braking down the box-side lane for their boxes. Off = everyone drives the middle, as before.")]
    public bool twoLanePitRoad = true;
    [Tooltip("Steepest path angle (deg) moving across from one pit-road lane to the other - an S-curve over the distance rolled, like the cut into the box.")]
    [Range(2f, 20f)] public float laneChangeAngleDeg = 8f;
    [Tooltip("A pit-road lane counts as taken by a car in it from this far (m) behind me...")]
    public float laneCheckBehindM = 10f;
    [Tooltip("...to this far (m) ahead.")]
    public float laneCheckAheadM = 12f;
    [Tooltip("A car that came onto pit road in the far lane stays there for at least this far (m) before moving across to the box side, so a car that came in alongside it is on pit road too, and seen, before it does.")]
    public float laneSettleM = 30f;
    [Tooltip("Cutting across the box-side lane from the far lane into my box, I first drop back behind a car in that lane alongside me: this much (mph) slower than it.")]
    public float laneYieldMph = 5f;
    [Tooltip("Moving across from the far lane to the box side, a car coming up behind in the box-side lane faster than me is in the way from as far back as it closes in this many seconds (on top of laneCheckBehindM).")]
    public float laneMergeSeconds = 2.5f;
    [Tooltip("Leaving under green on a two-lane pit road: over this last stretch (m) a car with another leaving just ahead of it, in either lane, drops in behind it. The two lanes run into one line on the way out; Bowman and Hill ran down them door to door and onto the apron at Daytona, and Hill was turned round (soak 2026-12-22). 0 = off.")]
    public float exitMergeM = 130f;
    [Tooltip("...to this far behind it (m, centre to centre; a car is 5 m).")]
    public float exitMergeGapM = 8f;
    [Tooltip("...running up to this much slower than it (mph) while the gap opens.")]
    public float exitMergeEaseMph = 8f;

    [Header("Forced pit (demo)")]
    [Tooltip("Force a single pit stop after green even if the tyres aren't worn, so stops are visible in a short race.")]
    public bool forcedPit = true;
    [Tooltip("Seconds after the green flag before this car is forced to pit.")]
    public float forcedPitDelay = 30f;
    [Tooltip("Extra random seconds added on top of the delay, per car, so the field doesn't pit together.")]
    public float forcedPitSpread = 25f;
    [Tooltip("A race shorter than this many laps never forces a stop — on fresh tyres nobody pits in a sprint, and handing the lead to whoever stays out is no race.")]
    public int forcedPitMinRaceLaps = 10;

    [Header("Fuel")]
    [Tooltip("Laps of flat-out fuel left when an AI car is called in for fuel - room for one waved-off entry and a lap round again.")]
    public float aiFuelCallLaps = 2.5f;

    [Header("Under caution")]
    [Tooltip("Under a full-course caution (RaceStart.Caution) a car with at least this much bodywork damage (VehicleDamage.DamageLevel, 0..1 — a full-severity hit adds ~0.18) comes in for repairs.")]
    [Range(0f, 1f)] public float cautionRepairDamage = 0.02f;
    [Tooltip("...and at least this much does not take the restart: it comes in whatever the caution's other pit rules say (pit road shut, its stop already made). Less than this restarts as it is - a car with a scratch dropping out of the line-up for pit road, and in its box as the green flew, was most of the late stops at Texas (2026-12-08).")]
    [Range(0f, 1f)] public float restartRepairDamage = 0.2f;
    [Tooltip("...or a dent this deep (VehicleDamage.DentAmount): it limps (AIRetirement.limpDent), and one that can't pit is retired as the green is signalled.")]
    [Range(0f, 1f)] public float restartRepairDent = 0.08f;
    [Tooltip("Under a full-course caution a car comes in for tyres once they are this share of the way to its green-flag wear threshold — a stop costs little behind the safety car.")]
    [Range(0f, 1f)] public float cautionWearShare = 0.5f;

    [Header("Strategy")]
    [Tooltip("Come in for worn tyres (past wearThreshold under green, cautionWearShare of it under a caution). Off on the player's car while Auto drives it: the player calls its stops (driverCallsStops).")]
    public bool tyreStops = true;
    [Tooltip("Under green, a car with at least this much bodywork damage (VehicleDamage.DamageLevel, 0..1 — a full-severity hit adds ~0.18) comes in for repairs. 0 = never under green: the car races on bent and is repaired at the next caution.")]
    [Range(0f, 1f)] public float greenRepairDamage = 0f;

    // The player's car on Auto (DriveModeController): Auto does not choose when it pits. It comes in for a stop the
    // player booked (RequestStop) and, unasked, only with the tank completely dry - no damage, tyre or demo stops.
    [HideInInspector] public bool driverCallsStops;

    [Header("After the chequer")]
    [Tooltip("Once this car has taken the chequered flag, run a cool-down lap and then park in its pit box.")]
    public bool parkAfterRace = true;
    [Tooltip("Share of a lap (0..1) the car must run after the chequer before it may take the pit entry, so a lane that opens just past the line costs a full cool-down lap rather than none.")]
    [Range(0f, 1f)] public float coolDownLapFrac = 0.5f;

    const float MphToMps = 1f / 2.237f;

    enum State { Racing, HeadingToPit, Servicing, Leaving, Parked }

    // ------------------------------------------------------------------ pit jam watchdog (device diagnostics)
    // Josh, 2026-12-05: AI cars that pit under green get stuck on pit road and back the lane up - seen on the phone,
    // where there is no debugger, and nothing here logged. A car stood still on pit road outside its service writes
    // one [PitJam] line with everything its stop is waiting on and the car in front of it, then again every
    // pitJamRepeatSeconds while it stays put, and a last line when it gets going.
    [Tooltip("A car stopped on pit road this long (s), not being serviced, logs a [PitJam] line: its stop state and the car ahead of it.")]
    public float pitJamLogSeconds = 8f;
    [Tooltip("...and again this often (s) while it stays stopped.")]
    public float pitJamRepeatSeconds = 20f;
    float _pitStoppedSeconds, _pitJamNextLog;
    bool _pitJamLogged;

    void WatchForPitJam()
    {
        float dt = Time.fixedDeltaTime;
        bool stopped = PitRoad.IsDrivingDown(_spline) && _state != State.Servicing && _state != State.Parked
                       && OvalTrain.SpeedOf(_spline) < 0.5f;
        if (!stopped)
        {
            if (_pitJamLogged)
                Debug.Log($"[PitJam] {name} moving again after {_pitStoppedSeconds:0} s stopped (state {_state}, " +
                          $"pit d {_spline.CentreDistanceOnPit:0.0} m, on pit {PitRoad.IsDrivingDown(_spline)})");
            _pitStoppedSeconds = 0f;
            _pitJamLogged = false;
            return;
        }
        _pitStoppedSeconds += dt;
        if (_pitStoppedSeconds < pitJamLogSeconds) return;
        if (_pitJamLogged && _pitStoppedSeconds < _pitJamNextLog) return;
        _pitJamLogged = true;
        _pitJamNextLog = _pitStoppedSeconds + Mathf.Max(1f, pitJamRepeatSeconds);

        // The nearest car ahead on pit road, and the nearest behind - one of them is usually the other half of the jam.
        float myD = _spline.CentreDistanceOnPit;
        SplineDriver ahead = null, behind = null;
        float aheadGap = float.MaxValue, behindGap = float.MaxValue;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null || d == _spline || !d.isActiveAndEnabled || !PitRoad.IsDrivingDown(d)) continue;
            float gap = d.CentreDistanceOnPit - myD;
            if (gap >= 0f && gap < aheadGap) { aheadGap = gap; ahead = d; }
            if (gap < 0f && -gap < behindGap) { behindGap = -gap; behind = d; }
        }
        string Other(SplineDriver d, float gap)
        {
            if (d == null) return "none";
            var ps = d.GetComponent<PitStopController>();
            return $"{d.name} {gap:0.0} m (lat {d.CarLateral:0.0}, {OvalTrain.SpeedOf(d) * 2.237f:0} mph, " +
                   $"{(ps != null ? ps._state.ToString() : "no stop ctrl")}{(d.HeldOnPitRoad ? ", held" : "")})";
        }
        Debug.Log($"[PitJam] {name} stopped {_pitStoppedSeconds:0} s on pit road under {(RaceStart.IsCaution ? "caution" : "green")}: " +
                  $"state {_state}, pit d {myD:0.0}/{_spline.PitLength:0} m, lat {_spline.CarLateral:0.0}, box {BoxIndex}, " +
                  $"lane {_lane}{(_laneMoving ? " (moving)" : "")}, cutting {_cutting}, pullingOut {_pullingOut}, " +
                  $"hold {_spline.HeldOnPitRoad}, crossWait {_crossWait:0.0}, parking {_parking}, raceOver {_raceOver}, " +
                  $"usePitLane {_spline.usePitLane}, crew {(_crew != null ? "yes" : "no")}; " +
                  $"ahead {Other(ahead, aheadGap)}; behind {Other(behind, -behindGap)}");
    }
    // Seconds this car has been ready to leave its box, waiting for a gap; past ExitStandoffSeconds a car standing beside
    // it is taken to be waiting for IT (PitLanes.ExitBlocked).
    float _exitWait;
    const float ExitStandoffSeconds = 3f;
    // Seconds stood still part-way out of the box; stays at ExitStandoffSeconds once there, until the next stop.
    float _stoodInExit;
    State _state = State.Racing;
    public string StateName => _state.ToString();   // for the logs

    SplineDriver _spline;
    AIRacingBehaviour _ai;
    TireModel _tires;
    VehicleDamage _bodywork;
    FuelTank _fuel;
    PlayerVehicleController _car;
    float _serviceElapsed;
    bool _tyresOn;      // this stop's tyres are done; the rest of it is bodywork
    float _bentIn;      // how damaged the car was when they were
    readonly PitBodyRepair _repair = new PitBodyRepair();
    PitCrewBox _crew;   // the crew working this stop; the car waits on their tyres
    float _threshold;
    float _greenTime = -1f;
    float _forcedThreshold;
    bool _forcedDone;

    // Post-race: the flag has fallen for this car; metres run since; coming in to park rather than to service.
    bool _raceOver;
    float _coolDownMetres;
    float _prevDist = -1f;
    bool _parking;

    // Who may pit around a full-course caution: one stop under it, none on the lap the green is signalled.
    readonly CautionPitGate _cautionGate = new CautionPitGate();

    // The move across between the driving line and the box strip (PitBoxPath), latched when it starts: where it
    // started from, the pit-lane distance it started at, and how long it is. In: centerline -> strip, out: back.
    bool _cutting, _pullingOut, _pulledOut;
    float _pathFrom, _pathStartD, _pathLength;
    float _pullOutLag;   // CarLagOnPit when the pull-out from the box was laid down
    const float BoxPathEndMargin = 1f;   // the cut-in is on the strip this far (m) before the box's stop line
    bool _noShallowCut;   // this run in to the box keeps to the ladder-fitted approach (ShallowCutLength failed once it had begun)

    // Two-lane pit road: the lane this car is driving (-1 = not chosen yet), and the move across to it, latched like
    // the box cut (from, to, the pit-lane distance it started at, its length).
    int _lane = -1;
    bool _laneMoving;
    float _laneFrom, _laneTo, _laneStartD, _laneLength, _laneEntryD;
    static readonly List<PitLanes.Car> s_pitCars = new List<PitLanes.Car>();
    VehicleCollision _collision;

    // Which box this car stops in. The field uses the box its grid slot owns; the player's car, brought in by
    // the AI after the race (RaceEndPitIn), uses the box the player was given.
    [HideInInspector] public int boxOverride = -1;
    public int BoxIndex => boxOverride >= 0 ? boxOverride : _spline.qualifyingPosition;

    public bool IsPitting => _state != State.Racing;

    // Too damaged to take a caution's restart (restartRepairDamage, or a tyre gone): it pits first, whatever the caution's
    // other pit rules say. Never the player's car - its stops are theirs to call. Bent only once it is lined up two-wide
    // for the green, it stays in line: the order is set.
    public bool MustPitBeforeRestart
    {
        get
        {
            if (!isActiveAndEnabled || driverCallsStops || pullOutOnly || _raceOver) return false;
            AcquireRefs();
            if (_tires != null && _tires.BlownTyre >= 0) return true;
            if (!repairDamage || _bodywork == null) return false;
            return _bodywork.DentAmount >= restartRepairDent
                   || (_bodywork.DamageLevel >= restartRepairDamage && !LinedUpForTheGreen);
        }
    }

    // In its place in the two-wide line-up, with nobody to let by.
    bool LinedUpForTheGreen => CautionLineup.Slot(transform) >= 0 && !CautionLineup.MustGiveWay(transform);

    // Bent enough for a stop on the caution's pits-open pass.
    bool WantsCautionRepair =>
        !driverCallsStops && !pullOutOnly && repairDamage && _bodywork != null && _bodywork.DamageLevel >= cautionRepairDamage;

    // ...and it still can: the pit entry comes before the start/finish line from here, and it has not been turned away.
    public bool CanPitBeforeRestart
    {
        get
        {
            if (!MustPitBeforeRestart || _spline == null || _spline.PitEntryWavedOff) return false;
            if (TurnedIn) return true;
            var tb = _spline.track;
            return tb != null && tb.track != null && tb.track.hasPitLane
                   && CautionPitGate.EntryBeforeLine(_spline.DistanceOnTrack, tb.track.PitEntryDistanceOnLap,
                                                     tb.track.startFinishDistance, _spline.TrackLength);
        }
    }

    // The driver asked for a stop (the Auto car's PIT button, DriveModeController): taken at the next chance pit road
    // allows, then cleared. Fuel and tyres as any stop; a caution's rules still apply.
    public bool StopRequested { get; private set; }
    public void RequestStop() { if (!IsPitting) StopRequested = true; }
    // Changed their mind: the booking is dropped, and a car already on its way in to make it turns it down and races
    // on - as long as it has not yet turned in at the pit entry (PitRoad.HasTurnedIn).
    // From there the stop is made. Off the run in the car is handed back to the racing brain as a car the green turned
    // away is (CautionPitGate.AbortRunIn); under a caution the stop it gave up is not counted against it.
    public bool StopCancellable => StopRequested || RunInCancellable;
    bool RunInCancellable => _state == State.HeadingToPit && !_parking && !_raceOver
                             && _spline != null && !PitRoad.HasTurnedIn(_spline);
    public void CancelStop()
    {
        StopRequested = false;
        if (!RunInCancellable) return;
        _spline.ClearPitApproach();
        _cautionGate.StopCalledOff();
        _state = State.Racing;
    }
    // On its way in and past calling it off: turned in at the pit entry, or down pit road.
    public bool TurnedIn => IsPitting && _spline != null && PitRoad.HasTurnedIn(_spline);
    // The pit-road lane this car is driving down (PitLanes.BoxSide / FarSide), or -1 while it is not in one - in its
    // box, cutting in, or not on pit road at all. Other cars judge a -1 by where it is across the lane. A car pulling
    // out of its box already claims the lane it is pulling into, so the car in the next box sees it is taken.
    public int PitLaneIndex =>
        (_state == State.HeadingToPit && _spline != null && PitRoad.IsDrivingDown(_spline) && !_cutting) ||
        (_state == State.Leaving && _spline != null && PitRoad.IsDrivingDown(_spline) && !_spline.HeldOnPitRoad)
            ? _lane : -1;
    // Stopped in its box after the race, and staying there.
    public bool IsParkedAfterRace => _state == State.Parked;

    // Fitted only to take the car out of its box (Auto taking the player's car in practice or qualifying, where the
    // stint controller owns pit road and the car has no pit brain): removed once the car is back on track, or when
    // the player takes the car back.
    [HideInInspector] public bool pullOutOnly;

    // The car is standing on pit road - in its box - and the AI has just been handed it (Auto): leave as a car
    // leaving after a stop does - wait in the box for a gap, pick a lane, and turn out on the box path the car can
    // actually steer. No-op off pit road or with a stop of this controller's own under way.
    public void PullOutOfBox()
    {
        if (_spline == null || !PitRoad.IsDrivingDown(_spline) || IsPitting) return;
        TakeOnPitRoad();
        _spline.HoldOnPitRoad();                  // held until the lane behind is clear (State.Leaving)
        _state = State.Leaving;
    }

    // The AI has just been handed a car the player was driving on pit road, by a switch to a team-mate's or by Auto. The
    // stop it was there for is still made: carried on where the crew had got to (`crewOnIt`, `tyresOn`:
    // PlayerPitService.HandOverStop), or gone in and made if it had not reached its box yet. Left to the racing brain it
    // was driven straight out again, with the damage still on it. Stopped with nothing left to do, it leaves its box.
    public void TakeOverOnPitRoad(bool crewOnIt, bool tyresOn)
    {
        if (_spline == null || !PitRoad.IsDrivingDown(_spline) || IsPitting) return;
        bool toCome = !crewOnIt && PitLane.Configured
                      && _spline.CentreDistanceOnPit < PitLane.BoxDistance(BoxIndex, _spline.PitLength) - ShortOfBoxM;
        if (!crewOnIt && !toCome)
        {
            if (_spline.CurrentMph < StoppedInBoxMph) PullOutOfBox();
            return;
        }

        TakeOnPitRoad();
        StopRequested = false;
        _forcedDone = true;
        _parking = false;
        _cautionGate.CommittedToStop(RaceStart.IsCaution);
        if (toCome)
        {
            _state = State.HeadingToPit;
            return;
        }
        _spline.HoldOnPitRoad();
        StartService();
        _tyresOn = tyresOn;
    }
    const float ShortOfBoxM = 4f;       // nearer than this to its box, a car is in it
    const float StoppedInBoxMph = 3f;

    // The car is this controller's from where it stands on pit road, with nothing of its own begun.
    void TakeOnPitRoad()
    {
        EndSpinOut();
        AcquireRefs();
        if (_ai != null) _ai.enabled = false;     // don't race down the lane; the exit hands the car back to it
        _spline.HandTacticalOffsetToPitRoad(AISystem.Pit);
        _spline.AbsorbPitMergeIntoLateral();
        _spline.ClearPitLateralPath();
        _spline.pitParkDistance = -1f;
        _cutting = _pullingOut = _pulledOut = _laneMoving = _noShallowCut = _stoppedWide = false;
        _crossWait = 0f;
        _lane = -1;
    }

    // This controller's speed limit (mph): set on pit road, and cleared as the car is back on the track.
    float SpeedLimitMph
    {
        get => _spline.SpeedLimitOf(AISystem.Pit);
        set => _spline.SetSpeedLimit(AISystem.Pit, value);
    }

    void Awake() { _spline = GetComponent<SplineDriver>(); _ai = GetComponent<AIRacingBehaviour>(); }

    void OnDisable()
    {
        EndSpinOut();
        if (_spline != null) _spline.LetGo(AISystem.Pit);
    }

    void Start()
    {
        _threshold = Mathf.Clamp01(wearThreshold + Random.Range(-0.06f, 0.06f));
        _forcedThreshold = forcedPitDelay + Random.Range(0f, Mathf.Max(0f, forcedPitSpread));
    }

    // Tyres / bodywork / fuel are created by other components (PlayerVehicleController adds TireModel in its own
    // Start), so the order they appear relative to our Start is undefined. Grab them lazily so we never latch null.
    void AcquireRefs()
    {
        if (_tires == null) _tires = GetComponent<TireModel>();
        if (_bodywork == null) _bodywork = GetComponentInChildren<VehicleDamage>();
        if (_fuel == null) _fuel = GetComponent<FuelTank>();
        if (_ai == null) _ai = GetComponent<AIRacingBehaviour>();
        if (_car == null) _car = GetComponent<PlayerVehicleController>();
    }

    // One physics step of the race, under green or a caution: keep the books, then do what this part of the stop does.
    void FixedUpdate()
    {
        if (_spline == null) return;
        if (!RaceStart.IsRunning) _spline.LetGo(AISystem.Pit);   // the pace lap: the formation has it
        if (!RaceStart.IsRunning || _spline.TrackLength <= 0f) return;
        var tb = _spline.track;
        if (tb == null || tb.track == null) return;

        AcquireRefs();
        UpdateBody();
        WatchForPitJam();
        if (_greenTime < 0f) _greenTime = Time.time;   // first green frame this car saw
        TrackCoolDown();
        _cautionGate.Step(RaceStart.IsCaution, FullCourseCaution.GreenSignalled, !PitRoad.IsDrivingDown(_spline),
                          _spline.DistanceOnTrack, _spline.TrackLength);

        switch (_state)
        {
            case State.Racing:
                DecideToPit();
                break;
            case State.HeadingToPit:
                if (!PitRoad.IsDrivingDown(_spline)) RunInToPitRoad(tb);
                else DriveToBox();
                break;
            case State.Servicing:
                WaitForService();
                break;
            case State.Parked:
                StayParked();
                break;
            case State.Leaving:
                if (_spline.HeldOnPitRoad) WaitForGap();
                else if (PitRoad.IsDrivingDown(_spline)) PullOut();
                else RejoinTrack();   // SplineDriver auto-exits the pit; we're back on track
                break;
        }
    }

    // ---- State.Racing -----------------------------------------------------------------------------------------

    // Out on the track: in for a stop, or after the race to park?
    void DecideToPit()
    {
        if (_raceOver)
        {
            // The cool-down lap is the run to the pit entry; only a box to park in makes it worth taking.
            if (PitLane.Configured && _coolDownMetres >= coolDownLapFrac * _spline.TrackLength)
            {
                _parking = true;
                _state = State.HeadingToPit;
            }
        }
        else if (WantsPit())
        {
            StopRequested = false;
            _state = State.HeadingToPit;
            _forcedDone = true;
            if (MustPitBeforeRestart && (_cautionGate.RestartLapHold || !FullCourseCaution.PitRoadOpen || _cautionGate.StopMadeThisCaution))
                Debug.Log($"[Caution] {name} in for repairs before the restart: damage {(_bodywork != null ? _bodywork.DamageLevel : 0f):0.00}, " +
                          $"pit road {(FullCourseCaution.PitRoadOpen ? "open" : "shut")}{(_cautionGate.StopMadeThisCaution ? ", already stopped once" : "")}");
            _cautionGate.CommittedToStop(RaceStart.IsCaution);
        }
    }

    // ---- State.HeadingToPit -----------------------------------------------------------------------------------

    // Still on the track, on the way round to the pit entry.
    void RunInToPitRoad(TrackBuilder tb)
    {
        _spline.LetGo(AISystem.Pit);
        // The green has been signalled before this car reached pit road: nobody pits on this lap, bar a
        // damaged car, which does not take the restart.
        if (!_parking && !PitRoad.HasTurnedIn(_spline) && _cautionGate.AbortsRunIn(MustPitBeforeRestart))
        {
            _spline.ClearPitApproach();
            _state = State.Racing;
            return;
        }
        _cutting = false;
        _lane = -1;
        _laneMoving = false;
        _noShallowCut = false;
        // Commit to the lane as we reach the entry node so the merge stays continuous.
        float d = _spline.DistanceOnTrack;
        float gap = tb.track.PitEntryDistanceOnLap - d;
        if (gap < 0f) gap += _spline.TrackLength;
        if (gap < pitEntryWindow && !_spline.PitEntryWavedOff) _spline.usePitLane = true;
        _spline.ApproachPitEntry(pitApproachDecel, pitApproachLeadM);
        PitEntryFollowCap(gap > _spline.TrackLength * 0.5f ? 0f : gap);
    }

    // What the parts of DriveToBox hand on to each other: made afresh every step and passed by reference, so it costs no
    // garbage.
    struct BoxRun
    {
        // Where the car is, and its box.
        public float myD;              // m down pit road
        public float boxDist;          // m down pit road to stop at...
        public float targetFrac;       // ...as a share of it
        public float remaining;        // m left to there
        public float lag;              // m the brain is ahead of the car (CarLagOnPit)
        public bool twoLanes;
        public bool dynamic;           // it steers, rather than being placed on its path
        public float endMargin;        // m short of the stop line the cut is finished

        // The way in: a gentle cut from the lane, or up the strip's edge first.
        public bool shallow;
        public float shallowLen;       // m
        public float edgeLat;          // the strip's edge
        public bool offEdge;           // it has to get there before it can cut in
        public float edgeBy;           // m left to be there in

        // How fast.
        public float cutCapMph;        // slow enough for the cut
        public bool waiting;           // it may come to a stop short of the box
        public bool crossHeld;         // pulled up in the far lane at the cut, for the box-side lane to clear
        public bool yieldToBoxLane;    // drop back behind a car in the box-side lane
    }

    // Down pit road to the box. The order matters: each part builds on what the ones before it left in run.
    //
    // Drive a pit-road lane (the middle on a one-lane road), clear of cars being serviced on the strip,
    // and cut across to the wall-side box lane only inside the last stretch before this car's own box —
    // same flow as PracticeAIStint. Servicing ON the centerline blocked the whole lane and the
    // cars behind (which have no racing brain down here) drove straight into the stop.
    // The cut is an S-curve over the distance rolled (PitBoxPath), finished on the strip just short
    // of the stop line, so the car arrives square in its box. A fixed lateral rate in time — what
    // this used to do — was most of the move in the last few metres at a crawl under the braking
    // ramp, and swung the body across the box and back.
    void DriveToBox()
    {
        if (_stoppedWide) { GetInFromTheLane(); return; }
        var run = new BoxRun { cutCapMph = float.MaxValue, edgeBy = float.MaxValue };

        TakeOverFromRacing();
        FindBox(ref run);
        CallBox(in run);

        // Across pit road.
        PickLane(ref run);
        LookForGentleCut(ref run);
        GetToStripEdge(ref run);
        MoveAcross(ref run);
        StartCut(ref run);
        FollowCut(ref run);
        CountCrossWait(in run);

        // How fast, and stopping.
        SetSpeedToBox(in run);
        StopInBox(in run);
    }

    void TakeOverFromRacing()
    {
        if (_ai != null) _ai.enabled = false;     // park the racing brain on pit road
        // The racing brain's offset becomes the car's pit-road lateral rather than vanishing: zeroed, a
        // car coming in beside another jumped onto the middle of pit road, on top of it.
        if (_spline.HandTacticalOffsetToPitRoad(AISystem.Pit)) _laneMoving = false;
    }

    void FindBox(ref BoxRun run)
    {
        // Stop in this car's ASSIGNED box (= its grid position), not a generic fraction of the lane,
        // so every car services in its own marked box. Falls back to serviceFrac if unconfigured.
        run.targetFrac = serviceFrac;
        run.boxDist = _spline.PitLength * serviceFrac;
        // How far the brain's pit-road distance has run ahead of where a dynamic car actually is (m): see
        // CarLagOnPit. The stop line moves on by as much, so the CAR stops on its box, not the brain.
        run.lag = CarLagOnPit();
        if (PitLane.Configured && _spline.PitLength > 0f)
        {
            run.boxDist = Mathf.Min(_spline.PitLength,
                                    _spline.PitParkDistanceFor(PitLane.BoxDistance(BoxIndex, _spline.PitLength)) + run.lag);
            run.targetFrac = run.boxDist / _spline.PitLength;
        }
        run.myD = _spline.PitProgress01 * _spline.PitLength;
        run.remaining = run.boxDist - _spline.PitProgress01 * _spline.PitLength;
        run.twoLanes = TwoLanes;
        // A dynamic car (the field in a race, the player's car on Auto) is a car: it gets across into
        // its box by steering, so it comes up the strip's edge first and makes the cut long enough to
        // steer round (DynamicBoxPathLength) and slowly enough to hold it (BoxRun.cutCapMph).
        run.dynamic = _spline.MovedByModel;
        run.endMargin = run.dynamic ? boxCutEndMargin : BoxPathEndMargin;
    }

    void CallBox(in BoxRun run)
    {
        // Call the box before arriving: the sign man walks out and puts the board down over
        // where the nose will stop, which he cannot do if he only hears about it on arrival.
        // Not when coming in to park: there is no stop to board, and he'd stand there until it timed out.
        if (run.remaining < signCallM && !_parking)
            PitCrewRegistry.ForBox(BoxIndex)?.SignalApproach(transform);
    }

    // Two lanes: come in on the box side unless a car is already there beside me, and move across
    // to it from the far lane as soon as there is room - it is the lane the box is turned into from.
    void PickLane(ref BoxRun run)
    {
        if (_lane < 0)
        {
            _laneEntryD = run.myD;
            _lane = run.twoLanes ? PitLanes.EntryLane(run.myD, _spline.lateralOffset, PitCars(), PitWidth, PitLane.ParkLateral,
                                                      laneCheckBehindM, laneCheckAheadM)
                                 : PitLanes.BoxSide;
        }
        if (run.twoLanes && _lane == PitLanes.FarSide && !_cutting
            && PitLanes.BoxSideOpen(run.myD, run.myD - _laneEntryD, PitCars(), PitWidth, PitLane.ParkLateral, laneCheckBehindM, laneCheckAheadM, laneSettleM,
                                    _spline.CurrentMph, laneMergeSeconds))
            _lane = PitLanes.BoxSide;
    }

    // The box before mine empty: no car there to keep off the strip for, so the car turns in on the
    // gentle curve straight from its lane (ShallowCutLength) - no run up the strip's edge, no squeeze
    // in at a crawl - started once it is clear past any car standing further back. Re-judged every
    // step until the cut starts; once it fails where the ladder-fitted approach has begun (the run
    // up the edge, or the fitted cut's own window), the car keeps to that approach.
    void LookForGentleCut(ref BoxRun run)
    {
        if (!_cutting && !_noShallowCut)
        {
            float acrossNow = PitLane.ParkLateral - _spline.lateralOffset;
            run.shallowLen = ShallowCutLength(acrossNow, run.endMargin, run.remaining, run.dynamic);
            float committedAt = run.dynamic ? boxApproachEdgeM : BoxPathLength(acrossNow, run.endMargin) + run.endMargin;
            if (run.shallowLen <= 0f && run.remaining < committedAt) _noShallowCut = true;
        }
        run.shallow = run.shallowLen > 0f;
    }

    // A dynamic car not cutting in gently is ON the strip's edge before the cut starts. Cut from further out - a car still on
    // its way over from the far lane, held up behind traffic - the long S-curve put it alongside the
    // car parked in the box before its own while still swinging across, and it hit it (the field
    // parking after the race, Josh 2026-11-29). So a car not at the edge yet goes there first, over a
    // move fitted to finish before the cut from the edge must start, and only then turns in.
    void GetToStripEdge(ref BoxRun run)
    {
        run.edgeLat = BoxApproachEdgeLat();
        run.offEdge = run.dynamic && !_cutting && !run.shallow && Mathf.Abs(run.edgeLat) > 0.01f
                       && (run.edgeLat - _spline.lateralOffset) * Mathf.Sign(PitLane.ParkLateral) > EdgeTolerance;
        if (!run.offEdge) return;

        float edgeAcross = PitLane.ParkLateral - run.edgeLat;
        float edgeCutLen = Mathf.Max(BoxPathLength(edgeAcross, run.endMargin), DynamicBoxPathLength(edgeAcross));
        run.edgeBy = run.remaining - edgeCutLen - run.endMargin;   // m left to be on the edge in
        float edgeMove = DynamicBoxPathLength(run.edgeLat - _spline.lateralOffset);
        // Still in the far lane with the edge move due: across now, unless that is in front of a car
        // in the box-side lane (then held, as the cut is: StartCut).
        if (run.twoLanes && _lane == PitLanes.FarSide && run.edgeBy < edgeMove + 1f)
        {
            if (_crossWait < MaxCrossWaitSeconds && (BoxLaneCarBeside(run.myD, out _) || BoxLaneCarClosing(run.myD)))
                run.waiting = run.yieldToBoxLane = true;
            else _lane = PitLanes.BoxSide;
        }
        if (run.waiting) _crossWait += Time.fixedDeltaTime;
        // Slow enough for the cut from the edge when it comes, and for the move out to it.
        float vEdgeCut = BoxCutSpeedMps(edgeAcross, edgeCutLen);
        run.cutCapMph = Mathf.Sqrt(vEdgeCut * vEdgeCut + 2f * Mathf.Max(0.5f, boxApproachDecel) * Mathf.Max(0f, run.edgeBy)) / MphToMps;
        // Waiting for the box-side lane to clear: pull up in the far lane short of where the move across
        // has to start, and go from there with the whole move still to make. Held to the last few metres
        // instead, the car threw itself across the lane at its box and stopped half out of it.
        // Slowed for that point all the way there, not only once it is reached: braking from it, the car ran on 10 m
        // past it, was let across with that much too little road left, and stopped up to 1.6 m out of its box
        // (PitFarLaneBoxStopTests).
        if (run.waiting || run.twoLanes && _lane == PitLanes.FarSide)
            run.cutCapMph = Mathf.Min(run.cutCapMph,
                Mathf.Sqrt(2f * Mathf.Max(0.5f, boxApproachDecel) * Mathf.Max(0f, run.edgeBy - edgeMove - 1f)) / MphToMps);
    }

    void MoveAcross(ref BoxRun run)
    {
        if (!_cutting) SteerToLane(run.myD, run.dynamic && !run.shallow ? run.remaining : float.MaxValue, run.edgeBy);
        if (run.offEdge && _laneMoving && Mathf.Abs(_laneTo - run.edgeLat) < 0.01f)
            run.cutCapMph = Mathf.Min(run.cutCapMph, BoxCutSpeedMps(_laneTo - _laneFrom, _laneLength) / MphToMps);
    }

    void StartCut(ref BoxRun run)
    {
        if (run.offEdge && run.remaining > 3f) return;   // on its way to the edge: the cut waits for it
        if (_cutting || Mathf.Abs(PitLane.ParkLateral - _spline.lateralOffset) <= 0.01f) return;

        float len = run.shallow ? run.shallowLen : BoxPathLength(PitLane.ParkLateral - _spline.lateralOffset, run.endMargin);
        if (run.dynamic)
        {
            float across = PitLane.ParkLateral - _spline.lateralOffset;
            if (!run.shallow) len = Mathf.Max(len, DynamicBoxPathLength(across));
            // Down to the cut's speed by the time it starts.
            float vCut = BoxCutSpeedMps(across, len);
            float toCut = Mathf.Max(0f, run.remaining - len - run.endMargin);
            run.cutCapMph = Mathf.Sqrt(vCut * vCut + 2f * Mathf.Max(0.5f, boxApproachDecel) * toCut) / MphToMps;
        }
        // From the far lane the cut crosses the box-side lane: not across a car in it beside me. Drop
        // back behind it first (SetSpeedToBox) - unless the box is right here, when the car has to go in.
        // Judged by where the car is, not the lane it has just picked: a car that was handed the box
        // side as its cut window opened still crosses that lane from the far one. And not in front of
        // a car coming up the box-side lane too fast to brake behind me either (BoxLaneCarClosing).
        bool crossing = run.twoLanes && (_lane == PitLanes.FarSide || FarOfBoxLane(_spline.lateralOffset));
        // It pulls up short of where the cut has to start and waits there, with the whole cut still to
        // make. Crept on at walking pace instead, a car kept out by a full box-side lane got to its box
        // still in the far one, and went in over the last couple of metres - sideways across the lane at
        // 20 m/s, through whoever was in it (three hits in one caution, Texas, 2026-12-06).
        float mps = Mathf.Max(0f, _spline.CurrentMph) * MphToMps;
        float dec = Mathf.Max(0.5f, boxApproachDecel);
        if (crossing && run.remaining < len + run.endMargin + 1f + mps * mps / (2f * dec) && BoxLaneBlocksCut(run.myD))
        {
            run.yieldToBoxLane = run.waiting = run.crossHeld = true;
            run.cutCapMph = Mathf.Min(run.cutCapMph, Mathf.Sqrt(2f * dec * Mathf.Max(0f, run.remaining - len - run.endMargin - 1f)) / MphToMps);
        }
        else if (run.remaining < len + run.endMargin) LayDownCut(in run, len);
    }

    // Turn in now, over `len` m.
    void LayDownCut(in BoxRun run, float len)
    {
        _cutting = true;
        _laneMoving = false;
        _edgePath = false;   // the cut's own path replaces the move out to the edge
        _pathFrom = _spline.lateralOffset;
        _pathStartD = run.myD;
        // Came onto the lane already inside the window (a box right by the entry): fit it in.
        _pathLength = Mathf.Max(0.5f, Mathf.Min(len, run.remaining - run.endMargin));
        // The same curve, laid down the lane where the car's CENTRE runs it (the brain's point
        // is PathPointAheadOfCentre in front of the centre, and `lag` further on), so a dynamic
        // car steers for where the curve is going rather than where it is.
        _spline.SetPitLateralPath(_pathFrom, PitLane.ParkLateral,
                                  _pathStartD - SplineDriver.PathPointAheadOfCentre - run.lag, _pathLength);
    }

    void FollowCut(ref BoxRun run)
    {
        if (!_cutting) return;
        _spline.lateralOffset = Draftmaster.Sim.PitBoxPath.Lateral(_pathFrom, PitLane.ParkLateral, run.myD - _pathStartD, _pathLength);
        if (run.dynamic) run.cutCapMph = BoxCutSpeedMps(PitLane.ParkLateral - _pathFrom, _pathLength) / MphToMps;
        // A cut squeezed into the last metres: slow enough not to fly sideways (the S-curve's steepest
        // point is 1.5 x across / length), whatever the crawl.
        float slideMph = MaxCutSidewaysMps * _pathLength / Mathf.Max(0.1f, 1.5f * Mathf.Abs(PitLane.ParkLateral - _pathFrom)) / MphToMps;
        if (slideMph < boxCrawlMph) { run.waiting = true; run.cutCapMph = Mathf.Min(run.cutCapMph, Mathf.Max(0.5f, slideMph)); }
    }

    void CountCrossWait(in BoxRun run)
    {
        // The count stands until the cut is under way: zeroed the moment the lane read clear, a car released
        // by running out of patience was held again the very next step, for ever.
        if (run.crossHeld) _crossWait += Time.fixedDeltaTime;
        else if (_cutting) _crossWait = 0f;
    }

    void SetSpeedToBox(in BoxRun run)
    {
        // Only queue behind traffic between here and this car's own box — a car parked in a box
        // further down the lane is not an obstacle, it is someone else's stop.
        PitLaneFollowCap(run.remaining + 2f);
        // Brake FOR the box. Without this the stop was triggered on arrival at full pit speed and
        // the car needed another ~30 m to halt — landing it two or three boxes down, on top of
        // whoever owned them (including the player's).
        float approachMph = Mathf.Sqrt(2f * Mathf.Max(0.5f, boxApproachDecel) * Mathf.Max(0f, run.remaining - 1f)) / MphToMps;
        SpeedLimitMph = Mathf.Min(SpeedLimitMph, Mathf.Max(run.waiting ? 0f : boxCrawlMph, Mathf.Min(approachMph, run.cutCapMph)));
        if (run.yieldToBoxLane && BoxLaneCarBeside(run.myD, out float besideMph))
            SpeedLimitMph = Mathf.Min(SpeedLimitMph, Mathf.Max(boxCrawlMph, besideMph - laneYieldMph));
    }

    // Lays the stop line, and once the car is on it, parks it there or starts the stop.
    void StopInBox(in BoxRun run)
    {
        // Hard stop line at the box: SplineDriver pins the car the instant it arrives, so a late
        // frame can't carry it past. Cleared again on the way out.
        _spline.pitParkDistance = run.boxDist;
        if (!_spline.HeldOnPitRoad && run.remaining > 0.5f && _spline.PitProgress01 < run.targetFrac) return;

        _spline.HoldOnPitRoad();
        // (Coming in to park, StayParked eases it over.)
        if (!_parking && WideOfBox)
        {
            _stoppedWide = true;
            _crossWait = 0f;
            _cutting = true;   // still on its way across, to the cars behind (SweepTarget)
            _laneMoving = false;
            if (Debug.isDebugBuild)
                Debug.Log($"[PitWide] {name} reached box {BoxIndex} {OffBoxM():0.0} m out to the side of it " +
                          $"under {(RaceStart.IsCaution ? "caution" : "green")}: lane {_lane}, cut from {_pathFrom:0.0} over {_pathLength:0.0} m");
            return;
        }
        BeginStop();
    }

    // Level with its box, but the car itself is out in the lane beside it. The brain's place across pit road runs down the
    // planned cut whatever the car does; a car that had too little road left to steer it, or was leaning on another one,
    // is still where it was, and would be serviced there. Josh saw one serviced across pit road from its box (2026-12-30).
    const float WideOfBoxM = 2f;   // m from the middle of the box: a car's width
    bool _stoppedWide;
    bool WideOfBox => PitLane.Configured && _spline.MovedByModel && _spline.track != null && OffBoxM() > WideOfBoxM;

    // How far (m) across pit road the car itself is from the middle of its box. Straight from the car to the box, not _bodyLat:
    // that is the brain's own answer once the car is MaxCarLagM behind it, as one held up out in the lane can be.
    float OffBoxM()
    {
        Vector3 at = _spline.PitPointWorld(PitLane.BoxDistance(BoxIndex, _spline.PitLength));
        if (!_spline.ProjectOntoPit(at, out _, out _, out Vector2 along)) return 0f;
        Vector2 off = _spline.track.transform.InverseTransformPoint(transform.position) - _spline.track.transform.InverseTransformPoint(at);
        return Mathf.Abs(Vector2.Dot(off, new Vector2(along.y, -along.x)) - PitLane.ParkLateral);
    }

    // Stopped beside its box: over into it once there is a gap in the box-side lane, and only then does the stop begin.
    void GetInFromTheLane()
    {
        _spline.HoldOnPitRoad();
        if (!_spline.parkedHold)
        {
            _crossWait += Time.fixedDeltaTime;
            if (_spline.externalActualSpeedMps < 0.3f && !BoxLaneBlocksCut(_hasBody ? _bodyD : _spline.CentreDistanceOnPit))
                _spline.HoldInPitBox(PitLane.BoxDistance(BoxIndex, _spline.PitLength), PitLane.ParkLateral);
        }
        else if (OffBoxM() < 0.1f) BeginStop();
    }

    // Stopped in the box: parked there, or the crew's turn.
    void BeginStop()
    {
        _stoppedWide = false;
        _crossWait = 0f;
        _cutting = false;
        _spline.ClearPitLateralPath();
        if (_parking)
        {
            _state = State.Parked;
            return;
        }
        StartService();
        RecordPit();
    }

    void StartService()
    {
        _serviceElapsed = 0f;
        _tyresOn = false;
        _repair.Stop();
        _playerFuelled = false;
        _crew = PitCrewRegistry.ForBox(BoxIndex);
        if (_crew != null) _crew.BeginService(transform);
        _state = State.Servicing;
    }

    // ---- State.Servicing --------------------------------------------------------------------------------------

    // Fuel and the stop's floor take serviceSeconds; the tyres take as long as the crew need for
    // one side, the run round the car and the other side. Then they straighten the bodywork, for as
    // long as there is damage to put right. All of it, before the car goes.
    void WaitForService()
    {
        _serviceElapsed += Time.fixedDeltaTime;
        // The player has the fuel can (PitFuelMan): the car also waits for them to pull it, and gets what
        // they put in rather than a brim. A fuel man who never connected and has since gone back to being
        // somebody else leaves the stop to the crew's own fueller, who brims it as usual.
        bool playerFuels = PitFuelMan.FuelsCar(transform);
        if (PitFuelMan.HoseConnectedFor(transform)) _playerFuelled = true;
        if (!_tyresOn && PitCrewBox.StopComplete(_crew, _serviceElapsed, serviceSeconds, crewWaitSeconds))
        {
            _tyresOn = true;
            LastStopSeconds = _serviceElapsed;
            _bentIn = _bodywork != null ? _bodywork.DamageLevel : 0f;
            if (_tires != null) _tires.PitReset();
        }
        if (_tyresOn && (!repairDamage || _repair.Step(_bodywork, _crew, transform, Time.fixedDeltaTime))
            && PitFuelMan.FuelDone(transform))
        {
            if (Debug.isDebugBuild && _bodywork != null)
                Debug.Log($"[PitStop] {name} serviced in {_serviceElapsed:0.0} s under {(RaceStart.IsCaution ? "caution" : "green")}: " +
                          $"damage {_bentIn:0.00} -> {_bodywork.DamageLevel:0.00}, dents now {_bodywork.DentAmount:0.00}, wheels off {_bodywork.WheelsOff}");
            PitRestartLog.Stopped(transform);
            if (refuel && _fuel != null && !playerFuels && !_playerFuelled) _fuel.FillFull();
            // A car brought in with its engine blown (EngineDead) gets a new one, or it could never leave the box.
            if (_car != null && _car.EngineBlown) _car.RepairEngine();
            _playerFuelled = false;
            if (_crew != null) _crew.EndService();
            _crew = null;
            // The race ended while the car was in its box: it stays there.
            _state = _raceOver ? State.Parked : State.Leaving; // held until the lane behind is clear
        }
    }

    // ---- State.Parked -----------------------------------------------------------------------------------------

    // Pinned on the stop line in the box. Once it has actually stopped, hard-park it as the practice
    // field parks, so a dynamic-AI car's motion model is re-seeded and doesn't creep out of the box.
    // The hold eases the car onto the box itself (HoldInPitBox), not onto the brain's stop line - for a
    // dynamic car that is CarLagOnPit past the box, and every car parked after the race slid 2-3 m out
    // of its box towards the next one.
    void StayParked()
    {
        _spline.HoldOnPitRoad();
        float stoppedMps = _spline.MovedByModel ? _spline.externalActualSpeedMps : _spline.speed;
        if (!_spline.parkedHold && stoppedMps < 0.3f)
        {
            if (PitLane.Configured && PitRoad.IsDrivingDown(_spline) && _spline.PitLength > 0f)
                _spline.HoldInPitBox(PitLane.BoxDistance(BoxIndex, _spline.PitLength), PitLane.ParkLateral);
            else _spline.parkedHold = true;
        }
    }

    // ---- State.Leaving ----------------------------------------------------------------------------------------

    // Yield: stay in the box until no moving pit-lane car is bearing down from behind,
    // so the pull-out merges into a gap instead of across someone's nose.
    // The stop line has to be released first or SplineDriver re-pins the car every frame.
    // Two-lane pit road: out into the far lane if nobody is in it, the box-side lane if the far one
    // is taken, and stay put while both are (PitLanes.ExitLane). The lane is picked here, as the
    // car goes, and kept to the exit.
    void WaitForGap()
    {
        EndSpinOut();
        _pullingOut = false;
        _pulledOut = false;
        _stoodInExit = 0f;
        _lane = -1;
        int exitLane = PitLanes.BoxSide;
        bool go;
        if (TwoLanes && PitRoad.IsDrivingDown(_spline) && _spline.PitLength > 0f)
        {
            exitLane = PitLanes.ExitLane(_spline.PitProgress01 * _spline.PitLength, PitCars(), PitWidth,
                                         PitLane.ParkLateral, exitYieldSeconds, exitYieldBehindM, laneCheckAheadM,
                                         _exitWait >= ExitStandoffSeconds);
            go = exitLane >= 0;
        }
        else go = PitExitClear();
        if (go && NeighbourPullingIn()) go = false;
        _exitWait = go ? 0f : _exitWait + Time.fixedDeltaTime;
        if (go)
        {
            _lane = exitLane;
            SpeedLimitMph = 200f;
            _spline.Unpark();   // parked, if it had to be moved over into its box (GetInFromTheLane)
        }
    }

    // Off the box strip back onto the centerline for the run to the exit — the same S-curve over
    // distance rolled as the formation pull-out, fitted to clear the car in the next box down the
    // lane and to be on the line before the exit. A fixed lateral rate in time swung the car
    // through 50 degrees and more as it crawled out of the box.
    void PullOut()
    {
        float myD = _spline.PitProgress01 * _spline.PitLength;
        // Into the lane picked on the way out of the box: the far lane (two-lane pit road), across the
        // box-side lane the cars coming in are braking down for their boxes, or the box-side lane when the
        // far one was taken; the middle of a one-lane road.
        if (_lane < 0) _lane = TwoLanes ? PitLanes.FarSide : PitLanes.BoxSide;
        float outLat = LaneLat(_lane);
        if (!_pullingOut && !_pulledOut && Mathf.Abs(_spline.lateralOffset - outLat) > 0.01f) LayDownPullOut(myD, outLat);
        // Stood part-way out behind a car it has not turned far enough to get round: on the throttle, and round it.
        if (!_tailOut && (_pullingOut || _pulledOut) && _stoodInExit > SpinOutAfterStoodS
            && _spline.CurrentMph < PitLanes.MovingMph && Mathf.Abs(_bodyLat - outLat) > 1f)
            StartSpinOut(outLat, 2f * HalfExtents.y + SpinOutStoodGapM);
        else if (!_spinningOut && _pullingOut) DriveOutFromTheAngle(myD, outLat);
        if (_spinningOut) SpinOut(outLat);
        else if (_pullingOut)
        {
            _spline.lateralOffset = PitBoxPath.Lateral(_pathFrom, outLat, myD - _pathStartD, _pathLength);
            if (myD - _pathStartD >= _pathLength) { _pullingOut = false; _pulledOut = true; _spline.ClearPitLateralPath(); }
        }
        if (_stoodInExit < ExitStandoffSeconds) _stoodInExit = _spline.CurrentMph < PitLanes.MovingMph ? _stoodInExit + Time.fixedDeltaTime : 0f;
        PitLaneFollowCap();
        FallInForTheExit();
        // ...and slowly enough to make the turn out - until it points out at its exit angle. From there it is on the
        // throttle, held only to what it can still straighten up from.
        if (_spinningOut)
            SpeedLimitMph = Mathf.Min(SpeedLimitMph, _tailOut ? SpinSpeedMph
                : PitSpinOut.StraightenSpeedMps(AngleOut(outLat), SpinAimM, exitAimSeconds, exitLateralAccel) / MphToMps);
        else if (_pullingOut && _spline.MovedByModel)
            SpeedLimitMph = Mathf.Min(SpeedLimitMph,
                                      Mathf.Max(boxCrawlMph, BoxCutSpeedMps(outLat - _pathFrom, _pathLength) / MphToMps));
    }

    // The end of a two-lane pit road, where both lanes run into one line: behind any car leaving just ahead of me.
    void FallInForTheExit()
    {
        if (exitMergeM <= 0f || !TwoLanes || !RaceStart.IsGreen || _spline.PitLength <= 0f) return;
        float myD = _hasBody ? _bodyD : _spline.CentreDistanceOnPit;
        if (_spline.PitLength * _spline.pitExitThreshold - myD > exitMergeM) return;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null || d == _spline || !PitRoad.IsDrivingDown(d) || d.PitLength <= 0f || d.CurrentMph < PitLanes.MovingMph) continue;
            var psc = d.GetComponent<PitStopController>();
            if (psc == null || psc._state != State.Leaving) continue;
            BodyOf(d, out float dD, out _, out _, out _, out _);
            float gap = dD - myD;
            if (Mathf.Abs(gap) < 0.02f) gap = d.GetInstanceID() > _spline.GetInstanceID() ? 0f : -1f;   // dead level: one of them goes
            SpeedLimitMph = Mathf.Min(SpeedLimitMph, PitLanes.ExitMergeCapMph(gap, d.CurrentMph, exitMergeGapM, exitMergeEaseMph));
        }
    }

    void LayDownPullOut(float myD, float outLat)
    {
        _pullingOut = true;
        _pathFrom = _spline.lateralOffset;
        _pathStartD = myD;
        // SplineDriver zeroes lateralOffset at the exit and eases what is left as a merge bias,
        // which is a sideways slide of its own, so the curve is done before then.
        // Fitted to the box ladder, and tighter still past a car actually stopped ahead of this one
        // (ExitFitPastParked) - the player parks wherever they stop, often short of the box and out
        // towards the lane, and a curve that meets their tail before it is across stalls there.
        // With the next box down empty there is no car there to turn out round: the gentle curve
        // (boxPathAngleDeg), still fitted past any car standing further down. Fitted to the ladder
        // regardless, every car crawled out of its box at 40 degrees and more into the lane.
        float room = (_spline.PitLength * _spline.pitExitThreshold - myD) * 0.8f;
        float maxLen = Mathf.Max(room, exitPathMinLength);
        var boxCars = BoxCars();
        float myBodyD = _hasBody ? _bodyD : _spline.CentreDistanceOnPit;
        _pathLength = NeighbourBoxTaken(myBodyD, +1, boxCars)
            ? BoxPathLength(outLat - _pathFrom, exitClearAheadM, maxLen, exitPathMinLength)
            : PitBoxPath.GentleLength(outLat - _pathFrom, boxPathAngleDeg, exitPathMinLength, maxLen);
        _pathLength = Mathf.Max(exitPathMinLength,
                                Mathf.Min(_pathLength, ExitFitPastParked(myBodyD, _pathFrom, outLat, boxCars, _pathLength)));
        // And on the paving all the way: the strip ends a few metres past the last boxes (with a short
        // taper), and the gentle curve from one of those - nobody parked further down to fit it to -
        // ran the car out across the grass.
        float beforePaving = _pathLength;
        if (_spline.track != null)
        {
            Vector2 half = HalfExtents;
            _pathLength = _spline.track.FitPullOutToPaving(myBodyD, _spline.PitLength, _pathFrom, outLat,
                                                           half.x, half.y, pullOutPavingMargin, exitPathMinLength, _pathLength);
        }
        _pathFitsPaving = _pathLength < beforePaving - 0.1f;
        // As on the way in: a dynamic car steers for where the curve is going, from where it is. Aimed
        // off the brain's point it rolled straight on for metres and into the car in the next box.
        _pullOutLag = CarLagOnPit();
        if (_spline.MovedByModel)
            _spline.SetPitLateralPath(_pathFrom, outLat, _pathStartD - SplineDriver.PathPointAheadOfCentre - _pullOutLag, _pathLength);
        // Shorter than it can steer: the tail has to come round.
        if (_pathLength < DynamicBoxPathLength(outLat - _pathFrom)) StartSpinOut(outLat);
    }

    // ---- Out of the box on the throttle (Draftmaster.Sim.PitSpinOut) ------------------------------------------
    // A car steered out of its box on grip turns about its rear axle, and with a car stopped close in front its nose was
    // at that car's tail before it was across: it stood there until the other one left, with the lane filling up behind.

    bool _spinningOut;      // leaving this way
    bool _tailOut;          // ...and still turning, rears lit
    float _spinDeg;         // how far from pit road it turns
    const float SpinOutAfterStoodS = 0.5f;
    const float SpinOutStoodGapM = 3f;    // m nose to tail: stood behind a car this close it is that car holding it, not the queue
    const float SpinSpeedMph = 8f;        // the car's speed while it turns: nearly all of it sideways
    const float SpinDecelDeg = 300f;      // deg/s²: how quickly the tail stops coming round
    const float SpinRollM = 0.4f;         // m it rolls on down the road as it turns
    const float SpinAimM = 6f;            // m ahead it steers for, onto its lane
    const float SpinWheelspin = 0.8f;
    const float DriveOutAccel = 6f;       // m/s²: about what the car picks up at from a crawl
    bool _pathFitsPaving;                 // the pull-out curve was tightened to stay on the paving: kept to, all the way

    PitSpinOut.Body SpinBody => new PitSpinOut.Body(HalfExtents.x, HalfExtents.y, _car.FrontAxleM);

    // How far this car points from pit road, towards `outLat` (deg).
    float AngleOut(float outLat)
    {
        if (!_spline.ProjectOntoPit(transform.position, out _, out float lat, out Vector2 tangent)) return 0f;
        float h = _car.HeadingDeg * Mathf.Deg2Rad;
        Vector2 fwd = _spline.track.transform.InverseTransformDirection(new Vector3(Mathf.Cos(h), Mathf.Sin(h), 0f));
        Vector2 across = new Vector2(tangent.y, -tangent.x) * Mathf.Sign(outLat - lat);
        return Mathf.Atan2(Vector2.Dot(fwd, across), Vector2.Dot(fwd, tangent)) * Mathf.Rad2Deg;
    }

    // Turn out on the throttle, as far round as the cars stopped ahead make it. No-op when there is nobody there to get
    // round, or no getting round them: then it is the curve laid down for it, and the wait behind them.
    // `within`: only for a car nearer than this (m, centre to centre).
    void StartSpinOut(float outLat, float within = ExitFitAheadM)
    {
        if (!exitWheelspin || !_spline.MovedByModel || _car == null || !_hasBody || _spline.track == null) return;
        float dir = Mathf.Sign(outLat - _bodyLat), room = Mathf.Abs(outLat - _bodyLat);
        float from = AngleOut(outLat), deg = -1f, nearest = float.MaxValue;
        var body = SpinBody;
        var cars = BoxCars();
        for (int i = 0; i < cars.Count; i++)
        {
            float gap = cars[i].distance - _bodyD, across = (cars[i].lateral - _bodyLat) * dir;
            if (gap <= 0.5f || gap > ExitFitAheadM || across > room) continue;   // behind me, or out in the lane
            float a = PitSpinOut.AngleToClear(gap, across, cars[i].halfAcross, body, from, SpinRollM,
                                              exitSpinClearanceM, Mathf.Max(exitSpinMinDeg, from), exitSpinMaxDeg);
            if (a < 0f) return;
            deg = Mathf.Max(deg, a);
            nearest = Mathf.Min(nearest, gap);
        }
        if (deg < 0f || nearest > within) return;
        _spinningOut = _tailOut = _pullingOut = true;
        _pulledOut = false;
        _spinDeg = deg;
        _spline.SetPitSpinOut(_bodyLat, outLat, deg, SpinAimM, exitAimSeconds);
    }

    // Steered out on grip: past the steepest point of its curve the car has the angle that takes it out, and the rest is
    // straightening up. From there it drives out as a car that slid its tail round does, on the throttle, instead of
    // keeping to the speed of the curve's tightest bend until the curve was done. Not before that takes it clear of every
    // car stopped ahead: until then it is the curve that was fitted round them.
    void DriveOutFromTheAngle(float myD, float outLat)
    {
        if (!_spline.MovedByModel || _car == null || !_hasBody || _spline.track == null || _pathFitsPaving) return;
        if (myD - _pathStartD + _pullOutLag - CarLagOnPit() < 0.5f * _pathLength) return;
        float dir = Mathf.Sign(outLat - _bodyLat), room = Mathf.Abs(outLat - _bodyLat), angle = AngleOut(outLat);
        if (angle < 3f) return;
        var body = SpinBody;
        var cars = BoxCars();
        for (int i = 0; i < cars.Count; i++)
        {
            float gap = cars[i].distance - _bodyD, across = (cars[i].lateral - _bodyLat) * dir;
            if (gap <= 0.5f || gap > ExitFitAheadM || across > room) continue;   // as StartSpinOut
            if (PitSpinOut.DriveOutClearance(gap, across, cars[i].halfAcross, body, angle, room, _car.SpeedMps, DriveOutAccel,
                                             SpinAimM, exitAimSeconds) < exitSpinClearanceM) return;
        }
        _spinningOut = true;
        _tailOut = false;
        _spinDeg = angle;
        _spline.SetPitSpinOut(_bodyLat, outLat, angle, SpinAimM, exitAimSeconds);
    }

    void SpinOut(float outLat)
    {
        float angle = AngleOut(outLat), left = _spinDeg - angle;
        if (_tailOut && left < 2f) _tailOut = false;
        _car.pitSpin = _tailOut ? SpinWheelspin : 0f;
        // Right of travel is + across pit road, and left is + for a heading.
        _car.pitSpinYawDeg = _tailOut ? -Mathf.Sign(outLat - _bodyLat) * PitSpinOut.YawRateDeg(left, exitSpinYawDeg, SpinDecelDeg) : 0f;
        // The brain goes where the car goes, and is handed the lane once the car is in it.
        _spline.lateralOffset = _bodyLat;
        if (_tailOut || Mathf.Abs(_bodyLat - outLat) > 0.3f || Mathf.Abs(angle) > 6f) return;
        EndSpinOut();
        _spline.lateralOffset = outLat;
        _pullingOut = false;
        _pulledOut = true;
        _spline.ClearPitLateralPath();
    }

    void EndSpinOut()
    {
        _spinningOut = _tailOut = false;
        if (_car != null) _car.pitSpin = _car.pitSpinYawDeg = 0f;
    }

    // Does a car stopped `gap` m ahead at `lat` stay clear of the way out I am turning on to, from how I stand now?
    bool SpinOutClears(float gap, float lat, float halfAcross)
    {
        float outLat = LaneLat(_lane), dir = Mathf.Sign(outLat - _bodyLat), angle = AngleOut(outLat);
        return PitSpinOut.Clearance(gap, (lat - _bodyLat) * dir, halfAcross, SpinBody, angle, _tailOut ? _spinDeg : angle,
                                    _tailOut ? SpinRollM : 0f) > FollowSideClearance * 0.5f;
    }

    void RejoinTrack()
    {
        EndSpinOut();
        _spline.pitParkDistance = -1f;   // never carry a stop line back onto the track
        _spline.LetGo(AISystem.Pit);
        _spline.ClearPitLateralPath();
        _pullingOut = false;
        _pulledOut = false;
        _lane = -1;
        _laneMoving = false;
        if (_ai != null) _ai.enabled = true;
        _state = State.Racing;
        if (pullOutOnly) Destroy(this);
    }

    // Watch for this car taking the chequer, then count the metres it runs on the main track after it — the
    // cool-down lap. Measured off the lap-distance wrap, so the line going past doesn't count as minus a lap.
    void TrackCoolDown()
    {
        if (!parkAfterRace) return;
        if (!_raceOver)
        {
            if (!RaceDirector.TookChequer(transform)) return;
            _raceOver = true;
            _coolDownMetres = 0f;
            _prevDist = -1f;
            // Already on the way in for a stop: make it the park.
            if (_state == State.HeadingToPit) _parking = true;
        }

        if (PitRoad.IsDrivingDown(_spline)) { _prevDist = -1f; return; }
        float d = _spline.DistanceOnTrack;
        if (_prevDist >= 0f)
        {
            float step = d - _prevDist;
            float half = _spline.TrackLength * 0.5f;
            if (step < -half) step += _spline.TrackLength;
            else if (step > half) step -= _spline.TrackLength;
            if (step > 0f) _coolDownMetres += step;
        }
        _prevDist = d;
    }

    // Bring this car straight in to park, with no cool-down lap of its own to run: the player's car, which the
    // player drove round the cool-down lap before the AI took it (RaceEndPitIn).
    public void ParkNow()
    {
        EndSpinOut();
        _raceOver = true;
        _coolDownMetres = float.MaxValue;
        _parking = true;
        _stoppedWide = false;
        _spline.Unpark();
        _cutting = _pullingOut = _pulledOut = _laneMoving = false;
        _crossWait = 0f;
        _noShallowCut = false;
        if (_spline != null) _spline.ClearPitLateralPath();
        _lane = -1;
        _state = State.HeadingToPit;   // on track it heads for the entry; on pit road it rolls on to the box
    }

    // In for a stop with the crew's work still to come or under way - not a cool-down park after the chequer, and
    // not done. PlayerPitService stands aside while this brain is running a stop on the player's car.
    public bool RunningServiceStop =>
        isActiveAndEnabled && !_parking && !_raceOver && _state != State.Racing && _state != State.Parked;

    // Stopped in the box with the crew at work on it - the part of a stop the fuel man (PitFuelMan) plays in.
    public bool InServiceStop => isActiveAndEnabled && _state == State.Servicing;

    // The crew fitting this car's tyres, for what the player's readout says about the stop (PlayerPitService); false
    // once they are on and the rest of the stop is bodywork.
    public bool FittingTyres => InServiceStop && !_tyresOn;
    public PitCrewBox Crew => _crew;

    // The player's fuel can was in this car at some point in the current stop, so it leaves with what they put in.
    bool _playerFuelled;

    // The human is taking the car back (DriveModeController, coming off Auto) part-way through a stop: drop it, so
    // nothing is left holding the car in the box or capping it on pit road, and the crew are not left working on
    // a car that has gone. The next time Auto has the car it decides afresh. A park after the chequer is left alone.
    public void ReleaseForHuman()
    {
        if (pullOutOnly) Destroy(this);
        // The gate is not stepped while the human drives. Left as it was, a stop made (or only started) under one caution,
        // or a restart the human drove through, kept the car out when they next pressed PIT: IN on the button, pit road
        // open, and the car went by the entry.
        _cautionGate.Forget();
        if (_raceOver || _parking || _state == State.Racing || _state == State.Parked) return;
        if (_state == State.Servicing && _crew != null) _crew.EndService();
        _crew = null;
        _repair.Stop();
        EndSpinOut();
        _stoppedWide = false;
        if (_spline != null)
        {
            _spline.Unpark();
            _spline.ResetSpeedLimits();
            _spline.LetGo(AISystem.Pit);
            _spline.ClearPitApproach();
        }
        _cutting = _pullingOut = _pulledOut = _laneMoving = false;
        if (_spline != null) _spline.ClearPitLateralPath();
        _lane = -1;
        _state = State.Racing;
    }

    // Put this car in its box this instant, parked for good: the race has been ended from the results screen
    // and whoever was still running a cool-down lap or rolling down pit road is simply there. No-op without
    // a box ladder to park in.
    public void ParkInBoxNow()
    {
        if (_spline == null || !PitLane.Configured) return;
        if (_state == State.Servicing && _crew != null) _crew.EndService();
        _crew = null;
        _repair.Stop();
        EndSpinOut();
        if (_ai != null) _ai.enabled = false;
        _raceOver = true;
        _parking = true;
        _stoppedWide = false;
        _state = State.Parked;
        _spline.ClearPitLateralPath();
        _spline.SnapToPitBox(PitLane.BoxDistance(BoxIndex, _spline.PitLength), PitLane.ParkLateral);
    }

    // Length (m) of the move between the driving line and the box strip (PitBoxPath), from this car's footprint and
    // the box ladder. `maxLength` > 0 caps it (the lane left to the exit).
    float BoxPathLength(float delta, float endMargin, float maxLength = 0f, float minLength = -1f)
    {
        Vector2 half = HalfExtents;
        float spacing = PitLane.Configured ? PitLane.Spacing : 0f;
        return Draftmaster.Sim.PitBoxPath.Length(delta, spacing, 2f * half.y, 2f * half.x + boxPathClearance,
                                                 boxPathAngleDeg, minLength >= 0f ? minLength : boxPathMinLength, maxLength, endMargin);
    }

    Vector2 HalfExtents
    {
        get
        {
            if (_collision == null) _collision = GetComponent<VehicleCollision>();
            return _collision != null ? _collision.halfExtents : new Vector2(1.25f, 2.5f);
        }
    }

    // The line a dynamic car runs up to its box on: alongside the box strip, boxApproachEdgeClearance clear of the cars
    // parked in the boxes it passes.
    float BoxApproachEdgeLat()
    {
        float park = PitLane.ParkLateral;
        float off = 2f * HalfExtents.x + boxApproachEdgeClearance;
        return Mathf.Abs(park) > off ? park - Mathf.Sign(park) * off : 0f;
    }

    // Shortest S-curve (m) a car that steers can make to move `across` m into its box: the smoothstep curve's tightest
    // bend (at its ends) is 6·across/length², held no tighter than boxCutTurnRadius. The box ladder's fit (PitBoxPath)
    // is for a car placed on its path, and asked for an 8 m curve for 5.5 m across - a 2 m turning circle.
    float DynamicBoxPathLength(float across) => Mathf.Sqrt(6f * Mathf.Abs(across) * Mathf.Max(1f, boxCutTurnRadius));

    // Length (m) of a gentle cut into the box, `across` m from where the car is, with the box before its own empty: the
    // curve at boxPathAngleDeg, shortened so it only starts once the car is clear past (tail past nose, and
    // exitClearAheadM) every car standing in - or on its way to - a box short of its own (BoxCars). Swept in past such a
    // car instead, the pit-lane ACC would see the cut cross it and stop the car beside it. 0 when the box before mine
    // is taken, or there is not room (`remaining` m to the box, `endMargin` short of it) for a cut longer than the
    // ladder-fitted one the car makes then - for a dynamic car, that is the run up the strip's edge and the short cut
    // from it, which needs DynamicBoxPathLength for the whole lane-to-box move here.
    float ShallowCutLength(float across, float endMargin, float remaining, bool dynamic)
    {
        if (!PitLane.Configured || !PitRoad.IsDrivingDown(_spline) || _spline.PitLength <= 0f || Mathf.Abs(across) < 0.01f) return 0f;
        float myBoxD = PitLane.BoxDistance(BoxIndex, _spline.PitLength);
        var cars = BoxCars();
        if (NeighbourBoxTaken(myBoxD, -1, cars)) return 0f;

        float carLen = 2f * HalfExtents.y;
        float myBodyD = _hasBody ? _bodyD : _spline.CentreDistanceOnPit;
        float cutEndD = myBoxD - endMargin;
        float len = PitBoxPath.GentleLength(across, boxPathAngleDeg, boxPathMinLength);
        for (int i = 0; i < cars.Count; i++)
        {
            float clearAt = cars[i].distance + carLen + exitClearAheadM;   // my centre here: past it
            if (cars[i].distance > myBoxD - 0.5f || clearAt <= myBodyD) continue;   // at/past my box, or behind me
            len = Mathf.Min(len, cutEndD - clearAt);
        }

        float ladder = BoxPathLength(across, endMargin);
        if (dynamic) ladder = Mathf.Max(ladder, DynamicBoxPathLength(across));
        return Mathf.Min(len, remaining - endMargin) > ladder + 0.5f ? len : 0f;
    }

    // Speed (m/s) to make a cut of `across` m over `length` m at: its tightest bend taken at boxCutLateralAccel.
    float BoxCutSpeedMps(float across, float length)
    {
        float kappa = 6f * Mathf.Abs(across) / Mathf.Max(0.25f, length * length);
        return kappa > 1e-4f ? Mathf.Sqrt(Mathf.Max(0.1f, boxCutLateralAccel) / kappa) : float.MaxValue;
    }

    // Biggest brain-to-car gap (m) CarLagOnPit believes. Past it the projection has found some other bit of pit road.
    const float MaxCarLagM = 12f;

    // How far (m) the brain's place down pit road has run ahead of where a dynamic car's centre actually is; 0 for a
    // kinematic car, which is placed where its brain says. On the main track SplineDriver pulls the brain back onto the
    // car every step (ResyncToCar); on pit road it only counts the car's speed, all of it, including what the car spends
    // going sideways into its box - and the car runs a couple of metres behind its steering point besides. Stopped by
    // the brain alone, every AI car (and the player's car on Auto) pulled up 2+ m short of its box.
    float CarLagOnPit()
    {
        if (!_spline.MovedByModel || !PitRoad.IsDrivingDown(_spline)) return 0f;
        if (!_spline.ProjectOntoPit(transform.position, out float carD, out _)) return 0f;
        float lag = _spline.CentreDistanceOnPit - carD;
        return Mathf.Abs(lag) <= MaxCarLagM ? lag : 0f;
    }

    // Where this car's body is down pit road (its centre, m) and across it, refreshed every step it is on pit road:
    // off the car itself for a dynamic car, which runs CarLagOnPit behind its brain - by a different amount for every
    // car, so two brains' distances put two cars a metre or two from where they really are to each other. Read by
    // the pit-lane ACC of the cars around it (PitLaneFollowCap).
    // Also how far the body reaches across the lane either side of its centre: its half width when square to the
    // lane, more when it stands at an angle - nosed into its box, or swinging out of it.
    bool _hasBody;
    float _bodyD, _bodyLat, _bodyHalfAcross;
    void UpdateBody()
    {
        _hasBody = PitRoad.IsDrivingDown(_spline) && _spline.PitLength > 0f;
        if (!_hasBody) return;
        _bodyD = _spline.CentreDistanceOnPit;
        _bodyLat = _spline.LateralOnTrack;
        Vector2 half = HalfExtents;
        _bodyHalfAcross = half.x;
        if (!_spline.ProjectOntoPit(transform.position, out float carD, out float carLat, out Vector2 tangent)) return;
        if (_spline.MovedByModel && Mathf.Abs(_bodyD - carD) <= MaxCarLagM)
        {
            _bodyD = carD;
            _bodyLat = carLat;
        }
        if (_spline.track != null)
        {
            Vector2 fwd = ((Vector2)_spline.track.transform.InverseTransformDirection(transform.right)).normalized;
            float cos = Mathf.Abs(Vector2.Dot(fwd, tangent));
            float sin = Mathf.Sqrt(Mathf.Max(0f, 1f - cos * cos));
            _bodyHalfAcross = half.y * sin + half.x * cos;
        }
    }

    // Another car's body on pit road, as UpdateBody measures it; its brain's when it has no pit brain running.
    // `sweepTo`: where across pit road it is on its way to (SweepTarget), NaN if it is holding its line. `halfAcross`:
    // how far its body reaches across the lane either side of `lateral`, as it stands; `halfWidth`, square to the lane.
    static void BodyOf(SplineDriver d, out float distance, out float lateral, out float sweepTo, out float halfAcross,
                       out float halfWidth)
    {
        var psc = d.GetComponent<PitStopController>();
        if (psc != null && psc.isActiveAndEnabled && psc._hasBody)
        {
            distance = psc._bodyD;
            lateral = psc._bodyLat;
            sweepTo = psc.SweepTarget();
            halfAcross = psc._bodyHalfAcross;
            halfWidth = psc.HalfExtents.x;
            return;
        }
        distance = d.CentreDistanceOnPit;
        lateral = d.LateralOnTrack;
        sweepTo = float.NaN;
        var vc = d.GetComponent<VehicleCollision>();
        halfAcross = halfWidth = vc != null ? vc.halfExtents.x : 1.25f;
    }

    // How far ahead (m) down pit road a stopped car can still shape the pull-out from the box - at least; a longer
    // pull-out (the next box down empty) looks as far down as it runs.
    const float ExitFitAheadM = 20f;

    // A car standing on pit road or its box strip, or one on its way to a box there, as the curves in and out of a box
    // are fitted past it: its body's centre down pit road (m), across it, and how far it reaches across either side.
    struct BoxCar
    {
        public float distance, lateral, halfAcross;
        public BoxCar(float distance, float lateral, float halfAcross)
        { this.distance = distance; this.lateral = lateral; this.halfAcross = halfAcross; }
    }
    static readonly List<BoxCar> s_boxCars = new List<BoxCar>();

    // Every other car standing on pit road (under PitLanes.MovingMph) - an AI car in its box or queuing, the
    // free-driven player (RaceObstacles, not RaceField) parked wherever they stopped - where its body actually is
    // (UpdateBody / BodyOf: a dynamic car parks nose in at an angle, its tail out towards the lane); and every AI car
    // on pit road on its way to its box, placed in that box as it will stand there, so a curve laid down now is not
    // laid through a box a car is about to stop in.
    List<BoxCar> BoxCars()
    {
        s_boxCars.Clear();
        if (_spline == null || !PitRoad.IsDrivingDown(_spline)) return s_boxCars;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null || d == _spline || !PitRoad.IsDrivingDown(d) || d.PitLength <= 0f) continue;
            BodyOf(d, out float dD, out float dLat, out _, out float dHalf, out float dBase);
            if (d.CurrentMph < PitLanes.MovingMph) s_boxCars.Add(new BoxCar(dD, dLat, dHalf));
            var psc = d.GetComponent<PitStopController>();
            if (PitLane.Configured && psc != null && psc.isActiveAndEnabled && psc.BoundForBox)
                s_boxCars.Add(new BoxCar(PitLane.BoxDistance(psc.BoxIndex, d.PitLength), PitLane.ParkLateral, dBase));
        }

        float reach = Mathf.Max(Mathf.Abs(PitLane.ParkLateral), PitWidth * 0.5f) + 3f;   // on pit road or its box strip
        float myHalf = HalfExtents.x;
        var humans = RaceObstacles.All;
        for (int i = 0; i < humans.Count; i++)
        {
            var p = humans[i];
            if (p == null || !p.isActiveAndEnabled || Mathf.Abs(p.SpeedMph) >= PitLanes.MovingMph) continue;
            if (!PitRoad.IsAlong(_spline, p.transform.position, p.SpeedMph, reach, out float pd, out float plat)) continue;
            s_boxCars.Add(new BoxCar(pd, plat, myHalf));
        }

        // A car retired to its pit box (AIRetirement) is out of RaceField with its driver switched off, but standing there
        // all the same: the cars in the boxes either side turned in and pulled out as if its box were empty, and hit it
        // (Texas, 2026-12-06).
        foreach (var t in AIRetirement.RetiredCars)
        {
            if (t == null || t == transform || !t.gameObject.activeInHierarchy) continue;
            if (!RetiredOnPit(t, reach, out float rd, out float rlat)) continue;
            s_boxCars.Add(new BoxCar(rd, rlat, myHalf));
        }
        return s_boxCars;
    }

    // Where a retired car stands on pit road, worked out once for as long as it stays put: BoxCars asks every step.
    struct RetiredSpot { public Vector3 at; public TrackBuilder track; public bool ok; public float reach, distance, lateral; }
    static readonly Dictionary<Transform, RetiredSpot> s_retiredSpots = new Dictionary<Transform, RetiredSpot>();
    bool RetiredOnPit(Transform car, float reach, out float distance, out float lateral)
    {
        if (!s_retiredSpots.TryGetValue(car, out var spot) || spot.track != _spline.track || spot.at != car.position || spot.reach != reach)
        {
            spot = new RetiredSpot { at = car.position, track = _spline.track, reach = reach };
            spot.ok = PitRoad.IsAlong(_spline, car.position, 0f, reach, out spot.distance, out spot.lateral);
            s_retiredSpots[car] = spot;
        }
        distance = spot.distance;
        lateral = spot.lateral;
        return spot.ok;
    }

    // A car still turning in to a box just down pit road from mine - moving, not yet stopped in it - and level with
    // me, past me, or close enough behind to be on me as I go (as ExitLane judges a car behind): the pull-out is
    // fitted to clear it where it WILL stand (BoxCars), and while it is still cutting across, its tail out in the lane,
    // the pull-out ran into its side and the two cars stuck there, side by side, with the field behind them stopped
    // (Josh, 2026-12-01). Out on the box strip it is in neither lane, so ExitLane / PitExitClear never saw it. Wait in
    // the box until it has stopped. Not a car stopped short of its box (queuing, or waiting on me): the pull-out is
    // fitted past where that one actually stands, and waiting on it could wait for ever.
    bool NeighbourPullingIn()
    {
        if (!PitLane.Configured || _spline == null || !PitRoad.IsDrivingDown(_spline) || _spline.PitLength <= 0f) return false;
        float myBoxD = PitLane.BoxDistance(BoxIndex, _spline.PitLength);
        float myD = _hasBody ? _bodyD : _spline.CentreDistanceOnPit;
        float reach = Mathf.Max(ExitFitAheadM, PitLane.Spacing + 2f * HalfExtents.y);
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null || d == _spline || !PitRoad.IsDrivingDown(d) || d.PitLength <= 0f) continue;
            if (d.CurrentMph < PitLanes.MovingMph) continue;
            var psc = d.GetComponent<PitStopController>();
            if (psc == null || !psc.isActiveAndEnabled || !psc.BoundForBox) continue;
            float ahead = PitLane.BoxDistance(psc.BoxIndex, d.PitLength) - myBoxD;
            if (ahead <= 0.5f || ahead > reach) continue;                 // its box is not one my pull-out passes
            BodyOf(d, out float dD, out _, out _, out _, out _);
            float behind = myD - dD;
            if (behind > Mathf.Max(exitYieldBehindM, d.CurrentMph * MphToMps * exitYieldSeconds)) continue;
            return true;
        }
        return false;
    }

    // On pit road and on its way to its box (not yet stopped in it): BoxCars puts it there already. That includes the
    // last metre or two it rolls once the stop line has caught it (held, the stop begun, still moving):
    // judged off the hold alone, a car in that moment was neither stopped nor bound for its box, and the car in the
    // box behind laid its pull-out as if that box were empty, drove up behind it and stood there until it left.
    bool BoundForBox => _spline != null && PitRoad.IsDrivingDown(_spline)
                        && (_state == State.HeadingToPit && !_spline.HeldOnPitRoad
                            || (_state == State.Servicing || _state == State.Parked) && _spline.CurrentMph >= PitLanes.MovingMph);

    // Is the box next to the one at `boxD` (m down pit road) taken - a car standing in it or on its way to it? `dir`
    // +1: the next box down the lane (the one a car pulling out passes); -1: the box before it (the one a car cutting
    // in passes). Only then does the move in or out of the box have to be fitted to the box ladder; with it empty the
    // car takes the gentle curve (boxPathAngleDeg), still fitted past any car standing further along.
    bool NeighbourBoxTaken(float boxD, int dir, List<BoxCar> cars)
    {
        if (!PitLane.Configured) return true;
        float reach = PitLane.Spacing + HalfExtents.y;
        for (int i = 0; i < cars.Count; i++)
        {
            float g = (cars[i].distance - boxD) * dir;
            if (g > 0.5f && g <= reach) return true;
        }
        return false;
    }

    // The longest pull-out from `fromLat` (the box) to `outLat` (the lane) that still gets past every car standing
    // ahead of this one (BoxCars) where it actually is (PitBoxPath.FitPast): its car width plus boxPathClearance
    // across from it, exitClearAheadM before the nose reaches its tail. +infinity when nothing ahead is in the way.
    // The free-driven player parks wherever they stop, and is what the car in the box behind used to pull out into
    // and stall against, waiting for the player to leave. A car sitting out in the lane itself is not one to fit round.
    // `pathLength`: the pull-out being fitted, so a long one looks as far down the lane as it runs.
    float ExitFitPastParked(float myBodyD, float fromLat, float outLat, List<BoxCar> cars, float pathLength)
    {
        float best = float.PositiveInfinity;
        float delta = outLat - fromLat;
        if (Mathf.Abs(delta) < 1e-3f || !PitRoad.IsDrivingDown(_spline)) return best;
        Vector2 half = HalfExtents;
        float horizon = Mathf.Max(ExitFitAheadM, pathLength + 2f * half.y + exitClearAheadM);
        for (int i = 0; i < cars.Count; i++)
        {
            var c = cars[i];
            best = Mathf.Min(best, ExitFitPast(c.distance - myBodyD, c.lateral, fromLat, delta, half, c.halfAcross, horizon));
        }
        return best;
    }

    // One car's say in ExitFitPastParked: `gap` m ahead (centre to centre), at `lat` across, its body reaching
    // `otherHalfAcross` m either side of `lat`.
    float ExitFitPast(float gap, float lat, float fromLat, float delta, Vector2 half, float otherHalfAcross, float horizon)
    {
        if (gap <= 0.5f || gap > horizon) return float.PositiveInfinity;
        float d = Mathf.Abs(delta);
        float toward = (lat - fromLat) * Mathf.Sign(delta);       // how far out towards the lane it sits from my box
        if (toward > d) return float.PositiveInfinity;           // out in the lane I am heading for: not one to pass
        float need = Mathf.Min(d, toward + half.x + Mathf.Max(half.x, otherHalfAcross) + boxPathClearance);
        float room = gap - 2f * half.y - exitClearAheadM;
        return PitBoxPath.FitPast(delta, need, room);
    }

    // ---- Two-lane pit road ------------------------------------------------------------------------------------

    float PitWidth => _spline != null && _spline.track != null ? _spline.track.PitDrivingWidth : 0f;
    bool TwoLanes => twoLanePitRoad && PitLanes.TwoLanes(PitWidth, PitLane.ParkLateral);
    float LaneLat(int lane) => twoLanePitRoad ? PitLanes.Lateral(lane, PitWidth, PitLane.ParkLateral) : 0f;

    // Every other car on pit road: where it is down the lane and across it, and the lane it says it is in.
    List<PitLanes.Car> PitCars()
    {
        s_pitCars.Clear();
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null || d == _spline || !PitRoad.IsDrivingDown(d) || d.PitLength <= 0f) continue;
            var psc = d.GetComponent<PitStopController>();
            s_pitCars.Add(new PitLanes.Car
            {
                distance = d.PitProgress01 * d.PitLength,
                lateral = d.lateralOffset,
                mph = d.CurrentMph,
                lane = psc != null && psc.isActiveAndEnabled ? psc.PitLaneIndex : -1,
                stopLine = d.pitParkDistance,
            });
        }
        return s_pitCars;
    }

    // A car in the box-side lane beside me - from a car length behind to a little ahead - that a cut across the lane
    // into my box would run into. `mph`: how fast it is going.
    bool BoxLaneCarBeside(float myD, out float mph)
    {
        mph = 0f;
        var cars = PitCars();
        float best = float.MaxValue;
        for (int i = 0; i < cars.Count; i++)
        {
            var c = cars[i];
            float g = c.distance - myD;
            if (g < -6f || g > 8f) continue;
            if (PitLanes.LaneOf(c, PitWidth, PitLane.ParkLateral) != PitLanes.BoxSide) continue;
            if (Mathf.Abs(g) < best) { best = Mathf.Abs(g); mph = c.mph; }
        }
        return best < float.MaxValue;
    }

    // Does a car in the box-side lane keep me from cutting across it to my box now? One beside me, or closing on me; after
    // MaxCrossWaitSeconds of waiting only one right alongside (the cars behind have had their chance to let me in); and
    // after three times that, nobody. One standing a little behind me is letting me in (WaitingToCross), so it is in
    // the way only for the first moment: each waiting for the other, neither ever went.
    bool BoxLaneBlocksCut(float myD)
    {
        if (_crossWait > 3f * MaxCrossWaitSeconds) return false;
        bool patient = _crossWait < MaxCrossWaitSeconds;
        float near = PitLanes.AlongsideM + 1f;
        var cars = PitCars();
        for (int i = 0; i < cars.Count; i++)
        {
            var c = cars[i];
            float g = c.distance - myD;
            if (g < -near || g > (patient ? 8f : near)) continue;
            if (PitLanes.LaneOf(c, PitWidth, PitLane.ParkLateral) != PitLanes.BoxSide) continue;
            if (g < -2f && c.mph < PitLanes.MovingMph && _crossWait > 1.5f) continue;
            return true;
        }
        return patient && BoxLaneCarClosing(myD);
    }

    // Fastest (m/s) a car goes sideways cutting into its box.
    const float MaxCutSidewaysMps = 8f;
    // How far (m) short of the strip's edge (BoxApproachEdgeLat) a dynamic car may be and still count as on it, for the cut.
    const float EdgeTolerance = 0.3f;
    // Longest (s) a car in the far lane waits for the box-side lane to clear before crossing it to its box anyway.
    const float MaxCrossWaitSeconds = 8f;
    float _crossWait;
    // Held in the far lane, short of its box, for a gap in the box-side lane to cross to it (_crossWait counts while it
    // is). The box-side cars behind let it in (PitLaneFollowCap).
    bool WaitingToCross => _state == State.HeadingToPit && !_cutting && _lane == PitLanes.FarSide && _crossWait > 0f;

    // On the far side of the box-side lane from the boxes, by more than a metre: a cut into the box from here crosses it.
    bool FarOfBoxLane(float lat) => (LaneLat(PitLanes.BoxSide) - lat) * Mathf.Sign(PitLane.ParkLateral) > 1f;

    // A car coming up behind me in the box-side lane faster than I am and too close to brake to my speed (at
    // pitFollowDecel) by pitFollowStopGap behind me - one a cut across that lane would be made in front of. Not a car
    // braking for a box short of where I am.
    bool BoxLaneCarClosing(float myD)
    {
        float myMps = Mathf.Max(0f, _spline.CurrentMph) * MphToMps;
        var cars = PitCars();
        for (int i = 0; i < cars.Count; i++)
        {
            var c = cars[i];
            float behind = myD - c.distance;
            if (behind <= 0f || behind > pitFollowHorizonM) continue;
            float vb = c.mph * MphToMps;
            if (vb <= myMps) continue;
            if (PitLanes.LaneOf(c, PitWidth, PitLane.ParkLateral) != PitLanes.BoxSide) continue;
            if (c.stopLine > 0f && c.stopLine < myD - PitLanes.AlongsideM) continue;
            float need = (vb * vb - myMps * myMps) / (2f * Mathf.Max(0.5f, pitFollowDecel)) + pitFollowStopGap;
            if (behind < need) return true;
        }
        return false;
    }

    // Where this car is moving across pit road to (m lateral), while it is: cutting into its box, changing lane, or
    // pulling out of its box. NaN when it is holding its line.
    float SweepTarget()
    {
        if (_state == State.HeadingToPit && _cutting) return PitLane.ParkLateral;
        if (_state == State.HeadingToPit && _laneMoving) return _laneTo;
        if (_state == State.Leaving && _pullingOut && _lane >= 0) return LaneLat(_lane);
        return float.NaN;
    }

    // Over to the lane this car is driving, as an S-curve over the distance rolled (PitBoxPath), latched when it
    // starts and started again if the lane changes on the way.
    // toBox: m left to this car's box. A dynamic car in the box-side lane runs the last boxApproachEdgeM of it up the
    // edge of the box strip (BoxApproachEdgeLat), so the cut it has to steer into its box is a car's width, not a lane.
    // edgeBy: m left in which that run up the edge has to be reached, before the cut from it into the box must start -
    // the move out to the edge is shortened to make it (no shorter than a car can steer, DynamicBoxPathLength), and
    // a move already under way that would finish too late is started again from where the car is.
    void SteerToLane(float myD, float toBox = float.MaxValue, float edgeBy = float.MaxValue)
    {
        float target = LaneLat(_lane < 0 ? PitLanes.BoxSide : _lane);
        bool toEdge = false;
        if (toBox < boxApproachEdgeM && (_lane < 0 || _lane == PitLanes.BoxSide))
        {
            float edge = BoxApproachEdgeLat();
            if (Mathf.Abs(edge) > Mathf.Abs(target) && Mathf.Sign(edge) == Mathf.Sign(PitLane.ParkLateral)) { target = edge; toEdge = true; }
        }
        if (_laneMoving && Mathf.Abs(target - _laneTo) > 0.01f) _laneMoving = false;
        float edgeFit = toEdge && edgeBy < float.MaxValue
            ? Mathf.Max(Mathf.Max(DynamicBoxPathLength(target - _spline.lateralOffset), boxPathMinLength * 0.5f), edgeBy)
            : float.MaxValue;
        if (_laneMoving && toEdge && _laneStartD + _laneLength - myD > edgeFit + 1f) _laneMoving = false;
        if (!_laneMoving)
        {
            EndEdgePath();
            if (Mathf.Abs(target - _spline.lateralOffset) < 0.02f) { _spline.lateralOffset = target; return; }
            _laneMoving = true;
            _laneFrom = _spline.lateralOffset;
            _laneTo = target;
            _laneStartD = myD;
            _laneLength = Mathf.Max(boxPathMinLength, FormationLanes.PullOutLength(Mathf.Abs(target - _laneFrom), laneChangeAngleDeg, 0f, 0f));
            if (toEdge) _laneLength = Mathf.Min(_laneLength, edgeFit);
            // A dynamic car moving out to the edge steers for the move from where it is, as on the cut into the box
            // (SetPitLateralPath): aimed off the brain's point, metres ahead, it ran 3 m and more behind the move,
            // got to its box still out in the lane and threw itself in at 50 degrees.
            if (toEdge && _spline.MovedByModel)
            {
                _spline.SetPitLateralPath(_laneFrom, _laneTo, _laneStartD - SplineDriver.PathPointAheadOfCentre - CarLagOnPit(), _laneLength);
                _edgePath = true;
            }
        }
        float run = myD - _laneStartD;
        _spline.lateralOffset = PitBoxPath.Lateral(_laneFrom, _laneTo, run, _laneLength);
        if (run >= _laneLength) { _laneMoving = false; EndEdgePath(); }
    }

    // The move out to the strip's edge laid down as the car's steering path (SteerToLane); dropped when it is done.
    bool _edgePath;
    void EndEdgePath()
    {
        if (!_edgePath) return;
        _edgePath = false;
        if (!_cutting) _spline.ClearPitLateralPath();
    }

    // Pit-lane ACC: nothing else paces a car down here (the racing brain is parked), so without this a car
    // drives the lane's speed profile straight into whoever is stopped or queuing ahead. Sets this
    // controller's speed limit, which outranks every other on pit road and is cleared back on the track.
    // horizon = how far ahead an obstacle still matters (m). On the run to the box that is the distance
    // left to the box: cars parked beyond it are in their own boxes, not in the way.
    void PitLaneFollowCap(float horizon = float.MaxValue)
    {
        if (!PitRoad.IsDrivingDown(_spline) || _spline.PitLength <= 0f) return;
        float myBrainD = _spline.PitProgress01 * _spline.PitLength;
        // Measured body to body (UpdateBody / BodyOf), not brain to brain.
        float myD = _hasBody ? _bodyD : _spline.CentreDistanceOnPit;
        float myLat = _hasBody ? _bodyLat : _spline.LateralOnTrack;
        float reach = Mathf.Min(pitFollowHorizonM, horizon);
        // ...and the lateral I am on my way to as well: moving out to the strip's edge, I close on the tail of a car
        // already on it ahead, turning into its box.
        float mySweep = SweepTarget();
        float myLo = myLat, myHi = myLat;
        if (!float.IsNaN(mySweep)) { myLo = Mathf.Min(myLat, mySweep); myHi = Mathf.Max(myLat, mySweep); }
        // A dynamic car in the box-side lane on its way to its box is going out to the strip's edge (SteerToLane): a
        // car running up the edge ahead is in its way already. The two lines are only a car's width and a few
        // centimetres apart, and passing it there the car caught up on it as it moved out, at twice its speed.
        if (_state == State.HeadingToPit && !_cutting && _spline.MovedByModel && (_lane < 0 || _lane == PitLanes.BoxSide))
        {
            float edge = BoxApproachEdgeLat();
            if (Mathf.Abs(edge) > 0.01f) { myLo = Mathf.Min(myLo, edge); myHi = Mathf.Max(myHi, edge); }
        }
        // Where my body reaches across the lane: as it stands now (at an angle, further than its half width), and
        // square along the rest of the move it is making.
        float myBase = HalfExtents.x;
        float myHalf = _hasBody ? _bodyHalfAcross : myBase;
        float myMin = Mathf.Min(myLat - myHalf, myLo - myBase), myMax = Mathf.Max(myLat + myHalf, myHi + myBase);

        // In the box-side lane, on the way to my box (not leaving): a car waiting to cross ahead of me is let in.
        bool letIn = _state == State.HeadingToPit && !_cutting && TwoLanes && (_lane < 0 || _lane == PitLanes.BoxSide);

        // No foe → no cap (200 lets SplineDriver's own pit pace govern). A Min() ratchet here would latch a one-off
        // slow-down for the rest of the lane. Otherwise the tightest any car ahead in my way sets - not only the
        // nearest: a car two ahead standing on the brakes is in my way before the one between us has answered it.
        float cap = 200f;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null || d == _spline || !PitRoad.IsDrivingDown(d) || d.PitLength <= 0f) continue;
            float rough = d.PitProgress01 * d.PitLength - myBrainD;
            if (rough < -MaxCarLagM || rough > reach + MaxCarLagM) continue;
            BodyOf(d, out float dD, out float dLat, out float sweepTo, out float dHalf, out float dBase);
            float g = dD - myD;
            if (g <= 0.5f || g > reach) continue;                          // level with me, or past my box
            // In my lane, or on its way across it: a car cutting from the far lane into its box, or pulling out of
            // its box, is in my way from the moment it sets off, not once it is already in front of me. Judged only by
            // where it was, a car crossing to its box was invisible to the one coming up the box-side lane behind,
            // which drove on at pit speed and into its side (the field parking after the race, Josh 2026-11-29).
            float lo = dLat, hi = dLat;
            if (!float.IsNaN(sweepTo)) { lo = Mathf.Min(dLat, sweepTo); hi = Mathf.Max(dLat, sweepTo); }
            // How far each body reaches across the lane: further than its half width where it stands at an angle, as
            // a car nosed into its box (or swung out of it) does. Judged as if square, a car parked crooked half out
            // of its box was "in its box" to the car driving past it, which drove into its tail.
            float dMin = Mathf.Min(dLat - dHalf, lo - dBase), dMax = Mathf.Max(dLat + dHalf, hi + dBase);
            // Pulling out of my box past a car stopped in the next box down: my sweep runs from the box I am leaving,
            // which is level with its box, so judged by where I am now and everywhere I am going it was always "in my
            // way" - and the ACC stopped me part-way out, angled at full lock against its tail, until it left (Josh,
            // 2026-12-01). The pull-out is fitted to clear it (ExitFitPastParked); what matters is where that curve
            // has me by the time my nose reaches its tail.
            if (float.IsNaN(sweepTo) && d.CurrentMph < PitLanes.MovingMph && PullOutClears(myBrainD, g, dLat, dHalf))
                continue;
            float stopGap = pitFollowStopGap;
            if (myMax + 0.2f < dMin || myMin - 0.2f > dMax)                 // parked on the strip, not in my lane
            {
                var dPsc = letIn ? d.GetComponent<PitStopController>() : null;
                if (dPsc == null || !dPsc.isActiveAndEnabled || !dPsc.WaitingToCross) continue;
                stopGap = Mathf.Max(stopGap, crossYieldGapM);               // ...but waiting to cross it: let it in
            }
            cap = Mathf.Min(cap, FollowCapMph(g - stopGap, d.CurrentMph));
        }
        SpeedLimitMph = cap;
    }

    // Margin (m) between two bodies side by side that the pit-lane ACC counts as clear (PitLaneFollowCap's overlap test).
    const float FollowSideClearance = 0.2f;

    // Pulling out of my box: does the pull-out curve have me clear of a car stopped `gap` m ahead (centre to centre)
    // at `lat` across, its body reaching `halfAcross` either side, by the time my nose gets to its tail? The curve
    // only moves further across from there, so a car it clears then is never in my way. Read off my body's place on
    // the curve (a dynamic car runs CarLagOnPit behind its brain), square to the lane - the corner nearest it is the
    // nose's, which an angle out of the box only moves away from it. Already alongside: where my body is now.
    bool PullOutClears(float myBrainD, float gap, float lat, float halfAcross)
    {
        // Still asked once the pull-out is done (_pulledOut): it is the brain that has finished it, metres ahead of a
        // dynamic car's body, which can still be swung across the lane - and stood there, held by the queue beside it
        // (Texas, 2026-12-06), with the far lane clear ahead and filling up behind.
        if (_state != State.Leaving || !(_pullingOut || _pulledOut) || _lane < 0) return false;
        float myHalfW = HalfExtents.x, halfLen = HalfExtents.y;
        float toTail = gap - 2f * halfLen;   // m my centre rolls before my nose reaches its tail
        if (_spinningOut && (toTail > 0f || _stoodInExit < ExitStandoffSeconds)) return SpinOutClears(gap, lat, halfAcross);
        float myLat, myReach;
        if (toTail > 0f)
        {
            // Laid down where the body's centre runs it (SetPitLateralPath), from CarLagOnPit as it was then.
            float rolled = myBrainD - _pathStartD + _pullOutLag - CarLagOnPit() + toTail;
            myLat = PitBoxPath.Lateral(_pathFrom, LaneLat(_lane), rolled, _pathLength);
            myReach = myHalfW;
        }
        else
        {
            myLat = _hasBody ? _bodyLat : _spline.LateralOnTrack;
            myReach = _hasBody ? _bodyHalfAcross : myHalfW;
            // Stood beside it a while, centimetres short of clear: roll on, the curve only takes me further off it. It cannot
            // leave its box with me level, so with each waiting for the other the two of them stood there, and everybody
            // behind them, for the rest of the race (Daytona, 2026-12-27).
            if (_stoodInExit >= ExitStandoffSeconds) { myLat = LaneLat(_lane); myReach = myHalfW; }
        }
        return Mathf.Abs(myLat - lat) > myReach + halfAcross + FollowSideClearance;
    }

    // How far (m) short of the pit entry a car coming in starts to pace itself off the cars already on pit road.
    const float PitEntryFollowM = 250f;
    // How far (m) across from pit road a car on the run-in can be: what is taken off the straight-line distance to a car
    // on it, so that one just ahead but off to the side is not read as further up the road than it is.
    const float PitEntryFollowSideM = 15f;

    // The run-in to pit road (`toEntry` m short of the entry) paced off the cars already on the start of it, as the
    // pit-lane ACC paces the cars on it: the racing brain only sees the track, and the run-in's own plan only the
    // lane's speeds. At Texas pit road starts on the apron at 100 mph, and with the field coming in to park after the
    // race a car came onto it at that speed 70 m behind one already down to 18 mph, and could not stop.
    // Measured straight across: where on pit road the car will join it depends on the venue (at Texas it drops onto the
    // lane 80 m along it), and the chord is never longer than the road. Not down the way the car is pointing, bar close
    // to: from turn 3 at Texas a car 250 m up the road is mostly off to one side, read as a few metres ahead, and a car
    // on its way in stood on the brakes from 136 to 87 mph in the turn (soak 2026-12-22).
    void PitEntryFollowCap(float toEntry)
    {
        if (toEntry > PitEntryFollowM) return;
        float headingDeg = transform.eulerAngles.z - _spline.angleOffsetDeg + (_spline.spriteFacesUp ? 90f : 0f);
        Vector2 fwd = new Vector2(Mathf.Cos(headingDeg * Mathf.Deg2Rad), Mathf.Sin(headingDeg * Mathf.Deg2Rad));
        Vector2 me = transform.position;
        float cap = float.MaxValue;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null || d == _spline || !PitRoad.IsDrivingDown(d) || d.PitLength <= 0f) continue;
            if (d.HeldOnPitRoad || d.parkedHold) continue;                   // stopped in its box, off the lane
            if (d.PitProgress01 * d.PitLength > PitEntryFollowM) continue;  // well down pit road, nowhere near the entry
            Vector2 to = (Vector2)d.transform.position - me;
            float g = Vector2.Dot(to, fwd);
            if (g <= 0.5f) continue;
            g = Mathf.Max(g, to.magnitude - PitEntryFollowSideM);
            // Braking at the run-in's own rate, not the gentler one of pit road: that asked for 30 mph off at once, 250 m out.
            cap = Mathf.Min(cap, FollowCapMph(g - pitFollowStopGap, d.CurrentMph, Mathf.Max(pitFollowDecel, _spline.pitEntryDecelMps2)));
        }
        if (cap < float.MaxValue) _spline.CapPitApproach(cap);
    }

    // Pit-lane ACC, against one car `room` m short of where I would stop behind it, going `leadMph`: no faster than I
    // can still brake to its speed from at pitFollowDecel by then; and no faster than I could stop from in that room
    // plus the distance it needs to stop at pitFollowHardDecel, braking as hard myself after pitFollowReactionS (the
    // Gipps safe speed) - whatever it does next, I do not reach it. Inside the stop gap, slower than it, to drop back.
    float FollowCapMph(float room, float leadMph) => FollowCapMph(room, leadMph, pitFollowDecel);

    float FollowCapMph(float room, float leadMph, float decel)
    {
        if (room < 0f) return Mathf.Max(0f, leadMph + room * 2f);
        float leadMps = Mathf.Max(0f, leadMph) * MphToMps;
        float comfy = Mathf.Sqrt(leadMps * leadMps + 2f * Mathf.Max(0.5f, decel) * room);
        float b = Mathf.Max(0.5f, pitFollowHardDecel), bt = b * Mathf.Max(0f, pitFollowReactionS);
        float safe = -bt + Mathf.Sqrt(bt * bt + 2f * b * room + leadMps * leadMps);
        return Mathf.Min(comfy, safe) / MphToMps;
    }

    // A moving pit-lane car within exitYieldBehindM behind the box (or level with it) blocks the pull-out.
    // Stationary neighbours servicing in adjacent boxes don't count.
    bool PitExitClear()
    {
        if (!PitRoad.IsDrivingDown(_spline) || _spline.PitLength <= 0f) return true;
        float myD = _spline.PitProgress01 * _spline.PitLength;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null || d == _spline || !PitRoad.IsDrivingDown(d) || d.PitLength <= 0f) continue;
            if (d.CurrentMph < 2f) continue; // parked/servicing — not traffic
            float rel = myD - d.PitProgress01 * d.PitLength; // + = they're behind me
            if (rel > -3f && rel < exitYieldBehindM) return false;
        }
        return true;
    }

    void RecordPit()
    {
        var hist = GetComponent<PitHistory>();
        if (hist == null) hist = gameObject.AddComponent<PitHistory>();
        int lap = RacePositionTracker.Instance != null ? RacePositionTracker.Instance.LapOf(transform) : 0;
        hist.Record(lap);
    }

    // A race of known length, with the leader on its last lap: nobody comes in now - the stop costs more than it can
    // win back. The PIT call a dead engine makes (DriveModeController) holds off then too.
    public static bool LastLapOfRace
    {
        get
        {
            var director = RaceDirector.Instance;
            return director != null && director.isActiveAndEnabled && director.raceLaps > 0
                   && RaceDirector.Progress01 >= 1f - 1f / director.raceLaps;
        }
    }

    // The engine has quit: the race tank run completely dry (PlayerVehicleController.FuelDry), or the engine blown
    // (PlayerVehicleController.EngineBlown). Either way the car can only coast, and the player's car on Auto comes in.
    bool EngineDead => (_fuel != null && _fuel.Planned && _fuel.IsEmpty) || (_car != null && _car.EngineBlown);

    bool WantsPit()
    {
        if (PitRoad.IsDrivingDown(_spline)) return false;

        // A restart is coming, under the caution or with the green waved and this car not over the line yet, and the car
        // is too damaged to take it.
        bool caution = RaceStart.IsCaution;
        bool beforeRestart = caution || _cautionGate.RestartLapHold;
        bool damaged = beforeRestart && MustPitBeforeRestart;

        // A race with a known length: nobody comes in on the last lap — the stop costs more than it can win back.
        var director = RaceDirector.Instance;
        bool knownRace = director != null && director.isActiveAndEnabled && director.raceLaps > 0;
        bool repairs = damaged || (caution && WantsCautionRepair);
        if (!repairs && LastLapOfRace) return false;

        // Around a caution (CautionPitGate): under it, only with pit road open, on a pass of the entry made before it
        // shuts, and once per caution (bar a stop the driver has asked for); nobody from the green being signalled until over the restart line. A badly damaged
        // car comes in regardless while the caution lasts.
        if (!_cautionGate.MayPit(caution, FullCourseCaution.PitRoadOpen, ToPitEntry(), FullCourseCaution.PitRoadOpenMetresLeft,
                                 damaged, FullCourseCaution.LeaderPickedUp, called: StopRequested))
            return false;
        // ...and decided on the run in to the entry - a car a lap away when pit road opens would otherwise still be
        // heading in after it has shut, on the green-flag lap.
        if (beforeRestart && !NearPitEntry()) return false;

        if (repairs || StopRequested) return true;

        // The player's car on Auto: their stops are theirs to call. Unasked, it comes in only once its engine has quit.
        if (driverCallsStops) return EngineDead;

        // Fuel: in once the tank is down to the last lap or so and won't make the finish - the same call the crew chief
        // makes for the player's car (FuelPlan.ChiefCallsStop). With a stop required (TrackConditions.FuelRequiredStops)
        // a tank no longer lasts the race; a car that only ever came in for tyres could run itself dry.
        if (_fuel != null && _fuel.Planned)
        {
            float progress = RaceDirector.Progress01;
            float lapsLeft = knownRace && progress >= 0f ? director.raceLaps * (1f - progress) : -1f;
            // A lap more in hand than the chief's call: on an apron oval a car that can't get down through the pack
            // waves the stop off and comes round again (SplineDriver.PitEntryWavedOff), and must not run dry doing it.
            float callAt = Draftmaster.Sim.FuelPlan.AiCallLaps(lapsLeft, _fuel.capacityLitres, _fuel.LitresPerLapFull, aiFuelCallLaps);
            if (Draftmaster.Sim.FuelPlan.ChiefCallsStop(_fuel.fuelLitres, _fuel.LitresPerLapFull, lapsLeft, callAt,
                    lapsToStageCaution: caution || director == null ? -1f : director.LapsToStageCaution))
                return true;
        }

        // A stage caution: anybody who cannot make the finish on what is in the tank stops now, while it costs no track
        // position to speak of. After the last one that is everybody, and a full tank still takes a stop more (FuelPlan). The same under any other caution in a race with stages for a car that cannot reach the next
        // stage end (or the finish): a wreck late in the stage does for the stage's own caution, and the field that stayed
        // out under it came in one by one under green and lost the pack (Daytona, 2026-12-27). Not one that has just filled
        // up, for a stage longer than any tank.
        if (caution && knownRace && director.FinalStageFrom > 0 && _fuel != null && _fuel.Planned)
        {
            float toFinish = _fuel.LitresPerLapFull * director.raceLaps * (1f - Mathf.Max(0f, RaceDirector.Progress01));
            float toStage = director.LapsToStageCaution;
            float need = RaceDirector.StageCaution || toStage < 0f ? toFinish
                       : _fuel.LitresPerLapFull * (toStage + Draftmaster.Sim.FuelPlan.StageCautionLaps);
            if (_fuel.fuelLitres < need && _fuel.fuelLitres < 0.9f * _fuel.capacityLitres) return true;
        }

        // Demo guarantee: pit once a set time into the race even on fresh tyres, so stops are always visible —
        // but not in a race too short for a stop to make sense, and not once fuel makes a stop part of the race
        // (TrackConditions.FuelRequiredStops): 30-55 s after the green is the end of lap 1 at Texas, the whole field
        // diving for pit road out of a three-wide pack (Josh, 2026-11-30).
        bool forceAllowed = forcedPit && TrackConditions.FuelRequiredStops <= 0
                            && (!knownRace || director.raceLaps >= forcedPitMinRaceLaps);
        if (forceAllowed && !_forcedDone && _greenTime >= 0f && Time.time - _greenTime >= _forcedThreshold)
            return true;

        // Damage: under caution any of it is repaired (above); under green, only once the car is badly bent
        // (greenRepairDamage, off for the field by default).
        if (!caution && _bodywork != null && greenRepairDamage > 0f && _bodywork.DamageLevel >= greenRepairDamage) return true;

        // A tyre gone (TireModel.BlownTyre): in for a new set.
        if (_tires != null && _tires.BlownTyre >= 0) return true;

        // Strategy: pit when the tyres are worn past this car's threshold - under caution, well before they would be
        // due under green.
        if (!tyreStops || _tires == null) return false;
        float avgWear = 0.5f * (_tires.FrontWear + _tires.RearWear);
        return avgWear >= (caution ? _threshold * cautionWearShare : _threshold);
    }

    // How much making this pass of the pit entry matters (0..1, PitLaneMove.Urgency): fuel to come round again, or not. A
    // car on a blown tyre never has the time.
    public float EntryUrgency01
    {
        get
        {
            if (_tires != null && _tires.BlownTyre >= 0) return 1f;
            float lap = _spline != null ? _spline.TrackLength : 0f, toEntry = lap > 0f ? ToPitEntry() : float.MaxValue;
            if (_fuel == null || !_fuel.Planned || _fuel.LitresPerLapFull <= 0f || toEntry >= float.MaxValue) return 0f;
            return Draftmaster.Sim.PitLaneMove.Urgency(_fuel.fuelLitres / _fuel.LitresPerLapFull, toEntry / lap);
        }
    }

    // On the run in to the pit entry: inside the approach lead, plus room to start it.
    bool NearPitEntry()
    {
        float toEntry = ToPitEntry();
        return toEntry > pitEntryWindow && toEntry <= DecideWithinM;
    }

    // Under a caution, how near the pit entry (m) a car has to be before it decides on a stop (NearPitEntry): a stop
    // booked by then is taken on this pass.
    public float DecideWithinM => pitApproachLeadM + 150f;

    // Road (m) from here to the pit entry; infinite with no track.
    float ToPitEntry()
    {
        var tb = _spline.track;
        float lap = _spline.TrackLength;
        if (tb == null || tb.track == null || lap <= 0f) return float.MaxValue;
        return Mathf.Repeat(tb.track.PitEntryDistanceOnLap - _spline.DistanceOnTrack, lap);
    }
}
