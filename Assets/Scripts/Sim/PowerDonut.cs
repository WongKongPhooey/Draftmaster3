using UnityEngine;

namespace Draftmaster.Sim
{
    // A donut held on the gas and the brake together: the rears are lit up, the fronts roll where they are steered, and
    // the car runs round a ring at its own speed. With the wheels straight it is a burnout on the spot.
    public static class PowerDonut
    {
        // Brake pedal (0..1) that counts as held.
        public const float BrakeHeld = 0.3f;
        // A car rolling in quicker than the donut's top speed, by up to this much, is braked down into it. The engine all
        // but matches the brakes at these speeds: left to them, it took five seconds to come down from 30 mph to 20.
        const float CatchOver = 1.5f;
        // Share of full lock that already gives the full speed. Less lock than that and up is a wider ring.
        const float FullSpeedLock = 0.5f;

        // Is the car in one this step? `spinPedal` is how far the gas is past the point where the rears break loose (0..1).
        public static bool Holds(float spinPedal, float brake, float speedMps, float maxMps)
            => maxMps > 0f && spinPedal > 0f && brake >= BrakeHeld && speedMps < maxMps * CatchOver;

        // How fast (m/s) the front wheels roll, for the steering lock held (-1..1).
        public static float RollMps(float lockFrac, float spinPedal, float maxMps)
            => maxMps * Mathf.Clamp01(Mathf.Abs(lockFrac) / FullSpeedLock) * Mathf.Clamp01(spinPedal);

        // How fast (deg/s, + = left) the car turns.
        public static float YawRateDeg(float lockFrac, float spinPedal, float maxYawDeg)
            => maxYawDeg * Mathf.Clamp(lockFrac, -1f, 1f) * Mathf.Clamp01(spinPedal);
    }
}
