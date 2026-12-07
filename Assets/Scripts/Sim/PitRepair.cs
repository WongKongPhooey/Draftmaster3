using UnityEngine;

namespace Draftmaster.Sim
{
    // How long a pit stop's bodywork repair takes. It comes after the tyres and on top of them. A scuff goes with the
    // tyre change and light damage is seconds, but it climbs faster than the damage does: a heavily damaged car sits
    // there two minutes, long enough to go a lap down - which the free pass (CautionOrder) can give back.
    public static class PitRepair
    {
        // Damage (VehicleDamage.DamageLevel, 0-1) that is a heavy repair, and how long one takes (s). Nothing takes longer.
        public const float HeavyDamage = 0.6f;
        public const float HeavySeconds = 120f;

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

        // "8.2 s", "1:32".
        public static string Clock(float seconds)
        {
            if (seconds < 59.95f) return $"{Mathf.Max(0f, seconds):0.0} s";
            int whole = Mathf.CeilToInt(seconds - 0.001f);
            return $"{whole / 60}:{whole % 60:00}";
        }
    }
}
