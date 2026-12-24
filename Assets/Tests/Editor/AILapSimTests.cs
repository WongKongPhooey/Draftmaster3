using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

// The AI driving a real track, with no play mode.
//
// Play mode only ticks while the editor has focus, so nothing about how the AI actually drive can be checked
// over MCP — every controller change used to mean a human playtest. This builds one AI car exactly the way
// GridSpawner builds a practice car (SplineDriver brain, PlayerVehicleController physics, SplineInputDriver
// between them) on the real Watkins Glen package, and steps the three of them by hand the way a physics frame
// would. What comes out is lap times and a list of every moment the car left the surface or spun, by track
// position — the same things AIIncidentRecorder logs in a real session.
//
// Everything is by reflection: the runtime types live in Assembly-CSharp, which a test assembly can't reference.
public class AILapSimTests
{
    const string PackagePath = "Assets/Resources/TrackPackages/WatkinsGlen.prefab";

    GameObject _package;
    readonly List<GameObject> _cars = new List<GameObject>();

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

    [SetUp]
    public void SpawnTrack() => SpawnTrack(PackagePath);

    void SpawnTrack(string packagePath)
    {
        if (_package != null) UnityEngine.Object.DestroyImmediate(_package);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(packagePath);
        Assert.IsNotNull(prefab, $"track package missing at {packagePath}");
        _package = (GameObject)PrefabUtility.InstantiatePrefab(prefab);

        // Runoff/kerb polygons, so leaving the road puts the car on grass the way it does in a session.
        var envType = Runtime("TrackEnvironmentBuilder");
        var env = _package.GetComponentInChildren(envType, true);
        if (env != null) envType.GetMethod("Build").Invoke(env, null);
    }

    [TearDown]
    public void Despawn()
    {
        foreach (var c in _cars) if (c != null) UnityEngine.Object.DestroyImmediate(c);
        _cars.Clear();
        if (_package != null) UnityEngine.Object.DestroyImmediate(_package);
    }

    public struct Incident
    {
        public string type;
        public int lap;
        public float distance, speed, slip;
    }

    public class Result
    {
        public readonly List<float> lapTimes = new List<float>();
        public readonly List<Incident> incidents = new List<Incident>();
        public float maxSlip;
        public float topMph;        // fastest on the timed laps
        public float maxBrainGap;   // metres between the brain's track distance and where the car really is
        // The most the car ran right of (+) / left of (-) the line its brain planned, over the timed laps (m).
        public float maxRightOfLine, maxLeftOfLine;
        // How jerky the driving looks: the steering command's rate of change and the car's yaw acceleration,
        // RMS and 99th percentile over the timed laps. A car snapping straight out of a corner shows up as
        // yaw-acceleration spikes; a smooth driver unwinds the lock progressively.
        public float steerRateRms, steerRateP99, yawAccelRms, yawAccelP99;
        // How fast the body slip angle swings: a car fishtailing or snapping its nose back in line with its
        // direction of travel shows here even where the yaw rate itself looks tame.
        public float slipRateRms, slipRateP99;
        // Body slip through the corners (line radius under 400 m): what the eye reads as the car leaning in.
        public readonly List<float> cornerSlips = new List<float>();
        public readonly StringBuilder trace = new StringBuilder();
    }

    [Test]
    [Explicit("Diagnostic: step-by-step trace through one stretch of track, car lateral against the line and the edge.")]
    public void Trace()
    {
        var r = Drive(3, null, traceLap: 0, traceFrom: 3420f, traceTo: 3540f, pace: TopAIPace, lineFactor: -0.05f);
        Debug.Log("[LapSim] trace 3380-3620 lap 1\n" + r.trace);
        Despawn(); SpawnTrack();
        r = Drive(3, null, traceLap: 2, traceFrom: 2100f, traceTo: 2360f);
        Debug.Log("[LapSim] trace 2100-2360 lap 2\n" + r.trace);
    }

    [Test]
    [Explicit("Diagnostic: which track asset the package drives on, and the line's curvature through the 3,550 m kink.")]
    public void Geometry()
    {
        var trackType = Runtime("TrackBuilder");
        var track = _package.GetComponentInChildren(trackType, true);
        var info = (UnityEngine.Object)trackType.GetField("track").GetValue(track);
        var resource = Resources.Load("Tracks/WatkinsGlen");
        var sb = new StringBuilder($"[LapSim] geometry: package track = {AssetDatabase.GetAssetPath(info)} (id {info.GetInstanceID()}), " +
                                   $"Resources/Tracks/WatkinsGlen = {AssetDatabase.GetAssetPath(resource)} (id {(resource != null ? resource.GetInstanceID() : 0)})");

        var go = new GameObject("GeoCar"); _cars.Add(go);
        var splineType = Runtime("SplineDriver");
        var spline = go.AddComponent(splineType);
        Set(spline, "track", track);
        Set(spline, "vehicleInfo", Resources.Load("Vehicles/Cup24"));
        splineType.GetMethod("Rebuild").Invoke(spline, null);
        var samples = (System.Collections.IList)splineType.GetField("_mainSamples", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(spline);
        var lat = (float[])splineType.GetField("_lateralProfile", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(spline);
        var kappa = (float[])splineType.GetField("_curvatureProfile", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(spline);
        var prof = (float[])splineType.GetField("_speedProfile", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(spline);
        for (int i = 0; i < samples.Count; i++)
        {
            float d = (float)samples[i].GetType().GetField("distance").GetValue(samples[i]);
            if (d < 3500f || d > 3600f) continue;
            sb.Append($"\n  d{d,7:0.0} lat{lat[i],6:0.00} R{(kappa[i] > 1e-5f ? 1f / kappa[i] : 99999f),8:0} prof{prof[i] / 2.237f,6:0.0} m/s");
        }
        Debug.Log(sb.ToString());
    }

    [Test]
    [Explicit("Diagnostic: drives an AI car round Watkins Glen and prints lap times and every incident.")]
    public void WatkinsGlenLaps()
    {
        var r = Drive(laps: 4);
        Debug.Log(Report("[LapSim] Watkins Glen", r));
    }

    [Test]
    [Explicit("Diagnostic: the same laps on the authored (untrained) line, which is what a car without the trained line drives.")]
    public void WatkinsGlenLapsUntrained()
    {
        var r = Drive(laps: 4, trainedLine: false);
        Debug.Log(Report("[LapSim] Watkins Glen UNTRAINED line", r));
    }

    [Test]
    [Explicit("Diagnostic: sweeps the trained-line smoothing passes across the field's pace and line spread.")]
    public void SweepTrainedSmoothing()
    {
        var sb = new StringBuilder("[LapSim] trained smoothing sweep");
        foreach (int passes in new[] { 8, 16, 30, 60 })
        {
            int incidents = 0; float total = 0f; int laps = 0;
            foreach (float pace in new[] { 0.93f * 1.2f, TopAIPace })
            foreach (float lf in new[] { -0.05f, 0f, 0.08f })
            {
                var r = Drive(3, pace: pace, lineFactor: lf,
                              splineOverrides: new Dictionary<string, object> { { "trainedLineSmoothingPasses", passes } });
                incidents += r.incidents.Count;
                foreach (var t in r.lapTimes) { total += t; laps++; }
                Despawn(); SpawnTrack();
            }
            sb.Append($"\n  passes {passes}: {incidents} incidents over {laps} laps, avg lap {(laps > 0 ? total / laps : 0f):0.00}");
        }
        Debug.Log(sb.ToString());
    }

    [Test]
    [Explicit("Diagnostic: sweeps SplineInputDriver knobs and prints incidents and pace for each.")]
    public void Sweep()
    {
        var sb = new StringBuilder("[LapSim] sweep");
        foreach (float lookMax in new[] { 22f, 32f, 45f })
        foreach (float lookTime in new[] { 0.45f, 0.65f, 0.85f })
        foreach (float damping in new[] { 0.08f, 0.16f })
        {
            var r = Drive(4, new Dictionary<string, object>
            {
                { "lookaheadMax", lookMax }, { "lookaheadTime", lookTime }, { "steerDamping", damping },
            });
            float sum = 0f; foreach (var t in r.lapTimes) sum += t;
            sb.Append($"\n  max {lookMax} time {lookTime} damp {damping}: {r.incidents.Count} incidents, " +
                      $"avg lap {(r.lapTimes.Count > 0 ? sum / r.lapTimes.Count : 0f):0.00}, max slip {r.maxSlip:0.0}");
            Despawn(); SpawnTrack();
        }
        Debug.Log(sb.ToString());
    }

    [Test]
    [Explicit("Diagnostic: writes one race-pace lap of Watkins Glen, every physics step, to Temp/AISmoothTrace.csv.")]
    public void SmoothnessTrace()
    {
        var csv = new StringBuilder("d,v,steer,yawRate,plannedYawRate,noseErr,slip,radius\n");
        var r = Drive(2, pace: TopAIPace, csvLap: 1, csv: csv);
        System.IO.File.WriteAllText("Temp/AISmoothTrace.csv", csv.ToString());
        Debug.Log(Report("[LapSim] smoothness trace written", r));
    }

    [Test]
    [Explicit("Diagnostic: the demo tracks at race pace with the tyre's cornering stiffness swept; pace and corner slip.")]
    public void DemoTrackCornerSlip()
    {
        var sb = new StringBuilder("[LapSim] demo tracks, cornering stiffness");
        foreach (string trackId in new[] { "WatkinsGlen", "Daytona", "Martinsville" })
        foreach (float stiffness in new[] { 11f, 15f, 19f })
        {
            Despawn();
            SpawnTrack($"Assets/Resources/TrackPackages/{trackId}.prefab");
            var r = Drive(2, pace: TopAIPace,
                          vehicleOverrides: new Dictionary<string, object> { { "corneringStiffness", stiffness } });
            r.cornerSlips.Sort();
            float mean = 0f;
            foreach (float s in r.cornerSlips) mean += s;
            mean /= Mathf.Max(1, r.cornerSlips.Count);
            float p90 = r.cornerSlips.Count > 0 ? r.cornerSlips[(int)(r.cornerSlips.Count * 0.9f)] : 0f;
            sb.AppendLine().Append($"  {trackId} stiffness {stiffness:0}: corner slip mean {mean:0.0}° p90 {p90:0.0}° | ")
              .Append(Report("", r).Replace('\n', '|'));
        }
        Debug.Log(sb.ToString());
    }

    [Test]
    [Explicit("Diagnostic: Daytona at race pace on the AI's handling knobs and on the player car's (RaceScene PlayerCar), as Auto drives it.")]
    public void DaytonaOnThePlayersHandling()
    {
        var sb = new StringBuilder("[LapSim] Daytona, AI vs player handling knobs");
        var player = new Dictionary<string, object>
        {
            { "highSpeedSteerScale", 0.26f }, { "corneringStiffness", 13f }, { "yawDamping", 2.5f }, { "coastDecel", 2f },
        };
        foreach (var knobs in new[] { null, player })
        {
            Despawn();
            SpawnTrack("Assets/Resources/TrackPackages/Daytona.prefab");
            var r = Drive(2, pace: TopAIPace, vehicleOverrides: knobs);
            sb.AppendLine().Append(Report(knobs == null ? "  AI knobs" : "  player knobs", r));
        }
        Debug.Log(sb.ToString());
    }

    // The fastest pace a real AI car is handed: the best driver's 1.04 x TrackConditions.AiPaceMultiplier
    // (1.2), which is what AIRacingBehaviour writes into SplineDriver.paceMultiplier every frame.
    const float TopAIPace = 1.04f * 1.2f;

    [Test]
    [Explicit("Diagnostic: laps at real AI pace, across the line-factor spread aggression gives the field.")]
    public void WatkinsGlenLapsAtRacePace()
    {
        var sb = new StringBuilder();
        foreach (float lf in new[] { -0.05f, 0f, 0.08f })
        {
            var r = Drive(laps: 4, pace: TopAIPace, lineFactor: lf);
            sb.AppendLine(Report($"[LapSim] pace {TopAIPace:0.00} lineFactor {lf:0.00}", r));
            Despawn(); SpawnTrack();
        }
        Debug.Log(sb.ToString());
    }

    [Test]
    public void AnAICarLapsWatkinsGlenCleanly(
        [Values(0.93f * 1.2f, 1.04f * 1.2f)] float pace,
        [Values(-0.05f, 0.08f)] float lineFactor)
    {
        // Practice on an empty track is the easiest thing the AI ever do. At the pace the game actually
        // hands them, and at either end of the line spread, they are not allowed to leave the road, and
        // they are certainly not allowed to spin.
        var r = Drive(laps: 3, pace: pace, lineFactor: lineFactor);
        Assert.AreEqual(3, r.lapTimes.Count, Report("The car didn't finish its laps", r));
        Assert.IsEmpty(r.incidents, Report($"The AI didn't lap Watkins Glen cleanly at pace {pace:0.00}, line {lineFactor:0.00}", r));
    }

    // The open-wheel car plans its corners on downforce as well as tyre grip. It has to get round as cleanly as the
    // stock car, and be a lot quicker doing it.
    [Test]
    public void AnIndyCarLapsWatkinsGlenCleanlyAndQuicker([Values(0.93f * 1.2f, 1.04f * 1.2f)] float pace)
    {
        var indy = Drive(laps: 2, pace: pace, car: "Vehicles/IndyRoad");
        Assert.AreEqual(2, indy.lapTimes.Count, Report("The Indy car didn't finish its laps", indy));
        Assert.IsEmpty(indy.incidents, Report($"The Indy car didn't lap Watkins Glen cleanly at pace {pace:0.00}", indy));
        Despawn(); SpawnTrack();
        var stock = Drive(laps: 1, pace: pace);
        Debug.Log(Report($"[LapSim] Indy at pace {pace:0.00}", indy) + "\n" + Report("[LapSim] stock", stock));
        Assert.Less(indy.lapTimes[1], stock.lapTimes[0] - 4f, Report("The Indy car is no quicker than a stock car", indy));
    }

    [Test]
    [Explicit("Diagnostic: the player's car (no AI power or grip) driven at its limit against the quickest and slowest AI at Watkins Glen's calibrated strength, stock and Indy.")]
    public void ThePlayersCarAgainstTheField()
    {
        var conditions = Runtime("TrackConditions");
        var aiGrip = conditions.GetField("AiGripMultiplier");
        var aiPace = conditions.GetField("AiPaceMultiplier");
        object grip0 = aiGrip.GetValue(null), pace0 = aiPace.GetValue(null);
        try
        {
            foreach (string car in new[] { "Cup24", "IndyRoad" })
            {
                foreach (var (who, bonus, pace) in new[] { ("player", 1f, 1.05f), ("best AI", 1.228f, 1.04f * 1.228f), ("slowest AI", 1.228f, 0.93f * 1.228f) })
                {
                    aiGrip.SetValue(null, bonus); aiPace.SetValue(null, bonus);
                    var r = Drive(laps: 1, pace: pace, car: "Vehicles/" + car);
                    Debug.Log($"[Versus] {car} {who}: {(r.lapTimes.Count > 0 ? r.lapTimes[0] : 0f):0.00} s, {r.topMph:0} mph top, {r.incidents.Count} incidents");
                    Despawn(); SpawnTrack();
                }
            }
        }
        finally { aiGrip.SetValue(null, grip0); aiPace.SetValue(null, pace0); }
    }

    // Lime Rock was rebuilt from the real circuit (2026-11-20, OSM raceway trace, 1.4 m RMS off it). The AI have to
    // get round the new shape with its track tuning, at the pace the game hands them and at either end of the line
    // spread, without leaving the road.
    [Test]
    public void AnAICarLapsLimeRockCleanly(
        [Values(0.93f * 1.2f, 1.04f * 1.2f)] float pace,
        [Values(-0.05f, 0.08f)] float lineFactor)
    {
        var conditions = Runtime("TrackConditions");
        conditions.GetMethod("ApplyTrackTuning").Invoke(null, new object[] { "LimeRock" });
        try
        {
            SpawnTrack("Assets/Resources/TrackPackages/LimeRock.prefab");
            var r = Drive(laps: 3, pace: pace, lineFactor: lineFactor);
            string report = Report($"[LapSim] LimeRock pace {pace:0.00} line {lineFactor:0.00}", r);
            Debug.Log(report);
            TestContext.WriteLine(report);
            Assert.AreEqual(3, r.lapTimes.Count, Report("The car didn't finish its laps", r));
            Assert.IsEmpty(r.incidents, report);
        }
        finally { conditions.GetMethod("Reset").Invoke(null, null); }
    }

    // Dover, Iowa, Las Vegas and Pocono were re-read from their OSM traces as constant-curvature runs (2026-11-22,
    // 0.6 / 0.5 / 1.0 / 3.1 m RMS off the real tracks, from 4-7 m). The AI have to get round the new shapes with their
    // track tuning, at the pace the game hands them and at either end of the line spread, without leaving the road.
    [Test]
    public void AnAICarLapsARetracedOvalCleanly(
        [Values("Dover", "Iowa", "LasVegas", "LongPond")] string trackId,
        [Values(0.93f * 1.2f, 1.04f * 1.2f)] float pace,
        [Values(-0.05f, 0.08f)] float lineFactor)
    {
        var conditions = Runtime("TrackConditions");
        conditions.GetMethod("ApplyTrackTuning").Invoke(null, new object[] { trackId });
        try
        {
            SpawnTrack($"Assets/Resources/TrackPackages/{trackId}.prefab");
            var r = Drive(laps: 3, pace: pace, lineFactor: lineFactor);
            string report = Report($"[LapSim] {trackId} pace {pace:0.00} line {lineFactor:0.00}", r);
            Debug.Log(report);
            TestContext.WriteLine(report);
            Assert.AreEqual(3, r.lapTimes.Count, Report("The car didn't finish its laps", r));
            Assert.IsEmpty(r.incidents, report);
        }
        finally { conditions.GetMethod("Reset").Invoke(null, null); }
    }

    // Nine venues rebuilt from their real shapes (2026-11-22, track_reference.py candidates, 0.4-2.7 m RMS off the
    // real tracks, from 14-198 m). The AI have to get round the new shapes with their track tuning, at the top of the
    // pace the game hands them and at either end of the line spread, without leaving the road.
    [Test]
    public void AnAICarLapsARebuiltVenueCleanly(
        [Values("RoadAmerica", "Chicago", "Indianapolis", "Sonoma", "MexicoCity", "Portland", "Talladega", "IRP",
                "Rockingham")] string trackId,
        [Values(-0.05f, 0.08f)] float lineFactor)
    {
        const float pace = 1.04f * 1.2f;
        var conditions = Runtime("TrackConditions");
        conditions.GetMethod("ApplyTrackTuning").Invoke(null, new object[] { trackId });
        try
        {
            SpawnTrack($"Assets/Resources/TrackPackages/{trackId}.prefab");
            var r = Drive(laps: 3, pace: pace, lineFactor: lineFactor);
            string report = Report($"[LapSim] {trackId} pace {pace:0.00} line {lineFactor:0.00}", r);
            Debug.Log(report);
            TestContext.WriteLine(report);
            Assert.AreEqual(3, r.lapTimes.Count, Report("The car didn't finish its laps", r));
            Assert.IsEmpty(r.incidents, report);
        }
        finally { conditions.GetMethod("Reset").Invoke(null, null); }
    }

    // Road-course aptitude has to show on the stopwatch. Two drivers identical in every stat but ROAD COURSES (1 vs
    // 20, out of 20), rated the way AIDriverBinding rates them and driven at calibrated Watkins Glen: the ace should
    // be about two seconds a lap quicker. Consistency is maxed so neither the event roll nor the session jitter moves
    // anything - the whole gap is the aptitude.
    [Test]
    public void RoadCourseAptitudeIsWorthAboutTwoSecondsAtWatkinsGlen()
    {
        const int statMax = 20, qualifying = 10, consistency = 20, aggression = 10;
        var conditions = Runtime("TrackConditions");
        var calib = Runtime("AIPaceCalibration").GetMethod("ApplyFor");
        var laps = new Dictionary<int, float>();
        var sb = new StringBuilder("[LapSim] road-course aptitude at calibrated Watkins Glen");
        try
        {
            calib.Invoke(null, new object[] { "WatkinsGlen" });
            float aiPace = (float)conditions.GetField("AiPaceMultiplier").GetValue(null);
            float spread = (float)conditions.GetField("AiSpreadScale").GetValue(null);
            foreach (int aptitude in new[] { 1, 20 })
            {
                var ratings = Draftmaster.Sim.AIRatings.ForEvent(qualifying, aptitude, consistency, aggression, statMax, 0.5f, 0.5f);
                float pace = Draftmaster.Sim.AIRatings.BasePace(ratings.strength01, ratings.consistency01, 0.5f) * aiPace;
                float commit = Draftmaster.Sim.AIRatings.CornerCommitment(ratings.strength01, ratings.consistency01, 0.5f, spread,
                                                                          aptitude / (float)statMax);
                float grip = Draftmaster.Sim.AIRatings.DriverGrip(ratings.strength01);
                Despawn(); SpawnTrack();
                var r = Drive(2, pace: pace, lineFactor: Draftmaster.Sim.AIRatings.LineFactor(ratings.aggression01),
                              splineOverrides: new Dictionary<string, object> { { "cornerCommitment", commit }, { "driverGrip", grip } });
                Assert.AreEqual(2, r.lapTimes.Count, Report($"aptitude {aptitude}: the car didn't finish its laps", r));
                laps[aptitude] = r.lapTimes[1];
                sb.Append($"\n  aptitude {aptitude}: strength {ratings.strength01:0.000} pace {pace:0.000} commit {commit:0.0000} " +
                          $"grip {grip:0.000} lap {r.lapTimes[1]:0.00} s, {r.incidents.Count} incidents");
            }
        }
        finally { calib.Invoke(null, new object[] { "" }); }
        float gap = laps[1] - laps[20];
        sb.Append($"\n  gap {gap:0.00} s");
        Debug.Log(sb.ToString());
        Assert.That(gap, Is.InRange(1.5f, 2.5f), sb.ToString());
    }

    // SCRATCH (remove): Texas field spread sweep.
    [Test]
    [Explicit("scratch")]
    public void TexasSpreadScratch()
    {
        var conditions = Runtime("TrackConditions");
        var aiGrip = conditions.GetField("AiGripMultiplier");
        var sb = new StringBuilder("[LapSim] TEXAS SPREAD");
        try
        {
            Runtime("AIPaceCalibration").GetMethod("ApplyFor").Invoke(null, new object[] { "FortWorth" });
            float aiPace = (float)conditions.GetField("AiPaceMultiplier").GetValue(null);
            aiGrip.SetValue(null, 1f);
            Despawn(); SpawnTrack("Assets/Resources/TrackPackages/FortWorth.prefab");
            var proxy = Drive(2, pace: 1.05f, splineOverrides: new Dictionary<string, object> { { "cornerCommitment", 1f } });
            sb.Append($"\n  proxy {proxy.lapTimes[1]:0.00}");
            foreach (float spread in new[] { 0.35f })
            foreach (float g in new[] { 1.05f, 1.1f, 1.15f })
            {
                aiGrip.SetValue(null, g);
                sb.Append($"\n  spread {spread} grip {g}:");
                foreach (float strength in new[] { 0f, 0.5f, 1f })
                {
                    float commit = 1f - (1f - Mathf.Lerp(0.93f, 1f, strength)) * spread;
                    Despawn(); SpawnTrack("Assets/Resources/TrackPackages/FortWorth.prefab");
                    var r = Drive(2, pace: Mathf.Lerp(0.93f, 1.04f, strength) * aiPace,
                                  splineOverrides: new Dictionary<string, object> { { "cornerCommitment", commit } });
                    sb.Append($" s{strength}={r.lapTimes[1]:0.00}({r.incidents.Count})");
                }
            }
        }
        finally { conditions.GetMethod("Reset").Invoke(null, null); }
        Debug.Log(sb.ToString());
    }

    [Test]
    [Explicit("Diagnostic: two flying laps at every venue with a track package; prints pace and incidents per track.")]
    public void EveryTrack()
    {
        var sb = new StringBuilder("[LapSim] every track");
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Resources/TrackPackages" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            Despawn();
            SpawnTrack(path);
            var r = Drive(2);
            string report = Report(System.IO.Path.GetFileNameWithoutExtension(path), r);
            sb.AppendLine().Append("  ").Append(report.Replace('\n', '|'));
        }
        Debug.Log(sb.ToString());
    }

    [Test]
    [Explicit("Diagnostic: every road course (track tuning applied) on the authored line and on the optimised minimum-curvature line; pace and incidents side by side.")]
    public void EveryRoadCourseOptimisedLine()
    {
        var conditions = Runtime("TrackConditions");
        var lanes = conditions.GetField("AiLanes");
        var sb = new StringBuilder("[LapSim] optimised line, every road course (authored | optimised | trained)");
        try
        {
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Resources/TrackPackages" }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                string id = System.IO.Path.GetFileNameWithoutExtension(path);
                conditions.GetMethod("ApplyTrackTuning").Invoke(null, new object[] { id });
                if ((bool)lanes.GetValue(null)) continue;   // an oval: races in lanes, the optimiser stands aside
                Despawn();
                SpawnTrack(path);
                var off = Drive(2, trainedLine: false, splineOverrides: new Dictionary<string, object> { { "optimiseLine", false } });
                Despawn();
                SpawnTrack(path);
                var on = Drive(2, trainedLine: false, splineOverrides: new Dictionary<string, object> { { "optimiseLine", true } });
                Despawn();
                SpawnTrack(path);
                var trained = Drive(2, trainedLine: true);
                sb.AppendLine().Append("  ").Append(Report(id, off).Replace('\n', '|'))
                  .AppendLine().Append("  ").Append(Report(id + " OPT", on).Replace('\n', '|'))
                  .AppendLine().Append("  ").Append(Report(id + " TRAINED", trained).Replace('\n', '|'));
            }
        }
        finally { conditions.GetMethod("Reset").Invoke(null, null); }
        Debug.Log(sb.ToString());
    }

    [Test]
    [Explicit("Diagnostic: every venue at race pace with and without yaw damping; pace, incidents and jerk side by side.")]
    public void EveryTrackYawDamping()
    {
        var sb = new StringBuilder("[LapSim] every track, yaw damping off | on");
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Resources/TrackPackages" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            sb.AppendLine().Append("  ").Append(System.IO.Path.GetFileNameWithoutExtension(path));
            foreach (float yaw in new[] { 0f, 0.5f })
            {
                Despawn();
                SpawnTrack(path);
                var r = Drive(2, new Dictionary<string, object> { { "yawRateGain", yaw } }, pace: TopAIPace);
                sb.AppendLine().Append("    ").Append(Report($"yaw {yaw:0.0}", r).Replace('\n', '|'));
            }
        }
        Debug.Log(sb.ToString());
    }

    [Test]
    [Explicit("Diagnostic: every venue at race pace with the slip-limit countersteer and wide lift off and on; pace, incidents and jerk side by side.")]
    public void EveryTrackSlipLimit()
    {
        var sb = new StringBuilder("[LapSim] every track, slip limit off | on");
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Resources/TrackPackages" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            sb.AppendLine().Append("  ").Append(System.IO.Path.GetFileNameWithoutExtension(path));
            foreach (bool on in new[] { false, true })
            {
                Despawn();
                SpawnTrack(path);
                var r = Drive(2, on ? null : new Dictionary<string, object> { { "slipLimitGain", 0f }, { "wideLiftEndMetres", 0f } },
                              pace: TopAIPace);
                sb.AppendLine().Append("    ").Append(Report(on ? "slip gain on" : "slip gain off", r).Replace('\n', '|'));
            }
        }
        Debug.Log(sb.ToString());
    }

    [Test]
    [Explicit("Diagnostic: Watkins Glen at its CALIBRATED AI grip and pace (what a session really runs), yaw damping swept.")]
    public void CalibratedYawDamping()
    {
        var calib = Runtime("AIPaceCalibration").GetMethod("ApplyFor");
        var sb = new StringBuilder("[LapSim] calibrated Watkins Glen, yaw damping");
        try
        {
            calib.Invoke(null, new object[] { "WatkinsGlen" });
            float aiPace = (float)Runtime("TrackConditions").GetField("AiPaceMultiplier").GetValue(null);
            foreach (float tac in new[] { 0f, -2.8f, 2.8f })
            foreach (float yaw in new[] { 0f, 0.5f })
            foreach (float pace in new[] { 0.93f, 1.04f })
            foreach (float lf in new[] { -0.05f, 0.08f })
            {
                // A held tactical offset is a car sitting on a passing line, which is where pack cars go off.
                Despawn(); SpawnTrack();
                var r = Drive(3, new Dictionary<string, object> { { "yawRateGain", yaw } }, pace: pace * aiPace, lineFactor: lf,
                              splineOverrides: new Dictionary<string, object> { { "tacticalLateralOffset", tac } });
                sb.Append("\n  ").Append(Report($"tac {tac:0.0} yaw {yaw:0.00} pace {pace * aiPace:0.00} line {lf:0.00}", r).Replace('\n', '|'));
            }
        }
        finally { calib.Invoke(null, new object[] { "" }); }
        Debug.Log(sb.ToString());
    }

    // Candidate SplineInputDriver settings for SmoothingSweep, each a name plus field overrides.
    static readonly (string name, Dictionary<string, object> o)[] SmoothingCandidates =
    {
        ("before: no countersteer, no lift", new Dictionary<string, object> { { "slipLimitGain", 0f }, { "wideLiftEndMetres", 0f } }),
        ("current", new Dictionary<string, object>()),
        ("countersteer only", new Dictionary<string, object> { { "wideLiftEndMetres", 0f } }),
        ("lift only", new Dictionary<string, object> { { "slipLimitGain", 0f } }),
    };

    [Test]
    [Explicit("Diagnostic: calibrated Watkins Glen across the field's pace, line and passing-line spread, for each smoothing candidate.")]
    public void SmoothingSweep()
    {
        var calib = Runtime("AIPaceCalibration").GetMethod("ApplyFor");
        var sb = new StringBuilder("[LapSim] smoothing sweep, calibrated Watkins Glen");
        try
        {
            calib.Invoke(null, new object[] { "WatkinsGlen" });
            float aiPace = (float)Runtime("TrackConditions").GetField("AiPaceMultiplier").GetValue(null);
            foreach (var (name, o) in SmoothingCandidates)
            {
                int incidents = 0, runs = 0, laps = 0;
                float lapSum = 0f, yawRms = 0f, yawP99 = 0f, slipRms = 0f, slipP99 = 0f, steerRms = 0f, maxSlip = 0f;
                var where = new StringBuilder();
                foreach (float tac in new[] { 0f, -2.8f, 2.8f })
                foreach (float pace in new[] { 0.93f, 1.04f })
                foreach (float lf in new[] { -0.05f, 0.08f })
                {
                    Despawn(); SpawnTrack();
                    var r = Drive(3, o, pace: pace * aiPace, lineFactor: lf,
                                  splineOverrides: new Dictionary<string, object> { { "tacticalLateralOffset", tac } });
                    runs++;
                    incidents += r.incidents.Count;
                    foreach (var i in r.incidents) where.Append($" {i.type}@{i.distance:0}");
                    foreach (var t in r.lapTimes) { lapSum += t; laps++; }
                    yawRms += r.yawAccelRms; yawP99 += r.yawAccelP99; slipRms += r.slipRateRms; slipP99 += r.slipRateP99;
                    steerRms += r.steerRateRms;
                    maxSlip = Mathf.Max(maxSlip, r.maxSlip);
                }
                sb.Append($"\n  {name}:{incidents} incidents{where}, {laps} laps avg {(laps > 0 ? lapSum / laps : 0f):0.00} s, " +
                          $"yaw accel rms {yawRms / runs:0} p99 {yawP99 / runs:0}, slip rate rms {slipRms / runs:0.0} p99 {slipP99 / runs:0.0}, " +
                          $"steer rate rms {steerRms / runs:0.00}, max slip {maxSlip:0.0}");
            }
        }
        finally { calib.Invoke(null, new object[] { "" }); }
        Debug.Log(sb.ToString());
    }

    [Explicit("Diagnostic: step-by-step trace through one stretch of any track.")]
    [TestCase("Michigan", 0, 60f, 260f)]
    [TestCase("Daytona", 0, 2850f, 3050f)]
    [TestCase("Daytona", 1, 3880f, 4030f)]
    [TestCase("Daytona", 1, 0f, 150f)]
    [TestCase("Talladega", -1, 1500f, 1750f)]
    [TestCase("Daytona", 1, 0f, 4100f)]
    public void TraceTrack(string trackId, int lap, float from, float to)
    {
        SpawnTrack($"Assets/Resources/TrackPackages/{trackId}.prefab");
        var r = Drive(2, null, traceLap: lap, traceFrom: from, traceTo: to);
        Debug.Log($"[LapSim] trace {trackId} {from:0}-{to:0} lap {lap}\n" + r.trace);
    }

    [Test]
    public void EveryTrackDrivesItsTrainedLine()
    {
        // A trained line only reaches the car if its file exists AND was trained against the road as it is
        // built today (TrainedRacingLine.MatchesLength). Regenerating a track silently drops its line back to
        // the authored one, so check the AI brain actually picked up a trained line at every venue.
        var splineType = Runtime("SplineDriver");
        var trackType = Runtime("TrackBuilder");
        var inUse = splineType.GetProperty("TrainedLineFound");
        var missing = new List<string>();
        foreach (var guid in AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/Resources/TrackPackages" }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            Despawn();
            SpawnTrack(path);
            var go = new GameObject("LineProbe");
            _cars.Add(go);
            var spline = go.AddComponent(splineType);
            Set(spline, "track", _package.GetComponentInChildren(trackType, true));
            Set(spline, "vehicleInfo", Resources.Load("Vehicles/Cup24"));
            splineType.GetMethod("Rebuild").Invoke(spline, null);
            if (!(bool)inUse.GetValue(spline)) missing.Add(System.IO.Path.GetFileNameWithoutExtension(path));
        }
        Assert.IsEmpty(missing, "These tracks fall back to the authored line: " + string.Join(", ", missing));
    }

    [Test]
    public void TheBrainStaysWithTheCar()
    {
        // The brain used to count the car's speed along the centreline, but the car drives the racing line,
        // which cuts every corner — so the brain fell a little further behind the car in every turn. A lap in
        // it was ten metres adrift: late braking, a steering aim point too close to the car, a weave, and a
        // car in the run-off. It has to stay with the car lap after lap.
        var r = Drive(laps: 3);
        Assert.AreEqual(3, r.lapTimes.Count, Report("The car didn't finish its laps", r));
        Assert.Less(r.maxBrainGap, 3f, $"The brain drifted {r.maxBrainGap:0.0} m from the car it drives.");
        float spread = Mathf.Max(r.lapTimes.ToArray()) - Mathf.Min(r.lapTimes.ToArray());
        Assert.Less(spread, 0.3f, Report($"Lap times on an empty track spread by {spread:0.00} s", r));
    }

    static string Report(string title, Result r)
    {
        var sb = new StringBuilder(title);
        sb.Append($": laps {string.Join(", ", r.lapTimes.ConvertAll(t => t.ToString("0.00")))} s, max slip {r.maxSlip:0.0}°, {r.incidents.Count} incidents, " +
                  $"off the line {r.maxLeftOfLine:0.00}..{r.maxRightOfLine:+0.00;-0.00} m, " +
                  $"steer rate rms {r.steerRateRms:0.00}/s p99 {r.steerRateP99:0.00}/s, yaw accel rms {r.yawAccelRms:0}°/s² p99 {r.yawAccelP99:0}°/s², " +
                  $"slip rate rms {r.slipRateRms:0.0}°/s p99 {r.slipRateP99:0.0}°/s");
        foreach (var i in r.incidents)
            sb.Append($"\n  lap {i.lap}: {i.type} at {i.distance:0} m, {i.speed:0.0} m/s, slip {i.slip:0.0}°");
        return sb.ToString();
    }

    // One car, built like GridSpawner's practice cars, driven for `laps` flying laps after a run-up.
    Result Drive(int laps, Dictionary<string, object> inputOverrides = null,
                 int traceLap = -99, float traceFrom = 0f, float traceTo = 0f, bool trainedLine = true,
                 float pace = 1f, float lineFactor = 0f, Dictionary<string, object> splineOverrides = null,
                 int csvLap = -99, StringBuilder csv = null, Dictionary<string, object> vehicleOverrides = null,
                 string car = "Vehicles/Cup24")
    {
        var trackType = Runtime("TrackBuilder");
        var track = _package.GetComponentInChildren(trackType, true);
        Assert.IsNotNull(track, "package has no TrackBuilder");
        var vehicleInfo = Resources.Load(car);
        Assert.IsNotNull(vehicleInfo, $"No VehicleInfo at Resources/{car}.");

        var go = new GameObject("SimCar");
        _cars.Add(go);
        var splineType = Runtime("SplineDriver");
        var pvcType = Runtime("PlayerVehicleController");
        var inputType = Runtime("SplineInputDriver");

        // Order matters: AddComponent runs no Awake in edit mode, so each is set up and woken by hand.
        var spline = go.AddComponent(splineType);
        Set(spline, "track", track);
        Set(spline, "vehicleInfo", vehicleInfo);
        Set(spline, "cornerSpeedScale", 0.95f);
        Set(spline, "spriteFacesUp", false);
        Set(spline, "angleOffsetDeg", 180f);
        Set(spline, "speed", 45f);
        Set(spline, "startDistance", 0f);
        Set(spline, "externalMotionController", true);
        Set(spline, "useTrainedLine", trainedLine);
        Set(spline, "paceMultiplier", pace);
        Set(spline, "lineFactor", lineFactor);
        if (splineOverrides != null) foreach (var kv in splineOverrides) Set(spline, kv.Key, kv.Value);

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
        Set(pvc, "corneringStiffness", 15f);   // GridSpawner.aiCorneringStiffness
        if (vehicleOverrides != null) foreach (var kv in vehicleOverrides) Set(pvc, kv.Key, kv.Value);

        var input = go.AddComponent(inputType);
        if (inputOverrides != null) foreach (var kv in inputOverrides) Set(input, kv.Key, kv.Value);

        Call(spline, "Awake");
        Call(input, "Awake");
        Call(input, "OnEnable");
        Call(pvc, "Start");
        Call(spline, "Start");

        var trackLength = splineType.GetProperty("TrackLength");
        var distanceOnTrack = splineType.GetProperty("DistanceOnTrack");
        var speedMps = pvcType.GetProperty("SpeedMps");
        var slipDeg = pvcType.GetProperty("SlipAngleDeg");
        var recovering = inputType.GetProperty("IsRecovering");
        // "Off" by the lap timer's rule (inside wheels on road, kerb or tarmac run-off), not the painted width: a
        // line taken from the player's lap uses legal run-off on purpose (Watkins Glen's Turn 10 exit).
        var onLegal = Runtime("LapTimingManager").GetMethod("OnLegalSurface", BindingFlags.Public | BindingFlags.Static);
        var lateralOnTrack = splineType.GetProperty("LateralOnTrack");
        var nearest = trackType.GetMethod("NearestCenterlineDistance");
        var noseErr = inputType.GetProperty("LastNoseErrorDeg");
        var steerProp = inputType.GetProperty("LastSteer");
        var thrProp = inputType.GetProperty("LastThrottle");
        var brkProp = inputType.GetProperty("LastBrake");
        var cmdProp = inputType.GetProperty("LastCommandedMps");
        var profProp = inputType.GetProperty("LastProfileMps");
        var capProp = inputType.GetProperty("LastGripCapMps");
        var radiusAhead = splineType.GetMethod("CurvatureRadiusAhead");
        var yawRateProp = pvcType.GetProperty("YawRateDeg");
        var steerRates = new List<float>();
        var yawAccels = new List<float>();
        var slipRates = new List<float>();
        float prevSteer = 0f, prevYawRate = 0f, prevSlip = 0f;
        bool havePrev = false;
        var inputStep = inputType.GetMethod("FixedUpdate", BindingFlags.Instance | BindingFlags.NonPublic);
        var pvcStep = pvcType.GetMethod("FixedUpdate", BindingFlags.Instance | BindingFlags.NonPublic);
        var splineStep = splineType.GetMethod("FixedUpdate", BindingFlags.Instance | BindingFlags.NonPublic);

        float length = (float)trackLength.GetValue(spline);
        Assert.Greater(length, 100f, "The AI brain never built its spline.");

        var result = new Result();
        float dt = Time.fixedDeltaTime;
        float lapClock = 0f, lastDistance = 0f;
        int lap = -1;                         // the first crossing starts lap 0 — the run-up lap is not timed
        bool wasOn = true, wasRecovering = false;
        int maxSteps = Mathf.RoundToInt((laps + 1.5f) * 180f / dt);   // generous: 3 minutes a lap

        for (int step = 0; step < maxSteps; step++)
        {
            inputStep.Invoke(input, null);
            pvcStep.Invoke(pvc, null);
            splineStep.Invoke(spline, null);
            lapClock += dt;

            float d = (float)distanceOnTrack.GetValue(spline);
            if (d < lastDistance - length * 0.5f)
            {
                if (lap >= 0) result.lapTimes.Add(lapClock);
                lap++;
                lapClock = 0f;
                if (lap >= laps) break;
            }
            lastDistance = d;

            float v = (float)speedMps.GetValue(pvc);
            float slip = (float)slipDeg.GetValue(pvc);
            if (lap >= 0) result.maxSlip = Mathf.Max(result.maxSlip, Mathf.Abs(slip));
            if (lap >= 0) result.topMph = Mathf.Max(result.topMph, v * 2.237f);
            if (lap >= 0 && step % 5 == 0 && (float)radiusAhead.Invoke(spline, new object[] { 2f }) < 400f)
                result.cornerSlips.Add(Mathf.Abs(slip));
            float steerNow = (float)steerProp.GetValue(input), yawRateNow = (float)yawRateProp.GetValue(pvc);
            if (lap >= 0 && havePrev)
            {
                steerRates.Add(Mathf.Abs(steerNow - prevSteer) / dt);
                yawAccels.Add(Mathf.Abs(yawRateNow - prevYawRate) / dt);
                slipRates.Add(Mathf.Abs(slip - prevSlip) / dt);
            }
            prevSteer = steerNow; prevYawRate = yawRateNow; prevSlip = slip; havePrev = true;
            if (csv != null && lap == csvLap)
            {
                // Planned yaw rate = speed / radius of the line right under the car; the car's own yaw rate
                // against it shows where the car turns more or less sharply than the line asks.
                float rHere = (float)radiusAhead.Invoke(spline, new object[] { 2f });
                csv.AppendFormat(System.Globalization.CultureInfo.InvariantCulture,
                    "{0:0.00},{1:0.00},{2:0.0000},{3:0.00},{4:0.00},{5:0.00},{6:0.00},{7:0.0}\n",
                    d, v, steerNow, yawRateNow, rHere < 1e5f ? v / rHere * Mathf.Rad2Deg : 0f,
                    (float)noseErr.GetValue(input), slip, Mathf.Min(99999f, rHere));
            }
            if (lap >= 0 && step % 10 == 0)
            {
                var pathPoint = splineType.GetMethod("PathPointAhead");
                Vector2 p0 = (Vector2)pathPoint.Invoke(spline, new object[] { 0f }), p1 = (Vector2)pathPoint.Invoke(spline, new object[] { 3f });
                Vector2 tl = p1 - p0;
                if (tl.sqrMagnitude > 1e-4f)
                {
                    tl.Normalize();
                    Vector2 carLocal = ((Component)track).transform.InverseTransformPoint(go.transform.position);
                    float right = Vector2.Dot(carLocal - p0, new Vector2(tl.y, -tl.x));
                    result.maxRightOfLine = Mathf.Max(result.maxRightOfLine, right);
                    result.maxLeftOfLine = Mathf.Min(result.maxLeftOfLine, right);
                }
                // The brain's point sits PathPointAheadOfCentre in front of the car's centre.
                float carD = (float)nearest.Invoke(track, new object[] { go.transform.position }) + 2.4f;
                float gap = Mathf.Abs(Mathf.Repeat(d - carD + length * 0.5f, length) - length * 0.5f);
                result.maxBrainGap = Mathf.Max(result.maxBrainGap, gap);
            }

            bool on = (bool)onLegal.Invoke(null, new object[] { track, go.transform.position, 1f });
            bool rec = (bool)recovering.GetValue(input);
            if (!on && wasOn) result.incidents.Add(new Incident { type = "off", lap = lap, distance = d, speed = v, slip = slip });
            if (rec && !wasRecovering) result.incidents.Add(new Incident { type = "spin", lap = lap, distance = d, speed = v, slip = slip });
            wasOn = on;
            wasRecovering = rec;

            if (lap == traceLap && d >= traceFrom && d <= traceTo && step % 5 == 0)
            {
                Vector3 pos = go.transform.position;
                float cd = (float)nearest.Invoke(track, new object[] { pos });
                object sample = null;
                foreach (var m in trackType.GetMethods())
                    if (m.Name == "SampleAt" && m.GetParameters().Length == 2) { sample = m.Invoke(track, new object[] { cd, null }); break; }
                var st = sample.GetType();
                Vector2 sp = (Vector2)st.GetField("position").GetValue(sample);
                Vector2 tg = (Vector2)st.GetField("tangent").GetValue(sample);
                float width = (float)st.GetField("width").GetValue(sample);
                Vector2 local = ((Component)track).transform.InverseTransformPoint(pos);
                float carLat = Vector2.Dot(local - sp, new Vector2(tg.y, -tg.x));
                result.trace.AppendFormat("d{0,6:0} v{1,5:0.0} cmd{2,5:0.0} carLat{3,6:0.0} lineLat{4,6:0.0} half{5,5:0.0} nose{6,6:0.0} slip{7,6:0.0} st{8,6:0.00} th{9,5:0.00} br{10,5:0.00} prof{12,5:0.0} cap{13,6:0.0} R{14,6:0}{11}\n",
                    d, v, (float)cmdProp.GetValue(input), carLat, (float)lateralOnTrack.GetValue(spline), width * 0.5f,
                    (float)noseErr.GetValue(input), slip, (float)steerProp.GetValue(input), (float)thrProp.GetValue(input),
                    (float)brkProp.GetValue(input), on ? "" : "  OFF",
                    (float)profProp.GetValue(input), Mathf.Min(999f, (float)capProp.GetValue(input)),
                    Mathf.Min(9999f, (float)radiusAhead.Invoke(spline, new object[] { Mathf.Max(8f, v * 0.7f) })));
            }
        }
        Smoothness(steerRates, out result.steerRateRms, out result.steerRateP99);
        Smoothness(yawAccels, out result.yawAccelRms, out result.yawAccelP99);
        Smoothness(slipRates, out result.slipRateRms, out result.slipRateP99);
        return result;
    }

    static void Smoothness(List<float> samples, out float rms, out float p99)
    {
        rms = p99 = 0f;
        if (samples.Count == 0) return;
        double sum = 0;
        foreach (var x in samples) sum += x * x;
        rms = (float)Math.Sqrt(sum / samples.Count);
        samples.Sort();
        p99 = samples[Mathf.Min(samples.Count - 1, Mathf.FloorToInt(samples.Count * 0.99f))];
    }

    static void Set(object target, string field, object value)
    {
        var f = target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.IsNotNull(f, $"{target.GetType().Name}.{field} is gone.");
        f.SetValue(target, value);
    }

    static void Call(object target, string method)
    {
        var m = target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        m?.Invoke(target, null);
    }
}
