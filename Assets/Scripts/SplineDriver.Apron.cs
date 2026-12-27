using UnityEngine;

// An oval's apron: the way into and out of pit road along it.
public partial class SplineDriver
{
    // Called in on an apron oval but never got down to the apron before the braking for pit road had to start (the
    // lanes below were full the whole way): it stays at race speed past the entry and comes round again, rather
    // than slowing in the groove with the pack behind it. Cleared once the entry is behind it.
    bool _apronWaveOff;
    public bool PitEntryWavedOff => _apronWaveOff;

    // ---------------------------------------------------------------- oval pit apron
    //
    // On an oval of a mile or more (OvalPitApron.Applies) pit road is reached along the apron. Coming in, the car
    // drops below the racing surface BEFORE it starts braking, so it never slows in the groove with the field
    // behind it at full speed. Going out, it leaves pit road where the lane comes up level with the apron and
    // runs the apron through the next turns, coming back up onto the racing surface only on the back straight,
    // and only when nothing is coming. Pit road at Daytona rejoined the main spline on its centreline 220 m
    // short of turn 1 - every car leaving the pits popped out in the middle of the pack.

    int _apronApplies = -1;          // -1 not resolved yet; 0 no; 1 this track uses the apron for pit road
    bool _apronGeometryReady;
    float _apronInsideSide;          // +1 / -1: which side of the track the infield (and the apron) is on
    // +1 / -1: which side of the track (lateral sign) the infield is on - the way the lap turns.
    public float InfieldSide { get { EnsureApronGeometry(); return _apronInsideSide; } }
    bool _apronPaved;                // a paved apron below the racing surface (else the lane hugs the road edge)
    float _apronPitCutover = -1f;    // pit-lane distance a car leaving runs off onto the apron (-1 = no apron exit)
    float _apronBackStraight = -1f;  // main distance the back straight starts at, after the pit exit
    float _apronCutInPastNode = -1f; // main metres past the entry node where pit road meets the apron (-1 = at the node)
    bool _apronEntryActive;
    float _apronEntryLat;            // the commanded lateral on the drop to the apron, moved at apronDropRate
    float _apronEntryLine;           // the car's own line (lateral) on the last step of the drop
    float _apronExitBlend;           // 1 = on the apron after pit exit, eased to 0 to merge back up
    bool _apronExitMerging;
    float _apronExitToGo;            // metres still to run to the back straight
    float _apronExitWaited;          // metres run past the start of the back straight waiting for a gap

    // Down on the apron on the way out of the pits or in to them: paved, below the racing surface and outside the road's
    // bounds, but road all the same - not the grass a car goes onto round a wreck (AIRacingBehaviour).
    public bool OnApronRun => (_apronExitBlend > 0f || _apronEntryActive) && !_onPit;

    // True when this track sends pitting cars along the apron (an oval of a mile or more).
    public bool ApronPitRoad
    {
        get
        {
            if (_apronApplies < 0)
            {
                string id = track != null && track.track != null ? track.track.name.Replace("(Clone)", "").Trim() : null;
                _apronApplies = Draftmaster.Tracks.OvalPitApron.AppliesTo(id) ? 1 : 0;
            }
            return _apronApplies == 1;
        }
    }

    // The lateral a pitting car runs at on the apron, at a main-spline distance.
    float ApronLaneAt(float distance)
    {
        EnsureApronGeometry();
        var s = track.SampleAt(distance, _mainSamples);
        return Draftmaster.Tracks.OvalPitApron.LaneLateral(_apronInsideSide, s.width, _apronPaved, apronCarOffset, apronEdgeInset);
    }

    // Resolved on first use rather than in Rebuild: whether the apron is paved is read off the surface field,
    // which the track's environment builder may not have filled yet when the car is built.
    void EnsureApronGeometry()
    {
        if (_apronGeometryReady || track == null || _mainSamples == null || _mainSamples.Count < 2) return;
        _apronGeometryReady = true;

        // The infield side: whichever way the lap turns, weighted by how hard. An oval turns 360 degrees one way.
        float sum = 0f;
        if (_curvatureProfile != null && _insideSideProfile != null)
            for (int i = 0; i < _curvatureProfile.Length && i < _insideSideProfile.Length; i++)
                sum += _curvatureProfile[i] * _insideSideProfile[i];
        _apronInsideSide = sum > 0f ? 1f : -1f;

        // Paved apron: probe below the inside edge at a few points round the lap.
        int paved = 0, probes = 0;
        for (int k = 0; k < 8; k++)
        {
            var s = track.SampleAt(_mainLength * k / 8f, _mainSamples);
            Vector2 right = new Vector2(s.tangent.y, -s.tangent.x);
            Vector2 local = s.position + right * (_apronInsideSide * (s.width * 0.5f + apronCarOffset));
            Vector3 world = track.transform.TransformPoint(new Vector3(local.x, local.y, 0f));
            probes++;
            if (SurfaceField.TryGetSurface(world, out var surf) && surf == TrackEnvironment.SurfaceType.TarmacRunoff) paved++;
        }
        _apronPaved = probes > 0 && paved * 2 > probes;

        _apronPitCutover = -1f;
        _apronBackStraight = -1f;
        _apronCutInPastNode = -1f;
        if (_pitSamples == null || _pitSamples.Count < 2 || _pitLength <= 0f || track.track == null) return;

        // Pit entry off the apron: the first point where pit road has gone down level with the apron lane. A car
        // on the apron joins pit road there, where it already is, instead of at the entry node out on the
        // centreline. A lane that never gets down there (it runs along the racing surface) is joined at the node.
        float entry = track.track.PitEntryDistanceOnLap;
        for (float pd = 0f; pd <= _pitLength * 0.5f; pd += 2f)
        {
            if (!PitLaneAgainstMain(pd, out float md, out float lat, out float lane)) break;
            if (lat * _apronInsideSide >= Mathf.Abs(lane) - 0.5f)
            {
                float past = Draftmaster.Tracks.OvalPitApron.Ahead(entry, md, _mainLength);
                if (past < _mainLength * 0.25f) _apronCutInPastNode = past;
                break;
            }
        }

        // Pit exit onto the apron: past the pit exit line, where pit road climbing up out of the infield is close
        // enough below the apron lane to round out onto it over apronExitMergeM without crossing it - or, failing
        // that, where it has come up level with the lane. Leaving at the crossing itself, pit road is still
        // climbing (~15 degrees at Daytona), and a car carried on at that slope swung up onto the racing surface
        // before tucking back down under it. A lane that never comes up (it rejoins on the far side of the
        // track, or out in the run-off) keeps the plain exit at the end of the lane.
        float from = Mathf.Max(track.track.PitExitLineDistance, _pitLength * 0.5f);
        float to = _pitLength * pitExitThreshold;
        for (float pd = from; pd <= to; pd += 2f)
        {
            if (!PitLaneAgainstMain(pd, out float md, out float lat, out float lane)) break;
            bool level = lat * _apronInsideSide >= 0f && Mathf.Abs(lat) <= Mathf.Abs(lane) + 0.5f;
            bool roomToRoundOut = false;
            float below = (lat - lane) * _apronInsideSide;   // + = further into the infield than the lane
            if (lat * _apronInsideSide >= 0f && below > 0f
                && PitLaneAgainstMain(pd - 1f, out float md0, out float lat0, out _)
                && PitLaneAgainstMain(pd + 1f, out float md1, out float lat1, out _))
            {
                float run = Draftmaster.Tracks.OvalPitApron.Ahead(md0, md1, _mainLength);
                float rise = run > 0.01f ? -(lat1 - lat0) / run * _apronInsideSide : 0f;   // + = climbing towards the lane
                roomToRoundOut = rise > 1e-3f && MergeNoOvershootK * below / rise <= apronExitMergeM;
            }
            if (level || roomToRoundOut)
            {
                _apronPitCutover = pd;
                int n = _mainSamples.Count;
                var dist = new float[n];
                var heading = new float[n];
                for (int i = 0; i < n; i++)
                {
                    dist[i] = _mainSamples[i].distance;
                    heading[i] = Mathf.Atan2(_mainSamples[i].tangent.y, _mainSamples[i].tangent.x) * Mathf.Rad2Deg;
                }
                _apronBackStraight = Draftmaster.Tracks.OvalPitApron.BackStraightStart(dist, heading, _mainLength, md);
                if (_apronBackStraight < 0f) _apronPitCutover = -1f;
                return;
            }
        }
    }

    // The most a car down on the apron may carry here (mph), MaxValue when it is not down there. The bends ahead
    // are taken on the apron lane - inside the racing line, so a tighter radius - at level-ground grip, with the
    // braking from here to each. Only while the car really is off the banked road: that is where the physics
    // stops banking it (TrackBuilder.BankAt), and once it merges back up the race plan has it again.
    float ApronFlatCapMph()
    {
        if (!apronFlatGripCap || _onPit || !(_apronExitBlend > 0f || _apronEntryActive) || !ApronPitRoad) return float.MaxValue;
        EnsureApronGeometry();
        if (!_apronPaved || _curvatureProfile == null || _insideSideProfile == null || _mainSamples == null) return float.MaxValue;
        int n = _mainSamples.Count;
        if (n != _curvatureProfile.Length || n != _insideSideProfile.Length) return float.MaxValue;

        int i = SampleIndexAtOrBefore(_distance, n);
        if (Mathf.Abs(LateralOnTrack) <= _mainSamples[i].width * 0.5f + 0.5f) return float.MaxValue;   // on the banking

        float decel = SampleDecel(_currentMph) * 0.85f;
        if (decel <= 0.1f) return float.MaxValue;
        float scan = Mathf.Max(offLineScanMetres, (_currentMph * MphToMps) * (_currentMph * MphToMps) / (2f * decel));
        float here = _mainSamples[i].distance;
        float best = float.MaxValue;
        for (int k = 0; k < n; k++)
        {
            int j = (i + k) % n;
            float d = _mainSamples[j].distance - here;
            if (d < 0f) d += _mainLength;
            if (d > scan) break;
            float kappa = _curvatureProfile[j];
            if (kappa < 0.002f) continue;   // r > 500 m: no bend to speak of
            float lineLat = _lateralProfile != null && _lateralProfile.Length == n ? _lateralProfile[j] : 0f;
            float laneLat = Draftmaster.Tracks.OvalPitApron.LaneLateral(_apronInsideSide, _mainSamples[j].width, _apronPaved, apronCarOffset, apronEdgeInset);
            float inward = (laneLat - lineLat) * _insideSideProfile[j];
            float r = 1f / kappa;
            float rIn = Mathf.Max(r - Mathf.Max(0f, inward), r * 0.3f);
            float vMps = ComputeTargetSpeedForCurvature(1f / rIn, -1) * MphToMps;
            float allowed = Mathf.Sqrt(vMps * vMps + 2f * decel * d) * MpsToMph;
            if (allowed < best) best = allowed;
        }
        return best;
    }

    // A point `pitDistance` down pit road against the main track: the main distance beside it, its lateral off
    // the main centreline (+ right), and the apron lane's lateral there.
    bool PitLaneAgainstMain(float pitDistance, out float mainDistance, out float lateral, out float lane)
    {
        mainDistance = lateral = lane = 0f;
        if (_pitSamples == null || _pitSamples.Count < 2) return false;
        var ps = track.SamplePitAt(pitDistance, _pitSamples);
        Vector3 world = track.transform.TransformPoint(new Vector3(ps.position.x, ps.position.y, 0f));
        mainDistance = track.NearestCenterlineDistance(world);
        var ms = track.SampleAt(mainDistance, _mainSamples);
        lateral = Vector2.Dot(ps.position - ms.position, new Vector2(ms.tangent.y, -ms.tangent.x));
        lane = Draftmaster.Tracks.OvalPitApron.LaneLateral(_apronInsideSide, ms.width, _apronPaved, apronCarOffset, apronEdgeInset);
        return true;
    }

    // How far (m) a car on the apron still has to run before it joins pit road: to the cut-in where pit road
    // meets the apron, or to the entry node. Negative once past it. Only meaningful on an apron oval.
    float ApronGapToPitJoin()
    {
        EnsureApronGeometry();
        float join = track.track.PitEntryDistanceOnLap + Mathf.Max(0f, _apronCutInPastNode);
        float gap = Draftmaster.Tracks.OvalPitApron.Ahead(DistanceOnTrack, join, _mainLength);
        return gap > _mainLength * 0.5f ? gap - _mainLength : gap;
    }

    // The run-in on an apron oval. Hold race speed and move down to the apron lane at apronDropRate, starting
    // far enough out that the move is done (plus apronSettleM) before the braking for pit road begins; the speed
    // cap set by ApproachPitEntry only bites inside that braking distance. Under green it does not begin until the
    // way down is clear: until then the car stays in its lane, and the lane AI goes on trying to get it to the
    // Inside one. A car that comes into the way below pauses the move, the car keeping station on its own line.
    void ApproachOnApron(float gap, float pitMps, float decelMps2)
    {
        _pitApproachBlend = 0f;
        float lane = ApronLaneAt(DistanceOnTrack);
        float v = Mathf.Max(externalMotionController ? externalActualSpeedMps : speed, pitMps);
        float brakeM = Mathf.Max(0f, (v * v - pitMps * pitMps) / (2f * Mathf.Max(0.5f, decelMps2)));

        if (!_apronEntryActive)
        {
            float here = _hasPrevLateral ? _prevLateral - _mergeLatBias : lateralOffset;
            float moveM = v * Mathf.Abs(lane - here) / Mathf.Max(0.5f, apronDropRate);
            if (gap > brakeM + moveM + apronSettleM) return;
            // Boxed in: the drop used to begin anyway and pause at once, holding the car at a fixed lateral while its
            // lane curved away under it - across the cars beside it, for 500 m of turns 3 and 4 (Texas soak 2026-12-22,
            // two cautions in two races). And one begun too late to finish is not worth beginning.
            // Out of a racing lane with more under it, the cars down there get the room a lane change would give them:
            // dropped across 6 m ahead of one, it braked for a car that was gone a second later.
            if (RaceStart.IsGreen && (gap < brakeM + moveM || ApronTraffic(here, lane, 2f)
                                      || LaneFollowing && !PitDropClear(here, lane)))
            {
                if (gap < Mathf.Max(brakeM, apronSettleM)) WaveOffApronEntry(Mathf.Abs(lane - here), gap, v);
                return;
            }
            _apronEntryActive = true;
            _apronEntryLat = here;
            _apronEntryLine = OwnLineLateral();
        }

        float line = OwnLineLateral();
        float lineMoved = line - _apronEntryLine;
        _apronEntryLine = line;

        bool dropping = Mathf.Abs(lane - _apronEntryLat) > 0.01f;
        if (!dropping)
            _apronEntryLat = lane;   // down there: follow the lane as the road width changes
        else if (!ApronTraffic(_apronEntryLat, lane, 2f))
            _apronEntryLat = Mathf.MoveTowards(_apronEntryLat, lane, apronDropRate * Time.fixedDeltaTime);
        else
            _apronEntryLat += lineMoved * Mathf.Clamp01(Mathf.Abs(_apronEntryLat - lane) / Mathf.Max(0.5f, Mathf.Abs(line - lane)));

        // Still up in the lanes where the braking has to begin: braking there is what wrecked the pack behind
        // (Texas, 2026-11-30 - cars called in at the end of lap 1, the field still three wide). Wave it off.
        if (Mathf.Abs(lane - _apronEntryLat) > apronWaveOffSlackM && gap < brakeM)
            WaveOffApronEntry(Mathf.Abs(lane - _apronEntryLat), gap, v);
    }

    // The lateral of the line this car would be on here if it were not coming in.
    float OwnLineLateral() => LateralAt(_distance) + LaneShiftAt(_distance) + lateralOffset + TacticalLateral;

    void WaveOffApronEntry(float shortBy, float gap, float mps)
    {
        _apronWaveOff = true;
        // Part-way down already: back up to its own line at the rate it was coming down. Dropping the run-in on the spot
        // put the line it steers for 2.7 m across in one step, and the car spun itself at 196 mph (Daytona, 2026-12-27).
        if (_apronEntryActive)
        {
            _apronEntryActive = false;
            float back = _apronEntryLat - MergeBaseLateralAt(_distance);
            BeginMerge(back, 0f, minLength: 1.875f * Mathf.Abs(back) * mps / Mathf.Max(0.5f, apronDropRate));
        }
        _pitApproachCapMph = float.MaxValue;
        usePitLane = false;
        Debug.Log($"[Pit] {name} waved off the pit entry: {shortBy:0.0} m short of the apron " +
                  $"{gap:0} m out at {mps * MpsToMph:0} mph - round again.");
    }

    // On the run-in, the drop done: at the apron lane, out of the racing lanes.
    bool DownOnApron => _apronEntryActive && Mathf.Abs(ApronLaneAt(DistanceOnTrack) - _apronEntryLat) <= apronWaveOffSlackM;

    // Holding the apron lane, 10 m and more below the racing lanes: out of the pits and not yet coming back up, or down
    // there to go in. The oval lane the car has been given is the one it will come back up to, not where it is.
    public bool HoldingApron => !_onPit && (_apronExitBlend > 0f && !_apronExitMerging || DownOnApron);

    // Out of the racing lanes on the apron run, either way: dropping to the apron or down on it to go in, or out of the
    // pits and not yet coming back up. Whatever racing lane it was last moving for, it is not headed there now.
    public bool LeftTheLanes => !_onPit && (_apronEntryActive || _apronExitBlend > 0f && !_apronExitMerging);

    // Off the pit lane onto the apron: hold the apron lane to the back straight, then merge back up.
    void BeginApronExit()
    {
        _apronExitBlend = 1f;
        _apronExitMerging = false;
        _apronExitWaited = 0f;
        _apronExitToGo = Draftmaster.Tracks.OvalPitApron.Ahead(DistanceOnTrack, _apronBackStraight, _mainLength);
    }

    void StepApronExit(float advanced)
    {
        if (_apronExitBlend <= 0f) return;
        if (!_apronExitMerging)
        {
            if (_apronExitToGo > 0f) { _apronExitToGo -= advanced; return; }
            _apronExitWaited += advanced;
            // Up onto the racing line only when nothing is coming through the lanes between here and there - or
            // when the wait has run on long enough that the straight is nearly gone.
            float target = LateralAt(_distance) + lateralOffset + tacticalLateralOffset;
            float lane = ApronLaneAt(_distance);
            target = Draftmaster.Tracks.OvalPitApron.MergeTo(lane, target, _apronInsideSide, apronMergeReachM);
            float look = Draftmaster.Tracks.OvalPitApron.MergeLookSec(_apronExitWaited, apronMergeMaxWaitM, apronMergeLookSec);
            if (_apronExitWaited >= apronMergeMaxWaitM || !ApronTraffic(lane, target, look))
                _apronExitMerging = true;
            else return;
        }
        _apronExitBlend = Mathf.MoveTowards(_apronExitBlend, 0f, apronMergeBlendPerSec * Time.fixedDeltaTime);
    }

    // Moving across from lateral a (where I am) to b: is another car in that band (plus a car's width) alongside
    // me, or coming from behind fast enough to be there within lookSec? Cars in my own lane - nose to tail ahead
    // or behind - are not in the way of a sideways move.
    bool ApronTraffic(float a, float b, float lookSec)
    {
        const float halfCar = 1.2f;
        float lo = Mathf.Min(a, b) - halfCar, hi = Mathf.Max(a, b) + halfCar;
        float myD = CentreDistanceOnTrack;
        float myMps = externalMotionController ? externalActualSpeedMps : speed;
        float half = _mainLength * 0.5f;

        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var o = drivers[i];
            if (o == null || o == this || PitRoad.IsDrivingDown(o) || !o.isActiveAndEnabled) continue;
            if (ApronCarInWay(o.CentreDistanceOnTrack - myD, o.LateralOnTrack, o.CurrentMph * MphToMps, myMps, half, a, lo, hi, lookSec))
                return true;
        }
        var obstacles = RaceObstacles.All;
        for (int i = 0; i < obstacles.Count; i++)
        {
            var p = obstacles[i];
            if (p == null || p.gameObject == gameObject || !p.isActiveAndEnabled) continue;
            if (ApronCarInWay(p.TrackDistance - myD, p.TrackLateral, p.SpeedMps, myMps, half, a, lo, hi, lookSec))
                return true;
        }
        return false;
    }

    // Whether the cars in the lanes between here and the apron have room behind this one to be crossed in front of.
    bool PitDropClear(float here, float lane)
    {
        float lo = Mathf.Min(here, lane) - 1f, hi = Mathf.Max(here, lane) + 1f;
        float myD = CentreDistanceOnTrack, myMps = OvalTrain.SpeedOf(this);
        float share = Draftmaster.Sim.PitLaneMove.RoomShare(pitLaneUrgency01);
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var o = drivers[i];
            if (o == null || o == this || !o.isActiveAndEnabled || PitRoad.IsDrivingDown(o) || o.OnApronRun) continue;
            float lat = o.CarLateral;
            if (lat < lo || lat > hi || Mathf.Abs(lat - here) < OvalTrain.CorridorWidth) continue;   // my own lane: a train
            float along = Mathf.Repeat(o.CentreDistanceOnTrack - myD + _mainLength * 0.5f, _mainLength) - _mainLength * 0.5f;
            if (along > 0f) continue;   // ahead: ApronTraffic has the ones alongside
            if (!Draftmaster.Sim.PitLaneMove.Clears(OvalTrain.Spec, along, OvalTrain.SpeedOf(o), myMps, share)) return false;
        }
        return true;
    }

    static bool ApronCarInWay(float rel, float lat, float theirMps, float myMps, float half, float myLat,
                              float lo, float hi, float lookSec)
    {
        if (lat < lo || lat > hi || Mathf.Abs(lat - myLat) < 1f) return false;
        if (half > 0f) { if (rel > half) rel -= 2f * half; else if (rel < -half) rel += 2f * half; }
        const float alongside = 5.5f;   // a car length and a bit, either way
        if (Mathf.Abs(rel) < alongside) return true;
        if (rel > 0f) return false;   // ahead and clear
        float closing = Mathf.Max(0f, theirMps - myMps);
        return -rel < alongside + closing * lookSec;
    }
}
