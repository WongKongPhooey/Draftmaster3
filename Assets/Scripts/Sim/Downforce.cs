using UnityEngine;

namespace Draftmaster.Sim
{
    // Downforce: grip that grows with the square of speed, on top of what the tyres hold standing still.
    //
    // A stock car in this game has none of its own (VehicleInfo.downforce 0): its grip is one number at every speed, and
    // everything here returns that unchanged. An open-wheel car has a lot: little more than a stock car's grip in a hairpin
    // and half as much again at 150 mph, which is what makes its fast corners fast and its braking from speed so short.
    //
    // PlayerVehicleController applies it to every car's tyres. SplineDriver's speed plan, SplineInputDriver's grip
    // governor and the player's racing line all work corner speeds out through AIGrip, which reads the same numbers.
    public static class Downforce
    {
        public const float ReferenceMps = 150f / 2.237f;

        // The most it can multiply the grip by, whatever the speed.
        public const float MaxScale = 2.5f;

        // Grip multiplier (>= 1) at speedMps for a car whose downforce adds `atReference` of its grip at 150 mph.
        public static float GripScale(float atReference, float speedMps)
        {
            if (atReference <= 0f) return 1f;
            float q = speedMps / ReferenceMps;
            return Mathf.Min(MaxScale, 1f + atReference * q * q);
        }
    }
}
