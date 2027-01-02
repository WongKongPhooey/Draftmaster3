using Draftmaster.Sim;
using UnityEngine;

// One straight run of tyres beside the track, drawn in the editor as a line (TrackEnvironment.tyreWalls) and built by
// TrackEnvironmentBuilder. It stands still like any barrier: a fixed collider with no rigidbody, which VehicleCollision
// pushes cars out of. What gives is the drawing. The collider's long faces sit TyreWallStyle.softness inside the drawn
// ones, so a car sinks that far into the tyres before it is stopped, and the tyres are folded back to its bodywork and
// stay that way (TyreWallDents).
public class TyreWall : MonoBehaviour
{
    TyreWallDents _dents;
    TyreWallStyle _style;
    Mesh _mesh;
    Vector3[] _verts;

    public TyreWallDents Dents => _dents;

    // Local x runs along the wall from `a` to `b`, in the parent's space.
    public static TyreWall Build(Transform parent, string name, Vector2 a, Vector2 b, TyreWallStyle style,
                                 int sortingOrder, bool solid)
    {
        Vector2 along = b - a;
        float length = along.magnitude;
        if (style == null || length < 0.1f) return null;

        var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        go.transform.SetParent(parent, false);
        go.transform.localPosition = a;
        go.transform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(along.y, along.x) * Mathf.Rad2Deg);

        var wall = go.AddComponent<TyreWall>();
        wall._style = style;
        wall._dents = new TyreWallDents(length, style.thickness, style.maxDent);
        wall.BuildMesh();
        go.GetComponent<MeshFilter>().sharedMesh = wall._mesh;
        var mr = go.GetComponent<MeshRenderer>();
        mr.sharedMaterial = style.material;
        mr.sortingOrder = sortingOrder + style.sortingOffset;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;

        if (solid)
        {
            // A polygon, not a box: VehicleCollision takes a box for another car. Full length, so walls drawn end to
            // end stay joined; only the long faces are soft.
            float half = Mathf.Max(0.1f, wall._dents.Half - Mathf.Max(0f, style.softness));
            go.AddComponent<PolygonCollider2D>().points = new[]
            {
                new Vector2(0f, -half), new Vector2(length, -half), new Vector2(length, half), new Vector2(0f, half),
            };
        }
        return wall;
    }

    void BuildMesh()
    {
        int n = _dents.Columns;
        _verts = new Vector3[n * 2];
        var uvs = new Vector2[n * 2];
        var tris = new int[(n - 1) * 6];

        // One tile is as long as its texture is wide for its height. Stretched a hair so the wall is a whole number of
        // tyres (a tyre being as long as the wall is thick), never cut off part way through one.
        var tex = PixelArt.MainTextureOf(_style.material);
        float tile = _style.thickness * (tex != null && tex.height > 0 ? tex.width / (float)tex.height : 1f);
        float tyres = Mathf.Max(1f, Mathf.Round(_dents.Length / _style.thickness));
        float uEnd = tyres * _style.thickness / tile;

        for (int i = 0; i < n; i++)
        {
            float u = uEnd * _dents.ColumnAt(i) / _dents.Length;
            uvs[i * 2] = new Vector2(u, 1f);
            uvs[i * 2 + 1] = new Vector2(u, 0f);
            if (i == 0) continue;
            int a = (i - 1) * 2, b = i * 2, t = (i - 1) * 6;
            tris[t] = a; tris[t + 1] = b; tris[t + 2] = b + 1;
            tris[t + 3] = a; tris[t + 4] = b + 1; tris[t + 5] = a + 1;
        }
        _mesh = new Mesh { name = "TyreWall", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        ShapeVerts();
        _mesh.vertices = _verts;
        _mesh.uv = uvs;
        _mesh.triangles = tris;
        _mesh.RecalculateNormals();
        _mesh.RecalculateBounds();
    }

    void ShapeVerts()
    {
        for (int i = 0; i < _dents.Columns; i++)
        {
            float x = _dents.DrawnAt(i);
            _verts[i * 2] = new Vector3(x, _dents.Half - _dents.Right[i], 0f);
            _verts[i * 2 + 1] = new Vector3(x, -_dents.Half + _dents.Left[i], 0f);
        }
    }

    // A car is against the wall: its box in world space, which way the wall pushed it (unit), and how hard it hit (0..1).
    public void Press(Vector2 centre, Vector2 forward, Vector2 half, Vector2 normal, float severity)
    {
        if (_dents == null) return;
        bool endOn = Mathf.Abs(Vector2.Dot(normal, transform.right)) > 0.7f;
        float extra = Mathf.Clamp01(severity) * (endOn ? _dents.MaxDent : Mathf.Max(0f, _dents.MaxDent - _style.softness));
        if (!_dents.Press(transform.InverseTransformPoint(centre), transform.InverseTransformDirection(forward),
                          half, extra, endOn)) return;
        ShapeVerts();
        _mesh.vertices = _verts;
    }

    void OnDestroy()
    {
        if (_mesh != null && Application.isPlaying) Destroy(_mesh);
    }
}
