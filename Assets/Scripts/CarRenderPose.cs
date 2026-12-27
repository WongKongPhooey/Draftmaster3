using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

// Draws the cars between physics steps.
//
// A car moves only in FixedUpdate, 50 times a second, and the screen is drawn at 60: one frame in six showed every car
// (and the camera that follows one) exactly where it was in the frame before, then the next jumped the full step - 1.8 m
// at 200 mph. On the swing camera the view kept turning through those frames while the road under it stood still, which
// is what read as a stutter through the turns on a phone held upright (Josh, 2026-12-27).
//
// So each frame, before the camera is placed, every car near the shot is put where it was that far between its last two
// steps, and put back before anything next looks at it: scripts running in FixedUpdate and Update never see the drawn
// pose, only LateUpdate and the renderer do. A car something else has moved in the meantime (a tow, a re-seed) is left
// where that put it. The cost is a picture up to one step (20 ms) behind the physics.
//
// Self-installing. Off in a network session: a remote car is moved by its NetworkTransform, which does its own smoothing.
[DefaultExecutionOrder(-32000)]   // before every other script, in all three loops
public class CarRenderPose : MonoBehaviour
{
    // Turned off, cars are drawn where the last step left them (to compare the two).
    public static bool On = true;

    // Further than this in one step (m) is a placement, not motion: drawn where it is.
    const float JumpM = 6f;

    sealed class Car
    {
        public Transform tf;
        public Vector3 prevPos, truePos, shownPos;     // local to the car's parent, so what is written reads back exactly
        public Quaternion prevRot, trueRot, shownRot;
        public bool known, shown;
        public int seen;
    }

    static CarRenderPose _instance;
    readonly Dictionary<SplineDriver, Car> _byDriver = new();
    readonly Dictionary<PlayerVehicleController, Car> _byModel = new();
    readonly List<Car> _cars = new();
    int _pass;
    bool _anyShown;
    Camera _camera;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (_instance != null) return;
        var go = new GameObject("CarRenderPose");
        DontDestroyOnLoad(go);
        _instance = go.AddComponent<CarRenderPose>();
    }

    void OnDisable() => PutBack();
    void OnDestroy() { if (_instance == this) _instance = null; }

    static bool Networked => NetworkManager.Singleton != null && NetworkManager.Singleton.IsListening;

    void FixedUpdate()
    {
        PutBack();
        if (!On || Networked) { _cars.Clear(); return; }
        Gather();
        for (int i = 0; i < _cars.Count; i++)
        {
            var c = _cars[i];
            c.tf.GetLocalPositionAndRotation(out c.prevPos, out c.prevRot);   // where this step starts from
            c.known = true;
        }
    }

    void Update() => PutBack();

    void LateUpdate()
    {
        if (!On || _cars.Count == 0) return;
        float step = Time.fixedDeltaTime;
        float along = step > 0f ? Mathf.Clamp01((Time.time - Time.fixedTime) / step) : 1f;
        if (!Shot(out Vector2 centre, out float reach)) return;
        float reach2 = reach * reach;
        for (int i = 0; i < _cars.Count; i++)
        {
            var c = _cars[i];
            if (!c.known || c.tf == null) continue;
            if (((Vector2)c.tf.position - centre).sqrMagnitude > reach2) continue;
            c.tf.GetLocalPositionAndRotation(out c.truePos, out c.trueRot);
            float moved2 = (c.truePos - c.prevPos).sqrMagnitude;
            if (moved2 > JumpM * JumpM || (moved2 < 1e-8f && c.trueRot == c.prevRot)) continue;
            c.tf.SetLocalPositionAndRotation(Vector3.Lerp(c.prevPos, c.truePos, along), Quaternion.Lerp(c.prevRot, c.trueRot, along));
            c.tf.GetLocalPositionAndRotation(out c.shownPos, out c.shownRot);
            c.shown = true;
            _anyShown = true;
        }
    }

    // Every car drawn off its true place back onto it, unless something has moved it since.
    void PutBack()
    {
        if (!_anyShown) return;
        _anyShown = false;
        for (int i = 0; i < _cars.Count; i++)
        {
            var c = _cars[i];
            if (!c.shown) continue;
            c.shown = false;
            if (c.tf == null) continue;
            c.tf.GetLocalPositionAndRotation(out var pos, out var rot);
            bool posOurs = pos.Equals(c.shownPos), rotOurs = rot.Equals(c.shownRot);
            if (posOurs || rotOurs) c.tf.SetLocalPositionAndRotation(posOurs ? c.truePos : pos, rotOurs ? c.trueRot : rot);
        }
    }

    // The field, the safety car and whoever has a car of their own; each once, by its own transform.
    void Gather()
    {
        _pass++;
        _cars.Clear();
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null) continue;
            if (!_byDriver.TryGetValue(d, out var c)) _byDriver[d] = c = new Car { tf = d.transform };
            Take(c);
        }
        var humans = RaceObstacles.All;   // a car somebody is driving: its SplineDriver is off, so not in the list above
        for (int i = 0; i < humans.Count; i++)
        {
            var p = humans[i];
            if (p == null) continue;
            if (!_byModel.TryGetValue(p, out var c))
            {
                // The car may have been in the field a moment ago: the same record, not a second one.
                var brain = p.GetComponent<SplineDriver>();
                if (brain == null || !_byDriver.TryGetValue(brain, out c)) c = new Car { tf = p.transform };
                _byModel[p] = c;
            }
            Take(c);
        }
        if (_byDriver.Count > drivers.Count + 200) { _byDriver.Clear(); _byModel.Clear(); }   // races' worth of dead cars
    }

    void Take(Car c)
    {
        if (c.seen == _pass || c.tf == null) return;
        c.seen = _pass;
        _cars.Add(c);
    }

    // What the camera can see, with a margin: a circle round it. The size it is drawn at can be wider than the size it is
    // set to (an upright phone, the swing on a desktop - both open it out only while it renders), by its aspect at most.
    bool Shot(out Vector2 centre, out float reach)
    {
        centre = default;
        reach = 0f;
        if (_camera == null || !_camera.isActiveAndEnabled) _camera = Camera.main;
        if (_camera == null) return false;
        centre = _camera.transform.position;
        float aspect = Mathf.Max(0.1f, _camera.aspect);
        reach = _camera.orthographic ? _camera.orthographicSize * Mathf.Max(aspect * aspect, 1f / aspect, 2f) * 1.2f + 15f : 200f;
        return true;
    }
}
