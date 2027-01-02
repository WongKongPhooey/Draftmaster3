using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using UnityEngine;

// The before/after check for cleaning up the race AI: short seeded sims on the headless harnesses, each compared with a
// recording of itself in Tools/AIRecordedRuns. A cleanup changes nothing the cars do, so every run must match; a mismatch
// names the first step and car that differ. How to run it and refresh it: Docs/AI-Cleanup.md.
public class AIRecordedRunTests
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    // What is recorded, and how often (steps, 50 a second) the committed file has a row.
    static readonly (string name, int every)[] Runs =
    {
        ("formation-WatkinsGlen", 200),   // pit boxes -> pace lap -> green
        ("caution-Daytona", 250),         // pit boxes -> green -> full-course caution, four stops while pit road is open -> restart
        ("caution-FortWorth", 250),
        ("green-Daytona", 50),            // the dynamic field: two-wide to the green, traffic, the caution flag
        ("green-FortWorth", 50),
        ("green-WatkinsGlen", 50),
        ("wreck-WatkinsGlen", 25),        // the dynamic field round a wreck that fills the road, under green
        ("pitstop-Daytona", 25),          // two dynamic cars stopping in neighbouring boxes, under green
        ("pitstop-FortWorth", 25),
        ("pitstop-WatkinsGlen", 25),
    };

    public static IEnumerable<string> Names() { foreach (var r in Runs) yield return r.name; }

    static string BaselinePath(string name) => Path.Combine(Root, "Tools", "AIRecordedRuns", name + ".csv");
    static string LocalPath(string file) => Path.Combine(Root, "Library", "AIRecordedRuns", file);
    static string Root => Path.GetDirectoryName(Application.dataPath);

    [Explicit("The recordings are from 2026-12-08 and the AI has changed since: record again just before a clean-up that must change nothing, then compare.")]
    [TestCaseSource(nameof(Names))]
    public void MatchesTheRecording(string name)
    {
        string path = BaselinePath(name);
        Assert.IsTrue(File.Exists(path), $"No recording at {path}: run AIRecordedRunRefresh.Record (Docs/AI-Cleanup.md).");
        string was = File.ReadAllText(path);

        var log = Record(name, out var simError);
        string now = log.ToText();
        Directory.CreateDirectory(LocalPath(""));
        File.WriteAllText(LocalPath(name + ".now.csv"), now);

        string diff = AIRunLog.Compare(was, now, out bool sameBits);
        if (diff != null)
        {
            string exactly = log.FirstStepFrom(LocalPath(name + ".steps.txt"), was);
            string report = $"{name}: {diff}{(exactly != null ? "\n  " + exactly : "")}\n  was {path}\n  now {LocalPath(name + ".now.csv")}";
            if (simError != null) report += "\n  and the sim itself failed: " + simError.Message;
            Assert.Fail(report);
        }
        if (simError != null) throw new Exception("The run matches as far as it went, but the sim failed.", simError);
        log.SaveEveryStep(LocalPath(name + ".steps.txt"), was);
        string ok = $"[AIRecordedRun] {name}: {log.Steps} steps, {log.cars.Count} cars, " +
                    (sameBits ? "the same to the last bit." : "the same as rounded in the file, but not to the last bit - the arithmetic changed somewhere.");
        Debug.Log(ok);
        TestContext.WriteLine(ok);
    }

    // ---- The runs ----

    // Runs one of the sims with the recorder on. `simError`: what the sim's own asserts had to say.
    public static AIRunLog Record(string name, out Exception simError)
    {
        int every = 0;
        foreach (var r in Runs) if (r.name == name) every = r.every;
        Assert.Greater(every, 0, $"No run called {name}.");
        string kind = name.Substring(0, name.IndexOf('-')), track = name.Substring(name.IndexOf('-') + 1);

        // A road already in the open scene would be in the sim's physics queries with the one it builds.
        var strays = UnityEngine.Object.FindObjectsByType(AIRunLog.Type("TrackBuilder"), FindObjectsSortMode.None);
        foreach (Component s in strays)
            Assert.IsNull(s.GetType().GetField("track").GetValue(s), $"Close the scene or prefab with the track in it ({s.name}) and run again.");

        var log = new AIRunLog(name, every);
        simError = null;
        using (new Pinned(kind == "wreck" ? "" : track))   // that sim is written for a car with no track's tuning on it
        {
            AIRunLog.Current = log;
            try
            {
                switch (kind)
                {
                    case "formation": Formation(track); break;
                    case "caution": Caution(track, log); break;
                    case "green": GreenRunning(track); break;
                    case "wreck": Wreck(track); break;
                    case "pitstop": PitStop(track); break;
                    default: throw new ArgumentException(name);
                }
                Covers(kind, track, log);
            }
            catch (Exception e) { simError = e is TargetInvocationException t && t.InnerException != null ? t.InnerException : e; }
            finally { AIRunLog.Current = null; }
        }
        return log;
    }

    // Each run still does what it is there to record.
    static void Covers(string kind, string track, AIRunLog log)
    {
        string phases = log.Phases;
        switch (kind)
        {
            case "formation":
                Assert.AreEqual("FG", phases, "from the pace lap to the green");
                break;
            case "caution":
                Assert.AreEqual("FGCG", phases, "the pace lap, the green, a caution and the restart");
                Assert.AreEqual(Stopping.Length, log.CarsSeen('C', 's', 1), "cars that stopped under the caution (the first is the safety car)");
                break;
            case "green":
                Assert.AreEqual(track == "WatkinsGlen" ? "FG" : "FGC", phases);
                break;
            case "pitstop":
                Assert.AreEqual(2, log.CarsSeen('G', 's'), "cars that stopped");
                break;
        }
    }

    const int FieldCars = 16;

    static void Formation(string track)
    {
        var h = new FormationLapSimTests();
        try { Assert.IsTrue(h.Run(track, FieldCars).wentGreen, "never went green"); }
        finally { h.Despawn(); }
    }

    // The dynamic field with the player's car on Auto in it.
    static void GreenRunning(string track)
    {
        var h = new AutoPlayerFlagSimTests { TrackId = track };
        try
        {
            var sim = h.Build(track == "FortWorth", FieldCars - 1);
            h.RunFormation(sim, 6f);
            h.Green(sim);
            h.Run(sim, 30f, null, null);
            if (track == "WatkinsGlen") return;   // full-course cautions are for the ovals
            h.PlaceWreckBehindTheField(sim, 3);
            h.Caution(sim, h.RunningOrder(sim));
            h.Run(sim, 8f, null, null);
        }
        finally { h.Despawn(); }
    }

    static void Wreck(string track)
    {
        var h = new WreckEscapeGreenSimTests();
        try { h.APileUpAcrossTheRoadIsDrivenRoundUnderGreen(track, true); }
        finally { h.Despawn(); }
    }

    static void PitStop(string track)
    {
        bool far = track == "FortWorth";   // the follower's box first; elsewhere the leader's
        AdjacentBoxStopSimTests.Run(track, far ? new[] { 19, 20 } : new[] { 20, 19 }, 38, (track == "WatkinsGlen" ? 9f : 6f) + 4.8f, 0f);
    }

    // The cars (by grid slot) that come in under the caution.
    static readonly int[] Stopping = { 4, 7, 10, 13 };

    // A pace lap out of the pit boxes to the green, 20 s at race pace, then a full-course caution as FullCourseCaution
    // throws it: the safety car out of the pits to pick up the leader, pit road open for one pass (four cars stop), the
    // field doubled up, and the restart. Kinematic cars, as FormationLapSimTests has them; the running order and the
    // caution are the game's own (RacePositionTracker, FullCourseCaution).
    static void Caution(string track, AIRunLog log)
    {
        var h = new FormationLapSimTests();
        Component tracker = null;
        Type trackerType = AIRunLog.Type("RacePositionTracker");
        try
        {
            Assert.IsTrue(h.Run(track, FieldCars).wentGreen, "never went green");
            Type splineType = AIRunLog.Type("SplineDriver"), fcType = AIRunLog.Type("FormationController"),
                 pscType = AIRunLog.Type("PitStopController"), directorType = AIRunLog.Type("FormationDirector"),
                 cautionType = AIRunLog.Type("FullCourseCaution"), laneType = AIRunLog.Type("OvalLaneDirector");
            var cars = h._lastCars;
            var scSpline = cars[0];
            var sc = scSpline.GetComponent("SafetyCar");
            var scStep = Step(sc);
            var director = (Component)directorType.GetProperty("Instance").GetValue(null);
            var directorStep = Step(director);
            var laneStep = Step(Find(h, laneType));
            var splineSteps = cars.ConvertAll(Step);
            var fcSteps = new List<Action>();
            foreach (var c in cars) { var fc = c.GetComponent(fcType); if (fc != null) fcSteps.Add(Step(fc)); }

            // Racing, two wide as the rows came to the green.
            var slotField = splineType.GetField("qualifyingPosition");
            for (int i = 1; i < cars.Count; i++)
            {
                splineType.GetField("aiMaxSpeedMph", All).SetValue(cars[i], 200f);
                splineType.GetField("tacticalLateralOffset", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(cars[i], ((int)slotField.GetValue(cars[i]) & 1) == 0 ? -2.2f : 2.2f);
            }
            float dt = Time.fixedDeltaTime;
            void Splines()
            {
                for (int i = 0; i < cars.Count; i++) if (i > 0 || scSpline.gameObject.activeSelf) splineSteps[i]();
                log.Step();
            }
            for (int s = 0; s < Mathf.RoundToInt(20f / dt); s++)
            {
                if (scSpline.gameObject.activeSelf) scStep();
                Splines();
            }
            // The safety car on to its place at the end of pit road, the field waiting where it is.
            for (int s = 0; s < Mathf.RoundToInt(120f / dt) && scSpline.gameObject.activeSelf; s++) { scStep(); splineSteps[0](); }

            // The running order.
            var go = new GameObject("RacePositionTracker");
            h._spawned.Add(go);
            tracker = go.AddComponent(trackerType);
            trackerType.GetField("track").SetValue(tracker, splineType.GetField("track").GetValue(scSpline));
            Call(tracker, "Awake");
            Call(tracker, "Start");
            OnlyTheseCars(tracker, cars);
            var trackerStep = Step(tracker, "Update");

            // Pit brains on the cars that will stop.
            var pscs = new List<Component>();
            foreach (var c in cars)
            {
                if (c == scSpline || Array.IndexOf(Stopping, (int)slotField.GetValue(c)) < 0) continue;
                var p = c.gameObject.AddComponent(pscType);
                Call(p, "Awake");
                Call(p, "Start");
                pscType.GetField("forcedPit", All).SetValue(p, false);
                pscType.GetField("tyreStops", All).SetValue(p, false);
                pscs.Add(p);
            }
            var pscSteps = pscs.ConvertAll(Step);

            // The caution.
            var caution = director.gameObject.AddComponent(cautionType);
            Call(caution, "Awake");
            Call(caution, "OnEnable");
            h._enabled.Add(caution);
            var cautionStep = Step(caution);
            trackerStep();
            Call(caution, "Declare");
            Assert.IsTrue(InPhase("Caution"), "the caution was not declared");
            foreach (var p in pscs) pscType.GetMethod("RequestStop").Invoke(p, null);

            float greenFor = 0f;
            for (int s = 0; s < Mathf.RoundToInt(900f / dt) && greenFor < 5f; s++)
            {
                if (InPhase("Green")) greenFor += dt;
                trackerStep();
                if (greenFor <= 0f) cautionStep();
                laneStep();
                foreach (var f in fcSteps) f();
                if (scSpline.gameObject.activeSelf) scStep();
                directorStep();
                foreach (var p in pscSteps) p();
                Splines();
            }
        }
        finally
        {
            h.Despawn();
            AIRunLog.Type("CautionLineup").GetMethod("End").Invoke(null, null);
            trackerType.GetProperty("Instance").GetSetMethod(true).Invoke(null, new object[] { null });
        }
    }

    // The tracker's field is every car tagged Vehicle in the open scenes too: only the sim's cars, and no looking again.
    static void OnlyTheseCars(Component tracker, List<Component> cars)
    {
        var mine = new HashSet<Transform>();
        foreach (var c in cars) mine.Add(c.transform);
        var entries = (System.Collections.IList)tracker.GetType().GetField("_entries", All).GetValue(tracker);
        var byTf = (System.Collections.IDictionary)tracker.GetType().GetField("_byTf", All).GetValue(tracker);
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            var tf = (Transform)entries[i].GetType().GetField("tf").GetValue(entries[i]);
            if (mine.Contains(tf)) continue;
            entries.RemoveAt(i);
            byTf.Remove(tf);
        }
        tracker.GetType().GetField("_refreshTimer", All).SetValue(tracker, 1e9f);
        Assert.AreEqual(cars.Count - 1, entries.Count, "cars in the running order");
    }

    // ---- The same start every time ----

    // The random roll, the track's tuning and the session, whatever the editor was left with; all put back afterwards.
    class Pinned : IDisposable
    {
        readonly UnityEngine.Random.State _random = UnityEngine.Random.state;
        readonly List<(FieldInfo field, object value)> _statics = new List<(FieldInfo, object)>();

        public Pinned(string track)
        {
            var conditions = AIRunLog.Type("TrackConditions");
            foreach (var f in conditions.GetFields(BindingFlags.Static | BindingFlags.Public))
                if (!f.IsLiteral && !f.IsInitOnly) _statics.Add((f, f.GetValue(null)));
            var session = AIRunLog.Type("RaceWeekend").GetField("Current");
            var mode = AIRunLog.Type("GameSession").GetField("CurrentMode");
            _statics.Add((session, session.GetValue(null)));
            _statics.Add((mode, mode.GetValue(null)));

            UnityEngine.Random.InitState(20261208);
            session.SetValue(null, Enum.Parse(session.FieldType, "Race"));
            mode.SetValue(null, Enum.Parse(mode.FieldType, "SinglePlayer"));
            conditions.GetMethod("Reset").Invoke(null, null);
            AIRunLog.Type("AIPaceCalibration").GetMethod("ApplyFor").Invoke(null, new object[] { track });
            AIRunLog.Type("RaceStart").GetMethod("ResetToDefault").Invoke(null, null);
            AIRunLog.Type("PitLane").GetMethod("Clear").Invoke(null, null);
        }

        public void Dispose()
        {
            UnityEngine.Random.state = _random;
            foreach (var (field, value) in _statics) field.SetValue(null, value);
            AIRunLog.Type("RaceStart").GetMethod("ResetToDefault").Invoke(null, null);
        }
    }

    // ---- Helpers ----

    static bool InPhase(string phase) => AIRunLog.Type("RaceStart").GetProperty("Current").GetValue(null).ToString() == phase;

    static Component Find(FormationLapSimTests h, Type type)
    {
        foreach (var go in h._spawned) if (go != null && go.TryGetComponent(type, out var c)) return c;
        Assert.Fail($"the sim has no {type.Name}");
        return null;
    }

    static Action Step(Component c) => Step(c, "FixedUpdate");
    static Action Step(Component c, string method)
    {
        var mi = c.GetType().GetMethod(method, All, null, Type.EmptyTypes, null);
        Assert.IsNotNull(mi, $"{c.GetType().Name}.{method} is gone.");
        return (Action)Delegate.CreateDelegate(typeof(Action), c, mi);
    }

    static void Call(Component c, string method)
    {
        var mi = c.GetType().GetMethod(method, All, null, Type.EmptyTypes, null);
        Assert.IsNotNull(mi, $"{c.GetType().Name}.{method} is gone.");
        mi.Invoke(c, null);
    }
}

// Not part of the check: making the recordings, and proving that a run repeats.
[Explicit("Makes the recordings AIRecordedRunTests compares with.")]
public class AIRecordedRunRefresh
{
    // Writes the recording over: only when the AI was meant to change (Docs/AI-Cleanup.md).
    [TestCaseSource(typeof(AIRecordedRunTests), nameof(AIRecordedRunTests.Names))]
    public void Record(string name)
    {
        var log = AIRecordedRunTests.Record(name, out var error);
        if (error != null) throw new Exception($"{name} was not recorded.", error);
        string dir = Path.Combine(Path.GetDirectoryName(Application.dataPath), "Tools", "AIRecordedRuns");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, name + ".csv"), log.ToText());
        Debug.Log($"[AIRecordedRun] {name} recorded: {log.Steps} steps, {log.cars.Count} cars, phases {log.Phases}, editor clock {Time.time}");
    }

    // Two runs of the same code, one after the other: the same at every step, to the last bit.
    [TestCaseSource(typeof(AIRecordedRunTests), nameof(AIRecordedRunTests.Names))]
    public void TwoRunsMatchExactly(string name)
    {
        var a = AIRecordedRunTests.Record(name, out var ea);
        var b = AIRecordedRunTests.Record(name, out var eb);
        string diff = AIRunLog.CompareExactly(a, b);
        string report = $"[AIRecordedRun] {name} twice: {a.Steps} steps, {a.cars.Count} cars, phases {a.Phases}: {diff ?? "the same to the last bit"}";
        Debug.Log(report);
        Assert.IsNull(diff, report);
        Assert.IsNull(ea, $"the first run failed: {ea}");
        Assert.IsNull(eb, $"the second run failed: {eb}");
    }
}
