using System;
using System.Reflection;
using System.Text;
using Draftmaster.Sim;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

// A car leaving its pit box with another stopped close in front lights up its rear tyres and slides the tail round until it
// points out past it (Draftmaster.Sim.PitSpinOut, PitStopController.exitWheelspin).
//
// Josh, 2027-01-01: cars still getting caught in the pit lane because the car in front is pitting too.
public class PitSpinOutTests
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    const float HalfWidth = 1f, HalfLength = 2.4f;   // the race cars' VehicleCollision box
    static readonly PitSpinOut.Body Car = new PitSpinOut.Body(HalfWidth, HalfLength, 1.3f);

    // ---- the rules ----

    [Test]
    public void StraightOut_RunsIntoTheCarAhead_AndTurnedFarEnough_DoesNot()
    {
        Assert.Less(PitSpinOut.Clearance(7.8f, 0f, HalfWidth, Car, 0f, 5f, 0.4f), 0f);
        Assert.Greater(PitSpinOut.Clearance(7.8f, 0f, HalfWidth, Car, 0f, 45f, 0.4f), 0.3f);
    }

    [Test]
    public void TheCloserTheCarAhead_TheFurtherItTurns()
    {
        float far = PitSpinOut.AngleToClear(10f, 0f, HalfWidth, Car, 0f, 0.4f, 0.4f, 10f, 60f);
        float near = PitSpinOut.AngleToClear(7.5f, 0f, HalfWidth, Car, 0f, 0.4f, 0.4f, 10f, 60f);
        Assert.Greater(far, 0f);
        Assert.Greater(near, far);
    }

    [Test]
    public void BumperToBumper_ThereIsNoGettingRound()
        => Assert.AreEqual(-1f, PitSpinOut.AngleToClear(5f, 0f, HalfWidth, Car, 0f, 0.4f, 0.4f, 10f, 60f));

    [Test]
    public void TheTurn_SlowsInTimeToStopAtItsAngle()
    {
        float left = 45f, rate = 0f;
        for (int i = 0; i < 200 && left > 0.5f; i++) { rate = PitSpinOut.YawRateDeg(left, 130f, 300f); left -= rate * 0.02f; }
        Assert.Less(left, 2f);
        Assert.Less(rate, 40f);
        Assert.AreEqual(0f, PitSpinOut.YawRateDeg(0f, 130f, 300f));
    }

    // Josh, 2027-01-02: cars crawled out of the box and only sped up once fully straightened up.
    [Test]
    public void PointingOut_ItNeedNotCrawl_AndTheStraighterItGetsTheFasterItMayGo()
    {
        float last = 0f;
        for (float deg = 60f; deg >= 2f; deg -= 2f)
        {
            float v = PitSpinOut.StraightenSpeedMps(deg, 6f, 0.6f, 8f);
            Assert.GreaterOrEqual(v, last);
            Assert.Greater(v * 2.237f, 25f);
            // ...and what it asks for on the way round is what it was given.
            float bend = Mathf.Sin(deg * Mathf.Deg2Rad) * Mathf.Pow(Mathf.Cos(deg * Mathf.Deg2Rad), 2f) / PitSpinOut.AimM(6f, 0.6f, v);
            Assert.LessOrEqual(v * v * bend, 8.01f);
            last = v;
        }
    }

    [Test]
    public void DrivingOutPastACarAhead_IsClearOnlyWithTheAngleForIt()
    {
        Assert.Less(PitSpinOut.DriveOutClearance(7.8f, 0f, HalfWidth, Car, 10f, 5f, 3f, 6f, 6f, 0.6f), 0f);
        Assert.Greater(PitSpinOut.DriveOutClearance(7.8f, 0f, HalfWidth, Car, 45f, 5f, 3f, 6f, 6f, 0.6f), 0.3f);
    }

    // ---- the car ----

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

    static void Call(object target, string method) => target.GetType().GetMethod(method, All, null, Type.EmptyTypes, null)?.Invoke(target, null);

    static float Gap(Vector2 pa, Vector2 fa, Vector2 pb, Vector2 fb)
    {
        var axes = new[] { fa, new Vector2(-fa.y, fa.x), fb, new Vector2(-fb.y, fb.x) };
        float best = float.NegativeInfinity;
        foreach (var ax in axes)
        {
            float ra = HalfLength * Mathf.Abs(Vector2.Dot(fa, ax)) + HalfWidth * Mathf.Abs(Vector2.Dot(new Vector2(-fa.y, fa.x), ax));
            float rb = HalfLength * Mathf.Abs(Vector2.Dot(fb, ax)) + HalfWidth * Mathf.Abs(Vector2.Dot(new Vector2(-fb.y, fb.x), ax));
            best = Mathf.Max(best, Mathf.Abs(Vector2.Dot(pb - pa, ax)) - ra - rb);
        }
        return best;
    }

    struct Result { public float outIn, closest, steepest, spun, tailPastPaving, wideOfLane, mphTurned, mphOut; public string trace; }

    // The car in `box` leaves with one stopped `noseToTail` m in front of it (and `outTowardsLane` m out of line), which stays there.
    static Result Leave(Component track, float noseToTail, float outTowardsLane, bool wheelspin, bool onceStood = false, int box = 20)
    {
        Type splineType = Runtime("SplineDriver"), pvcType = Runtime("PlayerVehicleController"),
             inputType = Runtime("SplineInputDriver"), pscType = Runtime("PitStopController"), pitLane = Runtime("PitLane");
        var vehicleInfo = Resources.Load("Vehicles/Cup24");
        GameObject go = new GameObject("PitSpinOutCar"), other = new GameObject("PitSpinOutCarAhead");
        Component spline = null, otherSpline = null;
        try
        {
            Component MakeSpline(GameObject g, bool dynamic)
            {
                var collision = (Behaviour)g.AddComponent(Runtime("VehicleCollision"));
                collision.enabled = false;   // only its size is read; contact is measured, not simulated
                Set(collision, "halfExtents", new Vector2(HalfWidth, HalfLength));
                var s = g.AddComponent(splineType);
                Set(s, "track", track);
                Set(s, "vehicleInfo", vehicleInfo);
                Set(s, "spriteFacesUp", false);
                Set(s, "angleOffsetDeg", 180f);
                Set(s, "externalMotionController", dynamic);
                return s;
            }
            otherSpline = MakeSpline(other, false);
            Call(otherSpline, "Awake"); Call(otherSpline, "OnEnable"); Call(otherSpline, "Start");

            spline = MakeSpline(go, true);
            var pvc = go.AddComponent(pvcType);
            Set(pvc, "vehicleInfo", vehicleInfo);
            Set(pvc, "track", track);
            Set(pvc, "spriteFacesUp", false);
            Set(pvc, "angleOffsetDeg", 180f);
            foreach (var off in new[] { "grassTrails", "enableWheelspin", "damageImpairsHandling", "surfaceSpray", "impactDebris" }) Set(pvc, off, false);
            Set(pvc, "externalInput", true);
            Set(pvc, "corneringStiffness", 15f);
            var input = go.AddComponent(inputType);
            Call(spline, "Awake"); Call(input, "Awake"); Call(input, "OnEnable"); Call(pvc, "Start"); Call(spline, "OnEnable"); Call(spline, "Start");

            float pitLen = (float)Get(spline, "PitLength");
            var fit = pitLane.GetMethod("FitBoxes").Invoke(null, new object[] { track, pitLen, 38 });
            float park = (float)Get(track, "PitBoxLaneCenterLateral");
            pitLane.GetMethod("Configure").Invoke(null, new object[] { fit.GetType().GetField("exitGap").GetValue(fit),
                                                                       fit.GetType().GetField("spacing").GetValue(fit), 38, park });
            float boxD = (float)pitLane.GetMethod("BoxDistance", new[] { typeof(int), typeof(float) }).Invoke(null, new object[] { box, pitLen });
            var snap = splineType.GetMethod("SnapToPitBox");
            snap.Invoke(otherSpline, new object[] { boxD + 2f * HalfLength + noseToTail, park - Mathf.Sign(park) * outTowardsLane });
            snap.Invoke(spline, new object[] { boxD, park });

            var psc = go.AddComponent(pscType);
            Set(psc, "boxOverride", box);
            Set(psc, "forcedPit", false);
            Set(psc, "tyreStops", false);
            Set(psc, "exitWheelspin", wheelspin && !onceStood);
            Call(psc, "Awake"); Call(psc, "Start");

            MethodInfo Step(Type t) => t.GetMethod("FixedUpdate", All);
            MethodInfo inputStep = Step(inputType), pvcStep = Step(pvcType), splineStep = Step(splineType), pscStep = Step(pscType);
            void StepAll() { inputStep.Invoke(input, null); pvcStep.Invoke(pvc, null); splineStep.Invoke(spline, null); pscStep.Invoke(psc, null); }
            StepAll();   // seeded in its box
            Call(psc, "PullOutOfBox");

            var project = splineType.GetMethod("ProjectOntoPit", new[] { typeof(Vector3), typeof(float).MakeByRefType(),
                                                                         typeof(float).MakeByRefType(), typeof(Vector2).MakeByRefType() });
            var paved = track.GetType().GetMethod("PitBoxSidePavedEdge");
            Vector2 Local(Vector3 w) => track.transform.InverseTransformPoint(w);
            Vector2 Fwd(GameObject g) => -(Vector2)track.transform.InverseTransformDirection(g.transform.right);   // angleOffsetDeg 180
            var r = new Result { outIn = -1f, closest = float.PositiveInfinity, tailPastPaving = float.NegativeInfinity, wideOfLane = float.NegativeInfinity };
            var trace = new StringBuilder();
            float dt = Time.fixedDeltaTime;
            for (int i = 0; i < Mathf.RoundToInt(15f / dt); i++)
            {
                StepAll();
                // Turned out on grip and now stood behind the car: from here it has the throttle.
                if (onceStood && (float)Get(psc, "_stoodInExit") > 0.3f) Set(psc, "exitWheelspin", wheelspin);
                var args = new object[] { go.transform.position, 0f, 0f, Vector2.zero };
                project.Invoke(spline, args);
                float d = (float)args[1], lat = (float)args[2];
                Vector2 tan = (Vector2)args[3], f = Fwd(go), side = new Vector2(tan.y, -tan.x) * Mathf.Sign(park);
                float angle = Vector2.Angle(tan, f);
                r.closest = Mathf.Min(r.closest, Gap(Local(go.transform.position), f, Local(other.transform.position), Fwd(other)));
                r.steepest = Mathf.Max(r.steepest, angle);
                float mph = (float)Get(pvc, "SpeedMps") * 2.237f;
                if (angle >= 10f) r.mphTurned = Mathf.Max(r.mphTurned, mph);   // still pointing out of its lane
                r.mphOut = mph;
                if ((float)Get(pvc, "pitSpin") > 0f) r.spun += dt;
                float reach = Mathf.Abs(lat) + HalfLength * Mathf.Abs(Vector2.Dot(f, side)) + HalfWidth * Mathf.Abs(Vector2.Dot(f, tan));
                r.tailPastPaving = Mathf.Max(r.tailPastPaving, reach - (float)paved.Invoke(track, new object[] { d, pitLen }));
                int lane = (int)Get(psc, "_lane");   // -1 in the box, and again once it is off pit road (the last boxes): no lane to be wide of
                if (lane >= 0)
                {
                    float outLat = (float)pscType.GetMethod("LaneLat", All).Invoke(psc, new object[] { lane });
                    r.wideOfLane = Mathf.Max(r.wideOfLane, (outLat - lat) * Mathf.Sign(park));
                }
                if (i % 10 == 0) trace.Append($"\n    t{i * dt:0.0} d{d - boxD:0.0} lat {lat:0.0} {angle:0} deg {(float)Get(pvc, "SpeedMps"):0.0} m/s spin {Get(pvc, "pitSpin")}");
                // Out: past the other car, in its lane and pointing down it.
                if (d > boxD + 4f * HalfLength + Mathf.Max(noseToTail, 5.2f) + 2f && !(bool)Get(psc, "_pullingOut") && angle < 8f) { r.outIn = i * dt; break; }
            }
            r.trace = trace.ToString();
            return r;
        }
        finally
        {
            if (spline != null) Call(spline, "OnDisable");
            if (otherSpline != null) Call(otherSpline, "OnDisable");
            UnityEngine.Object.DestroyImmediate(go);
            UnityEngine.Object.DestroyImmediate(other);
            pitLane.GetMethod("Clear").Invoke(null, null);
        }
    }

    [TestCase("WatkinsGlen")]
    [TestCase("Daytona")]
    [TestCase("FortWorth")]
    public void WithACarStoppedCloseInFront_ItSpinsItsTailRoundAndGetsOut(string trackId)
    {
        Runtime("RaceStart").GetMethod("ResetToDefault").Invoke(null, null);   // green
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/TrackPackages/" + trackId + ".prefab");
        Assert.IsNotNull(prefab, "no " + trackId + " package");
        var pkg = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        try
        {
            var track = (Component)pkg.GetComponentInChildren(Runtime("TrackBuilder"), true);
            var log = new StringBuilder("[PitSpinOut] " + trackId);
            var failed = new StringBuilder();
            // Nose to tail (m): on its mark in the next box is 5.2 on a 10 m ladder. How far out of line towards the lane.
            foreach (var c in new[] { (5.2f, 0f), (4f, 0f), (3f, 0f), (2.5f, 0f), (4f, 0.5f) })
            {
                Result off = Leave(track, c.Item1, c.Item2, false), on = Leave(track, c.Item1, c.Item2, true);
                string Say(Result r) => $"out in {r.outIn:0.0} s, closest {r.closest:0.00} m, steepest {r.steepest:0} deg, spun {r.spun:0.0} s, tail past the paving {r.tailPastPaving:0.0} m, wide of its lane {r.wideOfLane:0.0} m, {r.mphTurned:0} mph still turned out, {r.mphOut:0} mph once out";
                log.Append($"\n  {c.Item1:0.0} m in front, {c.Item2:0.0} m out: on grip {Say(off)}\n      wheelspin {Say(on)}");
                if (on.outIn < 0f || on.outIn > 7f || on.closest < 0.05f || on.spun <= 0f || on.steepest > 70f || on.tailPastPaving > 0f || on.wideOfLane > 0.7f || on.mphTurned < 18f || on.mphOut < 25f)
                    failed.Append($"\n  {c.Item1:0.0} m, {c.Item2:0.0} out: {Say(on)}{on.trace}");
            }
            // The next box down empty - the car in the one after, and nobody near: steered out on grip, and on the throttle from
            // the curve's steepest point.
            // And from the last boxes, where the strip of paving ends just past them: one with a car on its mark in the very last,
            // and the very last with the other car behind it.
            foreach (var c in new[] { (15.2f, 20), (60f, 20), (5.2f, 1), (-25f, 0) })
            {
                float ahead = c.Item1;
                Result r = Leave(track, ahead, 0f, true, box: c.Item2);
                string say = $"out in {r.outIn:0.0} s, closest {r.closest:0.00} m, steepest {r.steepest:0} deg, tail past the paving {r.tailPastPaving:0.0} m, wide of its lane {r.wideOfLane:0.0} m, {r.mphTurned:0} mph still turned out, {r.mphOut:0} mph once out";
                log.Append($"\n  box {c.Item2}, {ahead:0.0} m in front: {say}");
                if (r.outIn < 0f || r.closest < 0.05f || r.tailPastPaving > 0f || r.wideOfLane > 0.7f || r.spun > 0f != (c.Item2 == 1) || r.mphOut < 25f)
                    failed.Append($"\n  box {c.Item2}, {ahead:0.0} m in front: {say}{r.trace}");
            }
            // Already part-way out on grip and stood there behind it: round from where it is. It may be pointing out far enough by
            // then to drive out as it stands, with no more turning to do - it has to be out sooner, not to have spun.
            Result stood = Leave(track, 3f, 0f, true, onceStood: true), waited = Leave(track, 3f, 0f, false);
            log.Append($"\n  stood part-way out: out in {stood.outIn:0.0} s (left there {waited.outIn:0.0}), closest {stood.closest:0.00} m, spun {stood.spun:0.0} s, steepest {stood.steepest:0} deg");
            if (stood.outIn < 0f || stood.closest < 0.05f || (waited.outIn > 0f && stood.outIn > waited.outIn))
                failed.Append("\n  stood part-way out" + stood.trace);
            Debug.Log(log.ToString());
            System.IO.File.WriteAllText("Temp/pit_spin_out_" + trackId + ".txt", log + "\n" + failed);
            Assert.AreEqual("", failed.ToString(), log.ToString());
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(pkg);
            Runtime("RaceStart").GetMethod("ResetToDefault").Invoke(null, null);
        }
    }
}
