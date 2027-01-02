using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

// Free-driven player car. DYNAMIC bicycle model: separate front/rear tyres with slip angles and load-dependent
// grip, longitudinal weight transfer, and per-axle wear. This is what produces real understeer (front lets go
// first → car runs wide) and oversteer (rear lets go first → car rotates / slides). Impacts inject yaw rate and
// the tyres damp it out, so a knock means a natural, recoverable slide rather than a scripted snap.
// Implements IVehicleSpeedReadout so SpeedometerUI can read speed, ICollisionResponder for VehicleCollision.
public class PlayerVehicleController : MonoBehaviour, IVehicleSpeedReadout, ICollisionResponder, IFormationMember
{
    // Every live controller in the scene, kept the way OnFootController.All, NPCInteractable.All and
    // CrowdActor.All are.
    //
    // "Where is the player's car" is asked by half a dozen readouts — the telemetry panel, the tyre
    // board, the speedometer, the race HUD, the handling tuner, the minimap, the pit service. Each of
    // them used to answer it with a FindObjectsByType, which walks every object in the scene. That is
    // affordable once; it is not affordable every frame, and it never latches while the player is on
    // foot — there is no human car to find in the paddock, so the search runs again the next frame, and
    // the next, for as long as the player is out of the car. A weekend paddock is tens of thousands of
    // objects (44 motorhomes, a full field, a crowd, the venues), so that was milliseconds a frame of
    // pure scanning plus an array of garbage per call per site, which is what the walking-around
    // choppiness was made of. Registering here turns all of it into a list read.
    public static readonly List<PlayerVehicleController> All = new();

    // The human's car: an enabled controller with no AI driving it (IsHuman). Null while the player is
    // on foot, in a menu, or watching in broadcast mode (which hands the car to an AI brain).
    //
    // The last answer is held and re-checked rather than re-derived, so the common case is one Unity
    // null check and one GetComponent. The AI can take the wheel mid-race (crew chief / broadcast mode)
    // and the car can be swapped for a team-mate's, so this cannot be cached once and trusted forever.
    static PlayerVehicleController _human;
    static int _searchedFrame = -1;

    public static PlayerVehicleController Human
    {
        get
        {
            if (IsHuman(_human)) return _human;

            // Nothing found already this frame: on foot there is no human car at all, and several
            // readouts ask on every frame, so the walk over the field is worth doing once.
            if (_searchedFrame == Time.frameCount) return null;
            _searchedFrame = Time.frameCount;

            _human = null;
            for (int i = 0; i < All.Count; i++)
                if (IsHuman(All[i])) { _human = All[i]; break; }
            return _human;
        }
    }

    // The local player's own car, whoever has the wheel: the human-driven car, or the one Auto is driving for them
    // (DriveModeController.AutoCar). For the readouts that belong to the player's car even while the AI drives it.
    // Unlike Human it can come back switched off - on Auto behind the safety car the SplineDriver moves the car.
    public static PlayerVehicleController Local
    {
        get
        {
            var human = Human;
            if (human != null) return human;
            var drive = DriveModeController.Current;
            var auto = drive != null ? drive.AutoCar : null;
            return auto != null ? auto : null;
        }
    }

    // A live, human-driven car: alive (Unity null, not C# null — a car destroyed this frame is still in
    // the list until its OnDisable runs), enabled, and with no AI at the wheel.
    // A team-mate's car the player has taken over keeps the AI input driver it was built with, switched off
    // (AIHandover.ToHuman). Told by the component being there at all, nobody was driving it: off Auto a phone lost its
    // pedals and turned back to landscape (Josh, 2026-12-31). An AI car whose input driver is only resting - placed by
    // its spline behind the safety car - still has externalInput set and its spline running.
    public static bool IsHuman(PlayerVehicleController pvc) =>
        pvc != null && pvc.isActiveAndEnabled && !AIAtTheWheel(pvc);

    static bool AIAtTheWheel(PlayerVehicleController pvc)
    {
        var input = pvc.GetComponent<SplineInputDriver>();
        if (input == null) return false;
        if (input.enabled || pvc.externalInput) return true;
        var spline = pvc.GetComponent<SplineDriver>();
        return spline != null && spline.enabled;
    }

    [Header("Collision Response")]
    [Tooltip("Bounce-back along the wall normal on a hard hit. 0 = no bounce (slide), 0.3 = lively armco kick.")]
    [Range(0f, 0.8f)] public float restitution = 0.25f;
    [Tooltip("Speed into the wall (m/s) below which a contact doesn't bounce at all — the car stays on the wall and scrapes.")]
    public float wallBounceThreshold = 3f;
    [Tooltip("Speed into the wall (m/s) above the threshold over which bounce ramps up to the full restitution.")]
    public float wallBounceRamp = 10f;
    [Tooltip("Travelling slower than this (mph) the car never bounces or spins off a wall, however square it meets it: it stops against it, or slides along it.")]
    public float wallBounceMinMph = 30f;
    [Tooltip("Travelling at least this fast (mph) a wall hit has its full bounce and spin. Between wallBounceMinMph and this they fade in.")]
    public float wallBounceFullMph = 60f;
    [Tooltip("Wall friction: speed lost along the wall per m/s of impulse taken across it. Scrub follows how hard the car meets the wall, so a light scrape costs little and a steep hit a lot. 0 = frictionless.")]
    [Range(0f, 1f)] public float wallFriction = 0.2f;
    [Tooltip("How much yaw spin an off-centre hit imparts. 0 = none (slide only), 1 = realistic, >1 = arcadey.")]
    [Range(0f, 2f)] public float spinSensitivity = 1f;
    [Tooltip("Max yaw rate a single impact can add (deg/sec). Caps how violent a spin-out gets.")]
    public float maxImpactSpinDeg = 360f;
    [Tooltip("A scrape (into the wall slower than wallBounceThreshold) turns the car flat along the wall over this many seconds instead of kicking it off: the side ends flush with the barrier.")]
    public float wallScrapeSettleSeconds = 0.15f;
    // Whether a wall turns the car flat however slowly it is moving. Only SplineInputDriver turns it on, to free an AI car
    // that is stuck. Off, the car is turned only as fast as its own movement along the wall carries it round: with it on, a
    // car that touched the wall nose first at a crawl swung round on the spot.
    [System.NonSerialized] public bool wallMayPivot;

    [Header("Spin Slide (after a car hit)")]
    [Tooltip("Spun by another car past the break angle, the tyres let go and the car slides on its momentum like a real car turned sideways, instead of catching itself. Player and AI alike (Draftmaster.Sim.SpinSlide).")]
    public bool enableSpinSlide = true;
    [Tooltip("Seconds after a car-vs-car hit during which the car can break away. A spin takes a moment to develop after the contact.")]
    public float spinSlideArmSeconds = 1.5f;
    [Tooltip("A wall hit at least this hard (m/s into the wall) arms the breakaway too. A wreck spins cars off the wall as well as off each other; a scrape along it doesn't.")]
    public float spinSlideWallArmMps = 4f;
    [Tooltip("A car that spins on its own, nobody touching it, lets go too once it is this far sideways (deg between nose and travel). Without it a lone spin kept full grip sideways and stopped dead: Daytona, 174 mph to 15 in 5.5 s, ~1.3 g (Josh, 2026-12-18). 0 = off.")]
    [Range(0f, 120f)] public float spinSlideUnaidedAngleDeg = 45f;
    [Tooltip("Angle between the nose and the direction of travel (deg) that breaks the car away at or below spinSlideLowSpeedMph.")]
    [Range(5f, 120f)] public float spinSlideLowSpeedAngleDeg = 60f;
    public float spinSlideLowSpeedMph = 30f;
    [Tooltip("Angle (deg) that breaks the car away at or above spinSlideHighSpeedMph. Smaller than the low-speed angle: the faster it goes, the less it takes. Linear between the two points.")]
    [Range(2f, 90f)] public float spinSlideHighSpeedAngleDeg = 12f;
    public float spinSlideHighSpeedMph = 180f;
    [Tooltip("No breakaway below this speed (mph): a crawling car pivots on its tyres, it doesn't slide.")]
    public float spinSlideMinMph = 15f;
    [Tooltip("Grip left to both axles while sliding (fraction of normal). Low = the car goes where its momentum takes it, steering does next to nothing. It still scrubs speed sideways.")]
    [Range(0f, 1f)] public float spinSlideGrip = 0.35f;
    [Tooltip("Yaw damping left while sliding (fraction). The damper is a stability aid for a gripping car; left at full it stops a spin dead.")]
    [Range(0f, 1f)] public float spinSlideYawDamping = 0.2f;
    [Tooltip("The tyres bite again once the car is back within this fraction of the break angle and has stopped rotating fast (spinSlideRegripYawDeg)...")]
    [Range(0f, 1f)] public float spinSlideRegripFraction = 0.5f;
    [Tooltip("...turning slower than this (deg/s). A car passing straight in the middle of a 360 keeps sliding.")]
    public float spinSlideRegripYawDeg = 45f;
    [Tooltip("...or once it has scrubbed down to this speed (mph).")]
    public float spinSlideRegripMph = 12f;

    [Header("Vehicle Geometry / Mass")]
    [Tooltip("Fraction of static weight on the FRONT axle. >0.5 = nose-heavy (more front grip, tends to understeer).")]
    [Range(0.4f, 0.65f)] public float frontWeightBias = 0.54f;
    [Tooltip("Centre-of-gravity height (m). Higher = more weight transfer under accel/brake, more pitch-sensitive balance.")]
    public float cgHeight = 0.25f;
    [Tooltip("Yaw inertia scaler. Iz = mass * a * b * this. <1 = darty/nervous rotation, >1 = lazy/stable.")]
    [Range(0.4f, 2f)] public float yawInertiaFactor = 1.0f;

    [Header("Tyre Model")]
    [Tooltip("Cornering stiffness per unit vertical load (1/rad). How sharply slip angle builds lateral force. ~10-14 typical. Higher = sharper turn-in, twitchier.")]
    public float corneringStiffness = 11f;
    // The human's own cornering stiffness while the AI drives this car (AIHandover lends it the AI's); -1 when not lent.
    [System.NonSerialized] public float humanCorneringStiffness = -1f;
    [Tooltip("Static handling balance. + = more understeer (rear grippier than front, safe/stable). - = oversteer (loose). 0 = neutral.")]
    [Range(-0.3f, 0.3f)] public float understeerBias = 0.05f;
    [Tooltip("Yaw-rate damping (1/s). Resists spinning — settles snap spins and tames brake-induced rotation. Higher = more stable/heavier feel. Too high and the car won't rotate (feels like understeer). 0 = none.")]
    public float yawDamping = 1.8f;
    [Tooltip("Extra yaw damping under braking (1/s), scaled by brake input. Specifically counters spin-on-the-brakes from rear unloading.")]
    public float brakeYawDamping = 4f;
    [Tooltip("Below this forward speed (m/s) steering is kinematic (geometry only) to avoid divide-by-near-zero jitter at crawl.")]
    public float lowSpeedKinematic = 2.0f;
    [Tooltip("...but only while the whole car is slow: above this speed (m/s) the tyre model runs whatever way the car points. A car sliding sideways has next to no forward speed; treated as parked, its slide was bled off at a fixed rate whatever the grip and the engine drove it away along its nose.")]
    public float kinematicMaxSpeed = 6f;
    [Tooltip("Turned this far (deg) against its travel, the car is spun: the engine can only put down what the rear tyres have left over from holding the slide (friction circle). Also always while spin sliding.")]
    public float spunDriveAngleDeg = 45f;
    [Tooltip("Physics sub-steps per FixedUpdate. More = stiffer/stabler tyres without oscillation. 4 is plenty.")]
    [Range(1, 8)] public int subSteps = 4;

    [Header("Tyre Wear")]
    [Tooltip("Enable per-axle wear. Worked tyres lose grip toward VehicleInfo.tireMinGrip and shift the balance.")]
    public bool enableWear = true;
    [Tooltip("Wear gained per second at full lateral load, multiplied onto VehicleInfo.tireWearRate.")]
    public float wearRateScale = 1f;
    [Range(0f, 1f)] public float wearFront;   // exposed for HUD / telemetry
    [Range(0f, 1f)] public float wearRear;

    [Header("Spawn")]
    [Tooltip("Optional transform whose world position+rotation seeds the car at Start.")]
    public Transform startReference;

    [Header("Visual")]
    [Tooltip("If the sprite faces +Y by default, the renderer is rotated by -90° relative to heading.")]
    public bool spriteFacesUp = false;
    public float angleOffsetDeg = 180f;

    [Header("Physics Tuning")]
    [Tooltip("Coasting deceleration (m/s²) when no throttle and no brake (engine + aero drag).")]
    public float coastDecel = 1.5f;
    [Tooltip("Steering authority reduction at high speed. 1 = full at all speeds, lower tightens high-speed steering. Too low and the car won't turn in at racing speed (understeer).")]
    [Range(0.2f, 1f)] public float highSpeedSteerScale = 0.8f;
    [Tooltip("Speed (mph) at which steering authority has decayed to highSpeedSteerScale.")]
    public float steerDecaySpeedMph = 180f;
    [Tooltip("Stick input below this magnitude is ignored — kills drift-induced steer.")]
    [Range(0f, 0.4f)] public float steerDeadzone = 0.12f;
    [Tooltip("Steering response curve. 1 = linear, higher = softer near centre (small tilt -> small steer). High values make turn-in feel lazy/understeery.")]
    [Range(1f, 3f)] public float steerExpo = 1.4f;
    [Tooltip("Steering ratio 1:N, set on the setup panel. 8 is the baseline (how the car always steered); higher is a slower, less sensitive rack. Human input only — an AI's command goes to the wheels as given.")]
    [Range(Draftmaster.Sim.SteeringRatio.Min, Draftmaster.Sim.SteeringRatio.Max)] public float steeringRatio = Draftmaster.Sim.SteeringRatio.Baseline;

    [Header("Surface / Grass")]
    [Tooltip("TrackBuilder used to tell on-track from grass. Auto-found at Start if left empty.")]
    public TrackBuilder track;
    [Tooltip("Lateral grip multiplier when off the track surface. Low = slippery grass that lets the car break away.")]
    [Range(0.1f, 1f)] public float grassGrip = 0.4f;
    [Tooltip("Engine traction multiplier on grass (wheels struggle to put power down).")]
    [Range(0.1f, 1f)] public float grassPower = 0.55f;
    [Tooltip("Extra deceleration (m/s²) from rolling resistance on grass, at full strength above grassCrawlMph.")]
    public float grassDrag = 6f;
    [Tooltip("Speed (m/s) over which GRAVEL rolling resistance reaches full strength. Below it, drag fades to 0 so the car can crawl off a standstill. (Grass works its ramp out from grassCrawlMph.)")]
    public float grassDragRampSpeed = 3f;
    [Tooltip("Flat-out speed (mph) across grass from a standstill. The drag ramp is worked out from the car's own accel curve, grassPower and wheelspin so full throttle levels off here; grassDrag still applies in full above it, so running off at racing speed is punished as before.")]
    public float grassCrawlMph = 8f;

    [Header("Runoff Surfaces")]
    [Tooltip("Lateral grip on a Gravel runoff. Low = slides; gravel mainly bogs the car down via drag.")]
    [Range(0.1f, 1f)] public float gravelGrip = 0.45f;
    [Tooltip("Engine traction on Gravel (wheels dig in / spin).")]
    [Range(0.1f, 1f)] public float gravelPower = 0.4f;
    [Tooltip("Extra deceleration (m/s²) from a Gravel trap. High = sinks in and stops fast.")]
    public float gravelDrag = 14f;
    [Tooltip("Lateral grip on a Tarmac runoff — near track grip, so paved run-offs are safe.")]
    [Range(0.1f, 1f)] public float tarmacRunoffGrip = 0.95f;
    [Tooltip("Lateral grip on a painted kerb. Slightly below track grip — you can ride the red-and-whites, but leaning on them costs a little bite.")]
    [Range(0.1f, 1f)] public float kerbGrip = 0.92f;

    [Header("Damage → Handling")]
    [Tooltip("Grip lost at full bodywork damage (both axles).")]
    [Range(0f, 0.6f)] public float damageGripLoss = 0.22f;
    [Tooltip("Extra deceleration (m/s²) at full damage — bent panels drag.")]
    public float damageDragAdd = 3f;
    [Tooltip("Speed (mph) at which that drag reaches full strength; it fades to nothing at a standstill (Draftmaster.Sim.BodyworkDrag). At full strength from 0 mph it out-pulled the wheelspinning engine on grass and a wrecked car could never move off.")]
    public float damageDragRampMph = 30f;
    [Tooltip("Fraction of top speed lost at full damage.")]
    [Range(0f, 0.5f)] public float damageTopSpeedLoss = 0.12f;
    [Tooltip("Steering pull (radians) at full damage with full side bias — a battered car wanders toward the hit side.")]
    public float damageSteerPull = 0.05f;
    [Tooltip("If false, damage no longer affects handling (no steering pull, no grip loss) — only the speed penalties (top-speed loss + drag) still apply. Set false for AI so a knock doesn't push them off the racing line and get them stuck.")]
    public bool damageImpairsHandling = true;

    [Header("Draft / Slipstream")]
    [Tooltip("Aero draft effects: slipstream tow (extra accel + top speed behind a car) and side draft (drag when a rival's nose sits beside the rear quarter). Strengths and gates come from VehicleInfo.")]
    public bool enableDraft = true;

    [Header("Engine Temperature")]
    [Tooltip("Engine temperature (Draftmaster.Sim.EngineTemp): nose to tail on the car ahead the radiator gets no air and the engine heats - about two laps of pushing at pack speed overheats it and it loses power. About 0.75 of a car length back holds the temperature; more room, or an empty lane, cools it; so does going slower (a caution).")]
    public bool enableEngineTemp = true;
    [Tooltip("Grille tape, 0..1 (Draftmaster.Sim.GrilleTape; the setup sheet's Tape slider). 0.5 = the default car. More tape = a little more straight-line speed, but 0.7 blows the engine after about three laps close behind a car and 1 after about three laps anywhere; 0 = never overheats but slower on the straights.")]
    [Range(0f, 1f)] public float grilleTape = Draftmaster.Sim.GrilleTape.Default;

    [Header("Reverse")]
    [Tooltip("Hold brake with no throttle once nearly stopped to reverse. Max reverse speed (m/s).")]
    public float reverseMaxSpeed = 5f;
    [Tooltip("Reverse acceleration (m/s²).")]
    public float reverseAccel = 4f;
    [Tooltip("Forward speed (m/s) below which holding the brake engages reverse.")]
    public float reverseEngageSpeed = 0.4f;

    [Header("Wheelspin / Donuts")]
    [Tooltip("Enable low-speed wheelspin/donuts. Disabled for AI so they launch cleanly instead of spinning off the line.")]
    public bool enableWheelspin = true;
    [Tooltip("Below this forward speed (m/s), heavy throttle lights up the rear tyres (1st-gear wheelspin).")]
    public float wheelspinSpeed = 9f;
    [Tooltip("Throttle needed before the rear breaks traction.")]
    [Range(0f, 1f)] public float wheelspinThrottle = 0.6f;
    [Tooltip("Donut rotation rate at full spin + full steering lock (deg/sec).")]
    public float wheelspinYawRate = 150f;
    [Tooltip("How quickly donut yaw spins up/down (deg/sec²).")]
    public float wheelspinYawAccel = 360f;
    [Tooltip("Forward accel lost while the wheels are spinning (keeps the car slow so a donut can be held).")]
    [Range(0f, 0.95f)] public float wheelspinAccelLoss = 0.6f;
    [Tooltip("Rear lateral grip multiplier while spinning (lower = looser, easier to rotate).")]
    [Range(0.1f, 1f)] public float wheelspinRearGrip = 0.45f;
    [Tooltip("How hard the front tyres hold their line in a crawl-speed donut (m/s² of lateral correction). High = the car pivots tightly about its front wheels; low = the whole car drifts.")]
    public float donutFrontGrip = 30f;
    [Tooltip("Top speed (mph) of a donut held on the gas and brake together, at half steering lock or more (Draftmaster.Sim.PowerDonut). 0 = off: the car pivots almost on the spot.")]
    public float donutMaxMph = 20f;
    [Tooltip("How fast a gas-and-brake donut turns at full lock (deg/sec). More = a tighter ring; 200 is a turn every 1.8 s.")]
    public float donutYawRate = 200f;
    [Tooltip("How quickly a gas-and-brake donut picks up speed (m/s²).")]
    public float donutAccel = 6f;
    bool _donut;   // in a gas-and-brake donut this step
    // An AI driver sliding the tail round to get out of its pit box (PitStopController, Draftmaster.Sim.PitSpinOut): the
    // rears are lit up to `pitSpin` (0..1, 0 = not), whatever enableWheelspin and the pit limiter say, and the car turns
    // about its front axle at pitSpinYawDeg (deg/s, + = left).
    [System.NonSerialized] public float pitSpin;
    [System.NonSerialized] public float pitSpinYawDeg;
    // How far (m) the front axle is ahead of the car's centre.
    public float FrontAxleM => _a;
    [Tooltip("Lay tyre smoke from the rear wheels while they're spinning (TyreSmoke).")]
    public bool tyreSmoke = true;

    [Header("Tyre Trails")]
    [Tooltip("Leave faint tyre trails while on grass, whoever is driving (TyreTrails).")]
    public bool grassTrails = true;
    [Tooltip("Trail tint (alpha = faintness).")]
    public Color trailColor = new Color(0.18f, 0.14f, 0.10f, 0.5f);
    public float trailWidth = 0.35f;
    [Tooltip("Seconds a trail segment lingers before fading out.")]
    public float trailTime = 4f;
    [Tooltip("Lateral distance between the two rear tyre trails (m).")]
    public float trailTrackWidth = 1.6f;
    [Tooltip("Sorting order for trails. Above the track surface, below the car.")]
    public int trailSortingOrder = 1;
    [Tooltip("Optional trail material. A faint unlit sprite material is created if left empty.")]
    public Material trailMaterial;

    [Header("Particle FX")]
    [Tooltip("Kick up surface-coloured particles from the rear tyres while running on grass or gravel (TyreSurfaceParticles).")]
    public bool surfaceSpray = true;
    [Tooltip("Throw sparks and shed bodywork debris on contact with barriers and other cars (ImpactParticles).")]
    public bool impactDebris = true;
    [Tooltip("Once the bodywork is dented enough, it drags on the track and leaves a trail of sparks (DamageDragSparks).")]
    public bool damageDragSparks = true;
    [Tooltip("Small bits fall off the car where it dents, and a knocked-loose panel sheds a few more for a while after (DamageDebris).")]
    public bool damageDebris = true;

    public VehicleInfo vehicleInfo;

    // Master Draft card effects on this car: the car card's small power/handling/draft trims and timed action
    // cards (Push To Pass, Slipstream). 1 = stock. Only MasterDraftRaceHost writes them, so every other mode
    // drives the car exactly as before.
    [System.NonSerialized] public float cardPowerScale = 1f;   // engine accel and the top-speed ceiling
    [System.NonSerialized] public float cardGripScale = 1f;    // tyre grip, both axles
    [System.NonSerialized] public float cardDraftScale = 1f;   // slipstream tow strength

    public float Mass => vehicleInfo != null ? vehicleInfo.mass : 1500f;
    // What ApplyCarImpact's spin actually turns against: the yaw inertia, divided by spinSensitivity. Before
    // RecomputeGeometry has run, a wheelbase-sized box stands in.
    public float YawInertia
    {
        get
        {
            if (spinSensitivity <= 0f) return float.PositiveInfinity;
            float iz = _iz > 0f ? _iz : Mass * 1.96f;
            return iz / spinSensitivity;
        }
    }
    public float SpeedMps => Mathf.Sqrt(_vx * _vx + _vy * _vy);
    public float SpeedMph => SpeedMps * 2.237f;
    // Body-slip angle (overall slide), degrees.
    public float SlipAngleDeg => Mathf.Atan2(_vy, Mathf.Max(Mathf.Abs(_vx), 0.01f)) * Mathf.Rad2Deg;
    public float YawRateDeg => _r * Mathf.Rad2Deg;
    // World heading of the nose (0 = +X), for AI input providers and the camera. Read off the transform until
    // Start has seeded the physics state: a parked player car sits disabled through the chief's briefing and
    // the setup panel, and the 0 it held until then turned the swing camera to face the wrong way.
    public float HeadingDeg => _started ? _headingDeg : PoseHeadingDeg;
    // The same read off the transform, so it holds whatever is moving the car.
    public float PoseHeadingDeg => transform.eulerAngles.z + (spriteFacesUp ? 90f : 0f) - angleOffsetDeg;
    bool _started;
    // Commanded longitudinal accel (m/s², + = driving, - = braking/coasting) and lateral accel (m/s², + = left
    // in the body frame). Read by the camera for lean; below the kinematic threshold the stored lateral figure
    // is stale (the slip-angle branch doesn't run at a crawl), so report zero rather than a leftover corner.
    public float LongitudinalAccel => _lastAx;
    public float LateralAccel => _vx > lowSpeedKinematic ? _lastAy : 0f;
    // Driver inputs actually applied this step, whoever supplied them (human device or AI).
    public float SteerInput => _lastSteerIn;
    public float ThrottleInput => _lastThrottleIn;
    public float BrakeInput => _lastBrakeIn;
    // Per-axle slip angles (deg) and handling balance: + = understeer (front sliding more), - = oversteer (rear more).
    public float SlipFrontDeg => _alphaF * Mathf.Rad2Deg;
    public float SlipRearDeg => _alphaR * Mathf.Rad2Deg;
    public float HandlingBalanceDeg => (Mathf.Abs(_alphaF) - Mathf.Abs(_alphaR)) * Mathf.Rad2Deg;
    // Surface state this step, for tyre FX. CurrentSurface is only meaningful while OnLooseSurface — on
    // the track it keeps whatever was last driven over.
    public bool OnLooseSurface => _onGrass;
    // 0..1 how lit up the rear tyres are this step (donuts, a hot launch). Tyre smoke and the engine's
    // flare read it; the car itself already acted on it.
    public float Wheelspin { get; private set; }
    // Spun by a car hit past the break angle: the tyres have let go and the car is sliding on its momentum
    // (Spin Slide). TyreSmoke and the AI driver read it.
    public bool IsSpinSliding => _spinSliding;
    // This car has run its tank dry, on the race's fuel plan or by the clock in practice (FuelTank). The engine is cut.
    public bool FuelDry
    {
        get
        {
            if (_fuel == null) _fuel = GetComponent<FuelTank>();
            return _fuel != null && _fuel.IsEmpty && (_fuel.Planned || RaceWeekend.IsPracticeLike);
        }
    }
    FuelTank _fuel;
    // A wheel has come off: the bodywork folded in past the point where it joins the axle (VehicleDamage.wheelHubs).
    // The car has no drive left — it rolls to a stop, an AI car breaks down (AIRetirement) and the player is offered
    // the tow (StrandedTow).
    public bool WheelOff => _bodywork != null && _bodywork.WheelsOff > 0;
    // The player's own car, wrecked past driving (Draftmaster.Sim.WreckedCarRule): no engine for the player or for Auto,
    // it rolls to a stop and only the tow gets it home (StrandedTow). Never an AI car - AIRetirement breaks those down -
    // nor the player's in an AI-only race being watched from the editor, where nobody is there to call the tow.
    public bool TooDamagedToDrive =>
        _bodywork != null
        && Draftmaster.Sim.WreckedCarRule.TooDamagedToDrive(_bodywork.DamageLevel, _bodywork.DentAmount, _bodywork.WheelsOff)
        && IsPlayersCar && !DriveModeController.WatchingAIOnlyRace;
    // The player's car whoever is driving it, from the seat or not (Local answers only from the seat).
    bool IsPlayersCar
    {
        get
        {
            var drive = DriveModeController.Current;
            return (drive != null && drive.PlayerCar == gameObject) || IsHuman(this);
        }
    }
    // Going nowhere under its own power until somebody sees to it: out of fuel, or too damaged to drive. Nothing may
    // drive it round kinematically either (FormationController).
    public bool CannotMove => FuelDry || TooDamagedToDrive;
    // Angle (deg, 0..180) between the nose and the direction of travel, and the angle past which a hit car breaks
    // away at the current speed - telemetry for tuning the Spin Slide knobs.
    public float TravelAngleDeg => Draftmaster.Sim.SpinSlide.TravelAngleDeg(_vx, _vy);
    public float SpinSlideBreakAngleDeg => Draftmaster.Sim.SpinSlide.BreakAngleDeg(SpeedMps,
        spinSlideLowSpeedMph / 2.237f, spinSlideLowSpeedAngleDeg, spinSlideHighSpeedMph / 2.237f, spinSlideHighSpeedAngleDeg);
    public TrackEnvironment.SurfaceType CurrentSurface { get; private set; } = TrackEnvironment.SurfaceType.Grass;
    // Whether this spot is loose ground (grass, gravel) rather than road, pit lane, kerb or paved run-off. For a car
    // some other driver is moving (OnLooseSurface is only kept up while this model drives it).
    public bool IsLooseGround(Vector3 worldPos)
    {
        if (track == null || track.IsOnSurface(worldPos, out _)) return false;
        return !SurfaceField.TryGetSurface(worldPos, out var surf)
            || surf == TrackEnvironment.SurfaceType.Grass || surf == TrackEnvironment.SurfaceType.Gravel;
    }
    // CoM to the rear axle (m).
    public float RearAxleMetres => _b;
    // World centre of the rear axle — where the surface spray comes from.
    public Vector2 RearAxleWorld
    {
        get
        {
            float hr = _headingDeg * Mathf.Deg2Rad;
            return (Vector2)transform.position - new Vector2(Mathf.Cos(hr), Mathf.Sin(hr)) * _b;
        }
    }

    // Aero draft state this step (0..1), for HUD / telemetry / audio.
    public float TowFactor { get; private set; }        // slipstream caught from a car ahead
    public float SideDraftFactor { get; private set; }
    // Grip left to the tyres in the wake of the car ahead (Draftmaster.Sim.DirtyAir): 1 in clean air.
    public float DirtyAirGrip { get; private set; } = 1f;
    // Sucked up to the bumper ahead on a superspeedway (Draftmaster.Sim.CloseDraft), 0..1.
    public float CloseDraftFactor { get; private set; }
    public float PushFactor { get; private set; }       // pushed along by a line of cars nose to tail behind us (DraftAero.Push)  // side draft suffered from a rival's nose on our quarter
    // Speed (m/s) the car is carrying over its own top speed from a draft it has just left (Draftmaster.Sim.DraftCarry):
    // 0 unless it pulled out of a tow (or lost a push) with a run, then worn away over a few seconds. The AI asks for
    // it (AIRacingBehaviour.TakeTow), or it would lift the moment the tow went and throw the run away itself.
    public float DraftCarryMps => Draftmaster.Sim.DraftCarry.Surplus(_carriedMps, _lastTopMps);
    float _carriedMps;   // forward-speed ceiling carried into the next substep (DraftCarry.Carried)
    // Superspeedway packs (Draftmaster.Sim.PackAir): the wake pulling a dropped car back up to the pack, and the run a car
    // that has pulled out of line is spending. Both 0..1, and 0 off the pack tracks.
    public float PackWakeFactor { get; private set; }
    public float SlingshotFactor { get; private set; }
    float _slingCharge;
    float _lastTopMps;   // this step's own top speed, with whatever tow/push the car has now
    // Engine temperature (°C, Draftmaster.Sim.EngineTemp) and how much of the grille the car ahead covers this step.
    public float EngineTempC { get; private set; } = Draftmaster.Sim.EngineTemp.NormalC;
    public float RadiatorCover { get; private set; }
    public bool EngineOverheating => EngineTempC > Draftmaster.Sim.EngineTemp.OverheatC;
    // Back to normal running temperature (a new race, a reset car).
    public void ResetEngineTemp() { EngineTempC = Draftmaster.Sim.EngineTemp.NormalC; RadiatorCover = 0f; EngineStrain = 0f; }

    // Seconds of full throttle spent pinned at the top of the gauge (EngineTemp.StepStrain); at BlowSeconds the
    // engine lets go. Blown: no drive at all, smoke and debris out of it (EngineBlowFX), and the car coasts to a
    // stop - the tow (StrandedTow) in practice and qualifying, a breakdown for the AI (AIRetirement).
    public float EngineStrain { get; private set; }
    public bool EngineBlown { get; private set; }
    public event System.Action EngineBlew;
    // A new engine: the tow's crew (PitCrewRepair) and anything else that hands back a whole car.
    public void RepairEngine() { EngineBlown = false; ResetEngineTemp(); }

    // --- Obstacle projection (so the racing AI can see this car as a slow/stopped obstacle ahead).
    // Only the active HUMAN car registers (an AI car keeps an enabled SplineDriver and is already in RaceField).
    public TrackBuilder ObstacleTrack => track;
    public float TrackDistance { get; private set; }   // distance along the track centerline (m), AI-comparable
    public float TrackLateral { get; private set; }     // signed lateral offset from the centerline (m)
    bool _isObstacle;

    // IFormationMember — the player occupies a reserved grid slot so the AI behind it hold that place open during
    // the formation lap. SetFormationGrid is called by GridSpawner with the player's reserved pit-box index.
    int _formationGrid = -1;
    public int GridPosition => _formationGrid;
    public bool FormationActive => _isObstacle && track != null && _formationGrid >= 0;
    public void SetFormationGrid(int grid)
    {
        _formationGrid = grid;
        if (isActiveAndEnabled && _isObstacle && _formationGrid >= 0) FormationOrder.Register(this);
    }

    const float G = 9.81f;

    float _vx;          // forward velocity, body frame (m/s)
    float _vy;          // lateral velocity, body frame (m/s, +left)
    float _r;           // yaw rate (rad/s, + = CCW)
    float _headingDeg;  // world heading of the nose
    float _steerDeg;    // current front-wheel angle

    float _a, _b, _iz;  // CoM→front axle, CoM→rear axle (m), yaw inertia (kg·m²)
    float _alphaF, _alphaR; // last front/rear slip angles (rad) for telemetry
    bool _onGrass;          // car is off the track surface this step
    float _lastAy;          // last lateral accel (m/s²), for tyre load-transfer split
    float _lastAx;          // last commanded longitudinal accel (m/s²), telemetry only
    float _spinArmTimer;    // seconds left in which a car hit can still break the car away (Spin Slide)
    bool _spinSliding;      // tyres have let go after a hit
    float _lastSteerIn, _lastThrottleIn, _lastBrakeIn; // resolved inputs this step, telemetry only
    TireModel _tires;       // 4-tyre wear+temperature model (when enableWear)
    VehicleDamage _bodywork; // accumulated bodywork damage → handling penalties

    // The share of grip bent bodywork leaves the tyres (1 = undamaged) — the same factor the friction circle
    // applies below. Public so the AI's grip governor corners a damaged car at what it can actually hold.
    public float DamageGripFactor =>
        damageImpairsHandling && _bodywork != null ? 1f - _bodywork.DamageLevel * damageGripLoss : 1f;

    // The steering input that exactly cancels bent bodywork's pull at the current speed — what a driver holds
    // against a damaged car to keep it straight. Mirrors the mapping in the update: wheel angle =
    // -steerIn × maxSteeringAngle × speed authority, plus the pull. An AI adds this to its own command;
    // otherwise its heading controller only fights the pull by holding a standing error, and a badly damaged
    // car tracks metres off its line until it leaves the road.
    public float DamagePullSteerInput
    {
        get
        {
            if (!damageImpairsHandling || _bodywork == null || vehicleInfo == null) return 0f;
            float pullDeg = _bodywork.DamageBiasX * _bodywork.DamageLevel * damageSteerPull * Mathf.Rad2Deg;
            if (Mathf.Abs(pullDeg) < 1e-4f) return 0f;
            float speedFraction = Mathf.Clamp01(SpeedMph / Mathf.Max(steerDecaySpeedMph, 1f));
            float authority = Mathf.Lerp(1f, highSpeedSteerScale, speedFraction);
            float full = Mathf.Max(vehicleInfo.maxSteeringAngle * authority, 0.01f);
            return pullDeg / full;
        }
    }
    SplineDriver _brainSpline; // AI brain when present (enabled) — supplies the track pose for draft maths

    [Tooltip("Banked turns grip harder and gravity pulls down the bank (BankedGrip). Off = every corner is level.")]
    public bool applyBanking = true;
    // The banking under the car this step (degrees, 0 off the main road) - for HUDs and diagnostics.
    public float CurrentBankDeg { get; private set; }

    public enum ControlScheme { Auto, Keyboard, Gamepad }
    [Tooltip("Which device this car reads when driven locally. Auto = keyboard + gamepad (+ on-screen touch on a phone). Set to split devices between players for local / Multiplayer Play Mode testing (e.g. keyboard for P1, gamepad for P2).")]
    public ControlScheme controlScheme = ControlScheme.Auto;

    [HideInInspector] public bool externalInput; // true when an AI controller feeds inputs via SetInput
    // Soft forward-speed cap (m/s). Infinity = no cap. Set by FormationDirector to hold the player to
    // pace-car speed during a caution/formation lap. Caps forward speed only — reverse and slides are untouched.
    [HideInInspector] public float speedGovernorMps = Mathf.Infinity;
    // Pit-lane speed cap (m/s), owned by PitLimiter. Deliberately a SEPARATE field from speedGovernorMps:
    // FormationDirector / PaceLapAssist / NetworkedCarBindings all assign that one outright, so sharing it
    // would let a pace-lap release lift the pit limiter (or vice versa). The tighter of the two always wins.
    [HideInInspector] public float pitLimiterMps = Mathf.Infinity;
    [Tooltip("How hard (m/s²) the pit limiter slows a car that reaches the pit speed line over the limit - firm braking, not a wall.")]
    public float pitLimiterBrakeMps2 = 9f;
    // Forward-speed ceiling actually applied this step. Infinity = free.
    public float SpeedCapMps => Mathf.Min(speedGovernorMps, pitLimiterMps);
    float _inSteer, _inThrottle, _inBrake;        // last externally-supplied inputs

    void OnEnable()
    {
        if (!All.Contains(this)) All.Add(this);
        _searchedFrame = -1;   // a car just arrived: let the next ask look again rather than wait a frame

        // Register as an AI-visible obstacle only when we're the active human car. AI cars run this same
        // controller but keep an enabled SplineDriver (they're already in RaceField), so they're excluded.
        var sd = GetComponent<SplineDriver>();
        _brainSpline = sd;
        _isObstacle = sd == null || !sd.enabled;
        if (_isObstacle)
        {
            RaceObstacles.Register(this);
            if (_formationGrid >= 0) FormationOrder.Register(this);
        }
    }

    void OnDisable()
    {
        All.Remove(this);
        if (_human == this) _human = null;
        if (_isObstacle) RaceObstacles.Unregister(this);
        FormationOrder.Unregister(this);
        // Handed to a kinematic driver (the caution, a pit-in, retirement): this model stops stepping, so nothing
        // would ever clear a slide or a wheelspin caught at that moment, and TyreSmoke smoked off them all caution.
        _spinSliding = false; _spinArmTimer = 0f;
        Wheelspin = 0f;
        _onGrass = false;   // the same for the tyre spray
    }

    // Project our world position onto the track centerline so the AI can compare our progress to its own.
    void UpdateTrackProjection()
    {
        if (track == null) return;
        float d = track.NearestCenterlineDistance(transform.position);
        var s = track.SampleAt(d);
        Vector2 localNow = track.transform.InverseTransformPoint(transform.position);
        Vector2 right = new Vector2(s.tangent.y, -s.tangent.x); // matches SplineDriver's lateral convention
        TrackDistance = d;
        TrackLateral = Vector2.Dot(localNow - s.position, right);
    }

    // Track-space pose for the draft field: an AI-driven car reads its (enabled) SplineDriver brain; the
    // free-driven player reads the obstacle projection it already maintains. The player's lap length comes
    // from the AI field — no AI on the track also means nobody to draft, so zero either way.
    void ComputeDraft(out float tow, out float sideDraft, out float push, out float straight, out float close)
    {
        tow = 0f; sideDraft = 0f; push = 0f; straight = 0f; close = 0f;
        if (vehicleInfo == null) return;
        bool pushing = TrackConditions.PushScale > 0f;
        if (_brainSpline != null && _brainSpline.enabled && _brainSpline.TrackLength > 0f)
        {
            if (PitRoad.IsDrivingDown(_brainSpline)) return; // no aero games on the pit lane
            DraftAero.Compute(_brainSpline.track, _brainSpline.TrackLength, _brainSpline.DistanceOnTrack,
                _brainSpline.LateralOnTrack, SpeedMph, gameObject, vehicleInfo, out tow, out _, out sideDraft, out straight, out close);
            if (pushing)
                push = DraftAero.Push(_brainSpline.track, _brainSpline.TrackLength, _brainSpline.DistanceOnTrack,
                    _brainSpline.LateralOnTrack, SpeedMph, gameObject, vehicleInfo);
        }
        else if (_isObstacle && track != null)
        {
            float len = DraftAero.TrackLengthFor(track);
            if (len <= 0f) return;
            DraftAero.Compute(track, len, TrackDistance, TrackLateral, SpeedMph, gameObject, vehicleInfo,
                out tow, out _, out sideDraft, out straight, out close);
            if (pushing) push = DraftAero.Push(track, len, TrackDistance, TrackLateral, SpeedMph, gameObject, vehicleInfo);
        }
    }

    // The wake of the pack ahead (DraftAero.PackWake), from the same track pose as the draft field.
    float ComputePackWake()
    {
        if (_brainSpline != null && _brainSpline.enabled && _brainSpline.TrackLength > 0f)
            return PitRoad.IsDrivingDown(_brainSpline) ? 0f
                : DraftAero.PackWake(_brainSpline.track, _brainSpline.TrackLength, _brainSpline.DistanceOnTrack, SpeedMph, gameObject);
        return _isObstacle && track != null
            ? DraftAero.PackWake(track, DraftAero.TrackLengthFor(track), TrackDistance, SpeedMph, gameObject) : 0f;
    }

    // How much of the grille the cars ahead cover, from the same track pose as the draft field. Nothing on the pit lane.
    // Over the default tape, `air` says what the lap does to the engine too (GrilleTape).
    float ComputeRadiatorCover(float speedMps, out Draftmaster.Sim.TapedAir air)
    {
        air = default;
        if (_brainSpline != null && _brainSpline.enabled && _brainSpline.TrackLength > 0f)
        {
            if (PitRoad.IsDrivingDown(_brainSpline)) return 0f;
            return RadiatorCoverAt(_brainSpline.track, _brainSpline.TrackLength, _brainSpline.DistanceOnTrack,
                _brainSpline.LateralOnTrack, speedMps, out air);
        }
        if (_isObstacle && track != null)
        {
            float len = DraftAero.TrackLengthFor(track);
            if (len <= 0f) return 0f;
            return RadiatorCoverAt(track, len, TrackDistance, TrackLateral, speedMps, out air);
        }
        return 0f;
    }

    // How hot the air of the pack ahead is on a superspeedway (0..1, DraftAero.PackHeat).
    public float PackHeat01 { get; private set; }

    float RadiatorCoverAt(TrackBuilder on, float len, float dist, float lat, float speedMps, out Draftmaster.Sim.TapedAir air)
    {
        air = grilleTape > Draftmaster.Sim.GrilleTape.Default
            ? new Draftmaster.Sim.TapedAir(DraftAero.RadiatorCover(on, len, dist, lat, gameObject, taped: true), speedMps, len)
            : default;
        PackHeat01 = DraftAero.PackHeat(on, len, dist, lat, gameObject);
        return DraftAero.RadiatorCover(on, len, dist, lat, gameObject);
    }

    void Start()
    {
        // Human-driven car only (AI spawns get externalInput before Start): layer the player's bought
        // parts onto a runtime clone of the shared VehicleInfo asset. The asset itself is never touched.
        if (!externalInput && vehicleInfo != null) vehicleInfo = PlayerCarBuild.Outfit(vehicleInfo);

        if (startReference != null)
        {
            transform.position = startReference.position;
            transform.rotation = startReference.rotation;
        }
        _headingDeg = PoseHeadingDeg;
        _started = true;
        RecomputeGeometry();

        if (track == null) track = FindFirstObjectByType<TrackBuilder>();
        if (grassTrails && GetComponent<TyreTrails>() == null) gameObject.AddComponent<TyreTrails>();

        // FX components install themselves onto every car (player and AI) so no prefab wiring is needed.
        if (surfaceSpray && GetComponent<TyreSurfaceParticles>() == null) gameObject.AddComponent<TyreSurfaceParticles>();
        if (tyreSmoke && GetComponent<TyreSmoke>() == null) gameObject.AddComponent<TyreSmoke>();
        if (impactDebris && GetComponent<ImpactParticles>() == null) gameObject.AddComponent<ImpactParticles>();
        if (damageDragSparks && GetComponent<DamageDragSparks>() == null) gameObject.AddComponent<DamageDragSparks>();
        if (damageDebris && GetComponent<DamageDebris>() == null) gameObject.AddComponent<DamageDebris>();
        if (enableEngineTemp && GetComponent<EngineBlowFX>() == null) gameObject.AddComponent<EngineBlowFX>();

        if (enableWear)
        {
            _tires = GetComponent<TireModel>();
            if (_tires == null) _tires = gameObject.AddComponent<TireModel>();
            _tires.Configure(vehicleInfo);
        }

        _bodywork = GetComponentInChildren<VehicleDamage>();
    }

    // Re-seed heading + track from the CURRENT transform and zero motion. Used when the car is positioned
    // after Start has already run — e.g. a networked host car that spawned in the menu scene and only gets
    // dropped onto the grid once the race scene loads. Without this it keeps the stale menu-origin heading.
    public void ReinitializeAtCurrentPose()
    {
        _headingDeg = transform.eulerAngles.z + (spriteFacesUp ? 90f : 0f) - angleOffsetDeg;
        _vx = 0f; _vy = 0f; _r = 0f;
        _carriedMps = 0f;
        _slingCharge = 0f;
        _spinSliding = false; _spinArmTimer = 0f;
        RecomputeGeometry();
        if (track == null) track = FindFirstObjectByType<TrackBuilder>();
    }

    // Feed driving inputs from an external controller (AI). Each is -1..1 / 0..1; only used when externalInput is true.
    public void SetInput(float steer, float throttle, float brake)
    {
        _inSteer = Mathf.Clamp(steer, -1f, 1f);
        _inThrottle = Mathf.Clamp01(throttle);
        _inBrake = Mathf.Clamp01(brake);
    }

    // Place the car and align the dynamic state to a heading (used at AI spawn so it starts on the grid/pit,
    // and when handing back from a kinematic formation lap — pass the current forward speed so the rolling
    // start doesn't lurch from a standstill).
    public void SeedPose(Vector2 worldPos, float headingDeg, float forwardSpeedMps = 0f)
    {
        transform.position = new Vector3(worldPos.x, worldPos.y, transform.position.z);
        _headingDeg = headingDeg;
        _started = true;   // seeded: trust the state from here, even before Start
        _vx = forwardSpeedMps;
        _carriedMps = 0f;   // placed, not driven there: no run to carry
        _slingCharge = 0f;
        _vy = _r = 0f;
        _spinSliding = false; _spinArmTimer = 0f;
        transform.rotation = Quaternion.Euler(0, 0, (spriteFacesUp ? _headingDeg - 90f : _headingDeg) + angleOffsetDeg);
    }

    void RecomputeGeometry()
    {
        float L = vehicleInfo != null ? Mathf.Max(vehicleInfo.wheelbase, 0.5f) : 2.8f;
        // Front-heavy → CoM nearer the front → a (CoM→front) smaller than b (CoM→rear).
        _a = L * (1f - frontWeightBias);
        _b = L * frontWeightBias;
        _iz = Mass * _a * _b * Mathf.Max(yawInertiaFactor, 0.1f);
    }

    void FixedUpdate()
    {
        if (vehicleInfo == null) return;
        RecomputeGeometry();
        if (_isObstacle) UpdateTrackProjection();
        float dt = Time.fixedDeltaTime;

        // --- Inputs: external (AI) when driven, otherwise gamepad and on-screen touch, keyboard overrides if pressed.
        float steerIn, throttleIn, brakeIn;
        if (externalInput)
        {
            steerIn = _inSteer; throttleIn = _inThrottle; brakeIn = _inBrake;
        }
        else
        {
            steerIn = 0f; throttleIn = 0f; brakeIn = 0f;
            if (controlScheme != ControlScheme.Keyboard)
            {
                var gp = Gamepad.current;
                if (gp != null)
                {
                    steerIn = gp.leftStick.ReadValue().x;
                    throttleIn = gp.rightTrigger.ReadValue();
                    brakeIn = gp.leftTrigger.ReadValue();
                }
            }
            // Thumbs on a phone's screen. Only up while the pad isn't the device in use, but an idle pad still
            // reads zero above, so the touch values are laid over it rather than replaced by it.
            if (controlScheme == ControlScheme.Auto && TouchDriveControls.Active)
            {
                if (TouchDriveControls.Steer != 0f) steerIn = TouchDriveControls.Steer;
                throttleIn = Mathf.Max(throttleIn, TouchDriveControls.Throttle);
                brakeIn = Mathf.Max(brakeIn, TouchDriveControls.Brake);
            }
            if (controlScheme != ControlScheme.Gamepad)
            {
                var kb = Keyboard.current;
                if (kb != null)
                {
                    if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) steerIn = -1f;
                    if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) steerIn = +1f;
                    if (kb.wKey.isPressed || kb.upArrowKey.isPressed) throttleIn = 1f;
                    if (kb.sKey.isPressed || kb.downArrowKey.isPressed) brakeIn = 1f;
                }
            }
        }
        steerIn = Mathf.Clamp(steerIn, -1f, 1f);
        // The deadzone and the expo curve are for a human's thumb: a stick that doesn't rest at exactly zero, and
        // fine control near the centre. An AI controller's command is already exactly what it wants, and passing
        // it through them threw away every correction under 12% — the car drove straight through gentle arcs,
        // drifted metres off its line, then caught it late and hard with the tyres sliding (see
        // AILineDiagnostics' corner trace). So the AI's steer goes to the wheels as commanded.
        if (!externalInput)
        {
            if (Mathf.Abs(steerIn) < steerDeadzone) steerIn = 0f;
            steerIn = Mathf.Sign(steerIn) * Mathf.Pow(Mathf.Abs(steerIn), steerExpo);
        }
        _lastSteerIn = steerIn; _lastThrottleIn = throttleIn; _lastBrakeIn = brakeIn;
        // Out of fuel: the engine cuts, the car coasts to a stop and is held there (FuelTank, OutOfFuelRule).
        bool dry = FuelDry;
        Draftmaster.Sim.OutOfFuelRule.Pedals(dry, SpeedMph, ref throttleIn, ref brakeIn);
        // A blown engine drives nothing.
        if (EngineBlown) throttleIn = 0f;
        // A wheel off: nothing left to drive it (VehicleDamage.WheelsOff).
        if (WheelOff) throttleIn = 0f;

        // Wrecked past driving: it rolls to a stop and stays there.
        bool wrecked = TooDamagedToDrive;
        Draftmaster.Sim.WreckedCarRule.Pedals(wrecked, SpeedMph, ref throttleIn, ref brakeIn);

        // Steering → front-wheel angle, rate-limited and speed-scaled.
        float speedFraction = Mathf.Clamp01(SpeedMph / Mathf.Max(steerDecaySpeedMph, 1f));
        float speedAuthority = Mathf.Lerp(1f, highSpeedSteerScale, speedFraction);
        float ratioGain = externalInput ? 1f : Draftmaster.Sim.SteeringRatio.Gain(steeringRatio);
        float desiredSteer = -steerIn * vehicleInfo.maxSteeringAngle * speedAuthority * ratioGain;
        _steerDeg = Mathf.MoveTowards(_steerDeg, desiredSteer, vehicleInfo.steeringRate * dt);
        // Bodywork damage spoils handling: a steering pull toward the battered side, plus grip/drag/top-speed below.
        float dmg = _bodywork != null ? _bodywork.DamageLevel : 0f;
        float delta = _steerDeg * Mathf.Deg2Rad;
        if (damageImpairsHandling && dmg > 0f && _bodywork != null) delta += _bodywork.DamageBiasX * dmg * damageSteerPull;

        // --- Surface + wheelspin state for this update.
        // On the track (or a tarmac runoff) the car has full grip. Off it, sample the runoff field: grass is
        // slippery, gravel bogs the car down. Unclassified off-track terrain defaults to grass.
        bool onTrackSurface = track == null || track.IsOnSurface(transform.position, out _);
        float surfGrip = 1f, surfPower = 1f, surfDrag = 0f;
        bool grassDragRamp = false;   // this step's drag is grass's, ramped to grassCrawlMph
        bool looseSurface = false;
        if (!onTrackSurface)
        {
            var surf = TrackEnvironment.SurfaceType.Grass;
            if (SurfaceField.TryGetSurface(transform.position, out var queried)) surf = queried;
            switch (surf)
            {
                case TrackEnvironment.SurfaceType.TarmacRunoff:
                    surfGrip = tarmacRunoffGrip; surfPower = 1f; surfDrag = 0f; looseSurface = false;
                    break;
                case TrackEnvironment.SurfaceType.Kerb:
                    // Sealed paint, not runoff: full power, no drag, and nothing for the tyres to throw.
                    surfGrip = kerbGrip; surfPower = 1f; surfDrag = 0f; looseSurface = false;
                    break;
                case TrackEnvironment.SurfaceType.Gravel:
                    surfGrip = gravelGrip; surfPower = gravelPower; surfDrag = gravelDrag; looseSurface = true;
                    break;
                default: // Grass (and unclassified off-track)
                    surfGrip = grassGrip; surfPower = grassPower; surfDrag = grassDrag; looseSurface = true;
                    grassDragRamp = true;
                    break;
            }
            CurrentSurface = surf; // tyre spray tints itself from this
        }
        _onGrass = looseSurface; // drives tyre-trail emission below

        float speedNow = SpeedMps;
        // Wheelspin/donuts: heavy throttle below wheelspinSpeed lights up the rears. Works from a standstill on
        // purpose — that's how you spin the car around to recover from a spin. The low-speed kinematic branch
        // below reads `wheelspin` to pivot the car toward steering lock.
        // Not on the pit limiter: it holds the engine to pit speed, so it never puts enough power down to light the
        // rears. Floored out of the pit box with the limiter on (how every formation lap and pit stop starts), the
        // wheelspin pivot swung the tail round the front axle the moment the driver steered out of the box.
        float wheelspin = 0f;
        float spinPedal = enableWheelspin && float.IsPositiveInfinity(pitLimiterMps)
            ? Mathf.Clamp01((throttleIn - wheelspinThrottle) / Mathf.Max(1f - wheelspinThrottle, 0.01f)) : 0f;
        if (speedNow < wheelspinSpeed) wheelspin = spinPedal * (1f - speedNow / Mathf.Max(wheelspinSpeed, 0.01f));
        // Gas and brake held together: the rears stay lit however fast the car is swinging round. Faded with speed as
        // above, a donut's own swing counted against it and it never got past about 6 mph.
        _donut = !_spinSliding && Draftmaster.Sim.PowerDonut.Holds(spinPedal, brakeIn, speedNow, donutMaxMph / 2.237f);
        if (_donut) wheelspin = spinPedal;
        bool pitSpinning = pitSpin > 0f && externalInput && throttleIn > 0f;
        if (pitSpinning) wheelspin = Mathf.Max(wheelspin, pitSpin);
        Wheelspin = wheelspin;

        // --- Aero draft. Tow: tucked behind a car, the hole in the air frees up drag → extra accel + a raised
        // top-speed ceiling (the slingshot run). Side draft: a rival's nose beside OUR rear quarter steals air
        // off the spoiler → extra drag + a top-speed cut. Both 0..1 from the shared DraftAero field geometry.
        float tow = 0f, sideDraft = 0f, push = 0f, straight = 0f, closeDraft = 0f;
        if (enableDraft) ComputeDraft(out tow, out sideDraft, out push, out straight, out closeDraft);
        TowFactor = tow; SideDraftFactor = sideDraft; PushFactor = push; CloseDraftFactor = closeDraft;
        // The same wake that tows the car down the straight takes downforce off it in the corner (NR2003).
        DirtyAirGrip = Draftmaster.Sim.DirtyAir.GripFactor(tow, speedNow, TrackConditions.DirtyAirLoss + vehicleInfo.wakeGripLoss);

        // Engine temperature: the car ahead's wake on the grille heats it at speed, room and clean air cool it, and a
        // slow car cools whatever is ahead of it (EngineTemp). The work it does is reckoned against the plate speed on
        // a plate track, where the pack races.
        if (enableEngineTemp)
        {
            PackHeat01 = 0f;   // set along with the cover
            RadiatorCover = ComputeRadiatorCover(speedNow, out var tapedAir);
            float heatRefMps = TrackConditions.PlateMph > 0f ? TrackConditions.PlateMph / 2.237f : Draftmaster.Sim.EngineTemp.ReferenceMps;
            float share = Draftmaster.Sim.EngineTemp.SpeedShare(speedNow, heatRefMps);
            // The engine's own work warms it too: throttle x how hard it is working at this speed. A dead engine
            // does no work, so a blown one only cools.
            float load = EngineBlown ? 0f : Mathf.Clamp01(throttleIn) * share;
            EngineTempC = Draftmaster.Sim.EngineTemp.Step(EngineTempC, RadiatorCover, share, dt, grilleTape, load, tapedAir,
                TrackConditions.AiPackRacing ? Draftmaster.Sim.EngineTemp.PackHeatRate : Draftmaster.Sim.EngineTemp.HeatRate, PackHeat01);
            if (!EngineBlown)
            {
                EngineStrain = Draftmaster.Sim.EngineTemp.StepStrain(EngineStrain, EngineTempC, throttleIn, dt);
                if (Draftmaster.Sim.EngineTemp.Blown(EngineStrain))
                {
                    EngineBlown = true;
                    EngineBlew?.Invoke();
                }
            }
        }
        else ResetEngineTemp();
        float enginePower = Draftmaster.Sim.EngineTemp.PowerFactor(EngineTempC);

        // --- Longitudinal command (engine/brake along the nose), evaluated from forward speed.
        // AI cars fold AiPaceMultiplier into engine power too: their commanded targets already scale with it,
        // but targets above what the engine can physically reach do nothing — so the engine must scale with them.
        // Above 1 it also STRETCHES the envelope (top-speed clamp raised, accel/brake curves sampled at the
        // pace-normalised speed) — otherwise the hard _vx clamp pins AI to the authored top speed and the pace
        // knob never reaches the straights.
        // On a plated superspeedway this is 1 and the AI runs the player's exact envelope (TrackConditions.AiParity).
        float aiPower = externalInput ? TrackConditions.AiPowerScale : 1f;
        float driverPower = externalInput && _brainSpline != null ? _brainSpline.driverPower : 1f;
        float aiStretch = Mathf.Max(1f, aiPower);
        // This track's package (TrackConditions.PackageSpeedScale): every car's engine pull and top speed, together.
        float pkgSpeed = Mathf.Max(0.1f, TrackConditions.PackageSpeedScale);
        float topMps = (vehicleInfo.topSpeed / 2.237f) * (1f - dmg * damageTopSpeedLoss) * aiStretch * pkgSpeed;
        // Restrictor plate (superspeedways): the same solo top speed for every car, AI and human, under what the
        // banking holds (RestrictorPlate) - so the turns are flat out and the draft decides everything.
        if (TrackConditions.PlateMph > 0f)
            topMps = Mathf.Min(topMps, TrackConditions.PlateMph / 2.237f * (1f - dmg * damageTopSpeedLoss));
        // What the tow and the push are worth go with the drag they save, so with speed (DraftAero.SpeedShare; on a
        // plate track NR2003's (v / plate)^10, so a field getting going off the green gets nothing from either).
        float draftShare = DraftAero.SpeedShare(speedNow);
        // Down a straight a tow is worth more than through a turn (DraftAero.TowWorthScale, Draftmaster.Sim.StraightDraft).
        float towWorth = tow * draftShare * DraftAero.TowWorthScale(straight);
        float pushWorth = push * draftShare;
        // Superspeedway packs: a stronger tow, the wake that brings a dropped car back, and the run out of line
        // (Draftmaster.Sim.PackAir).
        bool packAir = enableDraft && TrackConditions.AiPackRacing;
        float towTopGain = vehicleInfo.draftingTopSpeedGain * TrackConditions.DraftScale;
        float towAccel = vehicleInfo.draftingTowAccel * TrackConditions.DraftScale;
        if (packAir)
        {
            towWorth = Draftmaster.Sim.PackAir.TowWorth(tow) * draftShare;
            towTopGain = Draftmaster.Sim.PackAir.TowTopSpeedGain;
            towAccel = Draftmaster.Sim.PackAir.TowAccel;
        }
        PackWakeFactor = packAir ? ComputePackWake() : 0f;
        _slingCharge = packAir ? Draftmaster.Sim.PackAir.StepCharge(_slingCharge, towWorth, dt) : 0f;
        SlingshotFactor = packAir ? Draftmaster.Sim.PackAir.Slingshot(_slingCharge, towWorth) : 0f;
        float carrySeconds = packAir ? Draftmaster.Sim.PackAir.CarrySeconds : Draftmaster.Sim.DraftCarry.Seconds;
        float wakeTopMps = topMps * (1f + Draftmaster.Sim.PackAir.WakeTopSpeedGain * PackWakeFactor * cardDraftScale);
        // Pushed by a line of cars behind: a little less drag at the head of it (DraftAero.Push).
        if (pushWorth > 0f) topMps *= 1f + RestrictorPlate.PushTopSpeedGain * pushWorth * TrackConditions.PushScale;
        // Draft moves the aero ceiling: a full tow carries the car past its stock flat-out speed, being
        // side-drafted pulls it down (the top-speed cut is what actually slows a car already at the clamp).
        topMps *= 1f + towTopGain * towWorth * cardDraftScale
                     + Draftmaster.Sim.PackAir.SlingTopSpeedGain * SlingshotFactor * cardDraftScale;
        // A floor, not an extra: a car already quicker in its line gets nothing from the wake.
        topMps = Mathf.Max(topMps, wakeTopMps);
        topMps *= 1f - vehicleInfo.sideDraftTopSpeedLoss * sideDraft;
        topMps *= cardPowerScale;
        // An overheated engine makes less power and runs out of breath sooner.
        topMps *= Draftmaster.Sim.EngineTemp.TopSpeedFactor(EngineTempC);
        // Grille tape: an open grille drags (lower ceiling); a taped one runs a little past it, with the accel curve
        // stretched to match so the raised ceiling can be reached (as aiStretch does).
        float tapeSpeed = Draftmaster.Sim.GrilleTape.TopSpeedFactor(grilleTape);
        topMps *= tapeSpeed;
        _lastTopMps = topMps;
        float accel = SampleAccel(_vx / (aiStretch * Mathf.Max(1f, tapeSpeed))) * TrackConditions.EffectivePower * aiPower * pkgSpeed * cardPowerScale * driverPower * enginePower * throttleIn;
        // Tow = less drag to push against: extra accel under throttle (the accel curve alone dies at vmax,
        // so without this additive term the raised ceiling would never be reached).
        if (tow > 0f) accel += towAccel * towWorth * cardDraftScale * throttleIn;
        if (pushWorth > 0f) accel += RestrictorPlate.PushAccel * pushWorth * TrackConditions.PushScale * throttleIn;
        // A couple of car lengths off the bumper ahead on a superspeedway, sucked up to it (Draftmaster.Sim.CloseDraft).
        // Acceleration only: it pulls the car in, it does not raise the line's top speed.
        if (closeDraft > 0f) accel += Draftmaster.Sim.CloseDraft.AccelMps2 * closeDraft * cardDraftScale * throttleIn;
        if (packAir)
            accel += (Draftmaster.Sim.PackAir.WakeAccel * PackWakeFactor + Draftmaster.Sim.PackAir.SlingAccel * SlingshotFactor)
                     * cardDraftScale * throttleIn;

        // Reverse: with no throttle, holding the brake once nearly stopped drives the car slowly backward.
        // Only engages within (-reverseMaxSpeed, reverseEngageSpeed) so a fast backward slide from a spin still
        // BRAKES (and keeps its momentum) instead of being snapped to the reverse cap.
        // Human drivers only. The AI's brake means "slow down": its speed loop reads unsigned speed, so an AI car
        // asked to stop (a stopped queue, a wreck ahead) braked at its last creep, this put it in reverse, the
        // backward speed read as more speed to brake off, and it ran itself backwards to reverseMaxSpeed - steering
        // with a forward heading loop that winds the wrong way in reverse, so it swung round on the spot.
        bool reversing = !externalInput && Draftmaster.Sim.OutOfFuelRule.MayReverse(dry || wrecked) && brakeIn > 0.05f && throttleIn < 0.05f && _vx < reverseEngageSpeed && _vx > -reverseMaxSpeed;

        // Brakes stretch with the same envelope so a pace-boosted car can still shed its extra straight
        // speed inside the profile's baked braking distances (they assume symmetric scaling).
        float decel = reversing ? 0f : SampleDecel(_vx / aiStretch) * aiStretch * brakeIn; // brake suppressed while reversing (would fight it)
        if (throttleIn < 0.05f && brakeIn < 0.05f) decel += coastDecel * (1f - 0.5f * tow); // a tow also coasts further
        float reverseDrive = reversing ? -reverseAccel * brakeIn : 0f;

        // Surface power/drag (no-ops on the track: surfPower=1, surfDrag=0).
        accel *= surfPower;
        reverseDrive *= surfPower;
        // Rolling resistance ramps in with speed — zero at a standstill so the car can always crawl back off.
        if (surfDrag > 0f)
        {
            float ramp = grassDragRamp ? GrassDragRamp(aiPower) : grassDragRampSpeed;
            decel += surfDrag * Mathf.Clamp01(speedNow / Mathf.Max(0.1f, ramp));
        }
        if (dmg > 0f) decel += Draftmaster.Sim.BodyworkDrag.Decel(dmg, damageDragAdd, speedNow, damageDragRampMph); // bent bodywork drags
        if (sideDraft > 0f) decel += vehicleInfo.sideDraftDrag * sideDraft; // air stolen off the spoiler drags
        accel *= (1f - wheelspinAccelLoss * wheelspin);              // spinning wheels put down less power
        float axCmd = accel + reverseDrive - decel; // commanded longitudinal accel (m/s²)
        _lastAx = axCmd;

        // Available grip per axle: μ (proxied by maxLateralG) × track × tyre (wear+temperature), biased for balance.
        // AI-driven cars get the AI-only grip bonus on top of the global conditions; the player reads the raw global.
        float trackGrip = externalInput ? TrackConditions.AiEffective : TrackConditions.Effective;
        if (externalInput && _brainSpline != null) trackGrip *= _brainSpline.driverGrip;   // the AI driver's own grip
        float tyreGripF = (enableWear && _tires != null) ? _tires.AxleGripFront : 1f;
        float tyreGripR = (enableWear && _tires != null) ? _tires.AxleGripRear : 1f;
        float dmgGrip = damageImpairsHandling ? 1f - dmg * damageGripLoss : 1f;
        // Downforce presses an open-wheel car onto the road harder the faster it goes (1 for a stock car).
        float aeroGrip = Draftmaster.Sim.Downforce.GripScale(vehicleInfo.downforce, speedNow);
        float muF = vehicleInfo.maxLateralG * aeroGrip * trackGrip * tyreGripF * dmgGrip * DirtyAirGrip * cardGripScale * (1f - understeerBias);
        float muR = vehicleInfo.maxLateralG * aeroGrip * trackGrip * tyreGripR * dmgGrip * DirtyAirGrip * cardGripScale * (1f + understeerBias);

        // Off-track surface cuts both axles; lit-up rears lose extra grip so the car rotates.
        muF *= surfGrip;
        muR *= surfGrip * Mathf.Lerp(1f, wheelspinRearGrip, wheelspin);

        // Spun by a car past the break angle for this speed: the tyres let go and the car slides on its momentum.
        UpdateSpinSlide(dt);
        if (_spinSliding) { muF *= spinSlideGrip; muR *= spinSlideGrip; }

        // Banking. The tyres are loaded harder by cornering into the bank, and gravity pulls down it - toward the
        // inside of an oval's turn - carrying part of the cornering for free (BankedGrip). The banking is the one
        // under the car's lane: the top groove is steeper than the bottom, so the high line holds more (BankAcross).
        // Where a turn's banking eases onto the straight the top of the road comes down, so a car up the bank runs
        // downhill off it and gains speed on the exit (and climbs, paying for it, running in high). Only on the main
        // road: the apron, the grass and pit road are level.
        float bankDeg = 0f;
        Vector2 slopeAccel = Vector2.zero;
        if (applyBanking && track != null && onTrackSurface)
        {
            float bankDistance = -1f;
            if (_brainSpline != null && _brainSpline.enabled && _brainSpline.TrackLength > 0f)
            {
                if (!PitRoad.IsDrivingDown(_brainSpline)) bankDistance = _brainSpline.DistanceOnTrack;
            }
            else if (_isObstacle) bankDistance = TrackDistance;
            else bankDistance = track.NearestCenterlineDistance(transform.position);
            if (bankDistance >= 0f) track.BankAt(bankDistance, transform.position, out bankDeg, out _, out slopeAccel);
        }
        float headingRad = _headingDeg * Mathf.Deg2Rad;
        Vector2 bodyFwd = new Vector2(Mathf.Cos(headingRad), Mathf.Sin(headingRad));
        Vector2 bodyLeft = new Vector2(-bodyFwd.y, bodyFwd.x);
        float downhillLat = Vector2.Dot(slopeAccel, bodyLeft);
        float downhillLon = Vector2.Dot(slopeAccel, bodyFwd);
        CurrentBankDeg = bankDeg;

        float m = Mass;
        float h = dt / Mathf.Max(subSteps, 1);
        // The car package's weight (TrackConditions.PackageYawInertiaScale, >1 on ovals): the player's car is slower to
        // take a set and to snap back. Human car only - the AI's steering is tuned on the road-course car - and only
        // the tyre-driven rotation, not how hard a hit spins the car (ApplyCarImpact keeps _iz).
        float izDrive = externalInput ? _iz : _iz * Mathf.Max(TrackConditions.PackageYawInertiaScale * vehicleInfo.yawInertiaScale, 0.1f);
        float wearAccumF = 0f, wearAccumR = 0f;

        for (int s = 0; s < subSteps; s++)
        {
            // Longitudinal weight transfer: braking (axCmd<0) loads the front, throttle loads the rear.
            float staticFzF = m * G * frontWeightBias;
            float staticFzR = m * G * (1f - frontWeightBias);
            float dFz = m * axCmd * cgHeight / (_a + _b);
            float fzF = Mathf.Max(staticFzF - dFz, 0f);
            float fzR = Mathf.Max(staticFzR + dFz, 0f);
            if (bankDeg != 0f && _vx > lowSpeedKinematic)
            {
                // Thrown into the bank: the tyres carry more than the car's weight (centripetal accel = vx * r).
                float load = Draftmaster.Sim.BankedGrip.LoadFactor(bankDeg, _vx * _r);
                fzF *= load;
                fzR *= load;
            }

            float fyF, fyR;
            float rearDriveShare = 1f;   // share of the rear tyres' grip left for the engine (friction circle)
            float stepSpeed = Mathf.Sqrt(_vx * _vx + _vy * _vy);
            if (!_donut && (_vx > lowSpeedKinematic || stepSpeed > kinematicMaxSpeed))
            {
                // Slip angles: difference between where each axle points and where it's actually travelling.
                // Measured against the way each axle rolls, forwards or backwards: a tyre's sideways force opposes its
                // sideways velocity either way, and steered wheels turn the car the other way going backwards. Going
                // forwards above lowSpeedKinematic (all normal driving) this is exactly atan2(v, vx) - delta.
                float rollX = Mathf.Max(Mathf.Abs(_vx), 0.01f);
                float steerDir = Mathf.Clamp(_vx, -1f, 1f);
                float alphaF = Mathf.Atan2(_vy + _a * _r, rollX) - delta * steerDir;
                float alphaR = Mathf.Atan2(_vy - _b * _r, rollX);
                _alphaF = alphaF; _alphaR = alphaR;

                // Linear tyre with friction-circle clamp. The axle that hits its μ·Fz ceiling first lets go first.
                float peakF = muF * fzF;
                float peakR = muR * fzR;
                // A grippier surface (a plated superspeedway's TrackGripScale) is a stiffer tyre as well as a higher
                // peak: without it a car flat out round Daytona ran 7-8 degrees of slip, which the AI took for a slide.
                // Downforce loads the tyre, which stiffens it the same way.
                float stiffness = corneringStiffness * TrackConditions.TrackGripScale * aeroGrip;
                fyF = Mathf.Clamp(-stiffness * fzF * alphaF, -peakF, peakF);
                fyR = Mathf.Clamp(-stiffness * fzR * alphaR, -peakR, peakR);
                float usedR = peakR > 1f ? Mathf.Abs(fyR) / peakR : 1f;
                rearDriveShare = Mathf.Sqrt(Mathf.Max(0f, 1f - usedR * usedR));

                // Tyre work for wear: how close each axle runs to its limit.
                wearAccumF += Mathf.Abs(fyF) / Mathf.Max(peakF, 1f);
                wearAccumR += Mathf.Abs(fyR) / Mathf.Max(peakR, 1f);

                // Equations of motion (body frame).
                float ay = (fyF + fyR) / m - _vx * _r + downhillLat; // lateral accel (tyres + centripetal term + bank)
                _lastAy = ay;
                // Yaw damper opposes rotation (stabilises oversteer); extra damping under braking kills spin-on-the-brakes.
                float yawDamp = yawDamping + brakeYawDamping * brakeIn;
                if (_spinSliding) yawDamp *= spinSlideYawDamping;   // a sliding car keeps rotating
                float dr = (_a * fyF - _b * fyR) / izDrive - yawDamp * _r; // yaw accel from front/rear moment + damping
                _vy += ay * h;
                _r += dr * h;
                // Velocity-vector rotation (Coriolis), paired with the -_vx*_r term in ay so it conserves speed:
                // this is what carries momentum through a spin (incl. into reverse). Only valid here where the
                // counter-term exists — doing it in the low-speed branch (where _vy is killed kinematically) pumped
                // _vx and launched the car after a spin.
                _vx += _vy * _r * h;
                _vx += downhillLon * h;   // pointed up or down the bank, gravity helps or holds it back a touch
            }
            else
            {
                // Low-speed: kinematic yaw from geometry, bleed lateral velocity (no meaningful slip at crawl).
                float rKin = (_vx / (_a + _b)) * Mathf.Tan(delta);
                if (wheelspin > 0f)
                {
                    // Rear tyres lit up: pivot toward steering lock so a donut can be held from near standstill.
                    float lockFrac = Mathf.Clamp(_steerDeg / Mathf.Max(vehicleInfo.maxSteeringAngle, 1f), -1f, 1f);
                    float targetR = pitSpinning ? pitSpinYawDeg * Mathf.Deg2Rad
                                  : _donut ? Draftmaster.Sim.PowerDonut.YawRateDeg(lockFrac, spinPedal, donutYawRate) * Mathf.Deg2Rad
                                                : rKin + lockFrac * wheelspinYawRate * Mathf.Deg2Rad * wheelspin;
                    _r = Mathf.MoveTowards(_r, targetR, wheelspinYawAccel * Mathf.Deg2Rad * h);
                    // The fronts still grip and roll where they point, so the rotation is about the FRONT axle
                    // and the lit-up rears swing wide around it. Front-axle lateral velocity is _vy + _a*_r; the
                    // car's centre has to slide the other way for that to match the steered wheels. Leaving
                    // _vy at zero (as this once did) spun the body about its centre, like a turntable.
                    float frontPinnedVy = _vx * Mathf.Tan(delta) - _a * _r;
                    _vy = Mathf.MoveTowards(_vy, frontPinnedVy, donutFrontGrip * h);
                }
                else
                {
                    // Crawling on grip: the rear axle doesn't slide sideways, so the centre carries _b*_r of
                    // lateral velocity — a parking-speed turn swings about the rear wheels, as a real car does.
                    _r = Mathf.MoveTowards(_r, rKin, 8f * h);
                    _vy = Mathf.MoveTowards(_vy, _b * _r, 12f * h);
                }
                _alphaF = 0f; _alphaR = 0f;
                if (_donut) _lastAy = 0f;   // no tyre forces worked out here: don't leave the last corner's behind
            }

            // Engine/brake along the nose. Engine drives forward only; brake + coast oppose the current travel
            // direction without pushing the car through zero into reverse (so backward momentum from a spin is kept,
            // not deleted and then "shot forward" under throttle). The velocity-vector rotation lives in the tyre
            // branch above.
            // Spun (sliding after a hit, or turned well across its travel): the engine only gets what the rear tyres
            // have left after holding the slide, nothing at all fully sideways - not a free shove along the nose.
            bool spun = _spinSliding || Draftmaster.Sim.SpinSlide.TravelAngleDeg(_vx, _vy) >= spunDriveAngleDeg;
            // Forward ceiling: top speed, or the run carried out of a draft just left wearing back down to it
            // (Draftmaster.Sim.DraftCarry). Was a hard clamp to topMps, so pulling out of a tow to pass lost every mph of
            // the run in one step. Never more than the car was doing coming into this substep (a hit, a wall).
            float ceilingMps = Draftmaster.Sim.DraftCarry.Ceiling(topMps, Mathf.Min(_carriedMps, _vx), h, carrySeconds);
            float resist = decel * h;
            if (_donut)
            {
                // The engine against the brakes: up to the donut's own speed for this much lock, or braked down to it.
                float lockNow = _steerDeg / Mathf.Max(vehicleInfo.maxSteeringAngle, 1f);
                float roll = Draftmaster.Sim.PowerDonut.RollMps(lockNow, spinPedal, donutMaxMph / 2.237f) * surfPower * Mathf.Cos(delta);
                _vx = Mathf.MoveTowards(_vx, roll, _vx > roll ? resist : donutAccel * h);
                resist = 0f;
            }
            else
            {
                _vx += (spun ? accel * rearDriveShare : accel) * h;
                _vx += reverseDrive * h;
            }
            if (_vx > 0f) _vx = Mathf.Max(0f, _vx - resist);
            else if (_vx < 0f) _vx = Mathf.Min(0f, _vx + resist);
            _vx = Mathf.Clamp(_vx, -topMps, ceilingMps);
            if (reversing) _vx = Mathf.Max(_vx, -reverseMaxSpeed); // cap input-driven reverse, not spin momentum
            // Formation/caution pace cap: held at once. Forward only — reverse and slides untouched.
            if (_vx > speedGovernorMps) _vx = speedGovernorMps;
            // Pit limiter: brakes the car down to the limit at pitLimiterBrakeMps2, not to it in one step (crossing
            // the pit speed line hot cut 180 mph to 45 in a frame - Josh, 2026-11-28).
            if (_vx > pitLimiterMps) _vx = Mathf.Max(pitLimiterMps, _vx - Mathf.Max(0.1f, pitLimiterBrakeMps2) * h);
            _carriedMps = Draftmaster.Sim.DraftCarry.Carried(ceilingMps, _vx);

            // Integrate heading by yaw rate.
            _headingDeg += _r * Mathf.Rad2Deg * h;
        }

        // --- Tyre wear + temperature update (worked/hot tyres fade and shift the balance).
        if (enableWear && _tires != null && SpeedMph > 1f)
        {
            float latNorm = Mathf.Clamp(_lastAy / Mathf.Max(vehicleInfo.maxLateralG * aeroGrip * G, 0.1f), -1f, 1f);
            // The front-wheel angle goes in too: lateral load can't tell a car sawing at the wheel down a
            // straight from one tracking dead straight, and scrubbing the fronts is how you warm tyres up.
            float steerDeg = delta * Mathf.Rad2Deg;
            _tires.Tick(dt, (wearAccumF / subSteps) * wearRateScale, (wearAccumR / subSteps) * wearRateScale, SpeedMps, latNorm, steerDeg);
            wearFront = _tires.FrontWear; // mirror for telemetry / existing readouts
            wearRear = _tires.RearWear;
        }

        // --- Integrate world position from body velocity rotated into world space.
        float hr = _headingDeg * Mathf.Deg2Rad;
        float cos = Mathf.Cos(hr), sin = Mathf.Sin(hr);
        Vector2 worldVel = new Vector2(_vx * cos - _vy * sin, _vx * sin + _vy * cos);
        Vector2 newPos = (Vector2)transform.position + worldVel * dt;
        transform.position = new Vector3(newPos.x, newPos.y, transform.position.z);
        transform.rotation = Quaternion.Euler(0, 0, (spriteFacesUp ? _headingDeg - 90f : _headingDeg) + angleOffsetDeg);
    }

    // Spin Slide state for this step. A car hit arms it for spinSlideArmSeconds; while armed, turning past the
    // speed's break angle lets the tyres go. Sliding, they bite again once the car has scrubbed down to
    // spinSlideRegripMph or come back near straight without still rotating hard (Draftmaster.Sim.SpinSlide).
    void UpdateSpinSlide(float dt)
    {
        if (_spinArmTimer > 0f) _spinArmTimer -= dt;
        if (!enableSpinSlide) { _spinSliding = false; return; }
        float speed = SpeedMps;
        float angle = TravelAngleDeg;
        float breakAngle = SpinSlideBreakAngleDeg;
        if (_spinSliding)
        {
            if (Draftmaster.Sim.SpinSlide.ShouldRegrip(angle, speed, breakAngle, spinSlideRegripFraction,
                                                      YawRateDeg, spinSlideRegripYawDeg, spinSlideRegripMph / 2.237f))
                _spinSliding = false;
        }
        else if (_spinArmTimer > 0f
                 && Draftmaster.Sim.SpinSlide.ShouldBreak(angle, speed, breakAngle, spinSlideMinMph / 2.237f))
        {
            _spinSliding = true;
        }
        else if (spinSlideUnaidedAngleDeg > 0f
                 && Draftmaster.Sim.SpinSlide.ShouldBreak(angle, speed, Mathf.Max(breakAngle, spinSlideUnaidedAngleDeg),
                                                         spinSlideMinMph / 2.237f))
        {
            _spinSliding = true;   // spun on its own: well past the break angle, the tyres are gone just the same
        }
    }

    public void ApplyContact(Vector2 worldMtv, Vector2 contactPoint, float severity)
    {
        // Depenetrate.
        transform.position += new Vector3(worldMtv.x, worldMtv.y, 0f);

        Vector2 n = worldMtv.sqrMagnitude > 1e-6f ? worldMtv.normalized : Vector2.zero;
        if (n == Vector2.zero) return;

        // Current velocity in world space.
        float hr = _headingDeg * Mathf.Deg2Rad;
        float cos = Mathf.Cos(hr), sin = Mathf.Sin(hr);
        Vector2 vel = new Vector2(_vx * cos - _vy * sin, _vx * sin + _vy * cos);

        // Moving into the surface — stop it, bounce only a real hit, scrub by friction (see WallContact: this
        // runs every step the car touches the wall, so the response must not compound along a scrape). How much of a
        // hit it is goes by the speed the car arrived at: nothing below wallBounceMinMph.
        float strength = Draftmaster.Sim.WallContact.BounceStrength(vel.magnitude, wallBounceMinMph / 2.237f, wallBounceFullMph / 2.237f);
        vel = Draftmaster.Sim.WallContact.Resolve(vel, n, restitution * strength, wallFriction,
                                                  wallBounceThreshold, wallBounceRamp, out float dvn);
        if (dvn > 0f)
        {
            // Convert resolved world velocity back to the body frame.
            _vx = vel.x * cos + vel.y * sin;
            _vy = -vel.x * sin + vel.y * cos;
        }

        Vector2 rArm = contactPoint - (Vector2)transform.position;
        float cap = maxImpactSpinDeg * Mathf.Deg2Rad;
        if (dvn < wallBounceThreshold || strength <= 0f)
        {
            // A scrape, or a hit too slow to throw the car: settle flat along the wall rather than being kicked off it every step (WallContact.ScrapeYawRate).
            float swing = wallMayPivot ? cap : Draftmaster.Sim.RecoveryTurn.WallSwingRate(vel.magnitude, cap);
            _r = Draftmaster.Sim.WallContact.ScrapeYawRate(new Vector2(cos, sin), _r, n, rArm, wallScrapeSettleSeconds, swing);
        }
        else
        {
            // A real hit: off-centre → yaw torque. Lever arm × normal impulse, divided by yaw inertia → Δ yaw rate.
            float impulse = dvn * Mass; // N·s along the normal
            float crossZ = rArm.x * n.y - rArm.y * n.x;
            float deltaOmega = (crossZ * impulse / Mathf.Max(_iz, 1f)) * spinSensitivity * strength; // rad/s
            _r += Mathf.Clamp(deltaOmega, -cap, cap);
            // A real hit on the wall (not a scrape along it) can spin the car loose too (Spin Slide).
            if (dvn >= spinSlideWallArmMps) _spinArmTimer = spinSlideArmSeconds;
        }
    }

    // Car-vs-car impact. The velocity change is supplied by VehicleCollision (a proper 2-body impulse), so we
    // just add it — no wall-style reflection. This is what makes a fast car shunt a stationary one forward and
    // shed its own speed, instead of bouncing straight back off a car that never moves.
    public void ApplyCarImpact(Vector2 worldMtv, Vector2 contactPoint, Vector2 worldDeltaV, float severity)
    {
        transform.position += new Vector3(worldMtv.x, worldMtv.y, 0f); // depenetrate

        // Add the world-space velocity change in the body frame (body = Rᵀ·world).
        float hr = _headingDeg * Mathf.Deg2Rad;
        float cos = Mathf.Cos(hr), sin = Mathf.Sin(hr);
        _vx += worldDeltaV.x * cos + worldDeltaV.y * sin;
        float lateralDv = -worldDeltaV.x * sin + worldDeltaV.y * cos;
        _vy += lateralDv;

        // Off-centre hit imparts yaw spin: lever arm × impulse (impulse = mass × Δv) / yaw inertia.
        Vector2 rArm = contactPoint - (Vector2)transform.position;
        float dvMag = worldDeltaV.magnitude;
        float yawKick = 0f;
        if (dvMag > 1e-5f)
        {
            Vector2 n = worldDeltaV / dvMag;
            float impulse = dvMag * Mass;
            float crossZ = rArm.x * n.y - rArm.y * n.x;
            float deltaOmega = (crossZ * impulse / Mathf.Max(_iz, 1f)) * spinSensitivity;
            float cap = maxImpactSpinDeg * Mathf.Deg2Rad;
            yawKick = Mathf.Clamp(deltaOmega, -cap, cap);
            _r += yawKick;
        }
        _spinArmTimer = spinSlideArmSeconds;   // a hit can now spin the car loose (Spin Slide)
        CarImpactApplied?.Invoke(yawKick * Mathf.Rad2Deg, lateralDv);
    }

    // Turned by a push on the corner of the rear bumper (BumpDraft.HookShare): a yaw rate (deg/s, + = to the left) on top of
    // whatever the contact itself gave. Whether it spins or is caught is up to the tyres and the driver, as after any hit.
    public void ApplyHook(float yawDeg)
    {
        _r += yawDeg * Mathf.Deg2Rad;
        _spinArmTimer = spinSlideArmSeconds;
        CarImpactApplied?.Invoke(yawDeg, 0f);
    }

    // What a car-vs-car hit did to this car on one step: yaw rate added (deg/s) and sideways velocity added in
    // the body frame (m/s, + = left). SplineInputDriver reads it so a hard hit actually upsets an AI driver
    // instead of being caught on the very next step.
    public event System.Action<float, float> CarImpactApplied;

    public void PitResetTyres() { wearFront = 0f; wearRear = 0f; if (_tires != null) _tires.PitReset(); }

    // The grass drag ramp that makes full throttle level off at grassCrawlMph. At that speed the engine's push
    // on grass — accel curve × grassPower, less what flat-out wheelspin throws away — has to equal the drag,
    // and the drag is grassDrag × speed/ramp while still on the ramp. Solved for the ramp. Tuning grassDrag,
    // grassPower or the wheelspin knobs therefore no longer moves the crawl speed as a side effect (with the
    // old fixed 3 m/s ramp they balanced out at about 3 mph).
    float GrassDragRamp(float aiPower)
    {
        float crawl = Mathf.Max(0.1f, grassCrawlMph / 2.237f);
        float spin = enableWheelspin ? Mathf.Clamp01(1f - crawl / Mathf.Max(wheelspinSpeed, 0.01f)) : 0f;
        float push = SampleAccel(crawl) * TrackConditions.EffectivePower * aiPower * grassPower
                   * (1f - wheelspinAccelLoss * spin);
        if (push <= 0.01f) return grassDragRampSpeed;
        // If the engine out-pushes full drag at the crawl speed the car simply runs faster than it; the ramp
        // then saturates at once and grassDrag alone sets the pace.
        return grassDrag * crawl / push;
    }

    float SampleAccel(float speedMps)
    {
        float mph = speedMps * 2.237f;
        if (vehicleInfo.accelerationCurve != null && vehicleInfo.accelerationCurve.length > 0)
            return Mathf.Max(0f, vehicleInfo.accelerationCurve.Evaluate(mph));
        return 5f;
    }

    // Deceleration (m/s²) full brake gives at this speed, before the surface, damage and the tow - what an AI's brake
    // pedal is worth when it asks for a deceleration (SplineInputDriver's oval-train dab).
    public float FullBrakeDecelMps2(float speedMps) => SampleDecel(speedMps);

    float SampleDecel(float speedMps)
    {
        float mph = speedMps * 2.237f;
        if (vehicleInfo.decelerationCurve != null && vehicleInfo.decelerationCurve.length > 0)
            return Mathf.Max(0.1f, vehicleInfo.decelerationCurve.Evaluate(mph));
        return 10f;
    }
}
