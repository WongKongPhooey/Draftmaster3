using UnityEngine;

// Running in line behind the car ahead in an oval lane, and the launch at the green.
public partial class SplineDriver
{
    // This step the brain is steering round a stopped car (AIRacingBehaviour). The lane train then leaves stopped
    // cars to the brain's own stop-short cap instead of braking for one the car is already steering out from behind.
    [System.NonSerialized] public bool avoidingStopped;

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
    // Whether this car is still in its flat-out launch after the green (flatOutLaunch).
    public bool TrainLaunching => _trainLaunching;

    void StepTrain()
    {
        StepTrainFollow();
        // The player's lane pick held up by a car level with it in that lane: lift to drop in behind it
        // (TryStartChosenLane). Under green in a lane only - the same as the train itself.
        if (_huntCapMps < float.MaxValue && LaneFollowing && !_onPit && RaceStart.IsGreen && !_launchHold)
        {
            TrainActive = true;
            TrainCapMps = Mathf.Min(TrainCapMps, _huntCapMps);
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
            // Lane AI only (OvalLaneDirector).
            _launchHold = flatOutLaunch && staggeredLaunch && OvalLaneDirector.Applies && OvalLaneDirector.Enabled && !_onPit;
            _launchHoldMps = OvalTrain.SpeedOf(this);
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
            // Not on the green step itself: a car ahead that has not run its own step yet still shows the last green's
            // numbers. A car ahead that never launches (the pace car) is not waited for.
            bool firstStep = _launchHeldSeconds <= Time.fixedDeltaTime * 1.5f;
            bool aheadGone = !firstStep && (!found || holdGap > launchWaitGapM
                             || (_trainAhead != null
                                 ? !_trainAhead.LaunchHolding && (_trainAhead.SecondsSinceLaunch < 0f
                                                                 || _trainAhead.SecondsSinceLaunch >= launchReactSeconds)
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
        if (!_trainLaunching && _trainHeadwayLimit < OvalTrain.Spec.headwaySeconds)
            _trainHeadwayLimit += OvalTrain.Spec.launchHeadwayGrowth * Time.fixedDeltaTime;
        if (!LaneFollowing || !trainFollowing || _onPit || !green) return;
        float v = OvalTrain.SpeedOf(this);
        float upShare = launchUpToSpeedShare;
        if (!OvalTrain.TryFindAhead(this, out float gap, out float aheadMps, out _trainAhead, out float aheadAcross))
        {
            if (_trainLaunching && v >= upShare * DesiredMph * MphToMps) _trainLaunching = false;
            return;
        }
        _trainAheadMps = aheadMps;
        if (_trainLaunching && (v >= upShare * DesiredMph * MphToMps
                                || (_trainAhead != null && !_trainAhead._trainLaunching && v >= upShare * aheadMps)))
        {
            // Up to speed: the time gap wanted grows back from the gap there is, not all at once.
            _trainLaunching = false;
            _trainHeadwayLimit = Mathf.Max(OvalTrain.Spec.launchHeadwayMin,
                                           Mathf.Max(0f, gap - OvalTrain.Spec.standstillGap) / Mathf.Max(1f, v));
        }
        // What a lift sheds right now: the dynamic model's coast, half of it gone in a full tow.
        if (_trainCar == null) _trainCar = GetComponent<PlayerVehicleController>();
        float lift = _trainCar != null ? _trainCar.coastDecel * (1f - 0.5f * _trainCar.TowFactor) : 1.5f;
        var c = Draftmaster.Sim.TrainFollow.Follow(OvalTrain.Spec, gap, v, aheadMps, lift, _trainHeadwayLimit, _trainLaunching);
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
