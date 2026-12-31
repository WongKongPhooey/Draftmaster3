using UnityEngine;

// Where the car is put on the road each step, and contact with other cars and walls.
public partial class SplineDriver
{
    Vector2 _lastWorldRight = Vector2.right;
    Vector2 _lastWorldForward = Vector2.right;
    float _collisionLateral;
    float _collisionLongitudinal;
    bool _contactHold;
    // How fast (m/s, each way) a car pushed off its path is drawn back onto it.
    public const float ContactEaseMps = 6f;

    public float Mass => vehicleInfo != null ? vehicleInfo.mass : 1500f;

    // A wall (VehicleCollision only calls this for static scenery). The car is put where the wall leaves it, now:
    // the offsets below only bend the path it is placed on from next step, they never moved the car itself, so a
    // placed car whose path ran behind a wall (a merge arc from a takeover, a caution engage, a pit-road join) drove
    // straight through it and on round outside the track. Placed again on its path next step, it is stopped at the
    // wall again until the path comes back in front of it.
    public void ApplyContact(Vector2 worldMtv, Vector2 contactPoint, float severity)
    {
        transform.position += new Vector3(worldMtv.x, worldMtv.y, 0f);
        // Merging (a caution or a takeover latched the car where it was) with the merge carrying the path into the wall
        // that just pushed it back: the merge bias rides on top of the road-bounds clamp, so for its whole run the path
        // lay behind the wall face, the wall held the car at the face and it ground along it taking a dent a step - the
        // player's Auto car, picked up by the caution against the outside wall after a spin, lost three wheels that way
        // (Daytona, 2026-11-21). Re-latched from where the wall put it, the merge runs from the face back onto the road.
        if (!externalMotionController && !_onPit && _mergeLength > 0f && _mergeOnPit == _onPit)
        {
            float push = Vector2.Dot(worldMtv, _lastWorldRight);
            float bias = MergeBiasAt(_distance);
            if (push * bias < 0f) BeginMerge(bias + push, 0f, noOvershoot: true);
        }
        NudgeOffsets(worldMtv, severity, true);
    }

    void NudgeOffsets(Vector2 worldMtv, float severity, bool scrub)
    {
        // Spline cars stay glued to the path; the lever arm can't spin them freely. contactPoint is ignored here.
        // Persist the push as offsets along BOTH spline axes (transform is rebuilt from the spline each frame).
        // The longitudinal offset is what unsticks cars overlapping nose-to-tail — the old code dropped it entirely.
        _collisionLateral = Mathf.Clamp(_collisionLateral + Vector2.Dot(worldMtv, _lastWorldRight), -8f, 8f);
        _collisionLongitudinal = Mathf.Clamp(_collisionLongitudinal + Vector2.Dot(worldMtv, _lastWorldForward), -8f, 8f);
        _contactHold = true; // hold the offsets through the next Place (skip one decay step) so contact separates
        if (!scrub) return;

        // Scrub speed only by how head-on the hit is. Glancing scrapes barely slow; square-on loses more. Kept GENTLE
        // (contactSpeedScrub) — a hard scrub on a nose-to-tail tap in a tight pack made the tapped car lurch slow,
        // the car behind brake to match, and the wave amplified into a pile-up. A soft touch barely bleeds speed.
        Vector2 n = worldMtv.sqrMagnitude > 1e-6f ? worldMtv.normalized : Vector2.zero;
        float headOn = Mathf.Abs(Vector2.Dot(_lastWorldForward, n)); // 0 = parallel glance, 1 = square
        _currentMph *= Mathf.Clamp01(1f - severity * headOn * contactSpeedScrub);
    }

    // Another car: separate through the path offsets (two placed cars sort themselves out over a step or two), and
    // take the impulse's share along the path - a car run into from behind is shoved forward, the car that hit it
    // slowed - instead of the barrier's scrub on both (Josh, 2026-12-21: under a caution "the cars behind take all of
    // the impact ... the slow moving doesn't seem to be launched forward or speed up at all"). Across the path a car on
    // rails stays glued to it. A dynamic car takes the whole 2-body impulse (PlayerVehicleController.ApplyCarImpact).
    public void ApplyCarImpact(Vector2 worldMtv, Vector2 contactPoint, Vector2 worldDeltaV, float severity)
    {
        NudgeOffsets(worldMtv, severity, false);
        if (worldDeltaV == Vector2.zero || externalMotionController) return;
        _currentMph = Mathf.Max(0f, _currentMph + Vector2.Dot(worldDeltaV, _lastWorldForward) * 2.237f);
    }

    // Glued to the path: a hit never turns it.
    public float YawInertia => float.PositiveInfinity;

    const float rearAxleToCenter = -2.4f;

    // The spline point _distance indexes sits this far AHEAD of the car's centre along its heading (Place builds
    // the centre as that point + forward * rearAxleToCenter, which is negative). DistanceOnTrack is that point.
    public static float PathPointAheadOfCentre => -rearAxleToCenter;

    // Where the car's CENTRE physically is along the main spline, including any contact shove still easing out —
    // what another car would actually run into. DistanceOnTrack is the path point ahead of the centre.
    public float CentreDistanceOnTrack
    {
        get
        {
            float d = _distance + _collisionLongitudinal - PathPointAheadOfCentre;
            return _mainLength > 0f ? ((d % _mainLength) + _mainLength) % _mainLength : d;
        }
    }

    // The same, measured along the pit lane. Only meaningful while PitRoad.IsDrivingDown.
    public float CentreDistanceOnPit => _distance + _collisionLongitudinal - PathPointAheadOfCentre;

    // Where the car would sit across the track with no tactical offset: its racing line plus any fixed lateral
    // offset (m, + right of travel). Before the road-bounds clamp, like the tactical offset laid on top of it.
    public float UntacticalLateral => lateralOffset + _lineLatSmoothed;

    float _lineLatSmoothed;   // low-passed racing-line lateral, so the rear axle doesn't snap at segment boundaries
    bool _wasStartLaneBridging;
    bool _hasLineSmoothed;    // false until the first smoothed sample / after a lane change, so it seeds from raw
    float _pathYawSmoothed;   // low-passed turn-in yaw (deg), so the body doesn't snap pointing onto its path

    // Pull the brain's track distance back onto where the car physically is.
    //
    // Advancing by the car's own speed only keeps the two together if the car drives the centreline. It
    // doesn't: the racing line cuts the inside of every corner (Watkins Glen's is 28 m a lap shorter than the
    // centreline, COTA's 147 m), so a brain counting the car's speed falls behind a little in every turn and
    // never catches up. A lap in, it is ten metres behind the car — braking points arrive late, the steering
    // aim point that should sit 20 m ahead sits 10 m ahead and the car weaves, and the gap maths the rest of the
    // field reads are wrong too. Dead-reckoning stays as the prediction; this corrects it against the car.
    void ResyncToCar()
    {
        if (track == null || _mainSamples == null || _mainSamples.Count < 2 || _mainLength <= 0f) return;
        Vector2 local = track.transform.InverseTransformPoint(transform.position);
        // _distance indexes the point PathPointAheadOfCentre in front of the car's centre.
        float guess = _distance + _collisionLongitudinal - PathPointAheadOfCentre;
        if (!ProjectOntoMainNear(local, guess, resyncWindow, out float centre)) return;
        var cs = track.SampleAt(centre, _mainSamples);
        _carLateral = Vector2.Dot(local - cs.position, new Vector2(cs.tangent.y, -cs.tangent.x));
        _hasCarLateral = true;
        float err = centre - guess;
        if (loop)
        {
            if (err > _mainLength * 0.5f) err -= _mainLength;
            else if (err < -_mainLength * 0.5f) err += _mainLength;
        }
        _distance += err;
        BrainLagMeters = err;
    }

    // How far the car was ahead (+) of the brain's dead-reckoned distance on the last step, before correction.
    public float BrainLagMeters { get; private set; }

    // Nearest point on the main centreline to `local`, searched only within `window` metres of `guess`.
    bool ProjectOntoMainNear(Vector2 local, float guess, float window, out float distance)
    {
        distance = guess;
        int n = _mainSamples.Count;
        if (n < 2 || _mainLength <= 0f) return false;
        float g = loop ? ((guess % _mainLength) + _mainLength) % _mainLength : Mathf.Clamp(guess, 0f, _mainLength);

        int lo = 0, hi = n - 1;
        while (hi - lo > 1)
        {
            int mid = (lo + hi) >> 1;
            if (_mainSamples[mid].distance <= g) lo = mid; else hi = mid;
        }

        int segCount = n - 1; // segment i joins sample i to sample i+1
        float best = float.MaxValue;
        bool found = false;
        for (int dir = -1; dir <= 1; dir += 2)
        {
            for (int k = (dir < 0 ? 1 : 0); k < segCount; k++)
            {
                int i = lo + dir * k;
                if (loop) i = ((i % segCount) + segCount) % segCount;
                else if (i < 0 || i >= segCount) break;

                var a = _mainSamples[i];
                var b = _mainSamples[i + 1];
                float off = dir < 0 ? g - b.distance : a.distance - g;
                if (loop && off < -_mainLength * 0.5f) off += _mainLength;
                if (off > window) break;

                Vector2 ab = b.position - a.position;
                float denom = ab.sqrMagnitude;
                float t = denom > 1e-6f ? Mathf.Clamp01(Vector2.Dot(local - a.position, ab) / denom) : 0f;
                float dist2 = (a.position + ab * t - local).sqrMagnitude;
                if (dist2 < best)
                {
                    best = dist2;
                    distance = Mathf.Lerp(a.distance, b.distance, t);
                    found = true;
                }
            }
        }
        return found;
    }

    // Path point on the current spline a given distance AHEAD of the car, in track-local space. The AI input
    // driver steers toward this (pure-pursuit lookahead): aiming at the car's own position (CommandedLocalPos)
    // gives it nothing to track and makes it wander, so a lookahead point is what lets it hold the racing line.
    public Vector2 PathPointAhead(float aheadMeters)
    {
        if (_mainSamples == null || _mainSamples.Count < 2) return CommandedLocalPos;

        if (_onPit && _pitSamples != null && _pitSamples.Count >= 2)
        {
            float want = _distance + aheadMeters;
            float dp = Mathf.Clamp(want, 0f, _pitLength);
            var sp = track.SamplePitAt(dp, _pitSamples);
            Vector2 rp = new Vector2(sp.tangent.y, -sp.tangent.x);
            // Past the end of the lane, straight on along its last heading - the way the car leaves it - rather than
            // pinned to the end: a pinned aim point closed in on the car as it neared the exit, then leapt out to the
            // full look-ahead on the track the step it left pit road.
            Vector2 beyond = sp.tangent * Mathf.Max(0f, want - _pitLength);
            // On the same merge curve as Place lays the car (pit entry: carried in from the track).
            return sp.position + beyond + rp * (PitLateralAt(want) + PitExitEaseAt(dp) + tacticalLateralOffset + MergeBiasAt(dp));
        }

        float d = _distance + aheadMeters;
        if (_mainLength > 0f) d = ((d % _mainLength) + _mainLength) % _mainLength;
        var s = track.SampleAt(d, _mainSamples);
        Vector2 right = new Vector2(s.tangent.y, -s.tangent.x);
        // Going round a stopped car (avoidingStopped, AIRacingBehaviour) the car holds a place across the ROAD, clear of
        // it - not an offset off the racing line. Aimed off the line up ahead, the aim slid in wherever the line crosses
        // the road and the dynamic car cut back into the wreck at speed (WreckEscapeGreenSimTests): the line here instead.
        float lineAt = avoidingStopped && !LaneFollowing ? _distance : d;
        float line = LateralAt(lineAt);
        // The same for the player's Attack and Defend picks: alongside a car, the aim slid across it wherever the line did.
        if (placeHeld > 0f && !LaneFollowing) line = Mathf.Lerp(line, LateralAt(_distance), placeHeld);
        float lat = line + LaneShiftAt(d) + lateralOffset + TacticalLateral;
        if (!LaneFollowing) lat = Mathf.Clamp(lat, roadWallLo, roadWallHi);
        // A held run-in to pit road (pitApproachHoldMetres): the aim follows it as Place does.
        if (PitRunInAt(d, s.width, out float runIn, out float runInBlend)) lat = Mathf.Lerp(lat, runIn, runInBlend);
        if (_leftBoundProfile != null && _rightBoundProfile != null)
        {
            BoundsAt(d, out float lo, out float hi);
            lat = Mathf.Clamp(lat, lo, hi);
        }
        // Pit road on an apron oval, as Place lays it: the dynamic AI steers at this point, not at Place's pose.
        if (_apronEntryActive)
        {
            float mps = Mathf.Max(1f, externalMotionController ? externalActualSpeedMps : speed);
            lat = Mathf.MoveTowards(_apronEntryLat, ApronLaneAt(d), apronDropRate * aheadMeters / mps);
        }
        else if (_apronExitBlend > 0f)
        {
            float b = _apronExitBlend * _apronExitBlend * (3f - 2f * _apronExitBlend);
            lat = Mathf.Lerp(lat, ApronLaneAt(d), b);
        }
        else if (_pitExitHold > 0f) lat = WithPitExitHold(lat, s.width);
        // The pit-road merge, read off the same curve Place lays the car on at the aim point's distance: the aim
        // carries on from where the car came off pit road instead of jumping straight up onto the racing line.
        lat += MergeBiasAt(_distance + aheadMeters);
        return s.position + right * lat;
    }

    bool _wasHeld;
    bool _droveSinceHold;
    bool _settling;
    Vector2 _settlePos;
    float _settleHeadingDeg;

    // A car that drives into its box and is then held (practice: pulled up, parkedHold) stops wherever its
    // brakes and physics left it — short of the spot, still half across the lane, nose angled in from the turn.
    // Pinning it straight onto the box pose was a visible jump. Instead the hold starts from the car's actual
    // pose and eases onto the spot. A car that has never driven (spawned into the hold) still pins at once, which
    // is what the seed-latch guard needs. Runs after Place(), so it overrides the commanded pose the dynamic
    // model is re-seeded from as well as a kinematic car's transform.
    void SettleIntoHold()
    {
        if (!_wasHeld)
        {
            _wasHeld = true;
            _settling = _droveSinceHold && track != null;
            _droveSinceHold = false;
            if (_settling)
            {
                _settlePos = track.transform.InverseTransformPoint(transform.position);
                _settleHeadingDeg = transform.eulerAngles.z - angleOffsetDeg + (spriteFacesUp ? 90f : 0f);
            }
        }
        if (!_settling) return;

        Vector2 target = CommandedLocalPos;
        float targetHeading = CommandedHeadingDeg;
        _settlePos = Vector2.MoveTowards(_settlePos, target, holdSettleSpeed * Time.fixedDeltaTime);
        _settleHeadingDeg = Mathf.MoveTowardsAngle(_settleHeadingDeg, targetHeading, holdSettleDegPerSec * Time.fixedDeltaTime);
        if ((_settlePos - target).sqrMagnitude < 1e-6f && Mathf.Abs(Mathf.DeltaAngle(_settleHeadingDeg, targetHeading)) < 0.01f)
            _settling = false;

        CommandedLocalPos = _settlePos;
        CommandedHeadingDeg = _settleHeadingDeg;
        if (externalMotionController) return;   // the hold branch writes the transform from the commanded pose
        Vector3 wp = track.transform.TransformPoint(new Vector3(_settlePos.x, _settlePos.y, 0f));
        transform.position = new Vector3(wp.x, wp.y, transform.position.z);
        transform.rotation = Quaternion.Euler(0, 0, (spriteFacesUp ? _settleHeadingDeg - 90f : _settleHeadingDeg) + angleOffsetDeg);
    }

    void Place()
    {
        // Decay collision offsets toward 0, but hold them one step after a fresh contact so cars actually separate.
        if (_contactHold) _contactHold = false;
        else
        {
            _collisionLateral = Mathf.MoveTowards(_collisionLateral, 0f, ContactEaseMps * Time.fixedDeltaTime);
            _collisionLongitudinal = Mathf.MoveTowards(_collisionLongitudinal, 0f, ContactEaseMps * Time.fixedDeltaTime);
        }
        float placeDistance = _distance + _collisionLongitudinal;
        // The pit-road / track merge, read off its curve at the car (RejoinSplineContinuous, MergeBiasAt).
        _mergeLatBias = MergeBiasAt(placeDistance);
        if (_mergeLength > 0f && (_mergeOnPit != _onPit || Mathf.Abs(_mergeLatBias) < 1e-4f && MergeRun(_distance) >= _mergeLength))
            ClearMerge();

        TrackBuilder.Sample sample;
        float length;
        if (_onPit && _pitSamples != null && _pitSamples.Count >= 2)
        {
            sample = track.SamplePitAt(placeDistance, _pitSamples);
            length = _pitLength;
        }
        else
        {
            sample = track.SampleAt(placeDistance, _mainSamples);
            length = _mainLength;
        }

        // Racing-line lateral, temporally smoothed. The authored line steps between entry/apex/exit anchors, so the
        // raw value kinks at segment boundaries — the rear axle (built straight off this offset) snaps into and out
        // of turns. A generous low-pass rounds those kinks so the car flows through the corner. Reset on a lane
        // change (RejoinSplineContinuous clears _hasLineSmoothed) so it doesn't drag a stale value across the merge.
        float rawLineLateral = !_onPit ? LateralAt(placeDistance) + LaneShiftAt(placeDistance) : 0f;
        // The green's start-lane bridge moves the pace lap's offset out of the tactical term and into the line in
        // one step: reseed, or the low-pass drags the car toward its own racing line and back.
        bool bridging = StartLaneBridging;
        if (bridging && !_wasStartLaneBridging) _hasLineSmoothed = false;
        _wasStartLaneBridging = bridging;
        _lineLatSmoothed = _hasLineSmoothed ? Mathf.Lerp(rawLineLateral, _lineLatSmoothed, cornerSmoothing) : rawLineLateral;
        _hasLineSmoothed = true;
        float lineLateral = _lineLatSmoothed;
        float baseLateral = lateralOffset + TacticalLateral + lineLateral + _collisionLateral;
        if (!_onPit && _pitApproachBlend > 0f)
            baseLateral = Mathf.Lerp(baseLateral, _pitApproachLateral, _pitApproachBlend);
        if (!_onPit && _leftBoundProfile != null && _rightBoundProfile != null)
        {
            BoundsAt(placeDistance, out float boundLo, out float boundHi);
            // Where the line itself runs onto the run-off (lineUsesRunOff), the car may go as far as it does.
            float onLine = lateralOffset + lineLateral;
            baseLateral = Mathf.Clamp(baseLateral, Mathf.Min(boundLo, onLine), Mathf.Max(boundHi, onLine));
        }
        // Pit road on an apron oval: down on the apron for the run-in, and after the pit exit until the back
        // straight. Laid over the bounds clamp - the apron is below the road the bounds describe.
        if (!_onPit && _apronEntryActive)
            baseLateral = _apronEntryLat;
        else if (!_onPit && _apronExitBlend > 0f)
        {
            float b = _apronExitBlend * _apronExitBlend * (3f - 2f * _apronExitBlend);
            baseLateral = Mathf.Lerp(baseLateral, ApronLaneAt(placeDistance), b);
        }
        else if (!_onPit && _pitExitHold > 0f) baseLateral = WithPitExitHold(baseLateral, sample.width);
        else if (_onPit) baseLateral += PitExitEaseAt(placeDistance);
        // The pit-merge bias carries the car from its REAL pit-exit position onto the racing line. It must NOT be
        // bounds-clamped, or the car snaps (warps) onto the track edge the instant it leaves the pit lane — the
        // pit lane sits laterally outside the track, so clamping deletes the offset. Added after the clamp and
        // run out along its S-curve so the car slides smoothly onto the line instead of teleporting.
        float totalLateral = baseLateral + _mergeLatBias;
        // Only as far sideways as driving forward at an angle gets it (maxPathAngleDeg). The rest is carried and
        // taken up as the car moves on. Placed (kinematic) cars only: a free car's own physics already can't slide
        // sideways at a crawl. Not on pit road: the box pull-in and pull-out are planned along the lane's distance
        // (PitBoxPath), so they only ever move as the car does, and steeper than this mid-curve - limiting them
        // put a car leaving its box into the path of the one passing it. Nor across the switch between the main
        // road and the pit lane, whose laterals are measured from different centrelines.
        if (!externalMotionController && maxPathAngleDeg > 0f && _hasPrevLateral && !_onPit && !_prevPlacedOnPit)
        {
            float pathAngle = allowGrass ? Mathf.Max(maxPathAngleDeg, grassEscapePathAngleDeg) : maxPathAngleDeg;
            float maxStep = Mathf.Abs(speed) * Time.fixedDeltaTime * Mathf.Tan(pathAngle * Mathf.Deg2Rad);
            // The steep grass angle is for the crawl out from behind a pile-up. At speed it let a queued car slide
            // metres across in a few steps - and the moment allowGrass widened the bounds, whatever the road edge had
            // been holding back went in one go - onto the grass without turning: a teleport (Texas caution, 0.8.115).
            if (allowGrass && grassEscapeLateralMaxMps > 0f)
                maxStep = Mathf.Min(maxStep, grassEscapeLateralMaxMps * Time.fixedDeltaTime);
            totalLateral = _prevLateral + Mathf.Clamp(totalLateral - _prevLateral, -maxStep, maxStep);
        }
        _prevPlacedOnPit = _onPit;
        Vector2 right = new Vector2(sample.tangent.y, -sample.tangent.x);
        if (track != null)
        {
            _lastWorldRight = ((Vector2)track.transform.TransformVector(new Vector3(right.x, right.y, 0f))).normalized;
            _lastWorldForward = ((Vector2)track.transform.TransformVector(new Vector3(sample.tangent.x, sample.tangent.y, 0f))).normalized;
        }
        else { _lastWorldRight = right; _lastWorldForward = sample.tangent; }
        Vector2 rearAxle = sample.position + right * totalLateral;
        float angleDeg = Mathf.Atan2(sample.tangent.y, sample.tangent.x) * Mathf.Rad2Deg;
        float lateralRate = (_hasPrevLateral && Time.fixedDeltaTime > 0f) ? (totalLateral - _prevLateral) / Time.fixedDeltaTime : 0f;
        // Geometric turn-in: on an offset racing line the car's true direction of travel is the centreline tangent
        // rotated by atan2(lateral velocity, forward velocity). Through a chicane the offset swings hard, so this
        // yaw is large and MUST come from the real kinematics, or the car renders crabbed (pointing down the
        // centreline, not down its actual path). Speed-normalised so the angle is right at any pace; the floor
        // on forward speed guards against an atan2 blow-up at a standstill (where lateralRate is ~0 anyway).
        float forwardMps = Mathf.Max(Mathf.Abs(speed), 0.5f);
        float pathYawRaw = Mathf.Atan2(-lateralRate, forwardMps) * Mathf.Rad2Deg;
        // Smooth the turn-in yaw too (same generous filter), so the body doesn't snap as the car points onto its
        // path at corner entry/exit. Cold first frame takes the raw angle so there's no start-up swing.
        if (_mergeJustJoined) _mergeJustJoined = false;   // keep the arriving facing RejoinSplineContinuous seeded
        else
        {
            float pathYaw = _hasPrevLateral ? Mathf.Lerp(pathYawRaw, _pathYawSmoothed, cornerSmoothing) : pathYawRaw;
            // And no faster than its steering can turn it: yaw rate v * tan(full lock) / wheelbase. The car hangs
            // behind the point placed on the line (rearAxleToCenter is negative), so a heading swing at a crawl
            // swung its tail round its nose - a car rolling off from a standstill whipped side to side.
            if (!externalMotionController && maxPathAngleDeg > 0f && _hasPrevLateral && !_onPit && vehicleInfo != null)
            {
                float maxYawStep = Mathf.Abs(speed) * Time.fixedDeltaTime
                                   * Mathf.Tan(Mathf.Clamp(vehicleInfo.maxSteeringAngle, 1f, 60f) * Mathf.Deg2Rad)
                                   / Mathf.Max(vehicleInfo.wheelbase, 0.5f) * Mathf.Rad2Deg;
                pathYaw = Mathf.MoveTowards(_pathYawSmoothed, pathYaw, maxYawStep);
            }
            _pathYawSmoothed = pathYaw;
        }
        // No cosmetic lean on top: a top-down car shows body roll as nothing at all, so extra yaw for "leaning
        // into the turn" only pointed the car off its own path — up to 5° on a weave, more than twice the real
        // turn-in, and it read as the car rocking side to side through every line change.
        LateralRate = lateralRate;
        _prevLateral = totalLateral;
        _hasPrevLateral = true;
        float carHeadingDeg = angleDeg + _pathYawSmoothed;
        float carHeadingRad = carHeadingDeg * Mathf.Deg2Rad;
        Vector2 carForward = new Vector2(Mathf.Cos(carHeadingRad), Mathf.Sin(carHeadingRad));
        Vector2 finalPos = rearAxle + carForward * rearAxleToCenter;

        CommandedLocalPos = finalPos;
        CommandedHeadingDeg = carHeadingDeg;
        CommandedSpeedMps = speed;

        if (externalMotionController) return;

        Vector3 worldPos = track != null ? track.transform.TransformPoint(new Vector3(finalPos.x, finalPos.y, 0)) : new Vector3(finalPos.x, finalPos.y, 0);
        transform.position = new Vector3(worldPos.x, worldPos.y, transform.position.z);
        transform.rotation = Quaternion.Euler(0, 0, (spriteFacesUp ? carHeadingDeg - 90f : carHeadingDeg) + angleOffsetDeg);
    }
}
