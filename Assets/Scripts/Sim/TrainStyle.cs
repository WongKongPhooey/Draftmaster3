using UnityEngine;

namespace Draftmaster.Sim
{
    // How one driver runs in an oval lane train: how much room they leave over the train's own gap, how that comes and
    // goes, and where in the lane they like to sit. TrainFollow gives every car the same gap to the metre and the lane
    // gives every car the same line, so three wide at Texas the field read as a parade (Josh, 2026-12-19).
    //
    // Only ever MORE room than TrainFollow.Spec.Default: closer than that the Texas trains wrecked each other (the
    // 2026-12-18 note there). The most aggressive driver at their keenest runs the train gap itself.
    //
    // The room breathes slowly on purpose. Changing the gap means running at a different speed to the car ahead, and
    // down a train those add up: the swings here ask for about half a metre a second at 80 m/s.
    public static class TrainStyle
    {
        // Seconds of time gap over the train's own for the calmest driver; the most aggressive leaves none.
        public const float CalmHeadway = 0.10f;
        // Two drivers of the same temperament still differ: up to this much more (s).
        public const float HabitHeadway = 0.04f;
        // Closing up for a look and dropping back again: up to this much either way (s).
        public const float BreatheHeadway = 0.04f;
        // Never more than this in all (s): about 14 m at 80 m/s, so the car stays in the tow (35 m).
        public const float MaxHeadway = 0.18f;

        // A driver with a run on the car ahead closes right up to it before pulling out: the extra room goes over this
        // long (s), and comes back over this long once they give up or are by. From 20 m back the move needs that much
        // more clear road beside it, and the Texas sim made 8 passes for 18.
        public const float PressSeconds = 4f;
        public const float SettleSeconds = 12f;

        // How far off the middle of the lane a driver sits (m), and how far that drifts.
        public const float HabitLateral = 0.18f;
        public const float DriftLateral = 0.07f;
        // Across the road at most this fast (m/s): nobody sees it happen.
        public const float LateralRate = 0.12f;
        // With a car in another lane this near - along the track and across it (m, centre to centre) - the driver holds the
        // middle of the lane. Inside and Outside alone are further apart than that; with a Middle car between they are not.
        public const float AlongsideMetres = 18f;
        public const float AlongsideLateral = 4.5f;

        // `seed01`: the driver's own number, 0..1. `t`: seconds.
        public static float ExtraHeadway(float seed01, float aggression01, float t)
        {
            float calm = CalmHeadway * (1f - Mathf.Clamp01(aggression01)) + HabitHeadway * Pick(seed01, 1);
            return Mathf.Clamp(calm + BreatheHeadway * Wave(seed01, t, 2, 34f, 52f), 0f, MaxHeadway);
        }

        // One step of closing up: 0 = the driver's own gap, 1 = the train's, all their extra room given up.
        public static float Press(float press, bool wantsToPass, float dt) =>
            Mathf.MoveTowards(press, wantsToPass ? 1f : 0f, dt / (wantsToPass ? PressSeconds : SettleSeconds));

        // Metres off the middle of the lane, + to the right.
        public static float LaneOffset(float seed01, float t) =>
            HabitLateral * (2f * Pick(seed01, 5) - 1f) + DriftLateral * Wave(seed01, t, 6, 23f, 41f);

        // The train's gap law for this driver right now.
        public static TrainFollow.Spec Apply(in TrainFollow.Spec train, float extraHeadway)
        {
            var s = train;
            s.headwaySeconds += Mathf.Max(0f, extraHeadway);
            return s;
        }

        // A driver's number from their database id, so they race the same way every time.
        public static float SeedOf(int driverId) => Frac(driverId * 0.61803399f + 0.137f);

        // -1..1: two slow waves whose periods (s, between `shortest` and `longest`) and phases are the driver's own, so no
        // two cars move together and nobody repeats themselves.
        static float Wave(float seed01, float t, int salt, float shortest, float longest)
        {
            float a = Mathf.Lerp(shortest, longest, Pick(seed01, salt));
            float b = a * 1.7f;
            return 0.65f * Mathf.Sin(2f * Mathf.PI * (t / a + Pick(seed01, salt + 10)))
                 + 0.35f * Mathf.Sin(2f * Mathf.PI * (t / b + Pick(seed01, salt + 20)));
        }

        // 0..1, different for each `salt`.
        static float Pick(float seed01, int salt) => Frac(Mathf.Sin((seed01 * 97.13f + salt * 12.9898f) * 4.1414f) * 437.585f);

        static float Frac(float x) => x - Mathf.Floor(x);
    }
}
