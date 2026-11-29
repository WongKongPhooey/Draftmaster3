using System;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

// A race car retired beside pit road is put in its own pit box (AIRetirement.RetireToBox) and left there for the rest
// of the race. It must be IN the box - the whole car on the grey box strip, square in its box marker - because the
// cars still racing drive pit road past it: running up the strip's edge to their own boxes and pulling out round the
// car in the box ahead, all fitted to cars parked on their marks. Josh, 2026-11-29: a retired car sent back to its box
// was not fully in it, and other cars crashed into it.
public class RetiredCarInBoxTests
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

    // `before`: metres short of the pit entry the car is running when it is retired - on the track at racing speed,
    // so the brain carries a racing lateral, a path yaw and the rest into the move, as a car that stopped there does.
    [TestCase("Daytona", 0, 120f)]
    [TestCase("Daytona", 20, -200f)]   // past the entry: alongside pit road on the front stretch
    [TestCase("Daytona", 39, 60f)]
    [TestCase("FortWorth", 0, 120f)]
    [TestCase("FortWorth", 25, -150f)]
    [TestCase("WatkinsGlen", 0, 120f)]
    [TestCase("WatkinsGlen", 43, 60f)]
    public void RetiredCar_SitsInsideItsBox(string trackId, int box, float before)
    {
        Runtime("RaceStart").GetMethod("ResetToDefault").Invoke(null, null);   // green
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Resources/TrackPackages/{trackId}.prefab");
        Assert.IsNotNull(prefab, $"no {trackId} package");
        var pkg = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        var go = new GameObject("RetiredInBoxCar");
        var pitLane = Runtime("PitLane");
        try
        {
            var trackType = Runtime("TrackBuilder");
            var track = (Component)pkg.GetComponentInChildren(trackType, true);
            var info = trackType.GetField("track").GetValue(track);
            var vehicleInfo = Resources.Load("Vehicles/Cup24");
            Assert.IsNotNull(vehicleInfo);

            var collision = (Behaviour)go.AddComponent(Runtime("VehicleCollision"));
            collision.enabled = false;
            Set(collision, "halfExtents", new Vector2(HalfWidth, HalfLength));

            Type splineType = Runtime("SplineDriver"), pvcType = Runtime("PlayerVehicleController"),
                 inputType = Runtime("SplineInputDriver"), pscType = Runtime("PitStopController"),
                 retireType = Runtime("AIRetirement");
            var spline = go.AddComponent(splineType);
            Set(spline, "track", track);
            Set(spline, "vehicleInfo", vehicleInfo);
            Set(spline, "spriteFacesUp", false);
            Set(spline, "angleOffsetDeg", 180f);
            Set(spline, "externalMotionController", true);
            var pvc = (Behaviour)go.AddComponent(pvcType);
            Set(pvc, "vehicleInfo", vehicleInfo);
            Set(pvc, "track", track);
            Set(pvc, "spriteFacesUp", false);
            Set(pvc, "angleOffsetDeg", 180f);
            Set(pvc, "grassTrails", false);
            Set(pvc, "enableWheelspin", false);
            Set(pvc, "externalInput", true);
            Set(pvc, "damageImpairsHandling", false);
            Set(pvc, "surfaceSpray", false);
            Set(pvc, "impactDebris", false);
            var input = go.AddComponent(inputType);
            Call(spline, "Awake");
            Call(input, "Awake");
            Call(input, "OnEnable");
            Call(pvc, "Start");
            Call(spline, "OnEnable");
            Call(spline, "Start");

            float entry = (float)info.GetType().GetProperty("PitEntryDistanceOnLap").GetValue(info);
            float lap = (float)Get(spline, "TrackLength");
            Set(spline, "startDistance", Mathf.Repeat(entry - before, lap));
            Set(spline, "speed", 40f);
            Call(spline, "PlaceAtStartDistance");

            float pitLen = (float)Get(spline, "PitLength");
            Assert.Greater(pitLen, 0f, "no pit lane");
            var fit = pitLane.GetMethod("FitBoxes").Invoke(null, new object[] { track, pitLen, 44 });
            float exitGap = (float)fit.GetType().GetField("exitGap").GetValue(fit);
            float spacing = (float)fit.GetType().GetField("spacing").GetValue(fit);
            float park = (float)Get(track, "PitBoxLaneCenterLateral");
            pitLane.GetMethod("Configure").Invoke(null, new object[] { exitGap, spacing, 44, park });

            var psc = go.AddComponent(pscType);
            Call(psc, "Awake");
            Set(psc, "boxOverride", box);
            var retire = go.AddComponent(retireType);
            Call(retire, "Awake");

            // A couple of seconds at racing speed, so the brain is mid-lap, not fresh off PlaceAtStartDistance.
            var inputStep = inputType.GetMethod("FixedUpdate", All);
            var pvcStep = pvcType.GetMethod("FixedUpdate", All);
            var splineStep = splineType.GetMethod("FixedUpdate", All);
            for (int step = 0; step < Mathf.RoundToInt(2f / Time.fixedDeltaTime); step++)
            {
                inputStep.Invoke(input, null);
                pvcStep.Invoke(pvc, null);
                splineStep.Invoke(spline, null);
            }

            float boxD = (float)pitLane.GetMethod("BoxDistance", new[] { typeof(int), typeof(float) })
                .Invoke(null, new object[] { box, pitLen });
            retireType.GetMethod("RetireToBox", All).Invoke(retire, new object[] { boxD, false });
            // The pin holds it there from then on.
            var pin = go.GetComponent(Runtime("ParkedCarPin"));
            Assert.IsNotNull(pin, "the retired car is not pinned");
            for (int step = 0; step < 10; step++) { Call(pin, "FixedUpdate"); Call(pin, "LateUpdate"); }

            var pit = trackType.GetMethod("SamplePitCenterline").Invoke(track, null);
            MethodInfo samplePitAt = null;
            foreach (var mi in trackType.GetMethods())
                if (mi.Name == "SamplePitAt" && mi.GetParameters().Length == 2) samplePitAt = mi;
            var s = samplePitAt.Invoke(track, new object[] { boxD, pit });
            var st = s.GetType();
            var along = (Vector2)st.GetField("tangent").GetValue(s);
            var across = (Vector2)st.GetField("normal").GetValue(s);
            var lanePos = (Vector2)st.GetField("position").GetValue(s);
            Vector2 boxCentre = lanePos + across * park;
            float stripInner = (float)Get(track, "PitBoxLaneInnerLateral"), stripOuter = (float)Get(track, "PitBoxLaneOuterLateral");
            float stripLo = Mathf.Min(stripInner, stripOuter), stripHi = Mathf.Max(stripInner, stripOuter);

            Vector2 pos = track.transform.InverseTransformPoint(go.transform.position);
            Vector2 fwd = -(Vector2)track.transform.InverseTransformDirection(go.transform.right);   // angleOffsetDeg 180
            Vector2 rel = pos - boxCentre;
            float alongErr = Vector2.Dot(rel, along), acrossErr = Vector2.Dot(rel, across);
            float angle = Vector2.Angle(along, fwd);
            string where = $"{trackId} box {box}: parked {alongErr:0.00} m along, {acrossErr:0.00} m across its box centre, " +
                           $"{angle:0.0} deg to the lane (strip {stripLo:0.0}..{stripHi:0.0} m across pit road).";
            Debug.Log("[RetiredCarInBox] " + where);

            Vector2 side = new Vector2(-fwd.y, fwd.x);
            for (int a = -1; a <= 1; a += 2)
            for (int b = -1; b <= 1; b += 2)
            {
                Vector2 corner = rel + fwd * HalfLength * a + side * HalfWidth * b;
                Assert.LessOrEqual(Mathf.Abs(Vector2.Dot(corner, along)), MarkerHalfLength, "Hangs out of its box lengthways. " + where);
                Assert.LessOrEqual(Mathf.Abs(Vector2.Dot(corner, across)), MarkerHalfWidth, "Hangs out of its box sideways. " + where);
                float lat = Vector2.Dot(corner + boxCentre - lanePos, across);
                Assert.That(lat, Is.InRange(stripLo, stripHi), "Off the box strip, out on pit road. " + where);
            }
            Assert.Less(angle, 3f, "Not square in its box. " + where);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(go);
            UnityEngine.Object.DestroyImmediate(pkg);
            pitLane.GetMethod("Clear").Invoke(null, null);
        }
    }
}
