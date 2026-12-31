using UnityEngine;

// Running in line behind the car ahead in an oval lane, and the launch at the green.
public partial class SplineDriver
{
    // This step the brain is steering round a stopped car (AIRacingBehaviour). The lane train then leaves stopped
    // cars to the brain's own stop-short cap instead of braking for one the car is already steering out from behind.
    [System.NonSerialized] public bool avoidingStopped;
    // 0-1: how far the brain is holding a place across the road rather than an offset off its line (the player's Attack and
    // Defend picks on a road course). PathPointAhead aims at that place.
    [System.NonSerialized] public float placeHeld;
    // Where on the road (lateral, m) a car alongside starts, each way: the aim point stays inside them as the plan does
    // (AIRacingBehaviour.alongsideHoldsRoad). Infinite with nobody there.
    [System.NonSerialized] public float roadWallLo = float.NegativeInfinity, roadWallHi = float.PositiveInfinity;
    // Holding one place across the road whatever the line does (the start side, through the first corner).
    [System.NonSerialized] public bool holdsPlace;
    public void ClearRoadWalls() { roadWallLo = float.NegativeInfinity; roadWallHi = float.PositiveInfinity; }

    // This step's train (see trainFollowing): whether there is a car ahead in the lane, the most the gap to it
    // allows (m/s), whether closing on it is an emergency, and the gap itself and the gap wanted (m, centre to centre).
    public bool TrainActive { get; private set; }
    public float TrainCapMps { get; private set; } = float.MaxValue;
    public bool TrainEmergency { get; private set; }
    // Backing out of a squeeze with a car alongside (TrainFollow.Squeezed): a smooth lift, no brake.
    public bool TrainSqueezed { get; private set; }
    public float TrainGap { get; private set; } = float.MaxValue;
    public float TrainWantedGap { get; private set; }
    // The dab of brake (m/s², on top of a lift) the train's approach is planned on this step (TrainFollow.Command.brakeDecelMps2).
    public float TrainBrakeDecelMps2 { get; private set; }
    PlayerVehicleController _trainCar;
    SplineDriver _trainAhead;     // the car the train is following (null: none, or a free-driven human car)
    float _trainAheadMps;

    // The field steps one car after another, so by the time a car looks at the one ahead, that one may have moved on for
    // this physics step already while it has not: the gap read long by a step of the other car's speed. That was 1.3 m
    // at restart speed for half the pairs in the field - a car holding the 6 m launch gap sat 4.7 m back, centre to
    // centre, in cars 4.8 m long (Texas soak 2026-12-22). A round is one step of the whole field; it is counted here,
    // not off Time.fixedTime, which stands still in the sims that step the cars by hand.
    static int s_stepRound;
    int _stepRound = -1;
    float _distanceBeforeStep;

    void MarkStep()
    {
        if (_stepRound == s_stepRound) s_stepRound++;   // this car has had its go: a new round
        _stepRound = s_stepRound;
        _distanceBeforeStep = CentreDistanceOnTrack;
    }

    // How far (m) `ahead` has moved in the step this car is still in the middle of. 0 if its turn comes later.
    float MovedThisStep(SplineDriver ahead)
    {
        if (ahead == null || ahead._stepRound != _stepRound || _mainLength <= 0f) return 0f;
        float moved = Mathf.Repeat(ahead.CentreDistanceOnTrack - ahead._distanceBeforeStep, _mainLength);
        return moved < MaxStepMetres ? moved : 0f;   // more than that is a car being placed, not driven
    }
    const float MaxStepMetres = 5f;

    bool _trainWasGreen;
    bool _trainLaunching;
    float _trainHeadwayLimit = float.MaxValue;   // s: the most time gap the train wants, growing back after a launch

    bool _launchHold;          // holding the green speed until the car ahead goes (staggeredLaunch)
    // Whether this car is still holding its speed for the car ahead to go (staggeredLaunch).
    public bool LaunchHolding => _launchHold;
    // Seconds since this car stopped holding after the last green (it went); -1 while it holds. Counted in physics
    // steps, not off Time.time, so a sped-up game and the headless sims time it the same.
    public float SecondsSinceLaunch { get; private set; } = -1f;
    float _launchHeldSeconds;
    float _launchHoldMps;
    float _launchReact;        // this green's reaction (s)
    // Whether this car is still in its flat-out launch after the green (flatOutLaunch).
    public bool TrainLaunching => _trainLaunching;

    // The driver's own number (TrainStyle.SeedOf, set by AIDriverBinding): how much room they leave in a train and where
    // in the lane they sit. Below 0 = none, the bare train: the player's car on Auto, and the sims of the train itself.
    [System.NonSerialized] public float trainStyleSeed = -1f;
    float _styleClock;
    float _stylePress;        // 0..1 how far the driver has closed up on the car ahead for a pass (TrainStyle.Press)
    float _styleLateral;      // m off the middle of the lane, eased
    bool _styleBeside;        // a car close enough across the road that this one holds the middle of its lane
    int _styleLook;
    static readonly System.Collections.Generic.List<OvalPass.Beside> _styleCars = new();

    // Not in the plate tracks' pack racing, which has its own spacing.
    bool HasTrainStyle => trainStyleSeed >= 0f && !TrackConditions.AiPackRacing;

    // The gap law this car follows by: the field's, with this driver's own room on top.
    Draftmaster.Sim.TrainFollow.Spec TrainSpec => HasTrainStyle
        ? Draftmaster.Sim.TrainStyle.Apply(OvalTrain.Spec, StyleHeadway * (1f - _stylePress))
        : OvalTrain.Spec;

    float StyleHeadway => Draftmaster.Sim.TrainStyle.ExtraHeadway(trainStyleSeed, laneAggression01, _styleClock);

    // The gap being "held up" is judged from (StepLaneChange): the driver's own, not the shorter one they are closing up
    // to - that shrinks faster than the car can close, and would call the pass off the moment it began.
    float PassEngageGap => HasTrainStyle && _stylePress > 0f
        ? TrainWantedGap + StyleHeadway * _stylePress * OvalTrain.SpeedOf(this) : TrainWantedGap;

    // Where in the lane the driver sits. Only while settled in a lane under green: the launch, a lane change, a swerve
    // round a wreck and a car close alongside all want the middle of it.
    void StepTrainStyle()
    {
        if (trainStyleSeed < 0f) return;
        _styleClock += Time.fixedDeltaTime;
        _stylePress = Draftmaster.Sim.TrainStyle.Press(_stylePress, _passWaitSeconds > 0f, Time.fixedDeltaTime);
        float target = 0f;
        if (HasTrainStyle && LaneFollowing && !_onPit && RaceStart.IsGreen && !LaneChanging && !_trainLaunching
            && !_launchHold && _startSide == 0 && laneAvoidLateral == 0f)
        {
            // A few times a second is plenty: the offset takes two seconds to come off.
            if (--_styleLook <= 0)
            {
                _styleLook = 10;
                _styleBeside = false;
                OvalPass.FindAlongside(this, Draftmaster.Sim.TrainStyle.AlongsideMetres, _styleCars, 8);
                for (int i = 0; i < _styleCars.Count; i++)
                    if (_styleCars[i].lane != ovalLane
                        && Mathf.Abs(_styleCars[i].lateral - CarLateral) < Draftmaster.Sim.TrainStyle.AlongsideLateral)
                        _styleBeside = true;
            }
            if (!_styleBeside) target = Draftmaster.Sim.TrainStyle.LaneOffset(trainStyleSeed, _styleClock);
        }
        _styleLateral = Mathf.MoveTowards(_styleLateral, target, Draftmaster.Sim.TrainStyle.LateralRate * Time.fixedDeltaTime);
    }

    void StepTrain()
    {
        StepTrainStyle();
        StepTrainFollow();
        // The player's lane pick held up by a car level with it in that lane: lift to drop in behind it
        // (TryStartChosenLane). Under green in a lane only - the same as the train itself.
        if (_huntCapMps < float.MaxValue && LaneFollowing && !_onPit && RaceStart.IsGreen && !_launchHold)
        {
            float cap = _huntCapMps;
            if (_huntLiftMps > 0f)
                cap = Draftmaster.Sim.PitLaneMove.LiftCap(cap, Mathf.Min(DesiredMph * MphToMps, TrainCapMps), _huntLiftMps);
            TrainActive = true;
            TrainCapMps = Mathf.Min(TrainCapMps, cap);
        }
    }

    void StepTrainFollow()
    {
        TrainActive = false;
        TrainEmergency = false;
        TrainSqueezed = false;
        TrainCapMps = float.MaxValue;
        TrainGap = float.MaxValue;
        TrainBrakeDecelMps2 = 0f;
        _trainAhead = null;
        // The launch starts as the green falls (a start or a restart) and lasts until the car is up to speed.
        bool green = RaceStart.IsGreen;
        if (green && !_trainWasGreen)
        {
            _trainLaunching = flatOutLaunch;
            _trainHeadwayLimit = float.MaxValue;
            // Not in a pack, which gets away together. On a road course too: without it all 44 cars floored it in the same
            // step 1.5 m apart, the rows never opened, and the first lift near the front stacked the field up on Watkins
            // Glen's front straight (2026-12-30).
            _launchHold = flatOutLaunch && staggeredLaunch && !TrackConditions.AiPackRacing && !_onPit
                          && (OvalLaneDirector.Applies || roadCourseStaggeredLaunch && !TrackConditions.AiLanes);
            _launchHoldMps = OvalTrain.SpeedOf(this);
            _launchReact = TrackConditions.AiLanes ? launchReactSeconds : Random.Range(roadLaunchReactSeconds.x, roadLaunchReactSeconds.y);
            _firstMoveIn = firstMoveSpreadSeconds > 0f ? Random.value * firstMoveSpreadSeconds : 0f;
            SecondsSinceLaunch = _launchHold ? -1f : 0f;
            _launchHeldSeconds = 0f;
        }
        _trainWasGreen = green;
        if (!_launchHold && SecondsSinceLaunch >= 0f) SecondsSinceLaunch += Time.fixedDeltaTime;
        if (_launchHold)
        {
            _launchHeldSeconds += Time.fixedDeltaTime;
            // Holding the green speed until the car ahead goes: pace speed, no lift, no chase. Before (2026-11-06 to
            // -07) each car held until it reached where "the field leader" was at the green, a point worked out once
            // for the whole field; at Texas it came out 160 m up the road from the real leader, and the leader and
            // then every row behind it cruised there at 50 mph - the back of the field 13 s after the green.
            // The car ahead has gone once it stopped holding a reaction time ago (an AI car), or is pulling away (a
            // human's, which never holds). Rows can sit a few mph apart at the green, so a speed test alone let a
            // whole column go in one step and nothing opened.
            bool found = OvalTrain.TryFindAhead(this, out float holdGap, out float holdAhead, out _trainAhead);
            holdGap -= MovedThisStep(_trainAhead);
            // Not on the green step itself: a car ahead that has not run its own step yet still shows the last green's
            // numbers. A car ahead that never launches (the pace car) is not waited for.
            bool firstStep = _launchHeldSeconds <= Time.fixedDeltaTime * 1.5f;
            bool aheadGone = !firstStep && (!found || holdGap > launchWaitGapM
                             || (_trainAhead != null
                                 ? !_trainAhead.LaunchHolding && (_trainAhead.SecondsSinceLaunch < 0f
                                                                 || _trainAhead.SecondsSinceLaunch >= _launchReact)
                                 : holdAhead > _launchHoldMps + launchReactMph * MphToMps));
            if (!_trainLaunching || !green || !trainFollowing || _onPit || aheadGone
                || _launchHeldSeconds > launchMaxHoldSeconds)
            {
                _launchHold = false;
                SecondsSinceLaunch = 0f;
            }
            else
            {
                TrainActive = true;
                TrainCapMps = _launchHoldMps;
                {
                    // Never into the car ahead while holding (it is either holding too or already away).
                    var hc = Draftmaster.Sim.TrainFollow.Follow(OvalTrain.Spec, holdGap, OvalTrain.SpeedOf(this), holdAhead,
                                                                1.5f, float.MaxValue, true);
                    TrainCapMps = Mathf.Min(TrainCapMps, hc.speedMps);
                    TrainEmergency = hc.emergency;
                    TrainGap = holdGap;
                    TrainWantedGap = hc.wantedGap;
                }
                return;
            }
        }
        if (_trainLaunching && (!green || !flatOutLaunch || RaceStart.SecondsSinceGreen > launchMaxSeconds))
            _trainLaunching = false;
        var spec = TrainSpec;
        if (!_trainLaunching && _trainHeadwayLimit < spec.headwaySeconds)
            _trainHeadwayLimit += spec.launchHeadwayGrowth * Time.fixedDeltaTime;
        if (!LaneFollowing || !trainFollowing || _onPit || !green) return;
        float v = OvalTrain.SpeedOf(this);
        float upShare = launchUpToSpeedShare;
        if (!OvalTrain.TryFindAhead(this, out float gap, out float aheadMps, out _trainAhead, out float aheadAcross))
        {
            if (_trainLaunching && v >= upShare * DesiredMph * MphToMps) _trainLaunching = false;
            return;
        }
        gap -= MovedThisStep(_trainAhead);
        _trainAheadMps = aheadMps;
        if (_trainLaunching && (v >= upShare * DesiredMph * MphToMps
                                || (_trainAhead != null && !_trainAhead._trainLaunching && v >= upShare * aheadMps)))
        {
            // Up to speed: the time gap wanted grows back from the gap there is, not all at once.
            _trainLaunching = false;
            _trainHeadwayLimit = Mathf.Max(spec.launchHeadwayMin,
                                           Mathf.Max(0f, gap - spec.standstillGap) / Mathf.Max(1f, v));
        }
        // What a lift sheds right now: the dynamic model's coast, half of it gone in a full tow.
        if (_trainCar == null) _trainCar = GetComponent<PlayerVehicleController>();
        float lift = _trainCar != null ? _trainCar.coastDecel * (1f - 0.5f * _trainCar.TowFactor) : 1.5f;
        var c = Draftmaster.Sim.TrainFollow.Follow(spec, gap, v, aheadMps, lift, _trainHeadwayLimit, _trainLaunching);
        TrainActive = true;
        TrainCapMps = c.speedMps;
        TrainEmergency = c.emergency;
        TrainGap = gap;
        TrainWantedGap = c.wantedGap;
        TrainBrakeDecelMps2 = c.brakeDecelMps2;
        // Two or three wide and running out of room: whoever backs out was standing on the brake for a moment, as the car
        // beside it read as one it was about to run into. It lifts instead, until it has dropped back behind.
        if (OvalTrain.SmoothBackOut && aheadMps > OvalTrain.StoppedMps
            && Draftmaster.Sim.TrainFollow.Squeezed(gap, aheadAcross, v - aheadMps))
        {
            TrainSqueezed = true;
            TrainEmergency = false;
            TrainBrakeDecelMps2 = 0f;
            TrainCapMps = Mathf.Max(TrainCapMps, aheadMps - Draftmaster.Sim.TrainFollow.SqueezeEase);
        }
    }
}
