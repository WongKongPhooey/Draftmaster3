using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Draftmaster.Audio;
using Draftmaster.Sim;
using Draftmaster.Controls;

// OPTIONS: the screen behind the title menu's last row.
//
// WHY THIS EXISTS. OPTIONS had been a NotWired placeholder since the title screen was drawn — the house
// style for "the design has this and the game hasn't yet" — so pressing it said "Not wired up yet." The
// only settings screen in the project is Assets/Menus/Settings.unity, which belongs to the previous
// iteration: legacy sliders bound to a legacy scene, not in the build, and nothing like the Iron Oval kit
// the current menus are drawn in. So this is a new screen rather than a wire to that one.
//
// WHAT IS ON IT. The player's name, in two boxes. Everywhere in the game that says who the player is —
// the garage plate, the timing tower, every {playerfirst} an NPC speaks — reads one saved career name, and
// until now the only things that ever wrote it were SINGLE RACE (which copies whichever roster driver you
// picked) and the demo's opening. There was no way to simply be called your own name.
//
// And CAREER MODE: how much of the race weekend a career plays — FULL, MINIMAL (your sessions plus the team
// meetings that shape the car) or DRIVING ONLY. The rules are Draftmaster.Weekend.CareerModes; this row only
// cycles the setting. It is on the CAREER page with RESTART DEMO, which wipes the career and starts it again from
// the first morning (CareerRestart) - behind a page that asks first, with the cursor on "no".
//
// WHY THE UI IS BUILT IN CODE. Same reason as SingleRaceUI: a generated scene's serialised listeners do
// not survive a save in this project, so a menu that wires itself in Start is the durable half of the
// authored-canvas pattern. It uses the same kit helpers the authored screens do, so it matches them.
//
// And SOUND: a second page of levels, one per part of the mix — MASTER, ENGINES, EFFECTS, CROWD and PHONE.
// The rules are Draftmaster.Audio.SoundMix, the saved values SoundVolumes; this page only moves them. It is a
// page rather than more rows because the 640x360 sheet has no room for them.
//
// The row list below is where a future setting goes — add a MenuRow and it gets navigation, drawing and
// the cursor for nothing.
public class OptionsUI : MonoBehaviour
{
    [Tooltip("Scene the BACK row and ESC return to. Must be in the build settings.")]
    public string titleSceneName = "TitleScreen";

    // What a row does when it is confirmed.
    enum RowKind
    {
        Text,   // opens for typing: ENTER edits, ENTER again saves, ESC puts it back
        Choice, // one of a fixed set: ENTER / tap / right steps forward, left steps back
        Page,   // opens another page of rows
        Action, // does something there and then: ENTER / tap
        Back,   // leaves the screen (or, on a sub-page, goes back to the first)
    }

    // Which sheet of rows is up.
    enum Page { Main, Career, Restart, Sound, AI }

    class MenuRow
    {
        public string label;
        public RowKind kind;
        public int maxLength = PlayerDriverNameLimit;
        public Func<string> read;           // what is saved now, "" when nothing is
        public Action<string> write;        // called once, on save
        public string emptyHint = "";       // drawn instead of a blank value
        public Action<int> step;            // Choice rows: move the setting by +1 / -1
        public Func<string> describe;       // Choice rows: one line under the row about the current value
        public Action cycle;                // Choice rows: what ENTER / a tap does, when it isn't step(+1)
        public Page opens;                  // Page rows: the page to show
        public Func<string> run;            // Action rows: null when it worked, else why not
        public string hint;                 // drawn in the footer while this row is selected
        public string heading;              // a section title drawn above this row
        public float gapBefore;             // extra design pixels above the row

        public TextMeshProUGUI describeText;

        public TextMeshProUGUI labelText;
        public TextMeshProUGUI valueText;
        public Image cursor;
    }

    // PlayerDriver lives in the same assembly, but naming its constant in a field initialiser above reads
    // worse than one alias here.
    const int PlayerDriverNameLimit = PlayerDriver.MaxNameHalfLength;

    readonly List<MenuRow> _rows = new();
    Page _page = Page.Main;
    RectTransform _pageRoot;    // everything BuildChrome draws, so a page change can throw it away
    int _index;
    int _editing = -1;      // row being typed into, -1 when just walking the menu
    string _buffer = "";
    bool _loading;

    TextMeshProUGUI _preview;
    TextMeshProUGUI _help;
    int _helpVersion = -1;
    TextMeshProUGUI _status;
    float _statusUntil;

    // The caret's flash, matched to the kit's cursor blink (0.45s on, 0.45s off).
    const float BlinkPeriod = 0.9f;

    void Start()
    {
        IronOvalScanlines.Ensure();
        if (EventSystem.current == null)
            new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));

        BuildRows();
        BuildChrome();
        Redraw();
    }

    // Typed characters arrive as text events rather than as keys, so that a keyboard layout the game has
    // never heard of still spells names correctly. Subscribed for the life of the screen and ignored while
    // nothing is being edited — the same shape CoopJoinPanel's code field uses.
    void OnEnable()
    {
        if (Keyboard.current != null) Keyboard.current.onTextInput += OnTextInput;
    }

    void OnDisable()
    {
        if (Keyboard.current != null) Keyboard.current.onTextInput -= OnTextInput;
    }

    // ------------------------------------------------------------------ what is on the sheet

    void BuildRows()
    {
        _rows.Clear();
        if (_page == Page.Career) { BuildCareerRows(); return; }
        if (_page == Page.Restart) { BuildRestartRows(); return; }
        if (_page == Page.Sound) { BuildSoundRows(); return; }
        if (_page == Page.AI) { BuildAIRows(); return; }

        _rows.Add(new MenuRow
        {
            label = "First Name",
            kind = RowKind.Text,
            emptyHint = "(not set)",
            read = () => PlayerDriver.FirstName,
            write = value => PlayerDriver.SetCareerName(value, PlayerDriver.LastName),
        });

        _rows.Add(new MenuRow
        {
            label = "Last Name",
            kind = RowKind.Text,
            emptyHint = "(not set)",
            read = () => PlayerDriver.LastName,
            write = value => PlayerDriver.SetCareerName(PlayerDriver.FirstName, value),
        });

        _rows.Add(new MenuRow
        {
            label = "Career",
            kind = RowKind.Page,
            read = () => Draftmaster.Weekend.CareerModes.Label(Draftmaster.Weekend.CareerModes.Current),
            opens = Page.Career,
        });

        _rows.Add(new MenuRow
        {
            label = "Sound",
            kind = RowKind.Page,
            read = () => "Master  " + SoundMix.Format(SoundVolumes.Percent(SoundChannel.Master)),
            opens = Page.Sound,
        });

        _rows.Add(new MenuRow
        {
            label = "AI Drivers",
            kind = RowKind.Page,
            read = () => "Strength  " + AIDifficultyRules.Format(AIDifficulty.StrengthPercent),
            opens = Page.AI,
        });

        _rows.Add(new MenuRow { label = "Back", kind = RowKind.Back });
    }

    void BuildCareerRows()
    {
        _rows.Add(new MenuRow
        {
            label = "Career Mode",
            kind = RowKind.Choice,
            read = () => Draftmaster.Weekend.CareerModes.Label(Draftmaster.Weekend.CareerModes.Current),
            describe = () => Draftmaster.Weekend.CareerModes.Describe(Draftmaster.Weekend.CareerModes.Current),
            step = dir =>
            {
                var now = Draftmaster.Weekend.CareerModes.Current;
                Draftmaster.Weekend.CareerModes.Current = dir >= 0
                    ? Draftmaster.Weekend.CareerModes.Next(now)
                    : Draftmaster.Weekend.CareerModes.Previous(now);
                // The weekend's sheet is cached across scene loads; the next one built must use the new mode.
                WeekendDirector.Invalidate();
            },
        });

        _rows.Add(new MenuRow
        {
            label = "Restart Demo",
            kind = RowKind.Page,
            gapBefore = 26f,
            hint = "Deletes your career and starts it again from the first morning.",
            opens = Page.Restart,
        });

        _rows.Add(new MenuRow { label = "Back", kind = RowKind.Back });
    }

    // "No" first: the cursor opens on it, so a second press of the button that got here changes nothing.
    void BuildRestartRows()
    {
        _rows.Add(new MenuRow { label = "No, keep my career", kind = RowKind.Back, hint = "Nothing changes." });

        _rows.Add(new MenuRow
        {
            label = "Yes, delete it and restart",
            kind = RowKind.Action,
            hint = "Starts again from the first morning.",
            run = () =>
            {
                string problem = CareerRestart.Start();
                _loading = problem == null;
                return problem;
            },
        });
    }

    // One row per part of the mix. Left / right move a level a step and stop at the ends; ENTER and a tap go
    // up a step and round from full to OFF, so a phone can reach every level.
    void BuildSoundRows()
    {
        foreach (var channel in SoundMix.All)
        {
            var c = channel;
            _rows.Add(new MenuRow
            {
                label = SoundMix.Label(c),
                kind = RowKind.Choice,
                hint = SoundMix.Describe(c),
                read = () => SoundMix.Format(SoundVolumes.Percent(c)),
                step = dir => SoundVolumes.SetPercent(c, SoundMix.Step(SoundVolumes.Percent(c), dir)),
                cycle = () => SoundVolumes.SetPercent(c, SoundMix.Cycle(SoundVolumes.Percent(c))),
            });
        }

        _rows.Add(new MenuRow { label = "Back", kind = RowKind.Back, gapBefore = 26f });
    }

    // NR2003's two sliders. Read when a track loads and when a driver is put in a car, so a change counts from the next
    // session on.
    void BuildAIRows()
    {
        _rows.Add(new MenuRow
        {
            label = "AI Strength",
            kind = RowKind.Choice,
            hint = "How fast the field is, on top of each track's calibration.",
            read = () => AIDifficultyRules.Format(AIDifficulty.StrengthPercent),
            describe = () => AIDifficultyRules.DescribeStrength(AIDifficulty.StrengthPercent),
            step = dir => AIDifficulty.StrengthPercent = AIDifficultyRules.StepStrength(AIDifficulty.StrengthPercent, dir),
            cycle = () => AIDifficulty.StrengthPercent = AIDifficultyRules.CycleStrength(AIDifficulty.StrengthPercent),
        });

        _rows.Add(new MenuRow
        {
            label = "AI Aggression",
            kind = RowKind.Choice,
            gapBefore = 22f,
            hint = "How readily the AI go for a gap and hold their line.",
            read = () => AIDifficultyRules.Format(AIDifficulty.AggressionPercent),
            describe = () => AIDifficultyRules.DescribeAggression(AIDifficulty.AggressionPercent),
            step = dir => AIDifficulty.AggressionPercent = AIDifficultyRules.StepAggression(AIDifficulty.AggressionPercent, dir),
            cycle = () => AIDifficulty.AggressionPercent = AIDifficultyRules.CycleAggression(AIDifficulty.AggressionPercent),
        });

        // No Controls row (Steer / Lanes) any more, 2026-12-18: Auto is the lanes and Manual is steering, chosen in the
        // car with the AUTO button (DriveModeController).

        _rows.Add(new MenuRow { label = "Back", kind = RowKind.Back, gapBefore = 26f });
    }

    // Swap the sheet: new rows, new chrome, cursor on `index`.
    void ShowPage(Page page, int index)
    {
        _page = page;
        BuildRows();
        _index = Mathf.Clamp(index, 0, _rows.Count - 1);
        if (_pageRoot != null) Destroy(_pageRoot.gameObject);
        _pageRoot = null;
        BuildChrome();
        SetStatus("");
        Redraw();
    }

    // ------------------------------------------------------------------ input

    void Update()
    {
        if (_loading) return;

        var kb = Keyboard.current;

        // The help line names the keys of whichever device was touched last.
        if (_helpVersion != InputGlyphs.Version) { _helpVersion = InputGlyphs.Version; Redraw(); }

        if (_editing >= 0)
        {
            EditKeys(kb);
            if (_editing >= 0) PollOnScreenKeyboard();
            Redraw();       // the caret flashes, so this row is redrawn every frame while it is open
            return;
        }

        NavKeys(kb, Gamepad.current);
        if (_statusUntil > 0f && Time.unscaledTime >= _statusUntil) SetStatus("");
    }

    void NavKeys(Keyboard kb, Gamepad pad)
    {
        if (kb != null)
        {
            if (kb.downArrowKey.wasPressedThisFrame || kb.sKey.wasPressedThisFrame) Move(1);
            if (kb.upArrowKey.wasPressedThisFrame || kb.wKey.wasPressedThisFrame) Move(-1);
            if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame
                || kb.spaceKey.wasPressedThisFrame || kb.eKey.wasPressedThisFrame) { Confirm(); return; }
            if (kb.escapeKey.wasPressedThisFrame || kb.backspaceKey.wasPressedThisFrame) { Back(); return; }
            if (kb.rightArrowKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame) Step(1);
            if (kb.leftArrowKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame) Step(-1);
        }

        if (pad != null)
        {
            if (pad.dpad.down.wasPressedThisFrame) Move(1);
            if (pad.dpad.up.wasPressedThisFrame) Move(-1);
            if (PadInput.Control(pad, PadBindings.Confirm).wasPressedThisFrame) { Confirm(); return; }
            if (PadInput.Control(pad, PadBindings.Back).wasPressedThisFrame) { Back(); return; }
            if (pad.dpad.right.wasPressedThisFrame) Step(1);
            if (pad.dpad.left.wasPressedThisFrame) Step(-1);
        }
    }

    // Left / right on a Choice row. Anything else ignores them.
    void Step(int dir)
    {
        if (_index < 0 || _index >= _rows.Count) return;
        var row = _rows[_index];
        if (row.kind != RowKind.Choice || row.step == null) return;
        row.step(dir);
        SetStatus($"{row.label}: {(row.read != null ? row.read() : "")}");
        Redraw();
    }

    // While a name is open, the keyboard belongs to the name: no row moves, nothing loads a scene, and
    // the only three keys that mean anything are the two that close it and the one that rubs out.
    void EditKeys(Keyboard kb)
    {
        // A pad cannot type, but it must be able to get back out of a name it opened: confirm keeps what is
        // there, back puts it back.
        if (PadInput.WasPressed(PadBindings.Back)) { CancelEdit(); return; }
        if (PadInput.WasPressed(PadBindings.Confirm)) { CommitEdit(); return; }

        if (kb == null) return;

        if (kb.escapeKey.wasPressedThisFrame) { CancelEdit(); return; }
        if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame) { CommitEdit(); return; }
        if (kb.backspaceKey.wasPressedThisFrame && _buffer.Length > 0)
            _buffer = _buffer.Substring(0, _buffer.Length - 1);
    }

    // A phone types through the OS keyboard, opened when the field opens. Whatever it holds is the field,
    // put through the same character rules as typed keys.
    readonly OnScreenKeyboard _osk = new();

    void PollOnScreenKeyboard()
    {
        if (!_osk.Open) return;
        string typed = _osk.Text;
        if (typed != null) _buffer = Filtered(typed, _rows[_editing].maxLength);
        switch (_osk.Poll())
        {
            case OnScreenKeyboard.Result.Done: CommitEdit(); break;
            case OnScreenKeyboard.Result.Cancelled: CancelEdit(); break;
        }
    }

    static string Filtered(string typed, int maxLength)
    {
        var sb = new System.Text.StringBuilder();
        foreach (char c in typed)
        {
            if (!IsNameChar(c)) continue;
            if (sb.Length == 0 && c == ' ') continue;
            if (sb.Length >= maxLength) break;
            sb.Append(c);
        }
        return sb.ToString();
    }

    // A tap or click on a row: a name field opens for typing (or, already open, is saved); BACK leaves.
    void TapRow(int i)
    {
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
        if (_loading || i < 0 || i >= _rows.Count) return;
        if (_editing >= 0)
        {
            bool same = _editing == i;
            if (_rows[i].kind == RowKind.Back) { CancelEdit(); Back(); return; }
            CommitEdit();
            if (same) return;
        }
        _index = i;
        Confirm();
    }

    void OnTextInput(char c)
    {
        if (_editing < 0 || _editing >= _rows.Count) return;
        if (!IsNameChar(c)) return;
        if (_buffer.Length == 0 && c == ' ') return;                 // no leading space
        if (_buffer.Length >= _rows[_editing].maxLength) return;
        _buffer += c;
    }

    // What a name may be made of. Letters of any alphabet, plus the three marks real surnames use — a
    // space (De La Rosa), a hyphen (Hulkenberg-Smith) and an apostrophe (O'Ward). Everything else,
    // including every control character the text stream carries, is dropped.
    static bool IsNameChar(char c) => char.IsLetter(c) || c == ' ' || c == '-' || c == '\'';

    void Move(int by)
    {
        if (_rows.Count == 0) return;
        _index = (_index + by + _rows.Count) % _rows.Count;
        Redraw();
    }

    void Confirm()
    {
        if (_index < 0 || _index >= _rows.Count) return;
        var row = _rows[_index];

        switch (row.kind)
        {
            case RowKind.Text:
                _editing = _index;
                _buffer = row.read != null ? row.read() : "";
                _osk.Show(_buffer, row.maxLength);
                SetStatus("");
                Redraw();
                break;

            case RowKind.Choice:
                if (row.cycle == null) { Step(1); break; }
                row.cycle();
                SetStatus($"{row.label}: {(row.read != null ? row.read() : "")}");
                Redraw();
                break;

            case RowKind.Page:
                ShowPage(row.opens, 0);
                break;

            case RowKind.Action:
                string problem = row.run?.Invoke();
                if (problem != null) SetStatus(problem);
                break;

            case RowKind.Back:
                Back();
                break;
        }
    }

    void CommitEdit()
    {
        var row = _rows[_editing];
        _editing = -1;
        _osk.Hide();

        string cleaned = PlayerDriver.CleanNameHalf(_buffer);
        _buffer = "";
        row.write?.Invoke(cleaned);

        // The paddock resolves the player's name once per scene and keeps it; this one has not reloaded,
        // so tell it the answer changed rather than wait for the next scene to ask again.
        DialogueNames.Refresh();

        string full = PlayerDriver.CareerName;
        SetStatus(full.Length > 0 ? $"Saved — {full}" : "Name cleared.");
        Redraw();
    }

    void CancelEdit()
    {
        _editing = -1;
        _buffer = "";
        _osk.Hide();
        SetStatus("Left as it was.");
        Redraw();
    }

    void Back()
    {
        // A sub-page's BACK (and ESC) goes back to the page it came from, cursor on the row that opened it.
        if (_page != Page.Main)
        {
            var from = _page;
            ShowPage(from == Page.Restart ? Page.Career : Page.Main, 0);
            int at = _rows.FindIndex(r => r.kind == RowKind.Page && r.opens == from);
            if (at >= 0) { _index = at; Redraw(); }
            return;
        }

        if (string.IsNullOrEmpty(titleSceneName) || !Application.CanStreamedLevelBeLoaded(titleSceneName))
        {
            SetStatus($"{titleSceneName} isn't in the build settings.");
            return;
        }
        _loading = true;
        SceneManager.LoadScene(titleSceneName);
    }

    // ------------------------------------------------------------------ drawing

    void Redraw()
    {
        var theme = PixelUITheme.Instance;

        for (int i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            bool selected = i == _index;
            bool editing = i == _editing;

            if (row.cursor != null) row.cursor.gameObject.SetActive(selected && !editing);
            if (row.labelText != null)
                row.labelText.color = editing ? theme.gold : selected ? theme.text : theme.textDisabled;

            if (row.valueText == null) continue;

            if (editing)
            {
                bool on = Mathf.Repeat(Time.unscaledTime, BlinkPeriod) < BlinkPeriod * 0.5f;
                row.valueText.text = _buffer + (on ? "_" : " ");
                row.valueText.color = theme.gold;
            }
            else
            {
                string value = row.read != null ? row.read() : "";
                bool empty = string.IsNullOrEmpty(value);
                row.valueText.text = empty ? row.emptyHint
                                   : row.kind == RowKind.Choice && selected ? $"<  {value}  >" : value;
                row.valueText.color = empty ? theme.plateLight : selected ? theme.text : theme.textDim;
            }
        }

        foreach (var row in _rows)
            if (row.describeText != null && row.describe != null) row.describeText.text = row.describe();

        if (_preview != null && _page != Page.Main)
        {
            // A sub-page's footer says what the selected row covers.
            var at = _index >= 0 && _index < _rows.Count ? _rows[_index] : null;
            _preview.text = at?.hint ?? "";
            _preview.color = theme.plateLight;
        }
        else if (_preview != null)
        {
            string full = PlayerDriver.CareerName;
            _preview.text = full.Length > 0
                ? "On the car:  " + full
                : "Nobody has named you yet.";
            _preview.color = full.Length > 0 ? theme.gold : theme.plateLight;
        }

        if (_help != null)
        {
            string ok = InputGlyphs.Label("Enter", PadBindings.Confirm);
            string back = InputGlyphs.Label("Esc", PadBindings.Back);
            _help.text = InputGlyphs.UsingTouch
                ? (_editing >= 0 ? "Type a name     Tap the Row Again  Save" : "Tap a row to change it")
                : _editing >= 0
                ? $"Type a Name     {ok}  Save     {back}  Cancel"
                : InputGlyphs.UsingGamepad
                    ? $"D-Pad  Move / Change     {ok}  Change     {back}  Back"
                    : "Arrows  Move / Change     Enter  Change     Esc  Back";
        }
    }

    void SetStatus(string message)
    {
        if (_status == null) return;
        _status.text = message ?? "";
        _statusUntil = string.IsNullOrEmpty(message) ? 0f : Time.unscaledTime + 3f;
    }

    // ------------------------------------------------------------------ chrome

    void BuildChrome()
    {
        var theme = PixelUITheme.Instance;

        var canvas = GetComponentInChildren<Canvas>();
        if (canvas == null)
        {
            var go = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            go.transform.SetParent(transform, false);
            canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;

            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(640f, 360f);   // the project's pixel canvas grid
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
        }

        // Everything below hangs off one page object, so ShowPage can throw a page away whole.
        var pageGo = new GameObject(_page + "Page", typeof(RectTransform));
        pageGo.transform.SetParent(canvas.transform, false);
        _pageRoot = (RectTransform)pageGo.transform;
        Stretch(_pageRoot);
        var root = _pageRoot;

        var backdrop = new GameObject("Backdrop", typeof(Image)).GetComponent<Image>();
        backdrop.transform.SetParent(root, false);
        backdrop.color = theme.ink;
        Stretch((RectTransform)backdrop.transform);

        var title = IronOvalUI.Label(root, "Title", "Options", IronOvalUI.Role.Header, theme.text);
        Place((RectTransform)title.transform, new Vector2(0f, 1f), new Vector2(24f, -20f),
              new Vector2(400f, 28f), TextAlignmentOptions.TopLeft);

        var (heading, about) = _page switch
        {
            Page.Career => ("Career", "How much of the weekend you play, and starting again."),
            Page.Restart => ("Restart Demo", "Deletes your name, money, results and quests for good. Settings stay."),
            Page.Sound => ("Sound", "How loud each part of the mix is. Off silences it."),
            Page.AI => ("AI Drivers", "How hard the field races you."),
            _ => ("Driver", "What the spotter, the crew and the timing tower call you."),
        };
        var section = IronOvalUI.Label(root, "Section", heading, IronOvalUI.Role.HeaderSmall, theme.gold);
        section.characterSpacing = 4f;
        Place((RectTransform)section.transform, new Vector2(0f, 1f), new Vector2(24f, -56f),
              new Vector2(560f, 12f), TextAlignmentOptions.TopLeft);

        // The one page whose line has to be read: a tap on "yes" acts at once, so a phone never sees that row's hint.
        var blurb = IronOvalUI.Label(root, "Blurb", about, IronOvalUI.Role.Body,
                                     _page == Page.Restart ? theme.text : theme.plateLight);
        Place((RectTransform)blurb.transform, new Vector2(0f, 1f), new Vector2(24f, -74f),
              new Vector2(560f, 18f), TextAlignmentOptions.TopLeft);

        float gap = 0f;
        for (int i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            gap += row.gapBefore;
            float y = -108f - i * 24f - gap;

            if (!string.IsNullOrEmpty(row.heading))
            {
                var head = IronOvalUI.Label(root, $"Heading_{i}", row.heading, IronOvalUI.Role.HeaderSmall, theme.gold);
                head.characterSpacing = 4f;
                head.raycastTarget = false;
                Place((RectTransform)head.transform, new Vector2(0f, 1f), new Vector2(24f, y + 16f),
                      new Vector2(560f, 12f), TextAlignmentOptions.TopLeft);
            }

            // The row's hit area, under its text, so a tap or click anywhere along it works (a phone has no
            // Enter). The text on top is told not to catch the ray.
            var hit = new GameObject($"Hit_{i}", typeof(RectTransform), typeof(Image), typeof(Button));
            hit.transform.SetParent(root, false);
            hit.GetComponent<Image>().color = Color.clear;
            Place((RectTransform)hit.transform, new Vector2(0f, 1f), new Vector2(20f, y + 2f),
                  new Vector2(600f, 22f), TextAlignmentOptions.TopLeft);
            var hitButton = hit.GetComponent<Button>();
            hitButton.transition = Selectable.Transition.None;
            hitButton.navigation = new Navigation { mode = Navigation.Mode.None };
            int index = i;
            hitButton.onClick.AddListener(() => TapRow(index));

            row.cursor = IronOvalUI.Cursor(root, $"Cursor_{i}");
            Place((RectTransform)row.cursor.transform, new Vector2(0f, 1f), new Vector2(26f, y - 4f),
                  new Vector2(10f, 12f), TextAlignmentOptions.Left);

            row.labelText = IronOvalUI.Label(root, $"Row_{i}", row.label, IronOvalUI.Role.Body,
                                             theme.textDisabled);
            Place((RectTransform)row.labelText.transform, new Vector2(0f, 1f), new Vector2(44f, y),
                  new Vector2(220f, 20f), TextAlignmentOptions.TopLeft);
            row.cursor.raycastTarget = false;
            row.labelText.raycastTarget = false;

            if (row.kind == RowKind.Back || row.kind == RowKind.Action) continue;

            row.valueText = IronOvalUI.Label(root, $"Value_{i}", "", IronOvalUI.Role.Body, theme.textDim);
            Place((RectTransform)row.valueText.transform, new Vector2(0f, 1f), new Vector2(270f, y),
                  new Vector2(346f, 20f), TextAlignmentOptions.TopLeft);
            row.valueText.raycastTarget = false;

            if (row.describe == null) continue;
            // The line under a choice saying what the current value means. It takes the space the next row's
            // gap leaves for it.
            row.describeText = IronOvalUI.Label(root, $"Describe_{i}", "", IronOvalUI.Role.Body, theme.plateLight);
            Place((RectTransform)row.describeText.transform, new Vector2(0f, 1f), new Vector2(44f, y - 18f),
                  new Vector2(572f, 16f), TextAlignmentOptions.TopLeft);
            row.describeText.raycastTarget = false;
        }

        _preview = IronOvalUI.Label(root, "Preview", "", IronOvalUI.Role.Body, theme.gold);
        Place((RectTransform)_preview.transform, new Vector2(0f, 0f), new Vector2(24f, 64f),   // a line lower than it was, for the SOUND row
              new Vector2(560f, 20f), TextAlignmentOptions.BottomLeft);

        _status = IronOvalUI.Label(root, "Status", "", IronOvalUI.Role.Body, theme.text);
        Place((RectTransform)_status.transform, new Vector2(0f, 0f), new Vector2(24f, 44f),
              new Vector2(560f, 18f), TextAlignmentOptions.BottomLeft);

        _help = IronOvalUI.Label(root, "Help", "", IronOvalUI.Role.Body, theme.plateLight);
        Place((RectTransform)_help.transform, new Vector2(0f, 0f), new Vector2(24f, 22f),
              new Vector2(560f, 18f), TextAlignmentOptions.BottomLeft);
    }

    static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = Vector2.zero;
        rect.offsetMax = Vector2.zero;
    }

    // Anchor to a corner and offset in design pixels, so the layout holds at any window size.
    static void Place(RectTransform rect, Vector2 anchor, Vector2 offset, Vector2 size,
                      TextAlignmentOptions alignment)
    {
        rect.anchorMin = rect.anchorMax = anchor;
        rect.pivot = new Vector2(0f, anchor.y);
        rect.anchoredPosition = offset;
        rect.sizeDelta = size;

        var text = rect.GetComponent<TMP_Text>();
        if (text != null)
        {
            text.alignment = alignment;
            text.enableWordWrapping = false;
            text.overflowMode = TextOverflowModes.Overflow;
        }
    }
}
