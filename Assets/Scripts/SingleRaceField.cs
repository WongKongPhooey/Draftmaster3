using System.Collections.Generic;
using Draftmaster.Data;
using UnityEngine;

// The field a SINGLE RACE is run against when the championship picked is not the Cup: its own carset and its own
// drivers (Challenger = the xfi25 cars and the 2025 entry list behind them).
//
// The race scene's GridSpawner is authored for the Cup: cup26 paint, and the Drivers table, which is the Cup roster.
// SingleRaceUI.Launch parks the picked championship's field here before the scene loads, and GridSpawner and
// RosterLookup read it. Empty for a Cup pick, and for every other mode.
public static class SingleRaceField
{
    static readonly List<Driver> _drivers = new();
    static readonly Dictionary<int, Driver> _byNumber = new();
    static string _carset;

    public static bool Active => GameSession.CurrentMode == GameSession.Mode.SingleRace
                                 && _drivers.Count > 0 && !string.IsNullOrEmpty(_carset);

    public static string Carset => _carset;
    public static IReadOnlyList<Driver> Drivers => _drivers;

    public static void Set(string carset, IEnumerable<Driver> drivers)
    {
        Clear();
        if (string.IsNullOrEmpty(carset) || drivers == null) return;
        _carset = carset;

        var surnames = new Dictionary<string, int>();
        foreach (var d in drivers)
        {
            // #0 is a real car here (Sheldon Creed's), so only a negative number is no number.
            if (d == null || d.CarNumber < 0 || _byNumber.ContainsKey(d.CarNumber)) continue;
            _drivers.Add(d);
            _byNumber[d.CarNumber] = d;
            string last = d.LastName ?? "";
            surnames.TryGetValue(last, out int n);
            surnames[last] = n + 1;
        }

        for (int i = 0; i < _drivers.Count; i++)
        {
            var d = _drivers[i];
            // Rows built in memory have no id, and AIDriverBinding keeps each driver's event form by id.
            if (d.Id == 0) d.Id = -(i + 1);
            // The tower, the results and the rivalries know a driver by this name: two Burtons must not share one.
            if (string.IsNullOrEmpty(d.ShortName) && !string.IsNullOrEmpty(d.FirstName)
                && surnames[d.LastName ?? ""] > 1)
                d.ShortName = d.FirstName[0] + ". " + d.LastName;
        }
    }

    public static void Clear()
    {
        _drivers.Clear();
        _byNumber.Clear();
        _carset = null;
    }

    // The driver entered under `carNumber` in the race being run. False outside a single race with a field of its own.
    public static bool TryDriver(int carNumber, out Driver driver)
    {
        driver = null;
        return Active && _byNumber.TryGetValue(carNumber, out driver);
    }

    // Enter Play Mode without a domain reload keeps statics.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetOnLoad() => Clear();
}
