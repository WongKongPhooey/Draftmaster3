using System;

namespace Draftmaster.Sim
{
    // SINGLE RACE > RACE SETTINGS: how much of the race weekend is run. Saved by number, so append only.
    public enum RaceFormat { RaceOnly, QualifyingAndRace, FullWeekend }

    // What each choice means. Pure: SingleRaceWeekend keeps the choice and runs the sessions, PracticeDirector
    // takes its clocks from here.
    public static class RaceFormatRules
    {
        public static readonly RaceFormat[] All = { RaceFormat.RaceOnly, RaceFormat.QualifyingAndRace, RaceFormat.FullWeekend };
        public const RaceFormat Default = RaceFormat.RaceOnly;

        // How long the sessions run, in the career and in a single race alike.
        public const int PracticeMinutes = 20;
        public const int QualifyingMinutes = 10;

        // A number nothing was saved under is the default.
        public static RaceFormat FromSaved(int saved) =>
            Array.IndexOf(All, (RaceFormat)saved) >= 0 ? (RaceFormat)saved : Default;

        public static RaceFormat StepBy(RaceFormat format, int dir) =>
            All[Math.Max(0, Math.Min(All.Length - 1, Array.IndexOf(All, format) + Math.Sign(dir)))];

        public static bool HasPractice(RaceFormat format) => format == RaceFormat.FullWeekend;
        public static bool HasQualifying(RaceFormat format) => format != RaceFormat.RaceOnly;

        public static string Label(RaceFormat format) => format switch
        {
            RaceFormat.QualifyingAndRace => "QUALIFYING AND RACE",
            RaceFormat.FullWeekend => "FULL WEEKEND",
            _ => "RACE ONLY",
        };

        public static string Note(RaceFormat format) => format switch
        {
            RaceFormat.QualifyingAndRace => $"{QualifyingMinutes} minutes of qualifying sets the grid, then the race.",
            RaceFormat.FullWeekend => $"Practice ({PracticeMinutes} min), qualifying ({QualifyingMinutes} min), then the race.",
            _ => "Straight to the race, from a random place on the grid.",
        };
    }
}
