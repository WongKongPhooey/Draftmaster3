using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

// An Indy Open Wheel race is run in the open-wheel car, by the field and by the player, on a road course. Every other
// championship, and Indy on an oval for now, races the stock car.
public class SeriesVehicleTests
{
    const string TrackKey = "track.current";
    const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    string _track;
    object _mode;
    GameObject _spawner, _player;

    static Type Runtime(string name)
    {
        var t = Type.GetType(name + ", Assembly-CSharp");
        Assert.IsNotNull(t, $"{name} is missing from Assembly-CSharp.");
        return t;
    }

    static FieldInfo Mode => Runtime("GameSession").GetField("CurrentMode", Any);

    [SetUp]
    public void Remember()
    {
        _track = PlayerPrefs.HasKey(TrackKey) ? PlayerPrefs.GetString(TrackKey) : null;
        _mode = Mode.GetValue(null);
    }

    [TearDown]
    public void PutBack()
    {
        if (_track != null) PlayerPrefs.SetString(TrackKey, _track); else PlayerPrefs.DeleteKey(TrackKey);
        Mode.SetValue(null, _mode);
        Runtime("SingleRaceField").GetMethod("Clear", Any).Invoke(null, null);
        if (_spawner != null) UnityEngine.Object.DestroyImmediate(_spawner);
        if (_player != null) UnityEngine.Object.DestroyImmediate(_player);
    }

    // What the field and the player's car are given when the race scene wakes up on this pick.
    void Race(string series, string carset, string trackId, out string field, out string player, out string playerBrain)
    {
        PlayerPrefs.SetString(TrackKey, trackId);
        Mode.SetValue(null, Enum.Parse(Mode.FieldType, "SingleRace"));
        var row = Activator.CreateInstance(Runtime("Draftmaster.Data.Series"));
        row.GetType().GetProperty("ShortName").SetValue(row, series);
        var drivers = Runtime("SimulatedField").GetMethod("Drivers", new[] { row.GetType() }).Invoke(null, new[] { row });
        Runtime("SingleRaceField").GetMethod("Set", Any).Invoke(null, new[] { carset, drivers });

        var stock = Resources.Load("Vehicles/Cup24");
        _player = new GameObject("PlayerCar");
        var brain = _player.AddComponent(Runtime("SplineDriver"));
        var pvc = _player.GetComponent(Runtime("PlayerVehicleController")) ?? _player.AddComponent(Runtime("PlayerVehicleController"));
        pvc.GetType().GetField("vehicleInfo").SetValue(pvc, stock);
        _spawner = new GameObject("Spawner");
        var spawner = _spawner.AddComponent(Runtime("GridSpawner"));
        spawner.GetType().GetField("vehicleInfo").SetValue(spawner, stock);
        spawner.GetType().GetMethod("Awake", Any).Invoke(spawner, null);

        string Car(object c) => ((UnityEngine.Object)c.GetType().GetField("vehicleInfo").GetValue(c))?.name;
        field = Car(spawner); player = Car(pvc); playerBrain = Car(brain);
    }

    [Test]
    public void AnIndyRoadRaceIsRunInTheOpenWheelCar()
    {
        Race("IOW", "irl24", "WatkinsGlen", out string field, out string player, out string brain);
        Assert.AreEqual("IndyRoad", field);
        Assert.AreEqual("IndyRoad", player);
        Assert.AreEqual("IndyRoad", brain, "Auto would plan the lap for a different car from the one it drives.");
    }

    [TestCase("IOW", "irl24", "FortWorth")]
    [TestCase("TRK", "cts25", "WatkinsGlen")]
    public void EverythingElseIsRunInTheStockCar(string series, string carset, string track)
    {
        Race(series, carset, track, out string field, out string player, out _);
        Assert.AreEqual("Cup24", field);
        Assert.AreEqual("Cup24", player);
    }

    // The stock car must not pick any of it up: everything an open-wheel car adds is neutral on it.
    [Test]
    public void TheStockCarHasNoDownforce()
    {
        var stock = Resources.Load("Vehicles/Cup24");
        float Value(string f) => (float)stock.GetType().GetField(f).GetValue(stock);
        Assert.AreEqual(0f, Value("downforce"));
        Assert.AreEqual(0f, Value("wakeGripLoss"));
        Assert.AreEqual(1f, Value("yawInertiaScale"));
        Assert.AreEqual(1f, Value("followHeadwayScale"));
    }
}
