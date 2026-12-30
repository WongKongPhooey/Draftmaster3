using System.Collections.Generic;
using Draftmaster.Sim;
using UnityEngine;
using UnityEngine.SceneManagement;

// Where a car that is out of the race is parked (AIRetirement): on the infield grass, behind a solid stretch of the
// infield wall, and not on top of anything.
//
// A spot has to pass every one of these, or it is not used:
//   - straight over the infield wall from the road, never where the wall has an opening (pit road, a service road);
//   - wholly inside the lap, clear of every part of the road and of pit road;
//   - with wall between the car and all the road round it, so not just past the end of a wall piece, in the opening;
//   - on grass: no paving, gravel or run-off under it, and off the edge of nothing;
//   - outside the paddock and its motorhome and garage lots;
//   - touching nothing solid, and nothing DRAWN. Most of the scenery (fans' motorhomes, spectators, bushes, paved
//     lots) has no collider, so asking the physics world alone parked cars on the roofs of RVs.
// Spots are tried beside where the car stopped first, then further and further round the lap either way. When none
// passes there is no spot: the caller does something else with the car rather than settle for a bad one.
public static class InfieldParking
{
    public struct Rules
    {
        public float wallSearchMetres;     // how far in from the road's edge to look for the infield wall
        public float behindWallMetres;     // wall to the near side of the car
        public float roadClearanceMetres;  // car to the edge of any part of the road
        public float pitClearanceMetres;   // car to the edge of pit road, its box strip included
        public float sceneryClearanceMetres;
        public float spacingMetres;        // between two parked cars
        public float alongStepMetres;
    }

    // Depths tried behind the wall at each place along it.
    const int DepthSteps = 6;
    const float DepthStepMetres = 5f;
    // Road within this far of a spot has to be on the other side of a wall from it, checked every few metres.
    const float ShieldMetres = 80f;
    const float ShieldStepMetres = 6f;
    // What is drawn where is re-read when older than this. Reading it is most of the cost of a search, and what stands
    // on the open infield does not move: people and vehicles that do keep to the paddock, which is ruled out whole.
    const float SceneryStaleSeconds = 60f;

    struct Drawn
    {
        public Renderer renderer;
        public Vector2 min, max;
    }

    static TrackBuilder _track;
    static List<TrackBuilder.Sample> _samples;
    static List<Vector2> _centres, _pitCentres;
    static List<float> _halfWidths, _pitHalfWidths;

    static readonly List<Drawn> _drawn = new();
    static readonly Dictionary<Renderer, Vector2[]> _triangles = new();
    static readonly List<Rect> _ground = new();
    static float _drawnAt = float.NegativeInfinity;

    static readonly List<GameObject> _roots = new();
    static readonly List<Renderer> _renderers = new();
    static readonly List<RaycastHit2D> _hits = new();
    static readonly List<Collider2D> _overlaps = new();
    static readonly Vector2[] _corners = new Vector2[4];
    static readonly Vector2[] _shape = new Vector2[4];
    static readonly Vector2[] _triangle = new Vector2[3];

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    public static void Forget()
    {
        _track = null;
        _samples = null;
        _centres = _pitCentres = null;
        _halfWidths = _pitHalfWidths = null;
        _drawn.Clear();
        _triangles.Clear();
        _ground.Clear();
        _drawnAt = float.NegativeInfinity;
    }

    // The nearest good spot round the lap to `from`. `carSize` is length (x) by width (y); `taken` the spots other
    // cars are parked in or on their way to. False when there is none.
    public static bool TryFind(TrackBuilder track, Vector2 from, Vector2 carSize, IReadOnlyList<Vector2> taken, Rules rules,
                               out Vector2 spot, out float headingDeg)
    {
        spot = default;
        headingDeg = 0f;
        if (track == null || track.track == null || !ReadRoad(track)) return false;

        var tf = track.transform;
        int near = AIRetirementRule.NearestIndex(tf.InverseTransformPoint(from), _centres);
        float lap = _samples[_samples.Count - 1].distance;
        if (near < 0 || lap <= 0f) return false;
        float here = _samples[near].distance;
        bool turnsLeft = track.track.LapTurnsLeft();
        ReadDrawn();

        foreach (float along in AIRetirementRule.AlongOffsets(rules.alongStepMetres, lap * 0.5f))
        {
            var s = track.SampleAt(Mathf.Repeat(here + along, lap), _samples);
            Vector2 inLocal = turnsLeft ? -s.normal : s.normal;   // sample normal is the right of travel
            Vector2 inWorld = ((Vector2)tf.TransformDirection(inLocal)).normalized;
            Vector2 tangent = ((Vector2)tf.TransformDirection(s.tangent)).normalized;
            Vector2 edge = tf.TransformPoint(s.position + inLocal * (s.width * 0.5f));
            if (!InfieldWall(edge, inWorld, rules.wallSearchMetres, out Vector2 wall)) continue;   // an opening

            float heading = Mathf.Atan2(tangent.y, tangent.x) * Mathf.Rad2Deg;
            for (int k = 0; k < DepthSteps; k++)
            {
                Vector2 p = wall + inWorld * (rules.behindWallMetres + carSize.y * 0.5f + k * DepthStepMetres);
                if (!AIRetirementRule.ClearOfOthers(p, taken, rules.spacingMetres)) continue;
                if (!Suits(track, p, heading, carSize, rules)) continue;
                spot = p;
                headingDeg = heading;
                return true;
            }
        }
        return false;
    }

    // Whether a car may be parked at `p`: everything in the list at the top but the other parked cars.
    static bool Suits(TrackBuilder track, Vector2 p, float headingDeg, Vector2 carSize, Rules rules)
    {
        var tf = track.transform;
        SetCorners(p, headingDeg, carSize);
        for (int i = 0; i < 4; i++)
        {
            Vector2 local = tf.InverseTransformPoint(_corners[i]);
            if (!AIRetirementRule.InsidePolygon(local, _centres)) return false;
            if (!AIRetirementRule.ClearOfRoad(local, _centres, _halfWidths, rules.roadClearanceMetres)) return false;
            if (!AIRetirementRule.ClearOfRoad(local, _pitCentres, _pitHalfWidths, rules.pitClearanceMetres)) return false;
            if (!OnGrass(_corners[i])) return false;
        }
        if (!OnGrass(p)) return false;

        Vector2 padded = carSize + Vector2.one * (2f * rules.sceneryClearanceMetres);
        if (OnSomethingSolid(p, headingDeg, padded)) return false;
        SetCorners(p, headingDeg, padded);
        if (OnSomethingDrawn()) return false;

        Vector2 nose = (Vector2)(Quaternion.Euler(0f, 0f, headingDeg) * Vector3.right) * (carSize.x * 0.5f);
        return WalledOff(tf, p) && WalledOff(tf, p + nose) && WalledOff(tf, p - nose);
    }

    static void SetCorners(Vector2 p, float headingDeg, Vector2 size)
    {
        float rad = headingDeg * Mathf.Deg2Rad;
        Vector2 fwd = new Vector2(Mathf.Cos(rad), Mathf.Sin(rad)) * (size.x * 0.5f);
        Vector2 side = new Vector2(-Mathf.Sin(rad), Mathf.Cos(rad)) * (size.y * 0.5f);
        _corners[0] = p + fwd + side;
        _corners[1] = p + fwd - side;
        _corners[2] = p - fwd - side;
        _corners[3] = p - fwd + side;
    }

    // ---- The wall ----

    static ContactFilter2D Everything => new ContactFilter2D { useTriggers = true };

    // The nearest wall straight into the infield from the road's edge.
    static bool InfieldWall(Vector2 edge, Vector2 inward, float reach, out Vector2 point) =>
        CrossesWall(edge - inward, edge + inward * reach, out point);

    // Whether every bit of road near `p` has a wall between it and there.
    static bool WalledOff(Transform track, Vector2 p)
    {
        Vector2 local = track.InverseTransformPoint(p);
        float last = float.NegativeInfinity;
        for (int i = 0; i < _samples.Count; i++)
        {
            if ((_centres[i] - local).sqrMagnitude > ShieldMetres * ShieldMetres) continue;
            if (_samples[i].distance - last < ShieldStepMetres) continue;
            last = _samples[i].distance;
            if (!CrossesWall(track.TransformPoint(_centres[i]), p, out _)) return false;
        }
        return true;
    }

    static bool CrossesWall(Vector2 from, Vector2 to, out Vector2 point)
    {
        point = default;
        int count = Physics2D.Linecast(from, to, Everything, _hits);
        float nearest = float.MaxValue;
        for (int i = 0; i < count; i++)
        {
            var c = _hits[i].collider;
            if (c == null || c.isTrigger || _hits[i].distance >= nearest || !IsWall(c.transform)) continue;
            nearest = _hits[i].distance;
            point = _hits[i].point;
        }
        return nearest < float.MaxValue;
    }

    // Track walls are TrackEnvironmentBuilder's "Barrier_*" pieces under its "Barriers" root.
    static bool IsWall(Transform t)
    {
        for (int depth = 0; t != null && depth < 3; depth++, t = t.parent)
            if (t.name.StartsWith("Barrier")) return true;
        return false;
    }

    // ---- What is there already ----

    // On the ground plane, with nothing but grass laid over it.
    static bool OnGrass(Vector2 p)
    {
        if (SurfaceField.TryGetSurface(p, out var surface) && surface != TrackEnvironment.SurfaceType.Grass) return false;
        if (_ground.Count == 0) return true;   // no ground plane to be off the edge of
        for (int i = 0; i < _ground.Count; i++)
            if (_ground[i].Contains(p)) return true;
        return false;
    }

    // A collider, or one of the paddock's trigger volumes: the crowd walks in there, and the motorhomes and team
    // garages are laid out in the lots.
    static bool OnSomethingSolid(Vector2 p, float headingDeg, Vector2 size)
    {
        int count = Physics2D.OverlapBox(p, size, headingDeg, Everything, _overlaps);
        for (int i = 0; i < count; i++)
        {
            var c = _overlaps[i];
            if (c == null) continue;
            if (!c.isTrigger) return true;
            if (c.GetComponent<PaddockBoundary>() != null || c.GetComponent<PaddockLotArea>() != null
                || c.GetComponent<PaddockNoGo>() != null) return true;
        }
        return false;
    }

    // Whether anything drawn, other than the grass, lies under the rectangle in _corners.
    static bool OnSomethingDrawn()
    {
        Vector2 min = Vector2.Min(Vector2.Min(_corners[0], _corners[1]), Vector2.Min(_corners[2], _corners[3]));
        Vector2 max = Vector2.Max(Vector2.Max(_corners[0], _corners[1]), Vector2.Max(_corners[2], _corners[3]));
        for (int i = 0; i < _drawn.Count; i++)
        {
            var d = _drawn[i];
            if (d.min.x > max.x || d.max.x < min.x || d.min.y > max.y || d.max.y < min.y) continue;
            if (d.renderer == null || IsCar(d.renderer)) continue;   // parked cars are kept apart by `taken`
            if (Covers(d.renderer, min, max)) return true;
        }
        return false;
    }

    static bool IsCar(Renderer r) =>
        r.GetComponentInParent<SplineDriver>() != null || r.GetComponentInParent<PlayerVehicleController>() != null;

    // A mesh is tested triangle by triangle (a lot, a loop of road and a grandstand's box are mostly not where they are
    // drawn); a sprite, or a mesh that cannot be read, by its own rectangle, turned as it is.
    static bool Covers(Renderer r, Vector2 min, Vector2 max)
    {
        if (!_triangles.TryGetValue(r, out var points)) _triangles[r] = points = WorldTriangles(r);
        if (points != null)
        {
            for (int i = 0; i + 2 < points.Length; i += 3)
            {
                Vector2 a = points[i], b = points[i + 1], c = points[i + 2];
                if (Mathf.Min(a.x, Mathf.Min(b.x, c.x)) > max.x || Mathf.Max(a.x, Mathf.Max(b.x, c.x)) < min.x
                    || Mathf.Min(a.y, Mathf.Min(b.y, c.y)) > max.y || Mathf.Max(a.y, Mathf.Max(b.y, c.y)) < min.y) continue;
                _triangle[0] = a; _triangle[1] = b; _triangle[2] = c;
                if (AIRetirementRule.Overlap(_corners, _triangle)) return true;
            }
            return false;
        }

        var tf = r.transform;
        var local = r.localBounds;
        _shape[0] = tf.TransformPoint(new Vector3(local.min.x, local.min.y, local.center.z));
        _shape[1] = tf.TransformPoint(new Vector3(local.max.x, local.min.y, local.center.z));
        _shape[2] = tf.TransformPoint(new Vector3(local.max.x, local.max.y, local.center.z));
        _shape[3] = tf.TransformPoint(new Vector3(local.min.x, local.max.y, local.center.z));
        return AIRetirementRule.Overlap(_corners, _shape);
    }

    static Vector2[] WorldTriangles(Renderer r)
    {
        var filter = r.GetComponent<MeshFilter>();
        var mesh = filter != null ? filter.sharedMesh : null;
        if (mesh == null || !mesh.isReadable) return null;
        var vertices = mesh.vertices;
        var triangles = mesh.triangles;
        var points = new Vector2[triangles.Length];
        for (int i = 0; i < triangles.Length; i++) points[i] = r.transform.TransformPoint(vertices[triangles[i]]);
        return points;
    }

    // Every sprite and mesh in the loaded scenes, and the ground plane. Walked from the scene roots: the scattered
    // scenery builds its art unsaved (HideFlags.DontSave), which FindObjectsByType leaves out.
    static void ReadDrawn()
    {
        float now = Time.realtimeSinceStartup;
        if (now - _drawnAt < SceneryStaleSeconds) return;
        _drawnAt = now;
        _drawn.Clear();
        _triangles.Clear();
        _ground.Clear();
        for (int s = 0; s < SceneManager.sceneCount; s++)
        {
            var scene = SceneManager.GetSceneAt(s);
            if (!scene.isLoaded) continue;
            scene.GetRootGameObjects(_roots);
            foreach (var root in _roots)
            {
                root.GetComponentsInChildren(false, _renderers);
                foreach (var r in _renderers) Read(r);
            }
        }
        _roots.Clear();
        _renderers.Clear();
    }

    static void Read(Renderer r)
    {
        if (!r.enabled) return;
        if (r is MeshRenderer)
        {
            if (!r.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null) return;   // lettering
            // The grass itself. Watkins Glen's is a hand-made quad with no TrackGround on it.
            if (r.name == "Ground" || r.TryGetComponent(out TrackGround _))
            {
                var g = r.bounds;
                _ground.Add(new Rect(g.min.x, g.min.y, g.size.x, g.size.y));
                return;
            }
            // Run-off is judged by its surface (OnGrass): an area of it may be grass.
            if (r.transform.parent != null && r.transform.parent.name == "Runoff") return;
        }
        else if (!(r is SpriteRenderer) || r.TryGetComponent(out TrackReferenceImage _)) return;   // trails, particles; the tracing photo

        var b = r.bounds;
        _drawn.Add(new Drawn { renderer = r, min = b.min, max = b.max });
    }

    static bool ReadRoad(TrackBuilder track)
    {
        if (_track == track && _samples != null && _samples.Count >= 2) return true;
        Forget();
        _samples = track.SampleCenterline();
        if (_samples == null || _samples.Count < 2) return false;
        _track = track;
        _centres = new List<Vector2>(_samples.Count);
        _halfWidths = new List<float>(_samples.Count);
        foreach (var s in _samples)
        {
            _centres.Add(s.position);
            _halfWidths.Add(s.width * 0.5f);
        }
        if (!track.track.hasPitLane) return true;
        var pit = track.SamplePitCenterline();
        if (pit == null) return true;
        _pitCentres = new List<Vector2>(pit.Count);
        _pitHalfWidths = new List<float>(pit.Count);
        foreach (var s in pit)
        {
            _pitCentres.Add(s.position);
            _pitHalfWidths.Add(s.width * 0.5f + (track.HasPitBoxLane ? track.pitBoxLaneWidth : 0f));
        }
        return true;
    }
}
