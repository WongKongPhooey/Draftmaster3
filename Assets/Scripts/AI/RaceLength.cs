using Draftmaster.Sim;
using UnityEngine;

// The SINGLE RACE distance and stages (RACE SETTINGS screen): kept in PlayerPrefs so the next single race opens on the
// last ones picked, and in force only in a single race - not the tutorial, whose wreck is staged on a race of its own
// length. What they mean is Draftmaster.Sim.RaceLengthRules.
public static class RaceLength
{
    public const string PercentKey = "SingleRaceLengthPercent";
    public const string StagesKey = "SingleRaceStages";

    public static int Percent
    {
        get => RaceLengthRules.Clamp(PlayerPrefs.GetInt(PercentKey, RaceLengthRules.Default));
        set { PlayerPrefs.SetInt(PercentKey, RaceLengthRules.Clamp(value)); PlayerPrefs.Save(); }
    }

    // As picked at a distance that offers them (on until switched off); StagesOn says whether this race has any.
    public static bool StagesWanted
    {
        get => PlayerPrefs.GetInt(StagesKey, 1) != 0;
        set { PlayerPrefs.SetInt(StagesKey, value ? 1 : 0); PlayerPrefs.Save(); }
    }

    public static bool InForce => GameSession.IsSingleRace && !TutorialRace.Active;

    // Whether the settings allow this race stages; a race they don't cover is left to its own length (StageRules).
    public static bool StagesAllowed => !InForce || RaceLengthRules.StagesOn(Percent, StagesWanted);

    // Fuel stops this race needs: none in a very short single race, else TrackConditions.FuelRequiredStops.
    public static int RequiredStops =>
        InForce ? RaceLengthRules.RequiredStops(Percent, TrackConditions.FuelRequiredStops) : TrackConditions.FuelRequiredStops;
}
