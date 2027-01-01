using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// Builds one PitCrewBox (5 members + the sign man) at every pit box, fitting them to the shared PitLane
// geometry that GridSpawner publishes. Drop this on an empty GameObject in the race scene and point it at the
// TrackBuilder.
//
// Members are paper-doll NPCs (NPCLayeredAppearance, same look as the paddock crowd). Four wheel men work the
// car two to a corner — the pair of wheels furthest from the paddock first and then, once those are on, round the
// car for the other pair, the way a NASCAR stop runs (PitCrewBox drives that sequence) — with one fueller at the left
// rear; a sixth man stands off the nose working the stop/go board (see PitCrewSignMan). Supply the wheel /
// fuel-can / sign sprites they hold. Anything left unassigned falls back to a coloured placeholder so the
// scene is visible before the art exists.
public class PitCrewSpawner : MonoBehaviour
{
    [Header("Refs")]
    [Tooltip("Track whose pit lane the boxes sit on. Auto-found if null.")]
    public TrackBuilder track;
    [Tooltip("Paper-doll outfit library for the crew. If null, members are coloured placeholders.")]
    public NPCPartLibrary crewLibrary;

    [Header("Held gear (you model these)")]
    [Tooltip("Sprite each of the four wheel men holds. Placeholder built if null.")]
    public Sprite wheelSprite;
    [Tooltip("Sprite the fueller holds. Placeholder built if null.")]
    public Sprite fuelCanSprite;
    public float gearScale = 1f;

    [Header("Stop/go sign")]
    [Tooltip("Put a sign man on every box: the one holding the board over the car's nose, down as it arrives and up when the crew are done.")]
    public bool spawnSignMan = true;
    [Tooltip("The board as the driver sees it on the way in. Draw it pole-DOWN (the hand end at the bottom of the sprite, the board at the top) — it is pivoted at the hand and scaled along its length to swing. Placeholder built if null.")]
    public Sprite stopSignSprite;
    [Tooltip("The same board flipped to GO, drawn the same way round. Placeholder built if null.")]
    public Sprite goSignSprite;
    [Tooltip("Full reach (m) of the sign at scale 1: hand to the far edge of the board. Wants to span the gap from where he stands to over the car's nose.")]
    public float signReachM = 2.4f;
    public float signScale = 1f;
    [Tooltip("How far ahead of the front wheel station the sign man stands (m).")]
    public float signStandoff = 1.9f;
    [Tooltip("How far off the car's centreline he stands, as a fraction of the wheel station lateral. Signed with Wall Side, so he keeps the crew's side of the box.")]
    public float signLateralFrac = 0.6f;

    [Header("Layout")]
    [Tooltip("0 = one crew per race car (PitLane.BoxCount). Otherwise spawn this many boxes.")]
    public int boxCount = 0;
    [Tooltip("Sign of the pit-wall side the crew stand on. Flip to -1 if they end up on the racing side.")]
    public float wallSide = 1f;
    [Tooltip("Uniform scale per crew member. Placeholders are already built ~1.4m tall, so leave at 1. If you assign a tiny paper-doll library (e.g. 8px art), bump this up to reach roughly person height.")]
    public float memberScale = 1f;
    [Tooltip("Lateral distance (m) from the PARKED CAR to the standby line on the wall. Must clear a car half-width or the crew stand inside their own car.")]
    public float standbyLateral = 4.6f;

    [Header("Pit box stands")]
    [Tooltip("Build the team's pit box — the cart on the wall the crew chief sits on — over every box, " +
             "painted in that car's colours (CarColours). See PitBoxStand.")]
    public bool spawnStands = true;
    [Tooltip("How far past the PARKED CAR (m) the stand sits. Measured from the car rather than from the " +
             "lane centre, because the car is what it has to be behind: a stand a fixed distance off the " +
             "centreline lands between the car and the racing surface whenever the box lane is wide.")]
    public float standBeyondCar = 3.4f;
    [Tooltip("Put the stands on the PADDOCK side of the boxes — behind the wall, away from the racing " +
             "surface, which is where a real one sits. The side is taken from the paddock itself " +
             "(PaddockSpawner.TryGetArea), so it is right at every track whichever way its pit lane runs. " +
             "Off = follow Wall Side instead, like the crew.")]
    public bool standsOnPaddockSide = true;
    [Tooltip("Half the car length the wheel stations straddle (m).")]
    public float wheelLongitudinal = 1.8f;
    [Tooltip("Lateral offset (m) of a wheel station from the box centre.")]
    public float wheelLateral = 1.2f;
    [Tooltip("Gap (m) along the car between the two men sharing a corner: the changer on the wheel and the carrier a step further out towards the bumper.")]
    public float carrierOffset = 0.7f;

    [Tooltip("World height a paper-doll member is normalised to, whatever the library's pixel size. memberScale multiplies on top. Default matches the on-foot player (an 8px frame at 100 PPU drawn at scale 8), so crew read as the same size as everyone else on foot — the world is metric for cars but the people are drawn smaller than 1:1.")]
    public float memberHeightM = OnFootPersonHeight;

    // On-foot characters (player, paddock NPCs, autograph fans) all render to one figure, so generated
    // crew match the player instead of towering over them. The 8px-tall walk frame drawn at the project
    // standard is 8 / 12.8 = 0.625m -- which is right for a person seen from above beside a 5m car, and
    // replaces the old hand-set 0.64 that was 2.3% off the grid the rest of the art sits on.
    public const float OnFootPersonHeight = 8f / PixelArt.PixelsPerMetre;

    [Header("Sorting")]
    public string sortingLayerName = "Vehicles";
    [Tooltip("Crew draw above the cars (car sorting order is ~5).")]
    public int baseSortingOrder = 8;

    Material _unlit;
    Sprite _stopFallback, _goFallback;

    Transform _boxes;
    int _builtFor = -1;
    // The ladder the crews were built against (exit gap, spacing, park lateral). PitLane is static, so it
    // outlives the scene: the race before this one leaves its ladder Configured, the crews get built off it
    // at once, and when this scene's GridSpawner republishes the same box COUNT on the other side of pit road
    // (or at another spacing) the count alone said nothing had changed - crews stood across the lane from
    // their boxes. The shape has to match as well.
    Vector3 _builtGeometry;

    static Vector3 Geometry() => new Vector3(PitLane.ExitGap, PitLane.Spacing, PitLane.ParkLateral);
    // The one build in flight. Start's build waits for PitLane to be configured, and the Changed event that
    // configuring raises started a second; both then built a full set of crews, the second destroying the
    // first's — so only ever one runs.
    Coroutine _spawning;

    void Start()
    {
        PitLane.Changed += OnPitLaneChanged;
        Respawn();
    }

    void OnDestroy() => PitLane.Changed -= OnPitLaneChanged;

    // The ladder changed under us: a championship came out, or the one that was out has gone away.
    //
    // A weekend hands pit road over several times inside one scene load — the Trucks practise, the paddock
    // goes quiet, the National cars come out — and the crews are per box, per car. Built once at Start they
    // were the wrong count for every field but the first, and dressed in the colours of whoever happened to
    // be in the box when the ten-second window ran out.
    void OnPitLaneChanged()
    {
        if (!isActiveAndEnabled) return;
        int want = boxCount > 0 ? boxCount : (PitLane.Configured ? PitLane.BoxCount : 0);
        if (want == _builtFor && (!PitLane.Configured || Geometry() == _builtGeometry)) return;

        if (_spawning != null) { StopCoroutine(_spawning); _spawning = null; }
        Clear();
        if (want > 0) Respawn();
    }

    void Respawn()
    {
        if (_spawning != null) StopCoroutine(_spawning);
        _spawning = StartCoroutine(SpawnWhenReady());
    }

    void Clear()
    {
        if (_boxes != null) Destroy(_boxes.gameObject);
        _boxes = null;
        _builtFor = -1;
    }

    IEnumerator SpawnWhenReady()
    {
        if (track == null) track = FindFirstObjectByType<TrackBuilder>();
        // Same paper-doll library as the paddock crowd unless one is wired in the scene. Keeps the crew
        // as real walking NPCs without a serialized scene reference.
        if (crewLibrary == null) crewLibrary = Resources.Load<NPCPartLibrary>("NPC/NPCPartLibrary");
        // Wait for GridSpawner to fit the boxes to the lane and for the pit mesh to exist.
        float timeout = 10f;
        while (timeout > 0f && (track == null || !PitLane.Configured))
        {
            if (track == null) track = FindFirstObjectByType<TrackBuilder>();
            timeout -= Time.deltaTime;
            yield return null;
        }
        if (track == null || track.track == null || !track.track.hasPitLane) yield break;

        var pit = track.SamplePitCenterline();
        if (pit.Count < 2) yield break;
        float pitLength = pit[pit.Count - 1].distance;
        if (pitLength <= 0f) yield break;

        // No field, no crews. Pit road between sessions is empty tarmac; the crews arrive with the cars.
        if (boxCount <= 0 && !PitLane.Configured) yield break;

        int count = boxCount > 0 ? boxCount : PitLane.BoxCount;
        Clear();
        var root = new GameObject("PitCrews").transform;
        root.SetParent(transform, false);
        _boxes = root;
        _builtFor = count;
        _builtGeometry = Geometry();

        // Unconfigured fallback spreads the boxes inside the grey box-lane strip (not the full lane —
        // that would drop boxes on the entry/exit ramps outside the grey surface).
        float fallbackTo = track.HasPitBoxLane ? track.PitBoxLaneTo(pitLength) : pitLength;
        float fallbackFrom = track.HasPitBoxLane ? track.PitBoxLaneFrom(pitLength) : 0f;
        for (int idx = 0; idx < count; idx++)
        {
            float boxDist = PitLane.Configured ? PitLane.BoxDistance(idx, pitLength)
                                               : Mathf.Lerp(fallbackTo, fallbackFrom, (idx + 0.5f) / count);
            BuildBox(root, idx, boxDist, pit);
        }
    }

    // Box index a lone crew is registered under — well clear of any real grid slot, so PitCrewRegistry.ForBox
    // for a car never lands on it.
    public const int LoneBoxIndex = 9000;

    // One crew box on its own, for a stop made with no field out: the pit-stop challenge runs between
    // sessions, when pit road is empty and SpawnWhenReady has built nothing. Same crew, gear and stand a race
    // box has, built over the given distance down the lane. The caller owns it and destroys it when done.
    // Null when the track has no pit lane to put it on.
    public PitCrewBox BuildLoneBox(float boxDist)
    {
        if (track == null) track = FindFirstObjectByType<TrackBuilder>();
        if (track == null || track.track == null || !track.track.hasPitLane) return null;
        if (crewLibrary == null) crewLibrary = Resources.Load<NPCPartLibrary>("NPC/NPCPartLibrary");

        var pit = track.SamplePitCenterline();
        if (pit.Count < 2) return null;

        var root = new GameObject("PitCrewLone").transform;
        root.SetParent(transform, false);
        BuildBox(root, LoneBoxIndex, boxDist, pit);
        var box = root.GetComponentInChildren<PitCrewBox>();
        if (box == null) Destroy(root.gameObject);
        return box;
    }

    // Signed lateral offset (m) of the parked box lane from the pit centreline — where the car actually
    // stops, and so where the whole crew box is built.
    //
    // PitLane is published by GridSpawner, which only runs when a field is spawned. A practice session has
    // no grid, so PitLane was left unconfigured and this read 0: the box was built on the pit centreline,
    // ~8 m off the car at Watkins Glen, and every station in it — crew, standby line, the stand — was
    // measured from the wrong place. The track itself knows the answer whether or not a race is being run,
    // so fall through to it rather than to zero.
    float ParkLateral()
    {
        if (PitLane.Configured && !Mathf.Approximately(PitLane.ParkLateral, 0f)) return PitLane.ParkLateral;
        return track != null && track.HasPitBoxLane ? track.PitBoxLaneCenterLateral : 0f;
    }

    // Where the stand goes across the box, in the box's own local X.
    //
    // The box origin is the parked car, so this is simply how far past the car the stand sits: out beyond
    // it on the paddock side, away from the racing surface, which is where a real one is. It used to be
    // measured from the lane centre and add the car's own offset back on, which put it between the car and
    // the racing line at any track whose box lane was not configured.
    float StandLateral(float paddockSign, float crewSign) =>
        standBeyondCar * (standsOnPaddockSide ? paddockSign : crewSign);

    // Which way is the paddock, in a pit box's own local X? +1 = the box's wall side, -1 = the other one.
    // Falls back to the crew's side when a track has no paddock to read (nothing else to go on, and being
    // beside the crew is a better wrong answer than being out on the racing line).
    // The stand goes on this side, and the crew change the tyres on the other side first.
    float PaddockSideSign(Transform box, float fallbackSign)
    {
        if (!PaddockSpawner.TryGetArea(out _, out _, out Vector3 outward, out _, out _)) return fallbackSign;
        if (outward.sqrMagnitude < 1e-4f) return fallbackSign;

        float dot = Vector3.Dot(outward.normalized, box.right);
        if (Mathf.Abs(dot) < 1e-3f) return fallbackSign;   // paddock is straight up the lane: no side to pick
        return Mathf.Sign(dot);
    }

    void BuildBox(Transform root, int idx, float boxDist, List<TrackBuilder.Sample> pit)
    {
        var s = track.SamplePitAt(boxDist, pit);
        // On the parked car, not on the lane centre. Every station in the box (the four wheel men, the
        // fueller, the sign man, the standby line, the stand) is expressed as an offset from the box origin
        // in car-sized numbers — wheelLateral is 1.2 m, half a car — so the origin has to BE the car. Built
        // on the centreline instead, the whole box sat a lane's width off the thing it works on. Same
        // centre GridSpawner parks cars on and PlayerPitBoxMarker draws the box over.
        Vector2 centre = s.position + s.normal * ParkLateral();
        Vector3 worldPos = track.transform.TransformPoint(new Vector3(centre.x, centre.y, 0f));
        worldPos.z = -0.1f; // toward the camera so crew draw in front of the pit tarmac
        Vector3 tangent = track.transform.TransformDirection(new Vector3(s.tangent.x, s.tangent.y, 0f)).normalized;

        // Box frame: local +Y runs along the lane (= car forward), local +X points to the wall side.
        float tangAng = Mathf.Atan2(tangent.y, tangent.x) * Mathf.Rad2Deg;
        var boxGo = new GameObject($"PitCrewBox_{idx}");
        boxGo.transform.SetParent(root, false);
        boxGo.transform.position = worldPos;
        boxGo.transform.rotation = Quaternion.Euler(0f, 0f, tangAng - 90f); // up = tangent

        // wallSide is relative to the box lane (+1 = the boxes' side); the track says which side that is.
        float wallSideSign = Mathf.Sign(wallSide == 0f ? 1f : wallSide) * (track != null ? track.PitBoxSide : 1f);

        var box = boxGo.AddComponent<PitCrewBox>();
        box.wheelLongitudinal = wheelLongitudinal;
        box.wheelLateral = wheelLateral;
        box.carrierOffset = carrierOffset;
        box.signStandoff = signStandoff;
        box.signLateralFrac = signLateralFrac * wallSideSign;
        // The crew open a stop on the side away from this, so the order flips between an anti-clockwise oval
        // (right side first) and a clockwise track such as Watkins Glen (left side first).
        float paddockSign = PaddockSideSign(boxGo.transform, wallSideSign);
        box.paddockSide = paddockSign;
        box.Configure(idx);

        // The team's own pit box, behind the boxes on the paddock side: the one thing on pit road painted
        // in the car's colours, so a glance down the lane says whose box is whose.
        //
        // Which side that is cannot be assumed from `wallSide` — that is where the CREW stand, over the
        // wall next to the car. The stand belongs on the far side of them, away from the racing surface,
        // and which way that points depends on which hand the pit lane runs. The paddock already knows:
        // PaddockSpawner picks its own side by probing which way leads away from the track, and everything
        // else in the paddock is placed in that frame.
        if (spawnStands) PitBoxStand.Build(boxGo.transform, idx, StandLateral(paddockSign, wallSideSign), -0.02f);

        // Five stations: the four wheel men on the side away from the paddock, two to a corner, plus the fueller
        // at the left rear where the filler is. x is lateral, y is along the lane; a car parked nose-up the
        // lane has its right-hand side towards box +X whichever side of it the crew's wall happens to be.
        // Only the opening layout — the box re-measures every station off the car that actually turns up,
        // and moves the wheel men round to the other side part way through the stop.
        float wl = wallSideSign;
        float firstX = -paddockSign * wheelLateral;
        var work = new[]
        {
            new Vector3(firstX,  wheelLongitudinal, 0f),                 // front, changer
            new Vector3(firstX, -wheelLongitudinal, 0f),                 // rear, changer
            new Vector3(firstX,  wheelLongitudinal + carrierOffset, 0f), // front, carrier
            new Vector3(firstX, -wheelLongitudinal - carrierOffset, 0f), // rear, carrier
            new Vector3(-wheelLateral, -wheelLongitudinal - 1.0f, 0f),   // fueller, left rear
        };
        // Standby: lined up along the wall, a step past the car on the crew's side. Measured from the car
        // now that the box origin is the car — the old clamp pushed this out by the car's own lane offset
        // as well, which was right when the origin was the lane centre and double-counts now.
        float sx = standbyLateral * wl;
        var standby = new[]
        {
            new Vector3(sx,  2.4f, 0f),
            new Vector3(sx,  1.2f, 0f),
            new Vector3(sx,  0.0f, 0f),
            new Vector3(sx, -1.2f, 0f),
            new Vector3(sx, -2.6f, 0f),
        };

        for (int m = 0; m < 5; m++)
        {
            var role = m == 4 ? CrewRole.Fueller : CrewRole.WheelMan;
            box.AddMember(BuildMember(boxGo.transform, standby[m], work[m], role, idx * 6 + m, out _));
        }

        // The sign man: off the nose of the box, and first in the line on the wall so he can get out there
        // ahead of the others without walking through them.
        if (spawnSignMan)
        {
            var signWork = new Vector3(wheelLateral * signLateralFrac * wl, wheelLongitudinal + signStandoff, 0f);
            var signStandby = new Vector3(sx, 3.8f, 0f);
            var member = BuildMember(boxGo.transform, signStandby, signWork, CrewRole.SignMan, idx * 6 + 5, out var board);
            var man = member.gameObject.AddComponent<PitCrewSignMan>();
            man.Init(board, StopSign(), GoSign());
            box.SetSignMan(man);
        }
    }

    enum CrewRole { WheelMan, Fueller, SignMan }

    // One crew member and the thing in their hands. `gear` comes back out because the sign man animates his
    // (it is the board), where a wheel or a can is only ever shown or hidden.
    PitCrewMember BuildMember(Transform parent, Vector3 standby, Vector3 work, CrewRole role, int seed, out SpriteRenderer gear)
    {
        bool fueller = role == CrewRole.Fueller;
        bool signMan = role == CrewRole.SignMan;
        var go = new GameObject(signMan ? "SignMan" : fueller ? "Fueller" : "WheelMan");
        go.transform.SetParent(parent, false);
        go.transform.localScale = Vector3.one * memberScale;

        var member = go.AddComponent<PitCrewMember>();

        // Appearance: paper-doll if a library exists, else a coloured blob.
        NPCLayeredAppearance appearance = null;
        var layered = go.AddComponent<NPCLayeredAppearance>();
        layered.library = crewLibrary;
        layered.layerMaterial = UnlitSprite();
        layered.sortingLayerName = sortingLayerName;
        layered.baseSortingOrder = baseSortingOrder;
        // A paper-doll frame is frameHeight/pixelsPerUnit metres tall at scale 1 — normalise the member to
        // memberHeightM whatever the library's pixel size, so tiny sheets don't spawn ant-sized crew.
        float bodyScale = 1f;
        if (crewLibrary != null && layered.Build(seed))
        {
            appearance = layered;
            float frameWorldH = Mathf.Max(0.01f, crewLibrary.frameHeight / Mathf.Max(1f, crewLibrary.pixelsPerUnit));
            bodyScale = memberHeightM / frameWorldH;
            go.transform.localScale = Vector3.one * memberScale * bodyScale;
        }
        else
        {
            Destroy(layered);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = Placeholder(signMan ? new Color(0.95f, 0.9f, 0.35f)
                                            : fueller ? new Color(0.95f, 0.55f, 0.15f)
                                                      : new Color(0.2f, 0.5f, 0.95f), memberHeightM);
            sr.sharedMaterial = UnlitSprite();
            sr.sortingLayerName = sortingLayerName;
            sr.sortingOrder = baseSortingOrder;
        }

        // Held gear, shown only while servicing. The gear sprites are metric (sized in world units at
        // scale 1), so divide the body normalisation back out of this child's scale and offset.
        // Placeholder gear is sized off the member so it stays in proportion if memberHeightM is retuned.
        //
        // The sign is the exception: it is pivoted at his hands and points where he faces, so it takes no
        // offset and is turned to run along the walk art's forward (-Y). Its sprite and length are then
        // PitCrewSignMan's business — it swings the board out and back along that axis.
        var itemGo = new GameObject(signMan ? "Sign" : "Gear");
        itemGo.transform.SetParent(go.transform, false);
        itemGo.transform.localPosition = signMan ? Vector3.zero : new Vector3(0f, memberHeightM * 0.15f, 0f) / bodyScale;
        itemGo.transform.localRotation = signMan ? Quaternion.Euler(0f, 0f, 180f) : Quaternion.identity;
        itemGo.transform.localScale = Vector3.one * (signMan ? signScale : gearScale) / bodyScale;
        var item = itemGo.AddComponent<SpriteRenderer>();
        if (!signMan)
            item.sprite = fueller
                ? (fuelCanSprite != null ? fuelCanSprite : Placeholder(new Color(0.85f, 0.2f, 0.15f), memberHeightM * 0.45f))
                : (wheelSprite != null ? wheelSprite : Placeholder(new Color(0.1f, 0.1f, 0.1f), memberHeightM * 0.38f));
        item.sharedMaterial = UnlitSprite();
        item.sortingLayerName = sortingLayerName;
        item.sortingOrder = baseSortingOrder + (signMan ? 8 : 6); // gear in front of the member; the board over the car
        item.enabled = false;                     // Init turns it on — crew always hold their gear

        // A wheel man lets go of his wheel once it is fitted, and is handed a fresh one when the crew go
        // round the car for the other side; a fueller and the sign man hold what they came out with for the
        // whole stop. The sign man also works square to the car, because the thing he is holding points
        // wherever he is looking.
        member.faceCarWhenWorking = signMan;
        member.Init(standby, work, appearance, item, keepsGear: fueller || signMan);
        gear = item;
        return member;
    }

    // Both faces of the board, built once and shared by every box — unlike the wheels and cans, these two
    // are identical on all forty of them.
    Sprite StopSign()
    {
        if (stopSignSprite != null) return stopSignSprite;
        if (_stopFallback == null) _stopFallback = SignPlaceholder(new Color(0.85f, 0.13f, 0.13f), signReachM);
        return _stopFallback;
    }

    Sprite GoSign()
    {
        if (goSignSprite != null) return goSignSprite;
        if (_goFallback == null) _goFallback = SignPlaceholder(new Color(0.20f, 0.80f, 0.30f), signReachM);
        return _goFallback;
    }

    // Placeholder lollipop: a pale pole with a coloured board on the end, pivoted at the HAND (bottom
    // centre) so scaling its length swings the board out from the man instead of stretching it in place.
    // `metres` is the full reach, hand to the far edge of the board, at scale 1.
    static Sprite SignPlaceholder(Color board, float metres)
    {
        const int w = 16, h = 64;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        var px = new Color32[w * h];
        var pole = (Color32)new Color(0.88f, 0.88f, 0.90f);
        var clear = new Color32(0, 0, 0, 0);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                bool onBoard = y >= h * 0.58f && y < h - 2 && x >= 1 && x < w - 1;
                bool onPole = !onBoard && y < h * 0.62f && x >= w / 2 - 1 && x <= w / 2;
                px[y * w + x] = onBoard ? (Color32)board : onPole ? pole : clear;
            }
        tex.SetPixels32(px); tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0f), h / Mathf.Max(0.05f, metres));
    }

    Material UnlitSprite()
    {
        if (_unlit != null) return _unlit;
        Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
        if (sh == null) sh = Shader.Find("Sprites/Default");
        _unlit = new Material(sh);
        return _unlit;
    }

    // Builds a round placeholder sized to `metres` across in world space (pixelsPerUnit set so the sprite is that
    // big at scale 1 — independent of memberScale), so unsupplied art never balloons over the cars.
    static Sprite Placeholder(Color color, float metres)
    {
        int s = 32;
        var tex = new Texture2D(s, s, TextureFormat.RGBA32, false);
        var px = new Color32[s * s];
        Vector2 c = new(s * 0.5f, s * 0.5f);
        for (int y = 0; y < s; y++)
            for (int x = 0; x < s; x++)
                px[y * s + x] = Vector2.Distance(new Vector2(x, y), c) < s * 0.45f ? (Color32)color : new Color32(0, 0, 0, 0);
        tex.SetPixels32(px); tex.Apply();
        float ppu = s / Mathf.Max(0.05f, metres);   // s pixels span `metres` world units
        return Sprite.Create(tex, new Rect(0, 0, s, s), new Vector2(0.5f, 0.5f), ppu);
    }
}
