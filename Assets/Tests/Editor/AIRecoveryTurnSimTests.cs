using System;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

// An AI car that has crashed gets going again the way a real car does: it stops the spin on its brakes, then drives
// round on its steering lock. It must not swing round on the spot.
//
// One AI car on the real Daytona package (SplineDriver brain, PlayerVehicleController physics, SplineInputDriver between
// them), set down turned across the road at rest, or still sliding and rotating as a crash leaves it, and watched until it
// is on its way again. What is measured is how far it travels for each quarter turn it makes: a car on its lock cannot
// turn 90 degrees in less than a quarter of its turning circle.
//
// Everything is by reflection: the runtime types live in Assembly-CSharp, which a test assembly can't reference.
public class AIRecoveryTurnSimTests
{
    const string PackagePath = "Assets/Resources/TrackPackages/Daytona.prefab";
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    GameObject _package, _car;

    static Type Runtime(string name)
    {
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (asm.GetName().Name != "Assembly-CSharp") continue;
            var t = asm.GetType(name);
            if (t != null) return t;
        }
        Assert.Fail($"{name} is missing from Assembly-CSharp.");
        return null;
    }

    [SetUp]
    public void SpawnTrack()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PackagePath);
        Assert.IsNotNull(prefab, $"track package missing at {PackagePath}");
        _package = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        var envType = Runtime("TrackEnvironmentBuilder");
        var env = _package.GetComponentInChildren(envType, true);
        if (env != null) envType.GetMethod("Build").Invoke(env, null);
    }

    [TearDown]
    public void Despawn()
    {
        if (_car != null) UnityEngine.Object.DestroyImmediate(_car);
        if (_package != null) UnityEngine.Object.DestroyImmediate(_package);
    }

    struct Turn
    {
        public float turned, speed, spin;   // how it was left: degrees off the road, m/s along the road, deg/s
        public float quarterTurnMetres;     // least distance covered while the nose swung 90 degrees, under its own power
        public float maxYaw;                // fastest it turned under its own power (deg/s)
        public float maxLateralG;           // hardest it cornered under its own power
        public float straightAt;            // seconds until it pointed down the road for good; -1 = never
        public float turnedOnWall;          // noseOnWall: how far it swung (deg) in the first 3 seconds
        public float movedOff;              // noseOnWall: metres from where it was left, at the end
        public string trace;
        public override string ToString() =>
            $"left {turned,4:0} deg at {speed,4:0.0} m/s, {spin,4:0} deg/s: 90 deg in {quarterTurnMetres,5:0.0} m, " +
            $"yaw to {maxYaw,4:0} deg/s, {maxLateralG:0.00} g, straight at {straightAt,4:0.0} s";
    }

    Turn Recover(float turnedDeg, float speedMps, float spinDegPerSec, float seconds = 25f, bool trace = false,
                 bool noseOnWall = false)
    {
        if (_car != null) UnityEngine.Object.DestroyImmediate(_car);
        var track = _package.GetComponentInChildren(Runtime("TrackBuilder"), true);
        var vehicleInfo = Resources.Load("Vehicles/Cup24");
        Assert.IsNotNull(vehicleInfo, "No Cup24 VehicleInfo.");

        _car = new GameObject("RecoveringCar");
        var splineType = Runtime("SplineDriver");
        var pvcType = Runtime("PlayerVehicleController");
        var inputType = Runtime("SplineInputDriver");

        var spline = _car.AddComponent(splineType);
        Set(spline, "track", track);
        Set(spline, "vehicleInfo", vehicleInfo);
        Set(spline, "spriteFacesUp", false);
        Set(spline, "angleOffsetDeg", 180f);
        Set(spline, "speed", speedMps);
        Set(spline, "startDistance", 600f);
        Set(spline, "externalMotionController", true);

        var pvc = _car.AddComponent(pvcType);
        Set(pvc, "vehicleInfo", vehicleInfo);
        Set(pvc, "track", track);
        Set(pvc, "spriteFacesUp", false);
        Set(pvc, "angleOffsetDeg", 180f);
        Set(pvc, "grassTrails", false);
        Set(pvc, "enableWheelspin", false);   // as GridSpawner builds every AI car
        Set(pvc, "corneringStiffness", 15f);
        Set(pvc, "externalInput", true);
        Set(pvc, "damageImpairsHandling", false);
        Set(pvc, "surfaceSpray", false);
        Set(pvc, "impactDebris", false);
        var input = _car.AddComponent(inputType);

        Call(spline, "Awake");
        Call(input, "Awake");
        Call(input, "OnEnable");
        Call(pvc, "Start");
        Call(spline, "Start");

        var inputStep = inputType.GetMethod("FixedUpdate", Any);
        var pvcStep = pvcType.GetMethod("FixedUpdate", Any);
        var splineStep = splineType.GetMethod("FixedUpdate", Any);
        inputStep.Invoke(input, null);
        pvcStep.Invoke(pvc, null);
        splineStep.Invoke(spline, null);

        // Left as the crash leaves it: still going down the road, nose turned off it, still rotating.
        var heading = pvcType.GetProperty("HeadingDeg");
        float road = (float)heading.GetValue(pvc);
        pvcType.GetMethod("SeedPose").Invoke(pvc, new object[] { (Vector2)_car.transform.position, road + turnedDeg, 0f });
        var vxF = pvcType.GetField("_vx", Any); var vyF = pvcType.GetField("_vy", Any); var rF = pvcType.GetField("_r", Any);
        vxF.SetValue(pvc, speedMps * Mathf.Cos(turnedDeg * Mathf.Deg2Rad));
        vyF.SetValue(pvc, -speedMps * Mathf.Sin(turnedDeg * Mathf.Deg2Rad));
        rF.SetValue(pvc, spinDegPerSec * Mathf.Deg2Rad);

        // A flat wall square across the nose, touching it, as VehicleCollision would hand the contact over.
        Vector2 leftAt = _car.transform.position;
        float turnedRad = (road + turnedDeg) * Mathf.Deg2Rad;
        Vector2 wallN = -new Vector2(Mathf.Cos(turnedRad), Mathf.Sin(turnedRad)), wallAt = leftAt - wallN * 2.45f;
        var contact = pvcType.GetMethod("ApplyContact");

        var recovering = inputType.GetProperty("IsRecovering");
        var throttle = inputType.GetProperty("LastThrottle");
        var steer = inputType.GetProperty("LastSteer");
        var brake = inputType.GetProperty("LastBrake");
        var roadHeading = splineType.GetMethod("MainTangentWorldDeg");
        var distance = splineType.GetProperty("DistanceOnTrack");

        float dt = Time.fixedDeltaTime;
        int steps = Mathf.RoundToInt(seconds / dt);
        var headings = new float[steps]; var travelled = new float[steps];
        var o = new Turn { turned = turnedDeg, speed = speedMps, spin = spinDegPerSec, quarterTurnMetres = 999f, straightAt = -1f };
        var sb = trace ? new StringBuilder() : null;
        float unwrapped = 0f, last = road + turnedDeg, path = 0f;
        int from = -1;   // the step it first got back on the power: everything before is the crash itself
        for (int s = 0; s < steps; s++)
        {
            Vector2 before = _car.transform.position;
            inputStep.Invoke(input, null);
            pvcStep.Invoke(pvc, null);
            if (noseOnWall)
            {
                float hr = (float)heading.GetValue(pvc) * Mathf.Deg2Rad;
                Vector2 f = new Vector2(Mathf.Cos(hr), Mathf.Sin(hr)), l = new Vector2(-f.y, f.x), deepest = Vector2.zero;
                float depth = 0f;
                foreach (float x in new[] { 2.45f, -2.45f })
                foreach (float y in new[] { 0.95f, -0.95f })
                {
                    Vector2 corner = (Vector2)_car.transform.position + f * x + l * y;
                    float d = Vector2.Dot(wallAt - corner, wallN);
                    if (d > depth) { depth = d; deepest = corner; }
                }
                if (depth > 0f) contact.Invoke(pvc, new object[] { wallN * depth, deepest, 0f });
            }
            splineStep.Invoke(spline, null);
            path += Vector2.Distance(before, _car.transform.position);
            float h = (float)heading.GetValue(pvc);
            unwrapped += Mathf.DeltaAngle(last, h);
            last = h;
            headings[s] = unwrapped; travelled[s] = path;
            if (s * dt <= 3f) o.turnedOnWall = Mathf.Max(o.turnedOnWall, Mathf.Abs(unwrapped));
            o.movedOff = Vector2.Distance(leftAt, _car.transform.position);
            float vx = (float)vxF.GetValue(pvc), vy = (float)vyF.GetValue(pvc), r = (float)rF.GetValue(pvc);
            float v = Mathf.Sqrt(vx * vx + vy * vy);
            float off = Mathf.DeltaAngle((float)roadHeading.Invoke(spline, new object[] { (float)distance.GetValue(spline) }), h);
            if (Mathf.Abs(off) > 25f) o.straightAt = -1f;
            else if (o.straightAt < 0f) o.straightAt = s * dt;
            if (from < 0 && (float)throttle.GetValue(input) > 0.01f) from = s;
            if (trace && s % Mathf.RoundToInt(0.25f / dt) == 0)
                sb.Append($"\n    t{s * dt,5:0.00} off {off,5:0} vx {vx,5:0.0} vy {vy,5:0.0} yaw {r * Mathf.Rad2Deg,5:0} " +
                          $"st {(float)steer.GetValue(input),5:0.00} th {(float)throttle.GetValue(input):0.00} br {(float)brake.GetValue(input):0.00} " +
                          $"{((bool)recovering.GetValue(input) ? "REC" : "")}");
            if (from < 0 || !(bool)recovering.GetValue(input)) continue;
            o.maxYaw = Mathf.Max(o.maxYaw, Mathf.Abs(r) * Mathf.Rad2Deg);
            o.maxLateralG = Mathf.Max(o.maxLateralG, Mathf.Abs(r) * v / 9.81f);
            for (int k = s; k >= from; k--)
                if (Mathf.Abs(headings[s] - headings[k]) >= 90f) { o.quarterTurnMetres = Mathf.Min(o.quarterTurnMetres, travelled[s] - travelled[k]); break; }
        }
        o.trace = sb?.ToString();
        return o;
    }

    static readonly (float turned, float speed, float spin)[] Crashes =
    {
        (90f, 0f, 0f), (135f, 0f, 0f), (180f, 0f, 0f), (-150f, 0f, 0f),
        (60f, 15f, 120f), (120f, 20f, 200f), (180f, 15f, 0f), (150f, 25f, -150f),
    };

    [Test]
    [Explicit("Diagnostic: how an AI car gets going again from each kind of crash, step by step.")]
    public void RecoveryTable()
    {
        var sb = new StringBuilder("[RecoverySim]");
        foreach (var c in Crashes)
        {
            var o = Recover(c.turned, c.speed, c.spin, 25f, true);
            sb.Append("\n  ").Append(o).Append(o.trace);
        }
        System.IO.File.WriteAllText("Temp/recovery_table.txt", sb.ToString());
    }

    [Test]
    public void ACrashedCarDrivesRoundOnARealTurningCircle()
    {
        var all = new StringBuilder();
        var fails = new StringBuilder();
        foreach (var c in Crashes)
        {
            var o = Recover(c.turned, c.speed, c.spin);
            all.Append("\n  ").Append(o);
            // A quarter of a 14 m turning circle is 11 m. It was 10 m at 74 deg/s and more than 1 g.
            if (o.quarterTurnMetres < 10.9f || o.maxYaw > 48f || o.maxLateralG > 0.55f || o.straightAt < 0f || o.straightAt > 16f)
                fails.Append("\n  ").Append(o);
        }
        Assert.IsEmpty(fails.ToString(), "Cars that swung round on the spot, or never got going:" + fails + "\nAll:" + all);
        Debug.Log("[RecoverySim]" + all);
    }

    [Test]
    public void ACarStoppedNoseOnAWallIsNotSwungRoundUntilItHasBeenStuckForSeconds()
    {
        foreach (float turned in new[] { 90f, -90f })
        {
            var o = Recover(turned, 0f, 0f, 20f, false, noseOnWall: true);
            Debug.Log($"[RecoverySim] nose on a wall, {turned} deg: swung {o.turnedOnWall:0} deg in 3 s, {o.movedOff:0} m off after 20 s");
            Assert.Less(o.turnedOnWall, 25f, $"Left at {turned} deg it swung round on the spot.");
            Assert.Greater(o.movedOff, 10f, $"Left at {turned} deg it never got off the wall.");
        }
    }

    [Test]
    public void ACautionLeavesACarFacingTheWrongWayToTurnItselfRound()
    {
        var pvcType = Runtime("PlayerVehicleController");
        var fcType = Runtime("FormationController");
        var phase = Runtime("RaceStart").GetNestedType("Phase");
        foreach (var (turned, left) in new[] { (180f, true), (-100f, true), (20f, false) })
        {
            Recover(turned, 0f, 0f, 0f);   // no steps: as it was left
            var fc = _car.AddComponent(fcType);
            ((Behaviour)fc).enabled = false;
            Set(fc, "_spline", _car.GetComponent(Runtime("SplineDriver")));
            fcType.GetMethod("OnPhaseChanged", Any).Invoke(fc, new[] { Enum.Parse(phase, "Caution") });
            Assert.AreEqual(left, ((Behaviour)_car.GetComponent(pvcType)).enabled, $"{turned} deg off the road: on its own model?");
        }
    }

    static void Set(object target, string field, object value)
    {
        var f = target.GetType().GetField(field, Any);
        Assert.IsNotNull(f, $"{target.GetType().Name}.{field} is gone.");
        f.SetValue(target, value);
    }

    static void Call(object target, string method) => target.GetType().GetMethod(method, Any)?.Invoke(target, null);
}
