using UnityEngine;

// AI input provider. Turns SplineDriver's commanded path into steer/throttle/brake for the SHARED dynamic model
// (PlayerVehicleController) — so AI drive with the exact tyre model and feel as the player. SplineDriver stays
// the "brain" (racing line, speed profile, AIRacingBehaviour, drafting); this only translates its targets into
// pure-pursuit steering + speed-error throttle/brake. Replaces the old kinematic BicycleDynamics for spawned cars.
//
// Runs before PlayerVehicleController (order 0) so inputs are set for the same physics step.
[RequireComponent(typeof(SplineDriver), typeof(PlayerVehicleController))]
[DefaultExecutionOrder(-50)]
public class SplineInputDriver : MonoBehaviour
{
    [Tooltip("Steering response: heading error (deg) is scaled by this, then clamped to the steering limit and a low-speed ramp. Higher = sharper correction (twitchier).")]
    public float steerGain = 1.5f;
    [Tooltip("Throttle/brake per m/s of speed error (produces a 0..1 input). Higher = snappier speed tracking. Too low makes the AI feel gutless: throttle sags as they close on the target speed, so they cruise 1-2 m/s under it and never use full power.")]
    public float speedGain = 2f;
    // Share of the asked-for brake that is applied: below 1 during a brake-fade mistake (AIRacingBehaviour).
    [System.NonSerialized] public float brakeScale = 1f;
    // A moment's lapse (AIRacingBehaviour.mistakeIsALift): the share of its speed the driver lifts down to while it lasts,
    // never the brake. 1 = none. A car still getting up to speed off a green is under it already and drives on.
    [System.NonSerialized] public float mistakeLiftShare = 1f;
    [Tooltip("Racing under green, the brake is for the corners ahead and the caps on the car (SplineDriver.BrakeMph). Over its plan for any other reason - a lane change or a lost tow took the plan down, the engine pulled harder than it reckoned - the car only lifts. Off: it brakes to the plan whatever set it, full on 1 mph over.")]
    public bool liftToThePlan = true;
    [Tooltip("With liftToThePlan: how far over a speed cap the car runs on a lift before it touches the brake, as a share of its speed (0.015 = 1 m/s at 150 mph). None in a braking zone, where the corner wants more than a lift sheds.")]
    [Range(0f, 0.05f)] public float brakeMarginShare = 0.015f;
    [Tooltip("With liftToThePlan, outside a braking zone: brake per m/s past that margin, for the first brakeEaseMps of it. Past them, speedGain as ever.")]
    public float brakeEaseGain = 0.3f;
    public float brakeEaseMps = 2f;
    [Tooltip("Below this speed (m/s) steering authority ramps down to avoid low-speed wobble / spin.")]
    public float lowSpeedCutoff = 6f;
    [Tooltip("Least steering authority (0..1) while the car makes its S-curve into a pit box (SplineDriver.PitLateralPathActive), whatever its speed: the low-speed ramp left it a third of its lock at a crawl, and the car stopped short of its box.")]
    [Range(0f, 1f)] public float pitBoxSteerAuthority = 1f;
    [Tooltip("Turning into a pit box, the car aims this far (m) down the lane from its own centre, on the S-curve it is making (SplineDriver.PitPathPoint). The usual aim point is measured from the brain's point, several metres in front of the car, which at a crawl left it closing on its box when it stopped.")]
    public float pitBoxAimM = 3f;
    [Tooltip("Derivative damping (s) on the heading error: counters how fast the error is CHANGING, killing the high-frequency tail wiggle of the P-only chase (visible at pace-lap speeds where the weave caps the lookahead short). Acts on the error rate, not raw yaw rate, so steady-state cornering — constant error, constant yaw — is untouched.")]
    public float steerDamping = 0.08f;
    [Tooltip("Yaw damping (deg of wheel per deg/s): steers against the gap between how fast the car is actually " +
             "rotating and how fast the pure-pursuit arc from its direction of travel to the aim point asks it to. " +
             "The heading loop alone let a car at the limit fishtail through fast bends — body slip swinging ±13°, " +
             "yaw rate +55 to -49°/s in a bend that wants 16 — and snap its nose straight out of a corner as the " +
             "slide let go. This is the driver's hands catching the rotation before it builds. 0 = off.")]
    public float yawRateGain = 0.5f;
    [Tooltip("How much stiffer the heading loop runs while yaw damping is on (multiplies steerGain). Damping is " +
             "what lets the loop stiffen without weaving; without it a damped car tracked its line more loosely " +
             "and brushed the edge on passing lines at Watkins Glen (PackRaceSimTests.WatkinsGlenYawDamping).")]
    public float dampedSteerGainScale = 1.33f;
    [Tooltip("Body slip (deg) the driver lets the car carry before countersteering against more of it. Steady " +
             "cornering at the limit runs ~6°.")]
    public float slipLimitDeg = 7f;
    [Tooltip("Countersteer (deg of wheel per deg of body slip past slipLimitDeg), wheels toward the direction of " +
             "travel. The steering aims the car's direction of travel at the line, so as a car at the limit slid " +
             "wide it kept winding on lock: the body over-rotated to 10-12° of slip, then snapped straight as the " +
             "nose passed its aim point — the yaw rate swinging from twice what the bend wanted to zero inside one " +
             "second, which reads as the car straightening up sharply out of a corner. Holding slip near the limit " +
             "keeps the rotation progressive. 0 = off.")]
    public float slipLimitGain = 3f;
    [Tooltip("Metres wide of the planned line, toward the outside of a slide, where the throttle starts to lift, " +
             "and where it is fully closed. A car that has slid wide is already past what the corner holds; " +
             "driving on out of it at full lock under power is how a car in a tow left Watkins Glen's last corner " +
             "(PackRaceSimTests.WatkinsGlenSlipLimit). 0/0 = off.")]
    public float wideLiftStartMetres = 1f;
    public float wideLiftEndMetres = 2.5f;
    [Tooltip("Cross-track correction: steering (as atan(gain × metres off the line / (speed + softening))) back " +
             "toward the planned line in proportion to how far the car sits off it. Pure pursuit alone only aims " +
             "AHEAD — in a long corner the aim point is always toward the inside, so a car already inside its line " +
             "kept turning in: at Watkins Glen's Turn 10 it ran 3.6 m inside its plan and off the kerb. 0 = off. " +
             "Off by default: a sweep (AILineDiagnostics) showed no gain there — that off is power oversteer, and " +
             "the term fades out in a slide by design.")]
    public float crossTrackGain = 0f;
    [Tooltip("Cross-track gain used on superspeedways (pack racing) when crossTrackGain is 0. The banking pulls a car down the slope, most at " +
             "the slow end - a start, a restart - and most in the steeper top groove: pure pursuit aims the nose and " +
             "ignores that 1-2 deg of drift, so at Daytona's green the outside column slid 1.4 m down into the inside " +
             "one with the wheel straight and wrecked the field (2026-11-21). 0 = off.")]
    public float ovalCrossTrackGain = 0f;   // off: built on a banking-drift theory that turned out wrong, and suspected in a 190 mph tank-slapper (2026-11-21)
    // Superspeedways only (AiPackRacing, off unless the track's tuning says so): AiLanes defaults on, so it also
    // switched this on wherever no track tuning was applied, and a Watkins Glen wreck sim drove into the wreck.
    float CrossTrackGain => crossTrackGain > 0f ? crossTrackGain : (TrackConditions.AiPackRacing ? ovalCrossTrackGain : 0f);
    [Tooltip("Speed softening (m/s) in the cross-track term, so it doesn't snap at a crawl.")]
    public float crossTrackSoftening = 5f;
    [Tooltip("Most the cross-track term may add to the wheel angle (deg).")]
    public float crossTrackMaxDeg = 5f;

    [Header("Oval Lane Holding")]
    [Tooltip("Only while the car holds an assigned oval lane (SplineDriver.LaneFollowing - never on a road course): " +
             "steering fed forward in proportion to the lateral acceleration the lane asks for here (its curvature x " +
             "speed squared), so the car holds the lane through a long turn rather than running wide of it until the " +
             "heading loop has enough error to steer with. Without it a car at Texas sat a steady 0.33 m wide of " +
             "its lane through both long turns, in either lane (OvalLaneTests, Docs/Oval-Lanes.md).")]
    public bool laneFeedForward = true;
    [Tooltip("Starting feed-forward gain: degrees of wheel per m/s² of lane lateral acceleration. Texas measured " +
             "the bias at ~1.7° of wheel at 19 m/s².")]
    public float laneFeedForwardInitial = 0.08f;
    [Tooltip("How fast the gain learns from the car running wide (+) or inside (-) of its lane in a turn: " +
             "deg/(m/s²) per (metre wide x m/s² x second). ~2 s to settle.")]
    public float laneFeedForwardLearnRate = 0.007f;
    [Tooltip("Most the learned gain may reach either way (deg per m/s²).")]
    public float laneFeedForwardMax = 0.25f;
    [Tooltip("Seconds of travel ahead of the car the lane curvature is read at: the steering acts that much later.")]
    public float laneFeedForwardLeadTime = 0.2f;
    [Tooltip("Half-width (m) of the window the feed-forward's lane curvature is averaged over, so the step in curvature at a turn-in or exit winds the wheel on and off rather than kicking it. 0 = read at one point.")]
    public float laneFeedForwardWindowMetres = 24f;

    [Header("Braking stability")]
    [Tooltip("How much of the brake a full slide takes away (0..1). Was a fixed 0.5: the car kept braking at half " +
             "force 13° sideways, which is what spun it into Watkins Glen's Turn 10.")]
    [Range(0f, 1f)] public float slideBrakeCut = 1f;
    [Tooltip("Ease off the brake as the REAR tyres start to slip (0 = off, 1 = all the way). Braking unloads the " +
             "rear; trail-braking into a fast corner is where the AI spun. Rear slip is the earliest warning — a " +
             "driver feels the rear go light and comes off the pedal before the car is sideways.")]
    [Range(0f, 1f)] public float rearSlipBrakeRelease = 1f;
    [Tooltip("Rear slip (deg) where the release starts, and where it reaches full strength.")]
    public float rearSlipBrakeStartDeg = 4f;
    public float rearSlipBrakeFullDeg = 9f;

    [Tooltip("Time constant (s) of the low-pass on the wheel in normal running (not in a slide, spin, impact, pit-box move or a superspeedway pack, which has its own slew). Takes out step-to-step chatter - the car sawing at the wheel. 0 = off.")]
    public float steerSmoothingSeconds = 0.08f;
    float _smoothSteer;
    bool _hasSmoothSteer;

    // Metres the car's centre sits off its planned line, + = left of it (for diagnostics).
    public float LastCrossTrackMetres { get; private set; }

    [Header("Lookahead")]
    [Tooltip("Seconds of travel ahead to aim the steering at. The pure-pursuit target sits speed*this metres up the racing line; bigger = smoother but lazier turn-in.")]
    public float lookaheadTime = 0.45f;
    [Tooltip("Minimum lookahead distance (m), used at low speed and on the tightest turns.")]
    public float lookaheadMin = 4f;
    [Tooltip("Maximum lookahead distance (m), capping it on the straights.")]
    public float lookaheadMax = 22f;
    [Tooltip("On a turn, the lookahead is capped to this fraction of the turn radius — so tight corners get a short, sharp aim point (turn in hard) while gradual ones keep a long smooth one. Lower = sharper turn-in.")]
    public float radiusLookaheadFactor = 0.55f;
    [Tooltip("Distance ahead (m) scanned for the tightest turn radius that caps the lookahead.")]
    public float curvatureScan = 35f;

    [Header("Grip Guard")]
    [Tooltip("Fraction of the LIVE lateral-grip limit the speed governor lets the car use before capping the commanded speed. The baked speed profile can't see live tyre wear or grip-slider changes mid-race; this can. >1 disables the safety net in practice.")]
    [Range(0.5f, 1.2f)] public float gripUtilization = 0.95f;
    [Tooltip("Seconds of travel scanned ahead for the tightest radius feeding the grip governor — enough anticipation to lift before the corner, short enough not to crawl whole straights.")]
    public float gripScanTime = 0.7f;
    [Tooltip("Flat out (TrackConditions.AiFlatOut): how far over its target (m/s) a car runs before it touches the brake - below it, it only lifts.")]
    public float flatOutBrakeMargin = 3f;     // was 1.5: a draft line braked 0.3-0.4 for a 9 mph gap and the car behind ran into it (Daytona, 2026-11-21)
    [Tooltip("Flat out: brake per m/s over the margin (0.12 = half brake 4 m/s over).")]
    public float flatOutBrakeGain = 0.06f;    // was 0.12 - lift first, at 190 mph drag sheds a few m/s in a couple of seconds
    [Tooltip("Flat out: this far over its target (m/s) the car brakes as hard as it can.")]
    public float flatOutPanicMps = 12f;
    [Tooltip("Flat out: past this far over its target (m/s) the car brakes for real on top of the gentle lift - " +
             "flatOutHardGain per m/s more. The gentle ramp alone gave 0.1 brake to a car closing 4.5-5 m/s on one that " +
             "had pulled out of the line, and it ran into it: three Daytona big ones in a row (2026-11-21).")]
    public float flatOutHardOverMps = 4f;
    public float flatOutHardGain = 0.2f;

    [Header("Slide Catch")]
    [Tooltip("Body slip angle (deg) where the slide response starts: throttle tapers and steering starts aiming the VELOCITY vector at the path (countersteer) instead of winding more lock onto a nose that's already pointing the wrong way.")]
    public float slideStartDeg = 6f;
    [Tooltip("Body slip angle (deg) of a full slide: throttle fully cut, steering fully course-based.")]
    public float slideFullDeg = 16f;

    [Header("Recovery")]
    [Tooltip("Heading error (deg) beyond which the car counts as spun/lost and enters recovery: creep speed, full steering authority, short aim point until realigned. Stops a spun car doing full-throttle donuts at its old target speed.")]
    public float recoveryEnterDeg = 60f;
    [Tooltip("Heading error (deg) below which recovery ends (hysteresis so it doesn't flicker).")]
    public float recoveryExitDeg = 25f;
    [Tooltip("Tightest circle (m, radius at the rear axle) a recovering car turns round on: a 14 m turning circle, a real stock car's. It used to use full lock and spin round almost on the spot.")]
    public float recoveryTurnRadiusM = 7f;
    [Tooltip("Speed cap (m/s) while recovering: walking the car round, not a power slide.")]
    public float recoveryDriveMps = 5f;
    [Tooltip("Cornering (m/s²) a recovering car uses at most: above the speed this allows on recoveryTurnRadiusM it turns less.")]
    public float recoveryLateralMps2 = 4.5f;
    [Tooltip("How far up the road (m) a recovering car, and one just rejoining, aims. More than its turning circle: aiming closer it turned round past the road and swung back.")]
    public float recoveryAimM = 16f;
    [Tooltip("Fastest a recovering car winds its steering on (full scale per second).")]
    public float recoverySteerPerSec = 2f;
    [Tooltip("Seconds of trying to move and going nowhere before the car counts as stuck. Only then is it freed the old, unrealistic way: full lock, recoverySpeedMps, and swung round on the spot by a wall it is resting on.")]
    public float recoveryStuckSeconds = 4f;
    [Tooltip("Speed cap (m/s) while freeing a stuck car, and while recovering on pit road.")]
    public float recoverySpeedMps = 8f;
    [Tooltip("Once the car has started to spin (spinScrubStartDeg), the driver stays off the throttle and on the brakes until it is down to this speed (mph), even if it comes back pointing the right way sooner. Without it a car could spin right round and carry on at racing speed. 0 = off.")]
    public float spinScrubToMph = 60f;
    [Tooltip("Angle (deg) between the nose and the direction of travel that counts as starting to spin. Below it is a wobble the driver may catch and drive on from.")]
    [Range(10f, 90f)] public float spinScrubStartDeg = 30f;

    [Header("Impact Upset")]
    [Tooltip("A hard hit from another car upsets the driver: for a reaction time they keep doing what they were " +
             "doing, then their catch (yaw damping, countersteer, slide throttle cut, rear-slip brake release) " +
             "comes back progressively. Without this the controller caught every hit on the very next physics " +
             "step, so a car punted in the rear corner snapped straight back onto its line as if on elastic " +
             "instead of spinning. Light taps barely register; hard ones are left to the physics.")]
    public bool impactUpset = true;
    [Tooltip("Yaw rate a hit adds (deg/s) where the upset starts, and where it is total.")]
    public float upsetYawKickMinDeg = 20f;
    public float upsetYawKickFullDeg = 90f;
    [Tooltip("Sideways speed a hit adds (m/s) where the upset starts, and where it is total.")]
    public float upsetLateralDvMin = 0.8f;
    public float upsetLateralDvFull = 3f;
    [Tooltip("Seconds over which hits on consecutive steps add up — a shove that keeps pushing counts as one hit.")]
    public float upsetKickMemory = 0.25f;
    [Tooltip("Seconds the driver holds the pre-hit steering and pedals, for a light and for a total upset.")]
    public float upsetReactionMin = 0.1f;
    public float upsetReactionMax = 0.45f;
    [Tooltip("Seconds after reacting over which the catch returns to full strength, for a light and a total upset.")]
    public float upsetRecoverMin = 0.4f;
    public float upsetRecoverMax = 2f;

    [Header("Pack Steering (superspeedways)")]
    [Tooltip("Share of the steering input the AI may use at packSteerCapFullMph and over on a pack track (lerped in from 1 at a standstill).")]
    [Range(0.05f, 1f)] public float packHighSpeedSteerCap = 0.4f;
    [Tooltip("Speed (mph) at which packHighSpeedSteerCap applies in full.")]
    public float packSteerCapFullMph = 180f;
    [Tooltip("Fastest the steering input may swing (full scale per second) at that speed on a pack track.")]
    public float packSteerSlewPerSec = 1.5f;
    [Tooltip("packSteerSlewPerSec is multiplied by this while the driver is catching a hit (Impact Upset).")]
    public float packUpsetSlewScale = 3f;
    float _packSteer;
    bool _hasPackSteer;

    SplineDriver _spline;
    PlayerVehicleController _car;
    TireModel _tireModel;
    TireState _tireState;
    bool _seeded;
    bool _recovering;
    bool _gathering;       // recovering, and still sliding or rolling backwards: on the brakes
    bool _rejoining;       // out of recovery, not yet back on its line: still aims recoveryAimM ahead
    float _turnSide;       // the way round it is turning (RecoveryTurn.Side); 0 = not recovering
    Draftmaster.Sim.RecoveryTurn.Stuck _stuck;
    AIRetirement _retirement;
    bool _spinScrubbing;   // started to spin, not yet down to spinScrubToMph
    float _prevHeadingError;
    bool _hasPrevError;
    float _kickYawDeg, _kickLatMps;   // recent hits, decaying over upsetKickMemory
    float _upset;                     // 0..1 how badly the current hit has upset the driver; 0 = not upset
    float _upsetAge;                  // seconds since the hit that set _upset
    float _heldSteer, _heldThrottle, _heldBrake;   // what the driver was doing when it landed
    float _laneFfGain;                // learned lane feed-forward gain (deg per m/s²), see laneFeedForward

    // What the controller decided on its last physics step, for AIIncidentRecorder and anything else that
    // wants to see WHY a car did what it did. Read-only telemetry; nothing drives off it.
    public bool IsRecovering => _recovering;
    // Has been trying to move for recoveryStuckSeconds and gone nowhere.
    public bool IsStuck => _stuck.Is;
    // Has started to spin and is still braking down to spinScrubToMph. CautionWatch counts it as still wrecking, so
    // the cars behind keep clear of a car standing on its brakes.
    public bool IsSpinScrubbing => _spinScrubbing;
    public float LastNoseErrorDeg { get; private set; }
    public float LastSlipDeg { get; private set; }
    public float LastProfileMps { get; private set; }    // the brain's commanded speed, before the governor
    public float LastGripCapMps { get; private set; }    // the grip governor's ceiling (MaxValue = no cap)
    public float LastCommandedMps { get; private set; }  // what the throttle/brake actually chased
    public float LastSteer { get; private set; }
    public float LastThrottle { get; private set; }
    public float LastBrake { get; private set; }
    // Whether the gap to the car ahead in an oval lane train set this step's speed, and the brake it asked for.
    public bool LastTrainBinding { get; private set; }
    public float LastTrainBrake { get; private set; }
    [Tooltip("Oval lane train (SplineDriver.trainFollowing): how far too quick for the gap (m/s) the car runs on a lift alone before it touches the brake.")]
    public float trainBrakeMargin = 1f;
    [Tooltip("Oval lane train: brake per m/s past trainBrakeMargin (0.08 = 8% brake, ~0.8 m/s², a metre a second over). Hard braking only in an emergency.")]
    public float trainBrakeGain = 0.08f;
    [Tooltip("Oval lane train: backing out of a squeeze with a car alongside (SplineDriver.TrainSqueezed), the seconds the throttle takes to come all the way off - a smooth lift, never the brake.")]
    public float squeezeLiftSeconds = 0.7f;
    float _squeezeThrottle = 1f;   // the throttle that lift is at; 1 = not lifting for one
    public float Upset => _upset;   // 0..1, see Impact Upset

    void Awake()
    {
        _spline = GetComponent<SplineDriver>();
        _car = GetComponent<PlayerVehicleController>();
    }

    // Switched on in the middle of a hit (FormationController.KnockLoose), the model already seeded and about to be shoved:
    // the seed on the next step would put it back where it was, straight and at its old speed.
    public void KeepModelState()
    {
        if (_tireModel == null) _tireModel = GetComponent<TireModel>();
        if (_tireState == null) _tireState = GetComponent<TireState>();
        _seeded = true;
    }

    void OnEnable()
    {
        // SplineDriver stops writing the transform (the dynamic model owns it); PlayerVehicleController takes AI inputs.
        if (_spline != null) _spline.HandToModel();
        if (_car != null) _car.externalInput = true;
        // Re-seed whenever re-enabled (e.g. handing back from a kinematic formation lap) so the car picks up
        // its current spline pose + speed instead of driving on from a stale internal state.
        _seeded = false;
        // The brain reads the car's speed back from this. It was last written before the kinematic pace lap
        // (0 on the grid), and a flat-out brain that synced to it on the green step seeded every car at a
        // standstill - the whole field stopped dead on top of itself at the green.
        if (_spline != null) _spline.externalActualSpeedMps = _spline.CommandedSpeedMps;
        _recovering = false;
        ForgetRecovery();
        _spinScrubbing = false;
        mistakeLiftShare = 1f;
        _hasPrevError = false;
        _kickYawDeg = _kickLatMps = _upset = 0f;
        _laneFfGain = laneFeedForwardInitial;
        if (_car != null) { _car.CarImpactApplied -= OnCarImpact; _car.CarImpactApplied += OnCarImpact; }
    }

    void OnDisable()
    {
        if (_car == null) return;
        _car.CarImpactApplied -= OnCarImpact;
        _car.wallMayPivot = false;
    }

    void ForgetRecovery()
    {
        _gathering = _rejoining = false;
        _turnSide = 0f;
        _stuck.Reset();
    }

    // Nobody can drive this one off: it is stopped because it is finished, not stuck.
    bool CannotDrive()
    {
        if (_car.CannotMove || _car.EngineBlown || _car.WheelOff) return true;
        if (_retirement == null) _retirement = GetComponent<AIRetirement>();
        return _retirement != null && _retirement.BrokenDown;
    }

    // A car-vs-car hit landed this step (VehicleCollision runs after us, so LastSteer/Throttle/Brake are what the
    // driver had just asked for). Hits on consecutive steps add up. The reaction time runs from the first hit: a
    // driver already correcting one is not surprised by the next, and corrects on - with a weaker catch, if it is a
    // harder hit. Starting the reaction over froze the wheel in the middle of the correction: a bump draft's second
    // tap held 0.10-0.30 of lock for up to half a second at 195 mph and turned the car into the next lane (Daytona
    // soak races, 2026-12-22: Haley into Jones, Riggs into Gibbs).
    void OnCarImpact(float yawKickDeg, float lateralDvMps)
    {
        if (!impactUpset || !_seeded || _spline == null || PitRoad.IsDrivingDown(_spline) || _spline.IsHeldStill) return;
        _kickYawDeg += Mathf.Abs(yawKickDeg);
        _kickLatMps += Mathf.Abs(lateralDvMps);
        float u = Mathf.Max(
            Mathf.InverseLerp(upsetYawKickMinDeg, Mathf.Max(upsetYawKickFullDeg, upsetYawKickMinDeg + 0.1f), _kickYawDeg),
            Mathf.InverseLerp(upsetLateralDvMin, Mathf.Max(upsetLateralDvFull, upsetLateralDvMin + 0.01f), _kickLatMps));
        if (u <= 0f) return;
        if (_upset <= 0f)
        {
            // Freeze what the driver was doing as the hit landed.
            _heldSteer = LastSteer; _heldThrottle = LastThrottle; _heldBrake = LastBrake;
            _upset = u;
            _upsetAge = 0f;
        }
        else if (u > _upset + 0.1f)
        {
            bool correcting = _upsetAge >= UpsetReaction(_upset);
            _upset = u;
            if (correcting) _upsetAge = UpsetReaction(u);   // past the reaction: only the recovery starts over
        }
    }

    [Header("Fuel")]
    [Tooltip("Laps in hand the driver wants on top of the laps left before it stops saving fuel.")]
    public float fuelSaveMarginLaps = 0.5f;
    [Tooltip("The least throttle a car saving fuel lifts to. Gentle (Josh, 2026-11-21): a car short of fuel saves what it " +
             "can in the draft and, if it still will not make it, runs dry or pits (the Auto car's PIT button) - a car at " +
             "half throttle in a 190 mph pack was a wreck waiting.")]
    [Range(0.5f, 1f)] public float fuelSaveMinThrottle = 0.85f;
    FuelTank _fuelTank;
    AIRacingBehaviour _racing;

    // How far off the gas (0..1) the player is holding their car on Auto: the LIFT pedal (DriveModeController).
    [System.NonSerialized] public float playerLift;

    // The most throttle this car can use and still finish on the fuel it has (1 = no saving needed).
    float FuelThrottleCap()
    {
        if (_fuelTank == null) _fuelTank = GetComponent<FuelTank>();
        if (_fuelTank == null || !_fuelTank.Planned) return 1f;
        if (RaceLength.RequiredStops > 0) return 1f;   // the pit stop makes the distance, not the lift
        // Never while a pack is still forming off a start or restart: the player's Auto car on a 10 L load held 50%
        // throttle from the green and the field behind ran into it (Daytona, 2026-11-21).
        if (_racing == null) _racing = GetComponent<AIRacingBehaviour>();
        if (TrackConditions.AiPackRacing && _racing != null && _racing.SettlingAfterGreen) return 1f;
        var rd = RaceDirector.Instance;
        float progress = RaceDirector.Progress01;
        if (rd == null || rd.raceLaps <= 0 || progress < 0f) return 1f;   // -1: race distance not known yet
        float lapsLeft = rd.raceLaps * (1f - progress);
        return Draftmaster.Sim.FuelPlan.ThrottleCapToFinish(_fuelTank.fuelLitres, lapsLeft, _fuelTank.LitresPerLapFull,
                                                             fuelSaveMarginLaps, fuelSaveMinThrottle);
    }

    float UpsetReaction(float u) => Mathf.Lerp(upsetReactionMin, upsetReactionMax, u);
    float UpsetRecover(float u) => Mathf.Lerp(upsetRecoverMin, upsetRecoverMax, u);

    void FixedUpdate()
    {
        if (_spline == null || _car == null || _spline.track == null || _spline.vehicleInfo == null) return;

        // Don't seed until SplineDriver has actually placed the car (TrackLength>0 means Rebuild has run).
        if (_spline.TrackLength <= 0f) return;

        Vector3 seedWorld = _spline.track.transform.TransformPoint(
            new Vector3(_spline.CommandedLocalPos.x, _spline.CommandedLocalPos.y, 0f));

        // Place the car on the grid/pit and align heading before handing over to the dynamic model.
        // While the car is held still, keep re-seeding: SplineDriver.Rebuild can populate the spline
        // before its Start computes the real pit-box pose, so a one-shot seed can latch the wrong (origin)
        // pose on a frozen car. Re-seeding every held frame pins the car to its box once Start runs, and
        // SeedPose zeroes the model's velocity so a parked car can't creep or be shoved out of its box by
        // a neighbour. This tracks IsHeldStill, not the race phase: practice parks cars with parkedHold
        // while the phase is already Green, so a PreGrid-only test let the whole pit lane roll.
        if (!_seeded || _spline.IsHeldStill)
        {
            // Tyre components are added by other Start()s after our Awake — keep re-resolving while held.
            if (_tireModel == null) _tireModel = GetComponent<TireModel>();
            if (_tireState == null) _tireState = GetComponent<TireState>();
            _car.SeedPose(new Vector2(seedWorld.x, seedWorld.y), _spline.CommandedHeadingDeg, _spline.CommandedSpeedMps);
            _spline.externalActualSpeedMps = _spline.CommandedSpeedMps;
            _seeded = true;
            _spinScrubbing = false;
            ForgetRecovery();
            return;
        }

        float speed = _car.SpeedMps;

        // --- Impact upset: during the reaction time the inputs are held (applied at the end); after it, `catch`
        // scales the stabilising terms from what the upset leaves (1 - upset) back up to full over the recovery.
        float dtStep = Time.fixedDeltaTime;
        float kickDecay = Mathf.Exp(-dtStep / Mathf.Max(upsetKickMemory, 0.01f));
        _kickYawDeg *= kickDecay;
        _kickLatMps *= kickDecay;
        bool holding = false;
        float catchScale = 1f;
        if (_upset > 0f)
        {
            if (!impactUpset) _upset = 0f;
            else
            {
                _upsetAge += dtStep;
                float reaction = UpsetReaction(_upset), recover = UpsetRecover(_upset);
                if (_upsetAge < reaction) { holding = true; catchScale = 1f - _upset; }
                else if (_upsetAge < reaction + recover)
                    catchScale = Mathf.Lerp(1f - _upset, 1f, (_upsetAge - reaction) / Mathf.Max(recover, 0.01f));
                else _upset = 0f;
            }
        }

        // --- Slide state: body slip angle is how far the velocity vector points away from the nose. Past
        // slideStartDeg the car is sliding — winding on more lock or more throttle only makes it worse.
        // Not on a pit-box move (SplineDriver.PitLateralPathActive): that is made at a crawl, where the slip angle is
        // noise - a little sideways creep over almost no forward speed reads as a huge slide - and a slide cuts the
        // throttle and winds on countersteer. A car pulling out of its box at full lock sat there for twenty seconds.
        float slipDeg = _spline.PitLateralPathActive ? 0f : _car.SlipAngleDeg;
        float slide01 = Mathf.InverseLerp(slideStartDeg, Mathf.Max(slideFullDeg, slideStartDeg + 0.1f), Mathf.Abs(slipDeg));

        // --- Steering: pure-pursuit toward a point AHEAD on the racing line. Lookahead scales with speed, then
        // is capped by the tightest upcoming turn radius so the car aims short into tight corners (sharp turn-in,
        // no running wide) while keeping a long smooth aim on straights and gradual sweepers.
        float lookahead = Mathf.Clamp(speed * lookaheadTime, lookaheadMin, lookaheadMax);
        float radius = _spline.CurvatureRadiusAhead(curvatureScan);
        if (radius < float.MaxValue)
            lookahead = Mathf.Min(lookahead, Mathf.Max(lookaheadMin, radius * radiusLookaheadFactor));
        // A crashed car drives round like a real one (RecoveryTurn), unless it is stuck. Not on pit road, where the box
        // moves are made at a crawl on full lock.
        bool onPitRoad = PitRoad.IsDrivingDown(_spline);
        bool likeARealCar = !_stuck.Is && !onPitRoad;
        if (onPitRoad) _rejoining = false;
        if (_recovering && !likeARealCar) lookahead = lookaheadMin; // aim close: get back ON the line, not down the road
        else if (_recovering || _rejoining) lookahead = Mathf.Max(lookahead, recoveryAimM);
        Vector2 aheadLocal;
        // Turning into a pit box: aim pitBoxAimM down the lane from the car itself, on the move it is making.
        if (_spline.PitLateralPathActive && _spline.ProjectOntoPit(transform.position, out float carPitD, out float carPitLat))
            aheadLocal = _spline.PitAimPoint(carPitD, carPitLat, pitBoxAimM);
        else
            aheadLocal = _spline.PathPointAhead(lookahead);
        Vector3 targetWorld = _spline.track.transform.TransformPoint(new Vector3(aheadLocal.x, aheadLocal.y, 0f));
        Vector2 toTarget = (Vector2)targetWorld - (Vector2)transform.position;
        float steerInput = 0f;
        float noseErrorDeg = 0f;
        float wideLift01 = 0f;
        if (toTarget.sqrMagnitude > 1e-4f)
        {
            float bearingDeg = Mathf.Atan2(toTarget.y, toTarget.x) * Mathf.Rad2Deg;
            noseErrorDeg = Mathf.DeltaAngle(_car.HeadingDeg, bearingDeg);

            // Recovery hysteresis: a spun car (nose way off the path direction) creeps and steers hard until
            // realigned, instead of chasing its old commanded speed while pointing across the track.
            if (!_recovering && Mathf.Abs(noseErrorDeg) > recoveryEnterDeg) _recovering = true;
            else if (_recovering && Mathf.Abs(noseErrorDeg) < recoveryExitDeg) { _recovering = false; _rejoining = likeARealCar; }

            // Steering reference blends from the nose to the COURSE (nose + slip) as a slide builds: at full
            // slide the controller aims the velocity vector at the path rather than the nose. Note this ADDS lock
            // when a car slides wide (velocity outside the nose); slipCatchDeg below is the actual countersteer.
            float refHeadingDeg = _car.HeadingDeg + slipDeg * slide01;
            float headingError = Mathf.DeltaAngle(refHeadingDeg, bearingDeg);
            float authority = Mathf.Clamp01(speed / Mathf.Max(lowSpeedCutoff, 0.1f));
            // The low-speed ramp exists to stop wobble at crawl in normal running; a recovering car NEEDS lock
            // from near-standstill (the kinematic low-speed branch is stable), so keep most of the authority.
            if (_recovering) authority = Mathf.Max(authority, 0.6f);
            // Turning into a pit box is done at a crawl and needs the lock: with the ramp a car making the cut
            // across to its box had a third of its steering at 2 m/s and stopped half out of the box, on the lane.
            if (_spline.PitLateralPathActive) authority = Mathf.Max(authority, pitBoxSteerAuthority);
            float maxSteer = Mathf.Max(_spline.vehicleInfo.maxSteeringAngle, 1f);
            // PD: the derivative term opposes the error's rate of change. Clamped so a one-frame target jump
            // (lane rejoin, recovery toggle) can't spike the steering; skipped on the first sample after a seed.
            float errorRate = 0f;
            if (_hasPrevError && Time.fixedDeltaTime > 0f)
                errorRate = Mathf.Clamp(Mathf.DeltaAngle(_prevHeadingError, headingError) / Time.fixedDeltaTime, -180f, 180f);
            _prevHeadingError = headingError;
            _hasPrevError = true;
            // Cross-track: how far the car's centre is off the planned line (the line through the brain's point,
            // along its direction), steered back against. Faded out in a slide or recovery, where the job is
            // catching the car, not placing it.
            float crossDeg = 0f;
            LastCrossTrackMetres = 0f;
            bool haveOffset = false;
            float xtGain = CrossTrackGain;
            if ((xtGain > 0f || wideLiftEndMetres > 0f) && !_recovering)
            {
                Vector2 p0 = _spline.PathPointAhead(0f), p1 = _spline.PathPointAhead(3f);
                Vector3 w0 = _spline.track.transform.TransformPoint(new Vector3(p0.x, p0.y, 0f));
                Vector3 w1 = _spline.track.transform.TransformPoint(new Vector3(p1.x, p1.y, 0f));
                Vector2 t = (Vector2)(w1 - w0);
                if (t.sqrMagnitude > 1e-4f)
                {
                    t.Normalize();
                    Vector2 left = new Vector2(-t.y, t.x);
                    float offset = Vector2.Dot((Vector2)transform.position - (Vector2)w0, left);
                    LastCrossTrackMetres = offset;
                    haveOffset = true;
                    if (xtGain > 0f)
                        crossDeg = -Mathf.Atan(xtGain * offset / (speed + crossTrackSoftening)) * Mathf.Rad2Deg;
                    crossDeg = Mathf.Clamp(crossDeg, -crossTrackMaxDeg, crossTrackMaxDeg) * (1f - slide01);
                }
            }
            // Yaw damping. The arc that carries the car to the aim point wants yaw rate 2·v·sin(α)/L, with α
            // measured from the direction of TRAVEL (nose + body slip): from the nose, a car cornering at 6-9° of
            // slip reads its aim point as nearly dead ahead, so the damping asked for too little rotation, held
            // the car a metre wide of its line, and put it off at Watkins Glen's bus stop.
            float yawDeg = 0f;
            if (yawRateGain > 0f && !_recovering && _car.pitSpin <= 0f)   // the spin out of a pit box is meant
            {
                float courseErrorDeg = Mathf.DeltaAngle(_car.HeadingDeg + slipDeg, bearingDeg);
                float wantYaw = 2f * speed * Mathf.Sin(courseErrorDeg * Mathf.Deg2Rad) / Mathf.Max(toTarget.magnitude, 1f) * Mathf.Rad2Deg;
                yawDeg = yawRateGain * (wantYaw - _car.YawRateDeg);
            }
            // Countersteer past the slip limit: wheels toward the velocity, against the extra lock the
            // course-referenced terms above ask for as the car slides.
            float slipCatchDeg = 0f;
            if (slipLimitGain > 0f && !_recovering)
                slipCatchDeg = Mathf.Sign(slipDeg) * Mathf.Max(0f, Mathf.Abs(slipDeg) - slipLimitDeg) * slipLimitGain;
            // How far the car has slid wide of its line (the outside of a slide is the side the velocity points).
            if (haveOffset && wideLiftEndMetres > 0f)
                wideLift01 = Mathf.InverseLerp(wideLiftStartMetres, Mathf.Max(wideLiftEndMetres, wideLiftStartMetres + 0.01f),
                                               LastCrossTrackMetres * Mathf.Sign(slipDeg))
                             * Mathf.InverseLerp(3f, Mathf.Max(slideStartDeg, 3.1f), Mathf.Abs(slipDeg))    // sliding, not just off-line
                             * catchScale;
            float laneFfDeg = LaneFeedForwardDeg(speed, haveOffset, slide01, catchScale);
            float headingGain = yawRateGain > 0f ? steerGain * dampedSteerGainScale : steerGain;
            float steerAngleDeg = Mathf.Clamp(headingError * headingGain + (errorRate * steerDamping + yawDeg + slipCatchDeg) * catchScale + crossDeg + laneFfDeg,
                                              -maxSteer, maxSteer) * authority;
            // PlayerVehicleController maps desiredSteer = -steerIn * maxSteeringAngle, so invert to request this angle.
            steerInput = -steerAngleDeg / maxSteer;
            // Hold against bent bodywork's pull (feed-forward), rather than letting the heading loop find it by
            // running a standing error — which on a heavily damaged car was metres off the line and then off.
            steerInput = Mathf.Clamp(steerInput + _car.DamagePullSteerInput, -1f, 1f);

            // Superspeedway pack: at 190 mph the line wants half a degree of wheel, and the car's own speed scaling
            // still left the AI ~6 deg, reached in a few hundredths of a second. A bump draft's nudge was answered
            // -0.33, +0.25, then full lock, and the car turned down into the next lane (Daytona, 2026-11-21, twice).
            // Here the wheel is capped and slewed at speed; a car that has actually spun (recovery) keeps all of it.
            if (TrackConditions.AiPackRacing && !_recovering)
            {
                float sf = Mathf.Clamp01(speed / Mathf.Max(1f, packSteerCapFullMph * 0.44704f));
                float cap = Mathf.Lerp(1f, packHighSpeedSteerCap, sf);
                steerInput = Mathf.Clamp(steerInput, -cap, cap);
                // Catching a hit wants quicker hands than holding a line: the slow slew put the answer to a bump a
                // quarter-second behind the yaw, and it landed as the car was already swinging back.
                float slew = Mathf.Lerp(20f, packSteerSlewPerSec, sf) * (_upset > 0f ? packUpsetSlewScale : 1f);
                if (_hasPackSteer)
                    steerInput = Mathf.MoveTowards(_packSteer, steerInput, slew * Time.fixedDeltaTime);
            }
            // Smooth hands in normal running: the PD, yaw-damping and feed-forward terms are worked out afresh every
            // physics step off an aim point that steps between line samples, and the wheel answered every step -
            // reversing every one or two (72 times in one Texas lap's turns), which read on screen as sawing at the
            // wheel through Turn 3 (Josh, 2026-11-28). A short low-pass takes that chatter out; a slide, a spin, an
            // impact or a pit-box move keeps the raw, quick answer.
            if (steerSmoothingSeconds > 0f && !_recovering && _upset <= 0f && slide01 < 0.25f && !_spline.PitLateralPathActive
                && !TrackConditions.AiPackRacing && _hasSmoothSteer)
                steerInput = Mathf.Lerp(_smoothSteer, steerInput, 1f - Mathf.Exp(-Time.fixedDeltaTime / steerSmoothingSeconds));
            _gathering = _recovering && likeARealCar && Draftmaster.Sim.RecoveryTurn.Gathering(_gathering, _car.TravelAngleDeg, speed);
            // The way round is picked once it has stopped spinning, not from wherever the nose was on its way past.
            _turnSide = _recovering && !_gathering ? Draftmaster.Sim.RecoveryTurn.Side(_turnSide, noseErrorDeg) : 0f;
            if (_recovering && likeARealCar)
            {
                // Wheels straight until it has stopped sliding, then round on a real car's turning circle.
                float lockDeg = _gathering ? 0f
                    : Draftmaster.Sim.RecoveryTurn.LockDeg(speed, _spline.vehicleInfo.wheelbase, recoveryTurnRadiusM, recoveryLateralMps2, maxSteer);
                float turnDeg = _turnSide * Mathf.Min(lockDeg, Mathf.Abs(noseErrorDeg) * steerGain);
                float want = Mathf.Clamp(-turnDeg / maxSteer + _car.DamagePullSteerInput, -1f, 1f);
                steerInput = _hasSmoothSteer ? Mathf.MoveTowards(_smoothSteer, want, recoverySteerPerSec * Time.fixedDeltaTime) : want;
            }
            else if (_rejoining && (speed > recoveryAimM / Mathf.Max(0.1f, lookaheadTime)
                                    || (haveOffset && Mathf.Abs(LastCrossTrackMetres) < 1.5f && Mathf.Abs(noseErrorDeg) < 10f)))
                _rejoining = false;
            _smoothSteer = steerInput;
            _hasSmoothSteer = true;
            _packSteer = steerInput;
            _hasPackSteer = true;
        }

        // --- Speed: throttle when under the commanded speed, brake when over.
        float commandedMps = _spline.CommandedSpeedMps;
        // Drive to what the brain is asking for, not its accel-curve ramp up to it (SplineDriver.driveToTarget) -
        // chasing the ramp held the throttle at 30-70% all lap and the car never once ran wide open.
        if (_spline.DrivesToTarget)
            commandedMps = _spline.TargetMph / 2.237f;
        bool lifts = liftToThePlan && _spline.DrivesToTarget && !TrackConditions.AiFlatOut;   // flat out has its own rule, below
        float brakeToMps = lifts ? Mathf.Max(commandedMps, _spline.BrakeMph / 2.237f) : commandedMps;
        LastProfileMps = commandedMps;
        LastGripCapMps = float.MaxValue;

        // Grip governor: never command more speed than the LIVE friction circle can hold on the tightest radius
        // coming up within the scan window. The baked profile used spawn-time grip — tyre wear, the grip slider,
        // and pace-stretched targets can all push it past what the physics can actually corner at; this cap is
        // what keeps the car under its limit instead of understeering off the road.
        if (!PitRoad.IsDrivingDown(_spline))
        {
            float aLatMax = LiveLateralAccelLimitMps2();
            // On a banked turn the car holds more than its flat-ground grip (BankedGrip, as the physics applies it).
            float bankNow = _car != null ? _car.CurrentBankDeg : 0f;
            float gripRadius = _spline.CurvatureRadiusAhead(Mathf.Max(8f, speed * gripScanTime * Mathf.Clamp(1f - 1.5f * (_spline.brakeLater - 1f), 0.4f, 1f)));
            if (aLatMax > 0.1f && gripRadius < float.MaxValue)
            {
                // What the car can hold on that radius, not what the tyre peaks at (AIGrip). On a bank the usable share
                // is of the tyres' part only - it used to be taken off gravity's pull down the bank as well, which held
                // a car 10 mph and more under what it was planned for through a banked turn.
                float vGrip = AIGrip.BankedCornerSpeed(gripRadius, aLatMax, bankNow, gripUtilization, _spline.vehicleInfo.downforce);
                LastGripCapMps = vGrip;
                if (commandedMps > vGrip) commandedMps = vGrip;
                if (brakeToMps > vGrip) brakeToMps = vGrip;
            }
        }

        float lapseMps = commandedMps * mistakeLiftShare;
        if (_recovering)
        {
            float recoverMps = likeARealCar ? recoveryDriveMps : recoverySpeedMps;
            commandedMps = Mathf.Min(commandedMps, recoverMps);
            brakeToMps = Mathf.Min(brakeToMps, recoverMps);
        }

        float speedError = commandedMps - speed;
        // A slide cuts throttle (power past saturated rears just rotates the car further) and softens the brake
        // (forward weight transfer unloads the rear mid-slide) — the tyres get their lateral budget back to catch it.
        // An upset driver is slow to come off the power and the brake as well as to catch the steering.
        float slideCut01 = slide01 * catchScale;
        float throttle = Mathf.Clamp01(speedError * speedGain) * (1f - slideCut01) * (1f - wideLift01);
        // A lift sheds coastDecel: up to there it can follow the corners' speed on its own, past twice that it can't.
        // None coming down to the pit speed limit either.
        float ease = lifts && !_recovering && !_spline.SlowingForPit
            ? 1f - Mathf.InverseLerp(_car.coastDecel, 2f * _car.coastDecel, _spline.CornerBrakingMps2(speed))
            : 0f;
        float tooFast = speed - brakeToMps - speed * brakeMarginShare * ease;
        float brake = Mathf.Clamp01(tooFast * speedGain);
        if (ease > 0f)
            brake = Mathf.Lerp(brake, Mathf.Clamp01(Mathf.Max(tooFast * brakeEaseGain, (tooFast - brakeEaseMps) * speedGain)), ease);
        // The player's Attack pick, close up behind a car (RoadCourseTactics.AttackBrake): the easing above would coast into it.
        if (!TrackConditions.AiFlatOut && _spline.BumperCheckMps2 > 0f)
        {
            brake = Mathf.Max(brake, Mathf.Clamp01(_spline.BumperCheckMps2 / Mathf.Max(1f, _car.FullBrakeDecelMps2(speed))));
            throttle = 0f;
        }
        brake *= 1f - slideBrakeCut * slideCut01;
        if (TrackConditions.AiFlatOut && !PitRoad.IsDrivingDown(_spline) && !_recovering)
        {
            // Flat out in a pack the car ahead is a bumper away: ease the throttle off over the last few tenths of a
            // m/s rather than switching to the brake at the first one - that slammed between the two every second
            // and read as the whole pack lifting. The brake is only for real closing speed.
            throttle = Mathf.Clamp01(1f + speedError * speedGain * 2f) * (1f - slideCut01) * (1f - wideLift01);
            // Proportional, and gentle: a car that stood on the brakes for a 14 mph gap made the car behind stand
            // on them harder still, and a whole line went from 200 to 140 mph. Full brakes only past
            // flatOutPanicMps over - something stopped or spinning ahead.
            float over = -speedError;
            brake = over >= flatOutPanicMps ? 1f : Mathf.Clamp01((over - flatOutBrakeMargin) * flatOutBrakeGain);
            if (over > flatOutHardOverMps)
                brake = Mathf.Max(brake, Mathf.Clamp01((flatOutHardOverMps - flatOutBrakeMargin) * flatOutBrakeGain
                                                       + (over - flatOutHardOverMps) * flatOutHardGain));
            // Nearly on a bumper and still closing too fast to bump it: the brake that takes the run out by the time it gets there.
            if (_spline.BumperCheckMps2 > 0f && over > 0f)
            {
                brake = Mathf.Max(brake, Mathf.Clamp01(_spline.BumperCheckMps2 / Mathf.Max(1f, _car.FullBrakeDecelMps2(speed))));
                throttle = 0f;
            }
            brake *= 1f - slideBrakeCut * slideCut01;
        }
        // An oval lane train (SplineDriver.TrainActive): where the gap to the car ahead allows less than the speed
        // plan, it is held on the throttle - a lift sheds the speed - and the brake only comes in once the car is
        // trainBrakeMargin too quick, gently. Full braking only when closing is an emergency. The speed plan's own
        // braking for a corner is untouched (throttle is the lower of the two asks, brake the higher).
        LastTrainBinding = false;
        LastTrainBrake = 0f;
        bool squeezed = _spline.TrainActive && _spline.TrainSqueezed && !PitRoad.IsDrivingDown(_spline) && !_recovering;
        bool trainBinds = _spline.TrainActive && !PitRoad.IsDrivingDown(_spline) && !_recovering && _spline.TrainCapMps < commandedMps;
        // The lift starts from the pedal as it is. It used to start from what the speed plan alone wanted - flat out - so a
        // car on the brakes for the car ahead went to full throttle as it drew half a lane across from it, and into it
        // (Texas, 2026-12-08: Busch into Ware, Elliott into Johnson, T.Dillon into the player).
        if (!squeezed || !trainBinds) _squeezeThrottle = LastThrottle;
        if (trainBinds)
        {
            float trainError = _spline.TrainCapMps - speed;
            float trainThrottle = Mathf.Clamp01(trainError * speedGain) * (1f - slideCut01) * (1f - wideLift01);
            float trainBrake = _spline.TrainEmergency
                ? Mathf.Clamp01(-trainError * speedGain)
                : Mathf.Clamp01((-trainError - trainBrakeMargin) * trainBrakeGain);
            // Closing in, over the gap's cap: the dab of brake the approach was planned on (TrainFollow), fed forward so
            // the car matches the car ahead's speed at the gap - not left to build trainBrakeMargin of overspeed first.
            if (!_spline.TrainEmergency && trainError < 0f && _spline.TrainBrakeDecelMps2 > 0f)
                trainBrake = Mathf.Max(trainBrake, Mathf.Clamp01(_spline.TrainBrakeDecelMps2 / Mathf.Max(1f, _car.FullBrakeDecelMps2(speed))));
            if (squeezed)
            {
                // Eased off from wherever the throttle was, and back on the same way.
                _squeezeThrottle = Mathf.MoveTowards(_squeezeThrottle, trainThrottle,
                                                     Time.fixedDeltaTime / Mathf.Max(0.05f, squeezeLiftSeconds));
                trainThrottle = _squeezeThrottle;
                trainBrake = 0f;
            }
            trainBrake *= 1f - slideBrakeCut * slideCut01;
            throttle = Mathf.Min(throttle, trainThrottle);
            brake = Mathf.Max(brake, trainBrake);
            commandedMps = _spline.TrainCapMps;
            LastTrainBinding = true;
            LastTrainBrake = trainBrake;
        }
        if (rearSlipBrakeRelease > 0f)
        {
            float rearSlip = Mathf.Abs(_car.SlipRearDeg);
            float release = Mathf.InverseLerp(rearSlipBrakeStartDeg,
                                              Mathf.Max(rearSlipBrakeFullDeg, rearSlipBrakeStartDeg + 0.1f), rearSlip);
            brake *= 1f - rearSlipBrakeRelease * release * catchScale;
        }

        brake *= brakeScale;   // a brake-fade mistake (AIRacingBehaviour.mistakeAsBrakeFade)

        // Saving fuel: if what is in the tank wouldn't make the finish flat out, lift to the throttle that does
        // (FuelPlan.ThrottleCapToFinish, half a lap in hand). A car with a stop to come refuels there instead.
        throttle = Mathf.Min(throttle, FuelThrottleCap());

        if (mistakeLiftShare < 1f && speed > lapseMps && !PitRoad.IsDrivingDown(_spline)) throttle = 0f;

        // Spun loose by a hit (PlayerVehicleController.IsSpinSliding): the tyres have let go and no steering
        // catches it. "When in doubt, both feet in" - off the throttle, on the brakes, until it bites again.
        // Once it has really started to spin they stay in until the car is down to spinScrubToMph, bite or no bite.
        _spinScrubbing = spinScrubToMph > 0f && !PitRoad.IsDrivingDown(_spline)
            && Draftmaster.Sim.SpinSlide.MustScrub(_spinScrubbing, _car.TravelAngleDeg, speed, spinScrubStartDeg, spinScrubToMph / 2.237f);
        if (_car.IsSpinSliding || _spinScrubbing || _gathering) { throttle = 0f; brake = 1f; }

        _stuck.Step(transform.position, throttle > 0.05f && !onPitRoad && !CannotDrive(), dtStep, recoveryStuckSeconds);
        _car.wallMayPivot = _stuck.Is;

        // Still reacting to a hit: the driver hasn't moved their hands or feet yet.
        if (holding)
        {
            steerInput = _heldSteer; throttle = _heldThrottle; brake = _heldBrake;
            // The pack slew runs on from the wheel the driver is actually holding. It used to run on toward the
            // computed steer under the hold, so the hold ended in a step straight to the cap (0.01 -> 0.40 at 190 mph,
            // Bell, Daytona, 2026-11-21) and the slide it started was past catching.
            _packSteer = steerInput;
        }

        // The player's LIFT pedal on Auto (DriveModeController): off the gas by as much as they ask, and nothing else.
        if (playerLift > 0f) throttle = Mathf.Min(throttle, 1f - playerLift);

        _car.SetInput(steerInput, throttle, brake);

        LastNoseErrorDeg = noseErrorDeg;
        LastSlipDeg = slipDeg;
        LastCommandedMps = commandedMps;
        LastSteer = steerInput;
        LastThrottle = throttle;
        LastBrake = brake;

        // Feed actual speed back so the brain advances its path point with the real car (prevents the commanded
        // point running away when the car is slowed by contact/understeer).
        _spline.externalActualSpeedMps = speed;
    }

    // Oval lane holding (laneFeedForward): wheel angle (deg, + = left, as steerAngleDeg) toward the inside of the
    // lane's bend, in proportion to the lateral acceleration the lane asks for at this speed. The gain learns from
    // how far the car sits wide of its lane in a bend, so whatever this car and track need - more slip, less grip -
    // it settles on. 0 whenever the car isn't holding an oval lane, so road courses never see it.
    float LaneFeedForwardDeg(float speed, bool haveOffset, float slide01, float catchScale)
    {
        if (!laneFeedForward || !_spline.LaneFollowing || PitRoad.IsDrivingDown(_spline) || _recovering) return 0f;
        float at = -SplineDriver.PathPointAheadOfCentre + speed * laneFeedForwardLeadTime;
        float kappa = _spline.LineCurvatureAhead(at, out float insideSide);
        if (insideSide == 0f) return 0f;
        // Averaged over a window round that point: a fixed lane on an arc-and-straight oval switches its curvature on
        // in one step at turn-in (and off at the exit), and fed straight through, that step kicked the wheel - the
        // car leant in to 25 deg/s of yaw entering Texas's Turn 3 and settled to 16 over the next 80 m (2026-11-28).
        if (laneFeedForwardWindowMetres > 0f)
        {
            float sum = kappa, half = laneFeedForwardWindowMetres;
            int count = 1;
            for (float o = half / 3f; o <= half + 0.01f; o += half / 3f)
            {
                sum += _spline.LineCurvatureAhead(at - o, out _) + _spline.LineCurvatureAhead(at + o, out _);
                count += 2;
            }
            kappa = sum / count;
        }
        float aLat = kappa * speed * speed;
        // Learn only in a settled bend: the car not sliding, not just hit, at speed, and the bend real.
        // Not mid lane change either: the error then is the blend leading the car, not the car running wide.
        if (haveOffset && slide01 <= 0f && catchScale >= 1f && speed > 15f && aLat > 2f && !_spline.LaneChanging)
        {
            float wide = LastCrossTrackMetres * insideSide;   // + = toward the outside of the bend
            _laneFfGain = Mathf.Clamp(_laneFfGain + laneFeedForwardLearnRate * wide * aLat * Time.fixedDeltaTime,
                                      -laneFeedForwardMax, laneFeedForwardMax);
        }
        return _laneFfGain * aLat * -insideSide;   // a bend to the left (inside -1) wants left (+) lock
    }

    // Lateral-accel ceiling (m/s²) the dynamic model can generate RIGHT NOW: maxLateralG × the same grip
    // multipliers PlayerVehicleController folds into its friction circle (global+AI track conditions, live tyre state).
    // Before downforce, which depends on the speed being worked out (AIGrip.BankedCornerSpeed).
    float LiveLateralAccelLimitMps2()
    {
        var vi = _spline.vehicleInfo;
        if (vi == null || vi.maxLateralG <= 0.01f) return 0f;
        float grip = TrackConditions.AiEffective * _spline.driverGrip;
        if (_tireModel != null) grip *= _tireModel.OverallGrip;
        else if (_tireState != null) grip *= _tireState.GripMultiplier;
        // Bent bodywork costs grip in the car's friction circle; without it here a car carrying heavy damage
        // was still commanded its undamaged corner speed and ran wide (incident log 2026-09-24: 0.85-0.90
        // damage cars going off in the R133 right-hander at 40 m/s, well under the undamaged cap of 57).
        if (_car != null) grip *= _car.DamageGripFactor * _car.DirtyAirGrip;   // and the wake of a car ahead
        return vi.maxLateralG * Mathf.Max(0.05f, grip) * 9.81f;
    }
}
