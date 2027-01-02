using System.Collections.Generic;
using Draftmaster.Sim;
using Draftmaster.Weekend;
using UnityEngine;
using UnityEngine.SceneManagement;

// The sessions of a SINGLE RACE: just the race, qualifying and the race, or practice, qualifying and the race
// (RACE SETTINGS screen). They are the career's own practice and qualifying (PracticeDirector), each one a load of the
// race scene, but with no weekend sheet behind them: when one ends the next one loads.
//
// The qualifying grid is kept here and not in RaceWeekend.GridOrder, which is the career's and is saved to disk.
// Nothing here outlives the run: the title screen clears it (OneOffRacePrefs.Restore).
public static class SingleRaceWeekend
{
    public const string FormatKey = "SingleRaceFormat";

    // The last choice made, which the settings screen opens on.
    public static RaceFormat Format
    {
        get => RaceFormatRules.FromSaved(PlayerPrefs.GetInt(FormatKey, (int)RaceFormatRules.Default));
        set { PlayerPrefs.SetInt(FormatKey, (int)value); PlayerPrefs.Save(); FramePrefs.Invalidate(); }
    }

    // This event's qualifying result, pole first. Null = no qualifying was run.
    public static List<RaceWeekend.GridEntry> Grid;

    // A session of this event has already been driven, so the balance and steering chosen in it carry on.
    public static bool LaterSession { get; private set; }

    // A new event: nothing qualified, nothing driven. Sets the session the race scene opens on.
    public static void Begin(RaceFormat format)
    {
        Clear();
        RaceWeekend.Current = RaceFormatRules.HasPractice(format) ? RaceWeekend.Session.Practice
                            : RaceFormatRules.HasQualifying(format) ? RaceWeekend.Session.Qualifying
                            : RaceWeekend.Session.Race;
    }

    public static void Clear()
    {
        Grid = null;
        LaterSession = false;
    }

    public static RaceWeekend.Session Next(RaceWeekend.Session session) =>
        session == RaceWeekend.Session.Practice ? RaceWeekend.Session.Qualifying : RaceWeekend.Session.Race;

    // The session just driven is over (PracticeDirector.StartRace): on to the next one.
    public static void LoadNextSession()
    {
        // A phone turned upright for the swing camera comes back round first, as on every other scene change.
        if (DriveOrientationController.HoldSceneChangeForLandscape(LoadNextSession)) return;
        LaterSession = true;
        RaceWeekend.Current = Next(RaceWeekend.Current);
        LoadingScreen.Load(SceneManager.GetActiveScene().name);
    }

    // What the setup sheet opens on: the defaults in the first session, then the balance and steering last confirmed in
    // this event, with fuel and tape back to the defaults each session - the career weekend's rule.
    public static CarSetup OpeningSetup()
    {
        var setup = CarSetup.SessionDefaults();
        if (!LaterSession) return setup;
        var last = CarSetup.Load();
        setup.balance = last.balance;
        setup.steeringRatio = last.steeringRatio;
        return setup;
    }

    // Enter Play Mode without a domain reload keeps statics.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetOnLoad() => Clear();
}
