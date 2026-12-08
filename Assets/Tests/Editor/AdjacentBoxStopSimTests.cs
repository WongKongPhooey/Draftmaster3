using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

// Two dynamic cars (PlayerVehicleController driven by SplineInputDriver, as the race field is) come in together for a
// mid-race stop in boxes next to each other: both must get into their boxes, be serviced and get back out onto the
// track - neither may sit waiting on the other, and they may not touch.
//
// Josh, 2026-12-01: sometimes when two cars pit in adjacent boxes they get stuck next to each other as they turn into
// their boxes and block each other, and the whole field stops in the pit lane and waits.
public class AdjacentBoxStopSimTests
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    const float HalfWidth = 1f, HalfLength = 2.4f;   // the race cars' VehicleCollision box
    // Longest (s) a car on pit road may stand still while it is not in its box being serviced or waiting there to go.
    const float MaxStuckSeconds = 4f;

    static Type Runtime(string name)
    {
        var type = Type.GetType(name + ", Assembly-CSharp");
        Assert.IsNotNull(type, $"{name} is missing from Assembly-CSharp.");
        return type;
    }

    static void Set(object target, string field, object value)
    {
        var f = target.GetType().GetField(field, All);
        Assert.IsNotNull(f, $"{target.GetType().Name}.{field} is gone.");
        f.SetValue(target, value);
    }

    static object Get(object target, string member)
    {
        var t = target.GetType();
        var f = t.GetField(member, All);
        if (f != null) return f.GetValue(target);
        var p = t.GetProperty(member, All);
        Assert.IsNotNull(p, $"{t.Name}.{member} is gone.");
        return p.GetValue(target);
    }

    static void Call(object target, string method)
    {
        var m = target.GetType().GetMethod(method, All, null, Type.EmptyTypes, null);
        m?.Invoke(target, null);
    }

    // Gap (m) between two car bodies, separating-axis; negative = overlapping by that much.
    static float Gap(Vector2 pa, Vector2 fa, Vector2 pb, Vector2 fb)
    {
        var axes = new[] { fa, new Vector2(-fa.y, fa.x), fb, new Vector2(-fb.y, fb.x) };
        Vector2 d = pb - pa;
        float best = float.NegativeInfinity;
        foreach (var ax in axes)
        {
            float ra = HalfLength * Mathf.Abs(Vector2.Dot(fa, ax)) + HalfWidth * Mathf.Abs(Vector2.Dot(new Vector2(-fa.y, fa.x), ax));
            float rb = HalfLength * Mathf.Abs(Vector2.Dot(fb, ax)) + HalfWidth * Mathf.Abs(Vector2.Dot(new Vector2(-fb.y, fb.x), ax));
            best = Mathf.Max(best, Mathf.Abs(Vector2.Dot(d, ax)) - ra - rb);
        }
        return best;
    }

    class Car
    {
        public GameObject go;
        public Component spline, pvc, input, psc;
        public int box;
        public bool wasOnPit, done;
        public float stuck, worstStuck;
    }

    // `first`/`second`: the boxes of the car leading in and the one following it, `trainGap` m behind. Box 20 is one
    // box further up pit road than box 19, so (20, 19) has the follower driving past the leader's box to its own and
    // (19, 20) the follower's box come up first.
    [TestCase("WatkinsGlen", 20, 19, 4f)]
    [TestCase("WatkinsGlen", 20, 19, 9f)]
    [TestCase("WatkinsGlen", 20, 19, 15f)]
    [TestCase("WatkinsGlen", 19, 20, 4f)]
    [TestCase("WatkinsGlen", 19, 20, 9f)]
    [TestCase("WatkinsGlen", 19, 20, 15f)]
    [TestCase("Daytona", 20, 19, 6f)]
    [TestCase("Daytona", 19, 20, 6f)]
    [TestCase("FortWorth", 20, 19, 6f)]
    [TestCase("FortWorth", 19, 20, 6f)]
    public void TwoCarsStoppingInNeighbouringBoxes_NeitherWaitsOnTheOther(string trackId, int first, int second, float trainGap)
        => Run(trackId, new[] { first, second }, 38, trainGap + 2f * HalfLength, 0f);

    // The same two cars coming in side by side, as the racing brain brings them off the track: `stagger` m between
    // their centres, the follower `side` m across from the leader.
    [TestCase("WatkinsGlen", 20, 19, 0f)]
    [TestCase("WatkinsGlen", 20, 19, 2.5f)]
    [TestCase("WatkinsGlen", 20, 19, 5f)]
    [TestCase("WatkinsGlen", 19, 20, 0f)]
    [TestCase("WatkinsGlen", 19, 20, 2.5f)]
    [TestCase("WatkinsGlen", 19, 20, 5f)]
    public void TwoCarsSideBySideIntoNeighbouringBoxes_NeitherWaitsOnTheOther(string trackId, int first, int second, float stagger)
        => Run(trackId, new[] { first, second }, 38, stagger, 3.2f);

    // The follower far enough back that it comes past (or into the box beside) the leader's box around the time the
    // leader is serviced and pulls out of it.
    [Test]
    public void OneCarLeavingAsTheNeighbourArrives_NeitherWaitsOnTheOther(
        [Values(20, 19)] int first,
        [Values(80f, 110f, 140f, 170f, 200f, 230f, 260f, 290f)] float trainGap)
        => Run("WatkinsGlen", new[] { first, first == 20 ? 19 : 20 }, 38, trainGap, 0f);

    internal static void Run(string trackId, int[] boxes, int boxCount, float trainGap, float beside)
    {
        Runtime("RaceStart").GetMethod("ResetToDefault").Invoke(null, null);   // green
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/TrackPackages/" + trackId + ".prefab");
        Assert.IsNotNull(prefab, "no " + trackId + " package");
        var pkg = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        var pitLane = Runtime("PitLane");
        Type splineType = Runtime("SplineDriver"), pvcType = Runtime("PlayerVehicleController"),
             inputType = Runtime("SplineInputDriver"), pscType = Runtime("PitStopController");
        var cars = new List<Car>();
        try
        {
            var trackType = Runtime("TrackBuilder");
            var track = (Component)pkg.GetComponentInChildren(trackType, true);
            var info = trackType.GetField("track").GetValue(track);
            var vehicleInfo = Resources.Load("Vehicles/Cup24");
            Assert.IsNotNull(vehicleInfo);
            float entry = (float)info.GetType().GetProperty("PitEntryDistanceOnLap").GetValue(info);

            float pitLen = 0f;
            for (int i = 0; i < boxes.Length; i++)
            {
                var c = new Car { go = new GameObject("AdjacentBoxStop" + i), box = boxes[i] };
                var collision = (Behaviour)c.go.AddComponent(Runtime("VehicleCollision"));
                collision.enabled = false;   // only its size is read; contact is measured, not simulated
                Set(collision, "halfExtents", new Vector2(HalfWidth, HalfLength));

                c.spline = c.go.AddComponent(splineType);
                Set(c.spline, "track", track);
                Set(c.spline, "vehicleInfo", vehicleInfo);
                Set(c.spline, "spriteFacesUp", false);
                Set(c.spline, "angleOffsetDeg", 180f);
                Set(c.spline, "externalMotionController", true);
                Set(c.spline, "qualifyingPosition", c.box);
                c.pvc = c.go.AddComponent(pvcType);
                Set(c.pvc, "vehicleInfo", vehicleInfo);
                Set(c.pvc, "track", track);
                Set(c.pvc, "spriteFacesUp", false);
                Set(c.pvc, "angleOffsetDeg", 180f);
                Set(c.pvc, "grassTrails", false);
                Set(c.pvc, "enableWheelspin", false);
                Set(c.pvc, "externalInput", true);
                Set(c.pvc, "damageImpairsHandling", false);
                Set(c.pvc, "surfaceSpray", false);
                Set(c.pvc, "impactDebris", false);
                Set(c.pvc, "corneringStiffness", 15f);
                c.input = c.go.AddComponent(inputType);
                Call(c.spline, "Awake");
                Call(c.input, "Awake");
                Call(c.input, "OnEnable");
                Call(c.pvc, "Start");
                Call(c.spline, "OnEnable");
                Call(c.spline, "Start");

                float lap = (float)Get(c.spline, "TrackLength");
                Set(c.spline, "startDistance", Mathf.Repeat(entry - 250f - i * trainGap, lap));
                Set(c.spline, "speed", 30f);
                Call(c.spline, "PlaceAtStartDistance");
                pitLen = (float)Get(c.spline, "PitLength");
                cars.Add(c);
            }
            Assert.Greater(pitLen, 0f, "no pit lane");
            var fit = pitLane.GetMethod("FitBoxes").Invoke(null, new object[] { track, pitLen, boxCount });
            float exitGap = (float)fit.GetType().GetField("exitGap").GetValue(fit);
            float spacing = (float)fit.GetType().GetField("spacing").GetValue(fit);
            float park = (float)Get(track, "PitBoxLaneCenterLateral");
            pitLane.GetMethod("Configure").Invoke(null, new object[] { exitGap, spacing, boxCount, park });

            foreach (var c in cars)
            {
                c.psc = c.go.AddComponent(pscType);
                Call(c.psc, "Awake");
                Call(c.psc, "Start");
                Set(c.psc, "forcedPit", false);
                Set(c.psc, "tyreStops", false);
                Call(c.psc, "RequestStop");
            }

            var inputStep = inputType.GetMethod("FixedUpdate", All);
            var pvcStep = pvcType.GetMethod("FixedUpdate", All);
            var splineStep = splineType.GetMethod("FixedUpdate", All);
            var pscStep = pscType.GetMethod("FixedUpdate", All);
            var isOnPit = splineType.GetProperty("IsOnPit");
            var speedProp = pvcType.GetProperty("SpeedMps");
            var aiMax = splineType.GetField("aiMaxSpeedMph", All);
            float dt = Time.fixedDeltaTime;
            Vector2 Local(Car c) => track.transform.InverseTransformPoint(c.go.transform.position);
            Vector2 Forward(Car c) => -(Vector2)track.transform.InverseTransformDirection(c.go.transform.right);   // angleOffsetDeg 180
            string Describe(Car c)
            {
                bool on = (bool)isOnPit.GetValue(c.spline);
                float pd = on ? (float)Get(c.spline, "PitProgress01") * pitLen : -1f;
                float boxD = (float)pitLane.GetMethod("BoxDistance", new[] { typeof(int), typeof(float) }).Invoke(null, new object[] { c.box, pitLen });
                return $"box {c.box} (at {boxD:0.0}) {Get(c.psc, "_state")} {(on ? $"pit {pd:0.0}" : "trk")} lat {(float)Get(c.spline, "lateralOffset"):0.0} " +
                       $"{(float)speedProp.GetValue(c.pvc) * 2.237f:0} mph lane {Get(c.psc, "_lane")}{((bool)Get(c.psc, "_cutting") ? " cutting" : "")}" +
                       $"{((bool)Get(c.psc, "_pullingOut") ? " pulling-out" : "")}{((bool)Get(c.spline, "pitStopHold") ? " hold" : "")} " +
                       $"cap {(float)Get(c.spline, "SpeedLimitMph"):0}";
            }

            float worst = float.PositiveInfinity;
            string worstAt = null;
            var log = new StringBuilder($"[AdjacentBoxStop] {trackId} boxes {boxes[0]},{boxes[1]} gap {trainGap} m side {beside} m");
            var tactical = splineType.GetField("tacticalLateralOffset", BindingFlags.Instance | BindingFlags.NonPublic);
            AIRunLog.Current?.Begin(cars.ConvertAll(c => c.spline));
            int step;
            for (step = 0; step < Mathf.RoundToInt(120f / dt); step++)
            {
                // The racing brain's job out on the track (AIRacingBehaviour, not run here): keep off the car ahead.
                foreach (var c in cars)
                {
                    if ((bool)isOnPit.GetValue(c.spline)) continue;
                    if (beside > 0f) tactical.SetValue(c.spline, (cars.IndexOf(c) == 0 ? -0.5f : 0.5f) * beside);
                    Vector2 me = Local(c), f = Forward(c), side = new Vector2(-f.y, f.x);
                    float cap = float.MaxValue;
                    foreach (var o in cars)
                    {
                        if (o == c) continue;
                        Vector2 rel = Local(o) - me;
                        float g = Vector2.Dot(rel, f);
                        if (g <= 0f || g > 120f || Mathf.Abs(Vector2.Dot(rel, side)) > 2.6f) continue;
                        float room = Mathf.Max(0f, g - 2f * HalfLength - 1f), leadMps = (float)speedProp.GetValue(o.pvc);
                        const float b = 8f, bt = b * 0.4f;
                        cap = Mathf.Min(cap, (-bt + Mathf.Sqrt(bt * bt + 2f * b * room + leadMps * leadMps)) * 2.237f);
                    }
                    aiMax.SetValue(c.spline, cap);
                }
                foreach (var c in cars) inputStep.Invoke(c.input, null);
                foreach (var c in cars) pvcStep.Invoke(c.pvc, null);
                foreach (var c in cars) splineStep.Invoke(c.spline, null);
                foreach (var c in cars) pscStep.Invoke(c.psc, null);
                AIRunLog.Current?.Step();

                bool allDone = true;
                foreach (var c in cars)
                {
                    bool on = (bool)isOnPit.GetValue(c.spline);
                    string state = Get(c.psc, "_state").ToString();
                    if (on) c.wasOnPit = true;
                    if (c.wasOnPit && !on && state == "Racing") c.done = true;
                    // Standing still on pit road when it is not in its box being serviced or waiting there to go.
                    bool inBox = state == "Servicing" || (state == "Leaving" && (bool)Get(c.spline, "pitStopHold"));
                    if (on && !inBox && (float)speedProp.GetValue(c.pvc) < 0.5f) c.stuck += dt; else c.stuck = 0f;
                    c.worstStuck = Mathf.Max(c.worstStuck, c.stuck);
                    allDone &= c.done;
                }

                if ((bool)isOnPit.GetValue(cars[0].spline) || (bool)isOnPit.GetValue(cars[1].spline))
                {
                    float g = Gap(Local(cars[0]), Forward(cars[0]), Local(cars[1]), Forward(cars[1]));
                    if (g < worst) { worst = g; worstAt = $"t{step * dt:0.0} gap {g:0.00} m: [{Describe(cars[0])}] vs [{Describe(cars[1])}]"; }
                    if (step % 25 == 0) log.Append($"\n  t{step * dt,5:0.0} [{Describe(cars[0])}] [{Describe(cars[1])}] gap {g:0.0}");
                }
                if (allDone) break;
            }
            log.Append($"\n  closest: {worstAt}");
            foreach (var c in cars) log.Append($"\n  box {c.box}: longest stood still out of its box {c.worstStuck:0.0} s, {(c.done ? "back on track" : "NOT OUT")}");
            Debug.Log(log.ToString());

            foreach (var c in cars)
            {
                Assert.IsTrue(c.done, $"The car for box {c.box} never got back out on track.\n" + log);
                Assert.Less(c.worstStuck, MaxStuckSeconds, $"The car for box {c.box} stood waiting on pit road.\n" + log);
            }
            Assert.Greater(worst, 0.1f, "The two cars touched: " + worstAt + "\n" + log);
        }
        finally
        {
            foreach (var c in cars)
            {
                if (c.spline != null) Call(c.spline, "OnDisable");
                UnityEngine.Object.DestroyImmediate(c.go);
            }
            UnityEngine.Object.DestroyImmediate(pkg);
            pitLane.GetMethod("Clear").Invoke(null, null);
            Runtime("RaceStart").GetMethod("ResetToDefault").Invoke(null, null);
        }
    }
}
