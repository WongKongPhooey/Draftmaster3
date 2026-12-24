using UnityEngine;

[CreateAssetMenu(fileName = "Data", menuName = "Vehicle/New Vehicle", order = 1)]
public class VehicleInfo : ScriptableObject
{
    [Header("Identity")]
    public string displayName;

    [Header("Top Speed (mph)")]
    public int topSpeed = 200;
    public float zeroToSixty = 3.4f;

    [Header("Curves")]
    [Tooltip("Acceleration in m/s² as a function of current speed in mph. Should DECREASE with speed (engine power drops off relative to drag). Cup-typical: ~8 at 0 mph, ~4 at 100 mph, ~1.5 at 180 mph, ~0.2 near top speed.")]
    public AnimationCurve accelerationCurve;

    [Tooltip("Deceleration in m/s² as a function of current speed in mph when braking. Cup-typical: ~14 at 150+ mph (carbon brakes + downforce), ~10 below 80 mph.")]
    public AnimationCurve decelerationCurve;

    [Tooltip("The tyres' peak lateral grip in g on level ground, before the track's grip multipliers (TrackConditions.Effective). The physics' friction circle, and what the AI's corner plan scales from (AIGrip's measured usable share of it).")]
    public float maxLateralG = 1.5f;

    [Header("Downforce (0 = a stock car: the same grip at every speed)")]
    [Tooltip("Extra grip at 150 mph as a share of maxLateralG, growing with the square of speed (Draftmaster.Sim.Downforce). 0.5 = half as much grip again at 150 mph, an eighth more at 75.")]
    [Range(0f, 1.5f)] public float downforce = 0f;
    [Tooltip("Grip a full tow takes off this car at 168 mph, on top of the track's own dirty-air loss (TrackConditions.DirtyAirLoss). The more a car leans on its downforce, the more another car's wake costs it.")]
    [Range(0f, 0.5f)] public float wakeGripLoss = 0f;
    [Tooltip("Multiplier on the yaw inertia of the player's car: under 1 turns in and snaps quicker (a light car with its weight in the middle).")]
    [Range(0.3f, 2f)] public float yawInertiaScale = 1f;
    [Tooltip("Multiplier on the time gap the AI leave to the car ahead in this car. Over 1 for an open-wheel car, which can't lean on the one in front the way a stock car does.")]
    [Range(0.5f, 4f)] public float followHeadwayScale = 1f;

    [Header("Gearbox")]
    [Tooltip("Gear ratios, index 0 = 1st gear. Modern NASCAR Next Gen runs a 5-speed sequential. Higher ratio = more torque, lower top speed in that gear. Defaults roughly map topSpeed to redline in top gear with the default wheelRadius/finalDrive.")]
    public float[] gearRatios = { 2.9f, 2.0f, 1.5f, 1.18f, 1.0f };

    [Tooltip("Final drive (differential) ratio multiplied into every gear.")]
    public float finalDriveRatio = 3.5f;

    [Tooltip("Idle RPM (engine floor when stopped / clutch slip).")]
    public float idleRpm = 1100f;

    [Tooltip("Redline / max usable RPM. NASCAR Next Gen ~9000.")]
    public float maxRpm = 9000f;

    [Tooltip("Upshift when engine RPM rises above this (must be below maxRpm).")]
    public float shiftUpRpm = 8600f;

    [Tooltip("Downshift when engine RPM falls below this.")]
    public float shiftDownRpm = 5200f;

    [Tooltip("Drive-wheel rolling radius in metres. ~0.34 for a Cup tire. Used to convert road speed to engine RPM.")]
    public float wheelRadius = 0.34f;

    [Tooltip("Seconds the drive is interrupted during a sequential shift. Produces the brief accel cut / RPM drop on each gear change.")]
    public float shiftTime = 0.12f;

    [Tooltip("Normalized torque multiplier vs normalized RPM (x: 0=idle .. 1=redline, y: accel multiplier). Should average ~1 so it shapes feel without changing overall pace. Default peaks mid-high and falls off at redline, giving the accel surge after each upshift.")]
    public AnimationCurve torqueCurve = new AnimationCurve(
        new Keyframe(0f, 0.70f),
        new Keyframe(0.5f, 1.05f),
        new Keyframe(0.78f, 1.10f),
        new Keyframe(1f, 0.82f));

    [Header("Drafting")]
    [Tooltip("Max speed bonus (mph) when fully in another car's slipstream.")]
    public float draftingMaxBonus = 12f;
    [Tooltip("Maximum gap (m) at which drafting effect applies. Falls off linearly to zero at this range.")]
    public float draftingMaxGap = 35f;
    [Tooltip("Drafting only kicks in above this speed (mph). Slow corners shouldn't benefit. Low enough that a road course's straights count, not only an oval's.")]
    public float draftingMinSpeed = 70f;
    [Tooltip("Extra straight-line acceleration (m/s²) at full tow — the drag a slipstream frees up (dynamic-model cars).")]
    public float draftingTowAccel = 2.8f;
    [Tooltip("Fraction of top speed unlocked at full tow, so the run can carry past the leader's flat-out speed.")]
    public float draftingTopSpeedGain = 0.1f;

    [Header("Side Draft")]
    [Tooltip("Extra drag (m/s²) at full side draft — a rival's nose beside the rear quarter stealing air off the spoiler.")]
    public float sideDraftDrag = 1.5f;
    [Tooltip("Fraction of top speed lost at full side draft.")]
    public float sideDraftTopSpeedLoss = 0.05f;

    [Header("Tire Wear")]
    [Tooltip("Wear added per second at maximum lateral G. Cup stint: full wear over ~30 mins of hard cornering.")]
    public float tireWearRate = 0.00055f;
    [Tooltip("Grip multiplier at full wear. 0.88 means 12% slower in corners on shot tires.")]
    [Range(0.5f, 1f)] public float tireMinGrip = 0.88f;

    [Header("Bicycle Dynamics (Tier 3, optional)")]
    [Tooltip("Distance between front and rear axles (m). Cup car ~2.8m.")]
    public float wheelbase = 2.8f;
    [Tooltip("Max front-wheel steering angle in degrees. Real Cup ~28°.")]
    public float maxSteeringAngle = 28f;
    [Tooltip("How quickly steering can change (deg/sec). Limits steering rate.")]
    public float steeringRate = 240f;

    [Tooltip("Vehicle mass in kg. Used for collision momentum transfer between cars (heavier cars shove lighter ones more). Cup car ~1500kg.")]
    public float mass = 1500f;
}
