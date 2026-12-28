using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using UnityEngine;

// What two (and more) cars weigh in a crash, with no play mode: the real VehicleCollision and PlayerVehicleController on a
// strip of nothing, run nose to tail into each other.
//
// Phone, 2026-12-28: in a pile-up Bell jumped from 38 to 58 m/s when Herbst ran into the back of them, and Herbst "shot
// backwards into the field behind". The hit was worked out from the speed each car was measured at in its own pass, so one of
// the pair was always a step behind: while the front car was jammed against a third, the same hit was paid out again on the
// next step. The queue below failed on that; the pair alone never did.
public class CarHitMomentumSimTests
{
    readonly List<GameObject> _made = new List<GameObject>();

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

    [TearDown]
    public void Despawn()
    {
        foreach (var go in _made) if (go != null) UnityEngine.Object.DestroyImmediate(go);
        _made.Clear();
    }

    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    // Cars nose to tail along +X, the first one at the back. Returns each car's speed down the road, step by step.
    // lastFirst: the order Unity happens to run them in.
    float[][] Run(float[] speeds, float airBetween, bool lastFirst, int steps, float runUp = 3f)
    {
        var pvcType = Runtime("PlayerVehicleController");
        var hitType = Runtime("VehicleCollision");
        var vehicleInfo = Resources.Load("Vehicles/Cup24");
        Assert.IsNotNull(vehicleInfo, "No Cup24 VehicleInfo.");
        int n = speeds.Length;
        var pvc = new Component[n];
        var hit = new Component[n];
        const float length = 5f;
        for (int i = 0; i < n; i++)
        {
            var go = new GameObject("HitCar" + i);
            _made.Add(go);
            go.AddComponent<Rigidbody2D>();
            pvc[i] = go.AddComponent(pvcType);
            foreach (var kv in new (string, object)[] { ("vehicleInfo", vehicleInfo), ("spriteFacesUp", false), ("angleOffsetDeg", 0f),
                         ("grassTrails", false), ("enableWheelspin", false), ("externalInput", true), ("damageImpairsHandling", false),
                         ("surfaceSpray", false), ("impactDebris", false) })
                pvcType.GetField(kv.Item1, Any).SetValue(pvc[i], kv.Item2);
            hit[i] = go.AddComponent(hitType);
            // The striker 3 m further back: every car is up to speed and measured before anything touches.
            float x = 5000f + i * (length + airBetween) - (i == 0 ? runUp : 0f);
            pvcType.GetMethod("SeedPose").Invoke(pvc[i], new object[] { new Vector2(x, 5000f), 0f, speeds[i] });
            hitType.GetMethod("Awake", Any).Invoke(hit[i], null);
            // Speeds are what is being weighed here: nobody is turned round by the hit (Draftmaster.Sim.CrashTurn).
            hitType.GetField("_turnedAt", Any).SetValue(hit[i], 1e9f);
        }
        var pvcStep = pvcType.GetMethod("FixedUpdate", Any);
        var hitStep = hitType.GetMethod("FixedUpdate", Any);
        var paid = hitType.GetField("_impulsePairsStep", Any);
        var measured = hitType.GetField("_measuredStep", Any);
        var setInput = pvcType.GetMethod("SetInput");
        var speed = pvcType.GetProperty("SpeedMps");
        var travel = pvcType.GetProperty("TravelAngleDeg");
        var log = new float[steps][];
        for (int s = 0; s < steps; s++)
        {
            // The clock stands still outside play mode: a new step all the same.
            paid.SetValue(null, -1f);
            for (int i = 0; i < n; i++) measured.SetValue(hit[i], -1f);
            for (int i = 0; i < n; i++) { setInput.Invoke(pvc[i], new object[] { 0f, 0f, 0f }); pvcStep.Invoke(pvc[i], null); }
            Physics2D.SyncTransforms();
            for (int k = 0; k < n; k++)
            {
                hitStep.Invoke(hit[lastFirst ? n - 1 - k : k], null);
                Physics2D.SyncTransforms();
            }
            log[s] = new float[n];
            for (int i = 0; i < n; i++)
                log[s][i] = (float)speed.GetValue(pvc[i]) * Mathf.Cos((float)travel.GetValue(pvc[i]) * Mathf.Deg2Rad);
        }
        return log;
    }

    static string Report(float[][] log)
    {
        var sb = new StringBuilder();
        for (int s = 0; s < log.Length; s++)
        {
            sb.Append("\n  step ").Append(s).Append(':');
            foreach (var v in log[s]) sb.Append(v.ToString(" 0.0"));
        }
        return sb.ToString();
    }

    // From run-ups a few centimetres apart: how deep the two are into each other on the step they first touch is luck.
    [Test]
    public void TwoCarsOfTheSameWeightMeetInTheMiddle([Values(false, true)] bool lastFirst)
    {
        var sb = new StringBuilder($"[CarHit] 65 into 38 m/s, last first {lastFirst}; speeds once they are apart:");
        float fastest = 0f, slowest = 99f;
        for (int k = 0; k < 9; k++)
        {
            float runUp = 3f + 0.06f * k;
            var log = Run(new[] { 65f, 38f }, 0.3f, lastFirst, 20, runUp);
            Despawn();
            float front = 0f, back = 99f;
            foreach (var step in log) { front = Mathf.Max(front, step[1]); back = Mathf.Min(back, step[0]); }
            fastest = Mathf.Max(fastest, front);
            slowest = Mathf.Min(slowest, back);
            sb.Append($"\n  run-up {runUp:0.00} m: {back:0.0} and {front:0.0}");
            Assert.Greater(front, 47f, "The car in front was not shoved at all. " + sb);
        }
        Debug.Log(sb);
        // 51.5 each, and the little spring in the bodywork (vehicleRestitution 0.1) either side of it.
        Assert.LessOrEqual(fastest, 51.5f + 2.5f, "The car in front was shoved harder than the hit was worth. " + sb);
        Assert.GreaterOrEqual(slowest, 51.5f - 4f, "The car behind was thrown back off it. " + sb);
    }

    // The accordion: into the back of a queue. Nobody comes out of it faster than the car that hit it, or slower than the
    // queue was going.
    [Test]
    public void AQueueRunIntoFromBehindThrowsNobodyBack([Values(false, true)] bool lastFirst)
    {
        var log = Run(new[] { 60f, 30f, 30f, 30f, 30f }, 0.15f, lastFirst, 35);
        string report = $"[CarHit] 60 into a queue of four at 30 m/s, last first {lastFirst}:{Report(log)}";
        Debug.Log(report);
        float before = 60f + 4f * 30f;
        for (int s = 0; s < log.Length; s++)
        {
            float sum = 0f;
            foreach (var v in log[s])
            {
                sum += v;
                Assert.GreaterOrEqual(v, 30f - 4f, "A car was thrown back out of the queue. " + report);
                // The first two share it, 45 each, before it goes on up the queue.
                if (v != log[s][0]) Assert.LessOrEqual(v, 45f + 2.5f, "Shoved harder than the hit was worth. " + report);
            }
            Assert.LessOrEqual(sum, before + 1f, "The crash made speed out of nothing. " + report);
        }
    }
}
