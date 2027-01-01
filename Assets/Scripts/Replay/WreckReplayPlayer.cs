using System.Collections.Generic;
using Draftmaster.Sim;
using UnityEngine;
using UnityEngine.Rendering;

// Plays a caution's wreck, or a team-mate's retirement, back (WreckReplayRecorder.Clip, RetireClip) for BroadcastController: on a loop, once at full speed and
// once in slow motion, until it is told to stop. Each pass follows the next car of the clip's cast - the car that
// started the wreck, then up to three of the worst hit - and then the first again.
//
// The live race is never touched. Each car in the clip gets a stand-in - a bare copy of its looks (the bodywork mesh
// and material, or the sprite), with no physics and no scripts - moved through the recorded poses and bent into the
// recorded shapes. The real cars carry on under the caution where they are, only not drawn: every renderer on them
// has forceRenderingOff set, which leaves `enabled` to whatever else switches it (duct tape after a pit repair, a
// retired car), and is cleared again when the replay stops.
//
// The effects come back too (ReplayFxClip): each particle the cars threw out - smoke, sparks, debris - is emitted
// again into a copy of the system it came from at the moment in the clip it first did, the copies running at the
// replay's speed (slowed with the slow pass, still while paused), and the tyre marks across the grass are drawn up to
// the playhead, fading as they did. The live systems are hidden like the live cars while the replay is up.
//
// Runs on unscaled time, so a caution being fast-forwarded (FormationSkip) still replays at the speed it happened;
// it holds still while the race is paused.
public class WreckReplayPlayer : MonoBehaviour
{
    [Tooltip("Speed of the slow-motion pass.")]
    [Range(0.1f, 1f)] public float slowSpeed = 0.4f;
    [Tooltip("Seconds held on the last frame of each pass.")]
    public float holdSeconds = 1.2f;
    [Tooltip("Seconds the CONTACT tag shows after each hit in the clip.")]
    public float hitFlashSeconds = 0.8f;

    public static WreckReplayPlayer Instance { get; private set; }

    public bool Playing => _clip != null;
    public WreckReplayClip Clip => _clip;
    // The live car this pass follows (for the caption), and whether this pass is the slow one.
    public Transform FocusSource
    {
        get
        {
            int i = FocusIndex;
            return i >= 0 ? _clip.cars[i].source : null;
        }
    }

    // Index into the clip's cars of the one this pass follows: the cast in turn, one a pass, round and round.
    int FocusIndex
    {
        get
        {
            if (_clip == null) return -1;
            if (_clip.cast.Count == 0) return _clip.focus;
            int i = _clip.cast[Pass % _clip.cast.Count];
            return i >= 0 && i < _clip.cars.Count ? i : _clip.focus;
        }
    }
    // How many passes have started before this one (ReplayLoop.Pass).
    public int Pass => _clip != null ? ReplayLoop.Pass(_elapsed, _clip.Length, slowSpeed, holdSeconds) : 0;
    public bool SlowMotion { get; private set; }
    // A hit in the clip has just happened on screen.
    public bool HitOnScreen { get; private set; }

    class Puppet
    {
        public WreckReplayClip.Car car;
        public GameObject go;
        public Mesh mesh;
        public Vector3[] shape;   // the vertices last put on the mesh
    }

    WreckReplayClip _clip;
    readonly List<Puppet> _puppets = new();
    GameObject _root;
    CameraFollow _camera;
    Transform _cameraWas;
    float _smoothingWas;
    float _elapsed;
    float _nextHide;
    readonly HashSet<Renderer> _hidden = new();
    readonly List<Renderer> _scratch = new();

    // Effects: a copy of each live system in the clip (null where the live one has gone), the next particle to emit, the
    // playhead they have been played to, the speed the copies run at, and two lines per run of tyre marks.
    readonly List<ParticleSystem> _fxCopies = new();
    int _fxNext;
    float _fxPlayhead = float.NegativeInfinity;
    float _fxSpeed = -1f;
    readonly List<LineRenderer> _markLines = new();

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(this); return; }
        Instance = this;
    }

    void OnDisable() => Stop();
    void OnDestroy() { if (Instance == this) Instance = null; }

    // Start the loop from the top, the camera on the car that started the wreck. False when there is nothing to show.
    public bool Play(WreckReplayClip clip, CameraFollow camera)
    {
        Stop();
        if (clip == null || clip.cars.Count == 0 || clip.Length <= 0f) return false;
        _clip = clip;
        _elapsed = 0f;
        _root = new GameObject("WreckReplay");
        foreach (var car in clip.cars)
        {
            var p = MakePuppet(car, _root.transform);
            if (p != null) _puppets.Add(p);
        }
        if (_puppets.Count == 0) { Stop(); return false; }

        HideLiveCars();
        MakeFx();
        Pose(clip.start);

        _camera = camera;
        if (_camera != null)
        {
            _cameraWas = _camera.target;
            _smoothingWas = _camera.smoothing;
            _camera.smoothing = 0f;   // the loop cuts back to the start; smoothing would whip the camera across the track
            _camera.target = FocusPuppet();
        }
        return true;
    }

    // Back to the live race: stand-ins gone, real cars drawn again. The camera is left on its old target; the caller
    // (BroadcastController) points it where it wants next.
    public void Stop()
    {
        if (_camera != null)
        {
            _camera.smoothing = _smoothingWas;
            // Never left following a stand-in that is about to go.
            if (_camera.target != null && IsPuppet(_camera.target)) _camera.target = _cameraWas;
        }
        _camera = null;
        _cameraWas = null;

        foreach (var r in _hidden) if (r != null) r.forceRenderingOff = false;
        _hidden.Clear();
        _fxCopies.Clear();
        _markLines.Clear();
        _fxNext = 0;
        _fxPlayhead = float.NegativeInfinity;
        _fxSpeed = -1f;
        foreach (var p in _puppets) if (p.mesh != null) Destroy(p.mesh);
        _puppets.Clear();
        if (_root != null) Destroy(_root);
        _root = null;
        _clip = null;
        SlowMotion = false;
        HitOnScreen = false;
    }

    void Update()
    {
        if (_clip == null) return;
        bool paused = RacePauseMenu.IsPaused || Time.timeScale <= 0f;
        if (!paused) _elapsed += Time.unscaledDeltaTime;

        float playhead = ReplayLoop.Playhead(_elapsed, _clip.Length, slowSpeed, holdSeconds, out bool slow);
        SlowMotion = slow;
        float t = _clip.start + playhead;
        Pose(t);
        StepFx(t, paused ? 0f : slow ? slowSpeed : 1f);

        HitOnScreen = false;
        foreach (float h in _clip.hitTimes)
            if (t >= h && t - h <= hitFlashSeconds * (slow ? slowSpeed : 1f)) { HitOnScreen = true; break; }

        // Something new on a live car (a stand-in's real car got duct tape at its pit stop): hide that too.
        if (Time.unscaledTime >= _nextHide) HideLiveCars();

        if (_camera != null)
        {
            var focus = FocusPuppet();
            if (focus != null && _camera.target != focus) _camera.target = focus;
        }
    }

    void Pose(float t)
    {
        foreach (var p in _puppets)
        {
            if (p.go == null) continue;
            var pose = ReplayMotion.Sample(p.car.poses, t);
            if (p.go.activeSelf != pose.visible) p.go.SetActive(pose.visible);
            if (!pose.visible) continue;
            p.go.transform.SetPositionAndRotation(new Vector3(pose.x, pose.y, p.car.z), Quaternion.Euler(0f, 0f, pose.angle));

            if (p.mesh == null || p.car.shapes == null || p.car.shapes.Count == 0) continue;
            var shape = p.car.shapes.At(t);
            if (shape == null || shape == p.shape || shape.Length != p.mesh.vertexCount) continue;
            p.mesh.vertices = shape;
            p.mesh.RecalculateBounds();
            p.shape = shape;
        }
    }

    Transform FocusPuppet()
    {
        if (_clip == null) return null;
        int focus = FocusIndex;
        if (focus >= 0)
            foreach (var p in _puppets)
                if (p.car == _clip.cars[focus] && p.go != null) return p.go.transform;
        return _puppets.Count > 0 && _puppets[0].go != null ? _puppets[0].go.transform : null;
    }

    bool IsPuppet(Transform t)
    {
        foreach (var p in _puppets) if (p.go != null && p.go.transform == t) return true;
        return false;
    }

    void HideLiveCars()
    {
        _nextHide = Time.unscaledTime + 0.5f;
        var recorder = WreckReplayRecorder.Instance;
        if (recorder != null)
            foreach (var tf in recorder.Cars) Hide(tf);
        foreach (var car in _clip.cars) if (car.source != null) Hide(car.source);
    }

    void Hide(Transform car)
    {
        car.GetComponentsInChildren(true, _scratch);
        foreach (var r in _scratch)
        {
            if (r == null || r.forceRenderingOff) continue;
            r.forceRenderingOff = true;
            _hidden.Add(r);
        }
        _scratch.Clear();
    }

    // ---- Effects ----

    void MakeFx()
    {
        var fx = _clip.fx;
        if (fx == null) return;
        foreach (var src in fx.systems)
        {
            ParticleSystem copy = null;
            if (src != null)
            {
                var go = Instantiate(src.gameObject, _root.transform);
                go.name = "Replay " + src.name;
                copy = go.GetComponent<ParticleSystem>();
                copy.Clear(true);
                var emission = copy.emission;
                emission.enabled = false;   // only what was emitted by hand, again
                var main = copy.main;
                main.useUnscaledTime = true;
                copy.Play(true);
                var r = src.GetComponent<ParticleSystemRenderer>();
                if (r != null && !r.forceRenderingOff)
                {
                    r.forceRenderingOff = true;
                    _hidden.Add(r);
                }
            }
            _fxCopies.Add(copy);
        }
        foreach (var run in fx.marks)
        {
            _markLines.Add(MarkLine(run));
            _markLines.Add(MarkLine(run));
        }
    }

    LineRenderer MarkLine(ReplayFxClip.MarkRun run)
    {
        var go = new GameObject("Replay tyre mark");
        go.transform.SetParent(_root.transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.sharedMaterial = run.material;
        lr.sortingOrder = run.sortingOrder;
        lr.startWidth = lr.endWidth = run.width;
        lr.numCapVertices = 2;
        lr.shadowCastingMode = ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.positionCount = 0;
        return lr;
    }

    // Play the effects to clip time `t`, the copies running at `speed` (0 paused).
    void StepFx(float t, float speed)
    {
        var fx = _clip.fx;
        if (fx == null) return;
        if (!Mathf.Approximately(speed, _fxSpeed))
        {
            _fxSpeed = speed;
            foreach (var c in _fxCopies)
            {
                if (c == null) continue;
                var main = c.main;
                main.simulationSpeed = speed;
            }
        }
        // Back to the top of the clip: the smoke of the last pass goes with it.
        if (t < _fxPlayhead - 1e-4f)
        {
            foreach (var c in _fxCopies) if (c != null) c.Clear(true);
            _fxNext = 0;
        }
        _fxPlayhead = t;
        var parts = fx.particles;
        while (_fxNext < parts.Count && parts[_fxNext].time <= t)
        {
            var e = parts[_fxNext++];
            var copy = e.system >= 0 && e.system < _fxCopies.Count ? _fxCopies[e.system] : null;
            if (copy != null) copy.Emit(e.p, e.count);
        }

        for (int i = 0; i < fx.marks.Count; i++)
        {
            var run = fx.marks[i];
            DrawMark(_markLines[i * 2], run, run.left, t);
            DrawMark(_markLines[i * 2 + 1], run, run.right, t);
        }
    }

    // The marks laid by `t` and not yet faded, oldest first, fading toward the old end as a TrailRenderer does.
    static void DrawMark(LineRenderer lr, ReplayFxClip.MarkRun run, List<Vector3> points, float t)
    {
        if (lr == null) return;
        int first = 0, last = -1;
        float life = Mathf.Max(0.01f, run.life);
        for (int k = 0; k < run.times.Count; k++)
        {
            float time = run.times[k];
            if (time > t) break;
            if (time < t - life) first = k + 1;
            last = k;
        }
        int n = last - first + 1;
        if (n < 2) { if (lr.positionCount != 0) lr.positionCount = 0; return; }
        lr.positionCount = n;
        for (int k = 0; k < n; k++) lr.SetPosition(k, points[first + k]);
        Color c = run.color;
        float tail = 1f - Mathf.Clamp01((t - run.times[first]) / life);
        float head = 1f - Mathf.Clamp01((t - run.times[last]) / life);
        lr.startColor = new Color(c.r, c.g, c.b, c.a * tail);
        lr.endColor = new Color(c.r, c.g, c.b, c.a * head);
    }

    // ---- Stand-ins ----

    // What draws the car's body: the bodywork mesh VehicleDamage builds, else its sprite.
    public static Renderer MainRenderer(Transform car)
    {
        if (car == null) return null;
        var mr = car.GetComponent<MeshRenderer>();
        if (mr != null && car.GetComponent<MeshFilter>() != null) return mr;
        var sr = car.GetComponent<SpriteRenderer>();
        if (sr != null) return sr;
        return car.GetComponentInChildren<SpriteRenderer>(true);
    }

    static Puppet MakePuppet(WreckReplayClip.Car car, Transform parent)
    {
        var src = car.source;
        if (src == null) return null;
        var go = new GameObject("Replay " + src.name) { layer = src.gameObject.layer };
        go.transform.SetParent(parent, false);
        go.transform.localScale = src.lossyScale;
        var p = new Puppet { car = car, go = go };

        var main = MainRenderer(src);
        if (main is MeshRenderer mr)
        {
            var mf = src.GetComponent<MeshFilter>();
            if (mf.sharedMesh == null) { Destroy(go); return null; }
            p.mesh = Instantiate(mf.sharedMesh);
            p.mesh.name = "ReplayBodywork";
            p.mesh.MarkDynamic();
            go.AddComponent<MeshFilter>().sharedMesh = p.mesh;
            CopyLooks(mr, go.AddComponent<MeshRenderer>());
        }
        else if (main is SpriteRenderer sr)
        {
            // A sprite on a child keeps its place on the car.
            var host = go;
            if (sr.transform != src)
            {
                host = new GameObject("Sprite") { layer = sr.gameObject.layer };
                host.transform.SetParent(go.transform, false);
                // The stand-in has the car's world scale and no parent scale of its own, so the car's local space is its own.
                host.transform.localPosition = src.InverseTransformPoint(sr.transform.position);
                host.transform.localRotation = Quaternion.Inverse(src.rotation) * sr.transform.rotation;
                var ls = sr.transform.lossyScale;
                var ps = src.lossyScale;
                host.transform.localScale = new Vector3(Safe(ls.x, ps.x), Safe(ls.y, ps.y), Safe(ls.z, ps.z));
            }
            var copy = host.AddComponent<SpriteRenderer>();
            copy.sprite = sr.sprite;
            copy.color = sr.color;
            copy.flipX = sr.flipX;
            copy.flipY = sr.flipY;
            copy.drawMode = sr.drawMode;
            if (sr.drawMode != SpriteDrawMode.Simple) copy.size = sr.size;
            CopyLooks(sr, copy);
        }
        else
        {
            Destroy(go);
            return null;
        }
        return p;
    }

    static float Safe(float a, float b) => Mathf.Abs(b) > 1e-6f ? a / b : 1f;

    static void CopyLooks(Renderer from, Renderer to)
    {
        to.sharedMaterials = from.sharedMaterials;
        to.sortingLayerID = from.sortingLayerID;
        to.sortingOrder = from.sortingOrder;
        to.shadowCastingMode = ShadowCastingMode.Off;
        to.receiveShadows = false;
        if (from.HasPropertyBlock())
        {
            var block = new MaterialPropertyBlock();
            from.GetPropertyBlock(block);
            to.SetPropertyBlock(block);
        }
    }
}
