using System.Collections.Generic;
using UnityEngine;

// The two-wide start: the lanes held from the pace lap until the car is up to speed.
public partial class SplineDriver
{
    // Under green, a car still on its start lane that the lane director has not handed a lane yet (it hands out
    // maxAssignPerStep a step, so a 44-car field takes ~6 steps). The pace lap held it on its start lane through
    // FormationController's tactical offset, which the green drops; with no lane yet the car fell back to its own
    // racing line - every pair of the two-wide field steering onto the same line at once (Texas 2026-11-11: the high
    // car moved 5 m down onto the low one in the trioval, 50 contacts on the green step in FormationLapSimTests).
    // It keeps to the start lane itself until the lane arrives.
    bool StartLaneBridging => _startSide != 0 && !LaneFollowing && !_onPit && RaceStart.IsGreen
                              && OvalLaneDirector.Enabled && OvalLaneDirector.Applies;

    // Which start lane FormationController has this car in on the pace lap: -1 low, +1 high, 0 none. Written every
    // formation step and latched as the green falls (StepStartLane).
    [System.NonSerialized] public int startLane;
    int _startSide;                 // the start lane being held (-1 low, +1 high, 0 none)
    float _startWeight;             // 1 holding, easing to 0 on release
    bool _startReleasing;
    float _startReleaseP, _startHeldSeconds;
    bool _pickLeftStart;            // the player's lane pick took it off its start lane before it was up to speed
    // The start lane this car is in (-1 low, +1 high) on the pace lap and after the green until it has eased off it.
    public int StartLaneSide => _startSide;
    // Still on its start lane after the green (not yet easing off it).
    public bool StartLaneHolding => _startSide != 0 && !_startReleasing;

    // Puts the car in a start lane (-1 low, +1 high, 0 none) for the pace lap - FormationController, every formation
    // step - or, in a sim that drops the green on a field already two-wide on the start lanes, as the green falls.
    // Taken now, so the lane director handing out lanes before this car's own step sees it.
    public void SetStartLane(int side)
    {
        side = System.Math.Sign(side);
        startLane = side;
        if (!RaceStart.IsGreen) _startIsRestart = RaceStart.IsCaution;
        if (!startLanes || _onPit) side = 0;
        if (_startSide == side && (side == 0 || !_startReleasing)) return;
        if (RaceStart.IsGreen && _startHeldSeconds > 0f) return;   // after the green: only the next pace lap moves it
        _startSide = side;
        _startWeight = side != 0 ? 1f : 0f;
        _startReleasing = false;
        _startReleaseP = 0f;
        _startHeldSeconds = 0f;
    }

    // Lateral (m, + right of travel) of a start lane (-1 low, +1 high) at `distance`: the Inside racing lane, and the
    // ideal or the Outside lane (StartHighLane). False off a lane-AI oval.
    public bool TryStartLaneLateralAt(int side, float distance, out float lateral)
    {
        lateral = 0f;
        if (side == 0) return false;
        var pair = EnsureStartPair();
        // The start and a restart alike: Inside + Middle. A restart used to put the outside column on the ideal, held
        // off the Inside lane by startPairMinGapMetres: it snaked up the straights and down into the turns, and into
        // turn 1 squeezed to a car's width plus a metre off the inside column - the pair lifted and the field stacked
        // up behind them (Texas, Josh 2026-11-30).
        var line = pair == null ? null
                 : side < 0 ? pair.low
                 : pair.middle ?? pair.high;
        if (line == null || line.Length != _mainSamples.Count) return false;
        lateral = SampleAlongLine(line, distance, 0f);
        return true;
    }

    // Lateral (m, + right of travel) of one of the three racing lanes at `distance`, for a car that is not on one: under a
    // caution the lanes are handed back (ReleaseOvalLaneInPlace), and the car waits in the one it was in until there is
    // room to fall in single file (FormationController). `lane`: -1 the Inside, 0 the Middle, +1 the Outside. False off a
    // lane-AI oval.
    public bool TryRacingLaneLateralAt(int lane, float distance, out float lateral)
    {
        lateral = 0f;
        var pair = EnsureStartPair();
        if (pair == null || pair.raceInside == null || pair.raceOutside == null || pair.raceInside.Length != _mainSamples.Count) return false;
        float inside = SampleAlongLine(pair.raceInside, distance, 0f), outside = SampleAlongLine(pair.raceOutside, distance, 0f);
        lateral = lane < 0 ? inside : lane > 0 ? outside : Draftmaster.Tracks.OvalLanes.MiddleOf(inside, outside);
        return true;
    }

    // The racing lane the outside column lines up on, and is given at the green: the ideal (the Middle) where it keeps
    // startPairMinGapMetres off the Inside lane all the way round, else the Outside lane.
    public Draftmaster.Tracks.OvalLanes.Lane StartHighLane
    {
        get
        {
            var pair = EnsureStartPair();
            // The start and a restart: the Middle lane - the field wants to be as low as it can (Josh, 2026-11-28: "the cars would
            // want to be as low as possible at the start, so in the Inside and Middle lanes").
            if (pair != null && pair.middle != null) return Draftmaster.Tracks.OvalLanes.Lane.Middle;
            return pair != null && pair.highIsIdeal ? Draftmaster.Tracks.OvalLanes.Lane.Ideal : Draftmaster.Tracks.OvalLanes.Lane.Outside;
        }
    }

    // A restart, not the start: the field doubling up behind the safety car, or holding the lanes it lined up in after
    // a restart's green. Lined up Inside + Middle, as the start is, and given those lanes at the green.
    bool _startIsRestart;
    public bool RestartStartLanes => RaceStart.IsCaution || (RaceStart.IsGreen && _startIsRestart && _startSide != 0);

    // Two cars side by side on the Inside lane and the ideal are a pair (the start pair runs that way): neither has to
    // split out to the Outside lane for the other.
    bool IdealPairsWithInside
    {
        get
        {
            var pair = EnsureStartPair();
            return pair != null && pair.highIsIdeal;
        }
    }

    // The start pair for a track: both lines per main sample, worked out once and shared by every car on it.
    sealed class StartPair
    {
        public int n;
        public float length;
        public float[] low, high;
        // The start's high lane: the Middle lane, halfway between the Inside and Outside lanes (a full lane spacing off
        // each where the lanes are laid three-wide). Null with no lanes.
        public float[] middle;
        public float[] raceInside, raceOutside;   // the Inside and Outside lanes as raced (straightened front stretch)
        public bool highIsIdeal;
        public float idealGap;   // the least the ideal keeps off the Inside lane round the lap (m, toward the outside)
    }
    static readonly Dictionary<TrackBuilder, StartPair> s_startPairs = new();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStartPairs() => s_startPairs.Clear();

    StartPair EnsureStartPair()
    {
        if (track == null || track.track == null || _mainSamples == null || _mainSamples.Count < 3) return null;
        int n = _mainSamples.Count;
        if (s_startPairs.TryGetValue(track, out var pair) && pair.n == n && Mathf.Approximately(pair.length, _mainLength))
            return pair.low != null ? pair : null;
        pair = new StartPair { n = n, length = _mainLength };
        s_startPairs[track] = pair;
        if (!track.TryGetOvalLanes(_mainSamples, out var inside, out var outside) || inside.Length != n) return null;

        // The ideal as a lane car runs it (lineFactor 0, the line every lane car is laid on): this car's own if it holds
        // a lane already, else laid once by a stand-in that never joins the race.
        float[] ideal = _idealLaneLine != null && _idealLaneLine.Length == n ? _idealLaneLine : ProbeIdealLane();
        bool haveIdeal = ideal != null && ideal.Length == n;
        double towardInside = 0.0;
        for (int i = 0; i < n; i++) towardInside += inside[i] - outside[i];
        float side = towardInside < 0.0 ? -1f : 1f;
        float gap = float.NegativeInfinity;
        if (haveIdeal)
        {
            gap = float.MaxValue;
            for (int i = 0; i < n; i++) gap = Mathf.Min(gap, (inside[i] - ideal[i]) * side);
        }
        pair.idealGap = gap;
        pair.highIsIdeal = haveIdeal && gap >= startPairMinGapMetres;
        pair.raceInside = inside;
        pair.raceOutside = outside;
        // The lanes along the road, not pulled across a trioval's dog-legs (TrackBuilder.TryGetOvalLanesAlongRoad): the
        // field holds them two-wide until each car eases onto its racing lane, which StepStartLane leaves until the two
        // meet. Where nothing straightens the front stretch they are the racing lanes.
        if (track.TryGetOvalLanesAlongRoad(_mainSamples, out var roadInside, out var roadOutside)
            && roadInside != null && roadOutside != null && roadInside.Length == n && roadOutside.Length == n)
        {
            inside = roadInside;
            outside = roadOutside;
        }
        pair.low = inside;
        pair.middle = new float[n];
        for (int i = 0; i < n; i++) pair.middle[i] = Draftmaster.Tracks.OvalLanes.MiddleOf(inside[i], outside[i]);
        pair.high = pair.highIsIdeal ? (float[])ideal.Clone() : outside;
        Debug.Log($"[StartLanes] {track.track.name}: the start and restarts two-wide on Inside + Middle lane");
        return pair;
    }

    // The ideal line a lane car is laid on, from a disabled copy of this car that is built once and thrown away: a car
    // still on the pace lap has its own spread line (lineFactor) and no lanes built.
    float[] ProbeIdealLane()
    {
        var go = new GameObject("StartPairProbe");
        go.SetActive(false);
        go.hideFlags = HideFlags.HideAndDontSave;
        try
        {
            var probe = go.AddComponent<SplineDriver>();
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(this), probe);
            probe.track = track;
            probe.vehicleInfo = vehicleInfo;
            probe.lineFactor = 0f;
            probe.ovalLane = Draftmaster.Tracks.OvalLanes.Lane.Ideal;
            probe.Rebuild();
            return probe._idealLaneLine;
        }
        finally
        {
            if (Application.isPlaying) Destroy(go);
            else DestroyImmediate(go);
        }
    }

    // The authored leftmost (side -1) and rightmost (+1) lines at `distance`, kept on the road: where a road course's field
    // lines up two-wide, the left column on the leftmost line and the right on the rightmost (the Outside line).
    public bool TryAuthoredSideLineAt(int side, float distance, out float lateral)
    {
        lateral = 0f;
        var line = side < 0 ? _authoredLeft : side > 0 ? _authoredRight : null;
        if (line == null || _mainSamples == null || line.Length != _mainSamples.Count) return false;
        lateral = SampleAlongLine(line, distance, 0f);
        return true;
    }

    // What holding the start lane adds on top of the lane line at `distance`.
    float StartLaneShiftAt(float distance)
    {
        if (_startSide == 0 || !(_startWeight > 0f) || _onPit) return 0f;
        if (!LaneFollowing && !StartLaneBridging) return 0f;
        if (!TryStartLaneLateralAt(_startSide, distance, out float lat)) return 0f;
        return _startWeight * (lat - (LaneFollowing ? LaneLateralAt(ovalLane, distance) : LateralAt(distance)));
    }

    // Start lanes: on the pace lap, follow the lane FormationController has put the car in; after the green hold it
    // until up to speed, then ease off it.
    void StepStartLane()
    {
        float dt = Time.fixedDeltaTime;
        if (!RaceStart.IsGreen)
        {
            _startIsRestart = RaceStart.IsCaution;
            _pickLeftStart = false;
            _startSide = startLanes && !_onPit ? startLane : 0;
            _startWeight = _startSide != 0 ? 1f : 0f;
            _startReleasing = false;
            _startReleaseP = 0f;
            _startHeldSeconds = 0f;
            return;
        }
        startLane = 0;   // consumed: the next pace lap sets it again
        if (!_launchHold && !_trainLaunching) _pickLeftStart = false;
        if (_startSide == 0) return;
        if (!startLanes || _onPit || usePitLane)
        {
            _startSide = 0;
            _startWeight = 0f;
            return;
        }
        _startHeldSeconds += dt;
        if (!_startReleasing)
        {
            // (Not on the green's first steps: the launch flags are only set as the train's step sees the green.)
            bool upToSpeed = _startHeldSeconds > 0.5f && LaneFollowing && !_launchHold && !_trainLaunching && SecondsSinceLaunch >= 0f;
            // Not into a stretch where the start lane and the racing lane part (a trioval's dog-legs): eased off there,
            // every car up to speed together moved across at once. Once they meet again the ease is a no-op.
            if (_startHeldSeconds > startLaneMaxHoldSeconds
                || upToSpeed && !(_startSide < 0 && HighLaneHeldBeside()) && StartLaneMeetsLaneAhead())
                _startReleasing = true;
        }
        if (_startReleasing)
        {
            _startReleaseP = Mathf.MoveTowards(_startReleaseP, 1f, dt / Mathf.Max(0.1f, startLaneReleaseSeconds));
            float p = _startReleaseP;
            _startWeight = 1f - p * p * (3f - 2f * p);
            if (_startReleaseP >= 1f)
            {
                _startSide = 0;
                _startWeight = 0f;
            }
        }
    }

    // The start lane and the racing lane the car is given are within startLaneReleaseMismatchMetres of each other from
    // here to the end of the ease off it (startLaneReleaseSeconds at its speed, and a margin): easing off moves it no
    // more than that sideways.
    bool StartLaneMeetsLaneAhead()
    {
        if (!LaneFollowing || !(_mainLength > 0f)) return true;
        float reach = Mathf.Max(10f, _currentMph * MphToMps) * startLaneReleaseSeconds + 20f;
        float from = CentreDistanceOnTrack;
        for (float x = 0f; x <= reach; x += 8f)
        {
            float d = from + x;
            if (!TryStartLaneLateralAt(_startSide, d, out float start)) return true;
            if (Mathf.Abs(start - LaneLateralAt(ovalLane, d)) > startLaneReleaseMismatchMetres) return false;
        }
        return true;
    }

    // Off the start lane now, for a lane the player has picked (TryStartChosenLane). The start lane is the lane the car
    // was given at the green, so nothing is left on the line; anything that is goes onto lateralOffset, which the racing
    // brain eases off, rather than stepping the car sideways.
    void LeaveStartLaneForPick()
    {
        if (_startSide == 0) return;
        lateralOffset += StartLaneShiftAt(CentreDistanceOnTrack);
        _startSide = 0;
        _startWeight = 0f;
        _startReleasing = false;
        _startReleaseP = 0f;
        _pickLeftStart = true;
    }

    // A car in the high start lane, still holding it, within startLanePartnerMetres along the track.
    bool HighLaneHeldBeside()
    {
        float len = _mainLength;
        if (!(len > 0f)) return false;
        float myD = CentreDistanceOnTrack;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var o = drivers[i];
            if (o == null || o == this || !o.isActiveAndEnabled || o._startSide <= 0 || !o.StartLaneHolding) continue;
            float along = Mathf.Abs(Mathf.Repeat(o.CentreDistanceOnTrack - myD + len * 0.5f, len) - len * 0.5f);
            if (along <= startLanePartnerMetres) return true;
        }
        return false;
    }
}
