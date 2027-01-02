using UnityEngine;

namespace Draftmaster.Sim
{
    // What a wall does to a car's velocity on one contact step, lifted out of PlayerVehicleController so it can
    // be pinned in EditMode.
    //
    // VehicleCollision calls the responder on EVERY physics step the car overlaps a barrier, not once per hit,
    // so anything applied per call compounds while a car scrapes along. The old response kept a fixed share of
    // the tangential speed per call (0.94) — 50 calls a second left a car riding the wall with ~5% of its speed
    // after one second — and bounced every little re-press of the wheel back off the wall.
    //
    //   * Scrub is Coulomb friction: the speed lost along the wall is `friction` times the impulse taken across
    //     it. A car leaning gently on the wall loses almost nothing; a hard, steep hit loses a lot. It can stop
    //     the car's slide along the wall but never reverse it.
    //   * Bounce only comes from a real hit. Below `bounceThreshold` (m/s into the wall) the car simply stays
    //     against it; above, restitution ramps in over `bounceRamp` m/s to its full value.
    //   * Both the bounce and the spin a hit gives are scaled by how fast the car was going (BounceStrength): a car
    //     crawling into a wall just stops against it.
    public static class WallContact
    {
        // How much of the wall's bounce and spin a car travelling at `speedMps` gets: none up to `noneBelowMps`, all of
        // it from `fullFromMps`, a straight ramp between.
        public static float BounceStrength(float speedMps, float noneBelowMps, float fullFromMps)
        {
            if (speedMps <= noneBelowMps) return 0f;
            return fullFromMps > noneBelowMps ? Mathf.Clamp01((speedMps - noneBelowMps) / (fullFromMps - noneBelowMps)) : 1f;
        }

        // Restitution actually used for a hit arriving at `closingSpeed` m/s into the wall.
        public static float EffectiveRestitution(float closingSpeed, float restitution, float bounceThreshold, float bounceRamp)
        {
            if (restitution <= 0f || closingSpeed <= bounceThreshold) return 0f;
            float t = bounceRamp > 0f ? Mathf.Clamp01((closingSpeed - bounceThreshold) / bounceRamp) : 1f;
            return restitution * t;
        }

        // New world velocity after touching a wall whose outward normal is `n` (unit). A car moving away from or
        // along the wall is left alone. `normalImpulse` is the velocity change across the wall (m/s, >= 0), for
        // the caller's yaw kick.
        public static Vector2 Resolve(Vector2 vel, Vector2 n, float restitution, float friction,
                                      float bounceThreshold, float bounceRamp, out float normalImpulse)
        {
            normalImpulse = 0f;
            float vn = Vector2.Dot(vel, n);
            if (vn >= 0f) return vel;

            float e = EffectiveRestitution(-vn, restitution, bounceThreshold, bounceRamp);
            normalImpulse = (1f + e) * -vn;

            Vector2 tangent = vel - vn * n;
            float vt = tangent.magnitude;
            float scrub = Mathf.Min(vt, Mathf.Max(0f, friction) * normalImpulse);
            Vector2 newTangent = vt > 1e-6f ? tangent * ((vt - scrub) / vt) : Vector2.zero;

            return newTangent - e * vn * n;
        }

        // The car's yaw rate (rad/s, counter-clockwise +) on a scrape: a contact below the bounce threshold. A real
        // hit spins the car off the touching corner (the caller's impulse kick); a scrape used to get that same kick
        // on every step it touched, which turned the nose ~20 deg off the wall with one corner on it and a wedge of
        // empty track down the side, then knocked the car off the wall altogether. Instead the car settles flat:
        //   * nose toward the wall: it turns to the wall's line (the way along it nearest the nose) over
        //     `settleSeconds`, pivoting on the touching corner until the side lies flush;
        //   * nose already away: it is left to drive off, only no longer rotating its touching corner further in.
        // `forward` is the car's unit heading, `n` the wall's outward unit normal, `rArm` the touching point from the
        // car's centre (world). Capped at `maxRate`.
        public static float ScrapeYawRate(Vector2 forward, float yawRate, Vector2 n, Vector2 rArm,
                                          float settleSeconds, float maxRate)
        {
            if (Vector2.Dot(forward, n) < 0f)
            {
                var along = new Vector2(-n.y, n.x);
                if (Vector2.Dot(along, forward) < 0f) along = -along;
                float toFlat = Vector2.SignedAngle(forward, along) * Mathf.Deg2Rad;
                return Mathf.Clamp(toFlat / Mathf.Max(1e-3f, settleSeconds), -maxRate, maxRate);
            }
            // The touching point's speed into the wall from rotation is yawRate * (rArm x n); negative = inward.
            float crossZ = rArm.x * n.y - rArm.y * n.x;
            return yawRate * crossZ < 0f ? 0f : yawRate;
        }
    }
}
