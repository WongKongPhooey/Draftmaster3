using System.Collections.Generic;
using UnityEngine;

// Practice/qualifying session director. Active when RaceWeekend.IsPracticeLike: the track goes green
// immediately (no formation lap or safety car — FormationDirector disables itself), the AI field
// waits parked in their pit boxes, and this component cycles a handful of them out for lap stints
// so the track never holds more than maxOnTrack cars. Also owns lap timing (LapTimingManager). A session
// ends in the scene it was driven in and hands back to the weekend timetable: the pause menu's END SESSION
// row, or the clock running out. Qualifying captures the best-lap order as the race grid
// (RaceWeekend.SessionGrid) as it ends. There used to be a standalone flow here (Practice → QUALIFYING →
// START RACE, each reloading the scene); a session that took it while the sheet still had qualifying live
// just reloaded into qualifying again, so it is gone. Nothing is drawn over the windscreen but the clock.
// A SINGLE RACE with practice or qualifying has no timetable to hand back to: there the next session loads
// (SingleRaceWeekend).
//
// Both sessions run on a clock. When it runs out the field runs its last lap and comes in, and the player's
// car is brought home by SessionEndPitIn: finish the lap and the AI drives it into the box, or pit yourself.
// The session ends as the driver climbs out in the box.
public class PracticeDirector : MonoBehaviour
{
    public static PracticeDirector Instance { get; private set; }

    [Header("Session clock")]
    [Tooltip("Length (s) of a practice session. When it runs out a driver on track finishes their lap and is brought into their box (SessionEndPitIn); the session ends as they climb out.")]
    public float practiceSeconds = Draftmaster.Sim.RaceFormatRules.PracticeMinutes * 60f;
    [Tooltip("Length (s) of the qualifying session. The lap a driver is on when it runs out still counts; the grid is captured as the session ends — when the driver climbs out in their box, or END SESSION is chosen in the pause menu.")]
    public float qualifyingSeconds = Draftmaster.Sim.RaceFormatRules.QualifyingMinutes * 60f;

    [Header("Track activity")]
    [Tooltip("Normal number of AI cars on track (out of their boxes) at once. Raised automatically, up to maxOnTrackCeiling, when the field is too big to all get a run in the session at this rate.")]
    public int maxOnTrack = 8;
    [Tooltip("Hard ceiling on AI cars on track at once, however big the field or short the session.")]
    public int maxOnTrackCeiling = 24;
    [Tooltip("Laps per practice stint, picked per run (x = min, y = max inclusive). The first is the out-lap.")]
    public Vector2Int stintLaps = new Vector2Int(2, 4);
    [Tooltip("Laps per qualifying run (x = min, y = max inclusive): the out-lap plus one or two flying laps.")]
    public Vector2Int qualifyingStintLaps = new Vector2Int(2, 3);
    [Tooltip("Average speed (m/s) assumed when sizing how long a run takes, for the on-track cap. Deliberately low: better a few cars too many than half the field without a lap.")]
    public float runSizingSpeedMps = 45f;
    [Tooltip("Seconds a run spends leaving and returning to the box, on top of its laps, for the on-track cap.")]
    public float runPitOverheadSeconds = 45f;
    [Tooltip("Seconds a car rests in its box between stints (x = min, y = max).")]
    public Vector2 restSeconds = new Vector2(10f, 45f);
    [Tooltip("Seconds after load before the first cars head out (x = min, y = max, staggered per car).")]
    public Vector2 initialDelaySeconds = new Vector2(4f, 25f);

    readonly List<PracticeAIStint> _stints = new();
    readonly HashSet<Transform> _timed = new();
    float _tick;
    int _cap = -1;
    bool _isQualifying;
    float _sessionEndTime;
    bool _sessionOver;
    bool _ended;
    SessionEndPitIn _wrapUp;

    public static PracticeDirector Ensure()
    {
        if (Instance == null)
        {
            var go = new GameObject("PracticeDirector");
            Instance = go.AddComponent<PracticeDirector>();
        }
        return Instance;
    }

    void Awake()
    {
        if (!RaceWeekend.IsPracticeLike)
        {
            enabled = false;
            return;
        }
        Instance = this;
        _isQualifying = RaceWeekend.IsQualifying;
        // Practice-like sessions run under a green track: player unrestricted, AI brains live (their
        // stint controllers keep them parked until released).
        RaceStart.ResetToDefault();
    }

    void OnDestroy() { if (Instance == this) Instance = null; }

    void Start()
    {
        LapTimingManager.Ensure();
        _sessionEndTime = Time.time + (_isQualifying ? qualifyingSeconds : practiceSeconds);
    }

    // ---- The session clock ----

    // True while the session clock is running: practice or qualifying, before its time is up.
    public static bool TimedSessionRunning =>
        Instance != null && Instance.enabled && !Instance._sessionOver && Instance._sessionEndTime > Time.time;

    // The clock has run out. The session is not over until the player's car is back in its box and they are
    // out of it (SessionEndPitIn); until then this is the chequered flag, and stopping in the box gets the
    // driver out of the car without being asked (PitLaneStart).
    public static bool SessionOver => Instance != null && Instance.enabled && Instance._sessionOver;

    // The AI has the player's car and is driving it home: the broadcast toggle must not hand it back mid in-lap.
    public static bool BringingPlayerIn => SessionOver && Instance._wrapUp != null && Instance._wrapUp.AIDriving;

    // Take time off the session clock: the fast travel is free on the weekend's clock but not on this one,
    // which the player is racing against. Returns the seconds actually taken (never more than were left).
    public static float SpendSessionTime(float seconds)
    {
        if (!TimedSessionRunning || seconds <= 0f) return 0f;
        float taken = Mathf.Min(seconds, Instance._sessionEndTime - Time.time);
        Instance._sessionEndTime -= taken;
        return taken;
    }

    // GridSpawner registers each practice AI here after spawning it.
    public void Register(PracticeAIStint stint)
    {
        if (stint == null || _stints.Contains(stint)) return;
        stint.Bind(this);
        stint.nextReleaseTime = Time.time + Random.Range(initialDelaySeconds.x, initialDelaySeconds.y);
        _stints.Add(stint);
    }

    // A car finished its stint and is pinned back in its box — schedule its next run.
    public void OnStintParked(PracticeAIStint stint)
    {
        if (stint != null) stint.nextReleaseTime = Time.time + Random.Range(restSeconds.x, restSeconds.y);
    }

    void Update()
    {
        if (!_sessionOver && !_ended && Time.time >= _sessionEndTime) FlagSession();

        _tick -= Time.deltaTime;
        if (_tick > 0f) return;
        _tick = 1f;
        // Nobody new goes out under the chequered flag, or once the session has been ended early.
        if (_sessionOver || _ended) return;

        int onTrack = 0;
        for (int i = _stints.Count - 1; i >= 0; i--)
        {
            if (_stints[i] == null) { _stints.RemoveAt(i); continue; }
            if (!_stints[i].IsParked) onTrack++;
        }
        int cap = OnTrackCap();
        if (onTrack >= cap) return;

        // Neediest first — no time on the board, then fewest runs, then longest waiting — not list order,
        // which kept sending the same front half of the field out while the back half sat in the pits.
        CollectTimedCars();
        float now = Time.time;
        var order = Draftmaster.Sim.PracticeRotation.ReleaseOrder(_stints,
            s => s.IsParked && now >= s.nextReleaseTime,
            s => _timed.Contains(s.transform),
            s => s.RunsStarted,
            s => s.nextReleaseTime);
        var laps = _isQualifying ? qualifyingStintLaps : stintLaps;
        for (int k = 0; k < order.Count && onTrack < cap; k++)
        {
            _stints[order[k]].Release(Random.Range(laps.x, laps.y + 1));
            onTrack++;
        }
    }

    // How many AI cars the track holds at once: maxOnTrack, raised when the field could not all get a run in
    // this session at that rate. Sized once, from the first car that knows its lap length.
    int OnTrackCap()
    {
        if (_cap > 0) return _cap;
        float lap = 0f;
        for (int i = 0; i < _stints.Count && lap <= 0f; i++) lap = _stints[i].LapMetres;
        if (lap <= 0f) return maxOnTrack;
        var laps = _isQualifying ? qualifyingStintLaps : stintLaps;
        float rest = 0.5f * (restSeconds.x + restSeconds.y);
        float run = Draftmaster.Sim.PracticeRotation.RunSeconds(lap, Mathf.Max(laps.x, laps.y), runSizingSpeedMps,
                                                               runPitOverheadSeconds) + rest;
        _cap = Draftmaster.Sim.PracticeRotation.OnTrackCap(_stints.Count,
            _isQualifying ? qualifyingSeconds : practiceSeconds, run, maxOnTrack, Mathf.Max(maxOnTrack, maxOnTrackCeiling));
        return _cap;
    }

    // Cars with a valid lap on the timing screen.
    void CollectTimedCars()
    {
        _timed.Clear();
        var lt = LapTimingManager.Instance;
        if (lt == null) return;
        for (int i = 0; i < lt.Rows.Count; i++)
        {
            var r = lt.Rows[i];
            if (r != null && r.tf != null && r.bestLap > 0f) _timed.Add(r.tf);
        }
    }

    // The clock has run out. Every car on track runs the lap it is on and comes in; the player's car is
    // brought home by SessionEndPitIn, which ends the session once the driver is out of it.
    void FlagSession()
    {
        _sessionOver = true;
        for (int i = 0; i < _stints.Count; i++)
            if (_stints[i] != null) _stints[i].EndAfterThisLap();
        _wrapUp = SessionEndPitIn.Begin(this);
    }

    // ---- Advancing the session ----

    // End the session (the name is historical: it used to advance practice → qualifying → race by reloading
    // the scene). Qualifying publishes its grid; the session reports back to the weekend timetable and the
    // player's car is put away in its box. Nothing reloads.
    public void StartRace()
    {
        // A co-op guest's session is the host's to end (SessionEndPitIn skips the guest for the same reason);
        // the host's ending reaches the guest through CareerMirror.
        if (Coop.IsGuest) return;
        // Once only: the clock's wrap-up and the pause menu can both end the session.
        if (_ended) return;
        _ended = true;
        if (_wrapUp != null) _wrapUp.MarkClosed();

        // Ended before the clock ran out (END SESSION): the field finishes the lap it is on and parks, the
        // same as under the flag, rather than carrying on its runs round a session that no longer exists.
        if (!_sessionOver)
            for (int i = 0; i < _stints.Count; i++)
                if (_stints[i] != null) _stints[i].EndAfterThisLap();

        // Qualifying always publishes its grid, however the session was reached.
        if (_isQualifying) CaptureGrid();

        // A single race has no weekend sheet: straight on to qualifying, or to the race.
        if (GameSession.IsSingleRace)
        {
            SingleRaceWeekend.LoadNextSession();
            return;
        }

        // The weekend schedule sent us out here, so the session reports back to it and the player picks what
        // to do with the rest of the day off the timetable.
        if (WeekendRouted)
            WeekendDirector.FinishRoutedSession(BuildSessionOutcome());
        // A career session with no booking behind it: the save kept the track live but lost the route that put
        // the player out. It still ends where it was driven and credits the booking if it is this kind of
        // session.
        else
            WeekendDirector.FinishUnroutedSession(
                _isQualifying ? RaceWeekend.Session.Qualifying : RaceWeekend.Session.Practice, BuildSessionOutcome());
        PutPlayerCarAway();
    }

    // A routed session ends in the scene it was driven in, so nothing reloads the car off the player: ended
    // from the pause menu while they are still out on track (or while the AI is bringing them in under the
    // flag), the car is put away in its box and the driver stood beside it, the way END RACE puts a race away
    // (PitLaneStart.EndRaceInBox). A driver already out of the car — the clock's wrap-up got them out in the
    // box — is left where they are.
    void PutPlayerCarAway()
    {
        var start = FindFirstObjectByType<PitLaneStart>();
        if (start == null || !start.BoxKnown) return;

        bool aiBringingIn = _wrapUp != null && _wrapUp.AIDriving;
        if (!start.IsDriving && !aiBringingIn) return;

        if (_wrapUp != null) _wrapUp.Abandon();
        start.EndRaceInBox();
    }

    // True when this session is a booking off the weekend timetable rather than the standalone flow.
    public static bool WeekendRouted => !string.IsNullOrEmpty(WeekendDirector.PendingRouteId);

    // What the pause menu's END SESSION row should say, or null when there is nothing to end: off a
    // practice-like session, once it has ended, or on a co-op guest (the host ends the session for both).
    // Practice and qualifying both read End Session. Qualifying used to offer START RACE here, which flipped
    // the session to the race and reloaded the scene. In a career the weekend sheet still had qualifying
    // live, so the reload restarted qualifying instead of starting the race.
    public static string PauseMenuExitLabel
    {
        get
        {
            if (Instance == null || !Instance.enabled || Instance._ended || Coop.IsGuest) return null;
            // A single race goes straight on to its next session, so the row says which.
            if (GameSession.IsSingleRace) return Instance._isQualifying ? "Go to Race" : "Go to Qualifying";
            return "End Session";
        }
    }

    // What the session was worth to the weekend. Practice pays in setup knowledge - laps are data, and a
    // driver who ran the whole session gives the engineers something to work with. Qualifying pays in where
    // you start, which is the only thing qualifying has ever paid in.
    Draftmaster.Weekend.WeekendOutcome BuildSessionOutcome()
    {
        var o = Draftmaster.Weekend.WeekendOutcome.Nothing;
        var lt = LapTimingManager.Instance;

        LapTimingManager.CarTimes player = null;
        if (lt != null)
            for (int i = 0; i < lt.Rows.Count; i++)
                if (lt.Rows[i] != null && lt.Rows[i].isPlayer) { player = lt.Rows[i]; break; }

        int laps = player != null ? player.lapsCompleted : 0;

        if (!_isQualifying)
        {
            // Laps buy setup knowledge; laps and where the best one left you on the timesheet together set
            // the crew's mood. The rules live in PracticeVerdict.
            int practicePos = 0, practiceField = 0;
            if (lt != null && player != null && player.bestLap > 0f)
            {
                var order = new List<LapTimingManager.CarTimes>();
                lt.RankByBest(order);
                practiceField = order.Count;
                practicePos = order.IndexOf(player) + 1;
            }
            return Draftmaster.Weekend.PracticeVerdict.Evaluate(laps, practicePos, practiceField);
        }

        // Qualifying: find where the captured grid put the player.
        int pos = 0;
        var grid = RaceWeekend.GridOrder;
        if (grid != null)
            for (int i = 0; i < grid.Count; i++)
                if (grid[i] != null && grid[i].isPlayer) { pos = i + 1; break; }

        o.statKey = "qualifyingsessions";
        o.statCount = 1;

        if (pos <= 0 || laps == 0)
        {
            o.score = 0f;
            o.teamMorale = -8f;
            o.headline = "No time set. You will start this race from the back of it.";
            return o;
        }

        int field = grid != null ? Mathf.Max(1, grid.Count) : 1;
        float rank01 = 1f - Mathf.Clamp01((pos - 1) / (float)Mathf.Max(1, field - 1));
        o.score = rank01;
        o.teamMorale = Mathf.Lerp(-4f, 10f, rank01);
        o.mediaStanding = pos == 1 ? 10f : pos <= 5 ? 5f : 0f;
        o.fanAppeal = pos == 1 ? 3f : pos <= 5 ? 1.2f : 0f;
        o.sponsorMood = pos <= 10 ? 5f : 0f;
        o.headline = pos == 1
            ? "POLE. The car was under you and you used all of it."
            : $"Qualified P{pos} of {field}.";
        return o;
    }

    // Rank the field by best qualifying lap (no-time cars go to the back, ordered by laps run; a player
    // with no time behind all of them) and publish it as the race grid. Identity comes from the timing
    // rows (name/number/isPlayer).
    void CaptureGrid()
    {
        var lt = LapTimingManager.Instance;
        if (lt == null || lt.Rows.Count == 0) { RaceWeekend.SessionGrid = null; return; }

        var rows = new List<LapTimingManager.CarTimes>();
        lt.RankByBest(rows);
        var ranked = Draftmaster.Sim.StartingGrid.OrderForGrid(rows, c => c.bestLap, c => c.lapsCompleted,
                                                               c => c.isPlayer);

        var grid = new List<RaceWeekend.GridEntry>(ranked.Count);
        for (int i = 0; i < ranked.Count; i++)
        {
            grid.Add(new RaceWeekend.GridEntry
            {
                driverName = ranked[i].name,
                carNumber = ranked[i].carNumber,
                isPlayer = ranked[i].isPlayer,
                bestLap = ranked[i].bestLap,
            });
        }
        RaceWeekend.SessionGrid = grid;
    }

    void OnGUI()
    {
        if (_ended) return;

        float remaining = _sessionEndTime - Time.time;
        string text = !_sessionOver
            ? $"{(_isQualifying ? "QUALIFYING" : "PRACTICE")}  {Mathf.FloorToInt(Mathf.Max(0f, remaining) / 60f)}:{Mathf.FloorToInt(Mathf.Max(0f, remaining) % 60f):00}"
            : _wrapUp != null && _wrapUp.AIDriving ? "CHEQUERED FLAG · BRINGING YOU IN"
            : _wrapUp != null && _wrapUp.OnPitRoad ? "CHEQUERED FLAG · STOP IN YOUR BOX"
            : "Chequered flag · finish the lap or pit";

        // Up in the corner itself now. It used to be pushed down to clear the red session button that sat
        // above it, and that button is gone.
        float w = PixelGUI.Px(210f), h = PixelGUI.Px(20f);
        var box = new Rect(Screen.width - w - PixelGUI.Px(8f), PixelGUI.Px(8f), w, h);
        // A phone turned upright for the swing camera: the corner is under the pause and TV buttons and
        // the running order, so the clock sits centred on top of the timing strip (or the pedals) instead.
        if (DriveOrientationController.Portrait)
        {
            float bottom = LapTimingManager.StripTop ?? (Screen.height - TouchDriveControls.ControlsTopFromBottom);
            box = new Rect(Mathf.Round((Screen.width - w) * 0.5f), bottom - h - PixelGUI.Px(4f), w, h);
        }
        // A phone held landscape with the touch controls up: the track map holds the top-right corner, so the
        // clock sits right under it, sharing its right edge.
        else if (TrackMiniMap.TopRightRect is Rect map)
        {
            box = new Rect(map.xMax - w, map.yMax + PixelGUI.Px(4f), w, h);
        }
        // A desktop: the tyre/draft/fuel/temp plate has the corner itself, so the clock stands just left of it, level
        // with its top.
        else if (!PixelGUI.Handheld && IronOvalRaceHUD.MetersOnScreen is Rect meters)
        {
            box = new Rect(meters.x - PixelGUI.Px(4f) - w, meters.y, w, h);
        }
        PixelGUI.Panel(box);

        // Counting down is the accent; done and waiting on the player is the gain colour.
        var style = PixelGUI.Data;
        var prevAlign = style.alignment;
        var prevColour = style.normal.textColor;
        style.alignment = TextAnchor.MiddleCenter;
        style.normal.textColor = !_sessionOver ? PixelGUI.Gold : PixelGUI.Confirm;
        GUI.Label(box, text, style);
        style.alignment = prevAlign;
        style.normal.textColor = prevColour;
    }
}
