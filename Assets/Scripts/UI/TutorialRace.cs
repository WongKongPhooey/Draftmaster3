using Draftmaster.Data;
using UnityEngine;

// The title screen's TUTORIAL row: a single race with the picks already made — Daytona, the Cup field, the #89
// (Ace Emerson, the player's own car) — so the first thing a new player does is drive, with prompts over the
// race HUD walking them through the controls.
//
// It is a SINGLE RACE in every other respect (GameSession.Mode.SingleRace, launched through SingleRaceUI.Launch),
// so the career is parked by OneOffRacePrefs and put back on the way out to the title, exactly as a single race
// leaves it. Nothing here touches the career save.
//
// Active says "this race is the tutorial" for whatever draws the prompts. It is a static, not a pref: the
// tutorial lasts as long as the race it started, and the title screen switches it off when the player is back.
public static class TutorialRace
{
    public const string TrackId = "Daytona";
    public const int CarNumber = 89;

    // True from the TUTORIAL row until the title screen opens again.
    public static bool Active { get; private set; }

    // Starts the tutorial race. Returns null once the race scene is loading, else why it could not.
    public static string Start(string raceSceneName = "RaceScene")
    {
        Draftmaster.Data.Series cup = null;
        foreach (var s in SeriesRoster.AllSeries())
            if (SeriesRoster.IsSeededField(s)) { cup = s; break; }
        if (cup == null) return "No Cup series to race in.";

        Driver car = null;
        foreach (var d in SeriesRoster.Drivers(cup))
            if (d != null && d.CarNumber == CarNumber) { car = d; break; }
        if (car == null) return $"No #{CarNumber} in the Cup field.";

        Active = true;
        string problem = SingleRaceUI.Launch(TrackId, cup, car, raceSceneName);
        if (problem != null) Active = false;
        return problem;
    }

    public static void End() => Active = false;

    // Enter Play Mode without a domain reload keeps statics; a tutorial must not outlive the run that started it.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetOnLoad() => Active = false;
}
