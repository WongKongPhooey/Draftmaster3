using Draftmaster.Weekend;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using Draftmaster.Controls;

// Runs the race weekend: owns the timetable, opens the schedule screen, starts whichever activity the
// player picks, and settles what it earned them.
//
// Self-installing and scene-independent. The weekend deliberately crosses scene loads - picking your own
// practice session hands off to the race scene, which reloads again for qualifying and again for the race -
// so the director lives on a DontDestroyOnLoad object and everything it needs to remember is in
// WeekendLedger (PlayerPrefs), not in a field here.
//
// The split with the core assembly (Draftmaster.Weekend) is deliberate: the timetable, the ledger and the
// simulated results are pure and testable, and this file is the only thing that knows about scenes,
// PlayerWallet, PlayerStatsLedger and the race flow.
public class WeekendDirector : MonoBehaviour
{
    public static WeekendDirector Instance { get; private set; }

    // Opens the schedule from anywhere. F10 is the first free function key - F1-F9 are all taken by the
    // race panels (see Docs/Editor-Handbook.md), P is the phone, Esc is the pause menu, V is drive/broadcast.
    public const Key OpenKey = Key.F10;

    // ------------------------------------------------------------------ routing across scene loads

    // The activity the player is currently out doing on track. Set before the race scene loads and read when
    // the session ends, so the ledger can credit the right booking. PlayerPrefs because the scene reload
    // between practice, qualifying and the race would eat a static.
    const string RouteKey = "weekend.route";

    public static string PendingRouteId
    {
        get => PlayerPrefs.GetString(RouteKey, "");
        set { PlayerPrefs.SetString(RouteKey, value ?? ""); PlayerPrefs.Save(); }
    }

    public static void ClearRoute() => PendingRouteId = "";

    // ------------------------------------------------------------------ the timetable

    static WeekendTimetable _timetable;
    static int _builtForWeekend = -1;
    static RacingSeries _builtForSeries;

    // The sheet for the weekend currently in progress. Rebuilt whenever the weekend id or the player's
    // championship changes; identical every time for the same pair, so this is cheap to call.
    public static WeekendTimetable Timetable
    {
        get
        {
            // Before anything is built on it: a career that has never chosen a championship is entered in
            // the one its car races in, rather than in the bottom rung of the ladder by default. The sheet
            // is built per series, so getting this wrong makes somebody else's session look like yours.
            PlayerEntry.EnsureFromTheCar();

            int id = RaceWeekend.WeekendId;
            var series = SeriesCatalog.PlayerSeries;
            if (_timetable == null || _builtForWeekend != id || _builtForSeries != series)
            {
                // A demo-calendar venue runs its own share of the quests, one a day, rather than all of them.
                _timetable = WeekendTimetable.Build(series, id, TrackSelection.CurrentDisplayName,
                    Draftmaster.Tracks.DemoCalendar.RoundOf(TrackSelection.CurrentId));
                _builtForWeekend = id;
                _builtForSeries = series;
                WeekendLedger.EnsureWeekend(id, series);
                // After EnsureWeekend, which is what clears the flag when this is a new weekend.
                if (WeekendLedger.SponsorExtrasWaived) _timetable.WaiveSponsorExtras();
                // OPTIONS > CAREER > CAREER MODE: Minimal and Driving Only trim the sheet to the sessions (and, for
                // Minimal, the team meetings that change the car).
                _timetable.ApplyCareerMode(CareerModes.Current);
                WeekendLedger.Timetable = _timetable;
            }
            return _timetable;
        }
    }

    public static void Invalidate() { _timetable = null; _builtForWeekend = -1; }

    // ------------------------------------------------------------------ install

    static bool _hooksInstalled;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Install()
    {
        InstallHooks();
        // The hooks are cheap and harmless anywhere; the director itself runs the three days — it books
        // appointments, moves the clock on and owns F10. A single race has no weekend around it, so it
        // gets none of that.
        if (GameSession.CareerActive) Ensure();
    }

    // Money, career counters and driver relationships live in this assembly; the ledger cannot reach them,
    // so it calls back out through these.
    static void InstallHooks()
    {
        if (_hooksInstalled) return;
        _hooksInstalled = true;

        WeekendLedger.MoneyHook = amount =>
        {
            if (amount > 0) PlayerWallet.Add(amount);
            else if (amount < 0) PlayerWallet.Add(amount);   // a fine can take the bank negative; that is the point
        };

        WeekendLedger.StatHook = (key, by) =>
        {
            if (!string.IsNullOrEmpty(key)) PlayerStatsLedger.Increment(key, by);
        };

        WeekendLedger.RelationshipHook = (driver, delta) =>
        {
            if (string.IsNullOrEmpty(driver)) return;
            DriverRelationships.Modify(DriverRelationships.PlayerName, driver, delta);
        };
    }

    public static WeekendDirector Ensure()
    {
        if (Instance != null) return Instance;
        var go = new GameObject("WeekendDirector");
        DontDestroyOnLoad(go);
        Instance = go.AddComponent<WeekendDirector>();
        return Instance;
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);
        InstallHooks();
    }

    void OnDestroy() { if (Instance == this) Instance = null; }

    void OnEnable()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
        PlacedNPC.CutsceneFinished += OnCutsceneFinished;
        _holdDeadline = Time.unscaledTime + BriefingGraceSeconds;
    }

    void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        PlacedNPC.CutsceneFinished -= OnCutsceneFinished;
    }

    // Somebody has finished a walk-up beat. If it was the person who hands the driver their day, the day is
    // handed over: the wait ends and the first obligation books itself onto the map.
    void OnCutsceneFinished(PlacedNPC who)
    {
        if (who == null || !who.givesTheDaysObjective) return;
        BookNextUp(replaceExisting: true);
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Additive) return;

        // Nothing that was open in the scene we just left is open in this one. The schedule screen lives on
        // a DontDestroyOnLoad object, so without this it survives the load — drawn over a screen it knows
        // nothing about, and, worse, still holding the modal clock at zero. Quitting to the title with the
        // timetable up used to hand the title screen (and the next race loaded from it) a frozen game.
        // Reset rather than Pop: whatever depth the panels were stacked to, the load ends all of it.
        WeekendScheduleUI.Close();
        WeekendModal.Reset();

        // A single race or a lobby race has no weekend. Building the timetable here would build it for the
        // one-off race's series, and the ledger wipes the career's sheet back to Friday morning when the
        // series it is asked for is not the one on file.
        if (!GameSession.CareerActive) return;

        // Arriving back at the motorhome from a skip ahead: lights up and say what the skip cost. After the
        // modal reset, which would otherwise take the card's freeze with it.
        if (_fadeInOnLoad)
        {
            var report = _skipReport;
            _skipReport = null;
            _fadeInOnLoad = false;
            ScreenFade.FromBlack(0.15f, 0.45f);
            WeekendResultCard.ShowSkipSummary(report);
        }

        // A scene load in the middle of a weekend rebuilds the sheet against whatever weekend id is now on
        // file, so the ledger and the timetable never drift apart.
        Invalidate();
        _ = Timetable;

        if (PlayerPrefs.GetInt(OpenOnLoadKey, 0) == 1)
        {
            PlayerPrefs.SetInt(OpenOnLoadKey, 0);
            PlayerPrefs.Save();
            WeekendScheduleUI.Open();
            return;
        }

        EnterRoundIfAtTheVenue();
        GreetOnArrival();

        // A fresh scene is a fresh chance for somebody to be waiting at the motorhome door with the day's
        // plan; whether one is there is answered by OpeningCastBuilt a moment later.
        _giverStoodDown = false;
        _holdDeadline = Time.unscaledTime + BriefingGraceSeconds;

        // Whatever is next on the sheet is booked without being asked for, so the player always has
        // somewhere to be. F10 is for changing your mind, not for finding out you had somewhere to be.
        // The exception is the first morning of a weekend, which is somebody's job to hand over in person.
        BookNextUp();
    }

    // ------------------------------------------------------------------ waiting to be told

    // The day's first obligation is handed over by a person (the team liaison at the motorhome door — any
    // PlacedNPC with `givesTheDaysObjective`), not by the sheet booking itself while the player is still
    // asleep. Until she has said it, nothing books. WeekendBriefing holds the rule and the memory of it.

    // How long to wait for that person to turn up before giving up on them. Only reachable in a paddock
    // with no such NPC in it and no PitLaneStart to say so — a scene the player drove straight into, say.
    // Without it, a missing liaison would mean a weekend with no objective at all.
    const float BriefingGraceSeconds = 8f;

    static bool _giverStoodDown;   // the cast is up and nobody is coming to hand the day over
    static float _holdDeadline;
    static float _rebookPoll;      // next second at which an unbooked-but-briefed weekend tries again

    public static bool Briefed => WeekendBriefing.Briefed(RaceWeekend.WeekendId);

    // The day has been handed over: by the liaison finishing her piece, by the player booking something
    // off the sheet themselves, or by the weekend moving on without either.
    public static void MarkBriefed() => WeekendBriefing.MarkBriefed(RaceWeekend.WeekendId);

    // True while the objective strip should stay empty because somebody is on their way over to fill it.
    public static bool WaitingToBeTold()
        => WeekendBriefing.WaitingToBeTold(
               briefed: Briefed,
               routed: !string.IsNullOrEmpty(PendingRouteId),
               weekendUnderway: WeekendLedger.DoneCount > 0 || WeekendLedger.MissedCount > 0,
               atTheVenue: AtTheVenue(),
               giverComing: !_giverStoodDown);

    // The scene flow has stood the opening cast up (PitLaneStart.BuildCast). If nobody in it hands the day
    // over, the weekend goes back to booking for itself, immediately — no grace period, no empty strip.
    public static void OpeningCastBuilt(bool someoneWillBrief)
    {
        if (someoneWillBrief) { _holdDeadline = Time.unscaledTime + BriefingGraceSeconds; return; }

        _giverStoodDown = true;
        BookNextUp();
    }

    // ------------------------------------------------------------------ the season's calendar

    // A weekend only becomes a round of three championships once the player has turned up at the venue.
    // The title screen and the garage know the weekend id long before there is a race meeting to score,
    // and a round on the calendar is a round the other two championships raced (SeasonChampionships), so
    // entering one from the main menu would hand out a full weekend's points for a weekend nobody went to.
    int _enteredRound = -1;
    float _venuePoll;

    void EnterRoundIfAtTheVenue()
    {
        if (_enteredRound == RaceWeekend.WeekendId) return;
        if (!AtTheVenue()) return;

        _enteredRound = RaceWeekend.WeekendId;
        SeasonChampionships.EnterRound(RaceWeekend.WeekendId, TrackSelection.CurrentId, TrackSelection.CurrentDisplayName);
    }

    // Is this scene a race meeting? Same test the arrival greeting uses.
    //
    // Asked several times a frame (WaitingToBeTold sits in Update), and FindFirstObjectByType walks and sorts
    // every object in the scene — on the phone, with the paddock crowd up, that was a quarter of the main
    // thread. A venue stays a venue until the scene changes, so a yes is kept for the scene; a no is
    // re-asked twice a second in case the spawner turns up late.
    static int _venueScene = -1;
    static bool _venueAnswer;
    static float _venueAskedAt = float.NegativeInfinity;

    static bool AtTheVenue()
    {
        int scene = SceneManager.GetActiveScene().handle;
        if (scene == _venueScene && (_venueAnswer || Time.unscaledTime - _venueAskedAt < 0.5f))
            return _venueAnswer;

        _venueScene = scene;
        _venueAskedAt = Time.unscaledTime;
        _venueAnswer = Object.FindFirstObjectByType<GridSpawner>() != null
                    || Object.FindFirstObjectByType<PitLaneStart>() != null;
        return _venueAnswer;
    }

    // Arriving at the track for a weekend nothing has happened in yet puts the timetable up once, because
    // that is the moment a driver is handed their schedule for the three days. It is suppressed when the
    // player is here to drive (a routed session) and once per weekend after that - F10 from then on.
    const string GreetedKey = "weekend.greeted";

    void GreetOnArrival()
    {
        if (!string.IsNullOrEmpty(PendingRouteId)) return;
        if (WeekendLedger.DoneCount > 0 || WeekendLedger.MissedCount > 0) return;
        if (PlayerPrefs.GetInt(GreetedKey, -1) == RaceWeekend.WeekendId) return;

        if (!AtTheVenue()) return;

        PlayerPrefs.SetInt(GreetedKey, RaceWeekend.WeekendId);
        PlayerPrefs.Save();

        // No longer opens the sheet over the top of the player's first steps. Arriving at a track is met by
        // the team liaison walking over and telling them where they are due (PlacedNPCDefaults' team
        // liaison); the sheet is there on F10 for anyone who wants to read the whole three days.
        WeekendScheduleUI.Toast("Three days at " + TrackSelection.CurrentDisplayName + ".");
    }

    // ------------------------------------------------------------------ the chain

    // Book whatever is next on the sheet, if nothing is booked already. This is what makes the weekend a
    // route rather than a list: finish a thing and the next one is already waiting with a marker on it.
    public static WeekendActivity BookNextUp(bool replaceExisting = false)
    {
        // Asking outright is being told: the liaison finishing her piece, an obligation settling, the player
        // committing to something off the sheet. Anything that passes replaceExisting has a person or a
        // decision behind it, so it ends the wait rather than being held by it.
        if (replaceExisting) MarkBriefed();

        // The first morning of a weekend is handed over in person. Book nothing until it has been.
        if (WaitingToBeTold()) return null;

        // Make sure there is a sheet to read before reading it. Pressing Play straight into the race scene
        // raises no sceneLoaded for this object, so nothing had built the timetable — and with none built,
        // "what is next" answers *nothing*, which sent the loop below rolling half-day after half-day until
        // the weekend was over before the player had left their motorhome.
        _ = Timetable;
        if (WeekendLedger.Timetable == null) return null;

        // A booking the player made themselves stands — unless the weekend has moved past it, which is how
        // a stale appointment from an earlier day survives into the next one and leaves the marker pointing
        // at something that already happened.
        var pending = WeekendAppointment.Pending;
        if (!replaceExisting && pending != null && WeekendLedger.CanDo(pending, out _)) return pending;

        var next = WeekendSchedulePlan.NextWorthDoing();

        // Nothing left in this half-day: roll on to the next one that has something in it.
        //
        // A half-day empties faster than it looks like it should — finishing an obligation moves the clock
        // to the end of its hour and sweeps up everything the clock walked past — so the player would finish
        // a sponsor session at 11:00 and be stood in the paddock with no marker, nothing on the sheet they
        // could still do, and no way to tell that the answer was "the morning is over". Only reachable when
        // the slot is genuinely exhausted (everything in it done, missed, or behind the clock), so the sweep
        // AdvanceSlot runs on the way out has nothing left to take.
        //
        // Except at night. A Friday or Saturday evening that has run out ends in bed, not with the sheet
        // turning over under the player: the weekend waits there until they sleep in their motorhome
        // (WeekendBedtime, PitLaneStart.GoToSleep), and waking up is what opens the next morning.
        bool rolled = false;
        for (int guard = WeekendSlots.Count; next == null && guard > 0 && !WeekendLedger.WeekendOver; guard--)
        {
            if (WeekendBedtime.Due()) break;
            WeekendLedger.AdvanceSlot();
            rolled = true;
            next = WeekendSchedulePlan.NextWorthDoing();
        }

        if (next == null)
        {
            WeekendAppointment.Clear();
            if (WeekendLedger.WeekendOver)
                WeekendScheduleUI.Toast("That is the weekend done.");
            else if (WeekendBedtime.Due())
                WeekendScheduleUI.Toast("That's the day done. Head back to your motorhome and get some sleep.");
            return null;
        }

        if (rolled)
            WeekendScheduleUI.Toast(WeekendSlots.Label(WeekendLedger.CurrentSlot) + " — " +
                                    WeekendSchedulePlan.Describe(next) + ".");

        // Nowhere to walk to from here (the title screen, the garage): leave it unbooked rather than
        // pointing at a place that is not in this scene.
        if (!next.IsOnTrack && WeekendVenueAnchor.Find(WeekendVenues.For(next.kind)) == null) return null;

        WeekendAppointment.Make(next);
        return next;
    }

    // ------------------------------------------------------------------ opening the sheet

    void Update()
    {
        // Created at boot and kept across loads, so it is still here during a single race — which has no
        // weekend for it to enter as a round, book against, or open a sheet for.
        if (!GameSession.CareerActive) return;

        // The scene the editor was left in when Play was pressed never raised sceneLoaded for this object,
        // so the venue check gets one poll a second until it finds a paddock. Once the round is on the
        // calendar this costs nothing.
        if (_enteredRound != RaceWeekend.WeekendId && Time.unscaledTime >= _venuePoll)
        {
            _venuePoll = Time.unscaledTime + 1f;
            EnterRoundIfAtTheVenue();
        }

        // The day has been handed over but no marker went up with it. That happens when the booking was
        // made before the paddock was finished being staged — the venue it would point at was not standing
        // yet, so BookNextUp declined rather than aim at nothing. Try again while there is something on the
        // sheet worth booking: with NextWorthDoing non-null, BookNextUp cannot roll the half-day on, so this
        // retry can never march the weekend forward by itself.
        if (!WaitingToBeTold() && WeekendAppointment.Pending == null && Time.unscaledTime >= _rebookPoll
            && AtTheVenue() && WeekendSchedulePlan.NextWorthDoing() != null)
        {
            _rebookPoll = Time.unscaledTime + 1f;
            BookNextUp();
        }

        // Nobody turned up to hand the day over and nothing said they weren't going to — a paddock with no
        // liaison in it and no PitLaneStart to report the cast. Give up waiting rather than leave the player
        // in a weekend with no objective in it at all.
        if (WaitingToBeTold() && Time.unscaledTime >= _holdDeadline
            && !PlacedNPC.AnyCutsceneArmed && PlacedNPC.ObjectiveGiver() == null)
        {
            _giverStoodDown = true;
            BookNextUp();
        }

        // The sheet books the host's weekend, and a booking moves the clock for both players. Only the
        // player whose career it is opens it; the guest is carried by whatever the host commits to.
        if (Coop.IsGuest) return;
        // Not while an obligation is actually happening: mid-conversation with the crew chief, or sat in
        // the stand watching somebody else's race.
        if (NPCInteractable.AnyConversationActive || GrandstandSpectate.Watching) return;

        var kb = Keyboard.current;
        if (kb != null && kb[OpenKey].wasPressedThisFrame)
            WeekendScheduleUI.Toggle();
        // The pad opens it from the paddock (in the car its d-pad belongs to the race panels). Open only: once
        // it is up the d-pad moves its selection and the back button closes it.
        else if (PadInput.PressedOnFoot(PadBindings.WeekendSheet))
            WeekendScheduleUI.Open();
    }

    // ------------------------------------------------------------------ starting an activity

    // The player picked something off the sheet. On-track sessions hand off to the race scene; everything
    // else runs as a panel over whatever scene we are already in.
    public static void Begin(WeekendActivity a)
    {
        if (a == null) return;

        // A player who opened the sheet and picked something has told themselves where they are due. The
        // liaison is welcome to have her say, but nothing is waiting on her any more.
        MarkBriefed();
        if (!WeekendLedger.CanDo(a, out string why))
        {
            WeekendScheduleUI.Toast(why);
            return;
        }

        if (a.IsOnTrack) { BeginOnTrack(a); return; }

        // An hour off is not somewhere you go. Everything else is.
        if (a.kind == ActivityKind.Rest)
        {
            WeekendScheduleUI.Close();
            Finish(a, WeekendOutcome.Nothing.WithHeadline("Took the window off."));
            return;
        }

        // Everything else is a place in the paddock: the pit box, your own motorhome, the drivers' room,
        // the fan fence, the hospitality tent, the intro stage, a seat in a grandstand. Committing books
        // it and points you at it — the obligation itself happens when you are stood there and talk to
        // whoever is waiting (WeekendVenueHost), not here.
        var venue = WeekendVenues.For(a.kind);
        if (WeekendVenueAnchor.Find(venue) == null)
        {
            // Off at the title screen or in the garage: there is no paddock to walk across from here.
            WeekendScheduleUI.Toast($"{WeekendVenues.Label(venue)} is at the circuit — head to the track first.");
            return;
        }

        WeekendAppointment.Make(a);
        WeekendScheduleUI.Close();
        Ensure();
    }

    // Your own car, your own session. Point RaceWeekend at it and load the race scene; the session's own
    // director credits the booking when it ends.
    static void BeginOnTrack(WeekendActivity a)
    {
        PendingRouteId = a.id;
        // The sheet has put the player in the car for this hour: the track goes live with them.
        RaceWeekend.SessionLive = true;
        RaceWeekend.Current = SessionFor(a.kind);

        WeekendScheduleUI.Close();

        // Already in a race scene: reload it so the session flow restarts under the new session kind.
        // Anywhere else (title, garage, travel map): go to the shared race scene.
        var active = SceneManager.GetActiveScene();
        bool inRaceScene = Object.FindFirstObjectByType<GridSpawner>() != null
                        || Object.FindFirstObjectByType<PitLaneStart>() != null;
        WeekendModal.Reset();
        // Through CoopScene so a co-op guest is carried into the session with the host: every time skip
        // the sheet makes ends here, and NGO scene management is what drags the guest along.
        CoopScene.Load(inRaceScene ? active.name : "RaceScene");
    }

    static RaceWeekend.Session SessionFor(ActivityKind kind) => kind switch
    {
        ActivityKind.Qualifying => RaceWeekend.Session.Qualifying,
        ActivityKind.Race => RaceWeekend.Session.Race,
        _ => RaceWeekend.Session.Practice,
    };

    // CAREER from the title screen. The booked session survives a quit (PendingRouteId and SessionLive are
    // prefs) but which KIND of session it was is a static, and a fresh launch starts it at Practice — so a
    // player who quit during qualifying was put back out for a practice run that then got credited as their
    // qualifying. Re-read it from the booking.
    public static void ResumeRoutedSession()
    {
        string id = PendingRouteId;
        if (string.IsNullOrEmpty(id))
        {
            // The opposite leftover: the track live with nothing booked. CONTINUE would put the player in a car
            // for a session the sheet never booked, and ending it would not count. The track goes dark, and the
            // booked session starts from the motorhome as normal.
            if (RaceWeekend.SessionLive) RaceWeekend.SessionLive = false;
            return;
        }

        // A route with the track dark is left over, not live: BeginOnTrack sets the two together and every
        // ending clears them together. Older saves can hold one (a weekend reset used to keep the route).
        var a = RaceWeekend.SessionLive ? Timetable.ById(id) : null;
        if (a == null)
        {
            // A booking from a weekend that no longer exists: nothing to resume, and leaving the track live
            // would put the player in a car for a session nobody scheduled.
            ClearRoute();
            RaceWeekend.SessionLive = false;
            return;
        }
        RaceWeekend.Current = SessionFor(a.kind);
    }

    // ------------------------------------------------------------------ finishing an activity

    // Credit a booking and show what it did. Every obligation ends here.
    //
    // inWorld is what an obligation done in the paddock passes: the card reports back without stopping the
    // world or throwing the player back to the sheet, because they are stood in front of the person they
    // just finished talking to.
    public static void Finish(WeekendActivity a, WeekendOutcome outcome, bool inWorld = false)
    {
        if (a == null) return;

        // Turning up is worth the appearance fee whatever the score was.
        if (a.appearanceFee > 0) outcome.money += a.appearanceFee;
        Scout(a, ref outcome);

        WeekendLedger.Complete(a, outcome);
        WeekendResultCard.Show(a, outcome, inWorld);

        // The one booking that explains the phone leaves its own crib sheet inside it, so the answer is
        // still there in three weekends' time when the card has long gone.
        if (a.kind == ActivityKind.Orientation) LeavePhoneCribSheet();

        // The first team meeting is what unlocks fast travel; FastTravelTutorial teaches it once the player
        // is free and there is somewhere to go.
        if (FastTravelUnlock.Unlocks(a.kind)) FastTravelTutorial.Unlock();

        // One thing leads to the next: the moment this is settled, the following booking is the live
        // objective and its marker is already on screen.
        BookNextUp(replaceExisting: true);
    }

    // The orientation's own summary, left inside the app it spent fifteen minutes pointing at. It lands in
    // NOTES unread, so the tile carries a badge until the player has actually opened it once.
    static void LeavePhoneCribSheet()
    {
        string k = WeekendScripts.PhoneKeyName();

        // A note is kept for good, and the player may pick any device up later, so it names all three.
        string pad = InputGlyphs.PadName(PadBindings.Phone);
        string padOpen = InputGlyphs.PadName(PadBindings.Confirm);
        string padBack = InputGlyphs.PadName(PadBindings.Back);

        PhoneNotes.Record(
            "phone.orientation",
            "How the phone works",
            "Crew chief",
            $"{k} opens it while you're on foot - arrows to move, E to open a tile, Esc to back out. " +
            $"On a pad: {pad} opens it, the d-pad moves, {padOpen} opens a tile, {padBack} backs out. " +
            "On a touch screen: the phone button in the bottom-left corner opens it, tap a tile to open it, " +
            "the arrow by the title backs out. " +
            "SCHEDULE is what's on today. TASKS is everything outstanding, and the number on it counts the " +
            "jobs that are finished and want handing back to whoever asked. NOTES is this - every favour " +
            "you agree to in the paddock, with the name of who wanted it.");
    }

    // The on-track session that was routed here has ended. Called by PracticeDirector when a
    // practice/qualifying session is closed out, and by RaceDirector when the race is classified.
    //
    // showCard is off for the race: the race has its own results screen, and stacking the little activity
    // card over the top of it would bury the classification.
    public static void FinishRoutedSession(WeekendOutcome outcome, bool showCard = true)
    {
        string id = PendingRouteId;

        // Session over: the track empties and the car goes back to being parked scenery until the sheet
        // sends the player out again. Do this even with no booking to credit. A track left live with nothing
        // routed puts the player straight back into another session on the next load.
        RaceWeekend.SessionLive = false;
        if (string.IsNullOrEmpty(id)) return;
        ClearRoute();

        var a = Timetable.ById(id);
        if (a == null) return;

        if (showCard) { Finish(a, outcome); return; }

        if (a.appearanceFee > 0) outcome.money += a.appearanceFee;
        Scout(a, ref outcome);
        WeekendLedger.Complete(a, outcome);
    }

    // A practice or qualifying session has ended with no booking routed to it. The save kept the track live but
    // lost the route that should have come with it. If the player is booked for this kind of session, the
    // booking gets the result, because that is the session they drove. Either way the track goes dark and the
    // sheet takes over. Nothing reloads.
    public static void FinishUnroutedSession(RaceWeekend.Session kind, WeekendOutcome outcome)
    {
        var due = WeekendAppointment.Pending;
        if (due != null && due.IsOnTrack && SessionFor(due.kind) == kind && WeekendLedger.CanDo(due, out _))
        {
            PendingRouteId = due.id;
            FinishRoutedSession(outcome);
            return;
        }

        ClearRoute();
        RaceWeekend.SessionLive = false;
    }

    // A session driven or watched uncovers some of that field's stats on the RV laptop (DriverScouting).
    // The card says how many, so the player learns the reason to go and watch.
    static void Scout(WeekendActivity a, ref WeekendOutcome outcome)
    {
        if (a == null || (!a.IsOnTrack && !a.IsSpectate) || Coop.IsGuest) return;
        var series = a.IsOnTrack ? SeriesCatalog.PlayerSeries : a.series;
        int uncovered = ScoutingLedger.RecordSession(a.kind, series);
        if (uncovered <= 0) return;

        string line = $"Scouted {uncovered} new stat{(uncovered == 1 ? "" : "s")} on the " +
                      $"{SeriesCatalog.Nickname(series)} field - on your laptop.";
        outcome.headline = string.IsNullOrEmpty(outcome.headline) ? line : outcome.headline + " " + line;
    }

    // Ask for the schedule to be up as soon as the next scene finishes loading. The weekend crosses scene
    // loads, so "go back to the sheet" sometimes has to survive one.
    const string OpenOnLoadKey = "weekend.openonload";

    public static void OpenAfterLoad()
    {
        PlayerPrefs.SetInt(OpenOnLoadKey, 1);
        PlayerPrefs.Save();
    }

    // ------------------------------------------------------------------ skipping ahead

    // The skip waiting to be reported once the fast travel has landed. A static rather than a pref: it only
    // has to survive the one scene load the skip itself makes.
    static WeekendSkip.Report _skipReport;
    static bool _fadeInOnLoad;   // the landing faded to black on the way out; light up again when it arrives

    // The sheet's SKIP TO button. Gives up the rest of the half-day (WeekendSkip charges for what that walks
    // past), and fast travels the player back to their motorhome: the race scene is reloaded with nothing
    // routed and the track dark, and every load of it opens with the driver stood in the RV
    // (PitLaneStart.forcedSpawnName). Wherever they were — the far end of the paddock, a grandstand seat,
    // sat in the car mid-practice — the skip leaves them at home with the summary of what it cost.
    //
    // Away from the circuit (the title screen, the garage) there is no motorhome to go back to, so the
    // summary is shown where they are.
    public static void SkipAhead()
    {
        if (WeekendLedger.WeekendOver) return;
        MarkBriefed();

        var report = WeekendSkip.SkipHalfDay();
        if (report == null) return;

        // Whatever was booked or being driven belonged to the half-day just given up.
        WeekendAppointment.Clear();
        LandAfterSkip(report);
    }

    // The phone's SKIP TO HERE: move the clock straight to `target` (WeekendSkip.SkipToActivity charges for
    // everything in between and refuses to pass a driving session the player has not run), make it the
    // objective, and fast travel to the motorhome with the summary — the same landing as SkipAhead. Returns
    // false, with the reason, when the skip is not allowed.
    public static bool SkipTo(WeekendActivity target, out string reason)
    {
        if (Coop.IsGuest) { reason = "The host runs the clock."; return false; }
        if (!WeekendSkip.CanSkipTo(target, out reason)) return false;
        MarkBriefed();

        var report = WeekendSkip.SkipToActivity(target);
        if (report == null) { reason = "Couldn't skip there."; return false; }

        // The thing skipped to is what the player is now on their way to — including optional watching, which
        // the router would never pick for them on its own.
        WeekendAppointment.Make(target);
        LandAfterSkip(report);
        return true;
    }

    // A null report (the debug panel's jumps) lands the same way with no summary to show.
    static void LandAfterSkip(WeekendSkip.Report report)
    {
        ClearRoute();
        RaceWeekend.SessionLive = false;
        WeekendScheduleUI.Close();
        PhoneUI.Close();

        if (!AtTheVenue() || Coop.IsGuest)
        {
            WeekendResultCard.ShowSkipSummary(report);
            return;
        }

        _skipReport = report;
        _fadeInOnLoad = true;
        string scene = SceneManager.GetActiveScene().name;
        ScreenFade.ToBlack(0.35f, () => CoopScene.Load(scene));
    }

    // ------------------------------------------------------------------ developer shortcuts

    // The debug panel's weekend list (WeekendDebugPanel): move the weekend straight to `target` — forwards or
    // back — as though everything before it had been attended and everything from it on is still to come.
    // Nothing is charged or credited (WeekendLedger.DevJumpTo). Null jumps past the end of Sunday. Lands like
    // a skip, back at the motorhome with the scene reloaded, with `target` already booked as the objective.
    public static void DevJumpTo(WeekendActivity target)
    {
        if (Coop.IsGuest) return;
        _ = Timetable;
        if (WeekendLedger.Timetable == null) return;

        // Somebody handing the day over would only re-book the first thing on the sheet over the top of it.
        MarkBriefed();
        WeekendLedger.DevJumpTo(target);
        WeekendAppointment.Clear();
        if (target != null) WeekendAppointment.Make(target);
        WeekendModal.Reset();
        LandAfterSkip(null);
    }

    // The debug panel's SKIP QUEST: the current objective — the session being driven, or else the booking the
    // marker points at — is credited as attended with a neutral outcome, exactly as finishing it would, and
    // the next booking goes up behind it. A session skipped from the car lands back at the motorhome, the way
    // a skip does. Returns a line for the panel to show.
    public static string DevSkipQuest()
    {
        if (Coop.IsGuest) return "Host only.";
        if (NPCInteractable.AnyConversationActive) return "Finish the conversation first.";
        if (GrandstandSpectate.Watching) return "Leave the grandstand first.";

        _ = Timetable;
        if (WeekendLedger.Timetable == null) return "No weekend running.";
        if (WeekendLedger.WeekendOver) return "The weekend is over.";

        bool driving = RaceWeekend.SessionLive && Timetable.ById(PendingRouteId) != null;
        var a = driving ? Timetable.ById(PendingRouteId)
                        : WeekendAppointment.Pending ?? BookNextUp(replaceExisting: true);
        if (a == null) return WeekendBedtime.Due() ? "Nothing left today - go to bed." : "No objective to skip.";

        // A booking the clock has not reached yet (or has run past) is put back in reach first.
        if (!WeekendLedger.CanDo(a, out _)) WeekendLedger.DevJumpTo(a);

        var outcome = WeekendOutcome.Nothing.WithHeadline("Skipped (debug).");
        if (driving)
        {
            // The session's own director never gets to close it out, so credit it here and go home.
            FinishRoutedSession(outcome, showCard: false);
            WeekendAppointment.Clear();
            WeekendModal.Reset();
            LandAfterSkip(null);
        }
        else
        {
            if (a.IsOnTrack) { ClearRoute(); RaceWeekend.SessionLive = false; }
            Finish(a, outcome, inWorld: true);
        }
        return "Skipped " + a.title + ".";
    }

    // ------------------------------------------------------------------ weekend end

    // Every half-day spent. Called by the schedule screen when the player advances past Sunday afternoon.
    public static bool WeekendComplete => WeekendLedger.WeekendOver;

    // Start the next weekend: move on to the next round of the demo calendar, bump the weekend id (which
    // resets AppearanceConditions' once-per-weekend memory too), wipe the sheet, and rebuild. True when the
    // venue changed — the scene the caller is standing in is the old track's, so it has to reload.
    public static bool NextWeekend()
    {
        string from = TrackSelection.CurrentId;
        string to = Draftmaster.Tracks.DemoCalendar.After(from);
        // Skipping the drive still puts the car there: the travel map picks up from the new venue, not the
        // old one (where it would offer the old leg's tutorial again).
        if (TrackSelection.Select(to) && TravelGraph.Get(to) != null)
        {
            if (TravelTutorial.LegBooked) TravelTutorial.Complete();   // skipped, not stuck half-done
            TravelState.DestinationId = to;
            TravelState.ArriveAndClearDestination();
        }

        RaceWeekend.ResetWeekend();
        Invalidate();
        WeekendLedger.EnsureWeekend(RaceWeekend.WeekendId, SeriesCatalog.PlayerSeries);
        WeekendLedger.Timetable = Timetable;
        return TrackSelection.CurrentId != from;
    }
}
