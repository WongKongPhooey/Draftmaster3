using System.Collections.Generic;
using Draftmaster.Sim;
using UnityEngine;

// Full-course cautions on ovals. A yellow flag on an oval — a crash (CrashTally), as it happens, or a car stopped on
// the track (CautionWatch) — brings the safety car back out and puts the race under caution (RaceStart.Phase.Caution).
// A crash holds the flag for crashFlagDelaySeconds first, so the field races on into it and the chaos plays out:
//
//   * the safety car pulls out of where it parked at the top of pit road, drives out of the pit exit and crawls round
//     on the inside while the field goes by on the outside, until the restart leader comes up behind it - then it
//     moves up onto the line in front of the leader and runs cruise pace (SafetyCar.DeployForCaution, PickupLeader);
//   * every AI car goes back on the formation brain, single file behind it (FormationController), and the player is
//     held behind the car in front (PaceLapAssist) - until pit road has shut for good and the last car is off it, when
//     the restart order is set and the field doubles up two-wide for the green, as at the start (CautionLineup.Slot);
//   * pit road is closed until the safety car has the leader; then it leads the field round to pit road once with pit
//     road open (PitRoadOpen) - the one chance under the caution to stop, for tyres or repairs
//     (PitStopController.cautionRepairDamage, PlayerPitService);
//   * no AI car takes the restart damaged: one still bent once pit road has shut (hit again after its stop, or it missed
//     the open pass) goes to the tail, out of the pack's way, and pits at its next pass of the entry (CautionPitGate);
//   * NASCAR's caution rules decide who restarts where (CautionLineup / Draftmaster.Sim.CautionOrder): a car that comes
//     onto pit road while it is closed, or speeds on it, restarts from the tail; as the green is signalled the free pass
//     (first car a lap down at the flag, unless it brought the caution out) and the wave-arounds (lapped cars lined up
//     ahead of the restart leader that stayed out) get a lap back and go to the tail; lapped cars line up behind the
//     lead lap;
//   * the next time it comes round to the pit entry it closes the field up and pits, and the green waves as the
//     leader reaches the line (FormationDirector) — the same restart as the end of the pace lap. Nothing holds it
//     out longer: a car still stopped on the track has had its caution (CautionRules.PitsOpenPass).
//
// A caution out with fewer than two laps left is an overtime caution (RaceDirector extends the race for two laps of
// green after it) and the plate says so. Once the leader has the white flag no caution comes out at all: a last-lap
// crash is a local yellow and the race runs to the chequer (CautionRules.OnFinalLap).
//
// The end of a stage brings one out too, with nobody wrecked (RaceDirector.Stages, Draftmaster.Sim.StageRules).
//
// Road courses keep their local yellows only. Single player only: the multiplayer phase replication knows nothing
// of a caution. Added at runtime by FormationDirector, so it only ever runs in the player's own race.
public class FullCourseCaution : MonoBehaviour
{
    [Tooltip("Run full-course cautions on ovals. Off = local yellows only, as on a road course.")]
    public bool cautionsOnOvals = true;
    [Tooltip("How long (s) a car must have been flagged as stopped on the track (CautionWatch) before the caution comes out. A spin the driver gets going again from straight away is a local yellow, not a caution.")]
    public float declareAfterSeconds = 1f;
    [Tooltip("How long (s) a crash runs on at racing speed before the caution comes out and the field slows - room for the cars behind to pile in. 0 = the flag flies the moment the crash is seen. A car stopped on the track already waits declareAfterSeconds and takes no extra hold.")]
    public float crashFlagDelaySeconds = 1f;
    [Tooltip("No caution this soon (s) after a green — the start, or the restart after the last caution.")]
    public float minSecondsAfterGreen = 3f;
    [Tooltip("The safety car comes out at least this far (m) ahead of the race leader - further at racing speed, so the leader has room to come down to it gently (CautionRules.CautionPickupGap).")]
    public float pickupGapM = 80f;
    [Tooltip("Road (m) the safety car must have to itself, behind and ahead, where it comes out. Pushed on up the road until it has it.")]
    public float clearRoadBehindM = 12f;
    public float clearRoadAheadM = 25f;

    [Header("Restart order")]
    [Tooltip("The restart order is the running order when the caution comes out (CautionLineup). A car out on the track slower than this (mph), for any length of time, has stopped and is dropped from it.")]
    public float stoppedMph = CautionOrder.DefaultStopMph;
    [Tooltip("A dropped car back up to this speed (mph) joins the back of the restart order. (A car that pits takes whatever place it is in on the road when it leaves pit road.)")]
    public float rejoinMph = CautionOrder.DefaultRejoinMph;

    [Header("Tail rules (NASCAR)")]
    [Tooltip("Coming onto pit road while it is closed sends a car to the tail of the restart order. Not in the first this-many seconds after the flag: a car already committed to the pits when it flew was caught out by it, not breaking the rule.")]
    public float closedPitGraceSeconds = 3f;

    // Seconds into the current caution; -1 when there is none.
    public float CautionSeconds { get; private set; } = -1f;

    // Whether a car may come into the pits now. Always under green; under a caution only on the pits-open pass, once
    // the safety car has the leader (SafetyCar.PitRoadOpen).
    public static bool PitRoadOpen
    {
        get
        {
            if (!RaceStart.IsCaution) return true;
            var director = FormationDirector.Instance;
            var sc = director != null ? director.SafetyCarInstance : null;
            return sc == null || sc.PitRoadOpen;
        }
    }

    // Under a caution, the safety car has the leader: pit road has opened, and from here a damaged car may come in whether
    // it is still open or not (Draftmaster.Sim.CautionPitGate).
    public static bool LeaderPickedUp
    {
        get
        {
            if (!RaceStart.IsCaution) return false;
            var director = FormationDirector.Instance;
            var sc = director != null ? director.SafetyCarInstance : null;
            return sc == null || !sc.PickingUp;
        }
    }

    // How much further (m) the safety car runs before pit road shuts: unlimited under green (or with no safety car),
    // 0 while it is shut.
    public static float PitRoadOpenMetresLeft
    {
        get
        {
            if (!RaceStart.IsCaution) return float.MaxValue;
            var director = FormationDirector.Instance;
            var sc = director != null ? director.SafetyCarInstance : null;
            return sc == null ? float.MaxValue : sc.PitRoadOpenMetresLeft;
        }
    }

    // The field has been told it is going green at the restart line: the safety car has the leader and pit road has
    // shut for the rest of the caution ("Green next time by", then "Green at the line"). Nobody pits from here until
    // they have crossed the restart line (Draftmaster.Sim.CautionPitGate).
    public static bool GreenSignalled
    {
        get
        {
            if (!RaceStart.IsCaution) return false;
            var director = FormationDirector.Instance;
            var sc = director != null ? director.SafetyCarInstance : null;
            return sc != null && (sc.OneToGo || sc.Pitted);
        }
    }

    FormationDirector _director;
    int _oval = -1;   // -1 unresolved, 0 no, 1 yes

    // How long each car has been flagged as stopped on the track (Time.time it was first seen).
    readonly Dictionary<Transform, float> _stoppedSince = new();
    // Cars that were still stopped when the last caution went green: they have had their caution, and bring out
    // no more until they have got going again.
    readonly HashSet<Transform> _spent = new();
    readonly List<Transform> _scratch = new();
    readonly List<Transform> _gone = new();

    [Tooltip("Slower than this (m/s) a car sideways or spun is getting itself going again, not crashing.")]
    public float crashMinMps = 15f;

    readonly CrashTally _crash = new();
    readonly Dictionary<Transform, VehicleDamage> _bodyOf = new();

    void Awake() => _director = GetComponent<FormationDirector>();

    void OnEnable() => RaceStart.PhaseChanged += OnPhaseChanged;
    void OnDisable()
    {
        RaceStart.PhaseChanged -= OnPhaseChanged;
        CautionLineup.End();
    }

    void OnPhaseChanged(RaceStart.Phase phase)
    {
        _crash.Clear();
        _flagDueAt = -1f;
        if (phase == RaceStart.Phase.Caution) return;
        // Green (or a new race): the restart order has been run - the field races for position again.
        CautionLineup.End();
        // Green again (or a new race): whatever is still stopped has had its caution.
        if (CautionSeconds >= 0f)
        {
            _spent.Clear();
            foreach (var kv in _stoppedSince) if (kv.Key != null) _spent.Add(kv.Key);
        }
        CautionSeconds = -1f;
    }

    bool OnOval()
    {
        if (_oval >= 0) return _oval == 1;
        var tb = _director != null ? _director.track : null;
        if (tb == null || tb.track == null) return false;
        string id = tb.track.name.Replace("(Clone)", "").Trim();
        bool oval = Draftmaster.Tracks.TrackDimensions.TryGet(id, out var row) &&
                    (row.kind == Draftmaster.Tracks.TrackKind.ShortTrack ||
                     row.kind == Draftmaster.Tracks.TrackKind.Speedway ||
                     row.kind == Draftmaster.Tracks.TrackKind.Superspeedway);
        _oval = oval ? 1 : 0;
        return oval;
    }

    void FixedUpdate()
    {
        if (_director == null || !_director.isActiveAndEnabled || GameSession.IsMultiplayer) return;
        float now = Time.time;
        float longest = TrackStopped(now);

        if (RaceStart.IsCaution)
        {
            StepCaution(Time.fixedDeltaTime);
            return;
        }

        // The white flag is out: a last-lap crash is a local yellow, never a caution (nor a trip to overtime).
        bool raceOver = RaceDirector.Progress01 >= 1f || RaceDirector.InResults || RaceDirector.LeaderOnFinalLap;

        // A crash already seen: the flag is held for crashFlagDelaySeconds so the field runs on into it at speed.
        if (_flagDueAt >= 0f)
        {
            if (!RaceStart.IsGreen || raceOver) { _flagDueAt = -1f; return; }   // the white flag came out meanwhile
            if (now < _flagDueAt) return;
            _flagDueAt = -1f;
            Declare();
            return;
        }

        // The end of a stage: the main group is over the line (RaceDirector.Stages), so the caution comes out for the stops.
        if (RaceDirector.StageCautionDue && cautionsOnOvals && OnOval() && !raceOver && RaceStart.IsGreen
            && RaceStart.SecondsSinceGreen >= minSecondsAfterGreen)
        {
            Declare();
            if (RaceStart.IsCaution) { RaceDirector.StageCautionOut(); return; }
        }

        bool crash = LookForCrash(now, out int crashed);
        if (!CautionRules.Declare(cautionsOnOvals && OnOval(), RaceStart.IsGreen, raceOver, RaceStart.SecondsSinceGreen,
                                  minSecondsAfterGreen, longest, declareAfterSeconds, crash)) return;
        Debug.Log(crash ? $"[Caution] crash, {crashed} car(s) in it:{WhoCrashed(now)}" : $"[Caution] car stopped on the track for {longest:0.0} s");
        if (crash && crashFlagDelaySeconds > 0f)
        {
            _flagDueAt = now + crashFlagDelaySeconds;
            Debug.Log($"[Caution] flag held {crashFlagDelaySeconds:0.0} s - the field races on into the crash");
            return;
        }
        Declare();
    }

    // Time.time the held caution flag flies (crashFlagDelaySeconds); -1 when none is held.
    float _flagDueAt = -1f;

    // Racing cars being knocked about right now, anywhere on the circuit (CrashTally).
    bool LookForCrash(float now, out int cars)
    {
        cars = 0;
        var rt = RacePositionTracker.Instance;
        var watch = CautionWatch.Instance;
        if (!RaceStart.IsGreen || rt == null || watch == null || rt.TrackLength <= 0f) return false;
        var order = rt.Order;
        for (int i = 0; i < order.Count; i++)
        {
            var e = order[i];
            if (e == null || e.tf == null) continue;
            int id = e.tf.GetInstanceID();
            if (AIRetirement.IsRetired(e.tf) || PitRoad.IsOn(e.spline, rt.track, e.tf.position) || _spent.Contains(e.tf)) { _crash.Forget(id); continue; }
            if (!_bodyOf.TryGetValue(e.tf, out var body) || body == null) _bodyOf[e.tf] = body = e.tf.GetComponentInChildren<VehicleDamage>();
            // At speed: a bent car turning itself round at a crawl after the last crash is not another one.
            bool fast = e.speedMps >= crashMinMps;
            bool spun = fast && watch.IsSpun(e.tf);
            bool wrecking = fast && watch.IsSideways(e.tf);
            _crash.Look(id, body != null ? body.DamageLevel : 0f, wrecking, spun, Mathf.Repeat(e.trackDistance, rt.TrackLength), now);
        }
        return _crash.IsCrash(now, rt.TrackLength, out cars);
    }

    string WhoCrashed(float now)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var tf in _bodyOf.Keys)
        {
            string why = tf != null ? _crash.Why(tf.GetInstanceID(), now) : null;
            if (why != null) sb.Append($" {tf.name} ({why})");
        }
        return sb.ToString();
    }

    // Seconds the longest-stopped car on the track (not one that has already had its caution) has been stopped;
    // -1 for none. Keeps the per-car clocks up to date.
    float TrackStopped(float now)
    {
        var watch = CautionWatch.Instance;
        _scratch.Clear();
        if (watch != null)
        {
            var incidents = watch.Incidents;
            for (int i = 0; i < incidents.Count; i++)
                if (incidents[i].car != null) _scratch.Add(incidents[i].car);
        }

        // Forget cars no longer stopped — and let a spent car bring out a caution again once it has moved.
        _gone.Clear();
        foreach (var kv in _stoppedSince) if (kv.Key == null || !_scratch.Contains(kv.Key)) _gone.Add(kv.Key);
        for (int i = 0; i < _gone.Count; i++) { _stoppedSince.Remove(_gone[i]); _spent.Remove(_gone[i]); }
        _spent.RemoveWhere(t => t == null);

        float longest = -1f;
        for (int i = 0; i < _scratch.Count; i++)
        {
            var car = _scratch[i];
            if (!_stoppedSince.TryGetValue(car, out float since)) { since = now; _stoppedSince[car] = now; }
            if (_spent.Contains(car)) continue;
            longest = Mathf.Max(longest, now - since);
        }
        return longest;
    }

    void Declare()
    {
        var sc = _director.SafetyCarInstance;
        var scSpline = sc != null ? sc.GetComponent<SplineDriver>() : null;
        if (scSpline == null || scSpline.TrackLength <= 0f) return;   // no safety car to send out: local yellows only

        float lap = scSpline.TrackLength;
        float leader = RaceLeaderAt(out float leaderMps);
        if (leader < 0f) return;
        float gap = CautionRules.CautionPickupGap(leaderMps, sc.cruiseMph / 2.237f, pickupGapM);
        float at = ClearSpot(Mathf.Repeat(leader + gap, lap), lap, scSpline);

        // Out of the pits to pick up the leader (`at` only places a safety car that has no pit lane to come out of).
        sc.DeployForCaution(at);
        FreezeRestartOrder();
        sc.PickupLeader = PickupLeader();
        CautionSeconds = 0f;

        // The player's own car, if the AI has it (Drive/Broadcast, crew chief): it has no formation brain while the
        // race is green, and a bare SplineDriver would run race pace into the back of the train.
        var player = _director.PlayerCar;
        if (player != null && !player.enabled)
        {
            var ps = player.GetComponent<SplineDriver>();
            if (ps != null && ps.isActiveAndEnabled && ps.GetComponent<FormationController>() == null)
                FormationController.TakeOver(ps, player.GridPosition);
        }

        RaceStart.Current = RaceStart.Phase.Caution;
        Debug.Log($"[Caution] full-course caution: safety car out at {at:0} m (leader {leader:0} m) - " +
                  "pick up the leader, one lap with pit road open, green the next time by");
    }

    // The running order now is the restart order (positions are frozen at the flag), less every car stopped on the
    // track: those are dropped from it, and join the back once they are going again.
    void FreezeRestartOrder()
    {
        var rt = RacePositionTracker.Instance;
        _scratch.Clear();
        foreach (var kv in _stoppedSince) if (kv.Key != null) _scratch.Add(kv.Key);
        CautionLineup.Begin(rt, _scratch, stoppedMph, rejoinMph);
        if (_scratch.Count > 0)
        {
            var sb = new System.Text.StringBuilder("[Caution] stopped on the track, dropped from the restart order:");
            for (int i = 0; i < _scratch.Count; i++) sb.Append(' ').Append(_scratch[i].name);
            Debug.Log(sb.ToString());
        }
    }

    void StepCaution(float dt)
    {
        CautionSeconds += dt;
        // Pit road has shut: cars still damaged drop to the tail, and pit from there. Not once the field is closing up for
        // the green - too late to drop back through it.
        bool damagedToTail = LeaderPickedUp && !PitRoadOpen && !_director.FieldClosingUp;
        CautionLineup.Step(RacePositionTracker.Instance, !PitRoadOpen && CautionSeconds >= closedPitGraceSeconds, damagedToTail);
        CautionLineup.UpdateDoubleFile();   // two-wide for the restart once the order is settled
        var sc = _director.SafetyCarInstance;
        if (sc == null) return;
        // Who the safety car is out to pick up, for as long as it is looking: the leader may pit, or be caught out.
        if (sc.PickingUp) sc.PickupLeader = PickupLeader();
    }

    // Where the race leader is along the main spline (the scale every SplineDriver works in), skipping cars in the
    // pit lane and cars stopped on the track. -1 with no tracker / nobody running.
    float RaceLeaderAt(out float speedMps)
    {
        speedMps = 0f;
        var rt = RacePositionTracker.Instance;
        int i = rt != null && rt.TrackLength > 0f ? RaceLeader.RaceLeaderIn(Running(rt)) : -1;
        if (i < 0) return -1f;
        speedMps = rt.Order[i].speedMps;
        return Mathf.Repeat(rt.Order[i].trackDistance, rt.TrackLength);
    }

    // The car the safety car picks up: the head of the restart order (RacePositionTracker sorts by CautionLineup under
    // a caution) that is out on the track - not stopped, not on pit road. Null for none.
    Transform PickupLeader()
    {
        var rt = RacePositionTracker.Instance;
        int i = rt != null ? RaceLeader.PickupLeaderIn(Running(rt)) : -1;
        return i >= 0 ? rt.Order[i].tf : null;
    }

    readonly RunningOrder _running = new RunningOrder();
    RunningOrder Running(RacePositionTracker rt)
    {
        _running.tracker = rt;
        _running.stopped = _stoppedSince;
        return _running;
    }

    // The tracker's running order, for the leader rules (Draftmaster.Sim.RaceLeader).
    sealed class RunningOrder : RaceLeader.IRunningOrder
    {
        public RacePositionTracker tracker;
        public Dictionary<Transform, float> stopped;

        public int Count => tracker.Order.Count;

        public bool Running(int i)
        {
            var e = tracker.Order[i];
            return e != null && e.tf != null && !stopped.ContainsKey(e.tf);
        }

        public bool Caught(int i) => CautionLineup.IsCaught(tracker.Order[i].tf);

        public bool OnPitRoad(int i)
        {
            var e = tracker.Order[i];
            return PitRoad.IsOn(e.spline, tracker.track, e.tf.position);
        }
    }

    // `from`, or the first spot past it with the road clear behind and ahead, in 10 m steps up to a quarter lap on.
    float ClearSpot(float from, float lap, SplineDriver self)
    {
        for (float d = 0f; d <= lap * 0.25f; d += 10f)
        {
            float at = Mathf.Repeat(from + d, lap);
            if (RoadClear(at, lap, self)) return at;
        }
        return from;
    }

    bool RoadClear(float at, float lap, SplineDriver self)
    {
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null || d == self || PitRoad.IsDrivingDown(d) || !d.isActiveAndEnabled) continue;
            if (Mathf.Abs(d.TrackLength - lap) > 0.5f) continue;
            if (Blocks(PackAvoidance.SignedGap(d.CentreDistanceOnTrack, at, lap))) return false;
        }
        var humans = RaceObstacles.All;
        for (int i = 0; i < humans.Count; i++)
        {
            var p = humans[i];
            if (p == null || !p.isActiveAndEnabled || p.ObstacleTrack != self.track) continue;
            if (Blocks(PackAvoidance.SignedGap(p.TrackDistance, at, lap))) return false;
        }
        return true;

        bool Blocks(float gap) => gap > -clearRoadBehindM && gap < clearRoadAheadM;
    }

    public const string PitRoadOpenText = "Pit Road Open", PitRoadClosedText = "Pit Road Closed";

    // Where the caution stands, for the caution prompt box (PaceLapAssist → RacePromptBox) to carry on its
    // heading line ("Caution - Pit Road Closed"); null under green. This used to be a full-width banner of its own (a flash as the
    // flag came out, then a slim plate, "Overtime · …" in an overtime caution) — dropped 2026-11-17 for the
    // single boxed prompt at the top of the screen.
    public static string StatusLine
    {
        get
        {
            if (!RaceStart.IsCaution) return null;
            var director = FormationDirector.Instance;
            var sc = director != null ? director.SafetyCarInstance : null;
            return sc != null && (sc.ClosingUp || sc.Pitted) ? "Green at the Line"
                 : sc == null || sc.PitRoadOpen ? PitRoadOpenText
                 : sc.PickingUp || !sc.GreenNextTimeBy ? PitRoadClosedText
                 : "Green Next Time By";
        }
    }

    // The colour StatusLine is drawn in: red for "Pit Road Closed", green for "Pit Road Open", null (the
    // heading's own colour) for everything else. Same red and green as PaceLapAssist's prompt headings.
    public static Color? StatusLineColour(string statusLine) =>
        statusLine == PitRoadClosedText ? new Color(1f, 0.3f, 0.2f)
      : statusLine == PitRoadOpenText ? new Color(0.55f, 1f, 0.55f)
      : (Color?)null;
}
