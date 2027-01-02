using System.Collections.Generic;
using UnityEngine;

// Oval lanes: the lane the car is in, and changing lane.
public partial class SplineDriver
{
    // True while the car's line IS its assigned oval lane: ovalLane is set and the track is an oval.
    public bool LaneFollowing { get; private set; }
    Draftmaster.Tracks.OvalLanes.Lane _builtLane;
    // A full lane-car build (BuildLateralProfile with ovalLane set) leaves every array but the driven line the same
    // whichever of the three lanes it was for, so a later switch between lanes only swaps the line (SwapLaneLine)
    // instead of rebuilding it all - a full build was ~80 ms, once per lane change per car, the race's recurring
    // hitch. These are what that build was laid with; a mismatch (Rebuild, conditions changed) builds in full.
    bool _laneSwapReady;
    bool _laneSwapTrainedInUse;
    object _laneSwapSamples;
    bool _laneSwapAiLanes, _laneSwapPack;
    // The tactical offset as it applies here: a car holding an oval lane on the main track takes none - except the
    // swerve round a stopped car (laneAvoidLateral), which a lane car takes on top of its lane, and the driver's own place
    // in the lane (StepTrainStyle).
    float TacticalLateral => (LaneFollowing || StartLaneBridging) && !_onPit ? laneAvoidLateral + _styleLateral : tacticalLateralOffset;

    // A lane car's swerve round a stopped car (AIRacingBehaviour), metres off its lane line. The lane owns the line,
    // so the brain's tactical offset is ignored while LaneFollowing - which left a car on an oval no way round a
    // wreck in its lane but to brake for it. Zero whenever the car is not holding a lane.
    [System.NonSerialized] public float laneAvoidLateral;
    // The oval lane the player has picked for this car (legacy lane controls, AIRacingBehaviour.playerLane). While set
    // the car makes no lane changes of its own - no passes, no side-by-side splits - and moves into this lane when the
    // corner and the room allow. None = the lane AI decides.
    [System.NonSerialized] public Draftmaster.Tracks.OvalLanes.Lane forcedOvalLane = Draftmaster.Tracks.OvalLanes.Lane.None;
    // forcedOvalLane is for a car called in to pit (AIRacingBehaviour.WantedOvalLane), not the player's pick.
    [System.NonSerialized] public bool forcedLaneForPit;
    // How much making this pass of the pit entry matters to that car (0..1, Draftmaster.Sim.PitLaneMove.Urgency).
    [System.NonSerialized] public float pitLaneUrgency01;

    // The driver's aggression for lane moves (0..1): AIRacingBehaviour writes its race-phase aggression here each step
    // (the player's own Aggression on Auto, AIHandover). Read through Draftmaster.Sim.LaneCommit.
    [System.NonSerialized] public float laneAggression01 = 0.5f;
    float _chosenWaitSeconds;                                  // how long the player's pick has waited for room
    Draftmaster.Tracks.OvalLanes.Lane _chosenWaitFor;          // ...for this lane
    float _chosenBlockedSeconds;                               // ...of it held up by a car in that lane (not the corner)
    float _huntCapMps = float.MaxValue;                        // this step's lift to drop in behind that car
    float _huntLiftMps;                                        // ...no further than this under its own speed (0 = no limit)
    float _playerMoveRoom;                                     // the room the player's move under way started with
    float _pitMoveShare;                                       // the move under way is a called-in car's, begun at this share of room (0 = not one)
    float _passWaitSeconds;                                    // how long an AI pass has wanted out and waited
    // The player's pick has been waiting this long for room (0 when it is in its lane or moving), and how keen it now
    // is (Draftmaster.Sim.LaneCommit.Eagerness) - for the HUD and the tests.
    public float ChosenLaneWaitSeconds => _chosenWaitSeconds;
    public float ChosenLaneEagerness => Draftmaster.Sim.LaneCommit.Eagerness(_chosenWaitSeconds, laneAggression01);

    bool _laneMoveByPlayer;   // the move under way is the player's pick, not one of the lane AI's

    SplineDriver _pairPassing;   // the car a pass out of the ideal is on, held until we are clear of it
    float _pairPassTimer;
    // The lane change under way: ovalLane is already the lane being moved to (its line, speed plan and train), and
    // the car's line is the old lane's blended into it by _laneP (0 = on the old line, 1 = landed). _laneRate is in
    // progress per second.
    public bool LaneChanging { get; private set; }
    public float LaneChangeProgress => LaneChanging ? _laneP : 1f;
    public Draftmaster.Tracks.OvalLanes.Lane LaneChangeFrom => _laneFrom;
    public bool LaneChangeAborting => LaneChanging && _laneAborting;
    // The car this lane change set out to pass (null for a free-driven human car, or once it is over).
    public SplineDriver LaneChangePassing { get; private set; }
    // The smoothed run on the car ahead (m/s) the pass decision reads (Draftmaster.Sim.LaneChange.WantsToPass).
    public float PassAdvantage => _passAdvantage;
    // Running counts, for telemetry and the sim tests.
    public int LaneChangesStarted { get; private set; }
    public int LaneChangesCompleted { get; private set; }
    public int LaneChangesAborted { get; private set; }
    Draftmaster.Tracks.OvalLanes.Lane _laneFrom;
    float _laneP = 1f, _laneRate;
    bool _laneAborting;
    bool _laneSplit;     // this move is a split for a car alongside: never turned back
    float _laneInsideSide = -1f;
    float _laneCooldown;
    float _passAdvantage;
    float[] _insideLaneLine, _outsideLaneLine, _idealLaneLine, _middleLaneLine;   // every lane's lateral per main sample (lane mode only)
    float[] _cornerMask;   // 1 on a main sample inside a turn, 0 off it (OvalLanes.CornerMask; lane mode only)
    float[] _authoredLeft, _authoredRight;   // the authored leftmost / rightmost lines, kept on the road (every build)
    float[] _laneBuildInside, _laneBuildOutside;

    // Lateral (m) of an oval lane's line at `distance` along the main track. 0 when the car has no lanes.
    public float LaneLateralAt(Draftmaster.Tracks.OvalLanes.Lane lane, float distance)
    {
        var line = LaneLine(lane);
        return line != null ? SampleAlongLine(line, distance, 0f) : 0f;
    }

    // The laid line (lateral per main sample) for an oval lane; null for None or before a lane build.
    float[] LaneLine(Draftmaster.Tracks.OvalLanes.Lane lane) =>
        lane == Draftmaster.Tracks.OvalLanes.Lane.Outside ? _outsideLaneLine
        : lane == Draftmaster.Tracks.OvalLanes.Lane.Ideal ? _idealLaneLine
        : lane == Draftmaster.Tracks.OvalLanes.Lane.Middle ? _middleLaneLine
        : lane == Draftmaster.Tracks.OvalLanes.Lane.Inside ? _insideLaneLine
        : null;

    // Whether the main track at `distance` is in a turn (OvalLanes.CornerMask): cars hold their lane through a turn
    // and only fold back onto the ideal off it. False with no lanes laid.
    public bool InCornerAt(float distance)
    {
        if (_cornerMask == null || _mainSamples == null || _cornerMask.Length != _mainSamples.Count) return false;
        return SampleAlongLine(_cornerMask, distance, 0f) >= 0.5f;
    }

    // What a lane change adds on top of the line (ovalLane's lane) at `distance`: the rest of the way back to the old
    // lane, (old - new) x (1 - progress). Read ahead of the brain's point, the progress is projected at the move's
    // current rate, so the steering aims at where the blend will be when the car gets there.
    float LaneShiftAt(float distance) => LaneChangeShiftAt(distance) + StartLaneShiftAt(distance);

    float LaneChangeShiftAt(float distance)
    {
        if (!LaneChanging || _onPit) return 0f;
        float p = _laneP;
        if (_mainLength > 0f)
        {
            float ahead = Mathf.Repeat(distance - _distance + _mainLength * 0.5f, _mainLength) - _mainLength * 0.5f;
            float v = Mathf.Max(5f, OvalTrain.SpeedOf(this));
            p = Mathf.Clamp01(p + _laneRate * ahead / v);
        }
        return (LaneLateralAt(_laneFrom, distance) - LaneLateralAt(ovalLane, distance)) * (1f - p);
    }

    // The line the car is meant to be on at `distance` (m lateral): its lane, blended from the old one mid lane
    // change. What lane-following error is measured against.
    public float LaneTargetLateralAt(float distance) =>
        LateralAt(distance) + LaneShiftAt(distance) + (LaneFollowing && !_onPit ? _styleLateral : 0f);

    float _firstMoveIn;   // s still to wait, once off the start lane, before the first lane move of its own (firstMoveSpreadSeconds)

    // Whether the car may start a lane move nobody asked for and nothing forces, this soon after a green. A 30-car Texas
    // green had not one car move for 14 s, then 15 of them in 5 s from the exit of turn 2, 6 on the same physics step: the
    // launch ends down a whole column at once, and each car then eased off its start lane over the same 3 s
    // (Josh, 2026-12-30: "everyone moves at once causing blocks, chops across and loose cars").
    bool MayMoveAfterGreen()
    {
        if (firstMoveSpreadSeconds <= 0f || RaceStart.SecondsSinceGreen > firstMovesOrderlySeconds) return true;
        if (_firstMoveIn > 0f || _startSide != 0) return false;
        float len = TrackLength, myD = CentreDistanceOnTrack;
        if (len <= 0f) return true;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null || d == this || !d.LaneChanging || !d.isActiveAndEnabled || PitRoad.IsDrivingDown(d)) continue;
            float along = Mathf.Repeat(d.CentreDistanceOnTrack - myD + len * 0.5f, len) - len * 0.5f;
            if (Mathf.Abs(along) < firstMoveNeighbourMetres) return false;
        }
        return true;
    }

    // Runs first thing each step, before the line is rebuilt for a new ovalLane, so a change and its re-lay land on
    // the same step. Reads last step's train (StepTrain).
    void StepLaneChange()
    {
        float dt = Time.fixedDeltaTime;
        var spec = OvalPass.Spec;
        if (LaneChanging)
        {
            // A pit call or a yellow mid-move lets it finish (it is ~3 s); on pit road there is no lane to blend.
            if (_onPit || !LaneFollowing) { EndLaneChange(); return; }
            float d = CentreDistanceOnTrack;
            float spacing = Mathf.Abs(LaneLateralAt(ovalLane, d) - LaneLateralAt(_laneFrom, d));
            // The room closing while the car is still mostly in its own lane: turn back, the same smooth way.
            if (_laneMoveByPlayer)
            {
                spec.maxLateralSpeed *= playerLaneSpeedScale;
                spec.lateralAccel *= playerLaneSpeedScale;
            }
            // Or, folding from the player's chosen lane onto the ideal, the next turn coming up before the move is done:
            // back into the lane for it, from wherever the move has got to.
            // Or, folding onto the ideal, a car now close by in a side lane the ideal is about to run into.
            bool foldMeetsCar = !_laneMoveByPlayer && !_laneSplit && !_laneAborting
                                && ovalLane == Draftmaster.Tracks.OvalLanes.Lane.Ideal
                                && Draftmaster.Sim.LaneChange.CanAbort(spec, _laneP, _laneRate, spacing)
                                && TryFindConvergingNeighbour(out _, out _);
            if (ChosenFoldMustTurnBack() || foldMeetsCar
                || !_laneAborting && !_laneSplit && Draftmaster.Sim.LaneChange.CanAbort(spec, _laneP, _laneRate, spacing)
                && !(_pitMoveShare > 0f ? OvalPass.TargetLaneClear(this, ovalLane, 0f, _pitMoveShare * spec.abortShare, true)
                     : _laneMoveByPlayer ? PlayerLaneHasRoom(ovalLane, _playerMoveRoom, out _, out _)
                                       : OvalPass.TargetLaneClear(this, ovalLane, 0f, spec.abortShare)))   // 0: a train gap ahead, not the pass
            {
                var back = _laneFrom;
                _laneFrom = ovalLane;
                ovalLane = back;
                _laneP = 1f - _laneP;
                _laneRate = -_laneRate;
                _laneAborting = true;
                LaneChangesAborted++;
            }
            if (Draftmaster.Sim.LaneChange.Step(spec, ref _laneP, ref _laneRate, spacing, dt))
            {
                if (!_laneAborting) LaneChangesCompleted++;
                EndLaneChange();
            }
            return;
        }

        _laneCooldown -= dt;
        if (_firstMoveIn > 0f && _startSide == 0 && LaneFollowing && RaceStart.IsGreen) _firstMoveIn -= dt;
        // The player chose this car's lane (legacy lane controls): no passes or splits of its own, only the move into
        // that lane, made as soon as the corner and the room allow - the same checks a move back to the ideal makes.
        // The pick is the lane through the turns: down a straight with nobody level the car runs the ideal, as an AI
        // car does (StepPairLanes), and is back in its lane by the next turn-in (Josh, 2026-11-28: Auto - Inside "stays
        // on the inside on the straights rather than using the ideal line").
        // Off a start or restart the pick is live from the green (Josh, 2026-12-07): the field lines up in the racing
        // lanes, so there is nothing to wait for. Only the fold onto the ideal - the car's own doing, not a pick - still
        // waits until it is up to speed, with the field two-wide around it.
        _huntCapMps = float.MaxValue;
        _huntLiftMps = 0f;
        if (forcedOvalLane != Draftmaster.Tracks.OvalLanes.Lane.None)
        {
            _passAdvantage = 0f;
            _passWaitSeconds = 0f;
            if (forcedOvalLane != _chosenWaitFor) { _chosenWaitFor = forcedOvalLane; _chosenWaitSeconds = 0f; _chosenBlockedSeconds = 0f; }
            bool waiting = false;
            // A stop just waved off is no longer a reason to move down, though the lane asked for is a step behind.
            if (LaneFollowing && !_onPit && !usePitLane && _pitApproachBlend <= 0f
                && !(forcedLaneForPit && _apronWaveOff) && !_apronEntryActive && _apronExitBlend <= 0f && RaceStart.IsGreen)
            {
                bool launching = _startSide != 0 || _pickLeftStart;
                // Not a car called in to pit: it folded onto the ideal down the back straight, was caught there by a car
                // coming up the Inside, and could not get back down (Jones into Haley, Herbst into Hocevar at the
                // turn 3 turn-in, Texas soaks 2026-12-22). It holds the Inside lane to the apron.
                // Nor, with firstMovesHoldFold, off the lane just picked in the middle of a restart: onto the ideal and back
                // again among cars moving across.
                bool fold = idealWhenSingleFile && !launching && !forcedLaneForPit && ChosenLaneFoldsToIdeal()
                            && (!firstMovesHoldFold || ovalLane == Draftmaster.Tracks.OvalLanes.Lane.Ideal || MayMoveAfterGreen());
                var want = fold ? Draftmaster.Tracks.OvalLanes.Lane.Ideal : forcedOvalLane;
                // The field is two-wide on Inside + Middle here: a pick from the inside column to the Outside goes by way of
                // the Middle, with its own room check, rather than across in one move through the car beside it. So does a car
                // on its way in to pit at any time: Preece, called in on the Outside at Texas, came across to the Inside
                // over a car 8 m back in the Middle (soak 2026-12-22).
                if ((launching || forcedLaneForPit) && _middleLaneLine != null
                    && (ovalLane == Draftmaster.Tracks.OvalLanes.Lane.Inside && want == Draftmaster.Tracks.OvalLanes.Lane.Outside
                        || ovalLane == Draftmaster.Tracks.OvalLanes.Lane.Outside && want == Draftmaster.Tracks.OvalLanes.Lane.Inside))
                    want = Draftmaster.Tracks.OvalLanes.Lane.Middle;
                // The ideal runs the Outside lane's line down a straight: from there it is the same two moves.
                if (forcedLaneForPit && _middleLaneLine != null && ovalLane == Draftmaster.Tracks.OvalLanes.Lane.Ideal
                    && want == Draftmaster.Tracks.OvalLanes.Lane.Inside && IdealOutsideTheMiddle(CentreDistanceOnTrack))
                    want = Draftmaster.Tracks.OvalLanes.Lane.Middle;
                // The fold and the way back from it are timed off the turns (CornerMask) already - the way back has to
                // be made with the turn in reach - so they skip the curvature check a pick's move otherwise waits on.
                // Not a move the player asked for (a new pick off the ideal mid-turn still waits for the corner).
                bool timed = fold || _chosenFolded && ovalLane == Draftmaster.Tracks.OvalLanes.Lane.Ideal;
                if (ovalLane != want)
                {
                    // The player's own pick waits keener by the second (LaneCommit); the fold and the way back keep the
                    // comfortable room - they are the car's own tidying, not a move anyone asked for.
                    if (forcedLaneForPit) TryStartPitLane(want);
                    else TryStartChosenLane(want, !timed, !timed);
                    if (fold && ovalLane == want) _chosenFolded = true;
                    waiting = !timed && ovalLane != want;
                    // Called in while on the ideal, with no room on the Inside yet: a car level with us still means a side
                    // lane of our own, as for any car. The ideal comes down across theirs at turn-in.
                    if (forcedLaneForPit && ovalLane == Draftmaster.Tracks.OvalLanes.Lane.Ideal && !launching && !LaneChanging
                        && idealWhenSingleFile)
                        StepPairLanes();
                }
            }
            if (!waiting) { _chosenWaitSeconds = 0f; _chosenBlockedSeconds = 0f; }
            if (ovalLane == forcedOvalLane && !LaneChanging) _chosenFolded = false;
            return;
        }
        _chosenFolded = false;
        _chosenWaitSeconds = 0f;
        _chosenBlockedSeconds = 0f;
        // Nor while still on (or easing off) a start lane: the field stays two-wide in its start lanes until up to speed.
        if (!LaneFollowing || !lanePassing || _onPit || usePitLane || _pitApproachBlend > 0f || _apronEntryActive || _apronExitBlend > 0f
            || !RaceStart.IsGreen || _startSide != 0)
        {
            _passAdvantage = 0f;
            return;
        }
        // Side by side splits onto the inside / outside lanes; single file goes back to the ideal.
        if (idealWhenSingleFile && StepPairLanes()) return;
        if (!TrainActive)
        {
            _passAdvantage = 0f;
            return;
        }

        // The run on the car ahead: our own speed plan where it is now over its plan there (the pace edge, with any
        // tow boost), or the speed we are closing on it at (a run off the corner, a draft), whichever is bigger.
        float v = OvalTrain.SpeedOf(this);
        float advantage = v - _trainAheadMps;
        if (_trainAhead != null && _speedProfile != null)
        {
            float there = CentreDistanceOnTrack + TrainGap + PathPointAheadOfCentre;
            float ratio = Mathf.Max(0.1f, paceMultiplier) / _profilePace;
            float plan = Mathf.Min(ProfileAt(there) * ratio + aiSpeedBoostMph, GripLimitAt(there)) * MphToMps;
            advantage = Mathf.Max(advantage, plan - _trainAhead.DesiredMph * MphToMps);
        }
        _passAdvantage = Mathf.Lerp(_passAdvantage, advantage, Mathf.Clamp01(dt / Mathf.Max(dt, spec.advantageSeconds)));

        if (_laneCooldown > 0f || TrainEmergency || !MayMoveAfterGreen()) { _passWaitSeconds = 0f; return; }
        if (!Draftmaster.Sim.LaneChange.WantsToPass(spec, _passAdvantage, TrainGap, PassEngageGap)) { _passWaitSeconds = 0f; return; }
        // Wanting out and held up: the longer it goes on, the tighter a gap the driver takes (LaneCommit, by aggression).
        _passWaitSeconds += dt;
        float here = CentreDistanceOnTrack;
        if (ovalLane == Draftmaster.Tracks.OvalLanes.Lane.Ideal)
        {
            // From the ideal: out to a side lane, the one further from where the car being passed is (more room
            // between the doors on the way past), or the other if that one has no room.
            float aheadLat = _trainAhead != null ? _trainAhead.CarLateral : LaneLateralAt(ovalLane, here);
            var first = Mathf.Abs(LaneLateralAt(Draftmaster.Tracks.OvalLanes.Lane.Outside, here) - aheadLat)
                        >= Mathf.Abs(LaneLateralAt(Draftmaster.Tracks.OvalLanes.Lane.Inside, here) - aheadLat)
                ? Draftmaster.Tracks.OvalLanes.Lane.Outside : Draftmaster.Tracks.OvalLanes.Lane.Inside;
            var second = first == Draftmaster.Tracks.OvalLanes.Lane.Outside
                ? Draftmaster.Tracks.OvalLanes.Lane.Inside : Draftmaster.Tracks.OvalLanes.Lane.Outside;
            if (!TryStartPass(first, here, v)) TryStartPass(second, here, v);
            return;
        }
        // From the Inside lane: out to the Outside lane - or to the ideal, where that pairs with the Inside lane and so
        // is the lane beside it.
        TryStartPass(ovalLane == Draftmaster.Tracks.OvalLanes.Lane.Inside
            ? (IdealPairsWithInside ? Draftmaster.Tracks.OvalLanes.Lane.Ideal : Draftmaster.Tracks.OvalLanes.Lane.Outside)
            : Draftmaster.Tracks.OvalLanes.Lane.Inside, here, v);
    }

    bool TryStartPass(Draftmaster.Tracks.OvalLanes.Lane target, float here, float v)
    {
        var spec = OvalPass.Spec;
        float laneSpacing = Mathf.Abs(LaneLateralAt(target, here) - LaneLateralAt(ovalLane, here));
        if (laneSpacing < 1f) return false;   // the road is too narrow for two lanes here
        if (!CornerAllowsLaneChange(v, Draftmaster.Sim.LaneChange.MoveDuration(spec, laneSpacing), spec.maxCornerAccel)) return false;
        float share = Draftmaster.Sim.LaneCommit.Tighten(1f, Mathf.Max(spec.abortShare + 0.05f, aiPassTightestShare),
                                                         Draftmaster.Sim.LaneCommit.Eagerness(_passWaitSeconds, laneAggression01));
        if (!OvalPass.TargetLaneClear(this, target, TrainGap, share)) return false;
        if (!CrossedLaneClear(target, TrainGap, share)) return false;
        BeginLaneMove(target, _trainAhead, false);
        _passWaitSeconds = 0f;
        return true;
    }

    // A move straight across the Middle lane (Inside <-> Outside) passes through it: it must be clear too, not only the
    // lane the move ends in. With pairs and the start running Inside + Middle (2026-11-28) the Middle lane is used, and
    // two cars at the Texas green crossed it into a car there.
    bool CrossedLaneClear(Draftmaster.Tracks.OvalLanes.Lane target, float gapAhead, float share)
    {
        const Draftmaster.Tracks.OvalLanes.Lane Inside = Draftmaster.Tracks.OvalLanes.Lane.Inside,
                                                Outside = Draftmaster.Tracks.OvalLanes.Lane.Outside;
        bool across = ovalLane == Inside && target == Outside || ovalLane == Outside && target == Inside;
        if (!across || _middleLaneLine == null) return true;
        // Only cars that hold the Middle lane or are moving into or out of it - not anyone whose line happens to pass
        // over it (the ideal runs through the Middle lane in every turn, and counting it blocked every pass).
        float len = TrackLength, myD = CentreDistanceOnTrack;
        if (len <= 0f) return true;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null || d == this || !d.isActiveAndEnabled || PitRoad.IsDrivingDown(d) || !d.LaneFollowing) continue;
            bool inMiddle = d.ovalLane == Draftmaster.Tracks.OvalLanes.Lane.Middle
                            || d.LaneChanging && d._laneFrom == Draftmaster.Tracks.OvalLanes.Lane.Middle;
            if (!inMiddle) continue;
            float along = Mathf.Repeat(d.CentreDistanceOnTrack - myD + len * 0.5f, len) - len * 0.5f;
            if (along > -crossMiddleRoomMetres && along < crossMiddleRoomMetres + Mathf.Max(0f, Mathf.Min(gapAhead, 30f)) * share)
                return false;
        }
        return true;
    }

    // Into the lane the player chose (forcedOvalLane), once the corner allows the sideways move and the lane has room.
    // Until then the car stays where it is and the next step asks again.
    //
    // `committed`: the player's own pick (not the fold onto the ideal and back). It goes for a gap that is there at
    // once even when it is close, and the longer it waits the tighter the gap and the further into a turn it will go
    // (Draftmaster.Sim.LaneCommit, by the driver's aggression). Held up by a car level with it in that lane - which
    // runs the same speed, so no gap ever comes - it lifts to drop in behind it (_huntCapMps, read by StepTrain).
    void TryStartChosenLane(Draftmaster.Tracks.OvalLanes.Lane target, bool checkCorner = true, bool committed = false)
    {
        var spec = OvalPass.Spec;
        float here = CentreDistanceOnTrack;
        float spacing = Mathf.Abs(LaneLateralAt(target, here) - LaneLateralAt(ovalLane, here));
        float eager = committed ? Draftmaster.Sim.LaneCommit.Eagerness(_chosenWaitSeconds, laneAggression01) : 0f;
        float room = committed ? Draftmaster.Sim.LaneCommit.Tighten(playerLaneRoomMetres, playerLaneTightRoomMetres, eager)
                               : playerLaneRoomMetres;
        if (spacing > 0.05f)
        {
            float dt = Time.fixedDeltaTime;
            if (committed) _chosenWaitSeconds += dt;
            float v = OvalTrain.SpeedOf(this);
            float cornerAccel = committed ? Draftmaster.Sim.LaneCommit.Tighten(spec.maxCornerAccel, playerLaneCornerAccelMax, eager)
                                          : spec.maxCornerAccel;
            var moveSpec = spec;
            moveSpec.maxLateralSpeed *= playerLaneSpeedScale;
            moveSpec.lateralAccel *= playerLaneSpeedScale;
            bool cornerOk = !checkCorner || CornerAllowsLaneChange(v, Draftmaster.Sim.LaneChange.MoveDuration(moveSpec, spacing), cornerAccel);
            bool roomOk = PlayerLaneHasRoom(target, room, out float blockAlong, out float blockMps);
            if (!roomOk && committed)
            {
                _chosenBlockedSeconds += dt;
                if (_chosenBlockedSeconds >= Draftmaster.Sim.LaneCommit.HuntAfterSeconds(laneAggression01))
                    _huntCapMps = Draftmaster.Sim.LaneCommit.GapHuntCap(blockAlong, blockMps, v,
                        Draftmaster.Sim.LaneCommit.Tighten(playerLaneHuntLiftMps.x, playerLaneHuntLiftMps.y, eager));
            }
            else _chosenBlockedSeconds = 0f;
            if (!cornerOk || !roomOk) return;
        }
        LeaveStartLaneForPick();
        BeginLaneMove(target, null, false);
        _laneMoveByPlayer = true;
        _playerMoveRoom = room;
        _chosenWaitSeconds = 0f;
        _chosenBlockedSeconds = 0f;
    }

    // Toward the Inside lane for a car called in to pit: only into a gap that makes nobody lift, off the turns, easing a
    // little at most to find one (Draftmaster.Sim.PitLaneMove). Asked again every step; not down there by the pit entry,
    // the stop is waved off and it comes round again.
    void TryStartPitLane(Draftmaster.Tracks.OvalLanes.Lane target)
    {
        float here = CentreDistanceOnTrack;
        float spacing = Mathf.Abs(LaneLateralAt(target, here) - LaneLateralAt(ovalLane, here));
        float share = Draftmaster.Sim.PitLaneMove.RoomShare(pitLaneUrgency01);
        if (spacing > 0.05f)
        {
            float v = OvalTrain.SpeedOf(this);
            if (!OvalPass.TargetLaneClear(this, target, 0f, share, true))
            {
                if (PlayerLaneHasRoom(target, PitHuntLookMetres, out float blockAlong, out float blockMps)) return;
                _huntLiftMps = Draftmaster.Sim.PitLaneMove.LiftMps(pitLaneUrgency01);
                _huntCapMps = Draftmaster.Sim.LaneCommit.GapHuntCap(blockAlong, blockMps, v, _huntLiftMps);
                return;
            }
            var spec = OvalPass.Spec;
            float cornerAccel = Draftmaster.Sim.LaneCommit.Tighten(spec.maxCornerAccel, playerLaneCornerAccelMax, pitLaneUrgency01);
            spec.maxLateralSpeed *= playerLaneSpeedScale;
            spec.lateralAccel *= playerLaneSpeedScale;
            if (!CornerAllowsLaneChange(v, Draftmaster.Sim.LaneChange.MoveDuration(spec, spacing), cornerAccel)) return;
        }
        LeaveStartLaneForPick();
        BeginLaneMove(target, null, false);
        _laneMoveByPlayer = true;
        _pitMoveShare = share;
    }

    const float PitHuntLookMetres = 20f;   // m either way: a car in the lane further off than this is not one to ease for

    // The ideal is out beyond the Middle lane here, so the way from it to the Inside lane is across the Middle.
    bool IdealOutsideTheMiddle(float here)
    {
        float inside = LaneLateralAt(Draftmaster.Tracks.OvalLanes.Lane.Inside, here);
        return Mathf.Abs(LaneLateralAt(Draftmaster.Tracks.OvalLanes.Lane.Ideal, here) - inside)
               > Mathf.Abs(LaneLateralAt(Draftmaster.Tracks.OvalLanes.Lane.Middle, here) - inside) + 1f;
    }

    // Whether the player's chosen lane gives way to the ideal here: off a turn, nobody level with the car, no car close
    // by whose lane the ideal runs into, and the next turn far enough ahead for the move back into the chosen lane to
    // land by turn-in (chosenLaneTurnInMarginMetres early) - plus chosenLaneMinIdealSeconds on the ideal before
    // leaving the lane, so a short chute is not a twitch out and back. A fold under way turns back early if the turn
    // comes up first (StepLaneChange, ChosenFoldMustTurnBack).
    bool _chosenFolded;   // on (or moving onto) the ideal by its own fold from the player's chosen lane
    bool ChosenLaneFoldsToIdeal()
    {
        const Draftmaster.Tracks.OvalLanes.Lane Ideal = Draftmaster.Tracks.OvalLanes.Lane.Ideal;
        // The Middle pick holds the Middle lane all the way round: from there the ideal down a straight is a flick out
        // toward the wall and back, not a line worth taking.
        if (forcedOvalLane == Ideal || forcedOvalLane == Draftmaster.Tracks.OvalLanes.Lane.Middle || _cornerMask == null) return false;
        float here = CentreDistanceOnTrack;
        if (InCornerAt(here)) return false;
        float window = ovalLane == Ideal ? alongsideEnterMetres : alongsideClearMetres;   // as StepPairLanes
        if (OvalPass.FindAlongside(this, window, s_beside, 2) > 0) return false;
        if (TryFindConvergingNeighbour(out _, out _)) return false;
        float v = OvalTrain.SpeedOf(this);
        float back = ChosenLaneMoveSeconds(here) * v + chosenLaneTurnInMarginMetres;
        float clear = ovalLane == Ideal ? back : back + chosenLaneMinIdealSeconds * v;
        return DistanceToNextCorner(here, clear + 10f) > clear;
    }

    // A move between the player's chosen lane and the ideal here, at the player's quicker lane-change rate.
    float ChosenLaneMoveSeconds(float here)
    {
        var spec = OvalPass.Spec;
        spec.maxLateralSpeed *= playerLaneSpeedScale;
        spec.lateralAccel *= playerLaneSpeedScale;
        float spacing = Mathf.Abs(LaneLateralAt(forcedOvalLane, here) - LaneLateralAt(Draftmaster.Tracks.OvalLanes.Lane.Ideal, here));
        return Draftmaster.Sim.LaneChange.MoveDuration(spec, Mathf.Max(spacing, 1f));
    }

    // Mid-fold from the player's chosen lane onto the ideal, with the next turn closer than the way back from here.
    bool ChosenFoldMustTurnBack()
    {
        if (!_laneMoveByPlayer || _laneAborting || forcedOvalLane == Draftmaster.Tracks.OvalLanes.Lane.None
            || ovalLane != Draftmaster.Tracks.OvalLanes.Lane.Ideal || _laneFrom != forcedOvalLane) return false;
        float here = CentreDistanceOnTrack;
        float need = _laneP * ChosenLaneMoveSeconds(here) * OvalTrain.SpeedOf(this) + chosenLaneTurnInMarginMetres;
        return DistanceToNextCorner(here, need + 10f) <= need;
    }

    // Metres to the next turn ahead (InCornerAt), looked for in 10 m steps up to `maxLook`; maxLook if none.
    float DistanceToNextCorner(float here, float maxLook)
    {
        for (float ahead = 10f; ahead < maxLook; ahead += 10f)
            if (InCornerAt(here + ahead)) return ahead;
        return maxLook;
    }

    // The player's pick: room for the car in `target` - nobody in that lane's line within `room` m ahead or behind
    // (centre to centre). Any gap the car fits is enough; the AI's own moves use OvalPass.TargetLaneClear. When there
    // is not, the nearest car in the way: how far along (+ ahead) and how fast (m/s).
    bool PlayerLaneHasRoom(Draftmaster.Tracks.OvalLanes.Lane target, float room, out float blockAlong, out float blockMps)
    {
        blockAlong = 0f;
        blockMps = 0f;
        float len = TrackLength;
        if (len <= 0f) return false;
        bool clear = true;
        float nearest = float.MaxValue;
        float myD = CentreDistanceOnTrack;
        float targetLat = LaneLateralAt(target, myD);
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null || d == this || !d.isActiveAndEnabled || PitRoad.IsDrivingDown(d)) continue;
            if (System.Math.Abs(d.TrackLength - len) > 0.5f) continue;
            bool inTarget = d.LaneFollowing && (d.ovalLane == target || (d.LaneChanging && d._laneFrom == target))
                            || Mathf.Abs(d.CarLateral - targetLat) < OvalTrain.CorridorWidth;
            if (!inTarget) continue;
            float along = Mathf.Repeat(d.CentreDistanceOnTrack - myD + len * 0.5f, len) - len * 0.5f;
            if (Mathf.Abs(along) >= room) continue;
            clear = false;
            if (Mathf.Abs(along) < nearest)
            {
                nearest = Mathf.Abs(along);
                blockAlong = along;
                blockMps = OvalTrain.SpeedOf(d);
            }
        }
        return clear;
    }

    void BeginLaneMove(Draftmaster.Tracks.OvalLanes.Lane target, SplineDriver passing, bool split)
    {
        _laneFrom = ovalLane;
        ovalLane = target;
        _laneP = 0f;
        _laneRate = 0f;
        _laneAborting = false;
        _laneSplit = split;
        _laneMoveByPlayer = false;
        _pitMoveShare = 0f;
        if (passing != null) { _pairPassing = passing; _pairPassTimer = 0f; }
        else if (target == Draftmaster.Tracks.OvalLanes.Lane.Ideal) _pairPassing = null;
        LaneChanging = true;
        LaneChangePassing = passing;
        LaneChangesStarted++;
    }

    // Single file on the ideal; two abreast on the Inside / Outside lanes; three abreast on Inside / Middle / Outside
    // (idealWhenSingleFile). Cars are ranked across the track - the one nearest the infield takes Inside, the one
    // furthest out Outside, any between Middle - so the moves never cross. Through a turn a car holds the lane it is
    // in; off it, once nobody is level with it, it folds back onto the ideal (which down a straight is the Outside line
    // itself), so a straight carries one, two or three lines as the field happens to be. True when it started a move
    // this step.
    static readonly List<OvalPass.Beside> s_beside = new();

    // The two lanes a pair of cars side by side run in: inner (the one nearer the infield takes it) and outer. Picked
    // from the two cars themselves, so both work out the same answer and the same two cars always split the same way
    // (no flip-flopping as they swap round) while pairs across the field vary. Beside a car with no lane - a human
    // driving, a wreck - always the widest split, Inside + Outside.
    void PairLanes(OvalPass.Beside other, out Draftmaster.Tracks.OvalLanes.Lane inner, out Draftmaster.Tracks.OvalLanes.Lane outer)
    {
        inner = Draftmaster.Tracks.OvalLanes.Lane.Inside;
        outer = Draftmaster.Tracks.OvalLanes.Lane.Outside;
        if (other.car == null || other.lane == Draftmaster.Tracks.OvalLanes.Lane.None || _middleLaneLine == null) return;
        int a = GetInstanceID(), b = other.car.GetInstanceID();
        if (a > b) (a, b) = (b, a);
        uint h = unchecked((uint)a * 2654435761u ^ (uint)b * 2246822519u);
        h ^= h >> 15;
        h = unchecked(h * 2246822519u);
        h ^= h >> 13;
        float u = (h % 10000u) / 10000f;
        if (u < pairInsideOutsideShare) return;
        if (u < pairInsideOutsideShare + (1f - pairInsideOutsideShare) * 0.5f) outer = Draftmaster.Tracks.OvalLanes.Lane.Middle;
        else inner = Draftmaster.Tracks.OvalLanes.Lane.Middle;
    }

    // The lane next toward the infield of / away from a side lane: None past the edge (or for the ideal, which crosses them).
    static Draftmaster.Tracks.OvalLanes.Lane LaneInsideOf(Draftmaster.Tracks.OvalLanes.Lane lane) =>
        lane == Draftmaster.Tracks.OvalLanes.Lane.Outside ? Draftmaster.Tracks.OvalLanes.Lane.Middle
        : lane == Draftmaster.Tracks.OvalLanes.Lane.Middle ? Draftmaster.Tracks.OvalLanes.Lane.Inside
        : Draftmaster.Tracks.OvalLanes.Lane.None;

    static Draftmaster.Tracks.OvalLanes.Lane LaneOutsideOf(Draftmaster.Tracks.OvalLanes.Lane lane) =>
        lane == Draftmaster.Tracks.OvalLanes.Lane.Inside ? Draftmaster.Tracks.OvalLanes.Lane.Middle
        : lane == Draftmaster.Tracks.OvalLanes.Lane.Middle ? Draftmaster.Tracks.OvalLanes.Lane.Outside
        : Draftmaster.Tracks.OvalLanes.Lane.None;

    // The cars level with us (OvalPass.FindAlongside, the nearest two, into s_beside). Not the ones nose to tail with us in
    // our own lane: a car settled in a train at 9 m took those for cars beside it and split off into the next lane.
    int FindBeside(float window)
    {
        if (IdealPairsWithInside) return OvalPass.FindAlongside(this, window, s_beside, 2);
        OvalPass.FindAlongside(this, window, s_beside, 8);
        for (int i = s_beside.Count - 1; i >= 0; i--)
            if (s_beside[i].lane == ovalLane && Draftmaster.Sim.LaneSplit.InLine(s_beside[i].along, s_beside[i].lateral - CarLateral))
                s_beside.RemoveAt(i);
        if (s_beside.Count > 2) s_beside.RemoveRange(2, s_beside.Count - 2);
        return s_beside.Count;
    }

    static readonly List<OvalPass.Beside> s_splitCars = new();
    static readonly List<Draftmaster.Sim.LaneSplit.Near> s_splitNear = new();
    static readonly float[] s_splitLanes = new float[3];
    static readonly Draftmaster.Tracks.OvalLanes.Lane[] SplitLanes =
        { Draftmaster.Tracks.OvalLanes.Lane.Inside, Draftmaster.Tracks.OvalLanes.Lane.Middle, Draftmaster.Tracks.OvalLanes.Lane.Outside };

    // The lane a move made at once goes to: `wanted`, or another if someone is in it (Draftmaster.Sim.LaneSplit). Not where
    // the field runs in packs on Inside + the ideal (IdealPairsWithInside), which has no Middle line to go to.
    Draftmaster.Tracks.OvalLanes.Lane FreeSplitLane(Draftmaster.Tracks.OvalLanes.Lane wanted, float here)
    {
        int want = System.Array.IndexOf(SplitLanes, wanted);
        if (want < 0 || _middleLaneLine == null || IdealPairsWithInside) return wanted;
        const float LookMetres = 40f;
        OvalPass.FindAlongside(this, LookMetres, s_splitCars, 16);
        s_splitNear.Clear();
        for (int i = 0; i < s_splitCars.Count; i++)
        {
            var o = s_splitCars[i];
            bool sideLane = System.Array.IndexOf(SplitLanes, o.lane) >= 0;
            s_splitNear.Add(new Draftmaster.Sim.LaneSplit.Near
            {
                along = o.along,
                lateral = o.lateral,
                line = sideLane ? LaneLateralAt(o.lane, here) : float.NaN,
                mps = o.car != null ? OvalTrain.SpeedOf(o.car) : o.mps,
            });
        }
        for (int i = 0; i < SplitLanes.Length; i++) s_splitLanes[i] = LaneLateralAt(SplitLanes[i], here);
        return SplitLanes[Draftmaster.Sim.LaneSplit.Pick(s_splitLanes, want, CarLateral, OvalTrain.SpeedOf(this), s_splitNear)];
    }

    bool StepPairLanes()
    {
        const Draftmaster.Tracks.OvalLanes.Lane Ideal = Draftmaster.Tracks.OvalLanes.Lane.Ideal,
                                                Inside = Draftmaster.Tracks.OvalLanes.Lane.Inside,
                                                Middle = Draftmaster.Tracks.OvalLanes.Lane.Middle,
                                                Outside = Draftmaster.Tracks.OvalLanes.Lane.Outside;
        float window = ovalLane == Ideal ? alongsideEnterMetres : alongsideClearMetres;
        int beside = FindBeside(window);
        float side = _laneInsideSide;
        float here = CentreDistanceOnTrack;

        if (beside > 0)
        {
            float myIn = CarLateral * side;   // how far toward the infield
            int rank = 0;   // cars level with us that are further toward the infield
            bool insideTaken = false, outsideTaken = false;
            for (int i = 0; i < beside; i++)
            {
                var o = s_beside[i];
                if (o.lateral * side > myIn) rank++;
                if (o.lane == Inside) insideTaken = true;
                if (o.lane == Outside) outsideTaken = true;
            }
            int count = beside + 1;
            Draftmaster.Tracks.OvalLanes.Lane target = rank == 0 ? Inside : rank == count - 1 ? Outside : Middle;
            if (count == 2)
            {
                // Two abreast: the pair's two lanes (PairLanes - Inside + Outside, Inside + Middle or Middle + Outside),
                // the one nearer the infield the inner of them. A car already in one of the pair's lanes keeps it
                // while the car beside it is not in it too (the pair is already split), whichever of them is nearer
                // the infield this instant.
                PairLanes(s_beside[0], out var inner, out var outer);
                target = rank == 0 ? inner : outer;
                if (ovalLane != Ideal && (ovalLane == inner || ovalLane == outer) && s_beside[0].lane != ovalLane) target = ovalLane;
                // Never the lane the car beside already holds: it keeps a lane of the pair it is in (above, from its own
                // side), so a pair hashed Middle + Outside with the car further out already in the Middle sent the car
                // on the ideal inside it into the Middle too - at once, being on the ideal - and across into its door
                // (Texas turn 3, 2026-12-21: Gragson into Grala, Haley into Ware, both full-course cautions). The lane
                // on my side of theirs instead.
                var theirs = s_beside[0].lane;
                if (target == theirs)
                {
                    var mySide = rank == 0 ? LaneInsideOf(theirs) : LaneOutsideOf(theirs);
                    if (mySide != Draftmaster.Tracks.OvalLanes.Lane.None) target = mySide;
                }
            }
            // Where the ideal and the Inside lane are a pair of their own (IdealPairsWithInside), a car on the ideal
            // with one inside it stays put: the two are already side by side on two lanes.
            if (count == 2 && ovalLane == Ideal && target == Outside && IdealPairsWithInside) return false;
            if (target == ovalLane) return false;
            // Is staying where we are a risk: a car beside us in our lane, or on a line within a car's width and a
            // little of ours? Then the move is made at once, even mid-corner, and never turned back. A car on the
            // ideal always moves: the ideal crosses the side lanes. Otherwise (two abreast on Middle + a side lane,
            // say) it is only tidying up into the Inside / Outside pair, made off the turn when the lane has room.
            float myLine = LaneLateralAt(ovalLane, here);
            bool urgent = ovalLane == Ideal;
            for (int i = 0; i < beside && !urgent; i++)
            {
                var o = s_beside[i];
                if (o.lane == ovalLane || Mathf.Abs(o.lateral - myLine) < OvalTrain.LineClearance) urgent = true;
            }
            if (urgent)
            {
                target = FreeSplitLane(target, here);
                if (target == ovalLane) return false;
                BeginLaneMove(target, null, true);
                return true;
            }
            if (_laneCooldown > 0f || TrainEmergency || InCornerAt(here) || !MayMoveAfterGreen()) return false;
            var tidy = OvalPass.Spec;
            float move = Mathf.Abs(LaneLateralAt(target, here) - myLine);
            float vt = OvalTrain.SpeedOf(this);
            if (!CornerAllowsLaneChange(vt, Draftmaster.Sim.LaneChange.MoveDuration(tidy, move), tidy.maxCornerAccel)) return false;
            if (!OvalPass.TargetLaneClear(this, target, 0f, tidy.abortShare)) return false;
            if (!CrossedLaneClear(target, 0f, tidy.abortShare)) return false;
            BeginLaneMove(target, null, false);
            return true;
        }

        if (ovalLane == Ideal)
        {
            _pairPassing = null;
            // Not level with anyone, but close to a car whose lane the ideal is about to run into (turning in off a
            // straight, where the ideal leaves the Outside line for the apex with a car just behind on the Inside):
            // take the side lane now, while it is still the line we are on, rather than dive across its nose.
            if (TryFindConvergingNeighbour(out var theirLane, out float theirLat))
            {
                Draftmaster.Tracks.OvalLanes.Lane keep = theirLane == Inside ? Outside
                    : theirLane == Outside ? Inside
                    : CarLateral * side < theirLat * side ? Outside : Inside;
                BeginLaneMove(FreeSplitLane(keep, here), null, true);
                return true;
            }
            return false;
        }
        // Out of line on a pass: stay out until we are clear ahead of the car being passed (or the pass has stalled
        // for pairPassGiveUpSeconds, or it has dropped out of reach).
        if (_pairPassing != null)
        {
            _pairPassTimer += Time.fixedDeltaTime;
            float along = Mathf.Repeat(_pairPassing.CentreDistanceOnTrack - CentreDistanceOnTrack + _mainLength * 0.5f, _mainLength)
                          - _mainLength * 0.5f;
            bool still = _pairPassing.isActiveAndEnabled && !PitRoad.IsDrivingDown(_pairPassing)
                         && along > -alongsideClearMetres && along < 80f && _pairPassTimer < pairPassGiveUpSeconds;
            if (still) return false;
            _pairPassing = null;
        }
        if (_laneCooldown > 0f || TrainEmergency || !MayMoveAfterGreen()) return false;
        if (TryFindConvergingNeighbour(out _, out _, true)) return false;
        var spec = OvalPass.Spec;
        float spacing = Mathf.Abs(LaneLateralAt(Ideal, here) - LaneLateralAt(ovalLane, here));
        // Single file again: back onto the ideal where the ideal crosses this car's lane - a step of a few tens of cm,
        // after which the car simply follows the ideal's own track-out. The ideal swings from the apex to the outside
        // and back every turn, so it crosses every lane; at a turn exit it leaves the Inside lane right at the end of
        // the turn. A timed move begun off the turn instead was an S-bend added on top - a flick right at every turn
        // exit and back (Josh, 2026-11-28: "a really noticeable right steering motion when exiting the turns").
        if (spacing <= idealFoldCrossMetres)
        {
            if (!OvalPass.TargetLaneClear(this, Ideal, 0f, spec.abortShare)) return false;
            BeginLaneMove(Ideal, null, false);
            return true;
        }
        // Otherwise (left out of line mid-straight, say) the timed move - but never through a turn, and not in the
        // stretch after a turn exit, where the ideal is still tracking out and the crossing above comes first.
        if (InCornerAt(here)) return false;
        for (float back = 10f; back <= idealFoldExitClearMetres; back += 10f)
            if (InCornerAt(here - back)) return false;
        if (spacing > 0.05f)
        {
            float v = OvalTrain.SpeedOf(this);
            if (!CornerAllowsLaneChange(v, Draftmaster.Sim.LaneChange.MoveDuration(spec, spacing), spec.maxCornerAccel)) return false;
            if (!OvalPass.TargetLaneClear(this, Ideal, 0f, spec.abortShare)) return false;
        }
        BeginLaneMove(Ideal, null, false);
        return true;
    }

    // A lane car close by (within convergeCloseMetres along) in a side lane whose line is apart from the ideal here
    // but meets it within convergeLookMetres / convergeLookSeconds - a car the ideal would carry us into. Not one on the
    // ideal's own line already: that is a car in our train, not one beside us.
    //
    // folding: asked by a car still in a side lane, about to move onto the ideal. It cannot pick another lane until that
    // move has landed, so a car the two are closing on counts from further off. Two identical cautions at Texas turn 1
    // (phone, 2027-01-02): a car in the Middle 9 m behind a slower one on the Inside folded onto the ideal, and drew level
    // as the ideal came down across the Inside lane (Bell into McDowell, van Gisbergen into Buescher).
    bool TryFindConvergingNeighbour(out Draftmaster.Tracks.OvalLanes.Lane lane, out float lateral, bool folding = false)
    {
        lane = Draftmaster.Tracks.OvalLanes.Lane.None;
        lateral = 0f;
        float len = TrackLength;
        if (len <= 0f || _idealLaneLine == null) return false;
        float myD = CentreDistanceOnTrack;
        float myV = OvalTrain.SpeedOf(this);
        float look = Mathf.Max(convergeLookMetres, myV * convergeLookSeconds);
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null || d == this || !d.isActiveAndEnabled || PitRoad.IsDrivingDown(d) || !d.LaneFollowing) continue;
            if (System.Math.Abs(d.TrackLength - len) > 0.5f) continue;
            var theirs = d.ovalLane;
            if (theirs == Draftmaster.Tracks.OvalLanes.Lane.None || theirs == Draftmaster.Tracks.OvalLanes.Lane.Ideal) continue;
            float along = Mathf.Repeat(d.CentreDistanceOnTrack - myD + len * 0.5f, len) - len * 0.5f;
            float closing = folding ? Mathf.Max(0f, along >= 0f ? myV - OvalTrain.SpeedOf(d) : OvalTrain.SpeedOf(d) - myV) : 0f;
            if (Mathf.Abs(along) >= convergeCloseMetres + closing * convergeLookSeconds) continue;
            float from = myD + Mathf.Min(0f, along);
            if (Mathf.Abs(LaneLateralAt(Draftmaster.Tracks.OvalLanes.Lane.Ideal, from) - LaneLateralAt(theirs, from)) < OvalTrain.LineClearance
                || Mathf.Abs(LaneLateralAt(Draftmaster.Tracks.OvalLanes.Lane.Ideal, myD) - LaneLateralAt(theirs, myD)) < OvalTrain.LineClearance)
                continue;   // one line already: a train
            if (!OvalTrain.LinesMeet(this, Draftmaster.Tracks.OvalLanes.Lane.Ideal, d, myD, myD + look)) continue;
            lane = theirs;
            lateral = d.CarLateral;
            return true;
        }
        return false;
    }

    // Lays the line, curvature and speed plan for ovalLane now if it has changed since they were last laid (otherwise
    // it happens at the start of the next physics step). OvalLaneDirector calls it to read the new lane's line.
    public void RelayLaneNow()
    {
        if (ovalLane == _builtLane || _mainSamples == null || _mainSamples.Count < 2) return;
        BuildLateralProfile();
        BuildCurvatureProfile();
        BuildSpeedProfile();
    }

    // Takes the car off its oval lane (OvalLaneDirector, off the green - a caution) without moving it: lays the car's own
    // line now and returns the tactical offset (m) that keeps it exactly where it was last placed across the road, for
    // whoever drives it next to adopt (FormationController / AIRacingBehaviour .TakeLateral). NaN when there is no
    // on-lane place to keep (not lane-following, on pit road or the apron, never placed): the lane just goes.
    //
    // Dropped as it was, the line stepped from the lane onto the car's racing line (on a straight the ideal runs the
    // Outside line) and the caution brain took up the racing brain's tactical offset, which a lane car never drives - for
    // the player's Auto car, up to the lane pick's 3.2 m toward the lane it had picked. A car held on the Inside lane
    // with Outside picked jumped across to the Outside lane the moment the caution came out (Josh, 2026-11-29; Texas
    // sim: 26.5 m/s across the road, the whole lane field 35-47 - AutoPlayerFlagSimTests).
    public float ReleaseOvalLaneInPlace()
    {
        bool keep = LaneFollowing && !_onPit && _hasPrevLateral && !_apronEntryActive && _apronExitBlend <= 0f
                    && _pitApproachBlend <= 0f;
        float before = _prevLateral;
        ovalLane = Draftmaster.Tracks.OvalLanes.Lane.None;
        if (LaneChanging) EndLaneChange();
        RelayLaneNow();
        if (!keep || LaneFollowing) return float.NaN;
        // Place seeds the line's low-pass on the new line, so nothing of the old lane drags the car after it.
        _hasLineSmoothed = false;
        float placeDistance = _distance + _collisionLongitudinal;
        return before - (lateralOffset + LateralAt(placeDistance) + _collisionLateral + _mergeLatBias);
    }

    // Starts the placed line's low-pass (cornerSmoothing) cold on the line as laid now. OvalLaneDirector calls it on a
    // handover: it measures the car's offset off the new lane's RAW line, and Place adds that offset to the SMOOTHED
    // line - which still sat on the old line, so the gap between the two was counted twice and the car stepped ~1.8 m
    // sideways the moment a lane was handed to a car just up off the apron (Texas back straight, 2026-11-29).
    // Not while the car still has a start lane in play: the green's start-lane bridge reseeds the low-pass itself
    // (StartLaneBridging), and reseeding at the green handover too reshuffled the whole two-wide launch.
    public void ReseedLineSmoothing()
    {
        if (_startSide == 0) _hasLineSmoothed = false;
    }

    // Which side of travel the infield is (-1 left, +1 right), from the lanes themselves: the inside lane is the
    // one further toward it.
    public float LaneInsideSide => _laneInsideSide;

    void EndLaneChange()
    {
        LaneChanging = false;
        LaneChangePassing = null;
        _laneAborting = false;
        _laneP = 1f;
        _laneRate = 0f;
        _laneCooldown = OvalPass.Spec.cooldownSeconds;
        _passAdvantage = 0f;
    }

    // Whether the road over the next `seconds` at `speedMps` corners gently enough to move across on: the most
    // cornering load (curvature x speed squared) on the driven line there, under `maxAccel`.
    bool CornerAllowsLaneChange(float speedMps, float seconds, float maxAccel)
    {
        if (_curvatureProfile == null || _mainSamples == null || _mainLength <= 0f) return false;
        float reach = Mathf.Max(10f, speedMps * seconds);
        float kMax = maxAccel / Mathf.Max(1f, speedMps * speedMps);
        for (float a = 0f; a <= reach; a += 5f)
        {
            float k = SampleAlongLine(_curvatureProfile, _distance + a, 0f);
            if (k > kMax) return false;
        }
        return true;
    }

    // Switches the driven line between the three oval lanes laid by the last full lane-car build. False when that
    // build no longer stands (see _laneSwapReady), and the caller builds in full.
    bool SwapLaneLine()
    {
        if (!_laneSwapReady || ovalLane == Draftmaster.Tracks.OvalLanes.Lane.None) return false;
        if (!ReferenceEquals(_laneSwapSamples, _mainSamples) || _laneSwapAiLanes != TrackConditions.AiLanes
            || _laneSwapPack != TrackConditions.AiPackRacing) return false;
        var lane = LaneLine(ovalLane);
        if (lane == null || _lateralProfile == null || lane.Length != _lateralProfile.Length) return false;
        _builtLane = ovalLane;
        LaneFollowing = true;
        TrainedLineInUse = ovalLane == Draftmaster.Tracks.OvalLanes.Lane.Ideal && _laneSwapTrainedInUse;
        _lateralProfile = (float[])lane.Clone();
        return true;
    }
}
