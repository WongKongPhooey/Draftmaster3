using UnityEngine;

// The marks a car's rear tyres leave across grass and gravel. Every car gets one (PlayerVehicleController.grassTrails),
// whoever is driving: the player, the AI on the same dynamic model, or a spline moving the car kinematically behind the
// safety car, which switches the model off - so everything here is read off the transform rather than the model.
//
// The renderers are made the first time a car leaves the road. Most of a field never does, and forty cars' worth of
// trails costs nothing until then. Look and size are the fields under "Tyre Trails" on PlayerVehicleController.
public class TyreTrails : MonoBehaviour
{
    const float MinSpeed = 0.5f;       // m/s; a parked car marks nothing
    const float TeleportMetres = 15f;  // further than this in one step is a tow or a retirement, not driving
    const int KinematicCheckSteps = 5; // a kinematic car's ground is looked up this often: they crawl, and there are forty

    static Material _sharedMaterial;

    PlayerVehicleController _car;
    TrailRenderer _left, _right;
    Vector2 _lastPos;
    bool _emitting;
    bool _kinematicLoose;
    int _step;

    void Start()
    {
        _car = GetComponent<PlayerVehicleController>();
        _lastPos = transform.position;
        _step = Mathf.Abs(GetInstanceID());   // spreads the field's look-ups across the steps
    }

    void FixedUpdate()
    {
        if (_car == null) return;

        Vector2 pos = transform.position;
        float moved = (pos - _lastPos).magnitude;
        _lastPos = pos;

        bool emit = _car.grassTrails && moved < TeleportMetres && moved > MinSpeed * Time.fixedDeltaTime && OnLooseGround();
        if (!emit && !_emitting) return;

        if (_left == null)
        {
            _left = Make("TyreTrailL");
            _right = Make("TyreTrailR");
        }

        float hr = _car.PoseHeadingDeg * Mathf.Deg2Rad;
        Vector2 fwd = new Vector2(Mathf.Cos(hr), Mathf.Sin(hr));
        Vector2 side = new Vector2(fwd.y, -fwd.x) * (_car.trailTrackWidth * 0.5f);
        Vector2 rear = pos - fwd * _car.RearAxleMetres;
        float z = transform.position.z;

        // Stopped where they are on the step that ends a run: following the car first would drag a last mark onto the
        // road, or right across the circuit behind a tow.
        if (!emit)
        {
            SetEmitting(false);
            return;
        }

        _left.transform.position = new Vector3(rear.x + side.x, rear.y + side.y, z);
        _right.transform.position = new Vector3(rear.x - side.x, rear.y - side.y, z);
        bool startsRun = !_emitting;
        if (!_emitting)
        {
            // Wiped, so starting again doesn't draw a streak from wherever the last run ended.
            _left.Clear();
            _right.Clear();
            SetEmitting(true);
        }
        // On the caution replay's tape (ReplayFx): drawn again as the stand-in lays it.
        ReplayFx.Mark(this, _left.transform.position, _right.transform.position, startsRun, _car.trailColor,
                      _car.trailWidth, _car.trailTime, _left.sharedMaterial, _car.trailSortingOrder);
    }

    bool OnLooseGround()
    {
        if (_car.isActiveAndEnabled) return _car.OnLooseSurface;
        if (++_step % KinematicCheckSteps == 0) _kinematicLoose = _car.IsLooseGround(transform.position);
        return _kinematicLoose;
    }

    void SetEmitting(bool on)
    {
        _emitting = on;
        if (_left != null) _left.emitting = on;
        if (_right != null) _right.emitting = on;
    }

    void OnDisable() => SetEmitting(false);

    void OnDestroy()
    {
        if (_left != null) Destroy(_left.gameObject);
        if (_right != null) Destroy(_right.gameObject);
    }

    TrailRenderer Make(string trailName)
    {
        // Not parented to the (scaled) car, so width and position stay in world metres.
        var go = new GameObject($"{trailName} ({name})");
        RuntimeHierarchy.Adopt(go, HierarchyGroup.Particles);
        var tr = go.AddComponent<TrailRenderer>();
        tr.time = _car.trailTime;
        tr.startWidth = _car.trailWidth;
        tr.endWidth = _car.trailWidth;
        tr.numCapVertices = 2;
        // Coarser for the field: a big wreck can put twenty cars on the grass at once.
        tr.minVertexDistance = _car.externalInput ? 0.5f : 0.1f;
        tr.autodestruct = false;
        tr.emitting = false;
        tr.sortingOrder = _car.trailSortingOrder;
        tr.sharedMaterial = _car.trailMaterial != null ? _car.trailMaterial : SharedMaterial();
        Color c = _car.trailColor;
        tr.startColor = c;
        tr.endColor = new Color(c.r, c.g, c.b, 0f);
        return tr;
    }

    static Material SharedMaterial()
    {
        if (_sharedMaterial == null)
            _sharedMaterial = new Material(Shader.Find("Sprites/Default")) { name = "TyreTrails (auto)", hideFlags = HideFlags.DontSave };
        return _sharedMaterial;
    }
}
