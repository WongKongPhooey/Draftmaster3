using System.Collections.Generic;
using Draftmaster.Tracks;
using UnityEngine;

// Corner-of-screen track mini-map for the spline scenes. The main (and pit) centerline is baked
// once into a small texture — cream main loop, dim pit lane, notch at the start/finish — and the
// live cars are plotted over it every frame: dim square pips for AI, light blue for the player's
// teammates, green for the race leader, a bigger gold one for the player's car. World-aligned (no rotation), so it matches what the top-down camera shows.
//
// Iron Oval furniture: no plate and no frame — the line drawing lies straight over the race, held
// legible by an ink halo baked around it — and the pips are hard-edged squares rather than soft
// circles, since an anti-aliased dot next to pixel art reads as a rendering error.
//
// Self-bootstraps like HandlingTuner/RacingLineDisplay: builds only in scenes with a TrackBuilder,
// no wiring needed. Toggled from the pause menu; state persists in PlayerPrefs.
public class TrackMiniMap : MonoBehaviour
{
    public static TrackMiniMap Instance { get; private set; }

    const string PrefKey = "ShowMiniMap";

    [Header("Layout (UI pixels, before PixelGUI.Scale)")]
    [Tooltip("Mini-map square size.")]
    public float mapSize = 104f;
    [Tooltip("Map size in a grandstand. Bigger than in the car: there is no speedometer to clear, and the map " +
             "is most of what the screen has to say about the cars out of shot.")]
    public float standMapSize = 140f;
    [Tooltip("Distance from the screen's bottom-right corner.")]
    public Vector2 cornerMargin = new Vector2(8f, 8f);
    [Tooltip("Height (in the HUD's 1920x1080 reference units) to keep clear at the bottom right for the " +
             "speedometer dial, which is anchored there: 30 margin + 220 dial + 16 gap. Scaled to the real " +
             "screen the same way the HUD canvas scales, so the map clears the dial at any resolution.")]
    public float speedoClearance = 266f;

    [Header("Dots (UI pixels, before PixelGUI.Scale)")]
    public float aiDotSize = 3f;
    public float teammateDotSize = 4f;
    public float playerDotSize = 5f;   // the race leader's too
    [Tooltip("Left at clear, these take the theme's colours: dim for the field, accent gold for the player.")]
    public Color aiDotColor = new Color(0f, 0f, 0f, 0f);
    public Color playerDotColor = new Color(0f, 0f, 0f, 0f);
    [Tooltip("Brighter than the theme's green and blue, which are too muted to pick out at a few pixels across.")]
    public Color leaderDotColor = new Color(0.25f, 0.90f, 0.30f);
    public Color teammateDotColor = new Color(0.50f, 0.82f, 1f);
    [Tooltip("Also theme-defaulted when left at clear: the pit lane draws dim, the racing surface in the " +
             "primary text colour.")]
    public Color pitLaneColor = new Color(0f, 0f, 0f, 0f);
    public Color trackLineColor = new Color(0f, 0f, 0f, 0f);

    TrackBuilder _builder;
    TrackInfoV2 _bakedTrack;  // the geometry _mapTex was drawn from
    Texture2D _mapTex;
    Rect _worldRect;      // world-space bounds baked into the map texture
    float _pollTimer;
    // The AI field, off the register every SplineDriver already puts itself on — a minimap redraw is not
    // worth a whole-scene search, even once a second.
    System.Collections.Generic.IReadOnlyList<SplineDriver> _aiCars = System.Array.Empty<SplineDriver>();
    PlayerVehicleController _playerCar;
    readonly HashSet<SplineDriver> _teammates = new();   // refreshed on the poll

    public static bool Visible
    {
        get => Draftmaster.Weekend.FramePrefs.GetInt(PrefKey, 1) == 1;   // read from OnGUI, several times a frame
        set { PlayerPrefs.SetInt(PrefKey, value ? 1 : 0); Draftmaster.Weekend.FramePrefs.Invalidate(); }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (Instance != null) return;
        var go = new GameObject("TrackMiniMap");
        DontDestroyOnLoad(go);
        go.AddComponent<TrackMiniMap>();
    }

    void Awake()
    {
        useGUILayout = false;   // No GUILayout here: skip IMGUI's layout pass - half the OnGUI calls and the GUILayout garbage each frame (profiled 2026-12-17).
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }

    void OnDestroy() { if (Instance == this) Instance = null; }

    void Update()
    {
        _pollTimer -= Time.unscaledDeltaTime;
        if (_pollTimer > 0f) return;
        _pollTimer = 1f;

        // Follow the road the race is actually on, and redraw whenever it changes. This used to grab whatever
        // TrackBuilder a scene search turned up first and bake it once, and only look again once that builder
        // had been destroyed — so a map baked off the wrong road (a displaced package, or Watkins Glen, the
        // default track, picked up before the selected one) stayed on screen at every track after it.
        var current = ResolveBuilder();
        if (Draftmaster.Tracks.MiniMapBinding.NeedsRebake(_builder, _bakedTrack, current,
                                                          current != null ? current.track : null, _mapTex != null))
        {
            _builder = current;
            DropMap();
        }
        if (_builder == null) return;
        if (_mapTex == null) BakeMap();

        // Point at the field register and the car register; both stay current on their own, and positions
        // are read live each frame.
        _aiCars = RaceField.Drivers;
        // Asked again every poll, not only once the last answer has gone: after a team switch the car the player
        // left races on under the AI, and it has to become a teammate's pip. No answer keeps the last car.
        var local = PlayerVehicleController.Local;
        if (local != null || _playerCar == null || !_playerCar.isActiveAndEnabled) _playerCar = local;

        _teammates.Clear();
        for (int i = 0; i < _aiCars.Count; i++)
        {
            var car = _aiCars[i];
            if (car != null && car.TryGetComponent(out DriverLabel label) && label.teamId == 0) _teammates.Add(car);
        }
    }

    // The race scene's road is the active package's; the scene search is only for a hand-built test scene
    // with no package around its TrackBuilder.
    static TrackBuilder ResolveBuilder()
    {
        var active = TrackPackage.ActiveTrack;
        if (active != null && active.isActiveAndEnabled) return active;
        return FindAnyObjectByType<TrackBuilder>();
    }

    void DropMap()
    {
        if (_mapTex != null) Destroy(_mapTex);
        _mapTex = null;
        _bakedTrack = null;
    }

    void BakeMap()
    {
        if (_builder.track == null) return;
        var main = _builder.SampleCenterline();
        if (main == null || main.Count < 2) return;
        var pit = _builder.SamplePitCenterline();

        // World bounds over both splines, padded so the line's thickness never clips.
        Vector2 min = new Vector2(float.MaxValue, float.MaxValue);
        Vector2 max = new Vector2(float.MinValue, float.MinValue);
        void Grow(Vector2 p) { min = Vector2.Min(min, p); max = Vector2.Max(max, p); }
        for (int i = 0; i < main.Count; i++) Grow(_builder.transform.TransformPoint(main[i].position));
        for (int i = 0; i < pit.Count; i++) Grow(_builder.transform.TransformPoint(pit[i].position));
        Vector2 pad = (max - min) * 0.06f;
        min -= pad; max += pad;
        _worldRect = new Rect(min, max - min);

        const int N = 256;
        // Point filtering: the map is drawn at a whole-number scale like everything else in the kit, and
        // a bilinear track line smears into a grey haze at that size.
        _mapTex = new Texture2D(N, N, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
        var clear = new Color32(0, 0, 0, 0);
        var pxs = new Color32[N * N];
        for (int i = 0; i < pxs.Length; i++) pxs[i] = clear;

        void Stamp(Vector2 world, Color32 c, int radius)
        {
            Vector2 uv = WorldToMap01(world);
            int cx = Mathf.RoundToInt(uv.x * (N - 1));
            int cy = Mathf.RoundToInt(uv.y * (N - 1));
            for (int dy = -radius; dy <= radius; dy++)
            {
                for (int dx = -radius; dx <= radius; dx++)
                {
                    if (dx * dx + dy * dy > radius * radius) continue;
                    int x = cx + dx, y = cy + dy;
                    if (x < 0 || y < 0 || x >= N || y >= N) continue;
                    pxs[y * N + x] = c;
                }
            }
        }

        // Each line is stamped twice: an ink pass one pixel fatter, then the line itself over it. That
        // outline is what lets the map sit on the race with no plate under it — a cream line alone
        // disappears the moment it crosses a concrete apron or a white wall.
        Color32 ink = PixelGUI.Ink;
        for (int i = 0; i < pit.Count; i++)
            Stamp(_builder.transform.TransformPoint(pit[i].position), ink, 2);
        for (int i = 0; i < pit.Count; i++)
            Stamp(_builder.transform.TransformPoint(pit[i].position), Resolve(pitLaneColor, PixelGUI.TextDisabled), 1);
        for (int i = 0; i < main.Count; i++)
            Stamp(_builder.transform.TransformPoint(main[i].position), ink, 3);
        for (int i = 0; i < main.Count; i++)
            Stamp(_builder.transform.TransformPoint(main[i].position), Resolve(trackLineColor, PixelGUI.Text), 2);
        // Start/finish notch, slightly fatter than the line. Alarm red is the one place it is used here,
        // and it is a landmark rather than decoration.
        Stamp(_builder.transform.TransformPoint(main[0].position), PixelGUI.Danger, 4);

        _mapTex.SetPixels32(pxs);
        _mapTex.Apply();
        _bakedTrack = _builder.track;
    }

    Vector2 WorldToMap01(Vector2 world)
    {
        // Uniform scale (longest world side fills the map), centred on the shorter axis.
        float span = Mathf.Max(_worldRect.width, _worldRect.height);
        if (span <= 0f) return Vector2.zero;
        Vector2 centered = world - _worldRect.center;
        return new Vector2(0.5f + centered.x / span, 0.5f + centered.y / span);
    }

    // Up only while the player's own session is running — and then wherever they are, in the car or stood
    // on pit road during a practice, because the map is for the session rather than for the seat.
    //
    // The paddock is walkable for three days and the map has nothing to say about most of it: no field is
    // circulating, the player's car is parked, and a corner of the screen was being spent on a picture of an
    // empty circuit.
    //
    // RaceWeekend.SessionLive is the same gate the crew chief's headset uses. It covers a single race and a
    // lobby race too, neither of which has a weekend around it to ask.
    static bool DuringPlayersSession => RaceWeekend.SessionLive;

    // Sat in a grandstand watching another championship. The vantage only shows one length of circuit, so
    // without the map there is no telling where the rest of the field is — who is about to come past, who
    // has dropped off the back. The player's own car is parked, so there is no gold pip for it.
    static bool WatchingFromStand => GrandstandVisit.Watching;

    // Where the map was last drawn while it holds the top-right corner (landscape phone, touch controls up), or
    // null when it is not there — the caution flag and the practice clock, which otherwise use that corner,
    // step around it.
    public static Rect? TopRightRect =>
        Time.frameCount - _topRightFrame <= 1 ? _topRight : (Rect?)null;
    static Rect _topRight;
    static int _topRightFrame = -10;

    void OnGUI()
    {
        // `_builder == null` too: the road it was drawn from has gone (scene change) and the next poll has not
        // rebaked yet — no flash of the last track's map over the new one.
        bool stand = WatchingFromStand;
        if (!Visible || _mapTex == null || _builder == null || RacePauseMenu.IsPaused) return;
        if (!stand && !DuringPlayersSession) return;
        if (RaceDirector.InResults) return;   // the race is over; the results table has the screen

        // Sat above the speedometer rather than on top of it. This is IMGUI in raw screen pixels while the
        // dial is on a scaled canvas, so the clearance is converted with the same factor CanvasScaler uses
        // (Scale With Screen Size, 1920x1080, match 0.5 — the geometric mean of the two ratios). On foot in a
        // stand there is no dial, so the map takes the corner; the leave/timing prompts are bottom-centre and
        // the timing screen is down the left, so neither is in the way.
        float size = PixelGUI.Px(stand ? standMapSize : mapSize);
        size = Mathf.Min(size, Mathf.Min(Screen.width, Screen.height) * 0.4f);   // two-arg Min: no params array a frame
        float bottom = Screen.height - PixelGUI.Px(cornerMargin.y) - (stand ? 0f : speedoClearance * HudScale());
        // In the car with the Iron Oval HUD up, the old dial is stood down: sit just above the speed readout and
        // the TV / headset / team buttons instead, and below the tyre/draft/fuel/temp plate - shrunk to fit
        // between them rather than drawn behind the plate.
        if (!stand && IronOvalRaceHUD.DrawsLapCount && IronOvalRaceHUD.SpeedTop > 0f)
        {
            float gap = PixelGUI.Px(4f);
            bottom = Mathf.Min(IronOvalRaceHUD.SpeedTop, CornerButtonsTop()) - gap;
            float top = IronOvalRaceHUD.MetersBottom > 0f ? IronOvalRaceHUD.MetersBottom + gap : 0f;
            size = Mathf.Max(PixelGUI.Px(48f), Mathf.Min(size, bottom - top));
        }
        float right = Screen.width - PixelGUI.Px(cornerMargin.x);
        // Held upright for the swing camera, and on a desktop, the map stacks on the rev counter as one column: the
        // dial's width and its right edge, so the two (and, on a desktop, the meter plate above, which the dial
        // matches) read as one column down the right. Still shrunk if the meter plate leaves less height than that,
        // keeping the right edge on the dial's.
        var dial = IronOvalRaceHUD.DialRect;
        if (!stand && IronOvalRaceHUD.DrawsLapCount && (Screen.height > Screen.width || !PixelGUI.Handheld) && dial.width > 0f)
        {
            float top = IronOvalRaceHUD.MetersBottom > 0f ? IronOvalRaceHUD.MetersBottom + PixelGUI.Px(4f) : 0f;
            size = Mathf.Max(PixelGUI.Px(48f), Mathf.Min(dial.width, bottom - top));
            right = dial.xMax;
        }
        var rect = new Rect(right - size, bottom - size, size, size);
        // A phone held landscape with the touch controls up: the rev counter and the meter plate have gone down to
        // the foot of the screen beside the controls, so the map goes up into the top-right corner (inside the
        // safe area), as wide as the rev counter. The caution flag and the practice clock that used that corner
        // move off it (TopRightRect).
        bool topRight = !stand && IronOvalRaceHUD.DrawsLapCount && IronOvalRaceHUD.LandscapeTouchLayout;
        if (topRight)
        {
            size = dial.width > 0f ? dial.width : PixelGUI.Px(mapSize);
            var safe = TouchDriveControls.SafeRect;
            rect = new Rect(Mathf.Round(safe.xMax - PixelGUI.Px(cornerMargin.x) - size),
                            Mathf.Round(safe.y + PixelGUI.Px(cornerMargin.y)), size, size);
            _topRight = rect;
            _topRightFrame = Time.frameCount;
        }

        // No plate and no frame behind it: the map is a line drawing laid straight over the race, which
        // keeps the corner of the screen looking out at the track rather than at a box. What used to be
        // the plate's job — holding the line visible over a pale piece of tarmac — is done by the ink
        // halo baked around the line in BakeMap, so the map still reads with nothing behind it.
        GUI.color = Color.white;
        GUI.DrawTexture(rect, _mapTex);

        // Drawn least important first, so the cars worth finding sit on top of anybody they are racing with: the
        // field, the teammates, the leader, the player.
        var leader = LeaderCar(stand);
        var player = _playerCar != null ? _playerCar.transform : null;
        DrawField(rect, leader, player, MiniMapPip.Field);
        DrawField(rect, leader, player, MiniMapPip.Teammate);
        if (leader != null && leader != player && leader.gameObject.activeInHierarchy)
            DrawPip(rect, leader, MiniMapPip.Leader);
        if (player != null && !stand)
            DrawPip(rect, player, MiniMapPips.For(leader == player, true, false));
        GUI.color = Color.white;
    }

    // The car leading the race, or null when there is no race on: in practice and qualifying nobody leads, the
    // running order is only who has driven furthest.
    static Transform LeaderCar(bool stand)
    {
        if (stand)
        {
            var watched = GrandstandRaceDirector.Current != null ? GrandstandRaceDirector.Current.Leader : null;
            return watched != null ? watched.transform : null;
        }
        if (!RaceWeekend.IsRaceSession) return null;
        var tracker = RacePositionTracker.Instance;
        return tracker != null && tracker.Order.Count > 0 ? tracker.Order[0].tf : null;
    }

    // Every AI car that gets this kind of pip. The leader and the player's own car (it carries a SplineDriver too,
    // for the AI hand-off) are drawn on their own.
    void DrawField(Rect rect, Transform leader, Transform player, MiniMapPip pip)
    {
        for (int i = 0; i < _aiCars.Count; i++)
        {
            var car = _aiCars[i];
            if (car == null || !car.isActiveAndEnabled) continue;
            var tf = car.transform;
            if (tf == leader || tf == player) continue;
            if (MiniMapPips.For(false, false, _teammates.Contains(car)) == pip) DrawPip(rect, tf, pip);
        }
    }

    void DrawPip(Rect rect, Transform car, MiniMapPip pip)
    {
        switch (pip)
        {
            case MiniMapPip.Leader: DrawDot(rect, car.position, leaderDotColor, playerDotSize); break;
            case MiniMapPip.Player: DrawDot(rect, car.position, Resolve(playerDotColor, PixelGUI.Gold), playerDotSize); break;
            case MiniMapPip.Teammate: DrawDot(rect, car.position, teammateDotColor, teammateDotSize); break;
            default: DrawDot(rect, car.position, Resolve(aiDotColor, PixelGUI.TextDim), aiDotSize); break;
        }
    }

    // What CanvasScaler does to the HUD at this resolution, so a measurement taken off the speedometer's
    // RectTransform means the same thing here.
    static float HudScale() =>
        Mathf.Sqrt(Mathf.Max(0.0001f, (Screen.width / 1920f) * (Screen.height / 1080f)));

    // An unset (fully transparent) inspector colour means "use the theme", so the palette stays in one
    // place while a scene can still override a pip by hand.
    static Color Resolve(Color authored, Color themed) => authored.a > 0f ? authored : themed;

    // Top edge (screen pixels from the top) of the bottom-right button row - the broadcast TV, the crew chief's
    // headset and the team swap buttons beside them - when any of it is up; the screen's foot otherwise. They
    // are on the 640x360 canvas grid, lifted over the touch pedals.
    static CrewChiefController _chief;
    static float _chiefLookAt;

    static float CornerButtonsTop()
    {
        float up = 0f;
        var tv = BroadcastController.Current;
        if (tv != null && tv.CornerButtonShown) up = Mathf.Max(up, tv.buttonCorner.y + tv.buttonSize);
        if (_chief == null && Time.unscaledTime >= _chiefLookAt)
        {
            _chief = FindFirstObjectByType<CrewChiefController>();
            _chiefLookAt = Time.unscaledTime + 1f;   // not every OnGUI pass
        }
        var chief = _chief;
        if (chief != null && chief.CornerButtonShown) up = Mathf.Max(up, chief.buttonCorner.y + chief.buttonSize);
        if (up <= 0f) return Screen.height;
        float scale = Draftmaster.Controls.DriveOrientation.CanvasScale(Screen.width, Screen.height, PixelUITheme.ReferenceHeight, PixelGUI.HandheldDpi);
        return Screen.height - up * scale - TouchDriveControls.PedalsTopFromBottom;
    }

    void DrawDot(Rect mapRect, Vector2 world, Color color, float size)
    {
        Vector2 uv = WorldToMap01(world);
        if (uv.x < -0.05f || uv.x > 1.05f || uv.y < -0.05f || uv.y > 1.05f) return;
        float s = PixelGUI.Px(size);
        // Whole pixels, or a pip lands on a half-pixel and blurs against everything else on the screen.
        float x = Mathf.Round(mapRect.x + uv.x * mapRect.width - s * 0.5f);
        float y = Mathf.Round(mapRect.y + (1f - uv.y) * mapRect.height - s * 0.5f); // GUI space runs y-down
        // 1px ink surround, so a pip stays visible where it crosses a track line of its own colour.
        float b = PixelGUI.Px(1f);
        PixelGUI.Fill(new Rect(x - b, y - b, s + b * 2f, s + b * 2f), PixelGUI.Ink);
        PixelGUI.Fill(new Rect(x, y, s, s), color);
    }

}
