using System.Collections.Generic;

namespace Draftmaster.Sim
{
    // Why a car restarts from the tail of the field (CautionOrder.SendToTail). The NASCAR caution rules: the free pass
    // and the wave-arounds are waved round for a lap back and line up at the end of the field, and the penalised line up
    // behind them.
    public enum TailReason
    {
        None = 0,
        FreePass = 1,       // "lucky dog": the first car a lap down when the caution came out is waved round
        WaveAround = 2,     // a lapped car lined up ahead of the restart leader that did not pit: waved round too
        PitRoadClosed = 3,  // came onto pit road while it was closed
        PitSpeeding = 4,    // over the pit-road speed limit under the caution
        Damaged = 5,        // pit road has shut and it is still bent: out of the pack's way until it pits (CautionPitGate)
        PassedSafetyCar = 6, // went by the safety car and round to the back of the train: the lap it gained is taken off
    }

    // A car waved round for a lap back (CautionOrder.WaveRound). Nothing is added to its lap count: it drives the lap.
    public enum WaveStage
    {
        None = 0,
        Passing = 1,   // by the field and the safety car
        Rounding = 2,  // by them, a lap better off: on round at racing speed to the back of the train
        Joined = 3,    // there
    }

    // The restart order under a full-course caution: a queue, taken from the running order the moment the caution comes
    // out (scored then, not where the cars are when they get back to the safety car), then changed in these ways:
    //
    //   * a car that stops - any speed under StopMps, for any length of time, out on the track - is dropped from the
    //     queue; it holds no place at all while it is stopped and crawling;
    //   * once it is back up to RejoinMps it takes whatever place it is in on the road, as a car leaving pit road does:
    //     the field lands in the order it comes out of the crash and gets going again (Josh, 2026-11-21 - it used to go
    //     to the BACK, which was wrong; a damaged car still ends up there, as it pits at the first chance);
    //   * a car that pits loses its place in the queue the moment it is on pit road, and when it leaves pit road it
    //     simply takes whatever place it is in on the road: in front of the first car in the queue it is ahead of by
    //     race distance (laps and all), behind every car it is not. A stop on pit road is a pit stop, not a stop;
    //   * a car sent to the tail (SendToTail) restarts behind every car that was not: the free pass and wave-arounds
    //     first, then the penalised, each group in the order it was sent there. A tail car that pits, stops or rejoins
    //     stays in the tail. Pit road entered while it is closed (PitRoadClosed, over the pit entry line) sends a car
    //     there, as does speeding on pit road (the caller's call);
    //   * the free pass - the first car a lap or more down when the flag flew (PickFreePass), unless it is what brought
    //     the caution out - goes to the tail and is waved round (WaveFreePass) as soon as the safety car has the leader:
    //     it passes the field and the safety car and drives on round at racing speed to the back of the train, and so
    //     gets its lap back by driving it (Josh, 2027-01-02: it used to be added to its lap count where it was);
    //   * as the restart order is settled for the green (SettleRestart) every lapped car lined up on the road ahead of the
    //     restart leader that did not pit (the wave-around) is waved round the same way - and the free pass, if it was on
    //     pit road until then. Race distance counts the laps, so lapped cars already queue behind the lead lap; from here
    //     they also drop back on the road (MustGiveWay) to line up there.
    //
    // Cars not holding a place sort after every car that does: on pit road first, then cars the queue never saw, then
    // stopped cars. Ids are opaque ints (instance ids at runtime), so this stays testable without a scene.
    public sealed class CautionOrder
    {
        public const float MphToMps = 1f / 2.237f;
        public const float DefaultStopMph = 3f;
        public const float DefaultRejoinMph = 30f;

        // Under this (m/s) out on the track = stopped: dropped from the queue.
        public float StopMps = DefaultStopMph * MphToMps;
        // A dropped car back up to this (m/s) joins the back of the queue.
        public float RejoinMps = DefaultRejoinMph * MphToMps;
        // Coming onto pit road now (past the pit speed line) sends a car to the tail. Set by the caller every step: pit
        // road is closed, and the flag is not so fresh that a car already committed to pit road was caught by it.
        public bool PitRoadClosed;

        readonly List<int> _queue = new();                  // the restart order of cars not sent to the tail, leader first
        readonly List<int> _tail = new();                   // cars sent to the tail, in tail order (any state)
        readonly Dictionary<int, TailReason> _tailReason = new();
        readonly List<int> _combined = new();               // _queue, then the tail cars holding a place
        readonly Dictionary<int, int> _placeOf = new();     // id -> its place in _combined (Key is asked of every pair of cars, every step)
        bool _dirty = true;
        readonly Dictionary<int, int> _snapshot = new();    // id -> running position at the flag (0 = leader)
        readonly List<int> _snapOrder = new();              // the running order at the flag
        readonly Dictionary<int, double> _distance = new(); // id -> race distance last observed
        readonly HashSet<int> _dropped = new();             // stopped on the track, out of the queue
        readonly HashSet<int> _onPit = new();               // on pit road, out of the queue
        readonly HashSet<int> _staying = new();             // of those, in its box for a long repair
        readonly HashSet<int> _pitted = new();              // has been on pit road under this caution
        readonly HashSet<int> _caught = new();              // stopped and not since placed by a pit exit
        readonly HashSet<int> _offPitSeen = new();          // seen off pit road under this caution
        readonly HashSet<int> _pastPitLine = new();         // drove in over the pit entry line, this visit
        readonly HashSet<int> _lapped = new();              // a lap or more down when the restart order was settled
        readonly Dictionary<int, WaveStage> _wave = new();  // waved round under this caution
        readonly Dictionary<int, int> _waveFrom = new();    // laps behind the safety car as it was waved (StepWave)

        // Metres in a lap, for counting laps down (Freeze). 0 = unknown: no lap rules.
        public float LapLength { get; private set; }
        // The car that will get the free pass (the "lucky dog"), chosen at the flag, if there is one. Ids are Unity instance
        // ids, and a car spawned at runtime - the whole AI field - has a negative one: "id < 0" is not "no car".
        public bool HasFreePass { get; private set; }
        public int FreePass { get; private set; } = -1;
        // The first car a lap down brought the caution out itself, so there is no free pass this time.
        public bool FreePassWithheld { get; private set; }
        // The restart order has been settled (SettleRestart): free pass and wave-arounds waved.
        public bool Settled { get; private set; }

        public int Count => _snapshot.Count;
        // The restart order: the queue, then the tail. Only cars holding a place (not stopped, not on pit road).
        public IReadOnlyList<int> Queue { get { Rebuild(); return _combined; } }
        public bool Contains(int id) => _snapshot.ContainsKey(id);
        public bool IsQueued(int id) => _queue.Contains(id) || (_tailReason.ContainsKey(id) && Holding(id));
        public bool IsDropped(int id) => _dropped.Contains(id);
        public bool IsOnPit(int id) => _onPit.Contains(id);
        public bool HasPitted(int id) => _pitted.Contains(id);
        // How many cars are on pit road right now (out of the queue until they leave it) and due out shortly: the line-up
        // for the restart waits for them. Not one staying in its box for a long repair (SetStaying).
        public int OnPitCount => _onPit.Count - _staying.Count;

        // A car on pit road is in its box for a long repair: the restart does not wait for it. Observe it first.
        public void SetStaying(int id, bool staying)
        {
            if (staying && _onPit.Contains(id)) _staying.Add(id);
            else _staying.Remove(id);
        }

        // Stopped under this caution and not going again yet. Getting going (or a pit exit) clears it - the car has its
        // place by where it is on the road, so nobody is due to pass it.
        public bool IsCaught(int id) => _caught.Contains(id);
        // Sent to the tail, and why (None if not).
        public TailReason TailReasonOf(int id) => _tailReason.TryGetValue(id, out var r) ? r : TailReason.None;
        public bool InTail(int id) => _tailReason.ContainsKey(id);
        // A lap or more down when the restart order was settled (and not waved round): lines up behind the lead lap.
        public bool IsLapped(int id) => _lapped.Contains(id);
        // Waved round for a lap back under this caution (free pass or wave-around), and how far it has got.
        public WaveStage WaveOf(int id) => _wave.TryGetValue(id, out var w) ? w : WaveStage.None;
        // Waved cars still to get by the safety car, out on the track and running: the field does not double up in front
        // of them.
        public int PassingCount
        {
            get
            {
                int n = 0;
                foreach (var kv in _wave) if (kv.Value == WaveStage.Passing && Holding(kv.Key)) n++;
                return n;
            }
        }

        // This car has to drop back on the road to the place it restarts from: it lets every car due ahead of it by.
        // A car caught up in the crash, one sent to the tail, and - once the order is settled - a lapped car.
        public bool MustGiveWay(int id) => _caught.Contains(id) || _tailReason.ContainsKey(id) || _lapped.Contains(id);

        // The running order at the flag, leader first: the queue.
        public void Freeze(IReadOnlyList<int> runningOrder) => Freeze(runningOrder, null, 0f);

        // The same, with each car's race distance at the flag (laps x lap length + distance into the lap) and the lap's
        // length, so laps down can be counted: the free pass (PickFreePass), wave-arounds and lapped cars.
        public void Freeze(IReadOnlyList<int> runningOrder, IReadOnlyList<double> raceDistance, float lapLength)
        {
            _queue.Clear();
            _tail.Clear();
            _tailReason.Clear();
            _snapshot.Clear();
            _snapOrder.Clear();
            _distance.Clear();
            _dropped.Clear();
            _onPit.Clear();
            _staying.Clear();
            _pitted.Clear();
            _caught.Clear();
            _offPitSeen.Clear();
            _pastPitLine.Clear();
            _lapped.Clear();
            _wave.Clear();
            _waveFrom.Clear();
            HasFreePass = false;
            FreePass = -1;
            FreePassWithheld = false;
            Settled = false;
            PitRoadClosed = false;
            LapLength = lapLength > 0f ? lapLength : 0f;
            _dirty = true;
            if (runningOrder == null) return;
            for (int i = 0; i < runningOrder.Count; i++)
            {
                int id = runningOrder[i];
                if (_snapshot.ContainsKey(id)) continue;
                _snapshot[id] = i;
                _snapOrder.Add(id);
                _queue.Add(id);
                if (raceDistance != null && i < raceDistance.Count) _distance[id] = raceDistance[i];
            }
        }

        // Whole laps `id` is down on a car `leaderDistance` metres into the race; 0 with no lap length or distance.
        public int LapsDown(int id, double leaderDistance)
        {
            if (LapLength <= 0f || !_distance.TryGetValue(id, out double d)) return 0;
            double down = (leaderDistance - d) / LapLength;
            return down < 1.0 - 1e-6 ? 0 : (int)System.Math.Floor(down + 1e-6);
        }

        // The same as the cars line up behind the safety car, `behind` metres back from it against the leader's
        // `leaderBehind`: a car a lap down that is just up the road of the leader is a little UNDER a lap behind it by race
        // distance, but still a lap down - it has to drop back behind it for the restart. Counted by distance alone it was
        // owed nothing: once the leaders had pitted, the free pass and every wave-around one lap down got no lap back
        // (Josh, Texas on the phone, 2027-01-02).
        int LapsDownInLine(int id, double leaderDistance, IReadOnlyDictionary<int, float> roadBehindPaceCar, int leader)
        {
            if (roadBehindPaceCar == null || LapLength <= 0f || !_distance.TryGetValue(id, out double d)
                || !roadBehindPaceCar.TryGetValue(id, out float behind)
                || !roadBehindPaceCar.TryGetValue(leader, out float leaderBehind)) return LapsDown(id, leaderDistance);
            int laps = (int)System.Math.Round((leaderDistance - d - (behind - leaderBehind)) / LapLength);
            return laps > 0 ? laps : 0;
        }

        // Choose the free pass from the order at the flag: the highest-running car a lap or more down. If that car is one
        // that brought the caution out (stopped on the track as the flag flew - Drop it first) there is no free pass this
        // time. Call once, after Freeze and the drops.
        public int PickFreePass()
        {
            HasFreePass = false;
            FreePass = -1;
            FreePassWithheld = false;
            if (LapLength <= 0f || _snapOrder.Count == 0) return -1;
            if (!_distance.TryGetValue(_snapOrder[0], out double lead)) return -1;
            for (int i = 1; i < _snapOrder.Count; i++)
            {
                int id = _snapOrder[i];
                if (LapsDown(id, lead) < 1) continue;
                if (_dropped.Contains(id)) { FreePassWithheld = true; return -1; }
                HasFreePass = true;
                FreePass = id;
                return id;
            }
            return -1;
        }

        // A car known to be stopped on the track: out of the queue until it is back up to RejoinMps.
        public void Drop(int id)
        {
            _queue.Remove(id);
            _onPit.Remove(id);
            _staying.Remove(id);
            _dropped.Add(id);
            _caught.Add(id);
            _dirty = true;
        }

        // To the tail of the field for `reason`. Free pass and wave-arounds line up ahead of the penalised; each group in
        // the order sent. A car already in the tail moves back to a later group, never forward to an earlier one.
        public void SendToTail(int id, TailReason reason)
        {
            if (reason == TailReason.None) return;
            if (_tailReason.TryGetValue(id, out var had))
            {
                if (Group(reason) < Group(had)) return;
                if (Group(reason) == Group(had)) { _tailReason[id] = reason; return; }
                _tail.Remove(id);
            }
            _queue.Remove(id);
            _tailReason[id] = reason;
            int at = _tail.Count;
            for (int i = 0; i < _tail.Count; i++)
                if (Group(_tailReason[_tail[i]]) > Group(reason)) { at = i; break; }
            _tail.Insert(at, id);
            _dirty = true;
        }

        static int Group(TailReason r) => r == TailReason.FreePass || r == TailReason.WaveAround ? 0 : 1;

        // Where a car is right now: on pit road or not, how fast, and how far into the race (laps x lap length + distance
        // into the lap - any measure that grows with the race, the same for every car). `crossedPitEntryLine`: it drove in
        // over the pit entry line this step (PitEntryLine.Crossed). Once per car per step.
        public void Observe(int id, bool onPitRoad, float speedMps, double raceDistance, bool crossedPitEntryLine = false)
        {
            _distance[id] = raceDistance;
            _dirty = true;

            if (onPitRoad)
            {
                // Into the pits with pit road closed: to the tail. Not a car that was already on pit road when the flag
                // flew (never seen off it since).
                if (crossedPitEntryLine && _pastPitLine.Add(id) && PitRoadClosed && _offPitSeen.Contains(id))
                    SendToTail(id, TailReason.PitRoadClosed);
                // Pitting: out of the queue. A stop in the pit box is a pit stop, not a stop.
                _queue.Remove(id);
                _dropped.Remove(id);
                _onPit.Add(id);
                _pitted.Add(id);
                return;
            }
            _offPitSeen.Add(id);
            _pastPitLine.Remove(id);

            if (_onPit.Remove(id))
            {
                _staying.Remove(id);
                // Off pit road: into the queue wherever it is on the road.
                _caught.Remove(id);
                Insert(id, raceDistance);
                if (speedMps < StopMps) Drop(id);
                return;
            }

            if (_dropped.Contains(id))
            {
                if (speedMps < RejoinMps) return;
                _dropped.Remove(id);
                _caught.Remove(id);   // placed by the road: nobody behind it is due past
                Insert(id, raceDistance);   // back up to speed: wherever it is on the road
                return;
            }

            bool queued = IsQueued(id);
            if (speedMps < StopMps) { Drop(id); return; }
            if (!queued && speedMps >= RejoinMps) Insert(id, raceDistance);   // a car the flag never saw, up to speed: where it is
        }

        // In front of the first car in the queue it is ahead of on the road (race distance), else at the back. A car sent
        // to the tail keeps its place there.
        void Insert(int id, double raceDistance)
        {
            _dirty = true;
            if (_tailReason.ContainsKey(id)) return;
            _queue.Remove(id);
            for (int i = 0; i < _queue.Count; i++)
            {
                if (!_distance.TryGetValue(_queue[i], out double d)) continue;
                if (raceDistance > d) { _queue.Insert(i, id); return; }
            }
            _queue.Add(id);
        }

        // The safety car has the leader: the free pass goes round now, while there is time to drive a lap before the green -
        // if it is on the track and running. Call every step until the restart is settled. True as it is waved.
        public bool WaveFreePass()
        {
            if (!HasFreePass || Settled || _wave.ContainsKey(FreePass) || _queue.Count == 0 || _queue[0] == FreePass
                || !IsQueued(FreePass)) return false;
            return WaveRound(FreePass, TailReason.FreePass);
        }

        bool WaveRound(int id, TailReason reason)
        {
            if (!_wave.TryAdd(id, WaveStage.Passing)) return false;
            SendToTail(id, reason);
            return true;
        }

        // Where a waved car has got to. `lapsBehindPace`: CautionRules.LapsBehindSafetyCar. `roadBehindPace`: how far back
        // from the safety car it is on the road (0..lap) - most of a lap once it is by. `roadToCarAhead`: to the next car
        // round that is not being waved itself. Not while it is stopped or on pit road.
        public void StepWave(int id, int lapsBehindPace, float roadBehindPace, float roadToCarAhead)
        {
            if (!_wave.TryGetValue(id, out var stage) || !Holding(id) || LapLength <= 0f) return;
            float pastPace = LapLength - roadBehindPace;
            if (stage == WaveStage.Passing)
            {
                if (!_waveFrom.TryGetValue(id, out int from)) _waveFrom[id] = from = System.Math.Max(1, lapsBehindPace);
                if (lapsBehindPace < from && pastPace > WaveClearM) _wave[id] = WaveStage.Rounding;
            }
            else if (stage == WaveStage.Rounding && pastPace > WaveAwayM && roadToCarAhead < WaveJoinedM)
                _wave[id] = WaveStage.Joined;
        }

        // By the safety car with this much road (m) between them: round it. Nothing is the back of the train until it is well
        // away from the front of it. And within this of the car ahead, it is there.
        public const float WaveClearM = 20f, WaveAwayM = 300f, WaveJoinedM = 60f;

        // The field is closing up for the green: a car that has not got by it by now stays a lap down, at the back.
        public void EndPassing(List<int> ended)
        {
            foreach (var kv in _wave) if (kv.Value == WaveStage.Passing) ended.Add(kv.Key);
            for (int i = 0; i < ended.Count; i++) _wave[ended[i]] = WaveStage.Joined;
        }

        // Set the restart order for the green (once per caution, as the field is told the green is coming): the
        // wave-arounds, and a free pass not waved yet, go to the tail and round for their lap; the lapped cars left are
        // marked to line up behind the lead lap. `roadBehindPaceCar`: how far (m) each car is behind the safety car on the
        // road, for the wave-around - a lapped car closer behind it than the restart leader is lined up ahead of the
        // leader. Cars waved now are added to `waved` (may be null).
        public void SettleRestart(IReadOnlyDictionary<int, float> roadBehindPaceCar, List<int> waved)
        {
            if (Settled) return;
            Settled = true;
            if (_queue.Count == 0) return;
            int head = _queue[0];
            if (LapLength <= 0f || !_distance.TryGetValue(head, out double lead)) return;

            // The free pass, if it is still a lap down or more and still running (not stopped on the track). On pit road it
            // goes round once it is out: a car in its box for a long repair is not waited for (SetStaying), so the order is
            // set without it.
            int fp = FreePass;
            if (HasFreePass && fp != head && (IsQueued(fp) || _onPit.Contains(fp))
                && LapsDownInLine(fp, lead, roadBehindPaceCar, head) >= 1 && WaveRound(fp, TailReason.FreePass)) waved?.Add(fp);

            // Wave-arounds: lapped, did not pit, lined up on the road between the safety car and the restart leader.
            if (roadBehindPaceCar != null && roadBehindPaceCar.TryGetValue(head, out float headBehind))
            {
                var wave = new List<int>();
                for (int i = 0; i < _queue.Count; i++)
                {
                    int id = _queue[i];
                    if (id == head || _pitted.Contains(id) || LapsDownInLine(id, lead, roadBehindPaceCar, head) < 1) continue;
                    if (roadBehindPaceCar.TryGetValue(id, out float b) && b < headBehind) wave.Add(id);
                }
                wave.Sort((a, b) => roadBehindPaceCar[a].CompareTo(roadBehindPaceCar[b]));
                for (int i = 0; i < wave.Count; i++)
                    if (WaveRound(wave[i], TailReason.WaveAround)) waved?.Add(wave[i]);
            }

            // Everyone else a lap or more down lines up behind the lead lap.
            foreach (var kv in _distance)
                if (!_wave.ContainsKey(kv.Key) && LapsDownInLine(kv.Key, lead, roadBehindPaceCar, head) >= 1) _lapped.Add(kv.Key);
            _dirty = true;
        }

        bool Holding(int id) => !_onPit.Contains(id) && !_dropped.Contains(id);

        void Rebuild()
        {
            if (!_dirty) return;
            _dirty = false;
            _combined.Clear();
            _combined.AddRange(_queue);
            for (int i = 0; i < _tail.Count; i++)
                if (Holding(_tail[i])) _combined.Add(_tail[i]);
            _placeOf.Clear();
            for (int i = 0; i < _combined.Count; i++) _placeOf.TryAdd(_combined[i], i);
        }

        // Sort key, lowest first: the place in the restart order (queue, then tail); then cars on pit road, cars never
        // seen, stopped cars - each of those groups in the order the flag found them.
        public long Key(int id)
        {
            Rebuild();
            if (_placeOf.TryGetValue(id, out int at)) return at;
            bool known = _snapshot.TryGetValue(id, out int snap);
            if (!known) snap = 9999;
            if (_dropped.Contains(id)) return 2L * 100_000_000L + snap;
            if (_onPit.Contains(id)) return 1L * 100_000_000L + 50_000_000L + snap;
            return 1L * 100_000_000L + 60_000_000L + snap;
        }

        // Whether `id` ranks behind `other` in the restart order.
        public bool Behind(int id, int other) => Key(id) > Key(other);

        // Where a car stands in the running order shown to the player under the caution (the position readout, the
        // broadcast tower), lowest first. A car holding a place has its place (Key). A car with none right now - on pit
        // road, stopped, not seen yet - is shown where it would rejoin as things stand: in front of the first car in the
        // queue it leads on race distance, as Insert will put it (half a place, so it sits between the two). Under Key
        // every one of them sorted after the whole queue: the player pitting from third read 40th all the way down pit
        // road (Daytona, phone, 2026-12-09). A car sent to the tail is shown in the tail, in tail order. Cars sharing a
        // half-place are told apart by race distance by the caller.
        public double DisplayKey(int id)
        {
            Rebuild();
            if (_placeOf.TryGetValue(id, out int at)) return at;
            if (_tailReason.ContainsKey(id))
            {
                int holdingBefore = 0;
                for (int i = 0; i < _tail.Count && _tail[i] != id; i++)
                    if (Holding(_tail[i])) holdingBefore++;
                return _queue.Count + holdingBefore - 0.25;   // after any car due in at the end of the queue
            }
            if (!_distance.TryGetValue(id, out double mine)) return _combined.Count + 0.5;
            for (int i = 0; i < _queue.Count; i++)
                if (_distance.TryGetValue(_queue[i], out double d) && mine > d) return i - 0.5;
            return _queue.Count - 0.5;
        }
    }

    // Two-wide for the restart. Under a caution the field runs single file in restart order (CautionOrder); once pit road
    // has shut for good ("green next time by") and every car has left it, the order is set for the restart, and each car
    // is given a place in a two-wide line-up: slot 0 the leader, slots 2k and 2k+1 a row, even slots one column and odd
    // the other - as grid slots are on the formation lap (FormationLanes.Column). The slots are latched, not re-counted
    // from the queue every step: a car dropping out of the queue mid-field would otherwise move every car behind it
    // into the other column at once. A car that leaves the queue afterwards (stops on the track) loses its slot and its
    // row partner runs on alone; a car that joins it afterwards (back up to speed, or off pit road) takes the next slot
    // at the tail.
    public sealed class RestartSlots
    {
        readonly Dictionary<int, int> _slot = new();
        readonly HashSet<int> _inQueue = new();
        readonly List<int> _gone = new();
        int _next;

        // The line-up has been set: the field is lining up two-wide.
        public bool Latched { get; private set; }

        // When to double up: pit road has shut for the rest of the caution and nobody is still on it (a car coming off it
        // takes a place by where it is on the road, so the order is not settled until the last one is out) - or, whatever
        // else, once the field is closing up for the green.
        public static bool ShouldLatch(bool greenSignalled, int carsOnPitRoad, bool closingUp) =>
            closingUp || (greenSignalled && carsOnPitRoad <= 0);

        public void Clear()
        {
            _slot.Clear();
            _next = 0;
            Latched = false;
        }

        // Set the line-up from the restart queue (leader first).
        public void Latch(IReadOnlyList<int> queue)
        {
            Clear();
            Latched = true;
            if (queue == null) return;
            for (int i = 0; i < queue.Count; i++)
                if (!_slot.ContainsKey(queue[i])) _slot[queue[i]] = _next++;
        }

        // Once latched, keep the line-up in step with the queue: a car no longer in it gives up its slot, a car new to it
        // takes the next one at the tail (in queue order).
        public void Update(IReadOnlyList<int> queue)
        {
            if (!Latched) return;
            _inQueue.Clear();
            if (queue != null) for (int i = 0; i < queue.Count; i++) _inQueue.Add(queue[i]);
            _gone.Clear();
            foreach (var kv in _slot) if (!_inQueue.Contains(kv.Key)) _gone.Add(kv.Key);
            for (int i = 0; i < _gone.Count; i++) _slot.Remove(_gone[i]);
            if (queue == null) return;
            for (int i = 0; i < queue.Count; i++)
                if (!_slot.ContainsKey(queue[i])) _slot[queue[i]] = _next++;
        }

        // A car sent to the tail after the line-up was set gives up its slot for the last one.
        public void ToTail(int id)
        {
            if (Latched && _slot.ContainsKey(id)) _slot[id] = _next++;
        }

        // This car's slot in the two-wide line-up; -1 before the line-up is set, or for a car without one.
        public int SlotOf(int id) => Latched && _slot.TryGetValue(id, out int s) ? s : -1;
    }
}
