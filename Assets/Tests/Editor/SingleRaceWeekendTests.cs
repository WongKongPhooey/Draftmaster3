using System;
using System.Collections;
using System.Reflection;
using Draftmaster.Sim;
using NUnit.Framework;
using UnityEngine;

// A SINGLE RACE with practice and qualifying in front of it: which session it opens on, what follows, and that its
// qualifying grid stays out of the career's. Assembly-CSharp can't be referenced from here, so it is by reflection.
public class SingleRaceWeekendTests
{
    const BindingFlags Statics = BindingFlags.Public | BindingFlags.Static;
    const string CareerGridKey = "raceweekend.grid";

    static Type Game(string name) => Type.GetType(name + ", Assembly-CSharp", throwOnError: true);
    static readonly Type Weekend = Game("RaceWeekend"), Single = Game("SingleRaceWeekend"), Session = Game("GameSession");
    static readonly FieldInfo Mode = Session.GetField("CurrentMode", Statics), Current = Weekend.GetField("Current", Statics);

    object _mode, _current;

    [SetUp]
    public void Save()
    {
        _mode = Mode.GetValue(null);
        _current = Current.GetValue(null);
        SetMode("SingleRace");
    }

    [TearDown]
    public void Restore()
    {
        Single.GetMethod("Clear", Statics).Invoke(null, null);
        Mode.SetValue(null, _mode);
        Current.SetValue(null, _current);
    }

    static void SetMode(string mode) => Mode.SetValue(null, Enum.Parse(Mode.FieldType, mode));
    static void Begin(RaceFormat format) => Single.GetMethod("Begin", Statics).Invoke(null, new object[] { format });
    static bool Is(string property) => (bool)Weekend.GetProperty(property, Statics).GetValue(null);
    static void GoToNext() =>
        Current.SetValue(null, Single.GetMethod("Next", Statics).Invoke(null, new[] { Current.GetValue(null) }));

    [Test]
    public void RaceOnlyOpensOnTheRace()
    {
        Begin(RaceFormat.RaceOnly);
        Assert.IsTrue(Is("IsRaceSession"));
    }

    [Test]
    public void QualifyingAndRaceOpensOnQualifying()
    {
        Begin(RaceFormat.QualifyingAndRace);
        Assert.IsTrue(Is("IsQualifying"));
        GoToNext();
        Assert.IsTrue(Is("IsRaceSession"));
    }

    [Test]
    public void TheFullWeekendRunsPracticeQualifyingRace()
    {
        Begin(RaceFormat.FullWeekend);
        Assert.IsTrue(Is("IsPractice"));
        GoToNext();
        Assert.IsTrue(Is("IsQualifying"));
        GoToNext();
        Assert.IsTrue(Is("IsRaceSession"));
    }

    [Test]
    public void OtherOneOffRacesHaveNoPractice()
    {
        Begin(RaceFormat.FullWeekend);
        SetMode("MasterDraft");
        Assert.IsTrue(Is("IsRaceSession"));
        SetMode("Multiplayer");
        Assert.IsTrue(Is("IsRaceSession"));
    }

    [Test]
    public void TheSingleRaceGridIsNotTheCareers()
    {
        string before = PlayerPrefs.GetString(CareerGridKey, "");
        var gridOf = Weekend.GetProperty("SessionGrid", Statics);
        var grid = (IList)Activator.CreateInstance(gridOf.PropertyType);
        grid.Add(Activator.CreateInstance(Game("RaceWeekend+GridEntry")));

        gridOf.SetValue(null, grid);
        Assert.AreSame(grid, gridOf.GetValue(null));
        Assert.AreEqual(before, PlayerPrefs.GetString(CareerGridKey, ""), "Single Race qualifying overwrote the career's saved grid.");
        SetMode("MasterDraft");
        Assert.IsNull(gridOf.GetValue(null), "A Master Draft race draws its grid.");

        SetMode("SingleRace");
        Begin(RaceFormat.RaceOnly);
        Assert.IsNull(gridOf.GetValue(null), "The last event's grid carried into a new race.");
    }

    // Balance and steering carry from practice to the race; fuel and tape go back to the defaults.
    [Test]
    public void TheFirstSessionOpensOnTheDefaultSetup()
    {
        Begin(RaceFormat.FullWeekend);
        var opening = Single.GetMethod("OpeningSetup", Statics).Invoke(null, null);
        var defaults = Game("CarSetup").GetMethod("SessionDefaults", Statics).Invoke(null, null);
        foreach (string f in new[] { "tape", "fuelLitres", "balance", "steeringRatio" })
            Assert.AreEqual(defaults.GetType().GetField(f).GetValue(defaults), opening.GetType().GetField(f).GetValue(opening), f);
    }
}
