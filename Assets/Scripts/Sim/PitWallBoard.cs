using UnityEngine;

namespace Draftmaster.Sim
{
    // The sums behind the crew chief's screens (CrewChiefConsole): when a tank runs dry, what the pit wall can
    // guess about somebody else's car, whether a stop pays for itself, and how far the pit box's roof has faded.
    //
    // Laps are counted as RaceDirector counts them: lapsRun is whole racing laps plus the share of the current one, so
    // a car on its first lap reads 0..1 and the HUD calls that lap 1.
    public static class PitWallBoard
    {
        // Laps a tank still holds at this burn; infinite when the burn is not known.
        public static float LapsOfFuel(float litres, float litresPerLap) =>
            litresPerLap > 1e-5f ? Mathf.Max(0f, litres) / litresPerLap : float.PositiveInfinity;

        // The lap, as the HUD numbers them, the tank runs dry on. 0 = not known.
        public static int RunsDryOnLap(float lapsRun, float lapsOfFuel)
        {
            if (float.IsInfinity(lapsOfFuel) || float.IsNaN(lapsOfFuel)) return 0;
            return Mathf.FloorToInt(Mathf.Max(0f, lapsRun) + Mathf.Max(0f, lapsOfFuel)) + 1;
        }

        // Laps this car has left to drive. The race is over for everybody when the leader finishes it, so a car a lap
        // down has a lap less to find fuel for. -1 = race distance not known.
        public static float LapsToGo(int raceLaps, float leaderLapsRun, float lapsRun)
        {
            if (raceLaps <= 0) return -1f;
            int lapsDown = Mathf.Max(0, Mathf.FloorToInt(leaderLapsRun - lapsRun));
            return Mathf.Max(0f, raceLaps - lapsDown - lapsRun);
        }

        // ---- other people's cars ----
        // What the wall makes of a figure it cannot measure (a rival's tank, their tyres): the truth, read a few percent
        // out - always the same way for the same car, so the number does not jitter - and to the nearest 5%.
        public const float RoughSpread = 0.06f;
        public const float RoughStep = 0.05f;

        public static float Rough01(float actual01, int carSeed)
        {
            float error = (Hash01(carSeed) * 2f - 1f) * RoughSpread;
            float read = Mathf.Clamp01(actual01 + error);
            return Mathf.Clamp01(Mathf.Round(read / RoughStep) * RoughStep);
        }

        static float Hash01(int seed)
        {
            unchecked
            {
                uint h = (uint)seed * 2654435761u;
                h ^= h >> 15;
                h *= 2246822519u;
                h ^= h >> 13;
                return (h & 0xFFFF) / 65535f;
            }
        }

        // ---- stops ----
        // Seconds a stop costs against staying out: the length of pit road at its limit and the time in the box, less
        // the stretch of track it bypasses at racing speed.
        public static float StopCostSeconds(float pitLengthM, float pitLimitMps, float boxSeconds,
                                            float trackStretchM, float racingMps)
        {
            float pit = pitLimitMps > 0.1f ? Mathf.Max(0f, pitLengthM) / pitLimitMps : 0f;
            float track = racingMps > 0.1f ? Mathf.Max(0f, trackStretchM) / racingMps : 0f;
            return Mathf.Max(0f, pit + Mathf.Max(0f, boxSeconds) - track);
        }

        // Laps until a stop has paid for itself; infinite when it gains nothing.
        public static float PaybackLaps(float stopCostSeconds, float gainPerLap) =>
            gainPerLap > 1e-3f ? Mathf.Max(0f, stopCostSeconds) / gainPerLap : float.PositiveInfinity;

        // Whole laps a stop this long puts a car down, with the field lapping in `lapSeconds` (the safety car's lap, under
        // a caution).
        public static int LapsLost(float stopCostSeconds, float lapSeconds) =>
            lapSeconds > 0.1f ? Mathf.FloorToInt(Mathf.Max(0f, stopCostSeconds) / lapSeconds) : 0;

        // ---- pace ----
        // A gap between two lap times this small is the same pace.
        public const float LevelPaceSeconds = 0.02f;

        public enum Pace { Unknown, Level, Faster, Slower }

        // How a rival's last lap compares with ours.
        public static Pace Compare(float theirLap, float ourLap)
        {
            if (theirLap <= 0f || ourLap <= 0f) return Pace.Unknown;
            float d = theirLap - ourLap;
            if (Mathf.Abs(d) < LevelPaceSeconds) return Pace.Level;
            return d < 0f ? Pace.Faster : Pace.Slower;
        }

        // A car's last lap against ours, in seconds: "+0.25" is a quarter of a second slower than us. "--" = no lap to
        // compare.
        public static string PaceDelta(float theirLap, float ourLap) =>
            theirLap <= 0f || ourLap <= 0f ? "--" : (theirLap - ourLap).ToString("+0.00;-0.00;0.00");

        // Is a lap time that was set `age` seconds ago still the car's previous lap? A car that has since pitted or
        // stopped has an old time left standing, and it is not its pace any more.
        public static bool IsPreviousLap(float lapSeconds, float age) =>
            lapSeconds > 0f && age >= 0f && age < lapSeconds * 1.5f + 5f;

        // ---- the table of cars ----
        // Rows to draw with room for `fit` of them and our own always in the middle one: an odd number, and no more than
        // it takes to show all `cars` from either end of the order.
        public static int CentredRows(int fit, int cars)
        {
            int rows = Mathf.Clamp(fit, 1, Mathf.Max(1, cars * 2 - 1));
            return rows % 2 == 0 ? rows - 1 : rows;
        }

        // ---- the roof ----
        // How solid the pit box's roof is at this camera size: gone at insideSize or closer, whole at outsideSize.
        public static float RoofAlpha(float orthoSize, float insideSize, float outsideSize) =>
            outsideSize <= insideSize ? (orthoSize <= insideSize ? 0f : 1f)
                                      : Mathf.Clamp01((orthoSize - insideSize) / (outsideSize - insideSize));
    }
}
