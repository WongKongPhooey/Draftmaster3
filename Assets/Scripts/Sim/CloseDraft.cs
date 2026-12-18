using UnityEngine;

namespace Draftmaster.Sim
{
    // The close draft on a superspeedway: a car within a couple of car lengths of the bumper ahead, on its line, is
    // sucked up to it. The ordinary tow (DraftAero) fades in a straight line over ~90 m at Daytona and is scaled by
    // NR2003's (v / plate)^10, so a pack running a little under the plate speed got almost the same, small tow at
    // 14 m back as at 7 m - nothing pulled a car up onto the bumper, and every line sat at whatever gap the launch
    // left it, ~13 m centre to centre (1.5 car lengths of air) in the 20-car Daytona sim (2026-12-18), whatever follow
    // gap the AI asked for (6.8-8.5 m swept: the median did not move). This is the
    // pull that closes that gap: extra acceleration under throttle, full at half a car length of air, gone at
    // FadeAirM. The AI's follow cap (AIRacingBehaviour.PackFollowGapHere) lifts it off again at its bump-draft gap;
    // the player feels it too and lifts for themselves.
    //
    // Off a rolling start it is nothing (OnShare: under 75% of the plate speed), so the rows lined up a few metres
    // apart for the green do not pull into each other as they get going (PlateDraft's reason).
    public static class CloseDraft
    {
        public const float CarLengthM = 5f;       // bodywork nose to tail
        public const float FullAirM = 2.5f;       // half a car length of air: the full pull
        public const float FadeAirM = 12.5f;      // two and a half car lengths: none
        public const float LateralHalfWidthM = 1.4f;   // on the car ahead's line (DraftAero.PushLateral), fading out to here
        // Extra acceleration at the full pull, under full throttle. Swept in the 20-car Daytona sim (40 s of racing,
        // in-line gap centre to centre, contacts by speed difference): none - median 12.8 m, 28% of the field within
        // 10 m, 5 contacts; 0.6 - 11.0 m, 46%; 0.8 - 10.5 m, 48%, 12 contacts (2 at 1.5-3 m/s); 1.0 - 8.0 m (0.6 of
        // a car length of air), 58%, 22 contacts (6 at 1.5-3 m/s, none harder); 1.5 reaching 3.5 car lengths - 7.0 m,
        // 74%, 32 contacts. Josh's ask: half a car to a car length apart in a pack.
        public const float AccelMps2 = 1f;
        public const float OnFromPlateShare = 0.75f, FullFromPlateShare = 0.85f;

        // 0..1: how much of the pull a car `centreGap` m behind the car ahead (centre to centre, along the road) and
        // `lateralDelta` m across from its line gets.
        public static float Share(float centreGap, float lateralDelta)
        {
            if (centreGap <= 0f) return 0f;
            float across = Mathf.Abs(lateralDelta);
            if (across >= LateralHalfWidthM) return 0f;
            float air = centreGap - CarLengthM;
            float along = Mathf.Clamp01(1f - (air - FullAirM) / (FadeAirM - FullAirM));
            return along * (1f - across / LateralHalfWidthM);
        }

        // 0..1: how much of it there is at this speed on a plate track - nothing off a rolling start, all of it at pack
        // speed. 0 with no plate.
        public static float OnShare(float speedMps, float plateMps)
        {
            if (plateMps <= 0f) return 0f;
            return Mathf.Clamp01((speedMps / plateMps - OnFromPlateShare) / (FullFromPlateShare - OnFromPlateShare));
        }
    }
}
