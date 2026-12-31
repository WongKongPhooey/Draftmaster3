using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using Draftmaster.Sim;
using NUnit.Framework;
using UnityEngine;

// The road-course picks driven, at Watkins Glen, by the player's car on Auto in a small field (the harness of
// AutoPlayerFlagSimTests: the live dynamic cars, stepped by hand). Josh, 2026-12-30: Attack sat a reasonable gap behind the
// car in front all lap and could not get by even at 50% difficulty, and both side picks left the ideal line down the
// straights. No physics contacts: a touch is the two 5 x 2.5 m bodies overlapping.
public class RoadCourseAttackSimTests
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    const float CarLength = 5f, CarWidth = 2.5f;
    // Seconds on the Ideal before the pick goes in. Nothing in the sim is random, so another start is another settle.
    static float SettleSeconds(int start) => 6f + 5f * start;

    class Result
    {
        public int from, to;              // the player's place (1 = first) as the pick goes on, and at the end
        public int passes, lost;          // places gained and lost on the way
        public float widestBeside, besideSum; public int besideN;   // m centre to centre from the car it is going by, on a straight
        public int touches;               // bodies overlapping, the player's car with another
        public float touchSeconds;
        public float closest = 999f;      // nearest bumper to bumper (m) behind a car in our line, on a straight
        public float behindSeconds, tuckedSeconds;   // on a straight within 40 m of a car ahead; of it, within 4 m of its bumper or alongside
        public float metres, widest;      // widest: m the body ran outside the road edge
        public float wideSeconds, wear, lapSeconds;
        public float offLineStraight;     // the most the plan left the ideal on a straight away from any braking zone
        public float entryShort;          // Defend: the most (m) the body was short of its inside line at turn-in
        public int entries;               // ...over this many braking zones
        public int deep;                  // braking zones gone into too deep
        public string log;
    }

    // The start as before 2026-12-30: the sides let go at Turn 1's brakes, nobody waiting to launch. A bit each.
    static void OldStart(AutoPlayerFlagSimTests.Sim sim, int which)
    {
        foreach (var c in sim.cars)
        {
            if ((which & 1) != 0) F(c.racing, "startSideHoldThroughCorner").SetValue(c.racing, false);
            if ((which & 2) != 0) F(c.racing, "alongsideHoldsRoad").SetValue(c.racing, false);
            if ((which & 4) != 0) F(c.racing, "startStepOutGap").SetValue(c.racing, 0f);
            if ((which & 8) != 0) F(c.spline, "holdPlaceCornerSpeed").SetValue(c.spline, false);
            if ((which & 16) != 0)
            {
                F(c.spline, "roadCourseStaggeredLaunch").SetValue(c.spline, false);
                F(c.racing, "roadStartSpread").SetValue(c.racing, Vector2.zero);
            }
        }
    }

    static Result Race(int pick, int cars, int difficulty, float seconds, bool trace = false, int start = 1, float mistakes = 0f, float deepScale = 1f, float deepSeconds = 0f, int oldStart = 0, bool moves = false)
    {
        var random = UnityEngine.Random.state;
        var h = new AutoPlayerFlagSimTests { TrackId = "WatkinsGlen" };
        var r = new Result();
        var log = new StringBuilder();
        try
        {
            var sim = h.Build(true, cars, cars);   // the player last
            UnityEngine.Random.InitState(start);
            var player = sim.cars[sim.playerIndex];
            float ease = (float)Rules("RaceDifficultyRules", "PaceScale", difficulty);
            if (oldStart < 32) OldStart(sim, oldStart);
            foreach (var c in sim.cars)
            {
                if (c.player) { F(c.racing, "mistakeProbabilityPerSecond").SetValue(c.racing, mistakes); continue; }
                F(c.racing, "difficultyPace").SetValue(c.racing, ease);
                F(c.spline, "driverGrip").SetValue(c.spline, ease);
                F(c.racing, "aggression01").SetValue(c.racing, 0.5f * (float)Rules("RaceDifficultyRules", "AggressionScale", difficulty));
                M(c.spline, "PrecomputeSegmentSpeeds").Invoke(c.spline, null);
                M(c.spline, "BuildSpeedProfile").Invoke(c.spline, null);
            }
            F(player.racing, "playerLane").SetValue(player.racing, 0);
            F(player.racing, "deepChanceScale").SetValue(player.racing, deepScale);
            if (deepSeconds > 0f) F(player.racing, "deepBrakeSeconds").SetValue(player.racing, new Vector2(deepSeconds, deepSeconds));
            h.RunFormation(sim, 6f);
            h.Green(sim);
            h.Run(sim, cars > 0 ? SettleSeconds(start) : 1f, null, null);

            var sd = player.spline.GetType();
            PropertyInfo at = sd.GetProperty("CentreDistanceOnTrack"), lat = sd.GetProperty("CarLateral"), plan = sd.GetProperty("LateralOnTrack"),
                line = sd.GetProperty("UntacticalLateral"), mph = sd.GetProperty("CurrentMph");
            var radius = sd.GetMethod("CurvatureRadiusAhead");
            var bounds = sd.GetMethod("GetLateralBounds");
            var throttle = player.input.GetType().GetProperty("LastThrottle");
            float P(PropertyInfo p, Component c) => (float)p.GetValue(c);

            int n = sim.cars.Count, me = sim.playerIndex;
            var progress = new float[n];
            var last = new float[n];
            float from = P(at, player.spline);
            for (int i = 0; i < n; i++)
            {
                last[i] = P(at, sim.cars[i].spline);
                progress[i] = Mathf.Repeat(last[i] - from + 200f, sim.lap) - 200f;
            }
            int Place() { int p = 1; for (int i = 0; i < n; i++) if (i != me && progress[i] > progress[me]) p++; return p; }
            r.from = Place();
            for (int i = 0; i < n; i++) log.Append($"\n  GRID {sim.cars[i].name} {progress[i]:0} m at {P(lat, sim.cars[i].spline):0.0}, {P(mph, sim.cars[i].spline):0} mph");
            int place = r.from;
            F(player.racing, "playerLane").SetValue(player.racing, pick);
            if (oldStart >= 32) OldStart(sim, oldStart);   // started the new way, the new code off from here on
            float dt = Time.fixedDeltaTime;
            bool touching = false, wasShut = false, wasDeep = false;
            float wideNow = 0f;
            var sdDistance = sd.GetProperty("DistanceOnTrack");
            float lapFrom = progress[me], lapStart = 0f;
            int steps = Mathf.RoundToInt(seconds / dt);
            for (int s = 0; s < steps; s++)
            {
                h.Run(sim, dt, null, null);
                for (int i = 0; i < n; i++)
                {
                    float d = P(at, sim.cars[i].spline);
                    float moved = Mathf.Repeat(d - last[i] + sim.lap * 0.5f, sim.lap) - sim.lap * 0.5f;
                    progress[i] += moved;
                    last[i] = d;
                }
                float v = P(mph, player.spline) / 2.237f, myLat = P(lat, player.spline);
                r.metres += v * dt;
                if (r.lapSeconds == 0f && progress[me] - lapFrom >= sim.lap) r.lapSeconds = (s + 1) * dt - lapStart;
                bool straight = (float)radius.Invoke(player.spline, new object[] { 20f }) > 400f && v > 40f;
                var args = new object[] { 0f, 0f };
                bounds.Invoke(player.spline, args);
                float edge = 1.4f - CarWidth * 0.5f;   // the bounds stand 1.4 m in from the edge of the road
                float over = Mathf.Max((float)args[0] - edge - myLat, myLat - (float)args[1] - edge);
                r.widest = Mathf.Max(r.widest, over);
                if (over > 0.3f) r.wideSeconds += dt;

                // Where the pick has it against the ideal line: on it away from the braking zones, inside it into them.
                var corners = (RoadCourseTactics.Corner[])F(player.racing, "_corners").GetValue(player.racing);
                float here = (float)sdDistance.GetValue(player.spline), ideal = P(line, player.spline);
                if (corners != null && s * dt > 2f)
                {
                    float away = RoadCourseTactics.DefendWeight(here, v * (RoadCourseTactics.DefendLeadSeconds + 0.6f), corners, sim.lap, out _);
                    if (away <= 0f && straight) r.offLineStraight = Mathf.Max(r.offLineStraight, Mathf.Abs(P(plan, player.spline) - ideal));
                    float full = RoadCourseTactics.DefendWeight(here, 1f, corners, sim.lap, out int inside);
                    RoadCourseTactics.ToBraking(here, corners, sim.lap, RoadCourseTactics.AttackTurnInMetres, out bool turnedIn);
                    bool shut = full >= 1f && turnedIn;
                    if (pick < 0 && shut && !wasShut)
                    {
                        float want = RoadCourseTactics.DefendLateral(inside, (float)args[0], (float)args[1]);
                        r.entries++;
                        float shortBy = (want - myLat) * inside;
                        if (shortBy > r.entryShort) r.entryShort = shortBy;
                        log.Append($"\n  TURN-IN d{here:0} at {v * 2.237f:0} mph: lat {myLat:0.0} ideal {ideal:0.0} inside line {want:0.0}");
                    }
                    wasShut = shut;
                }
                bool deepNow = (bool)player.racing.GetType().GetProperty("RunningDeep").GetValue(player.racing);
                if (deepNow && !wasDeep) { r.deep++; log.Append($"\n  DEEP t{s * dt:0.0} d{here:0} at {v * 2.237f:0} mph"); }
                wasDeep = deepNow;
                if (over > 0.5f && over > wideNow) wideNow = over;
                else if (over < 0.2f && wideNow > 0f) { log.Append($"\n  WIDE by {wideNow:0.0} m, back on at d{here:0}"); wideNow = 0f; }

                float ahead = 999f, across = 0f; string who = "-", hit = ""; bool touch = false;
                for (int i = 0; i < n; i++)
                {
                    if (i == me) continue;
                    float g = progress[i] - progress[me];
                    float gap = Mathf.Repeat(g + sim.lap * 0.5f, sim.lap) - sim.lap * 0.5f;
                    float side = P(lat, sim.cars[i].spline) - myLat;
                    if (Mathf.Abs(gap) < CarLength && Mathf.Abs(side) < CarWidth) { touch = true; hit = $"{sim.cars[i].name} gap {gap:0.0} side {side:0.0}"; }
                    if (gap > 0f && gap < ahead) { ahead = gap; across = side; who = sim.cars[i].name; }
                }
                var target = F(player.racing, "_attackCar").GetValue(player.racing) as Component;
                var move = (RoadCourseTactics.AttackMove)F(player.racing, "_attack").GetValue(player.racing);
                if (straight && move.Side != 0 && target != null)
                {
                    float by = Mathf.Abs(P(lat, target) - myLat), up = Mathf.Repeat(P(at, target) - last[me] + sim.lap * 0.5f, sim.lap) - sim.lap * 0.5f;
                    if (Mathf.Abs(up) < CarLength) { r.widestBeside = Mathf.Max(r.widestBeside, by); r.besideSum += by; r.besideN++; }
                    if (moves && s % 10 == 0)
                        log.Append($"\n  MOVE t{s * dt:0.0} d{last[me]:0} {v * 2.237f:0} mph gap {up:0.0} at {P(mph, target):0} mph side {move.Side}: me {myLat:0.0} plan {P(plan, player.spline):0.0} line {P(line, player.spline):0.0}, " +
                                   $"them {P(lat, target):0.0} plan {P(plan, target):0.0} taken as {F(player.racing, "_attackTheirs").GetValue(player.racing):0.0}, road {(float)args[0]:0.0}..{(float)args[1]:0.0}, thr {P(throttle, player.input):0.00}");
                }
                if (touch) r.touchSeconds += dt;
                if (touch && !touching) { r.touches++; log.Append($"\n  TOUCH t{s * dt:0.0} d{last[me]:0} {hit} at {v * 2.237f:0} mph"); }
                touching = touch;
                if (straight && ahead < 40f)
                {
                    r.behindSeconds += dt;
                    if (ahead < CarLength + 4f) r.tuckedSeconds += dt;
                    if (Mathf.Abs(across) < CarWidth) r.closest = Mathf.Min(r.closest, ahead - CarLength);
                }
                int now = Place();
                if (now < place) { r.passes += place - now; log.Append($"\n  PASS t{s * dt:0.0} d{last[me]:0} to P{now} at {v * 2.237f:0} mph{(straight ? " on a straight" : "")}"); }
                if (now > place) { r.lost += now - place; log.Append($"\n  LOST t{s * dt:0.0} d{last[me]:0} to P{now} at {v * 2.237f:0} mph"); }
                place = now;
                if (trace && s % 10 == 0)
                    log.Append($"\n  t{s * dt:0.0} d{last[me]:0} {v * 2.237f:0} mph thr {P(throttle, player.input):0.00} lat {myLat:0.0} plan {P(plan, player.spline):0.0} line {P(line, player.spline):0.0} " +
                               $"[{(float)args[0]:0.0}..{(float)args[1]:0.0}] ahead {who} {ahead:0.0} side {across:0.0} {(straight ? "S" : "")}" + State(player.racing));
            }
            r.to = Place();
            var tyres = player.pvc.GetComponent("TireModel");
            if (tyres != null) r.wear = (float)tyres.GetType().GetProperty("FrontWear").GetValue(tyres);
        }
        finally { h.Despawn(); UnityEngine.Random.state = random; }
        r.log = $"\n[RoadCourseAttack] pick {pick}, {cars} cars at {difficulty}%, start {start}, {seconds:0} s: P{r.from} -> P{r.to} ({r.passes} passes, {r.lost} lost), closest {r.closest:0.0} m off a bumper, " +
                $"{r.tuckedSeconds:0.0} of {r.behindSeconds:0.0} s close up on straights, {r.touches} touches ({r.touchSeconds:0.0} s), beside it {r.besideSum / Mathf.Max(1, r.besideN):0.0} m off, {r.widestBeside:0.0} at most, {r.metres / 1000f:0.0} km, first lap {r.lapSeconds:0.00} s, " +
                $"widest {r.widest:0.0} m over ({r.wideSeconds:0.0} s), front wear {r.wear:0.0000}, off line on straights {r.offLineStraight:0.00} m, {r.entries} entries short by {r.entryShort:0.0} m, {r.deep} deep{log}";
        return r;
    }

    static string State(Component racing)
    {
        object G(string n) => racing.GetType().GetProperty(n).GetValue(racing);
        return $" side {G("AttackSide")} cap {Mathf.Min(999f, (float)G("AttackCapMph")):0} od {G("Overdriving"):0.00}{((bool)G("RunningDeep") ? " DEEP" : "")}";
    }

    [Test, Explicit("Diagnostic: a pick against a field.")]
    public void Measure([Values(0, 1)] int pick, [Values(50, 100)] int difficulty, [Values(1, 8)] int cars) =>
        Print(Race(pick, cars, difficulty, 75f, trace: true));

    [Test, Explicit("Diagnostic: every move out alongside, five times a second.")]
    public void Moves([Values(1, 2, 3)] int start) => Print(Race(1, 8, 50, 45f, start: start, oldStart: 31, moves: true));

    // The same start over several starts: one race says little.
    [Test, Explicit("Diagnostic: a pick against a field, over starts.")]
    public void Summary([Values(-1, 0, 1)] int pick, [Values(50, 75, 100)] int difficulty, [Values(0, 1, 2, 4, 8, 16, 31, 63)] int oldStart, [Values(1, 8)] int first)
    {
        var all = new System.Text.StringBuilder($"\n[RoadCourseSummary] pick {pick} at {difficulty}%{(oldStart != 0 ? $", old start {oldStart}" : "")}, from start {first}:");
        float touch = 0f, tucked = 0f, behind = 0f; int passes = 0, lost = 0, touches = 0;
        for (int start = first; start < first + 3; start++)   // from 8: the pick goes on 46 s and more after the green, the start long sorted out
        {
            var r = Race(pick, 8, difficulty, 45f, false, start, oldStart: oldStart);
            all.Append($" [P{r.from}->P{r.to} touch {r.touchSeconds:0.0}s wide {r.widest:0.0} m]");
            Debug.Log(r.log);
            passes += r.passes; lost += r.lost; touches += r.touches; touch += r.touchSeconds; tucked += r.tuckedSeconds; behind += r.behindSeconds;
        }
        all.Append($" passes {passes} lost {lost} touches {touches} ({touch:0.0} s) close up {tucked:0} of {behind:0} s");
        Debug.Log(all.ToString());
    }

    // Shared by the asserts below, each a few seconds of sim.
    [Test]
    public void DefendRunsTheIdealDownTheStraights_AndIsInsideByTurnIn()
    {
        var r = Race(-1, 1, 50, 75f);
        Print(r);
        Assert.Less(r.offLineStraight, 0.3f, "off the ideal line down a straight");
        Assert.GreaterOrEqual(r.entries, 3);
        Assert.Less(r.entryShort, 2.5f, "not over on the inside by turn-in");
        Assert.Less(r.widest, 0.5f);
    }

    [Test]
    public void AttackPullsRightUp_AndGoesBySlowerCars()
    {
        // On a field spread out by the old start: 15 places gained over three starts, against 4 on the tight train the
        // new one leaves, with the start's own code idle by then either way (Summary 63 against 0, 2026-12-30). This is
        // about the pick; how hard a tight train is to pass is a separate, open question.
        var r = Race(1, 8, 50, 45f, oldStart: 31);
        Print(r);
        Assert.GreaterOrEqual(r.passes - r.lost, 3);
        Assert.Greater(r.tuckedSeconds, 0.6f * r.behindSeconds, "hanging back down the straights");
        Assert.Less(r.touchSeconds, 3f);
        Assert.Less(r.widest, 1.5f);
    }

    [Test]
    public void AttackLeftOnInClearAirWearsTheTyres_AndRunsDeep()
    {
        // Deep into every braking zone it can be, so that a lap shows what one does.
        Result ideal = Race(0, 1, 50, 75f, false, 0), attack = Race(1, 1, 50, 75f, false, 0, 0f, 10f, 0.65f);
        Print(ideal);
        Print(attack);
        Assert.Greater(attack.wear, ideal.wear * 1.3f);
        Assert.AreEqual(0, ideal.deep);
        Assert.Greater(attack.deep, 1);
        Assert.Greater(attack.widest, ideal.widest + 1f, "braking too late never ran it wide");
        Assert.Less(attack.widest, 8f, "and that is off into the scenery");
        Assert.Less(attack.offLineStraight, 0.3f, "nobody to go by: the ideal line down the straights");
    }

    // How late is too late: every braking zone this many seconds late, for a lap.
    [Test, Explicit("Diagnostic: tunes deepBrakeSeconds.")]
    public void DeepSweep([Values(0.5f, 0.65f, 0.8f, 0.95f, 1.1f)] float seconds) => Print(Race(1, 1, 50, 72f, false, 0, 0f, 10f, seconds));

    static void Print(Result r) { Debug.Log(r.log); TestContext.WriteLine(r.log); }
    static object Rules(string type, string method, int percent) => typeof(Draftmaster.Sim.RaceDifficultyRules).GetMethod(method).Invoke(null, new object[] { percent });

    static FieldInfo F(Component c, string name)
    {
        var f = c.GetType().GetField(name, All);
        Assert.IsNotNull(f, $"{c.GetType().Name}.{name} is gone.");
        return f;
    }

    static MethodInfo M(Component c, string name)
    {
        var m = c.GetType().GetMethod(name, All, null, Type.EmptyTypes, null);
        Assert.IsNotNull(m, $"{c.GetType().Name}.{name} is gone.");
        return m;
    }
}
