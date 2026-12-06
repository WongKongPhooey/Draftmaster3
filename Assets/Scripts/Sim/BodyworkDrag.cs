using UnityEngine;

namespace Draftmaster.Sim
{
    // What bent bodywork costs a car in deceleration. It is drag, so it goes with speed: nothing at a standstill, all of
    // it from rampMph up. Held at full strength down to 0 mph it was a brake - a wrecked car's 3 m/s2 beat the 1.8 a
    // human's wheelspinning engine puts down on grass, so the car could not move off, while the AI (no wheelspin) drove
    // the same car straight out.
    public static class BodyworkDrag
    {
        // damage 0..1, fullMps2 = deceleration at damage 1 and speed.
        public static float Decel(float damage, float fullMps2, float speedMps, float rampMph)
        {
            if (damage <= 0f || fullMps2 <= 0f) return 0f;
            float ramp = Mathf.Max(rampMph / 2.237f, 0.1f);
            return Mathf.Clamp01(damage) * fullMps2 * Mathf.Clamp01(Mathf.Abs(speedMps) / ramp);
        }
    }
}
