using System.Collections.Generic;
using Draftmaster.Tracks;
using UnityEngine;

// Puts the oval lane AI (Docs/Oval-Lanes.md, stages 1-3) into live races. Under green on an oval, every AI car on
// the main track is given one of the two lanes - its train, its spacing and its passing by lane change then run as
// in the sim. Off the green (pre-grid, the formation lap, a full-course caution) the lanes it gave are taken back,
// so the formation brain lines the field up two-wide and single file exactly as before, and the next green hands
// them out again from wherever the cars are.
//
// Which lane: the one the car is nearest. Cars alongside each other at the green (a rolling start's two-wide rows)
// are split so the one further toward the infield takes the inside lane and the other the outside, never both into
// one lane. A car alongside one that already has a lane takes the other.
//
// No snap: the lane replaces the car's line (and its formation offsets) at once, so the car is handed its lane with
// lateralOffset set to where it already is relative to the lane line, and that offset is eased off at the racing
// brain's sideways rate (AIRacingBehaviour eases lateralOffset to 0 under green; a practice stint car, which it
// leaves alone, is eased here).
//
// Not on road courses (SplineDriver ignores ovalLane there anyway) and not on the plate tracks, which keep their
// three-wide pack AI. Cars a test or a scene set a lane on by hand are left alone. Self-bootstraps: no scene wiring.
// Pause menu > "Lane AI" turns it off for an A/B (PlayerPrefs OvalLaneAI, default on).
[DefaultExecutionOrder(-60)]   // before SplineDriver's FixedUpdate, so a lane given this step is laid this step
public class OvalLaneDirector : MonoBehaviour
{
    public static OvalLaneDirector Instance { get; private set; }

    public const string PrefKey = "OvalLaneAI";
    static int _enabled = -1;   // cached pref: -1 unread

    // On/off, surfaced in the pause menu. Persisted; applies live (off hands every lane back at once).
    public static bool Enabled
    {
        get
        {
            if (_enabled < 0) _enabled = PlayerPrefs.GetInt(PrefKey, 1);
            return _enabled == 1;
        }
        set
        {
            _enabled = value ? 1 : 0;
            PlayerPrefs.SetInt(PrefKey, _enabled);
        }
    }

    // Whether lanes can be raced on the track the field is on right now (the pause menu offers the toggle then).
    public static bool Applies => Instance != null && Instance._lanesFor != null && !TrackConditions.AiPackRacing;

    [Tooltip("Cars alongside each other (m along the track, centre to centre) are split across the two lanes rather than both given the nearer one.")]
    public float alongsideMetres = 6f;
    [Tooltip("Across the track (m, centre to centre) within which two cars count as alongside.")]
    public float alongsideLateral = 4.5f;
    [Tooltip("Most cars given a lane in one physics step. Each one re-lays its line and speed plan; spreading a 40-car green over a few steps keeps that off one frame on a phone.")]
    public int maxAssignPerStep = 8;
    [Tooltip("Most sideways offset (m) a car is handed its lane with; further out than this and it starts this far from the lane line.")]
    public float maxHandoverOffset = 3.5f;
    [Tooltip("Sideways rate (m/s) a practice stint car's handover offset is eased off at (AIRacingBehaviour.maxLateralSpeed).")]
    public float handoverEaseRate = 1.6f;

    // The cars this director gave a lane to (and so may take it back from).
    readonly HashSet<SplineDriver> _given = new();
    readonly List<SplineDriver> _release = new();
    // Practice stint cars still easing their handover offset (the racing brain leaves lateralOffset alone for them).
    readonly HashSet<SplineDriver> _easing = new();

    // The track the lanes below were built for, and the lanes themselves on its centreline samples.
    TrackBuilder _lanesFor;
    TrackBuilder _checked;
    float[] _sampleDistance, _inside, _outside;
    float _lapLength, _insideSide;
    SplineDriver _safetyCarDriver;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (Instance != null) return;
        var go = new GameObject("OvalLaneDirector");
        DontDestroyOnLoad(go);
        go.AddComponent<OvalLaneDirector>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }

    void OnDestroy() { if (Instance == this) Instance = null; }

    void FixedUpdate()
    {
        var drivers = RaceField.Drivers;
        TrackBuilder track = null;
        float driverLap = 0f;
        for (int i = 0; i < drivers.Count && track == null; i++)
            if (drivers[i] != null && drivers[i].isActiveAndEnabled)
            {
                track = drivers[i].track;
                driverLap = drivers[i].TrackLength;
            }
        RefreshLanes(track, driverLap);

        _given.RemoveWhere(d => d == null);
        EaseHandovers();
        bool live = Enabled && RaceStart.IsGreen && _lanesFor != null && !TrackConditions.AiPackRacing;
        if (!live)
        {
            ReleaseAll();
            if (!RaceStart.IsGreen) _greenReported = false;
            return;
        }
        if (!_greenReported && RaceStart.SecondsSinceGreen >= 1f)
        {
            _greenReported = true;
            ReportHandover(drivers);
        }

        int budget = Mathf.Max(1, maxAssignPerStep);
        for (int i = 0; i < drivers.Count && budget > 0; i++)
        {
            var d = drivers[i];
            if (!Eligible(d) || d.ovalLane != OvalLanes.Lane.None) continue;
            var lane = Choose(d, drivers);
            if (lane == OvalLanes.Lane.None) continue;
            d.ovalLane = lane;
            d.RelayLaneNow();   // lay the lane now, to hand it over from where the car is relative to its line
            d.ReseedLineSmoothing();   // and place it on that line from this step, not the old one still smoothing out
            // Off the line it is meant to be on now: its start lane while it holds one (SplineDriver.startLanes).
            // Not counting a pit-road merge still running out (SplineDriver.MergeLateralBias): that is already
            // carried on top of whatever line the car is given, and counted here too it doubled - a car just off
            // pit road was handed its whole merge again and stepped that far further off the track.
            float off = d.CarLateral - d.MergeLateralBias - d.LaneTargetLateralAt(d.CentreDistanceOnTrack);
            d.lateralOffset = Mathf.Clamp(off, -maxHandoverOffset, maxHandoverOffset);
            // Merging, what the handover cannot hold goes onto the merge, so the new line never steps the car across.
            if (d.Merging) d.AddToMerge(off - d.lateralOffset);
            _given.Add(d);
            if (d.TryGetComponent<PracticeAIStint>(out _)) _easing.Add(d);
            budget--;
        }
    }

    void EaseHandovers()
    {
        if (_easing.Count == 0) return;
        _release.Clear();
        float step = handoverEaseRate * Time.fixedDeltaTime;
        foreach (var d in _easing)
        {
            if (d == null) { _release.Add(d); continue; }
            if (PitRoad.IsDrivingDown(d)) continue;
            d.lateralOffset = Mathf.MoveTowards(d.lateralOffset, 0f, step);
            if (Mathf.Abs(d.lateralOffset) < 0.001f) _release.Add(d);
        }
        for (int i = 0; i < _release.Count; i++) _easing.Remove(_release[i]);
    }

    // Hands back every lane this director gave, once the car is not mid lane change (a move lasts ~3 s and is
    // left to land: dropping the lane mid-blend would snap its line sideways). The car stays where it is across the
    // road: what separates it from its own line now is handed to whoever drives it next as their tactical offset -
    // the caution's formation brain (a caution is when lanes go), or the racing brain (the Lane AI toggled off under
    // green) - who eases it from there. Dropped bare, the line stepped from the lane to the car's racing line and the
    // formation brain took up a tactical offset the lane car never drove (the lane pick's, on the player's Auto car).
    void ReleaseAll()
    {
        if (_given.Count == 0) return;
        _release.Clear();
        foreach (var d in _given)
            if (d == null || !d.LaneChanging) _release.Add(d);
        for (int i = 0; i < _release.Count; i++)
        {
            var d = _release[i];
            _given.Remove(d);
            _easing.Remove(d);
            if (d == null) continue;
            float tactical = d.ReleaseOvalLaneInPlace();
            if (float.IsNaN(tactical)) continue;
            if (RaceStart.UnderSafetyCar && d.TryGetComponent<FormationController>(out var fc) && fc.isActiveAndEnabled)
                fc.TakeLateral(tactical);
            else if (d.TryGetComponent<AIRacingBehaviour>(out var racer) && racer.isActiveAndEnabled)
                racer.TakeLateral(tactical);
            else
                d.LeaveTacticalOffset(tactical);
        }
    }

    // A second after each green: how many cars hold a lane, and why any that don't were passed over. Texas
    // 2026-11-11: live, no car in a 44-car field was ever lane-following after the green (the sims hand every lane
    // out in ~0.1 s), and nothing in the log said why.
    bool _greenReported;
    void ReportHandover(IReadOnlyList<SplineDriver> drivers)
    {
        int laned = 0, following = 0;
        var why = new Dictionary<string, int>();
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null || !d.isActiveAndEnabled) continue;
            if (d.ovalLane != OvalLanes.Lane.None) { laned++; if (d.LaneFollowing) following++; continue; }
            string r = d == _safetyCarDriver || d.TryGetComponent<SafetyCar>(out _) ? "safety car"
                     : d.track != _lanesFor ? $"other track ({(d.track != null ? d.track.name : "null")} vs {_lanesFor.name})"
                     : PitRoad.IsDrivingDown(d) ? "on pit road"
                     : d.OnApronRun ? "on the apron"
                     : d.IsHeldStill ? "held still"
                     : d.TrackLength <= 0f || Mathf.Abs(d.TrackLength - _lapLength) > 1f ? $"lap length {d.TrackLength:0.0} vs {_lapLength:0.0}"
                     : "eligible, not yet given";
            why.TryGetValue(r, out int c);
            why[r] = c + 1;
        }
        var sb = new System.Text.StringBuilder($"[OvalLanes] 1 s after the green: {laned} cars have a lane ({following} following it)");
        foreach (var kv in why) sb.Append($"; {kv.Value} without: {kv.Key}");
        Debug.Log(sb.ToString());
    }

    bool Eligible(SplineDriver d)
    {
        if (d == null || !d.isActiveAndEnabled || d.track != _lanesFor || PitRoad.IsDrivingDown(d) || d.IsHeldStill) return false;
        // Down on the apron out of the pits (or in to them): the apron run holds the car's lateral until it merges
        // back up on the back straight, and a lane handed over mid-run stepped the aim 17 m into the infield (Texas,
        // 2026-11-29, once its pit exit line moved onto pit road's straight). Handed one once it is back on the track.
        if (d.OnApronRun) return false;
        if (d.TrackLength <= 0f || Mathf.Abs(d.TrackLength - _lapLength) > 1f) return false;
        if (d == _safetyCarDriver) return false;
        if (_safetyCarDriver == null)
        {
            // TryGetComponent: a failed GetComponent allocates its null-error message in the editor, and this runs
            // for every eligible car every step while no safety car has been found (~0.5 KB each).
            if (d.TryGetComponent<SafetyCar>(out _)) { _safetyCarDriver = d; return false; }
        }
        return true;
    }

    OvalLanes.Lane Choose(SplineDriver self, IReadOnlyList<SplineDriver> drivers)
    {
        // Off the pace lap's start lanes: low takes the Inside lane, high the lane it lined up on - the ideal (the Middle)
        // where that pairs with the Inside lane, else the Outside (SplineDriver.StartHighLane) - and keeps to it with no
        // moves until up to speed.
        if (self.StartLaneSide < 0) return OvalLanes.Lane.Inside;
        if (self.StartLaneSide > 0) return self.StartHighLane;
        float myD = self.CentreDistanceOnTrack, myLat = self.CarLateral;
        float myIn = myLat * _insideSide;   // how far toward the infield
        bool besideInner = false, besideOuter = false;
        OvalLanes.Lane taken = OvalLanes.Lane.None;
        for (int i = 0; i < drivers.Count; i++)
        {
            var o = drivers[i];
            if (o == null || o == self || !o.isActiveAndEnabled || PitRoad.IsDrivingDown(o) || o == _safetyCarDriver) continue;
            float along = Mathf.Abs(Mathf.Repeat(o.CentreDistanceOnTrack - myD + _lapLength * 0.5f, _lapLength) - _lapLength * 0.5f);
            if (along > alongsideMetres || Mathf.Abs(o.CarLateral - myLat) > alongsideLateral) continue;
            if (o.LaneFollowing && (o.ovalLane == OvalLanes.Lane.Inside || o.ovalLane == OvalLanes.Lane.Outside)) taken = o.ovalLane;
            else if (o.CarLateral * _insideSide > myIn) besideInner = true;
            else besideOuter = true;
        }
        if (taken == OvalLanes.Lane.Inside) return OvalLanes.Lane.Outside;
        if (taken == OvalLanes.Lane.Outside) return OvalLanes.Lane.Inside;
        if (besideInner != besideOuter) return besideInner ? OvalLanes.Lane.Outside : OvalLanes.Lane.Inside;
        // Single file (idealWhenSingleFile): the ideal line. A car alongside one on the ideal is split from it on
        // the brain's next step (SplineDriver.StepPairLanes), as any pair drawing level is.
        if (self.idealWhenSingleFile && self.lanePassing) return OvalLanes.Lane.Ideal;

        float inLat = LaneAt(_inside, myD), outLat = LaneAt(_outside, myD);
        return Mathf.Abs(myLat - inLat) <= Mathf.Abs(myLat - outLat) ? OvalLanes.Lane.Inside : OvalLanes.Lane.Outside;
    }

    // Built when the track changes, and again (once a second) while what was built does not fit the lap the cars run.
    // The lanes used to be latched on the first step a car was out, and on the phone (Texas, 0.8.69, 2026-11-28) the
    // lap they were built on was 0 m: no car's lap ever matched it, and not one car in the field was given a lane all
    // race.
    void RefreshLanes(TrackBuilder track, float driverLap)
    {
        if (track == _checked)
        {
            bool fits = _lanesFor != null && Mathf.Abs(driverLap - _lapLength) <= 1f;
            if (fits || _noLanes || Time.unscaledTime < _retryAt) return;
        }
        else
        {
            _checked = track;
            _given.Clear();
            _easing.Clear();
            _safetyCarDriver = null;
        }
        _retryAt = Time.unscaledTime + 1f;
        _lanesFor = null;
        _noLanes = false;
        if (track == null) return;
        var samples = track.SampleCenterline();
        if (!track.TryGetOvalLanes(samples, out _inside, out _outside)) { _noLanes = true; return; }
        int n = samples.Count;
        _sampleDistance = new float[n];
        var tangents = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            _sampleDistance[i] = samples[i].distance;
            tangents[i] = samples[i].tangent;
        }
        _lapLength = _sampleDistance[n - 1];
        if (!(_lapLength > 1f))
        {
            if (!_warnedLap) Debug.LogWarning($"[OvalLanes] {track.name}: centreline lap is {_lapLength:0.0} m (cars run {driverLap:0.0} m) - no lanes yet, trying again");
            _warnedLap = true;
            return;
        }
        _insideSide = OvalLanes.InsideSide(tangents);
        _lanesFor = track;
        if (Mathf.Abs(driverLap - _lapLength) > 1f && !_warnedLap)
        {
            _warnedLap = true;
            Debug.LogWarning($"[OvalLanes] {track.name}: lanes built on a {_lapLength:0.0} m lap, the cars run {driverLap:0.0} m - trying again");
        }
    }

    bool _noLanes, _warnedLap;
    float _retryAt;

    float LaneAt(float[] lane, float distance)
    {
        int n = _sampleDistance.Length;
        distance = Mathf.Repeat(distance, _lapLength);
        int hi = System.Array.BinarySearch(_sampleDistance, distance);
        if (hi >= 0) return lane[hi];
        hi = ~hi;
        if (hi <= 0) return lane[0];
        if (hi >= n) return lane[n - 1];
        int lo = hi - 1;
        float span = _sampleDistance[hi] - _sampleDistance[lo];
        return span > 0f ? Mathf.Lerp(lane[lo], lane[hi], (distance - _sampleDistance[lo]) / span) : lane[lo];
    }
}
