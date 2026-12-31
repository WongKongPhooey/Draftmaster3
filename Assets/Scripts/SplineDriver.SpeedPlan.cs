using Draftmaster.Sim;
using UnityEngine;

// The speed plan along the car's line, and speeding up and slowing down to it.
public partial class SplineDriver
{
    // The braking this car's decel curve gives at a speed (mph/s), with the same pace stretch UpdateSpeedToward uses.
    // On a plated track the car itself runs the stock envelope (TrackConditions.AiParity), so its braking is
    // planned on the stock curve too.
    public float BrakingMphPerSecAt(float mph)
    {
        float stretch = TrackConditions.AiParity ? 1f : Mathf.Max(1f, paceMultiplier);
        return SampleDecel(mph / stretch) * stretch * MpsToMph;
    }

    // Whether this step's speed is the car's own, driven to TargetMph (see driveToTarget).
    public bool DrivesToTarget => externalMotionController && !_onPit && RaceStart.IsGreen && (driveToTarget || TrackConditions.AiFlatOut);

    // On its own model with the tank dry, or the player's car wrecked past driving (PlayerVehicleController.CannotMove):
    // it only coasts.
    bool NoDrive
    {
        get
        {
            if (!externalMotionController) return false;
            if (_trainCar == null) _trainCar = GetComponent<PlayerVehicleController>();
            return _trainCar != null && _trainCar.CannotMove;
        }
    }

    float[] _segmentTargetMph;
    float[] _segmentStartDistance;
    float[] _speedProfile;
    // The fastest the car can take each point of the line at all (mph): the usable-grip corner speed with no
    // cornerSpeedScale margin and no pace. Pace may bring a driver up to it, never past it. Straights hold
    // MaxValue. See BuildSpeedProfile.
    float[] _gripLimitProfile;
    // The speed plan's corners alone (mph): each bend's planned speed and the braking for it, without what else holds
    // the plan down - the engine's pull, a straight's own speed. MaxValue where no bend has a say. See BrakeMph.
    float[] _cornerProfile;
    float[] _curvatureProfile;  // |curvature| (1/m) of the DRIVEN line (centerline + smoothed lateral), per main sample
    float[] _insideSideProfile; // which way the inside of the bend is, per main sample: +1 right, -1 left
    float _bakedALatMaxMps2;    // lateral-accel ceiling (m/s²) the profile was baked against

    // paceMultiplier folded into the current speed profile. Targets are baked at this pace so the
    // relaxation passes bake matching (longer) braking distances; the live command applies only the
    // residual ratio between rebuilds. Above 1 the whole longitudinal envelope stretches with it —
    // without that, the pace knob never reached the straights (accel tapers to zero at the authored
    // top speed and both brain and car hard-clamp there, so only corner speeds ever scaled).
    float _profilePace = 1f;
    float _nextProfileRebuildTime;
    float ProfileStretch => Mathf.Max(1f, _profilePace);

    void PrecomputeSegmentSpeeds()
    {
        if (track == null || track.track == null || track.track.segments == null)
        {
            _segmentTargetMph = null;
            _segmentStartDistance = null;
            return;
        }

        _profilePace = Mathf.Max(0.1f, paceMultiplier);
        var segs = track.track.segments;
        _segmentTargetMph = new float[segs.Length];
        _segmentStartDistance = new float[segs.Length];
        float cum = 0f;
        for (int i = 0; i < segs.Length; i++)
        {
            _segmentStartDistance[i] = cum;
            _segmentTargetMph[i] = ComputeTargetSpeedForSegment(segs[i]) * _profilePace;
            cum += segs[i].length;
        }

    }

    // Curvature (1/m) of the ACTUAL driven line — centerline + smoothed racing-line lateral — per main sample.
    // Segment radius alone lies about corner speed: the smoothed line opens the radius at the apex (that's the
    // point of a racing line) and the lateral swing through transitions adds curvature the segments never see.
    // Speed targets and braking distances are only physics-true against the line the car really drives.
    void BuildCurvatureProfile()
    {
        if (_mainSamples == null || _mainSamples.Count < 3) { _curvatureProfile = null; return; }
        int n = _mainSamples.Count;
        var pts = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            var s = _mainSamples[i];
            Vector2 right = new Vector2(s.tangent.y, -s.tangent.x);
            float lat = (_lateralProfile != null && _lateralProfile.Length == n) ? _lateralProfile[i] : 0f;
            pts[i] = s.position + right * lat;
        }

        _curvatureProfile = new float[n];
        _insideSideProfile = new float[n];
        for (int i = 0; i < n; i++)
        {
            // Segment joins can emit near-coincident samples; step outward until the neighbours are far enough
            // apart for the three-point (Menger) estimate to be stable.
            int prev = StepDistinct(pts, i, -1, 0.5f);
            int next = StepDistinct(pts, i, +1, 0.5f);
            bool degenerate = prev == i || next == i || prev == next;
            _curvatureProfile[i] = degenerate ? 0f : MengerCurvature(pts[prev], pts[i], pts[next]);
            if (!degenerate)
            {
                Vector2 a = pts[i] - pts[prev], b = pts[next] - pts[i];
                float cross = a.x * b.y - a.y * b.x;   // > 0 bends left: the inside is to the left (-lateral)
                _insideSideProfile[i] = cross > 0f ? -1f : cross < 0f ? 1f : 0f;
            }
        }

        // Light box smoothing: keeps apex curvature honest while killing sample-to-sample jitter.
        var tmp = new float[n];
        for (int p = 0; p < 2; p++)
        {
            for (int i = 0; i < n; i++)
            {
                int prev = i == 0 ? (loop ? n - 1 : 0) : i - 1;
                int next = i == n - 1 ? (loop ? 0 : n - 1) : i + 1;
                tmp[i] = (_curvatureProfile[prev] + _curvatureProfile[i] + _curvatureProfile[next]) / 3f;
            }
            (tmp, _curvatureProfile) = (_curvatureProfile, tmp);
        }
    }

    int StepDistinct(Vector2[] pts, int from, int dir, float minDist)
    {
        int n = pts.Length;
        int idx = from;
        for (int k = 0; k < 8; k++)
        {
            int cand = idx + dir;
            if (loop) cand = (cand + n) % n;
            else if (cand < 0 || cand >= n) return idx;
            idx = cand;
            if (Vector2.Distance(pts[from], pts[idx]) >= minDist) return idx;
        }
        return idx;
    }

    static float MengerCurvature(Vector2 a, Vector2 b, Vector2 c)
    {
        float ab = Vector2.Distance(a, b), bc = Vector2.Distance(b, c), ca = Vector2.Distance(c, a);
        float denom = ab * bc * ca;
        if (denom < 1e-6f) return 0f;
        float cross = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
        return 2f * Mathf.Abs(cross) / denom;
    }

    // Lateral-accel ceiling (m/s²) matching what the dynamic model can actually generate: maxLateralG × the same
    // grip multipliers PlayerVehicleController folds into its friction circle (global+AI conditions, tyre state).
    float GripLateralAccelMps2()
    {
        float gripMul = TrackConditions.AiEffective;
        var tireModel = GetComponent<TireModel>();
        if (tireModel != null) gripMul *= tireModel.OverallGrip;
        else { var tire = GetComponent<TireState>(); if (tire != null) gripMul *= tire.GripMultiplier; }
        float g = (vehicleInfo != null && vehicleInfo.maxLateralG > 0.01f) ? vehicleInfo.maxLateralG : 1.8f;
        return g * Mathf.Max(0.05f, gripMul) * 9.81f;
    }

    // Grip this car gains with speed (VehicleInfo.downforce); 0 for a stock car.
    float CarDownforce => vehicleInfo != null ? vehicleInfo.downforce : 0f;

    void BuildSpeedProfile()
    {
        if (_mainSamples == null || _mainSamples.Count == 0 || _segmentTargetMph == null)
        {
            _speedProfile = null;
            return;
        }

        int n = _mainSamples.Count;
        _speedProfile = new float[n];
        _gripLimitProfile = new float[n];
        _cornerProfile = new float[n];
        // A dynamic car's physics is pushed along the lap by the road's slope (TrackBuilder.BankAt): down off the top of
        // the banking on a turn's exit, up it on the way in. The plan accelerates and brakes with it, or a car high on
        // the banking ran faster than its plan off the turn and lifted to match it - the outside lane gave away the
        // run off the banking it should have had (Josh, 2026-11-30).
        _slopeAlongProfile = externalMotionController ? new float[n] : null;
        _bakedALatMaxMps2 = GripLateralAccelMps2();
        bool lapTurnsLeft = track != null && track.track != null && track.track.LapTurnsLeft();
        bool hasLateral = _lateralProfile != null && _lateralProfile.Length == n;
        for (int i = 0; i < n; i++)
        {
            int segIdx = SegmentIndexAt(_mainSamples[i].distance);
            float kappa = _curvatureProfile != null ? _curvatureProfile[i] : 0f;
            // How far up the banking this car's line runs here (0 bottom edge, 1 top): the top groove is steeper
            // (BankedGrip.BankAcross), and the physics banks the car at its real lane, so the plan must too - an
            // outside-lane car plans the extra the high line holds, an inside one no more than the bottom holds.
            float lat = hasLateral ? _lateralProfile[i] : 0f;
            _cornerProfile[i] = float.MaxValue;
            float across = Mathf.Clamp01((lapTurnsLeft ? lat : -lat) / Mathf.Max(_mainSamples[i].width, 0.1f) + 0.5f);
            if (_slopeAlongProfile != null && track != null && track.track != null)
            {
                const float slopeStep = 4f;   // as TrackBuilder.BankAt
                float d = _mainSamples[i].distance;
                _slopeAlongProfile[i] = Draftmaster.Sim.BankedGrip.AlongTrackAccel(
                    track.track.BankingAt(d - slopeStep), track.track.BankingAt(d + slopeStep), 2f * slopeStep,
                    across, Mathf.Max(_mainSamples[i].width, 0.1f));
            }
            // Curvature-true target where the line actually bends; the old segment target (top speed or the
            // authored cap) elsewhere and as the fallback when no curvature data exists.
            //
            // Pace scales the corner target but is capped at the grip limit. It used to scale corners
            // straight through: AIRacingBehaviour hands every car its driver pace x AiPaceMultiplier (1.2),
            // so a quick driver planned every corner ~25% over what the tyres could hold and left the grip
            // governor, which only looks 0.7 s ahead, to find out on turn-in. That is what filled Watkins
            // Glen's run-off in practice. Pace still buys straight-line speed and takes a driver from the
            // cornerSpeedScale margin right up to the limit — which is the difference between a good driver
            // and a slow one — but no amount of it makes the car corner faster than it physically can.
            if (kappa > 1e-4f && TrackConditions.AiFlatOut)
            {
                // Flat out (a plated superspeedway): the turns are taken at full throttle like the straights. The
                // plate keeps the car under what the banking holds; the live grip governor stays as the backstop.
                _gripLimitProfile[i] = float.MaxValue;
                _speedProfile[i] = TopMph * _profilePace;
            }
            else if (kappa > 1e-4f)
            {
                // cornerCommitment is how much of the grip a driver dares to use. Pace can't separate drivers in
                // the corners (it is capped at the grip limit, and a track's calibrated AI pace puts everyone
                // well above it), so without this every car took every corner at the identical speed and the
                // field only differed on the straights — it spread out and never passed.
                float held = ComputeTargetSpeedForCurvature(kappa, segIdx, atLimit: true, acrossFrac: across);
                float limit = held * Mathf.Clamp(cornerCommitment, 0.5f, 1f);
                _gripLimitProfile[i] = limit;
                _speedProfile[i] = Mathf.Min(ComputeTargetSpeedForCurvature(kappa, segIdx, acrossFrac: across) * _profilePace, limit);
                // Held flat out, it is no corner to brake for.
                if (held < TopMph - 0.01f) _cornerProfile[i] = _speedProfile[i];
            }
            else
            {
                _gripLimitProfile[i] = float.MaxValue;
                _speedProfile[i] = _segmentTargetMph[segIdx];
            }
        }

        BuildHeldCorners(n);

        // Two wrap-aware passes per direction so values settle across the loop seam.
        int passes = loop ? 2 : 1;
        for (int p = 0; p < passes; p++)
        {
            for (int i = 1; i < n; i++) ApplyAccelLimit(i, i - 1);
            if (loop) ApplyAccelLimit(0, n - 1);
        }
        for (int p = 0; p < passes; p++)
        {
            for (int i = n - 2; i >= 0; i--) ApplyBrakeLimit(i, i + 1);
            if (loop) ApplyBrakeLimit(n - 1, 0);
        }

        // The grip ceiling gets a braking zone of its own. It caps whatever is laid on top of the baked profile —
        // the live pace ratio and, above all, the tow (+12 mph at Watkins Glen) — but only where the car already
        // is. The profile's braking curve plus a flat boost is a braking curve 5 m/s too high: a car towed down
        // the back straight braked from there, met the corner's ceiling as a sudden 5 m/s step at turn-in, and
        // ran 6 m wide at the bus stop every lap of the race. Relaxed backward, the ceiling ends the tow where
        // braking has to start.
        for (int p = 0; p < passes; p++)
        {
            for (int i = n - 2; i >= 0; i--) ApplyGripLimitBraking(i, i + 1);
            if (loop) ApplyGripLimitBraking(n - 1, 0);
        }

        for (int p = 0; p < passes; p++)
        {
            for (int i = n - 2; i >= 0; i--) ApplyCornerBraking(i, i + 1);
            if (loop) ApplyCornerBraking(n - 1, 0);
        }

        _cornerMinAhead = (float[])_speedProfile.Clone();
        for (int p = 0; p < passes; p++)
            for (int i = n - 1; i >= 0; i--)
            {
                int next = i + 1 < n ? i + 1 : loop ? 0 : i;
                _cornerMinAhead[i] = _speedProfile[next] < _speedProfile[i] - 0.01f ? _cornerMinAhead[next] : _speedProfile[i];
            }
    }

    // The braking for the corners ahead, as ApplyBrakeLimit plans it.
    void ApplyCornerBraking(int i, int next)
    {
        float vNextMph = _cornerProfile[next];
        if (vNextMph >= float.MaxValue) return;
        float d = _mainSamples[next].distance - _mainSamples[i].distance;
        if (d < 0f) d += _mainLength;
        if (d <= 0f) return;
        float vNext = vNextMph * MphToMps;
        float vHere = Mathf.Min(_cornerProfile[i], Mathf.Max(_speedProfile[i], vNextMph));
        float decel = SampleDecel(vHere / ProfileStretch) * ProfileStretch;
        decel *= FrictionCircleHeadroom(i, vHere * MphToMps);
        if (_slopeAlongProfile != null) decel = Mathf.Max(0.5f, decel - _slopeAlongProfile[i]);
        float vMaxMph = Mathf.Sqrt(vNext * vNext + 2f * decel * d) * MpsToMph;
        if (vMaxMph < _cornerProfile[i]) _cornerProfile[i] = vMaxMph;
    }

    // The speed (mph) the corners ahead allow at `distance`, at this pace against the plan's (MaxValue: any).
    float CornerCapMphAt(float distance, float paceRatio)
    {
        float corner = SampleAlongLine(_cornerProfile, distance, 0f);
        return corner >= float.MaxValue ? corner
            : LaterBraking(Mathf.Min(corner * paceRatio + aiSpeedBoostMph, GripLimitAt(distance)), distance, paceRatio);
    }

    // A planned speed (mph) with the braking for the corner ahead left later: the same corner speed, `brakeLater` times the
    // braking to get down to it. The plan brakes at about three quarters of what the brakes have, so there is some to find.
    float LaterBraking(float mph, float distance, float paceRatio)
    {
        if (brakeLater == 1f || _cornerMinAhead == null || mph >= float.MaxValue) return mph;
        float corner = SampleAlongLine(_cornerMinAhead, distance, float.MaxValue) * paceRatio;
        return mph <= corner ? mph : Mathf.Sqrt(corner * corner + brakeLater * (mph * mph - corner * corner));
    }
    float[] _cornerMinAhead;   // the slowest speed the plan is braking down to, per main sample; its own where it isn't braking

    // The braking (m/s²) the corners ask of a car doing this speed (m/s) over the next second.
    public float CornerBrakingMps2(float speedMps)
    {
        if (_onPit) return 0f;
        float ahead = CornerCapMphAt(_distance + speedMps, Mathf.Max(0.1f, paceMultiplier) / _profilePace);
        return Mathf.Max(0f, speedMps - ahead * MphToMps);
    }

    void ApplyGripLimitBraking(int i, int next)
    {
        float vNextMph = _gripLimitProfile[next];
        if (vNextMph >= float.MaxValue) return;   // a straight ahead: nothing to brake for
        float d = _mainSamples[next].distance - _mainSamples[i].distance;
        if (d < 0f) d += _mainLength;
        if (d <= 0f) return;
        float vNext = vNextMph * MphToMps;
        // Sample the decel curve at roughly the speed the car brakes from here: its own profile speed.
        float vHere = Mathf.Min(_gripLimitProfile[i], Mathf.Max(_speedProfile[i], vNextMph));
        float decel = SampleDecel(vHere / ProfileStretch) * ProfileStretch;
        decel *= FrictionCircleHeadroom(i, vHere * MphToMps);
        float vMaxMph = Mathf.Sqrt(vNext * vNext + 2f * decel * d) * MpsToMph;
        if (vMaxMph < _gripLimitProfile[i]) _gripLimitProfile[i] = vMaxMph;
    }

    // Corner target from the driven line's real radius: v = √(r · a_lat). Same μ the physics friction circle
    // uses, so with cornerSpeedScale ≤ 1 the car is guaranteed lateral headroom instead of being commanded into
    // saturation (which is what strews understeering cars across the track when grip/speed tuning changes).
    // `atLimit`: the most the car can take this curvature at — no cornerSpeedScale margin.
    // `acrossFrac`: how far up the banking the line runs (0 bottom edge, 0.5 the middle - the published banking -
    // 1 the top), for the progressive banking under it (BankedGrip.BankAcross).
    float ComputeTargetSpeedForCurvature(float kappa, int segIdx, bool atLimit = false, float acrossFrac = 0.5f)
    {
        float topMph = TopMph;
        float radius = 1f / kappa;

        // What the car holds on this radius, measured (AIGrip, the skid pad): the share of the tyres' peak it keeps at the
        // speed it comes out at, then what the banking under this line adds (BankedGrip: the tyres thrown into the bank
        // and gravity's pull down it). Not the peak, and not the hand-drawn VehicleInfo.corneringSpeedCurve the plan
        // used to read - that sat ~9% under the car's real grip on every radius over 200 m, which put the AI 10-20 mph
        // under what it could hold through every fast oval turn.
        float flat = Mathf.Max(_bakedALatMaxMps2 * Mathf.Max(driverGrip, 0.05f), 0.1f);
        float bank = 0f;
        float capMph = topMph;
        var segs = (track != null && track.track != null) ? track.track.segments : null;
        bool haveSeg = segs != null && segIdx >= 0 && segIdx < segs.Length;
        if (haveSeg && Mathf.Abs(segs[segIdx].banking) > 0.01f)
            bank = Draftmaster.Sim.BankedGrip.BankAcross(segs[segIdx].banking, acrossFrac);
        float baseMph = AIGrip.BankedCornerSpeed(radius, flat, bank, 1f, CarDownforce) * MpsToMph;
        if (haveSeg)
        {
            var seg = segs[segIdx];
            // The segment's maxSpeed is not a cap here. On the generated tracks it is OvalGeometry /
            // RoadCourseGeometry's rough hint for the marker boards, worked out at a road car's 1.05 g, and it held
            // every oval corner 30-45 mph under what the car's grip and banking hold (Charlotte 109 mph planned,
            // 150 held) - the AI ran 20-40% off a real lap while the player's car, which never reads it, didn't.
            if (seg.maxSpeed > 0 && !cornerSpeedFromGrip) capMph = Mathf.Min(capMph, seg.maxSpeed);
        }
        return Mathf.Clamp(baseMph * (atLimit ? 1f : cornerSpeedScale), 5f, capMph);
    }

    // Friction circle: longitudinal authority shrinks with the lateral load already spent at this point of the
    // line — a_long = a_max · √(1 − (a_lat/a_latMax)²). This is what pushes braking zones back up the straight
    // (brake BEFORE turn-in) instead of assuming full brake force mid-corner, where the real car's rear lets go.
    float FrictionCircleHeadroom(int idx, float vMps)
    {
        if (_curvatureProfile == null || idx >= _curvatureProfile.Length || _bakedALatMaxMps2 <= 0.01f) return 1f;
        float frac = vMps * vMps * _curvatureProfile[idx] / AIGrip.Usable(_bakedALatMaxMps2 * Draftmaster.Sim.Downforce.GripScale(CarDownforce, vMps), vMps);
        // Floor keeps the relaxation passes progressing even where targets sit at the lateral limit.
        return Mathf.Max(0.15f, Mathf.Sqrt(Mathf.Clamp01(1f - frac * frac)));
    }

    float[] _slopeAlongProfile;   // gravity along the lap (m/s², + forward) on this car's line, dynamic cars only

    void ApplyAccelLimit(int i, int prev)
    {
        float d = _mainSamples[i].distance - _mainSamples[prev].distance;
        if (d < 0f) d += _mainLength;
        if (d <= 0f) return;
        float vPrev = _speedProfile[prev] * MphToMps;
        // What the engine really pulls (driven to the plan, the car gets exactly this), never less than the old
        // pace-stretched curve. A car slower than its pace still plans its own lower pull.
        float a = externalMotionController
            ? EngineAccelMps2(_speedProfile[prev]) * Mathf.Min(1f, paceMultiplier)
            : SampleAccel(_speedProfile[prev] / ProfileStretch) * ProfileStretch;
        a *= FrictionCircleHeadroom(prev, vPrev);
        if (_slopeAlongProfile != null) a = Mathf.Max(0.1f, a + _slopeAlongProfile[prev]);
        float vMaxMps = Mathf.Sqrt(vPrev * vPrev + 2f * a * d);
        float vMaxMph = vMaxMps * MpsToMph;
        if (vMaxMph < _speedProfile[i]) _speedProfile[i] = vMaxMph;
    }

    void ApplyBrakeLimit(int i, int next)
    {
        float d = _mainSamples[next].distance - _mainSamples[i].distance;
        if (d < 0f) d += _mainLength;
        if (d <= 0f) return;
        float vNext = _speedProfile[next] * MphToMps;
        float decel = SampleDecel(_speedProfile[i] / ProfileStretch) * ProfileStretch;
        decel *= FrictionCircleHeadroom(i, _speedProfile[i] * MphToMps);
        // Climbing (slope pulling back) helps the brakes; running downhill they have more to do.
        if (_slopeAlongProfile != null) decel = Mathf.Max(0.5f, decel - _slopeAlongProfile[i]);
        float vMaxMps = Mathf.Sqrt(vNext * vNext + 2f * decel * d);
        float vMaxMph = vMaxMps * MpsToMph;
        if (vMaxMph < _speedProfile[i]) _speedProfile[i] = vMaxMph;
    }

    float ProfileAt(float distance) => SampleAlongLine(_speedProfile, distance, 0f);

    // What this car's speed plan asks for (mph) at `distance` round the main lap at a pace of 1 - full racing pace,
    // whatever pace the plan is baked at right now (a formation lap or a caution runs it lower). Never over the grip
    // limit. 0 with no plan. A reference for a car with no plan of its own - the human under a caution.
    public float RacePaceMphAt(float distance)
    {
        if (_speedProfile == null || _speedProfile.Length == 0) return 0f;
        return Mathf.Min(ProfileAt(distance) / Mathf.Max(0.1f, _profilePace), GripLimitAt(distance));
    }

    // The braking the speed plan asks for over the next second (m/s²; 0 where it isn't slowing).
    public float PlannedDecelMps2()
    {
        if (_speedProfile == null || _speedProfile.Length == 0 || _onPit) return 0f;
        float v = Mathf.Max(_currentMph * MphToMps, 1f);
        return Mathf.Max(0f, (ProfileAt(_distance) - ProfileAt(_distance + v)) * MphToMps);
    }

    // The speed (mph) allowed here by the bends ahead at this car's distance off its line: each bend's line speed scaled
    // to the tighter radius of a car that far toward its inside (v ~ sqrt(r)), plus the braking from here to it.
    // MaxValue when the car is on its line or outside it.
    float OffLineCornerCapMph(float paceRatio)
    {
        if (_curvatureProfile == null || _insideSideProfile == null || _speedProfile == null || _mainSamples == null) return float.MaxValue;
        int n = _speedProfile.Length;
        if (n != _curvatureProfile.Length || n != _mainSamples.Count) return float.MaxValue;
        float off = LateralOnTrack - UntacticalLateral;   // + = right of the line
        if (Mathf.Abs(off) < 0.4f) return float.MaxValue;
        float decel = SampleDecel(_currentMph / ProfileStretch) * ProfileStretch * 0.85f * Mathf.Max(1f, brakeLater);
        if (decel <= 0.1f) return float.MaxValue;
        int i = SampleIndexAtOrBefore(_distance, n);
        float here = _mainSamples[i].distance;
        float best = float.MaxValue;
        for (int k = 0; k < n; k++)
        {
            int j = (i + k) % n;
            float d = _mainSamples[j].distance - here;
            if (d < 0f) d += _mainLength;
            if (d > offLineScanMetres) break;
            float kappa = _curvatureProfile[j];
            if (kappa < 0.002f) continue;   // r > 500 m: no bend to speak of
            float inward = off * _insideSideProfile[j];
            // No further inside the line there than the road goes: where the line is on the apex kerb there is nothing tighter.
            if (offLineWithinRoad && _lateralProfile != null && _lateralProfile.Length == n)
                inward = Mathf.Min(inward, _mainSamples[j].width * 0.5f - 1.4f - _lateralProfile[j] * _insideSideProfile[j]);
            if (inward <= 0.2f) continue;
            float r = 1f / kappa;
            float rIn = Mathf.Max(r - inward, r * 0.5f);
            float vMps = _speedProfile[j] * paceRatio * Mathf.Sqrt(rIn / r) * MphToMps;
            float allowed = Mathf.Sqrt(vMps * vMps + 2f * decel * d) * MpsToMph;
            if (allowed < best) best = allowed;
        }
        return best;
    }

    // Two wide through a road-course corner the inside car, with a car on its outside, cannot open out onto the line: it
    // goes round on the edge of the road it is on, a far tighter bend than the line's. At the line's speed it slid across
    // the road into the car outside it (Watkins Glen Turn 1 off the green, 2026-12-30: 5.9 m right of centre at turn-in
    // to the middle of the road at the exit, planned at 75 mph). The corner speed (mph) of a car holding one place across
    // the road, at each sample: its left edge, middle and right edge; and which way the road turns there (+1 right).
    float[][] _heldCorner;
    float[] _heldTurn;

    void BuildHeldCorners(int n)
    {
        _heldCorner = null;
        if (!holdPlaceCornerSpeed || TrackConditions.AiLanes || n < 8) return;
        _heldCorner = new[] { new float[n], new float[n], new float[n] };
        _heldTurn = new float[n];
        for (int i = 0; i < n; i++)
        {
            // Turning over a car length or so each way: the authored arcs join with a step.
            int a = i, b = i;
            for (int k = 0; k < 8 && Along(a, i) < 6f; k++) a = (a - 1 + n) % n;
            for (int k = 0; k < 8 && Along(i, b) < 6f; k++) b = (b + 1) % n;
            float turn = Vector2.SignedAngle(_mainSamples[a].tangent, _mainSamples[b].tangent) * Mathf.Deg2Rad;
            float kappa = -turn / Mathf.Max(1f, Along(a, b));   // + = right
            _heldTurn[i] = Mathf.Sign(kappa);
            int seg = SegmentIndexAt(_mainSamples[i].distance);
            for (int e = 0; e < 3; e++)
            {
                float lat = (e - 1) * _mainSamples[i].width * 0.5f;
                float path = Mathf.Abs(kappa) / Mathf.Max(0.3f, 1f - lat * kappa);
                _heldCorner[e][i] = path < 0.002f ? float.MaxValue
                    : Mathf.Min(ComputeTargetSpeedForCurvature(path, seg) * _profilePace,
                                ComputeTargetSpeedForCurvature(path, seg, atLimit: true) * Mathf.Clamp(cornerCommitment, 0.5f, 1f));
            }
        }
        float Along(int from, int to) => Mathf.Repeat(_mainSamples[to].distance - _mainSamples[from].distance, Mathf.Max(1f, _mainLength));
    }

    // The speed (mph) allowed here by the bends ahead for a car held on its place on the road by one alongside on the
    // outside of them (roadWallLo / roadWallHi), braking included. MaxValue with nobody there.
    float HeldCornerCapMph()
    {
        if (_heldCorner == null || _mainSamples == null || _heldTurn.Length != _mainSamples.Count) return float.MaxValue;
        bool left = !float.IsInfinity(roadWallLo), right = !float.IsInfinity(roadWallHi);
        if (holdsPlace) left = right = true;
        if (!left && !right) return float.MaxValue;
        float decel = SampleDecel(_currentMph / ProfileStretch) * ProfileStretch * 0.85f;
        if (decel <= 0.1f) return float.MaxValue;
        int n = _heldTurn.Length, i = SampleIndexAtOrBefore(_distance, n);
        float here = _mainSamples[i].distance, best = float.MaxValue, lat = LateralOnTrack;
        for (int k = 0; k < n; k++)
        {
            int j = (i + k) % n;
            float d = _mainSamples[j].distance - here;
            if (d < 0f) d += _mainLength;
            if (d > offLineScanMetres) break;
            if (!(_heldTurn[j] > 0f ? left : right)) continue;
            float across = Mathf.Clamp(lat / Mathf.Max(1f, _mainSamples[j].width * 0.5f), -1f, 1f);
            float edge = _heldCorner[across < 0f ? 0 : 2][j], middle = _heldCorner[1][j];
            if (middle == float.MaxValue || edge == float.MaxValue) continue;
            float vMps = Mathf.Lerp(middle, edge, Mathf.Abs(across)) * holdPlaceCornerScale * MphToMps;
            best = Mathf.Min(best, Mathf.Sqrt(vMps * vMps + 2f * decel * d) * MpsToMph);
        }
        return best;
    }

    // The speed (mph) the car races at here on a clear road, with the profile's pace scaled by paceScale and
    // capped at the grip limit — what a car placed mid-lap should already be doing.
    public float RacePaceMphAt(float distance, float paceScale = 1f)
    {
        if (_speedProfile == null) return 0f;
        return Mathf.Min(ProfileAt(distance) * Mathf.Max(0.1f, paceScale), GripLimitAt(distance));
    }

    // The grip ceiling at this distance (mph); MaxValue on a straight or with no profile built.
    float GripLimitAt(float distance) => SampleAlongLine(_gripLimitProfile, distance, float.MaxValue);

    float SampleAlongLine(float[] profile, float distance, float empty)
    {
        if (profile == null || profile.Length == 0 || _mainSamples == null) return empty;
        if (_mainLength > 0f) distance = ((distance % _mainLength) + _mainLength) % _mainLength;
        int n = profile.Length;
        int lo = SampleIndexAtOrBefore(distance, n);
        int hi = (lo + 1) % n;
        float dLo = _mainSamples[lo].distance;
        float dHi = _mainSamples[hi].distance;
        if (hi <= lo) dHi += _mainLength;
        float denom = dHi - dLo;
        float t = denom > 0f ? Mathf.Clamp01((distance - dLo) / denom) : 0f;
        // A straight's MaxValue next to a corner's ceiling would lerp to nonsense: take the tighter end.
        if (profile[lo] >= float.MaxValue || profile[hi] >= float.MaxValue) return Mathf.Min(profile[lo], profile[hi]);
        return Mathf.Lerp(profile[lo], profile[hi], t);
    }

    float ComputeTargetSpeedForSegment(TrackInfoV2.TrackSegment seg)
    {
        float topMph = TopMph;
        if (seg.maxSpeed > 0) return Mathf.Min(topMph, seg.maxSpeed);
        if (seg.type == TrackInfoV2.SegmentType.Straight || Mathf.Approximately(seg.angle, 0f)) return topMph;

        float radius = seg.length / Mathf.Max(Mathf.Abs(seg.angle) * Mathf.Deg2Rad, 1e-4f);
        float baseMph;
        if (vehicleInfo != null && vehicleInfo.maxLateralG > 0.01f)
        {
            // What the car holds on this radius and bank (AIGrip, measured): the track conditions (incl. the AI bonus),
            // the driver's own grip and the tyres' wear.
            float gripMul = TrackConditions.AiEffective * Mathf.Max(driverGrip, 0.05f);
            var tireModel = GetComponent<TireModel>();
            if (tireModel != null) gripMul *= tireModel.OverallGrip;
            else { var tire = GetComponent<TireState>(); if (tire != null) gripMul *= tire.GripMultiplier; }
            float aLatMps2 = vehicleInfo.maxLateralG * Mathf.Max(0.05f, gripMul) * 9.81f;
            baseMph = AIGrip.BankedCornerSpeed(radius, aLatMps2, seg.banking, 1f, CarDownforce) * MpsToMph;
        }
        else
        {
            baseMph = fallbackCornerMph;
        }
        return Mathf.Clamp(baseMph * cornerSpeedScale, 5f, topMph);
    }

    void UpdateSpeedToward(float targetMph)
    {
        // Pace above 1 stretches the longitudinal envelope — accel/decel curves sampled at the
        // pace-normalised speed and scaled up, top-speed ceiling raised to match. Sub-1 pace keeps
        // the stock envelope (formation laps just chase lower targets with normal urgency).
        float stretch = Mathf.Max(1f, paceMultiplier);
        float topMph = TopMph * stretch;
        if (_currentMph < targetMph)
        {
            float accel = SampleAccel(_currentMph / stretch) * stretch;
            // Gearbox shapes the live accel (gear torque curve + brief drive-cut on a shift). It averages ~1
            // so overall pace is preserved; the static speed profile is left untouched (built without it).
            if (_gearbox != null) accel *= _gearbox.AccelMultiplier;
            _currentMph += accel * MpsToMph * Time.fixedDeltaTime;
            if (_currentMph > targetMph) _currentMph = targetMph;
        }
        else if (_currentMph > targetMph)
        {
            float decelMphPerSec = SampleDecel(_currentMph / stretch) * stretch * MpsToMph;
            // Avoidance can demand a firmer brake than the authored decel curve (which may be too weak to stop a
            // closing car before contact). aiMinDecelMphPerSec is the floor on braking authority for that frame.
            if (aiMinDecelMphPerSec > 0f) decelMphPerSec = Mathf.Max(decelMphPerSec, aiMinDecelMphPerSec);
            _currentMph -= decelMphPerSec * Time.fixedDeltaTime;
            if (_currentMph < targetMph) _currentMph = targetMph;
        }
        // aiSpeedBoostMph is aero (slipstream) — it legitimately carries a car past its stock flat-out
        // speed, so the ceiling rises with it. Without this the boost is a dead letter on the straights.
        _currentMph = Mathf.Clamp(_currentMph, 0f, topMph + Mathf.Max(0f, aiSpeedBoostMph));
    }

    // The car's top speed (mph) at this track: the vehicle's, stretched by the package (TrackConditions.PackageSpeedScale).
    float TopMph => (vehicleInfo != null ? vehicleInfo.topSpeed : 200f) * Mathf.Max(0.1f, TrackConditions.PackageSpeedScale);

    // The engine's pull (m/s^2) at this speed as the physics gives this car (PlayerVehicleController): the accel curve
    // stretched by the AI's power, times the conditions' power (EffectivePower), that AI power and the package. The
    // speed plan's straights used the bare curve, a fifth under what the engine pulls, and driving to the plan held the
    // throttle at ~83% down every straight - the AI never once ran wide open.
    float EngineAccelMps2(float mph)
    {
        float aiPower = TrackConditions.AiPowerScale;
        return SampleAccel(mph / Mathf.Max(1f, aiPower)) * TrackConditions.EffectivePower * aiPower
               * Mathf.Max(0.1f, TrackConditions.PackageSpeedScale);
    }

    float SampleAccel(float mph)
    {
        if (vehicleInfo == null || vehicleInfo.accelerationCurve == null || vehicleInfo.accelerationCurve.length == 0)
            return fallbackAccel;
        return Mathf.Max(0f, vehicleInfo.accelerationCurve.Evaluate(mph));
    }

    float SampleDecel(float mph)
    {
        if (vehicleInfo == null || vehicleInfo.decelerationCurve == null || vehicleInfo.decelerationCurve.length == 0)
            return fallbackDecel;
        return Mathf.Max(0.1f, vehicleInfo.decelerationCurve.Evaluate(mph));
    }
}
