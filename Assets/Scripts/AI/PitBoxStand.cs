using UnityEngine;

// The pit box — the tall cart parked on the wall above each team's box, with the crew chief on top of it,
// the timing screens under the awning and the tyres stacked behind. On a stock-car pit road it is the thing
// that tells you whose box you are looking at, because it is painted in the car's colours.
//
// Drawn from above: a dark cart body, a canopy in the car's PRIMARY colour, a stripe in its SECONDARY, and
// the car number on the roof (the cars' own number art). Placeholder geometry — quads, like the rest of the paddock props — so it
// reads correctly now and can be swapped for a sprite later without moving anything.
//
// Built one per pit box by PitCrewSpawner, on the wall side of the box. The colours come from CarColours,
// keyed by whichever car is assigned that box; the car may not exist yet when the stand is built (the grid
// spawns over several frames, and the field is re-parked into fitted boxes after that), so the stand keeps
// looking for its car for a few seconds and paints itself the moment it knows.
//
// The canopy is also a roof. When the player puts the headset on (CrewChiefController) the camera comes down to their
// own stand and SetRoof fades it away, showing the chief stood inside at a desk of three consoles, one in front of each
// chair and one per screen (CrewChiefConsole). The inside is drawn art, Resources/PitBox/Floor, and only built the
// first time a roof comes off.
public class PitBoxStand : MonoBehaviour
{
    [Tooltip("Pit box this stand overlooks. Matches the car's grid slot / qualifying position.")]
    public int boxIndex;

    [Tooltip("How long (s) to keep looking for the car assigned to this box before settling for grey.")]
    public float resolveWindow = 8f;

    // Cart, in metres, seen from above: the floor of the drawn inside (Resources/PitBox/Floor), 22 px by 32.
    public const float LengthM = 32f / PixelArt.PixelsPerMetre;
    public const float WidthM = 22f / PixelArt.PixelsPerMetre;

    MeshRenderer _canopy, _stripe;
    Material _canopyMat, _stripeMat;
    TextMesh _number;
    float _giveUpAt;
    bool _painted;

    // Build the whole cart under `parent`, in the pit box's local frame: +Y along the lane, +X toward the
    // wall. `lateral` is how far out onto the wall the cart sits.
    public static PitBoxStand Build(Transform parent, int boxIndex, float lateral, float localZ)
    {
        var go = new GameObject($"PitBoxStand_{boxIndex}");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = new Vector3(lateral, 0f, localZ);

        var stand = go.AddComponent<PitBoxStand>();
        stand.boxIndex = boxIndex;
        stand.BuildParts();
        return stand;
    }

    void BuildParts()
    {
        // Cart body: dark, and slightly bigger than the canopy so it reads as a chassis under it. Solid, like
        // every other piece of paddock furniture: the on-foot player walks round the cart, not through it.
        // It stands standBeyondCar off the parked car, so a car in its box never reaches it.
        var body = PaddockProps.Unlit(new Color(0.13f, 0.14f, 0.17f));
        PaddockProps.Quad(transform, "Cart", Vector2.zero, new Vector2(WidthM, LengthM), 0f, body, solid: true);

        // Canopy: the car's primary. This is the bit you see from the grandstand.
        _canopyMat = PaddockProps.Unlit(Color.white);
        _canopy = PaddockProps.Quad(transform, "Canopy", Vector2.zero,
                                    new Vector2(WidthM - 0.22f, LengthM - 0.3f), -0.01f, _canopyMat)
                               .GetComponent<MeshRenderer>();

        // Stripe: the secondary, across the front of the canopy where a real one carries the team name.
        _stripeMat = PaddockProps.Unlit(new Color(0.6f, 0.6f, 0.6f));
        _stripe = PaddockProps.Quad(transform, "Stripe", new Vector2(0f, LengthM * 0.5f - 0.42f),
                                    new Vector2(WidthM - 0.22f, 0.34f), -0.02f, _stripeMat)
                              .GetComponent<MeshRenderer>();

        // Tyre stack behind the cart: two dark discs' worth of rectangle, enough to read as rubber.
        var rubber = PaddockProps.Unlit(new Color(0.09f, 0.09f, 0.1f));
        PaddockProps.Quad(transform, "Tyres", new Vector2(0f, -LengthM * 0.5f - 0.45f),
                          new Vector2(WidthM - 0.5f, 0.7f), -0.01f, rubber, solid: true);

        _giveUpAt = Time.time + resolveWindow;
        Repaint(Color.white, new Color(0.55f, 0.55f, 0.6f), -1);
    }

    void Update()
    {
        if (_painted) { enabled = false; return; }
        if (Time.time > _giveUpAt) { enabled = false; return; }

        var label = FindCarLabel();
        if (label == null) return;

        CarColours.For(label, out Color primary, out Color secondary);
        Repaint(primary, secondary, label.carNumber);
        _painted = true;
        enabled = false;
    }

    // Whoever is racing out of this box. The search is shared with the crew working the same box, who are
    // asking the identical question at the identical moment (PitBoxCars).
    DriverLabel FindCarLabel() => PitBoxCars.Label(boxIndex);

    public void Repaint(Color primary, Color secondary, int carNumber)
    {
        _primary = primary;
        _secondary = secondary;
        SetColour(_canopyMat, primary);
        SetColour(_stripeMat, secondary);

        if (carNumber >= 0) EnsureNumber(carNumber, primary);
        else
        {
            if (_number != null) _number.gameObject.SetActive(false);
            if (_numberSprite != null) _numberSprite.gameObject.SetActive(false);
        }
        if (_inside != null) ApplyRoof();
    }

    // ---- the roof, and what is under it ----

    // The inside is one drawing, Resources/PitBox/Floor: the floor, the seating and the desk, centred on the cart. Up
    // the drawing is the way the cars leave the box, and the desk down its right side looks out over the car: where the
    // cart stands on the car's right, it is mirrored. The consoles have no art of their own: each is the stretch of
    // desk in front of one of the three chairs, in CrewChiefConsole's screen order, front of the cart first - and that
    // stretch is what is pressed.
    public const string ArtFolder = "PitBox/";
    public const string FloorArt = "Floor";
    public const int ConsoleCount = 3;
    // In the floor's pixels, x from its left and y from its bottom: the desk (and the rail beside it) level with each
    // chair.
    public static readonly RectInt[] ConsolePx =
    {
        new RectInt(20, 22, 5, 6),
        new RectInt(20, 13, 5, 6),
        new RectInt(20, 3, 5, 6),
    };
    const int FloorW = 26, FloorH = 32;

    // Measured off the floor, in its pixels: the ladder sticks out of the back of the cart, so the canvas's middle is
    // that much behind the cart's; and the chief's chair is the middle one at the desk.
    const float LadderPx = 4f, ChairPx = 1.5f;

    // Which way the car is, across the cart.
    float CarSide => transform.localPosition.x > 0f ? -1f : 1f;

    // Local z: the inside over the cart, the chief over that, the roof over him. (Sprites sort among themselves on
    // their layers; the z keeps each of them in front of the cart's opaque mesh.)
    const float InsideZ = -0.04f, ChiefZ = -0.08f, RoofZ = -0.2f;

    GameObject _inside;
    Transform _art;
    readonly Rect[] _consoleArea = new Rect[ConsoleCount];   // each console's stretch of desk, in metres of the inside
    SpriteRenderer _roofCanopy, _roofStripe;
    float _roofAlpha = 1f;
    Color _primary = Color.white, _secondary = Color.grey;

    // Where the crew chief is - in his chair - and which way he looks: across the desk, at the car.
    public Vector3 ChiefSpot() => transform.TransformPoint(CarSide * ChairPx * PixelArt.MetresPerPixel, 0f, ChiefZ);
    // With one of his screens up (0-3), at the console it came from.
    public Vector2 ChiefFacing(int console = -1)
    {
        if (_art != null && console >= 0 && console < ConsoleCount && _consoleArea[console].width > 0f)
            return ConsoleCentre(console) - ChiefSpot();
        return transform.right * CarSide;
    }

    // The middle of a console, in the world. Only once the inside is built (SetRoof below 1).
    public Vector3 ConsoleCentre(int console) => _art.TransformPoint(_consoleArea[console].center);

    // How solid the roof is, 1 = the ordinary closed cart, 0 = gone.
    public void SetRoof(float alpha)
    {
        alpha = Mathf.Clamp01(alpha);
        if (alpha >= 1f && _inside == null) return;
        if (_inside == null) BuildInside();
        if (Mathf.Approximately(alpha, _roofAlpha)) return;
        _roofAlpha = alpha;
        ApplyRoof();
    }

    // Open, the canopy and stripe are sprites (the cart's own are opaque meshes, which cannot fade); closed, the meshes
    // are back and the inside is switched off.
    void ApplyRoof()
    {
        bool open = _roofAlpha < 1f;
        _inside.SetActive(open);
        _canopy.enabled = !open;
        _stripe.enabled = !open;
        _roofCanopy.color = Faded(_primary);
        _roofStripe.color = Faded(_secondary);
        if (_numberSprite != null)
        {
            _numberSprite.color = Faded(Color.white);
            OverRoof(_numberSprite, open);
        }
        if (_number != null)
        {
            _number.color = Faded(_number.color);
            OverRoof(_number.GetComponent<MeshRenderer>(), open);
        }
    }

    Color Faded(Color c) => new Color(c.r, c.g, c.b, _roofAlpha);

    // The number is painted on the roof: above it while the roof is sprites, back where it was once it is not.
    static void OverRoof(Renderer r, bool open)
    {
        r.sortingLayerName = open ? RoofLayer : "Default";
        r.sortingOrder = open ? 2 : 0;
        var p = r.transform.localPosition;
        p.z = open ? RoofZ - 0.02f : -0.03f;
        r.transform.localPosition = p;
    }

    const string RoofLayer = "Overhead", InsideLayer = "VehicleBase";

    void BuildInside()
    {
        _inside = new GameObject("Inside");
        _inside.transform.SetParent(transform, false);
        _art = new GameObject("Art").transform;
        _art.SetParent(_inside.transform, false);
        _art.localScale = new Vector3(CarSide, 1f, 1f);
        _art.localPosition = new Vector3(-CarSide * LadderPx * 0.5f * PixelArt.MetresPerPixel, 0f, 0f);

        var floor = Art("Floor", FloorArt, 0).sprite;
        for (int i = 0; i < ConsoleCount; i++) _consoleArea[i] = PixelsToMetres(ConsolePx[i], floor);

        _roofCanopy = Box("RoofCanopy", Vector2.zero, new Vector2(WidthM - 0.22f, LengthM - 0.3f), _primary, RoofLayer, 0, RoofZ);
        _roofStripe = Box("RoofStripe", new Vector2(0f, LengthM * 0.5f - 0.42f), new Vector2(WidthM - 0.22f, 0.34f), _secondary, RoofLayer, 1, RoofZ);
    }

    SpriteRenderer Art(string name, string file, int order)
    {
        var sr = Box(name, Vector2.zero, Vector2.one, Color.white, InsideLayer, order, InsideZ);
        sr.transform.SetParent(_art, false);
        sr.sprite = Resources.Load<Sprite>(ArtFolder + file);
        return sr;
    }

    // A rectangle of the floor drawing's pixels, in the drawing's own metres. Without the drawing, where it would be.
    public static Rect PixelsToMetres(RectInt px, Sprite floor)
    {
        float m = floor != null ? 1f / floor.pixelsPerUnit : PixelArt.MetresPerPixel;
        Vector2 pivot = floor != null ? floor.pivot : new Vector2(FloorW * 0.5f, FloorH * 0.5f);
        return new Rect((px.x - pivot.x) * m, (px.y - pivot.y) * m, px.width * m, px.height * m);
    }

    SpriteRenderer Box(string name, Vector2 at, Vector2 size, Color colour, string layer, int order, float z)
    {
        var go = new GameObject(name);
        go.transform.SetParent(_inside.transform, false);
        go.transform.localPosition = new Vector3(at.x, at.y, z);
        go.transform.localScale = new Vector3(size.x, size.y, 1f);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = WhiteSquare();
        sr.sharedMaterial = SpriteMaterial();
        sr.color = colour;
        sr.sortingLayerName = layer;
        sr.sortingOrder = order;
        return sr;
    }

    static Sprite _white;
    static Sprite WhiteSquare()   // a metre square, so a box's scale is its size
    {
        if (_white != null) return _white;
        var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
        tex.SetPixel(0, 0, Color.white);
        tex.Apply();
        _white = Sprite.Create(tex, new Rect(0, 0, 1, 1), new Vector2(0.5f, 0.5f), 1f);
        return _white;
    }

    // The part of the screen a console covers, in GUI pixels (y down). The cart sits at whatever angle its pit lane
    // runs, so this is the box round all four of its corners. Empty before the inside is built.
    public Rect ConsoleOnScreen(Camera cam, int index)
    {
        Rect area = _consoleArea[index];
        if (_art == null || area.width <= 0f) return Rect.zero;
        float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
        for (int c = 0; c < 4; c++)
        {
            var local = new Vector3(c % 2 == 0 ? area.xMin : area.xMax, c < 2 ? area.yMin : area.yMax, InsideZ);
            Vector3 p = cam.WorldToScreenPoint(_art.TransformPoint(local));
            x0 = Mathf.Min(x0, p.x); x1 = Mathf.Max(x1, p.x);
            y0 = Mathf.Min(y0, p.y); y1 = Mathf.Max(y1, p.y);
        }
        return new Rect(x0, Screen.height - y1, x1 - x0, y1 - y0);
    }

    static void SetColour(Material m, Color c)
    {
        if (m == null) return;
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        if (m.HasProperty("_Color")) m.SetColor("_Color", c);
    }

    // The number on the roof: the same Resources art the cars wear on theirs (white numerals, black outline,
    // so it reads on any canopy), at the cars' pixel density. Numbers without art fall back to plain text in
    // whichever of black or white reads against the canopy.
    const string NumberSpritePrefix = "cup20num";
    const float NumberHeightM = 1.25f;   // 16 px at the cars' 12.8 px/m — fills the canopy's width

    SpriteRenderer _numberSprite;

    void EnsureNumber(int carNumber, Color canopy)
    {
        var sprite = Resources.Load<Sprite>(NumberSpritePrefix + carNumber);
        if (sprite != null)
        {
            if (_number != null) _number.gameObject.SetActive(false);
            if (_numberSprite == null)
            {
                var go = new GameObject("Number");
                go.transform.SetParent(transform, false);
                go.transform.localPosition = new Vector3(0f, -0.28f, -0.03f);
                go.transform.localRotation = Quaternion.Euler(0f, 0f, -90f);   // read along the lane, like the box lines

                _numberSprite = go.AddComponent<SpriteRenderer>();
                _numberSprite.sharedMaterial = SpriteMaterial();
            }

            _numberSprite.gameObject.SetActive(true);
            _numberSprite.sprite = sprite;
            float h = sprite.bounds.size.y;
            if (h > 0.0001f)
            {
                float scale = NumberHeightM / h;
                _numberSprite.transform.localScale = new Vector3(scale, scale, 1f);
            }
            return;
        }

        if (_numberSprite != null) _numberSprite.gameObject.SetActive(false);
        if (_number == null)
        {
            var go = new GameObject("NumberText");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, -0.28f, -0.03f);
            go.transform.localRotation = Quaternion.Euler(0f, 0f, -90f);

            _number = go.AddComponent<TextMesh>();
            _number.anchor = TextAnchor.MiddleCenter;
            _number.alignment = TextAlignment.Center;
            _number.fontSize = 64;
            _number.characterSize = 0.02f;
            var mr = go.GetComponent<MeshRenderer>();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
        }

        _number.gameObject.SetActive(true);
        _number.text = carNumber.ToString();
        float luma = 0.299f * canopy.r + 0.587f * canopy.g + 0.114f * canopy.b;
        _number.color = luma > 0.55f ? new Color(0.08f, 0.08f, 0.1f) : Color.white;
    }

    static Material _spriteMat;
    static Material SpriteMaterial()
    {
        if (_spriteMat != null) return _spriteMat;
        Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
        if (sh == null) sh = Shader.Find("Sprites/Default");
        _spriteMat = new Material(sh) { name = "PitBoxStandNumber" };
        return _spriteMat;
    }
}
