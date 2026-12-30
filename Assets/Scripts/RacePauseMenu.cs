using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using Draftmaster.Controls;

// Pause menu for the spline-based race scenes. Esc freezes time and opens a small centred panel
// with the driving-aid toggles (racing line), a resume button and the way back to the title.
// Self-bootstraps like HandlingTuner so no scene wiring is needed; it only arms itself in scenes that
// have a TrackBuilder (i.e. actual race/practice scenes, not the menus).
//
// Drawn with the Iron Oval kit (PixelGUI): the frozen race goes behind the deep dither scrim rather than
// a black wash, so it still reads as the thing being paused, and the panel is the same framed plate the
// rest of the UI uses.
public class RacePauseMenu : MonoBehaviour
{
    public static RacePauseMenu Instance { get; private set; }
    public static bool IsPaused { get; private set; }

    public Key toggleKey = Key.Escape;
    [Tooltip("Scene the QUIT TO TITLE button loads. Falls back to build index 0 when it isn't in the build settings.")]
    public string titleSceneName = "TitleScreen";

    bool _inRaceScene;
    float _pollTimer;
    float _prevTimeScale = 1f;
    GUIStyle _title, _toggle, _choice;
    float _stylesScale;         // what EnsureStyles last built them for
    bool _stylesHandheld;

    // On a phone or tablet the rows open out towards this height (kit px) as far as the screen has room, so a thumb
    // finds the one it wants (HandheldType.RowHeight).
    const float ThumbRow = 28f;
    const float ScreenMargin = 8f;    // clear above and below the panel when they do
    const float CheckBox = 12f;       // the handheld tick box (DrawToggle)

    // The co-op row's memory of the attempt it is watching: whether the launcher was busy last frame, and
    // until when the row should be reporting that the last attempt failed.
    bool _coopWasBusy;
    float _coopFailedUntil;

    // How long "COULDN'T OPEN" stays on the row before it goes back to offering. Long enough to be read
    // on the way back from a several-second wait, short enough not to outlive the player's next try.
    const float FailureSeconds = 8f;

    // SAVE GAME answers on its own row: SAVED (and what the marker was) until this unscaled time.
    float _savedUntil;
    string _savedWhat = "";
    const float SavedSeconds = 2.5f;

    // The pad's cursor: which row the confirm button presses. None while the menu is being driven by the mouse.
    // Rows are steered in Update and pressed there too, never inside an IMGUI pass (see the note below).
    enum PadRow { None, RacingLine, OvalLanes, MiniMap, SwingCamera, DebugStats, EndSession, SaveGame, Coop, QuitToTitle, Resume }
    PadRow _padFocus;
    readonly System.Collections.Generic.List<PadRow> _padRows = new();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (Instance != null) return;
        var go = new GameObject("RacePauseMenu");
        DontDestroyOnLoad(go);
        go.AddComponent<RacePauseMenu>();
    }

    void Awake()
    {
        useGUILayout = false;   // No GUILayout here: skip IMGUI's layout pass - half the OnGUI calls and the GUILayout garbage each frame (profiled 2026-12-17).
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }

    void OnDestroy()
    {
        if (Instance != this) return;
        if (IsPaused) Resume(); // never leave the game frozen if this object dies
        Instance = null;
    }

    void Update()
    {
        TrackCoopAttempt();

        _pollTimer -= Time.unscaledDeltaTime;
        if (_pollTimer <= 0f)
        {
            _pollTimer = 0.5f;
            // The loaded package answers this without looking through the scene; only an authored track
            // (a legacy scene with its builder in it) needs the search.
            bool inRace = TrackPackage.ActiveTrack != null || FindAnyObjectByType<TrackBuilder>() != null;
            if (!inRace && IsPaused) Resume(); // scene changed out from under a pause
            _inRaceScene = inRace;
        }

        if (!_inRaceScene) return;
        // The phone owns Escape while it's up: the first press puts it away, not the game on hold.
        if (PhoneUI.IsOpen) return;
        if (Keyboard.current != null && toggleKey != Key.None && Keyboard.current[toggleKey].wasPressedThisFrame)
        {
            if (IsPaused) Resume();
            else Pause();
        }
        // The pad's Menu / Options button does the same, and its back button closes the menu again. Not while
        // the weekend sheet or a conversation is up: those are what the pad is talking to.
        else if (!WeekendModal.AnyOpen && !NPCInteractable.AnyConversationActive && !DialogueChoiceUI.IsOpen)
        {
            if (PadInput.WasPressed(PadBindings.Pause))
            {
                if (IsPaused) Resume();
                else Pause();
                PadInput.Consume();
            }
            else if (IsPaused && PadInput.WasPressed(PadBindings.Back))
            {
                Resume();
                PadInput.Consume();
            }
            else if (IsPaused) PadNavigate();
        }
    }

    // The rows a pad can land on, in the order they are drawn. Mirrors OnGUI's own conditions.
    void BuildPadRows()
    {
        _padRows.Clear();
        _padRows.Add(PadRow.RacingLine);
        if (OvalLaneOverlay.Available) _padRows.Add(PadRow.OvalLanes);
        _padRows.Add(PadRow.MiniMap);
        _padRows.Add(PadRow.SwingCamera);
        _padRows.Add(PadRow.DebugStats);
        if (EndSessionLabel != null) _padRows.Add(PadRow.EndSession);
        if (SaveAnytime.CanSave) _padRows.Add(PadRow.SaveGame);
        var launcher = NetworkLauncher.Instance;
        var coop = CoopRowState(launcher != null && launcher.Busy, Coop.Active, Coop.IsGuest, Coop.GuestPresent,
                                launcher != null && !string.IsNullOrEmpty(launcher.JoinCode),
                                Time.unscaledTime < _coopFailedUntil);
        if (coop == CoopRow.Offer || coop == CoopRow.Retry) _padRows.Add(PadRow.Coop);
        _padRows.Add(PadRow.QuitToTitle);
        _padRows.Add(PadRow.Resume);
    }

    void PadNavigate()
    {
        BuildPadRows();
        int step = PadInput.VerticalStep();
        if (step != 0)
        {
            int i = _padRows.IndexOf(_padFocus);
            // First push from a mouse-driven menu lands on RESUME, the row a pad player most likely wants.
            i = i < 0 ? _padRows.IndexOf(PadRow.Resume) : (i + step + _padRows.Count) % _padRows.Count;
            _padFocus = _padRows[i];
        }
        else if (!_padRows.Contains(_padFocus)) _padFocus = PadRow.None;

        if (_padFocus == PadRow.None || !PadInput.WasPressed(PadBindings.Confirm)) return;
        PadInput.Consume();
        switch (_padFocus)
        {
            case PadRow.RacingLine: RacingLineDisplay.Visible = !RacingLineDisplay.Visible; break;
            case PadRow.OvalLanes: OvalLaneOverlay.Visible = !OvalLaneOverlay.Visible; break;
            case PadRow.MiniMap: TrackMiniMap.Visible = !TrackMiniMap.Visible; break;
            case PadRow.SwingCamera: CameraViewMode.Swinging = !CameraViewMode.Swinging; break;
            case PadRow.DebugStats: DebugStatsOverlay.Visible = !DebugStatsOverlay.Visible; break;
            case PadRow.EndSession: EndSession(); break;
            case PadRow.SaveGame: SaveGame(); break;
            case PadRow.Coop: HostCoop(); break;
            case PadRow.QuitToTitle: QuitToTitle(); break;
            case PadRow.Resume: Resume(); break;
        }
    }

    // Practice and qualifying end through their own director; a race ends through the race director, which
    // classifies the field where it stands.
    static string EndSessionLabel => PracticeDirector.PauseMenuExitLabel ?? RaceDirector.PauseMenuExitLabel;

    void EndSession()
    {
        var practice = PracticeDirector.PauseMenuExitLabel != null ? PracticeDirector.Instance : null;
        var race = practice == null ? RaceDirector.Instance : null;
        Resume();
        if (practice != null) practice.StartRace();
        else if (race != null) race.EndRaceNow();
    }

    // The pad's cursor, just left of the row it would press.
    void PadCursor(PadRow row, Rect r)
    {
        if (_padFocus != row || !InputGlyphs.UsingGamepad) return;
        PixelGUI.DrawCursor(new Rect(r.x - PixelGUI.Px(9f), r.y, r.width, r.height), PixelGUI.Px(8f));
    }

    // Pause or resume from something that isn't a key or a pad button: the touch controls' pause button.
    // Same rules as Esc — only in a race scene, and not while the phone has the screen.
    public static bool CanPause => Instance != null && Instance._inRaceScene && !PhoneUI.IsOpen;

    public static void TogglePause()
    {
        var menu = Instance;
        if (menu == null || !menu._inRaceScene || PhoneUI.IsOpen) return;
        if (IsPaused) menu.Resume();
        else menu.Pause();
    }

    void Pause()
    {
        if (IsPaused) return;
        IsPaused = true;
        _padFocus = InputGlyphs.UsingGamepad ? PadRow.Resume : PadRow.None;
        _prevTimeScale = Time.timeScale > 0f ? Time.timeScale : 1f;
        Time.timeScale = 0f;
        AudioListener.pause = true;
    }

    void Resume()
    {
        if (!IsPaused) return;
        IsPaused = false;
        Time.timeScale = _prevTimeScale;
        AudioListener.pause = false;
    }

    // Save Anytime: the career as it stands, with the objective marker that is up right now (SaveAnytime).
    void SaveGame()
    {
        _savedWhat = SaveAnytime.Save();
        _savedUntil = Time.unscaledTime + SavedSeconds;
    }

    // Out of the weekend and back to the front of the game. Unpause first: loading a scene with time
    // frozen leaves the next one frozen too, since nothing there knows a pause was ever on.
    void QuitToTitle()
    {
        // A phone turned upright for the swing camera turns back first, with the menu still up; the title is
        // a landscape scene and must not be built mid-turn.
        if (DriveOrientationController.HoldSceneChangeForLandscape(QuitToTitle)) return;

        Resume();
        // Walking out of a race is the closest thing this game has to closing a save file, so it is dated:
        // the title screen the player lands on says where they were and when, under CONTINUE.
        CareerSave.Stamp();

        // Quitting a career ends the co-op session it was being played in. The launcher and its
        // NetworkManager are DontDestroyOnLoad, so without this the host walks out of the weekend and
        // arrives at the title screen STILL hosting: GameSession.CurrentMode is CoopCareer, the old join
        // code is still live, and pressing MULTIPLAYER cannot join anyone because NGO refuses to start a
        // client on a NetworkManager that is already a server. Leave() tears all of that down before the
        // scene load, and is harmless when there was never a session.
        if (NetworkLauncher.Instance != null) NetworkLauncher.Instance.Leave();
        if (Application.CanStreamedLevelBeLoaded(titleSceneName)) LoadingScreen.Load(titleSceneName);
        else LoadingScreen.Load(0);   // the title is the first scene in the build list
    }

    void OnGUI()
    {
        if (!IsPaused) return;
        using var big = PixelGUI.MustRead();   // a size up on a phone or tablet, as every prompt is
        EnsureStyles();

        // The frozen race sits under the kit's scrim, not a flat black wash: still legible, clearly halted.
        PixelGUI.Scrim();

        // Every row is sized from the face it is drawn in, and the plate from the rows. The toggles are set
        // in the data face (16px cell) with the skin's check-box padding around it, while LineH is a line
        // of the display face (Silkscreen, 8px cell) — laying the toggles out on LineH packed a 16px face
        // plus padding into a 10px row, so the top of the menu came out clipped and piled onto itself.
        const float margin = 10f;
        float inset = PixelGUI.Px(4f) + PixelGUI.Px(margin);   // PanelContent's frame + margin, per side
        // Wide enough for the longest tab label — which only bites on a phone, where buttons are set in the
        // bigger dialogue face.
        float w = Mathf.Max(PixelGUI.Px(200f), PixelGUI.SnapUp(
            PixelGUI.TabStyle.CalcSize(PixelGUI.TempContent("Couldn't Open — Retry")).x + PixelGUI.Px(8f) + inset * 2f));
        // The co-op and save rows' messages are in the data face on a phone (RowText), and this is the longest.
        if (PixelGUI.Handheld)
            w = Mathf.Max(w, PixelGUI.SnapUp(RowText.CalcSize(PixelGUI.TempContent(GuestText)).x + inset * 2f));
        float gap = PixelGUI.Px(4f);
        float headingH = PixelGUI.Heading.fontSize;
        float toggleH = Mathf.Max(PixelGUI.LineH,
                                  PixelGUI.SnapUp(_toggle.CalcHeight(PixelGUI.TempContent("  Racing line"), w - inset * 2f)));
        float tabH = PixelGUI.MenuButtonH;   // same plate height as the buttons below
        float buttonH = PixelGUI.MenuButtonH;

        // What is on the panel right now. END SESSION only appears while a booked session is running, and the
        // steer-buttons toggle only on a phone; counted here from the same conditions the drawing below uses.
        bool lanesRow = OvalLaneOverlay.Available;   // oval only: the two AI lanes (Docs/Oval-Lanes.md)
        int toggles = (TouchDriveControls.TouchPlatform ? 5 : 4) + (lanesRow ? 1 : 0);
        int tabs = (EndSessionLabel != null ? 2 : 1)   // [end], co-op
                   + (SaveAnytime.CanSave ? 1 : 0);                        // [save]
        float PanelH() => headingH + gap * 3f                               // title, rule
                          + toggles * toggleH + gap * 2f                    // toggles, then a breather
                          + tabs * (tabH + gap)
                          + gap                                             // clear of the last tab's shadow
                          + buttonH * 2f + gap
                          + inset * 2f;
        // A phone's rows share out whatever height is left over, up to a thumb's worth each.
        float spare = Screen.height - PixelGUI.Px(ScreenMargin * 2f) - PanelH();
        int rows = toggles + tabs + 2;
        toggleH = HandheldType.RowHeight(PixelGUI.Handheld, toggleH, PixelGUI.Px(ThumbRow), spare, rows);
        tabH = buttonH = HandheldType.RowHeight(PixelGUI.Handheld, buttonH, PixelGUI.Px(ThumbRow), spare, rows);
        float h = PanelH();
        float x = Mathf.Round((Screen.width - w) * 0.5f);
        float y = Mathf.Max(0f, Mathf.Round((Screen.height - h) * 0.5f));

        PixelGUI.Panel(new Rect(x, y, w, h), focused: true);

        var content = PixelGUI.PanelContent(new Rect(x, y, w, h), margin);
        float row = tabH;
        float cy = content.y;

        GUI.Label(new Rect(content.x, cy, content.width, headingH), "Paused", _title);
        cy += headingH + gap;
        PixelGUI.Rule(content.x, cy, content.width);
        cy += gap * 2f;

        bool line = RacingLineDisplay.Visible;
        PadCursor(PadRow.RacingLine, new Rect(content.x, cy, content.width, toggleH));
        bool newLine = DrawToggle(new Rect(content.x, cy, content.width, toggleH), line, "  Racing line");
        if (newLine != line) RacingLineDisplay.Visible = newLine;
        cy += toggleH;

        if (lanesRow)
        {
            bool lanes = OvalLaneOverlay.Visible;
            PadCursor(PadRow.OvalLanes, new Rect(content.x, cy, content.width, toggleH));
            bool newLanes = DrawToggle(new Rect(content.x, cy, content.width, toggleH), lanes, "  Oval lanes");
            if (newLanes != lanes) OvalLaneOverlay.Visible = newLanes;
            cy += toggleH;
        }

        bool map = TrackMiniMap.Visible;
        PadCursor(PadRow.MiniMap, new Rect(content.x, cy, content.width, toggleH));
        bool newMap = DrawToggle(new Rect(content.x, cy, content.width, toggleH), map, "  Mini-map");
        if (newMap != map) TrackMiniMap.Visible = newMap;
        cy += toggleH;

        // Which camera the race is watched from, named for how it is held: Landscape is the fixed view the game
        // has always had; Portrait is the swing camera, the whole picture turned round to sit behind the car
        // (and a phone stood upright for it). The row names the view in use and a tap flips it. Switching
        // either way is smooth, so it can be tried mid-race without the view snapping.
        bool swing = CameraViewMode.Swinging;
        var viewRect = new Rect(content.x, cy, content.width, toggleH);
        PadCursor(PadRow.SwingCamera, viewRect);
        if (TouchTaps.Button(viewRect, swing ? "  View: Portrait" : "  View: Landscape", _choice))
            CameraViewMode.Swinging = !swing;
        cy += toggleH;

        // FPS, frame time and the 1% / 10% lows in a corner of the screen (DebugStatsOverlay).
        bool stats = DebugStatsOverlay.Visible;
        PadCursor(PadRow.DebugStats, new Rect(content.x, cy, content.width, toggleH));
        bool newStats = DrawToggle(new Rect(content.x, cy, content.width, toggleH), stats, "  Debug stats");
        if (newStats != stats) DebugStatsOverlay.Visible = newStats;
        cy += toggleH;

        // Phone only: steer with left/right buttons rather than the slider. No pad row — the touch controls
        // are put away while a pad is in use, so there is nothing for a pad to switch.
        if (TouchDriveControls.TouchPlatform)
        {
            bool buttons = TouchDriveControls.SteerButtons;
            bool newButtons = DrawToggle(new Rect(content.x, cy, content.width, toggleH), buttons, "  Steer buttons");
            if (newButtons != buttons) TouchDriveControls.SteerButtons = newButtons;
            cy += toggleH;
        }
        cy += gap * 2f;

        // The weekend timetable lives on the phone (SCHEDULE): one schedule screen, not two. Side quests are
        // picked up from the people in the paddock (QuestGiverNPC), not from a board in this menu.

        // Handing a booked practice or qualifying session back to the timetable. This used to be a red
        // button parked over the corner of the windscreen for the whole session; here it is out of the
        // way until the player actually wants it, and it is the only exit a routed session has.
        string endLabel = EndSessionLabel;
        if (endLabel != null)
        {
            PadCursor(PadRow.EndSession, new Rect(content.x, cy, content.width, row));
            if (PixelGUI.Tab(new Rect(content.x, cy, content.width, row), endLabel, false)) EndSession();
            cy += row + gap;
        }

        // Save Anytime. Pressed, the row says so for a moment — and which marker was kept, since that is the
        // one CONTINUE brings back. Career only: a single race has nothing to come back to.
        if (SaveAnytime.CanSave)
        {
            var saveRect = new Rect(content.x, cy, content.width, row);
            PadCursor(PadRow.SaveGame, saveRect);
            if (Time.unscaledTime < _savedUntil)
            {
                var was = GUI.color;
                GUI.color = PixelGUI.Gold;
                // Named only when it fits: a label too wide for its rect is dropped whole, not clipped.
                string saved = string.IsNullOrEmpty(_savedWhat) ? "  Saved" : "  Saved · " + _savedWhat;
                if (RowText.CalcSize(PixelGUI.TempContent(saved)).x > saveRect.width) saved = "  Saved";
                GUI.Label(saveRect, saved, RowText);
                GUI.color = was;
            }
            else if (PixelGUI.Tab(saveRect, "Save Game", false)) SaveGame();
            cy += row + gap;
        }

        // Co-op lives here rather than on the title screen because "open my career to a friend" only means
        // anything once there IS a career to open — the host keeps playing exactly where they are and the
        // guest is pulled to them. The join half is on the title screen, where an arriving guest starts.
        PadCursor(PadRow.Coop, new Rect(content.x, cy, content.width, row));
        DrawCoopRow(new Rect(content.x, cy, content.width, row));
        cy += row + gap;

        float resumeY = content.yMax - buttonH;
        // The way back to the front of the game. Without it a race is a one-way trip and the only exit
        // from the demo is stopping play mode.
        PadCursor(PadRow.QuitToTitle, new Rect(content.x, resumeY - buttonH - gap, content.width, buttonH));
        PadCursor(PadRow.Resume, new Rect(content.x, resumeY, content.width, buttonH));
        if (PixelGUI.Button(new Rect(content.x, resumeY - buttonH - gap, content.width, buttonH), "Quit to Title"))
            QuitToTitle();
        if (PixelGUI.Button(new Rect(content.x, resumeY, content.width, buttonH), "Resume")) Resume();
    }

    // What the co-op row says, given the state around it. Split out of the drawing so the order of the
    // states is a rule that can be asserted rather than a shape buried in an IMGUI pass.
    //
    // `busy` comes first deliberately: it is the only one of these that is true the instant the player
    // clicks, and the click is the thing the row has to answer.
    public enum CoopRow { Offer, Retry, Opening, Guest, GuestConnected, Code }

    public static CoopRow CoopRowState(bool busy, bool active, bool isGuest, bool guestPresent,
                                       bool hasCode, bool failed)
    {
        if (busy) return CoopRow.Opening;
        if (!active) return failed ? CoopRow.Retry : CoopRow.Offer;
        if (isGuest) return CoopRow.Guest;
        if (guestPresent) return CoopRow.GuestConnected;
        return hasCode ? CoopRow.Code : CoopRow.Opening;
    }

    // Working dots that count 1-2-3. A static "Opening…" and a hung game look identical, and opening a
    // session is long enough (UGS sign-in, then a Relay allocation) for the difference to matter.
    static string WorkingDots()
    {
        int n = 1 + Mathf.FloorToInt(Time.unscaledTime * 2.5f) % 3;
        return new string('.', n);
    }

    // One row, and every state it can be in. The join code is the point of the waiting state — it is what
    // the host reads out to their friend.
    //
    // Opening a session is several seconds of UGS sign-in and Relay allocation before one thing about the
    // game changes, and none of that used to reach this row: the tab still read PLAY WITH A FRIEND, so a
    // press that had in fact registered looked like a press that had missed, and the row only admitted to
    // working once the mode flipped at the far end of sign-in. The launcher's Busy flag is set
    // synchronously inside the click, so the very next repaint can say the work is under way — and a
    // failure puts the tab back with the reason on it rather than silently reverting to the offer.
    void DrawCoopRow(Rect r)
    {
        var launcher = NetworkLauncher.Instance;
        string code = launcher != null ? launcher.JoinCode : null;

        switch (CoopRowState(launcher != null && launcher.Busy, Coop.Active, Coop.IsGuest, Coop.GuestPresent,
                             !string.IsNullOrEmpty(code), Time.unscaledTime < _coopFailedUntil))
        {
            case CoopRow.Offer:
                if (PixelGUI.Tab(r, "Play with a Friend", false)) HostCoop();
                break;

            case CoopRow.Retry:
                // Still a tab, still clickable: the player's next move after a failed open is to try it
                // again, and a label they cannot press is a dead end.
                if (PixelGUI.Tab(r, "Couldn't Open — Retry", false)) HostCoop();
                break;

            case CoopRow.Opening:
                GUI.Label(r, "  Opening" + WorkingDots(), RowText);
                break;

            case CoopRow.Guest:
                GUI.Label(r, GuestText, PixelGUI.Handheld ? PixelGUI.DataDim : PixelGUI.LabelDim);
                break;

            case CoopRow.GuestConnected:
                GUI.Label(r, "  Friend connected", RowText);
                break;

            case CoopRow.Code:
                // Gold, because this is the one thing on the panel the player has to read out loud.
                var was = GUI.color;
                GUI.color = PixelGUI.Gold;
                GUI.Label(r, $"  Code  {code}", RowText);
                GUI.color = was;
                break;
        }
    }

    // Race scenes carry no NetworkLauncher — hosting co-op happens from inside a career, so make one.
    void HostCoop()
    {
        _coopFailedUntil = 0f;      // a fresh attempt, not the last one's result
        var launcher = NetworkLauncher.Instance != null
            ? NetworkLauncher.Instance
            : new GameObject("NetworkLauncher").AddComponent<NetworkLauncher>();
        launcher.HostCoop();
    }

    // Did the attempt we were watching end without a session? The launcher drops Busy either way and puts
    // the mode back to single player when it throws, so "was busy, isn't now, and co-op is not on" is the
    // failure — and the row says so for a few seconds instead of quietly offering the same tab again.
    //
    // Watched here rather than in OnGUI because IMGUI runs several event passes per frame and none of them
    // is a good place to keep a clock.
    void TrackCoopAttempt()
    {
        bool busy = NetworkLauncher.Instance != null && NetworkLauncher.Instance.Busy;
        if (_coopWasBusy && !busy && !Coop.Active) _coopFailedUntil = Time.unscaledTime + FailureSeconds;
        _coopWasBusy = busy;
    }

    const string GuestText = "  In your friend's weekend";

    // A row that says something rather than offering a button. The small label face is too small to read in the hand,
    // so a phone or tablet has it in the face the buttons are set in.
    static GUIStyle RowText => PixelGUI.Handheld ? PixelGUI.Data : PixelGUI.Label;

    // One setting. Unity's own check box is a fixed 13 screen pixels, a speck on a phone's glass, so a phone or
    // tablet has one drawn at the menu's scale; the desktop keeps the skin's.
    bool DrawToggle(Rect r, bool on, string label)
    {
        if (!PixelGUI.Handheld) return TouchTaps.Toggle(r, on, label, _toggle);
        // IMGUI skips a style's `on` colours when it has no background, so the lit label is the choice row's style.
        bool result = TouchTaps.Toggle(r, on, label, on ? _choice : _toggle);
        float size = PixelGUI.Pt(CheckBox);
        var box = new Rect(Mathf.Round(r.x), Mathf.Round(r.y + (r.height - size) * 0.5f), size, size);
        PixelGUI.Fill(box, PixelGUI.PlateDeep);
        PixelGUI.Frame(box, on ? PixelGUI.Gold : PixelGUI.TextDim);
        if (on)
        {
            float inset = PixelGUI.Pt(3f);
            PixelGUI.Fill(new Rect(box.x + inset, box.y + inset, size - inset * 2f, size - inset * 2f), PixelGUI.Gold);
        }
        return result;
    }

    // Only the toggle needs building by hand: it is the one control here that draws Unity's own check box,
    // so it takes the kit's font and colours rather than a kit sprite.
    void EnsureStyles()
    {
        // Again when the scale changes: a window resized, or the editor moved between Game view and Simulator.
        if (_title != null && _stylesScale == PixelGUI.Scale && _stylesHandheld == PixelGUI.Handheld) return;
        _stylesScale = PixelGUI.Scale;
        _stylesHandheld = PixelGUI.Handheld;
        _title = new GUIStyle(PixelGUI.Heading) { alignment = TextAnchor.MiddleCenter };
        if (PixelGUI.Handheld)
        {
            // The kit's row face with room kept for the box DrawToggle draws, and none of the skin's own.
            _choice = new GUIStyle(PixelGUI.Data) { padding = new RectOffset(PixelGUI.Pt(CheckBox), 0, 0, 0) };
            _toggle = new GUIStyle(_choice);
            _toggle.normal.textColor = _toggle.hover.textColor = PixelGUI.TextDim;
            _toggle.active.textColor = _toggle.focused.textColor = PixelGUI.TextDim;
            return;
        }
        _toggle = new GUIStyle(GUI.skin.toggle)
        {
            font = PixelGUI.Theme != null ? PixelGUI.Theme.imguiFont : null,
            fontSize = PixelGUI.Pt(16),
        };
        _toggle.normal.textColor = PixelGUI.TextDim;
        _toggle.onNormal.textColor = PixelGUI.Text;
        _toggle.hover.textColor = PixelGUI.Text;
        _toggle.onHover.textColor = PixelGUI.Text;

        // A two-way choice (the view row) laid out like a toggle row — same face and padding, so its text lines
        // up with the toggles' — but with no check box, since the label itself says which way it is set.
        _choice = new GUIStyle(_toggle);
        foreach (var state in new[] { _choice.normal, _choice.onNormal, _choice.hover, _choice.onHover,
                                      _choice.active, _choice.onActive, _choice.focused, _choice.onFocused })
        {
            state.background = null;
#if UNITY_EDITOR
            // Editor-only API (retina @2x backgrounds); not in the player, where background alone is enough.
            state.scaledBackgrounds = new Texture2D[0];
#endif
            state.textColor = PixelGUI.Text;
        }
    }
}
