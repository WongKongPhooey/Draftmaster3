using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

// After the chequer the whole field comes in to park at once (PitStopController.ParkNow, as the cool-down lap's end
// does): a train of dynamic cars (PlayerVehicleController driven by SplineInputDriver, as the race field is) runs down
// Watkins Glen's pit road, each to its own box, the boxes next to each other and handed out in no particular order.
// Nobody may touch anybody - not on the way down, not cutting in past a neighbour, and not once parked and settled -
// and every car ends up inside its own box.
//
// Josh, 2026-11-29: after the race lots of cars didn't park neatly in their boxes and crashed in the pit lane.
public class PostRacePitParkSimTests
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    const float HalfWidth = 1f, HalfLength = 2.4f;               // the race cars' VehicleCollision box
    const float MarkerHalfWidth = 2.3f, MarkerHalfLength = 4.25f; // PlayerPitBoxMarker 4.6 x 8.5 m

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
    }

    [Test]
    public void FieldParkingAfterTheRace_EveryCarInItsOwnBox_NobodyTouches()
        // Neighbouring boxes, in the order the cars happen to come home in.
        => Run("WatkinsGlen", new[] { 20, 22, 18, 21, 25, 19, 23, 17, 24, 16 }, 44, 14f);

    // The whole field, as a real race brings it in: every box on pit road taken, handed out in finishing order
    // that has nothing to do with the grid, on each of the finished tracks.
    [TestCase("WatkinsGlen")]
    [TestCase("Daytona")]
    [TestCase("FortWorth")]
    public void FullFieldParkingAfterTheRace_NobodyTouches(string trackId)
    {
        const int field = 38;
        var boxes = new int[field];
        for (int i = 0; i < field; i++) boxes[i] = i;
        var rng = new System.Random(trackId.Length * 7919 + 17);
        for (int i = field - 1; i > 0; i--) { int j = rng.Next(i + 1); (boxes[i], boxes[j]) = (boxes[j], boxes[i]); }
        Run(trackId, boxes, field, 12f);
    }

    // `boxes[i]`: car i's box, car 0 leading the train in; `boxCount` boxes laid out on pit road; `trainGap` m
    // between cars on the run to the pit entry.
    static void Run(string trackId, int[] boxes, int boxCount, float trainGap)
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
                var c = new Car { go = new GameObject("PostRacePark" + i), box = boxes[i] };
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
                c.psc.GetType().GetMethod("ParkNow").Invoke(c.psc, null);
            }

            var pit = trackType.GetMethod("SamplePitCenterline").Invoke(track, null);
            MethodInfo samplePitAt = null;
            foreach (var mi in trackType.GetMethods())
                if (mi.Name == "SamplePitAt" && mi.GetParameters().Length == 2) samplePitAt = mi;
            var boxDistance = pitLane.GetMethod("BoxDistance", new[] { typeof(int), typeof(float) });
            void BoxFrame(int idx, out Vector2 centre, out Vector2 along, out Vector2 across)
            {
                float d = (float)boxDistance.Invoke(null, new object[] { idx, pitLen });
                var s = samplePitAt.Invoke(track, new object[] { d, pit });
                var st = s.GetType();
                along = (Vector2)st.GetField("tangent").GetValue(s);
                across = (Vector2)st.GetField("normal").GetValue(s);
                centre = (Vector2)st.GetField("position").GetValue(s) + across * park;
            }

            var inputStep = inputType.GetMethod("FixedUpdate", All);
            var pvcStep = pvcType.GetMethod("FixedUpdate", All);
            var splineStep = splineType.GetMethod("FixedUpdate", All);
            var pscStep = pscType.GetMethod("FixedUpdate", All);
            var isOnPit = splineType.GetProperty("IsOnPit");
            var speedProp = pvcType.GetProperty("SpeedMps");
            float dt = Time.fixedDeltaTime;
            Vector2 Local(Car c) => track.transform.InverseTransformPoint(c.go.transform.position);
            Vector2 Forward(Car c) => -(Vector2)track.transform.InverseTransformDirection(c.go.transform.right);   // angleOffsetDeg 180
            string Describe(Car c)
            {
                bool on = (bool)isOnPit.GetValue(c.spline);
                float pd = on ? (float)Get(c.spline, "PitProgress01") * pitLen : -1f;
                return $"box {c.box} {Get(c.psc, "_state")} {(on ? $"pit {pd:0.0}" : "trk")} lat {(float)Get(c.spline, "lateralOffset"):0.0} " +
                       $"{(float)speedProp.GetValue(c.pvc) * 2.237f:0} mph lane {Get(c.psc, "_lane")}{((bool)Get(c.psc, "_cutting") ? " cutting" : "")} " +
                       $"cap {(float)Get(c.spline, "SpeedLimitMph"):0}" + (on ? " body " + BodyToBox(c) : "");
            }
            // Where the car's body is against its own box: along, across (m) and its angle to the lane (deg).
            string BodyToBox(Car c)
            {
                BoxFrame(c.box, out Vector2 bc, out Vector2 ba, out Vector2 bn);
                Vector2 rel = Local(c) - bc, f = Forward(c);
                return $"{Vector2.Dot(rel, ba):0.0}/{Vector2.Dot(rel, bn):0.0} {Vector2.SignedAngle(ba, f):0}d";
            }
            var history = new List<string>[cars.Count];
            for (int i = 0; i < cars.Count; i++) history[i] = new List<string>();

            float worst = float.PositiveInfinity;
            string worstAt = null;
            int worstI = -1, worstJ = -1, worstStep = 0;
            var log = new StringBuilder("[PostRacePark] " + trackId + ", " + cars.Count + " cars");
            float settledFor = 0f;
            int step;
            var aiMax = splineType.GetField("aiMaxSpeedMph", All);
            for (step = 0; step < Mathf.RoundToInt((150f + cars.Count * 2f) / dt); step++)
            {
                // Out on the track the racing brain (AIRacingBehaviour, not run here) keeps each car off the one ahead:
                // stood in for by a follow cap, so the train arrives at the pit entry as a field of cars, not stacked
                // on top of each other by cars that slowed for the entry with nothing behind them answering it.
                foreach (var c in cars)
                {
                    if ((bool)isOnPit.GetValue(c.spline)) continue;
                    Vector2 me = Local(c), f = Forward(c), side = new Vector2(-f.y, f.x);
                    float cap = float.MaxValue;
                    foreach (var o in cars)
                    {
                        if (o == c) continue;
                        Vector2 rel = Local(o) - me;
                        float g = Vector2.Dot(rel, f);
                        if (g <= 0f || g > 120f || Mathf.Abs(Vector2.Dot(rel, side)) > 2.6f) continue;
                        float room = Mathf.Max(0f, g - 8f), leadMps = (float)speedProp.GetValue(o.pvc);
                        const float b = 8f, bt = b * 0.4f;
                        cap = Mathf.Min(cap, (-bt + Mathf.Sqrt(bt * bt + 2f * b * room + leadMps * leadMps)) * 2.237f);
                    }
                    aiMax.SetValue(c.spline, cap);
                }
                foreach (var c in cars) inputStep.Invoke(c.input, null);
                foreach (var c in cars) pvcStep.Invoke(c.pvc, null);
                foreach (var c in cars) splineStep.Invoke(c.spline, null);
                foreach (var c in cars) pscStep.Invoke(c.psc, null);

                for (int i = 0; i < cars.Count; i++)
                for (int j = i + 1; j < cars.Count; j++)
                {
                    if (!(bool)isOnPit.GetValue(cars[i].spline) && !(bool)isOnPit.GetValue(cars[j].spline)) continue;
                    float g = Gap(Local(cars[i]), Forward(cars[i]), Local(cars[j]), Forward(cars[j]));
                    if (g < worst)
                    {
                        worst = g;
                        worstI = i; worstJ = j; worstStep = step;
                        worstAt = $"t{step * dt:0.0} gap {g:0.00} m: [{Describe(cars[i])}] vs [{Describe(cars[j])}]";
                    }
                }
                if (step % 5 == 0)
                    for (int i = 0; i < cars.Count; i++) history[i].Add($"t{step * dt:0.0} {Describe(cars[i])}");
                if (step % 100 == 0)
                {
                    log.Append($"\n  t{step * dt,5:0.0}");
                    foreach (var c in cars) log.Append($"\n    {Describe(c)}");
                }

                bool allParked = true;
                foreach (var c in cars)
                    if (Get(c.psc, "_state").ToString() != "Parked" || !(bool)Get(c.spline, "parkedHold")) { allParked = false; break; }
                settledFor = allParked ? settledFor + dt : 0f;
                if (settledFor > 6f) break;   // parked, and given time to settle onto its mark
            }
            log.Append($"\n  closest: {worstAt}");

            var where = new StringBuilder();
            bool allIn = true;
            foreach (var c in cars)
            {
                BoxFrame(c.box, out Vector2 boxCentre, out Vector2 boxAlong, out Vector2 boxAcross);
                Vector2 rel = Local(c) - boxCentre, fwd = Forward(c), side = new Vector2(-fwd.y, fwd.x);
                bool inside = true;
                for (int a = -1; a <= 1; a += 2)
                for (int b = -1; b <= 1; b += 2)
                {
                    Vector2 corner = rel + fwd * HalfLength * a + side * HalfWidth * b;
                    if (Mathf.Abs(Vector2.Dot(corner, boxAlong)) > MarkerHalfLength || Mathf.Abs(Vector2.Dot(corner, boxAcross)) > MarkerHalfWidth)
                        inside = false;
                }
                allIn &= inside;
                where.Append($"\n    box {c.box}: {Get(c.psc, "_state")}, {Vector2.Dot(rel, boxAlong):0.00} m along, {Vector2.Dot(rel, boxAcross):0.00} m across, " +
                             $"{Vector2.Angle(boxAlong, fwd):0} deg{(inside ? "" : "  OUT OF BOX")}");
            }
            log.Append("\n  final:" + where);
            Debug.Log(log.ToString());

            Assert.Greater(settledFor, 6f, "Not every car parked in its box.\n" + log);
            Assert.IsTrue(allIn, "A car parked hanging out of its box." + where);
            var lead = new StringBuilder();
            if (worstI >= 0)
                foreach (int k in new[] { worstI, worstJ })
                {
                    lead.Append($"\n  run-up, box {cars[k].box}:");
                    int to = worstStep / 5, from = Mathf.Max(0, to - 60);
                    for (int h = from; h <= to && h < history[k].Count; h++) lead.Append("\n    " + history[k][h]);
                }
            Assert.Greater(worst, 0.1f, "Two cars touched on pit road: " + worstAt + lead + where);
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
