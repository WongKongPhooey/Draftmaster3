using UnityEngine;

// Glowing rectangle over the player's reserved pit box (PitLane.PlayerBox), showing where to stop the
// car. Built from the shared PitLane geometry, centred on the wall-side park lane, long axis along the
// lane. PlayerPitService toggles visibility (shown while the player is in the pit lane) and uses
// CarFullyInside as the gate for starting the stop.
//
// The sprite is a unit (1×1 m) rounded glow rect scaled to (boxWidth, boxLength), so marker-local
// coordinates are normalized: a point is inside the box iff |x| and |y| ≤ 0.5.
//
// While it is lit it also hangs an objective marker on the box (SpawnIntroUI, the same pip the paddock's
// bookings use), measured from the car, so the distance to the box counts down on the way down pit road.
// Only while the box is still ahead: pulling away from it, a marker pointing back is noise.
public class PlayerPitBoxMarker : MonoBehaviour
{
    [Tooltip("Box length (m), along the pit lane. Must comfortably exceed the car length (~4.8).")]
    public float boxLength = 8.5f;
    [Tooltip("Box width (m), across the lane. Must comfortably exceed the car width (~2.0).")]
    public float boxWidth = 4.6f;
    public Color color = new Color(0.35f, 1f, 0.55f);
    [Tooltip("Glow pulses per second.")]
    public float pulseHz = 1.1f;
    [Range(0f, 1f)] public float minAlpha = 0.35f;
    [Tooltip("Sorting order — under the cars (~5) and the box props (4).")]
    public int sortingOrder = 3;
    [Tooltip("The objective marker on the box is hidden once the car is this close (m) — the glow says the rest.")]
    public float guideHideWithinMetres = 2.5f;

    public const string GuideLabel = "Your Box";
    // Above any paddock booking (10): driving down pit road, the box is the one place the player is due.
    public const int GuidePriority = 20;

    // The marker's icon: the box's own glow rect, so the pip is a picture of what it points at.
    static Sprite _guideIcon;
    public static Sprite GuideIcon => _guideIcon != null ? _guideIcon : (_guideIcon = BuildSprite());

    public bool IsBuilt => _builtBox >= 0;

    SpriteRenderer _sr;
    int _builtBox = -1;
    bool _visible;
    Transform _car;
    bool _guiding;

    static PlayerPitBoxMarker _instance;

    public static PlayerPitBoxMarker Ensure()
    {
        // Held on to: asked every frame while the player drives (StrandedTow), the search of the whole scene was 15% of
        // the phone's main thread at Daytona (profiled on device, 2026-12-27).
        if (_instance != null) return _instance;
        _instance = FindFirstObjectByType<PlayerPitBoxMarker>();
        if (_instance != null) return _instance;
        var go = new GameObject("PlayerPitBoxMarker");
        _instance = go.AddComponent<PlayerPitBoxMarker>();
        return _instance;
    }

    // (Re)position over the player's current box. Cheap when nothing changed; call every frame.
    public void UpdateFor(TrackBuilder track)
    {
        int box = PitLane.Configured ? PitLane.PlayerBox : -1;
        if (box == _builtBox) return;
        _builtBox = -1;
        if (box < 0 || track == null) { Apply(); return; }

        var pit = track.SamplePitCenterline();
        if (pit.Count < 2) { Apply(); return; }
        float pitLen = pit[pit.Count - 1].distance;
        if (pitLen <= 0f) { Apply(); return; }

        var s = track.SamplePitAt(PitLane.BoxDistance(box, pitLen), pit);
        Vector2 centre = s.position + s.normal * PitLane.ParkLateral;
        Vector3 wp = track.transform.TransformPoint(new Vector3(centre.x, centre.y, 0f));
        Vector3 wt = track.transform.TransformDirection(new Vector3(s.tangent.x, s.tangent.y, 0f));

        transform.position = new Vector3(wp.x, wp.y, -0.05f);
        // Local +Y = along the lane (same frame as the crew boxes), +X = lateral.
        transform.rotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(wt.y, wt.x) * Mathf.Rad2Deg - 90f);
        transform.localScale = new Vector3(boxWidth, boxLength, 1f);

        _builtBox = box;
        Apply();
    }

    // car: what the box marker's distance is measured from. Without one the glow shows and the marker does not.
    public void SetVisible(bool visible, Transform car = null)
    {
        _car = car;
        if (_visible == visible) return;
        _visible = visible;
        Apply();
    }

    // True when the car's whole footprint sits inside the box rectangle.
    // halfExtents: x = half-width, y = half-length (VehicleCollision convention; car forward = local +X).
    public bool CarFullyInside(Transform car, Vector2 halfExtents)
    {
        if (!IsBuilt || car == null) return false;
        Vector3 f = car.right * halfExtents.y;   // long axis
        Vector3 s = car.up * halfExtents.x;      // side axis
        Vector3 p = car.position;
        return Inside(p + f + s) && Inside(p + f - s) && Inside(p - f + s) && Inside(p - f - s);
    }

    bool Inside(Vector3 world)
    {
        Vector3 l = transform.InverseTransformPoint(world);   // unit-sprite space: box = ±0.5
        return Mathf.Abs(l.x) <= 0.5f && Mathf.Abs(l.y) <= 0.5f;
    }

    void Awake()
    {
        _sr = gameObject.AddComponent<SpriteRenderer>();
        _sr.sprite = BuildSprite();
        Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
        if (sh == null) sh = Shader.Find("Sprites/Default");
        _sr.sharedMaterial = new Material(sh);
        _sr.sortingLayerName = "Vehicles";
        _sr.sortingOrder = sortingOrder;
        Apply();
    }

    void Update()
    {
        UpdateGuide();
        if (!_visible || !IsBuilt) return;
        float pulse = Mathf.Lerp(minAlpha, 1f, 0.5f + 0.5f * Mathf.Sin(Time.time * pulseHz * 2f * Mathf.PI));
        var c = color;
        c.a = color.a * pulse;
        _sr.color = c;
    }

    void Apply()
    {
        if (_sr != null) _sr.enabled = _visible && IsBuilt;
    }

    void UpdateGuide()
    {
        bool want = _visible && IsBuilt && _car != null && BoxAhead(_car.position, transform.position,
                                                                   transform.up, boxLength * 0.5f);
        if (want)
        {
            // Every frame, not once: re-describing an existing marker is free and keeps its fly-in, and it
            // survives the marker UI being stood up again under it.
            SpawnIntroUI.Ensure().AddMarker(transform, GuideIcon, guideHideWithinMetres, GuideLabel, GuidePriority,
                                            measureFrom: _car);
        }
        else if (_guiding && SpawnIntroUI.Instance != null)
            SpawnIntroUI.Instance.RemoveMarker(transform);
        _guiding = want;
    }

    void OnDisable()
    {
        if (_guiding && SpawnIntroUI.Instance != null) SpawnIntroUI.Instance.RemoveMarker(transform);
        _guiding = false;
    }

    // Is the box still in front of a car running down the lane? along = the lane's direction of travel at
    // the box. Counts as ahead until the car's centre is past the box's far end.
    public static bool BoxAhead(Vector3 car, Vector3 box, Vector3 along, float halfLength)
    {
        Vector2 d = (Vector2)(box - car);
        Vector2 a = ((Vector2)along).normalized;
        return Vector2.Dot(d, a) > -halfLength;
    }

    // Unit glow rect: bright border, faint fill, alpha falling off toward the inside of the border.
    static Sprite BuildSprite()
    {
        const int size = 64;
        const int border = 6;
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        var px = new Color32[size * size];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int edge = Mathf.Min(Mathf.Min(x, size - 1 - x), Mathf.Min(y, size - 1 - y));
                float a = edge < border
                    ? Mathf.Lerp(1f, 0.35f, edge / (float)border)   // glowing border
                    : 0.18f;                                        // faint fill
                px[y * size + x] = new Color(1f, 1f, 1f, a);
            }
        }
        tex.SetPixels32(px);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
    }
}
