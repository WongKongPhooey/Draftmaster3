using UnityEngine;

namespace Draftmaster.Sim
{
    // How long a pit stop's bodywork repair takes. It comes after the tyres and on top of them. A scuff goes with the
    // tyre change and light damage is seconds, but it climbs faster than the damage does: a heavily damaged car sits
    // there a minute and a half, long enough to go a lap down - which the free pass (CautionOrder) can give back.
    public static class PitRepair
    {
        // Damage (VehicleDamage.DamageLevel, 0-1) that is a heavy repair, and how long one takes (s). Nothing takes longer,
        // 100% damage included.
        public const float HeavyDamage = 0.6f;
        public const float HeavySeconds = 90f;

        // How much faster than the damage the time climbs (1 = in step with it).
        public const float Curve = 1.5f;

        // Damage under this is put right during the tyre change, for nothing.
        public const float FreeBelow = 0.02f;

        // Seconds on top of the tyres to put right this much damage.
        public static float Seconds(float damage01) =>
            damage01 < FreeBelow ? 0f : HeavySeconds * Mathf.Pow(Mathf.Clamp01(damage01 / HeavyDamage), Curve);

        // How much of the damage still on the car comes out over the next `dt` of a job with `secondsLeft` to run, so that
        // it is all gone at the end - and so that at any point the damage left is what `secondsLeft` would put right. A
        // driver who pulls off part-way and stops again has as long to go as they had, no less.
        public static float Share(float dt, float secondsLeft) =>
            secondsLeft <= dt ? 1f : Mathf.Clamp01(1f - Mathf.Pow(1f - dt / secondsLeft, 1f / Curve));

        // How far through putting a car right the crew are, 0-1: the damage it came in with against what is left on it.
        public static float Repaired01(float startDamage, float damage) =>
            startDamage <= 0f ? 1f : Mathf.Clamp01(1f - damage / startDamage);

        // The same as a whole percentage. Never 100 until there is nothing left to do.
        public static int RepairedPercent(float repaired01) => Mathf.FloorToInt(Mathf.Clamp01(repaired01) * 100f + 1e-3f);

        // A car's damage as a whole percentage. Never 0 on a car with any.
        public static int DamagePercent(float damage01) =>
            damage01 <= 0f ? 0 : Mathf.Clamp(Mathf.RoundToInt(damage01 * 100f), 1, 100);

        // "8.2 s", "1:32".
        public static string Clock(float seconds)
        {
            if (seconds < 59.95f) return $"{Mathf.Max(0f, seconds):0.0} s";
            int whole = Mathf.CeilToInt(seconds - 0.001f);
            return $"{whole / 60}:{whole % 60:00}";
        }
    }
}
