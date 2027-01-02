using System;
using System.Collections.Generic;
using Draftmaster.Sim;
using UnityEngine;

// The pace/safety car. Waits at the pit exit until the field comes out behind it, leads it round one
// formation lap at a fixed cruise pace, then dives
// into the pit lane and parks. Rides a kinematic SplineDriver on the main spline; this component only
// caps its pace, counts the lap, triggers the pit-in, blinks its roof light and despawns afterwards.
//
// It parks at the END of pit road, just short of the pit exit line in the box-side lane, past the last box (box 0) -
// so it drives down the lane past the boxes to get there - and is hidden once parked.
//
// Sent back out for a full-course caution (DeployForCaution, from FullCourseCaution): it pulls out of where it parked
// at the end of pit road and out of the pit exit, then crawls round low on the inside line
// while the field drives past it on the outside - until the restart leader (PickupLeader, kept up to date by
// FullCourseCaution) comes up behind it. Then it moves up onto the racing line in front of the leader and runs cruise
// pace on a fixed plan (CautionRules.PitsOpenPass): round to pit road once with pit road open (PitRoadOpen - the one
// chance to stop), and the next time it comes to the pit entry it closes the field up and pits exactly as at the end
// of the pace lap, and the green waves at the line. (It used to be put straight onto the track ahead of the leader -
// it appeared out of nowhere - and to stay out for as long as anything was stopped on the track.)
[RequireComponent(typeof(SplineDriver))]
public class SafetyCar : MonoBehaviour
{
    [Tooltip("Constant pace around the formation lap (mph).")]
    public float cruiseMph = 60f;
    [Tooltip("Fraction of a full lap that must be covered before the car is allowed to pit. Guards against an early trigger.")]
    [Range(0.5f, 1f)] public float minLapFractionBeforePit = 0.8f;
    [Tooltip("The shortest first pass to the pit entry (fraction of a lap) that counts as a pace lap. Shorter, and the car goes round once more before it pits.")]
    [Range(0f, 1f)] public float minFirstPassFraction = 0.5f;
    [Tooltip("Commit to the pit lane when within this distance (m) of the authored pit-entry node — the same continuous merge an AI pit stop uses. Lane-flipping anywhere else snaps onto the nearest pit-spline point, which past the entry means driving across the pit wall.")]
    public float pitEntryWindow = 20f;
    [Tooltip("Seconds after pit-in before the safety car may be hidden. It is hidden once it has also parked at the end of pit road (or after parkHideBackstopSeconds, parked or not).")]
    public float despawnAfterPitSeconds = 6f;
    [Tooltip("Backstop (s): hide the safety car this long after pit-in even if it has not reached its parking spot (stuck behind pit traffic).")]
    public float parkHideBackstopSeconds = 90f;
    [Tooltip("Park with the car's centre this far (m) short of the pit exit line (the end of the speed limit), in the box-side lane, past box 0.")]
    public float parkShortOfPitExitM = 10f;
    [Tooltip("The exit-end parking spot must be at least this far (m, centre to centre) past box 0, so the car leaving box 0 gets by it. Short of that, it parks at the entrance end instead (parkGapBeforeFirstBox).")]
    public float parkMinPastBox0M = 9f;
    [Tooltip("Fallback only (no room past box 0, or a one-lane pit road): park this far (m) before the box nearest the pit entrance.")]
    public float parkGapBeforeFirstBox = 4f;

    [Header("Close-up / peel-away")]
    [Tooltip("When this far (m) or less before the start/finish line — or before the pit entry it is about to take, " +
             "whichever comes first — the field bunches up into tight rows AND the pace car begins peeling away (true " +
             "to life). Measured to the pit entry too because a track whose pit road opens well before the line had " +
             "the pace car dive in before it ever reached the zone, and the field got no close-up at all.")]
    public float closeUpDistanceM = 500f;
    [Tooltip("Pace (mph) the pace car accelerates to through the close-up zone, pulling AWAY from the leader so it opens a clear gap and reaches the pit lane before the green. Must exceed cruiseMph or the field rear-ends it.")]
    public float peelAwayMph = 95f;

    // True while the pace car is in the close-up zone near the line: the field packs into tight two-wide rows
    // (read by FormationControllers via FormationDirector) while the pace car simultaneously peels away to the pit.
    public bool ClosingUp { get; private set; }
    // True once the pace car has committed to the pit lane. The field still forms up behind the new leader until
    // FormationDirector waves the green near the line.
    public bool Pitted => _pitting;

    [Header("Traffic")]
    [Tooltip("The pace car drives its own pace, but never faster than it could stop from behind a car in its lane — a car that got out ahead of it, spun in front of it, or the human. Braking (mph/s) it may call on to do that.")]
    public float trafficBrakeMphPerSec = 30f;
    [Tooltip("Metres ahead scanned for a car in the pace car's lane.")]
    public float trafficScanM = 80f;
    [Tooltip("Coming round again while the tail of the field is still filing out of the pit lane (a short track's extra pace lap), the pace car stops this far (m) short of where it joined - which is just past the pit exit - until the lane is empty. A car merging out appears on the track a few metres ahead of it, too late to brake for.")]
    public float pitExitHoldM = 40f;

    [Header("Waiting for the field")]
    [Tooltip("The pace car eases off when the field behind it has broken up — the widest gap between two consecutive " +
             "cars behind the leader (m, centre to centre). Under this it runs its cruise pace. A human on pole drives " +
             "off first and sits on the pace car's bumper; without this the train behind never got back to them.")]
    public float waitGapStartM = 30f;
    [Tooltip("Widest gap (m) in the field at which the pace car is down to waitMinMph.")]
    public float waitGapFullM = 90f;
    [Tooltip("Pace (mph) the pace car slows to while the field is badly strung out. Never stops: the lap still ends.")]
    public float waitMinMph = 35f;
    [Tooltip("How fast (mph/s) the pace car changes pace while waiting, so the leader behind it is never made to stab the brakes.")]
    public float waitSlewMphPerSec = 4f;
    [Tooltip("Gentlest braking (mph/s) a car closing on the pace car is assumed to manage. The pace car never waits " +
             "slower than a car coming up behind could get down to at this rate before reaching it, and picks up pace " +
             "to stay ahead of one that couldn't — a human on pole is often still flat out chasing it down when the " +
             "field behind them breaks up.")]
    public float waitFollowerBrakeMphPerSec = 8f;

    [Header("Leading the field out")]
    [Tooltip("At the start of the formation lap the pace car waits at the pit exit and only pulls away as the first car " +
             "of the field comes down pit road at it: never faster than keeps that car this far behind (m, along the " +
             "road, centre to centre) once it is up to speed, and only as early as that car could not otherwise slow " +
             "to the pace car's speed at waitFollowerBrakeMphPerSec. Once a car is out on the track the pace car eases " +
             "up to cruise. It used to set off once a car was rolling within 60 m in a straight line, and was 100 m up " +
             "the road by the time anybody left pit road.")]
    public float leadOffStationM = 30f;
    [Tooltip("Speed (mph) a car must be doing to count as coming out — a car parked in its box doesn't.")]
    public float leadOffRollingMph = 3f;
    [Tooltip("Backstop (s): set off this long after the formation lap begins whatever the field is doing.")]
    public float leadOffTimeoutSeconds = 30f;

    [Header("Caution: out of the pits to pick up the leader")]
    [Tooltip("Pace (mph) the safety car crawls round at on the inside after it leaves the pits under a caution, until the restart leader comes up behind it.")]
    public float huntMph = 40f;
    [Tooltip("How far (m) in from the inside limit of the road (where a car's centre may go) the safety car crawls while the field goes by on the outside.")]
    public float huntEdgeInsetM = 0.4f;
    [Tooltip("Sideways rate (m/s) the safety car moves down to the inside after the pit exit, and back up onto the racing line once it has the leader.")]
    public float huntSlewPerSec = 1.5f;
    [Tooltip("The restart leader this close (m) behind it, the safety car moves up onto the racing line in front of it and picks up its cruise pace: the leader is coming down to its speed, and the field behind the leader with it.")]
    public float pickupRangeM = 120f;
    [Tooltip("No move up onto the line while another car is alongside, or up to this far (m) ahead in another lane.")]
    public float pickupSideClearM = 12f;
    [Tooltip("...or while a car between it and the leader is coming by this much (mph) faster than it - it is passing, not following.")]
    public float pickupPassingMph = 10f;
    [Tooltip("Having picked the leader up, the safety car holds its crawl until the leader is this close behind (m, centre to centre) and only then picks up cruise pace - the leader comes down onto it at cruise or less, so a safety car already away at cruise left it parked at the end of its approach, 40-odd metres back.")]
    public float pickupTuckInM = 38f;
    [Tooltip("...or until this long (s) after the pickup, whatever the leader is doing.")]
    public float pickupTuckInSeconds = 20f;
    [Tooltip("Backstop (s): with no leader found by then (everybody pitting, nobody running), the safety car moves up onto the line and leads whoever is behind it.")]
    public float huntTimeoutSeconds = 150f;
    [Tooltip("Steepest angle (deg) of the pull-out from the parked spot on the box strip to the driving lane of pit road.")]
    public float pitOutLaneAngleDeg = 8f;
    [Tooltip("The safety car waits in its parked spot while a car is coming down pit road within this far (m) behind it.")]
    public float pitOutWaitBehindM = 35f;

    [Header("Caution: waiting for the field")]
    [Tooltip("About to bring the field to the green, with several cars further than this (m) short of their places in the two-wide line-up (or still on pit road), the safety car stays out for another lap.")]
    public float restartStrungOutM = 400f;
    [Tooltip("...at most this many times in one caution.")]
    public int maxExtraCautionLaps = 1;
    [Tooltip("A big wreck (CautionRules.BigWreckCars or more in long repairs as pit road shuts): up to this many laps are added to the caution there and then so they can rejoin the field, and none later.")]
    public int maxRepairLaps = 2;

    [Header("Roof light")]
    public Color rooflightColor = new Color(1f, 0.55f, 0f, 1f);
    public float blinkInterval = 0.35f;
    public Vector3 rooflightLocalOffset = new Vector3(0f, 0.6f, 0f);
    public float rooflightSize = 0.6f;

    // Fired once, the instant the car commits to pit entry. The green itself waits for the leader to reach the line
    // (FormationDirector).
    public event Action OnPitEntry;

    // True from DeployForCaution until the car next pits.
    public bool CautionLap => _caution;
    // Metres covered since the car came out (the formation lap), or since it picked up the leader (a caution).
    public float Travelled => _travelled;
    // Under a caution, pit road is open: from the pickup until the field has been by pit road once
    // (CautionRules.PitsOpenUntil). Closed while it is still out picking up the leader, and on the green-flag lap.
    public bool PitRoadOpen => _caution && _stage == CautionStage.Leading && !_pitting && _travelled < _pitsOpenUntil;
    // The next time by it pits and the field goes green: pit road has shut and any laps added for repairs are run.
    public bool OneToGo => _caution && _stage == CautionStage.Leading && _repairLapsSet
                           && _travelled >= _pitsOpenUntil + _repairLaps * _spline.TrackLength;
    // ...and it has said so: the field was together for the green (or no more laps may be added for it), so this is the
    // lap it pits on, whatever happens behind. Until then the field is told pit road is closed, not that the green is next
    // time by - an extra lap for a strung-out field was being added near the end of a lap that had been announced as the
    // last (Texas on the phone, 2026-12-16). Once said, it stands (StaysOutForTheField adds nothing).
    public bool GreenNextTimeBy => OneToGo && _greenAnnounced;
    // How much further (m) the safety car runs before pit road shuts; 0 while it is shut.
    public float PitRoadOpenMetresLeft => PitRoadOpen ? _pitsOpenUntil - _travelled : 0f;

    // How far (m) it has to run to the pass of the pit entry it will take, counting any laps still to go round first: 0
    // once it is in, -1 when that is not known (no pit entry, or still picking up the leader).
    public float MetresToPitIn
    {
        get
        {
            if (_pitting) return 0f;
            float lap = _spline != null ? _spline.TrackLength : 0f;
            if (lap <= 0f || _pitEntryDistance < 0f || !_hasPrev || PickingUp) return -1f;
            float floor = PitFloor(lap);
            if (floor == float.MaxValue) return -1f;
            return CautionRules.MetresToPitIn(lap, _travelled, Mathf.Repeat(_pitEntryDistance - _spline.DistanceOnTrack, lap), floor);
        }
    }

    // The car this caution's safety car is out to pick up: the head of the restart order on the track (set by
    // FullCourseCaution). Until it has it (PickingUp), every other car drives past the safety car on the outside.
    [NonSerialized] public Transform PickupLeader;
    // Under a caution, still on its way out of the pits or crawling on the inside waiting for the leader.
    public bool PickingUp => _caution && _stage != CautionStage.Leading;
    // A car that drives past the safety car rather than keeping station off it, while it is picking the leader up:
    // everybody but the leader, and any car that has got ahead of the leader since the flag (CautionRules.MayPassSafetyCar).
    // So does a car waved round for a lap back, once it has the leader.
    public bool PassableBy(Transform car)
    {
        if (_caution && CautionLineup.IsPassingTheField(car)) return true;
        if (!PickingUp || car == null || car == PickupLeader) return false;
        var rt = RacePositionTracker.Instance;
        if (rt == null || !rt.TryRaceDistance(PickupLeader, out float leader) || !rt.TryRaceDistance(car, out float mine)) return true;
        return CautionRules.MayPassSafetyCar(mine, leader);
    }

    // How far (m) into the race the safety car is, on the field's own scale (RacePositionTracker): from the leader it picked
    // up, and what it has covered since. False until it has one.
    float _raceDistanceAtPickup = -1f;
    public bool TryRaceDistance(out float distance)
    {
        distance = _raceDistanceAtPickup + _travelled;
        return _caution && _stage == CautionStage.Leading && _raceDistanceAtPickup >= 0f;
    }
    // Seconds from the caution to picking up the leader (-1 not yet), and whether the backstop called it instead.
    public float PickupSeconds { get; private set; } = -1f;
    public bool PickupTimedOut { get; private set; }
    public SplineDriver Driver => _spline;

    enum CautionStage { Leading, PitOut, Hunting }
    CautionStage _stage = CautionStage.Leading;
    float _cautionTime;
    bool _pitOutRolling;
    float _pitOutFrom, _pitOutTo, _pitOutStartD, _pitOutLength;
    float _huntLat;
    bool _lettingBy;     // on the inside for a car waved round
    bool _awaitTuckIn;   // picked up the leader, still at crawl until it is tucked in behind
    bool _parkedAtExit;  // its parking spot is the box-side lane at the end of pit road (not the entrance fallback)
    float _sincePitIn;

    SplineDriver _spline;
    bool _caution;
    float _cautionPitFloor;   // metres it must cover since the pickup before it may pit
    float _pitsOpenUntil;     // metres since the pickup that pit road stays open for
    int _extraCautionLaps;    // laps added for a field not together for the green
    bool _loggedStrungGreen;  // "going green strung out" logged for this caution
    bool _greenAnnounced;     // "green next time by" shown for this caution (GreenNextTimeBy)
    bool _repairLapsSet;      // pit road has shut, and the laps to add for repairs are decided
    int _repairLaps;
    float _travelled;
    float _prevDist;
    bool _hasPrev;
    // How far it is from where this car actually joined the lap round to the pit entry. The floor below is
    // held under this, so the first arrival at the entry is the one it takes.
    float _firstPassDistance = -1f;
    float _joinedAt;   // where it came onto the track, just past the pit exit
    bool _pitting;
    float _pitEntryDistance;
    float _despawnTimer;
    float _paceMph = -1f; // cruise, eased down while the field is strung out
    bool _ledOff;         // the field has come out to it at the start of the formation lap
    float _leadOffWait;
    static readonly List<float> s_behind = new List<float>();

    SpriteRenderer _light;
    float _blinkTimer;
    bool _lightOn;

    // The pace car's speed limit (mph). Its alone, so it is worked out in place: cruise, then whatever holds it lower.
    float SpeedLimitMph
    {
        get => _spline.SpeedLimitOf(AISystem.SafetyCar);
        set => _spline.SetSpeedLimit(AISystem.SafetyCar, value);
    }

    // How far off its line the pace car is (m): its alone too.
    float TacticalOffset
    {
        get => _spline.TacticalOffset;
        set => _spline.SetTacticalOffset(AISystem.SafetyCar, value);
    }

    void Awake()
    {
        _spline = GetComponent<SplineDriver>();
        // Drive the main spline at cruise, once round, and DON'T auto-rejoin from the pit — we park there.
        SpeedLimitMph = cruiseMph;
        _spline.loop = true;
        _spline.autoPitExit = false;
        _spline.freezeUntilFormation = true;
        TacticalOffset = 0f;
    }

    void Start()
    {
        BuildRoofLight();

        // Pit-in triggers on PROXIMITY to the authored entry node, not on accumulated travel. The old
        // travel-arc trigger measured from pitExitDistance, but the car actually spawns at pitExitDistance
        // + safetyCarStartOffset (FormationDirector) and the min-lap floor could push the trigger further
        // still — firing PAST the entry, where the lane flip snaps across the pit wall.
        _pitEntryDistance = (_spline.track != null && _spline.track.track != null)
            ? _spline.track.track.PitEntryDistanceOnLap
            : -1f;
    }

    void FixedUpdate()
    {
        BlinkLight();

        // Down pit road to its spot at the end of the lane - stepped whatever the phase, since the green usually
        // waves while it is still on its way down.
        if (_pitting) { StepPitIn(); return; }

        if (!RaceStart.UnderSafetyCar) return;
        SpeedLimitMph = cruiseMph;
        _spline.aiMinDecelMphPerSec = 0f;

        // A caution: out of the pits, then round on the inside until the leader comes up behind.
        if (_caution) _cautionTime += Time.fixedDeltaTime;
        if (_caution && _stage == CautionStage.PitOut) { StepPitOut(); return; }
        if (_caution && _stage == CautionStage.Hunting) { StepHunt(); return; }
        // A car waved round for a lap back is coming by: down to the inside for it, like the field.
        if (_caution && !ClosingUp && CautionLineup.WavedCarComingBy(transform, _spline.CentreDistanceOnTrack, _spline.TrackLength))
        {
            if (!_lettingBy) _huntLat = _spline.UntacticalLateral + TacticalOffset;
            _lettingBy = true;
            HoldInside(Time.fixedDeltaTime);
        }
        else
        {
            _lettingBy = false;
            // Picked the leader up: back up from the inside onto the racing line in front of it.
            if (TacticalOffset != 0f)
                TacticalOffset = Mathf.MoveTowards(TacticalOffset, 0f, huntSlewPerSec * Time.fixedDeltaTime);
        }

        // Accumulate distance covered on the main spline (ignore once we've dived into the pit).
        float lap = _spline.TrackLength;
        float cur = _spline.DistanceOnTrack;
        if (_hasPrev && lap > 0f)
        {
            float delta = cur - _prevDist;
            if (delta < -lap * 0.5f) delta += lap;   // forward wrap past start/finish
            else if (delta > lap * 0.5f) delta -= lap;
            if (delta > 0f) _travelled += delta;
        }
        if (!_hasPrev && lap > 0f && _pitEntryDistance >= 0f)
        {
            // Where it starts is not the start/finish line: FormationDirector puts it out at the pit exit
            // plus an offset, which is already some way round. The lap it has to cover before it may pit is
            // therefore the arc from HERE to the pit entry, and a flat fraction of a full lap can be longer
            // than that arc — at which point the car sails past the entry it was aiming for and paces a
            // second lap to come back to it. That is the extra formation lap.
            _firstPassDistance = _pitEntryDistance - cur;
            if (_firstPassDistance < 0f) _firstPassDistance += lap;
        }
        if (!_hasPrev) _joinedAt = cur;

        _prevDist = cur;
        _hasPrev = true;

        // Close-up: within closeUpDistanceM of the start/finish line, the field concertinas up tight
        // (ClosingUp tells the FormationControllers to pack into rows behind a slowed front row) while the pace car ACCELERATES
        // to peelAwayMph and dives for the pit — opening a clear gap so it's off the racing surface before the green.
        // Slowing here (the old behaviour) just let the bunched field pile onto it. Guarded by _travelled so the car
        // doesn't bolt off the line if it happens to spawn inside the zone (at most a quarter lap, so a short track
        // whose whole lap is barely longer than the zone still gets one).
        if (_caution && !_repairLapsSet && _travelled >= _pitsOpenUntil) SetRepairLaps(lap);
        if (_caution && !_greenAnnounced && OneToGo
            && (_extraCautionLaps >= maxExtraCautionLaps || !CautionLineup.AboutToSettle && !CautionLineup.StrungOut(restartStrungOutM, 26f, 9f, out _)))
            _greenAnnounced = true;
        bool wasClosingUp = ClosingUp;
        ClosingUp = false;
        if (lap > 0f && _travelled > Mathf.Min(closeUpDistanceM, 0.25f * lap))
        {
            float toLine = Mathf.Repeat(StartFinishDistance - cur, lap); // forward to the next start/finish crossing
            // The pit entry counts only on the pass it will actually pit on (the floor below is met by then).
            float toPit = float.MaxValue;
            if (_pitEntryDistance >= 0f)
            {
                toPit = Mathf.Repeat(_pitEntryDistance - cur, lap);
                if (_travelled + toPit < PitFloor(lap)) toPit = float.MaxValue;
            }
            // Under caution the line only counts on the run in to the pit entry it will take (every other lap it
            // is just the line).
            if (_caution && !CautionRules.OnRunIn(lap, toPit)) toLine = toPit = float.MaxValue;
            if (Mathf.Min(toLine, toPit) <= closeUpDistanceM
                && !(_caution && !wasClosingUp && StaysOutForTheField(lap, toPit)))
            {
                ClosingUp = true;
                SpeedLimitMph = Mathf.Max(peelAwayMph, cruiseMph);
            }
        }

        // Before the close-up, wait for a field that has broken up behind the leader. In the close-up the pace
        // car peels away whatever the field is doing.
        if (_paceMph < 0f) _paceMph = cruiseMph;
        float followerFloor = 0f;
        // Under caution the field is strung out round the whole lap when it comes out: waiting for it would crawl.
        // The train catches up (FormationController's far catch-up) while the car runs cruise.
        float wantMph = ClosingUp || _caution ? cruiseMph : WaitingPace(out followerFloor);
        // Just picked up the leader: hold the crawl until it has tucked in behind.
        if (_awaitTuckIn && _caution && !ClosingUp)
        {
            if (_cautionTime - PickupSeconds >= pickupTuckInSeconds || LeaderWithin(pickupTuckInM)) _awaitTuckIn = false;
            else wantMph = Mathf.Min(huntMph, cruiseMph);
        }
        _paceMph = Mathf.MoveTowards(_paceMph, wantMph, waitSlewMphPerSec * Time.fixedDeltaTime);
        _paceMph = Mathf.Max(_paceMph, Mathf.Min(followerFloor, cruiseMph));
        if (!ClosingUp) SpeedLimitMph = Mathf.Min(SpeedLimitMph, _paceMph);

        // Dive in as the car reaches the entry node, once it's covered enough of the lap. The floor is the
        // authored fraction OR the arc from where this car joined to the entry, whichever is shorter, so it
        // always fires on the first pass. It is still a floor — a car that spawned yards short of the entry
        // does not pit off the line — it just cannot be set past the point it is guarding any more.
        if (_pitEntryDistance >= 0f && lap > 0f && _travelled >= PitFloor(lap))
        {
            float gap = _pitEntryDistance - cur;
            if (gap < 0f) gap += lap;
            if (gap <= pitEntryWindow) PitIn();
        }

        // Under caution the cars in the pit lane are making stops, not filing out behind it: don't wait for them.
        if (!_pitting) { YieldToTraffic(); if (!_caution) HoldForPitExit(lap, cur); }
        if (!_pitting && !_caution && !_ledOff) HoldUntilTheFieldComesOut();
    }

    // The start of the formation lap: sit at the pit exit until the field is coming out behind, then lead it away
    // at the speed of the car coming out, and hand over to the normal pace once a car is out on the track.
    void HoldUntilTheFieldComesOut()
    {
        _leadOffWait += Time.fixedDeltaTime;
        float want = LeadOffPace(out bool carOnTrack);
        if (_leadOffWait >= leadOffTimeoutSeconds || carOnTrack)
        {
            _ledOff = true;
            // Ease up to cruise from the speed it is leading the field out at, rather than jump to it and run off.
            _paceMph = Mathf.Clamp(_spline.CurrentMph, Mathf.Min(waitMinMph, cruiseMph), cruiseMph);
            return;
        }
        SpeedLimitMph = Mathf.Min(SpeedLimitMph, want);
    }

    // The slowest the pace car may go and still stay ahead of every car rolling out of the pits at it: a car closing
    // must be able to slow to the pace car's speed at waitFollowerBrakeMphPerSec before it is leadOffStationM behind.
    // Gaps are along the road - down the rest of pit road, then up the track from where the lane rejoins it - since
    // a straight line across from pit road says nothing about how soon a car gets here. carOnTrack: a field car is
    // already out of the pits behind the pace car.
    float LeadOffPace(out bool carOnTrack)
    {
        carOnTrack = false;
        bool anyOnTrack = false;
        float lap = _spline.TrackLength;
        if (lap <= 0f) return 0f;
        float myC = _spline.CentreDistanceOnTrack;
        bool hasExit = _spline.TryGetPitExit(out float exitMain, out _, out float exitPit);
        // From a car about to leave pit road to the pace car: the rest of the lane, then the main track from the rejoin.
        float exitToMe = hasExit ? Mathf.Repeat(myC - exitMain, lap) : 0f;
        if (exitToMe > lap * 0.5f) exitToMe = 0f;
        float brake = Mathf.Max(1f, waitFollowerBrakeMphPerSec) * PackAvoidance.MphToMps;
        float want = 0f;

        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null || d == _spline || !d.isActiveAndEnabled) continue;
            if (Mathf.Abs(d.TrackLength - lap) > 0.5f) continue;
            if (PitRoad.IsDrivingDown(d))
            {
                if (hasExit) Consider(Mathf.Max(0f, exitPit - d.CentreDistanceOnPit) + exitToMe, d.CurrentMph, false);
            }
            else Consider(Mathf.Repeat(myC - d.CentreDistanceOnTrack, lap), d.CurrentMph, true);
        }
        var humans = RaceObstacles.All;
        var track = _spline.track;
        for (int i = 0; i < humans.Count; i++)
        {
            var p = humans[i];
            if (p == null || !p.isActiveAndEnabled || p.ObstacleTrack != track) continue;
            if (PitRoad.IsUnder(track, p.transform.position))
            {
                if (hasExit && _spline.ProjectOntoPit(p.transform.position, out float pd, out _))
                    Consider(Mathf.Max(0f, exitPit - pd) + exitToMe, p.SpeedMph, false);
            }
            else Consider(Mathf.Repeat(myC - p.TrackDistance, lap), p.SpeedMph, true);
        }
        carOnTrack = anyOnTrack;
        return Mathf.Min(want * PackAvoidance.MpsToMph, cruiseMph);

        void Consider(float back, float mph, bool onTrack)
        {
            if (mph < leadOffRollingMph || back <= 0f || back >= lap * 0.5f) return;
            if (onTrack) anyOnTrack = true;
            float v = mph * PackAvoidance.MphToMps - Mathf.Sqrt(2f * brake * Mathf.Max(0f, back - leadOffStationM));
            if (v > want) want = v;
        }
    }

    // Round again before the field is all out of the pit lane: stop short of the pit exit until it is.
    void HoldForPitExit(float lap, float cur)
    {
        if (lap <= 0f || _travelled < lap * 0.5f) return;
        bool anyInLane = false;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count && !anyInLane; i++)
            anyInLane = drivers[i] != null && drivers[i] != _spline && drivers[i].isActiveAndEnabled && PitRoad.IsDrivingDown(drivers[i]);
        if (!anyInLane) return;
        float toHold = Mathf.Repeat(_joinedAt - pitExitHoldM - cur, lap);
        if (toHold > lap * 0.5f) return;   // already past it
        float brake = trafficBrakeMphPerSec * PackAvoidance.MphToMps;
        float v = Mathf.Sqrt(2f * brake * toHold) * PackAvoidance.MpsToMph;
        if (v >= SpeedLimitMph) return;
        SpeedLimitMph = v;
        if (v < _spline.CurrentMph) _spline.aiMinDecelMphPerSec = trafficBrakeMphPerSec;
    }

    // Where the painted start/finish line is along the main spline — not necessarily its distance 0.
    float StartFinishDistance => _spline.track != null && _spline.track.track != null ? _spline.track.track.startFinishDistance : 0f;

    // Distance the car must have travelled before it may pit: the authored fraction OR the arc from where this car
    // joined to the entry, whichever is shorter. Unless that arc is too short to be a pace lap at all - where the
    // pit entry is barely round the corner from where the car joins, it was in again before the field was out of
    // the pit lane - and then it goes round once more.
    float PitFloor(float lap)
    {
        if (_caution) return _cautionPitFloor;
        float pitFloor = lap * minLapFractionBeforePit;
        if (_firstPassDistance > 0f)
        {
            float firstPass = Mathf.Max(0f, _firstPassDistance - pitEntryWindow);
            pitFloor = firstPass >= lap * minFirstPassFraction ? Mathf.Min(pitFloor, firstPass) : firstPass + lap;
        }
        return pitFloor;
    }

    // Cruise, or slower while the field behind is strung out: eased from cruise at waitGapStartM down to waitMinMph
    // at waitGapFullM of the widest gap between two consecutive cars on the track behind the leader. The leader's own
    // gap to the pace car is not counted — it is meant to sit a long way back. Cars still filing down the pit lane
    // are not counted until they are out. followerFloor: the slowest the pace car may go without a car closing on it
    // from behind having to brake harder than waitFollowerBrakeMphPerSec to keep off it.
    float WaitingPace(out float followerFloor)
    {
        float floorMps = 0f;
        float len = _spline.TrackLength;
        followerFloor = 0f;
        if (len <= 0f) return cruiseMph;
        float myC = _spline.CentreDistanceOnTrack;
        float brake = Mathf.Max(1f, waitFollowerBrakeMphPerSec) * PackAvoidance.MphToMps;
        s_behind.Clear();

        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null || d == _spline || PitRoad.IsDrivingDown(d) || !d.isActiveAndEnabled) continue;
            if (Mathf.Abs(d.TrackLength - len) > 0.5f) continue;
            AddBehind(Mathf.Repeat(myC - d.CentreDistanceOnTrack, len), d.CurrentMph);
        }
        var humans = RaceObstacles.All;
        for (int i = 0; i < humans.Count; i++)
        {
            var p = humans[i];
            if (p == null || !p.isActiveAndEnabled || p.ObstacleTrack != _spline.track) continue;
            AddBehind(Mathf.Repeat(myC - p.TrackDistance, len), p.SpeedMph);
        }
        followerFloor = floorMps * PackAvoidance.MpsToMph;
        if (s_behind.Count < 2) return cruiseMph;

        s_behind.Sort();
        float widest = 0f;
        for (int i = 1; i < s_behind.Count; i++) widest = Mathf.Max(widest, s_behind[i] - s_behind[i - 1]);
        float t = Mathf.Clamp01((widest - waitGapStartM) / Mathf.Max(1f, waitGapFullM - waitGapStartM));
        return Mathf.Lerp(cruiseMph, Mathf.Min(waitMinMph, cruiseMph), t);

        // Only cars behind (a car out ahead of the pace car is YieldToTraffic's business, not part of the train).
        void AddBehind(float back, float mph)
        {
            if (back <= 0f || back >= len * 0.5f) return;
            s_behind.Add(back);
            // v_me >= v_follower - sqrt(2·a·room): the follower sheds the difference before it runs out of room. A car
            // holding station a few lengths back leaves the pace car room to keep easing off with it.
            const float halfLength = 2.4f, standoff = 4f;
            float clear = Mathf.Max(0f, back - 2f * halfLength - standoff);
            float v = Mathf.Max(0f, mph) * PackAvoidance.MphToMps - Mathf.Sqrt(2f * brake * clear);
            if (v > floorMps) floorMps = v;
        }
    }

    // Nothing is supposed to be in front of the pace car, but when something is it must not be driven into.
    // Same safe-speed rule the formation field uses (PackAvoidance): the fastest speed it can still stop from
    // behind whatever is in its lane, if that car braked as hard as it could.
    void YieldToTraffic()
    {
        float len = _spline.TrackLength;
        if (len <= 0f) return;
        float myC = _spline.CentreDistanceOnTrack;
        float myLat = _spline.LateralOnTrack;
        const float halfLength = 2.4f, halfWidth = 1f, laneMargin = 0.35f, standstill = 1f, reaction = 0.12f;
        float brake = trafficBrakeMphPerSec * PackAvoidance.MphToMps;
        float safe = float.MaxValue;

        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null || d == _spline || PitRoad.IsDrivingDown(d) || !d.isActiveAndEnabled) continue;
            if (Mathf.Abs(d.TrackLength - len) > 0.5f) continue;
            Consider(PackAvoidance.SignedGap(d.CentreDistanceOnTrack, myC, len), d.LateralOnTrack, d.CurrentMph);
        }
        var humans = RaceObstacles.All;
        for (int i = 0; i < humans.Count; i++)
        {
            var p = humans[i];
            if (p == null || !p.isActiveAndEnabled || p.ObstacleTrack != _spline.track) continue;
            Consider(PackAvoidance.SignedGap(p.TrackDistance, myC, len), p.TrackLateral, p.SpeedMph);
        }

        if (safe >= SpeedLimitMph) return;
        SpeedLimitMph = safe;
        if (safe < _spline.CurrentMph) _spline.aiMinDecelMphPerSec = trafficBrakeMphPerSec;

        void Consider(float gap, float lat, float mph)
        {
            if (gap <= 0f || gap > trafficScanM) return;
            if (Mathf.Abs(lat - myLat) >= 2f * halfWidth + 2f * laneMargin) return;
            float clear = gap - 2f * halfLength - standstill;
            float v = PackAvoidance.SafeSpeedMps(clear, Mathf.Max(0f, mph) * PackAvoidance.MphToMps, brake, brake, reaction)
                      * PackAvoidance.MpsToMph;
            if (v < safe) safe = v;
        }
    }

    // Back out for a full-course caution. From where it parked at the end of pit road it drives out of the pit exit,
    // and crawls round on the inside until it picks up the leader (PickupLeader); from there it leads
    // the field round to pit road once with pit road open, and pits the next time by (PlanFromPickup). Only a car that
    // is not on pit road at all (a track with no pit lane) is put on the track at `distance` (main-spline metres) and
    // leads from there, as it used to.
    public void DeployForCaution(float distance)
    {
        if (_spline == null) _spline = GetComponent<SplineDriver>();
        gameObject.SetActive(true);
        float lap = _spline.TrackLength;

        _caution = true;
        _pitting = false;
        ClosingUp = false;
        _travelled = 0f;
        _hasPrev = false;
        _firstPassDistance = -1f;
        _paceMph = cruiseMph;
        _despawnTimer = despawnAfterPitSeconds;
        _cautionTime = 0f;
        _raceDistanceAtPickup = -1f;
        PickupSeconds = -1f;
        PickupTimedOut = false;
        _awaitTuckIn = false;

        _spline.Unpark();
        TacticalOffset = 0f;
        _spline.ClearPitApproach();
        _spline.aiMinDecelMphPerSec = 0f;

        if (_pitEntryDistance < 0f && _spline.track != null && _spline.track.track != null)
            _pitEntryDistance = _spline.track.track.PitEntryDistanceOnLap;
        _cautionPitFloor = float.MaxValue;   // set at the pickup (PlanFromPickup)
        _extraCautionLaps = 0;
        _loggedStrungGreen = false;
        _greenAnnounced = false;
        _pitsOpenUntil = 0f;

        if (_spline.PitLength > 0f && PitRoad.HasTurnedIn(_spline))
        {
            // Parked (or still rolling to its spot) at the end of pit road: drive out from there. It rejoins the
            // track at the pit exit as any car leaving the pits does (SplineDriver.autoPitExit, the continuous merge).
            _stage = CautionStage.PitOut;
            _pitOutRolling = false;
            _spline.usePitLane = true;
            _spline.autoPitExit = true;
            SpeedLimitMph = 0f;
            return;
        }

        _stage = CautionStage.Leading;
        PickupSeconds = 0f;
        _spline.usePitLane = false;
        _spline.spawnInPit = false;
        _spline.lateralOffset = 0f;
        SpeedLimitMph = cruiseMph;
        _spline.speed = cruiseMph * PackAvoidance.MphToMps;
        _spline.startDistance = lap > 0f ? Mathf.Repeat(distance, lap) : distance;
        _spline.PlaceAtStartDistance();
        PlanFromPickup(_spline.startDistance);
    }

    // The caution's plan from here, where the safety car has the leader: pit road open until the field has been by it
    // once, then in at the pit entry the time after. Travel is counted from here.
    void PlanFromPickup(float at)
    {
        float lap = _spline.TrackLength;
        float toEntry = _pitEntryDistance >= 0f && lap > 0f ? Mathf.Repeat(_pitEntryDistance - at, lap) : -1f;
        _cautionPitFloor = CautionRules.PitInFloor(lap, toEntry);
        if (_cautionPitFloor < 0f) _cautionPitFloor = float.MaxValue;   // no pit entry: it never pits (as before)
        _pitsOpenUntil = CautionRules.PitsOpenUntil(lap, toEntry);
        _repairLapsSet = false;
        _repairLaps = 0;
        _travelled = 0f;
        _hasPrev = false;
    }

    // Pit road has just shut: how long the caution has left to run. After a big wreck, long enough for the cars in their
    // boxes to be mended and back with the field - decided now, before anybody is told the green is next time by. With
    // laps added here none are added later (Texas, 2026-12-07: the restart was put off twice and went without them anyway).
    void SetRepairLaps(float lap)
    {
        _repairLapsSet = true;
        if (_cautionPitFloor == float.MaxValue) return;
        int cars = PitBodyRepair.CarsOver(CautionLineup.LongRepairSeconds, out float longest);
        float toPitIn = _cautionPitFloor - _travelled + lap * 0.5f;
        _repairLaps = CautionRules.ExtraLapsForRepairs(cars, longest, toPitIn, lap, cruiseMph * PackAvoidance.MphToMps, maxRepairLaps);
        if (_repairLaps <= 0) return;
        _cautionPitFloor += _repairLaps * lap;
        _extraCautionLaps = maxExtraCautionLaps;
        Debug.Log($"[Caution] {_repairLaps} lap(s) added: {cars} cars in for long repairs, the longest {longest:0} s to go");
    }

    // Under a caution, the run in to the green is about to start (`toPit` m short of the pit entry it would take). With
    // the field not together - a late pit stop still on its way round to the tail - it stays out and leads another lap.
    // True = staying out.
    bool StaysOutForTheField(float lap, float toPit)
    {
        if (!CautionLineup.StrungOut(restartStrungOutM, 26f, 9f, out string why)) return false;   // FormationController.paceCarGap / targetGap
        if (_extraCautionLaps >= maxExtraCautionLaps || _greenAnnounced)
        {
            if (!_loggedStrungGreen)
            {
                _loggedStrungGreen = true;
                Debug.Log($"[Caution] going green with the field strung out ({(_greenAnnounced && _extraCautionLaps < maxExtraCautionLaps ? "green already called" : "no laps left to add")}): {why}");
                CautionLineup.LogShortCars(restartStrungOutM, 26f, 9f);
            }
            return false;
        }
        _extraCautionLaps++;
        _cautionPitFloor = _travelled + toPit + lap * 0.5f;
        Debug.Log($"[Caution] one more lap behind the safety car: {why}");
        CautionLineup.LogShortCars(restartStrungOutM, 26f, 9f);
        return true;
    }

    // Under a caution, down pit road from the parked spot: wait for a car coming down the lane to go by, pull off the
    // box strip onto the driving lane along an S-curve, keep station off anything in the lane ahead, and once the
    // car has merged onto the track start the crawl on the inside.
    void StepPitOut()
    {
        if (!PitRoad.HasTurnedIn(_spline))
        {
            // Out on the track: SplineDriver handed it back at the pit exit, easing the lane lateral out as a merge.
            _spline.autoPitExit = false;
            _stage = CautionStage.Hunting;
            _paceMph = Mathf.Max(_spline.CurrentMph, 1f);
            _huntLat = _spline.UntacticalLateral + TacticalOffset;
            StepHunt();
            return;
        }
        if (!PitRoad.IsDrivingDown(_spline)) return;   // the switch onto the lane lands on the SplineDriver's next step

        float myD = _spline.CentreDistanceOnPit;
        if (!_pitOutRolling)
        {
            if (PitTrafficComingBy(myD)) { SpeedLimitMph = 0f; return; }
            _pitOutRolling = true;
            _pitOutStartD = myD;
            _pitOutFrom = _spline.lateralOffset;
            // Parked in the box-side lane past box 0 there is nothing to pull out across - nobody comes in to a box
            // further down - so it drives straight on out. From the entrance fallback (on the box strip) it pulls out
            // into the driving lane.
            _pitOutTo = _parkedAtExit ? _pitOutFrom : PitDrivingLateral();
            _pitOutLength = Mathf.Max(20f, FormationLanes.PullOutLength(Mathf.Abs(_pitOutTo - _pitOutFrom), pitOutLaneAngleDeg, 0f, 0f));
        }
        _spline.lateralOffset = PitBoxPath.Lateral(_pitOutFrom, _pitOutTo, Mathf.Max(0f, myD - _pitOutStartD), _pitOutLength);
        // SplineDriver holds a pit-lane car to the pit limit itself; this only queues it behind traffic in its lane.
        SpeedLimitMph = Mathf.Min(cruiseMph, PitLaneTrafficCap(myD));
        if (SpeedLimitMph < _spline.CurrentMph) _spline.aiMinDecelMphPerSec = trafficBrakeMphPerSec;
    }

    // The lane down pit road to drive: on a two-lane pit road the one away from the boxes, where nobody is cutting in
    // to stop; otherwise the middle.
    float PitDrivingLateral()
    {
        float width = _spline.track != null ? _spline.track.PitDrivingWidth : 0f;
        return PitLanes.Lateral(PitLanes.FarSide, width, PitLane.ParkLateral);
    }

    // A car coming down pit road behind the parked safety car (or level with it), close enough that pulling out would
    // put the safety car in its way. Cars stopped in their boxes are not traffic.
    bool PitTrafficComingBy(float myD)
    {
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null || d == _spline || !d.isActiveAndEnabled || !PitRoad.IsDrivingDown(d)) continue;
            if (Mathf.Abs(d.PitLength - _spline.PitLength) > 0.5f || d.CurrentMph < 2f) continue;
            float behind = myD - d.CentreDistanceOnPit;
            if (behind > -6f && behind < pitOutWaitBehindM) return true;
        }
        var humans = RaceObstacles.All;
        for (int i = 0; i < humans.Count; i++)
        {
            var p = humans[i];
            if (p == null || !p.isActiveAndEnabled || p.ObstacleTrack != _spline.track || p.SpeedMph < 2f) continue;
            if (!PitRoad.IsAlong(_spline, p.transform.position, p.SpeedMph, 7f, out float pd, out float plat)) continue;
            float behind = myD - pd;
            if (behind > -6f && behind < pitOutWaitBehindM) return true;
        }
        return false;
    }

    // Fastest (mph) the safety car may run down pit road with a car in its lane ahead: down to that car's speed by the
    // time it is a few metres behind it.
    float PitLaneTrafficCap(float myD)
    {
        float myLat = _spline.LateralOnTrack;
        float cap = float.MaxValue;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null || d == _spline || !d.isActiveAndEnabled || !PitRoad.IsDrivingDown(d)) continue;
            if (Mathf.Abs(d.PitLength - _spline.PitLength) > 0.5f) continue;
            Consider(d.CentreDistanceOnPit - myD, d.LateralOnTrack, d.CurrentMph);
        }
        var humans = RaceObstacles.All;
        for (int i = 0; i < humans.Count; i++)
        {
            var p = humans[i];
            if (p == null || !p.isActiveAndEnabled || p.ObstacleTrack != _spline.track) continue;
            if (!PitRoad.IsAlong(_spline, p.transform.position, p.SpeedMph, 7f, out float pd, out float plat)) continue;
            Consider(pd - myD, plat, p.SpeedMph);
        }
        return cap;

        void Consider(float gap, float lat, float mph)
        {
            if (gap <= 0.5f || gap > 40f || Mathf.Abs(lat - myLat) > 2.4f) return;
            float v = Mathf.Max(0f, mph) + Mathf.Max(0f, gap - 8f) * 2f;
            if (v < cap) cap = v;
        }
    }

    // Under a caution, out of the pits and waiting for the leader: crawl round at huntMph low on the inside, where the
    // field coming up behind goes by on the outside (FormationController, PaceLapAssist), until the leader is close
    // behind - then move up onto the line in front of it and lead.
    void StepHunt()
    {
        float dt = Time.fixedDeltaTime;
        HoldInside(dt);

        _paceMph = Mathf.MoveTowards(_paceMph, huntMph, waitSlewMphPerSec * dt);
        SpeedLimitMph = Mathf.Min(cruiseMph, _paceMph);
        YieldToTraffic();

        bool found = CanPickUpLeader();
        if (!found && _cautionTime < huntTimeoutSeconds) return;
        _stage = CautionStage.Leading;
        PickupSeconds = _cautionTime;
        PickupTimedOut = !found;
        var rt = RacePositionTracker.Instance;
        if (found && rt != null && rt.TryRaceDistance(PickupLeader, out float leaderRace)
            && LeaderOnRoad.TryPickupLeader(PickupLeader, _spline.track, _spline.TrackLength, out float leaderAt))
            _raceDistanceAtPickup = leaderRace + Mathf.Repeat(_spline.CentreDistanceOnTrack - leaderAt, _spline.TrackLength);
        // The caution's plan runs from here, in front of the leader.
        PlanFromPickup(_spline.DistanceOnTrack);
        _paceMph = Mathf.Max(_spline.CurrentMph, 1f);
        _awaitTuckIn = found;
        Debug.Log(found
            ? $"[Caution] safety car picked up the leader {PickupLeader.name} {_cautionTime:0} s into the caution"
            : $"[Caution] safety car found no leader in {_cautionTime:0} s - leading from here");
    }

    // Over to the inside edge of the road from _huntLat, and along it.
    void HoldInside(float dt)
    {
        float infield = _spline.InfieldSide;
        float want = _spline.UntacticalLateral;
        if (infield != 0f && _spline.GetRoadBounds(out float lo, out float hi))
            want = infield > 0f ? hi - huntEdgeInsetM : lo + huntEdgeInsetM;
        // Slewed in the track frame, so the racing line swinging across underneath doesn't drag the car about.
        _huntLat = Mathf.MoveTowards(_huntLat, want, huntSlewPerSec * dt);
        TacticalOffset = _huntLat - _spline.UntacticalLateral;
    }

    // The leader is close behind, and the move up onto the line in front of it is clear: nobody else alongside or just
    // ahead in another lane, and nobody between it and the leader still coming by.
    bool CanPickUpLeader()
    {
        float len = _spline.TrackLength;
        if (PickupLeader == null || len <= 0f) return false;
        if (!LeaderOnRoad.TryPickupLeader(PickupLeader, _spline.track, len, out float leaderC)) return false;
        float myC = _spline.CentreDistanceOnTrack;
        if (!RaceLeader.BehindSafetyCar(myC, leaderC, len, pickupRangeM, out float behind)) return false;
        float myMph = _spline.CurrentMph;

        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null || d == _spline || !d.isActiveAndEnabled || PitRoad.IsDrivingDown(d) || d.transform == PickupLeader) continue;
            if (Mathf.Abs(d.TrackLength - len) > 0.5f) continue;
            if (InTheWay(PackAvoidance.SignedGap(d.CentreDistanceOnTrack, myC, len), d.CurrentMph)) return false;
        }
        var humans = RaceObstacles.All;
        for (int i = 0; i < humans.Count; i++)
        {
            var p = humans[i];
            if (p == null || !p.isActiveAndEnabled || p.ObstacleTrack != _spline.track || p.transform == PickupLeader) continue;
            if (InTheWay(PackAvoidance.SignedGap(p.TrackDistance, myC, len), p.SpeedMph)) return false;
        }
        return true;

        bool InTheWay(float gap, float mph) => RaceLeader.BlocksPickup(gap, mph, behind, myMph, pickupSideClearM, pickupPassingMph);
    }

    // The leader is on the track no more than `metres` behind (centre to centre).
    bool LeaderWithin(float metres)
    {
        float len = _spline.TrackLength;
        if (PickupLeader == null || len <= 0f) return false;
        return LeaderOnRoad.TryPickupLeader(PickupLeader, _spline.track, len, out float leaderC)
               && RaceLeader.BehindSafetyCar(_spline.CentreDistanceOnTrack, leaderC, len, metres, out _);
    }

    void PitIn()
    {
        _pitting = true;
        _caution = false;
        _stage = CautionStage.Leading;
        ClosingUp = false; // pace car is leaving the surface; the field keeps its rows via FormationDirector.FieldClosingUp
        _despawnTimer = despawnAfterPitSeconds;
        _sincePitIn = 0f;

        // Park at the END of pit road, as a real pace car does: in the box-side lane, its centre parkShortOfPitExitM
        // short of the pit exit line, past box 0 (nearest the exit) - so on the next caution it drives straight out
        // of the pit exit. It drives down in that lane: cars coming in for their boxes brake down it ahead of it
        // (StepPitIn queues it behind them) and cars leaving their boxes pull out across it into the far lane.
        // With no room past box 0, or a pit road too narrow for two lanes (the driving line is the only line, and a
        // car parked in it at the exit would block everybody leaving), it parks as it used to: an "invisible box"
        // one box pitch before the box nearest the pit ENTRANCE (PitLane.LastBox), on the grey box strip.
        float pitLen = _spline.PitLength;
        float target;
        _parkedAtExit = false;
        if (PitLane.Configured && pitLen > 0f)
        {
            float width = _spline.track != null ? _spline.track.PitDrivingWidth : 0f;
            float end = pitLen * _spline.pitExitThreshold;   // where SplineDriver hands a car back to the track
            if (_spline.track != null && _spline.track.track != null)
                end = Mathf.Min(end, _spline.track.track.PitExitLineDistance);
            float centre = end - parkShortOfPitExitM;
            if (PitLanes.TwoLanes(width, PitLane.ParkLateral)
                && centre >= PitLane.BoxDistance(0, pitLen) + parkMinPastBox0M)
            {
                _parkedAtExit = true;
                target = _spline.PitParkDistanceFor(centre);
                // Set before the lane flip: the rejoin carries the car's current lateral as an easing bias, so it
                // eases from the entry into the lane instead of snapping sideways.
                _spline.lateralOffset = PitLanes.Lateral(PitLanes.BoxSide, width, PitLane.ParkLateral);
            }
            else
            {
                target = PitLane.BoxDistance(PitLane.LastBox, pitLen) - Mathf.Max(parkGapBeforeFirstBox, PitLane.Spacing);
                _spline.lateralOffset = PitLane.ParkLateral;
            }
        }
        else
            target = Mathf.Min(8f, pitLen > 0f ? pitLen * 0.15f : 8f);
        _spline.pitParkDistance = Mathf.Max(2f, target);

        _spline.usePitLane = true; // SplineDriver hops onto the pit spline at the entry node next step
        OnPitEntry?.Invoke();
    }

    // Pitted: down pit road to the spot PitIn chose, where SplineDriver pins it (pitParkDistance). Held to cruise
    // (SplineDriver holds it to the pit limit as well) and queued behind anything in its lane ahead. Hidden once it
    // has parked, so it never sits invisible halfway down the lane and reappears there for the next caution.
    void StepPitIn()
    {
        float dt = Time.fixedDeltaTime;
        _sincePitIn += dt;
        _despawnTimer -= dt;
        _spline.aiMinDecelMphPerSec = 0f;
        SpeedLimitMph = cruiseMph;
        bool parked = PitRoad.IsDrivingDown(_spline) && _spline.HeldOnPitRoad;
        if (PitRoad.IsDrivingDown(_spline) && !parked)
        {
            SpeedLimitMph = Mathf.Min(cruiseMph, PitLaneTrafficCap(_spline.CentreDistanceOnPit));
            if (SpeedLimitMph < _spline.CurrentMph) _spline.aiMinDecelMphPerSec = trafficBrakeMphPerSec;
        }
        // No pit lane to park on: hide on the timer, as it always did.
        bool noLane = _spline.PitLength <= 0f;
        if (_despawnTimer <= 0f && (parked || noLane || _sincePitIn >= parkHideBackstopSeconds))
            gameObject.SetActive(false);
    }

    void BuildRoofLight()
    {
        var go = new GameObject("Rooflight");
        go.transform.SetParent(transform, false);
        go.transform.localPosition = rooflightLocalOffset;
        go.transform.localScale = Vector3.one * rooflightSize;

        _light = go.AddComponent<SpriteRenderer>();
        _light.sprite = UnitSquareSprite();
        _light.color = rooflightColor;
        _light.sortingLayerName = "Vehicles";
        _light.sortingOrder = 100;
    }

    void BlinkLight()
    {
        if (_light == null) return;
        _blinkTimer -= Time.deltaTime;
        if (_blinkTimer <= 0f)
        {
            _blinkTimer = blinkInterval;
            _lightOn = !_lightOn;
            var c = rooflightColor;
            c.a = _lightOn ? 1f : 0.15f;
            _light.color = c;
        }
    }

    static Sprite _square;
    static Sprite UnitSquareSprite()
    {
        if (_square != null) return _square;
        var tex = new Texture2D(2, 2);
        var px = new Color[] { Color.white, Color.white, Color.white, Color.white };
        tex.SetPixels(px);
        tex.Apply();
        _square = Sprite.Create(tex, new Rect(0, 0, 2, 2), new Vector2(0.5f, 0.5f), 2f);
        return _square;
    }
}
