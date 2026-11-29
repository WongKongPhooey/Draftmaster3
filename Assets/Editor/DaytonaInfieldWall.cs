using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// Daytona's infield wall and its paved back straight.
//
// The infield wall stands three track widths in from the racing surface's infield (left) edge, all the way round,
// so the apron runs onto a wide strip of grass before the wall rather than straight into it. Pit road crosses
// that line twice, where the chord peels off the front stretch and where it comes back, and the wall is only
// opened there (TrackDressingFactory.PitGaps with a set-back wall measures the crossings and cuts no fixed window
// round the pit nodes, which sit inside the wall) - and left out all the way between those two crossings, so no
// wall stands between the racing surface and pit road down the front stretch (PitGaps openAlongPitRoad).
//
// The infield between the road and the wall on the back straight (the longest straight) is paved with the
// racing surface's own asphalt: a TarmacRunoff area, so the car physics reads it as tarmac, not grass. So is the
// infield after turns 3 and 4 (one continuous corner here): from where the corner ends and the front stretch
// begins, up to pit road. Its far end is cut along pit road's infield edge, slanting from the racing surface out to
// the wall the way pit road peels away, so the paving runs straight onto pit road with no grass between them.
//
// Applied by Author Daytona (DaytonaPackageAuthoring) and on its own, without re-laying the paddock, by
// Draftmaster > Tracks > Daytona > Infield Wall + Paved Back Straight (TrackWallRebuildMenu), which also
// re-scatters the scenery so nothing stands between the road and the wall (TrackSceneryGenerator keeps that band
// clear for any wall set further back than its road clearance).
public static class DaytonaInfieldWall
{
    public const string TrackId = "Daytona";
    // How far the infield wall stands off the racing surface's infield edge, in track widths.
    public const float TrackWidthsBack = 3f;
    public const string PavingLabel = "Back straight infield (paved)";
    public const string TurnFourPavingLabel = "Turn 3 to pit entry infield (paved)";
    // The paving runs this far past the wall's track face, under the wall, so no grass shows at the seam.
    const float PavingUnderWall = 0.5f;
    // Rail spacing along the straight (m).
    const float PavingStep = 10f;
    // A segment turning less than this (degrees) counts as straight - traced ovals author every piece as a Turn.
    const float StraightMaxAngle = 2f;

    public static float RoadWidth(TrackInfoV2 track)
    {
        if (track == null || track.segments == null || track.segments.Length == 0) return 0f;
        float sum = 0f, len = 0f;
        foreach (var s in track.segments) { sum += s.width * s.length; len += s.length; }
        return len > 0f ? sum / len : track.segments[0].width;
    }

    public static float WallOffset(TrackInfoV2 track) => TrackWidthsBack * RoadWidth(track);

    // Index of the longest straight segment (a Straight, or a Turn of under StraightMaxAngle), -1 if none.
    public static int LongestStraight(TrackInfoV2 track)
    {
        int best = -1;
        if (track == null || track.segments == null) return best;
        for (int i = 0; i < track.segments.Length; i++)
        {
            var s = track.segments[i];
            bool straight = s.type == TrackInfoV2.SegmentType.Straight || Mathf.Abs(s.angle) < StraightMaxAngle;
            if (straight && (best < 0 || s.length > track.segments[best].length)) best = i;
        }
        return best;
    }

    // Turns the infield wall on at WallOffset, re-cuts the pit-road gaps for it and lays the back-straight paving.
    // Writes the environment asset only; the caller rebuilds the package's TrackEnvironmentBuilder.
    public static string Apply(TrackEnvironment env, TrackBuilder builder)
    {
        var track = builder.track;
        // Left of travel on an anticlockwise oval is BarrierSide.Outer - the infield wall.
        env.outerSideBarrier = true;
        env.outerEdgeOffset = WallOffset(track);
        if (env.barrierOffsets != null)
        {
            // A per-segment outer offset would pull the wall back in on that segment.
            var keep = new List<TrackEnvironment.BarrierOffsetOverride>();
            foreach (var o in env.barrierOffsets)
            {
                var copy = o;
                copy.outerOffset = env.outerEdgeOffset;
                keep.Add(copy);
            }
            env.barrierOffsets = keep.ToArray();
        }
        // Open along the whole of pit road: no wall between the racing surface and pit road down the front stretch.
        env.barrierGaps = TrackDressingFactory.PitGaps(builder, env.innerEdgeOffset, env.outerEdgeOffset, openAlongPitRoad: true);

        var areas = new List<TrackEnvironment.RunoffArea>(env.runoffAreas ?? new TrackEnvironment.RunoffArea[0]);
        areas.RemoveAll(a => a.label == PavingLabel || a.label == TurnFourPavingLabel);
        int seg = LongestStraight(track);
        var outline = seg >= 0 ? PavingOutline(builder, seg, env.outerEdgeOffset) : null;
        if (outline != null)
            areas.Add(new TrackEnvironment.RunoffArea
            {
                label = PavingLabel,
                surface = TrackEnvironment.SurfaceType.TarmacRunoff,
                points = outline,
                materialOverride = builder.surfaceMaterial,
            });

        Vector2[] turnFour = null;
        string turnFourNote = " turn 4 infield NOT paved";
        if (TryTurnFourSpan(builder, seg, out float t3End, out float pitEntry) &&
            (turnFour = PavingToPitRoad(builder, t3End, env.outerEdgeOffset, out float joinAtEdge, out float joinAtWall)) != null)
        {
            areas.Add(new TrackEnvironment.RunoffArea
            {
                label = TurnFourPavingLabel,
                surface = TrackEnvironment.SurfaceType.TarmacRunoff,
                points = turnFour,
                materialOverride = builder.surfaceMaterial,
            });
            turnFourNote = $" turn 4 infield paved from {t3End:F0} m to pit road (pit entry {pitEntry:F0} m; joins it " +
                           $"{joinAtEdge:F0} m at the road's edge to {joinAtWall:F0} m at the wall, {turnFour.Length} points)";
        }
        env.runoffAreas = areas.ToArray();
        EditorUtility.SetDirty(env);

        return $"infield wall {env.outerEdgeOffset:F1} m off the infield edge ({TrackWidthsBack} x {RoadWidth(track):F1} m), " +
               $"{env.barrierGaps.Length} wall gaps, back straight = segment {seg}" +
               (outline != null ? $" paved ({outline.Length} points, {(builder.surfaceMaterial != null ? builder.surfaceMaterial.name : "NO MATERIAL")})" : " NOT paved") +
               ";" + turnFourNote;
    }

    // From the end of turns 3 and 4 to the pit entry, as lap distances (start < end, no wrap). The corner ends where
    // the front stretch begins: the first of the unbroken run of near-straight segments (turning under
    // StraightMaxRate) leading up to pit entry. False when there is no corner between the back straight and pit entry.
    public static bool TryTurnFourSpan(TrackBuilder builder, int backStraight, out float turnThreeEnd, out float pitEntry)
    {
        turnThreeEnd = pitEntry = 0f;
        var track = builder.track;
        if (track == null || !track.hasPitLane || backStraight < 0) return false;
        var segs = track.segments;
        float straightEnd = 0f;
        for (int i = 0; i <= backStraight; i++) straightEnd += segs[i].length;
        pitEntry = track.PitEntryDistanceOnLap;
        if (pitEntry <= straightEnd) return false;

        // The segment pit entry falls in, then back through the straight run to the corner's last segment.
        int seg = backStraight + 1;
        for (float end = straightEnd + segs[seg].length; seg < segs.Length - 1 && end <= pitEntry; end += segs[seg].length) seg++;
        while (seg > backStraight && Straightish(segs[seg])) seg--;
        if (seg <= backStraight) return false;   // straight all the way: no corner
        // The front stretch starts where the corner's last segment ends.
        float cornerEnd = 0f, turned = 0f;
        for (int i = 0; i <= seg; i++) cornerEnd += segs[i].length;
        for (int i = backStraight + 1; i <= seg; i++) turned += segs[i].angle;
        if (Mathf.Abs(turned) < 10f || cornerEnd >= pitEntry) return false;
        turnThreeEnd = cornerEnd;
        return true;
    }

    // Degrees per metre a segment may turn and still count as straight (a radius of about 2.9 km): the front
    // stretch's long sweep into the tri-oval, not the last easing of turn 4.
    const float StraightMaxRate = 0.02f;

    static bool Straightish(TrackInfoV2.TrackSegment s) =>
        s.type == TrackInfoV2.SegmentType.Straight || s.length <= 0f || Mathf.Abs(s.angle) / s.length < StraightMaxRate;

    // How far the paving runs under pit road's edge, so no grass shows along the join.
    const float PavingUnderPitRoad = 0.5f;

    // The infield from lap distance `start` to pit road, in the track's local space: down the road's left edge to
    // where pit road's infield edge leaves it, along that edge out to the wall, and back up under the wall. Null
    // when pit road never reaches the wall line. joinAtEdge / joinAtWall are the lap distances of the two ends of
    // the slanted cut.
    public static Vector2[] PavingToPitRoad(TrackBuilder builder, float start, float wallOffset,
                                            out float joinAtEdge, out float joinAtWall)
    {
        joinAtEdge = joinAtWall = 0f;
        var main = builder.SampleCenterline();
        var pit = builder.SamplePitCenterline();
        if (main.Count < 2 || pit.Count < 2) return null;
        float wallLine = wallOffset + PavingUnderWall;   // metres in from the road's left edge

        // Walk pit road's infield (left) edge out from pit entry, measuring how far in from the road's edge it is.
        var join = new List<Vector2>();
        bool prevValid = false;
        Vector2 prevP = default;
        float prevIn = 0f, prevLap = 0f;
        foreach (var s in pit)
        {
            Vector2 p = s.position - s.normal * (s.width * 0.5f - PavingUnderPitRoad);
            float lap = Project(main, p, out float inFromEdge);
            if (prevValid && prevIn < 0f && inFromEdge >= 0f)
            {
                // Leaves the racing surface: the cut's first point, on the road's edge.
                float f = Mathf.InverseLerp(prevIn, inFromEdge, 0f);
                joinAtEdge = Mathf.Lerp(prevLap, lap, f);
                join.Add(Vector2.Lerp(prevP, p, f));
            }
            if (join.Count > 0)
            {
                if (inFromEdge >= wallLine)
                {
                    // Reaches the wall: the cut's last point.
                    float f = Mathf.InverseLerp(prevIn, inFromEdge, wallLine);
                    joinAtWall = Mathf.Lerp(prevLap, lap, f);
                    join.Add(Vector2.Lerp(prevP, p, f));
                    break;
                }
                if (inFromEdge > 0f) join.Add(p);
            }
            prevValid = true;
            prevP = p;
            prevIn = inFromEdge;
            prevLap = lap;
        }
        if (join.Count < 2 || joinAtWall <= joinAtEdge || joinAtEdge <= start) return null;

        // Road edge from start up to (not including) where the cut begins; wall from where it ends back to start.
        var outline = new List<Vector2>();
        int edgeSteps = Mathf.Max(1, Mathf.CeilToInt((joinAtEdge - start) / PavingStep));
        for (int k = 0; k < edgeSteps; k++)
        {
            var s = builder.SampleAt(Mathf.Lerp(start, joinAtEdge, k / (float)edgeSteps), main);
            outline.Add(s.position - s.normal * (s.width * 0.5f));
        }
        outline.AddRange(join);
        int wallSteps = Mathf.Max(1, Mathf.CeilToInt((joinAtWall - start) / PavingStep));
        for (int k = wallSteps - 1; k >= 0; k--)
        {
            var s = builder.SampleAt(Mathf.Lerp(start, joinAtWall, k / (float)wallSteps), main);
            outline.Add(s.position - s.normal * (s.width * 0.5f + wallLine));
        }
        return outline.ToArray();
    }

    // Lap distance of the racing surface point nearest p, and how far p is in from the road's left (infield) edge -
    // negative while over the road or right of it.
    static float Project(List<TrackBuilder.Sample> main, Vector2 p, out float inFromEdge)
    {
        float best = float.MaxValue;
        var near = main[0];
        foreach (var m in main)
        {
            float d = (m.position - p).sqrMagnitude;
            if (d < best) { best = d; near = m; }
        }
        Vector2 off = p - near.position;
        inFromEdge = -Vector2.Dot(off, near.normal) - near.width * 0.5f;
        return near.distance + Vector2.Dot(off, near.tangent);
    }

    // The infield between the road's left edge and the wall, over one segment, in the track's local space: down
    // the road edge, back up under the wall.
    public static Vector2[] PavingOutline(TrackBuilder builder, int segIndex, float wallOffset)
    {
        var segs = builder.track.segments;
        float start = 0f;
        for (int i = 0; i < segIndex; i++) start += segs[i].length;
        return PavingOutline(builder, start, start + segs[segIndex].length, wallOffset);
    }

    // The same between two lap distances (start < end).
    public static Vector2[] PavingOutline(TrackBuilder builder, float start, float end, float wallOffset)
    {
        int steps = Mathf.Max(1, Mathf.CeilToInt((end - start) / PavingStep));

        var edge = new List<Vector2>();
        var wall = new List<Vector2>();
        for (int k = 0; k <= steps; k++)
        {
            var s = builder.SampleAt(Mathf.Lerp(start, end, k / (float)steps));
            // Sample normals point right of travel; the infield (left) is -normal.
            edge.Add(s.position - s.normal * (s.width * 0.5f));
            wall.Add(s.position - s.normal * (s.width * 0.5f + wallOffset + PavingUnderWall));
        }
        wall.Reverse();
        edge.AddRange(wall);
        return edge.ToArray();
    }
}
