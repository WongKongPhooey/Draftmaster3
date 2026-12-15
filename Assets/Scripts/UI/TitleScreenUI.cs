using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// The title screen, as drawn in the Iron Oval design file: wordmark and menu on a dark scrim over the
// title art, a blinking gold cursor on the selected row, scanlines over the lot.
//
// This is the binder half of the authored-canvas pattern — the layout is built once by
// Draftmaster > Art > Build Title Screen Scene and lives in the scene; this drives selection, the cursor
// blink and where each row goes. Nothing here creates UI.
//
// Rows whose destination isn't in the build settings draw disabled rather than silently doing nothing,
// so a half-wired menu reads as half-wired instead of broken.
public class TitleScreenUI : MonoBehaviour
{
    public enum Command
    {
        NewSeason,    // fresh weekend at newSeasonTrackId (or the first calendar track with a layout)
        Continue,     // straight back into the selected track, session as it stands
        Exhibition,   // one race, no practice or qualifying
        LoadScene,    // whatever is in sceneName
        NotWired,     // drawn disabled: a row the design has and the game hasn't yet
        // APPEND new commands, never insert: the scene file stores a row's command as the number above it,
        // so inserting one moves every row in TitleScreen.unity onto the wrong command.
        RestartDemo,  // wipe the save, then open a fresh career — the demo build's "start again"
        JoinCoop,     // open the join panel: drop into a friend's career as a second driver
        Tutorial,     // single race at Daytona in the #89 Cup car, with control prompts (TutorialRace)
    }

    [Serializable]
    public class Row
    {
        public string label = "CAREER";
        public Command command = Command.NotWired;
        [Tooltip("Scene loaded by the LoadScene command. Must be in the build settings.")]
        public string sceneName = "";

        [Header("Wired by the builder")]
        public TextMeshProUGUI labelText;
        [Tooltip("The kit's gold arrow. Shown on the selected row only; it blinks itself (IronOvalBlink).")]
        public GameObject cursor;
        public RectTransform rect;

        [NonSerialized] public bool available;
    }

    [Header("Menu")]
    public List<Row> rows = new();
    [Tooltip("Row selected when the screen opens.")]
    public int startIndex = 0;

    [Header("Wired by the builder")]
    public TextMeshProUGUI statusLabel;

    [Header("Row colours")]
    [Tooltip("The row under the cursor.")]
    public Color selectedRowColour = Color.white;
    [Tooltip("Every other row. White rather than the kit's dim grey: the menu sits over grass, not a dark plate.")]
    public Color rowColour = Color.white;

    [Header("Feel")]
    [Tooltip("Race scene loaded by the career / exhibition rows.")]
    public string raceSceneName = "RaceScene";
    [Tooltip("Opening round of the calendar: where a fresh career starts, and the fallback when the " +
             "saved track has no layout. Empty = the first calendar track that has geometry, which is " +
             "wherever the season's schedule happens to start.")]
    public string newSeasonTrackId = Draftmaster.Tracks.DemoCalendar.Opener;

    int _index;
    float _statusUntil;
    bool _loading;

    // How long a line of status copy stays up before it clears itself.
    const float StatusSeconds = 2.5f;

    // The line of copy under CONTINUE, authored in the scene as a child of the row. Found by name rather
    // than wired through the inspector, so the builder does not have to know about it and a scene that
    // hasn't got one simply draws no subtitle.
    const string SubtitleName = "Chapter";

    // Row indices sorted top-to-bottom by where the row actually sits on screen. The list is the wiring
    // and the column is the layout, and the two drift apart the moment a row is dragged up the menu in
    // the scene without the list following it — so DOWN means the next row down the screen, not the next
    // element of the list.
    int[] _order;

    void Start()
    {
        // Nothing else in a menu scene installs these, and the design puts the TV line over everything.
        IronOvalScanlines.Ensure();

        EnsureEventSystem();
        if (Mouse.current != null) _lastMouse = Mouse.current.position.ReadValue();

        RebuildOrder();     // the order the arrow keys walk the column in

        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            row.available = IsAvailable(row);
            ClearPointerTriggers(row);
        }

        InstallCursorBlinks();
        MatchLabelsToRows();

        // Back from a single race or an exhibition: the career's track, series and driver go back where
        // they were before the subtitle reads them or CAREER loads them.
        OneOffRacePrefs.Restore();
        TutorialRace.End();
        SingleRaceField.Clear();
        PlayerCarLivery.SingleRaceLivery = null;

        DrawContinueSubtitle();
        DrawVersion();
        _index = rows.Count == 0 ? 0 : Mathf.Clamp(startIndex, 0, rows.Count - 1);
        SetStatus("");
        Redraw();
    }

    // The selected row's arrow flashes; a solid one reads as a screenshot of a menu rather than a menu.
    //
    // The flash is a component on the cursor itself (IronOvalBlink), and TitleScreen.unity had it on two
    // rows out of seven — so the menu opened on a still arrow and only started blinking once the arrow
    // keys walked the selection down onto one of the two rows that still had one. The class used to be a
    // second one inside IronOvalUI.cs, which gave it no MonoScript of its own: a reference written into a
    // scene did not resolve on the way back in, and the component saved as a record with no field data
    // behind it. The editor shrugs that off. A player build does not — it crashed the first Windows build
    // on the title scene before a frame was drawn. It has its own file now (IronOvalBlink.cs).
    //
    // Building it at load stays the habit regardless: it costs nothing, and it is one less thing that has
    // to have survived a scene save.
    //
    // So the cursor is given its blink at load rather than trusted to have kept one. Which row shows a
    // cursor is still Redraw's business; this only makes sure that whichever one does, flashes.
    void InstallCursorBlinks()
    {
        foreach (var row in rows)
        {
            if (row == null || row.cursor == null) continue;
            if (row.cursor.GetComponent<IronOvalBlink>() == null) row.cursor.AddComponent<IronOvalBlink>();
        }
    }

    // The menu is clickable as well as walkable, and no menu scene authors an EventSystem — so this makes
    // one. Two things beyond "does it exist" have to be true or the mouse silently does nothing while the
    // keyboard keeps working, which reads as "clicking the row runs the wrong row": whatever EventSystem we
    // find has to be ENABLED (a carried-over one from a previous scene may not be), and its module has to
    // have actions bound.
    static void EnsureEventSystem()
    {
        var es = EventSystem.current;
        if (es == null) es = FindFirstObjectByType<EventSystem>();
        if (es == null)
            es = new GameObject("EventSystem", typeof(EventSystem)).GetComponent<EventSystem>();

        es.gameObject.SetActive(true);
        es.enabled = true;

        var module = es.GetComponent<InputSystemUIInputModule>();
        if (module == null) module = es.gameObject.AddComponent<InputSystemUIInputModule>();
        module.enabled = true;
        // A module added from script starts with no actions. Recent Input System versions bind the defaults
        // in OnEnable, older ones do not — asking for them outright costs nothing and covers both.
        if (module.actionsAsset == null) module.AssignDefaultActions();
    }

    // What a row DOES is its command; what the player reads is a TextMeshPro child authored in the scene.
    // Nothing kept the two in step, and they drifted: Row_NEW_SEASON was drawing the word "MULTIPLAYER"
    // while still running NewSeason, so the demo menu showed that word twice and the first one — the one
    // you reach first coming down the column — quietly started a career. Row_EXHIBITION was still drawing
    // "MASTER DRAFT" from the design file.
    //
    // The label field is the row's identity (the wiring tests match on it, and RenameRow moves label, text
    // and object name together), so it wins and the text is brought back to it. A drift is a scene bug
    // rather than something to route around silently, so it is also reported.
    void MatchLabelsToRows()
    {
        foreach (var row in rows)
        {
            if (row == null || row.labelText == null || string.IsNullOrEmpty(row.label)) continue;
            if (row.labelText.text == row.label) continue;

            Debug.LogWarning($"TitleScreenUI: the {row.command} row is labelled \"{row.label}\" but draws " +
                             $"\"{row.labelText.text}\" — showing the label. Fix {row.labelText.name} in " +
                             "TitleScreen.unity so the menu reads what it does.");
            row.labelText.text = row.label;
        }
    }

    // The menu is not the only thing on screen. CoopJoinPanel opens OVER the title screen and takes a
    // typed join code, and this menu walks on W/S and confirms on E/SPACE/ENTER — so a code with an S in
    // it moved the selection off MULTIPLAYER and the next E confirmed whatever it had landed on, which is
    // how typing a join code started a career of your own. The panel draws in IMGUI, which does not block
    // uGUI raycasts either, so the hover and click listeners have to stand down as well.
    static bool MenuInputBlocked => CoopJoinPanel.IsOpen;

    void Update()
    {
        if (_loading) return;
        if (MenuInputBlocked) return;

        PollPointer();

        var kb = Keyboard.current;
        if (kb != null)
        {
            if (kb.downArrowKey.wasPressedThisFrame || kb.sKey.wasPressedThisFrame) Step(1);
            if (kb.upArrowKey.wasPressedThisFrame || kb.wKey.wasPressedThisFrame) Step(-1);
            if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame
                || kb.spaceKey.wasPressedThisFrame || kb.eKey.wasPressedThisFrame) Confirm();
        }

        var pad = Gamepad.current;
        if (pad != null)
        {
            if (pad.dpad.down.wasPressedThisFrame) Step(1);
            if (pad.dpad.up.wasPressedThisFrame) Step(-1);
            if (pad.buttonSouth.wasPressedThisFrame) Confirm();
        }

        if (_statusUntil > 0f && Time.unscaledTime >= _statusUntil) SetStatus("");
    }

    // ------------------------------------------------------------------ selection

    void Step(int by)
    {
        if (rows.Count == 0) return;
        if (_order == null || _order.Length == 0) RebuildOrder();
        if (_order.Length == 0) return;

        int at = System.Array.IndexOf(_order, _index);
        if (at < 0) at = 0;
        _index = _order[(at + by + _order.Length) % _order.Length];
        Redraw();
    }

    // Sort the rows the way the eye reads them: highest on screen first. The list is the wiring and the
    // column is the layout, and the two drift apart the moment a row is dragged up the menu in the scene
    // without the list following it — so DOWN means the next row down the screen, not the next element of
    // the list. Rows with no rect sort to the bottom, which is the only sensible place for a row that
    // isn't drawn anywhere; ties keep list order.
    void RebuildOrder()
    {
        var order = new List<int>();
        for (int i = 0; i < rows.Count; i++)
        {
            if (rows[i] == null) continue;
            order.Add(i);
        }

        order.Sort((a, b) =>
        {
            int cmp = ScreenKey(rows[a]).CompareTo(ScreenKey(rows[b]));
            return cmp != 0 ? cmp : a.CompareTo(b);
        });
        _order = order.ToArray();
    }

    static float ScreenKey(Row row)
        => row.rect != null ? -row.rect.position.y : float.PositiveInfinity;

    void Select(int index)
    {
        if (MenuInputBlocked) return;
        if (index == _index || index < 0 || index >= rows.Count) return;
        _index = index;
        Redraw();
    }

    void Confirm()
    {
        if (MenuInputBlocked) return;
        if (_index < 0 || _index >= rows.Count) return;
        var row = rows[_index];

        if (!row.available)
        {
            SetStatus(row.command == Command.LoadScene && !string.IsNullOrEmpty(row.sceneName)
                ? $"{row.sceneName} isn't in the build settings yet."
                : "Not wired up yet.");
            return;
        }

        switch (row.command)
        {
            case Command.NewSeason:
                GameSession.CurrentMode = GameSession.Mode.SinglePlayer;   // career, after any single race
                string opener = OpeningTrack();
                if (string.IsNullOrEmpty(opener)) { SetStatus("No track has a layout yet."); return; }
                TrackSelection.StartWeekendAt(opener);
                // A new weekend opens in the paddock, not in the car — the sheet decides when the track
                // goes live.
                RaceWeekend.SessionLive = false;
                Load(raceSceneName);
                break;

            case Command.Continue:
                GameSession.CurrentMode = GameSession.Mode.SinglePlayer;
                if (!EnsureRaceableTrack()) return;
                // Quit mid-session last run: back into the car for the session the sheet had booked, not
                // whichever one the static happens to default to.
                WeekendDirector.ResumeRoutedSession();
                // Saved from the pause menu with a marker up: that marker is the one they come back to.
                SaveAnytime.RestoreMarker();
                // Booked into a session but not yet out for it: the player wakes in the motorhome, which is
                // where the session starts, so start it rather than asking them to walk out and back in.
                PitLaneStart.ArriveFromTitle = !RaceWeekend.SessionLive;
                Load(raceSceneName);
                break;

            case Command.Exhibition:
                // One race: skip the practice/qualifying half of the weekend — and the career around it.
                // Same mode the SINGLE RACE screen sets: driven start to finish, never on foot.
                GameSession.CurrentMode = GameSession.Mode.SingleRace;
                OneOffRacePrefs.Capture();   // SessionLive and (maybe) the track below are the career's keys
                if (!EnsureRaceableTrack()) return;
                RaceWeekend.Current = RaceWeekend.Session.Race;
                // No weekend around an exhibition: the session is live the moment the scene loads.
                RaceWeekend.SessionLive = true;
                Load(raceSceneName);
                break;

            case Command.LoadScene:
                Load(row.sceneName);
                break;

            // A code has to be typed, which a menu row cannot take — so the row opens the panel that can.
            case Command.JoinCoop:
                CoopJoinPanel.Open();
                break;

            // TUTORIAL (took RESTART DEMO's place, 2026-12-01): a single race at Daytona in the #89 Cup car,
            // picks made, with control prompts over the HUD. A one-off race, so the career is parked and put
            // back like any single race — nothing is wiped.
            case Command.Tutorial:
                string problem = TutorialRace.Start(raceSceneName);
                if (problem != null) { SetStatus(problem); return; }
                _loading = true;
                break;

            // No row runs this any more (TUTORIAL replaced it); it stays because the scene stores commands
            // by number. Draftmaster > Demo > Wipe Career Save does the same wipe from the editor.
            case Command.RestartDemo:
                StartFromDayOne();
                break;

            default:
                SetStatus("Not wired up yet.");
                break;
        }
    }

    // A fresh career from the first morning: no money, no stats, no championship, no quests, nobody met.
    void StartFromDayOne()
    {
        GameSession.CurrentMode = GameSession.Mode.SinglePlayer;
        string restartAt = OpeningTrack();
        if (string.IsNullOrEmpty(restartAt)) { SetStatus("No track has a layout yet."); return; }

        CareerReset.ClearAll();
        // After the wipe, not before: StartWeekendAt writes the selection the wipe would have eaten.
        TrackSelection.StartWeekendAt(restartAt);
        RaceWeekend.SessionLive = false;
        Load(raceSceneName);
    }

    void Load(string sceneName)
    {
        if (string.IsNullOrEmpty(sceneName) || !Application.CanStreamedLevelBeLoaded(sceneName))
        {
            SetStatus($"{sceneName} isn't in the build settings yet.");
            return;
        }
        _loading = true;
        LoadingScreen.Load(sceneName);
    }

    bool IsAvailable(Row row)
    {
        switch (row.command)
        {
            case Command.NotWired: return false;
            case Command.LoadScene: return !string.IsNullOrEmpty(row.sceneName)
                                        && Application.CanStreamedLevelBeLoaded(row.sceneName);
            // Joining loads no scene of its own — the host pulls us into theirs, whichever it is.
            case Command.JoinCoop: return true;
            default: return Application.CanStreamedLevelBeLoaded(raceSceneName);
        }
    }

    // The saved selection is only as good as whoever set it last — the travel map moves it to any circuit
    // on the map, and most of the calendar is still catalogue-only. The race scene builds its road from
    // that id, so both rows that resume an existing selection come through here rather than load a scene
    // with no track in it. False = nothing anywhere has a layout, and the status line says so.
    bool EnsureRaceableTrack()
    {
        if (TrackCatalog.HasGeometry(TrackSelection.CurrentId)) return true;

        string resume = OpeningTrack();
        if (string.IsNullOrEmpty(resume)) { SetStatus("No track has a layout yet."); return false; }
        TrackSelection.Select(resume);
        return true;
    }

    // Where a season starts: the configured track when it has a layout to race on, otherwise the first
    // one on the calendar that does. Both rows fall back through here, so neither can load the race scene
    // pointed at a track that is still just a row in the catalogue.
    string OpeningTrack()
    {
        if (!string.IsNullOrEmpty(newSeasonTrackId) && TrackCatalog.HasGeometry(newSeasonTrackId))
            return newSeasonTrackId;
        return FirstRaceableTrack();
    }

    // First calendar track with geometry — the fallback when the configured one has no layout yet.
    static string FirstRaceableTrack()
    {
        foreach (var row in TrackCatalog.All)
            if (row != null && TrackCatalog.HasGeometry(row.Name)) return row.Name;
        return null;
    }

    // ------------------------------------------------------------------ the build

    // The line over the logo says which build this is (the Player Settings version), not a fixed "EARLY ALPHA"
    // that never changed between them — so a screenshot or a bug report carries the version with it.
    const string VersionLabelName = "Eyebrow";

    void DrawVersion()
    {
        foreach (var root in gameObject.scene.GetRootGameObjects())
        {
            var label = FindLabel(root.transform, VersionLabelName);
            if (label == null) continue;
            label.text = "v" + BuildVersion.Display;
            return;
        }
    }

    static TextMeshProUGUI FindLabel(Transform t, string name)
    {
        if (t.name == name) return t.GetComponent<TextMeshProUGUI>();
        for (int i = 0; i < t.childCount; i++)
        {
            var hit = FindLabel(t.GetChild(i), name);
            if (hit != null) return hit;
        }
        return null;
    }

    // ------------------------------------------------------------------ where the career stands

    // The line under CONTINUE. It was placeholder copy from the design file — "CHAPTER 3 - 20/08/26" — and
    // said the same thing whatever the save held; it is the row's subtitle, so it says what the row will
    // actually do: the track the career is sat at, and which half-day of the weekend it picks up in.
    void DrawContinueSubtitle()
    {
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row == null || row.command != Command.Continue || row.rect == null) continue;

            var child = row.rect.Find(SubtitleName);
            var label = child != null ? child.GetComponent<TextMeshProUGUI>() : null;
            if (label != null) label.text = ContinueSubtitle();
        }
    }

    // "WATKINS GLEN - SAT AM": the venue, then the half-day the weekend sheet is on, uppercase like the
    // rest of the menu.
    //
    // The short name rather than the catalogue's full one, because "WATKINS GLEN INTERNATIONAL - SAT AM"
    // does not fit the row and the player thinks of the place by its short name anyway. The half-day is
    // dropped entirely when there has never been a save point — a fresh install still has a track to
    // continue at (see TrackSelection.CurrentId), and a day under it would be a lie about a career that has
    // not started.
    public static string ContinueSubtitle()
    {
        string venue = TrackCatalog.Nicify(TrackSelection.CurrentId);
        if (string.IsNullOrEmpty(venue)) return "";

        if (!CareerSave.Exists) return venue;
        return $"{venue} - {Draftmaster.Weekend.WeekendSlots.ShortLabel(ResumeSlot())}";
    }

    // The half-day CAREER will open in. The ledger only describes the weekend it was last pointed at; one
    // that has been reset since (NEXT WEEKEND, the travel map) has not been built yet and opens on Friday
    // morning, which is what WeekendLedger.EnsureWeekend will make it the moment the race scene loads.
    static Draftmaster.Weekend.WeekendSlot ResumeSlot()
    {
        return Draftmaster.Weekend.WeekendLedger.WeekendId == RaceWeekend.WeekendId
               && Draftmaster.Weekend.WeekendLedger.Series == Draftmaster.Weekend.SeriesCatalog.PlayerSeries
            ? Draftmaster.Weekend.WeekendLedger.CurrentSlot
            : Draftmaster.Weekend.WeekendSlot.FridayAM;
    }

    // ------------------------------------------------------------------ drawing

    void Redraw()
    {
        var theme = PixelUITheme.Instance;
        Color on = selectedRowColour;
        Color off = rowColour;
        Color dead = theme != null ? theme.plateLight : new Color(0.17f, 0.19f, 0.27f);

        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row.labelText != null)
                row.labelText.color = !row.available ? dead : (i == _index ? on : off);
            if (row.cursor != null) row.cursor.SetActive(i == _index);
        }
    }

    void SetStatus(string text)
    {
        if (statusLabel == null) return;
        statusLabel.text = text ?? "";
        _statusUntil = string.IsNullOrEmpty(text) ? 0f : Time.unscaledTime + StatusSeconds;
    }

    // Mouse: hovering a row selects it, clicking confirms — the same two states the keyboard drives, so there
    // is no separate pointer look to keep in sync. A finger is the same click without the hover.
    //
    // Read straight off the devices and hit-tested against the rows here, rather than through uGUI's
    // EventSystem. The EventTrigger route was wired correctly and still did nothing for a mouse in the
    // editor's Game view once a Device Simulator tab had been open (it switches the real mouse off — see
    // EditorPlayView, which now switches it back on), so a click on PC fell through while taps worked. A press and a
    // release on the same row is a click, so dragging off a row cancels it, as a button would.
    int _pressRow = -1;
    int _clickedFrame = -1;
    // Where the mouse was last seen: only a mouse that MOVES picks a row, so one resting over the menu when
    // the scene loads doesn't override the starting row.
    Vector2 _lastMouse;

    void PollPointer()
    {
        var mouse = Mouse.current;
        if (mouse != null)
        {
            Vector2 p = mouse.position.ReadValue();
            if (p != _lastMouse)
            {
                _lastMouse = p;
                int over = RowAt(p);
                if (over >= 0) Select(over);
            }
            if (mouse.leftButton.wasPressedThisFrame) _pressRow = RowAt(p);
            if (mouse.leftButton.wasReleasedThisFrame) Release(RowAt(p));
        }

        var touch = Touchscreen.current;
        if (touch != null)
        {
            var finger = touch.primaryTouch;
            Vector2 p = finger.position.ReadValue();
            if (finger.press.wasPressedThisFrame) _pressRow = RowAt(p);
            if (finger.press.wasReleasedThisFrame) Release(RowAt(p));
        }
    }

    void Release(int row)
    {
        int pressed = _pressRow;
        _pressRow = -1;
        if (row < 0 || row != pressed) return;
        // A click in the Device Simulator can arrive as both a mouse and a touch release in one frame.
        if (_clickedFrame == Time.frameCount) return;
        _clickedFrame = Time.frameCount;
        Select(row);
        Confirm();
    }

    // The row under a screen point, or -1.
    int RowAt(Vector2 screen)
    {
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (row == null || row.rect == null || !row.rect.gameObject.activeInHierarchy) continue;
            var canvas = row.rect.GetComponentInParent<Canvas>();
            Camera cam = canvas != null && canvas.rootCanvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.rootCanvas.worldCamera : null;
            if (RectTransformUtility.RectangleContainsScreenPoint(row.rect, screen, cam)) return i;
        }
        return -1;
    }

    // Scenes saved while the menu was hooked through EventTriggers still carry them. Emptied, so a click
    // can't be answered twice (once there, once by PollPointer) on a setup where that route does work.
    static void ClearPointerTriggers(Row row)
    {
        if (row.rect == null) return;
        var trigger = row.rect.GetComponent<EventTrigger>();
        if (trigger != null) trigger.triggers.Clear();
    }
}
