using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

// The two flags as they fall live at Daytona with the player's car on Auto (AIHandover + FormationController.TakeOver,
// dynamicModel): the field is the live race's dynamic AI (FormationController + AIRacingBehaviour + SplineInputDriver
// + PlayerVehicleController on every car, built as GridSpawner builds them), stepped by hand with the OvalLaneDirector
// and CautionWatch ticking on the sim's own clock.
//
//   * The green: the field two-wide behind the line on the formation brain (kinematic), then the green - each car handed
//     back to its dynamic model and the racing brain. Nobody behind the Auto car may brake hard.
//   * The caution: the same field racing in a pack, then a wreck behind it and the full-course caution - every car onto
//     the formation brain again. Nobody at the front may stamp on the brakes; the caution is a lift.
//
// Phone build 0.8.24, Daytona on Auto (2026-11-19): at the green every car behind the player slowed and the field
// crashed; when the caution came out the leaders slammed on the brakes and caused a second, bigger crash.
// The first harness (2026-11-19) did not reproduce either: it built the Auto car with every AI component already on it,
// so its dynamic model had never moved. The phone's own logs did (AIIncidentRecorder, Daytona, 44 cars, player P26):
// within 0.1 s of the green the cars right behind the player were asked for 5 mph (stoppedCreepMph, the stop short of a
// wreck with no room left) and then 30 mph (grassEscapeMaxMph, round it on the grass), while the "wreck" pulled away from
// them at race speed. The Auto car was the wreck: FormationController switched its PlayerVehicleController back on at the
// green still holding the speed and heading it had when Auto took it, rolling, somewhere else on the lap, and CautionWatch
// read a car moving 30+ degrees off the road as one spinning and held it as a wreck for 1.5 s. So the green here hands the
// player's car over the way the game does - the human's car, rolling round turn 1 on the formation lap, through
// AIHandover.ToAI and FormationController.TakeOver - in a 44-car field with the player 26th. Bisected against the 0.8.23 scripts
// (before a13f9548, 6746d1b2 and 6b3839fc - AIRacingBehaviour, FormationController, SplineDriver, CautionLineup,
// FullCourseCaution, PaceLapAssist): the same numbers, step for step. What the live race has that this does not:
// Physics2D contacts, the safety car driving out of the pit exit (SafetyCar.StepPitOut), RacePositionTracker.
//
// No physics: contacts are geometric (car boxes 4.8 x 2.0 m from the transforms). Everything is by reflection - the
// runtime types live in Assembly-CSharp, which a test assembly can't reference.
public class AutoPlayerFlagSimTests
{
    const string DefaultTrackId = "Daytona";
    internal string TrackId = DefaultTrackId;   // the lane-AI caution test runs at Texas
    const float HalfLength = 2.4f, HalfWidth = 1f;
    const int FieldCars = 20;          // AI cars; the player's car is one more
    const int PlayerSlot = 4;          // row 3, inside: cars behind it and beside it
    const int GreenFieldCars = 43;     // the green: the phone's 44-car Daytona field
    const int GreenPlayerSlot = 25;    // P26, row 13 outside, as on the phone: 18 cars behind it
    const float HandoverTurnDeg = 90f; // Auto took the car this far round the lap from its grid slot (turn 1-2)
    const float RowGap = 7f;           // m, row to row as the close-up brings the field to the line
    const float FormationMph = 60f;    // FormationController.cruiseMph / the pace car's pace
    const float HardBrakeMps2 = 6f;    // a stamp on the brakes (the caution's own lift is CautionRules.ApproachDecelMps2, 2)
    const int LeadersAtTheCaution = 3;

    static StringBuilder s_trace, s_cautionTrace;
    static int s_traceCar = 12;
    readonly List<GameObject> _spawned = new List<GameObject>();
    readonly List<Component> _enabled = new List<Component>();
    GameObject _package;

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
        s_trace = null;
        s_cautionTrace = null;
        TrackId = DefaultTrackId;
        foreach (var c in _enabled) if (c != null) Call(c, "OnDisable");
        _enabled.Clear();
        foreach (var go in _spawned) if (go != null) UnityEngine.Object.DestroyImmediate(go);
        _spawned.Clear();
        if (_package != null) UnityEngine.Object.DestroyImmediate(_package);
        _package = null;
        Runtime("CautionWatch").GetProperty("Instance").GetSetMethod(true).Invoke(null, new object[] { null });
        Runtime("OvalLaneDirector").GetProperty("Instance").GetSetMethod(true)?.Invoke(null, new object[] { null });
        Runtime("CautionLineup").GetMethod("End").Invoke(null, null);
        Runtime("GrassEscapeBand").GetMethod("ClearCache").Invoke(null, null);
        Runtime("RaceStart").GetMethod("ResetToDefault").Invoke(null, null);
        Runtime("AIPaceCalibration").GetMethod("ApplyFor").Invoke(null, new object[] { "" });
    }

    internal class Car
    {
        public string name;
        public bool player;
        public Component spline, racing, pvc, input, fc;
        public Action[] steps;
        public Behaviour[] stepOwners;
        public bool pvcWasOn, inputWasOn;
        public float prevMps = -1f, decel, maxDecel, maxDecelAt, maxBrake;
        public bool wasDyn;
    }

    internal class Sim
    {
        public readonly List<Car> cars = new List<Car>();
        public Action laneDirector;
        public Component watch;
        public float t, lap, clock = 1000f;
        public int playerIndex = -1;
        public readonly List<string> contacts = new List<string>();
        public readonly HashSet<long> touching = new HashSet<long>();
        public List<Component> wreck = new List<Component>();
    }

    // ---- The two regressions ----

    // The green behind an Auto player: nobody behind the player's car brakes hard and nothing touches, from the green
    // through the launch.
    // laneControls: OPTIONS > Controls: Lanes (Draftmaster 2's scheme), which puts the car on Auto from the grid with the
    // player picking a lane (AIRacingBehaviour.playerLane) - the way Auto is driven on the phone.
    [TestCase(false)]
    [TestCase(true)]
    public void NoCarBrakesHardAtTheGreenBehindAnAutoPlayer(bool laneControls)
    {
        s_trace = new StringBuilder("\n  trace:");
        s_traceCar = GreenPlayerSlot + 2;   // the car straight behind the player
        var sim = Build(laneControls, GreenFieldCars, GreenPlayerSlot);
        RunFormation(sim, 6f);
        var log = new StringBuilder();
        float playerD = CentreD(sim, sim.cars[sim.playerIndex]);
        Green(sim);
        Run(sim, 10f, log, "green");
        string report = Report(sim, "green", log, behindOf: playerD) + (s_trace != null ? s_trace.ToString() : "");
        Debug.Log(report);
        foreach (var c in sim.cars)
        {
            if (c.player) continue;
            Assert.Less(c.maxDecel, HardBrakeMps2, $"{c.name} braked hard after the green. " + report);
        }
        Assert.IsEmpty(sim.contacts, "Cars touched in the launch. " + report);
    }

    // The caution comes out with the field racing in a pack: the leaders lift, nobody stamps on the brakes.
    [TestCase(false)]
    [TestCase(true)]
    public void NoLeaderBrakesHardWhenTheCautionComesOut(bool laneControls)
    {
        s_cautionTrace = new StringBuilder("\n  caution trace (cars decelerating over 3 m/s^2):");
        var sim = Build(laneControls);
        RunFormation(sim, 6f);
        Green(sim);
        var log = new StringBuilder();
        Run(sim, 25f, log, null);
        string before = string.Join("; ", sim.contacts);
        sim.contacts.Clear();

        // A wreck behind the pack (nobody comes up on it in the time run), and the caution.
        PlaceWreckBehindTheField(sim, 3);
        foreach (var c in sim.cars) { c.maxDecel = 0f; c.maxBrake = 0f; c.decel = 0f; }
        var order = RunningOrder(sim);
        Caution(sim, order);
        Run(sim, 8f, log, "caution");
        string report = Report(sim, "caution", log, behindOf: float.NaN) + "\n  contacts racing before it: " + before + s_cautionTrace;
        Debug.Log(report);
        // The leaders: the front of the pack, nobody in front of them but the road. They lift at the caution's own ease
        // (CautionRules.ApproachDecelMps2, 2 m/s^2) - measured 2.0 in every run, on this code and on 0.8.23's.
        //
        // Not asserted, reported: further back, a car pushing the one in front (bump drafting 0.6-6 m behind it, closing
        // at ~3.5 mph) has that closing speed taken off by the formation planner's safety law in ~0.15 s as the caution
        // hands it to the kinematic train - 5-9 m/s^2 for ~0.2 s, 3-5 mph. The same on 0.8.23's code (bisected
        // 2026-11-19), so not the regression this guards; the trace below shows it, car by car.
        for (int k = 0; k < Mathf.Min(LeadersAtTheCaution, order.Count); k++)
        {
            var c = order[k];
            Assert.Less(c.maxDecel, HardBrakeMps2, $"{c.name} (P{k + 1}) braked hard when the caution came out. " + report);
        }
    }

    // ---- Hit hard under the caution ----

    // The whole field goes onto its paths as the yellow comes out, and a car on a path cannot turn: cars still arriving at
    // the wreck piled up nose to tail in a dead straight line (Josh, phone, 2026-12-28). A hard hit puts a car back on its
    // own model (FormationController.KnockLoose): it goes round, still moving, and then finds its own way into the queue.
    [Test]
    public void ACarHitHardUnderTheCautionGoesRoundAndThenRejoinsTheQueue()
    {
        var sim = Build(false);
        RunFormation(sim, 6f);
        Green(sim);
        var log = new StringBuilder();
        Run(sim, 12f, log, null);
        PlaceWreckBehindTheField(sim, 3);
        var order = RunningOrder(sim);
        Caution(sim, order);
        Run(sim, 1f, log, null);

        var car = order.FindLast(c => !c.player);
        var pvcType = Runtime("PlayerVehicleController");
        var speed = pvcType.GetProperty("SpeedMps");
        var heading = pvcType.GetProperty("HeadingDeg");
        var tangent = Runtime("SplineDriver").GetMethod("MainTangentWorldDeg");
        Func<float> nose = () => Mathf.Abs(Mathf.DeltaAngle(
            (float)tangent.Invoke(car.spline, new object[] { CentreD(sim, car) }), (float)heading.GetValue(car.pvc)));
        Assert.IsFalse(((Behaviour)car.pvc).enabled, "The field is not on its paths under the caution: this tests nothing.");
        float before = (float)Runtime("SplineDriver").GetProperty("SpeedMps").GetValue(car.spline);
        Vector3 was = car.spline.transform.position;

        Assert.IsTrue((bool)car.fc.GetType().GetMethod("KnockLoose").Invoke(car.fc, null), "A car in the queue was not let go.");
        Assert.Less(Vector3.Distance(was, car.spline.transform.position), 0.1f, "It was moved by being let go.");
        Assert.AreEqual(before, (float)speed.GetValue(car.pvc), 1f, "It lost its speed being let go.");
        // OnEnable runs inside KnockLoose in the game; out here SyncEnable plays it, afterwards.
        SyncEnable(car);
        car.input.GetType().GetMethod("KeepModelState").Invoke(car.input, null);
        pvcType.GetMethod("ApplyHook").Invoke(car.pvc, new object[] { 260f });
        float most = 0f;
        for (int k = 0; k < 8; k++) { Run(sim, 0.1f, log, null); most = Mathf.Max(most, nose()); }
        Assert.Greater(most, 25f, $"Hit at {before:0} m/s and it never turned.");
        Assert.Greater((float)speed.GetValue(car.pvc), 3f, "It stopped dead.");

        // The clock stands still outside play mode: it has had its moment, and stays on its own until it is straight again.
        Set(car.fc, "_looseUntil", -1f);
        float took = 0f;
        while (((Behaviour)car.pvc).enabled && took < 30f) { Run(sim, 0.5f, log, null); took += 0.5f; }
        Debug.Log($"[KnockLoose] {car.name} hit at {before:0} m/s: nose {most:0} deg off the road at most, back in the queue after {took:0.0} s");
        Assert.IsFalse(((Behaviour)car.pvc).enabled, "It never went back into the queue.");
    }

    // ---- Lane AI: the caution hands the lanes back in place ----

    // Texas on Auto with the lane controls (Josh, 2026-11-29): the player's car on the Inside lane with the Outside lane
    // picked - trying to get over - when the caution came out, and it jumped across to the Outside lane. At a caution the
    // lane director hands every lane back; the car's line stepped from its lane to its racing line (on a straight the
    // ideal runs the Outside line) and the caution brain took up the racing brain's tactical offset, which a lane car
    // never drives. Measured on where the car really is (CarLateral: the model's car under green, the placed car under
    // the caution), over 0.1 s. Before the fix the Auto car crossed at 26.5 m/s and the field at up to 47; with it 5.1
    // (the field 5-11: the caution's own rejoin merge off the dynamic model and its easing, there on any track).
    const float CautionMaxLateralMps = 8f;

    [Test]
    public void ACautionDoesNotJumpTheAutoCarToItsPickedLane_AtTexas()
    {
        TrackId = "FortWorth";
        var sim = Build(true);
        RunFormation(sim, 6f);
        Green(sim);
        Run(sim, 20f, new StringBuilder(), null);

        var sd = Runtime("SplineDriver");
        var player = sim.cars[sim.playerIndex];
        Assert.IsTrue((bool)sd.GetProperty("LaneFollowing").GetValue(player.spline), "The Auto car never got an oval lane at Texas.");
        // Pick the side lane the car is not in - the Outside from the Inside - a few seconds before the caution, as the
        // player trying to get over would have.
        bool insideIsLeft = (float)sd.GetProperty("LaneInsideSide").GetValue(player.spline) < 0f;
        string laneNow = sd.GetField("ovalLane").GetValue(player.spline).ToString();
        int pick = laneNow == "Outside" ? (insideIsLeft ? -1 : 1) : (insideIsLeft ? 1 : -1);
        Set(player.racing, "playerLane", pick);
        Run(sim, 3f, new StringBuilder(), null);
        string laneAtCaution = sd.GetField("ovalLane").GetValue(player.spline) + (((bool)sd.GetProperty("LaneChanging").GetValue(player.spline)) ? " (changing)" : "");
        float tacAtCaution = (float)sd.GetField("tacticalLateralOffset", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(player.spline);

        PlaceWreckBehindTheField(sim, 3);
        var carLat = sd.GetProperty("CarLateral");
        const int Window = 5;   // 0.1 s
        var hist = new Dictionary<Car, Queue<float>>();
        var worst = new Dictionary<Car, float>();
        var worstAt = new Dictionary<Car, float>();
        foreach (var c in sim.cars) { hist[c] = new Queue<float>(); worst[c] = 0f; worstAt[c] = 0f; }
        void Measure()
        {
            foreach (var c in sim.cars)
            {
                if ((bool)sd.GetProperty("IsOnPit").GetValue(c.spline)) { hist[c].Clear(); continue; }
                var q = hist[c];
                float lat = (float)carLat.GetValue(c.spline);
                if (q.Count == Window)
                {
                    float rate = Mathf.Abs(lat - q.Peek()) / (Window * Time.fixedDeltaTime);
                    if (rate > worst[c]) { worst[c] = rate; worstAt[c] = sim.t; }
                    q.Dequeue();
                }
                q.Enqueue(lat);
            }
        }
        for (int s = 0; s < 10; s++) { StepAll(sim, null); Measure(); }
        Caution(sim, RunningOrder(sim));
        int steps = Mathf.RoundToInt(5f / Time.fixedDeltaTime);
        for (int s = 0; s < steps; s++) { StepAll(sim, null); Measure(); }

        var sb = new StringBuilder($"[AutoFlagSim] {TrackId} caution with the lane pick: Auto car on {laneNow}, picked {pick}, " +
                                   $"at the caution on {laneAtCaution}, tactical {tacAtCaution:0.00}; fastest across the road over 0.1 s (m/s):");
        foreach (var c in sim.cars) sb.Append($"\n    {c.name}{(c.player ? " (Auto)" : "")}: {worst[c]:0.0} at t{worstAt[c]:0.00}");
        string report = sb.ToString();
        Debug.Log(report);
        Assert.Less(worst[player], CautionMaxLateralMps, "The Auto car jumped across the road when the caution came out. " + report);
    }

    // The caution comes out at Texas with the field racing three lanes wide (Josh, 2026-12-22: "the 3 racing lanes fold down
    // into 2 lanes, which then causes cars to collide as they fall into formation"). Every car is put in the Inside, Middle
    // or Outside lane, raced to `flagAt` round the lap, and run on round under the caution. Two cars side by side may not
    // close up on each other across the road, and nobody touches: a car waits in its own lane until there is room to fall
    // in single file.
    [TestCase(0.60f, true, Explicit = true, Reason = "Open: still 2 contacts 7 s after the flag, 2.0 pair-seconds squeezed (2026-12-22). A car " +
        "blocked partway over to the single-file line stays put on the road while the lanes beside it bend into it (Docs/Oval-Lanes.md).")]
    [TestCase(0.45f, true)]
    [TestCase(0.75f, true)]
    [TestCase(0.60f, false, Explicit = true, Reason = "Comparison only: every car waiting at its offset off the racing line (the old way).")]
    [TestCase(0.45f, false, Explicit = true, Reason = "Comparison only: every car waiting at its offset off the racing line (the old way).")]
    [TestCase(0.75f, false, Explicit = true, Reason = "Comparison only: every car waiting at its offset off the racing line (the old way).")]
    public void ThreeLanesFallInSingleFileWithoutFoldingOntoEachOther_AtTexas(float flagAt, bool holdLanes)
    {
        TrackId = "FortWorth";
        var sim = Build(false, 20, PlayerSlot);   // 21 cars, seven rows of three
        // Every car is given a lane here to fill all three; in a race only the player's car has one, so only it waits to fold.
        foreach (var c in sim.cars) if (!c.player) Set(c.spline, "firstMovesHoldFold", false);
        RunFormation(sim, 6f);
        Green(sim);
        Run(sim, 6f, new StringBuilder(), null);
        for (int i = 0; i < sim.cars.Count; i++) Set(sim.cars[i].racing, "playerLane", i % 3 - 1);
        Run(sim, 12f, new StringBuilder(), null);
        var leader = RunningOrder(sim)[0];
        for (int s = 0; s < 250 && Mathf.Repeat(flagAt - CentreD(sim, leader) / sim.lap, 1f) > 0.02f; s++) Run(sim, 0.2f, new StringBuilder(), null);
        foreach (var c in sim.cars) Set(c.fc, "cautionHoldLanes", holdLanes);
        int racing = sim.contacts.Count;
        sim.contacts.Clear();

        var sd = Runtime("SplineDriver");
        var fcT = Runtime("FormationController");
        var latP = sd.GetProperty("CarLateral");
        var lineP = sd.GetProperty("UntacticalLateral");
        var laneF = sd.GetField("ovalLane");
        var laneAt = new Dictionary<Car, string>();
        foreach (var c in sim.cars) laneAt[c] = laneF.GetValue(c.spline).ToString().Replace("Ideal", "=");   // I / M / O, = the ideal
        var order = RunningOrder(sim);
        Caution(sim, order);
        var log = new StringBuilder();
        float squeezed = 0f;   // seconds, over every pair, spent side by side closer than a car's width and a bit
        float singleFileAt = -1f;
        int n = sim.cars.Count;
        var centreP = sd.GetProperty("CentreDistanceOnTrack");
        var at = new float[n];
        var lat = new float[n];
        int steps = Mathf.RoundToInt(25f / Time.fixedDeltaTime);
        for (int s = 0; s < steps; s++)
        {
            StepAll(sim, null);
            for (int i = 0; i < n; i++)
            {
                at[i] = (float)centreP.GetValue(sim.cars[i].spline);
                lat[i] = (float)latP.GetValue(sim.cars[i].spline);
            }
            int abreast = 0, tight = 0;
            for (int a = 0; a < n; a++)
            for (int b = a + 1; b < n; b++)
            {
                float along = Mathf.Abs(Mathf.Repeat(at[a] - at[b] + sim.lap * 0.5f, sim.lap) - sim.lap * 0.5f);
                if (along > 2f * HalfLength) continue;
                abreast++;
                if (Mathf.Abs(lat[a] - lat[b]) < 2f * HalfWidth + 0.4f) tight++;
            }
            squeezed += tight * Time.fixedDeltaTime;
            if (abreast > 0) singleFileAt = -1f; else if (singleFileAt < 0f) singleFileAt = sim.t;
            if (s % 50 != 0) continue;
            var lead = order[0].spline;
            float d = CentreD(sim, order[0]);
            var args = new object[] { 0f, 0f };
            sd.GetMethod("GetLateralBounds").Invoke(lead, args);
            log.Append($"\n  t{sim.t:0} leader at {d:0} m, {order[0].prevMps * 2.237f:0} mph, line {(float)lineP.GetValue(lead):0.0}, limits {(float)args[0]:0.0}..{(float)args[1]:0.0}, " +
                       $"{abreast} abreast, {tight} squeezed:");
            foreach (var c in order)
                log.Append($" {laneAt[c][0]}{(float)latP.GetValue(c.spline):0.0}/{(float)lineP.GetValue(c.spline):0.0}{fcT.GetProperty("DbgMode").GetValue(c.fc).ToString()[0]}@{Mathf.Repeat(d - CentreD(sim, c) + 50f, sim.lap) - 50f:0}");
        }
        string report = $"[CautionLanesSim] {TrackId} holding lanes {holdLanes}, flag at {flagAt:0.00} of the lap: {sim.contacts.Count} contacts under the caution ({racing} racing before it), " +
                        $"{squeezed:0.0} pair-seconds squeezed, single file for good from t{singleFileAt:0.0}. {string.Join("; ", sim.contacts)}{log}";
        Debug.Log(report);
        if (!holdLanes) return;
        Assert.IsEmpty(sim.contacts, report);
        Assert.Less(squeezed, 1f, report);
    }

    // A lane picked as the green falls is gone for then, not once the field is up to speed (Josh, 2026-12-07). The player
    // lined up in the outside column picks the lane outside it: the car is on its way within a moment, well short of race
    // speed, and touches nobody. From the inside column (slot 4) the pick is straight across the car beside it: it waits
    // for room rather than driving through it.
    [TestCase("FortWorth", 5, true)]
    [TestCase("FortWorth", 4, true)]
    [TestCase("Daytona", 5, true)]
    [TestCase("FortWorth", 5, false, Explicit = true, Reason = "Comparison only: the same green with no pick.")]
    [TestCase("FortWorth", 4, false, Explicit = true, Reason = "Comparison only: the same green with no pick.")]
    public void ALanePickedAtTheGreenIsGoneForAtOnce(string trackId, int slot, bool pick)
    {
        TrackId = trackId;
        var sim = Build(true, FieldCars, slot);
        var sd = Runtime("SplineDriver");
        var player = sim.cars[sim.playerIndex];
        int outward = (float)sd.GetProperty("InfieldSide").GetValue(player.spline) > 0f ? -1 : 1;
        bool outsideColumn = slot % 2 == 1;
        // As DriveModeController has it on the pace lap: the middle for the outside column, the inside for the inside one.
        int lined = outsideColumn ? 0 : -outward;
        Set(player.racing, "playerLane", lined);
        Set(player.racing, "playerStartLane", lined);
        RunFormation(sim, 6f);
        Green(sim);
        if (pick) Set(player.racing, "playerLane", outward);

        var lat = sd.GetProperty("CarLateral");
        var untactical = sd.GetProperty("UntacticalLateral");
        bool laneAI = trackId != "Daytona";
        float movedAt = -1f, landedAt = -1f, mphAtMove = 0f, fastest = 0f, fastestAt = 0f;
        float lat0 = (float)lat.GetValue(player.spline), prevLat = lat0;
        var trace = new StringBuilder();
        int steps = Mathf.RoundToInt(12f / Time.fixedDeltaTime);
        for (int s = 0; s < steps; s++)
        {
            StepAll(sim, null);
            float here = (float)lat.GetValue(player.spline);
            float rate = Mathf.Abs(here - prevLat) / Time.fixedDeltaTime;
            // Not the green step itself: CarLateral changes source there (the kinematic plan to the dynamic car), pick or no pick.
            if (s > 0 && rate > fastest) { fastest = rate; fastestAt = sim.t; }
            prevLat = here;
            bool moving = laneAI ? sd.GetField("ovalLane").GetValue(player.spline).ToString() == "Outside"
                                 : (here - lat0) * outward > 1f;
            bool landed = laneAI ? moving && !(bool)sd.GetProperty("LaneChanging").GetValue(player.spline)
                                 : (here - lat0) * outward > 2f;
            if (moving && movedAt < 0f) { movedAt = sim.t; mphAtMove = player.prevMps * 2.237f; }
            if (landed && landedAt < 0f) landedAt = sim.t;
            if (s % 25 == 0)
                trace.Append($"\n    t{sim.t:0.0} {player.prevMps * 2.237f:0} mph lat {here:0.0} line {(float)untactical.GetValue(player.spline):0.0} " +
                             $"lane {sd.GetField("ovalLane").GetValue(player.spline)} start {sd.GetProperty("StartLaneSide").GetValue(player.spline)}");
        }
        var mine = sim.contacts.FindAll(c => c.Contains("Player"));
        string report = $"[LanePickAtGreen] {trackId} slot {slot}{(pick ? "" : " (no pick)")}: moving at {movedAt:0.00} s ({mphAtMove:0} mph), there at {landedAt:0.00} s, " +
                        $"fastest across the road {fastest:0.0} m/s at {fastestAt:0.00} s, player's contacts {mine.Count}, all {sim.contacts.Count}: {string.Join("; ", sim.contacts)}" + trace;
        Debug.Log(report);
        if (!pick) return;
        Assert.IsEmpty(mine, "The player's car touched another. " + report);
        Assert.Less(fastest, CautionMaxLateralMps, "The car was stepped across the road. " + report);
        if (!outsideColumn) return;
        Assert.That(movedAt, Is.InRange(0f, laneAI ? 0.5f : 2.5f), "The pick waited. " + report);
        Assert.That(landedAt, Is.InRange(0f, 6f), "The car took too long to get to the lane picked. " + report);
    }

    static int s_seed = 11;

    // The first lap after a Texas green or restart, from a full field: who moves lane, when and where, and how long the
    // player's pick waits (pickAt seconds after the green; -1 = none).
    class FirstLap
    {
        public float waited = -1f, movedD;   // the player's pick: seconds from picking to moving, and where
        public int busiest;                  // most cars that began a move across within any one second
        public float busiestAt, busiestD;
        public int starts, contacts;
        public int clashes;                  // pairs of moves begun within 1.5 s of each other by cars within 25 m
        public int mostAtOnce;               // most cars part-way across at one time
        public string report;
    }

    FirstLap RunFirstLap(int slot, int pick, float pickAt, int cars, float seconds, bool spread = true, bool holdFold = true)
    {
        TrackId = "FortWorth";
        var sim = Build(true, cars, slot);
        var sd = Runtime("SplineDriver");
        var player = sim.cars[sim.playerIndex];
        int outward = (float)sd.GetProperty("InfieldSide").GetValue(player.spline) > 0f ? -1 : 1;
        int lined = slot % 2 == 1 ? 0 : -outward;
        Set(player.racing, "playerLane", lined);
        Set(player.racing, "playerStartLane", lined);
        RunFormation(sim, 6f);
        Green(sim);
        var startedP = sd.GetProperty("LaneChangesStarted");
        var laneF = sd.GetField("ovalLane");
        var holdP = sd.GetProperty("StartLaneHolding");
        var launchP = sd.GetProperty("TrainLaunching");
        var cornerM = sd.GetMethod("InCornerAt");
        int n = sim.cars.Count;
        if (!spread) foreach (var c in sim.cars) Set(c.spline, "firstMoveSpreadSeconds", 0f);
        if (!holdFold) foreach (var c in sim.cars) Set(c.spline, "firstMovesHoldFold", false);
        var count = new int[n];
        for (int i = 0; i < n; i++) count[i] = (int)startedP.GetValue(sim.cars[i].spline);
        var moves = new List<(float t, float d, string who)>();
        var trace = new StringBuilder();
        var r = new FirstLap();
        string from = null;
        int steps = Mathf.RoundToInt(seconds / Time.fixedDeltaTime);
        for (int s = 0; s < steps; s++)
        {
            if (pickAt >= 0f && from == null && sim.t >= pickAt)
            {
                Set(player.racing, "playerLane", pick * outward);
                from = laneF.GetValue(player.spline).ToString();
            }
            StepAll(sim, null);
            for (int i = 0; i < n; i++)
            {
                var sp = sim.cars[i].spline;
                int c = (int)startedP.GetValue(sp);
                if (c != count[i] && sim.t > 0.5f)
                {
                    moves.Add((sim.t, CentreD(sim, sim.cars[i]), $"{sim.cars[i].name}>{laneF.GetValue(sp)}"));
                    if (sim.cars[i].player && from != null && r.waited < 0f) { r.waited = sim.t - pickAt; r.movedD = CentreD(sim, sim.cars[i]); }
                }
                count[i] = c;
            }
            int across = 0;
            foreach (var c in sim.cars) if ((bool)sd.GetProperty("LaneChanging").GetValue(c.spline)) across++;
            r.mostAtOnce = Mathf.Max(r.mostAtOnce, across);
            if (sim.t < 1.7f && s % 10 == 0)
            {
                trace.Append($"\n    green t{sim.t:0.0}:");
                for (int i = Mathf.Max(0, slot - 2); i < Mathf.Min(n, slot + 14); i++)
                    if (i >= 2) trace.Append($" {i}:{Mathf.Repeat(CentreD(sim, sim.cars[i - 2]) - CentreD(sim, sim.cars[i]), sim.lap):0.0}m/{sim.cars[i].prevMps * 2.237f:0}");
            }
            if (s % 50 != 0) continue;
            int holding = 0, launching = 0, changing = 0, corner = 0;
            foreach (var c in sim.cars)
            {
                if ((bool)holdP.GetValue(c.spline)) holding++;
                if ((bool)launchP.GetValue(c.spline)) launching++;
                if ((bool)sd.GetProperty("LaneChanging").GetValue(c.spline)) changing++;
                if ((bool)cornerM.Invoke(c.spline, new object[] { CentreD(sim, c) })) corner++;
            }
            trace.Append($"\n    t{sim.t:0} player at {CentreD(sim, player):0} m {player.prevMps * 2.237f:0} mph {laneF.GetValue(player.spline)}, waited {(float)sd.GetProperty("ChosenLaneWaitSeconds").GetValue(player.spline):0.0}; " +
                         $"field: {holding} on start lanes, {launching} launching, {corner} in a turn, {changing} moving across; contacts {sim.contacts.Count}");
        }
        foreach (var m in moves)
        {
            int k = moves.FindAll(o => o.t >= m.t && o.t < m.t + 1f).Count;
            if (k > r.busiest) { r.busiest = k; r.busiestAt = m.t; r.busiestD = m.d; }
        }
        for (int a = 0; a < moves.Count; a++)
            for (int b = a + 1; b < moves.Count; b++)
            {
                if (moves[a].who.Split('>')[0] == moves[b].who.Split('>')[0]) continue;   // one car, out and back
                float apart = moves[b].t - moves[a].t;
                float along = Mathf.Repeat(moves[b].d - moves[a].d - apart * 75f + sim.lap * 0.5f, sim.lap) - sim.lap * 0.5f;
                if (apart < 1.5f && Mathf.Abs(along) < 25f) r.clashes++;
            }
        r.starts = moves.Count;
        r.contacts = sim.contacts.Count;
        r.report = $"[FirstLapSim] spread {spread} slot {slot} pick {pick} at {pickAt:0.0}: {r.clashes} clashing pairs, {r.mostAtOnce} across at once; player waited {r.waited:0.0} s, moved at {r.movedD:0} m; {r.starts} moves across, busiest second {r.busiest} " +
                   $"from t{r.busiestAt:0.0} ({r.busiestD:0} m), {r.contacts} contacts: {string.Join("; ", sim.contacts)}" +
                   "\n    moves: " + string.Join(" ", moves.ConvertAll(m => $"t{m.t:0.0}@{m.d:0}:{m.who}")) + trace;
        return r;
    }

    // Everybody used to hold their lane until the exit of turn 2 and then move at once (Josh, 2026-12-30: "everyone moves at
    // once causing blocks, chops across and loose cars"): 8 of 30 cars part-way across at the same time, pairs of them
    // beside each other. Each now goes in its own time (SplineDriver.MayMoveAfterGreen); the player's pick still goes at once.
    [TestCase(10, 7f, true)] [TestCase(11, 7f, true)]
    [TestCase(10, 7f, false, Explicit = true, Reason = "Comparison only: every car free at the same moment (the old way).")]
    [TestCase(11, 7f, false, Explicit = true, Reason = "Comparison only: every car free at the same moment (the old way).")]
    public void TheFieldDoesNotAllMoveAtOnceAfterAGreen_AtTexas(int slot, float pickAt, bool spread)
    {
        var r = RunFirstLap(slot, slot % 2 == 0 ? 0 : -1, pickAt, 29, 32f, spread);   // the player picks the other column
        Debug.Log(r.report);
        if (!spread) return;
        Assert.LessOrEqual(r.mostAtOnce, 6, r.report);   // the old way: 7 to 11 over three seeds (FirstMovesOverSeeds); now 1 to 5
        Assert.LessOrEqual(r.clashes, 2, r.report);
        Assert.That(r.waited, Is.InRange(0f, 4f), "The player's pick waited. " + r.report);
        Assert.Greater(r.starts, 4, "Nobody races any more. " + r.report);
    }

    // One roll of the dice says little: the same field and code gave 3 and 6 cars across at once on two runs.
    [Test, Explicit("a measurement: the old way, the new, and the new without holding the player's own fold, over several seeds")]
    public void FirstMovesOverSeeds([Values(1, 2, 3)] int seed, [Values(10, 11)] int slot, [Values(0, 1, 2)] int variant)
    {
        s_seed = seed;
        try
        {
            var r = RunFirstLap(slot, slot % 2 == 0 ? 0 : -1, 7f, 29, 22f, variant > 0, variant < 2);
            string first = r.report.Substring(0, r.report.IndexOf("\n    t", System.StringComparison.Ordinal));
            Debug.Log($"[FirstMoves] {(variant == 0 ? "old" : variant == 1 ? "new, fold held" : "new, fold free")} slot {slot} seed {seed}: " +
                      $"clashes {r.clashes}, across {r.mostAtOnce}, busiest {r.busiest}, waited {r.waited:0.0}, starts {r.starts}, contacts {r.contacts}{first.Substring(first.IndexOf('\n'))}");
        }
        finally { s_seed = 11; }
    }

    [Test, Explicit("a measurement: a full field")]
    public void FirstLapAfterATexasGreen([Values(24, 25)] int slot) =>
        Debug.Log(RunFirstLap(slot, slot % 2 == 0 ? 0 : -1, 7f, 43, 30f).report);

    // ---- Bump drafting: the straights only ----

    // A line nose to tail at full speed through Daytona's turns, each car shoving the one ahead round the banking, was
    // where the big wrecks came from. The pack closes to a bump draft on the straights and drops a few metres off the
    // bumper through the turns (AIRacingBehaviour.packCornerFollowGap). Measured on the racing pack after the launch:
    // for every running car, the gap (centre to centre) to the nearest car ahead in its line (DraftAero.PushLateral),
    // bucketed by the driven-line radius where the car is. cornerGap false is the comparison: the old bump draft
    // everywhere.
    const float TurnRadius = 450f, StraightRadius = 1500f, InLineLateral = 1.4f, NoseToTail = 5.2f;

    [TestCase(true)]
    [TestCase(false, Explicit = true, Reason = "Comparison only: bump drafting through the turns too (the old pack).")]
    public void ThePackBumpDraftsOnTheStraightsButNotInTheTurns(bool cornerGap)
    {
        var sim = Build(false);
        if (!cornerGap)
            foreach (var c in sim.cars) Set(c.racing, "packCornerFollowGap", 6.2f);
        RunFormation(sim, 6f);
        Green(sim);
        Run(sim, 12f, new StringBuilder(), null);

        var sd = Runtime("SplineDriver");
        var latP = sd.GetProperty("LateralOnTrack");
        var radius = sd.GetMethod("CurvatureRadiusAhead");
        var turn = new List<float>();
        var straight = new List<float>();
        int turnTouch = 0, straightTouch = 0, trains = 0, thirds = 0;
        var pushing = new int[sim.cars.Count];   // the car each is nose to tail on, -1 = none
        int steps = Mathf.RoundToInt(40f / Time.fixedDeltaTime);
        int n = sim.cars.Count;
        var d = new float[n];
        var lat = new float[n];
        for (int s = 0; s < steps; s++)
        {
            StepAll(sim, null);
            if (s % 5 != 0) continue;
            for (int i = 0; i < n; i++)
            {
                d[i] = CentreD(sim, sim.cars[i]);
                lat[i] = (float)latP.GetValue(sim.cars[i].spline);
            }
            for (int i = 0; i < n; i++)
            {
                float best = float.MaxValue;
                pushing[i] = -1;
                int bestCar = -1;
                for (int j = 0; j < n; j++)
                {
                    if (j == i || Mathf.Abs(lat[j] - lat[i]) > InLineLateral) continue;
                    float g = Mathf.Repeat(d[j] - d[i], sim.lap);
                    if (g > 0.5f && g < 20f && g < best) { best = g; bestCar = j; }
                }
                if (best == float.MaxValue) continue;
                if (best < NoseToTail) pushing[i] = bestCar;
                float r = (float)radius.Invoke(sim.cars[i].spline, new object[] { 0f });
                if (r < TurnRadius) { turn.Add(best); if (best < NoseToTail) turnTouch++; }
                else if (r > StraightRadius) { straight.Add(best); if (best < NoseToTail) straightTouch++; }
            }
            // Two to a train: a car on the bumper of one that is itself on a bumper is a third.
            for (int i = 0; i < n; i++)
            {
                if (pushing[i] < 0) continue;
                trains++;
                if (pushing[pushing[i]] >= 0) thirds++;
            }
        }

        string Stats(List<float> g, int touch)
        {
            if (g.Count == 0) return "no samples";
            g.Sort();
            float mean = 0f;
            foreach (var x in g) mean += x;
            mean /= g.Count;
            return $"{g.Count} samples, mean {mean:0.00} m, p5 {g[g.Count / 20]:0.00}, min {g[0]:0.00}, nose to tail (<{NoseToTail} m) {100f * touch / g.Count:0.0}%";
        }
        string report = $"[BumpDraftSim] {TrackId} cornerGap {cornerGap}: in line, gap to the car ahead (centre to centre)" +
                        $"\n  turns (R < {TurnRadius} m): {Stats(turn, turnTouch)}" +
                        $"\n  straights (R > {StraightRadius} m): {Stats(straight, straightTouch)}" +
                        $"\n  cars on a bumper: {trains}, of them behind a car already on one: {(trains > 0 ? 100f * thirds / trains : 0f):0.0}%" +
                        $"\n  contacts: {sim.contacts.Count}";
        Debug.Log(report);
        if (!cornerGap) return;
        Assert.Greater(turn.Count, 200, "Too few in-line samples in the turns to judge. " + report);
        Assert.Greater(straight.Count, 200, "Too few in-line samples on the straights to judge. " + report);
        // Measured 2026-11-20, 20 cars + the Auto player, 40 s of racing after the launch: nose to tail on the car ahead
        // 25.4% of the time in the turns and 34.9% on the straights before (cornerGap false, 50 contacts); 4.7% in the
        // turns and 25.0% on the straights after (22 contacts), turn minimum 0.5 m -> 4.2 m.
        float turnShare = (float)turnTouch / turn.Count, straightShare = (float)straightTouch / straight.Count;
        // Bump drafting still happens on the straights...
        Assert.Greater(straightShare, 0.12f, "The pack no longer closes up to bump draft on the straights. " + report);
        // ...but not through the turns: the line runs a few metres off the bumper there.
        Assert.Less(turnShare, 0.10f, "Cars are still nose to tail on the car ahead through the turns. " + report);
        Assert.Less(turnShare, straightShare * 0.5f, "The pack runs as tight through the turns as on the straights. " + report);
    }

    // ---- Engine temperature: no bump drafting for ever ----

    // Nose to tail on the car ahead the radiator gets no air and the engine heats (Draftmaster.Sim.EngineTemp); a car
    // whose engine runs hot backs off the bumper (AIRacingBehaviour.packHotFollowGap) until it has cooled. The pack is
    // set to bump draft everywhere (packFollowGap and packCornerFollowGap a few tenths off the bumper) - the constant
    // pushing engine temperature is there to stop. Measured over about three laps of Daytona after the launch: every
    // running car's engine temperature, and its gap (centre to centre) to the car ahead in its line, split by whether
    // it was backing off to cool (AIRacingBehaviour.CoolingEngine: from HotC down to CooledC) and had had BackOffSeconds
    // to do it. Not by the temperature being over HotC: a car is only that hot for the moment it starts to back off,
    // still on the bumper, so that measured the bump draft it was coming out of.
    // The pack as tuned (bump draft on the straights only) measured 2026-11-20: peak engine temperature median 96.2 C,
    // max 99.1 C - its gaps (9.3 m mean in line) keep the engines cool without the hot-car gap ever coming into it.
    const float BackOffSeconds = 6f;

    [Test]
    public void APackPushingEverywhereHeatsItsEnginesAndAHotCarBacksOff()
    {
        var sim = Build(false);
        foreach (var c in sim.cars)
        {
            if (c.player) continue;
            Set(c.racing, "packFollowGap", 5.2f);
            Set(c.racing, "packCornerFollowGap", 5.2f);
        }
        RunFormation(sim, 6f);
        Green(sim);
        Run(sim, 12f, new StringBuilder(), null);

        var latP = Runtime("SplineDriver").GetProperty("LateralOnTrack");
        var tempP = Runtime("PlayerVehicleController").GetProperty("EngineTempC");
        var coverP = Runtime("PlayerVehicleController").GetProperty("RadiatorCover");
        var coolingP = Runtime("AIRacingBehaviour").GetProperty("CoolingEngine");
        var speedP = Runtime("PlayerVehicleController").GetProperty("SpeedMps");
        float plateMps = (float)Runtime("TrackConditions").GetField("PlateMph").GetValue(null) / 2.237f;
        double coverSum = 0, shareSum = 0, mphSum = 0;
        int heatingSamples = 0;
        float hotC = Draftmaster.Sim.EngineTemp.HotC, overheatC = Draftmaster.Sim.EngineTemp.OverheatC;
        int n = sim.cars.Count;
        var d = new float[n];
        var lat = new float[n];
        var temp = new float[n];
        var peak = new float[n];
        var hotGaps = new List<float>();
        var coolGaps = new List<float>();
        var coolingSince = new float[n];
        for (int i = 0; i < n; i++) coolingSince[i] = -1f;
        int coolings = 0, cooled = 0;
        int samples = 0, hotSamples = 0, overheatSamples = 0;
        // Long enough for a car that gets hot late to cool again: that takes about 45 s (Daytona races, 2026-12-27).
        const float seconds = 210f;
        int steps = Mathf.RoundToInt(seconds / Time.fixedDeltaTime);
        for (int s = 0; s < steps; s++)
        {
            StepAll(sim, null);
            if (s % 10 != 0) continue;
            for (int i = 0; i < n; i++)
            {
                d[i] = CentreD(sim, sim.cars[i]);
                lat[i] = (float)latP.GetValue(sim.cars[i].spline);
                temp[i] = ((Behaviour)sim.cars[i].pvc).enabled ? (float)tempP.GetValue(sim.cars[i].pvc) : float.NaN;
                if (temp[i] > peak[i]) peak[i] = temp[i];
            }
            for (int i = 0; i < n; i++)
            {
                if (sim.cars[i].player || float.IsNaN(temp[i])) continue;
                samples++;
                bool cooling = (bool)coolingP.GetValue(sim.cars[i].racing);
                if (cooling && coolingSince[i] < 0f) { coolingSince[i] = sim.t; coolings++; }
                else if (!cooling && coolingSince[i] >= 0f) { coolingSince[i] = -1f; cooled++; }
                float cover = (float)coverP.GetValue(sim.cars[i].pvc);
                float v = (float)speedP.GetValue(sim.cars[i].pvc);
                coverSum += cover;
                shareSum += Draftmaster.Sim.EngineTemp.SpeedShare(v, plateMps);
                mphSum += v * 2.237f;
                if (cover > Draftmaster.Sim.EngineTemp.HoldCover) heatingSamples++;
                if (temp[i] >= hotC) hotSamples++;
                if (temp[i] > overheatC) overheatSamples++;
                float best = float.MaxValue;
                for (int j = 0; j < n; j++)
                {
                    if (j == i || Mathf.Abs(lat[j] - lat[i]) > InLineLateral) continue;
                    float g = Mathf.Repeat(d[j] - d[i], sim.lap);
                    if (g > 0.5f && g < 20f && g < best) best = g;
                }
                if (best == float.MaxValue) continue;
                if (!cooling) coolGaps.Add(best);
                else if (sim.t - coolingSince[i] >= BackOffSeconds) hotGaps.Add(best);
            }
        }

        float Mean(List<float> g) { float m = 0f; foreach (var x in g) m += x; return g.Count > 0 ? m / g.Count : float.NaN; }
        var sorted = new List<float>(peak);
        sorted.Sort();
        string report = $"[EngineTempSim] {TrackId}, {seconds:0} s of racing: peak engine temp per car min {sorted[0]:0.0} median {sorted[n / 2]:0.0} max {sorted[n - 1]:0.0} C" +
                        $"\n  hot (>= {hotC} C) {100f * hotSamples / Mathf.Max(1, samples):0.0}% of car-samples, overheating (> {overheatC} C) {100f * overheatSamples / Mathf.Max(1, samples):0.0}%" +
                        $"\n  in line, gap to the car ahead: cooling {Mean(hotGaps):0.00} m ({hotGaps.Count}), not {Mean(coolGaps):0.00} m ({coolGaps.Count}); " +
                        $"backed off {coolings} times, cooled and back in line {cooled}" +
                        $"\n  mean speed {mphSum / Mathf.Max(1, samples):0.0} mph (plate {plateMps * 2.237f:0.0}), speed share {shareSum / Mathf.Max(1, samples):0.000}, " +
                        $"radiator cover {coverSum / Mathf.Max(1, samples):0.000}, closer than the hold distance {100f * heatingSamples / Mathf.Max(1, samples):0.0}%" +
                        $"\n  contacts: {sim.contacts.Count}";
        Debug.Log(report);
        TestContext.WriteLine(report);
        Assert.Greater(samples, 1000, "Too few samples to judge. " + report);
        // Pushing heats the engines: the pack warms up, and the cars that push longest run hot inside three laps.
        Assert.Greater(sorted[n / 2], Draftmaster.Sim.EngineTemp.NormalC + 5f, "Pushing never warmed the engines up. " + report);
        Assert.GreaterOrEqual(sorted[n - 1], hotC, "Nobody pushed long enough to run hot. " + report);
        // A hot car backs off the bumper: it does not sit pushing into an overheat.
        Assert.Less((float)overheatSamples / samples, 0.05f, "Cars sit overheating in the pack. " + report);
        Assert.Greater(hotGaps.Count, 50, "Too few samples of a car backing off to judge. " + report);
        Assert.Greater(Mean(hotGaps), Mean(coolGaps) + 1f, "A hot car runs as close to the car ahead as a cool one. " + report);
        Assert.Greater(cooled, 0, "No car that backed off ever cooled down again. " + report);
    }

    // ---- The field ----

    internal Sim Build(bool laneControls, int fieldCars = FieldCars, int playerSlot = PlayerSlot)
    {
        UnityEngine.Random.InitState(s_seed);   // the brains roll reaction times and the like: the same roll every run
        var calib = Runtime("AIPaceCalibration").GetMethod("ApplyFor");
        calib.Invoke(null, new object[] { TrackId });
        var raceStart = Runtime("RaceStart");
        raceStart.GetMethod("ResetToDefault").Invoke(null, null);
        SetPhase("Formation");

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Resources/TrackPackages/{TrackId}.prefab");
        Assert.IsNotNull(prefab, $"track package missing for {TrackId}");
        _package = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        var envType = Runtime("TrackEnvironmentBuilder");
        var env = _package.GetComponentInChildren(envType, true);
        if (env != null) envType.GetMethod("Build").Invoke(env, null);
        Physics2D.SyncTransforms();
        Runtime("GrassEscapeBand").GetMethod("ClearCache").Invoke(null, null);

        var trackType = Runtime("TrackBuilder");
        var splineType = Runtime("SplineDriver");
        var racingType = Runtime("AIRacingBehaviour");
        var pvcType = Runtime("PlayerVehicleController");
        var inputType = Runtime("SplineInputDriver");
        var fcType = Runtime("FormationController");
        var track = (Component)_package.GetComponentInChildren(trackType, true);
        Assert.IsNotNull(track, "package has no TrackBuilder");
        var info = trackType.GetField("track").GetValue(track);
        float sf = (float)info.GetType().GetField("startFinishDistance").GetValue(info);
        var vehicleInfo = Resources.Load("Vehicles/Cup24");
        Assert.IsNotNull(vehicleInfo, "No Cup24 VehicleInfo.");
        float aiPace = (float)Runtime("TrackConditions").GetField("AiPaceMultiplier").GetValue(null);

        var sim = new Sim();

        // The oval lane director and the caution watch, as they bootstrap themselves in the game.
        var laneDirType = Runtime("OvalLaneDirector");
        var laneGo = new GameObject("OvalLaneDirector");
        _spawned.Add(laneGo);
        var laneDir = laneGo.AddComponent(laneDirType);
        Call(laneDir, "Awake");
        sim.laneDirector = Step(laneDir);
        var watchGo = new GameObject("CautionWatch");
        _spawned.Add(watchGo);
        sim.watch = watchGo.AddComponent(Runtime("CautionWatch"));
        Call(sim.watch, "Awake");

        int total = fieldCars + 1;
        sim.playerIndex = playerSlot;
        for (int slot = 0; slot < total; slot++)
        {
            bool player = slot == playerSlot;
            var go = new GameObject(player ? "Player" : $"AI{slot:D2}");
            _spawned.Add(go);
            var spline = go.AddComponent(splineType);
            Set(spline, "track", track);
            Set(spline, "vehicleInfo", vehicleInfo);
            Set(spline, "loop", true);
            Set(spline, "spawnInPit", false);
            Set(spline, "spriteFacesUp", false);
            Set(spline, "angleOffsetDeg", 180f);
            Set(spline, "speed", FormationMph / 2.237f);
            Set(spline, "qualifyingPosition", player ? 0 : slot);
            Set(spline, "startLanes", true);
            if (!player)
            {
                // GridSpawner's AI: the ratings spread the pace a little.
                Set(spline, "cornerSpeedScale", 0.95f);
                float pace = 0.97f + 0.03f * ((slot * 7) % 11) / 10f;
                Set(spline, "paceMultiplier", pace * aiPace);
            }
            Component racing = null, input = null;
            if (!player)
            {
                racing = go.AddComponent(racingType);
                Set(racing, "mistakeProbabilityPerSecond", 0f);
            }
            var pvc = go.AddComponent(pvcType);
            Set(pvc, "vehicleInfo", vehicleInfo);
            Set(pvc, "track", track);
            Set(pvc, "spriteFacesUp", false);
            Set(pvc, "angleOffsetDeg", 180f);
            Set(pvc, "grassTrails", false);
            Set(pvc, "enableWheelspin", false);
            Set(pvc, "externalInput", true);   // the player's too until Start: the human's bought parts (PlayerCarBuild) left off
            Set(pvc, "damageImpairsHandling", false);
            Set(pvc, "surfaceSpray", false);
            Set(pvc, "impactDebris", false);
            if (!player) Set(pvc, "corneringStiffness", 15f);   // GridSpawner.aiCorneringStiffness; the player's own car keeps its own
            if (!player)
            {
                input = go.AddComponent(inputType);
                Set(input, "steerGain", 1.5f);   // GridSpawner.aiSteerGain / aiSpeedGain, which AIHandover passes too
                Set(input, "speedGain", 2f);
            }

            Call(spline, "Awake");
            if (!player)
            {
                Call(spline, "OnEnable");
                _enabled.Add(spline);
                Call(racing, "Awake");
                racingType.GetMethod("SetBasePace").Invoke(racing, new object[] { (float)splineType.GetField("paceMultiplier").GetValue(spline) / aiPace });
                Call(input, "Awake");
            }
            Call(pvc, "Start");
            Call(spline, "Start");
            sim.lap = (float)splineType.GetProperty("TrackLength").GetValue(spline);
            Assert.Greater(sim.lap, 100f, "The AI brain never built its spline.");
            int row = slot / 2;
            float slotD = Mathf.Repeat(sf - 40f - row * RowGap, sim.lap);
            if (player)
            {
                HandToAuto(go, spline, pvc, slotD, sim.lap);
                racing = go.GetComponent(racingType);
                input = go.GetComponent(inputType);
                Set(racing, "mistakeProbabilityPerSecond", 0f);
                if (laneControls) Set(racing, "playerLane", slot % 2 == 0 ? -1 : 1);   // DriveModeController.UpdateLanes: its own side
            }
            // On its grid slot - for the player's car, where its formation lap on Auto has brought it.
            Set(spline, "startDistance", slotD);
            splineType.GetMethod("PlaceAtStartDistance").Invoke(spline, null);
            if (!player) Call(input, "OnEnable");

            Component fc;
            if (player)
            {
                // Auto from the grid: DriveModeController -> AIHandover.ToAI (the brain and the input driver on the car's
                // dynamic model), then FormationController.TakeOver(dynamicModel) with the car's grid slot.
                fc = (Component)fcType.GetMethod("TakeOver").Invoke(null, new object[] { spline, slot, true });
                Assert.IsNotNull(fc, "TakeOver refused the player's car on the formation lap");
                Call(fc, "Awake");
                Call(fc, "OnEnable");
                // Kinematic behind the safety car: the model and its driver switched off, as the game would see it.
                if (!((Behaviour)pvc).enabled) Call(pvc, "OnDisable");
                if (!((Behaviour)input).enabled) Call(input, "OnDisable");
            }
            else
            {
                fc = go.AddComponent(fcType);
                Set(fc, "kinematic", false);
                Call(fc, "Awake");
                Call(fc, "OnEnable");
            }
            _enabled.Add(fc);
            _enabled.Add(pvc);
            // Already on its column, as the pace lap leaves it at the line.
            float column = (slot % 2 == 0 ? -1f : 1f) * (float)fcType.GetField("columnHalfOffset").GetValue(fc);
            fcType.GetField("_lateral", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(fc, column);
            Set(spline, "tacticalLateralOffset", column);
            splineType.GetMethod("PlaceAtStartDistance").Invoke(spline, null);

            var car = new Car { name = go.name, player = player, spline = spline, racing = racing, pvc = pvc, input = input, fc = fc };
            car.steps = new[] { Step(fc), Step(racing), Step(input), Step(pvc), Step(spline) };
            car.stepOwners = new[] { (Behaviour)fc, (Behaviour)racing, (Behaviour)input, (Behaviour)pvc, (Behaviour)spline };
            car.pvcWasOn = ((Behaviour)pvc).enabled;
            car.inputWasOn = ((Behaviour)input).enabled;
            sim.cars.Add(car);
        }
        AIRunLog.Current?.Begin(sim.cars.ConvertAll(c => c.spline));
        return sim;
    }

    // The player's car as the human has it on the formation lap - its SplineDriver off, the dynamic model driving, rolling at
    // pace speed round turn 1, HandoverTurnDeg round the lap from its grid slot - handed to Auto the way
    // DriveModeController.EnterAuto does it: GridSpawner's corner scale, AIHandover.ToAI (brain, racing AI and input driver
    // onto the car's own dynamic model), then FormationController.TakeOver(dynamicModel). On the phone that is the lane
    // controls taking the car as it comes off pit road onto the formation lap, or the player pressing AUTO anywhere round
    // it. The car then runs the rest of the formation lap kinematically to its slot (Build puts it there).
    void HandToAuto(GameObject go, Component spline, Component pvc, float slotD, float lap)
    {
        var splineType = spline.GetType();
        var tangent = splineType.GetMethod("MainTangentWorldDeg");
        float Heading(float d) => (float)tangent.Invoke(spline, new object[] { d });
        float slotHeading = Heading(slotD);
        float handoverD = slotD;
        for (float ahead = 10f; ahead < lap; ahead += 10f)
        {
            handoverD = Mathf.Repeat(slotD + ahead, lap);
            if (Mathf.Abs(Mathf.DeltaAngle(Heading(handoverD), slotHeading)) >= HandoverTurnDeg) break;
        }
        Set(spline, "startDistance", handoverD);
        splineType.GetMethod("PlaceAtStartDistance").Invoke(spline, null);
        pvc.GetType().GetMethod("SeedPose").Invoke(pvc, new object[] { (Vector2)go.transform.position, Heading(handoverD), FormationMph / 2.237f });
        Set(pvc, "externalInput", false);   // the human's
        ((Behaviour)spline).enabled = false;
        Call(pvc, "OnEnable");              // the human's car: an obstacle, its brain out of the field

        Set(spline, "cornerSpeedScale", 0.95f);   // EnterAuto: GridSpawner.aiCornerSpeedScale
        bool taken = (bool)Runtime("AIHandover").GetMethod("ToAI").Invoke(null, new object[] { go, 1.5f, 2f });
        Assert.IsTrue(taken, "AIHandover.ToAI refused the player's car.");
        // Edit mode runs no Awake / OnEnable / OnDisable for what ToAI adds and switches: run them as the game would.
        Call(pvc, "OnDisable");
        Call(spline, "OnEnable");
        _enabled.Add(spline);
        Call(go.GetComponent(Runtime("AIRacingBehaviour")), "Awake");
        var input = go.GetComponent(Runtime("SplineInputDriver"));
        Call(input, "Awake");
        Call(input, "OnEnable");
        Call(pvc, "OnEnable");
    }

    // The formation brain brings the two-wide field to the line at pace speed (kinematic, under the "safety car").
    internal void RunFormation(Sim sim, float seconds)
    {
        int steps = Mathf.RoundToInt(seconds / Time.fixedDeltaTime);
        for (int s = 0; s < steps; s++) StepAll(sim, null);
        sim.contacts.Clear();
        sim.touching.Clear();
    }

    internal void Green(Sim sim)
    {
        SetPhase("Green");
        foreach (var c in sim.cars) { SyncEnable(c); c.maxDecel = 0f; c.maxBrake = 0f; c.decel = 0f; }
        sim.t = 0f;
        SetGreenClock(0f);
    }

    internal void Caution(Sim sim, List<Car> order)
    {
        var running = new List<Transform>();
        foreach (var c in order) running.Add(c.spline.transform);
        var stopped = new List<Transform>();
        foreach (var w in sim.wreck) stopped.Add(w.transform);
        var begin = Runtime("CautionLineup").GetMethod("Begin", new[] { typeof(IList<Transform>), typeof(IEnumerable<Transform>), typeof(float), typeof(float) });
        Assert.IsNotNull(begin, "CautionLineup.Begin(running order) is gone.");
        begin.Invoke(null, new object[] { running, stopped, 3f, 30f });
        SetPhase("Caution");
        foreach (var c in sim.cars) SyncEnable(c);
        sim.t = 0f;
    }

    internal void Run(Sim sim, float seconds, StringBuilder log, string label)
    {
        int steps = Mathf.RoundToInt(seconds / Time.fixedDeltaTime);
        for (int s = 0; s < steps; s++) StepAll(sim, label != null && s % 25 == 0 ? log : null, label);
    }

    void StepAll(Sim sim, StringBuilder log, string label = null)
    {
        float dt = Time.fixedDeltaTime;
        sim.t += dt;
        if (IsPhase("Green")) SetGreenClock(sim.t);
        sim.laneDirector();
        sim.clock += dt;
        Runtime("CautionWatch").GetMethod("Tick").Invoke(sim.watch, new object[] { sim.clock });
        foreach (var c in sim.cars)
            for (int k = 0; k < c.steps.Length; k++)
            {
                if (!c.stepOwners[k].enabled) continue;   // Unity steps only enabled behaviours
                c.steps[k]();
                SyncEnable(c);
            }
        foreach (var w in sim.wreck) { Set(w, "aiMaxSpeedMph", 0f); Call(w, "FixedUpdate"); }
        AIRunLog.Current?.Step();

        var speed = Runtime("PlayerVehicleController").GetProperty("SpeedMps");
        var brake = Runtime("SplineInputDriver").GetProperty("LastBrake");
        foreach (var c in sim.cars)
        {
            // Dynamic: the model's speed; kinematic (PVC off behind the safety car): the spline's.
            bool dyn = ((Behaviour)c.pvc).enabled;
            float v = dyn ? (float)speed.GetValue(c.pvc) : (float)Runtime("SplineDriver").GetProperty("CurrentMph").GetValue(c.spline) / 2.237f;
            // The speed's source changes as the car goes between the dynamic model and the spline: start again.
            if (dyn != c.wasDyn) { c.prevMps = -1f; c.decel = 0f; c.wasDyn = dyn; }
            if (c.prevMps >= 0f)
            {
                float a = (c.prevMps - v) / dt;
                c.decel = Mathf.Lerp(c.decel, a, Mathf.Clamp01(dt / 0.2f));   // ~0.2 s average: a stamp, not a one-step blip
                if (c.decel > c.maxDecel) { c.maxDecel = c.decel; c.maxDecelAt = sim.t; }
            }
            c.prevMps = v;
            if (dyn && ((Behaviour)c.input).enabled) c.maxBrake = Mathf.Max(c.maxBrake, (float)brake.GetValue(c.input));
        }

        // Contacts between running cars (and with the wreck), from the transforms.
        int n = sim.cars.Count, m = n + sim.wreck.Count;
        Transform T(int i) => i < n ? sim.cars[i].spline.transform : sim.wreck[i - n].transform;
        for (int a = 0; a < n; a++)
        for (int b = a + 1; b < m; b++)
        {
            Vector2 pa = T(a).position, pb = T(b).position;
            long key = (long)a * 1000 + b;
            if ((pa - pb).sqrMagnitude > 64f || !Overlap(pa, Facing(T(a)), pb, Facing(T(b)))) { sim.touching.Remove(key); continue; }
            if (!sim.touching.Add(key)) continue;
            sim.contacts.Add($"t{sim.t:0.00} {T(a).name} x {T(b).name}");
        }

        if (s_cautionTrace != null && label == "caution" && sim.t < 0.3f)
        {
            var fcT = Runtime("FormationController");
            var sdT = Runtime("SplineDriver");
            foreach (var c in sim.cars)
            {
                if (c.decel < 3f) continue;
                object P(string n) => fcT.GetProperty(n).GetValue(c.fc);
                s_cautionTrace.Append((
                    $"\n    t{sim.t:0.00} {c.name} v {c.prevMps * 2.237f:0.0} decel {c.decel:0.0} mode {P("DbgMode")} gap {(float)P("DbgGap"):0.0} safe {(float)P("DbgSafeClearance"):0.0} " +
                    $"closing {(float)P("DbgClosingMph"):0.0} cap {Mathf.Min(999f, (float)P("DbgCap")):0} lat {(float)sdT.GetProperty("LateralOnTrack").GetValue(c.spline):0.0} " +
                    $"tac {(float)sdT.GetField("tacticalLateralOffset", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(c.spline):0.0}"));
            }
        }
        if (s_trace != null && sim.t < 1.2f && label != null)
        {
            var tc = sim.cars[Mathf.Min(s_traceCar, sim.cars.Count - 1)];
            var sd = Runtime("SplineDriver");
            var inp = Runtime("SplineInputDriver");
            s_trace.Append($"\n    {label} t{sim.t:0.00} {tc.name} v {tc.prevMps * 2.237f:0.0} decel {tc.decel:0.0} cap {Mathf.Min(999f, (float)sd.GetProperty("SpeedLimitMph").GetValue(tc.spline)):0} " +
                           $"cmd {(float)sd.GetProperty("CurrentMph").GetValue(tc.spline):0.0} desired {(float)sd.GetProperty("DesiredMph").GetValue(tc.spline):0} " +
                           $"thr {(float)inp.GetProperty("LastThrottle").GetValue(tc.input):0.00} brk {(float)inp.GetProperty("LastBrake").GetValue(tc.input):0.00} " +
                           $"hold {sd.GetProperty("LaunchHolding")?.GetValue(tc.spline)} pvcOn {((Behaviour)tc.pvc).enabled}");
        }
        if (log != null)
        {
            log.Append($"\n  {label} t{sim.t:0.0}:");
            foreach (var c in sim.cars)
                log.Append($" {c.name}:{c.prevMps * 2.237f:0}");
        }
    }

    // Edit mode runs no OnEnable / OnDisable when FormationController switches a car between its dynamic model and the
    // kinematic spline (the green, a caution): run them here, as the game would.
    static void SyncEnable(Car c)
    {
        bool pvcOn = ((Behaviour)c.pvc).enabled, inputOn = ((Behaviour)c.input).enabled;
        if (pvcOn != c.pvcWasOn) Call(c.pvc, pvcOn ? "OnEnable" : "OnDisable");
        if (inputOn != c.inputWasOn) Call(c.input, inputOn ? "OnEnable" : "OnDisable");
        c.pvcWasOn = pvcOn;
        c.inputWasOn = inputOn;
    }

    // ---- Measures ----

    float CentreD(Sim sim, Car c) => (float)Runtime("SplineDriver").GetProperty("CentreDistanceOnTrack").GetValue(c.spline);

    // Leader first, by distance round the lap from the back of the field.
    internal List<Car> RunningOrder(Sim sim)
    {
        var order = new List<Car>(sim.cars);
        float refD = CentreD(sim, sim.cars[sim.cars.Count - 1]) - 200f;
        order.Sort((a, b) => Mathf.Repeat(CentreD(sim, b) - refD, sim.lap).CompareTo(Mathf.Repeat(CentreD(sim, a) - refD, sim.lap)));
        return order;
    }

    // Stopped cars well behind the last car of the field: the reason for the caution, nobody's problem for a lap.
    internal void PlaceWreckBehindTheField(Sim sim, int count)
    {
        var splineType = Runtime("SplineDriver");
        var order = RunningOrder(sim);
        float back = CentreD(sim, order[order.Count - 1]) - 400f;
        var proto = sim.cars[0].spline;
        for (int k = 0; k < count; k++)
        {
            var go = new GameObject($"Wreck{k}");
            _spawned.Add(go);
            var s = go.AddComponent(splineType);
            Set(s, "track", splineType.GetField("track").GetValue(proto));
            Set(s, "vehicleInfo", splineType.GetField("vehicleInfo").GetValue(proto));
            Set(s, "loop", true);
            Set(s, "spawnInPit", false);
            Set(s, "spriteFacesUp", false);
            Set(s, "angleOffsetDeg", 180f);
            Set(s, "speed", 0f);
            Set(s, "aiMaxSpeedMph", 0f);
            Call(s, "Awake");
            Call(s, "OnEnable");
            _enabled.Add(s);
            Call(s, "Start");
            Set(s, "startDistance", Mathf.Repeat(back - k * 6f, sim.lap));
            Set(s, "lateralOffset", -3f + 3f * k);
            splineType.GetMethod("PlaceAtStartDistance").Invoke(s, null);
            sim.wreck.Add(s);
        }
    }

    string Report(Sim sim, string what, StringBuilder log, float behindOf)
    {
        var sb = new StringBuilder($"[AutoFlagSim] {TrackId} {what}: {sim.contacts.Count} contacts");
        var order = RunningOrder(sim);
        sb.Append("\n  hardest braking (m/s^2 over ~0.2 s, at s; peak brake input), running order:");
        for (int k = 0; k < order.Count; k++)
        {
            var c = order[k];
            sb.Append($"\n    P{k + 1} {c.name}{(c.player ? " (Auto)" : "")}: {c.maxDecel:0.0} at {c.maxDecelAt:0.0}, brake {c.maxBrake:0.00}, now {c.prevMps * 2.237f:0} mph");
        }
        if (sim.contacts.Count > 0) sb.Append("\n  contacts: ").Append(string.Join("; ", sim.contacts));
        sb.Append("\n  speeds (mph) every 0.5 s:").Append(log);
        return sb.ToString();
    }

    // ---- Helpers ----

    static void SetPhase(string phase)
    {
        var rs = Runtime("RaceStart");
        var phaseType = rs.GetNestedType("Phase");
        rs.GetProperty("Current").SetValue(null, Enum.Parse(phaseType, phase));
    }

    static bool IsPhase(string phase)
    {
        var rs = Runtime("RaceStart");
        return rs.GetProperty("Current").GetValue(null).ToString() == phase;
    }

    static void SetGreenClock(float t)
    {
        var f = Runtime("RaceStart").GetField("<GreenTime>k__BackingField", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.IsNotNull(f, "RaceStart.GreenTime is gone.");
        f.SetValue(null, AIRunLog.Current != null ? AIRunLog.GreenTimeAt(t) : Time.time - t);
    }

    static Vector2 Facing(Transform tf)
    {
        float deg = (tf.eulerAngles.z - 180f) * Mathf.Deg2Rad;
        return new Vector2(Mathf.Cos(deg), Mathf.Sin(deg));
    }

    static bool Overlap(Vector2 pa, Vector2 fa, Vector2 pb, Vector2 fb)
    {
        Vector2 sa = new Vector2(-fa.y, fa.x), sb = new Vector2(-fb.y, fb.x);
        Vector2 d = pb - pa;
        foreach (var axis in new[] { fa, sa, fb, sb })
        {
            float ra = HalfLength * Mathf.Abs(Vector2.Dot(fa, axis)) + HalfWidth * Mathf.Abs(Vector2.Dot(sa, axis));
            float rb = HalfLength * Mathf.Abs(Vector2.Dot(fb, axis)) + HalfWidth * Mathf.Abs(Vector2.Dot(sb, axis));
            if (Mathf.Abs(Vector2.Dot(d, axis)) > ra + rb) return false;
        }
        return true;
    }

    static Action Step(Component c)
    {
        var mi = c.GetType().GetMethod("FixedUpdate", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        Assert.IsNotNull(mi, $"{c.GetType().Name}.FixedUpdate is gone.");
        return (Action)Delegate.CreateDelegate(typeof(Action), c, mi);
    }

    static void Set(object target, string field, object value)
    {
        var f = target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.IsNotNull(f, $"{target.GetType().Name}.{field} is gone.");
        f.SetValue(target, value);
    }

    static void Call(object target, string method)
    {
        var mi = target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
        mi?.Invoke(target, null);
    }
}
