using System.Collections.Generic;
using UnityEngine;

// The line the car drives: the lateral profile, and how far either side of it the car may go.
public partial class SplineDriver
{
    /// True when Rebuild found a trained line for this track and is driving it.
    public bool TrainedLineInUse { get; private set; }
    /// True when Rebuild found a trained line that fits the road as built, driven or not (a player's lap gives way to
    /// the optimised line on a road course - see optimiseLine).
    public bool TrainedLineFound { get; private set; }

    // The authored band pinches somewhere on this oval (see ovalFullWidth).
    public bool BoundsPinched { get; private set; }

    // Set each step by AIRacingBehaviour while it is driving round a stopped car: the bounds take in the run-off.
    [System.NonSerialized] public bool allowRunOff;

    // Set by AIRacingBehaviour (green) or FormationController (caution) while the car is getting round a wreck that
    // fills the road: the bounds take in the grass / infield beside the road, out to the nearest wall (GrassEscapeBand).
    [System.NonSerialized] public bool allowGrass;
    // The bounds take in the three racing lanes, for a car keeping to one under a caution after the lanes were handed back
    // (FormationController.HoldRacingLane): down a straightened front stretch the Inside lane runs lower than the authored
    // lines the bounds come from (Texas, 3 m).
    [System.NonSerialized] public bool allowRacingLanes;

    // Leftmost / rightmost laterals the car may drive between here (the racing-line bounds Place clamps to).
    public bool GetLateralBounds(out float lo, out float hi)
    {
        lo = float.NegativeInfinity;
        hi = float.PositiveInfinity;
        if (_onPit || _leftBoundProfile == null || _rightBoundProfile == null) return false;
        BoundsAt(_distance, out lo, out hi);
        return true;
    }

    // The bounds aheadMetres up the road, with or without the run-off - where a car avoiding a wreck there could go.
    public bool GetBoundsAhead(float aheadMetres, bool runOff, out float lo, out float hi)
    {
        lo = float.NegativeInfinity;
        hi = float.PositiveInfinity;
        if (_onPit || _leftBoundProfile == null || _rightBoundProfile == null) return false;
        BoundsAt(_distance + aheadMetres, out lo, out hi, runOff);
        return true;
    }

    // As above, with or without the grass / infield a car may go onto to get round a wreck filling the road.
    public bool GetBoundsAhead(float aheadMetres, bool runOff, bool grass, out float lo, out float hi)
    {
        lo = float.NegativeInfinity;
        hi = float.PositiveInfinity;
        if (_onPit || _leftBoundProfile == null || _rightBoundProfile == null) return false;
        BoundsAt(_distance + aheadMetres, out lo, out hi, runOff, grass);
        return true;
    }

    // The tightest bounds (the most room on both sides that holds) from fromAhead to toAhead metres up the road, every
    // 4 m: whether a car can stay out at a lateral the whole way past a wreck, not just level with it.
    public bool GetBoundsOver(float fromAhead, float toAhead, bool runOff, bool grass, out float lo, out float hi)
    {
        lo = float.NegativeInfinity;
        hi = float.PositiveInfinity;
        if (_onPit || _leftBoundProfile == null || _rightBoundProfile == null) return false;
        if (toAhead < fromAhead) { float t = toAhead; toAhead = fromAhead; fromAhead = t; }
        for (float a = fromAhead; ; a = Mathf.Min(a + 4f, toAhead))
        {
            BoundsAt(_distance + a, out float l, out float h, runOff, grass);
            lo = Mathf.Max(lo, l);
            hi = Mathf.Min(hi, h);
            if (a >= toAhead) break;
        }
        return lo <= hi;
    }

    // The bounds here without the run-off (allowRunOff), so a car out on it can tell when it is back on the road.
    public bool GetRoadBounds(out float lo, out float hi)
    {
        lo = float.NegativeInfinity;
        hi = float.PositiveInfinity;
        if (_onPit || _leftBoundProfile == null || _rightBoundProfile == null) return false;
        BoundsAt(_distance, out lo, out hi, false);
        return true;
    }

    // World heading (deg, 0 = +X) of the main spline at a distance — lets a free car's yaw be read against the road.
    public float MainTangentWorldDeg(float distance)
    {
        if (track == null || _mainSamples == null || _mainSamples.Count < 2) return 0f;
        var s = track.SampleAt(distance, _mainSamples);
        Vector2 t = track.transform.TransformVector(new Vector3(s.tangent.x, s.tangent.y, 0f));
        return Mathf.Atan2(t.y, t.x) * Mathf.Rad2Deg;
    }

    List<TrackInfoV2.RacingLineAnchor> _anchors;

    float[] _lateralProfile;
    float[] _lineLo, _lineHi;   // where the smoothed line may go: the road, or a player line's legal corridor
    float[] _roadLo, _roadHi;   // the road edge to edge (less RoadEdgeMargin)
    float[] _escapeLo, _escapeHi;   // the road plus the paved run-off a wreck can be avoided on
    float[] _leftBoundProfile;
    float[] _rightBoundProfile;

    void BuildLateralProfile()
    {
        if (SwapLaneLine()) return;
        _laneSwapReady = false;
        LaneFollowing = false;
        laneAvoidLateral = 0f;
        _builtLane = ovalLane;
        _insideLaneLine = _outsideLaneLine = _idealLaneLine = _middleLaneLine = null;
        if (_mainSamples == null || _mainSamples.Count == 0 || track == null || track.track == null || _anchors == null)
        {
            _lateralProfile = null;
            _leftBoundProfile = null;
            _rightBoundProfile = null;
            _roadLo = _roadHi = _escapeLo = _escapeHi = null;
            return;
        }

        int n = _mainSamples.Count;
        // A car given an oval lane: its single-file line is the plain ideal (no per-driver lineFactor spread - the
        // lanes are where cars spread), and the side-by-side lanes come from the same place the gizmo draws them.
        bool laneCar = ovalLane != Draftmaster.Tracks.OvalLanes.Lane.None
                       && track.TryGetOvalLanes(_mainSamples, out _laneBuildInside, out _laneBuildOutside);
        float lf = laneCar ? 0f : lineFactor;
        _lateralProfile = new float[n];
        _leftBoundProfile = new float[n];
        _rightBoundProfile = new float[n];
        _roadLo = new float[n];
        _roadHi = new float[n];
        _escapeLo = new float[n];
        _escapeHi = new float[n];

        // A trained line, if this track has one, stands in for the authored ideal. It was found by driving
        // the lap a few hundred times and keeping whatever was quicker (RacingLineTrainer), so it already
        // sacrifices entry for exit the way a driver does. The length check is the guard: geometry gets
        // regenerated, and a line trained against an older shape of the road is worse than none.
        var trained = useTrainedLine && track.track != null
            ? Draftmaster.Tracks.TrainedRacingLines.For(track.track.name)
            : null;
        if (trained != null && !trained.MatchesLength(_mainLength)) trained = null;
        TrainedLineInUse = TrainedLineFound = trained != null;

        // Where the LINE may go. Normally the road (the bound profiles below). A line copied from the player's
        // lap carries the legal corridor it was driven in — road, kerb and tarmac run-off — and may use all of
        // it, as they did. The bound profiles themselves stay on the road: they are what lineFactor spread and
        // tactical moves read, and a car swerving onto the run-off to pass someone is not the idea.
        bool corridor = trained != null && trained.HasCorridor && lineUsesRunOff;
        bool runOff = trained != null && trained.HasCorridor;
        _lineLo = new float[n];
        _lineHi = new float[n];

        // Does the authored band pinch anywhere on this oval (ovalFullWidth)?
        bool ovalLanes = TrackConditions.AiLanes && !TrackConditions.AiPackRacing;
        BoundsPinched = false;
        if (ovalLanes)
        {
            for (int i = 0; i < n && !BoundsPinched; i++)
            {
                float d = _mainSamples[i].distance, w = _mainSamples[i].width;
                float band = Mathf.Abs(ClampToRoad(track.track.GetLateralAt(d, +1f, _anchors, _mainLength), w)
                                       - ClampToRoad(track.track.GetLateralAt(d, -1f, _anchors, _mainLength), w));
                float road = ClampToRoad(float.PositiveInfinity, w) - ClampToRoad(float.NegativeInfinity, w);
                if (!float.IsInfinity(road) && band < 0.4f * road) BoundsPinched = true;
            }
        }
        bool ovalWide = ovalLanes && ovalFullWidth && BoundsPinched;

        _authoredLeft = new float[n];
        _authoredRight = new float[n];
        for (int i = 0; i < n; i++)
        {
            float d = _mainSamples[i].distance;
            _leftBoundProfile[i] = ClampToRoad(track.track.GetLateralAt(d, -1f, _anchors, _mainLength), _mainSamples[i].width);
            _rightBoundProfile[i] = ClampToRoad(track.track.GetLateralAt(d, +1f, _anchors, _mainLength), _mainSamples[i].width);
            _authoredLeft[i] = _leftBoundProfile[i];
            _authoredRight[i] = _rightBoundProfile[i];
            if (ovalWide)
            {
                float edgeLo = ClampToRoad(float.NegativeInfinity, _mainSamples[i].width);
                float edgeHi = ClampToRoad(float.PositiveInfinity, _mainSamples[i].width);
                if (!float.IsInfinity(edgeLo) && !float.IsInfinity(edgeHi))
                {
                    bool leftLow = _leftBoundProfile[i] <= _rightBoundProfile[i];
                    _leftBoundProfile[i] = leftLow ? edgeLo : edgeHi;
                    _rightBoundProfile[i] = leftLow ? edgeHi : edgeLo;
                }
            }
            _lineLo[i] = Mathf.Min(_leftBoundProfile[i], _rightBoundProfile[i]);
            _lineHi[i] = Mathf.Max(_leftBoundProfile[i], _rightBoundProfile[i]);
            _roadLo[i] = Mathf.Min(_lineLo[i], ClampToRoad(float.NegativeInfinity, _mainSamples[i].width));
            _roadHi[i] = Mathf.Max(_lineHi[i], ClampToRoad(float.PositiveInfinity, _mainSamples[i].width));
            if (float.IsInfinity(_roadLo[i]) || float.IsInfinity(_roadHi[i]))
            {
                _roadLo[i] = _lineLo[i];   // no usable width data: the authored lines are all there is
                _roadHi[i] = _lineHi[i];
            }
            _escapeLo[i] = _roadLo[i];
            _escapeHi[i] = _roadHi[i];
            if (runOff)
            {
                // The corridor is where the player's car centre went; half a car in from it, and no further from
                // the road than runOffEscapeMetres - it was probed for surface, not for barriers.
                Vector2 c = trained.CorridorAt(d);
                _escapeLo[i] = Mathf.Min(_roadLo[i], Mathf.Max(c.x + 1f, _roadLo[i] - runOffEscapeMetres));
                _escapeHi[i] = Mathf.Max(_roadHi[i], Mathf.Min(c.y - 1f, _roadHi[i] + runOffEscapeMetres));
            }
            if (corridor)
            {
                Vector2 c = trained.CorridorAt(d);
                _lineLo[i] = Mathf.Min(_lineLo[i], c.x);
                _lineHi[i] = Mathf.Max(_lineHi[i], c.y);
            }

            if (TrackConditions.AiPackRacing)
            {
                // A superspeedway pack races in fixed grooves (AIRacingBehaviour's pack lanes), laid off the
                // centreline. The line under them has to be the centreline too: an out-in-out line swung 7 m across
                // Talladega into every turn, faster than a car's lane offset could follow, and dragged whole lines of
                // cars through the lanes beside them.
                _lateralProfile[i] = Mathf.Clamp(0f, _lineLo[i], _lineHi[i]);
            }
            else if (trained != null)
            {
                // Same blend TrackInfoV2 does between ideal and the outer lines, just off the trained ideal,
                // so per-driver lineFactor spread still spreads the field across the road.
                float ideal = Mathf.Clamp(trained.LateralAt(d), _lineLo[i], _lineHi[i]);
                _lateralProfile[i] = lf >= 0f
                    ? Mathf.Lerp(ideal, _rightBoundProfile[i], lf)
                    : Mathf.Lerp(ideal, _leftBoundProfile[i], -lf);
            }
            else
            {
                _lateralProfile[i] = ClampToRoad(track.track.GetLateralAt(d, lf, _anchors, _mainLength), _mainSamples[i].width);
            }
        }

        // On a road course with no trained line, or one copied from a player's lap: the ideal is the road's own
        // minimum-curvature line, edge to edge, rather than the authored arc (see optimiseLine). lineFactor still
        // spreads the field off it toward the authored leftmost / rightmost lines, as it does off a trained line.
        //
        // A player's lap is one lap, mistakes and all. Watkins Glen's (the only one, and the only line carrying a
        // run-off corridor) put the car's centre 2.8 m off the inside at the apexes on average and lapped 1:16.6 in
        // the calibration sim; the optimised line apexed tighter and lapped 1:12.3, clean (AILineDiagnostics,
        // 2026-10-31). The lines RacingLineTrainer settled on stay: they beat it at all eleven other road courses.
        // The lap's corridor still opens the run-off to a car driving round a wreck (runOff above).
        bool optimised = optimiseLine && !TrackConditions.AiPackRacing
                         && (roadCourseFullWidth && !TrackConditions.AiLanes && (trained == null || trained.HasCorridor)
                             || ovalLanes && (TrackConditions.AiOptimisedOvalLine || _mainLength >= optimiseOvalFromMetres)
                             || ovalWide && optimisePinchedOvals);
        if (optimised)
        {
            TrainedLineInUse = false;
            float[] ideal = OptimisedIdeal();
            for (int i = 0; i < n; i++)
            {
                _lineLo[i] = Mathf.Min(_lineLo[i], _roadLo[i]);
                _lineHi[i] = Mathf.Max(_lineHi[i], _roadHi[i]);
                _lateralProfile[i] = lf >= 0f
                    ? Mathf.Lerp(ideal[i], _rightBoundProfile[i], lf)
                    : Mathf.Lerp(ideal[i], _leftBoundProfile[i], -lf);
            }
        }

        // Min-curvature relaxation: each pass nudges every point toward the average of its neighbours, clamped to bounds.
        // Only a few passes on a trained line: it is already smooth (the trainer only ever moves it in raised-
        // cosine bumps), and a full relax would drag the late apexes back into the geometric arc it beat. But
        // not none. Where the road has been narrowed since the line was trained, the clamp above cuts the line
        // off square at the new edge, and a corner a couple of samples long is a 20 m radius in the curvature
        // profile — at Watkins Glen that put a phantom hairpin at 3,570 m, and the car braked for it mid-way
        // through the esses at 2 g, lost the rear and went off. Thirty passes (swept in AILapSimTests) round off a kink that
        // short and leaves a bump tens of metres wide as it was.
        //
        // Each point relaxes toward the straight line between its neighbours at ITS distance, not toward their
        // plain average. The samples aren't evenly spaced everywhere — at Watkins Glen the centreline runs 9 m past
        // the authored segments and that last stretch is sampled every 0.57 m instead of 2 m, with the closing
        // sample sat on top of the first — and a by-index average treats a 0.57 m step like a 2 m one. Where the
        // line was crossing the road there, that folded it into an 8 m "hairpin" on the run to the flag, and the
        // car braked to 31 mph for it every lap. With even spacing the two are identical.
        // An optimised line is already as smooth as the road allows; it only wants the same light rounding off.
        int relaxPasses = trained != null || optimised ? trainedLineSmoothingPasses : smoothingIterations;
        var tmp = new float[n];
        for (int p = 0; p < relaxPasses; p++)
        {
            for (int i = 0; i < n; i++)
            {
                int prev = i == 0 ? (loop ? n - 1 : 0) : i - 1;
                int next = i == n - 1 ? (loop ? 0 : n - 1) : i + 1;
                float hPrev = SampleGap(prev, i), hNext = SampleGap(i, next);
                float avg = hPrev + hNext > 1e-4f
                    ? (_lateralProfile[prev] * hNext + _lateralProfile[next] * hPrev) / (hPrev + hNext)
                    : _lateralProfile[i];
                float relaxed = Mathf.Lerp(_lateralProfile[i], avg, smoothingRelaxation);
                tmp[i] = Mathf.Clamp(relaxed, _lineLo[i], _lineHi[i]);
            }
            (tmp, _lateralProfile) = (_lateralProfile, tmp);
        }
        // The rounding above works on the offset, not the world, so it can leave a metre-long wobble against the
        // lap where the road's own curvature steps (a straight meeting a turn). An oval lane car's optimised line
        // (the single-file ideal) turns one way only - see TurnOneWayOnly. Cars off the lanes (the player's Auto
        // between lane hand-outs, wreck avoidance) keep the line as it was.
        if (optimised && laneCar && TrackConditions.AiLanes) TurnOptimisedLineOneWay();

        // An assigned oval lane. Ideal (single file) keeps the line just laid; Inside / Outside (side by side)
        // replace it outright with that lane, which is not relaxed like a line - BuildFromLines already smoothed it,
        // and relaxing an offset line round a corner pulls it toward the inside. Either way the bounds open to the
        // road edges (the authored band can sit inside a lane) so nothing clamps the car off its lane, and all three
        // lanes are kept for the blends between them (LaneLateralAt).
        if (laneCar)
        {
            LaneFollowing = true;
            _insideLaneLine = _laneBuildInside;
            _outsideLaneLine = _laneBuildOutside;
            _middleLaneLine = new float[n];
            for (int i = 0; i < n; i++) _middleLaneLine[i] = Draftmaster.Tracks.OvalLanes.MiddleOf(_insideLaneLine[i], _outsideLaneLine[i]);
            _cornerMask = CornerMaskFor();
            double towardInside = 0.0;
            for (int i = 0; i < n; i++) towardInside += _insideLaneLine[i] - _outsideLaneLine[i];
            _laneInsideSide = towardInside < 0.0 ? -1f : 1f;
            _idealLaneLine = (float[])_lateralProfile.Clone();
            // The single-file line kept between the Inside and Outside lanes (idealWithinLanes): off a turn it runs
            // the Outside line itself, so a car alone and a car on the Outside lane are one line, not two a car's
            // width apart, and it never runs nearer the wall than the Outside lane does.
            if (ovalLanes && idealWithinLanes)
            {
                _idealLaneLine = IdealWithinLanes(_idealLaneLine);
                TrainedLineInUse = false;
            }
            _laneSwapTrainedInUse = TrainedLineInUse;
            if (ovalLane != Draftmaster.Tracks.OvalLanes.Lane.Ideal) TrainedLineInUse = false;
            var lane = LaneLine(ovalLane) ?? _idealLaneLine;
            for (int i = 0; i < n; i++)
            {
                float w = _mainSamples[i].width;
                float edgeLo = ClampToRoad(float.NegativeInfinity, w), edgeHi = ClampToRoad(float.PositiveInfinity, w);
                if (float.IsInfinity(edgeLo) || float.IsInfinity(edgeHi)) { edgeLo = _lineLo[i]; edgeHi = _lineHi[i]; }
                float lo = Mathf.Min(edgeLo, Mathf.Min(_insideLaneLine[i], _outsideLaneLine[i]));
                float hi = Mathf.Max(edgeHi, Mathf.Max(_insideLaneLine[i], _outsideLaneLine[i]));
                lo = Mathf.Min(lo, _idealLaneLine[i]);
                hi = Mathf.Max(hi, _idealLaneLine[i]);
                bool leftLow = _leftBoundProfile[i] <= _rightBoundProfile[i];
                _leftBoundProfile[i] = leftLow ? lo : hi;
                _rightBoundProfile[i] = leftLow ? hi : lo;
                _lineLo[i] = _roadLo[i] = _escapeLo[i] = lo;
                _lineHi[i] = _roadHi[i] = _escapeHi[i] = hi;
                _lateralProfile[i] = lane[i];
            }
            _laneSwapReady = true;
            _laneSwapSamples = _mainSamples;
            _laneSwapAiLanes = TrackConditions.AiLanes;
            _laneSwapPack = TrackConditions.AiPackRacing;
        }
    }

    // The ideal kept between the Inside and Outside lanes: the minimum-curvature line inside that band, from `start`
    // (the ideal as laid on the whole road, clamped into it), rounded off and turned one way only as OptimisedIdeal's
    // is. Solved once per track shape and shared: every lane car lays the same lanes.
    static readonly Dictionary<TrackInfoV2, (int n, float length, long stamp, float[] ideal)> s_laneBandIdeal = new();

    float[] IdealWithinLanes(float[] start)
    {
        int n = _mainSamples.Count;
        var info = track.track;
        if (s_laneBandIdeal.TryGetValue(info, out var hit) && hit.n == n && Mathf.Approximately(hit.length, _mainLength)
            && hit.stamp == info.RacingLineStamp)
            return (float[])hit.ideal.Clone();
        int m = loop && n > 3 && (_mainSamples[n - 1].position - _mainSamples[0].position).sqrMagnitude < 0.25f ? n - 1 : n;
        var centre = new Vector2[m];
        var right = new Vector2[m];
        var lo = new float[m];
        var hi = new float[m];
        var seed = new float[m];
        for (int i = 0; i < m; i++)
        {
            var s = _mainSamples[i];
            centre[i] = s.position;
            right[i] = new Vector2(s.tangent.y, -s.tangent.x).normalized;
            lo[i] = Mathf.Min(_insideLaneLine[i], _outsideLaneLine[i]);
            hi[i] = Mathf.Max(_insideLaneLine[i], _outsideLaneLine[i]);
            seed[i] = Mathf.Clamp(start[i], lo[i], hi[i]);
        }
        var solved = Draftmaster.Sim.MinCurvatureLine.Solve(centre, right, lo, hi, seed, loop);
        solved = SingleApexTurns(solved);
        solved = RoundOff(solved, OvalLineRoundingPasses);
        // No snapping onto a lane where the line runs just off one (Texas's trioval: ~1 m under the Outside lane for
        // 100 m at a time). Tried 2026-11-28: it put bends against the lap where the snap starts and stops, the speed
        // plan braked for them, and the planned lap went 28.9 -> 29.3-38.4 s. Lines that close are one line to the
        // lane logic anyway (OvalTrain.LineClearance).
        solved = TurnOneWayOnly(centre, right, solved, lo, hi, loop);
        var ideal = new float[n];
        for (int i = 0; i < n; i++) ideal[i] = solved[i < m ? i : 0];
        s_laneBandIdeal[info] = (n, _mainLength, info.RacingLineStamp, ideal);
        return (float[])ideal.Clone();

        // One apex a turn: through each turn (CornerMask) the line only moves toward the infield until its deepest
        // point, and only away from it after - kept in the band. The solver, where the band itself bends (Texas's
        // Turns 3-4: one 160-degree arc whose lanes dip 2 m toward the infield mid-turn as the road narrows), drew two
        // apexes with a 2.5-3.5 m hump between them: a steer right at the exit of Turn 3 and a tighter Turn 4 the car
        // lifted 8 mph for (Josh, 2026-11-28: "an obvious steer right to get back onto the ideal line ... unnatural").
        float[] SingleApexTurns(float[] line)
        {
            if (_cornerMask == null || _cornerMask.Length < m) return line;
            float side = _laneInsideSide;   // lateral x side = how far toward the infield
            var outLine = (float[])line.Clone();
            int i = 0;
            while (i < m)
            {
                if (_cornerMask[i] < 0.5f) { i++; continue; }
                int a = i;
                while (i < m && _cornerMask[i] >= 0.5f) i++;
                int b = i - 1;
                if (a == 0 || b == m - 1 || b - a < 3) continue;   // a turn across the seam: left as solved
                int apex = a;
                for (int k = a; k <= b; k++) if (outLine[k] * side > outLine[apex] * side) apex = k;
                for (int k = a + 1; k <= apex; k++)
                    if (outLine[k] * side < outLine[k - 1] * side) outLine[k] = outLine[k - 1];
                for (int k = b - 1; k >= apex; k--)
                    if (outLine[k] * side < outLine[k + 1] * side) outLine[k] = outLine[k + 1];
                for (int k = a; k <= b; k++) outLine[k] = Mathf.Clamp(outLine[k], lo[k], hi[k]);
            }
            return outLine;
        }

        // Each point eased toward the middle of its neighbours' chord, in world space, kept in the band.
        float[] RoundOff(float[] line, int passes)
        {
            for (int pass = 0; pass < passes; pass++)
            {
                var nxt = (float[])line.Clone();
                for (int i = 0; i < m; i++)
                {
                    int a = i > 0 ? i - 1 : (loop ? m - 1 : 0), b = i < m - 1 ? i + 1 : (loop ? 0 : m - 1);
                    if (a == i || b == i) continue;
                    Vector2 pa = centre[a] + right[a] * line[a], pb = centre[b] + right[b] * line[b];
                    float target = Vector2.Dot(0.5f * (pa + pb) - centre[i], right[i]);
                    nxt[i] = Mathf.Clamp(Mathf.Lerp(line[i], target, 0.5f), lo[i], hi[i]);
                }
                line = nxt;
            }
            return line;
        }
    }

    // The band ideal is solved once per track shape; a sweep that changes how it is solved clears it.
    public static void ClearLaneBandIdeals() => s_laneBandIdeal.Clear();

    static readonly Dictionary<TrackInfoV2, (int n, float length, float[] mask)> s_cornerMasks = new();

    float[] CornerMaskFor()
    {
        int n = _mainSamples.Count;
        var info = track.track;
        if (s_cornerMasks.TryGetValue(info, out var hit) && hit.n == n && Mathf.Approximately(hit.length, _mainLength))
            return hit.mask;
        var distance = new float[n];
        var tangent = new Vector2[n];
        for (int i = 0; i < n; i++) { distance[i] = _mainSamples[i].distance; tangent[i] = _mainSamples[i].tangent; }
        var mask = Draftmaster.Tracks.OvalLanes.CornerMask(distance, tangent, loop ? _mainLength : 0f);
        s_cornerMasks[info] = (n, _mainLength, mask);
        return mask;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetLaneBandCaches() { s_laneBandIdeal.Clear(); s_cornerMasks.Clear(); }

    // The minimum-curvature line through the road (less RoadEdgeMargin) for this track, solved once and shared by
    // every car on it: it depends only on the geometry, and each car's own lineFactor is blended on afterwards.
    // Keyed on the sample count, lap length and racing-line stamp too, so a regenerated road or an edited turn is solved again.
    static readonly Dictionary<TrackInfoV2, (int n, float length, long stamp, float[] ideal)> s_optimisedIdeal = new();

    float[] OptimisedIdeal()
    {
        int n = _mainSamples.Count;
        var info = track.track;
        if (s_optimisedIdeal.TryGetValue(info, out var hit) && hit.n == n && Mathf.Approximately(hit.length, _mainLength)
            && hit.stamp == info.RacingLineStamp)
            return hit.ideal;

        // On an oval the solved line is rounded off in world space afterwards (below), which wants no zero-length
        // chord: a loop's closing sample sits on top of its first, so that one is left out and given the first's offset.
        bool oval = TrackConditions.AiLanes;
        int m = oval && loop && n > 3 && (_mainSamples[n - 1].position - _mainSamples[0].position).sqrMagnitude < 0.25f ? n - 1 : n;
        var centre = new Vector2[m];
        var right = new Vector2[m];
        var start = new float[m];
        var lo = new float[m];
        var hi = new float[m];
        for (int i = 0; i < m; i++)
        {
            var s = _mainSamples[i];
            centre[i] = s.position;
            right[i] = new Vector2(s.tangent.y, -s.tangent.x).normalized;
            start[i] = ClampToRoad(info.GetLateralAt(s.distance, 0f, _anchors, _mainLength), s.width);
            lo[i] = _roadLo[i];
            hi[i] = _roadHi[i];
            // A turn that asks for its apex on the inside (insideApexSpan) narrows the solve to the inside edge
            // there. Round a long even-radius turn the solver otherwise settles on the outside edge: at Watkins Glen's
            // Turn 9 it stayed on the outside for 225 m and only reached the middle of the road near the exit (Josh,
            // 2026-12-10: "too wide of an entry ... can't be near the apex at all until late in the turn").
            int apexSide = info.InsideApexSideAt(s.distance);
            if (apexSide > 0) lo[i] = Mathf.Max(lo[i], hi[i] - InsideApexHold);
            else if (apexSide < 0) hi[i] = Mathf.Min(hi[i], lo[i] + InsideApexHold);
        }
        var solved = Draftmaster.Sim.MinCurvatureLine.Solve(centre, right, lo, hi, start, loop);
        // The least-squares solve leaves a short tight hump where a short sharp bend meets a straight - Texas's
        // trioval kinks, 50 m of R143 on a 15.5 m road, came out R170-200 at the kink's end and the car lifted to
        // 146 there. On an oval, round it off in world space: each point eases toward the middle of its neighbours'
        // chord, which takes curvature out where it bunches and barely moves a long arc (Texas lap 31.9 -> 31.4 s in
        // the lap sim, T4 146 -> 155). Not on a road course: there the same pull would drag a hairpin's whole arc
        // onto the inside kerb.
        for (int pass = 0; oval && pass < OvalLineRoundingPasses; pass++)
        {
            var nxt = (float[])solved.Clone();
            for (int i = 0; i < m; i++)
            {
                int a = i > 0 ? i - 1 : (loop ? m - 1 : 0), b = i < m - 1 ? i + 1 : (loop ? 0 : m - 1);
                if (a == i || b == i) continue;
                Vector2 pa = centre[a] + right[a] * solved[a], pb = centre[b] + right[b] * solved[b];
                Vector2 mid = 0.5f * (pa + pb);
                float target = Vector2.Dot(mid - centre[i], right[i]);
                nxt[i] = Mathf.Clamp(Mathf.Lerp(solved[i], target, 0.5f), lo[i], hi[i]);
            }
            solved = nxt;
        }
        var ideal = new float[n];
        for (int i = 0; i < n; i++) ideal[i] = solved[i < m ? i : 0];
        s_optimisedIdeal[info] = (n, _mainLength, info.RacingLineStamp, ideal);
        return ideal;
    }

    const int OvalLineRoundingPasses = 200;
    const float InsideApexHold = 0.5f;   // m off the inside edge (less RoadEdgeMargin) an insideApexSpan holds the line

    void TurnOptimisedLineOneWay()
    {
        int n = _mainSamples.Count;
        // A loop's closing sample sits on top of its first: left out (a zero-length chord has no bend) and given
        // the first's offset again after.
        int m = loop && n > 3 && (_mainSamples[n - 1].position - _mainSamples[0].position).sqrMagnitude < 0.25f ? n - 1 : n;
        var centre = new Vector2[m];
        var right = new Vector2[m];
        var line = new float[m];
        var lo = new float[m];
        var hi = new float[m];
        for (int i = 0; i < m; i++)
        {
            var s = _mainSamples[i];
            centre[i] = s.position;
            right[i] = new Vector2(s.tangent.y, -s.tangent.x).normalized;
            line[i] = _lateralProfile[i];
            lo[i] = _lineLo[i];
            hi[i] = _lineHi[i];
        }
        line = TurnOneWayOnly(centre, right, line, lo, hi, loop);
        for (int i = 0; i < n; i++) _lateralProfile[i] = line[i < m ? i : 0];
    }

    // An oval's line only ever turns the way the lap does - left at every oval on the calendar - in arcs of
    // different radii, straight at most between them. Least squares doesn't promise that: where Texas's 20° kink
    // met turn 1 the solve (and the trained line before it) wobbled the other way for a few metres. Any point
    // that bends against the lap is put back on the chord between its neighbours, repeated until none does
    // (or the road edge stops it). Straight is allowed, so a straight stays straight.
    public static float[] TurnOneWayOnly(Vector2[] centre, Vector2[] right, float[] lateral, float[] lo, float[] hi, bool loop)
    {
        int m = lateral.Length;
        if (m < 5) return lateral;
        double turn = 0.0;
        for (int i = 0; i < m; i++)
        {
            int a = i > 0 ? i - 1 : m - 1, b = i < m - 1 ? i + 1 : 0;
            Vector2 u = centre[i] - centre[a], v = centre[b] - centre[i];
            turn += u.x * v.y - u.y * v.x;
        }
        float lapSign = turn >= 0.0 ? 1f : -1f;
        var line = (float[])lateral.Clone();
        for (int pass = 0; pass < 400; pass++)
        {
            bool moved = false;
            for (int i = 0; i < m; i++)
            {
                if (!loop && (i == 0 || i == m - 1)) continue;
                int a = i > 0 ? i - 1 : m - 1, b = i < m - 1 ? i + 1 : 0;
                Vector2 pa = centre[a] + right[a] * line[a], pi = centre[i] + right[i] * line[i], pb = centre[b] + right[b] * line[b];
                Vector2 u = pi - pa, v = pb - pi;
                float cross = (u.x * v.y - u.y * v.x) * lapSign;
                if (cross >= -1e-5f * u.magnitude * v.magnitude) continue;
                // Where the chord a-b crosses this sample's normal.
                Vector2 chord = pb - pa;
                float den = chord.x * right[i].y - chord.y * right[i].x;
                if (Mathf.Abs(den) < 1e-6f) continue;
                Vector2 w = pa - centre[i];
                float s = (chord.x * w.y - chord.y * w.x) / den;
                float target = Mathf.Clamp(s, lo[i], hi[i]);
                if (Mathf.Abs(target - line[i]) < 1e-5f) continue;
                line[i] = target;
                moved = true;
            }
            if (!moved) break;
        }
        return line;
    }

    // Track distance from main sample a forward to main sample b, across the start/finish wrap on a loop.
    float SampleGap(int a, int b)
    {
        if (a == b) return 0f;
        float gap = _mainSamples[b].distance - _mainSamples[a].distance;
        if (gap < 0f) gap += _mainLength;
        return Mathf.Max(0f, gap);
    }

    // Room a car's centre keeps from the painted edge: half a car plus a little. The authored leftmost and
    // rightmost lines are anchored per segment and splined between anchors, and nothing ties them to the width
    // the road is actually built at — on a hand-traced track like Watkins Glen they run metres past the edge
    // through the esses, and a line (trained or not) clamped to them drove the car straight into the run-off.
    public const float RoadEdgeMargin = 1.4f;

    // A lateral offset (m, + right of travel) pulled back inside a road `roadWidth` wide. Shared with the
    // racing-line trainer so it trains inside the same corridor the car drives.
    public static float ClampToRoad(float lateral, float roadWidth)
    {
        float half = roadWidth * 0.5f - RoadEdgeMargin;
        if (half <= 0.25f) return lateral; // no usable width data (or a lane barely wider than a car): leave it
        return Mathf.Clamp(lateral, -half, half);
    }

    // Index of the last main-line sample at or before `distance` (0 when it is before them all), among the
    // first n. Binary search: these lookups run many times per car per physics step, and the linear walk they
    // replaced crossed every sample on the lap each time — the single biggest cost of a 44-car field under the
    // pace car on a phone (simpleperf, 2026-10-16). Sample distances only ever increase along the lap.
    int SampleIndexAtOrBefore(float distance, int n)
    {
        n = Mathf.Min(n, _mainSamples.Count);
        int lo = 0, hi = n - 1;
        if (n <= 0 || _mainSamples[0].distance > distance) return 0;
        while (lo < hi)
        {
            int mid = (lo + hi + 1) >> 1;
            if (_mainSamples[mid].distance <= distance) lo = mid;
            else hi = mid - 1;
        }
        return lo;
    }

    void BoundsAt(float distance, out float lo, out float hi) => BoundsAt(distance, out lo, out hi, allowRunOff, allowGrass);

    void BoundsAt(float distance, out float lo, out float hi, bool runOff) => BoundsAt(distance, out lo, out hi, runOff, false);

    void BoundsAt(float distance, out float lo, out float hi, bool runOff, bool grass)
    {
        lo = -100f; hi = 100f;
        if (_leftBoundProfile == null || _rightBoundProfile == null || _mainSamples == null) return;
        if (_mainLength > 0f) distance = ((distance % _mainLength) + _mainLength) % _mainLength;
        int n = _leftBoundProfile.Length;
        int idxLo = SampleIndexAtOrBefore(distance, n);
        int idxHi = (idxLo + 1) % n;
        float dLo = _mainSamples[idxLo].distance;
        float dHi = _mainSamples[idxHi].distance;
        if (idxHi <= idxLo) dHi += _mainLength;
        float denom = dHi - dLo;
        float t = denom > 0f ? Mathf.Clamp01((distance - dLo) / denom) : 0f;
        float left = Mathf.Lerp(_leftBoundProfile[idxLo], _leftBoundProfile[idxHi], t);
        float right = Mathf.Lerp(_rightBoundProfile[idxLo], _rightBoundProfile[idxHi], t);
        lo = Mathf.Min(left, right);
        hi = Mathf.Max(left, right);
        float[] wideLo = runOff ? _escapeLo : roadCourseFullWidth && !TrackConditions.AiLanes ? _roadLo : null;
        float[] wideHi = runOff ? _escapeHi : _roadHi;
        if (wideLo != null && wideHi != null && wideLo.Length == n && wideHi.Length == n)
        {
            lo = Mathf.Min(lo, Mathf.Lerp(wideLo[idxLo], wideLo[idxHi], t));
            hi = Mathf.Max(hi, Mathf.Lerp(wideHi[idxLo], wideHi[idxHi], t));
        }
        if (grass)
        {
            var band = GrassBand();
            if (band != null && band.Lo.Length == n)
            {
                lo = Mathf.Min(lo, Mathf.Lerp(band.Lo[idxLo], band.Lo[idxHi], t));
                hi = Mathf.Max(hi, Mathf.Lerp(band.Hi[idxLo], band.Hi[idxHi], t));
            }
        }
        if (allowRacingLanes && TryRacingLaneLateralAt(-1, distance, out float laneIn) && TryRacingLaneLateralAt(1, distance, out float laneOut))
        {
            lo = Mathf.Min(lo, Mathf.Min(laneIn, laneOut));
            hi = Mathf.Max(hi, Mathf.Max(laneIn, laneOut));
        }
    }

    // The grass / infield beside the road a car may use to get round a wreck (allowGrass), per main sample: worked out
    // from the scenery the first time anybody needs it, then shared by every car on the track.
    GrassEscapeBand _grassBand;
    GrassEscapeBand GrassBand()
    {
        if (_grassBand != null && _grassBand.Matches(track, _mainSamples, grassEscapeMetres)) return _grassBand;
        _grassBand = GrassEscapeBand.For(track, _mainSamples, grassEscapeMetres);
        return _grassBand;
    }

    // Across the road (m, laterals from the centreline) where this car's body really is: its four corners, from the
    // transform, against the road at its centre. A car spun or sideways in a wreck covers far more of the road than
    // a car-width round LateralOnTrack (the path point, 2.4 m up its nose) - going round one by that missed.
    public bool BodyLateralExtent(float halfLength, float halfWidth, out float lo, out float hi)
    {
        lo = hi = LateralOnTrack;
        if (_onPit || track == null || _mainSamples == null || _mainSamples.Count < 2) return false;
        var s = track.SampleAt(CentreDistanceOnTrack, _mainSamples);
        var tf = track.transform;
        Vector2 centre = tf.InverseTransformPoint(transform.position);
        float facingDeg = transform.eulerAngles.z - angleOffsetDeg + (spriteFacesUp ? 90f : 0f);
        Vector2 fwdWorld = new Vector2(Mathf.Cos(facingDeg * Mathf.Deg2Rad), Mathf.Sin(facingDeg * Mathf.Deg2Rad));
        Vector2 fwd = ((Vector2)tf.InverseTransformDirection(new Vector3(fwdWorld.x, fwdWorld.y, 0f))).normalized;
        Vector2 side = new Vector2(-fwd.y, fwd.x);
        Vector2 right = new Vector2(s.tangent.y, -s.tangent.x);
        lo = float.MaxValue;
        hi = float.MinValue;
        for (int a = -1; a <= 1; a += 2)
        for (int b = -1; b <= 1; b += 2)
        {
            float lat = Vector2.Dot(centre + fwd * (a * halfLength) + side * (b * halfWidth) - s.position, right);
            lo = Mathf.Min(lo, lat);
            hi = Mathf.Max(hi, lat);
        }
        return true;
    }

    // Where the road's own edge is (m from the centreline, no RoadEdgeMargin) - so a car can tell it is out on the
    // grass, not merely wide of the bounds the AI keeps to.
    public bool GetRoadEdges(out float lo, out float hi)
    {
        lo = float.NegativeInfinity;
        hi = float.PositiveInfinity;
        if (_onPit || track == null || _mainSamples == null || _mainSamples.Count < 2) return false;
        float w = track.SampleAt(_distance, _mainSamples).width;
        if (w <= 0f) return false;
        lo = -0.5f * w;
        hi = 0.5f * w;
        return true;
    }

    // This car's racing line (m lateral, + right of travel) at `distance` along the lap: no tactical offset, no smoothing.
    public float RacingLineLateralAt(float distance) => LateralAt(distance);

    // Where across the road this car would be at `distance`, as things stand: its line there, as far off it as it is now,
    // on the road and clear of the cars alongside.
    public float PlannedLateralAt(float distance)
    {
        if (_mainLength > 0f) distance = Mathf.Repeat(distance, _mainLength);
        float lat = LateralAt(distance) + lateralOffset + TacticalLateral;
        if (_leftBoundProfile != null && _rightBoundProfile != null)
        {
            BoundsAt(distance, out float lo, out float hi);
            lat = Mathf.Clamp(lat, lo, hi);
        }
        return Mathf.Clamp(lat, roadWallLo, roadWallHi);
    }

    float LateralAt(float distance)
    {
        if (_lateralProfile == null || _lateralProfile.Length == 0 || _mainSamples == null) return 0f;
        if (_mainLength > 0f) distance = ((distance % _mainLength) + _mainLength) % _mainLength;
        int n = _lateralProfile.Length;
        int lo = SampleIndexAtOrBefore(distance, n);
        int hi = (lo + 1) % n;
        float dLo = _mainSamples[lo].distance;
        float dHi = _mainSamples[hi].distance;
        if (hi <= lo) dHi += _mainLength;
        float denom = dHi - dLo;
        float t = denom > 0f ? Mathf.Clamp01((distance - dLo) / denom) : 0f;
        return Mathf.Lerp(_lateralProfile[lo], _lateralProfile[hi], t);
    }

    // Lateral room (m) from the car's current line to each track edge. +lateral is right of travel, so
    // rightRoom is space to move right, leftRoom space to move left. Lets the AI pick the roomier passing side.
    public bool GetLateralRoom(out float leftRoom, out float rightRoom)
    {
        leftRoom = rightRoom = 0f;
        if (_leftBoundProfile == null || _rightBoundProfile == null || !_hasPrevLateral) return false;
        BoundsAt(_distance, out float lo, out float hi);
        float cur = _prevLateral;
        rightRoom = Mathf.Max(0f, hi - cur);
        leftRoom = Mathf.Max(0f, cur - lo);
        return true;
    }

    // Curvature (1/m) of the driven line `aheadMetres` up the road from the brain's point, and which side of travel
    // the inside of the bend is on (-1 left, +1 right, 0 straight). 0 on the pit lane or with no profile.
    public float LineCurvatureAhead(float aheadMetres, out float insideSide)
    {
        insideSide = 0f;
        if (_onPit || _curvatureProfile == null || _insideSideProfile == null || _mainSamples == null || _mainLength <= 0f)
            return 0f;
        int n = Mathf.Min(_curvatureProfile.Length, _insideSideProfile.Length);
        if (n == 0) return 0f;
        float d = ((_distance + aheadMetres) % _mainLength + _mainLength) % _mainLength;
        int i = SampleIndexAtOrBefore(d, n);
        insideSide = _insideSideProfile[i];
        return _curvatureProfile[i];
    }

    // Smallest turn radius (m) on the path within scanDistance ahead, including the current position.
    // float.MaxValue when the road ahead is straight. The AI input driver uses this to shorten its steering
    // lookahead on tight corners (aim short = turn in hard), keep it long on gradual ones (smooth), and to
    // cap its commanded speed to the live grip limit. Prefers the DRIVEN-line curvature profile (the radius
    // the car actually has to negotiate); falls back to raw segment radii when no profile exists.
    public float CurvatureRadiusAhead(float scanDistance)
    {
        if (!_onPit && _curvatureProfile != null && _mainSamples != null && _mainLength > 0f)
        {
            int n = _curvatureProfile.Length;
            float start = DistanceOnTrack;
            // Samples are distance-ordered: find the first at/after the car, then walk only the scan window.
            float wrapped = ((start % _mainLength) + _mainLength) % _mainLength;
            int i0 = SampleIndexAtOrBefore(wrapped, n);
            float maxK = 0f;
            for (int k = 0; k < n; k++)
            {
                int i = (i0 + k) % n;
                float ahead = _mainSamples[i].distance - start;
                if (ahead < 0f) ahead += _mainLength;
                if (k > 0 && ahead > scanDistance) break;
                if (_curvatureProfile[i] > maxK) maxK = _curvatureProfile[i];
            }
            return maxK > 1e-4f ? 1f / maxK : float.MaxValue;
        }

        if (track == null || track.track == null || track.track.segments == null) return float.MaxValue;
        if (_segmentStartDistance == null || _mainLength <= 0f) return float.MaxValue;

        var segs = track.track.segments;
        float d = DistanceOnTrack;
        int curIdx = SegmentIndexAt(d);
        float minR = float.MaxValue;
        for (int k = 0; k < segs.Length; k++)
        {
            int idx = (curIdx + k) % segs.Length;
            if (k > 0)
            {
                float gap = _segmentStartDistance[idx] - d;
                if (gap < 0f) gap += _mainLength;
                if (gap > scanDistance) break;
            }
            var s = segs[idx];
            if (s.type == TrackInfoV2.SegmentType.Turn && Mathf.Abs(s.angle) > 0.5f)
            {
                float r = s.length / Mathf.Max(Mathf.Abs(s.angle) * Mathf.Deg2Rad, 1e-4f);
                if (r < minR) minR = r;
            }
        }
        return minR;
    }
}
