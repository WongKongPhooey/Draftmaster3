using UnityEngine;

namespace Draftmaster.Sim
{
    // How an AI car gets going again after a crash (SplineInputDriver): it brakes until it has stopped sliding, then drives
    // round on a real car's turning circle at a speed that corners gently. It used to go to full lock on full power the
    // moment it slowed down - 74 deg/s of yaw, a half turn in a car's length or two - which from above is a car spinning
    // about its middle. Only a car that has gone nowhere for several seconds while trying to (Stuck) is let off the rules.
    public static class RecoveryTurn
    {
        // The most steering lock (deg) to use: what puts the rear axle on a circle of `radiusM`, less at speeds where that
        // circle would take more than `lateralMps2` of cornering, never more than the car has.
        public static float LockDeg(float speedMps, float wheelbaseM, float radiusM, float lateralMps2, float maxLockDeg)
        {
            float radius = Mathf.Max(1f, radiusM, speedMps * speedMps / Mathf.Max(0.1f, lateralMps2));
            return Mathf.Min(maxLockDeg, Mathf.Atan(wheelbaseM / radius) * Mathf.Rad2Deg);
        }

        const float SlidingDeg = 45f, RollingDeg = 30f, StoppedMps = 1f;

        // Still sliding, or rolling backwards: both feet in, until it has stopped or rolls the way it points.
        // `gathering` = the answer last step.
        public static bool Gathering(bool gathering, float travelAngleDeg, float speedMps)
            => speedMps > StoppedMps && travelAngleDeg > (gathering ? RollingDeg : SlidingDeg);

        // Which way to turn round (+1 left, -1 right, 0 not chosen yet): toward the road, and once chosen kept to while the
        // car faces nearly backwards, where the shorter way flips from side to side.
        public static float Side(float side, float noseErrorDeg)
            => side != 0f && Mathf.Abs(noseErrorDeg) > 120f ? side : Mathf.Sign(noseErrorDeg);

        // The fastest (rad/s) a wall can swing a car that slides along it: the touching corner is carried round the rest of
        // the car by the car's own movement, so a car at rest is not turned at all.
        public static float WallSwingRate(float speedMps, float maxRate)
            => Mathf.Min(maxRate, Mathf.Max(0f, speedMps) / WallSwingArmM);
        const float WallSwingArmM = 2.5f;

        // Has the car gone nowhere for several seconds while trying to move? Then it is wedged against something and may be
        // freed any way that works, until it has moved off the spot.
        public struct Stuck
        {
            const float MovedM = 1f, FreeM = 3f;
            Vector2 _at;
            float _seconds;
            bool _placed;

            public bool Is { get; private set; }

            public void Reset() => this = default;

            public void Step(Vector2 position, bool tryingToMove, float dt, float afterSeconds)
            {
                if (!tryingToMove && !Is) { Reset(); return; }
                if (!_placed || (position - _at).sqrMagnitude > (Is ? FreeM * FreeM : MovedM * MovedM))
                {
                    Reset();
                    _at = position;
                    _placed = true;
                    return;
                }
                if (tryingToMove) _seconds += dt;
                if (_seconds >= afterSeconds) Is = true;
            }
        }
    }
}
