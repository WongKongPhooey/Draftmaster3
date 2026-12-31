using Draftmaster.Sim;
using UnityEngine;

// Handovers: who has the car, taking it over where it is, and the merge back to its line.
public partial class SplineDriver
{
    // Lateral (m) the pit-exit merge is still carrying and easing out — part of LateralOnTrack, but temporary.
    public float MergeLateralBias => _mergeLatBias;

    public bool MovedByModel => externalMotionController;
    // The handovers. Whoever makes one switches the model itself (PlayerVehicleController, SplineInputDriver) on or off.
    public void HandToModel() => externalMotionController = true;
    public void HandToSpline() => externalMotionController = false;

    // Which system last put the car off its line (Docs/AI-Cleanup.md). Null: nobody, and the car stays as far off its line as it was left.
    readonly AIOffsetOwner _offsetOwner = new AIOffsetOwner();
    public float TacticalOffset => tacticalLateralOffset;
    public AISystem? TacticalOffsetOwner => _offsetOwner.System;
    // The system driving the car moves it, each step. Not heard while the car is with one that outranks it.
    public void SetTacticalOffset(AISystem by, float offset)
    {
        if (_offsetOwner.Set(by)) tacticalLateralOffset = offset;
    }
    // A handover: `to` has the car from here, whoever had it, and carries on from the offset it is at.
    public float HandTacticalOffset(AISystem to)
    {
        _offsetOwner.HandTo(to);
        return tacticalLateralOffset;
    }
    // ...or from `offset`: its line has changed under it, or it is put back on it.
    public void HandTacticalOffset(AISystem to, float offset)
    {
        _offsetOwner.HandTo(to);
        tacticalLateralOffset = offset;
    }
    // A handover onto pit road: as far off its line as the car is becomes its pit-road lateral, so it comes in from
    // where it is across the road. False when it was on its line.
    public bool HandTacticalOffsetToPitRoad(AISystem to)
    {
        bool off = Mathf.Abs(tacticalLateralOffset) > 1e-4f;
        if (off) lateralOffset += tacticalLateralOffset;
        HandTacticalOffset(to, 0f);
        return off;
    }
    // Nobody is driving the car: it is left `offset` off its line.
    public void LeaveTacticalOffset(float offset = 0f)
    {
        _offsetOwner.Clear();
        tacticalLateralOffset = offset;
    }

    // The limits the systems driving this car have set. Which one it keeps to: AISpeedLimits, Docs/AI-Cleanup.md.
    readonly AISpeedLimits _speedLimits = new AISpeedLimits();
    // Braking (m/s²) the racing AI wants to take the run off a bumper it is nearly on (BumpDraft.CheckDecel); 0 = none.
    public float BumperCheckMps2 { get; set; }

    // The speed limit (mph) in force. float.MaxValue = none.
    public float SpeedLimitMph => _speedLimits.InForce(aiMaxSpeedMph);
    // One system's own limit, float.MaxValue if it has not set one. Each sets its own until it lets the car go (LetGo).
    public float SpeedLimitOf(AISystem which) => _speedLimits.Of(which);
    public void SetSpeedLimit(AISystem which, float mph) => _speedLimits.Set(which, mph);
    // A system lets the car go: the limit in force and the tactical offset are left as they are until another has it.
    public void LetGo(AISystem which)
    {
        _speedLimits.Clear(which, ref aiMaxSpeedMph);
        _offsetOwner.LetGo(which);
    }
    // The car changes hands: every system's limit is dropped, and it starts again from `mph`.
    public void ResetSpeedLimits(float mph = float.MaxValue)
    {
        _speedLimits.ClearAll();
        aiMaxSpeedMph = mph;
    }

    // The lane merge (pit road <-> track): the lateral (m) the car carries across the join, relative to the new
    // lane's line, run out to nothing along a Hermite S-curve by distance travelled on the new lane - starting at the
    // car's real offset AND at the slope it arrives with, so the path has no step and no kink. _mergeLatBias is its
    // value this step (MergeBiasAt), _mergeLength 0 = no merge running.
    float _mergeLatBias;
    float _mergeFrom;       // bias (m) at the join
    float _mergeTangent;    // Hermite start tangent: the bias's slope (m per m) at the join times _mergeLength
    float _mergeLength;     // m along the new lane the merge runs over
    float _mergeStart;      // lane distance of the join
    bool _mergeOnPit;       // which lane the merge runs on
    bool _mergeJustJoined;  // the join's own step: the turn-in yaw stays as seeded (the car has not moved on the lane yet)

    bool _startSeeded; // set by EngageFromCurrentPose so Start() doesn't clobber the seeded distance

    // Take over a free-driven car (e.g. the player's) without a teleport: rebuild the spline data, latch onto the
    // nearest point to the car's current world position, and continue at its current speed. Enable the component
    // first, then call this. Used by DriveModeController when handing the player's car to the AI.
    public void EngageFromCurrentPose(float startMph) => Engage(startMph, keepLane: false);

    // The same for a car this component is already the brain of (a racing AI car going into the caution's queue): it
    // knows whether it is on pit road. By where the car was, every car low on the track past the pit entry was on pit
    // road - out of a pack at 150 mph, down to the pit limit, with the field behind (Texas, 2026-12-07).
    public void EngageKeepingLane(float startMph) => Engage(startMph, keepLane: true);

    void Engage(float startMph, bool keepLane)
    {
        bool knownOnPit = _onPit, pitting = usePitLane;
        if (_mainSamples == null || _mainSamples.Count < 2) Rebuild();
        HandToSpline();

        // Latch onto whichever lane the car is physically ON. Taking over a car that's in the pit lane and forcing
        // it onto the main racing line would drive it straight through the pit wall (the crash). Not "nearer spline
        // wins": the pit lane runs alongside the main straight, so the main line just across the wall is often
        // geometrically closer than the pit centerline, which made the comparison pick the track and crash.
        // RejoinSplineContinuous then continues along the chosen lane; the normal auto-exit carries a pit-lane car
        // back onto the track at the pit-exit node.
        bool onPit = false;
        if (track != null && _pitSamples != null && _pitSamples.Count >= 2 && _pitLength > 0f)
        {
            // A car parked on the box lane (outside the pit ribbon) still counts as on the pit.
            float engageMax = track.HasPitBoxLane ? Mathf.Max(pitEngageLateralMax, Mathf.Abs(track.PitBoxLaneOuterLateral) + 0.5f) : pitEngageLateralMax;
            onPit = PitRoad.IsAlong(this, transform.position, startMph, engageMax, out _, out _);
        }
        if (keepLane) onPit = knownOnPit || (pitting && onPit);
        usePitLane = onPit;
        _onPit = onPit;
        _apronEntryActive = false;
        _apronExitBlend = 0f;
        ClearPitExitHold();

        // The way the car really points. This component is kinematic again by now, so RejoinSplineContinuous would
        // otherwise take the facing from CommandedHeadingDeg - stale, from wherever this spline last placed the car.
        var pvc = GetComponent<PlayerVehicleController>();
        float facingDeg = pvc != null ? pvc.HeadingDeg : transform.eulerAngles.z - angleOffsetDeg + (spriteFacesUp ? 90f : 0f);
        RejoinSplineContinuous(transform.position, facingDeg);
        float cap = vehicleInfo != null ? vehicleInfo.topSpeed : 200f;
        _currentMph = Mathf.Clamp(startMph, 0f, cap);
        speed = _currentMph * MphToMps;

        // The commanded pose is what a dynamic model's input driver (SplineInputDriver) seeds the car from on its
        // first step after it is enabled, and that step can run before this component's next Place(). Left as it
        // was, it still held the pose from the last time this spline drove - so every Auto toggle mid-race
        // teleported the player's car back to wherever the AI last handed it over. Seed it with where the car is.
        Vector3 carLocal = track != null ? track.transform.InverseTransformPoint(transform.position) : transform.position;
        CommandedLocalPos = new Vector2(carLocal.x, carLocal.y);
        CommandedHeadingDeg = facingDeg;
        CommandedSpeedMps = speed;
        externalActualSpeedMps = speed;
        _startSeeded = true;
    }

    // A car taken over standing on pit road (Auto with the car in its box): where it stands across pit road becomes
    // its pit-road lateral, so the way out is the pit brain's to plan (PitStopController.PullOutOfBox) rather than
    // EngageFromCurrentPose's rejoin merge - at most pitMergeMaxAngleDeg, ~100 m to cross from a box to the lane,
    // which in qualifying drove the player's car straight on into the car parked in the next box.
    public void AbsorbPitMergeIntoLateral()
    {
        if (!_onPit || !_mergeOnPit || !(_mergeLength > 0f)) return;
        bool joined = _mergeJustJoined;
        lateralOffset += MergeBiasAt(_distance);
        ClearMerge();
        _mergeJustJoined = joined;
    }

    // A racing-AI takeover mid-race (AIHandover.ToAI: Auto, a team switch): the car stays where it is across the
    // road and the AI's own lateral moves it from there. EngageFromCurrentPose merges the path from the car onto
    // line + tactical offset over a fixed run - a sweep across the road that the racing AI neither plans nor sees,
    // and that its way round a stopped car (laid relative to the line) fought for the whole run. At Texas, Auto
    // taking a car 7 m off the racing line on the way into Turn 1 swept it back across the road into the wreck it
    // was steering round (AutoStoppedCarSimTests). Folds the merge's standing offset into the tactical offset
    // instead; the arriving slope stays a merge, so the path still carries on through the join. Returns the
    // tactical offset for the AI to adopt (AIRacingBehaviour.TakeLateral). A lane car or one on pit road keeps the
    // merge: its lateral is owned by the lane (OvalLaneDirector hands a lane over from the car's lateral) or the pit.
    public float FoldMergeIntoTactical()
    {
        if (_onPit || LaneFollowing || StartLaneBridging || !(_mergeLength > 0f) || !_hasPrevLateral)
            return tacticalLateralOffset;
        float slope = _mergeTangent / _mergeLength;
        tacticalLateralOffset += _mergeFrom;
        // Whatever the road bounds clamp back off the new base (a car out on the run-off) is still merged in.
        BeginMerge(_prevLateral - MergeBaseLateralAt(_distance), slope);
        return tacticalLateralOffset;
    }

    // Land on the current lane (_onPit must already be set) at the point nearest worldNow — no teleport to the
    // lane start. The car carries on from where it really is AND the way it is really pointing: the gap to the new
    // lane's line becomes a merge (MergeBiasAt) that runs out along the road on an S-curve starting at the car's own
    // slope across the lane, and the turn-in yaw is seeded with its arriving facing. Used by both the pit-entry and
    // pit-exit transitions (and an AI takeover).
    //
    // Before (Texas 2026-11-10): the bias eased out at a fixed 2.5 m/s and the heading at 25 deg/s, so the path
    // kinked at the join (a kinematic car swung 18 m/s sideways in one step), and PathPointAhead - where the dynamic
    // AI steers - left the bias out altogether: at Texas's hand-drawn pit exit, 14 m below the racing line, the aim
    // point jumped 14 m up the track and the car darted across the road onto the line in about a second.
    void RejoinSplineContinuous(Vector3 worldNow, float? worldFacingDeg = null)
    {
        if (track == null || _mainSamples == null || _mainSamples.Count < 2) { _distance = 0f; return; }
        Vector2 localNow = track.transform.InverseTransformPoint(worldNow);

        // The facing the car arrives with, in the track's frame. A dynamic car is wherever its own model put it,
        // pointing where that left it - not where the brain's last commanded pose said. A takeover passes the
        // car's real facing in (EngageFromCurrentPose).
        bool hasFacing = _hasPrevLateral;
        float arrivingHeadingDeg = CommandedHeadingDeg;
        if (worldFacingDeg.HasValue)
        {
            arrivingHeadingDeg = worldFacingDeg.Value - track.transform.eulerAngles.z;
            hasFacing = true;
        }
        else if (externalMotionController)
        {
            arrivingHeadingDeg = transform.eulerAngles.z - angleOffsetDeg + (spriteFacesUp ? 90f : 0f) - track.transform.eulerAngles.z;
            hasFacing = true;
        }

        // worldNow is the car CENTRE, but _distance indexes the REAR-AXLE sample point — Place() builds the centre as
        // rearAxle + forward*rearAxleToCenter. Snapping _distance to the centre's nearest point makes the very next
        // Place() shove the centre back by |rearAxleToCenter| (~2.4m): the small backward jump seen on the pit-exit
        // merge. Resolve the rear-axle point from the arriving heading and snap _distance to THAT instead.
        Vector2 rearAxleLocal = localNow;
        if (hasFacing)
        {
            float hr = arrivingHeadingDeg * Mathf.Deg2Rad;
            rearAxleLocal = localNow - new Vector2(Mathf.Cos(hr), Mathf.Sin(hr)) * rearAxleToCenter;
        }
        Vector3 rearAxleWorld = track.transform.TransformPoint(new Vector3(rearAxleLocal.x, rearAxleLocal.y, 0f));

        TrackBuilder.Sample s;
        if (_onPit && _pitSamples != null && _pitSamples.Count >= 2)
        {
            _distance = track.NearestPitDistance(rearAxleWorld);
            s = track.SamplePitAt(_distance, _pitSamples);
        }
        else
        {
            _distance = track.NearestCenterlineDistance(rearAxleWorld);
            s = track.SampleAt(_distance, _mainSamples);
        }

        float actualLat = Vector2.Dot(rearAxleLocal - s.position, s.normal);
        float baseLat = MergeBaseLateralAt(_distance);

        // The slope (m across per m along) the car arrives with across the new lane, and the slope of the line it
        // is joining: the merge starts at their difference, so the path carries straight on through the join.
        float arrivingSlope = 0f, delta = 0f;
        if (hasFacing)
        {
            float newHeadingDeg = Mathf.Atan2(s.tangent.y, s.tangent.x) * Mathf.Rad2Deg;
            delta = Mathf.Clamp(Mathf.DeltaAngle(newHeadingDeg, arrivingHeadingDeg), -MergeMaxArrivingDeg, MergeMaxArrivingDeg);
            arrivingSlope = -Mathf.Tan(delta * Mathf.Deg2Rad);   // + lateral is right of travel, + heading is left
        }
        const float slopeProbe = 2f;
        float baseSlope = (MergeBaseLateralAt(_distance + slopeProbe) - MergeBaseLateralAt(_distance - slopeProbe)) / (2f * slopeProbe);
        // Pointing away from the line, the merge's arc carries on that way before it turns back: only as far as the road
        // goes on that side (none once the car is already off it). A spun car stopped on Daytona's apron, nose into the
        // infield, was handed a path that ran on through the inside wall - the caution drove it into the wall again
        // and again (Josh, phone, 2026-12-18).
        float awayRoom = float.PositiveInfinity;
        if (_leftBoundProfile != null && _rightBoundProfile != null)
        {
            BoundsAt(_distance, out float lo, out float hi, false);
            float rel = arrivingSlope - baseSlope;
            if (rel > 0f) awayRoom = Mathf.Max(0f, hi - actualLat);
            else if (rel < 0f) awayRoom = Mathf.Max(0f, actualLat - lo);
        }
        // Onto the apron lane, never past it: above the apron lane is the racing surface.
        BeginMerge(actualLat - baseLat, arrivingSlope - baseSlope, noOvershoot: _apronExitBlend > 0f, awayRoom: awayRoom);

        _hasLineSmoothed = false; // reseed the line low-pass from the new lane's raw offset (no stale drag)
        if (hasFacing)
        {
            // The car's lateral and turn-in yaw on the new lane as it arrives, so Place's first step on it moves on
            // from here at the arriving slope instead of a cold start pointing it down the new tangent.
            _prevLateral = actualLat;
            _pathYawSmoothed = delta;
            _hasPrevLateral = true;
            _mergeJustJoined = true;
        }
        else _hasPrevLateral = false;
    }

    const float MergeMaxArrivingDeg = 45f;

    // The lateral Place() builds on the current lane before the merge is added, bounds clamp included. The line may
    // run outside the road bounds (a player-lap line uses its run-off corridor — Watkins Glen's sits 14 m off the
    // road at the pit rejoin); Place clamps it back, and a bias measured against the unclamped value came out that
    // much too big — every car rejoining at Watkins Glen landed 12 m right, past the barrier.
    float MergeBaseLateralAt(float distance)
    {
        float baseLat = lateralOffset + TacticalLateral + _collisionLateral;
        if (_onPit) return baseLat + PitExitEaseAt(distance);
        if (_mainLength > 0f) distance = Mathf.Repeat(distance, _mainLength);
        float line = LateralAt(distance) + LaneShiftAt(distance);
        baseLat += line;
        if (_leftBoundProfile != null && _rightBoundProfile != null)
        {
            BoundsAt(distance, out float boundLo, out float boundHi);
            float onLine = lateralOffset + line;
            baseLat = Mathf.Clamp(baseLat, Mathf.Min(boundLo, onLine), Mathf.Max(boundHi, onLine));
        }
        // Leaving pit road onto the apron: Place holds the apron lane, so that is what the merge carries to.
        if (_apronExitBlend > 0f)
        {
            float b = _apronExitBlend * _apronExitBlend * (3f - 2f * _apronExitBlend);
            baseLat = Mathf.Lerp(baseLat, ApronLaneAt(distance), b);
        }
        // The same for a car keeping to the pit side of a road course.
        else if (_pitExitHold > 0f) baseLat = WithPitExitHold(baseLat, track.SampleAt(distance, _mainSamples).width);
        return baseLat;
    }

    // The quintic run-out from `offset` arriving at `slope` towards the line stays on its own side of the line only
    // while |slope| x length <= this x |offset| (near the end the offset term falls as 10u^3, the slope term as 4u^3,
    // a little under 2.5 for margin). Longer than that, the curve carries on across the line and comes back.
    const float MergeNoOvershootK = 2.4f;

    // The most the slope term of the run-out, t - 6t^3 + 8t^4 - 3t^5, ever reaches (0.197 at t ~ 0.35), with margin.
    const float MergeSlopeReach = 0.2f;

    // Start a merge on the current lane from `offset` (m off its line) moving across it at `slope` (m per m).
    // noOvershoot: arriving heading towards the line, run the merge out short enough that it never crosses it.
    // awayRoom: arriving heading away from the line, how far (m) the curve may carry on that way before turning back.
    // minLength: run it out over at least this far (m).
    void BeginMerge(float offset, float slope, bool noOvershoot = false, float awayRoom = float.PositiveInfinity, float minLength = 0f)
    {
        // A sanity bound only: whatever is left over beyond it would be a teleport, and nothing real is this far off.
        offset = Mathf.Clamp(offset, -100f, 100f);
        float maxSlope = Mathf.Tan(Mathf.Clamp(pitMergeMaxAngleDeg, 1f, 45f) * Mathf.Deg2Rad);
        // The quintic run-out from a standing offset is steepest mid-way, at 1.875x the mean slope.
        float length = Mathf.Max(Mathf.Max(1f, pitMergeMinMetres), 1.875f * Mathf.Abs(offset) / maxSlope, minLength);
        float s = Mathf.Clamp(slope, -1f, 1f);
        if (noOvershoot && offset * s < 0f)
            length = Mathf.Max(1f, Mathf.Min(length, MergeNoOvershootK * Mathf.Abs(offset) / Mathf.Abs(s)));
        // The slope term carries the curve on past where it starts by at most MergeSlopeReach x slope x length (the
        // standing offset only ever pulls it back toward the line), so cap the slope to keep that inside awayRoom.
        if (offset * s >= 0f && s != 0f && !float.IsPositiveInfinity(awayRoom))
            s = Mathf.Sign(s) * Mathf.Min(Mathf.Abs(s), awayRoom / (MergeSlopeReach * length));
        slope = s;
        _mergeFrom = offset;
        _mergeTangent = Mathf.Clamp(slope, -1f, 1f) * length;
        _mergeLength = length;
        _mergeStart = _distance;
        _mergeOnPit = _onPit;
        _mergeLatBias = offset;
    }

    void ClearMerge()
    {
        _mergeLatBias = _mergeFrom = _mergeTangent = 0f;
        _mergeLength = 0f;
        _mergeJustJoined = false;
    }

    // The merge's lateral (m) at a distance on the current lane: the quintic Hermite curve from (offset, slope, no
    // bend) at the join to (0, flat, no bend) _mergeLength further on - level in slope AND curvature at both ends, so
    // it neither kinks nor starts turning the instant the car comes off one lane onto the other. Read at the car
    // (Place) and at the steering aim point (PathPointAhead), so the two always lie on the same curve.
    float MergeBiasAt(float distance)
    {
        if (!(_mergeLength > 0f) || _mergeOnPit != _onPit) return 0f;
        float t = Mathf.Clamp01(MergeRun(distance) / _mergeLength);
        float t3 = t * t * t, t4 = t3 * t, t5 = t4 * t;
        return _mergeFrom * (1f - 10f * t3 + 15f * t4 - 6f * t5) + _mergeTangent * (t - 6f * t3 + 8f * t4 - 3f * t5);
    }

    // Metres run along the current lane since the merge's join.
    float MergeRun(float distance)
    {
        float run = distance - _mergeStart;
        if (!_onPit && _mainLength > 0f) run = Mathf.Repeat(run + _mainLength * 0.5f, _mainLength) - _mainLength * 0.5f;
        return run;
    }

    // Lay `extra` metres more onto the merge still running, from where it is now and at the slope it has now, so a
    // change to the line under a merging car (a lane handed out the moment it is off pit road) moves the line the
    // merge runs out to, not the car. No merge running: nothing.
    public void AddToMerge(float extra)
    {
        if (!(_mergeLength > 0f) || _mergeOnPit != _onPit || Mathf.Abs(extra) < 1e-4f) return;
        float now = MergeBiasAt(_distance);
        float slope = (MergeBiasAt(_distance + 1f) - MergeBiasAt(_distance - 1f)) * 0.5f;
        bool joined = _mergeJustJoined;
        BeginMerge(now + extra, slope);
        _mergeJustJoined = joined;
    }

    // True while a merge between pit road and the track is still running out.
    public bool Merging => _mergeLength > 0f;
}
