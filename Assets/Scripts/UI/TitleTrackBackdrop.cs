using Draftmaster.Sim;
using UnityEngine;

// The ground under the title screen: we are looking straight down on the outside of a racetrack. Grass on the
// left under the menu and logo, the outer wall running top to bottom at the middle of the screen, asphalt on
// the right where TitleCrashScene throws its cars, and the finish line painted across the track.
//
// Same materials as the spline tracks (Watkins Glen's: Grass, TrackSurface, White barrier, FinishLine) at the
// same 12.8 texture px per metre, and the same metre as the crash — TitleCrash.CarLengthPx canvas pixels is a
// 5 m car — so the cars sit on the tarmac at the size they would on a real circuit.
//
// Built as world-space quads BEHIND the crash (sorting orders well under its baseSortingOrder), not as UI:
// the title canvas draws in front of the cars, so a canvas image would cover them.
//
// Runs in edit mode too, so the scene doesn't open onto a black screen. The meshes and their GameObjects are
// DontSave: nothing generated here is written into TitleScreen.unity, only this component and its settings.
[ExecuteAlways]
public class TitleTrackBackdrop : MonoBehaviour
{
    [Header("Materials (Watkins Glen's)")]
    public Material grass;
    public Material asphalt;
    public Material wall;
    public Material finishLine;

    [Header("Layout")]
    [Tooltip("Where the wall's centre sits, as a fraction of the screen's width from the left.")]
    [Range(0f, 1f)] public float wallAt = 0.5f;
    [Tooltip("Put the wall's track face on the left edge of the crash's slot instead (TitleCrash.ColumnRightPx, " +
             "hung off the right of the screen the way TitleCrashScene places it), so the crash is on the tarmac " +
             "whatever shape the screen is. wallAt is ignored while this is on.")]
    public bool wallAtCrashSlot = true;
    [Tooltip("Wall thickness in metres when there is no SAFER barrier style to draw (a plain strip of `wall`). " +
             "With the style, the SAFER barrier's own width is used.")]
    public float wallWidthMetres = 1f;
    [Tooltip("Where the finish line's centre sits, as a fraction of the screen's height from the TOP.")]
    [Range(0f, 1f)] public float finishLineAt = 0.72f;
    [Tooltip("Finish line depth along the track, in metres. finish.png is two chequers (16 px = 1.25 m) deep and " +
             "clamped, so anything deeper stretches its last row.")]
    public float finishLineMetres = 1.25f;

    [Header("Draw order")]
    [Tooltip("Distance behind the crash's plane. Positive = further from the camera.")]
    public float depthZ = 1f;
    public int groundSortingOrder = -200;
    public int finishLineSortingOrder = -190;
    public int wallSortingOrder = -180;
    [Tooltip("The SAFER barrier's catch fence, drawn over the crash cars (TitleCrashScene sorts from -24) " +
             "rather than just over the wall, so a car thrown against it goes under the mesh.")]
    public int fenceSortingOrder = 0;
    [Tooltip("The catch fence's world z. In front of the crash's plane (0) so depth can't hide it behind a car, " +
             "and behind the title canvas.")]
    public float fenceDepthZ = -0.5f;

    Camera _camera;
    Vector4 _builtFor;              // (aspect, orthographic size, zoom, pan) the quads were last laid out for
    float _builtForPanY;            // ...and the pan down the screen
    Transform _root;
    readonly Mesh[] _meshes = new Mesh[4];

    // Where the wall landed on the last build, in world x: its grass-side back face, and world units per metre.
    // The wall moves with the screen's shape (it is hung off the right edge with the crash), so anything set
    // beside it in the world — the crowd stand, via TitleWallAnchor — reads this rather than sitting still.
    public float WallBackWorldX { get; private set; }
    public float WorldPerMetre { get; private set; }
    public bool HasLayout => _root != null;

    // Built straight away rather than on the first Update: in edit mode Update only runs when something in
    // the scene changes, so a scene opened (or a capture taken) before then would show no ground at all.
    void OnEnable()
    {
        _builtFor = Vector3.zero;
        EnsureBuilt();
    }

    void OnDisable() => Clear();

    // Can't build here (no object creation inside OnValidate), so ask the editor for a tick instead.
    void OnValidate()
    {
        _builtFor = Vector3.zero;
#if UNITY_EDITOR
        if (!Application.isPlaying) UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
#endif
    }

    // Also rebuilds when the screen changes shape (a window resize, the simulator rotating).
    void Update() => EnsureBuilt();

    // Lay it out again now, whether or not the screen changed shape — after the materials or the SAFER barrier
    // style have changed underneath it.
    public void Rebuild()
    {
        _builtFor = Vector3.zero;
        EnsureBuilt();
    }

    public void EnsureBuilt()
    {
        if (_camera == null) _camera = Camera.main != null ? Camera.main : FindFirstObjectByType<Camera>();
        if (_camera == null || !_camera.orthographic) return;

        var key = new Vector4(_camera.aspect, _camera.orthographicSize, TitleCameraZoom.Factor(_camera),
                              TitleCameraZoom.PanPx(_camera));
        float panY = TitleCameraZoom.PanYPx(_camera);
        if (key == _builtFor && panY == _builtForPanY && _root != null) return;
        _builtFor = key;
        _builtForPanY = panY;
        Build();
    }

    void Build()
    {
        Clear();
        _root = new GameObject("TrackBackdrop (generated)").transform;
        _root.gameObject.hideFlags = HideFlags.DontSave;
        _root.SetParent(transform, false);

        // One metre in world units: the screen is TitleCrash.CanvasHeight canvas pixels tall, and a car of
        // CarLengthPx pixels is 5 m.
        float pxPerMetre = TitleCrash.CarLengthPx / 5f;
        float halfH = _camera.orthographicSize;
        float halfW = halfH * _camera.aspect;
        // A zoomed-out camera (TitleCameraZoom) is divided back out, so the track stays its size and more of it shows.
        float viewPx = TitleCrash.CanvasHeight * TitleCameraZoom.Factor(_camera);   // reference px down the screen
        float m = halfH * 2f / viewPx * pxPerMetre;   // world units per metre

        // The screen in metres, centred on the camera.
        float right = halfW / m, top = halfH / m;
        float left = -right, bottom = -top;

        float wallW = BarrierWidthMetres;
        float wallMid = Mathf.Lerp(left, right, wallAt);
        if (wallAtCrashSlot)
        {
            // A reference pixel is the screen's height over viewPx, at any aspect.
            float slotPx = TitleCrash.CanvasWidth - TitleCrash.ColumnRightPx;
            float slotLeft = right - slotPx * (top - bottom) / viewPx;
            wallMid = slotLeft - wallW * 0.5f;
        }
        // TitleCameraZoom.panPx slides the track left with the crash; the grass and asphalt still reach the edges.
        wallMid -= TitleCameraZoom.PanPx(_camera) * (top - bottom) / viewPx;
        float wallL = wallMid - wallW * 0.5f, wallR = wallMid + wallW * 0.5f;   // wallR = the track-side face
        WallBackWorldX = _camera.transform.position.x + wallL * m;
        WorldPerMetre = m;
        // TitleCameraZoom.panYPx slides the finish line down with the crash.
        float finishMid = Mathf.Lerp(top, bottom, finishLineAt) - TitleCameraZoom.PanYPx(_camera) * (top - bottom) / viewPx;
        float finishB = finishMid - finishLineMetres * 0.5f, finishT = finishMid + finishLineMetres * 0.5f;

        // Run every strip a little past the screen's edges, so the title's camera shake (TitleCrashScene, as the
        // pack goes past) never pulls the clear colour in at a side. Placed after the wall and the finish line
        // are laid out off the true screen, so neither moves.
        const float overscanMetres = 1f;
        left -= overscanMetres; right += overscanMetres; bottom -= overscanMetres; top += overscanMetres;

        // Grass and asphalt: world-anchored, UV = metres x density, like the circuits' road and runoff. The tarmac
        // runs on under the barrier to its back face, as it did in the old game: the absorbers are cut-out blocks,
        // and what shows between them should be the track's surface, not a strip of lawn.
        Quad(0, "Grass", grass, groundSortingOrder, left, bottom, wallL, top, m, ribbon: false);
        Quad(1, "Asphalt", asphalt, groundSortingOrder, wallL, bottom, right, top, m, ribbon: false);
        // Ribbons: U across, V along, both in metres from the strip's own corner — the chequer and the
        // barrier's stripes come out the same physical size they do on the track. The track runs up the
        // screen, so the wall runs along y and the finish line runs across it, wall to right edge.
        // finish.png runs its short axis (U, two chequers) along the track and its long one (V) across it, so
        // on a track that runs up the screen its U follows y and its V follows x.
        Quad(2, "FinishLine", finishLine, finishLineSortingOrder, wallR, finishB, right, finishT, m, ribbon: true,
             swapUv: true);
        var safer = SaferBarrierStyle.Default;
        if (safer != null && safer.WallWidthMetres() > 0f)
        {
            // The same SAFER barrier the circuits are walled with. Built in metres under a transform that scales
            // metres to world units; the line is its track-side face, running up the screen, so the track is on
            // its right (+x) and the catch fence leans out over the tarmac.
            var wallGo = new GameObject("OuterWall");
            wallGo.hideFlags = HideFlags.DontSave;
            wallGo.transform.SetParent(_root, false);
            var centre = _camera.transform.position;
            wallGo.transform.position = new Vector3(centre.x, centre.y, depthZ);
            wallGo.transform.localScale = new Vector3(m, m, 1f);
            safer.Build(wallGo.transform, new[] { new Vector2(wallR, bottom), new Vector2(wallR, top) },
                        trackSign: 1, faceOffset: 0f, sortingOrder: wallSortingOrder);

            // On a circuit the fence only has to clear the wall; here it has to clear the cars too.
            var fence = wallGo.transform.Find("CatchFence");
            if (fence != null)
            {
                fence.position = new Vector3(fence.position.x, fence.position.y, fenceDepthZ);
                fence.GetComponent<MeshRenderer>().sortingOrder = fenceSortingOrder;
            }
        }
        else Quad(3, "OuterWall", wall, wallSortingOrder, wallL, bottom, wallR, top, m, ribbon: true);
    }

    // How much ground the wall covers, grass edge to track face: the SAFER barrier's own width when there is one.
    public float BarrierWidthMetres
    {
        get
        {
            var safer = SaferBarrierStyle.Default;
            float w = safer != null ? safer.WallWidthMetres() : 0f;
            return w > 0f ? w : wallWidthMetres;
        }
    }

    // A rectangle in screen metres (x0,y0)-(x1,y1), drawn `depthZ` behind the crash.
    void Quad(int slot, string name, Material material, int order, float x0, float y0, float x1, float y1,
              float worldPerMetre, bool ribbon, bool swapUv = false)
    {
        if (material == null) return;

        var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
        go.hideFlags = HideFlags.DontSave;
        go.transform.SetParent(_root, false);
        var centre = _camera.transform.position;
        go.transform.position = new Vector3(centre.x, centre.y, depthZ);

        Vector2 d = PixelArt.UvScale(material);
        Vector2 uv0, uv1;
        if (ribbon) { uv0 = Vector2.zero; uv1 = new Vector2((x1 - x0) * d.x, (y1 - y0) * d.y); }
        else { uv0 = new Vector2(x0 * d.x, y0 * d.y); uv1 = new Vector2(x1 * d.x, y1 * d.y); }

        var mesh = new Mesh { name = name, hideFlags = HideFlags.DontSave };
        float s = worldPerMetre;
        mesh.vertices = new[]
        {
            new Vector3(x0 * s, y0 * s, 0f), new Vector3(x1 * s, y0 * s, 0f),
            new Vector3(x0 * s, y1 * s, 0f), new Vector3(x1 * s, y1 * s, 0f),
        };
        // Swapped: U runs up the quad (y) and V across it (x).
        if (swapUv) uv1 = new Vector2((y1 - y0) * d.x, (x1 - x0) * d.y);
        mesh.uv = swapUv
            ? new[] { uv0, new Vector2(uv0.x, uv1.y), new Vector2(uv1.x, uv0.y), uv1 }
            : new[] { uv0, new Vector2(uv1.x, uv0.y), new Vector2(uv0.x, uv1.y), uv1 };
        // Wound to face the camera looking down +z; RecalculateNormals then points them at it.
        mesh.triangles = new[] { 0, 2, 1, 1, 2, 3 };
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        _meshes[slot] = mesh;

        go.GetComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.GetComponent<MeshRenderer>();
        mr.sharedMaterial = material;
        mr.sortingOrder = order;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
    }

    void Clear()
    {
        // Every mesh under the root is generated and DontSave (the SAFER strips included, which this class
        // doesn't track by slot), so free them all rather than leaking a set per rebuild.
        if (_root != null)
            foreach (var mf in _root.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = mf.sharedMesh;
                if (mesh == null || System.Array.IndexOf(_meshes, mesh) >= 0) continue;
                if (Application.isPlaying) Destroy(mesh);
                else DestroyImmediate(mesh);
            }
        if (_root != null)
        {
            if (Application.isPlaying) Destroy(_root.gameObject);
            else DestroyImmediate(_root.gameObject);
        }
        _root = null;
        for (int i = 0; i < _meshes.Length; i++)
        {
            if (_meshes[i] == null) continue;
            if (Application.isPlaying) Destroy(_meshes[i]);
            else DestroyImmediate(_meshes[i]);
            _meshes[i] = null;
        }
    }
}
