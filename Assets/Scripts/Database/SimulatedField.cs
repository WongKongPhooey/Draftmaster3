using System.Collections.Generic;
using Draftmaster.Data;
using Draftmaster.Weekend;

// The National and Truck fields as Drivers rows, so the RV laptop can show them and scouting has something to
// uncover. Those two championships run every weekend off their real 2025 entry lists (SeriesEntryLists2025)
// with no rows in the Drivers table; this gives each driver a stat line, and their real number, team, make
// and age.
//
// The Indy Open Wheel field (IndyEntryList2024) is rated the same way. It has no part in the race weekend, so it is
// not a RacingSeries: ask by the Series row (CarsetOf, Drivers).
//
// Built in memory, never written to the database, and the same every time: each driver's ratings come from a
// hash of their name, and roster order is talent order (the simulator seeds its grid off it), so the top of
// the list rates higher. Trucks sit a rung below National, and both below the Cup field's real ratings.
public static class SimulatedField
{
    // The Challenger Series row (DummySeries). It runs the xfi25 cars, so it lists the field they belong to.
    public const string ChallengerCode = "CHL";

    // Series rows (ShortName) for the championships that only exist as names.
    public static bool TryRacingSeries(Draftmaster.Data.Series row, out RacingSeries series)
    {
        series = RacingSeries.Cup;
        if (row == null) return false;
        if (row.ShortName == ChallengerCode) { series = RacingSeries.National; return true; }
        if (row.ShortName == SeriesCatalog.ShortCode(RacingSeries.National)) { series = RacingSeries.National; return true; }
        if (row.ShortName == SeriesCatalog.ShortCode(RacingSeries.Trucks)) { series = RacingSeries.Trucks; return true; }
        return false;
    }

    public static bool IsIndy(Draftmaster.Data.Series row) => row != null && row.ShortName == IndyEntryList2024.SeriesCode;

    // The paint a championship with a field here races in ("xfi25"); null when it has none (the Cup's field is the
    // Drivers table, and the rest have nobody entered).
    public static string CarsetOf(Draftmaster.Data.Series row)
    {
        if (IsIndy(row)) return IndyEntryList2024.Carset;
        if (!TryRacingSeries(row, out var racing)) return null;
        return racing == RacingSeries.Trucks ? "cts25" : "xfi25";
    }

    // The field for a Series row; empty when it has none here.
    public static List<Driver> Drivers(Draftmaster.Data.Series row)
    {
        if (IsIndy(row)) return IndyDrivers();
        return TryRacingSeries(row, out var racing) ? Drivers(racing) : new List<Driver>();
    }

    public static List<Driver> IndyDrivers()
    {
        var entries = IndyEntryList2024.Entries;
        var list = new List<Driver>(entries.Count);
        for (int i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            var d = Rate(e.Name, IndySalt, 50, 88, 1f - i / (float)(entries.Count - 1));
            d.FirstName = e.First; d.LastName = e.Last; d.CarNumber = e.Number;
            d.TeamName = e.Team; d.Manufacturer = e.Manufacturer; d.Age = SeasonYear - e.BirthYear;
            // Open-wheel drivers: this is the car they know, and dirt is not.
            (d.OpenWheel, d.DirtCourses) = (System.Math.Max(d.OpenWheel, d.DirtCourses), System.Math.Min(d.OpenWheel, d.DirtCourses));
            list.Add(d);
        }
        list.Sort((a, b) => a.CarNumber.CompareTo(b.CarNumber));
        return list;
    }

    // Keeps a driver's Indy ratings apart from the same name's in another series (which salt by RacingSeries).
    const int IndySalt = 97 * 7919;

    public static List<Driver> Drivers(RacingSeries series)
    {
        var names = SeriesSimulator.RosterFor(series);
        var entries = SeriesEntryLists2025.For(series);
        var list = new List<Driver>(names.Length);
        // Ability band for the series: the bottom of the field to the top of it.
        int floor = series == RacingSeries.National ? 44 : 36;
        int ceiling = series == RacingSeries.National ? 72 : 64;

        for (int i = 0; i < names.Length; i++)
        {
            string name = names[i];
            float talent = names.Length > 1 ? 1f - i / (float)(names.Length - 1) : 1f;   // 1 = top of the list
            var d = Rate(name, (int)series * 7919, floor, ceiling, talent);

            int space = name.IndexOf(' ');
            bool real = i < entries.Count;
            d.FirstName = real ? entries[i].First : space > 0 ? name.Substring(0, space) : name;
            d.LastName = real ? entries[i].Last : space > 0 ? name.Substring(space + 1) : "";
            d.CarNumber = SeriesSimulator.NumberFor(series, i);
            if (real && entries[i].BirthYear > 0) d.Age = SeasonYear - entries[i].BirthYear;
            d.TeamName = real ? entries[i].Team : "";
            d.Manufacturer = real ? entries[i].Manufacturer : "";
            list.Add(d);
        }
        list.Sort((a, b) => a.CarNumber.CompareTo(b.CarNumber));
        return list;
    }

    // A driver's ratings, the same every time for a name and salt. talent 0..1 places them in the ability band. The
    // order of the draws is the ratings: adding one in the middle changes every driver after it.
    static Driver Rate(string name, int salt, int floor, int ceiling, float talent)
    {
        var rng = new System.Random(DriverScouting.Seed(name) ^ salt);
        int ability = Clamp(floor + (int)((ceiling - floor) * talent) + rng.Next(-4, 5), 1, Driver.AbilityMax);
        int Stat() => Clamp((int)(ability / 5f) + rng.Next(-4, 5), 1, Driver.StatMax);

        var d = new Driver
        {
            Age = 19 + rng.Next(0, 22),
            CurrentAbility = ability,
            PotentialAbility = Clamp(ability + rng.Next(0, 21), ability, Driver.AbilityMax),
        };
        d.ShortTracks = Stat(); d.Speedways = Stat(); d.Superspeedways = Stat();
        d.RoadCourses = Stat(); d.DirtCourses = Stat(); d.OpenWheel = Clamp(Stat() - 4, 1, Driver.StatMax);
        d.Qualifying = Stat(); d.Consistency = Stat(); d.Aggression = Stat(); d.Awareness = Stat();
        d.Adaptability = Stat(); d.TyreManagement = Stat(); d.FuelManagement = Stat();
        d.SponsorAppeal = Clamp(Stat() - 3, 1, Driver.StatMax);
        d.FanAppeal = Clamp(Stat() - 3, 1, Driver.StatMax);
        d.Prestige = Clamp(Stat() - 4, 1, Driver.StatMax);
        return d;
    }

    // The season the game opens on (CupRoster2026), which ages are counted to.
    const int SeasonYear = 2026;

    static int Clamp(int v, int lo, int hi) => v < lo ? lo : v > hi ? hi : v;
}
