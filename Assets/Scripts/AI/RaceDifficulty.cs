using Draftmaster.Sim;
using UnityEngine;

// The SINGLE RACE difficulty (RACE SETTINGS screen): kept in PlayerPrefs so the next single race opens on the last one
// picked, and in force only in a single race - the career has OPTIONS > AI STRENGTH instead (AIDifficulty), and
// Master Draft its series' AI level. What it means is Draftmaster.Sim.RaceDifficultyRules; AIDriverBinding applies it
// to each AI car as it is bound, so the player's own car is never touched.
public static class RaceDifficulty
{
    public const string Key = "SingleRaceDifficultyPercent";

    public static int Percent
    {
        get => RaceDifficultyRules.Clamp(PlayerPrefs.GetInt(Key, RaceDifficultyRules.Default));
        set { PlayerPrefs.SetInt(Key, RaceDifficultyRules.Clamp(value)); PlayerPrefs.Save(); }
    }

    public static bool InForce => GameSession.IsSingleRace;

    // This race's difficulty, or 100% (no change) outside a single race.
    public static int InForcePercent => InForce ? Percent : RaceDifficultyRules.Max;
}
