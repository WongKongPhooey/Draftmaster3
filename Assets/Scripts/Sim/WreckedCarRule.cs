using System;

namespace Draftmaster.Sim
{
    // When the player's own car is wrecked past driving, whoever has the wheel (Josh, 2026-12-30: a car with a lot of
    // damage switched to Auto drove up to full speed and brought itself back to the pits - the tow should be the only
    // way home). It rolls to a stop, is held there, and only a repair - the tow's crew, or its own box if it was already
    // stood in it - gets it going again. The field has its own rule for the same thing (AIRetirementRule.BrokenDown).
    public static class WreckedCarRule
    {
        // Damage (VehicleDamage.DamageLevel, 0-1: the percentage the player is shown) that finishes the car. One
        // full-severity hit adds 0.18, so a single big one can still be driven back in; it takes a proper wreck.
        // The same line a pit stop calls a heavy repair.
        public const float DamageAtLeast = PitRepair.HeavyDamage;

        // ...or this much of the bodywork folded in (VehicleDamage.DentAmount), where the field's cars break down
        // (AIRetirement.breakdownDent).
        public const float DentAtLeast = 0.15f;

        // The least brake a wrecked car rolls to a stop on (AIRetirement.breakdownBrake): bent metal and locked wheels,
        // not half a lap's coasting.
        public const float RollBrake = 0.3f;

        // A wheel off finishes it whatever the figures say.
        public static bool TooDamagedToDrive(float damage, float dent, int wheelsOff) =>
            wheelsOff > 0 || damage >= DamageAtLeast || dent >= DentAtLeast;

        // The pedals as the car answers them: no engine, and on the brakes until it has stopped and after.
        public static void Pedals(bool wrecked, float speedMph, ref float throttle, ref float brake)
        {
            if (!wrecked) return;
            OutOfFuelRule.Pedals(true, speedMph, ref throttle, ref brake);
            brake = Math.Max(brake, RollBrake);
        }
    }
}
