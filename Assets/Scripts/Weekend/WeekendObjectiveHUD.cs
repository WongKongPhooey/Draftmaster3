using Draftmaster.Controls;
using Draftmaster.Weekend;
using UnityEngine;
using UnityEngine.InputSystem;

// Where you are due, and how far away it is.
//
// Committing to something on the timetable does not run it any more — it books it, and the player has to
// walk there. This is the only thing on screen that says so: a strip at the top with the booking, the place
// and the distance left, and an arrow at the edge of the screen pointing at it while it is off camera.
//
// T (the pad's north face button) walks you there. The paddock is a big place and the schedule already
// charges you the hour; making somebody cross it four times a day at 3 m/s is a tax on the second
// playthrough rather than a feature, so once it is unlocked the skip is always available and always
// visible. It is locked until the career's first team meeting is over (FastTravelTutorial): that first walk
// is where the phone and running are taught.
//
// Self-installing, drawn with PixelGUI like the rest of the race-side HUD, and silent whenever there is no
// appointment.
public class WeekendObjectiveHUD : MonoBehaviour
{
    public static WeekendObjectiveHUD Instance { get; private set; }

    public const Key TravelKey = Key.T;

    // How close counts as "you are here" for the strip's own wording. The host's own arrive range is what
    // actually gates the conversation.
    const float HereMetres = 4f;

    GUIStyle _title, _detail, _footer;

    // What the marker is currently hung on, so it can be moved when the booking changes.
    string _markedId = "";
    Transform _marked;

    // The strip is an announcement, not furniture. It slides down from the top when the booking changes
    // (so a scene load reads "here is what you are due"), holds long enough to be read at a glance, then
    // slides back out and leaves the screen to the game. The marker it put on the objective is what stays.
    public float showSeconds = 6f;
    public float slideSeconds = 0.35f;

    // Which booking the strip has already announced, so it does not re-announce the same one every frame.
    string _announcedId = "";
    // Unscaled time the strip starts sliding away. 0 = already away.
    float _hideAt;
    // 0 = fully off the top, 1 = fully down. Lerped, so showing and hiding are the same movement.
    float _slide;

    // Asking for it back: Tab, or d-pad up on a pad, toggles the strip down and back up (ToggleNow). The tab it leaves
    // at the top of the screen (DrawRecallTab) says which, and clicking or tapping it, or the marker itself,
    // works too. Tab also holds the timing tower open during a live session; both are "show me where I
    // stand", and the tower's is a hold where this is a press.
    public const Key RecallKey = Key.Tab;

    // What the strip is drawing, worked out once a frame in Update.
    //
    // OnGUI runs once per IMGUI event — a Layout and a Repaint every frame, plus one more for every key
    // and mouse event, so holding a walk key multiplies it. Resolving the booking in there meant the
    // timetable lookup, the venue search, the distance measure and four interpolated strings all ran
    // several times a frame, and the whole lot showed up as a hitch exactly when the player was walking
    // to a marker. It is one evaluation a frame now, and OnGUI only draws.
    WeekendActivity _shown;
    bool _onFoot;
    bool _here;
    int _metresLeft = -1;
    string _detailText = "", _footerText = "";
    // Which device the two lines were written for; picking the pad up rewrites them.
    int _glyphVersion = -1;

    // Once Sunday afternoon is spent nothing is ever booked again, but the weekend is not finished with the
    // player: they still have to drive to the next round. The results screen's HIT THE ROAD opens the travel
    // map straight away — quit before using it and the game came back to a paddock with no marker, no strip
    // and no hint that the way on is the satnav in the RV's cab. So a spent weekend gets an objective of its
    // own: the motorhome from outside, the satnav from inside. Arriving anywhere resets the weekend
    // (TravelMapScreen -> RaceWeekend.ResetWeekend), which is what takes it down again.
    static readonly WeekendActivity HitTheRoad = new WeekendActivity { id = "weekend.hit-the-road", title = "HIT THE ROAD" };
    Transform _roadTarget;
    bool _roadInside;

    // Friday and Saturday nights: the evening's last obligation is done and nothing is booked until the
    // morning (WeekendBedtime), so the strip would otherwise go blank while PitLaneStart's marker points at
    // the motorhome. Bed gets an objective of its own, and FAST TRAVEL on it goes straight to sleep — the
    // same lights-out, night and alarm as walking up to the bed, which is what moves the clock on.
    static readonly WeekendActivity Bedtime = new WeekendActivity { id = "weekend.bedtime", title = "GO TO BED" };

    // The player's own race is over and they ended it from the results screen (RaceDirector.EndRace): the way
    // on is the road, whatever else is left on the sheet, so HIT THE ROAD is the objective from then on. Kept
    // in prefs against the weekend id, so it survives a scene load and lapses by itself when travelling starts
    // the next weekend (RaceWeekend.ResetWeekend bumps the id).
    const string RoadCalledKey = "weekend.roadcalled";

    public static bool RoadCalled =>
        FramePrefs.GetInt(RoadCalledKey, -1) == RaceWeekend.WeekendId;

    public static void CallTheRoad()
    {
        // Whatever was booked next is given up with the rest of the weekend.
        WeekendAppointment.Clear();
        PlayerPrefs.SetInt(RoadCalledKey, RaceWeekend.WeekendId);
        PlayerPrefs.Save();
        FramePrefs.Invalidate();
        Reveal();
    }

    // What is booked, as far as this strip is concerned: nothing, once the road has been called.
    static WeekendActivity Booked => RoadCalled ? null : WeekendAppointment.Pending;
    RVInterior _satnavRV;
    Transform _satnav;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Install()
    {
        if (!GameSession.CareerActive) return;   // nothing is booked in a single race, so nothing to point at
        if (Instance != null) return;
        var go = new GameObject("WeekendObjectiveHUD");
        DontDestroyOnLoad(go);
        Instance = go.AddComponent<WeekendObjectiveHUD>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }

    void OnEnable()
    {
        PlacedNPC.CutsceneFinished += OnCutsceneFinished;
        SpawnIntroUI.MarkerClicked += OnMarkerClicked;
    }

    void OnDisable()
    {
        PlacedNPC.CutsceneFinished -= OnCutsceneFinished;
        SpawnIntroUI.MarkerClicked -= OnMarkerClicked;
    }

    // Poking the objective marker asks what it is. Only that marker: the pit-lane spawn hangs its own pip
    // on the player's car, and clicking that is not a question about the weekend.
    void OnMarkerClicked(Transform target)
    {
        if (target != null && target == _marked) Reveal();
    }

    // Slide the strip back in and restart its clock. Public because the opening beats end by pointing the
    // player somewhere and this is now the only surface that says where.
    public static void Reveal()
    {
        if (Instance != null) Instance.RevealNow();
    }

    // Never shortens a strip the player has pinned open with the recall key.
    void RevealNow() => _hideAt = Mathf.Max(_hideAt, Time.unscaledTime + Mathf.Max(0.5f, showSeconds));

    bool Showing => Time.unscaledTime < _hideAt;

    // Tab / d-pad up: down if it's away, up if it's down. Brought down this way it stays until pressed
    // again rather than timing out — the player asked for it, so the player puts it away.
    void ToggleNow() => _hideAt = Showing ? 0f : float.PositiveInfinity;

    void OnDestroy() { if (Instance == this) Instance = null; }

    // The liaison has finished telling the player where they are due. Make sure that is what is booked, and
    // throw the marker's fly-in again so the eye goes from her to the direction she just sent them in.
    void OnCutsceneFinished(PlacedNPC who)
    {
        // Whoever hands the day over, whatever their job title — the flag is the thing, not the role.
        if (who == null || !(who.givesTheDaysObjective || who.role == PlacedNPC.Role.TeamLiaison)) return;

        WeekendDirector.BookNextUp(replaceExisting: true);

        // Deliberately NOT rebuilding the marker here. It was flown in when the booking was made, and
        // throwing the fly-in a second time reads as a second marker arriving rather than as emphasis on
        // the one already sat at the edge of the screen. If BookNextUp actually changed the booking,
        // SyncMarker rebuilds it on the next tick anyway, because the id it is keyed on has changed.
        Reveal();
    }

    void Update()
    {
        // Made in a career and still about in a single race started after it: there is nothing to point at there, and
        // working out what the career has booked was 3.5% of the phone's main thread (profiled 2026-12-27).
        if (!GameSession.CareerActive)
        {
            if (_marked != null && SpawnIntroUI.Instance != null) SpawnIntroUI.Instance.RemoveMarker(_marked);
            _marked = null;
            _markedId = "";
            _shown = null;
            _onFoot = false;
            _metresLeft = -1;
            StepSlide();
            return;
        }

        SyncMarker();
        Refresh();
        StepSlide();

        if (!Available) return;
        var kb = Keyboard.current;
        // T walks you there whether or not the strip happens to be on screen — the booking is live either
        // way, and hiding the prompt is not the same as taking the shortcut away.
        if (!FastTravelTutorial.Locked &&
            ((kb != null && kb[TravelKey].wasPressedThisFrame) || PadInput.PressedOnFoot(PadBindings.TravelThere)))
            TravelThere();
        // On foot only, as the pad's is: in the car Tab is the Auto toggle.
        if ((kb != null && PadInput.OnFoot && kb[RecallKey].wasPressedThisFrame) || PadInput.PressedOnFoot(PadBindings.RecallObjective))
            ToggleNow();
    }

    // Announce a new booking, and move the strip toward wherever it should be.
    void StepSlide()
    {
        // A booking the player has not been told about yet. This is what makes the strip appear on a scene
        // load: the appointment is already on the sheet, and the first frame that resolves it announces it.
        string id = _shown != null ? _shown.id : "";
        if (_shown != null && id != _announcedId && !WeekendTrackChangeover.Staging)
        {
            _announcedId = id;
            RevealNow();
        }
        if (_shown == null) _announcedId = "";

        float target = (Available && Showing) ? 1f : 0f;
        float step = Time.unscaledDeltaTime / Mathf.Max(0.01f, slideSeconds);
        _slide = Mathf.MoveTowards(_slide, target, step);
    }

    // The once-a-frame resolve. Everything that costs something — the booking, where it is, how far off
    // it is and the lines that say so — lands in fields here so OnGUI is pure drawing.
    void Refresh()
    {
        var activity = Booked;
        if (activity == null && (RefreshHitTheRoad() || RefreshBedtime())) return;
        _roadTarget = null;
        if (activity == null)
        {
            _shown = null;
            _onFoot = false;
            _metresLeft = -1;
            return;
        }

        _onFoot = WeekendVenueAnchor.OnFootPlayer() != null;
        if (WeekendAppointment.Target() == null) { _shown = null; return; }
        var previous = _shown;
        _shown = activity;

        float distance = WeekendAppointment.DistanceRemaining();
        bool here = distance >= 0f && distance <= HereMetres;
        int metres = Mathf.RoundToInt(Mathf.Max(0f, distance));

        // The two lines only change on a whole metre, on arriving, or on the booking itself changing,
        // so they are rebuilt then rather than every frame — a walk across the paddock is otherwise a
        // few hundred dead strings.
        if (activity != previous || here != _here || metres != _metresLeft || _detailText.Length == 0 ||
            _glyphVersion != InputGlyphs.Version)
        {
            _here = here;
            _metresLeft = metres;
            _glyphVersion = InputGlyphs.Version;
            // An on-track session that has not started yet is walked to at the motorhome, not the car: the
            // car is in the team's garage until the paddock turns over for the session, and the turnover is
            // walking in. So it reads as a door rather than as a press.
            bool intoTheRV = activity.IsOnTrack && !RaceWeekend.SessionLive;

            _detailText = here
                ? (intoTheRV ? "You're here — walk in and they'll roll the car out"
                             : InputGlyphs.UsingTouch
                                 // A phone has no E: the thing itself is tapped (the car, whoever is waiting).
                                 ? "You're here — tap " + WeekendAppointment.TargetLabel() + " to " + Verb(activity)
                                 : "You're here — press " + InputGlyphs.Label("E", PadBindings.Interact) + " to " + Verb(activity))
                : $"{Capitalise(intoTheRV ? WeekendVenues.Directions(WeekendVenue.Motorhome) : WeekendVenues.Directions(WeekendVenues.For(activity.kind)))}  ·  {metres} m";
            // TRAVEL THERE is its own button beside these lines, and the tab left at the top of the screen
            // names the recall key, so the footer doesn't.
            _footerText = here
                ? activity.Clock + "  ·  " + WeekendAppointment.TargetLabel()
                : activity.Clock;
        }
    }

    // The spent-weekend objective. False (and nothing changed) unless the weekend is over (or the road has
    // been called from the results screen) and there is a
    // motorhome in this scene to send the player to — the title screen and the garage have none.
    bool RefreshHitTheRoad()
    {
        // The host drives the career; a co-op guest is carried along on the host's travel.
        if (!(WeekendLedger.WeekendOver || RoadCalled) || Coop.IsGuest) return false;

        var rv = RVInterior.Current;
        bool inside = rv != null && rv.IsInside;
        if (rv != _satnavRV)
        {
            // The satnav sits under the interior root, which is switched off while outside — hence the
            // inactive search. Looked up once per RV, not per frame.
            _satnavRV = rv;
            var nav = rv != null ? rv.GetComponentInChildren<SatnavInteractable>(true) : null;
            _satnav = nav != null ? nav.transform : null;
        }

        Transform target = inside ? _satnav : null;
        if (target == null)
        {
            var home = WeekendVenueAnchor.Find(WeekendVenue.Motorhome);
            target = home != null ? home.transform : null;
            inside = false;
        }
        if (target == null) return false;

        var player = WeekendVenueAnchor.OnFootPlayer();
        _onFoot = player != null;
        float distance = player != null ? Vector2.Distance(player.position, target.position) : -1f;
        // Inside, "here" is the satnav's own prompt range: that is where E starts doing something.
        float hereRange = inside && _satnav != null ? Mathf.Max(HereMetres, rv.satnavRange) : HereMetres;
        bool here = distance >= 0f && distance <= hereRange;
        int metres = Mathf.RoundToInt(Mathf.Max(0f, distance));

        bool changed = _shown != HitTheRoad || target != _roadTarget || inside != _roadInside;
        _shown = HitTheRoad;
        _roadTarget = target;
        _roadInside = inside;
        if (!changed && here == _here && metres == _metresLeft && _detailText.Length > 0 &&
            _glyphVersion == InputGlyphs.Version)
            return true;

        _here = here;
        _metresLeft = metres;
        _glyphVersion = InputGlyphs.Version;

        string next = TravelState.HasDestination
            ? TravelState.DestinationId
            : Draftmaster.Tracks.DemoCalendar.After(TrackSelection.CurrentId);
        string nextName = string.IsNullOrEmpty(next) ? null : TrackCatalog.DisplayName(next);

        _detailText = !inside
            ? $"{Capitalise(WeekendVenues.Directions(WeekendVenue.Motorhome))}  ·  {metres} m"
            : !here
                ? $"The satnav is in the cab  ·  {metres} m"
                : InputGlyphs.UsingTouch
                    ? "You're here — tap the satnav to plan the drive"
                    : "You're here — press " + InputGlyphs.Label("E", PadBindings.Interact) + " to plan the drive";
        string footer = nextName != null ? "Next race: " + nextName : "The weekend is done";
        _footerText = footer;
        return true;
    }

    // The bedtime objective. False (and nothing changed) unless PitLaneStart says the bed is live. The marker
    // is PitLaneStart's own, so SyncMarker leaves this one alone; the strip only adds the words and the button.
    bool RefreshBedtime()
    {
        var flow = PitLaneStart.Bedtime;
        var target = flow != null ? flow.BedtimeTarget : null;
        if (target == null) return false;

        var player = WeekendVenueAnchor.OnFootPlayer();
        _onFoot = player != null;
        bool inside = flow.BedtimeInside;
        float distance = player != null ? Vector2.Distance(player.position, target.position) : -1f;
        // "Here" is beside the bed. Stood at the motorhome door the bed is still a walk away, so the button stays.
        bool here = inside && distance >= 0f && distance <= HereMetres;
        int metres = Mathf.RoundToInt(Mathf.Max(0f, distance));

        bool changed = _shown != Bedtime || inside != _roadInside;
        _shown = Bedtime;
        _roadInside = inside;
        if (!changed && here == _here && metres == _metresLeft && _detailText.Length > 0 &&
            _glyphVersion == InputGlyphs.Version)
            return true;

        _here = here;
        _metresLeft = metres;
        _glyphVersion = InputGlyphs.Version;

        _detailText = !inside
            ? $"{Capitalise(WeekendVenues.Directions(WeekendVenue.Motorhome))}  ·  {metres} m"
            : !here
                ? $"The bed is at the back of the motorhome  ·  {metres} m"
                : InputGlyphs.UsingTouch
                    ? "You're here — tap the bed to sleep"
                    : "You're here — press " + InputGlyphs.Label("E", PadBindings.Interact) + " to sleep";
        _footerText = "Nothing more on tonight";
        return true;
    }

    // Hang the objective on the game's own marker system rather than drawing a second set of arrows: the
    // spawn card already puts an edge-clamped icon, a distance and a fly-in on whatever the player is meant
    // to walk to, and the weekend's bookings are exactly that.
    void SyncMarker()
    {
        // The circuit is changing hands behind a blackout. The booking that comes with it — go to your Cup
        // practice — is the last beat of that, not the first: it goes up with the screen, over a pit lane
        // that already has the cars and the crews in it, rather than being pulsed at a black rectangle
        // while they are still being stood up behind it.
        if (WeekendTrackChangeover.Staging) return;

        var intro = SpawnIntroUI.Instance;
        if (intro == null) { _markedId = ""; _marked = null; return; }

        // Sat in a stand, the booking is still open until the player gets up (GrandstandVisit settles it on
        // the way out), but the thing it points at is the gate back in the paddock fence. An arrow at that
        // over the shot of the circuit is an arrow at the exit, so the marker is down while they watch and
        // comes back if they leave some other way with the booking still open.
        bool watching = GrandstandVisit.Watching || GrandstandSpectate.Watching;
        var activity = watching ? null : Booked;
        // Nothing booked and the weekend spent: the marker goes on the way out (motorhome, then satnav).
        bool road = !watching && activity == null && _shown == HitTheRoad && _roadTarget != null;
        if (road) activity = HitTheRoad;
        string id = activity == null ? "" : road ? activity.id + (_roadInside ? ":cab" : ":rv") : activity.id;
        if (id == _markedId && (_marked != null || id == "")) return;

        if (_marked != null) intro.RemoveMarker(_marked);
        _marked = null;
        _markedId = id;

        if (activity == null) return;

        var target = road ? _roadTarget : WeekendAppointment.Target();
        if (target == null) return;

        _marked = target;
        // Named, and outranking the pit-lane spawn's "your car" pip. The booking is the one place the player
        // is due; a second, unlabelled marker beside it is a puzzle rather than a direction.
        intro.AddMarker(target, MarkerIcon(target), hideWithinMetres: 3f,
                        label: activity.title, priority: 10);
        intro.PulseMarker(target);
    }

    // Whatever the target already draws with — the car's paint scheme, a host's sprite — so the marker is a
    // picture of the thing rather than a generic pip.
    static Sprite MarkerIcon(Transform target)
    {
        var sprite = target.GetComponentInChildren<SpriteRenderer>();
        return sprite != null ? sprite.sprite : null;
    }

    // Nothing to say when there is no appointment, when the schedule or a conversation is up, or when the
    // player is not on foot to walk anywhere.
    //
    // The panel/conversation gates stay live rather than cached: they are static reads, and a conversation
    // that opens after this component's Update has already run would otherwise get one frame of strip
    // drawn over it. The costly half comes from Refresh.
    bool Available
    {
        get
        {
            if (WeekendScheduleUI.IsOpen || WeekendModal.AnyOpen || TravelMapScreen.IsOpen) return false;
            if (NPCInteractable.AnyConversationActive || DialogueChoiceUI.IsOpen) return false;

            // Mid-handover: the strip is behind the blackout anyway, and T out of it would move the player
            // while the circuit they are being pointed at is still being stood up.
            if (WeekendTrackChangeover.Staging) return false;

            // Sat in a grandstand watching a session. The strip would be drawn over the shot, and the
            // booking behind it is not one the player can walk to from a seat across the circuit — T here
            // would travel them out of the stand and leave the visit standing behind them.
            if (GrandstandVisit.Watching || GrandstandSpectate.Watching) return false;

            return _shown != null && _onFoot;
        }
    }

    // Is the strip offering FAST TRAVEL right now? The same test OnGUI draws the button on, minus the lock —
    // FastTravelTutorial asks it to know when the prompt that teaches the button has something to point at.
    public static bool CanTravel
    {
        get
        {
            var hud = Instance;
            return hud != null && hud.Available && hud.TravelOffered;
        }
    }

    // Inside the RV there is nowhere to fast travel to: the satnav is across the cab.
    bool TravelOffered => _shown != null && !_here && !(_shown == HitTheRoad && _roadInside);

    // Put the player at the venue's standing mark. Not a cheat on the weekend's clock — its cost is the
    // hour the booking takes, which is charged when it is done, not the walk. A session that is running its
    // own clock (qualifying) is different: see TravelTo.
    const float SessionSecondsPerMetre = 1f;

    public static bool TravelThere()
    {
        if (FastTravelTutorial.Locked) return false;

        // The spent weekend: T takes you to your motorhome's door mark. Inside, the satnav is a step away.
        if (Booked == null && Instance != null && Instance._shown == HitTheRoad)
        {
            if (Instance._roadInside) return false;
            var home = WeekendVenueAnchor.Find(WeekendVenue.Motorhome);
            return home != null && TravelTo(home.StandPosition);
        }

        // Bedtime: the trip is to bed, so it is the night itself — PitLaneStart puts the driver beside the bed
        // under the black and wakes them the next morning.
        if (Booked == null && Instance != null && Instance._shown == Bedtime)
        {
            var flow = PitLaneStart.Bedtime;
            if (flow == null || WeekendVenueAnchor.OnFootPlayer() == null) return false;
            PhoneUI.Close();
            if (!flow.GoToSleep()) return false;
            FastTravelTutorial.Travelled();
            return true;
        }

        var anchor = WeekendAppointment.Where();
        var target = WeekendAppointment.Target();
        if (target == null) return false;

        // Stand on the venue's own mark where there is one; a session has no mark, so pull up beside the car.
        Vector3 to = anchor != null ? anchor.StandPosition : WeekendAppointment.StandBeside(target);
        return TravelTo(to);
    }

    // Raised behind the wipe, once the player has been moved. For whatever was waiting for them to walk past
    // it — SponsorPoachBeat's rep — and is skipped along with the walk.
    public static event System.Action FastTravelled;

    // The same wipe-and-move to any point in the paddock — the phone uses it to take the player to whoever
    // is waiting on a side quest. Puts the phone away first: arriving with it still up would leave them
    // stood at the venue unable to walk.
    public static bool TravelTo(Vector3 to)
    {
        if (FastTravelTutorial.Locked) return false;
        var player = WeekendVenueAnchor.OnFootPlayer();
        if (player == null) return false;
        if (ScreenFade.Busy) return false;

        PhoneUI.Close();
        FastTravelTutorial.Travelled();
        to.z = player.position.z;

        // During a timed session the trip costs session time: a second for every metre skipped, charged on
        // arrival. Otherwise T to the pit box would be a free walk back to the car with the clock running.
        float metres = Vector2.Distance(player.position, to);

        // Behind a wipe rather than a jump cut. The paddock is one continuous place, and a player who blinks
        // and finds themselves two hundred metres away has to work out where they are looking from scratch;
        // a fade is the shorthand every game uses for "time and distance happened here".
        ScreenFade.Cut(() =>
        {
            if (player == null) return;
            var body = player.GetComponent<Rigidbody2D>();
            if (body != null) body.position = to;       // the body owns the pose; moving only the transform snaps back
            player.position = new Vector3(to.x, to.y, player.position.z);
            FastTravelled?.Invoke();

            float lost = PracticeDirector.SpendSessionTime(metres * SessionSecondsPerMetre);
            if (lost >= 1f)
                WeekendScheduleUI.Toast($"Fast travel cost {Mathf.FloorToInt(lost / 60f)}:{Mathf.FloorToInt(lost % 60f):00} of the session.");
        });
        return true;
    }

    void OnGUI()
    {
        if (!Available) return;
        if (_slide <= 0.001f) { DrawRecallTab(); return; }
        EnsureStyles();

        var activity = _shown;

        // Rows are measured off the styles they are drawn in rather than assumed. The three lines are set
        // on three different faces — a 32px display heading over a 32px data line over a 16px footer — and
        // striding them all by LineH (20px at 2x) drew every one of them through the next. That is what the
        // top of the screen looked like: the booking, the directions and the travel prompt in one heap.
        float titleH = RowH(_title);
        float detailH = RowH(_detail);
        float footerH = RowH(_footer);

        float inset = PixelGUI.Px(8f);   // what PanelContent(box, 4f) takes off each side: Px(4) + Px(4)

        // TRAVEL THERE, as a button whose glyph matches the device: the T keycap on a keyboard, the pad's
        // button on a pad, a walking figure on a phone. Only while there is somewhere to travel to, and only
        // once fast travel has been unlocked.
        // Sat to the RIGHT of the text rather than under it: the strip is at the top of the screen over the
        // game, and a fourth row made it tall enough to hide what the player is walking into. Wider is cheaper.
        bool travel = TravelOffered && !FastTravelTutorial.Locked;
        Vector2 travelSize = travel ? PixelGUI.ActionButtonSize(TravelKey.ToString(), TravelLabel) : Vector2.zero;
        float travelGap = travel ? PixelGUI.Px(10f) : 0f;

        float textW = Mathf.Max(Width(_title, activity.title),
                                Mathf.Max(Width(_detail, _detailText), Width(_footer, _footerText)));
        float textH = titleH + detailH + footerH;

        // Sized to its longest line, so a wordy booking widens the strip instead of spilling out of it.
        float w = Mathf.Clamp(textW + travelGap + travelSize.x + inset * 2f + PixelGUI.Px(8f),
                              PixelGUI.Px(180f), Screen.width - PixelGUI.Px(16f));
        float h = Mathf.Max(textH, travelSize.y) + inset * 2f;

        // Slid in from off the top rather than switched on. Eased so it arrives quickly and settles, and
        // the same curve run backwards takes it away again once its time is up.
        float margin = PixelGUI.Px(6f);
        float ease = _slide * _slide * (3f - 2f * _slide);
        float top = Mathf.Round(Mathf.Lerp(-h - margin, margin, ease));
        var box = new Rect(Mathf.Round((Screen.width - w) * 0.5f), top, w, h);

        PixelGUI.Panel(box, focused: false);
        var c = PixelGUI.PanelContent(box, 4f);

        // Text column on the left, centred vertically against the button; the button on the right.
        float textRight = travel ? c.xMax - travelSize.x - travelGap : c.xMax;
        var col = new Rect(c.x, Mathf.Round(c.y + (c.height - textH) * 0.5f), textRight - c.x, textH);
        float y = col.y;
        GUI.Label(new Rect(col.x, y, col.width, titleH), activity.title, _title);
        y += titleH;
        GUI.Label(new Rect(col.x, y, col.width, detailH), _detailText, _detail);
        y += detailH;
        GUI.Label(new Rect(col.x, y, col.width, footerH), _footerText, _footer);

        if (travel)
        {
            var button = new Rect(c.xMax - travelSize.x, Mathf.Round(c.y + (c.height - travelSize.y) * 0.5f),
                                  travelSize.x, travelSize.y);
            if (PixelGUI.ActionButton(button, PixelGUI.ActionIcon.Walk, TravelKey.ToString(),
                                      PadBindings.TravelThere, TravelLabel))
                TravelThere();
        }
    }

    const string TravelLabel = "Fast Travel";

    // Once the strip has gone back up it leaves a small tab at the top centre, where it went, that pulls it
    // back down. It says how on the device in hand: a down arrow on a phone (tap it — a phone has no key, and
    // tapping the marker only works while the marker is on screen), the d-pad up icon on a pad, and TAB on a
    // keyboard. Clicking it works on all three.
    void DrawRecallTab()
    {
        if (PhoneUI.IsOpen || RacePauseMenu.IsPaused || NPCInteractable.AnyConversationActive) return;
        EnsureStyles();

        bool touch = InputGlyphs.UsingTouch;
        Sprite padIcon = !touch && InputGlyphs.UsingGamepad ? InputGlyphs.Icon(PadBindings.RecallObjective) : null;
        string text = touch || padIcon != null ? null
            : InputGlyphs.UsingGamepad ? InputGlyphs.PadName(PadBindings.RecallObjective)
            : RecallKey.ToString().ToUpperInvariant();
        var content = text != null ? new GUIContent(text) : null;

        float h = PixelGUI.Px(24f);
        float w = content != null ? Mathf.Max(PixelGUI.Px(28f), Mathf.Ceil(_footer.CalcSize(content).x) + PixelGUI.Px(12f))
                                  : PixelGUI.Px(28f);
        var tab = new Rect(Mathf.Round((Screen.width - w) * 0.5f), 0f, w, h);
        PixelGUI.Fill(tab, PixelGUI.PlateDeep);
        PixelGUI.Fill(new Rect(tab.x, tab.yMax - PixelGUI.Px(1f), tab.width, PixelGUI.Px(1f)), PixelGUI.Gold);
        PixelGUI.Fill(new Rect(tab.x, tab.y, PixelGUI.Px(1f), tab.height), PixelGUI.Gold);
        PixelGUI.Fill(new Rect(tab.xMax - PixelGUI.Px(1f), tab.y, PixelGUI.Px(1f), tab.height), PixelGUI.Gold);

        if (padIcon != null)
        {
            float s = PixelGUI.Px(16f);
            PixelGUI.DrawSprite(new Rect(Mathf.Round(tab.center.x - s * 0.5f), tab.y + PixelGUI.Px(3f), s, s), padIcon);
        }
        else if (content != null)
        {
            var wasAlign = _footer.alignment;
            var wasColour = _footer.normal.textColor;
            _footer.alignment = TextAnchor.MiddleCenter;
            _footer.normal.textColor = PixelGUI.Gold;
            GUI.Label(new Rect(tab.x, tab.y, tab.width, tab.height - PixelGUI.Px(1f)), content, _footer);
            _footer.normal.textColor = wasColour;
            _footer.alignment = wasAlign;
        }
        else
        {
            // A down chevron in whole kit pixels: rows 7, 5, 3, 1 wide.
            float cx = tab.center.x, y = tab.y + PixelGUI.Px(10f);   // centred in the tab, above its gold rim
            for (int row = 0; row < 4; row++)
            {
                float rw = PixelGUI.Px(7f - row * 2f);
                PixelGUI.Fill(new Rect(Mathf.Round(cx - rw * 0.5f), y + PixelGUI.Px(row), rw, PixelGUI.Px(1f)),
                              PixelGUI.Gold);
            }
        }

        // The finger is bigger than the art: the hit area runs well past the tab on every side it can. A
        // button rather than a bare tap test so a mouse click counts too; it also keeps the stick and NPC
        // taps off it.
        var hit = new Rect(tab.x - PixelGUI.Px(10f), 0f, tab.width + PixelGUI.Px(20f), tab.height + PixelGUI.Px(10f));
        if (TouchTaps.Button(hit, GUIContent.none, GUIStyle.none)) RevealNow();
    }

    // The height one line of a style actually occupies, leading included.
    static float RowH(GUIStyle s) => s.fontSize + PixelGUI.Px(3f);

    static float Width(GUIStyle s, string text) =>
        string.IsNullOrEmpty(text) ? 0f : s.CalcSize(PixelGUI.TempContent(text)).x;

    static string Verb(WeekendActivity a)
    {
        if (a.IsOnTrack) return "get in";
        if (a.kind == ActivityKind.PitChallenge) return "take the challenge";
        if (ActivityKinds.IsFanDuty(a.kind)) return "start signing";
        if (ActivityKinds.IsSpectate(a.kind)) return "sit down and watch";
        if (ActivityKinds.IsMedia(a.kind)) return "take their questions";
        return "start";
    }

    static string Capitalise(string s) =>
        string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

    void EnsureStyles()
    {
        if (_title != null) return;

        // Left-aligned in a column beside the TRAVEL THERE button, and none of them wrapping: the panel sizes
        // itself to the longest line, so a long booking title makes a wider strip rather than a second line
        // drawn over the one beneath it.
        _title = new GUIStyle(PixelGUI.Heading)
        {
            alignment = TextAnchor.UpperLeft,
            wordWrap = false,
            clipping = TextClipping.Overflow,
        };
        _detail = new GUIStyle(PixelGUI.Data) { alignment = TextAnchor.UpperLeft, wordWrap = false };
        _footer = new GUIStyle(PixelGUI.Footer) { alignment = TextAnchor.UpperLeft, wordWrap = false };
    }
}
