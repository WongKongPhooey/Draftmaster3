using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using Draftmaster.Sim;
using NUnit.Framework;
using UnityEngine;

// A road-course race the way Josh drives one: from the grid, a full field at a difficulty, the player on Auto with a pick held
// from the back, for a couple of laps. What it measures is what he sees: the places made, how far the car goes across the
// road to go by somebody, where it brakes against the field, how much the AI cars run into each other, and whether the run
// to Turn 1 is two rigid lines. No car-to-car physics: cars that would hit go through each other, and it is counted.
public class RoadCourseRaceSimTests
{
    const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    const float Long = 4.8f, Wide = 1.9f;
    static FieldInfo F(object o, string n) => o.GetType().GetField(n, All);

    public class Result
    {
        public int from, to, passes, lost, aiPasses, aiHits, playerHits, startPlaces, middle;
        public float swing, brakeLine, brakeAttack, turnOneBrakeSpread;
        public string log = "";
    }

    static Result Race(int seed, int difficulty, int cars, int slot, int pick, float seconds, Action<Component, Component, bool> tweak = null, bool verbose = false, bool history = false)
    {
        var random = UnityEngine.Random.state;
        var seedField = typeof(AutoPlayerFlagSimTests).GetField("s_seed", All);
        object seedWas = seedField.GetValue(null);
        var h = new AutoPlayerFlagSimTests { TrackId = "WatkinsGlen" };
        var r = new Result();
        var log = new StringBuilder();
        try
        {
            seedField.SetValue(null, seed);
            var sim = h.Build(true, cars, slot);
            int n = sim.cars.Count, me = sim.playerIndex;
            var player = sim.cars[me];
            float ease = RaceDifficultyRules.PaceScale(difficulty), aggr = RaceDifficultyRules.AggressionScale(difficulty);
            var deal = new System.Random(seed);
            foreach (var c in sim.cars)
            {
                tweak?.Invoke(c.spline, c.racing, c.player);
                if (c.player) continue;
                // The grid is by pace, near enough.
                float pace = 1f - 0.03f * (0.5f * sim.cars.IndexOf(c) / n + 0.5f * (float)deal.NextDouble());
                c.racing.GetType().GetMethod("SetBasePace").Invoke(c.racing, new object[] { pace });
                F(c.racing, "difficultyPace").SetValue(c.racing, ease);
                F(c.spline, "driverGrip").SetValue(c.spline, ease);
                F(c.spline, "driverPower").SetValue(c.spline, RaceDifficultyRules.PowerScale(difficulty));
                F(c.racing, "yieldToPlayer01").SetValue(c.racing, RaceDifficultyRules.YieldToPlayer(difficulty));
                F(c.racing, "aggression01").SetValue(c.racing, (0.25f + 0.5f * (float)deal.NextDouble()) * aggr);
                c.spline.GetType().GetMethod("PrecomputeSegmentSpeeds", All).Invoke(c.spline, null);
                c.spline.GetType().GetMethod("BuildSpeedProfile", All).Invoke(c.spline, null);
            }
            for (int i = 0; i < n; i++)
            {
                var c = sim.cars[i];
                var type = c.spline.GetType();
                float line0 = (float)type.GetMethod("RacingLineLateralAt").Invoke(c.spline, new[] { type.GetProperty("DistanceOnTrack").GetValue(c.spline) });
                float off = (i % 2 == 0 ? -4f : 2.4f) - line0;
                F(c.fc, "_lateral").SetValue(c.fc, off);
                F(c.spline, "tacticalLateralOffset").SetValue(c.spline, off);
                type.GetMethod("PlaceAtStartDistance").Invoke(c.spline, null);
            }
            h.RunFormation(sim, 0.1f);
            h.Green(sim);
            F(player.racing, "playerLane").SetValue(player.racing, pick);

            var sd = player.spline.GetType();
            PropertyInfo at = sd.GetProperty("CentreDistanceOnTrack"), lat = sd.GetProperty("CarLateral"), mph = sd.GetProperty("CurrentMph"),
                line = sd.GetProperty("UntacticalLateral"), plan = sd.GetProperty("LateralOnTrack"), desired = sd.GetProperty("DesiredMph"), limit = sd.GetProperty("SpeedLimitMph");
            var brk = player.input.GetType().GetProperty("LastBrake");
            var radius = sd.GetMethod("CurvatureRadiusAhead");
            float P(PropertyInfo p, Component c) => (float)p.GetValue(c);
            var progress = new float[n]; var last = new float[n]; var lats = new float[n]; var v = new float[n];
            for (int i = 0; i < n; i++)
            {
                last[i] = P(at, sim.cars[i].spline);
                progress[i] = Mathf.Repeat(last[i] + sim.lap * 0.5f, sim.lap) - sim.lap * 0.5f;
            }
            int[] Order() { var o = new int[n]; for (int i = 0; i < n; i++) o[i] = i; Array.Sort(o, (a, b) => progress[b].CompareTo(progress[a])); return o; }
            int Place(int i) { int p = 1; for (int k = 0; k < n; k++) if (k != i && progress[k] > progress[i]) p++; return p; }
            r.from = Place(me);
            int place = r.from;
            var gridOrder = Order();
            float dt = Time.fixedDeltaTime;
            int steps = Mathf.RoundToInt(seconds / dt);
            var touching = new HashSet<int>();
            var brakesOn = new bool[n]; var brakeFrom = new float[n]; var firstBrake = new float[n];
            var zones = new List<(int zone, bool player, bool attacking, float at, float mph)>();
            var wasAhead = new Dictionary<int, bool>();
            float moveFrom = 0f, moveSwing = 0f; int side = 0; string moveText = "";
            var middleSeen = new HashSet<int>();
            int[] turnOneOrder = null;
            var past = new List<string>[n];
            for (int i = 0; i < n; i++) past[i] = new List<string>();
            for (int s = 0; s < steps; s++)
            {
                h.Run(sim, dt, null, null);
                float t = s * dt;
                if (history && s % 10 == 0)
                    for (int i = 0; i < n; i++)
                    {
                        var c = sim.cars[i];
                        past[i].Add($"t{t:0.0} d{P(at, c.spline):0} {P(mph, c.spline):0}/{P(desired, c.spline):0} mph body {P(lat, c.spline):0.0} plan {P(plan, c.spline):0.0} line {P(line, c.spline):0.0} held {(float)F(c.spline, "placeHeld").GetValue(c.spline):0.0} " +
                                    $"pin {((bool)F(c.racing, "_alongsidePinned").GetValue(c.racing) ? F(c.racing, "_alongsidePinnedToward").GetValue(c.racing) : 0)} brk {brk.GetValue(c.input):0.00} later {(float)F(c.spline, "brakeLater").GetValue(c.spline):0.00} lim {Mathf.Min(999f, P(limit, c.spline)):0} {sd.GetProperty("CurrentPhase").GetValue(c.spline)}");
                        if (past[i].Count > 16) past[i].RemoveAt(0);
                    }
                for (int i = 0; i < n; i++)
                {
                    float d = P(at, sim.cars[i].spline);
                    progress[i] += Mathf.Repeat(d - last[i] + sim.lap * 0.5f, sim.lap) - sim.lap * 0.5f;
                    last[i] = d;
                    lats[i] = P(lat, sim.cars[i].spline);
                    v[i] = P(mph, sim.cars[i].spline);
                }
                var move = (RoadCourseTactics.AttackMove)F(player.racing, "_attack").GetValue(player.racing);
                var target = F(player.racing, "_attackCar").GetValue(player.racing) as Component;
                for (int i = 0; i < n; i++)
                {
                    float b = (float)brk.GetValue(sim.cars[i].input);
                    if (b > 0.3f && !brakesOn[i] && v[i] > 80f)
                    {
                        brakesOn[i] = true;
                        if (firstBrake[i] == 0f && progress[i] > 300f) firstBrake[i] = progress[i];
                        if (t > 25f) zones.Add((Mathf.RoundToInt(last[i] / 200f), i == me, i == me && move.Side != 0, last[i], v[i]));
                    }
                    else if (b < 0.05f && v[i] < 80f || b <= 0f && brakesOn[i] && v[i] > 100f) brakesOn[i] = false;
                    // Out of the two columns on the run down to Turn 1.
                    if (t > 1f && progress[i] < 440f && lats[i] > -2.4f && lats[i] < 0.9f) middleSeen.Add(i);
                }
                if (turnOneOrder == null && progress[gridOrder[0]] > 900f)
                {
                    turnOneOrder = Order();
                    for (int k = 0; k < n; k++) if (Math.Abs(Array.IndexOf(gridOrder, turnOneOrder[k]) - k) >= 2) r.startPlaces++;
                }

                for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                {
                    float gap = Mathf.Repeat(progress[j] - progress[i] + sim.lap * 0.5f, sim.lap) - sim.lap * 0.5f;
                    int key = i * 100 + j;
                    if (Mathf.Abs(gap) > 12f) { touching.Remove(key); if (i != me && j != me) { bool a = gap > 0f; if (wasAhead.TryGetValue(key, out bool w) && w != a) r.aiPasses++; wasAhead[key] = a; } continue; }
                    if (Mathf.Abs(gap) >= Long) continue;
                    Transform ta = sim.cars[i].spline.transform, tb = sim.cars[j].spline.transform;
                    Vector2 apart = tb.position - ta.position, nose = ta.right;
                    float lng = Mathf.Abs(Vector2.Dot(apart, nose)), wide = Mathf.Abs(apart.x * nose.y - apart.y * nose.x);
                    if (lng >= Long || wide >= Wide) { if (wide > Wide + 0.6f || lng > Long + 0.6f) touching.Remove(key); continue; }
                    if (!touching.Add(key)) continue;
                    bool mine = i == me || j == me;
                    if (mine) r.playerHits++; else r.aiHits++;
                    bool sidebyside = lng < Long - 0.5f;
                    log.Append($"\n  {(mine ? "MINE" : "HIT")} t{t:0.0} d{last[i]:0} {sim.cars[i].name} x {sim.cars[j].name} {(sidebyside ? "side" : "nose")} {gap:0.0} on, across {lats[i]:0.0} / {lats[j]:0.0}, {v[i]:0} / {v[j]:0} mph");
                    if (history && !mine) foreach (int k in new[] { i, j }) foreach (var line1 in past[k]) log.Append($"\n      {sim.cars[k].name} {line1}");
                }

                if (move.Side != 0 && side == 0) { moveFrom = lats[me]; moveSwing = 0f; moveText = $"t{t:0.0} d{last[me]:0} {v[me]:0} mph from P{place}"; }
                if (move.Side != 0 && target != null)
                {
                    float away = (lats[me] - P(lat, target)) * move.Side;
                    float up = Mathf.Repeat(P(at, target) - last[me] + sim.lap * 0.5f, sim.lap) - sim.lap * 0.5f;
                    if (Mathf.Abs(up) < 6f) moveSwing = Mathf.Max(moveSwing, away);
                }
                if (move.Side == 0 && side != 0)
                {
                    r.swing = Mathf.Max(r.swing, moveSwing);
                    log.Append($"\n  MOVE {moveText} side {side}: up to {moveSwing:0.0} m from it, went {Mathf.Abs(lats[me] - moveFrom):0.0} m across, over at t{t:0.0} d{last[me]:0} {v[me]:0} mph P{Place(me)}");
                }
                side = move.Side;
                if (verbose && s % 10 == 0 && move.Side != 0 && target != null)
                    log.Append($"\n    ~t{t:0.0} d{last[me]:0} {v[me]:0}/{P(mph, target):0} mph want {P(desired, player.spline):0} cap {Mathf.Min(999f, (float)player.racing.GetType().GetProperty("AttackCapMph").GetValue(player.racing)):0} brk {brk.GetValue(player.input):0.00}/{brk.GetValue(target.GetComponent(player.input.GetType())):0.00} gap {Mathf.Repeat(P(at, target) - last[me] + sim.lap * 0.5f, sim.lap) - sim.lap * 0.5f:0.0} me {lats[me]:0.0} plan {P(plan, player.spline):0.0} line {P(line, player.spline):0.0} them {P(lat, target):0.0} taken {F(player.racing, "_attackTheirs").GetValue(player.racing):0.0} by {(F(player.racing, "_attackCapCar").GetValue(player.racing) as Component)?.name}");
                int now = Place(me);
                if (now < place) { r.passes += place - now; log.Append($"\n  PASS t{t:0.0} d{last[me]:0} P{now} {v[me]:0} mph"); }
                if (now > place) { r.lost += now - place; log.Append($"\n  LOST t{t:0.0} d{last[me]:0} P{now} {v[me]:0} mph"); }
                place = now;
            }
            r.to = place;
            r.middle = middleSeen.Count;
            // Turn 1's braking points, one car against another.
            float sum = 0f, sq = 0f; int k1 = 0;
            for (int i = 0; i < n; i++) if (firstBrake[i] > 0f && firstBrake[i] < 700f) { sum += firstBrake[i]; sq += firstBrake[i] * firstBrake[i]; k1++; }
            r.turnOneBrakeSpread = k1 > 1 ? Mathf.Sqrt(Mathf.Max(0f, sq / k1 - sum / k1 * (sum / k1))) : 0f;
            // The player's braking points against the field's at the same corner: + = later.
            float On(bool attacking)
            {
                float total = 0f; int count = 0;
                foreach (var z in zones)
                {
                    if (!z.player || z.attacking != attacking) continue;
                    float field = 0f; int fn = 0;
                    foreach (var o in zones) if (!o.player && Mathf.Abs(o.at - z.at) < 90f) { field += o.at; fn++; }
                    if (fn >= 3) { total += z.at - field / fn; count++; }
                }
                return count > 0 ? total / count : 0f;
            }
            r.brakeLine = On(false); r.brakeAttack = On(true);
        }
        finally { h.Despawn(); seedField.SetValue(null, seedWas); UnityEngine.Random.state = random; }
        r.log = $"[RoadRace] seed {seed}, {difficulty}%, {cars + 1} cars, pick {pick}, {seconds:0} s: P{r.from} -> P{r.to} ({r.passes} passes, {r.lost} lost), player hits {r.playerHits}, widest beside the car it attacks {r.swing:0.0} m, " +
                $"brakes {r.brakeLine:+0;-0} m against the field on the line, {r.brakeAttack:+0;-0} m attacking; AI: {r.aiHits} hits, {r.aiPasses} passes; start: {r.middle} used the middle, {r.startPlaces} moved 2+ places by Turn 1's exit, braking points +/-{r.turnOneBrakeSpread:0} m{log}";
        Debug.Log(r.log);
        return r;
    }

    // Josh, 2026-12-31: "At 75% difficulty, I failed to make a Single Pass", "a lot more contact between the AI". From 19th on
    // Attack it makes 13 to 16 places in this; before, with the field behaving itself, none.
    [Test]
    public void AttackWorksThroughAnEasierField()
    {
        var r = Race(3, 75, 21, 18, RoadCourseTactics.Attack, 75f);
        Assert.GreaterOrEqual(r.from - r.to, 5, r.log);
        Assert.LessOrEqual(r.aiHits, 8, r.log);
    }

    [Test, Explicit("Diagnostic: the race Josh drove - 75%, Attack from the back.")]
    public void Measure([Values(1, 2, 3)] int seed, [Values(50, 75, 100)] int difficulty) => Race(seed, difficulty, 21, 18, RoadCourseTactics.Attack, 110f);

    [Test, Explicit("Diagnostic: how much the AI run into each other: 0 without the room they give each other, 1 one braking point for all, 2 as it is.")]
    public void Contact([Values(1, 2, 3)] int seed, [Values(0, 1, 2)] int v) =>
        Race(seed, 75, 21, 18, RoadCourseTactics.Attack, 75f, (s, a, player) =>
        {
            if (v == 0) F(a, "roomForAll").SetValue(a, false);
            if (v == 1) { F(a, "aiBrakeLater").SetValue(a, Vector2.one); F(a, "aiBrakeLaterEasy").SetValue(a, Vector2.one); }
        });

    [Test, Explicit("Diagnostic: the three seconds before each AI contact, both cars.")]
    public void ContactTrace([Values(1, 2)] int seed) => Race(seed, 75, 21, 18, RoadCourseTactics.Attack, 60f, history: true);

    [Test, Explicit("Diagnostic: the same, every move traced.")]
    public void Trace([Values(1, 2, 3)] int seed, [Values(50, 75, 100)] int difficulty) => Race(seed, difficulty, 21, 18, RoadCourseTactics.Attack, 80f, verbose: true);
}
