using System;
using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

// A dynamic AI car (PlayerVehicleController driven by SplineInputDriver, as the race field is) called in for a stop at
// Watkins Glen has to make pit road on the tarmac. Pit road leaves on the right 30 m past the last corner, a 90-degree
// right: the car has to come through that corner on the inside, slowed for it, and not exit it on the racing line out
// by the left edge and then cut back across the grass to the entry (Josh, 2026-12-10: "all AI cars miss the pit entry
// and have to cut across the grass to make it in").
public class PitEntryRunInSimTests
{
    const System.Reflection.BindingFlags All = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public
                                             | System.Reflection.BindingFlags.NonPublic;
    const float HalfWidth = 1f, HalfLength = 2.4f;   // the race cars' VehicleCollision box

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

    // Most the car's centre may stray past the tarmac's edge on the way in (m): a wheel on the kerb, no more.
    const float MaxOffTarmac = 0.5f;

    [Test]
    public void AnAICarCalledInMakesPitRoadOnTheTarmac_AtWatkinsGlen()
    {
        Runtime("RaceStart").GetMethod("ResetToDefault").Invoke(null, null);   // green
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/TrackPackages/WatkinsGlen.prefab");
        Assert.IsNotNull(prefab, "no WatkinsGlen package");
        var pkg = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        var go = new GameObject("PitEntryRunInCar");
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
                 inputType = Runtime("SplineInputDriver"), pscType = Runtime("PitStopController");
            var spline = go.AddComponent(splineType);
            Set(spline, "track", track);
            Set(spline, "vehicleInfo", vehicleInfo);
            Set(spline, "spriteFacesUp", false);
            Set(spline, "angleOffsetDeg", 180f);
            Set(spline, "externalMotionController", true);
            var pvc = go.AddComponent(pvcType);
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
            Set(pvc, "corneringStiffness", 15f);
            var input = go.AddComponent(inputType);
            Call(spline, "Awake");
            Call(input, "Awake");
            Call(input, "OnEnable");
            Call(pvc, "Start");
            Call(spline, "OnEnable");
            Call(spline, "Start");

            // Down the Boot straight at speed, before Turn 10: through Turn 10, the short straight and the last corner
            // on the way in, as a car racing is.
            float entry = (float)info.GetType().GetProperty("PitEntryDistanceOnLap").GetValue(info);
            float lap = (float)Get(spline, "TrackLength");
            Set(spline, "startDistance", Mathf.Repeat(entry - 600f, lap));
            Set(spline, "speed", 45f);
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
            Call(psc, "Start");
            Set(psc, "forcedPit", false);
            Set(psc, "boxOverride", 20);
            Set(psc, "serviceSeconds", 1f);
            Set(psc, "crewWaitSeconds", 0f);
            Call(psc, "RequestStop");

            // The road: the main centreline, and pit road.
            var main = (IList)trackType.GetMethod("SampleCenterline").Invoke(track, null);
            int n = main.Count;
            var pos = new Vector2[n];
            var tan = new Vector2[n];
            var half = new float[n];
            var dist = new float[n];
            for (int i = 0; i < n; i++)
            {
                var s = main[i];
                var st = s.GetType();
                pos[i] = (Vector2)st.GetField("position").GetValue(s);
                tan[i] = (Vector2)st.GetField("tangent").GetValue(s);
                half[i] = 0.5f * (float)st.GetField("width").GetValue(s);
                dist[i] = (float)st.GetField("distance").GetValue(s);
            }
            float pitHalf = 0.5f * (float)info.GetType().GetField("pitDefaultWidth").GetValue(info);
            if (pitHalf <= 0f) pitHalf = 5f;
            var project = splineType.GetMethod("ProjectOntoPit", new[] { typeof(Vector3), typeof(float).MakeByRefType(),
                                                                         typeof(float).MakeByRefType() });

            // How far the car's centre is past the tarmac: the main road's edge or pit road's, whichever it is nearer.
            // Main road from the samples within reach of the run-in only, so the far side of the lap never counts.
            Vector2 Local(Vector3 w) => track.transform.InverseTransformPoint(w);
            float OffTarmac(out float mainLateral, out float mainDistance)
            {
                Vector2 c = Local(go.transform.position);
                float best = float.PositiveInfinity;
                int bi = -1;
                for (int i = 0; i < n; i++)
                {
                    float along = Mathf.Repeat(dist[i] - (entry - 700f), lap);
                    if (along > 1000f) continue;
                    float d2 = (pos[i] - c).sqrMagnitude;
                    if (d2 < best) { best = d2; bi = i; }
                }
                Vector2 right = new Vector2(tan[bi].y, -tan[bi].x);
                mainLateral = Vector2.Dot(c - pos[bi], right);
                mainDistance = dist[bi];
                float off = Mathf.Abs(mainLateral) - half[bi];
                var args = new object[] { go.transform.position, 0f, 0f };
                if ((bool)project.Invoke(spline, args))
                {
                    float pd = (float)args[1];
                    if (pd > 0.5f && pd < pitLen) off = Mathf.Min(off, Mathf.Abs((float)args[2]) - pitHalf);
                }
                return off;
            }

            var inputStep = inputType.GetMethod("FixedUpdate", All);
            var pvcStep = pvcType.GetMethod("FixedUpdate", All);
            var splineStep = splineType.GetMethod("FixedUpdate", All);
            var pscStep = pscType.GetMethod("FixedUpdate", All);
            var isOnPit = splineType.GetProperty("IsOnPit");
            var speedProp = pvcType.GetProperty("SpeedMps");
            float dt = Time.fixedDeltaTime;
            float worstOff = float.NegativeInfinity, worstAt = 0f, worstLat = 0f;
            float apexLat = float.NaN, apexMph = 0f;
            float lastTurnMid = entry - 30f - 54f;   // the last corner (108 m) ends 30 m before the entry node
            bool madeIt = false;
            var log = new System.Text.StringBuilder();
            float nextLog = Mathf.Repeat(entry - 300f, lap);
            for (int step = 0; step < Mathf.RoundToInt(60f / dt); step++)
            {
                inputStep.Invoke(input, null);
                pvcStep.Invoke(pvc, null);
                splineStep.Invoke(spline, null);
                pscStep.Invoke(psc, null);
                float off = OffTarmac(out float lat, out float d);
                float mph = (float)speedProp.GetValue(pvc) * 2.237f;
                float toEntry = Mathf.Repeat(entry - d, lap);
                if (toEntry > lap * 0.5f) toEntry -= lap;
                if (off > worstOff) { worstOff = off; worstAt = -toEntry; worstLat = lat; }
                if (float.IsNaN(apexLat) && Mathf.Repeat(d - lastTurnMid, lap) < 5f) { apexLat = lat; apexMph = mph; }
                if (toEntry < 320f && Mathf.Abs(Mathf.Repeat(d - nextLog, lap)) < 3f)
                {
                    log.Append($"  {-toEntry:0} m: lat {lat:0.0} (brain {(float)Get(spline, "LateralOnTrack"):0.0}, run-in " +
                               $"{(float)Get(spline, "_pitApproachLateral"):0.0} x {(float)Get(spline, "_pitApproachBlend"):0.00}) " +
                               $"mph {mph:0} (cap {Mathf.Min(999f, (float)Get(spline, "_pitApproachCapMph")):0}, " +
                               $"target {(float)Get(spline, "TargetMph"):0}) onPit {isOnPit.GetValue(spline)}\n");
                    nextLog = Mathf.Repeat(nextLog + 20f, lap);
                }
                if ((bool)isOnPit.GetValue(spline) && (float)Get(spline, "PitProgress01") * pitLen > 120f) { madeIt = true; break; }
            }
            string where = $"worst {worstOff:0.00} m past the tarmac at {worstAt:0} m from the entry node (lateral {worstLat:0.0}); " +
                           $"mid last corner lateral {apexLat:0.0} at {apexMph:0} mph\n{log}";
            Debug.Log("[PitEntryRunIn] " + where);
            Assert.IsTrue(madeIt, "The car never got 120 m down pit road. " + where);
            Assert.Greater(apexLat, 2f, "The car was not on the inside (right) of the last corner. " + where);
            Assert.LessOrEqual(worstOff, MaxOffTarmac, "The car went off the tarmac on the way in. " + where);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(go);
            UnityEngine.Object.DestroyImmediate(pkg);
            pitLane.GetMethod("Clear").Invoke(null, null);
        }
    }
}
