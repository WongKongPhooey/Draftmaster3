using UnityEngine;

namespace Draftmaster.Sim
{
    // Stage racing, as the modern Cup Series runs it: the race is cut into stages, the field races to the line at the
    // end of each as if it were the finish, the first eight score points, and a caution lets everybody pit before the
    // race goes on. Pure rules - RaceDirector.Stages keeps the score, FullCourseCaution throws the caution, and
    // AIRacingBehaviour reads RunIn01 for how hard the closing laps are raced.
    public static class StageRules
    {
        // A stage caution costs about three laps behind the safety car, so a race under this has no room for one.
        public const int MinRaceLaps = 10;
        // A second stage end only where there are enough laps between the cautions to race.
        public const int MinRaceLapsForTwo = 30;

        // How many stages end before the race's last one.
        public static int StageEnds(int raceLaps) => raceLaps < MinRaceLaps ? 0 : raceLaps < MinRaceLapsForTwo ? 1 : 2;

        // The lap the stage (1, 2) ends on the completion of, in a race with this many stage ends: a third of the way in with
        // one, a quarter and half way with two, so the last run to the flag is always the longest (Josh, 2026-12-28).
        // 0 = no such stage.
        public static int EndLap(int raceLaps, int stage, int ends) =>
            stage < 1 || stage > ends ? 0 : Mathf.RoundToInt(raceLaps * stage / (ends + 2f));

        public static int EndLap(int raceLaps, int stage) => EndLap(raceLaps, stage, StageEnds(raceLaps));

        // The most laps between one stage end (or the green) and the next (or the flag): the run a tank of fuel is sized to
        // need a stop in (FuelPlan.StintLaps). 0 = no stages.
        public static int LongestStage(int raceLaps) => LongestStage(raceLaps, StageEnds(raceLaps));

        public static int LongestStage(int raceLaps, int ends)
        {
            int from = 0, longest = 0;
            if (ends <= 0) return 0;
            for (int s = 1; s <= ends; s++)
            {
                int end = EndLap(raceLaps, s, ends);
                longest = Mathf.Max(longest, end - from);
                from = end;
            }
            return Mathf.Max(longest, raceLaps - from);
        }

        // ---- Points ----

        public const int PlacesPaid = 8;

        // 8 for winning the stage down to 1 for eighth.
        public static int Points(int position) => position >= 1 && position <= PlacesPaid ? PlacesPaid + 1 - position : 0;

        // ---- The finish ----

        // The caution waits for the main group to cross the line, so the race to it is run out at full speed. The group is
        // home at the first hole this long (m) behind a car that has crossed, once the points are settled...
        public const float GroupGapM = 150f;
        // ...or this long (s) after the winner, however the field is strung out: they are back round in 40-50 s.
        public const float MaxWaitSeconds = 12f;

        // crossed: cars that have finished the stage. nextGapM: how far short of the line the next car on the lead lap is
        // (infinity for none left to come).
        public static bool GroupHome(int crossed, float nextGapM, float secondsSinceWinner)
        {
            if (crossed <= 0) return false;
            if (secondsSinceWinner >= MaxWaitSeconds || float.IsPositiveInfinity(nextGapM)) return true;
            return crossed >= PlacesPaid && nextGapM > GroupGapM;
        }

        // ---- The run-in ----

        // The last laps of a stage and of the race are raced harder: full bump drafting, and never mind the engine - it
        // gets to cool under the caution, or after the flag.
        public const float RunInLaps = 2f;
        const float RunInRampLaps = 0.25f;

        // 0 until RunInLaps from the end, 1 from a quarter of a lap later. endLap 0 = nothing to run in to.
        public static float RunIn01(float leaderLaps, int endLap)
        {
            if (endLap <= 0) return 0f;
            return Mathf.Clamp01((leaderLaps - (endLap - RunInLaps)) / RunInRampLaps);
        }
    }
}
