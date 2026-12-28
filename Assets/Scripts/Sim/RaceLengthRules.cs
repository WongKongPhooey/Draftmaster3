using System;

namespace Draftmaster.Sim
{
    // SINGLE RACE > RACE SETTINGS: how much of the real race distance this one is run over, and whether it is run in stages
    // (Josh, 2026-12-27). The real distance is the Cup race's lap count at the track (TrackDimensions.cupLaps): Daytona 200
    // laps, so 10% is 20. Pure: RaceLength keeps the settings, RaceDirector and the fuel plan read them.
    public static class RaceLengthRules
    {
        public static readonly int[] Percents = { 3, 5, 10, 20, 25, 33, 50, 100 };
        public const int Default = 10;
        // Stages from this much of the distance up.
        public const int StagesFromPercent = 20;
        // One stage end up to this much of the distance, two over it (Josh, 2026-12-28).
        public const int OneStageUpToPercent = 33;
        // The settings screen says whether a stop is needed up to this much of the distance: over it, of course one is.
        public const int PitNoteUpToPercent = 25;
        // A tank doesn't last the distance from here up, so everybody stops: under green if no caution comes along first.
        // Shorter, nobody has to stop at all.
        public const int FuelStopFromPercent = 10;
        public const int MinLaps = 3;

        // The nearest length on offer.
        public static int Clamp(int percent)
        {
            int best = Percents[0];
            foreach (int p in Percents) if (Math.Abs(p - percent) < Math.Abs(best - percent)) best = p;
            return best;
        }

        public static int StepBy(int percent, int dir)
        {
            int i = Array.IndexOf(Percents, Clamp(percent)) + Math.Sign(dir);
            return Percents[Math.Max(0, Math.Min(Percents.Length - 1, i))];
        }

        // 0 for a track whose real distance isn't known, so the caller keeps its own.
        public static int Laps(int fullLaps, int percent) =>
            fullLaps <= 0 ? 0 : Math.Max(Math.Min(MinLaps, fullLaps),
                                         (int)Math.Round(fullLaps * Clamp(percent) / 100.0, MidpointRounding.AwayFromZero));

        public static bool StagesOffered(int percent) => Clamp(percent) >= StagesFromPercent;

        // Off whenever they are not offered, whatever was picked at a longer distance.
        public static bool StagesOn(int percent, bool wanted) => wanted && StagesOffered(percent);

        // How many stages end before the race's last one.
        public static int StageEnds(int percent) =>
            !StagesOffered(percent) ? 0 : Clamp(percent) <= OneStageUpToPercent ? 1 : 2;

        // What the settings screen says under the lengths, for a race that comes to `laps`.
        public static string Note(int percent, int laps)
        {
            percent = Clamp(percent);
            if (percent >= 100) return $"{laps} laps. Good luck.";
            if (percent > PitNoteUpToPercent) return $"{laps} laps.";
            return $"{laps} laps. " + (RequiredStops(percent, 1) > 0 ? "You will need to pit." : "No pit stop needed.");
        }

        // Fuel stops the distance needs, out of the `normal` number for a race.
        public static int RequiredStops(int percent, int normal) => Clamp(percent) >= FuelStopFromPercent ? normal : 0;
    }
}
