using UnityEngine;

namespace Draftmaster.Sim
{
    // Bump drafting on a superspeedway's straights: how an AI car closes on the bumper ahead, and when it leans on it.
    //
    // The follow gap was opened from 6.2 to 7.2 m on 2026-11-21 because bump drafts were landing at 3 m/s and turning
    // cars round. It was the closing speed that did that, not the gap: the cap let a car close at a speed it could shed
    // at 1.2 m/s², and a car lifting in a tow sheds about 0.8. So the last few metres are now closed gently, and a car
    // can be allowed right up to the bumper.
    //
    // A shove lasts a few seconds, then the car hangs back a little before the next. Aggressive drivers rest less.
    // Never in a corner, off a green, across a lane change or with a hot engine (AIRacingBehaviour.MayShove).
    //
    // Swept in the standalone 40-car, 12-lap Daytona model, not in the Unity sims: time touching on the straights
    // 5% -> 14%, bumps there 125 -> 341 a race, those over 3 m/s (which do damage) 7 -> 7.
    public static class BumpDraft
    {
        public const float ShoveSeconds = 3f;
        public const float RestSeconds = 3f;          // at middling aggression
        public const float ContactOverlapM = 0.05f;   // aimed this far into the bumper, so the cars do meet
        public const float AlignedM = 0.6f;           // squarely behind only: a bump off a corner turns the car ahead
        // Over this long before the line opens up for a corner (packCornerLeadSeconds, 3 s). Was 1.5: 4.5 s of road at
        // 198 mph is 400 m, all of Daytona's front stretch, so nobody pushed anywhere but the start of the back straight.
        public const float CornerLeadSeconds = 0.25f;

        public const float BumperDecel = 0.3f;        // m/s² the closing speed is planned on, up close...
        public const float NearRoomM = 10f, FarRoomM = 60f;   // ...from here, and the caller's own rate from there out
        public const float TouchMps = 0.5f;           // closing speed as the bumpers meet (~1 mph)
        public const float TouchPerMetre = 0.4f;      // and how much more is allowed per metre of air left

        // How much faster (m/s) than the car ahead a car may go with this much room (m) to its follow gap and this much
        // air (m) between the bumpers.
        public static float ClosingMps(float room, float air, float farDecel)
        {
            if (room <= 0f) return 0f;
            float decel = Mathf.Lerp(BumperDecel, farDecel, Mathf.InverseLerp(NearRoomM, FarRoomM, room));
            return Mathf.Min(Mathf.Sqrt(2f * decel * room), TouchMps + TouchPerMetre * Mathf.Max(0f, air));
        }

        // How long the next shove or rest lasts (s). roll: 0..1.
        public static float PhaseSeconds(bool shove, float aggression01, float roll)
            => shove ? ShoveSeconds * Mathf.Lerp(0.8f, 1.2f, roll)
                     : RestSeconds * (1.5f - Mathf.Clamp01(aggression01)) * Mathf.Lerp(0.75f, 1.25f, roll);
    }
}
