using UnityEngine;

namespace Draftmaster.Sim
{
    // Where the player's three lanes (legacy lane controls: -1 left, 0 middle, +1 right) sit across the road, where
    // they are not an oval's lane AI or a superspeedway pack's grooves - road courses, mostly. Pure: AIRacingBehaviour
    // reads it, PlayerLanesTests pin it.
    //
    // The lanes are the racing line and a lane's spacing either side of it. Each used to be clamped into the road on its
    // own, so wherever the racing line ran near an edge the lane on that side was squashed onto the middle one and the
    // other two sat on the same side of the road. Watkins Glen's Turn 9, a 170-degree right the minimum-curvature line
    // takes round the outside kerb: middle on the left edge, left on top of it, right still left of the centre (Josh,
    // 2026-12-10: "The right lane is still left of the middle of the track. Middle is where Left should be. And left is
    // almost off the track completely").
    //
    // Now the three move as one set. The middle lane is the racing line wherever the set fits round it; near an edge
    // the set slides in until the outer lane is EdgeMargin inside the bounds, so the three are always left, middle and
    // right of each other. A road too narrow for the full spacing spreads the three evenly across what there is.
    public static class PlayerLanes
    {
        // Metres the outer lane keeps inside the AI's bounds (which already stand SplineDriver.RoadEdgeMargin off the
        // road edge), where the road is wide enough for it.
        public const float EdgeMargin = 1f;

        // The lane's lateral (m, + right of travel). lane -1 / 0 / +1; line = the racing line here; lo / hi = the AI's
        // bounds; spacing = metres between neighbouring lanes.
        public static float Lateral(int lane, float line, float lo, float hi, float spacing)
        {
            if (hi < lo) { float t = lo; lo = hi; hi = t; }
            lane = lane < 0 ? -1 : lane > 0 ? 1 : 0;
            spacing = Mathf.Max(0f, spacing);
            float room = hi - lo;
            // The edge margin only as far as the road has room for it beyond the full spacing.
            float margin = Mathf.Clamp((room - 2f * spacing) * 0.5f, 0f, EdgeMargin);
            float a = lo + margin, b = hi - margin;
            float gap = Mathf.Min(spacing, (b - a) * 0.5f);
            float middle = Mathf.Clamp(line, a + gap, b - gap);
            return Mathf.Clamp(middle + lane * gap, lo, hi);
        }
    }
}
