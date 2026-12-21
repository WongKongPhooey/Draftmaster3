using System.Collections.Generic;
using Draftmaster.Sim;
using UnityEngine;

// Records the race so the wreck that brings a caution out can be shown again (WreckReplayPlayer, on TV through
// BroadcastController).
//
// Every car in the running order, and the safety car, is sampled `sampleHz` times a second onto a rolling tape
// `tapeSeconds` long: position, heading, and whether it is drawn. The bodywork is kept too - a copy of the dented
// mesh each time VehicleDamage says it changed (at most once a sample), since a replay of a crash with the cars
// already bent before they touch would give the game away. Contacts at `hitMps` or harder are marked on the tape.
//
// When the caution flies (RaceStart.Phase.Caution) the recorder waits out the aftermath, then cuts the clip: from a
// moment before the first hit of the wreck that brought it out to a few seconds after the flag
// (Draftmaster.Sim.ReplayWindow), following the car that started it. The clip is there until the race goes green.
// It also names who the passes follow (Draftmaster.Sim.ReplayCast): the car that started it, then up to three more of
// the cars in it, by the damage they took over the clip and their hardest hit.
//
// The effects go on a tape of their own (ReplayFxTape): every particle the car effects emit and the tyre marks on the
// grass, cut with the clip so the replay shows the smoke and sparks again.
//
// A sample is what was drawn, not what the physics holds, so it is taken in LateUpdate. Nothing here touches a car:
// it only reads transforms, and costs about half a megabyte for a full field.
[DefaultExecutionOrder(200)]
public class WreckReplayRecorder : MonoBehaviour
{
    [Tooltip("Seconds of race kept on the tape.")]
    public float tapeSeconds = 30f;
    [Tooltip("Samples a second for each car.")]
    public float sampleHz = 30f;
    [Tooltip("A contact (wall or car) at this closing speed (m/s) or more is part of a wreck. BroadcastController cuts to a hit at 8.")]
    public float hitMps = 8f;
    [Tooltip("Seconds shown before the first hit of the wreck.")]
    public float leadInSeconds = 3f;
    [Tooltip("Seconds after the flag the clip runs on for, and so how long after the flag it is ready.")]
    public float aftermathSeconds = 5f;
    [Tooltip("Longest clip (s); a longer wreck keeps its end.")]
    public float maxClipSeconds = 20f;
    [Tooltip("Cars the replay moves on to after the one that started the wreck, one a pass, worst hit first.")]
    public int castOthers = 3;

    public static WreckReplayRecorder Instance { get; private set; }

    // The wreck that brought the current caution out, ready to play. Null under green, and for the first
    // aftermathSeconds of a caution while it is still being recorded.
    public WreckReplayClip Clip { get; private set; }

    // Every car on the tape - what a replay hides while its stand-ins are on screen.
    public IEnumerable<Transform> Cars
    {
        get { foreach (var c in _cars) if (c.tf != null) yield return c.tf; }
    }

    class Car
    {
        public Transform tf;
        public Renderer main;
        public VehicleDamage body;
        public ReplayTape tape;
        public ReplayKeys<Vector3[]> shapes;
        public ReplayKeys<float> damage;   // VehicleDamage.DamageLevel, a key each time the bodywork changed
        public bool shapeDirty;
        public System.Action onBodyChanged;
        public float z;
    }

    readonly List<Car> _cars = new();
    readonly Dictionary<Transform, int> _index = new();
    readonly List<ReplayHit> _hits = new();
    readonly ReplayFxTape _fx = new();
    float _nextSample, _nextScan;
    float _flagAt = -1f, _cutAt = -1f;
    SafetyCar _safetyCar;

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(this); return; }
        Instance = this;
    }

    void OnEnable()
    {
        VehicleCollision.AnyBarrierHit += OnBarrierHit;
        VehicleCollision.AnyCarHit += OnCarHit;
        RaceStart.PhaseChanged += OnPhaseChanged;
        ReplayFx.Sink = _fx;
    }

    void OnDisable()
    {
        VehicleCollision.AnyBarrierHit -= OnBarrierHit;
        VehicleCollision.AnyCarHit -= OnCarHit;
        RaceStart.PhaseChanged -= OnPhaseChanged;
        if (ReplayFx.Sink == _fx) ReplayFx.Sink = null;
        _fx.Recording = false;
        foreach (var c in _cars)
            if (c.body != null && c.onBodyChanged != null) c.body.BodyChanged -= c.onBodyChanged;
    }

    void OnDestroy() { if (Instance == this) Instance = null; }

    void OnPhaseChanged(RaceStart.Phase phase)
    {
        Clip = null;
        _cutAt = -1f;
        if (phase != RaceStart.Phase.Caution) return;
        _flagAt = Time.time;
        _cutAt = _flagAt + aftermathSeconds;
    }

    void OnBarrierHit(Transform car, float closingMps) => MarkHit(car, closingMps);
    void OnCarHit(Transform car, Transform other, float closingMps) => MarkHit(car, closingMps);

    void MarkHit(Transform car, float closingMps)
    {
        if (closingMps < hitMps || car == null || !RaceStart.IsRunning) return;
        if (!_index.TryGetValue(car, out int i)) return;
        _hits.Add(new ReplayHit(Time.time, i, closingMps));
    }

    void LateUpdate()
    {
        _fx.Recording = RaceStart.IsRunning;
        if (!RaceStart.IsRunning) return;
        float now = Time.time;
        if (now >= _nextScan) { _nextScan = now + 2f; Scan(); }

        if (now >= _nextSample)
        {
            _nextSample = now + 1f / Mathf.Max(1f, sampleHz);
            Sample(now);
        }

        if (_cutAt >= 0f && now >= _cutAt)
        {
            _cutAt = -1f;
            Clip = Cut(_flagAt);
        }
    }

    // Pick up cars that have joined (the field is spawned after this starts; the safety car comes and goes).
    void Scan()
    {
        var rt = RacePositionTracker.Instance;
        if (rt != null)
        {
            var order = rt.Order;
            for (int i = 0; i < order.Count; i++)
                if (order[i] != null && order[i].tf != null) Track(order[i].tf);
        }
        if (_safetyCar == null) _safetyCar = FindFirstObjectByType<SafetyCar>();
        if (_safetyCar != null) Track(_safetyCar.transform);
    }

    void Track(Transform tf)
    {
        if (_index.ContainsKey(tf)) return;
        var c = new Car
        {
            tf = tf,
            body = tf.GetComponent<VehicleDamage>(),
            tape = new ReplayTape(Mathf.CeilToInt(tapeSeconds * Mathf.Max(1f, sampleHz)) + 2),
            shapes = new ReplayKeys<Vector3[]>(),
            damage = new ReplayKeys<float>(),
            z = tf.position.z,
        };
        c.main = WreckReplayPlayer.MainRenderer(tf);
        if (c.body != null)
        {
            c.onBodyChanged = () => c.shapeDirty = true;
            c.body.BodyChanged += c.onBodyChanged;
            c.shapeDirty = true;   // the shape it has now is the first key
            c.damage.Add(Time.time, c.body.DamageLevel);
        }
        _index[tf] = _cars.Count;
        _cars.Add(c);
    }

    void Sample(float now)
    {
        float keepFrom = now - tapeSeconds;
        for (int i = 0; i < _cars.Count; i++)
        {
            var c = _cars[i];
            if (c.tf == null) continue;
            // While a replay is on screen the real cars are not drawn, but WreckReplayPlayer hides them with
            // forceRenderingOff and leaves `enabled` alone, so this still reads whether the car itself is meant to show.
            bool drawn = c.main == null || c.main.enabled;
            bool visible = c.tf.gameObject.activeInHierarchy && drawn;
            var p = c.tf.position;
            c.tape.Add(new ReplayPose(now, p.x, p.y, c.tf.eulerAngles.z, visible));

            if (c.shapeDirty && c.body != null && c.body.CurrentVertices != null)
            {
                c.shapes.Add(now, (Vector3[])c.body.CurrentVertices.Clone());
                c.damage.Add(now, c.body.DamageLevel);
                c.shapeDirty = false;
            }
            c.shapes.PruneBefore(keepFrom);
            c.damage.PruneBefore(keepFrom);
        }
        _fx.PruneBefore(keepFrom);
        int drop = 0;
        while (drop < _hits.Count && _hits[drop].time < keepFrom) drop++;
        if (drop > 0) _hits.RemoveRange(0, drop);
    }

    WreckReplayClip Cut(float flagTime)
    {
        float tapeStart = float.PositiveInfinity, tapeEnd = float.NegativeInfinity;
        foreach (var c in _cars)
        {
            if (c.tape.Count == 0) continue;
            tapeStart = Mathf.Min(tapeStart, c.tape.OldestTime);
            tapeEnd = Mathf.Max(tapeEnd, c.tape.NewestTime);
        }
        if (float.IsInfinity(tapeStart)) return null;

        var s = ReplayWindow.Settings.Default;
        s.leadInSeconds = leadInSeconds;
        s.aftermathSeconds = aftermathSeconds;
        s.maxSeconds = maxClipSeconds;
        if (!ReplayWindow.Choose(flagTime, _hits, tapeStart, tapeEnd, s, out float start, out float end, out int focus))
        {
            Debug.Log("[WreckReplay] caution, but too little on the tape to show");
            return null;
        }

        var clip = new WreckReplayClip { start = start, end = end };
        Transform focusTf = focus >= 0 && focus < _cars.Count ? _cars[focus].tf : null;
        if (focusTf == null) focusTf = StoppedCar();

        foreach (var c in _cars)
        {
            if (c.tf == null) continue;
            var poses = c.tape.Slice(start, end);
            bool seen = false;
            foreach (var p in poses) if (p.visible) { seen = true; break; }
            if (!seen) continue;
            var car = new WreckReplayClip.Car { source = c.tf, poses = poses, shapes = c.shapes.Slice(start, end), z = c.z };
            if (c.tf == focusTf) clip.focus = clip.cars.Count;
            clip.cars.Add(car);
        }
        foreach (var h in _hits)
            if (h.time >= start && h.time <= end) clip.hitTimes.Add(h.time);
        if (clip.cars.Count == 0) return null;
        if (clip.focus < 0) clip.focus = 0;
        CastFor(clip, start, end);
        clip.fx = _fx.Cut(start, end);

        var names = new System.Text.StringBuilder();
        foreach (int i in clip.cast) names.Append(names.Length > 0 ? ", " : "").Append(clip.cars[i].source.name);
        Debug.Log($"[WreckReplay] clip cut: {clip.Length:0.0} s, {clip.cars.Count} cars, following " +
                  $"{names}, {clip.hitTimes.Count} hits, {clip.fx.particles.Count} particles, {clip.fx.marks.Count} tyre-mark runs");
        return clip;
    }

    // Who the passes follow: the car that started it (clip.focus), then the worst hit of the rest - the damage each took
    // over the clip and its hardest hit in it (ReplayCast). The safety car is never one of them.
    void CastFor(WreckReplayClip clip, float start, float end)
    {
        var involved = new List<ReplayCast.Involved>();
        for (int k = 0; k < clip.cars.Count; k++)
        {
            var src = clip.cars[k].source;
            if (src == null || !_index.TryGetValue(src, out int ci)) continue;
            if (_safetyCar != null && src == _safetyCar.transform) continue;
            var c = _cars[ci];
            float hardest = 0f;
            foreach (var h in _hits)
                if (h.car == ci && h.time >= start && h.time <= end && h.closingMps > hardest) hardest = h.closingMps;
            float took = c.damage != null && c.damage.Count > 0 ? Mathf.Max(0f, c.damage.At(end) - c.damage.At(start)) : 0f;
            involved.Add(new ReplayCast.Involved(k, took, hardest));
        }
        clip.cast.Clear();
        clip.cast.AddRange(ReplayCast.Order(clip.focus, involved, castOthers));
        if (clip.cast.Count == 0) clip.cast.Add(clip.focus);
    }

    // A caution with no hits on the tape (a car spun and stopped): the car that is stopped.
    static Transform StoppedCar()
    {
        var watch = CautionWatch.Instance;
        if (watch == null) return null;
        if (watch.Incidents.Count > 0) return watch.Incidents[0].car;
        if (watch.Wrecks.Count > 0) return watch.Wrecks[0].car;
        return null;
    }
}

// The stretch of tape a caution replay plays: every car that was on screen in it, from `start` to `end` (Time.time).
public class WreckReplayClip
{
    public class Car
    {
        public Transform source;              // the live car (its looks are copied; it is never moved)
        public ReplayPose[] poses;
        public ReplayKeys<Vector3[]> shapes;  // bodywork vertices; empty for a car with no VehicleDamage
        public float z;
    }

    public float start, end;
    public readonly List<Car> cars = new();
    public int focus = -1;                    // index into cars: the car that started it
    public readonly List<int> cast = new();   // indices into cars: who each pass follows in turn, focus first
    public readonly List<float> hitTimes = new();
    public ReplayFxClip fx = new();           // the smoke, sparks, debris and tyre marks in it

    public float Length => end - start;
}
