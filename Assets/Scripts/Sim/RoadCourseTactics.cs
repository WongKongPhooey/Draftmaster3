using UnityEngine;

namespace Draftmaster.Sim
{
    // The player's three lane picks on a road course (legacy lane controls), the rules half. Ovals keep their Inside /
    // Middle / Outside lanes; on a road course, where the inside swaps from corner to corner, a fixed left / middle /
    // right lane never meant much, so the three picks are what to do instead (Josh, 2026-12-10):
    //
    //   Defend (-1, left press)  - lean to the inside line of every corner with at least DefendAfterStraight of straight
    //                              before it. A chicane or an esse (a corner straight off another) is left on the ideal.
    //   Ideal  ( 0)              - the racing line.
    //   Attack (+1, right press) - whichever line is clear in front: the ideal first, then the inside of the next
    //                              corner, then the outside. The line clearest for an overtake.
    //
    // The inside and outside lines are the player's side lanes (PlayerLanes, a lane's spacing either side of the racing
    // line, slid in together near an edge). Pure: AIRacingBehaviour reads it, RoadCourseTacticsTests pin it.
    public static class RoadCourseTactics
    {
        public const int Defend = -1, Ideal = 0, Attack = 1;

        public const float MinCornerDegrees = 20f;     // a run of turning road less than this is a kink: straight
        public const float DefendAfterStraight = 50f;  // m of straight a corner needs before it to be defended
        public const float DefendHoldBefore = 60f;     // m before turn-in the car is fully on the inside
        public const float DefendRampIn = 100f;        // m it eases across over, before that
        public const float DefendRampOut = 40f;        // m past the corner's end it eases back onto the line over
        public const float AttackHoldSeconds = 1f;     // a free line is held this long before Attack swaps it for a better one

        public static string Name(int pick) => pick < 0 ? "Defend" : pick > 0 ? "Attack" : "Ideal";

        public struct Corner
        {
            public float Start, End;        // m along the lap; End may pass the lap's end on a corner across the line
            public int Inside;              // +1 the right of travel (a right-hander), -1 the left
            public float StraightBefore;    // m from the corner before's end to this one's start
            public bool Defended => StraightBefore >= DefendAfterStraight;
        }

        // The lap's corners, from its segments in order: `lengths` in metres, `angles` in degrees (+ left, as
        // TrackInfoV2's turns; 0 for a straight). Consecutive segments turning the same way are one corner; a run that
        // turns less than MinCornerDegrees in all counts as straight. One lap, closing on itself.
        public static Corner[] Corners(float[] lengths, float[] angles)
        {
            var list = new System.Collections.Generic.List<Corner>();
            if (lengths == null || angles == null) return list.ToArray();
            int n = Mathf.Min(lengths.Length, angles.Length);
            float lap = 0f;
            for (int i = 0; i < n; i++) lap += Mathf.Max(0f, lengths[i]);
            float at = 0f;
            int k = 0;
            while (k < n)
            {
                float len = Mathf.Max(0f, lengths[k]);
                if (angles[k] == 0f) { at += len; k++; continue; }
                int sign = angles[k] > 0f ? 1 : -1;
                float start = at, turned = 0f;
                while (k < n && angles[k] != 0f && (angles[k] > 0f ? 1 : -1) == sign)
                {
                    turned += Mathf.Abs(angles[k]);
                    at += Mathf.Max(0f, lengths[k]);
                    k++;
                }
                if (turned >= MinCornerDegrees) list.Add(new Corner { Start = start, End = at, Inside = sign > 0 ? -1 : 1 });
            }
            // A corner across the line: the last run and the first joined, when both turn the same way and touch.
            if (list.Count >= 2)
            {
                var first = list[0];
                var last = list[list.Count - 1];
                if (first.Start <= 0.01f && Mathf.Abs(last.End - lap) <= 0.01f && first.Inside == last.Inside)
                {
                    last.End = lap + first.End;
                    list[list.Count - 1] = last;
                    list.RemoveAt(0);
                }
            }
            for (int i = 0; i < list.Count; i++)
            {
                var c = list[i];
                var prev = list[(i - 1 + list.Count) % list.Count];
                float gap = c.Start - prev.End;
                if (list.Count == 1) gap = lap - (c.End - c.Start);
                else
                {
                    while (gap < 0f) gap += lap;
                    while (gap > lap) gap -= lap;
                }
                c.StraightBefore = gap;
                list[i] = c;
            }
            return list.ToArray();
        }

        // Where `distance` is relative to a corner's start, wrapped into the half-lap either side.
        static float Rel(float distance, float start, float lap)
        {
            float r = distance - start;
            if (lap > 0f)
            {
                r %= lap;
                if (r > 0.5f * lap) r -= lap;
                else if (r < -0.5f * lap) r += lap;
            }
            return r;
        }

        // How far (0..1) Defend leans to the inside line at `distance`, and which side that is (+1 right, -1 left; 0
        // none). Eased across over the straight before a defended corner - never from before the straight starts - full
        // from DefendHoldBefore ahead of turn-in to the corner's end, then eased back onto the line.
        public static float DefendWeight(float distance, Corner[] corners, float lap, out int inside)
        {
            inside = 0;
            float best = 0f;
            if (corners == null) return 0f;
            for (int i = 0; i < corners.Length; i++)
            {
                var c = corners[i];
                if (!c.Defended) continue;
                float len = c.End - c.Start;
                float r = Rel(distance, c.Start, lap);
                float rampStart = -Mathf.Min(DefendHoldBefore + DefendRampIn, c.StraightBefore);
                float holdStart = rampStart * DefendHoldBefore / (DefendHoldBefore + DefendRampIn);
                float w;
                if (r < rampStart) w = 0f;
                else if (r < holdStart) w = Smooth((r - rampStart) / (holdStart - rampStart));
                else if (r <= len) w = 1f;
                else if (r < len + DefendRampOut) w = 1f - Smooth((r - len) / DefendRampOut);
                else w = 0f;
                if (w > best) { best = w; inside = c.Inside; }
            }
            return best;
        }

        // The inside (+1 right, -1 left) of the corner the car is in, or else the next one ahead. 0 with no corners.
        public static int NextInside(float distance, Corner[] corners, float lap)
        {
            if (corners == null || corners.Length == 0) return 0;
            int inside = 0;
            float nearest = float.MaxValue;
            for (int i = 0; i < corners.Length; i++)
            {
                var c = corners[i];
                float r = Rel(distance, c.Start, lap);
                if (r >= 0f && r <= c.End - c.Start) return c.Inside;
                float ahead = r < 0f ? -r : lap - r;
                if (ahead < nearest) { nearest = ahead; inside = c.Inside; }
            }
            return inside;
        }

        // The line Attack takes: 0 the racing line, else the side (+1 right, -1 left) of the side lane. The first
        // that is clear of the ideal, the next corner's inside and its outside, in that order; with none clear it stays
        // where it is and follows. `held` is how long it has been on `current`: a line that is still clear is kept for
        // AttackHoldSeconds before a better one takes over, so it does not flick between lines a car's length apart.
        public static int AttackLine(int current, float held, int inside, bool idealClear, bool leftClear, bool rightClear)
        {
            current = current < 0 ? -1 : current > 0 ? 1 : 0;
            bool currentClear = current == 0 ? idealClear : current < 0 ? leftClear : rightClear;
            if (currentClear && held < AttackHoldSeconds) return current;
            if (inside == 0) inside = current != 0 ? current : 1;
            if (idealClear) return 0;
            if (inside < 0 ? leftClear : rightClear) return inside;
            if (inside < 0 ? rightClear : leftClear) return -inside;
            return current;
        }

        static float Smooth(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }
    }
}
