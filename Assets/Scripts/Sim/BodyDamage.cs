using System;

namespace Draftmaster.Sim
{
    // How much a hit adds to a car's damage figure (VehicleDamage.DamageLevel, 0-1: the percentage the player is shown,
    // the length of the repair, the grip it costs).
    public static class BodyDamage
    {
        // The most damage a hit can add for the metal it folded (the rise in DentAmount). One real hit folds about a fifth
        // of what it adds, so it is unchanged. What this stops is two cars leaning on each other: every physics step of it
        // counted as another hit, and a car with nothing to see on it read 44% and sat 82 s in its box
        // (Josh, 2026-12-08; dents 0.00).
        public const float PerDent = 5f;

        public static float Gain(float severity, float accrual, float dentRise) =>
            Math.Min(Math.Max(0f, Math.Min(1f, severity)) * accrual, Math.Max(0f, dentRise) * PerDent);

        // The speed of a contact as far as bodywork goes. A car on rails (SplineDriver placing it, as behind the safety car)
        // that has been pushed off its path is drawn back onto it at `easeMps`, into whatever pushed it: that much of the
        // closing speed of each such car is not it driving into anything.
        public static float ClosingMps(float closingMps, bool onRails, bool otherOnRails, float easeMps) =>
            Math.Max(0f, closingMps - (onRails ? easeMps : 0f) - (otherOnRails ? easeMps : 0f));
    }
}
