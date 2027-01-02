using System.Collections.Generic;
using Draftmaster.Sim;
using UnityEngine;

// The restart queue under a full-course caution (rules: Draftmaster.Sim.CautionOrder). FullCourseCaution takes it from
// the running order the moment the caution comes out, and it changes only these ways while the caution runs:
//
//   * a car that stops on the track, for any length of time, is dropped from it;
//   * once that car is back up to speed (rejoinMph, 30) it takes its place on the road;
//   * a car that pits loses its place, and takes whatever place it is in on the road when it leaves pit road;
//   * the NASCAR tail rules: a car that comes onto pit road while it is closed, or speeds on pit road (PitLimiter), restarts
//     from the tail; and so do the cars waved round for a lap back: the free pass - the first car a lap down at the flag,
//     unless it brought the caution out - as soon as the safety car has the leader (StepWaves), and the wave-arounds -
//     lapped cars lined up ahead of the restart leader that did not pit - as the field is told the green is coming
//     (UpdateDoubleFile). Nothing is added to their lap count: the field and the safety car move down to the inside, they
//     go by on the outside and drive on round at racing speed to the back of the train. Lapped cars line up behind the
//     lead lap;
//   * an AI car still damaged once pit road has shut goes to the tail, and pits from there (PitStopController).
//
// The order is what the position readout and the classification show for as long as the caution lasts
// (RacePositionTracker sorts by it), and the field drives into it: a car that stopped and rejoined at the back, with
// anybody behind it who is due ahead of it, slows and moves down to the inside to be passed (FormationController,
// PaceLapAssist for the player), and the cars due ahead go by it on the outside. So does a car sent to the tail, and -
// once the order is settled for the restart - a lapped car (MustGiveWay), and any AI car out of order on the road by
// more than a neighbour's swap (ShouldYield). Nobody else passes under the caution. Off the queue (pit road, stopped) a
// car is shown where it would rejoin (DisplayKey).
//
// Single file until the order is settled for the restart; then two-wide, as at the start (RestartSlots): once pit road
// has shut for the last time and the last car is off it, each car is given a slot in a two-wide line-up from the queue,
// and the field doubles up for the green on the formation lap's columns and rows (FormationController, PaceLapAssist).
public static class CautionLineup
{
    static readonly CautionOrder _order = new();
    static readonly RestartSlots _slots = new();
    static readonly HashSet<Transform> _yielding = new();
    static readonly List<int> _scratch = new();
    static readonly List<double> _scratchDist = new();
    static readonly Dictionary<Transform, PlayerVehicleController> _pvcOf = new();
    static readonly Dictionary<int, Transform> _tfOf = new();
    static readonly Dictionary<Transform, PitLimiter> _limiterOf = new();
    static readonly Dictionary<Transform, PitStopController> _pitOf = new();
    static readonly Dictionary<Transform, int> _violations = new();
    static readonly Dictionary<int, Vector3> _lastPos = new();   // where each car was last step
    static readonly Dictionary<int, float> _behindPaceCar = new();
    static readonly List<int> _waved = new();
    static readonly List<(Transform car, float at)> _passing = new();   // waved cars getting by the field, and where they are
    static readonly List<(Transform car, float toTrain)> _rounding = new();   // ...and those by it, and how far (m) they are from the back of it

    // A car has just been sent to the tail or waved round (the HUD / commentary can say so).
    public static event System.Action<Transform, TailReason> SentToTail;

    // A caution's restart queue is frozen and in force.
    public static bool Active { get; private set; }

    // The queue from the tracker's running order now; `stopped` = cars already stopped on the track, dropped from it at
    // once. A car is stopped under `stoppedMph` and rejoins (at the back) at `rejoinMph`.
    // With the tracker the laps are known too: the free pass is picked now, from the order at the flag.
    public static void Begin(RacePositionTracker rt, IEnumerable<Transform> stopped, float stoppedMph, float rejoinMph)
    {
        List<Transform> running = null;
        _scratchDist.Clear();
        if (rt != null)
        {
            running = new List<Transform>();
            var order = rt.Order;
            for (int i = 0; i < order.Count; i++)
                if (order[i] != null && order[i].tf != null) { running.Add(order[i].tf); _scratchDist.Add(order[i].progress); }
        }
        Begin(running, _scratchDist, rt != null ? rt.TrackLength : 0f, stopped, stoppedMph, rejoinMph);
        _order.PickFreePass();
        if (_order.HasFreePass && _tfOf.TryGetValue(_order.FreePass, out var fp) && fp != null)
            Debug.Log($"[Caution] free pass: {fp.name} (first car a lap down) is waved round once the safety car has the leader");
        else if (_order.FreePassWithheld)
            Debug.Log("[Caution] no free pass: the first car a lap down brought the caution out");
    }

    // The same from a running order given car by car, leader first (the headless caution sims, which have no tracker).
    public static void Begin(IList<Transform> running, IEnumerable<Transform> stopped, float stoppedMph, float rejoinMph) =>
        Begin(running, null, 0f, stopped, stoppedMph, rejoinMph);

    static void Begin(IList<Transform> running, IReadOnlyList<double> raceDistance, float lapLength,
                      IEnumerable<Transform> stopped, float stoppedMph, float rejoinMph)
    {
        _scratch.Clear();
        _tfOf.Clear();
        var dist = raceDistance != null && raceDistance.Count > 0 ? new List<double>() : null;
        if (running != null)
            for (int i = 0; i < running.Count; i++)
            {
                if (running[i] == null) continue;
                int id = running[i].GetInstanceID();
                _scratch.Add(id);
                _tfOf[id] = running[i];
                if (dist != null) dist.Add(i < raceDistance.Count ? raceDistance[i] : 0.0);
            }
        _order.Freeze(_scratch, dist, lapLength);
        _slots.Clear();
        _violations.Clear();
        _lastPos.Clear();
        _order.StopMps = Mathf.Max(0f, stoppedMph) * CautionOrder.MphToMps;
        _order.RejoinMps = Mathf.Max(_order.StopMps, rejoinMph * CautionOrder.MphToMps);
        _yielding.Clear();
        _passing.Clear();
        _rounding.Clear();
        _pvcOf.Clear();
        if (stopped != null)
            foreach (var t in stopped)
                if (t != null) { _order.Drop(t.GetInstanceID()); _tfOf[t.GetInstanceID()] = t; }
        Active = true;
    }

    public static void End()
    {
        Active = false;
        _passing.Clear();
        _rounding.Clear();
        _yielding.Clear();
        _pvcOf.Clear();
        _pitOf.Clear();
        _order.Freeze(null);
        _slots.Clear();
        _tfOf.Clear();
        _violations.Clear();
        _lastPos.Clear();
    }

    // The field has its two-wide restart line-up (RestartSlots) and is lining up two-wide for the green.
    public static bool DoubleFile => Active && _slots.Latched;

    // This car's slot in the two-wide restart line-up (0 the leader; 2k and 2k+1 a row, even and odd the two columns, as
    // grid slots on the formation lap); -1 before the field doubles up, or for a car that has no place in it.
    public static int Slot(Transform t) => Active && t != null ? _slots.SlotOf(t.GetInstanceID()) : -1;

    // The restart leader: the car that leads the field to the green (Draftmaster.Sim.RaceLeader). Null with none.
    public static Transform RestartLeader() =>
        Active && RaceLeader.RestartLeaderIn(_order.Queue, _slots, out int id) && _tfOf.TryGetValue(id, out var tf) ? tf : null;

    // How far (m) a car at `distance` round the lap is behind its place in the two-wide line-up behind the safety car:
    // `paceCarGap` back to the front row, `rowGap` a row. 0 with no slot, or no safety car on the track to measure from.
    public static float MetresShortOfSlot(Transform car, float distance, float lap, float paceCarGap, float rowGap)
    {
        int slot = Slot(car);
        var sc = FormationDirector.Instance != null ? FormationDirector.Instance.SafetyCarInstance : null;
        var scDriver = sc != null ? sc.Driver : null;
        if (slot < 0 || lap <= 0f || scDriver == null || PitRoad.IsDrivingDown(scDriver) || !scDriver.isActiveAndEnabled
            || Mathf.Abs(scDriver.TrackLength - lap) > 0.5f) return 0f;
        return CautionRules.MetresShortOfSlot(Mathf.Repeat(scDriver.CentreDistanceOnTrack - distance, lap), lap,
                                              slot, paceCarGap, rowGap);
    }

    // The field is not together for the green: StrungOutCars or more still on pit road, or more than `strungOutM` short
    // of their places in the line-up (SafetyCar runs another lap for them). A straggler or two is left to catch up: the
    // whole field doesn't wait a lap for one car - except one waved round, which is to be back with it for the green.
    const int StrungOutCars = 3;

    // A car in its box with more bodywork than this (s) still to be done is not one the restart waits for: a heavy repair
    // is up to a minute and a half (PitRepair), longer than the caution has to run, and waited for it would hold the field under yellow
    // until it was done.
    public const float LongRepairSeconds = 15f;

    const float WavedShortM = 100f;   // a car waved round further than this behind the back of the train is not back with it

    public static bool StrungOut(float strungOutM, float paceCarGap, float rowGap, out string why)
    {
        why = null;
        if (!Active) return false;
        // By any distance, not strungOutM: that is half a lap at Martinsville, where the green fell on the free pass still
        // 200 m short.
        for (int i = 0; i < _rounding.Count; i++)
        {
            if (_rounding[i].toTrain <= WavedShortM) continue;
            why = $"{_rounding[i].car.name}, waved round, is not back with the field yet ({_rounding[i].toTrain:0} m)";
            return true;
        }
        if (!_slots.Latched)
        {
            if (_order.PassingCount > 0)
            {
                why = $"{_order.PassingCount} car(s) waved round still to get by the field";
                return true;
            }
            if (_order.OnPitCount < StrungOutCars) return false;
            why = $"{_order.OnPitCount} car(s) still on pit road";
            return true;
        }
        float worst = 0f;
        Transform who = null;
        int strung = 0;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null || !d.isActiveAndEnabled || PitRoad.IsDrivingDown(d)) continue;
            float m = MetresShortOfSlot(d.transform, d.CentreDistanceOnTrack, d.TrackLength, paceCarGap, rowGap);
            if (m > strungOutM) strung++;
            if (m > worst) { worst = m; who = d.transform; }
        }
        var sc = FormationDirector.Instance != null ? FormationDirector.Instance.SafetyCarInstance : null;
        var humans = RaceObstacles.All;
        for (int i = 0; sc != null && sc.Driver != null && i < humans.Count; i++)
        {
            var p = humans[i];
            if (p == null || !p.isActiveAndEnabled || p.ObstacleTrack != sc.Driver.track) continue;
            float m = MetresShortOfSlot(p.transform, p.TrackDistance, sc.Driver.TrackLength, paceCarGap, rowGap);
            if (m > strungOutM) strung++;
            if (m > worst) { worst = m; who = p.transform; }
        }
        if (strung < StrungOutCars) return false;
        why = $"{strung} cars short of their places in the line-up, {who.name} by {worst:0} m";
        return true;
    }

    // Every AI car more than `strungOutM` short of its place in the line-up, one log line each: its place, how far short,
    // its speed and cap, what the formation brain is doing with it and the car it is following. For reading off a phone
    // log why the field was not together for the green.
    public static void LogShortCars(float strungOutM, float paceCarGap, float rowGap)
    {
        if (!Active || !_slots.Latched) return;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null || !d.isActiveAndEnabled || PitRoad.IsDrivingDown(d)) continue;
            float m = MetresShortOfSlot(d.transform, d.CentreDistanceOnTrack, d.TrackLength, paceCarGap, rowGap);
            if (m <= strungOutM) continue;
            var fc = d.GetComponent<FormationController>();
            Debug.Log($"[Caution] short: {d.name} slot {Slot(d.transform)} key {Key(d.transform)} {m:0} m short, " +
                      $"{d.CurrentMph:0} mph cap {(fc != null ? fc.DbgCap : -1f):0} mode {(fc != null ? fc.DbgMode.ToString() : "-")} " +
                      $"{(MustGiveWay(d.transform) ? "giveWay " : "")}{(fc != null ? fc.DbgCaution : "")}");
        }
    }

    // Once a step under the caution, after Step: set the two-wide line-up once pit road has shut for good and nobody is
    // left on it, or as the field closes up for the green whatever (RestartSlots.ShouldLatch).
    public static void UpdateDoubleFile()
    {
        if (!Active || _slots.Latched) return;
        var director = FormationDirector.Instance;
        // Not while pit road is still open: SafetyCar.ClosingUp also reads true for a moment as the safety car crosses the
        // line on the pits-open lap, and cars still to stop would be given slots.
        bool closingUp = director != null && director.FieldClosingUp && !FullCourseCaution.PitRoadOpen;
        if (!RestartSlots.ShouldLatch(FullCourseCaution.GreenSignalled, _order.OnPitCount, closingUp)) return;
        SettleRestart(director);
        // Two wide there is no way by: not until the cars waved round are past.
        if (!closingUp && _order.PassingCount > 0) return;
        _slots.Latch(_order.Queue);
    }

    // Pit road has shut and emptied, and the restart order is about to be set (this step or the next): who is waved round is
    // not known until it is.
    public static bool AboutToSettle => Active && !_order.Settled && _order.OnPitCount <= 0;

    // The restart order is set: the wave-arounds are waved round and go to the tail, and the lapped cars are marked to
    // drop in behind the lead lap (CautionOrder.SettleRestart).
    static void SettleRestart(FormationDirector director)
    {
        if (_order.Settled) return;
        var rt = RacePositionTracker.Instance;
        _behindPaceCar.Clear();
        _waved.Clear();
        if (rt != null && rt.TrackLength > 0f)
        {
            float len = rt.TrackLength;
            var sc = director != null ? director.SafetyCarInstance : null;
            var scDrv = sc != null ? sc.Driver : null;
            bool scOnTrack = scDrv != null && scDrv.isActiveAndEnabled && !PitRoad.IsDrivingDown(scDrv);
            // With the safety car in already, stand in for it just up the road from the restart leader.
            float paceAt = -1f;
            if (scOnTrack) paceAt = scDrv.DistanceOnTrack;
            var order = rt.Order;
            var leader = RestartLeader();
            for (int i = 0; i < order.Count && paceAt < 0f; i++)
            {
                var e = order[i];
                if (e != null && e.tf != null && e.tf == leader) paceAt = Mathf.Repeat(e.trackDistance + 40f, len);
            }
            for (int i = 0; i < order.Count; i++)
            {
                var e = order[i];
                if (e == null || e.tf == null) continue;
                _tfOf[e.tf.GetInstanceID()] = e.tf;
                if (paceAt >= 0f) _behindPaceCar[e.tf.GetInstanceID()] = Mathf.Repeat(paceAt - e.trackDistance, len);
            }
        }
        _order.SettleRestart(_behindPaceCar, _waved);
        for (int i = 0; i < _waved.Count; i++) SayWaved(_waved[i]);
    }

    static void SayWaved(int id)
    {
        if (!_tfOf.TryGetValue(id, out var t) || t == null) return;
        var reason = _order.TailReasonOf(id);
        Debug.Log($"[Caution] {(reason == TailReason.FreePass ? "free pass" : "wave-around")}: {t.name} waved round, restarts from the tail");
        SentToTail?.Invoke(t, reason);
    }

    // The cars waved round for a lap back: the free pass goes as soon as the safety car has the leader, and each is followed
    // by the safety car and round to the back of the train (CautionOrder.StepWave).
    static void StepWaves(RacePositionTracker rt)
    {
        _passing.Clear();
        _rounding.Clear();
        var director = FormationDirector.Instance;
        var sc = director != null ? director.SafetyCarInstance : null;
        var drv = sc != null ? sc.Driver : null;
        float len = rt.TrackLength;
        if (drv == null || len <= 0f || sc.PickingUp) return;
        if (director.FieldClosingUp && !FullCourseCaution.PitRoadOpen)
        {
            _waved.Clear();
            _order.EndPassing(_waved);
            for (int i = 0; i < _waved.Count; i++)
                Debug.Log($"[Caution] {(_tfOf.TryGetValue(_waved[i], out var t) && t != null ? t.name : "?")} never got by the field: stays a lap down");
        }
        else if (sc.CautionLap && _order.WaveFreePass()) SayWaved(_order.FreePass);
        // Off the track for the green: nobody gets by it any more, but a car on its way round still has the train to reach.
        bool paceGone = !sc.CautionLap || !drv.isActiveAndEnabled || PitRoad.IsDrivingDown(drv);

        float paceAt = drv.DistanceOnTrack, paceRace = 0f;
        var order = rt.Order;
        if (!paceGone && !sc.TryRaceDistance(out paceRace))
        {
            // It never picked a leader up: count from the restart leader, on the road behind it.
            var leader = RestartLeader();
            paceRace = -1f;
            for (int i = 0; i < order.Count && leader != null; i++)
                if (order[i] != null && order[i].tf == leader) paceRace = order[i].progress + Mathf.Repeat(paceAt - order[i].trackDistance, len);
            if (paceRace < 0f) return;
        }
        for (int i = 0; i < order.Count; i++)
        {
            var e = order[i];
            if (e == null || e.tf == null) continue;
            int id = e.tf.GetInstanceID();
            var stage = _order.WaveOf(id);
            if ((stage != WaveStage.Passing || paceGone) && stage != WaveStage.Rounding || _order.IsOnPit(id) || _order.IsDropped(id)) continue;
            float ahead = float.MaxValue;
            for (int j = 0; j < order.Count; j++)
            {
                var o = order[j];
                if (j == i || o == null || o.tf == null || IsWavedRound(o.tf)) continue;
                int oid = o.tf.GetInstanceID();
                if (_order.IsOnPit(oid) || _order.IsDropped(oid)) continue;
                ahead = Mathf.Min(ahead, Mathf.Repeat(o.trackDistance - e.trackDistance, len));
            }
            float behind = paceGone ? 0f : Mathf.Repeat(paceAt - e.trackDistance, len);   // 0: a whole lap on from it
            _order.StepWave(id, CautionRules.LapsBehindSafetyCar(paceRace, e.progress, behind, len), behind, ahead);
            var now = _order.WaveOf(id);
            if (now == WaveStage.Passing) _passing.Add((e.tf, e.trackDistance));
            else if (now == WaveStage.Rounding) _rounding.Add((e.tf, ahead));
            if (now != stage)
                Debug.Log($"[Caution] {e.tf.name} {(now == WaveStage.Rounding ? "is by the safety car, lap back: on round to the back of the field" : "is back with the field")}");
        }
    }

    // Waved round and not back with the field yet: still getting by it (IsPassingTheField), or by and on its way round.
    public static bool IsWavedRound(Transform t)
    {
        if (!Active || t == null) return false;
        var stage = _order.WaveOf(t.GetInstanceID());
        return stage == WaveStage.Passing || stage == WaveStage.Rounding;
    }

    // Waved round, and going by the field and the safety car.
    public static bool IsPassingTheField(Transform t) =>
        Active && t != null && _order.WaveOf(t.GetInstanceID()) == WaveStage.Passing;

    // A car waved round is coming by a car at `distance` round the lap: up to `behindM` behind it, or `aheadM` past it. Give
    // it the outside.
    public static bool WavedCarComingBy(Transform self, float distance, float lap, float behindM = 180f, float aheadM = 25f)
    {
        if (!Active || _passing.Count == 0 || lap <= 0f) return false;
        for (int i = 0; i < _passing.Count; i++)
        {
            if (_passing[i].car == self) return false;
            float behind = PackAvoidance.SignedGap(distance, _passing[i].at, lap);
            if (behind < behindM && behind > -aheadM) return true;
        }
        return false;
    }

    // Once a step under the caution: every car's speed, pit road and race distance into the queue (CautionOrder.Observe)
    // - stopped cars out, cars back up to speed onto the back, cars off pit road in where they are.
    // `pitEntryPenalised`: a car coming onto pit road now goes to the tail (pit road is closed, and the flag is not so
    // fresh that a car already committed to the pits was caught out by it). `damagedToTail`: an AI car that needs repairs
    // goes to the tail now (pit road has shut, and there is still time for it to drop back).
    public static void Step(RacePositionTracker rt, bool pitEntryPenalised = false, bool damagedToTail = false)
    {
        if (!Active || rt == null) return;
        _order.PitRoadClosed = pitEntryPenalised;
        var pace = FormationDirector.Instance != null ? FormationDirector.Instance.SafetyCarInstance : null;
        float paceDistance = 0f;
        // Until the restart order is set: from then on the wave-arounds go round it for their lap back. (The free pass is a
        // lap down as it goes by, so it never gets further into the race than the safety car.)
        bool paceKnown = !_order.Settled && pace != null && pace.TryRaceDistance(out paceDistance);
        var order = rt.Order;
        var track = rt.track;
        for (int i = 0; i < order.Count; i++)
        {
            var e = order[i];
            if (e == null || e.tf == null) continue;
            int id = e.tf.GetInstanceID();
            _tfOf[id] = e.tf;
            // A retired car is out of it, stopped, wherever it is parked. In its pit box (AIRetirement) it counted as on pit
            // road for good, so pit road never emptied and the restart order was not set until the last run to the green:
            // the free pass got its lap too late to drop to the tail, and the field doubled up late (Texas, 2026-12-06).
            bool retired = AIRetirement.IsRetired(e.tf);
            bool onPit = !retired && PitRoad.IsOn(e.spline, track, e.tf.position);
            // Driving into the pits is driving over the entry line: not being on pit road past it, which a car that ran
            // wide onto the exit lane is too (the player was penalised for that, 2026-12-06).
            bool crossedLine = onPit && track != null && track.track != null && track.track.hasPitLane
                               && _lastPos.TryGetValue(id, out var was)
                               && PitEntryLine.Crossed(track.NearestPitDistance(was), track.NearestPitDistance(e.tf.position),
                                                       track.PitEntryCrossDistance);
            _lastPos[id] = e.tf.position;
            var before = _order.TailReasonOf(id);
            int gained = paceKnown && !retired ? CautionRules.LapsGainedOnSafetyCar(e.progress, paceDistance, rt.TrackLength) : 0;
            if (gained > 0)
            {
                rt.TakeLaps(e.tf, gained);
                _order.SendToTail(id, TailReason.PassedSafetyCar);
            }
            _order.Observe(id, onPit, retired ? 0f : SpeedOf(e), e.progress, crossedLine);
            _order.SetStaying(id, onPit && PitBodyRepair.SecondsLeftOn(e.tf) > LongRepairSeconds);
            CheckPitSpeeding(e.tf, id);
            if (damagedToTail && !e.isPlayer && !onPit) CheckDamaged(e.tf, id);
            var after = _order.TailReasonOf(id);
            if (after != before && after != TailReason.None)
            {
                Debug.Log($"[Caution] {e.tf.name} to the tail: {Describe(after)}");
                SentToTail?.Invoke(e.tf, after);
            }
        }
        StepWaves(rt);
        _slots.Update(_order.Queue);
        _yielding.RemoveWhere(t => t == null);
        if (Time.time >= _nextOrderLog) { _nextOrderLog = Time.time + 2f; LogOutOfOrder(rt); }
    }

    static float _nextOrderLog;

    // Neighbours in the restart order that are the wrong way round on the road: the one due behind is more than a few
    // metres ahead of the one due in front (it passed it under the yellow). Every 2 s while it lasts; the worst pair.
    // Tail cars are left out - they sit up the road of the queue on purpose.
    static void LogOutOfOrder(RacePositionTracker rt)
    {
        var queue = _order.Queue;
        if (queue.Count < 2) return;
        var progress = new Dictionary<int, float>();
        for (int i = 0; i < rt.Order.Count; i++)
        {
            var e = rt.Order[i];
            if (e != null && e.tf != null) progress[e.tf.GetInstanceID()] = e.progress;
        }
        int swapped = 0;
        float worst = 0f;
        int worstAt = -1;
        for (int i = 0; i + 1 < queue.Count; i++)
        {
            int a = queue[i], b = queue[i + 1];
            if (_order.InTail(a) || _order.InTail(b)) continue;
            if (!progress.TryGetValue(a, out float pa) || !progress.TryGetValue(b, out float pb)) continue;
            float ahead = pb - pa;   // + = the car due behind is further up the road
            if (ahead <= OutOfPlaceM) continue;
            swapped++;
            if (ahead > worst) { worst = ahead; worstAt = i; }
        }
        if (swapped == 0) return;
        _tfOf.TryGetValue(queue[worstAt], out var front);
        _tfOf.TryGetValue(queue[worstAt + 1], out var back);
        Debug.Log($"[Caution] out of order: {swapped} neighbouring pair(s) swapped on the road; worst {(back != null ? back.name : "?")} " +
                  $"(due P{worstAt + 2}) is {worst:0} m up the road of {(front != null ? front.name : "?")} (due P{worstAt + 1})");
    }

    // Speeding on pit road under the caution (the human's PitLimiter counts it): to the tail. Only while a human is
    // driving the car: the AI - every AI car, and the player's own car on Auto or handed to the AI - is never penalised
    // for pit speed, even if it runs a touch over the limit (PitLimiter doesn't count it either; this is the backstop).
    static void CheckPitSpeeding(Transform tf, int id)
    {
        if (!_limiterOf.TryGetValue(tf, out var lim)) _limiterOf[tf] = lim = tf.GetComponent<PitLimiter>();
        if (lim == null) return;
        int now = lim.Violations;
        if (!_violations.TryGetValue(tf, out int seen)) { _violations[tf] = now; return; }
        if (now <= seen) return;
        _violations[tf] = now;
        if (!_pvcOf.TryGetValue(tf, out var pvc)) _pvcOf[tf] = pvc = tf.GetComponent<PlayerVehicleController>();
        bool human = pvc != null && pvc.enabled && !pvc.externalInput && PlayerVehicleController.Human == pvc;
        if (human) _order.SendToTail(id, TailReason.PitSpeeding);
    }

    // Still damaged with pit road shut: to the tail (and the last slot, if the field has already doubled up), where it is in
    // nobody's way and on the inside for the pit entry. Not one already penalised to it.
    static void CheckDamaged(Transform tf, int id)
    {
        if (!_order.IsQueued(id)) return;
        var had = _order.TailReasonOf(id);
        if (had != TailReason.None && had != TailReason.FreePass && had != TailReason.WaveAround) return;
        if (!_pitOf.TryGetValue(tf, out var pit) || pit == null) _pitOf[tf] = pit = tf.GetComponent<PitStopController>();
        if (pit == null || !pit.MustPitBeforeRestart) return;
        _order.SendToTail(id, TailReason.Damaged);
        _slots.ToTail(id);
    }

    // What sent a car to the tail, in a few words.
    public static string Describe(TailReason reason) => reason switch
    {
        TailReason.FreePass => "free pass, waved round",
        TailReason.WaveAround => "wave-around, waved round",
        TailReason.PitRoadClosed => "pitted with pit road closed",
        TailReason.PitSpeeding => "speeding on pit road",
        TailReason.Damaged => "damaged, to pit before the restart",
        TailReason.PassedSafetyCar => "passed the safety car, no lap gained",
        _ => "",
    };

    // The car's real speed, step by step: the dynamic model's when it drives the car, else the brain's. The tracker's
    // own figure is a per-frame difference of positions, which reads 0 on any frame a kinematic car was not moved in -
    // and one zero would drop the car from the queue.
    static float SpeedOf(RacePositionTracker.Entry e)
    {
        if (!_pvcOf.TryGetValue(e.tf, out var pvc)) _pvcOf[e.tf] = pvc = e.tf.GetComponent<PlayerVehicleController>();
        if (pvc != null && pvc.enabled) return pvc.SpeedMps;
        if (e.spline != null && e.spline.isActiveAndEnabled) return OvalTrain.SpeedOf(e.spline);
        return e.speedMps;
    }

    // Stopped on the road under this caution and not yet back up to speed: out of the queue until it is.
    public static bool IsDropped(Transform t) => Active && t != null && _order.IsDropped(t.GetInstanceID());

    // Stopped under this caution and not since placed by a pit exit: dropped, or at the back of the queue it rejoined.
    public static bool IsCaught(Transform t) => Active && t != null && _order.IsCaught(t.GetInstanceID());

    // Has to drop back on the road to where it restarts: caught in the crash, sent to the tail, or (once the restart
    // order is set) a lapped car. It lets every car due ahead of it by (ShouldYield).
    public static bool MustGiveWay(Transform t) => Active && t != null && _order.MustGiveWay(t.GetInstanceID());

    // Sent to the tail under this caution, and why; None if not.
    public static TailReason TailReasonOf(Transform t) => Active && t != null ? _order.TailReasonOf(t.GetInstanceID()) : TailReason.None;

    // A lap or more down as the restart order was set: lines up behind the lead lap.
    public static bool IsLapped(Transform t) => Active && t != null && _order.IsLapped(t.GetInstanceID());

    // Due the free pass at the restart (picked at the flag, not yet given).
    public static bool IsFreePassDue(Transform t) =>
        Active && t != null && !_order.Settled && _order.HasFreePass && _order.FreePass == t.GetInstanceID();

    // Sort key for the restart order, lowest first (CautionOrder.Key).
    public static long Key(Transform t) => t != null ? _order.Key(t.GetInstanceID()) : long.MaxValue;

    // Place in the running order shown under the caution (CautionOrder.DisplayKey): a car on pit road or stopped is shown
    // where it would rejoin, not behind the whole field. Ties (two cars due in at the same place) go by race distance.
    public static double DisplayKey(Transform t) => t != null ? _order.DisplayKey(t.GetInstanceID()) : double.MaxValue;

    // Whether `t` is due behind `other` in the restart queue.
    public static bool DueBehind(Transform t, Transform other) =>
        Active && t != null && other != null && _order.Behind(t.GetInstanceID(), other.GetInstanceID());

    // A caught car moving aside to be passed (set by whoever drives it).
    public static void SetYielding(Transform t, bool yielding)
    {
        if (t == null) return;
        if (yielding && Active) _yielding.Add(t); else _yielding.Remove(t);
    }

    // Any car at all is moving over: usually none is, and the per-car questions below can be skipped for the whole field.
    public static bool AnyYielding => Active && _yielding.Count > 0;

    public static bool IsYielding(Transform t) => AnyYielding && t != null && _yielding.Contains(t);

    // A car that has to give way (caught, sent to the tail, lapped - MustGiveWay) should be letting a car by: something
    // due ahead of it in the queue is on the track within `behindM` behind it (or alongside it). Pit road does not count
    // - those cars come out wherever they come out. A row partner in the two-wide line-up is never one to let by.
    //
    // Any other car holding a place gives way too when it is out of order on the road: a car due ahead of it is behind it
    // - by two places or more in the queue, or by more than OutOfPlaceM. Nobody passes a moving car under a caution, so a
    // car whose place is up the road (a pit exit scored ahead of cars it came out behind, a lapped car not yet marked
    // lapped) sat at the back of the train at its pace (~70 mph) and never got there: Daytona went green with 18 cars
    // short of their places, one by 2.8 km (phone, 2026-12-09). Swapped neighbours a car length apart are left alone.
    const float OutOfPlaceM = 15f;

    public static bool ShouldYield(Transform self, float selfDistance, float lapLength, TrackBuilder road, float behindM)
    {
        if (!Active || self == null || lapLength <= 0f || IsWavedRound(self)) return false;
        bool must = MustGiveWay(self);
        long myKey = Key(self);
        if (!must && myKey >= NoPlaceKey) return false;   // holds no place (pit road, stopped): not in anyone's way by order
        // Lined up two-wide: my row partner draws level with me, it is not a car to let by.
        int mySlot = Slot(self);
        int partner = mySlot >= 0 ? mySlot ^ 1 : -1;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null || d.transform == self || !d.isActiveAndEnabled || PitRoad.IsDrivingDown(d)) continue;
            if (System.Math.Abs(d.TrackLength - lapLength) > 0.5f) continue;
            if (d.qualifyingPosition == FormationOrder.SafetyCarGrid) continue;
            float behind = PackAvoidance.SignedGap(selfDistance, d.CentreDistanceOnTrack, lapLength);
            if (behind >= behindM) continue;   // first: cheap, and it rules out most of the field
            if (partner >= 0 && Slot(d.transform) == partner) continue;
            if (!DueBehind(self, d.transform)) continue;
            if (behind < behindM && (must ? behind > -6f : OutOfPlace(myKey, d.transform, behind))) return true;
        }
        var humans = RaceObstacles.All;
        for (int i = 0; i < humans.Count; i++)
        {
            var p = humans[i];
            if (p == null || !p.isActiveAndEnabled || p.transform == self) continue;
            if (road != null && p.ObstacleTrack != road) continue;
            if (partner >= 0 && Slot(p.transform) == partner) continue;
            if (!DueBehind(self, p.transform)) continue;
            float behind = PackAvoidance.SignedGap(selfDistance, p.TrackDistance, lapLength);
            if (behind < behindM && (must ? behind > -6f : OutOfPlace(myKey, p.transform, behind))) return true;
        }
        return false;
    }

    // Keys at or past this are cars holding no place in the restart order (CautionOrder.Key).
    const long NoPlaceKey = 100_000_000L;

    // `other`, due ahead of a car keyed `myKey`, is `behind` metres behind it on the road: out of order enough to let by.
    static bool OutOfPlace(long myKey, Transform other, float behind) =>
        behind > 0f && (myKey - Key(other) >= 2 || behind > OutOfPlaceM);
}
