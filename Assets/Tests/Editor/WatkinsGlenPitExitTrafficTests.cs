using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using UnityEngine;

// Cars leaving the pits at Watkins Glen with a line of traffic coming out of Turn 1. Josh, 2026-12-31: "they should stay on
// the right side of the track until they reach turn 2. Otherwise they drive across and collide with cars exiting turn 1".
// The sim has no car-to-car physics: it counts the cars whose bodies overlap.
public class WatkinsGlenPitExitTrafficTests
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    const int Racing = 16, Pitting = 4;
    const float TurnTwo = 925f;

    static FieldInfo Field(object c, string name)
    {
        var f = c.GetType().GetField(name, All);
        Assert.IsNotNull(f, $"{c.GetType().Name}.{name} is gone.");
        return f;
    }

    // holdUntil: TrackInfoV2.pitExitHoldUntil for the run; 0 = straight onto the line, as it was.
    static int Run(float holdUntil, float gapM, int seed, out string report, out float furthestLeft, float pitFrom = 640f)
    {
        var info = Resources.Load("Tracks/WatkinsGlen");
        var hold = Field(info, "pitExitHoldUntil");
        object holdWas = hold.GetValue(info);
        var random = UnityEngine.Random.state;
        var seedField = typeof(AutoPlayerFlagSimTests).GetField("s_seed", All);
        object seedWas = seedField.GetValue(null);
        var h = new AutoPlayerFlagSimTests { TrackId = "WatkinsGlen" };
        var log = new StringBuilder();
        try
        {
            seedField.SetValue(null, seed);
            hold.SetValue(info, holdUntil);
            var sim = h.Build(false, Racing + Pitting - 1, 0);
            h.RunFormation(sim, 0.1f);
            h.Green(sim);
            h.Run(sim, 14f, null, null);   // the start's own rules are over

            var type = sim.cars[0].spline.GetType();
            for (int i = 0; i < sim.cars.Count; i++)
            {
                var c = sim.cars[i];
                bool pit = i >= Racing;
                float mph = pit ? 48f : 130f;
                Field(c.spline, "usePitLane").SetValue(c.spline, pit);
                Field(c.spline, "startDistance").SetValue(c.spline, pit ? pitFrom - 30f * (i - Racing) : 420f - gapM * i);
                Field(c.spline, "speed").SetValue(c.spline, mph / 2.237f);
                Field(c.spline, "lateralOffset").SetValue(c.spline, 0f);
                Field(c.spline, "tacticalLateralOffset").SetValue(c.spline, 0f);
                type.GetMethod("ClearMerge", All).Invoke(c.spline, null);
                c.racing.GetType().GetMethod("TakeLateral").Invoke(c.racing, new object[] { 0f });
                type.GetMethod("PlaceAtStartDistance").Invoke(c.spline, null);
                c.pvc.GetType().GetMethod("SeedPose", new[] { typeof(Vector2), typeof(float), typeof(float) }).Invoke(c.pvc, new object[]
                    { (Vector2)c.spline.transform.position, type.GetProperty("CommandedHeadingDeg").GetValue(c.spline), mph / 2.237f });
            }

            PropertyInfo onPit = type.GetProperty("IsOnPit"), at = type.GetProperty("CentreDistanceOnTrack"),
                         lat = type.GetProperty("CarLateral"), speed = type.GetProperty("CurrentMph");
            var touched = new HashSet<int>();
            var leftmost = new float[Pitting];
            var stepsOut = new int[Pitting];
            float braked = 0f;     // the hardest any car out of Turn 1 had to slow for them, over half a second
            var speeds = new float[Racing, 25];
            for (int i = 0; i < Pitting; i++) leftmost[i] = float.PositiveInfinity;
            float dt = Time.fixedDeltaTime;
            for (int s = 0; s < Mathf.RoundToInt(16f / dt); s++)
            {
                h.Run(sim, dt, null, null);
                for (int i = 0; i < Racing; i++)
                {
                    float v = (float)speed.GetValue(sim.cars[i].spline), d = (float)at.GetValue(sim.cars[i].spline);
                    if (s >= 25 && d > 760f && d < TurnTwo) braked = Mathf.Max(braked, speeds[i, s % 25] - v);
                    speeds[i, s % 25] = v;
                }
                for (int p = 0; p < Pitting; p++)
                {
                    var pc = sim.cars[Racing + p].spline;
                    if ((bool)onPit.GetValue(pc)) continue;
                    float d = (float)at.GetValue(pc), l = (float)lat.GetValue(pc);
                    // Not its first step out: what it reports of itself is still from before the stop.
                    if (stepsOut[p]++ > 2 && d > 740f && d < TurnTwo) leftmost[p] = Mathf.Min(leftmost[p], l);
                    if (s % 50 == 0 && d < 1500f) log.Append($"\n    t{s * dt:0} out of the pits {p}: d{d:0} across {l:0.0} {speed.GetValue(pc):0} mph");
                    for (int i = 0; i < Racing; i++)
                    {
                        Transform a = pc.transform, b = sim.cars[i].spline.transform;
                        Vector2 apart = b.position - a.position, nose = a.right;
                        if (Mathf.Abs(Vector2.Dot(apart, nose)) >= 4.8f || Mathf.Abs(apart.x * nose.y - apart.y * nose.x) >= 2f) continue;
                        if (!touched.Add(p * 100 + i)) continue;
                        log.Append($"\n    t{s * dt:0.0} d{d:0} out of the pits {p} x racing {i}: across {l:0.0} / {lat.GetValue(sim.cars[i].spline):0.0}, " +
                                   $"{speed.GetValue(pc):0} / {speed.GetValue(sim.cars[i].spline):0} mph");
                    }
                }
            }
            report = $"[WGPitExit] hold to {holdUntil:0}, traffic every {gapM:0} m, seed {seed}, from {pitFrom:0}: {touched.Count} touched, a car out of Turn 1 lost {braked:0} mph in half a second, furthest left before Turn 2 " +
                     $"{string.Join(", ", Array.ConvertAll(leftmost, x => x.ToString("0.0")))}{log}";
            Debug.Log(report);
            furthestLeft = Mathf.Min(leftmost);
            return float.IsInfinity(Mathf.Max(leftmost)) ? -1 : touched.Count;
        }
        finally
        {
            h.Despawn();
            hold.SetValue(info, holdWas);
            seedField.SetValue(null, seedWas);
            UnityEngine.Random.state = random;
        }
    }

    [TestCase(18f, 11)]
    [TestCase(30f, 23)]
    public void CarsOutOfThePitsKeepClearOfTheOnesOutOfTurnOne(float gapM, int seed)
    {
        int touched = Run(TurnTwo, gapM, seed, out string report, out float furthestLeft);
        Assert.AreNotEqual(-1, touched, "not all of them left the pits\n" + report);
        Assert.AreEqual(0, touched, report);
        Assert.Greater(furthestLeft, 2.5f, "one came across before Turn 2\n" + report);   // the road is 10 m wide
    }

    [Test, Explicit("Diagnostic: nose to tail traffic, with the cars going straight onto the racing line and without.")]
    public void Compare([Values(0f, TurnTwo)] float holdUntil, [Values(600f, 620f, 660f)] float pitFrom) =>
        Run(holdUntil, 12f, 11, out _, out _, pitFrom);
}
