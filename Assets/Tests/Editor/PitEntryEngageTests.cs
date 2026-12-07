using System;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

// Which lane a car is taken over on (SplineDriver.EngageFromCurrentPose / EngageKeepingLane). Pit road leaves the track
// at its entry and joins it again at its exit, and there a car racing past low on the track is as near pit road as one
// in it: the caution put the inside line of the pack onto pit road at 150 mph (Texas, 2026-12-07).
public class PitEntryEngageTests
{
    GameObject _package, _car;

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

    [TestCase("FortWorth")]
    [TestCase("Daytona")]
    [TestCase("WatkinsGlen")]
    public void ACarRacingPastPitRoadIsNotPutOnIt(string trackId)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Resources/TrackPackages/{trackId}.prefab");
        Assert.IsNotNull(prefab);
        _package = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        var trackType = Runtime("TrackBuilder");
        var splineType = Runtime("SplineDriver");
        var track = _package.GetComponentInChildren(trackType, true);
        _car = new GameObject("Car");
        var spline = _car.AddComponent(splineType);
        splineType.GetField("track").SetValue(spline, track);
        splineType.GetField("vehicleInfo").SetValue(spline, Resources.Load("Vehicles/Cup24"));
        splineType.GetMethod("Rebuild").Invoke(spline, null);

        var onPit = splineType.GetProperty("IsOnPit");
        var usePit = splineType.GetField("usePitLane");
        var onPitField = splineType.GetField("_onPit", BindingFlags.Instance | BindingFlags.NonPublic);
        var onRoad = trackType.GetMethod("IsOnMainRoad");
        var pitAt = trackType.GetMethod("SamplePitAt");
        float pitLength = (float)splineType.GetProperty("PitLength").GetValue(spline);

        bool Engage(string how, float mph, bool racing)
        {
            usePit.SetValue(spline, !racing);
            onPitField.SetValue(spline, !racing);
            splineType.GetMethod(how).Invoke(spline, new object[] { mph });
            return (bool)onPit.GetValue(spline);
        }

        int overlap = 0, inPits = 0;
        for (float d = 0f; d <= pitLength; d += 5f)
        {
            var sample = pitAt.Invoke(track, new object[] { d, null });
            var local = (Vector2)sample.GetType().GetField("position").GetValue(sample);
            _car.transform.position = track.transform.TransformPoint(new Vector3(local.x, local.y, 0f));
            if ((bool)onRoad.Invoke(track, new object[] { _car.transform.position }))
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
}
