using System.Collections.Generic;
using Draftmaster.Sponsors;
using UnityEngine;
using UnityEngine.SceneManagement;

// Gives the single-player race an ending: counts racing laps from the green flag (formation-lap line
// crossings excluded via a per-car baseline), throws the checkered flag when the leader completes
// raceLaps, records each car's finish as it crosses, then classifies stragglers by running order and
// shows a results screen. "NEXT WEEKEND" resets the weekend (back to Friday practice) and reloads.
//
// Runs alongside RacePositionTracker (positions/laps) and LapTimingManager (best laps for the results
// table). Once a car has taken the chequer it runs a cool-down lap and comes in to park in its pit box
// (PitStopController for the AI, RaceEndPitIn for the player's car); TookChequer is what they key off. The
// player's car is the AI's from the moment it crosses the line, and the camera stays there (FinishLineCamera),
// so the rest of the field is heard coming home behind the results table, finishing as it crosses.
public partial class RaceDirector : MonoBehaviour
{
    public static RaceDirector Instance { get; private set; }

    [Tooltip("Race length in laps (counted from the green flag).")]
    public int raceLaps = 5;
    [Tooltip("Seconds after the checkered flag before still-running cars are classified where they are.")]
    public float stragglerTimeout = 45f;
    [Tooltip("Draw the small lap counter. Off when IronOvalRaceHUD is running — it draws its own.")]
    public bool drawLapCounter = true;

    // Done: the player has ended the race from the results screen and is back on foot in the paddock.
    enum Phase { Waiting, Racing, Checkered, Results, Done }
    Phase _phase = Phase.Waiting;

    // The race is over and the results table owns the screen (shown or folded away). Read by
    // DriveOrientationController: a phone turned upright for the swing camera stays upright for it, and the
    // table lays itself out for whichever way up the screen is (DrawResults).
    public static bool InResults => Instance != null && Instance._phase == Phase.Results;

    // The results table is on screen rather than folded away (a one-off race's victory lap folds it). The touch
    // driving controls stand down for it: the race HUD is already gone for the whole of InResults, but the pedals
    // come back for the lap.
    public static bool ResultsOnScreen => InResults && !Instance._panelHidden;

    // IMGUI draws lower depths in front. The results table goes over every race HUD panel and the touch driving
    // controls (-10) — the race is over, so nothing of it belongs over the classification — but stays under the
    // phone (-50) and the tutorial popups (-100), which open over anything.
    const int ResultsDepth = -15;

    // The player is classified first: from the moment they take the chequer ahead of everybody (the table holds
    // only finishers until the race is classified), or leading when the race is ended from the pause menu —
    // the same P1 the results headline calls a win. WinnerFanCrowd keys the winner's fans off it.
    public static bool PlayerWon =>
        Instance != null && Instance._results.Count > 0 && Instance._results[0].isPlayer;

    // The player's place in the classification (1 = won), 0 before the results are up or when the player is
    // not in them. Read by MasterDraftRaceHost to pay out coins.
    public static int PlayerFinishPosition
    {
        get
        {
            if (Instance == null || Instance._phase < Phase.Results) return 0;
            for (int i = 0; i < Instance._results.Count; i++) if (Instance._results[i].isPlayer) return i + 1;
            return 0;
        }
    }

    public static int ClassifiedCount => Instance != null && Instance._phase >= Phase.Results ? Instance._results.Count : 0;

    // The classification's car numbers, winner first, the player's included; empty before the results are up.
    // Read by MasterDraftRaceHost to score a Master Draft championship round.
    public static List<int> ClassifiedCarNumbers()
    {
        var list = new List<int>();
        if (Instance == null || Instance._phase < Phase.Results) return list;
        foreach (var r in Instance._results) list.Add(r.carNumber);
        return list;
    }

    // How far through the race the leader is, 0 at the green and 1 at the checkered, counted in whole
    // laps plus the leader's fraction of the current one. The AI reads this to settle in early and charge
    // over the closing laps (Draftmaster.Sim.RaceCraft).
    public float RaceProgress01 { get; private set; }

    // -1 when the race distance isn't known — practice, qualifying, multiplayer, or before the green.
    // Callers treat that as "mid-race", rather than pretending it's forever lap one.
    public static float Progress01 =>
        (Instance != null && Instance.isActiveAndEnabled && Instance._phase != Phase.Waiting)
            ? Instance.RaceProgress01 : -1f;

    // The leader has taken the white flag (Draftmaster.Sim.CautionRules.OnFinalLap): no caution comes out from here
    // to the chequer. False before the green, after it, or with nobody in the running order.
    public static bool LeaderOnFinalLap =>
        Instance != null && Instance.isActiveAndEnabled && Instance._phase == Phase.Racing &&
        Instance.TryLeaderLaps(out float laps) && Draftmaster.Sim.CautionRules.OnFinalLap(Instance.raceLaps, laps);

    // Overtime (Draftmaster.Sim.OvertimeRules): a caution out with fewer than two laps left extends raceLaps so the
    // field gets two laps of green to the chequer. OvertimePending: the caution out now is an overtime caution — the
    // race distance grows with the leader until the green, and nobody can take the chequer behind the safety car.
    // OvertimeRun: the race has gone green in overtime; it never goes to overtime again, so a later caution finishes
    // the race under caution. ScheduledLaps: the distance before any extension (-1 before the green).
    public static bool OvertimePending => Instance != null && Instance.isActiveAndEnabled && Instance._overtimePending;
    public static bool OvertimeRun => Instance != null && Instance.isActiveAndEnabled && Instance._overtimeRun;
    public int ScheduledLaps => _scheduledLaps;

    class Result
    {
        public string name;
        public int carNumber;
        public bool isPlayer;
        public Transform tf;
        public bool finished;
        public float raceTime;   // s from green to the line; -1 for classified-unfinished cars
        public int lapsDown;     // >0 only for classified-unfinished cars
        public bool onLastLap;   // on the lead lap and still coming to the flag when the table went up
    }

    readonly Dictionary<Transform, int> _lapBaseline = new();
    readonly Dictionary<Transform, Result> _finishedBy = new();
    readonly Dictionary<Transform, int> _lapAtChequer = new();
    readonly List<Result> _results = new();
    readonly HashSet<Transform> _onLastLap = new();
    float _greenTime = -1f;
    float _checkeredTime;
    bool _panelHidden;
    bool _victoryLapTaken;   // a one-off race's winner has had (or been refused) the victory lap
    int _scheduledLaps = -1;
    bool _overtimePending;
    bool _overtimeRun;

    public static RaceDirector Ensure()
    {
        if (Instance == null)
        {
            var go = new GameObject("RaceDirector");
            Instance = go.AddComponent<RaceDirector>();
        }
        return Instance;
    }

    void Awake()
    {
        useGUILayout = false;   // No GUILayout here: skip IMGUI's layout pass - half the OnGUI calls and the GUILayout garbage each frame (profiled 2026-12-17).
        // Co-op runs the race director, because co-op runs the career — but only on the host. Two peers
        // each deciding independently that the race has finished, who won and what the payout was is a
        // race result that disagrees with itself; the guest is told, via CareerMirror.
        // A single race still needs a director — somebody has to count the laps, throw the chequer and put
        // the classification up. What it does not get is the career underneath it (see RecordCareerResult).
        if (!RaceWeekend.IsRaceSession || GameSession.IsMultiplayer || Coop.IsGuest)
        {
            enabled = false;
            return;
        }
        Instance = this;

        // A single race runs the share of the real distance picked on its settings screen (RaceLength), set here so the HUD's
        // lap count and the fuel plan read it from the first frame. Master Draft sets its own distance; the tutorial keeps
        // the fixed one its wreck was staged in, 60 km on an oval and 50 km on a road course (RaceFlow.SingleRaceLaps).
        if (RaceLength.InForce)
        {
            int laps = Draftmaster.Sim.RaceLengthRules.Laps(TrackCatalog.DefaultLaps(TrackSelection.CurrentId), RaceLength.Percent);
            if (laps > 0) raceLaps = laps;
        }
        else if (GameSession.IsSingleRace)
        {
            var geometry = TrackCatalog.Geometry(TrackSelection.CurrentId);
            bool roadCourse = TrackCatalog.TypeOf(TrackSelection.CurrentId) == Draftmaster.Data.TrackType.RoadCourse;
            int laps = geometry != null ? Draftmaster.Tracks.RaceFlow.SingleRaceLaps(geometry.TotalLength(), roadCourse) : 0;
            if (laps > 0) raceLaps = laps;
        }
    }

    void OnDestroy() { if (Instance == this) Instance = null; }

    void Start()
    {
        LapTimingManager.Ensure();
        if (GetComponent<RaceEndPitIn>() == null) gameObject.AddComponent<RaceEndPitIn>();
        if (GetComponent<WinnerFanCrowd>() == null) gameObject.AddComponent<WinnerFanCrowd>();
    }

    void Update()
    {
        var rt = RacePositionTracker.Instance;
        if (rt == null) return;

        switch (_phase)
        {
            case Phase.Waiting:
                if (RaceStart.IsGreen)
                {
                    _greenTime = Time.time;
                    _scheduledLaps = raceLaps;
                    StartStages();
                    BaselineLapsAtGreen(rt);   // line crossings before green (formation) don't count
                    // Career ledger: taking the green counts as a start. When the player's career gains a
                    // manufacturer, also increment "starts.<manufacturer>" here for sponsor-style quests.
                    PlayerStatsLedger.Increment("starts");
                    _phase = Phase.Racing;
                }
                break;

            case Phase.Racing:
                BaselineLaps(rt);           // cars appearing mid-race start from their current lap
                UpdateOvertime(rt);         // before the finish check: no chequer behind an overtime caution
                UpdateRaceProgress(rt);
                UpdateStages(rt);
                CheckFinishes(rt);
                if (_results.Count > 0)     // leader took the flag
                {
                    _checkeredTime = Time.time;
                    SnapshotChequerLaps(rt);
                    _phase = Phase.Checkered;
                }
                break;

            case Phase.Checkered:
                BaselineLaps(rt);
                SnapshotChequerLaps(rt);
                CheckFinishes(rt);
                bool playerDone = true;
                int running = 0;
                for (int i = 0; i < rt.Order.Count; i++)
                {
                    var e = rt.Order[i];
                    if (e == null || e.tf == null || _finishedBy.ContainsKey(e.tf)) continue;
                    if (AIRetirement.IsOutOfRace(e.tf)) continue;   // out of the race: nobody waits for it
                    running++;
                    if (e.isPlayer) playerDone = false;
                }
                // Close the race once the player has finished (short beat for the moment to land),
                // everyone is home, or the stragglers have had long enough.
                if ((playerDone && Time.time - _checkeredTime > 2f) || running == 0 || Time.time - _checkeredTime > stragglerTimeout)
                {
                    ClassifyRemaining(rt);
                    RecordCareerResult();
                    _phase = Phase.Results;
                }
                break;

            case Phase.Results:
                CheckLateFinishes(rt);
                break;
        }
    }

    // The whole field starts counting from one lap, set off the leader (RaceLaps.StartBaseline). A car's own
    // lap at the green is no good as its baseline: a car still short of the line when the leader was already
    // over it would be handed the start crossing as a free lap, and the classification would disagree with
    // the running order the position readout had been showing all race.
    void BaselineLapsAtGreen(RacePositionTracker rt)
    {
        var order = rt.Order;
        float len = rt.TrackLength;
        if (order.Count == 0 || order[0] == null || order[0].tf == null || len <= 0f) { BaselineLaps(rt); return; }

        var leader = order[0];
        int baseLap = Draftmaster.Sim.RaceLaps.StartBaseline(leader.lap, Mathf.Repeat(leader.progress, len), len);
        for (int i = 0; i < order.Count; i++)
        {
            var e = order[i];
            if (e == null || e.tf == null) continue;
            _lapBaseline[e.tf] = baseLap;
        }
    }

    // Cars that join after the green start from the lap they join on.
    void BaselineLaps(RacePositionTracker rt)
    {
        for (int i = 0; i < rt.Order.Count; i++)
        {
            var e = rt.Order[i];
            if (e == null || e.tf == null || _lapBaseline.ContainsKey(e.tf)) continue;
            _lapBaseline[e.tf] = e.lap;
        }
    }

    // Leader's share of the race distance. Order is already sorted by progress, so entry 0 is the leader.
    void UpdateRaceProgress(RacePositionTracker rt)
    {
        if (raceLaps <= 0) return;
        if (TryLeaderLaps(rt, out float laps)) RaceProgress01 = Mathf.Clamp01(laps / raceLaps);
    }

    // Racing laps the leader has run, plus its share of the current one: 0..1 on lap one (from the start crossing),
    // 1..2 on lap two. False with nobody in the running order. (The tutorial's staged wreck waits on lap 2.)
    public bool TryLeaderLaps(out float laps)
    {
        laps = 0f;
        var rt = RacePositionTracker.Instance;
        return rt != null && TryLeaderLaps(rt, out laps);
    }

    // Racing laps the leader has run, plus its fraction of the current one (so a 3-lap race doesn't step through
    // the phases in thirds). False with nobody in the running order.
    bool TryLeaderLaps(RacePositionTracker rt, out float laps)
    {
        laps = 0f;
        if (rt.Order.Count == 0) return false;
        var leader = rt.Order[0];
        if (leader == null || leader.tf == null) return false;
        float len = rt.TrackLength;
        float frac = len > 0f ? Mathf.Clamp01((leader.progress - leader.lap * len) / len) : 0f;
        laps = Mathf.Max(0f, RacingLaps(leader) + frac);   // -1 + frac short of the line at the start
        return true;
    }

    // The lap number the player's lap readout shows: 1 from the start crossing to the end of lap one, never past the
    // race distance. False before the green, when no racing lap has begun (the readout shows "-"), and with the
    // player not in the running order.
    public bool TryPlayerLapNumber(out int lap)
    {
        lap = 0;
        var rt = RacePositionTracker.Instance;
        if (_phase == Phase.Waiting || rt == null) return false;
        for (int i = 0; i < rt.Order.Count; i++)
        {
            var e = rt.Order[i];
            if (e == null || e.tf == null || !e.isPlayer) continue;
            lap = Draftmaster.Sim.RaceLaps.LapNumber(RacingLaps(e), raceLaps);
            return true;
        }
        return false;
    }

    // Overtime. A caution out with fewer than two laps left (and no overtime run yet) makes this an overtime
    // caution: until the green, raceLaps is kept two laps on from the line the green would wave at, so the leader
    // can never take the chequer behind the safety car. When the green waves, that distance stands — two laps of
    // racing to the finish — and the race is done with overtime: a caution after it finishes under caution.
    void UpdateOvertime(RacePositionTracker rt)
    {
        if (_scheduledLaps <= 0 || !TryLeaderLaps(rt, out float leaderLaps)) return;
        bool caution = RaceStart.IsCaution;

        if (caution && !_overtimePending && Draftmaster.Sim.OvertimeRules.Triggers(_scheduledLaps, leaderLaps, _overtimeRun))
        {
            _overtimePending = true;
            Debug.Log($"[Overtime] caution with {_scheduledLaps - leaderLaps:0.0} laps left of {_scheduledLaps}: " +
                      "the race goes to overtime");
        }
        if (!_overtimePending) return;

        raceLaps = Draftmaster.Sim.OvertimeRules.Distance(_scheduledLaps, leaderLaps);
        if (caution) return;

        // Green: the overtime distance is set.
        _overtimePending = false;
        _overtimeRun = raceLaps > _scheduledLaps;
        Debug.Log($"[Overtime] green: race extended from {_scheduledLaps} to {raceLaps} laps");
    }

    // The lap each car was on when the flag fell, so a lapped car is seen to take the chequer the next time it
    // crosses the line, even though it never completes raceLaps. Cars appearing later start from their lap then.
    void SnapshotChequerLaps(RacePositionTracker rt)
    {
        for (int i = 0; i < rt.Order.Count; i++)
        {
            var e = rt.Order[i];
            if (e == null || e.tf == null || _lapAtChequer.ContainsKey(e.tf)) continue;
            _lapAtChequer[e.tf] = e.lap;
        }
    }

    // This car's race is over: it has crossed the line under the chequered flag — as a finisher, or a lapped car
    // crossing behind the leader. A car still out on track when the stragglers are classified has not, and keeps
    // going until it does. Everything after this is the cool-down lap.
    public static bool TookChequer(Transform tf)
    {
        var d = Instance;
        if (tf == null || d == null || !d.isActiveAndEnabled || d._phase < Phase.Checkered) return false;
        if (d._finishedBy.TryGetValue(tf, out var r) && r.finished) return true;
        var rt = RacePositionTracker.Instance;
        return rt != null && d._lapAtChequer.TryGetValue(tf, out int lap) && rt.LapOf(tf) > lap;
    }

    // Racing laps this car has run, plus its share of the current one (the crew chief's fuel sums). The HUD's lap number
    // is the whole part plus one.
    public float LapsRun(RacePositionTracker.Entry e, float lapLength)
    {
        if (e == null || e.tf == null) return 0f;
        float frac = lapLength > 0f ? Mathf.Clamp01((e.progress - e.lap * lapLength) / lapLength) : 0f;
        return Mathf.Max(0f, RacingLaps(e) + frac);
    }

    int RacingLaps(RacePositionTracker.Entry e) =>
        _lapBaseline.TryGetValue(e.tf, out int baseLap) ? e.lap - baseLap : e.lap;

    void CheckFinishes(RacePositionTracker rt)
    {
        // Entries are already sorted by progress, so same-frame finishers record in track order.
        for (int i = 0; i < rt.Order.Count; i++)
        {
            var e = rt.Order[i];
            if (e == null || e.tf == null || _finishedBy.ContainsKey(e.tf)) continue;
            if (RacingLaps(e) < raceLaps) continue;

            var r = new Result
            {
                name = e.name,
                carNumber = e.carNumber,
                isPlayer = e.isPlayer,
                tf = e.tf,
                finished = true,
                raceTime = Time.time - _greenTime,
            };
            _finishedBy[e.tf] = r;
            _results.Add(r);
        }
    }

    void ClassifyRemaining(RacePositionTracker rt)
    {
        // With the player home, the table goes up while the rest of the field is still coming to the line
        // behind them, and those on the lead lap are finished as they cross it (CheckLateFinishes). Not when
        // the stragglers' clock ran out on the player: their own place is already in the career books.
        bool playerHome = false;
        foreach (var done in _results) if (done.isPlayer && done.finished) { playerHome = true; break; }

        for (int i = 0; i < rt.Order.Count; i++)   // running order = classification order
        {
            var e = rt.Order[i];
            if (e == null || e.tf == null || _finishedBy.ContainsKey(e.tf)) continue;
            var r = new Result
            {
                name = e.name,
                carNumber = e.carNumber,
                isPlayer = e.isPlayer,
                tf = e.tf,
                finished = false,
                raceTime = -1f,
                lapsDown = Mathf.Max(1, raceLaps - RacingLaps(e)),
            };
            if (playerHome && !e.isPlayer && RacingLaps(e) == raceLaps - 1 && !TookChequer(e.tf))
            {
                r.onLastLap = true;
                _onLastLap.Add(e.tf);
            }
            _finishedBy[e.tf] = r;
            _results.Add(r);
        }
    }

    // A lead-lap car crossing the line behind the results table is finished there and then, behind everybody
    // already home, with its time from the green. One that never arrives (parked, despawned) is left a lap
    // down once the stragglers' time is up.
    void CheckLateFinishes(RacePositionTracker rt)
    {
        if (_onLastLap.Count == 0) return;

        if (Time.time - _checkeredTime > stragglerTimeout)
        {
            foreach (var tf in _onLastLap)
                if (tf != null && _finishedBy.TryGetValue(tf, out var gone)) gone.onLastLap = false;
            _onLastLap.Clear();
            return;
        }

        for (int i = 0; i < rt.Order.Count; i++)
        {
            var e = rt.Order[i];
            if (e == null || e.tf == null || !_onLastLap.Contains(e.tf) || RacingLaps(e) < raceLaps) continue;
            _onLastLap.Remove(e.tf);
            if (!_finishedBy.TryGetValue(e.tf, out var r)) continue;

            r.finished = true;
            r.onLastLap = false;
            r.lapsDown = 0;
            r.raceTime = Time.time - _greenTime;

            // Finishers are kept together at the top in the order they crossed.
            _results.Remove(r);
            int at = 0;
            while (at < _results.Count && _results[at].finished) at++;
            _results.Insert(at, r);
        }
    }

    int _payout;          // prize money earned this race, shown on the results panel
    int _sponsorPayout;   // sponsorship money earned this race (placed decals + met clauses)
    List<SponsorDeal> _expiredSponsors;   // deals that ran out on this race

    // Career ledger + quest evaluation, once, on the final classification.
    void RecordCareerResult()
    {
        int playerPos = 0;
        for (int i = 0; i < _results.Count; i++) if (_results[i].isPlayer) { playerPos = i + 1; break; }

        // A single race is worth nothing to a career it is not part of: no purse, no sponsor money, no
        // stats, no quest progress and no drift in anybody's grudges. The classification above is the
        // whole result.
        if (!GameSession.CareerActive) return;

        if (playerPos > 0)
        {
            PlayerStatsLedger.Increment("races");
            if (playerPos == 1) PlayerStatsLedger.Increment("wins");
            if (playerPos <= 5) PlayerStatsLedger.Increment("top5s");
            if (playerPos <= 10) PlayerStatsLedger.Increment("top10s");
            // Prize money funds the travel-map economy (parts, tows).
            _payout = PlayerWallet.PayoutForPosition(playerPos);
            PlayerWallet.Add(_payout);

            // Sponsorship pays on top — but only for decals actually on the car, and only while the deal
            // still has races left on it. Clause bonuses land here too (finish inside the agreed position).
            //
            // What the weekend did off the track is worth real money here: a weekend of kept appearances
            // pays a premium and a weekend of no-shows is docked (WeekendLedger.SponsorPayoutMultiplier).
            _sponsorPayout = SponsorBook.PayoutForFinish(playerPos);
            _sponsorPayout = Mathf.RoundToInt(_sponsorPayout * Draftmaster.Weekend.WeekendLedger.SponsorPayoutMultiplier);

            // A contract-long target settles here too ("finish top 5 twice before this runs out"), and it
            // is paid flat: the weekend's appearance multiplier is a retainer's business, not a lump the
            // driver earned on the track. Settled BEFORE TickRace, while this race still belongs to the
            // deal that counted it.
            _sponsorPayout += SponsorBook.SettleTargets(playerPos);
            if (_sponsorPayout > 0) PlayerWallet.Add(_sponsorPayout);

            // The press ask about your last result, so the ledger keeps it.
            PlayerPrefs.SetInt("stat.lastfinish", playerPos);
            PlayerPrefs.Save();

            // The championship the player is entered in scores this result, alongside the two that were
            // simulated over the same three days. Only for a race the weekend actually routed here - a
            // one-off race started from track select is not a round of anybody's season.
            if (!string.IsNullOrEmpty(WeekendDirector.PendingRouteId)) RecordChampionshipResult(playerPos);

            // Credit the race booking on the weekend timetable. No result card - the classification screen
            // behind this is the result card.
            WeekendDirector.FinishRoutedSession(BuildRaceOutcome(playerPos), showCard: false);

            // Every live deal burns a race, placed or not: sitting on a contract you never painted on the
            // car wastes it, which is what makes the four panels worth arguing over.
            _expiredSponsors = SponsorBook.TickRace();
        }

        var classification = new List<(string name, bool isPlayer)>(_results.Count);
        foreach (var r in _results) classification.Add((r.name, r.isPlayer));
        QuestManager.OnRaceFinished(classification);

        // Time heals: every stored driver relationship drifts a little back toward neutral each race, so
        // feuds fade unless refreshed with new contact.
        DriverRelationships.RegenTowardNeutral(4f);
    }

    // Put the player's own drive into their championship table.
    //
    // The rest of that table's field is simulated (SeasonChampionships) rather than taken from the cars
    // that were actually on track: the AI here is a shuffled handful of database drivers who change from
    // round to round, and a season standing needs the same names every week to be worth reading. So the
    // player is cut into the simulated field at the position they finished, and everybody they beat drops
    // a place. The two championships they were not in scored their own rounds over the same three days.
    void RecordChampionshipResult(int playerPos)
    {
        string name = DriverRelationships.PlayerName;
        int carNumber = 0;
        foreach (var r in _results)
            if (r.isPlayer) { if (!string.IsNullOrEmpty(r.name)) name = r.name; carNumber = r.carNumber; break; }

        // Where they started, when qualifying was run. Pole is worth a point.
        int grid = 0;
        var order = RaceWeekend.GridOrder;
        if (order != null)
            for (int i = 0; i < order.Count; i++) if (order[i].isPlayer) { grid = i + 1; break; }

        Draftmaster.Weekend.SeasonChampionships.RecordPlayerRace(
            RaceWeekend.WeekendId, Draftmaster.Weekend.SeriesCatalog.PlayerSeries,
            name, playerPos, grid, carNumber);
    }

    // What the race itself was worth to the weekend's meters, on top of the purse the results screen shows.
    Draftmaster.Weekend.WeekendOutcome BuildRaceOutcome(int playerPos)
    {
        var o = Draftmaster.Weekend.WeekendOutcome.Nothing;
        int field = Mathf.Max(1, _results.Count);
        float rank01 = 1f - Mathf.Clamp01((playerPos - 1) / (float)Mathf.Max(1, field - 1));

        o.score = rank01;
        o.fanAppeal = playerPos == 1 ? 8f : playerPos <= 5 ? 4f : playerPos <= 10 ? 1.5f : 0f;
        o.sponsorMood = playerPos <= 10 ? 12f : playerPos <= 20 ? 2f : -4f;
        o.teamMorale = Mathf.Lerp(-8f, 14f, rank01);
        o.mediaStanding = playerPos == 1 ? 15f : playerPos <= 5 ? 6f : 0f;
        o.headline = playerPos == 1
            ? "Won the race. Everything else about the weekend is a footnote now."
            : $"Finished P{playerPos} of {field}.";
        return o;
    }

    // What the pause menu's end row should say during a race, or null once the classification is already up.
    // A race the weekend booked hands back to the timetable like any other session; a single race just ends.
    public static string PauseMenuExitLabel
    {
        get
        {
            var d = Instance;
            if (d == null || !d.isActiveAndEnabled || d._phase >= Phase.Results) return null;
            return string.IsNullOrEmpty(WeekendDirector.PendingRouteId) ? "End Race" : "End Session";
        }
    }

    // Ended from the pause menu: the flag falls where the field is, the same as the stragglers' clock running
    // out, and the results screen goes up with the running order as the classification. Cars still out take
    // the chequer next time by and cool down.
    public void EndRaceNow()
    {
        var rt = RacePositionTracker.Instance;
        if (rt == null || _phase >= Phase.Results) return;

        if (_phase == Phase.Waiting) _greenTime = Time.time;
        BaselineLaps(rt);
        SnapshotChequerLaps(rt);
        // Past the stragglers' window already, so nobody is held open for a late finish.
        _checkeredTime = Time.time - stragglerTimeout - 1f;
        _phase = Phase.Checkered;
        CheckFinishes(rt);
        ClassifyRemaining(rt);
        RecordCareerResult();
        _phase = Phase.Results;
    }

    public void NextWeekend()
    {
        if (DriveOrientationController.HoldSceneChangeForLandscape(NextWeekend)) return;

        WeekendDirector.NextWeekend();
        WeekendDirector.OpenAfterLoad();
        LoadingScreen.Load(SceneManager.GetActiveScene().name);
    }

    // END RACE: the race is put away. Every car still out on its cool-down lap or rolling down pit road is
    // parked in its box on the spot, the player's car with them, and the driver is stood beside it on the
    // garage side. The next objective is the road: walk to the motorhome and plan the drive on its satnav.
    void EndRace()
    {
        _phase = Phase.Done;

        var racePitIn = GetComponent<RaceEndPitIn>();
        if (racePitIn != null) racePitIn.enabled = false;

        var start = FindFirstObjectByType<PitLaneStart>();
        ParkFieldInBoxes(start);

        // A winner gets the empty circuit first: their car goes onto the start/finish line instead of the box,
        // and the race is put away when they choose to head back (WinnerVictoryLap). The road is called either way.
        if (start != null && !(PlayerWon && WinnerVictoryLap.Begin(gameObject, start))) start.EndRaceInBox();
        WeekendObjectiveHUD.CallTheRoad();
    }

    // Every car still out on its cool-down lap or rolling down pit road is parked in its box on the spot —
    // all but the player's, which is the caller's business.
    static void ParkFieldInBoxes(PitLaneStart start)
    {
        var playerCar = start != null && start.car != null ? start.car.transform : null;
        foreach (var pit in FindObjectsByType<PitStopController>(FindObjectsSortMode.None))
        {
            if (pit == null || pit.transform == playerCar) continue;
            var spline = pit.GetComponent<SplineDriver>();
            if (spline == null || !spline.isActiveAndEnabled) continue;   // the player's car, or not racing
            pit.ParkInBoxNow();
        }
    }

    // A one-off race (single race, Master Draft) has no END RACE to hand the winner the circuit, so its results
    // panel offers VICTORY LAP: the field is parked, the winner's car goes onto the start/finish line with the
    // controls live (donuts for the crowd, or out of the car for a walk on the track), and "Head back to the pits"
    // puts the car in its box and brings the results back up — still on Results, so Race Again and Quit to Title
    // are where they were, and the folded panel's Results button opens them at any time during the lap.
    void TakeVictoryLap()
    {
        if (_victoryLapTaken) return;
        _victoryLapTaken = true;   // one go; a refusal takes the button away too

        var start = FindFirstObjectByType<PitLaneStart>();
        if (start == null || !WinnerVictoryLap.Begin(gameObject, start, () => _panelHidden = false)) return;

        var racePitIn = GetComponent<RaceEndPitIn>();
        if (racePitIn != null) racePitIn.enabled = false;
        ParkFieldInBoxes(start);
        _panelHidden = true;
    }

    // The one-off race's VICTORY LAP row, for its winner, once. Moves ry past itself when drawn.
    bool VictoryLapOffered => GameSession.IsOneOffRace && PlayerWon && !_victoryLapTaken;

    void VictoryLapButton(float rx, ref float ry, float railW, float bh)
    {
        if (!VictoryLapOffered) return;
        if (PixelGUI.Button(new Rect(rx, ry, railW, bh), "Victory Lap")) TakeVictoryLap();
        ry += bh + PixelGUI.Px(4f);
    }

    // The single-race exits. Each waits for a phone turned upright for the swing camera to come back round
    // first: the results table already asks for landscape, but a tap inside the turn would beat it.
    void RaceAgain()
    {
        if (DriveOrientationController.HoldSceneChangeForLandscape(RaceAgain)) return;
        LoadingScreen.Load(SceneManager.GetActiveScene().name);
    }

    void QuitToTitle()
    {
        if (DriveOrientationController.HoldSceneChangeForLandscape(QuitToTitle)) return;
        RaceWeekend.SessionLive = false;
        if (Application.CanStreamedLevelBeLoaded("TitleScreen")) LoadingScreen.Load("TitleScreen");
        else LoadingScreen.Load(0);   // the title is the first scene in the build list
    }

    // ---- HUD ----

    void OnGUI()
    {
        if (_phase == Phase.Racing || _phase == Phase.Checkered)
        {
            if (drawLapCounter && !IronOvalRaceHUD.DrawsLapCount) DrawLapCounter();
            if (_phase == Phase.Racing) DrawRunInNote();
        }
        else if (_phase == Phase.Results)
        {
            // The pause menu has no depth of its own; under the table it would be a menu nobody can see.
            if (RacePauseMenu.IsPaused) return;
            GUI.depth = ResultsDepth;
            if (_panelHidden)
            {
                if (PixelGUI.Button(new Rect(Screen.width - PixelGUI.Px(96f), PixelGUI.Px(38f),
                                             PixelGUI.Px(88f), PixelGUI.MenuButtonH), "Results"))
                    _panelHidden = false;
            }
            else
            {
                DrawResults();
            }
        }
    }

    void DrawLapCounter()
    {
        if (!TryPlayerLapNumber(out int lap)) lap = 1;
        // Sits above LeaderboardUI, which would otherwise draw straight over it.
        var box = new Rect(PixelGUI.Px(8f), PixelGUI.Px(14f), PixelGUI.Px(80f), PixelGUI.Px(20f));
        PixelGUI.Panel(box);
        var style = PixelGUI.Data;
        var prevAlign = style.alignment;
        style.alignment = TextAnchor.MiddleCenter;
        GUI.Label(box, $"Lap {lap}/{raceLaps}", style);
        style.alignment = prevAlign;
    }

    // The results screen from the Iron Oval design file: a header band, the classification down the left
    // on its own plate, and a right column carrying what the race paid - purse, sponsors, bank - over a
    // fan-appeal meter and the button out. The player's row is the one gold band on the screen.
    void DrawResults()
    {
        // Best laps for the table, looked up by transform.
        var best = new Dictionary<Transform, float>();
        var lt = LapTimingManager.Instance;
        if (lt != null)
            for (int i = 0; i < lt.Rows.Count; i++)
                if (lt.Rows[i] != null && lt.Rows[i].tf != null) best[lt.Rows[i].tf] = lt.Rows[i].bestLap;

        float row = PixelGUI.Px(12f);
        // A phone held upright for the swing camera keeps the table upright too: 360 kit px across has no room
        // for the rail beside the classification, so the rail goes under it at the panel's full width.
        bool upright = Screen.height > Screen.width;
        float railW = PixelGUI.Px(150f);          // the design's right-hand column
        // As wide as the screen allows, less a margin, so the classification gets the room - capped so an
        // ultrawide doesn't stretch the columns into separate islands. The rail keeps its width; the list takes
        // the rest.
        float w = Mathf.Round(Mathf.Min(Screen.width - PixelGUI.Px(upright ? 8f : 24f), PixelGUI.Px(760f)));
        float bandH = PixelGUI.Px(18f);
        // Buttons on a phone carry the dialogue-sized face and grow to fit it; the rail they stack in can then
        // outgrow the classification, so the panel is made tall enough for whichever is longer.
        float bh = PixelGUI.MenuButtonH;
        // A one-off race's rail is its exits and nothing else: there is no Close, because once the race is over
        // the only reason to be back behind the wheel is a winner's Victory Lap, which folds the table itself.
        // Master Draft is its coin line over Back to Master Draft; a single race is Race Again over Quit to Title.
        float oneOffRows = (VictoryLapOffered ? 1f : 0f) + (GameSession.IsMasterDraft ? 1f : 2f);
        float railH = PixelGUI.Px(20f) + (GameSession.CareerActive
            ? PixelGUI.Px(94f) + (bh + PixelGUI.Px(4f))
            : oneOffRows * (bh + PixelGUI.Px(4f)) + (GameSession.IsMasterDraft ? PixelGUI.Px(18f) : 0f));
        float h;
        if (upright)
        {
            // Band, list, rail stacked. A full field that will not fit the screen gives way in the row pitch,
            // never below the data face's own cell.
            float chrome = bandH + PixelGUI.Px(56f) + railH;   // insets 12+12, band gap 6, list head 20, rail gap 6
            float fit = Screen.height - PixelGUI.Px(16f) - chrome;
            if (_results.Count > 0 && _results.Count * row > fit)
                row = Mathf.Max(PixelGUI.Px(9f), Mathf.Floor(fit / _results.Count));
            h = chrome + _results.Count * row;
        }
        else
        {
            h = bandH + PixelGUI.Px(30f) + Mathf.Max(_results.Count * row, PixelGUI.Px(174f),
                                                    PixelGUI.Handheld ? railH : 0f);
        }
        float x = Mathf.Round((Screen.width - w) * 0.5f);
        float y = Mathf.Max(PixelGUI.Px(upright ? 8f : 12f), Mathf.Round((Screen.height - h) * 0.35f));

        PixelGUI.Scrim(0.7f);
        PixelGUI.Panel(new Rect(x, y, w, h), focused: true);
        var c = PixelGUI.PanelContent(new Rect(x, y, w, h), 8f);

        // --- header band ---------------------------------------------------------------------------
        PixelGUI.Fill(new Rect(c.x, c.y, c.width, bandH), PixelGUI.PlateLight);
        GUI.Label(new Rect(c.x + PixelGUI.Px(4f), c.y + PixelGUI.Px(4f), c.width, PixelGUI.Px(12f)),
                  "Race Results", PixelGUI.Heading);
        var meta = PixelGUI.DataDim;
        var metaAlign = meta.alignment;
        meta.alignment = TextAnchor.MiddleRight;
        // A single race is not a round of anything, so it is named by the track alone.
        GUI.Label(new Rect(c.x, c.y, c.width - PixelGUI.Px(4f), bandH),
                  GameSession.CareerActive
                      ? TrackSelection.CurrentDisplayName + "  Round " + (RaceWeekend.WeekendId + 1)
                      : TrackSelection.CurrentDisplayName, meta);
        meta.alignment = metaAlign;

        float top = c.y + bandH + PixelGUI.Px(6f);
        if (upright) railW = c.width;
        float listW = upright ? c.width : c.width - railW - PixelGUI.Px(6f);

        // --- classification ------------------------------------------------------------------------
        float listH = upright ? PixelGUI.Px(20f) + _results.Count * row
                              : h - (top - y) - PixelGUI.Px(10f);
        PixelGUI.Fill(new Rect(c.x, top, listW, listH), PixelGUI.Plate);

        float cx = c.x + PixelGUI.Px(4f), cy = top + PixelGUI.Px(3f);
        var rowStyle = PixelGUI.Data;

        // Columns placed by measure rather than padded into one string: the header is the proportional display
        // face and the rows the monospace data face, so padding never lined the two up. POS and # sit on the
        // left, RESULT and BEST are pinned to the right edge, and DRIVER takes whatever the panel's width leaves.
        float charW = Mathf.Max(1f, rowStyle.CalcSize(PixelGUI.TempContent("0")).x);
        float innerW = listW - PixelGUI.Px(8f);
        float posX = cx, numX = posX + 5f * charW, nameX = numX + 5f * charW;
        float bestX = cx + innerW - 10f * charW, resultX = bestX - 12f * charW;
        // Too narrow for a readable name with the best lap beside it (an upright phone): the best lap goes.
        bool showBest = resultX - nameX >= 12f * charW;
        if (!showBest) { bestX = cx + innerW; resultX = bestX - 10f * charW; }
        // What each car scored at the stage ends, in a race that had any and a table with room for it.
        float stageX = resultX - 7f * charW;
        bool showStage = _stagesDone > 0 && stageX - nameX >= 12f * charW;
        float nameW = (showStage ? stageX : resultX) - nameX;
        int nameChars = Mathf.Max(8, Mathf.FloorToInt(nameW / charW) - 1);

        var head = PixelGUI.HeadingSmall;
        float headH = PixelGUI.Px(10f);
        GUI.Label(new Rect(posX, cy, numX - posX, headH), "Pos", head);
        GUI.Label(new Rect(numX, cy, nameX - numX, headH), "#", head);
        GUI.Label(new Rect(nameX, cy, nameW, headH), "Driver", head);
        if (showStage) GUI.Label(new Rect(stageX, cy, resultX - stageX, headH), "Stage", head);
        GUI.Label(new Rect(resultX, cy, bestX - resultX, headH), "Result", head);
        if (showBest) GUI.Label(new Rect(bestX, cy, cx + innerW - bestX, headH), "Best", head);
        cy += PixelGUI.Px(11f);
        PixelGUI.Rule(cx, cy, listW - PixelGUI.Px(8f));
        cy += PixelGUI.Px(3f);

        float winnerTime = _results.Count > 0 && _results[0].finished ? _results[0].raceTime : -1f;
        var prevRow = rowStyle.normal.textColor;
        for (int i = 0; i < _results.Count; i++)
        {
            var r = _results[i];
            var rowRect = new Rect(cx - PixelGUI.Px(2f), cy, listW - PixelGUI.Px(6f), row);
            if (r.isPlayer)
                PixelGUI.Fill(rowRect, new Color(PixelGUI.Gold.r, PixelGUI.Gold.g, PixelGUI.Gold.b, 0.25f));
            rowStyle.normal.textColor = r.isPlayer ? PixelGUI.Gold : PixelGUI.Text;

            string name = string.IsNullOrEmpty(r.name) ? "?" : (r.name.Length > nameChars ? r.name.Substring(0, nameChars) : r.name);
            string result;
            if (r.onLastLap) result = "Last Lap";
            else if (!r.finished) result = "+" + r.lapsDown + "L";
            else if (i == 0) result = "WINNER";
            else if (winnerTime > 0f) result = "+" + (r.raceTime - winnerTime).ToString("0.000");
            else result = LapTimingManager.Format(r.raceTime);

            string bestStr = (r.tf != null && best.TryGetValue(r.tf, out float b)) ? LapTimingManager.Format(b) : "--:--.---";
            GUI.Label(new Rect(posX, cy, numX - posX, row), "P" + (i + 1), rowStyle);
            GUI.Label(new Rect(numX, cy, nameX - numX, row), "#" + r.carNumber, rowStyle);
            GUI.Label(new Rect(nameX, cy, nameW, row), name, rowStyle);
            int stagePoints = showStage ? StagePointsOf(r.tf) : 0;
            if (stagePoints > 0) GUI.Label(new Rect(stageX, cy, resultX - stageX, row), "+" + stagePoints, rowStyle);
            GUI.Label(new Rect(resultX, cy, bestX - resultX, row), result, rowStyle);
            if (showBest) GUI.Label(new Rect(bestX, cy, cx + innerW - bestX + PixelGUI.Px(4f), row), bestStr, rowStyle);
            cy += row;
        }
        rowStyle.normal.textColor = prevRow;

        // --- right column (under the list, upright) -------------------------------------------------
        float rx = upright ? c.x : c.x + listW + PixelGUI.Px(6f);
        float ry = upright ? top + listH + PixelGUI.Px(6f) : top;

        int playerPos = 0;
        for (int i = 0; i < _results.Count; i++) if (_results[i].isPlayer) { playerPos = i + 1; break; }

        // The one shouted line, blinking like the sheet's LEVEL UP plate - but only when it's earned.
        if (playerPos == 1)
        {
            bool lit = ((int)(Time.unscaledTime / 0.55f) & 1) == 0;
            var winRect = new Rect(rx, ry, railW, PixelGUI.Px(16f));
            PixelGUI.Fill(winRect, lit ? PixelGUI.Gold : PixelGUI.PlateLight);
            var win = PixelGUI.HeadingSmall;
            var winPrev = win.normal.textColor;
            var winAlign = win.alignment;
            win.normal.textColor = lit ? PixelGUI.Ink : PixelGUI.Gold;
            win.alignment = TextAnchor.MiddleCenter;
            GUI.Label(winRect, "Race Winner", win);
            win.normal.textColor = winPrev;
            win.alignment = winAlign;
            ry += PixelGUI.Px(20f);
        }
        else if (playerPos > 0)
        {
            var pos = PixelGUI.Data;
            var posPrev = pos.normal.textColor;
            pos.normal.textColor = PixelGUI.Confirm;
            GUI.Label(new Rect(rx, ry, railW, PixelGUI.Px(14f)), "You finished P" + playerPos, pos);
            pos.normal.textColor = posPrev;
            ry += PixelGUI.Px(18f);
        }

        // A Master Draft race pays coins into the card collection and leads back to the Master Draft menu.
        if (GameSession.IsMasterDraft)
        {
            var coins = PixelGUI.Data;
            var coinsPrev = coins.normal.textColor;
            coins.normal.textColor = PixelGUI.Gold;
            GUI.Label(new Rect(rx, ry, railW, PixelGUI.Px(14f)), MasterDraftRaceHost.ResultLine, coins);
            coins.normal.textColor = coinsPrev;
            ry += PixelGUI.Px(18f);
            VictoryLapButton(rx, ref ry, railW, bh);
            if (PixelGUI.Button(new Rect(rx, ry, railW, bh), "Back to Master Draft"))
                MasterDraftRaceHost.ReturnToMenu();
            return;
        }

        // A single race pays nothing and leads nowhere, so the rewards column and the weekend buttons come
        // off and the panel ends with the two things that still mean something: run it again, or leave.
        if (!GameSession.CareerActive)
        {
            float sbh = bh;
            VictoryLapButton(rx, ref ry, railW, sbh);
            if (PixelGUI.Button(new Rect(rx, ry, railW, sbh), "Race Again"))
                RaceAgain();
            ry += sbh + PixelGUI.Px(4f);
            if (PixelGUI.Tab(new Rect(rx, ry, railW, sbh), "Quit to Title", false))
                QuitToTitle();
            return;
        }

        PixelGUI.Fill(new Rect(rx, ry, railW, PixelGUI.Px(76f)), PixelGUI.Plate);
        float ix = rx + PixelGUI.Px(5f), iy = ry + PixelGUI.Px(4f), iw = railW - PixelGUI.Px(10f);

        GUI.Label(new Rect(ix, iy, iw, PixelGUI.Px(10f)), "This Race", PixelGUI.HeadingSmall);
        iy += PixelGUI.Px(12f);
        iy += RewardRow(ix, iy, iw, "Purse", _payout > 0 ? "+" + PlayerWallet.Format(_payout) : "-",
                        _payout > 0 ? PixelGUI.Gold : PixelGUI.TextDisabled);
        iy += RewardRow(ix, iy, iw, "Sponsors", _sponsorPayout > 0 ? "+" + PlayerWallet.Format(_sponsorPayout) : "-",
                        _sponsorPayout > 0 ? PixelGUI.Confirm : PixelGUI.TextDisabled);
        iy += RewardRow(ix, iy, iw, "Bank", PlayerWallet.CashText, PixelGUI.Text);

        // Fan appeal stands in for the sheet's EXP bar: the progress meter this game actually keeps.
        float appeal = Draftmaster.Fans.FanAppeal.Value;
        GUI.Label(new Rect(ix, iy + PixelGUI.Px(2f), iw, PixelGUI.Px(10f)), "Fan Appeal", PixelGUI.HeadingSmall);
        var appealStyle = PixelGUI.DataDim;
        var appealAlign = appealStyle.alignment;
        appealStyle.alignment = TextAnchor.MiddleRight;
        GUI.Label(new Rect(ix, iy + PixelGUI.Px(2f), iw, PixelGUI.Px(10f)),
                  Mathf.RoundToInt(appeal) + "/100", appealStyle);
        appealStyle.alignment = appealAlign;
        PixelGUI.Bar(new Rect(ix, iy + PixelGUI.Px(13f), iw, PixelGUI.Px(5f)), appeal / 100f, PixelGUI.Confirm);
        ry += PixelGUI.Px(80f);

        // Deals that ran out get their own line - losing one matters as much as the money.
        if (_expiredSponsors != null && _expiredSponsors.Count > 0)
        {
            var names = new List<string>(_expiredSponsors.Count);
            foreach (var d in _expiredSponsors) names.Add(d.sponsorName);
            var gone = PixelGUI.DataDim;
            var gonePrev = gone.normal.textColor;
            gone.normal.textColor = PixelGUI.Danger;
            GUI.Label(new Rect(rx, ry, railW, PixelGUI.Px(12f)),
                      "Deal ended: " + string.Join(", ", names), gone);
            gone.normal.textColor = gonePrev;
            ry += PixelGUI.Px(14f);
        }

        // The one way out: back on foot in the paddock, with the road trip (the RV's satnav) as what's next.
        if (PixelGUI.Button(new Rect(rx, ry, railW, bh), "End Race")) EndRace();
    }

    // One "label ... value" line in the rewards column.
    static float RewardRow(float x, float y, float w, string label, string value, Color valueColour)
    {
        float h = PixelGUI.Px(12f);
        GUI.Label(new Rect(x, y, w, h), label, PixelGUI.DataDim);

        var style = PixelGUI.Data;
        var prev = style.normal.textColor;
        var align = style.alignment;
        style.normal.textColor = valueColour;
        style.alignment = TextAnchor.MiddleRight;
        GUI.Label(new Rect(x, y, w, h), value, style);
        style.normal.textColor = prev;
        style.alignment = align;

        PixelGUI.Rule(x, y + h - PixelGUI.Px(1f), w, PixelGUI.PlateLight);
        return h + PixelGUI.Px(2f);
    }
}
