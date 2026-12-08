using UnityEngine;
using Draftmaster.Sim;

// Deformable car bodywork. Builds a subdivided quad mesh from a sprite and folds it around whatever hit it,
// accumulating permanent damage. Replaces the SpriteRenderer visual.
//
// The dent is a PRESS, not a blast: the striker's own body is driven into the panel and the vertices left
// inside it are pushed back out along the contact normal, so the dent comes out the shape of the thing that
// made it. BodyDeform holds that geometry and explains why the old point-and-radius crater was wrong.
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class VehicleDamage : MonoBehaviour, IDamageable
{
    [Header("Source")]
    [Tooltip("Car sprite to build the deformable mesh from.")]
    public Sprite sourceSprite;
    [Tooltip("Material to render with. Should be an unlit transparent/sprite material using the sprite texture.")]
    public Material material;

    [Header("Mesh Resolution")]
    [Range(2, 32)] public int gridX = 10;
    [Range(2, 32)] public int gridY = 16;

    [Header("Render")]
    public string sortingLayer = "Default";
    public int sortingOrder = 5;

    [Header("Damage Tuning")]
    [Tooltip("Footprint (local units) of a hit with no body behind it — an authored dent, a kerb, a stone. " +
             "A contact with a real striker takes its width from that body instead, so this no longer bounds " +
             "car-vs-car or car-vs-wall damage.")]
    public float dentRadius = 0.5f;
    [Tooltip("How far a full-severity hit drives the striker into the bodywork (local units). The deepest " +
             "any single impact can fold a panel.")]
    public float dentStrength = 0.35f;
    [Tooltip("Max total dent depth any vertex can accumulate (local units).")]
    public float maxDent = 0.8f;
    [Tooltip("Minimum severity to register a dent. Filters tiny scrapes.")]
    public float minSeverity = 0.08f;

    [Header("Crumple")]
    [Tooltip("How much the metal beside a fold comes with it, 0..1. 0 = the press leaves a clean stamp of " +
             "the striker with a sheared edge; higher buckles the surrounding panel.")]
    [Range(0f, 1f)] public float crumpleSpread = 0.35f;
    [Tooltip("Smoothing passes per impact. More = the fold carries further out across the bodywork.")]
    [Range(0, 6)] public int crumplePasses = 2;

    [Header("Safety Cell")]
    [Tooltip("The box in the middle of the car that never folds — the tub the driver sits in. Everything " +
             "outside it is bodywork and crumples as before. Off makes the whole shell deformable.")]
    public bool safetyCell = true;
    [Tooltip("Greyscale mask painted over the sprite: white = deforms fully, black = rigid. Must be Read/Write " +
             "enabled. Overrides the rectangle below. Left empty, the car uses its series' painted cell.")]
    public Texture2D deformMask;
    [Tooltip("With no mask assigned, use the painted cell for this car's series (Resources/Cars/SafetyCell_*). " +
             "Off falls straight through to the rectangle.")]
    public bool useSeriesMask = true;
    [Tooltip("Which series' cell this car is built around. Off = whichever series the player is entered in, " +
             "which is right for the player's own car and for the field they are racing against.")]
    public bool overrideSeries = false;
    public Draftmaster.Weekend.RacingSeries series = Draftmaster.Weekend.RacingSeries.Cup;
    [Tooltip("Cell size ALONG the car (sprite X, nose to tail) as a fraction of the sprite. 0 = built-in default.")]
    [Range(0f, 1f)] public float coreWidthFrac = DefaultCellLengthFrac;
    [Tooltip("Cell size ACROSS the car (sprite Y, door to door) as a fraction of the sprite. 0 = built-in default.")]
    [Range(0f, 1f)] public float coreHeightFrac = DefaultCellWidthFrac;
    [Tooltip("Falloff band (fraction of sprite) outside the cell where deformation fades in from 0 to full.")]
    [Range(0.01f, 0.5f)] public float coreFalloffFrac = 0.14f;

    // Every car in the project was serialised with the cell fractions at zero, back when zero meant "no
    // core at all". Zero now means "whatever the cell is", so the tub turns up on the cars already in the
    // scenes and prefabs without every one of them having to be opened and re-entered.
    const float DefaultCellLengthFrac = 0.34f;   // along the car
    const float DefaultCellWidthFrac = 0.40f;    // across it

    float CellLengthFrac => coreWidthFrac > 0f ? coreWidthFrac : DefaultCellLengthFrac;
    float CellAcrossFrac => coreHeightFrac > 0f ? coreHeightFrac : DefaultCellWidthFrac;

    [Header("Ends")]
    [Tooltip("How much deeper the nose and tail fold than the flanks. A side impact presses across the " +
             "narrow axis of the car and buries the striker; the same hit on the bonnet or the tail spreads " +
             "along a blunt face and barely marked it. 1 = no difference.")]
    [Range(1f, 4f)] public float endDentGain = 1.9f;
    [Tooltip("How far in from each end that extra reaches, as a fraction of the car's length.")]
    [Range(0.05f, 0.5f)] public float endZoneFrac = 0.28f;
    [Tooltip("Severity (0..1) below which the nose and tail are as stiff as the flanks. The extra depth " +
             "comes in between here and a full-severity hit, so only a real shunt folds the bonnet back to " +
             "the screen. 0 = every hit gets the full extra (soft); 1 = only a full-severity hit does.")]
    [Range(0f, 1f)] public float endYieldSeverity = 0.55f;

    // Raised whenever the shape of the bodywork changes — a dent, a repair. VehicleCollision listens to keep
    // its box the length of the metal that is actually left.
    public event System.Action BodyChanged;
    // Raised after a dent lands (not a repair): where the metal moved most, in world space, and how much
    // DentAmount grew. DamageDebris knocks bits off the car from there.
    public event System.Action<Vector2, float> Dented;

    [Header("Wheels")]
    [Tooltip("Where each wheel joins its axle, in sprite fractions (x nose 0 to tail 1, y across the car). Fixed to " +
             "the chassis: when a hit folds the bodywork outline in past one, that wheel has come off and the car " +
             "is finished (AIRetirement breaks an AI car down; the player's car loses drive). Selected in the " +
             "Scene view they draw as green dots, red once off. Empty = wheels never come off.")]
    public Vector2[] wheelHubs = (Vector2[])WheelHubs.Default.Clone();

    // Raised the moment a wheel comes off: which hub (index into wheelHubs) and where it was, in world space.
    public event System.Action<int, Vector2> WheelLost;

    // How many wheels have come off. Latched: bending the panels back out (a partial Repair) does not put a wheel
    // back on; only RepairFull — a car rebuilt between sessions, or towed back and fixed — does.
    public int WheelsOff { get; private set; }
    public bool WheelOff(int index) => _wheelOff != null && index >= 0 && index < _wheelOff.Length && _wheelOff[index];

    [Header("Repair")]
    [Tooltip("Stick grey duct-tape strips over the bodywork wherever a repair (pit stop or crew) straightens it.")]
    public bool ductTapeOnRepair = true;

    [Header("Damage Severity → Handling")]
    [Tooltip("Accumulated damage per unit impact severity. Higher = a few hits cripple the car.")]
    public float damageAccrual = 0.18f;

    // 0..1 accumulated bodywork damage, read by PlayerVehicleController to spoil grip / top speed.
    public float DamageLevel { get; private set; }
    // Signed left/right damage bias (−1 = left side battered, +1 = right). Drives a steering pull.
    public float DamageBiasX { get; private set; }
    // 0..1 how dented the bodywork actually is: the mean fold of every panel that can fold, as a share of
    // how far it could go. Read off the mesh, so it is the denting you can see. DamageDragSparks reads it.
    public float DentAmount { get; private set; }
    // Where the bodywork is folded furthest — the lowest-hanging metal, which is what drags on the track.
    public Vector2 DragPointWorld =>
        _current != null && _deepest >= 0 && _deepest < _current.Length
            ? (Vector2)transform.TransformPoint(_current[_deepest])
            : (Vector2)transform.position;

    // The bodywork mesh as built and as it is now, in local space. DuctTapePatches rides its tape on these.
    public Vector3[] BaseVertices => _base;
    public Vector3[] CurrentVertices => _current;

    Mesh _mesh;
    Vector3[] _base;
    Vector3[] _current;
    Vector3[] _beforeRepair;
    DuctTapePatches _tape;
    float[] _deformWeight;
    // The mask actually in force: the authored one, else the series' painted cell. Resolved in Build so the
    // inspector field keeps saying what a person put there rather than what the game loaded.
    Texture2D _mask;
    // How much deeper this vertex folds than the flanks do. Kept apart from _deformWeight because that one
    // is a rigidity mask the crumple pass uses as a lerp factor, where anything over 1 overshoots.
    float[] _dentGain;
    float _biasAccum;
    // Per-vertex fold limit (maxDent x deform weight x end gain) and the vertex folded furthest, for DentAmount.
    float[] _dentLimit;
    int _deepest = -1;
    // Which hubs have lost their wheel (parallel to wheelHubs), and their local positions as built.
    bool[] _wheelOff;
    Vector2[] _hubLocal;

    // Scratch for one press: the displacement field, which vertices the press reached, and the buffers
    // BodyDeform smooths through. Allocated once in Build so an impact costs no garbage.
    Vector3[] _disp;
    bool[] _region;
    Vector3[] _dispScratch;
    bool[] _regionScratch;

    void Awake() { Build(); }

    public void Build()
    {
        if (sourceSprite == null) return;

        var mf = GetComponent<MeshFilter>();
        var mr = GetComponent<MeshRenderer>();
        if (material == null) material = BuildSpriteMaterial(sourceSprite);
        mr.sharedMaterial = material;
        mr.sortingLayerName = sortingLayer;
        mr.sortingOrder = sortingOrder;

        // Disable any SpriteRenderer on this object so only the mesh shows.
        var sr = GetComponent<SpriteRenderer>();
        if (sr != null) sr.enabled = false;

        _mask = ResolveMask();

        Vector2 size = sourceSprite.bounds.size;
        Vector2 min = -size * 0.5f;

        int vx = gridX + 1, vy = gridY + 1;
        _base = new Vector3[vx * vy];
        _deformWeight = new float[vx * vy];
        _dentGain = new float[vx * vy];
        var uvs = new Vector2[vx * vy];
        Rect uvRect = new Rect(
            sourceSprite.textureRect.x / sourceSprite.texture.width,
            sourceSprite.textureRect.y / sourceSprite.texture.height,
            sourceSprite.textureRect.width / sourceSprite.texture.width,
            sourceSprite.textureRect.height / sourceSprite.texture.height);

        for (int y = 0; y < vy; y++)
        {
            for (int x = 0; x < vx; x++)
            {
                float fx = x / (float)gridX, fy = y / (float)gridY;
                int idx = y * vx + x;
                _base[idx] = new Vector3(min.x + size.x * fx, min.y + size.y * fy, 0f);
                uvs[idx] = new Vector2(uvRect.x + uvRect.width * fx, uvRect.y + uvRect.height * fy);
                _deformWeight[idx] = ComputeDeformWeight(fx, fy);
                _dentGain[idx] = ComputeDentGain(fx);
            }
        }
        _dentLimit = new float[vx * vy];
        for (int i = 0; i < _dentLimit.Length; i++) _dentLimit[i] = maxDent * _deformWeight[i] * _dentGain[i];

        // Double-sided (12 indices/quad) so the car shows regardless of camera-facing / winding.
        var tris = new int[gridX * gridY * 12];
        int t = 0;
        for (int y = 0; y < gridY; y++)
        {
            for (int x = 0; x < gridX; x++)
            {
                int i0 = y * vx + x, i1 = i0 + 1, i2 = i0 + vx, i3 = i2 + 1;
                tris[t++] = i0; tris[t++] = i2; tris[t++] = i1;
                tris[t++] = i1; tris[t++] = i2; tris[t++] = i3;
                // reversed
                tris[t++] = i0; tris[t++] = i1; tris[t++] = i2;
                tris[t++] = i1; tris[t++] = i3; tris[t++] = i2;
            }
        }

        _current = (Vector3[])_base.Clone();
        _disp = new Vector3[_base.Length];
        _region = new bool[_base.Length];
        _dispScratch = new Vector3[_base.Length];
        _regionScratch = new bool[_base.Length];
        _mesh = new Mesh { name = "CarBodywork" };
        _mesh.vertices = _current;
        _mesh.uv = uvs;
        _mesh.triangles = tris;
        _mesh.RecalculateBounds();
        mf.sharedMesh = _mesh;
        RefreshDent();

        int hubs = wheelHubs != null ? wheelHubs.Length : 0;
        _hubLocal = new Vector2[hubs];
        _wheelOff = new bool[hubs];
        WheelsOff = 0;
        for (int i = 0; i < hubs; i++) _hubLocal[i] = WheelHubs.LocalPoint(wheelHubs[i], size);

        if (ductTapeOnRepair && Application.isPlaying)
        {
            if (_tape == null) _tape = GetComponent<DuctTapePatches>();
            if (_tape == null) _tape = gameObject.AddComponent<DuctTapePatches>();
        }
        if (_tape != null) _tape.Bind(this, sourceSprite, _base.Length);
    }

    // Hand the tape what this repair straightened: `before` is the mesh as it was, _current as it is now.
    void TapeRepair(Vector3[] before)
    {
        if (_tape == null || !ductTapeOnRepair || before == null || sourceSprite == null) return;
        Vector2 half = (Vector2)sourceSprite.bounds.size * 0.5f;
        float pixel = sourceSprite.pixelsPerUnit > 0f ? 1f / sourceSprite.pixelsPerUnit : 0.078125f;
        _tape.OnRepaired(_base, before, _current, half, pixel);
    }

    // Per-vertex deform weight, 0 = rigid, 1 = fully deformable. fx/fy are sprite-normalized [0,1].
    float ComputeDeformWeight(float fx, float fy)
    {
        if (!safetyCell) return 1f;

        if (_mask != null)
        {
            if (_mask.isReadable) return Mathf.Clamp01(_mask.GetPixelBilinear(fx, fy).grayscale);
            Debug.LogWarning($"VehicleDamage ({name}): safety-cell mask '{_mask.name}' is not Read/Write " +
                             "enabled — falling back to the shape it was painted from.", this);
            return SeriesSafetyCells.DeformAt(SeriesSafetyCells.ShapeOf(CellSeries), fx, fy);
        }

        // No mask painted yet: the same shape, worked out rather than read off a texture. So a series' cell
        // is the right shape whether or not anybody has run the mask builder, and running it later changes
        // the paint rather than switching the feature on.
        if (useSeriesMask) return SeriesSafetyCells.DeformAt(SeriesSafetyCells.ShapeOf(CellSeries), fx, fy);

        // Distance outside the centred cell, per axis, in sprite fractions.
        float dx = Mathf.Abs(fx - 0.5f) - CellLengthFrac * 0.5f;
        float dy = Mathf.Abs(fy - 0.5f) - CellAcrossFrac * 0.5f;
        float outside = Mathf.Max(dx, dy); // <= 0 inside the cell
        return Mathf.Clamp01(outside / coreFalloffFrac);
    }

    // Whose cell this car is built around: its own series when one is pinned on it (the spawner does that
    // for a field of somebody else's cars), otherwise the championship the player is entered in.
    Draftmaster.Weekend.RacingSeries CellSeries =>
        overrideSeries ? series : Draftmaster.Weekend.SeriesCatalog.PlayerSeries;

    Texture2D ResolveMask()
    {
        if (deformMask != null) return deformMask;
        if (!safetyCell || !useSeriesMask) return null;
        return SeriesSafetyCells.MaskFor(CellSeries);
    }

    // Extra fold depth toward the nose and the tail.
    //
    // `fx` is the length of the car, not `fy`: the liveries are 64x32, drawn lying along the texture's X
    // axis with the nose at x=0 (which is why the cars carry angleOffsetDeg 180). Both ends are the same
    // distance from the middle and get the same treatment — a shunt from behind creases the tail the way a
    // shunt into the back of somebody creases the bonnet.
    float ComputeDentGain(float fx)
    {
        if (endDentGain <= 1f || endZoneFrac <= 0f) return 1f;
        float fromEnd = Mathf.Min(fx, 1f - fx);                        // 0 at a tip, 0.5 in the middle
        float t = 1f - Mathf.Clamp01(fromEnd / endZoneFrac);           // 1 at a tip, 0 at the zone's edge
        return Mathf.Lerp(1f, endDentGain, t);
    }

    static Material BuildSpriteMaterial(Sprite sprite)
    {
        // Prefer URP unlit sprite shader; fall back to built-in sprite shader.
        Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
        if (sh == null) sh = Shader.Find("Sprites/Default");
        var mat = new Material(sh) { name = "CarBodywork (auto)" };
        if (sprite != null && sprite.texture != null)
        {
            if (mat.HasProperty("_MainTex")) mat.SetTexture("_MainTex", sprite.texture);
            if (mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", sprite.texture);
        }
        return mat;
    }

    // A hit with no body behind it — an authored dent, a kerb, a stone, anything that only knows where it
    // landed. Struck as a small hammer press `dentRadius` across rather than a crater centred on the point,
    // so even this leaves a flat-bottomed crease that folds one way.
    public void OnImpact(Vector2 worldPoint, Vector2 worldInward, float severity)
    {
        // dentRadius is authored in local units; the striker lives in world space.
        float scale = transform.TransformVector(Vector3.right).magnitude;
        OnImpact(BodyDeform.Striker.Point(worldPoint, worldInward, dentRadius * Mathf.Max(1e-4f, scale)), severity);
    }

    // The real one. The striker's body is driven into the bodywork by however far severity buys, and every
    // vertex left inside it is pushed back out along the contact normal — so the dent that is left behind is
    // the shape of what hit us, as wide as the face that actually touched, deep where it was deepest in.
    // Then the panel around it is dragged along, because bodywork is one sheet and metal does not shear
    // along the outline of the thing that hit it.
    public void OnImpact(in BodyDeform.Striker striker, float severity)
    {
        OnImpact(striker, severity, BodyDeform.RigidPartner);
    }

    // `share` is how much of this one contact THIS body absorbs. Both cars in a contact run this against
    // each other, so handing each of them the whole thing folds one impact's metal twice and opens a void
    // between two cars that are meant to be welded together. See BodyDeform.Share.
    public void OnImpact(in BodyDeform.Striker striker, float severity, float share)
    {
        if (_mesh == null || _base == null || _disp == null || severity < minSeverity) return;

        float damageMult = Mathf.Max(0f, TrackConditions.DamageMultiplier);
        share = Mathf.Clamp01(share) * damageMult;
        if (share <= 0f) return; // invulnerable bodywork — no dents, no damage, no bias

        // The press is measured in world metres (that is where the striker's body lives); the mesh lives in
        // this transform's local frame. Carrying one world unit through the transform gives both the local
        // fold direction and the scale between the two frames in one go.
        Vector3 localStep = transform.InverseTransformVector(new Vector3(striker.inward.x, striker.inward.y, 0f));
        if (localStep.sqrMagnitude < 1e-12f) return;
        float localToWorld = 1f / Mathf.Max(1e-4f, localStep.magnitude);

        // VIRTUAL intrusion, on top of however far the two bodies genuinely overlap. It exists for contacts
        // the solver has already pulled apart — a race, where the cars are ejected every step and there is
        // no real overlap left to read, so closing speed has to buy the fold instead. Where two bodies stay
        // inside each other on purpose this should be zero and the real burial does the work; anything more
        // folds metal nothing is occupying and pushes the two panels apart by exactly that much.
        //
        // dentStrength stays in the LOCAL units it has always been authored in, so every tuned value in the
        // project keeps meaning what it did.
        float press = dentStrength * Mathf.Clamp01(severity) * damageMult * localToWorld;

        System.Array.Clear(_region, 0, _region.Length);
        for (int i = 0; i < _current.Length; i++) _disp[i] = _current[i] - _base[i];

        bool changed = false;
        float biasNum = 0f, biasDen = 0f;

        // The fold is a TARGET, not an increment, and it is measured against where the panel started.
        //
        // Probing the already-folded position and adding to it converges on the wrong answer: each press
        // reads the intrusion that is LEFT and folds a share of that, so press the same contact enough times
        // and the shares wash out — the panel ends up fully conformed to the other car's silhouette however
        // the split was set. Which is what a crush window does: it presses every frame for half a second.
        // Measuring from the base position instead makes a press idempotent, so holding two cars together
        // deepens the fold only as far as they are actually inside each other.
        Vector3 foldDir = localStep.normalized;
        float worldToLocal = localStep.magnitude;   // local units per world metre

        // How much of the ends' extra depth this hit has earned. Light and medium hits fold the nose like a
        // flank; only a heavy one collapses it. See BodyDeform.EndYield.
        float endBoost = BodyDeform.EndYield(Mathf.Clamp01(severity), endYieldSeverity);

        for (int i = 0; i < _current.Length; i++)
        {
            float weight = _deformWeight != null ? _deformWeight[i] : 1f;
            if (weight <= 0f) continue; // rigid core shell — never bends

            // A soft end is driven further by the VIRTUAL press only. The real burial is split by the
            // caller's share, which already favours the softer panel — multiplying that as well would fold
            // more metal than the two cars occupy, and the surplus is a gap between them.
            float gain = Mathf.Lerp(1f, _dentGain != null ? _dentGain[i] : 1f, endBoost);

            Vector2 world = transform.TransformPoint(_base[i]);
            float t = BodyDeform.Intrusion(striker, world, press * gain);
            if (t <= 0f) continue;

            // Our share of the intrusion, in local units. Anything an earlier hit already folded deeper
            // along this line stays — damage accumulates, it just doesn't accumulate against itself.
            float target = t * share * weight * worldToLocal;
            float already = Vector3.Dot(_disp[i], foldDir);
            if (target <= already) continue;

            _disp[i] += foldDir * (target - already);
            _region[i] = true;
            changed = true;

            // Which side of the car took it, weighted by how hard — drives the steering pull.
            biasNum += _base[i].x * t;
            biasDen += t;
        }

        if (!changed) return;

        // Buckle the surrounding panel, then commit, clamping each vertex's total set from base.
        BodyDeform.Dilate(_region, gridX + 1, gridY + 1, ref _regionScratch);
        BodyDeform.Crumple(_disp, gridX + 1, gridY + 1, _deformWeight, _region,
                           crumpleSpread, crumplePasses, ref _dispScratch);

        // Where the metal moved, weighted by how far, so Dented can say where the bits come off.
        Vector3 movedAt = Vector3.zero;
        float movedSum = 0f;
        for (int i = 0; i < _current.Length; i++)
        {
            if (!_region[i]) continue;
            float weight = _deformWeight != null ? _deformWeight[i] : 1f;
            float gain = _dentGain != null ? _dentGain[i] : 1f;
            Vector3 fromBase = _disp[i];
            // The cell's zero here is what actually holds the tub square: a vertex with no weight has no
            // room to move however hard the panel around it is dragged by the crumple pass.
            float vertexMaxDent = maxDent * weight * gain;
            if (fromBase.magnitude > vertexMaxDent) fromBase = fromBase.normalized * vertexMaxDent;
            Vector3 next = _base[i] + fromBase;
            float moved = (next - _current[i]).magnitude;
            movedAt += next * moved;
            movedSum += moved;
            _current[i] = next;
        }

        PerfLog.Dents++;
        float dentBefore = DentAmount;
        _mesh.vertices = _current;
        _mesh.RecalculateBounds();
        RefreshDent();
        BodyChanged?.Invoke();
        if (movedSum > 1e-6f && DentAmount > dentBefore)
            Dented?.Invoke(transform.TransformPoint(movedAt / movedSum), DentAmount - dentBefore);

        // Accumulate a 0..1 damage level + a left/right bias (from where the fold landed) for handling effects.
        // No more than the metal it folded shows (BodyDamage).
        DamageLevel = Mathf.Clamp01(DamageLevel + BodyDamage.Gain(severity, damageAccrual * TrackConditions.DamageMultiplier, DentAmount - dentBefore));
        if (biasDen > 1e-6f) _biasAccum += (biasNum / biasDen) * Mathf.Clamp01(severity);
        DamageBiasX = Mathf.Clamp(_biasAccum, -1f, 1f);

        CheckWheels(severity, share, striker.shape);
    }

    // Any hub the folded outline no longer covers has lost its wheel. Latched until RepairFull.
    void CheckWheels(float severity, float share, BodyDeform.Shape by)
    {
        if (_hubLocal == null || _wheelOff == null || _current == null) return;
        int vx = gridX + 1, vy = gridY + 1;
        for (int i = 0; i < _hubLocal.Length; i++)
        {
            if (_wheelOff[i] || !WheelHubs.Exposed(_hubLocal[i], _current, vx, vy)) continue;
            _wheelOff[i] = true;
            WheelsOff++;
            Vector2 world = transform.TransformPoint(_hubLocal[i]);
            if (Application.isPlaying)
                Debug.Log($"[Damage] {transform.root.name} lost its {WheelHubs.Name(i)} wheel " +
                          $"(damage {DamageLevel:0.00}, {WheelsOff} off; hit severity {severity:0.00}, share {share:0.00}, by {by})");
            WheelLost?.Invoke(i, world);
        }
    }

    // The hubs, so they can be seen and checked against the art: green while the wheel is on, red once it is off.
    void OnDrawGizmosSelected()
    {
        if (wheelHubs == null || sourceSprite == null) return;
        Vector2 size = sourceSprite.bounds.size;
        float r = Mathf.Max(0.05f, size.y * 0.04f);
        for (int i = 0; i < wheelHubs.Length; i++)
        {
            Gizmos.color = WheelOff(i) ? Color.red : Color.green;
            Vector3 world = transform.TransformPoint(WheelHubs.LocalPoint(wheelHubs[i], size));
            Gizmos.DrawWireSphere(world, r * transform.lossyScale.x);
        }
    }

    // Beat a fraction of the damage out of the panels: the crew working on a car, at a stop (PitBodyRepair) or
    // after a tow (PitCrewRepair). It hands the car back a bit better than it was, so it can be called over
    // and over with a small amount and the body straightens as you watch.
    //
    // Every vertex is pulled toward where it started by the same fraction, which is what makes the panel
    // come back in one piece rather than in the order the dents landed. `amount01` of 1 is RepairFull.
    public void Repair(float amount01)
    {
        if (_base == null || _mesh == null || _current == null) return;
        float t = Mathf.Clamp01(amount01);
        if (t <= 0f) return;
        if (t >= 1f || DamageLevel <= 0.001f) { RepairFull(); return; }

        if (_tape != null)
        {
            if (_beforeRepair == null || _beforeRepair.Length != _current.Length) _beforeRepair = new Vector3[_current.Length];
            System.Array.Copy(_current, _beforeRepair, _current.Length);
        }
        for (int i = 0; i < _current.Length; i++)
            _current[i] = Vector3.Lerp(_current[i], _base[i], t);
        TapeRepair(_beforeRepair);

        _mesh.vertices = _current;
        _mesh.RecalculateBounds();
        RefreshDent();

        DamageLevel = Mathf.Max(0f, DamageLevel * (1f - t));
        _biasAccum *= 1f - t;
        DamageBiasX = Mathf.Clamp(_biasAccum, -1f, 1f);
        if (DamageLevel <= 0.001f) RepairFull();
        else BodyChanged?.Invoke();
    }

    // How readily the bodywork nearest `worldPoint` gives way in a hit of this severity: 0 on the rigid tub,
    // 1 on a plain panel, up to endDentGain at a crumpling end once the hit is hard enough to collapse it.
    // Both cars in a contact read this so they can split the overlap by it — see BodyDeform.Share.
    public float ComplianceAt(Vector2 worldPoint, float severity)
    {
        if (_base == null || _deformWeight == null) return 1f;
        Vector3 local = transform.InverseTransformPoint(worldPoint);
        int best = 0;
        float bestD = float.PositiveInfinity;
        for (int i = 0; i < _base.Length; i++)
        {
            float d = ((Vector2)(_base[i] - local)).sqrMagnitude;
            if (d < bestD) { bestD = d; best = i; }
        }
        float endBoost = BodyDeform.EndYield(Mathf.Clamp01(severity), endYieldSeverity);
        float gain = Mathf.Lerp(1f, _dentGain != null ? _dentGain[best] : 1f, endBoost);
        return _deformWeight[best] * gain;
    }

    // How far the nose and the tail have been folded back along `worldForward`, in world metres (0 = as
    // built). Each end is the mean of its outermost column of vertices, so a corner clipped off one side
    // counts for less than the whole front pushed in — the box that follows this is one straight edge, and
    // a mean keeps it between the crushed corner and the one still standing.
    public void EndCrush(Vector2 worldForward, out float front, out float rear)
    {
        front = rear = 0f;
        if (_base == null || _current == null || worldForward.sqrMagnitude < 1e-8f) return;
        Vector3 fwd = worldForward.normalized;

        int vx = gridX + 1, vy = gridY + 1;
        Vector3 moved0 = Vector3.zero, movedN = Vector3.zero, base0 = Vector3.zero, baseN = Vector3.zero;
        for (int y = 0; y < vy; y++)
        {
            int i0 = y * vx, iN = y * vx + gridX;
            moved0 += _current[i0] - _base[i0];
            movedN += _current[iN] - _base[iN];
            base0 += _base[i0];
            baseN += _base[iN];
        }

        // Which column is the nose is read off the transform rather than assumed: the liveries lie nose at
        // sprite x=0, but the car's own rotation offset is what decides where that ends up.
        float along0 = Vector3.Dot(transform.TransformVector(base0 / vy), fwd);
        float alongN = Vector3.Dot(transform.TransformVector(baseN / vy), fwd);
        float d0 = Vector3.Dot(transform.TransformVector(moved0 / vy), fwd);
        float dN = Vector3.Dot(transform.TransformVector(movedN / vy), fwd);

        if (along0 >= alongN) { front = Mathf.Max(0f, -d0); rear = Mathf.Max(0f, dN); }
        else                  { front = Mathf.Max(0f, -dN); rear = Mathf.Max(0f, d0); }

        // The roll cage doesn't fold, so neither end can come back past it - whatever the mesh's soft band let
        // the end columns do. Column 0 is the nose of the livery.
        if (safetyCell && deformMask == null && useSeriesMask)
        {
            SeriesSafetyCells.EndRoom(SeriesSafetyCells.ShapeOf(CellSeries), out float noseRoom, out float tailRoom);
            float lengthWorld = Mathf.Abs(alongN - along0);
            float roomCol0 = noseRoom * lengthWorld, roomColN = tailRoom * lengthWorld;
            if (along0 >= alongN) { front = Mathf.Min(front, roomCol0); rear = Mathf.Min(rear, roomColN); }
            else                  { front = Mathf.Min(front, roomColN); rear = Mathf.Min(rear, roomCol0); }
        }
    }

    void RefreshDent()
    {
        DentAmount = DamageDrag.DentAmount(_base, _current, _dentLimit, out _deepest);
    }

    public void RepairFull()
    {
        if (_base == null || _mesh == null) return;
        Vector3[] before = _current;
        _current = (Vector3[])_base.Clone();
        TapeRepair(before);
        _mesh.vertices = _current;
        _mesh.RecalculateBounds();
        RefreshDent();
        DamageLevel = 0f;
        DamageBiasX = 0f;
        _biasAccum = 0f;
        // Rebuilt whole: new hubs, wheels back on.
        if (_wheelOff != null) System.Array.Clear(_wheelOff, 0, _wheelOff.Length);
        WheelsOff = 0;
        BodyChanged?.Invoke();
    }
}
