using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using UnityEngine;

// "The player still seems to stab the brake briefly too often. Sometimes it can be on a straight when there isn't a car
// particularly close in front" (Josh, 2026-12-08). The Texas race log of 2026-12-07 had ~45 of them a car, full brake for a
// fifth of a second to half a second: a driver's mistake taking 15% off the target speed at a stroke, and the car braking
// in full for being 1 mph over a plan that a lane change or a lost tow had just stepped down.
//
// The field of AutoPlayerFlagSimTests (the player's car on Auto in it), raced for a while from the green with mistakes on.
// Counted: the brake going on on a straight, with no car in the way ahead that a lift would not do for.
public class BrakeStabSimTests
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    const float SettleSeconds = 12f, RaceSeconds = 50f;
    const float StraightSeconds = 1.5f;
    const float StraightRadius = 500f;  // m: no bend tighter than this that soon
    const float InTheWay = 2.5f;        // m across, centre to centre
    const float CloseUp = 8f;           // m, centre to centre: the gap to have stopped closing by
    const float LiftMps2 = 1.5f;        // PlayerVehicleController.coastDecel
    const float StabBrake = 0.2f;

    class Result
    {
        public int onStraight, forNothing, total;   // forNothing: nor any other car or cap behind it (a line about to meet this one, a yellow)
        public float metres;
        public string log;
    }

    [TestCase("FortWorth")]
    [TestCase("WatkinsGlen")]
    public void NobodyStabsTheBrakeOnAClearStraight(string trackId)
    {
        var now = Race(trackId, true, true);
        Debug.Log(now.log);
        TestContext.WriteLine(now.log);
        Assert.AreEqual(0, now.forNothing, "brake stabs on a clear straight" + now.log);
    }

    [Test, Explicit("Comparison only: the same race as before 2026-12-08, braking to the plan (lifts false), and on other rolls (seed 0: no mistakes).")]
    public void Compare([Values("FortWorth", "WatkinsGlen")] string trackId, [Values(0, 1, 2)] int seed, [Values(false, true)] bool lifts, [Values(false, true)] bool mistakesLift)
    {
        TestContext.WriteLine(Race(trackId, lifts, mistakesLift, seed).log);
    }

    static Result Race(string trackId, bool lifts, bool mistakesLift, int seed = 20261208)
    {
        var random = UnityEngine.Random.state;
        var h = new AutoPlayerFlagSimTests { TrackId = trackId };
        var r = new Result();
        var log = new StringBuilder();
        try
        {
            var sim = h.Build(false, 15);
            UnityEngine.Random.InitState(seed);
            foreach (var c in sim.cars)
            {
                Field(c.input, "liftToThePlan").SetValue(c.input, lifts);
                Field(c.racing, "mistakeIsALift").SetValue(c.racing, mistakesLift);
                Field(c.racing, "mistakeProbabilityPerSecond").SetValue(c.racing, seed == 0 ? 0f : 0.06f);   // 0: no mistakes at all
                Field(c.racing, "consistency01").SetValue(c.racing, 0.4f);   // enough of them to see
            }
            h.RunFormation(sim, 6f);
            h.Green(sim);
            h.Run(sim, SettleSeconds, null, null);

            Type splineType = sim.cars[0].spline.GetType(), inputType = sim.cars[0].input.GetType();
            var brake = inputType.GetProperty("LastBrake");
            var train = inputType.GetProperty("LastTrainBinding");
            var commanded = inputType.GetProperty("LastCommandedMps");
            var speed = sim.cars[0].pvc.GetType().GetProperty("SpeedMps");
            var radius = splineType.GetMethod("CurvatureRadiusAhead");
            var cornerBraking = splineType.GetMethod("CornerBrakingMps2");
            var at = splineType.GetProperty("CentreDistanceOnTrack");
            var lateral = splineType.GetProperty("CarLateral");
            var target = splineType.GetProperty("TargetMph");
            var brakeMph = splineType.GetProperty("BrakeMph");
            var cap = splineType.GetProperty("SpeedLimitMph");
            float F(PropertyInfo p, Component c) => (float)p.GetValue(c);

            var on = new bool[sim.cars.Count];
            float dt = Time.fixedDeltaTime;
            for (int s = 0; s < Mathf.RoundToInt(RaceSeconds / dt); s++)
            {
                h.Run(sim, dt, null, null);
                for (int i = 0; i < sim.cars.Count; i++)
                {
                    var c = sim.cars[i];
                    float b = F(brake, c.input), v = F(speed, c.pvc);
                    r.metres += v * dt;
                    bool was = on[i];
                    on[i] = b > (was ? 0.02f : StabBrake);
                    if (!on[i] || was || v < 20f) continue;
                    r.total++;
                    if ((float)cornerBraking.Invoke(c.spline, new object[] { v }) > LiftMps2) continue;
                    if ((float)radius.Invoke(c.spline, new object[] { v * StraightSeconds }) < StraightRadius) continue;
                    float gap = float.MaxValue, needed = 0f;
                    foreach (var o in sim.cars)
                    {
                        if (o == c || Mathf.Abs(F(lateral, o.spline) - F(lateral, c.spline)) > InTheWay) continue;
                        float g = Mathf.Repeat(F(at, o.spline) - F(at, c.spline), sim.lap), closing = v - F(speed, o.pvc);
                        if (g <= 0f || g > sim.lap * 0.5f) continue;
                        gap = Mathf.Min(gap, g);
                        if (closing > 0f) needed = Mathf.Max(needed, closing * closing / (2f * Mathf.Max(0.5f, g - CloseUp)));
                    }
                    if (gap < CloseUp || needed > LiftMps2) continue;
                    r.onStraight++;
                    if (F(cap, c.spline) > v * 2.237f && !(bool)train.GetValue(c.input)) r.forNothing++;
                    log.Append($"\n  {c.name} t{sim.t:0.0} d{F(at, c.spline):0} brake {b:0.00} at {v * 2.237f:0} mph: target {F(target, c.spline):0}, " +
                               $"brake to {Mathf.Min(999f, F(brakeMph, c.spline)):0}, cap {Mathf.Min(999f, F(cap, c.spline)):0}, commanded {F(commanded, c.input) * 2.237f:0}, car ahead {Mathf.Min(999f, gap):0} m, needing {needed:0.0} m/s2");
                }
            }
            log.Append("\n  contacts: " + string.Join(", ", sim.contacts));
        }
        finally
        {
            h.Despawn();
            UnityEngine.Random.state = random;
        }
        r.log = $"\n[BrakeStab] {trackId} {(lifts ? "lifting to the plan" : "braking to the plan")}, mistakes {(mistakesLift ? "lift" : "brake")}: {r.onStraight} on a clear straight ({r.forNothing} for nothing), {r.total} times on the brake in all, " +
                $"{r.metres / 1000f:0.0} km{log}";
        return r;
    }

    static FieldInfo Field(Component c, string name)
    {
        var f = c.GetType().GetField(name, All);
        Assert.IsNotNull(f, $"{c.GetType().Name}.{name} is gone.");
        return f;
    }
}
