using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

// Who is on pit road (PitRoad), and which lane a car is taken over on (SplineDriver.EngageFromCurrentPose /
// EngageKeepingLane). Pit road leaves the track at its entry and joins it again at its exit, and there a car racing past
// low on the track is as near pit road as one in it: the caution put the inside line of the pack onto pit road at 150 mph
// (Texas, 2026-12-07).
public class PitEntryEngageTests
{
    const string Daytona = "Daytona", FortWorth = "FortWorth", WatkinsGlen = "WatkinsGlen";
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

    GameObject _package, _car;
    Component _track, _spline;
    Type _trackType, _splineType;

    static Type Runtime(string name)
    {
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            var t = asm.GetType(name);
            if (t != null) return t;
        }
        throw new InvalidOperationException(name + " not found");
    }

    [TearDown]
    public void Despawn()
    {
        if (_car != null) UnityEngine.Object.DestroyImmediate(_car);
        if (_package != null) UnityEngine.Object.DestroyImmediate(_package);
    }

    // The track, and a car on it with a brain.
    void Load(string trackId)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Resources/TrackPackages/{trackId}.prefab");
        Assert.IsNotNull(prefab);
        _package = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        _trackType = Runtime("TrackBuilder");
        _splineType = Runtime("SplineDriver");
        _track = _package.GetComponentInChildren(_trackType, true);
        _car = new GameObject("Car");
        _spline = _car.AddComponent(_splineType);
        _splineType.GetField("track").SetValue(_spline, _track);
        _splineType.GetField("vehicleInfo").SetValue(_spline, Resources.Load("Vehicles/Cup24"));
        _splineType.GetMethod("Rebuild").Invoke(_spline, null);
    }

    float PitLength => (float)_splineType.GetProperty("PitLength").GetValue(_spline);

    // `across` m to the right of pit road's centreline, `along` m on from the point `d` m down it, straight ahead.
    Vector3 OnPitRoad(float d, float across = 0f, float along = 0f)
    {
        var sample = _trackType.GetMethod("SamplePitAt").Invoke(_track, new object[] { d, null });
        var at = (Vector2)sample.GetType().GetField("position").GetValue(sample);
        var ahead = (Vector2)sample.GetType().GetField("tangent").GetValue(sample);
        at += new Vector2(ahead.y, -ahead.x) * across + ahead * along;
        return _track.transform.TransformPoint(new Vector3(at.x, at.y, 0f));
    }

    bool OnTheTrack(Vector3 at) => (bool)_trackType.GetMethod("IsOnMainRoad").Invoke(_track, new object[] { at });

    // What the car's brain has been told, and where it has got to.
    void Brain(bool turnedIn, bool drivingDown)
    {
        _splineType.GetField("usePitLane").SetValue(_spline, turnedIn);
        _splineType.GetField("_onPit", Private).SetValue(_spline, drivingDown);
    }

    static bool Ask(string question, params object[] args) => (bool)Runtime("PitRoad").GetMethod(question).Invoke(null, args);
    bool Under(Vector3 at) => Ask("IsUnder", _track, at);
    bool Along(Vector3 at, float mph, float reach = 6f) => Ask("IsAlong", _spline, at, mph, reach, 0f, 0f);

    // ---- Which lane a car is taken over on ----

    [TestCase(FortWorth)]
    [TestCase(Daytona)]
    [TestCase(WatkinsGlen)]
    public void ACarRacingPastPitRoadIsNotPutOnIt(string trackId)
    {
        Load(trackId);
        bool Engage(string how, float mph, bool racing)
        {
            Brain(!racing, !racing);
            _splineType.GetMethod(how).Invoke(_spline, new object[] { mph });
            return Ask("IsDrivingDown", _spline);
        }

        int overlap = 0, inPits = 0;
        for (float d = 0f; d <= PitLength; d += 5f)
        {
            _car.transform.position = OnPitRoad(d);
            if (OnTheTrack(_car.transform.position))
            {
                overlap++;
                Assert.IsFalse(Engage("EngageKeepingLane", 150f, true), $"caution, {d:0} m down pit road, on the track");
                Assert.IsFalse(Engage("EngageFromCurrentPose", 150f, true), $"Auto, {d:0} m down pit road, on the track");
            }
            else
            {
                inPits++;
                Assert.IsTrue(Engage("EngageFromCurrentPose", 30f, true), $"Auto, {d:0} m down pit road");
            }
            Assert.IsTrue(Engage("EngageKeepingLane", 40f, false), $"caution, pitting, {d:0} m down pit road");
        }
        Debug.Log($"[PitEntryEngage] {trackId}: {overlap} points where pit road is on the track, {inPits} in the pits");
        Assert.Greater(overlap, 0, "nowhere is pit road on the track: nothing tested");
        Assert.Greater(inPits, 0);
    }

    // ---- Physically on pit road ----

    // At Texas the front stretch's apron is racing surface, and where it meets pit road a car was on both.
    [TestCase(FortWorth)]
    [TestCase(Daytona)]
    [TestCase(WatkinsGlen)]
    public void ACarOnTheTrackIsNotOnPitRoad(string trackId)
    {
        Load(trackId);
        int both = 0, pit = 0, road = 0;
        string first = "";
        for (float d = 0f; d <= PitLength; d += 2f)
            for (float across = -9f; across <= 9f; across += 0.5f)
            {
                var at = OnPitRoad(d, across);
                bool onTrack = OnTheTrack(at), onPit = Under(at);
                if (onTrack) road++;
                if (onPit) pit++;
                if (onTrack && onPit && both++ == 0) first = $"first {d:0} m down pit road, {across:0.0} m across";
                // Pit road's own centreline is one or the other.
                if (across == 0f && d > 1f && d < PitLength - 1f) Assert.AreNotEqual(onTrack, onPit, $"{d:0} m down pit road");
            }
        Assert.AreEqual(0, both, "on both: " + first);
        Assert.Greater(road, 0);
        Assert.Greater(pit, 0);
    }

    // The way a car in the way on pit road is told from one racing past.
    [TestCase(FortWorth)]
    [TestCase(Daytona)]
    [TestCase(WatkinsGlen)]
    public void OnlyACarRacingPastOnTheTrackIsNotAlongPitRoad(string trackId)
    {
        Load(trackId);
        for (float d = 0f; d <= PitLength; d += 5f)
        {
            var at = OnPitRoad(d);
            Assert.IsTrue(Along(at, 40f), $"40 mph, {d:0} m down pit road");
            Assert.AreEqual(!OnTheTrack(at), Along(at, 150f), $"150 mph, {d:0} m down pit road");
        }
    }

    // Everything in line with the ends of pit road measures as no distance across from it.
    [TestCase(FortWorth)]
    [TestCase(Daytona)]
    [TestCase(WatkinsGlen)]
    public void ACarInLineWithTheEndsOfPitRoadIsNotAlongIt(string trackId)
    {
        Load(trackId);
        foreach (float off in new[] { 20f, 100f, 500f })
        {
            Assert.IsFalse(Along(OnPitRoad(0f, 0f, -off), 0f), $"stopped {off} m short of pit road");
            Assert.IsFalse(Along(OnPitRoad(PitLength, 0f, off), 0f), $"stopped {off} m past the end of pit road");
        }
    }

    // ---- Committed to it, or about to pit ----

    [Test]
    public void CommittedToPitRoadIsTurnedInOrDrivingDownIt()
    {
        Load(Daytona);
        void Check(bool turnedIn, bool drivingDown, bool committed)
        {
            Brain(turnedIn, drivingDown);
            Assert.AreEqual(drivingDown, Ask("IsDrivingDown", _spline), $"driving down: turned in {turnedIn}, on pit {drivingDown}");
            Assert.AreEqual(committed, Ask("HasTurnedIn", _spline), $"turned in: turned in {turnedIn}, on pit {drivingDown}");
        }
        Check(false, false, false);
        Check(true, false, true);    // on the apron, short of pit road
        Check(true, true, true);
        Check(false, true, true);    // until its brain's next step
    }

    // By its brain while that has the car, and by what is under it once a human does: the brain is left as it was.
    [TestCase(FortWorth)]
    [TestCase(Daytona)]
    [TestCase(WatkinsGlen)]
    public void AnAICarIsWhereItsBrainIsAndAHumansCarIsWhereItStands(string trackId)
    {
        Load(trackId);
        var pits = OnPitRoad(PitLength * 0.5f);
        var entry = OnPitRoad(5f);
        Assert.IsTrue(Under(pits), "half way down pit road");
        Assert.IsTrue(OnTheTrack(entry), "the start of pit road is on the track");
        var brain = (Behaviour)_spline;
        bool On(Vector3 at) => Ask("IsOn", _spline, _track, at);

        brain.enabled = true;
        Brain(true, true);
        Assert.IsTrue(On(entry), "AI, just onto pit road where it is still on the track");
        Brain(false, false);
        Assert.IsFalse(On(entry), "AI, racing past");

        brain.enabled = false;
        Brain(true, true);
        Assert.IsFalse(On(entry), "human, on the track: the AI last had the car in the pits");
        Brain(false, false);
        Assert.IsTrue(On(pits), "human, in the pits: the AI last had the car on the track");

        Assert.IsTrue(Ask("IsOn", null, _track, pits), "no brain, in the pits");
        Assert.IsFalse(Ask("IsOn", null, null, pits), "no track");
    }

    [Test]
    public void ACarWithAStopBookedIsAboutToPit()
    {
        Assert.IsFalse(Ask("IsStopping", new object[] { null }), "no pit brain");
        Load(Daytona);
        var type = Runtime("PitStopController");
        var pit = _car.AddComponent(type);
        Assert.IsFalse(Ask("IsStopping", pit), "racing");
        type.GetMethod("RequestStop").Invoke(pit, null);
        Assert.IsTrue(Ask("IsStopping", pit), "booked");
        Assert.IsFalse(Ask("HasTurnedIn", _spline), "booked, but not turned in");
    }

    // ---- One home ----

    // The answers PitRoad is made from are only right for some cars in some places, so nothing else reads them.
    [Test]
    public void EverythingAsksPitRoad()
    {
        var bare = new Regex(@"\.IsOnPit\b(?!\()|\bIsOnPitSurface\(|\bIsOnMainRoad\(|\w\.usePitLane\b(?!\s*=[^=])");
        var found = new List<string>();
        foreach (var file in Directory.GetFiles(Path.Combine(Application.dataPath, "Scripts"), "*.cs", SearchOption.AllDirectories))
        {
            string name = Path.GetFileName(file);
            if (name == "PitRoad.cs" || name == "TrackBuilder.cs") continue;
            var lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                string code = Regex.Replace(lines[i], @"//.*|""[^""]*""", "");
                if (bare.IsMatch(code)) found.Add($"{name}:{i + 1}: {lines[i].Trim()}");
            }
        }
        Assert.IsEmpty(found, "ask PitRoad instead:\n" + string.Join("\n", found));
    }
}
