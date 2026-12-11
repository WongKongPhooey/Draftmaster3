using UnityEngine;

namespace Draftmaster.Sim
{
    // SINGLE RACE > RACE SETTINGS: the field's difficulty for this one race, 50% to 100% (Josh, 2026-12-10). Separate
    // from OPTIONS > AI STRENGTH, which is the career's. It only ever touches the AI: the player's car - and with it every
    // lap time and fastest lap the player sets - is the same at any difficulty. The AI teammates race at it too.
    //
    // 100% is the field as it races in the career at full strength. Going down, rather than only slowing the AI right
    // down (a field crawling round reads as broken, not easy), several things ease off together:
    //   * pace and grip   - 100% x1.00 down to x0.80 at 50%: about 8% of a lap, the same as the career's lowest
    //                       AI STRENGTH (80%), since a lap moves ~0.4% per 1% of grip and power together;
    //   * aggression      - they go for gaps later, defend less and leave more room (x1.0 down to x0.6);
    //   * mistakes        - lapses come more often (x1 up to x3).
    // Pure: RaceDifficulty keeps the setting, AIDriverBinding applies it, RaceDifficultyRulesTests pin it.
    public static class RaceDifficultyRules
    {
        public const int Min = 50, Max = 100, Step = 5, Default = 100;
        public const float PaceAtMin = 0.80f, AggressionAtMin = 0.6f, MistakesAtMin = 3f;

        public static int Clamp(int percent) => Mathf.Clamp(percent, Min, Max);

        // Left / right: a step, stopping at the ends.
        public static int StepBy(int percent, int dir) => Clamp(Clamp(percent) + System.Math.Sign(dir) * Step);

        // How far down from 100% (0 at 100%, 1 at 50%).
        static float Ease(int percent) => (Max - Clamp(percent)) / (float)(Max - Min);

        public static float PaceScale(int percent) => Mathf.Lerp(1f, PaceAtMin, Ease(percent));
        public static float AggressionScale(int percent) => Mathf.Lerp(1f, AggressionAtMin, Ease(percent));
        public static float MistakeScale(int percent) => Mathf.Lerp(1f, MistakesAtMin, Ease(percent));

        // Where the slider's fill reaches (0 at 50%, 1 at 100%).
        public static float Fill(int percent) => 1f - Ease(percent);

        public static string Format(int percent) => Clamp(percent) + "%";

        public static string Describe(int percent)
        {
            int p = Clamp(percent);
            if (p >= Max) return "The field at full pace.";
            if (p >= 85) return "A little off the pace, and a little more forgiving.";
            if (p >= 70) return "Slower, more mistakes, and they leave you more room.";
            return "Well off the pace: they make mistakes and give way.";
        }
    }
}
