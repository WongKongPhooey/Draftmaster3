using UnityEngine;

// Pit road: holds, boxes, the run-in, the speed plan down it, and where it meets the track.
public partial class SplineDriver
{
    public bool HeldOnPitRoad => pitStopHold;
    // Stopped on pit road, by the system that has the car there (Docs/AI-Cleanup.md), until it is released.
    public void HoldOnPitRoad() => pitStopHold = true;
    // Released to drive on. The stop line goes with the hold: left down, it would stop the car again on its next step.
    public void ReleaseOnPitRoad()
    {
        pitStopHold = false;
        pitParkDistance = -1f;
    }
    // ...and unparked, for a car that may have been parked there for good.
    public void Unpark()
    {
        parkedHold = false;
        ReleaseOnPitRoad();
    }

    // A sideways move on pit road planned over distance (PitStopController's S-curve into its box, Draftmaster.Sim.
    // PitBoxPath): from `from` to `to` m across, starting `startD` m down the lane, `length` m long. lateralOffset still
    // carries where the move is NOW; this lets the point a dynamic car steers at (PathPointAhead) sit where the move will
    // be at that point down the lane. Aimed at the car's current lateral slid ahead, the car turned for its box only once
    // the move was mostly behind it, and at a crawl it stopped metres short of the box strip.
    bool _pitLatPath;
    float _pitLatFrom, _pitLatTo, _pitLatStart, _pitLatLength;
    public void SetPitLateralPath(float from, float to, float startD, float length)
    {
        _pitLatPath = true;
        _pitSpinOut = false;
        _pitLatFrom = from; _pitLatTo = to; _pitLatStart = startD; _pitLatLength = Mathf.Max(0.01f, length);
    }
    public void ClearPitLateralPath() => _pitLatPath = _pitSpinOut = false;

    // Out of the box the other way (PitStopController, Draftmaster.Sim.PitSpinOut): turned to `outDeg` from pit road where
    // it stands, out at that, and round onto `to` m across. No curve to follow: the car steers for it from where it is,
    // `aimM` m down the lane or `aimSeconds` of its own speed, whichever is further.
    bool _pitSpinOut;
    float _pitSpinDeg, _pitSpinAimM, _pitSpinAimSeconds;
    public void SetPitSpinOut(float from, float to, float outDeg, float aimM, float aimSeconds)
    {
        SetPitLateralPath(from, to, 0f, 1f);
        _pitSpinOut = true;
        _pitSpinDeg = outDeg;
        _pitSpinAimM = aimM;
        _pitSpinAimSeconds = aimSeconds;
    }
    // What a car making a sideways move on pit road steers at, from where it is itself: `aimM` m down the move.
    public Vector2 PitAimPoint(float carDistance, float carLateral, float aimM)
    {
        if (!_pitSpinOut || track == null || _pitSamples == null || _pitSamples.Count < 2) return PitPathPoint(carDistance + aimM);
        var sp = track.SamplePitAt(Mathf.Clamp(carDistance, 0f, _pitLength), _pitSamples);
        Vector2 rp = new Vector2(sp.tangent.y, -sp.tangent.x);
        float across = _pitLatTo - carLateral;
        float aim = Draftmaster.Sim.PitSpinOut.AimM(_pitSpinAimM, _pitSpinAimSeconds, externalActualSpeedMps);
        float rad = Draftmaster.Sim.PitSpinOut.HeadingDeg(Mathf.Abs(across), _pitSpinDeg, aim) * Mathf.Deg2Rad;
        return sp.position + rp * carLateral
             + (sp.tangent * Mathf.Cos(rad) + rp * (Mathf.Sin(rad) * Mathf.Sign(across))) * aim;
    }
    // Making that move now (SplineInputDriver gives the car full steering for it at a crawl).
    public bool PitLateralPathActive => _pitLatPath && _onPit;
    // The point `pitDistance` m down pit road on that move (track-local) - what a dynamic car turning into its box steers
    // at, measured from where the car itself is (SplineInputDriver). PathPointAhead measures from the brain's point,
    // which runs PathPointAheadOfCentre and more in front of the car: aimed that far ahead at a crawl, the car was still
    // closing on its line when it stopped, most of a metre out of its box.
    public Vector2 PitPathPoint(float pitDistance)
    {
        if (track == null || _pitSamples == null || _pitSamples.Count < 2) return CommandedLocalPos;
        float dp = Mathf.Clamp(pitDistance, 0f, _pitLength);
        var sp = track.SamplePitAt(dp, _pitSamples);
        Vector2 rp = new Vector2(sp.tangent.y, -sp.tangent.x);
        return sp.position + rp * (PitLateralAt(pitDistance) + PitExitEaseAt(dp) + tacticalLateralOffset + MergeBiasAt(dp));
    }
    float PitLateralAt(float pitDistance) => _pitLatPath
        ? Draftmaster.Sim.PitBoxPath.Lateral(_pitLatFrom, _pitLatTo, pitDistance - _pitLatStart, _pitLatLength)
        : lateralOffset;

    // True whenever the car is being held stationary — either the pre-grid freeze or an explicit park
    // (practice cars in their box). SplineInputDriver keeps re-seeding the dynamic model while this holds,
    // otherwise the model integrates freely against a zero speed command and the car creeps out of its box.
    public bool IsHeldStill => parkedHold || (freezeUntilFormation && RaceStart.Current == RaceStart.Phase.PreGrid);

    // Ask through PitRoad, which says what this does and does not tell you.
    public bool IsOnPit => _onPit;
    public float PitProgress01 => (_onPit && _pitLength > 0f) ? Mathf.Clamp01(_distance / _pitLength) : 0f;
    public float PitLength => _pitLength;

    // Called every tick by a controller that has called this car in, until it is on the lane. The car brakes so it
    // reaches the entry node at the pit limit (the cap only bites once the node is inside its braking distance),
    // and over the last `lateralLeadM` eases across toward the side the lane peels off to. Without it the car ran the racing line flat out off
    // the last corner, committed 25 m from the node, and then had to shed 130 mph and dive across the track on
    // the lane itself — they were barely making the entry.
    public void ApproachPitEntry(float decelMps2, float lateralLeadM)
    {
        _pitApproachCalledAt = Time.time;
        if (_onPit || track == null || track.track == null || _mainLength <= 0f) { ClearPitApproach(); return; }

        float gap = track.track.PitEntryDistanceOnLap - DistanceOnTrack;
        if (gap < 0f) gap += _mainLength;
        // Down on the apron and past the node, still running to where pit road comes down to meet it.
        if (gap > _mainLength * 0.5f && _apronEntryActive && ApronGapToPitJoin() > -5f) gap = 0f;
        if (gap > _mainLength * 0.5f) { ClearPitApproach(); return; }
        // Waved off this time by: race speed past the entry, round again (ApproachOnApron).
        if (_apronWaveOff) { _pitApproachCapMph = float.MaxValue; usePitLane = false; return; }

        // v² = v_pit² + 2·a·d: the fastest the car can be going here and still make the node at the speed pit road's
        // plan allows there - the limit itself only from the pit speed line, further down the lane.
        float pitMps = (track.track.pitSpeedLimit > 0f ? track.track.pitSpeedLimit : 50f) * MphToMps;
        pitMps = Mathf.Max(pitMps, PitSpeedPlanAt(0f) * MphToMps);
        decelMps2 = Mathf.Min(decelMps2, pitEntryDecelMps2);   // one braking rate from here to the speed line
        float capMps = Mathf.Sqrt(pitMps * pitMps + 2f * Mathf.Max(0.5f, decelMps2) * gap);
        _pitApproachCapMph = capMps / MphToMps;

        // An oval of a mile or more: get down onto the apron first, then slow there (OvalPitApron).
        if (ApronPitRoad) { ApproachOnApron(gap, pitMps, decelMps2); return; }

        // A track that holds the run-in on the inside line from further back (pitApproachHoldMetres): fully on it
        // from there to the node, and slowed for the path that is.
        float hold = Mathf.Max(0f, track.track.pitApproachHoldMetres);
        if (hold > 0f)
        {
            if (_pitSide == 0f) _pitSide = MeasurePitSide();
            _pitRunInHold = hold;   // the aim point (PathPointAhead) reads the run-in from here on
            if (gap > hold + PitApproachRampMetres) { _pitApproachBlend = 0f; return; }
            _pitApproachLateral = PitInsideLateral(track.SampleAt(DistanceOnTrack, _mainSamples).width);
            _pitApproachBlend = PitApproachBlendAt(gap, hold);
            _pitApproachCapMph = Mathf.Min(_pitApproachCapMph, PitApproachPathCapMph(gap, hold, decelMps2));
            return;
        }

        if (gap > lateralLeadM) { _pitApproachBlend = 0f; return; }
        if (_pitSide == 0f) _pitSide = MeasurePitSide();
        // Half-way to the pit-side edge (the bounds clamp keeps it on the tarmac): enough to be on the lane's
        // side of the track at the node, not so far that the car overshoots a lane that starts mid-track.
        var at = track.SampleAt(DistanceOnTrack, _mainSamples);
        _pitApproachLateral = _pitSide * at.width * 0.3f;
        float t = 1f - gap / Mathf.Max(1f, lateralLeadM);
        _pitApproachBlend = t * t * (3f - 2f * t);
    }

    const float PitApproachRampMetres = 100f;   // m a held run-in eases onto the inside line over
    float _pitRunInHold;                        // pitApproachHoldMetres while a held run-in is under way, else 0

    // Where a held run-in puts the car at main-spline `distance` (lateral) and how far onto it (0..1): false where it
    // does not reach. What the dynamic car steers at (PathPointAhead) - the aim used to follow the racing line whatever
    // the run-in said, so the brain went to the inside and the car itself came out of Watkins Glen's last corner by
    // the far edge and cut back across the grass to pit road (2026-12-10).
    bool PitRunInAt(float distance, float roadWidth, out float lateral, out float blend)
    {
        lateral = blend = 0f;
        if (_onPit || !(_pitRunInHold > 0f) || track == null || track.track == null || _mainLength <= 0f) return false;
        float gap = track.track.PitEntryDistanceOnLap - distance;
        gap = ((gap % _mainLength) + _mainLength) % _mainLength;
        if (gap > 0.5f * _mainLength) gap -= _mainLength;          // past the node: negative
        if (gap < -PitRunInPastNodeMetres || gap > _pitRunInHold + PitApproachRampMetres) return false;
        lateral = PitInsideLateral(roadWidth);
        blend = PitApproachBlendAt(Mathf.Max(0f, gap), _pitRunInHold);
        return true;
    }

    const float PitRunInPastNodeMetres = 40f;   // m past the entry node an aim point still holds the run-in's line

    // The pit side's inside line: as near that edge as the AI's bounds allow.
    float PitInsideLateral(float roadWidth) => _pitSide * Mathf.Max(0f, roadWidth * 0.5f - RoadEdgeMargin);

    // How far (0..1) a held run-in is onto the inside line, `gap` m before the entry node.
    static float PitApproachBlendAt(float gap, float hold)
    {
        if (gap <= hold) return 1f;
        float t = Mathf.Clamp01(1f - (gap - hold) / PitApproachRampMetres);
        return t * t * (3f - 2f * t);
    }

    // The fastest (mph) the car can be going now and still take the held run-in's path to the node: each bend of that
    // path at the sideways grip the car's own speed plan takes the racing line's bends at, plus the braking there. The
    // plan does not know the path - the inside of Watkins Glen's last corner is ~63 m against the line's ~100 m - and
    // the car ran wide off it. Grip from the plan, not the corner-speed formula: at the same corner that said 81 mph,
    // the plan's own pace through the line said ~70, and a car held to 81 ran 3-5 m wide of the inside (2026-12-10).
    float PitApproachPathCapMph(float gap, float hold, float decelMps2)
    {
        const float step = 4f;
        float here = DistanceOnTrack;
        float decel = Mathf.Max(0.5f, decelMps2);
        float pace = Mathf.Max(0.1f, paceMultiplier) / Mathf.Max(0.1f, _profilePace);
        Vector2 PathPoint(float ahead)
        {
            var s = track.SampleAt(here + ahead, _mainSamples);
            float lat = Mathf.Lerp(LateralAt(here + ahead), PitInsideLateral(s.width), PitApproachBlendAt(gap - ahead, hold));
            return s.position + new Vector2(s.tangent.y, -s.tangent.x) * lat;
        }

        // The plan's sideways grip: the least v^2 / r it asks for through the bends of the racing line on the way.
        float aLat = float.MaxValue;
        for (float a = 0f; a <= gap; a += step)
        {
            float lineKappa = SampleAlongLine(_curvatureProfile, here + a, 0f);
            if (lineKappa < 0.005f) continue;   // r > 200 m: not the corner
            float v = ProfileAt(here + a) * pace * MphToMps;
            aLat = Mathf.Min(aLat, v * v * lineKappa);
        }

        float best = float.MaxValue;
        Vector2 p0 = PathPoint(0f), p1 = PathPoint(step);
        for (float a = step; a + step <= gap; a += step)
        {
            Vector2 p2 = PathPoint(a + step);
            float kappa = MengerCurvature(p0, p1, p2);
            p0 = p1;
            p1 = p2;
            if (kappa < 0.002f) continue;   // r > 500 m: no bend to speak of
            float vMps = aLat < float.MaxValue
                ? Mathf.Sqrt(aLat / kappa)
                : ComputeTargetSpeedForCurvature(kappa, SegmentIndexAt(here + a)) * MphToMps;
            float allowed = Mathf.Sqrt(vMps * vMps + 2f * decel * a) / MphToMps;
            if (allowed < best) best = allowed;
        }
        return best;
    }

    // Hold the run-in to pit road down further, for this tick (ApproachPitEntry sets it afresh every tick): to `mph`,
    // when that is slower. Nothing while no run-in is under way, or once it has been waved off. Nor, racing on an apron
    // oval, for a car still up in the lanes: slowed there it is run into by the pack, and is never fast enough again to
    // count as too late and be waved off (ten cars called in together checked up all three lanes in turn 3 at Texas,
    // soak 2026-12-22).
    public void CapPitApproach(float mph)
    {
        if (_onPit || _apronWaveOff || _pitApproachCapMph >= float.MaxValue) return;
        if (RaceStart.IsGreen && ApronPitRoad && !DownOnApron) return;
        if (mph < _pitApproachCapMph) _pitApproachCapMph = Mathf.Max(0f, mph);
    }

    public void ClearPitApproach()
    {
        _pitApproachCapMph = float.MaxValue;
        _pitApproachBlend = 0f;
        _pitRunInHold = 0f;
        _apronEntryActive = false;
        _apronWaveOff = false;
    }

    // ---- Pit exit at speed, on level ground ---------------------------------------------------------------
    // Past the pit exit line a car leaving is free to go - on an oval that means round the first turn or two
    // BELOW the apron as hard as it can, and back on at the back straight. Down there the ground is level
    // (PlayerVehicleController only banks a car on the main road), so it carries far less speed than the
    // banked racing surface beside it. Pit road is planned off its own bends at flat-ground grip, and a car
    // running the apron on the main spline is capped to the same flat grip on the apron's tighter radius.

    float[] _pitSpeedProfile;   // mph per pit sample: pit limit between the speed and exit lines, flat-ground grip outside them

    // The speed plan along pit road, built from the drawn lane: each bend's level-ground corner speed down to the pit
    // speed line (TrackBuilder.PitSpeedLineDistance), the pit limit from there to the exit line, then each bend's
    // level-ground corner speed again, joined up by the car's acceleration and braking - so a car is down to the limit
    // by the speed line, not braking for it in the turn where the lane leaves the track.
    void BuildPitSpeedProfile()
    {
        _pitSpeedProfile = null;
        if (_pitSamples == null || _pitSamples.Count < 3 || track == null || track.track == null || _pitLength <= 0f) return;

        int n = _pitSamples.Count;
        float limitMph = track.track.pitSpeedLimit > 0 ? track.track.pitSpeedLimit : 50f;
        float exitLine = track.track.PitExitLineDistance;
        float speedLine = track.PitSpeedLineDistance;
        float topMph = TopMph;

        var pts = new Vector2[n];
        for (int i = 0; i < n; i++) pts[i] = _pitSamples[i].position;
        var kappa = new float[n];
        for (int i = 0; i < n; i++)
        {
            int prev = StepDistinctOpen(pts, i, -1, 0.5f);
            int next = StepDistinctOpen(pts, i, +1, 0.5f);
            kappa[i] = prev == i || next == i ? 0f : MengerCurvature(pts[prev], pts[i], pts[next]);
        }
        var tmp = new float[n];
        for (int p = 0; p < 2; p++)
        {
            for (int i = 0; i < n; i++)
                tmp[i] = (kappa[Mathf.Max(0, i - 1)] + kappa[i] + kappa[Mathf.Min(n - 1, i + 1)]) / 3f;
            (tmp, kappa) = (kappa, tmp);
        }

        var v = new float[n];
        for (int i = 0; i < n; i++)
        {
            // From the sample at or just before the speed line, so the plan is down to the limit right on the line,
            // not only by the next sample past it.
            bool pastSpeedLine = _pitSamples[i].distance >= speedLine || (i + 1 < n && _pitSamples[i + 1].distance > speedLine);
            if (pastSpeedLine && _pitSamples[i].distance < exitLine) { v[i] = limitMph; continue; }
            // segIdx -1: no banking and no segment cap - pit road and the apron are level.
            v[i] = kappa[i] > 1e-4f ? Mathf.Min(topMph, ComputeTargetSpeedForCurvature(kappa[i], -1)) : topMph;
        }
        for (int i = 1; i < n; i++)
        {
            float d = _pitSamples[i].distance - _pitSamples[i - 1].distance;
            if (d <= 0f) continue;
            float vPrev = v[i - 1] * MphToMps;
            float vMax = Mathf.Sqrt(vPrev * vPrev + 2f * SampleAccel(v[i - 1]) * d) * MpsToMph;
            if (vMax < v[i]) v[i] = vMax;
        }
        for (int i = n - 2; i >= 0; i--)
        {
            float d = _pitSamples[i + 1].distance - _pitSamples[i].distance;
            if (d <= 0f) continue;
            float vNext = v[i + 1] * MphToMps;
            // Into the speed line, at the gentle pit-entry rate the approach on the track uses too.
            float decel = _pitSamples[i].distance < speedLine ? Mathf.Min(SampleDecel(v[i]), pitEntryDecelMps2) : SampleDecel(v[i]);
            float vMax = Mathf.Sqrt(vNext * vNext + 2f * decel * d) * MpsToMph;
            if (vMax < v[i]) v[i] = vMax;
        }
        _pitSpeedProfile = v;
    }

    // StepDistinct for an open lane (pit road doesn't loop).
    static int StepDistinctOpen(Vector2[] pts, int from, int dir, float minDist)
    {
        int idx = from;
        for (int k = 0; k < 8; k++)
        {
            int cand = idx + dir;
            if (cand < 0 || cand >= pts.Length) return idx;
            idx = cand;
            if (Vector2.Distance(pts[from], pts[idx]) >= minDist) return idx;
        }
        return idx;
    }

    // The pit-road speed plan (mph) at a distance down the lane; the pit limit when there is no plan.
    public float PitSpeedPlanAt(float pitDistance)
    {
        float limitMph = track != null && track.track != null && track.track.pitSpeedLimit > 0 ? track.track.pitSpeedLimit : 50f;
        var v = _pitSpeedProfile;
        if (v == null || _pitSamples == null || v.Length != _pitSamples.Count) return limitMph;
        int lo = 0, hi = v.Length - 1;
        if (pitDistance <= _pitSamples[0].distance) return v[0];
        if (pitDistance >= _pitSamples[hi].distance) return v[hi];
        while (hi - lo > 1)
        {
            int mid = (lo + hi) >> 1;
            if (_pitSamples[mid].distance <= pitDistance) lo = mid; else hi = mid;
        }
        float span = _pitSamples[hi].distance - _pitSamples[lo].distance;
        float t = span > 0f ? (pitDistance - _pitSamples[lo].distance) / span : 0f;
        return Mathf.Lerp(v[lo], v[hi], t);
    }

    // Which side of the main centreline the pit lane is on, 30 m down it. Same right-hand convention as Place.
    float MeasurePitSide()
    {
        if (_pitSamples == null || _pitSamples.Count < 2 || _mainSamples == null) return 0f;
        const float probe = 30f;
        var pit = track.SamplePitAt(Mathf.Min(probe, _pitLength), _pitSamples);
        var main = track.SampleAt(track.track.PitEntryDistanceOnLap + probe, _mainSamples);
        Vector2 right = new Vector2(main.tangent.y, -main.tangent.x);
        float side = Vector2.Dot(pit.position - main.position, right);
        return Mathf.Abs(side) < 0.1f ? 0f : Mathf.Sign(side);
    }

    float _pitExitMainPath = -1f;
    float _pitExitMainLateral;

    // Where the pit lane hands a car back to the main spline: the main-spline path-point distance and the lateral
    // (main frame) it arrives at. Computed once per build.
    public bool TryGetPitExit(out float mainPathDistance, out float mainLateral, out float pitPathDistance)
    {
        mainPathDistance = mainLateral = pitPathDistance = 0f;
        if (track == null || _pitSamples == null || _pitSamples.Count < 2 || _mainSamples == null
            || _mainSamples.Count < 2 || _pitLength <= 0f)
            return false;
        pitPathDistance = _pitLength * pitExitThreshold;
        if (_pitExitMainPath < 0f)
        {
            var ps = track.SamplePitAt(pitPathDistance, _pitSamples);
            Vector3 world = track.transform.TransformPoint(new Vector3(ps.position.x, ps.position.y, 0f));
            _pitExitMainPath = track.NearestCenterlineDistance(world);
            var ms = track.SampleAt(_pitExitMainPath, _mainSamples);
            Vector2 right = new Vector2(ms.tangent.y, -ms.tangent.x);
            _pitExitMainLateral = Vector2.Dot(ps.position - ms.position, right);
        }
        mainPathDistance = _pitExitMainPath;
        mainLateral = _pitExitMainLateral;
        return true;
    }

    // The pit-lane centreline `distance` m down the lane (track-local).
    public Vector2 PitPointLocal(float distance) => track.SamplePitAt(distance, _pitSamples).position;

    // A world position (a free-driven car) projected onto the pit lane: centre distance along it and lateral off it.
    // Any position has an answer, wherever it is: whether the car is on pit road is PitRoad's to say.
    public bool ProjectOntoPit(Vector3 worldPos, out float distance, out float lateral)
        => ProjectOntoPit(worldPos, out distance, out lateral, out _);

    // ...and the pit lane's direction there (track-local, unit).
    public bool ProjectOntoPit(Vector3 worldPos, out float distance, out float lateral, out Vector2 tangent)
    {
        distance = lateral = 0f;
        tangent = Vector2.right;
        if (track == null || _pitSamples == null || _pitSamples.Count < 2) return false;
        distance = track.NearestPitDistance(worldPos);
        var s = track.SamplePitAt(distance, _pitSamples);
        Vector2 local = track.transform.InverseTransformPoint(worldPos);
        lateral = Vector2.Dot(local - s.position, new Vector2(s.tangent.y, -s.tangent.x));
        tangent = s.tangent;
        return true;
    }

    // The run-in to pit road, set each tick by whoever has called the car in (ApproachPitEntry) and cleared once
    // it is on the lane. Kept apart from the speed limits / tacticalLateralOffset because the racing brain rewrites
    // both every tick until the car is on the lane — which is exactly the stretch this has to cover.
    float _pitApproachCapMph = float.MaxValue;
    float _pitApproachCalledAt = float.NegativeInfinity;

    // A run-in nobody is driving any more: ApproachPitEntry sets the cap afresh every tick, so one left set with no call
    // for a while belongs to a controller that stopped calling without clearing it. Texas 2026-12-21: AI_Riggs_36 ran a
    // whole green lap at 72 mph (the pit entry speed) after a caution stop, the field stacking up behind it into a wreck.
    const float PitApproachStaleSeconds = 0.5f;
    void ExpireStalePitApproach()
    {
        if (_onPit) return;
        bool set = _pitApproachCapMph < float.MaxValue || _pitApproachBlend > 0f || _pitRunInHold > 0f || _apronEntryActive;
        if (set && Time.time - _pitApproachCalledAt > PitApproachStaleSeconds) ClearPitApproach();
    }
    // Slowing for pit road, still on the track.
    public bool SlowingForPit => _pitApproachCapMph < float.MaxValue;
    float _pitApproachBlend;
    float _pitApproachLateral;
    float _pitSide;   // +1 / -1: which side of the track the pit lane peels off to. 0 = not measured yet.

    float ComputePitBoxDistance(int idx)
    {
        float d = _pitLength - pitBoxExitGap - idx * pitBoxSpacing;
        return PitParkDistanceFor(d);
    }

    // Where the path point must stop for the car's BODY to sit centred on a box whose centre is `boxCentre` m down
    // the pit lane. Place() puts the centre PathPointAheadOfCentre behind the path point, so stopping the path
    // point on the box centre parked every AI car that far back in its box. PitLane.FitBoxes sets the ladder
    // back by the same amount, so this lands on the stop the fit was made for.
    public float PitParkDistanceFor(float boxCentre)
    {
        float stop = Mathf.Max(0f, boxCentre + PathPointAheadOfCentre);
        return _pitLength > 0f ? Mathf.Min(_pitLength, stop) : stop;
    }

    // Put the car straight into a box `boxCentre` m down the pit lane, `lateral` m off its centerline, stopped
    // and held there — a teleport, not a drive. The end of a race skipped to by the results screen (RaceDirector)
    // uses it for every car still out on its cool-down lap. Pinned at once rather than eased in (SettleIntoHold),
    // and the transform and body are written as well as the commanded pose, so a dynamic-AI car is re-seeded on
    // the spot by SplineInputDriver's held-still branch instead of being driven there from wherever it was.
    public void SnapToPitBox(float boxCentre, float lateral)
    {
        if (track == null) return;
        if (_mainSamples == null || _mainSamples.Count < 2 || _pitSamples == null) Rebuild();
        if (_pitSamples == null || _pitSamples.Count < 2 || _pitLength <= 0f) return;

        usePitLane = true;
        _onPit = true;
        _distance = PitParkDistanceFor(boxCentre);
        pitParkDistance = _distance;
        lateralOffset = lateral;
        LeaveTacticalOffset();
        _collisionLateral = _collisionLongitudinal = 0f;
        ClearMerge();
        _pitApproachBlend = 0f;
        _pitRunInHold = 0f;
        _apronEntryActive = false;
        _apronExitBlend = 0f;
        ClearPitExitHold();
        _hasPrevLateral = false;
        // The racing-line low-pass still holds the line's lateral from wherever the car was on the track; Place()
        // would add it on top of the box lateral (it only decays on pit road, a step at a time). A car retired into
        // its box from the front stretch parked 2-4 m out towards pit road, half its width in the lane, and the
        // cars driving past to their own boxes hit it (Josh, 2026-11-29). Reseed it from pit road's raw zero.
        _hasLineSmoothed = false;
        _lineLatSmoothed = 0f;
        speed = 0f;
        _currentMph = 0f;
        HoldOnPitRoad();
        parkedHold = true;
        _wasHeld = true;          // already held: SettleIntoHold must not ease it in from the old pose
        _settling = false;
        _droveSinceHold = false;

        Place();
        Vector3 wp = track.transform.TransformPoint(new Vector3(CommandedLocalPos.x, CommandedLocalPos.y, 0f));
        transform.position = new Vector3(wp.x, wp.y, transform.position.z);
        transform.rotation = Quaternion.Euler(0, 0, (spriteFacesUp ? CommandedHeadingDeg - 90f : CommandedHeadingDeg) + angleOffsetDeg);
        var body = GetComponent<Rigidbody2D>();
        if (body != null)
        {
            body.linearVelocity = Vector2.zero;
            body.angularVelocity = 0f;
            body.position = transform.position;
            body.rotation = transform.eulerAngles.z;
        }
        RacePositionTracker.NoteTeleport(transform);
    }

    // Hold a car that has driven into its box and stopped there, parked for good, with the box itself as the hold's
    // target: the body centred `boxCentre` m down pit road, `lateral` m across, square to the lane. Unlike
    // SnapToPitBox nothing is teleported - SettleIntoHold eases the car onto the spot from wherever it pulled up.
    // A dynamic car's brain stops CarLag metres past the box (PitStopController moves the stop line on so the car
    // itself stops on the box); left there, the hold eased every car parked after the race 2-3 m forward out of its
    // box towards the next one (Josh, 2026-11-29).
    public void HoldInPitBox(float boxCentre, float lateral)
    {
        if (!_onPit || _pitLength <= 0f) return;
        _distance = PitParkDistanceFor(boxCentre);
        pitParkDistance = _distance;
        lateralOffset = lateral;
        LeaveTacticalOffset();
        _collisionLateral = _collisionLongitudinal = 0f;
        _pitLatPath = false;
        _hasPrevLateral = false;   // square to the lane: no turn-in yaw read off the step to the box's lateral
        speed = 0f;
        _currentMph = 0f;
        HoldOnPitRoad();
        parkedHold = true;
        // A dynamic car is re-seeded at the commanded pose from the first held step (SplineInputDriver), which may
        // come before this driver's own next step lays the settle down. Left at the brain's last point - CarLag
        // ahead of the car - that seed jumped the car forward 2-3 m into the gap before the next box. Command the
        // pose the car is actually in until the settle takes over from it.
        if (externalMotionController && track != null)
        {
            CommandedLocalPos = track.transform.InverseTransformPoint(transform.position);
            CommandedHeadingDeg = transform.eulerAngles.z - angleOffsetDeg + (spriteFacesUp ? 90f : 0f);
            CommandedSpeedMps = 0f;
        }
    }

    // World position of the pit-lane centreline `pitDistance` m down the lane, without moving the car: where a box
    // is, for asking whether a camera can see it before a car is put there (AIRetirement's practice tow).
    public Vector3 PitPointWorld(float pitDistance)
    {
        if (track == null || _pitSamples == null || _pitSamples.Count < 2) return transform.position;
        Vector2 p = track.SamplePitAt(pitDistance, _pitSamples).position;
        Vector3 wp = track.transform.TransformPoint(new Vector3(p.x, p.y, 0f));
        return new Vector3(wp.x, wp.y, transform.position.z);
    }
}
