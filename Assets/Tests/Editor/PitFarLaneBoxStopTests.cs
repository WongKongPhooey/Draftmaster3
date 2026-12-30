using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

// A dynamic car comes down the far lane of a two-lane pit road with cars alongside in the box-side lane, so it cannot
// move across until they have gone by. It has to pull up with room left to steer across to its box, and stop IN it.
//
// Josh, 2026-12-30: under a caution a car was serviced level with its box but on the opposite side of pit road. It only
// began braking for the point it waits at once it was past it (PitStopController.GetToStripEdge), ran on by its braking
// distance, and was let across with too few metres left to get to its box.
public class PitFarLaneBoxStopTests
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    const float HalfWidth = 1f, HalfLength = 2.4f;   // the race cars' VehicleCollision box
    const int Boxes = 40;
    const float MaxOffAcrossM = 1.25f;               // PlayerPitBoxMarker is 4.6 m wide, a car 2 m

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
        => target.GetType().GetMethod(method, All, null, Type.EmptyTypes, null)?.Invoke(target, null);

    class Car
    {
        public GameObject go;
        public Component spline, pvc, input, psc;
    }

    // `box`: 14 is well down pit road, 37 near the entry, where cars are still slowing. The box before it is taken, so the
    // car has to come up the strip's edge to cut in.
    [TestCase("FortWorth", 14)]
    [TestCase("FortWorth", 37)]
    [TestCase("Daytona", 14)]
    [TestCase("Daytona", 37)]
    public void HeldInTheFarLane_StillStopsInItsBox(string trackId, int box)
    {
        var log = new StringBuilder($"[PitFarLane] {trackId}, box {box}");
        int bad = 0;
        // The nearest car behind in the box-side lane, m back, and how many follow it 9 m apart.
        foreach (float back in new[] { 1f, 7.5f })
        foreach (int queue in new[] { 1, 4 })
        {
            log.Append("\n  " + Run(trackId, box, back, queue, float.NaN, out bool ok));
            if (!ok) bad++;
        }
        Debug.Log(log.ToString());
        Assert.AreEqual(0, bad, "Not stopped in its box. " + log);
    }

    // Held out in the far lane, whatever its brain has planned (leaning on a car in the box-side lane), until it is level
    // with its box: it is not serviced there. It gets into its box, then the stop begins - and it can leave afterwards.
    [TestCase("FortWorth")]
    [TestCase("Daytona")]
    public void LevelWithItsBoxInTheFarLane_GetsIntoItBeforeTheStop(string trackId)
    {
        string at = Run(trackId, 14, 7.5f, 1, 0.8f, out bool ok);
        Debug.Log("[PitFarLane] pinned wide, " + trackId + ": " + at);
        Assert.IsTrue(ok, at);
    }

    static string Run(string trackId, int box, float back, int queue, float pinnedTo, out bool ok)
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
            var vehicleInfo = Resources.Load("Vehicles/Cup24");
            float width = (float)Get(track, "PitDrivingWidth"), park = (float)Get(track, "PitBoxLaneCenterLateral");
            Assert.IsTrue(Draftmaster.Sim.PitLanes.TwoLanes(width, park), trackId + "'s pit road is one lane.");

            Car Make(string name, int itsBox, bool dynamic)
            {
                var c = new Car { go = new GameObject(name) };
                cars.Add(c);
                var collision = (Behaviour)c.go.AddComponent(Runtime("VehicleCollision"));
                collision.enabled = false;   // only its size is read
                Set(collision, "halfExtents", new Vector2(HalfWidth, HalfLength));
                c.spline = c.go.AddComponent(splineType);
                Set(c.spline, "track", track);
                Set(c.spline, "vehicleInfo", vehicleInfo);
                Set(c.spline, "spriteFacesUp", false);
                Set(c.spline, "angleOffsetDeg", 180f);
                Set(c.spline, "externalMotionController", dynamic);
                Set(c.spline, "qualifyingPosition", itsBox);
                if (dynamic)
                {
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
                }
                Call(c.spline, "Awake");
                if (dynamic) { Call(c.input, "Awake"); Call(c.input, "OnEnable"); Call(c.pvc, "Start"); }
                Call(c.spline, "OnEnable");
                Call(c.spline, "Start");
                return c;
            }

            var me = Make("FarLaneCar", box, true);
            float pitLen = (float)Get(me.spline, "PitLength");
            var fit = pitLane.GetMethod("FitBoxes").Invoke(null, new object[] { track, pitLen, Boxes });
            pitLane.GetMethod("Configure").Invoke(null, new object[]
                { fit.GetType().GetField("exitGap").GetValue(fit), fit.GetType().GetField("spacing").GetValue(fit), Boxes, park });
            var boxDistance = pitLane.GetMethod("BoxDistance", new[] { typeof(int), typeof(float) });
            float BoxD(int k) => (float)boxDistance.Invoke(null, new object[] { k, pitLen });
            float myBox = BoxD(box);

            var planAt = splineType.GetMethod("PitSpeedPlanAt");
            var heading = Enum.Parse(pscType.GetNestedType("State", BindingFlags.NonPublic), "HeadingToPit");
            // On pit road at `d` m down it, in `lane`, at pit road's own speed there, on its way to its box.
            void Start(Car c, float d, int lane)
            {
                Set(c.spline, "usePitLane", true);
                Set(c.spline, "startDistance", d);
                Set(c.spline, "speed", (float)planAt.Invoke(c.spline, new object[] { d }) / 2.237f);
                Set(c.spline, "lateralOffset", Draftmaster.Sim.PitLanes.Lateral(lane, width, park));
                Call(c.spline, "PlaceAtStartDistance");
                c.psc = c.go.AddComponent(pscType);
                Call(c.psc, "Awake");
                Call(c.psc, "Start");
                Set(c.psc, "forcedPit", false);
                Set(c.psc, "_state", heading);
            }
            float from = Mathf.Max(75f, myBox - 170f);
            Start(me, from, Draftmaster.Sim.PitLanes.FarSide);
            for (int i = 0; i < queue; i++)   // their boxes are all past mine
                Start(Make("BoxLaneCar" + i, 2 * i, true), from - back - 9f * i, Draftmaster.Sim.PitLanes.BoxSide);
            var parked = Make("ParkedNeighbour", box + 1, false);
            splineType.GetMethod("SnapToPitBox").Invoke(parked.spline, new object[] { BoxD(box + 1), park });

            MethodInfo inputStep = inputType.GetMethod("FixedUpdate", All), pvcStep = pvcType.GetMethod("FixedUpdate", All),
                       splineStep = splineType.GetMethod("FixedUpdate", All), pscStep = pscType.GetMethod("FixedUpdate", All);
            var project = splineType.GetMethod("ProjectOntoPit", new[] { typeof(Vector3), typeof(float).MakeByRefType(), typeof(float).MakeByRefType() });
            void Body(Car c, out float d, out float lat)
            {
                var args = new object[] { c.go.transform.position, 0f, 0f };
                project.Invoke(c.spline, args);
                d = (float)args[1];
                lat = (float)args[2];
            }
            float dt = Time.fixedDeltaTime, leftAt = 0f, t = 0f, bodyD = from, heldLat = float.NaN;
            bool stopped = false;
            float far = Draftmaster.Sim.PitLanes.Lateral(Draftmaster.Sim.PitLanes.FarSide, width, park);
            for (int step = 0; step < Mathf.RoundToInt(60f / dt) && !stopped; step++, t += dt)
            {
                foreach (var c in cars) if (c.pvc != null) inputStep.Invoke(c.input, null);
                foreach (var c in cars) if (c.pvc != null) pvcStep.Invoke(c.pvc, null);
                foreach (var c in cars) splineStep.Invoke(c.spline, null);
                foreach (var c in cars) if (c.psc != null) pscStep.Invoke(c.psc, null);
                Body(me, out bodyD, out float lat);
                // Pushed back out into the far lane every step until its brain has it stopped at its box.
                if (!float.IsNaN(pinnedTo) && !(bool)Get(me.spline, "pitStopHold") && Mathf.Abs(lat - far) > pinnedTo)
                {
                    var pit = (Vector2)splineType.GetMethod("PitPointLocal").Invoke(me.spline, new object[] { bodyD });
                    Vector2 off = (Vector2)track.transform.InverseTransformPoint(me.go.transform.position) - pit;
                    Vector3 to = track.transform.TransformPoint(pit + off * ((far + Mathf.Sign(lat - far) * pinnedTo) / lat));
                    me.go.transform.position = new Vector3(to.x, to.y, me.go.transform.position.z);
                    Body(me, out bodyD, out lat);
                }
                if (Mathf.Abs(lat - far) < 1f) leftAt = myBox - bodyD;   // m short of the box, the last it was in the far lane
                if ((bool)Get(me.spline, "pitStopHold") && float.IsNaN(heldLat)) heldLat = lat;
                stopped = Get(me.psc, "_state").ToString() == "Servicing" && (float)Get(me.pvc, "SpeedMps") < 0.05f;
            }
            Body(me, out float endD, out float endLat);
            float across = Mathf.Abs(endLat - park), along = endD - myBox;
            string left = "";
            if (!float.IsNaN(pinnedTo) && stopped)
            {
                Assert.Greater(Mathf.Abs(heldLat - park), 4f, "The car was meant to come to its box still out in the far lane.");
                // ...and off again once it is done.
                float away = 0f;
                for (; away < 40f && bodyD < myBox + 25f; away += dt)
                {
                    foreach (var c in cars) if (c.pvc != null) inputStep.Invoke(c.input, null);
                    foreach (var c in cars) if (c.pvc != null) pvcStep.Invoke(c.pvc, null);
                    foreach (var c in cars) splineStep.Invoke(c.spline, null);
                    foreach (var c in cars) if (c.psc != null) pscStep.Invoke(c.psc, null);
                    Body(me, out bodyD, out _);
                }
                if (bodyD < myBox + 25f) stopped = false;
                left = $"; came to it {Mathf.Abs(heldLat - park):0.0} m out, and {(stopped ? $"was away {away:0.0} s later" : "NEVER LEFT")}";
            }
            ok = stopped && across < MaxOffAcrossM && Mathf.Abs(along) < 1.25f;
            return $"back {back:0.0} queue {queue}: {(stopped ? $"stopped at {t:0.0} s" : "NEVER STOPPED")}, {along:0.00} m along, {across:0.00} m across " +
                   $"its box; left the far lane {leftAt:0.0} m short of it{left}{(ok ? "" : "  OUT OF BOX")}";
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
