using System.Collections.Generic;
using UnityEngine;
using Draftmaster.Controls;

// Times every car's laps off the RacePositionTracker's lap counter. A lap only counts if the car
// stayed on legal surface and never hit a wall: going fully off onto grass/gravel or a barrier
// contact invalidates the lap in progress (paved tarmac runoff and painted kerbs are legal, and
// "fully off" means all four wheels — see OnLegalSurface). Driving the
// pit lane voids the lap outright — timing re-arms at the next start/finish crossing.
// The crew-chief timing screen (TimingScreenUI) reads Rows; a small HUD shows the player's
// last/best lap and flashes when their current lap is invalidated.
public class LapTimingManager : MonoBehaviour
{
    public static LapTimingManager Instance { get; private set; }

    [Tooltip("Track used for the off-surface check. Auto-found if empty.")]
    public TrackBuilder track;
    float _trackSearchTimer;   // seconds until the next look for an authored TrackBuilder
    [Tooltip("Barrier closing speed (m/s) below which a wall brush does NOT invalidate the lap.")]
    public float wallHitMinClosingSpeed = 1.5f;
    [Tooltip("Half a car width (m). Track limits are judged at the car's inside wheels, not at its centre, " +
             "so a lap survives while any part of the car is still on the road or its kerb.")]
    public float carHalfWidth = 1f;
    // Draw the player's lap / last / best strip. Every session starts with it hidden and F1 (or the pad's lap-timing
    // button) brings it up. Not serialised: a scene that saved it as visible would otherwise put it back on screen.
    [System.NonSerialized] public bool showPlayerHud = false;
    [Tooltip("Key toggling the lap readout (iRacing-style F1).")]
    public KeyCode toggleKey = KeyCode.F1;

    [Header("Timing strip")]
    [Tooltip("Steps the strip down from PixelGUI.Scale. The kit's display scale is sized for menus read " +
             "at rest; a lap counter glanced at on the way into a corner wants to be smaller than that. " +
             "0 draws it at full kit scale.")]
    public int stripScaleStep = 1;
    [Tooltip("Gap between the strip and the bottom edge of the screen, in strip pixels.")]
    public float stripBottomMargin = 6f;

    GUIStyle _stripStyle;
    float _stripStyleScale = -1;

    public class CarTimes
    {
        public Transform tf;
        public string name;
        public int carNumber;
        public bool isPlayer;

        public bool lapStarted;       // a timed lap is in progress
        public bool valid;            // ... and it hasn't been invalidated yet
        public float lapStartTime;
        public int prevLap;

        public float lastLap = -1f;
        public bool lastValid;
        public float lastLapAt = -1f; // Time.time the last lap was completed
        public float bestLap = -1f;
        public int lapsCompleted;     // valid laps only

        // Line to line, whatever happened in between: a lap down pit road or off the track counts, as on a real timing
        // screen. For the crew chief's pace screen; the session's times are the ones above. -1 = none yet.
        public float previousLap = -1f;
        public float crossedAt = -1f; // Time.time the car last crossed the line

        public bool hooked;           // wall-hit event wired
        public float invalidFlashUntil;
        // The car was moved rather than driven (a tow home). Whatever its lap counter did across the jump
        // is not a lap: re-baseline against it on the next pass instead of reading it as a line crossing.
        public bool resync;

        public float CurrentLapTime(float now) => lapStarted ? now - lapStartTime : -1f;
    }

    readonly Dictionary<Transform, CarTimes> _cars = new();
    readonly List<CarTimes> _rows = new();
    public IReadOnlyList<CarTimes> Rows => _rows;

    CarTimes _player;

    // Session order: fastest lap first, cars with no time yet at the back, ordered by laps run. This is
    // what decides a practice or qualifying session, so the timing screen, the Tab board and the grid
    // PracticeDirector captures all rank on it.
    public void RankByBest(List<CarTimes> into)
    {
        into.Clear();
        for (int i = 0; i < _rows.Count; i++)
            if (_rows[i] != null && _rows[i].tf != null) into.Add(_rows[i]);
        into.Sort(CompareByBest);
    }

    public static int CompareByBest(CarTimes a, CarTimes b)
    {
        bool aHas = a.bestLap > 0f, bHas = b.bestLap > 0f;
        if (aHas != bHas) return aHas ? -1 : 1;
        if (aHas) return a.bestLap.CompareTo(b.bestLap);
        return b.lapsCompleted.CompareTo(a.lapsCompleted);
    }

    public static LapTimingManager Ensure()
    {
        if (Instance == null)
        {
            var go = new GameObject("LapTimingManager");
            Instance = go.AddComponent<LapTimingManager>();
        }
        return Instance;
    }

    void Awake()
    {
        useGUILayout = false;   // No GUILayout here: skip IMGUI's layout pass - half the OnGUI calls and the GUILayout garbage each frame (profiled 2026-12-17).
        Instance = this;
    }
    void OnDestroy() { if (Instance == this) Instance = null; }

    void Update()
    {
        if ((toggleKey != KeyCode.None && LegacyKeys.Down(toggleKey)) || PadInput.PressedDriving(PadBindings.LapTiming))
            showPlayerHud = !showPlayerHud;
        // The loaded package knows its own builder; only an authored scene needs looking through, and
        // then on a timer — this used to be a whole-scene search on every frame of every session that
        // has no track in it at all (the paddock, the garage, a menu sat behind the HUD).
        if (track == null)
        {
            track = TrackPackage.ActiveTrack;
            if (track == null)
            {
                _trackSearchTimer -= Time.unscaledDeltaTime;
                if (_trackSearchTimer <= 0f)
                {
                    _trackSearchTimer = 0.5f;
                    track = FindFirstObjectByType<TrackBuilder>();
                }
            }
        }
        var rt = RacePositionTracker.Instance;
        if (rt == null || track == null) return;

        var order = rt.Order;
        for (int i = 0; i < order.Count; i++)
        {
            var e = order[i];
            if (e == null || e.tf == null) continue;

            if (!_cars.TryGetValue(e.tf, out var c))
            {
                c = new CarTimes { tf = e.tf, prevLap = e.lap };
                _cars[e.tf] = c;
                _rows.Add(c);
            }
            c.name = e.name;
            c.carNumber = e.carNumber;
            c.isPlayer = e.isPlayer;
            if (c.isPlayer) _player = c;
            HookWallHits(c);

            // Towed home. The car crossed no line to get here, so the lap counter's answer on this pass is
            // taken as the new baseline and nothing is timed off it. Without this the clock the tow had just
            // stopped was started again on the very next frame by the jump the tow itself caused.
            if (c.resync)
            {
                c.resync = false;
                c.lapStarted = false;
                c.prevLap = e.lap;
                c.previousLap = c.crossedAt = -1f;
                continue;
            }

            float crossTime = 0f;
            if (e.lap > c.prevLap)
            {
                // Crossed the line going forward. The crossing was detected up to a frame late, so pull the instant back
                // by how far past the line the car already is (the tracker measures prevDist from the line, on pit road too).
                crossTime = Time.time - Mathf.Min(e.prevDist / Mathf.Max(e.speedMps, 1f), 0.25f);
                c.previousLap = c.crossedAt >= 0f ? crossTime - c.crossedAt : -1f;
                c.crossedAt = crossTime;
            }
            else if (e.lap < c.prevLap) c.previousLap = c.crossedAt = -1f;   // backed up across it

            // Pit lane voids the lap in progress; timing re-arms at the next line crossing.
            //
            // An AI reports that off its own spline. The free-driven player has no spline running, so they
            // are judged by the surface they are on instead — the same test RacePositionTracker locates a
            // spline-less car with. Without it the one car whose clock is actually on screen was the one
            // car the pit rule never applied to: the player's lap timer ran on down pit road, and on
            // through a tow back to the box. Only the local player pays for the surface test; every other
            // spline-less car in the scene is a network puppet whose timing is its own client's business.
            bool judged = e.isPlayer || (e.spline != null && e.spline.enabled);
            bool onPit = judged && PitRoad.IsOn(e.spline, track, e.tf.position);
            if (onPit)
            {
                c.lapStarted = false;
                c.prevLap = e.lap;
                continue;
            }

            // Fully off the track surface (grass/gravel) invalidates the running lap.
            if (c.lapStarted && c.valid && !OnLegalSurface(track, e.tf.position, carHalfWidth))
                Invalidate(c);

            if (e.lap > c.prevLap)
            {
                if (c.lapStarted)
                {
                    float t = crossTime - c.lapStartTime;
                    c.lastLap = t;
                    c.lastValid = c.valid;
                    c.lastLapAt = crossTime;
                    if (c.valid && t > 5f)
                    {
                        c.lapsCompleted++;
                        if (c.bestLap < 0f || t < c.bestLap) c.bestLap = t;
                    }
                }
                c.lapStartTime = crossTime;
                c.lapStarted = true;
                c.valid = true;
            }
            else if (e.lap < c.prevLap)
            {
                // Backed up across the line — abandon the lap.
                c.lapStarted = false;
            }
            c.prevLap = e.lap;
        }

        // Drop despawned cars.
        for (int i = _rows.Count - 1; i >= 0; i--)
        {
            if (_rows[i].tf == null)
            {
                if (_rows[i] == _player) _player = null;
                _rows.RemoveAt(i);
            }
        }
        var dead = new List<Transform>();
        foreach (var kv in _cars) if (kv.Key == null) dead.Add(kv.Key);
        for (int i = 0; i < dead.Count; i++) _cars.Remove(dead[i]);
    }

    // Is a car sitting here still within track limits?
    //
    // Paved (tarmac) runoff is legal — running wide onto it costs time but keeps the lap — and so is a
    // kerb, which sits outboard of the road ribbon but is track as far as the rules are concerned.
    //
    // The test is taken at the car's INSIDE wheels rather than at its centre, because a painted kerb is
    // only a metre or two wide: put the car on one and its centre is already past the kerb's outer edge
    // and over whatever is behind it, while three of its wheels are still on tarmac. Judging the centre
    // point threw away a lap for riding a kerb, which is the one thing kerbs are painted there for.
    public static bool OnLegalSurface(TrackBuilder track, Vector3 carCentre, float carHalfWidth)
    {
        if (track == null) return true;
        if (track.IsOnSurface(carCentre, out _) || IsPaved(carCentre)) return true;

        Vector3 insideWheels = track.InboardOf(carCentre, Mathf.Max(0f, carHalfWidth));
        return track.IsOnSurface(insideWheels, out _) || IsPaved(insideWheels);
    }

    static bool IsPaved(Vector3 worldPos) =>
        SurfaceField.TryGetSurface(worldPos, out var surf)
        && (surf == TrackEnvironment.SurfaceType.TarmacRunoff
            || surf == TrackEnvironment.SurfaceType.Kerb);

    // Throw away the lap a car is on without scoring it. The tow calls this the moment the hook goes on:
    // the lap ended in the wall, and a clock left running while the crew beat the panels out for two
    // minutes would hand back a lap time measured in minutes. Timing re-arms at the next line crossing,
    // exactly as it does for a car that came down the pit lane.
    public void AbandonLap(Transform car)
    {
        if (car == null) return;
        if (!_cars.TryGetValue(car, out var c)) return;
        c.lapStarted = false;
        c.valid = false;
        c.resync = true;
    }

    // A car was given laps, or had them taken back, without driving them (RacePositionTracker.AwardLap / TakeLaps). Its
    // count moves but it has crossed no line: without this a free pass was timed as a lap, seconds long, and could stand
    // as the car's best.
    public void ShiftLapCount(Transform car, int laps)
    {
        if (car != null && _cars.TryGetValue(car, out var c)) c.prevLap += laps;
    }

    void Invalidate(CarTimes c)
    {
        if (!c.lapStarted || !c.valid) return;
        c.valid = false;
        if (c.isPlayer) c.invalidFlashUntil = Time.time + 2.5f;
    }

    // Runs for every car every frame. The lambda lives in its own method: a lambda capturing `c` here would
    // have the compiler allocate its closure at the top of this method, on every call, already-hooked or not
    // (44 allocations a frame, profiled 2026-12-17).
    void HookWallHits(CarTimes c)
    {
        if (c.hooked || c.tf == null) return;
        var vc = c.tf.GetComponent<VehicleCollision>();
        if (vc != null) SubscribeWallHits(vc, c);
        c.hooked = true;
    }

    void SubscribeWallHits(VehicleCollision vc, CarTimes c) =>
        vc.BarrierHit += closingSpeed =>
        {
            if (closingSpeed >= wallHitMinClosingSpeed) Invalidate(c);
        };

    public static string Format(float t)
    {
        if (t < 0f) return "--:--.---";
        int mins = (int)(t / 60f);
        return $"{mins}:{t - mins * 60f:00.000}";
    }

    // Where the top of the timing strip was last drawn, in GUI pixels, or null when it is not on screen. The
    // qualifying clock stacks on it when a phone is upright and the top of the screen has no room left.
    public static float? StripTop =>
        Instance != null && Time.frameCount - Instance._stripDrawnFrame <= 1 ? StripTopY : (float?)null;
    static float StripTopY;
    int _stripDrawnFrame = -10;

    void OnGUI()
    {
        if (!showPlayerHud || _player == null) return;
        if (RaceDirector.InResults) return;   // best laps are in the results table now

        // The timing strip, Iron Oval: framed plate, the data face so the digits hold their columns as
        // they run, and the invalidation notice in alarm red under it — the one thing here worth shouting.
        //
        // Along the bottom edge rather than the top. Lap, last and best are read on a straight, not in a
        // corner, so they belong under the action instead of across the road the driver is looking down.
        // Drawn a step below the kit's display scale as well: at full scale on a 1440p screen the strip
        // was a banner as wide as a third of the windscreen.
        float s = StripScale;
        var style = StripStyle(s);
        bool invalid = Time.time < _player.invalidFlashUntil;

        string cur = _player.lapStarted
            ? Format(_player.CurrentLapTime(Time.time)) + (_player.valid ? "" : " ✕")
            : "--:--.---";
        string strip = $"Lap {cur}   Last {Format(_player.lastLap)}   Best {Format(_player.bestLap)}";

        // The plate's frame is 9-sliced at the kit's own scale whatever size the text inside is set at,
        // so the inset that clears it is measured there; only the margin inside it follows the strip.
        // Width comes off the text rather than a literal, or a smaller face leaves a half-empty plate.
        float pad = PixelGUI.Px(4f) + 6f * s;
        float line = style.fontSize + 2f * s;
        float w = Mathf.Ceil(style.CalcSize(PixelGUI.TempContent(strip)).x) + pad * 2f;
        float h = line + (invalid ? line : 0f) + pad * 2f;
        float x = Mathf.Round((Screen.width - w) * 0.5f);
        float y = Mathf.Round(Screen.height - h - stripBottomMargin * s);
        // A phone turned upright for the swing camera has the pedals and the wheel along the bottom edge
        // with no gap between them for the strip, so it stands on top of them instead.
        if (DriveOrientationController.Portrait && TouchDriveControls.Active)
            y = Mathf.Round(Screen.height - TouchDriveControls.ControlsTopFromBottom - h - stripBottomMargin * s);
        // Held landscape, the rev counter and the meter plate stand along the foot of the screen beside the touch
        // controls (IronOvalRaceHUD.LandscapeTouchLayout): where the strip would run under either, it stands on top.
        var footTop = IronOvalRaceHUD.FootReadoutTop(x, x + w);
        if (footTop.HasValue) y = Mathf.Min(y, Mathf.Round(footTop.Value - h - stripBottomMargin * s));
        StripTopY = y;
        _stripDrawnFrame = Time.frameCount;

        var plate = new Rect(x, y, w, h);
        PixelGUI.Panel(plate);
        if (PixelGUI.KeyTab(plate, toggleKey == KeyCode.None ? "" : toggleKey.ToString(), PadBindings.LapTiming))
        {
            showPlayerHud = false;
            return;
        }
        GUI.Label(new Rect(x + pad, y + pad, w - pad * 2f, line), strip, style);

        if (invalid)
        {
            var prev = style.normal.textColor;
            style.normal.textColor = PixelGUI.Danger;
            GUI.Label(new Rect(x + pad, y + pad + line, w - pad * 2f, line), "Lap Invalidated", style);
            style.normal.textColor = prev;
        }
    }

    // Whole integer steps down only: a pixel face resampled to a fraction of its own cell loses its stems.
    float StripScale => Mathf.Max(1f, PixelGUI.Scale - Mathf.Max(0, stripScaleStep));

    // The kit's data style at the strip's own scale. PixelGUI.Data is built at the display scale and
    // shared, so it cannot be resized here without shrinking every other readout on the screen with it.
    GUIStyle StripStyle(float scale)
    {
        if (_stripStyle != null && _stripStyleScale == scale) return _stripStyle;
        var theme = PixelGUI.Theme;
        var style = new GUIStyle
        {
            font = theme != null ? theme.imguiFont : null,
            fontSize = Mathf.RoundToInt(16 * scale),   // the data face's 16pt cell, the size the kit sets every readout at
            alignment = TextAnchor.MiddleCenter,
        };
        style.normal.textColor = PixelGUI.Text;
        _stripStyle = style;
        // Only remembered once the face is really there. The theme loads out of Resources, and a style
        // cached on the one frame it was still null would keep the fallback font for the whole session.
        _stripStyleScale = style.font != null ? scale : -1;
        return _stripStyle;
    }
}
