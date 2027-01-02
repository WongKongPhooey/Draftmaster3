using System.Collections.Generic;
using Draftmaster.Controls;
using Draftmaster.Data;
using Draftmaster.Sim;
using Draftmaster.Tracks;
using Draftmaster.Weekend;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

// SINGLE RACE: pick a track, a championship and a car, set the race up, then go racing. Four screens in one scene, built to the
// race-flow design handoff (Designs/draftmaster3_race_flow_unity_handoff: README.md, data.json and the
// track/series/car_select_{pc,mobile} references).
//
// WHY THIS EXISTS. Until it did, the only way to race a track other than the reference one was an editor window,
// and the title screen's since-removed NEW SEASON row overwrote that choice. With 38 venues built, "that track,
// that series, that car" is the difference between a test build and a game.
//
// WHY ONE SCENE AND NOT THREE. Back-navigation is a screen swap rather than a scene load, so no step smuggles its
// answer through PlayerPrefs: the choices live in fields and are only committed when RACE is pressed on the last
// screen. Backing out changes nothing, which is what a cancel should do.
//
// WHY THE UI IS BUILT IN CODE. The screens are grids of generated tiles (38 tracks, a variable field), so the rows
// have to be generated whatever happens; and a generated scene's button listeners do not survive a save in this
// project, so a screen that wires itself at runtime is the more durable option.
//
// THE DESIGN, AND WHERE IT IS READ FROM:
//  * Shared shell: 35 px header bar (title, slate context, BACK with an ESC keycap), a grid of tiles that scrolls
//    under it, 34 px footer with key hints (none on a phone) on the left and "9 / 17" + the red
//    confirm button on the right. Both bars are sized off the screen on a phone, as the race's touch controls are
//    (HandheldType.BarRatio). Tiles: idle = panel fill + 3 px line outline; selected = panel-sel + 3 px gold
//    outline + 4 px ink hard shadow + a blinking gold cursor; PC hover lifts the fill.
//  * Track tile: blueprint art box with the layout traced off the track's own spline (RaceFlowArt), type tag
//    (ROAD / STREET / OVAL / DIRT), length chip, name and town. Filters ALL / ROAD / OVAL / DIRT in the header.
//  * Series tile: the series' colour in 135° stripes under its champion's car (its code in Pixelify Bold until
//    one is drawn — RaceFlow.SeriesCarSprites), kind tag, field chip,
//    name and "48 entered" / "No field entered".
//  * Car tile: asphalt slot with the livery at native 64x32, the player's car tagged YOU, surname, #number in
//    red and the team.
//  * Canvas: Constant Pixel Size at a whole-number factor (RaceFlow.ScaleFactor), a half step on a phone
//    (PhoneScaleFactor); PC tiles 4 x 140 / cars
//    6 x 92, phone 5 x 150 / 7 x 100, fewer when the canvas is narrower.
//  * Tapping a tile selects it; tapping the selected tile again (or the confirm button) moves on.
//  * Race settings (not in the handoff; built from the same parts): the car picked, the team-mates the player can
//    take over in the race (TeamSwitchController), which sessions to run (race only, qualifying too, or practice as
//    well - RaceFormatRules), how much of the real distance to run and whether in stages
//    (RaceLengthRules; stages greyed out and off under 20%), and the AI difficulty for this race, 50-100% in 5% steps
//    (RaceDifficultyRules). Up / down picks a setting, left / right changes it, or tap. Difficulty only changes the AI.
public class SingleRaceUI : MonoBehaviour
{
    public enum Step { Track, Series, Car, Settings }
    public enum Setting { Sessions, Length, Stages, Difficulty }

    [Tooltip("Scene the flow ends in. Must be in the build settings.")]
    public string raceSceneName = "RaceScene";
    [Tooltip("Scene the BACK option returns to from the first step.")]
    public string titleSceneName = "TitleScreen";

    // ------------------------------------------------------------------ design tokens (README "Colours")

    static class Pal
    {
        public static readonly Color Ink = RaceFlowArt.Hex(0x05060a);
        public static readonly Color Bg = RaceFlowArt.Hex(0x0d0f16);
        public static readonly Color Bar = RaceFlowArt.Hex(0x1b2030);
        public static readonly Color Panel = RaceFlowArt.Hex(0x182136);
        public static readonly Color PanelSel = RaceFlowArt.Hex(0x243a5e);
        public static readonly Color PanelHover = RaceFlowArt.Hex(0x1b2840);
        public static readonly Color Line = RaceFlowArt.Hex(0x2c3145);
        public static readonly Color Cream = RaceFlowArt.Hex(0xf4ead7);
        public static readonly Color Sand = RaceFlowArt.Hex(0xb9ae9a);
        public static readonly Color Slate = RaceFlowArt.Hex(0x8b93ad);
        public static readonly Color Gold = RaceFlowArt.Hex(0xe8b13c);
        public static readonly Color RedText = RaceFlowArt.Hex(0xe0604a);
        public static readonly Color ChipOff = RaceFlowArt.Hex(0x12141c);
        public static readonly Color KeyInk = RaceFlowArt.Hex(0x12141c);
        public static readonly Color DarkInk = RaceFlowArt.Hex(0x0b0c11);
        public static readonly Color Ink80 = RaceFlowArt.Hex(0x05060a, 0xcc);
    }

    // Layout per platform (design LAYOUT table).
    struct Layout
    {
        public float tile, tileGap; public int tileCols;
        public float car, carGap; public int carCols;
        public float footer;
    }

    static readonly Layout PcLayout = new() { tile = 140, tileGap = 10, tileCols = 4, car = 92, carGap = 8, carCols = 6, footer = 34 };
    static readonly Layout PhoneLayout = new() { tile = 150, tileGap = 10, tileCols = 5, car = 100, carGap = 8, carCols = 7, footer = 34 };

    // The design's boxes are border-box: the header is 35 px in all, 32 of bar over a 3 px ink rule, and the
    // footer's 34 includes its 2 px top rule. (The design's are 30 and 28; the game's 26 px button needs more.)
    const float HeaderH = 32f, HeaderBorder = 3f, GridPadY = 8f, Row = 16f;
    const float BlinkPeriod = 0.9f;

    // ------------------------------------------------------------------ state

    Step _step = Step.Track;
    RaceFlow.TrackFilter _filter = RaceFlow.TrackFilter.All;
    string _trackId;                          // highlighted / chosen track
    Draftmaster.Data.Series _series;          // chosen series
    int _seriesIndex = -1;                    // highlighted series
    int _carIndex = -1;                       // highlighted car
    Driver _driver;
    bool _loading, _opened;
    int _difficulty = -1;                     // race settings: held here, saved only when RACE is pressed
    int _length = -1;                         // share of the real distance, %
    bool _stages = true;                      // as picked; StagesOn is what the race gets
    RaceFormat _format;                       // race only, qualifying too, or the full weekend
    Setting _setting = Setting.Sessions;      // the one left / right changes
    List<Driver> _mates = new();              // race settings: the chosen car's team-mates

    // Option sources.
    readonly List<Track> _allTracks = new();
    readonly List<Track> _tracks = new();     // after the filter
    List<Draftmaster.Data.Series> _allSeries = new();
    readonly List<int> _seriesField = new();
    List<Driver> _drivers = new();
    string _carset;

    int _index;
    int _cols = 1;

    // ------------------------------------------------------------------ built UI

    Canvas _canvas;
    CanvasScaler _scaler;
    RectTransform _root;          // the current screen, rebuilt per step
    RectTransform _viewport, _content;
    ScrollRect _scroll;
    TextMeshProUGUI _title, _status;
    readonly List<Tile> _tiles = new();
    float _statusUntil;
    string _chromeKey;
    Layout _L;
    float _W, _H;                 // canvas size in design px
    float _barScale = 1f;         // the header and footer bars' size over the rest of the canvas's (HandheldType.BarRatio)

    // Canvas px the header takes off the top of the screen, and the footer off the bottom.
    float HeaderSpace => Mathf.Ceil((HeaderH + HeaderBorder) * _barScale - 0.01f);
    float FooterSpace => Mathf.Ceil(_L.footer * _barScale - 0.01f);

    TMP_FontAsset _mono, _silk, _pixelify;
    float _pixelifySize = 30f;

    class Tile
    {
        public RectTransform rect;
        public Image shadow, ring, fill, cursor;
        public RawImage layout;
        public Texture idleArt, selectedArt;
        public TextMeshProUGUI tag, chip, name, sub, code, codeShadow, number;
        public string nameIdle, nameSelected;
        public float nameX;
        public bool hovered;
        public bool open = true;  // series: has a field
        public bool unbuilt;      // track: not built yet (RaceFlow.IsAuthored) - greyed out
    }

    // ------------------------------------------------------------------ what the screen shows (tests)

    public Step CurrentStep => _step;
    public string StepName => _step.ToString();
    public int OptionCount => _step switch
    {
        Step.Track => _tracks.Count, Step.Series => _allSeries.Count, Step.Car => CarCount, _ => 0,
    };
    public int Difficulty => _difficulty;
    public int LengthPercent => _length;
    public int RaceLaps => RaceLengthRules.Laps(TrackCatalog.DefaultLaps(_trackId), _length);
    public bool StagesOn => RaceLengthRules.StagesOn(_length, _stages);
    public bool StagesOffered => RaceLengthRules.StagesOffered(_length);
    public RaceFormat Format => _format;
    public string SettingName => _setting.ToString();
    public int TeammateCount => _mates.Count;
    public int SelectedIndex => _index;
    public int Columns => _cols;
    public string FilterName => RaceFlow.FilterLabel(_filter);
    public string TitleText => _title != null ? _title.text : "";
    public string SelectedTrackId => _step == Step.Track ? CurrentTrackId : _trackId;
    public string SelectedSeriesCode => _series?.ShortName;
    public int TileCount => _tiles.Count;
    int CarCount => _drivers.Count > 0 ? _drivers.Count : 1;   // an empty field still offers the player's own car
    string CurrentTrackId => _index >= 0 && _index < _tracks.Count ? _tracks[_index].Name : _trackId;

    // ------------------------------------------------------------------ lifecycle

    void Start()
    {
        IronOvalScanlines.Ensure();
        if (EventSystem.current == null)
            new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
        Open();
    }

    // Builds the screen on the first step. Public so EditMode tests can open it without a scene.
    public void Open()
    {
        if (_opened) return;
        _opened = true;

        _mono = Resources.Load<TMP_FontAsset>("Fonts/Monogram Pixel");
        _silk = Resources.Load<TMP_FontAsset>("Fonts/Silkscreen Pixel");
        _pixelify = Resources.Load<TMP_FontAsset>("Fonts/Pixelify Bold Pixel");
        if (_pixelify == null)
        {
            // Draftmaster > UI > Build Race Flow Fonts makes the 30 px bold face; until then the kit's 20 px one.
            _pixelify = Resources.Load<TMP_FontAsset>("Fonts/Pixelify Sans Pixel");
            _pixelifySize = 20f;
        }
        foreach (var f in new[] { _mono, _silk, _pixelify })
            if (f != null && f.atlasTexture != null) f.atlasTexture.filterMode = FilterMode.Point;

        LoadTracks();
        _trackId = TrackSelection.CurrentId;
        BuildCanvas();
        EnterStep(Step.Track);
    }

    void Update()
    {
        if (!_opened || _loading) return;

        if (ChromeKey() != _chromeKey) Rebuild();

        var kb = Keyboard.current;
        if (kb != null)
        {
            if (kb.leftArrowKey.wasPressedThisFrame || kb.aKey.wasPressedThisFrame) MoveCursor(-1, 0);
            if (kb.rightArrowKey.wasPressedThisFrame || kb.dKey.wasPressedThisFrame) MoveCursor(1, 0);
            if (kb.upArrowKey.wasPressedThisFrame || kb.wKey.wasPressedThisFrame) MoveCursor(0, -1);
            if (kb.downArrowKey.wasPressedThisFrame || kb.sKey.wasPressedThisFrame) MoveCursor(0, 1);
            if (kb.qKey.wasPressedThisFrame) StepFilter(-1);
            if (kb.eKey.wasPressedThisFrame) StepFilter(1);
            if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame
                || kb.spaceKey.wasPressedThisFrame) ConfirmSelection();
            if (kb.escapeKey.wasPressedThisFrame || kb.backspaceKey.wasPressedThisFrame) GoBack();
        }

        var pad = Gamepad.current;
        if (pad != null)
        {
            if (pad.dpad.left.wasPressedThisFrame) MoveCursor(-1, 0);
            if (pad.dpad.right.wasPressedThisFrame) MoveCursor(1, 0);
            if (pad.dpad.up.wasPressedThisFrame) MoveCursor(0, -1);
            if (pad.dpad.down.wasPressedThisFrame) MoveCursor(0, 1);
            if (pad.leftShoulder.wasPressedThisFrame) StepFilter(-1);
            if (pad.rightShoulder.wasPressedThisFrame) StepFilter(1);
            if (PadInput.Control(pad, PadBindings.Confirm).wasPressedThisFrame) ConfirmSelection();
            if (PadInput.Control(pad, PadBindings.Back).wasPressedThisFrame) GoBack();
        }

        if (_statusUntil > 0f && Time.unscaledTime >= _statusUntil) SetStatus("");

        // The ▶ cursor blinks on a stepped 0.9 s cycle.
        bool on = Mathf.Repeat(Time.unscaledTime, BlinkPeriod) < BlinkPeriod * 0.5f;
        if (_index >= 0 && _index < _tiles.Count && _tiles[_index].cursor != null)
            _tiles[_index].cursor.enabled = on;
    }

    // Whole-pixel scrolling: the grid only ever moves in whole design pixels.
    void LateUpdate()
    {
        if (_content == null) return;
        var p = _content.anchoredPosition;
        float y = Mathf.Round(p.y);
        if (!Mathf.Approximately(p.x, 0f) || !Mathf.Approximately(p.y, y)) _content.anchoredPosition = new Vector2(0f, y);
    }

    // ------------------------------------------------------------------ steps

    void LoadTracks()
    {
        _allTracks.Clear();
        foreach (var row in TrackCatalog.Playable()) _allTracks.Add(row);
        _allTracks.Sort((a, b) =>
        {
            int ta = TagOrder(TagOf(a)), tb = TagOrder(TagOf(b));
            return ta != tb ? ta.CompareTo(tb)
                            : string.Compare(a.DisplayName, b.DisplayName, System.StringComparison.Ordinal);
        });
    }

    static RaceFlow.TrackTag TagOf(Track t) =>
        RaceFlow.Tag(t.Name, t.Type == TrackType.RoadCourse, t.Type == TrackType.DirtCourse);

    static int TagOrder(RaceFlow.TrackTag tag) => tag switch
    {
        RaceFlow.TrackTag.Road => 0, RaceFlow.TrackTag.Street => 0, RaceFlow.TrackTag.Oval => 1, _ => 2,
    };

    void FilterTracks()
    {
        _tracks.Clear();
        // The built venues first, then the rest - greyed out (RaceFlow.IsAuthored).
        foreach (bool built in new[] { true, false })
            foreach (var t in _allTracks)
                if (RaceFlow.IsAuthored(t.Name) == built && RaceFlow.Passes(_filter, TagOf(t))) _tracks.Add(t);
        int at = _tracks.FindIndex(t => t.Name == _trackId && RaceFlow.IsAuthored(t.Name));
        if (at < 0) at = _tracks.FindIndex(t => RaceFlow.IsAuthored(t.Name));
        _index = Mathf.Max(0, at);
    }

    void EnterStep(Step step)
    {
        _step = step;
        switch (step)
        {
            case Step.Track:
                FilterTracks();
                break;

            case Step.Series:
                _allSeries = SeriesRoster.AllSeries();
                _seriesField.Clear();
                foreach (var s in _allSeries) _seriesField.Add(SeriesRoster.Drivers(s).Count);
                if (_seriesIndex < 0 || _seriesIndex >= _allSeries.Count)
                    _seriesIndex = Mathf.Max(0, _allSeries.FindIndex(s => SeriesRoster.IsSeededField(s)));
                _index = _seriesIndex;
                break;

            case Step.Car:
                _drivers = _series != null ? SeriesRoster.Drivers(_series) : new List<Driver>();
                _carset = CarsetOf(_series);
                if (_carIndex < 0 || _carIndex >= CarCount)
                {
                    int mine = PlayerDriver.CarNumber;
                    _carIndex = Mathf.Max(0, _drivers.FindIndex(d => d.CarNumber == mine));
                }
                _index = _carIndex;
                break;

            case Step.Settings:
                _mates = Teammates(_drivers, _driver);
                if (_difficulty < 0) _difficulty = RaceDifficulty.Percent;
                if (_length < 0)
                {
                    _length = RaceLength.Percent;
                    _stages = RaceLength.StagesWanted;
                    _format = SingleRaceWeekend.Format;
                }
                _setting = Setting.Sessions;
                _index = 0;
                break;
        }
        Rebuild();
    }

    // ------------------------------------------------------------------ input (public for tests)

    public void MoveCursor(int dx, int dy)
    {
        if (_loading) return;
        if (_step == Step.Settings) { if (dy != 0) MoveSetting(dy); if (dx != 0) StepSetting(dx); return; }
        if (OptionCount == 0) return;
        int next = RaceFlow.Move(_index, OptionCount, _cols, dx, dy);
        if (next != _index) Select(next);
    }

    public void StepFilter(int by)
    {
        if (_loading || _step != Step.Track) return;
        SetTrackFilter(RaceFlow.StepFilter(_filter, by));
    }

    public void SetTrackFilter(RaceFlow.TrackFilter filter)
    {
        if (_step != Step.Track) return;
        _trackId = CurrentTrackId;   // keep the highlighted track when it survives the filter
        _filter = filter;
        FilterTracks();
        Rebuild();
    }

    // A tap or click on a tile selects it; on the tile already selected it moves on (a phone has no Enter).
    public void TapTile(int i)
    {
        Deselect();
        if (_loading || i < 0 || i >= OptionCount) return;
        if (i == _index) { ConfirmSelection(); return; }
        Select(i);
    }

    public void ConfirmSelection()
    {
        if (_loading) return;
        switch (_step)
        {
            case Step.Track:
                if (_tracks.Count == 0) { SetStatus("No tracks under this filter."); return; }
                if (!RaceFlow.IsAuthored(_tracks[_index].Name))
                {
                    SetStatus($"{_tracks[_index].DisplayName} is coming soon - pick Watkins Glen, Daytona or Texas.");
                    return;
                }
                _trackId = _tracks[_index].Name;
                EnterStep(Step.Series);
                break;

            case Step.Series:
                if (_allSeries.Count == 0) return;
                _seriesIndex = _index;
                var picked = _allSeries[_index];
                if (_series == null || _series.Id != picked.Id) _carIndex = -1;   // a new field, a new default car
                _series = picked;
                EnterStep(Step.Car);
                break;

            case Step.Car:
                _carIndex = _index;
                _driver = _index < _drivers.Count ? _drivers[_index] : null;
                EnterStep(Step.Settings);
                break;

            case Step.Settings:
                Go();
                break;
        }
    }

    // Race settings: up / down to the next setting, passing over the stages where there are none to be had.
    void MoveSetting(int dir)
    {
        int to = (int)_setting + System.Math.Sign(dir);
        if (to == (int)Setting.Stages && !StagesOffered) to += System.Math.Sign(dir);
        if (to < 0 || to > (int)Setting.Difficulty) return;
        Focus((Setting)to);
    }

    void StepSetting(int dir)
    {
        switch (_setting)
        {
            case Setting.Sessions: SetFormat(RaceFormatRules.StepBy(_format, dir)); break;
            case Setting.Length: SetLength(RaceLengthRules.StepBy(_length, dir)); break;
            case Setting.Stages: SetStages(dir > 0); break;
            default: StepDifficulty(dir); break;
        }
    }

    void Focus(Setting setting)
    {
        _setting = setting;
        RefreshSettings();
        ScrollToSetting();
    }

    public void SetFormat(RaceFormat format)
    {
        if (_loading || _step != Step.Settings) return;
        _format = format;
        _setting = Setting.Sessions;
        RefreshSettings();
    }

    public void SetLength(int percent)
    {
        if (_loading || _step != Step.Settings) return;
        _length = RaceLengthRules.Clamp(percent);
        _setting = Setting.Length;
        RefreshSettings();
    }

    public void SetStages(bool on)
    {
        if (_loading || _step != Step.Settings || !StagesOffered) return;
        _stages = on;
        _setting = Setting.Stages;
        RefreshSettings();
    }

    // Race settings: the difficulty a step down or up (left / right), or straight to a value (a tap on its bar).
    public void StepDifficulty(int dir) => SetDifficulty(RaceDifficultyRules.StepBy(_difficulty, dir));

    public void SetDifficulty(int percent)
    {
        if (_loading || _step != Step.Settings) return;
        _difficulty = RaceDifficultyRules.Clamp(percent);
        _setting = Setting.Difficulty;
        RefreshSettings();
    }

    public void GoBack()
    {
        if (_loading) return;
        switch (_step)
        {
            case Step.Track:
                if (!string.IsNullOrEmpty(titleSceneName) && Application.isPlaying
                    && Application.CanStreamedLevelBeLoaded(titleSceneName))
                {
                    _loading = true;
                    SceneManager.LoadScene(titleSceneName);
                }
                else SetStatus($"{titleSceneName} isn't in the build settings.");
                break;

            case Step.Series:
                _seriesIndex = _index;
                EnterStep(Step.Track);
                break;

            case Step.Car:
                _carIndex = _index;
                EnterStep(Step.Series);
                break;

            case Step.Settings:
                EnterStep(Step.Car);
                break;
        }
    }

    void Select(int i)
    {
        int old = _index;
        _index = Mathf.Clamp(i, 0, Mathf.Max(0, OptionCount - 1));
        if (_step == Step.Track && _index < _tracks.Count) _trackId = _tracks[_index].Name;
        if (old >= 0 && old < _tiles.Count) Restyle(old);
        if (_index < _tiles.Count) Restyle(_index);
        RefreshPosition();
        ScrollIntoView(_index);
    }

    // ------------------------------------------------------------------ commit

    // The only place this screen writes anything. Everything above is a choice held in a field.
    void Go()
    {
        if (!TrackCatalog.HasGeometry(_trackId))
        {
            SetStatus("That track has no layout built.");
            return;
        }
        if (!Application.isPlaying) return;   // EditMode tests stop at the commit

        string problem = Launch(_trackId, _series, _driver, raceSceneName, _format);
        if (problem != null) { SetStatus(problem); return; }
        RaceDifficulty.Percent = _difficulty;
        RaceLength.Percent = _length;
        RaceLength.StagesWanted = _stages;
        SingleRaceWeekend.Format = _format;
        _loading = true;
    }

    // Commit a one-off race and load the race scene: the track, the championship and the car, written where the
    // race scene reads them. Public and static so a door other than this screen can start the same race with its
    // picks already made — the title screen's TUTORIAL row (TutorialRace) does. Returns null once the load has
    // started, else why it could not.
    public static string Launch(string trackId, Draftmaster.Data.Series series, Driver driver,
                                string raceSceneName = "RaceScene", RaceFormat format = RaceFormat.RaceOnly)
    {
        if (!TrackCatalog.HasGeometry(trackId)) return "That track has no layout built.";
        // Checked before anything is written, so a race that cannot load leaves the prefs alone.
        if (!Application.CanStreamedLevelBeLoaded(raceSceneName)) return $"{raceSceneName} isn't in the build settings.";

        // Everything below writes keys the career keeps its place in. Park them first; the title screen
        // puts them back (OneOffRacePrefs).
        OneOffRacePrefs.Capture();
        TrackSelection.Select(trackId);

        // Keep the weekend's idea of which championship the player is in aligned with the pick, when the
        // chosen series is one of the three that share a race weekend. The others (open wheel, dirt) have no
        // weekend, so they leave it alone.
        foreach (var s in SeriesCatalog.All)
            if (series != null && string.Equals(SeriesCatalog.ShortCode(s), series.ShortName,
                                                System.StringComparison.OrdinalIgnoreCase))
                SeriesCatalog.PlayerSeries = s;

        // A championship with cars of its own brings its own field: its paint and its drivers on every car, not
        // the Cup's (SingleRaceField). The Challenger Series races as the weekend's National cars. Indy is not one of
        // the weekend's three, so it races as the Cup rather than as whichever one the career is in.
        SingleRaceField.Clear();
        string ownCarset = SimulatedField.CarsetOf(series);
        if (ownCarset != null)
        {
            SeriesCatalog.PlayerSeries = SimulatedField.TryRacingSeries(series, out var racing) ? racing : RacingSeries.Cup;
            SingleRaceField.Set(ownCarset, SeriesRoster.Drivers(series));
        }

        // PlayerDriver.CarNumber is read-only — the keys are the public contract.
        PlayerCarLivery.SingleRaceLivery = null;
        if (driver != null)
        {
            if (driver.CarNumber > 0) PlayerPrefs.SetInt(PlayerDriver.NumberKey, driver.CarNumber);
            string name = string.Join(" ", driver.FirstName, driver.LastName).Trim();
            if (!string.IsNullOrWhiteSpace(name)) PlayerPrefs.SetString(PlayerDriver.NameKey, name);
            PlayerPrefs.Save();

            // Race in the paint the tile showed: a Truck, Challenger or National pick is in that championship's carset, not
            // the Cup paint the scene's car is authored in.
            string livery = LiveryName(CarsetOf(series), driver.CarNumber);
            if (livery != null && Resources.Load<Sprite>(livery) != null) PlayerCarLivery.SingleRaceLivery = livery;
        }

        // Live the moment the scene loads, on the first session asked for, and not a career weekend: the mode
        // switches the career layer off (no paddock, no sheet, no walking).
        GameSession.CurrentMode = GameSession.Mode.SingleRace;
        SingleRaceWeekend.Begin(format);
        RaceWeekend.SessionLive = true;

        LoadingScreen.Load(raceSceneName);
        return null;
    }

    // The carset a championship's cars are painted in. Null for a series with no paint of its own.
    static string CarsetOf(Draftmaster.Data.Series series) =>
        SimulatedField.CarsetOf(series) ?? (SeriesRoster.IsSeededField(series) ? CupRoster2026.CarsetPrefix : null);

    static string LiveryName(string carset, int number) =>
        string.IsNullOrEmpty(carset) || number < 0 ? null : carset + "livery" + number;

    // ------------------------------------------------------------------ canvas

    // Lays the screens out for a phone (or not) regardless of the device — for previewing the phone layout in the
    // editor and for tests. Null = follow PixelGUI.Handheld.
    public bool? ForceHandheld { get => _forceHandheld; set { _forceHandheld = value; if (_opened) Rebuild(); } }
    bool? _forceHandheld;

    bool Handheld => _forceHandheld ?? PixelGUI.Handheld;
    bool ShowKeys => !Handheld && !InputGlyphs.UsingTouch;

    string ChromeKey() =>
        $"{Screen.width}x{Screen.height}:{Handheld}:{InputGlyphs.UsingGamepad}:{InputGlyphs.UsingTouch}:{InputGlyphs.Family}";

    void BuildCanvas()
    {
        var go = new GameObject("Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        go.transform.SetParent(transform, false);
        _canvas = go.GetComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.pixelPerfect = true;
        _scaler = go.GetComponent<CanvasScaler>();
        _scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
        _scaler.referencePixelsPerUnit = 100f;
    }

    void Rebuild()
    {
        _chromeKey = ChromeKey();
        _L = Handheld ? PhoneLayout : PcLayout;

        // Handheld with no tablet cap is a phone; a Game view previewing one (ForceHandheld) reports no dpi, so no cap.
        bool phone = Handheld && HandheldScale.Cap(Screen.width, Screen.height, PixelGUI.HandheldDpi) == 0;
        float scale = phone ? RaceFlow.PhoneScaleFactor(Screen.width, Screen.height)
                            : RaceFlow.ScaleFactor(Screen.width, Screen.height, Handheld);
        _scaler.scaleFactor = scale;
        _W = Mathf.Floor(Screen.width / scale);
        _H = Mathf.Floor(Screen.height / scale);
        _barScale = HandheldType.BarRatio(Handheld, Screen.width, Screen.height, scale, PixelGUI.HandheldDpi);

        // Hidden at once (GameObject.Find and the raycaster skip it), destroyed at the end of the frame — this
        // can run inside the old screen's own button callback.
        if (_root != null) { _root.gameObject.SetActive(false); DestroyNow(_root.gameObject); }
        _tiles.Clear();

        _root = NewRect("Screen", (RectTransform)_canvas.transform);
        _root.anchorMin = _root.anchorMax = new Vector2(0f, 1f);
        _root.pivot = new Vector2(0f, 1f);
        _root.sizeDelta = new Vector2(_W, _H);
        _root.anchoredPosition = Vector2.zero;

        Box(_root, "Backdrop", 0, 0, _W, _H, Pal.Bg);

        BuildGrid();
        BuildHeader();
        BuildFooter();

        for (int i = 0; i < _tiles.Count; i++) Restyle(i);
        RefreshPosition();
        ScrollIntoView(_index, instant: true);
    }

    // ------------------------------------------------------------------ header

    void BuildHeader()
    {
        // Laid out in the design's pixels on a bar as wide as the screen is at the bars' own scale, then scaled.
        float W = Mathf.Ceil(_W / _barScale);
        var bar = Box(_root, "Header", 0, 0, W, HeaderH + HeaderBorder, Pal.Ink);
        bar.localScale = new Vector3(_barScale, _barScale, 1f);
        Box(bar, "Bar", 0, 0, W, HeaderH, Pal.Bar);

        string title = _step switch
        {
            Step.Track => "SELECT TRACK", Step.Series => "SELECT SERIES", Step.Car => "SELECT CAR", _ => "RACE SETTINGS",
        };
        _title = Mono(bar, "Title", title, Pal.Cream);
        float titleW = Width(_title);
        Place(_title.rectTransform, 10, 8, titleW, Row);

        // Right-hand side, right to left: BACK, then the filter chips on the track screen.
        float right = W - 6f;
        var backButton = IronOvalUI.GreyButton(bar, "Back", "Back", new Vector2(64f, 0f), ShowKeys ? BackKey : null);
        backButton.navigation = new Navigation { mode = Navigation.Mode.None };
        backButton.onClick.AddListener(() => { Deselect(); if (!_loading) GoBack(); });
        var back = (RectTransform)backButton.transform;
        right -= back.sizeDelta.x;
        Place(back, right, Mathf.Max(0f, Mathf.Floor((HeaderH - back.sizeDelta.y) / 2f)), back.sizeDelta.x, back.sizeDelta.y);

        float contextRight = right - 8f;
        if (_step == Step.Track)
        {
            float x = contextRight;
            for (int i = RaceFlow.Filters.Length - 1; i >= 0; i--)
            {
                var f = RaceFlow.Filters[i];
                bool on = f == _filter;
                var chip = Pill(bar, "Filter_" + RaceFlow.FilterLabel(f), RaceFlow.FilterLabel(f), 1f, 20f,
                                on ? Pal.Gold : Pal.ChipOff, on ? Pal.DarkInk : Pal.Sand,
                                () => SetTrackFilter(f));
                x -= chip.sizeDelta.x;
                Place(chip, x, 6, chip.sizeDelta.x, chip.sizeDelta.y);
                x -= 4f;
            }
            contextRight = x + 4f - 8f - 2f;   // clear the chips' outline
        }

        string context = _step switch
        {
            Step.Track => $"{_tracks.Count} TRACKS",
            Step.Series => TrackCatalog.DisplayName(_trackId),
            Step.Car => TrackCatalog.DisplayName(_trackId) + " > " + SeriesRoster.Label(_series),
            _ => TrackCatalog.DisplayName(_trackId) + " > " + SeriesRoster.Label(_series) + " > #" + SettingsNumber,
        };
        var ctx = Mono(bar, "Context", "", Pal.Slate);
        float ctxX = 10f + titleW + 8f;
        float room = Mathf.Max(0f, contextRight - ctxX);
        ctx.text = Fit(ctx, context, room);
        Place(ctx.rectTransform, ctxX, 8, room, Row);
    }

    string BackKey => InputGlyphs.UsingGamepad ? InputGlyphs.PadName(PadBindings.Back).ToUpperInvariant() : "ESC";
    string ConfirmKey => InputGlyphs.UsingGamepad ? InputGlyphs.PadName(PadBindings.Confirm).ToUpperInvariant() : "ENTER";

    // ------------------------------------------------------------------ footer

    void BuildFooter()
    {
        // Laid out in the design's pixels and scaled, as the header is.
        float h = _L.footer, W = Mathf.Ceil(_W / _barScale);
        var foot = Box(_root, "Footer", 0, _H - FooterSpace, W, h, Pal.Bg);
        foot.localScale = new Vector3(_barScale, _barScale, 1f);
        Box(foot, "Rule", 0, 0, W, 2, Pal.Bar);
        float mid = 2f + (h - 2f) / 2f;

        // Right: confirm button, then the position counter.
        string verb = _step == Step.Settings ? "Race" : "Next";
        var button = ConfirmButton(foot, verb);
        float bx = W - 10f - button.sizeDelta.x;
        Place(button, bx, Mathf.Floor(mid - button.sizeDelta.y / 2f), button.sizeDelta.x, button.sizeDelta.y);

        var pos = Mono(foot, "Position", "", Pal.Slate);
        pos.alignment = TextAlignmentOptions.TopRight;
        Place(pos.rectTransform, bx - 8f - 80f, Mathf.Floor(mid - Row / 2f), 80f, Row);

        // Left: key hints on a keyboard / pad, a tap hint on a phone's race settings; a status line borrows the place.
        var left = NewRect("Hints", foot);
        Place(left, 10, 0, Mathf.Max(0f, bx - 100f - 10f), h);
        float x = 0f, y = Mathf.Floor(mid - 5f);
        if (ShowKeys)
        {
            if (InputGlyphs.UsingGamepad)
            {
                x = Keycap(left, "D-PAD", x, y) + 8f;
                x = Hint(left, _step == Step.Settings ? "PICK AND CHANGE" : "MOVE", x, y) + 6f + 8f;
                if (_step == Step.Track)
                {
                    x = Keycap(left, InputGlyphs.PadName(PadButton.LeftShoulder).ToUpperInvariant(), x, y) + 8f;
                    x = Keycap(left, InputGlyphs.PadName(PadButton.RightShoulder).ToUpperInvariant(), x, y) + 8f;
                    Hint(left, "FILTER", x, y);
                }
            }
            else
            {
                foreach (var k in new[] { "W", "A", "S", "D" })
                    x = Keycap(left, k, x, y) + 8f;
                x = Hint(left, _step == Step.Settings ? "PICK AND CHANGE" : "MOVE", x, y) + 6f + 8f;
                if (_step == Step.Track)
                {
                    x = Keycap(left, "Q", x, y) + 8f;
                    x = Keycap(left, "E", x, y) + 8f;
                    Hint(left, "FILTER", x, y);
                }
            }
        }
        else
        {
            // The track, series and car screens say nothing: tapping a tile needs no telling (Josh, 2026-12-23).
            if (_step == Step.Settings) Hint(left, "TAP A SETTING TO CHANGE IT", 0, Mathf.Floor(mid - 4f));
        }
        _status = Mono(foot, "Status", "", Pal.Cream);
        Place(_status.rectTransform, 10, Mathf.Floor(mid - Row / 2f), Mathf.Max(0f, bx - 100f - 10f), Row);
        _hintsRoot = left;
    }

    RectTransform _hintsRoot;

    void RefreshPosition()
    {
        var pos = _root != null ? _root.Find("Footer/Position")?.GetComponent<TextMeshProUGUI>() : null;
        if (pos != null) pos.text = _step == Step.Settings ? "" : RaceFlow.Position(_index, OptionCount);
    }

    void SetStatus(string message)
    {
        if (_status == null) return;
        _status.text = message ?? "";
        bool showing = !string.IsNullOrEmpty(message);
        if (_hintsRoot != null) _hintsRoot.gameObject.SetActive(!showing);
        _statusUntil = showing ? Time.unscaledTime + 3f : 0f;
    }

    // ------------------------------------------------------------------ grid

    void BuildGrid()
    {
        float top = HeaderSpace, bottom = FooterSpace;
        _viewport = NewRect("Grid", _root);
        Place(_viewport, 0, top, _W, _H - top - bottom);
        _viewport.gameObject.AddComponent<RectMask2D>();
        var hit = _viewport.gameObject.AddComponent<Image>();   // so a drag on the gaps still scrolls
        hit.color = Color.clear;

        _content = NewRect("Content", _viewport);
        _content.anchorMin = new Vector2(0f, 1f);
        _content.anchorMax = new Vector2(1f, 1f);
        _content.pivot = new Vector2(0.5f, 1f);
        _content.anchoredPosition = Vector2.zero;

        _scroll = _viewport.gameObject.AddComponent<ScrollRect>();
        _scroll.horizontal = false;
        _scroll.vertical = true;
        _scroll.movementType = ScrollRect.MovementType.Clamped;
        _scroll.inertia = true;
        _scroll.scrollSensitivity = 24f;
        _scroll.viewport = _viewport;
        _scroll.content = _content;

        if (_step == Step.Settings) { BuildSettings(); return; }

        bool cars = _step == Step.Car;
        float tile = cars ? _L.car : _L.tile, gap = cars ? _L.carGap : _L.tileGap;
        int max = cars ? _L.carCols : _L.tileCols;
        _cols = RaceFlow.Columns(_W - 8f, tile, gap, max);
        int count = OptionCount;
        int rows = Mathf.Max(1, (count + _cols - 1) / _cols);
        float gridW = _cols * tile + (_cols - 1) * gap;
        float x0 = Mathf.Floor((_W - gridW) / 2f);
        _content.sizeDelta = new Vector2(0f, GridPadY * 2f + rows * tile + (rows - 1) * gap);

        if (count == 0)
        {
            var empty = Mono(_content, "Empty", $"No {RaceFlow.FilterLabel(_filter).ToLowerInvariant()} tracks built yet.", Pal.Slate);
            Place(empty.rectTransform, x0, GridPadY + 4f, gridW, Row);
            return;
        }

        for (int i = 0; i < count; i++)
        {
            float x = x0 + (i % _cols) * (tile + gap);
            float y = GridPadY + (i / _cols) * (tile + gap);
            var t = _step switch
            {
                Step.Track => TrackTile(i, tile),
                Step.Series => SeriesTile(i, tile),
                _ => CarTile(i, tile),
            };
            Place(t.rect, x, y, tile, tile);
            _tiles.Add(t);
        }
    }

    // ------------------------------------------------------------------ race settings

    // The chosen car's team-mates: the rest of its real team in this field - the cars GridSpawner puts in the player's
    // team (team 0) and TeamSwitchController offers to take over. Empty with no field, or for a one-car team.
    public static List<Driver> Teammates(List<Driver> field, Driver me)
    {
        var mates = new List<Driver>();
        if (field == null || me == null || string.IsNullOrEmpty(me.TeamName)) return mates;
        foreach (var d in field)
            if (d != null && d.CarNumber != me.CarNumber && d.TeamName == me.TeamName) mates.Add(d);
        return mates;
    }

    int SettingsNumber => _driver != null ? _driver.CarNumber : PlayerDriver.CarNumber;

    readonly List<Image> _difficultyBars = new();
    TextMeshProUGUI _difficultyValue, _difficultyNote;

    readonly List<(Image face, TMP_Text caption)> _lengthPills = new();
    (Image face, TMP_Text caption) _stagesOff, _stagesOnPill;
    readonly List<(Image face, TMP_Text caption)> _formatPills = new();
    TextMeshProUGUI _formatNote, _lengthNote, _stagesNote;
    readonly TextMeshProUGUI[] _settingTags = new TextMeshProUGUI[4];
    readonly float[] _settingTop = new float[4], _settingBottom = new float[4];

    // One column, top to bottom: the car, the team-mates, the sessions, the length, the stages, the difficulty. Scrolls
    // when the canvas is too short.
    void BuildSettings()
    {
        _difficultyBars.Clear();
        _lengthPills.Clear();
        _formatPills.Clear();
        float w = Mathf.Min(_W - 24f, 460f), x0 = Mathf.Floor((_W - w) / 2f), y = GridPadY + 4f;

        // The car, straight on the page: no asphalt slot or outline round it, and no number in front of the name
        // (it is on the line below, by the team).
        y = SettingsTag("YOUR CAR", x0, y);
        const float artW = 72f, artH = 36f;
        var art = NewRect("PlayerCar", _content);
        Place(art, x0 + 2f, y + 2f, artW, artH);
        LiveryArt(art, SettingsNumber, artW, artH, asphalt: false);
        float tx = x0 + artW + 14f, tw = w - artW - 14f;
        var name = Mono(_content, "CarName", "", Pal.Cream);
        name.text = Fit(name, _driver != null ? SeriesRoster.Name(_driver) : PlayerDriver.CareerName, tw);
        Place(name.rectTransform, tx, y + 2f, tw, Row);
        var number = Mono(_content, "CarNumber", "#" + SettingsNumber, Pal.RedText);
        float nw = Width(number);
        Place(number.rectTransform, tx, y + 2f + Row, nw, Row);
        var team = Mono(_content, "CarTeam", "", Pal.Slate);
        team.text = Fit(team, _driver != null ? _driver.TeamName ?? "" : "No field entered", tw - nw - 6f);
        Place(team.rectTransform, tx + nw + 6f, y + 2f + Row, tw - nw - 6f, Row);
        y += artH + 4f + 14f;

        // The team-mates: livery, number and surname, as many to a row as fit.
        y = SettingsTag(_mates.Count > 0 ? "TEAMMATES YOU CAN TAKE OVER" : "TEAMMATES", x0, y);
        if (_mates.Count == 0)
        {
            string none = _driver == null ? "Your team-mates come from the field on the grid."
                : "A one-car team: no team-mates to take over.";
            var line = Mono(_content, "NoTeammates", "", Pal.Slate);
            line.text = Fit(line, none, w);
            Place(line.rectTransform, x0, y, w, Row);
            y += Row + 14f;
        }
        else
        {
            const float cardW = 104f, cardH = 32f + 4f + Row, mateArtW = 64f, mateArtH = 32f;
            int perRow = Mathf.Max(1, Mathf.FloorToInt((w + 8f) / (cardW + 8f)));
            for (int i = 0; i < _mates.Count; i++)
            {
                var m = _mates[i];
                float cx = x0 + (i % perRow) * (cardW + 8f), cy = y + (i / perRow) * (cardH + 8f);
                var card = NewRect("Teammate_" + m.CarNumber, _content);
                Place(card, cx, cy, cardW, cardH);
                var mateArt = ArtBox(card, 2f, 2f, mateArtW, mateArtH);
                LiveryArt(mateArt, m.CarNumber, mateArtW, mateArtH);
                var num = Mono(card, "Number", "#" + m.CarNumber, Pal.RedText);
                float mnw = Width(num);
                Place(num.rectTransform, 0f, mateArtH + 4f, mnw, Row);
                var surname = Mono(card, "Name", "", Pal.Sand);
                string label = SeriesRoster.Label(m);
                surname.text = Fit(surname, RaceFlow.Surname(m.FirstName, m.LastName, label), cardW - mnw - 4f);
                Place(surname.rectTransform, mnw + 4f, mateArtH + 4f, cardW - mnw - 4f, Row);
            }
            int rows = (_mates.Count + perRow - 1) / perRow;
            y += rows * (cardH + 8f) + 6f;
        }

        // The sessions: just the race, qualifying too, or the full weekend.
        const float choiceH = 20f, choiceGap = 8f;
        y = SettingsTag("RACE WEEKEND", x0, y, Setting.Sessions);
        float px = x0 + 2f;
        foreach (var format in RaceFormatRules.All)
        {
            var value = format;
            var pill = Pill(_content, "Format_" + value, RaceFormatRules.Label(value), 0f, choiceH, Pal.ChipOff, Pal.Sand, () => SetFormat(value));
            if (px > x0 + 2f && px + pill.sizeDelta.x > x0 + w) { px = x0 + 2f; y += choiceH + choiceGap; }
            Place(pill, px, y + 2f, pill.sizeDelta.x, choiceH);
            _formatPills.Add(Parts(pill));
            px += pill.sizeDelta.x + choiceGap;
        }
        y += choiceH + 8f;
        _formatNote = Mono(_content, "FormatNote", "", Pal.Slate);
        Place(_formatNote.rectTransform, x0, y, w, Row);
        y += Row;
        _settingBottom[(int)Setting.Sessions] = y;
        y += 14f;

        // The length: a pill per share of the real distance, and the laps it comes to here.
        y = SettingsTag("RACE LENGTH", x0, y, Setting.Length);
        px = x0 + 2f;
        foreach (int percent in RaceLengthRules.Percents)
        {
            int value = percent;
            var pill = Pill(_content, "Length_" + value, value + "%", 0f, choiceH, Pal.ChipOff, Pal.Sand, () => SetLength(value));
            if (px > x0 + 2f && px + pill.sizeDelta.x > x0 + w) { px = x0 + 2f; y += choiceH + choiceGap; }
            Place(pill, px, y + 2f, pill.sizeDelta.x, choiceH);
            _lengthPills.Add(Parts(pill));
            px += pill.sizeDelta.x + choiceGap;
        }
        y += choiceH + 8f;
        _lengthNote = Mono(_content, "LengthNote", "", Pal.Slate);
        Place(_lengthNote.rectTransform, x0, y, w, Row);
        y += Row;
        _settingBottom[(int)Setting.Length] = y;
        y += 14f;

        // The stages: off or on, greyed out where the race is too short for them.
        y = SettingsTag("STAGES", x0, y, Setting.Stages);
        var off = Pill(_content, "StagesOff", "OFF", 0f, choiceH, Pal.ChipOff, Pal.Sand, () => SetStages(false));
        Place(off, x0 + 2f, y + 2f, off.sizeDelta.x, choiceH);
        var on = Pill(_content, "StagesOn", "ON", 0f, choiceH, Pal.ChipOff, Pal.Sand, () => SetStages(true));
        Place(on, x0 + 2f + off.sizeDelta.x + choiceGap, y + 2f, on.sizeDelta.x, choiceH);
        _stagesOff = Parts(off);
        _stagesOnPill = Parts(on);
        y += choiceH + 8f;
        _stagesNote = Mono(_content, "StagesNote", "", Pal.Slate);
        Place(_stagesNote.rectTransform, x0, y, w, Row);
        y += Row;
        _settingBottom[(int)Setting.Stages] = y;
        y += 14f;

        // The difficulty: < [eleven bars] > 85%, what it means, and that only the AI change.
        y = SettingsTag("AI DIFFICULTY", x0, y, Setting.Difficulty);
        const float barW = 14f, barH = 16f, barGap = 3f, pillH = 20f;
        var down = Pill(_content, "DifficultyDown", "<", 0f, pillH, Pal.ChipOff, Pal.Sand, () => StepDifficulty(-1));
        Place(down, x0 + 2f, y + 2f, down.sizeDelta.x, pillH);
        float bx = x0 + 2f + down.sizeDelta.x + 10f;
        int bars = (RaceDifficultyRules.Max - RaceDifficultyRules.Min) / RaceDifficultyRules.Step + 1;
        for (int i = 0; i < bars; i++)
        {
            int value = RaceDifficultyRules.Min + i * RaceDifficultyRules.Step;
            var outline = Box(_content, "BarOutline_" + value, bx - 1f, y + 2f + (pillH - barH) / 2f - 1f, barW + 2f, barH + 2f, Pal.Ink);
            var face = Box(outline, "Bar_" + value, 1f, 1f, barW, barH, Pal.ChipOff);
            var img = face.GetComponent<Image>();
            img.raycastTarget = true;
            var button = face.gameObject.AddComponent<Button>();
            button.transition = Selectable.Transition.None;
            button.navigation = new Navigation { mode = Navigation.Mode.None };
            button.onClick.AddListener(() => { Deselect(); SetDifficulty(value); });
            _difficultyBars.Add(img);
            bx += barW + barGap;
        }
        var up = Pill(_content, "DifficultyUp", ">", 0f, pillH, Pal.ChipOff, Pal.Sand, () => StepDifficulty(1));
        Place(up, bx - barGap + 10f, y + 2f, up.sizeDelta.x, pillH);
        _difficultyValue = Mono(_content, "DifficultyValue", "", Pal.Cream);
        Place(_difficultyValue.rectTransform, bx - barGap + 10f + up.sizeDelta.x + 10f, y + 4f, 48f, Row);
        y += pillH + 8f;

        _difficultyNote = Mono(_content, "DifficultyNote", "", Pal.Slate);
        Place(_difficultyNote.rectTransform, x0, y, w, Row);
        y += Row + 2f;
        var only = Mono(_content, "DifficultyOnlyAI", "", Pal.Slate);
        only.text = Fit(only, "Only the AI change: your own car is the same at any difficulty.", w);
        Place(only.rectTransform, x0, y, w, Row);
        y += Row;
        _settingBottom[(int)Setting.Difficulty] = y;

        _content.sizeDelta = new Vector2(0f, y + GridPadY * 2f);
        RefreshSettings();
    }

    static (Image face, TMP_Text caption) Parts(RectTransform pill) =>
        (pill.GetComponentInChildren<Button>().GetComponent<Image>(), pill.GetComponentInChildren<TMP_Text>());

    static void Paint((Image face, TMP_Text caption) pill, bool picked, bool offered = true)
    {
        pill.face.color = picked ? Pal.Gold : Pal.ChipOff;
        pill.caption.color = picked ? Pal.Ink : offered ? Pal.Sand : Pal.Line;
        pill.face.GetComponent<Button>().interactable = offered;
    }

    void RefreshSettings()
    {
        if (_difficultyValue == null) return;
        // With keys, the setting left / right changes has the gold heading; by touch they all do.
        for (int i = 0; i < _settingTags.Length; i++)
            _settingTags[i].color = !ShowKeys || i == (int)_setting ? Pal.Gold : Pal.Slate;

        for (int i = 0; i < _formatPills.Count; i++) Paint(_formatPills[i], RaceFormatRules.All[i] == _format);
        _formatNote.text = Fit(_formatNote, RaceFormatRules.Note(_format), _formatNote.rectTransform.sizeDelta.x);

        for (int i = 0; i < _lengthPills.Count; i++) Paint(_lengthPills[i], RaceLengthRules.Percents[i] == _length);
        _lengthNote.text = Fit(_lengthNote, RaceLengthRules.Note(_length, RaceLaps), _lengthNote.rectTransform.sizeDelta.x);

        bool offered = StagesOffered;
        // Not picked out in gold when greyed out, but said: off.
        Paint(_stagesOff, offered && !_stages, offered);
        Paint(_stagesOnPill, offered && _stages, offered);
        if (!offered) _stagesOff.caption.color = Pal.Slate;
        _stagesNote.text = Fit(_stagesNote, !offered ? $"Off. For races of {RaceLengthRules.StagesFromPercent}% or longer."
            : _stages ? TrackCatalog.TypeOf(_trackId) == TrackType.RoadCourse ? "The top 8 at each stage end score points."
                      : "The top 8 score points, then a caution to pit."
            : "One long run to the flag.", _stagesNote.rectTransform.sizeDelta.x);

        RefreshDifficulty();
    }

    void ScrollToSetting()
    {
        if (_content == null || _viewport == null) return;
        float view = _viewport.rect.height > 0f ? _viewport.rect.height : _viewport.sizeDelta.y;
        float max = Mathf.Max(0f, _content.sizeDelta.y - view), y = _content.anchoredPosition.y;
        y = Mathf.Min(Mathf.Max(y, _settingBottom[(int)_setting] + GridPadY - view), _settingTop[(int)_setting] - GridPadY);
        if (_scroll != null) _scroll.StopMovement();
        _content.anchoredPosition = new Vector2(0f, Mathf.Clamp(Mathf.Round(y), 0f, max));
    }

    void RefreshDifficulty()
    {
        if (_difficultyValue == null) return;
        for (int i = 0; i < _difficultyBars.Count; i++)
        {
            int value = RaceDifficultyRules.Min + i * RaceDifficultyRules.Step;
            _difficultyBars[i].color = value <= _difficulty ? Pal.Gold : Pal.ChipOff;
        }
        _difficultyValue.text = RaceDifficultyRules.Format(_difficulty);
        _difficultyNote.text = Fit(_difficultyNote, RaceDifficultyRules.Describe(_difficulty),
                                   _difficultyNote.rectTransform.sizeDelta.x);
    }

    // A small gold Silkscreen heading; returns the y below it.
    float SettingsTag(string text, float x, float y)
    {
        var tag = Silk(_content, "Tag_" + text, text, Pal.Gold, 1f);
        Place(tag.rectTransform, x, y, Width(tag), 8f);
        return y + 8f + 6f;
    }

    float SettingsTag(string text, float x, float y, Setting setting)
    {
        float below = SettingsTag(text, x, y);
        _settingTags[(int)setting] = _content.Find("Tag_" + text).GetComponent<TextMeshProUGUI>();
        _settingTop[(int)setting] = y;
        return below;
    }

    // The car's livery at native size, centred, on asphalt unless told otherwise; its number when it has no paint.
    void LiveryArt(RectTransform art, int number, float w, float h, bool asphalt = true)
    {
        if (asphalt) Place(Raw(art, "Asphalt", RaceFlowArt.Asphalt((int)w, (int)h)).rectTransform, 0, 0, w, h);
        string name = LiveryName(_carset ?? CupRoster2026.CarsetPrefix, number);
        var livery = name != null ? Resources.Load<Sprite>(name) : null;
        if (livery != null)
        {
            var img = Img(art, "Livery", livery, Color.white);
            float lw = livery.rect.width, lh = livery.rect.height;
            Place(img.rectTransform, Mathf.Floor((w - lw) / 2f), Mathf.Floor((h - lh) / 2f), lw, lh);
        }
        else
        {
            var num = Mono(art, "NoPaint", "#" + number, Pal.Slate);
            float nw = Width(num);
            Place(num.rectTransform, Mathf.Floor((w - nw) / 2f), Mathf.Floor((h - Row) / 2f), nw, Row);
        }
    }

    // The tile frame shared by every screen: hard shadow, outline ring, fill, and a Button over the lot.
    Tile Frame(int i, float size, string kind)
    {
        var t = new Tile();
        t.rect = NewRect($"Tile_{i}", _content);
        t.rect.sizeDelta = new Vector2(size, size);

        t.shadow = Box(t.rect, "Shadow", 4, 4, size, size, Pal.Ink).GetComponent<Image>();
        t.ring = Box(t.rect, "Ring", -3, -3, size + 6, size + 6, Pal.Line).GetComponent<Image>();
        t.fill = Box(t.rect, "Fill", 0, 0, size, size, Pal.Panel).GetComponent<Image>();
        t.fill.raycastTarget = true;

        var button = t.fill.gameObject.AddComponent<Button>();
        button.transition = Selectable.Transition.None;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        int index = i;
        button.onClick.AddListener(() => TapTile(index));
        var hover = t.fill.gameObject.AddComponent<TileHover>();
        hover.owner = this;
        hover.index = i;
        t.fill.gameObject.name = kind;
        return t;
    }

    // Name row with the blinking cursor in front of it when selected. Two ellipsized copies, so a selection
    // change swaps text rather than re-measuring.
    void NameRow(Tile t, float pad, float y, float width, string name)
    {
        t.cursor = Img(t.rect, "Cursor", RaceFlowArt.Cursor, Pal.Gold);
        Place(t.cursor.rectTransform, pad, y + 5, 4, 7);
        t.name = Mono(t.rect, "Name", "", Pal.Sand);
        t.nameIdle = Fit(t.name, name, width);
        t.nameSelected = Fit(t.name, name, width - 8f);
        t.nameX = pad;
        Place(t.name.rectTransform, pad, y, width, Row);
    }

    Tile TrackTile(int i, float size)
    {
        var track = _tracks[i];
        var t = Frame(i, size, "Track");
        const float pad = 6f, gap = 4f;
        float inner = size - 2f * pad;
        float artH = inner - 2f * gap - 2f * Row;

        var art = ArtBox(t.rect, pad, pad, inner, artH);
        var grid = Raw(art, "Blueprint", RaceFlowArt.Blueprint((int)inner, (int)artH));
        Place(grid.rectTransform, 0, 0, inner, artH);

        int lw = (int)inner - 8, lh = (int)artH - 18;
        t.idleArt = RaceFlowArt.TrackLayout(track.Name, lw, lh, Pal.Sand);
        t.selectedArt = RaceFlowArt.TrackLayout(track.Name, lw, lh, Pal.Gold);
        t.layout = Raw(art, "Layout", t.idleArt);
        Place(t.layout.rectTransform, 4, 14, lw, lh);
        t.layout.enabled = t.idleArt != null;

        t.tag = Silk(art, "Type", RaceFlow.TagLabel(TagOf(track)), Pal.Slate, 1f);
        Place(t.tag.rectTransform, 3, 3, Width(t.tag), 8);
        t.chip = Chip(art, "Length", RaceFlow.Miles(track.LengthMiles), inner, Pal.Ink);

        NameRow(t, pad, pad + artH + gap, inner, track.DisplayName);
        t.sub = Mono(t.rect, "Place", "", Pal.Slate);
        t.sub.text = Fit(t.sub, RaceFlow.IsAuthored(track.Name) ? RaceFlow.Place(track.Name, track.Country) : RaceFlow.NotBuiltNote, inner);
        t.unbuilt = !RaceFlow.IsAuthored(track.Name);
        Place(t.sub.rectTransform, pad, pad + artH + gap + Row + gap, inner, Row);
        return t;
    }

    Tile SeriesTile(int i, float size)
    {
        var s = _allSeries[i];
        int field = i < _seriesField.Count ? _seriesField[i] : 0;
        var t = Frame(i, size, "Series");
        t.open = field > 0;
        const float pad = 6f, gap = 4f;
        float inner = size - 2f * pad;
        float artH = inner - 2f * gap - 2f * Row;

        var art = ArtBox(t.rect, pad, pad, inner, artH);
        uint colour = RaceFlow.SeriesColour(s.ShortName, (int)s.Discipline);
        var stripes = Raw(art, "Stripes", RaceFlowArt.SeriesStripes(colour, t.open, (int)inner, (int)artH));
        Place(stripes.rectTransform, 0, 0, inner, artH);

        // The champion's car, at the largest whole-pixel scale that clears the chips, centred and 3 px low,
        // over a 3 px ink hard shadow. A series with no car yet shows its code instead.
        var car2d = SeriesCar(s.ShortName);
        if (car2d != null)
        {
            int scale = Mathf.Max(1, Mathf.FloorToInt(Mathf.Min((inner - 8f) / car2d.width, (artH - 32f) / car2d.height)));
            float bw = car2d.width * scale, bh = car2d.height * scale;
            float bx = Mathf.Floor((inner - bw) / 2f), by = Mathf.Floor((artH - bh) / 2f) + 3f;
            var shadow = Raw(art, "CarShadow", car2d);
            shadow.color = Pal.Ink;
            Place(shadow.rectTransform, bx + 3, by + 3, bw, bh);
            var car = Raw(art, "Car", car2d);
            car.color = t.open ? Color.white : Pal.Slate;
            Place(car.rectTransform, bx, by, bw, bh);
        }
        else
        {
            // Code, centred and 6 px low, over a 3 px ink hard shadow.
            string code = string.IsNullOrWhiteSpace(s.ShortName) ? "?" : s.ShortName.Trim().ToUpperInvariant();
            t.codeShadow = Big(art, "CodeShadow", code, Pal.Ink);
            t.code = Big(art, "Code", code, t.open ? Pal.Cream : Pal.Slate);
            float cw = Width(t.code), ch = _pixelifySize;
            float cx = Mathf.Floor((inner - cw) / 2f), cy = Mathf.Floor((artH - ch) / 2f) + 3f;
            Place(t.codeShadow.rectTransform, cx + 3, cy + 3, cw + 2, ch + 4);
            Place(t.code.rectTransform, cx, cy, cw + 2, ch + 4);
        }

        // Kind tag on an 80% ink chip, field chip on the right. A long kind is shortened rather than overlapping.
        string chip = RaceFlow.FieldChip(field);
        t.chip = Chip(art, "Field", chip, inner, Pal.Ink);
        string kind = RaceFlow.SeriesKind((int)s.Discipline);
        var probe = Silk(art, "Kind", kind, Pal.Slate, 1f);
        if (Width(probe) + 6f + 3f + 4f + t.chip.transform.parent.GetComponent<RectTransform>().sizeDelta.x + 3f > inner)
            probe.text = kind.Replace("OPEN WHEEL", "OPEN W.");
        float kw = Width(probe);
        var kindBg = Box(art, "KindChip", 3, 3, kw + 6, 12, Pal.Ink80);
        probe.transform.SetParent(kindBg, false);
        Place(probe.rectTransform, 3, 2, kw, 8);
        t.tag = probe;

        NameRow(t, pad, pad + artH + gap, inner, SeriesRoster.Label(s));
        t.sub = Mono(t.rect, "Field", "", t.open ? Pal.Sand : Pal.Slate);
        t.sub.text = Fit(t.sub, RaceFlow.FieldLine(field), inner);
        Place(t.sub.rectTransform, pad, pad + artH + gap + Row + gap, inner, Row);
        return t;
    }

    // First of the series' cars (RaceFlow.SeriesCarSprites) that exists in Resources. Loaded as a texture
    // because some are imported as Default rather than Sprite; point-filtered so a whole-number scale stays crisp.
    static Texture2D SeriesCar(string shortCode)
    {
        foreach (var name in RaceFlow.SeriesCarSprites(shortCode))
        {
            var tex = Resources.Load<Texture2D>(name);
            if (tex == null) continue;
            tex.filterMode = FilterMode.Point;
            return tex;
        }
        return null;
    }

    Tile CarTile(int i, float size)
    {
        var t = Frame(i, size, "Car");
        const float pad = 5f, gap = 3f;
        float inner = size - 2f * pad;
        float artH = inner - 2f * gap - 2f * Row;

        Driver d = i < _drivers.Count ? _drivers[i] : null;
        int number = d != null ? d.CarNumber : PlayerDriver.CarNumber;
        bool mine = d == null || d.CarNumber == PlayerDriver.CarNumber;

        var art = ArtBox(t.rect, pad, pad, inner, artH);
        var asphalt = Raw(art, "Asphalt", RaceFlowArt.Asphalt((int)inner, (int)artH));
        Place(asphalt.rectTransform, 0, 0, inner, artH);

        // Livery at native size, centred on whole pixels. The player's own car with no field keeps its paint.
        Sprite livery = null;
        string name = LiveryName(_carset ?? CupRoster2026.CarsetPrefix, number);
        if (name != null) livery = Resources.Load<Sprite>(name);
        if (livery != null)
        {
            var img = Img(art, "Livery", livery, Color.white);
            float w = livery.rect.width, h = livery.rect.height;
            Place(img.rectTransform, Mathf.Floor((inner - w) / 2f), Mathf.Floor((artH - h) / 2f), w, h);
        }
        else
        {
            var num = Mono(art, "NoPaint", "#" + number, Pal.Slate);
            float w = Width(num);
            Place(num.rectTransform, Mathf.Floor((inner - w) / 2f), Mathf.Floor((artH - Row) / 2f), w, Row);
        }

        if (mine)
        {
            var you = Silk(art, "YouText", "YOU", Pal.DarkInk, 1f);
            float yw = Width(you);
            var outline = Box(art, "You", inner - 2 - (yw + 6) - 1, 1, yw + 8, 14, Pal.Ink);
            var plate = Box(outline, "Plate", 1, 1, yw + 6, 12, Pal.Gold);
            you.transform.SetParent(plate, false);
            Place(you.rectTransform, 3, 2, yw, 8);
        }

        string label = d != null ? SeriesRoster.Label(d) : PlayerDriver.CareerName;
        string surname = d != null ? RaceFlow.Surname(d.FirstName, d.LastName, label) : RaceFlow.Surname(null, null, label);
        if (string.IsNullOrWhiteSpace(surname)) surname = "You";
        NameRow(t, pad, pad + artH + gap, inner, surname);

        float y2 = pad + artH + gap + Row + gap;
        t.number = Mono(t.rect, "Number", "#" + number, Pal.RedText);
        float nw = Width(t.number);
        Place(t.number.rectTransform, pad, y2, nw, Row);
        string team = d != null ? (d.TeamName ?? "") : "No field entered";
        t.sub = Mono(t.rect, "Team", "", Pal.Slate);
        float tw = Mathf.Max(0f, inner - nw - 4f);
        t.sub.text = Fit(t.sub, team, tw);
        Place(t.sub.rectTransform, pad + nw + 4f, y2, tw, Row);
        return t;
    }

    // The art slot: 2 px ink outline outside the box, children clipped to it.
    RectTransform ArtBox(RectTransform parent, float x, float y, float w, float h)
    {
        var outline = Box(parent, "ArtOutline", x - 2, y - 2, w + 4, h + 4, Pal.Ink);
        var art = NewRect("Art", parent);
        Place(art, x, y, w, h);
        art.gameObject.AddComponent<RectMask2D>();
        return art;
    }

    // A Silkscreen chip in the art box's top-right corner (3 px in, 2 px down): ink fill, padding 2 x 3.
    TextMeshProUGUI Chip(RectTransform art, string name, string text, float artW, Color fill)
    {
        var label = Silk(art, name + "Text", text, Pal.Sand, 1f);
        float w = Width(label);
        var bg = Box(art, name, artW - 3 - (w + 6), 2, w + 6, 12, fill);
        label.transform.SetParent(bg, false);
        Place(label.rectTransform, 3, 2, w, 8);
        return label;
    }

    void Restyle(int i)
    {
        if (i < 0 || i >= _tiles.Count) return;
        var t = _tiles[i];
        bool sel = i == _index;
        bool hover = t.hovered && !sel && !Handheld;

        t.fill.color = sel ? Pal.PanelSel : hover ? Pal.PanelHover : Pal.Panel;
        t.ring.color = sel ? Pal.Gold : Pal.Line;
        t.shadow.enabled = sel;
        t.cursor.enabled = sel;
        t.name.text = sel ? t.nameSelected : t.nameIdle;
        t.name.color = sel ? Pal.Cream : Pal.Sand;
        var p = t.name.rectTransform.anchoredPosition;
        t.name.rectTransform.anchoredPosition = new Vector2(t.nameX + (sel ? 8f : 0f), p.y);

        switch (_step)
        {
            case Step.Track:
                t.tag.color = sel ? Pal.Gold : Pal.Slate;
                t.chip.color = sel ? Pal.Cream : Pal.Sand;
                if (t.layout != null && t.idleArt != null) t.layout.texture = sel ? t.selectedArt : t.idleArt;
                if (t.unbuilt)
                {
                    // Not built yet: greyed out. The cursor can still rest on it; it can't be picked.
                    t.fill.color = Pal.ChipOff;
                    t.ring.color = sel ? Pal.Slate : Pal.Line;
                    t.name.color = Pal.Slate;
                    t.tag.color = t.chip.color = Pal.Line;
                    if (t.sub != null) t.sub.color = Pal.Slate;
                    if (t.layout != null)
                    {
                        t.layout.texture = t.idleArt;
                        t.layout.color = new Color(1f, 1f, 1f, 0.25f);
                    }
                }
                break;
            case Step.Series:
                t.tag.color = sel ? Pal.Gold : Pal.Slate;
                t.chip.color = t.open ? (sel ? Pal.Cream : Pal.Sand) : Pal.Slate;
                break;
        }

        // Bring the selected tile's frame above its neighbours' so the shadow and gold ring aren't overdrawn.
        if (sel) t.rect.SetAsLastSibling();
    }

    void HoverChanged(int i, bool on)
    {
        if (i < 0 || i >= _tiles.Count) return;
        _tiles[i].hovered = on;
        Restyle(i);
    }

    // Keep the selected tile (with its ring and shadow) inside the viewport, in whole pixels.
    void ScrollIntoView(int i, bool instant = false)
    {
        if (_content == null || _viewport == null || i < 0 || i >= _tiles.Count) return;
        float view = _viewport.rect.height > 0f ? _viewport.rect.height : _viewport.sizeDelta.y;
        float max = Mathf.Max(0f, _content.sizeDelta.y - view);
        var tile = _tiles[i].rect;
        float top = -tile.anchoredPosition.y - 3f - GridPadY, bottom = -tile.anchoredPosition.y + tile.sizeDelta.y + 4f + GridPadY;
        float y = _content.anchoredPosition.y;
        if (top < y) y = top;
        if (bottom > y + view) y = bottom - view;
        y = Mathf.Clamp(Mathf.Round(y), 0f, max);
        _scroll.StopMovement();
        _content.anchoredPosition = new Vector2(0f, y);
    }

    // ------------------------------------------------------------------ building blocks

    static RectTransform NewRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        return rt;
    }

    // Top-left placement in design px, y measured down from the parent's top edge.
    static void Place(RectTransform rt, float x, float y, float w, float h)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = new Vector2(Mathf.Round(x), -Mathf.Round(y));
        rt.sizeDelta = new Vector2(Mathf.Round(w), Mathf.Round(h));
    }

    static RectTransform Box(RectTransform parent, string name, float x, float y, float w, float h, Color colour)
    {
        var rt = NewRect(name, parent);
        var img = rt.gameObject.AddComponent<Image>();
        img.color = colour;
        img.raycastTarget = false;
        Place(rt, x, y, w, h);
        return rt;
    }

    static Image Img(RectTransform parent, string name, Sprite sprite, Color colour)
    {
        var rt = NewRect(name, parent);
        var img = rt.gameObject.AddComponent<Image>();
        img.sprite = sprite;
        img.color = colour;
        img.raycastTarget = false;
        return img;
    }

    static RawImage Raw(RectTransform parent, string name, Texture tex)
    {
        var rt = NewRect(name, parent);
        var img = rt.gameObject.AddComponent<RawImage>();
        img.texture = tex;
        img.raycastTarget = false;
        return img;
    }

    TextMeshProUGUI Text(Transform parent, string name, string content, TMP_FontAsset font, float size, Color colour,
                         float trackingPx)
    {
        var rt = NewRect(name, parent);
        var t = rt.gameObject.AddComponent<TextMeshProUGUI>();
        if (font != null) t.font = font;
        t.fontSize = size;
        t.characterSpacing = trackingPx / size * 100f;
        t.color = colour;
        t.alignment = TextAlignmentOptions.TopLeft;
        t.textWrappingMode = TextWrappingModes.NoWrap;
        t.overflowMode = TextOverflowModes.Overflow;
        t.raycastTarget = false;
        t.margin = Vector4.zero;
        t.text = content;
        return t;
    }

    // monogram Bold 16: titles, names, rows, values, buttons.
    TextMeshProUGUI Mono(Transform parent, string name, string content, Color colour) =>
        Text(parent, name, content, _mono, 16f, colour, 0f);

    // Silkscreen 8, tracked: tags, chips, small labels, key hints.
    TextMeshProUGUI Silk(Transform parent, string name, string content, Color colour, float trackingPx) =>
        Text(parent, name, content, _silk, 8f, colour, trackingPx);

    // Pixelify Sans Bold: the series code.
    TextMeshProUGUI Big(Transform parent, string name, string content, Color colour) =>
        Text(parent, name, content, _pixelify, _pixelifySize, colour, 1f);

    static float Width(TMP_Text t) => Mathf.Ceil(t.GetPreferredValues(t.text).x);

    // Cut to `maxWidth` with an ellipsis, the CSS text-overflow the design uses.
    static string Fit(TMP_Text t, string s, float maxWidth)
    {
        s ??= "";
        if (maxWidth <= 0f) return "";
        if (t.GetPreferredValues(s).x <= maxWidth) return s;
        string ellipsis = t.font != null && t.font.HasCharacter('…') ? "…" : "...";
        for (int n = s.Length - 1; n > 0; n--)
        {
            string cut = s.Substring(0, n).TrimEnd() + ellipsis;
            if (t.GetPreferredValues(cut).x <= maxWidth) return cut;
        }
        return ellipsis;
    }

    // Keycap: Silkscreen 8 in ink on cream, padding 1 x 4, 2 px slate drop below. Returns its right edge.
    float Keycap(RectTransform parent, string key, float x, float y)
    {
        var label = Silk(parent, "KeyText", key, Pal.KeyInk, 0f);
        float w = Width(label) + 8f;
        Box(parent, "Key_" + key + "_Drop", x, y + 2, w, 10, Pal.Slate);
        var cap = Box(parent, "Key_" + key, x, y, w, 10, Pal.Cream);
        label.transform.SetParent(cap, false);
        Place(label.rectTransform, 4, 1, w - 8f, 8);
        return x + w;
    }

    float Hint(RectTransform parent, string text, float x, float y)
    {
        var label = Silk(parent, "Hint_" + text, text, Pal.Slate, 1f);
        float w = Width(label);
        Place(label.rectTransform, x, y + 1, w, 8);
        return x + w;
    }

    // Header pill (the filter chips): fill, 2 px ink outline, Silkscreen caption. The rect
    // returned is the pill without its outline; the outline is drawn outside it, CSS-style.
    RectTransform Pill(RectTransform parent, string name, string caption, float tracking, float h,
                       Color fill, Color text, UnityEngine.Events.UnityAction onPress)
    {
        var rt = NewRect(name, parent);
        Box(rt, "Outline", -2, -2, 0, 0, Pal.Ink);   // sized below
        var face = Box(rt, "Face", 0, 0, 0, h, fill);
        float x = 6f;
        float y = Mathf.Floor((h - 8f) / 2f);
        var label = Silk(face, "Caption", caption, text, tracking);
        float lw = Width(label);
        Place(label.rectTransform, x, y, lw, 8);
        float w = x + lw + 6f - tracking;   // CSS letter-spacing trails the last glyph; padding is measured from the ink
        Place(face, 0, 0, w, h);
        Place((RectTransform)rt.Find("Outline"), -2, -2, w + 4, h + 4);
        rt.sizeDelta = new Vector2(Mathf.Round(w), h);

        var img = face.GetComponent<Image>();
        img.raycastTarget = true;
        var button = face.gameObject.AddComponent<Button>();
        button.transition = Selectable.Transition.None;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(() => { Deselect(); if (!_loading) onPress(); });
        face.gameObject.name = name;      // "Filter_OVAL" etc. carries the Button, for tests and taps
        rt.gameObject.name = name + "Pill";
        return rt;
    }

    // Footer confirm: the kit's red button, the pause menu's, with the confirm key's cap off a phone.
    RectTransform ConfirmButton(RectTransform parent, string verb)
    {
        var button = IronOvalUI.Button(parent, verb, verb, new Vector2(64f, 0f), ShowKeys ? ConfirmKey : null);
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(() => { Deselect(); ConfirmSelection(); });
        return (RectTransform)button.transform;
    }

    // A clicked Button stays the EventSystem's selection, and Enter would then press it again on top of this
    // screen's own Enter. Nothing here is navigated by selection, so let it go.
    static void Deselect()
    {
        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
    }

    static void DestroyNow(Object o)
    {
        if (Application.isPlaying) Destroy(o);
        else DestroyImmediate(o);
    }

    // PC hover: the idle tile's fill lifts to #1B2840.
    class TileHover : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public SingleRaceUI owner;
        public int index;
        public void OnPointerEnter(PointerEventData e) => owner.HoverChanged(index, true);
        public void OnPointerExit(PointerEventData e) => owner.HoverChanged(index, false);
    }
}
