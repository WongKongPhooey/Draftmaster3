using System;

namespace Draftmaster.Sim
{
    // Momentum carried out of a draft. A tow raises the speed a car can reach (less air to push through); when the car
    // pulls out of it - to pass, or because the car ahead moved - the speed it built does not vanish, it is worn away by
    // the air it is now pushing on its own, over seconds. The car physics used to clamp its forward speed to this step's
    // top speed, so the moment the tow went every mph of the run went with it, in one physics step, and a car with a
    // strong draft could never get past the car that gave it the draft.
    //
    // Now the speed ceiling falls back to the car's own top speed exponentially, over Seconds, from whatever the car was
    // actually doing (Ceiling / Carried): a car that pulls out 8 mph to the good still has 5 mph after three seconds and
    // gains about 20 m on the car it is passing in all. Physically, the surplus over clean-air top speed decays as
    // v / (3 x aero drag): ~9 s for a Cup car at 190 mph. Seconds is a little under that because the game's tow is worth
    // more than a real one, so the runs it builds are bigger.
    //
    // Only a ceiling that falls is softened. A car under its ceiling, a car whose ceiling rises (it found a tow), a car
    // that lifts or brakes (the ceiling follows its speed down, so nothing is banked) and a car at its own flat-out speed
    // all behave exactly as before - solo top speeds and lap times do not move.
    public static class DraftCarry
    {
        // Time constant (s) of the surplus' fall back to the car's own top speed.
        public const float Seconds = 6f;

        // The forward-speed ceiling this step (m/s): the car's top speed now, or - when it carried more into this step -
        // that surplus, worn down over dt.
        public static float Ceiling(float topMps, float carriedMps, float dt, float seconds = Seconds)
        {
            if (carriedMps <= topMps || seconds <= 0f || dt < 0f) return topMps;
            return topMps + (carriedMps - topMps) * (float)Math.Exp(-dt / seconds);
        }

        // What to carry into the next step: the ceiling, but never more than the car is actually doing - a car that has
        // lifted, braked or been held by a cap banks no speed it doesn't have.
        public static float Carried(float ceilingMps, float speedMps) => Math.Max(0f, Math.Min(ceilingMps, speedMps));

        // How far (m/s) the carried speed sits over the car's own top speed: 0 unless it is carrying a run.
        public static float Surplus(float carriedMps, float topMps) => Math.Max(0f, carriedMps - topMps);
    }
}
