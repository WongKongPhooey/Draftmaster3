using UnityEngine;

// Aerodynamic draft field: who is towing whom, and who is being side-drafted.
//
// Two effects, both computed in TRACK space (distance along the centerline + signed lateral) so they work the
// same for AI splines and the free-driven player:
//  - SLIPSTREAM (tow): tucked in behind a car within draftingMaxGap and laterally aligned — the leader punches
//    the hole in the air. Factor 0..1 with linear falloff over gap and misalignment. Consumed by
//    PlayerVehicleController (real drag reduction: extra accel + raised top-speed ceiling) and by
//    AIRacingBehaviour (target-speed boost, so the brain actually ASKS for the extra speed the physics allows).
//  - SIDE DRAFT: a rival's nose alongside our rear quarter dumps turbulent air on the spoiler — drag and
//    top-speed loss for US, the car ahead in the overlap. The classic NASCAR tool for stalling a pass. Factor
//    0..1 summed over attackers. Consumed by PlayerVehicleController only; kinematic (non-dynamic-model) cars
//    have no drag model to penalise.
//
// Geometry constants live here so the player's physics and the AI's targeting agree on what "in the draft" means.
// Per-vehicle strength/gates (draftingMaxGap, draftingMinSpeed, bonuses) come from VehicleInfo.
public static class DraftAero
{
    public const float TowLateralHalfWidth = 2.5f; // |lateral delta| (m) within which a follower catches the tow
    public const float SideLateralMin = 1.1f;      // closer than this is door-banging contact, not aero
    public const float SideLateralMax = 3.2f;      // beyond this the wake misses the spoiler
    public const float SideOverlapLength = 6.5f;   // centre-to-centre longitudinal window (m) for a nose-on-quarter overlap
    public const float SpeedRampMph = 15f;         // effects fade in over this band below draftingMinSpeed (no hard pop)

    // How much a full tow is worth at this speed against what it is worth at ReferenceMps (~168 mph). The hole a car
    // punches in the air saves the follower drag, and drag goes with v², so a short track's 110 mph straight gets a
    // third of the slingshot a 1.5-mile oval's 185 does (NR2003 shapes its draft as (v / vTop)^10). Ovals only:
    // the plate tracks' pack racing was tuned on the flat value, and on a road course it took Watkins Glen's
    // 130-150 mph straights to two thirds of the tow and its passes from 22 to 10 (16 cars x 4 laps, four rosters).
    // Off (TrackConditions.DraftBySpeed), there and elsewhere: 1.
    public const float ReferenceMps = 75f;
    public static float SpeedShare(float speedMps)
    {
        // Plate tracks: NR2003's (v / vTop)^10 against the plate speed (Draftmaster.Sim.PlateDraft) - nothing off a
        // rolling start, all of it at pack speed.
        if (TrackConditions.PlateMph > 0f)
        {
            float share = Draftmaster.Sim.PlateDraft.SpeedShare(speedMps, TrackConditions.PlateMph / 2.237f);
            // A pack doesn't drop a car that has scrubbed off a few mph (Draftmaster.Sim.PackAir).
            return TrackConditions.AiPackRacing
                ? Mathf.Max(share, Draftmaster.Sim.PackAir.SpeedShare(speedMps, TrackConditions.PlateMph / 2.237f)) : share;
        }
        if (!TrackConditions.DraftBySpeed || TrackConditions.AiPackRacing || !TrackConditions.AiLanes) return 1f;
        float q = speedMps / ReferenceMps;
        return Mathf.Clamp(q * q, 0f, 1.3f);
    }

    // Total main-spline length for a track, read from any registered AI driving it — the player's own controller
    // has no notion of lap length. 0 when no AI shares the track, and then there is nobody to draft anyway.
    public static float TrackLengthFor(TrackBuilder track)
    {
        if (track == null) return 0f;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d != null && d.track == track && d.TrackLength > 0f) return d.TrackLength;
        }
        return 0f;
    }

    // Evaluate the draft field at one car's track pose. tow = strongest slipstream caught (0..1) and the car
    // providing it; sideDraft = accumulated side-draft suffered (0..1) from cars with a nose on our quarter.
    public static void Compute(TrackBuilder track, float trackLen, float myDist, float myLat, float mySpeedMph,
                               GameObject self, VehicleInfo vi,
                               out float tow, out GameObject towSource, out float sideDraft)
        => Compute(track, trackLen, myDist, myLat, mySpeedMph, self, vi, out tow, out towSource, out sideDraft, out _);

    // ...and how much of a straight the car is on (0..1, StraightShare): down a straight the tow reaches further
    // back (folded into tow here) and is worth more - TowWorthScale(straight), for the consumer to multiply in.
    public static void Compute(TrackBuilder track, float trackLen, float myDist, float myLat, float mySpeedMph,
                               GameObject self, VehicleInfo vi,
                               out float tow, out GameObject towSource, out float sideDraft, out float straight)
        => Compute(track, trackLen, myDist, myLat, mySpeedMph, self, vi, out tow, out towSource, out sideDraft, out straight, out _);

    // ...and the close draft (0..1, Draftmaster.Sim.CloseDraft): how hard the bumper ahead is sucking us up to it. 0 off
    // the pack tracks.
    public static void Compute(TrackBuilder track, float trackLen, float myDist, float myLat, float mySpeedMph,
                               GameObject self, VehicleInfo vi,
                               out float tow, out GameObject towSource, out float sideDraft, out float straight,
                               out float close)
    {
        tow = 0f; sideDraft = 0f; towSource = null; straight = 0f; close = 0f;
        _close = 0f;
        if (track == null || trackLen <= 0f || vi == null) return;

        // Aero only matters at speed: ramp in just under draftingMinSpeed so the effect doesn't pop on.
        float speed01 = Mathf.Clamp01((mySpeedMph - (vi.draftingMinSpeed - SpeedRampMph)) / SpeedRampMph);
        if (speed01 <= 0f) return;

        straight = StraightShare(track, trackLen, myDist);
        float maxGap = vi.draftingMaxGap * TrackConditions.DraftRangeScale * Draftmaster.Sim.StraightDraft.RangeScale(straight);

        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null || !d.isActiveAndEnabled || d.gameObject == self || PitRoad.IsDrivingDown(d)) continue;
            if (d.track != track || d.TrackLength <= 0f) continue;
            Accumulate(trackLen, myDist, myLat, d.DistanceOnTrack, d.LateralOnTrack, maxGap, d.gameObject,
                       ref tow, ref towSource, ref sideDraft);
        }

        // Free-driven human car(s) — absent from RaceField, projected onto the centerline by their controller.
        var obstacles = RaceObstacles.All;
        for (int i = 0; i < obstacles.Count; i++)
        {
            var p = obstacles[i];
            if (p == null || p.gameObject == self || p.ObstacleTrack != track) continue;
            Accumulate(trackLen, myDist, myLat, p.TrackDistance, p.TrackLateral, maxGap, p.gameObject,
                       ref tow, ref towSource, ref sideDraft);
        }

        tow *= speed01;
        sideDraft = Mathf.Clamp01(sideDraft) * speed01;
        if (TrackConditions.AiPackRacing)
            close = _close * Draftmaster.Sim.CloseDraft.OnShare(mySpeedMph / 2.237f, TrackConditions.PlateMph / 2.237f);
    }

    // The strongest close draft the cars ahead give, while Compute runs (single-threaded, like _chain).
    static float _close;

    // How much of a straight the road is (0..1) at this distance round the lap (Draftmaster.Sim.StraightDraft): 1 down
    // a straight, where the tow reaches further and is worth more; 0 through a turn, where it is as it always was.
    // Always 0 on a plate track, whose pack racing was tuned on the tow as it stands and whose turns are drafted flat
    // out like the straights anyway.
    public static float StraightShare(TrackBuilder track, float trackLen, float myDist)
    {
        if (TrackConditions.PlateMph > 0f || TrackConditions.AiPackRacing) return 0f;
        if (track == null || trackLen <= 0f) return 0f;
        var info = track.track;
        if (info == null || info.segments == null || info.segments.Length == 0) return 0f;
        // The spline's distance (chords of the sampled centreline) against the segments' own arc lengths.
        return StraightShareOn(info, myDist / trackLen);
    }

    // The road's geometry alone, at `lapFraction` (0..1) of the way round the segments - no plate gate.
    public static float StraightShareOn(TrackInfoV2 info, float lapFraction)
    {
        if (info == null || info.segments == null || info.segments.Length == 0) return 0f;
        var prof = ProfileFor(info);
        if (prof.lapLength <= 0f) return 0f;
        return Draftmaster.Sim.StraightDraft.Share(prof.lengths, prof.cumTurn, prof.lapLength, lapFraction * prof.lapLength);
    }

    // What a tow is worth here against what it is worth through a turn: multiplies the tow's extra acceleration, its
    // raised top speed and the AI's ask for them.
    public static float TowWorthScale(float straight) => Draftmaster.Sim.StraightDraft.TowScale(straight);

    sealed class TurnProfile
    {
        public TrackInfoV2.TrackSegment[] segments;
        public float[] lengths;
        public float[] cumTurn;
        public float lapLength;
    }
    static readonly System.Collections.Generic.Dictionary<TrackInfoV2, TurnProfile> _turnProfiles =
        new System.Collections.Generic.Dictionary<TrackInfoV2, TurnProfile>();

    static TurnProfile ProfileFor(TrackInfoV2 info)
    {
        var segs = info.segments;
        if (_turnProfiles.TryGetValue(info, out var prof) && prof.segments == segs && prof.lengths.Length == segs.Length)
            return prof;
        prof = new TurnProfile { segments = segs, lengths = new float[segs.Length] };
        var angles = new float[segs.Length];
        for (int i = 0; i < segs.Length; i++)
        {
            prof.lengths[i] = Mathf.Max(0f, segs[i].length);
            prof.lapLength += prof.lengths[i];
            angles[i] = segs[i].type == TrackInfoV2.SegmentType.Turn ? Mathf.Abs(segs[i].angle) * Mathf.Deg2Rad : 0f;
        }
        prof.cumTurn = Draftmaster.Sim.StraightDraft.CumulativeTurn(prof.lengths, angles);
        _turnProfiles[info] = prof;
        return prof;
    }

    public const float PushLateral = 1.4f;     // |lateral delta| (m) for a car behind to count as in our line
    public const float PushLinkGap = 11f;      // centre to centre (m): a car further back than this is not pushing. Was 9: with the
                                               // pack following at 7.4 m (8.7 in the turns) the line behind fell out of it and the
                                               // car at the head of a train lost its push (Daytona, 2026-11-21).
    // The same on a pack track. A car whose engine runs hot hangs back (AIRacingBehaviour.packHotFollowGap), and at 11 m
    // it dropped out of the link and split its line into two of different speeds.
    public const float PackPushLinkGap = 13f;
    public static float LinkGap => TrackConditions.AiPackRacing ? PackPushLinkGap : PushLinkGap;
    public const int PushMaxChain = 8;
    static readonly System.Collections.Generic.List<float> _chain = new System.Collections.Generic.List<float>(16);
    static readonly System.Collections.Generic.List<float> _chainAhead = new System.Collections.Generic.List<float>(16);

    // The push of the line we are in (0..1): the cars nose to tail with us in our lane, each within PushLinkGap of the
    // next, counted up and down the line from us. One other car is worth a good part of it; a long line more, with
    // diminishing returns. This is what makes a lane with more cars in it run faster, and a car that pulls out alone
    // fall back - superspeedway racing in one number.
    // In pack racing every car in a line gets the whole line's push, the cars pushing as well as the car at the head. Until
    // 2026-12-18 only the cars BEHIND counted, so each car in a line was pushed a little harder than the one behind it
    // and pulled away from it until the link broke: every Daytona line stretched to the 11 m link, ~13 m centre to
    // centre (1.5 car lengths of air) whatever follow gap the AI asked for. Moving as one, the tow closes the line up.
    public static float Push(TrackBuilder track, float trackLen, float myDist, float myLat, float mySpeedMph,
                             GameObject self, VehicleInfo vi)
    {
        if (track == null || trackLen <= 0f || vi == null) return 0f;
        float speed01 = Mathf.Clamp01((mySpeedMph - (vi.draftingMinSpeed - SpeedRampMph)) / SpeedRampMph);
        if (speed01 <= 0f) return 0f;
        float window = LinkGap * PushMaxChain;
        _chain.Clear();
        _chainAhead.Clear();
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null || !d.isActiveAndEnabled || d.gameObject == self || PitRoad.IsDrivingDown(d)) continue;
            if (d.track != track || d.TrackLength <= 0f) continue;
            AddBehind(trackLen, myDist, myLat, d.DistanceOnTrack, d.LateralOnTrack, window);
        }
        var obstacles = RaceObstacles.All;
        for (int i = 0; i < obstacles.Count; i++)
        {
            var p = obstacles[i];
            if (p == null || p.gameObject == self || p.ObstacleTrack != track) continue;
            AddBehind(trackLen, myDist, myLat, p.TrackDistance, p.TrackLateral, window);
        }
        if (_chain.Count == 0 && _chainAhead.Count == 0) return 0f;
        // The line ahead counts only in pack racing (the plate tracks). On an intermediate the push is a small share
        // (Texas 0.3) and the oval trains hold their own gap: pushed by the cars ahead as well, the back of every train
        // ran into it - Texas on the phone, 2026-12-18, six cautions in 14 minutes, three of them at the restart.
        int ahead = TrackConditions.AiPackRacing ? LinkedCount(_chainAhead) : 0;
        int count = Mathf.Min(PushMaxChain, LinkedCount(_chain) + ahead);
        return (1f - Mathf.Pow(0.55f, count)) * speed01;
    }

    // How many of these gaps (m from us, one way along the line) chain on from us, each within PushLinkGap of the last.
    static int LinkedCount(System.Collections.Generic.List<float> gaps)
    {
        // Insertion sort in place: the chain is a handful of cars, and List.Sort allocated on every call
        // (~20 allocations a frame across the field, profiled 2026-12-17).
        for (int i = 1; i < gaps.Count; i++)
        {
            float v = gaps[i];
            int j = i - 1;
            while (j >= 0 && gaps[j] > v) { gaps[j + 1] = gaps[j]; j--; }
            gaps[j + 1] = v;
        }
        int count = 0;
        float prev = 0f, link = LinkGap;
        for (int i = 0; i < gaps.Count && count < PushMaxChain; i++)
        {
            if (gaps[i] - prev > link) break;
            prev = gaps[i];
            count++;
        }
        return count;
    }

    // The wake of the pack ahead (0..1, Draftmaster.Sim.PackAir): what brings a car that has dropped off the back up to it
    // again. From the nearest car ahead in any lane, so long as it is racing: a wreck or a car limping round drags no
    // air along. 0 off the pack tracks and at anything well under pack speed (PlateDraft).
    public static float PackWake(TrackBuilder track, float trackLen, float myDist, float mySpeedMph, GameObject self)
    {
        if (!TrackConditions.AiPackRacing || track == null || trackLen <= 0f) return 0f;
        float racingMph = TrackConditions.PlateMph * 0.75f;
        if (mySpeedMph < racingMph) return 0f;
        float nearest = float.MaxValue;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null || !d.isActiveAndEnabled || d.gameObject == self || PitRoad.IsDrivingDown(d)) continue;
            if (d.track != track || d.TrackLength <= 0f || d.CurrentMph < racingMph) continue;
            nearest = NearerAhead(nearest, d.DistanceOnTrack - myDist, trackLen);
        }
        var obstacles = RaceObstacles.All;
        for (int i = 0; i < obstacles.Count; i++)
        {
            var p = obstacles[i];
            if (p == null || p.gameObject == self || p.ObstacleTrack != track || p.SpeedMph < racingMph) continue;
            nearest = NearerAhead(nearest, p.TrackDistance - myDist, trackLen);
        }
        return Draftmaster.Sim.PackAir.Wake(nearest) * SpeedShare(mySpeedMph / 2.237f);
    }

    static float NearerAhead(float nearest, float gap, float trackLen)
    {
        if (gap > trackLen * 0.5f) gap -= trackLen;
        else if (gap < -trackLen * 0.5f) gap += trackLen;
        return gap > 0f && gap < nearest ? gap : nearest;
    }

    // How much of this car's grille the cars ahead cover (0..1, the most any one of them does) - what heats the engine
    // (Draftmaster.Sim.EngineTemp). Same track-space pose as the draft field.
    // `taped`: how far into their wake a heavily taped grille is instead, which reaches further back (GrilleTape.Wake).
    public static float RadiatorCover(TrackBuilder track, float trackLen, float myDist, float myLat, GameObject self, bool taped = false)
    {
        if (track == null || trackLen <= 0f) return 0f;
        float reach = Draftmaster.Sim.EngineTemp.CarLength + (taped ? Draftmaster.Sim.GrilleTape.CleanGap : Draftmaster.Sim.EngineTemp.CleanGap);
        float cover = 0f;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null || !d.isActiveAndEnabled || d.gameObject == self || PitRoad.IsDrivingDown(d)) continue;
            if (d.track != track || d.TrackLength <= 0f) continue;
            cover = Mathf.Max(cover, CoverFrom(trackLen, myDist, myLat, d.DistanceOnTrack, d.LateralOnTrack, reach, taped));
        }
        var obstacles = RaceObstacles.All;
        for (int i = 0; i < obstacles.Count; i++)
        {
            var p = obstacles[i];
            if (p == null || p.gameObject == self || p.ObstacleTrack != track) continue;
            cover = Mathf.Max(cover, CoverFrom(trackLen, myDist, myLat, p.TrackDistance, p.TrackLateral, reach, taped));
        }
        return cover;
    }

    // The hot air this car is driving through on a pack track (0..1, Draftmaster.Sim.EngineTemp.PackHeat01): every car
    // running ahead of it, in its own lane and the ones beside it. 0 off the pack tracks.
    public static float PackHeat(TrackBuilder track, float trackLen, float myDist, float myLat, GameObject self)
    {
        if (!TrackConditions.AiPackRacing || track == null || trackLen <= 0f) return 0f;
        float cars = 0f;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null || !d.isActiveAndEnabled || d.gameObject == self || PitRoad.IsDrivingDown(d)) continue;
            if (d.track != track || d.TrackLength <= 0f) continue;
            cars += Draftmaster.Sim.EngineTemp.PackHeatFrom(NearerAhead(float.MaxValue, d.DistanceOnTrack - myDist, trackLen), d.LateralOnTrack - myLat);
        }
        var obstacles = RaceObstacles.All;
        for (int i = 0; i < obstacles.Count; i++)
        {
            var p = obstacles[i];
            if (p == null || p.gameObject == self || p.ObstacleTrack != track) continue;
            cars += Draftmaster.Sim.EngineTemp.PackHeatFrom(NearerAhead(float.MaxValue, p.TrackDistance - myDist, trackLen), p.TrackLateral - myLat);
        }
        return Draftmaster.Sim.EngineTemp.PackHeat01(cars);
    }

    static float CoverFrom(float trackLen, float myDist, float myLat, float otherDist, float otherLat, float reach, bool taped)
    {
        float g = otherDist - myDist; // + = other car ahead of us
        if (g > trackLen * 0.5f) g -= trackLen;
        else if (g < -trackLen * 0.5f) g += trackLen;
        if (g <= 0f || g > reach) return 0f;
        return taped ? Draftmaster.Sim.GrilleTape.Wake(g, otherLat - myLat)
            : Draftmaster.Sim.EngineTemp.Cover(g, otherLat - myLat, TrackConditions.AiPackRacing
                ? Draftmaster.Sim.EngineTemp.PackHoldGap : Draftmaster.Sim.EngineTemp.HoldGap);
    }

    static void AddBehind(float trackLen, float myDist, float myLat, float otherDist, float otherLat, float window)
    {
        float g = myDist - otherDist;   // + = other car behind us
        if (g > trackLen * 0.5f) g -= trackLen;
        else if (g < -trackLen * 0.5f) g += trackLen;
        if (Mathf.Abs(g) <= 0.5f || Mathf.Abs(g) > window || Mathf.Abs(otherLat - myLat) > PushLateral) return;
        if (g > 0f) _chain.Add(g);
        else _chainAhead.Add(-g);
    }

    static void Accumulate(float trackLen, float myDist, float myLat, float otherDist, float otherLat,
                           float maxGap, GameObject other,
                           ref float tow, ref GameObject towSource, ref float sideDraft)
    {
        float g = otherDist - myDist; // + = other car ahead of us
        if (g > trackLen * 0.5f) g -= trackLen;
        else if (g < -trackLen * 0.5f) g += trackLen;
        float latDelta = Mathf.Abs(otherLat - myLat);

        // Slipstream: behind them, aligned. Strongest bumper-to-bumper on their line. How far back it reaches is the
        // car's own range times the track's (TrackConditions.DraftRangeScale), and further down a straight
        // (Draftmaster.Sim.StraightDraft) - worked out once per car in Compute.
        if (g > 0f && g <= maxGap && latDelta <= TowLateralHalfWidth)
        {
            float f = (1f - g / Mathf.Max(maxGap, 0.1f)) * (1f - latDelta / TowLateralHalfWidth);
            if (f > tow) { tow = f; towSource = other; }
            _close = Mathf.Max(_close, Draftmaster.Sim.CloseDraft.Share(g, latDelta));
        }

        // Side draft ON US: they sit behind us (g < 0) inside the overlap window, one lane over — their nose is
        // beside our rear quarter, stealing air off our spoiler. Peaks mid-overlap (nose at our rear wheel),
        // fades to zero both fully alongside and barely overlapped.
        if (g < 0f && g >= -SideOverlapLength && latDelta > SideLateralMin && latDelta <= SideLateralMax)
        {
            float half = SideOverlapLength * 0.5f;
            float longFrac = 1f - Mathf.Abs(-g - half) / half;
            float latFrac = 1f - (latDelta - SideLateralMin) / (SideLateralMax - SideLateralMin);
            sideDraft += Mathf.Clamp01(longFrac) * Mathf.Clamp01(latFrac);
        }
    }
}
