using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

// Once the race results are up, the race HUD (rev counter, track map, lap/position blocks, timing strip,
// leaderboard, broadcast ticker) stands down for the whole Results phase on RaceDirector.InResults, and the touch
// driving controls stand down while the table is actually on screen (RaceDirector.ResultsOnScreen) — a one-off
// race's victory lap folds the table away and needs the pedals back.
//
// The runtime lives in Assembly-CSharp, which a test assembly cannot reference, so this goes through reflection
// the way WinnerVictoryLapTests does.
public class RaceResultsOverlayTests
{
    GameObject _go;
    Component _director;
    object _previousInstance;

    static Type Director => Type.GetType("RaceDirector, Assembly-CSharp");

    static PropertyInfo InstanceProp =>
        Director.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public);

    static bool StaticBool(string name)
    {
        var p = Director.GetProperty(name, BindingFlags.Static | BindingFlags.Public);
        Assert.IsNotNull(p, "RaceDirector." + name + " is missing.");
        return (bool)p.GetValue(null);
    }

    void SetField(string field, object value)
    {
        var f = Director.GetField(field, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(f, "RaceDirector." + field + " is missing.");
        f.SetValue(_director, value);
    }

    void SetPhase(string phase) =>
        SetField("_phase", Enum.Parse(Director.GetNestedType("Phase", BindingFlags.NonPublic), phase));

    [SetUp]
    public void MakeDirector()
    {
        Assert.IsNotNull(Director, "RaceDirector is missing from Assembly-CSharp.");
        _previousInstance = InstanceProp.GetValue(null);
        _go = new GameObject("RaceResultsOverlayTests");
        _director = _go.AddComponent(Director);
        InstanceProp.SetValue(null, _director);
    }

    [TearDown]
    public void Cleanup()
    {
        InstanceProp.SetValue(null, _previousInstance);
        if (_go != null) UnityEngine.Object.DestroyImmediate(_go);
    }

    [Test]
    public void RacingIsNotResults()
    {
        SetPhase("Racing");
        Assert.IsFalse(StaticBool("InResults"));
        Assert.IsFalse(StaticBool("ResultsOnScreen"));
    }

    [Test]
    public void ResultsTableUpHidesHudAndTouchControls()
    {
        SetPhase("Results");
        Assert.IsTrue(StaticBool("InResults"), "the race HUD should stand down once the results are up");
        Assert.IsTrue(StaticBool("ResultsOnScreen"), "the touch controls should stand down under the table");
    }

    [Test]
    public void VictoryLapFoldsTableButKeepsHudDown()
    {
        SetPhase("Results");
        SetField("_panelHidden", true);
        Assert.IsTrue(StaticBool("InResults"), "the race is still over on the victory lap");
        Assert.IsFalse(StaticBool("ResultsOnScreen"), "the pedals come back for the victory lap");
    }

    [Test]
    public void BackOnFootIsNotResults()
    {
        SetPhase("Done");
        Assert.IsFalse(StaticBool("InResults"));
        Assert.IsFalse(StaticBool("ResultsOnScreen"));
    }
}
