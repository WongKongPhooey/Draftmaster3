using System.Collections.Generic;
using Draftmaster.Sim;
using UnityEngine;
using UnityEngine.Rendering;

// Plays a caution's wreck back (WreckReplayRecorder.Clip) for BroadcastController: on a loop, once at full speed and
// once in slow motion, until it is told to stop. Each pass follows the next car of the clip's cast - the car that
// started the wreck, then up to three of the worst hit - and then the first again.
//
// The live race is never touched. Each car in the clip gets a stand-in - a bare copy of its looks (the bodywork mesh
// and material, or the sprite), with no physics and no scripts - moved through the recorded poses and bent into the
// recorded shapes. The real cars carry on under the caution where they are, only not drawn: every renderer on them
// has forceRenderingOff set, which leaves `enabled` to whatever else switches it (duct tape after a pit repair, a
// retired car), and is cleared again when the replay stops.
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
            int pass = ReplayLoop.Pass(_elapsed, _clip.Length, slowSpeed, holdSeconds);
            int i = _clip.cast[pass % _clip.cast.Count];
            return i >= 0 && i < _clip.cars.Count ? i : _clip.focus;
        }
    }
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
