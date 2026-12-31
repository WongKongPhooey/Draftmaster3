using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using UnityEngine;

// The green at Watkins Glen with the full 44-car field, two-wide off the pace lap, down to and round Turn 1. Josh, 2026-12-30:
// "I tried 2 races and both started with a turn 1 crash causing a big pile up". The sim has no car-to-car physics, so it
// counts what starts a pile-up: bodies overlapping, and cars losing speed in a lump.
public class WatkinsGlenStartSimTests
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    const float BrakesFrom = 480f;      // m round the lap: short of the brakes for Turn 1
    const float TurnOneOver = 800f;     // m round the lap: out of Turn 1 and on the way to the esses
    const float LumpMph = 30f, LumpSeconds = 0.6f;

    class Result
    {
        public int straight, corner;    // pairs of cars touching, before the brakes and from there on
        public int lumps;               // cars that lost LumpMph in LumpSeconds before the brakes
        public int cars;                // cars that touched another at any time
        public int turnOne;             // ...by the end of Turn 1
        public int crawling;            // cars under 25 mph at any time
        public float lastD, leadD, launchSpread;
        public string log = "";
        public override string ToString() => $"{cars} cars in it, {turnOne} of them by the end of Turn 1: {straight} touching down the straight, {corner} from the brakes on, {lumps} slowed in a lump on the straight, " +
                                             $"{crawling} crawling, middle of the field on the throttle after {launchSpread:0.0} s, leader at {leadD:0} m, last {lastD:0} m{log}";
    }

    static Result Start(int seed, bool wave, bool holdsRoad, float seconds = 22f, int cars = 43, int trace = -1, int with = -1, Action<Component, Component> tweak = null, int slot = 40, int pick = 0)
    {
        var random = UnityEngine.Random.state;
        var seedField = typeof(AutoPlayerFlagSimTests).GetField("s_seed", All);
        object seedWas = seedField.GetValue(null);
        var h = new AutoPlayerFlagSimTests { TrackId = "WatkinsGlen" };
        var r = new Result();
        try
        {
            seedField.SetValue(null, seed);
            var sim = h.Build(false, cars, slot);
            var me = sim.cars[sim.playerIndex].racing;
            Field(me, "playerLane").SetValue(me, pick);
            // The qualifying order is by pace, near enough, with a spread the seed deals.
            var deal = new System.Random(seed);
            foreach (var c in sim.cars)
            {
                float pace = 1f - 0.03f * (0.5f * sim.cars.IndexOf(c) / sim.cars.Count + 0.5f * (float)deal.NextDouble());
                c.racing.GetType().GetMethod("SetBasePace").Invoke(c.racing, new object[] { pace });
                Field(c.spline, "roadCourseStaggeredLaunch").SetValue(c.spline, wave);
                Field(c.spline, "holdPlaceCornerSpeed").SetValue(c.spline, holdsRoad);
                if (!holdsRoad) { Field(c.racing, "roadMergeLookSeconds").SetValue(c.racing, 0f); Field(c.racing, "startStepOutGap").SetValue(c.racing, 0f); Field(c.racing, "startSideHoldThroughCorner").SetValue(c.racing, false); }
                Field(c.racing, "alongsideHoldsRoad").SetValue(c.racing, holdsRoad);
            }
            if (tweak != null) foreach (var c in sim.cars) tweak(c.spline, c.racing);
            // The columns where the pace lap leaves them in the game (the race logs: 4.0 m left of the middle, 2.4 m right),
            // not as offsets off a line that hugs the left edge here.
            for (int i = 0; i < sim.cars.Count; i++)
            {
                var c = sim.cars[i];
                var type = c.spline.GetType();
                float line = (float)type.GetMethod("RacingLineLateralAt").Invoke(c.spline, new[] { type.GetProperty("DistanceOnTrack").GetValue(c.spline) });
                float off = (i % 2 == 0 ? -4f : 2.4f) - line;
                Field(c.fc, "_lateral").SetValue(c.fc, off);
                Field(c.spline, "tacticalLateralOffset").SetValue(c.spline, off);
                type.GetMethod("PlaceAtStartDistance").Invoke(c.spline, null);
            }
            h.RunFormation(sim, 0.1f);
            h.Green(sim);
            int n = sim.cars.Count;
            var sd = sim.cars[0].spline.GetType();
            PropertyInfo at = sd.GetProperty("CentreDistanceOnTrack"), lat = sd.GetProperty("CarLateral"), mph = sd.GetProperty("CurrentMph");
            var thr = sim.cars[0].input.GetType().GetProperty("LastThrottle");
            var brk = sim.cars[0].input.GetType().GetProperty("LastBrake");
            var speed = sim.cars[0].pvc.GetType().GetProperty("SpeedMps");
            float dt = Time.fixedDeltaTime;
            int back = Mathf.RoundToInt(LumpSeconds / dt), steps = Mathf.RoundToInt(seconds / dt);
            var was = new float[n][];
            var progress = new float[n]; var last = new float[n]; var went = new float[n];
            bool[] lumped = new bool[n], crawled = new bool[n];
            for (int i = 0; i < n; i++)
            {
                was[i] = new float[steps]; went[i] = -1f;
                last[i] = (float)at.GetValue(sim.cars[i].spline);
                progress[i] = Mathf.Repeat(last[i] + sim.lap * 0.5f, sim.lap) - sim.lap * 0.5f;
            }
            var touching = new HashSet<int>();
            var inTurnOne = new HashSet<int>();
            var log = new StringBuilder();
            var braked = new HashSet<int>();
            for (int s = 0; s < steps; s++)
            {
                h.Run(sim, dt, null, null);
                if (s % 50 == 0 && s <= 300)
                {
                    // How the rows are opening: bumper to bumper down each column.
                    float sum = 0f, sq = 0f; int k = n - 2;
                    for (int i = 0; i < k; i++) { float air = progress[i] - progress[i + 2] - 5f; sum += air; sq += air * air; }
                    log.Append($"\n    rows at {s * dt:0} s: {sum / k:0.0} m apart, give or take {Mathf.Sqrt(Mathf.Max(0f, sq / k - sum / k * (sum / k))):0.0}, {braked.Count} cars on the brakes so far");
                }
                for (int i = 0; i < n; i++)
                {
                    var c = sim.cars[i];
                    float d = (float)at.GetValue(c.spline), v = (float)speed.GetValue(c.pvc) * 2.237f;
                    progress[i] += Mathf.Repeat(d - last[i] + sim.lap * 0.5f, sim.lap) - sim.lap * 0.5f;
                    last[i] = d;
                    was[i][s] = v;
                    if (progress[i] < BrakesFrom && (float)brk.GetValue(c.input) > 0.25f) braked.Add(i);
                    if (went[i] < 0f && (float)thr.GetValue(c.input) > 0.5f) went[i] = s * dt;
                    if (!lumped[i] && progress[i] < BrakesFrom && s >= back && was[i][s - back] - v > LumpMph)
                    { lumped[i] = true; r.lumps++; }
                    if (!crawled[i] && s > 50 && v < 25f) { crawled[i] = true; r.crawling++; log.Append($"\n    t{s * dt:0.0} d{progress[i]:0} {c.name} down to 25 mph, across {(float)lat.GetValue(c.spline):0.0}"); }
                }
                if (trace >= 0 && s % 10 == 0 && progress[trace] > 440f && progress[trace] < 760f)
                    foreach (int i in new[] { trace, with < 0 ? trace + 1 : with })
                    {
                        object G(Component c, string p) => c.GetType().GetProperty(p).GetValue(c);
                        var c = sim.cars[i];
                        var b = new object[] { 0f, 0f };
                        sd.GetMethod("GetLateralBounds").Invoke(c.spline, b);
                        log.Append($"\n   ~t{s * dt:0.0} {c.name} d{progress[i]:0} {was[i][s]:0} mph body {G(c.spline, "CarLateral"):0.0} plan {G(c.spline, "LateralOnTrack"):0.0} line {G(c.spline, "UntacticalLateral"):0.0} " +
                                   $"walls {Field(c.spline, "roadWallLo").GetValue(c.spline):0.0}..{Field(c.spline, "roadWallHi").GetValue(c.spline):0.0} road {b[0]:0.0}..{b[1]:0.0} want {G(c.spline, "DesiredMph"):0} cap {Mathf.Min(999f, (float)G(c.spline, "SpeedLimitMph")):0} thr {thr.GetValue(c.input):0.00} brk {c.input.GetType().GetProperty("LastBrake").GetValue(c.input):0.00} {G(c.spline, "CurrentPhase")}");
                    }
                for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                {
                    if (Mathf.Abs(progress[i] - progress[j]) > 6f) continue;
                    Transform a = sim.cars[i].spline.transform, b = sim.cars[j].spline.transform;
                    Vector2 apart = b.position - a.position, nose = a.right;
                    if (Mathf.Abs(Vector2.Dot(apart, nose)) >= 4.8f || Mathf.Abs(apart.x * nose.y - apart.y * nose.x) >= 2f) continue;
                    if (!touching.Add(i * 100 + j)) continue;
                    if (Mathf.Min(progress[i], progress[j]) < TurnOneOver) { inTurnOne.Add(i); inTurnOne.Add(j); }
                    bool straight = Mathf.Max(progress[i], progress[j]) < BrakesFrom;
                    if (straight) r.straight++; else r.corner++;
                    if (touching.Count <= 14)
                        log.Append($"\n    t{s * dt:0.0} d{progress[i]:0} {sim.cars[i].name} x {sim.cars[j].name}: {progress[j] - progress[i]:0.0} m on, across {(float)lat.GetValue(sim.cars[i].spline):0.0} / {(float)lat.GetValue(sim.cars[j].spline):0.0}, {was[i][s]:0} / {was[j][s]:0} mph");
                }
            }
            var hit = new HashSet<int>();
            foreach (int p in touching) { hit.Add(p / 100); hit.Add(p % 100); }
            r.cars = hit.Count;
            r.turnOne = inTurnOne.Count;
            r.leadD = Mathf.Max(progress); r.lastD = Mathf.Min(progress);
            r.launchSpread = went[n / 2];
            int middle = 0;
            for (int i = 0; i < n; i++) if ((bool)Field(sim.cars[i].racing, "_inStartMiddle").GetValue(sim.cars[i].racing)) middle++;
            int moved = 0;
            var order = new List<int>(); for (int i = 0; i < n; i++) order.Add(i);
            order.Sort((a, b) => progress[b].CompareTo(progress[a]));
            for (int k = 0; k < n; k++) if (Mathf.Abs(order[k] - k) >= 3) moved++;
            log.Append($"\n    {middle} went up the middle, {moved} cars 3 or more places from where they started");
            r.log = log.ToString();
        }
        finally { h.Despawn(); seedField.SetValue(null, seedWas); UnityEngine.Random.state = random; }
        string head = $"[WGStart] seed {seed}, wave {(wave ? "on" : "off")}, holds road {(holdsRoad ? "on" : "off")}: ";
        Debug.Log(head + r);
        TestContext.WriteLine(head + r);
        return r;
    }

    // Both crashes: the field stacking up on the front straight (no launch wave), and the outside column turning in across
    // the inside one at Turn 1. Without the fix 69 to 89 pairs touch and 26 to 28 cars end up at a crawl.
    // pick: the player's, from the green (-1 Defend, 0 Ideal, 1 Attack).
    [TestCase(11, 40, 0)]
    [TestCase(23, 12, 0)]
    [TestCase(23, 12, 1)]
    [TestCase(11, 12, -1)]
    public void TheFieldGetsThroughTurnOneTwoWide(int seed, int slot, int pick)
    {
        var r = Start(seed, true, true, slot: slot, pick: pick);
        // Josh, 2026-12-31: some touching in Turn 1 is normal, "but at most maybe 8" cars.
        Assert.LessOrEqual(r.turnOne, 8, r.ToString());
        // And the odd brush in the esses after it, racing.
        Assert.LessOrEqual(r.cars, 14, r.ToString());
        Assert.LessOrEqual(r.crawling, 3, r.ToString());
        Assert.Greater(r.launchSpread, 0.5f, "the whole field floored it at once");
    }

    [Test, Explicit("Diagnostic: how many go up the middle.")]
    public void Middle([Values(11, 23)] int seed, [Values(0, 40, 70)] int percent) =>
        Start(seed, true, true, slot: 12, tweak: (s, r) => Field(r, "startMiddleChance").SetValue(r, percent / 100f));

    [Test, Explicit("Diagnostic: the start with each half of the fix on and off.")]
    public void Measure([Values(11, 23, 47)] int seed, [Values(false, true)] bool wave, [Values(false, true)] bool holdsRoad) => Start(seed, wave, holdsRoad);

    [Test, Explicit("Diagnostic: how quickly each car goes after the one ahead of it (s, dealt between the two).")]
    public void Reactions([Values(11, 23)] int seed, [Values(0, 1, 2)] int which)
    {
        var react = new[] { new Vector2(0.1f, 0.1f), new Vector2(0.01f, 0.09f), new Vector2(0f, 0.05f) }[which];
        Debug.Log($"[WGStart reactions] {react.x:0.00}..{react.y:0.00}");
        Start(seed, true, true, tweak: (s, r) => Field(s, "roadLaunchReactSeconds").SetValue(s, react));
    }

    [Test, Explicit("Diagnostic: the full following distance as the launch window runs out (before), or grown on the way to Turn 1.")]
    public void Spread([Values(11, 23)] int seed, [Values(0, 5, 6, 7)] int by)
    {
        Debug.Log($"[WGStart spread] full distance by {by} s");
        Start(seed, true, true, tweak: (s, r) => Field(r, "roadStartSpread").SetValue(r, by == 0 ? Vector2.zero : new Vector2(0f, by)));
    }

    [Test, Explicit("Diagnostic: one row, plan against body, into Turn 1.")]
    public void Trace([Values(0, 2, 8)] int car) => Start(11, true, true, 14f, 43, car);

    [Test, Explicit("Diagnostic: two cars of a column, plan against body, into Turn 1.")]
    public void TraceColumn([Values(9, 14, 18, 41)] int car) => Start(11, true, true, 15f, 43, car, car + 2);

    static FieldInfo Field(Component c, string name)
    {
        var f = c.GetType().GetField(name, All);
        Assert.IsNotNull(f, $"{c.GetType().Name}.{name} is gone.");
        return f;
    }
}
