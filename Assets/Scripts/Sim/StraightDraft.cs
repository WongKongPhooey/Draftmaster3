using UnityEngine;

namespace Draftmaster.Sim
{
    // The tow down a straight, against the tow through a turn.
    //
    // DraftAero's slipstream reaches VehicleInfo.draftingMaxGap (35 m on the Cup car) and fades linearly to nothing
    // there. At Texas's 180 mph that is under half a second: a car that gave up a few lengths in a turn was all but
    // out of the tow by the straight (a sixth of it at 30 m), could not close back up, and a pass could never be set
    // up (Josh, 2026-12-14). So down a straight the tow reaches further back and is worth more; through a turn - where
    // the cars are slower, off each other's line and the wake spills to the outside - it is left exactly as it was.
    //
    // "Straight" is how much the road turns over a window centred on the car: the summed |angle| of the segments in
    // it, read as an average radius. A short kink - Texas's and Charlotte's tri-oval doglegs - reads as straight, and
    // the extra tow ramps in over a corner exit and out over the next entry instead of switching at a segment end.
    //
    // DraftAero applies it on every unplated track. A plate track's pack racing was swept and tuned on the tow as it
    // stands (TrackTuning, Superspeedway), and there the turns are flat out and drafted like the straights anyway.
    public static class StraightDraft
    {
        public const float HalfWindow = 100f;      // m either side of the car over which the road's turning is read
        public const float CornerRadius = 300f;    // average radius (m) at or under this: a turn, the tow as it was
        public const float StraightRadius = 500f;  // at or over this: a straight, the full straight tow

        // On a full straight: how much further back the tow reaches (35 m -> 70 m on the Cup car, ~0.9 s at 180 mph)
        // and how much more a tow is worth (its extra acceleration, raised top speed, and the AI's ask for them).
        // Close in, the tow was already worth more than the engine's ~1.2 m/s^2 at 180 mph; what was missing was
        // reach. A 1-D run of Texas's back straight (Cup24's accel curve, leader in clean air, both at 180 mph):
        //   35 m back - was no tow at all, gap held; now within 12 m after ~375 m, 24 mph quicker
        //   45 m back - was nothing;                  now 15 m back at 500 m, 26 mph quicker
        //   25 m back - was within 12 m after ~400 m;  now after ~250 m
        // The tow still falls off linearly with the gap, so 80 m back is still out of it.
        public const float RangeGain = 2f;
        public const float TowGain = 1.25f;

        public static float RangeScale(float straight) => Mathf.Lerp(1f, RangeGain, Mathf.Clamp01(straight));
        public static float TowScale(float straight) => Mathf.Lerp(1f, TowGain, Mathf.Clamp01(straight));

        // 0 (a turn) .. 1 (a straight) from the radians the road turns through over a window `windowMetres` long.
        public static float ShareFromTurning(float turnRadians, float windowMetres)
        {
            if (windowMetres <= 0f) return 0f;
            float turn = Mathf.Abs(turnRadians);
            if (turn < 1e-5f) return 1f;
            float avgRadius = windowMetres / turn;
            return Mathf.InverseLerp(CornerRadius, StraightRadius, avgRadius);
        }

        // Running total of |turn| (radians) at each segment start, plus the lap's total at [n]. `absAngleRad` is
        // each segment's |angle|, 0 for a straight.
        public static float[] CumulativeTurn(float[] lengths, float[] absAngleRad)
        {
            int n = lengths != null ? lengths.Length : 0;
            var cum = new float[n + 1];
            for (int i = 0; i < n; i++)
                cum[i + 1] = cum[i] + Mathf.Abs(absAngleRad != null && i < absAngleRad.Length ? absAngleRad[i] : 0f);
            return cum;
        }

        // |turn| (radians) from the lap's start up to `distance` along the segments, which run `lapLength` m.
        public static float TurnUpTo(float[] lengths, float[] cumTurn, float lapLength, float distance)
        {
            int n = lengths.Length;
            if (n == 0 || lapLength <= 0f) return 0f;
            float laps = Mathf.Floor(distance / lapLength);
            float d = distance - laps * lapLength;
            float turn = laps * cumTurn[n];
            float start = 0f;
            for (int i = 0; i < n; i++)
            {
                float len = lengths[i];
                if (d <= start + len || i == n - 1)
                {
                    float f = len > 0f ? Mathf.Clamp01((d - start) / len) : 1f;
                    return turn + cumTurn[i] + (cumTurn[i + 1] - cumTurn[i]) * f;
                }
                start += len;
            }
            return turn + cumTurn[n];
        }

        // How much of a straight the road is (0..1) at `distance` along a closed lap of segments.
        public static float Share(float[] lengths, float[] cumTurn, float lapLength, float distance)
        {
            if (lengths == null || cumTurn == null || lengths.Length == 0 || lapLength <= 0f) return 0f;
            float half = Mathf.Min(HalfWindow, lapLength * 0.25f);
            float turn = TurnUpTo(lengths, cumTurn, lapLength, distance + half)
                       - TurnUpTo(lengths, cumTurn, lapLength, distance - half);
            return ShareFromTurning(turn, 2f * half);
        }
    }
}
