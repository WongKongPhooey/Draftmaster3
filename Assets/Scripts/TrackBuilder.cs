using System.Collections.Generic;
using UnityEngine;

[ExecuteAlways]
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class TrackBuilder : MonoBehaviour
{
    public TrackInfoV2 track;
    public Material surfaceMaterial;
    public Material pitSurfaceMaterial;
    public bool drawGizmos = true;
    public bool rebuildOnValidate = true;

    [Header("Pit Box Lane")]
    [Tooltip("Build a second lane alongside the pit lane where the pit boxes sit. Cars park on it; the pit lane proper stays clear for driving.")]
    public bool buildPitBoxLane = true;
    // Renamed from pitBoxLaneOnLeft (whose default was the right) with no FormerlySerializedAs on purpose:
    // every package drops its old saved value and comes up on the left, the default for most venues.
    [Tooltip("Put the box lane on the RIGHT of pit-lane travel (+normal) instead of the left. Off (the left) suits most venues; tick it for the minority with the boxes on the right, like Watkins Glen.")]
    public bool pitBoxLaneOnRight = false;
    [Tooltip("Width (m) of the box lane strip.")]
    public float pitBoxLaneWidth = 6f;
    [Tooltip("Where the grey box-lane strip starts, metres from the pit lane's start. 0 = from the very start. Ignored while Pit Box First Offset is set.")]
    public float pitBoxLaneStartOffset = 0f;
    [Tooltip("Where the first pit box (the one nearest the entry) starts, metres after the pit ENTRY line (TrackInfoV2.pitEntryLineDistance). The grey strip starts there too, and the boxes run from it toward the exit. Negative = off: the strip starts at Pit Box Lane Start Offset and the boxes are fitted back from the exit end.")]
    public float pitBoxFirstOffset = -1f;
    [Tooltip("Where the grey box-lane strip ends, metres BEFORE the pit lane's end. 0 = all the way to the end.")]
    public float pitBoxLaneEndOffset = 0f;
    [Tooltip("Past the end of the strip (the exit end) the paving tapers back into the pit road over this many metres instead of stopping square, so a car pulling out of one of the last boxes has tarmac to turn out across. 0 = square end.")]
    public float pitBoxLaneExitTaper = 30f;
    [Tooltip("Before the start of the strip (the entry end) the paving widens out of the pit road over this many metres, so a car cutting in to one of the first boxes stays on tarmac. 0 = square end.")]
    public float pitBoxLaneEntryTaper = 15f;
    [Tooltip("Taper both ends of the strip as a straight diagonal instead of an eased curve (an S that bulges out of the pit road and flattens into the strip). Daytona.")]
    public bool pitBoxLaneStraightTaper = false;
    [Tooltip("Material for the box lane. Null = a flat grey tarmac is built automatically (pitBoxLaneColor).")]
    public Material pitBoxLaneMaterial;
    public Color pitBoxLaneColor = new Color(0.42f, 0.42f, 0.44f);
    [Tooltip("How many pit boxes the strip is divided into — used by the painted box lines and the scene-view gizmo. 0 = take it from the scene's GridSpawner (field size + the player's box), falling back to a full field when there is none (e.g. editing a track package in prefab mode).")]
    public int pitBoxCount = 0;
    [Tooltip("Paint the white dividing lines between the pit boxes across the box-lane strip.")]
    public bool buildPitBoxLines = true;
    [Tooltip("Width (m) of a painted box line, across the lane.")]
    public float pitBoxLineWidth = 0.15f;
    public Color pitBoxLineColor = Color.white;
    [Tooltip("Material for the box lines. Null = a sprite-shader fill in pitBoxLineColor is built automatically. Use a transparent/sprite material: an opaque one at the lines' z hides the car sprites parked over them.")]
    public Material pitBoxLineMaterial;
    [Tooltip("Sorting order for the painted box lines (above the box-lane tarmac, below the cars).")]
    public int pitBoxLineSortingOrder = 2;

    // A full Cup field plus the player, for when there is no GridSpawner to ask (prefab-mode authoring).
    public const int DefaultPitBoxCount = 44;

    // Box-lane geometry, published so the pit systems all agree with the mesh: GridSpawner parks the
    // field at the lane's centre lateral; the pit service/engage checks extend to its outer edge.
    public bool HasPitBoxLane => buildPitBoxLane && track != null && track.hasPitLane;
    float PitHalfWidth => track == null ? 0f : (track.pitDefaultWidth > 0f ? track.pitDefaultWidth : track.defaultWidth) * 0.5f;
    // +1 when the box lane is on the right of pit-lane travel (+normal), -1 on the left. Every lateral below is
    // signed with it, so a consumer that parks, draws or measures at these laterals follows the boxes to
    // whichever side they are on; one that compares a distance against them wants Mathf.Abs.
    public float PitBoxSide => pitBoxLaneOnRight ? 1f : -1f;
    // Width (m) of the pit road cars drive down, kerb to kerb, not counting the box strip (Draftmaster.Sim.PitLanes).
    public float PitDrivingWidth => PitHalfWidth * 2f;
    public float PitBoxLaneCenterLateral => PitBoxSide * (PitHalfWidth + pitBoxLaneWidth * 0.5f);
    public float PitBoxLaneOuterLateral => PitBoxSide * (PitHalfWidth + pitBoxLaneWidth);
    // Inner edge of the strip = the pit lane's own edge, where a box's dividing line starts.
    public float PitBoxLaneInnerLateral => PitBoxSide * PitHalfWidth;
    // Span of the grey strip along the pit lane (distances from the pit-lane start), matching the mesh
    // built in BuildPitLane. GridSpawner fits the pit boxes inside this span.
    public float PitBoxLaneFrom(float pitLen) =>
        Mathf.Clamp(BoxesFromEntryLine ? track.PitEntryLineDistance + pitBoxFirstOffset : pitBoxLaneStartOffset, 0f, pitLen);
    // The boxes are placed from the pit entry line (pitBoxFirstOffset) rather than fitted back from the exit.
    public bool BoxesFromEntryLine => pitBoxFirstOffset >= 0f && track != null;
    public float PitBoxLaneTo(float pitLen) => Mathf.Clamp(pitLen - Mathf.Max(0f, pitBoxLaneEndOffset), 0f, pitLen);

    // How far (m) the paved box strip reaches past the pit road's box-side edge at `pitDistance` along the pit lane:
    // the full strip width between PitBoxLaneFrom and PitBoxLaneTo, easing to nothing over the entry and exit tapers
    // (pitBoxLaneEntryTaper / pitBoxLaneExitTaper), 0 elsewhere or with no strip. The strip mesh is built to it.
    public float PitBoxLaneReach(float pitDistance, float pitLen)
    {
        if (!HasPitBoxLane || pitBoxLaneWidth <= 0f || pitLen <= 0f) return 0f;
        float from = PitBoxLaneFrom(pitLen), to = PitBoxLaneTo(pitLen);
        if (to - from < 0.01f) return 0f;
        if (pitDistance >= from && pitDistance <= to) return pitBoxLaneWidth;
        float taper = pitDistance > to ? pitBoxLaneExitTaper : pitBoxLaneEntryTaper;
        float past = pitDistance > to ? pitDistance - to : from - pitDistance;
        if (taper <= 0f || past >= taper) return 0f;
        float along = past / taper;
        return pitBoxLaneWidth * (1f - (pitBoxLaneStraightTaper ? along : Mathf.SmoothStep(0f, 1f, along)));
    }

    // How far (m) from the pit centreline the paving reaches on the box side at `pitDistance`: the pit road's half
    // width plus the box strip there (PitBoxLaneReach). Unsigned.
    public float PitBoxSidePavedEdge(float pitDistance, float pitLen) => PitHalfWidth + PitBoxLaneReach(pitDistance, pitLen);

    // A pull-out off the box strip, no longer than `maxLength` (m rolled) from lateral `fromLat` to `toLat`, shortened
    // until the car stays on the paving to the end of the strip and its taper (Draftmaster.Sim.PitBoxPath.FitInsideEdge):
    // the car's leading corner, `halfLength` ahead of its centre at `bodyPitDistance` along the pit lane, `halfWidth`
    // plus `margin` out from its centre. Never shorter than `minLength`. Unchanged with no box strip.
    public float FitPullOutToPaving(float bodyPitDistance, float pitLen, float fromLat, float toLat,
                                    float halfWidth, float halfLength, float margin, float minLength, float maxLength)
    {
        if (!HasPitBoxLane || pitLen <= 0f || pitBoxLaneWidth <= 0f) return Mathf.Max(minLength, maxLength);
        float full = pitBoxLaneWidth - 0.01f;
        return Draftmaster.Sim.PitBoxPath.FitInsideEdge(fromLat, toLat, halfWidth + Mathf.Max(0f, margin), r =>
        {
            float at = bodyPitDistance + r + halfLength;
            return PitBoxLaneReach(at, pitLen) >= full ? float.PositiveInfinity : PitBoxSidePavedEdge(at, pitLen);
        }, minLength, maxLength);
    }

    [Tooltip("Where the pit speed limit starts when the track authors no pit entry line: this many metres before the first pit box.")]
    public float pitSpeedLineLeadMetres = 40f;
    // Distance down the pit lane (m) where the speed limit starts: the authored pit entry line, else
    // pitSpeedLineLeadMetres short of the first box. Not the start of the lane - that peels off the track in the
    // turn (Texas: lap 2055 m, 181 m before the first box), and a limit there had the player's car, run onto the
    // apron by accident, cut from race speed to the limit in a step, and every AI car braking for pit road in the
    // turn (Josh, 2026-11-28).
    public float PitSpeedLineDistance
    {
        get
        {
            if (track == null) return 0f;
            float exit = track.PitExitLineDistance;
            if (track.pitEntryLineDistance > 0.01f) return track.PitEntryLineDistance;
            if (!HasPitBoxLane) return 0f;
            return Mathf.Clamp(PitBoxLaneFrom(track.PitLaneLength) - Mathf.Max(0f, pitSpeedLineLeadMetres), 0f, exit);
        }
    }

    // Where a car driving in crosses the pit entry line (PitEntryLine.Crossed): the line itself, or on a track whose line
    // is still over the main road (most have none authored, and it falls at the very start of the lane) a metre past
    // where pit road comes clear of it - a car on the track there is not on pit road.
    public float PitEntryCrossDistance
    {
        get
        {
            if (track == null || !track.hasPitLane) return 0f;
            float line = PitSpeedLineDistance;
            if (_pitClearFrom < 0f)
            {
                _pitClearFrom = 0f;
                var pit = SamplePitCenterline();
                for (int i = 0; i < pit.Count; i++)
                    if (IsOnPitSurface(transform.TransformPoint(pit[i].position))) { _pitClearFrom = pit[i].distance + 1f; break; }
            }
            return Mathf.Max(line, _pitClearFrom);
        }
    }
    float _pitClearFrom = -1f;   // -1 = not worked out since the last build

    // How many boxes the strip is cut into. One answer for the painted lines, the gizmo and anything else
    // that needs it before GridSpawner has run and published the real layout through PitLane.Configure.
    public int ResolvePitBoxCount()
    {
        if (pitBoxCount > 0) return pitBoxCount;
        var spawner = FindFirstObjectByType<GridSpawner>();
        if (spawner != null) return Mathf.Max(1, spawner.count + 1); // + the player's reserved box
        return DefaultPitBoxCount;
    }

    [Header("Brake Marker Boards")]
    [Tooltip("Place 150/100/50m marker boards on the barrier of straights that lead into a turn.")]
    public bool drawMarkerBoards = true;
    [Tooltip("Only add boards when the straight immediately before a turn is at least this long (m).")]
    public float minStraightForMarkers = 200f;
    [Tooltip("Distances (m) before the turn entry to place a board. One board per value.")]
    public float[] markerDistances = { 150f, 100f, 50f };
    [Tooltip("Gap (m) from the track edge out to the board, on top of the track half-width.")]
    public float markerEdgeOffset = 1.5f;
    [Tooltip("Board panel size (m): x across, y along the track.")]
    public Vector2 markerBoardSize = new Vector2(2.4f, 1.4f);
    [Tooltip("Sorting order for the boards (above the road surface).")]
    public int markerSortingOrder = 3;
    public Color markerPanelColor = new Color(0.05f, 0.05f, 0.05f, 1f);
    public Color markerTextColor = new Color(1f, 0.95f, 0.2f, 1f);

    [Header("Racing Line Gizmo")]
    public bool drawRacingLineGizmo = true;
    [Tooltip("Draw the yellow track centreline in the scene view.")]
    public bool drawCenterlineGizmo = true;
    public Color idealLineColor = new Color(0.2f, 1f, 0.3f, 1f);
    public Color leftLineColor = new Color(0.3f, 0.5f, 1f, 0.7f);
    public Color rightLineColor = new Color(1f, 0.3f, 0.3f, 0.7f);
    public bool drawLeftRightBounds = true;
    public float anchorMarkerRadius = 1.2f;

    [Header("Oval Lanes Gizmo")]
    [Tooltip("On an oval, draw the two lanes the AI race in when side by side (Draftmaster.Tracks.OvalLanes, Docs/Oval-Lanes.md).")]
    public bool drawOvalLanesGizmo = true;
    [Tooltip("On an oval, the AI's inside and outside lanes (the lines two cars side by side take) are this track's authored leftmost and rightmost AI lines - the blue and red racing-line gizmo lines - kept off the edges and a car width plus clearance apart. Off: fixed grooves worked out from the road's width alone.")]
    public bool ovalLanesFromAiLines = true;
    [Tooltip("With Oval Lanes From AI Lines: take the lanes from the TRAINED leftmost / rightmost lines (Resources/RacingLines) instead of the authored anchors. Off by default - the trainer only pins the side lines at the anchors and they can wander far from the drawn lines between them.")]
    public bool ovalLanesFromTrainedSideLines = false;
    [Tooltip("On an oval, through the front stretch (a trioval's dog-legs: Texas turns 1 and 4) the whole lane band - Inside, Middle and Outside together, their spacing kept - is moved sideways onto the longest arc the road allows, out-in-out, to within SplineDriver.RoadEdgeMargin of either edge. Off: the lanes follow the centreline through the dog-legs (R~145 m at Texas, a lift every lap).")]
    public bool ovalLanesStraightenFrontStretch = true;
    [Tooltip("On an oval, the paved apron below the front stretch (a trioval) is racing surface: up to this many metres of it count as track - full grip, banked as the bottom of the road, inside track limits - and the lanes may use it. Fades in and out with the front stretch, so the apron through the turns (pit road's way in and out) is untouched. 0 = the apron is run-off everywhere.")]
    public float frontStretchApronMetres = 3.5f;
    public Color insideLaneColor = new Color(0.1f, 0.85f, 1f, 1f);
    public Color outsideLaneColor = new Color(1f, 0.35f, 0.9f, 1f);

    Mesh _mainMesh;
    Mesh _pitMesh;
    GameObject _pitChild;
    List<Sample> _surfaceCache;
    List<Sample> _pitSurfaceCache;

    public struct Sample
    {
        public Vector2 position;
        public Vector2 tangent;
        public Vector2 normal;
        public float width;
        public float distance;
    }

    void OnEnable() { Build(); }

#if UNITY_EDITOR
    void OnValidate()
    {
        if (!rebuildOnValidate) return;
        UnityEditor.EditorApplication.delayCall += () =>
        {
            if (this != null && isActiveAndEnabled) Build();
        };
    }
#endif

    public void Build()
    {
        if (track == null || track.segments == null || track.segments.Length == 0) return;
        _surfaceCache = null; // invalidate on-surface lookup; rebuilt lazily on next query
        _surfaceGrid = null;
        _frontApron = null;
        _pitSurfaceCache = null;
        _pitClearFrom = -1f;

        var mf = GetComponent<MeshFilter>();
        var mr = GetComponent<MeshRenderer>();
        if (surfaceMaterial != null) mr.sharedMaterial = surfaceMaterial;

        var mainSamples = SampleCenterline();
        _mainMesh = BuildRibbonMesh(mainSamples, track.closedLoop, $"Track_{track.name}",
                                    PixelArt.UvScale(surfaceMaterial));
        mf.sharedMesh = _mainMesh;

        BuildEdgeLines(mainSamples);
        BuildMarkerBoards(mainSamples);
        BuildPitLane();
    }

    // 150/100/50m brake boards on the barrier of any straight (>= minStraightForMarkers) that leads into a turn.
    void BuildMarkerBoards(List<Sample> samples)
    {
        if (!TearDownChild("BrakeMarkers")) return;
        if (!drawMarkerBoards || track.segments == null || samples == null || samples.Count < 2) return;
        if (markerDistances == null || markerDistances.Length == 0) return;

        // Cumulative start distance of each segment along the lap.
        var segs = track.segments;
        var startDist = new float[segs.Length];
        float cum = 0f;
        for (int i = 0; i < segs.Length; i++) { startDist[i] = cum; cum += segs[i].length; }
        float lapLen = samples[samples.Count - 1].distance;

        GameObject root = null;

        for (int i = 0; i < segs.Length; i++)
        {
            if (segs[i].type != TrackInfoV2.SegmentType.Turn) continue;

            // The straight feeding this turn. For the first segment, the preceding one wraps to the last (closed loop).
            int prev = i - 1;
            if (prev < 0) prev = track.closedLoop ? segs.Length - 1 : -1;
            if (prev < 0 || segs[prev].type != TrackInfoV2.SegmentType.Straight) continue;
            if (segs[prev].length < minStraightForMarkers) continue;

            float turnStart = startDist[i];
            float straightStart = startDist[prev];
            // Outside of the turn = where the wall/runoff is. +normal is the right of travel (matches RightEdgeLine).
            float outsideSign = segs[i].angle >= 0f ? 1f : -1f;

            for (int m = 0; m < markerDistances.Length; m++)
            {
                float d = turnStart - markerDistances[m];
                if (d < straightStart) continue;            // board would fall before the straight begins
                if (d < 0f) d += lapLen;                     // wrap (first-segment turn)

                var s = SampleNearestDistance(samples, d);
                if (root == null)
                {
                    root = new GameObject("BrakeMarkers");
                    root.transform.SetParent(transform, false);
                }
                BuildBoard(root.transform, s, outsideSign, Mathf.RoundToInt(markerDistances[m]));
            }
        }
    }

    Sample SampleNearestDistance(List<Sample> samples, float distance)
    {
        Sample best = samples[0];
        float bestDiff = Mathf.Abs(samples[0].distance - distance);
        for (int i = 1; i < samples.Count; i++)
        {
            float diff = Mathf.Abs(samples[i].distance - distance);
            if (diff < bestDiff) { bestDiff = diff; best = samples[i]; }
        }
        return best;
    }

    void BuildBoard(Transform root, Sample s, float outsideSign, int metres)
    {
        Vector3 normal = new Vector3(s.normal.x, s.normal.y, 0f);
        Vector3 basePos = new Vector3(s.position.x, s.position.y, 0f);
        Vector3 pos = basePos + normal * outsideSign * (s.width * 0.5f + markerEdgeOffset);
        pos.z = -0.05f; // sit just above the road surface

        // Orient so the board's local +Y runs along the track (up-track), reading upright to an approaching driver.
        float tangAng = Mathf.Atan2(s.tangent.y, s.tangent.x) * Mathf.Rad2Deg;

        var board = new GameObject($"Marker_{metres}m");
        board.transform.SetParent(root, false);
        board.transform.localPosition = pos;
        board.transform.localRotation = Quaternion.Euler(0f, 0f, tangAng - 90f);

        var panel = board.AddComponent<SpriteRenderer>();
        panel.sprite = UnitSquareSprite();
        panel.color = markerPanelColor;
        panel.sharedMaterial = MarkerMaterial();
        panel.sortingOrder = markerSortingOrder;
        board.transform.localScale = new Vector3(markerBoardSize.x, markerBoardSize.y, 1f);

        // Number, as a TextMesh (renders reliably under the 3D URP renderer, same as the NPC prompt glyph).
        var labelGo = new GameObject("Label");
        labelGo.transform.SetParent(board.transform, false);
        labelGo.transform.localPosition = new Vector3(0f, 0f, -0.05f);
        labelGo.transform.localScale = new Vector3(1f / Mathf.Max(0.01f, markerBoardSize.x), 1f / Mathf.Max(0.01f, markerBoardSize.y), 1f);
        var tm = labelGo.AddComponent<TextMesh>();
        tm.text = metres.ToString();
        tm.anchor = TextAnchor.MiddleCenter;
        tm.alignment = TextAlignment.Center;
        tm.characterSize = 0.18f;
        tm.fontSize = 64;
        tm.color = markerTextColor;
        var tmr = labelGo.GetComponent<MeshRenderer>();
        tmr.sortingOrder = markerSortingOrder + 1;
    }

    static Sprite _square;
    static Sprite UnitSquareSprite()
    {
        if (_square != null) return _square;
        var tex = new Texture2D(2, 2);
        tex.SetPixels(new[] { Color.white, Color.white, Color.white, Color.white });
        tex.Apply();
        _square = Sprite.Create(tex, new Rect(0, 0, 2, 2), new Vector2(0.5f, 0.5f), 2f); // 2px ÷ 2ppu = 1 unit
        return _square;
    }

    static Material _markerMat;
    static Material MarkerMaterial()
    {
        if (_markerMat != null) return _markerMat;
        Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
        if (sh == null) sh = Shader.Find("Sprites/Default");
        _markerMat = new Material(sh);
        return _markerMat;
    }

    void BuildEdgeLines(List<Sample> samples)
    {
        bool left = TearDownChild("LeftEdgeLine"), right = TearDownChild("RightEdgeLine");
        if (!left || !right) return;

        if (!track.drawEdgeLines || track.edgeLineMaterial == null) return;
        if (samples == null || samples.Count < 2) return;
        if (track.drawLeftEdgeLine) BuildSingleEdgeLine("LeftEdgeLine", samples, -1f);
        if (track.drawRightEdgeLine) BuildSingleEdgeLine("RightEdgeLine", samples, 1f);
    }

    void BuildSingleEdgeLine(string childName, List<Sample> samples, float edgeSign)
    {
        var go = new GameObject(childName);
        go.transform.SetParent(transform, false);
        var mf = go.AddComponent<MeshFilter>();
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = track.edgeLineMaterial;
        mr.sortingOrder = track.edgeLineSortingOrder;

        var meshSamples = samples;
        if (track.closedLoop)
        {
            meshSamples = new List<Sample>(samples.Count + 1);
            meshSamples.AddRange(samples);
            meshSamples.Add(samples[0]);
        }

        var mesh = new Mesh { name = $"EdgeLine_{childName}" };
        mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        var verts = new List<Vector3>(meshSamples.Count * 2);
        var uvs = new List<Vector2>(meshSamples.Count * 2);
        var tris = new List<int>(meshSamples.Count * 6);
        float halfLine = track.edgeLineWidth * 0.5f;
        // A painted line is directional, so unlike the asphalt it keeps ribbon UVs: across the line
        // (0..1, the texture spans the paint's width) and along it in metres at the standard density.
        Vector2 uvScale = PixelArt.UvScale(mr.sharedMaterial);
        float distance = 0f;

        for (int i = 0; i < meshSamples.Count; i++)
        {
            var s = meshSamples[i];
            float centerLateral = edgeSign * (s.width * 0.5f - track.edgeLineInset);
            Vector3 right = new Vector3(s.normal.x, s.normal.y, 0);
            Vector3 baseP = new Vector3(s.position.x, s.position.y, 0);
            Vector3 lineCenter = baseP + right * centerLateral;
            verts.Add(lineCenter - right * halfLine);
            verts.Add(lineCenter + right * halfLine);
            uvs.Add(new Vector2(0f, distance * uvScale.y));
            uvs.Add(new Vector2(1f, distance * uvScale.y));
            if (i > 0)
            {
                int a = (i - 1) * 2;
                int b = i * 2;
                tris.Add(a + 0); tris.Add(b + 0); tris.Add(b + 1);
                tris.Add(a + 0); tris.Add(b + 1); tris.Add(a + 1);
                distance += Vector2.Distance(meshSamples[i - 1].position, s.position);
            }
        }

        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.SetUVs(0, uvs);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        mf.sharedMesh = mesh;
    }

    // Removes EVERY child called `childName`, not just the first. False when one can't be removed: in edit mode
    // the pieces a track package was saved with are part of a prefab instance once the package sits in a scene,
    // and Unity refuses to destroy those - the caller then keeps them and builds nothing new. Before, it built a
    // new piece beside the locked one on every rebuild, and Texas's RaceScene copy had collected eight pit lanes
    // and eight sets of brake boards; in play, which tears down only the first, the old box lines (fitted back
    // from the exit) and the new ones (from the entry line) both showed.
    bool TearDownChild(string childName)
    {
        bool cleared = true;
        for (int i = transform.childCount - 1; i >= 0; i--)
        {
            var child = transform.GetChild(i);
            if (child.name != childName) continue;
            if (Application.isPlaying) { Destroy(child.gameObject); continue; }
#if UNITY_EDITOR
            if (UnityEditor.PrefabUtility.IsPartOfPrefabInstance(child.gameObject)
                && !UnityEditor.PrefabUtility.IsAddedGameObjectOverride(child.gameObject))
            {
                cleared = false;
                continue;
            }
#endif
            DestroyImmediate(child.gameObject);
        }
        return cleared;
    }

    void BuildPitLane()
    {
        // Tear down any previous pit child first (all of them; a package's own is kept in edit mode, see TearDownChild).
        _pitChild = null;
        if (!TearDownChild("PitLane")) return;
        _pitMesh = null;

        if (!track.hasPitLane || track.pitSegments == null || track.pitSegments.Length == 0) return;

        var pitSamples = SamplePitCenterline();
        if (pitSamples.Count < 2) return;

        _pitChild = new GameObject("PitLane");
        _pitChild.transform.SetParent(transform, false);
        var mf = _pitChild.AddComponent<MeshFilter>();
        var mr = _pitChild.AddComponent<MeshRenderer>();
        mr.sharedMaterial = pitSurfaceMaterial != null ? pitSurfaceMaterial : surfaceMaterial;
        _pitMesh = BuildRibbonMesh(pitSamples, false, $"Pit_{track.name}",
                                   PixelArt.UvScale(mr.sharedMaterial));
        mf.sharedMesh = _pitMesh;
        BuildPitSpeedLines(pitSamples);

        // Second lane on the box side (PitBoxSide): the grey strip the pit boxes sit on. Shares its inner
        // edge with the pit ribbon so the two read as one paved surface. Its span is trimmed by the
        // start (or first-box) and end offsets so the strip can begin after the pit entry and stop before the exit.
        if (buildPitBoxLane && pitBoxLaneWidth > 0f)
        {
            float pitLen = pitSamples[pitSamples.Count - 1].distance;
            float from = PitBoxLaneFrom(pitLen);
            float to = PitBoxLaneTo(pitLen);
            // The strip proper, with its tapered ends either side, sampled every metre or so through the tapers.
            var bandSamples = new List<Sample>();
            float entryFrom = Mathf.Max(0f, from - Mathf.Max(0f, pitBoxLaneEntryTaper));
            float exitTo = Mathf.Min(pitLen, to + Mathf.Max(0f, pitBoxLaneExitTaper));
            for (float d = entryFrom; d < from - 0.5f; d += 1f) bandSamples.Add(SamplePitAt(d, pitSamples));
            bandSamples.AddRange(SampleRange(pitSamples, from, to));
            for (float d = to + 1f; d < exitTo; d += 1f) bandSamples.Add(SamplePitAt(d, pitSamples));
            if (exitTo > to + 0.5f) bandSamples.Add(SamplePitAt(exitTo, pitSamples));
            if (bandSamples.Count >= 2)
            {
                var laneGo = new GameObject("PitBoxLane");
                laneGo.transform.SetParent(_pitChild.transform, false);
                var lmf = laneGo.AddComponent<MeshFilter>();
                var lmr = laneGo.AddComponent<MeshRenderer>();
                lmr.sharedMaterial = pitBoxLaneMaterial != null ? pitBoxLaneMaterial : BuildBoxLaneMaterial();
                // Built from the lower lateral to the higher one whichever side it is on, so it winds the same way.
                lmf.sharedMesh = pitBoxLaneOnRight
                    ? BuildBandMesh(bandSamples, s => s.width * 0.5f, s => s.width * 0.5f + PitBoxLaneReach(s.distance, pitLen),
                                    $"PitBoxLane_{track.name}", PixelArt.UvScale(lmr.sharedMaterial))
                    : BuildBandMesh(bandSamples, s => -(s.width * 0.5f + PitBoxLaneReach(s.distance, pitLen)), s => -s.width * 0.5f,
                                    $"PitBoxLane_{track.name}", PixelArt.UvScale(lmr.sharedMaterial));
            }
            BuildPitBoxLines(pitSamples, pitLen);
        }
    }

    // The white lines dividing the strip into boxes, one per boundary plus the two end lines. The boundaries
    // come from PitLane.FitBoxes — the same fit GridSpawner parks the field on — so the paint lines up with
    // where the cars and crews actually stop. All the quads live in one mesh under the PitLane child, so
    // BuildPitLane's teardown takes them with it.
    void BuildPitBoxLines(List<Sample> pitSamples, float pitLen)
    {
        if (!buildPitBoxLines || pitBoxLineWidth <= 0f || pitLen <= 0f) return;

        var fit = PitLane.FitBoxes(this, pitLen, ResolvePitBoxCount());
        if (fit.spacing <= 0f) return;

        // Lower lateral first whichever side the lane is on, so the quads keep facing the camera.
        float inner = Mathf.Min(PitBoxLaneInnerLateral, PitBoxLaneOuterLateral);
        float outer = Mathf.Max(PitBoxLaneInnerLateral, PitBoxLaneOuterLateral);
        float half = pitBoxLineWidth * 0.5f;
        float stripFrom = PitBoxLaneFrom(pitLen) + half;    // keep the paint on the grey, ends included
        float stripTo = Mathf.Max(stripFrom, PitBoxLaneTo(pitLen) - half);

        var verts = new List<Vector3>((fit.boxes + 1) * 4);
        var uvs = new List<Vector2>((fit.boxes + 1) * 4);
        var tris = new List<int>((fit.boxes + 1) * 6);
        var colors = new List<Color>((fit.boxes + 1) * 4);

        for (int i = 0; i <= fit.boxes; i++)
        {
            float d = PitLane.BoxLineDistance(i, pitLen, fit, stripFrom, stripTo);
            var s = SamplePitAt(d, pitSamples);
            Vector3 right = new Vector3(s.normal.x, s.normal.y, 0f);
            Vector3 along = new Vector3(s.tangent.x, s.tangent.y, 0f) * half;
            Vector3 c = new Vector3(s.position.x, s.position.y, 0f);

            // Wound like the ribbon meshes (along the lane, then across it) so the face points at the camera.
            int v = verts.Count;
            verts.Add(c + right * inner - along);
            verts.Add(c + right * outer - along);
            verts.Add(c + right * inner + along);
            verts.Add(c + right * outer + along);
            uvs.Add(new Vector2(0f, 0f));
            uvs.Add(new Vector2(1f, 0f));
            uvs.Add(new Vector2(0f, 1f));
            uvs.Add(new Vector2(1f, 1f));
            for (int k = 0; k < 4; k++) colors.Add(pitBoxLineColor);
            tris.Add(v + 0); tris.Add(v + 2); tris.Add(v + 3);
            tris.Add(v + 0); tris.Add(v + 3); tris.Add(v + 1);
        }
        if (verts.Count == 0) return;

        var mesh = new Mesh { name = $"PitBoxLines_{track.name}" };
        mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.SetUVs(0, uvs);
        mesh.SetColors(colors);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();

        var go = new GameObject("PitBoxLines");
        go.transform.SetParent(_pitChild.transform, false);
        go.transform.localPosition = new Vector3(0f, 0f, -0.02f); // just in front of the strip's tarmac
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = pitBoxLineMaterial != null ? pitBoxLineMaterial : BuildBoxLineMaterial();
        mr.sortingOrder = pitBoxLineSortingOrder;
    }

    [Header("Pit Speed Lines")]
    [Tooltip("Paint the pit entry line (where the speed limit starts, PitSpeedLineDistance) and the pit exit line (where it ends) across pit road.")]
    public bool buildPitSpeedLines = true;
    public Color pitSpeedLineColor = new Color(1f, 0.82f, 0.1f, 1f);
    [Tooltip("Width (m, along the lane) of the painted pit exit line.")]
    public float pitSpeedLineWidth = 0.6f;
    [Tooltip("Width (m, along the lane) of the painted pit entry line.")]
    public float pitEntryLineWidth = 0.25f;

    // The two yellow lines across pit road: the entry line with its paint just past the speed line (cross it and the
    // limit is on), the exit line with its paint just short of the exit line (cross it and you are free). Kerb to
    // kerb across the driving lane and the box strip. Same sprite-queue quads as the box lines.
    void BuildPitSpeedLines(List<Sample> pitSamples)
    {
        if (!buildPitSpeedLines || pitSpeedLineWidth <= 0f || pitSamples == null || pitSamples.Count < 2 || track == null) return;
        float pitLen = pitSamples[pitSamples.Count - 1].distance;
        float w = pitSpeedLineWidth;
        float entryW = Mathf.Max(0.05f, pitEntryLineWidth);
        float entry = Mathf.Clamp(PitSpeedLineDistance, 0f, Mathf.Max(0f, pitLen - entryW));
        float exit = Mathf.Clamp(track.PitExitLineDistance, w, pitLen);   // unauthored: the end of the lane

        var verts = new List<Vector3>(8);
        var uvs = new List<Vector2>(8);
        var tris = new List<int>(12);
        var colors = new List<Color>(8);
        void Line(float from, float to)
        {
            float at = (from + to) * 0.5f;
            var s = SamplePitAt(at, pitSamples);
            float half = s.width * 0.5f;
            float lo = -half, hi = half;
            // Across the box strip too, but only where the strip is: short of the first box or past the last it is grass.
            if (HasPitBoxLane && at >= PitBoxLaneFrom(pitLen) && at <= PitBoxLaneTo(pitLen))
            {
                lo = Mathf.Min(lo, PitBoxLaneOuterLateral);
                hi = Mathf.Max(hi, PitBoxLaneOuterLateral);
            }
            Vector3 right = new Vector3(s.normal.x, s.normal.y, 0f);
            Vector3 along = new Vector3(s.tangent.x, s.tangent.y, 0f) * ((to - from) * 0.5f);
            Vector3 c = new Vector3(s.position.x, s.position.y, 0f);
            int v = verts.Count;
            verts.Add(c + right * lo - along);
            verts.Add(c + right * hi - along);
            verts.Add(c + right * lo + along);
            verts.Add(c + right * hi + along);
            uvs.Add(new Vector2(0f, 0f)); uvs.Add(new Vector2(1f, 0f)); uvs.Add(new Vector2(0f, 1f)); uvs.Add(new Vector2(1f, 1f));
            for (int k = 0; k < 4; k++) colors.Add(pitSpeedLineColor);
            tris.Add(v + 0); tris.Add(v + 2); tris.Add(v + 3);
            tris.Add(v + 0); tris.Add(v + 3); tris.Add(v + 1);
        }
        Line(entry, entry + entryW);
        Line(exit - w, exit);

        var mesh = new Mesh { name = $"PitSpeedLines_{track.name}" };
        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.SetUVs(0, uvs);
        mesh.SetColors(colors);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();

        var go = new GameObject("PitSpeedLines");
        go.transform.SetParent(_pitChild.transform, false);
        go.transform.localPosition = new Vector3(0f, 0f, -0.02f);   // just in front of the pit tarmac
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = BuildBoxLineMaterial();
        mr.sortingOrder = pitBoxLineSortingOrder;
    }

    // Sprite shader, not an opaque unlit one: the lines sit in front of the strip's tarmac in z, and an opaque
    // quad there writes depth before the transparent car sprites draw, painting the lines over every parked car.
    // As a sprite-queue mesh the sorting order decides instead — above the tarmac, below the cars. The colour
    // rides in the mesh's vertex colours, which the sprite shader multiplies in.
    Material BuildBoxLineMaterial()
    {
        Shader sh = Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default");
        if (sh == null) sh = Shader.Find("Sprites/Default");
        return new Material(sh) { name = "PitBoxLineWhite" };
    }

    // Sub-range of a sample list between two distances, with exact interpolated samples at both ends.
    List<Sample> SampleRange(List<Sample> samples, float from, float to)
    {
        var list = new List<Sample>();
        if (to - from < 0.01f) return list;
        list.Add(SamplePitAt(from, samples));
        for (int i = 0; i < samples.Count; i++)
            if (samples[i].distance > from && samples[i].distance < to) list.Add(samples[i]);
        list.Add(SamplePitAt(to, samples));
        return list;
    }

    Material BuildBoxLaneMaterial()
    {
        Shader sh = Shader.Find("Universal Render Pipeline/Unlit");
        if (sh == null) sh = Shader.Find("Unlit/Color");
        var m = new Material(sh) { name = "PitBoxLaneGrey" };
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", pitBoxLaneColor);
        else if (m.HasProperty("_Color")) m.SetColor("_Color", pitBoxLaneColor);
        return m;
    }

    // Ribbon between two lateral offsets from the centerline (both along +normal; pass negatives for the
    // other side). Same vertex layout as BuildRibbonMesh, open-ended.
    Mesh BuildBandMesh(List<Sample> samples, System.Func<Sample, float> latFrom, System.Func<Sample, float> latTo,
                       string name, Vector2 uvScale)
    {
        if (samples == null || samples.Count < 2) return null;

        var mesh = new Mesh { name = name };
        mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

        var verts = new List<Vector3>(samples.Count * 2);
        var uvs = new List<Vector2>(samples.Count * 2);
        var tris = new List<int>(samples.Count * 6);

        for (int i = 0; i < samples.Count; i++)
        {
            var s = samples[i];
            Vector3 right = new Vector3(s.normal.x, s.normal.y, 0);
            Vector3 c = new Vector3(s.position.x, s.position.y, 0);
            Vector3 a0 = c + right * latFrom(s);
            Vector3 b0 = c + right * latTo(s);
            verts.Add(a0);
            verts.Add(b0);
            uvs.Add(new Vector2(a0.x * uvScale.x, a0.y * uvScale.y));
            uvs.Add(new Vector2(b0.x * uvScale.x, b0.y * uvScale.y));

            if (i > 0)
            {
                int a = (i - 1) * 2;
                int b = i * 2;
                tris.Add(a + 0); tris.Add(b + 0); tris.Add(b + 1);
                tris.Add(a + 0); tris.Add(b + 1); tris.Add(a + 1);
            }
        }

        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.SetUVs(0, uvs);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    // uvScale bakes the project pixel density into the mesh (see PixelArt.UvScale). UVs are the vertex's
    // WORLD position in metres, scaled -- not 0..1 across the ribbon. Asphalt is isotropic, so anchoring it
    // to the world grid rather than the ribbon means the road, the pit lane, the runoff and the grass all
    // share one continuous texel grid, and a 12m-wide road and a 100m-wide runoff cannot end up at
    // different pixel sizes the way a 0..1 cross-ribbon UV guarantees they will.
    public static Mesh BuildRibbonMesh(List<Sample> samples, bool closedLoop, string name)
        => BuildRibbonMesh(samples, closedLoop, name, Vector2.one);

    public static Mesh BuildRibbonMesh(List<Sample> samples, bool closedLoop, string name, Vector2 uvScale)
    {
        if (samples == null || samples.Count < 2) return null;

        var meshSamples = samples;
        if (closedLoop)
        {
            meshSamples = new List<Sample>(samples.Count + 1);
            meshSamples.AddRange(samples);
            meshSamples.Add(samples[0]);
        }

        var mesh = new Mesh { name = name };
        mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;

        var verts = new List<Vector3>(meshSamples.Count * 2);
        var uvs = new List<Vector2>(meshSamples.Count * 2);
        var tris = new List<int>(meshSamples.Count * 6);

        for (int i = 0; i < meshSamples.Count; i++)
        {
            var s = meshSamples[i];
            Vector3 right = new Vector3(s.normal.x, s.normal.y, 0);
            Vector3 l = new Vector3(s.position.x, s.position.y, 0) - right * (s.width * 0.5f);
            Vector3 r = new Vector3(s.position.x, s.position.y, 0) + right * (s.width * 0.5f);
            verts.Add(l);
            verts.Add(r);
            uvs.Add(new Vector2(l.x * uvScale.x, l.y * uvScale.y));
            uvs.Add(new Vector2(r.x * uvScale.x, r.y * uvScale.y));

            if (i > 0)
            {
                int a = (i - 1) * 2;
                int b = i * 2;
                tris.Add(a + 0); tris.Add(b + 0); tris.Add(b + 1);
                tris.Add(a + 0); tris.Add(b + 1); tris.Add(a + 1);
            }
        }

        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.SetUVs(0, uvs);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    public List<Sample> SampleCenterline()
    {
        return SampleSegments(
            track.startPosition,
            track.startHeading,
            track.segments,
            track.defaultWidth,
            Mathf.Max(1, track.samplesPerSegment),
            Mathf.Max(0.1f, track.maxArcStepMetres),
            track.closedLoop,
            seg => seg.width <= 0f ? track.defaultWidth : seg.width);
    }

    // The two oval lanes (Draftmaster.Tracks.OvalLanes) along these centreline samples, as lateral offsets
    // (m, + right of travel), one per sample. False on a road course, or on a track the dimensions table doesn't
    // know - those have no lanes.
    //
    // In Play Mode the lanes are built once per track shape and shared: every car's lane change used to rebuild
    // them (~60 ms each at Texas, most of it BuildRacingLineAnchors). Callers must not write into the arrays.
    public bool TryGetOvalLanes(List<Sample> samples, out float[] inside, out float[] outside)
    {
        inside = outside = null;
        if (track == null || samples == null || samples.Count < 3) return false;
        if (!Application.isPlaying) return BuildOvalLanes(samples, out inside, out outside);

        var key = (track, track.RacingLineStamp, samples.Count, samples[samples.Count - 1].distance,
                   ovalLanesFromAiLines, ovalLanesFromTrainedSideLines, SurfaceField.Version);
        if (_ovalLanesBuilt && _ovalLanesKey.Equals(key))
        {
            inside = _ovalLanesInside;
            outside = _ovalLanesOutside;
            return _ovalLanesOk;
        }
        _ovalLanesOk = BuildOvalLanes(samples, out inside, out outside);
        _ovalLanesInside = inside;
        _ovalLanesOutside = outside;
        _ovalLanesKey = key;
        _ovalLanesBuilt = true;
        return _ovalLanesOk;
    }

    // The lanes as they were before StraightenFrontStretchBand pulled them across the front stretch's dog-legs: parallel
    // to the road through a trioval. What a two-wide field holds from the pace lap until it is up to speed
    // (SplineDriver's start lanes) - on the arcs the whole field, still in step two by two, swung 5 m down onto the apron
    // at once two seconds after the green at Texas (Josh, 2026-12-21: "all of the cars turn sharply inwards at the same
    // time"). Built afresh on each call: callers keep it.
    public bool TryGetOvalLanesAlongRoad(List<Sample> samples, out float[] inside, out float[] outside)
    {
        inside = outside = null;
        if (track == null || samples == null || samples.Count < 3) return false;
        return BuildOvalLanes(samples, out inside, out outside, false);
    }

    // The two start lanes on an oval: the field lines up two-wide on the racing lanes themselves, the inside column on
    // the Inside lane and the outside column on the Outside lane - or on the ideal, where that keeps a car's width and
    // daylight off the Inside lane all the way round (SplineDriver.StartHighLane, which knows the ideal; this does
    // not). False on a road course.
    public bool TryGetOvalStartLanes(List<Sample> samples, out float[] low, out float[] high) =>
        TryGetOvalLanes(samples, out low, out high);

    // Through the front stretch, moves the lane band - both lanes, and the Middle between them - sideways by one shift
    // per sample: the minimum-curvature path for the band's middle in the room the road leaves either side of it
    // (each lane kept SplineDriver.RoadEdgeMargin off its edge), eased in and out by the front-stretch weight so
    // nothing changes in the turns. The lanes had followed the centreline through a trioval's dog-legs: at Texas
    // turns 1 and 4 are 20-degree kinks of R 141-180 m on a 12 m road, which held every lane to ~181-200 mph and had
    // the field lifting through both every lap, where an out-in-out arc across the spare metre or two is flat out
    // (Josh, 2026-11-30: "all 3 lanes can take a longer arc through these turns whilst not lifting off").
    void StraightenFrontStretchBand(List<Sample> samples, float[] frontStretch, float loopLength, float[] inside, float[] outside)
    {
        if (!ovalLanesStraightenFrontStretch || !FrontStretchRaced || frontStretch == null || inside == null || outside == null) return;
        int n = samples.Count;
        if (n < 5 || frontStretch.Length != n || inside.Length != n || outside.Length != n) return;
        bool any = false;
        for (int i = 0; i < n && !any; i++) any = frontStretch[i] > 1e-3f;
        if (!any) return;
        bool loop = loopLength > 0f;
        int m = loop && (samples[n - 1].position - samples[0].position).sqrMagnitude < 0.25f ? n - 1 : n;
        var centre = new Vector2[m];
        var right = new Vector2[m];
        var lo = new float[m];
        var hi = new float[m];
        var mid = new float[m];
        float margin = SplineDriver.RoadEdgeMargin;
        bool infieldLow = track.LapTurnsLeft();   // the infield (and the apron) on the negative-lateral side
        for (int i = 0; i < m; i++)
        {
            var s = samples[i];
            centre[i] = s.position;
            right[i] = new Vector2(s.tangent.y, -s.tangent.x).normalized;
            float low = Mathf.Min(inside[i], outside[i]), high = Mathf.Max(inside[i], outside[i]);
            float half = s.width * 0.5f;
            // The apron below the inside edge is room too (FrontApronAt, already faded by the front-stretch weight).
            float apron = FrontApronAt(samples, i);
            float edgeLow = -half - (infieldLow ? apron : 0f), edgeHigh = half + (infieldLow ? 0f : apron);
            float w = Mathf.Clamp01(frontStretch[i]);
            mid[i] = 0.5f * (low + high);
            lo[i] = mid[i] + w * Mathf.Min(0f, (edgeLow + margin) - low);
            hi[i] = mid[i] + w * Mathf.Max(0f, (edgeHigh - margin) - high);
        }
        var solved = Draftmaster.Sim.MinCurvatureLine.Solve(centre, right, lo, hi, mid, loop);
        for (int i = 0; i < n; i++)
        {
            int k = i < m ? i : 0;
            float shift = Mathf.Clamp(solved[k], lo[k], hi[k]) - mid[k];
            inside[i] += shift;
            outside[i] += shift;
        }
    }

    [System.NonSerialized] bool _ovalLanesBuilt, _ovalLanesOk;
    [System.NonSerialized] float[] _ovalLanesInside, _ovalLanesOutside;
    [System.NonSerialized] (TrackInfoV2, long, int, float, bool, bool, int) _ovalLanesKey;

    bool BuildOvalLanes(List<Sample> samples, out float[] inside, out float[] outside, bool straightenFrontStretch = true)
    {
        inside = outside = null;
        if (!Draftmaster.Tracks.OvalLanes.AppliesTo(track.name)) return false;
        int n = samples.Count;
        var distance = new float[n];
        var width = new float[n];
        var tangent = new Vector2[n];
        for (int i = 0; i < n; i++)
        {
            distance[i] = samples[i].distance;
            width[i] = samples[i].width;
            tangent[i] = samples[i].tangent;
        }
        float insideSide = Draftmaster.Tracks.OvalLanes.InsideSide(tangent);
        float loopLength = track.closedLoop ? distance[n - 1] : 0f;
        // The front stretch (the trioval at Texas): the lanes from the AI lines open out and move up more there.
        var frontStretch = Draftmaster.Tracks.OvalLanes.FrontStretchWeight(distance, tangent, loopLength);
        // Trained leftmost / rightmost lines (Train Racing Lines Pinned To Anchors) only when asked for: the trainer
        // pins them at the authored anchors but lets them wander between, and at Texas both dived to the inside
        // edge through every corner (left == right for 150 m at a time, the outside lane swinging 13 m sideways
        // mid-corner), nothing like the lines drawn. The authored anchors below are what the lanes follow.
        var trained = ovalLanesFromAiLines && ovalLanesFromTrainedSideLines
            ? Draftmaster.Tracks.TrainedRacingLines.For(track.name) : null;
        if (trained != null && trained.HasSideLines && trained.MatchesLength(distance[n - 1]))
        {
            var left = new float[n];
            var right = new float[n];
            for (int i = 0; i < n; i++)
            {
                left[i] = trained.LeftAt(distance[i]);
                right[i] = trained.RightAt(distance[i]);
            }
            var spec = Draftmaster.Tracks.OvalLanes.Default;
            spec.insideEdgeMargin = spec.outsideEdgeMargin = SplineDriver.RoadEdgeMargin;
            Draftmaster.Tracks.OvalLanes.BuildFromLines(distance, width, left, right, insideSide, loopLength, spec,
                                                        out inside, out outside, 0f, frontStretch);
            if (straightenFrontStretch) StraightenFrontStretchBand(samples, frontStretch, loopLength, inside, outside);
            return true;
        }
        var anchors = ovalLanesFromAiLines ? track.BuildRacingLineAnchors() : null;
        if (anchors != null && anchors.Count > 0)
        {
            float lapLen = distance[n - 1];
            var left = new float[n];
            var right = new float[n];
            for (int i = 0; i < n; i++)
            {
                left[i] = track.GetLateralAt(distance[i], -1f, anchors, lapLen);
                right[i] = track.GetLateralAt(distance[i], +1f, anchors, lapLen);
            }
            Draftmaster.Tracks.OvalLanes.BuildFromLines(distance, width, left, right, insideSide, loopLength,
                                                        Draftmaster.Tracks.OvalLanes.Default, out inside, out outside,
                                                        -1f, frontStretch);
            if (straightenFrontStretch) StraightenFrontStretchBand(samples, frontStretch, loopLength, inside, outside);
            return true;
        }
        Draftmaster.Tracks.OvalLanes.Build(distance, width, insideSide, loopLength,
                                           Draftmaster.Tracks.OvalLanes.Default, out inside, out outside);
        if (straightenFrontStretch) StraightenFrontStretchBand(samples, frontStretch, loopLength, inside, outside);
        return true;
    }

    public List<Sample> SamplePitCenterline()
    {
        if (track == null || !track.hasPitLane || track.pitSegments == null) return new List<Sample>();
        float pitWidth = track.pitDefaultWidth > 0f ? track.pitDefaultWidth : track.defaultWidth;

        // Pit start locked to the pit entry node on the main spline. Use authored-segment walker (skips seam closure samples).
        track.SampleAuthoredSpline(track.pitEntryDistance, out Vector2 pitStartPos, out float pitStartHeading);
        if (Mathf.Abs(track.pitStartLateralOffset) > 1e-4f)
        {
            float h = pitStartHeading * Mathf.Deg2Rad;
            pitStartPos += new Vector2(Mathf.Sin(h), -Mathf.Cos(h)) * track.pitStartLateralOffset;   // right of travel
        }
        pitStartHeading += track.pitStartHeadingOffset;
        track.pitStartPosition = pitStartPos;
        track.pitStartHeading = pitStartHeading;

        return SampleSegments(
            pitStartPos,
            pitStartHeading,
            track.pitSegments,
            pitWidth,
            Mathf.Max(1, track.samplesPerSegment),
            Mathf.Max(0.1f, track.maxArcStepMetres),
            false,
            seg => seg.width <= 0f ? pitWidth : seg.width);
    }

    public Sample SampleAt(float distance, List<Sample> samples = null)
    {
        // No list given: the cached centreline in Play Mode. Resampling the whole lap per call was a
        // per-car, per-step cost on a phone (PlayerVehicleController, PlayerLapRecorder). Build() clears it.
        if (samples == null && Application.isPlaying)
        {
            if (_surfaceCache == null || _surfaceCache.Count < 2) _surfaceCache = SampleCenterline();
            samples = _surfaceCache;
        }
        if (samples == null) samples = SampleCenterline();
        return SampleListAt(samples, distance, track != null && track.closedLoop);
    }

    public Sample SamplePitAt(float distance, List<Sample> samples = null)
    {
        if (samples == null) samples = SamplePitCenterline();
        return SampleListAt(samples, distance, false);
    }

    // True if worldPos sits over a drivable surface (main track OR pit lane). Outputs |lateral| offset from the
    // nearest centreline (m). Uses cached centerlines (invalidated on Build); cheap enough for one car per FixedUpdate.
    public bool IsOnSurface(Vector3 worldPos, out float lateralAbs)
    {
        lateralAbs = 0f;
        if (track == null) return true;
        if (_surfaceCache == null || _surfaceCache.Count < 2) _surfaceCache = SampleCenterline();

        Vector2 local = transform.InverseTransformPoint(worldPos);

        if (OnMainSurface(local, out lateralAbs)) return true;
        if (_surfaceCache.Count < 2) return true; // no usable main centerline — don't penalise

        // The pit lane is drivable too: don't treat it like grass. The band extends past the ribbon on
        // the +normal side to cover the box lane, so parked/box-lane cars keep tarmac physics.
        if (track.hasPitLane)
        {
            if (_pitSurfaceCache == null || _pitSurfaceCache.Count < 2) _pitSurfaceCache = SamplePitCenterline();
            float extra = HasPitBoxLane ? pitBoxLaneWidth * PitBoxSide : 0f;
            if (OnPitBand(_pitSurfaceCache, local, extra, out float pitLat, false))
            {
                lateralAbs = pitLat;
                return true;
            }
        }

        // Free-placed extra ribbons (escape roads, alternate-layout splits) are tarmac too, not grass.
        var extras = ExtraTrackSpline.Active;
        for (int i = 0; i < extras.Count; i++)
        {
            if (extras[i] != null && extras[i].IsOnSurface(worldPos, out float exLat))
            {
                lateralAbs = exLat;
                return true;
            }
        }
        return false;
    }

    // Pull a world point `metres` back TOWARD the main centreline. Track limits are judged on the car, not
    // on a dot: the last things to leave the road are the wheels nearest the middle of it, so a rule that
    // means "all four wheels off" asks about a point half a car width inboard of the car's centre. The
    // shift is clamped at the centreline (it can never push a point out the far side of the track) and a
    // point already on the centreline comes back unchanged.
    public Vector3 InboardOf(Vector3 worldPos, float metres)
    {
        if (track == null || metres <= 0f) return worldPos;
        if (_surfaceCache == null || _surfaceCache.Count < 2) _surfaceCache = SampleCenterline();
        if (_surfaceCache.Count < 2) return worldPos;

        Vector2 local = transform.InverseTransformPoint(worldPos);
        float best = float.MaxValue;
        int bi = 0;
        for (int i = 0; i < _surfaceCache.Count; i++)
        {
            float d = ((Vector2)_surfaceCache[i].position - local).sqrMagnitude;
            if (d < best) { best = d; bi = i; }
        }
        var s = _surfaceCache[bi];
        float lat = Vector2.Dot(local - s.position, s.normal);
        if (Mathf.Abs(lat) < 1e-4f) return worldPos;

        Vector2 shifted = local - s.normal * (Mathf.Sign(lat) * Mathf.Min(metres, Mathf.Abs(lat)));
        Vector3 world = transform.TransformPoint(new Vector3(shifted.x, shifted.y, 0f));
        return new Vector3(world.x, world.y, worldPos.z);
    }

    // Signed band test against the pit centerline: [-width/2, width/2 + extraPlus] along +normal.
    // `extra` widens the band on one side: positive past the +normal edge, negative past the -normal edge.
    // `boundEnds` stops the band at the two ends of the lane (see below). IsOnSurface (grip) still passes false:
    // unbounded, the band runs on for ever in line with the pit entry and exit as phantom tarmac, and Watkins
    // Glen's AI lap leans on it - at 2287 m its line leaves the real road and only that stripe kept it gripped
    // (AIImpactSimTests). Bounding grip too is right but needs that line looked at first.
    static bool OnPitBand(List<Sample> samples, Vector2 local, float extra, out float lateralAbs, bool boundEnds)
    {
        lateralAbs = 0f;
        if (samples == null || samples.Count < 2) return false;
        float best = float.MaxValue;
        int bi = 0;
        for (int i = 0; i < samples.Count; i++)
        {
            float d = ((Vector2)samples[i].position - local).sqrMagnitude;
            if (d < best) { best = d; bi = i; }
        }
        var s = samples[bi];
        float lat = Vector2.Dot(local - s.position, s.normal);
        lateralAbs = Mathf.Abs(lat);
        // Off either end of the lane. The pit lane is not a loop: anywhere in line with its first or last sample
        // is nearest to that sample, however far away, and passed the sideways test. Daytona's back-straight
        // infield read as pit road, so a car broken down there was never retired and held up a whole caution.
        Vector2 neighbour = samples[bi == 0 ? 1 : bi - 1].position;
        float spacing = Vector2.Distance(neighbour, s.position);
        if (boundEnds && Mathf.Abs(Vector2.Dot(local - s.position, s.tangent)) > spacing + 0.01f) return false;
        return lat >= -s.width * 0.5f + Mathf.Min(0f, extra) && lat <= s.width * 0.5f + Mathf.Max(0f, extra);
    }

    // True on the main road itself, edge to edge - including where pit road leaves it and joins it again.
    // Anything asking about a car asks PitRoad, not this or IsOnPitSurface.
    public bool IsOnMainRoad(Vector3 worldPos)
    {
        if (_surfaceCache == null || _surfaceCache.Count < 2) _surfaceCache = SampleCenterline();
        return OnMainSurface(transform.InverseTransformPoint(worldPos), out _);
    }

    // True if worldPos sits over the pit lane (ribbon or box lane) and NOT over the main track surface (IsOnMainRoad,
    // the front stretch's apron included) — the main road wins at the entry/exit blends where the two overlap, so a
    // car passing the pit mouth on track is never located by pit distance.
    public bool IsOnPitSurface(Vector3 worldPos)
    {
        if (track == null || !track.hasPitLane) return false;
        if (_surfaceCache == null || _surfaceCache.Count < 2) _surfaceCache = SampleCenterline();
        if (_pitSurfaceCache == null || _pitSurfaceCache.Count < 2) _pitSurfaceCache = SamplePitCenterline();
        Vector2 local = transform.InverseTransformPoint(worldPos);
        if (OnMainSurface(local, out _)) return false;
        float extra = HasPitBoxLane ? pitBoxLaneWidth * PitBoxSide : 0f;
        return OnPitBand(_pitSurfaceCache, local, extra, out _, true);
    }

    // The banking under a car and which way is downhill, in world space. `distance` is where the car is round the
    // main lap (its AI brain's distance, or the player's projection). Nothing when the car is not on the main
    // road: off it, on the apron or in the pit lane the ground is taken as level.
    public bool BankAt(float distance, Vector3 worldPos, out float bankDeg, out Vector2 downhillWorld)
        => BankAt(distance, worldPos, out bankDeg, out downhillWorld, out _);

    // As above, plus gravity's whole pull on the car in the road's plane (world space, m/s²): down the bank toward
    // the inside at the banking under the car's lane (BankedGrip.BankAcross - the top groove is steeper), and along
    // the lap where the banking is changing under it - downhill off the top of a turn as it flattens onto the
    // straight, uphill climbing into one (BankedGrip.SurfaceHeight).
    public bool BankAt(float distance, Vector3 worldPos, out float bankDeg, out Vector2 downhillWorld, out Vector2 slopeAccelWorld)
    {
        bankDeg = 0f;
        downhillWorld = Vector2.zero;
        slopeAccelWorld = Vector2.zero;
        if (track == null || track.segments == null) return false;
        // Banking a little behind and ahead as well: the road's height changes along the lap only where these differ.
        const float slopeStep = 4f;
        float bank = track.BankingAt(distance);
        float bankBehind = track.BankingAt(distance - slopeStep);
        float bankAhead = track.BankingAt(distance + slopeStep);
        if (Mathf.Abs(bank) < 0.01f && Mathf.Abs(bankBehind) < 0.01f && Mathf.Abs(bankAhead) < 0.01f) return false;

        // The cached centreline: SampleAt without a list rebuilds the whole thing, and this runs for every car
        // every physics step.
        if (_surfaceCache == null || _surfaceCache.Count < 2) _surfaceCache = SampleCenterline();
        var s = SampleAt(distance, _surfaceCache);
        Vector2 local = transform.InverseTransformPoint(worldPos);
        float lateral = Vector2.Dot(local - s.position, s.normal);
        // The front stretch's apron is road too (FrontApronAt): banked as the bottom edge of the road above it.
        float apronHere = IsInsideLateral(lateral) ? FrontApronAtDistance(distance) : 0f;
        if (Mathf.Abs(lateral) > s.width * 0.5f + Mathf.Max(0.5f, apronHere)) return false;

        // Sample normal is the right of travel; the bottom of the banking is the inside of the lap.
        bool turnsLeft = track.LapTurnsLeft();
        Vector2 downLocal = turnsLeft ? -s.normal : s.normal;
        downhillWorld = ((Vector2)transform.TransformDirection(new Vector3(downLocal.x, downLocal.y, 0f))).normalized;
        Vector2 fwdWorld = ((Vector2)transform.TransformDirection(new Vector3(s.tangent.x, s.tangent.y, 0f))).normalized;

        // How far up the road the car is: 0 at the bottom (inside) edge, 1 at the top (outside) edge.
        float width = Mathf.Max(s.width, 0.1f);
        float up = turnsLeft ? lateral : -lateral;
        float across = Mathf.Clamp01(up / width + 0.5f);

        bankDeg = Draftmaster.Sim.BankedGrip.BankAcross(bank, across);
        float alongAccel = Draftmaster.Sim.BankedGrip.AlongTrackAccel(bankBehind, bankAhead, 2f * slopeStep, across, width);
        slopeAccelWorld = downhillWorld * Draftmaster.Sim.BankedGrip.DownslopeAccel(bankDeg) + fwdWorld * alongAccel;
        return Mathf.Abs(bankDeg) >= 0.01f || Mathf.Abs(alongAccel) > 1e-4f;
    }

    // Project a WORLD position onto the main centerline and return its distance (m) along the spline.
    // Lets a free-driven car (the player) be located on the track for gap maths against the AI field.
    // Uses the cached centerline (invalidated on Build); cheap enough for one query per FixedUpdate.
    public float NearestCenterlineDistance(Vector3 worldPos)
    {
        if (_surfaceCache == null || _surfaceCache.Count < 2) _surfaceCache = SampleCenterline();
        return NearestDistanceOnSamples(transform.InverseTransformPoint(worldPos), _surfaceCache);
    }

    // Same projection against the PIT centerline — used to rejoin the pit lane without a positional jump.
    public float NearestPitDistance(Vector3 worldPos)
    {
        if (_pitSurfaceCache == null || _pitSurfaceCache.Count < 2) _pitSurfaceCache = SamplePitCenterline();
        return NearestDistanceOnSamples(transform.InverseTransformPoint(worldPos), _pitSurfaceCache);
    }

    static float NearestDistanceOnSamples(Vector2 local, List<Sample> samples)
    {
        if (samples == null || samples.Count < 2) return 0f;

        float best = float.MaxValue;
        int bi = 0;
        for (int i = 0; i < samples.Count; i++)
        {
            float d = ((Vector2)samples[i].position - local).sqrMagnitude;
            if (d < best) { best = d; bi = i; }
        }

        // Refine to sub-sample accuracy by projecting onto the segment toward the closer neighbour.
        int ni = bi;
        float bestN = float.MaxValue;
        if (bi > 0) { float d = ((Vector2)samples[bi - 1].position - local).sqrMagnitude; if (d < bestN) { bestN = d; ni = bi - 1; } }
        if (bi < samples.Count - 1) { float d = ((Vector2)samples[bi + 1].position - local).sqrMagnitude; if (d < bestN) { bestN = d; ni = bi + 1; } }

        var a = samples[bi];
        var b = samples[ni];
        Vector2 ab = (Vector2)b.position - (Vector2)a.position;
        float denom = ab.sqrMagnitude;
        float t = denom > 1e-6f ? Mathf.Clamp01(Vector2.Dot(local - (Vector2)a.position, ab) / denom) : 0f;
        return Mathf.Lerp(a.distance, b.distance, t);
    }

    // OnSampleSurface against the main centreline, through a spatial grid. Every car asks this every physics
    // step, and the brute-force nearest-sample walk over the whole lap was a measurable slice of a 44-car
    // frame on a phone. Each grid cell lists every sample within GridReach of it, so whenever the true nearest
    // sample is within GridReach of the point it is in the point's cell list and the answer is identical;
    // when nothing in the cell is that close (well off the road), the exact full walk runs instead.
    const float GridCell = 16f;
    float _gridReach;
    Vector2 _gridMin;
    int _gridW, _gridH;
    List<int>[] _surfaceGrid;

    bool OnMainSurface(Vector2 local, out float lateralAbs)
    {
        var samples = _surfaceCache;
        if (samples == null || samples.Count < 2)
            return OnSampleSurface(samples, local, out lateralAbs);
        if (Application.isPlaying && _surfaceGrid == null) BuildSurfaceGrid(samples);

        int cx = Mathf.FloorToInt((local.x - _gridMin.x) / GridCell);
        int cy = Mathf.FloorToInt((local.y - _gridMin.y) / GridCell);
        if (_surfaceGrid != null && cx >= 0 && cy >= 0 && cx < _gridW && cy < _gridH)
        {
            var cell = _surfaceGrid[cy * _gridW + cx];
            if (cell != null)
            {
                float best = float.MaxValue;
                int bi = -1;
                for (int k = 0; k < cell.Count; k++)
                {
                    float d = ((Vector2)samples[cell[k]].position - local).sqrMagnitude;
                    if (d < best) { best = d; bi = cell[k]; }
                }
                if (bi >= 0 && best <= _gridReach * _gridReach)
                    return WithinMainRoad(samples, bi, local, out lateralAbs);
            }
        }
        {
            float best = float.MaxValue;
            int bi = 0;
            for (int i = 0; i < samples.Count; i++)
            {
                float d = ((Vector2)samples[i].position - local).sqrMagnitude;
                if (d < best) { best = d; bi = i; }
            }
            return WithinMainRoad(samples, bi, local, out lateralAbs);
        }
    }

    // On the road at sample bi: within half its width of the centreline, or below the inside edge on the front
    // stretch's apron (FrontApronAt).
    bool WithinMainRoad(List<Sample> samples, int bi, Vector2 local, out float lateralAbs)
    {
        var s = samples[bi];
        float lat = Vector2.Dot(local - (Vector2)s.position, s.normal);
        lateralAbs = Mathf.Abs(lat);
        float half = s.width * 0.5f;
        if (lateralAbs <= half) return true;
        float apron = FrontApronAt(samples, bi);
        return apron > 0f && IsInsideLateral(lat) && lateralAbs <= half + apron;
    }

    // An oval raced in lanes - not a plate superspeedway (Daytona, Talladega), whose packs Josh wants left as they are:
    // the front-stretch lane straightening and apron apply here.
    bool FrontStretchRaced => track != null && Draftmaster.Tracks.OvalLanes.AppliesTo(track.name)
        && Draftmaster.Tracks.TrackDimensions.TryGet(track.name, out var row) && row.kind != Draftmaster.Tracks.TrackKind.Superspeedway;

    // A lateral (m, + right of travel) on the infield side of the centreline.
    bool IsInsideLateral(float lateral) => track != null && (track.LapTurnsLeft() ? lateral < 0f : lateral > 0f);

    // ---- The front stretch's apron ----
    //
    // A trioval's apron does not need to be one (Josh, 2026-11-30: "the cars are allowed to run across it in the
    // trioval and use the full width"): through the front stretch the paved strip below the inside edge is racing
    // surface. Per centreline sample, the metres of it that count: what is actually paved there (SurfaceField,
    // TarmacRunoff), at most frontStretchApronMetres, times the front-stretch weight - so it fades in after turn 4 and
    // out before turn 1, and the apron pit road's traffic uses through the turns stays an apron.
    float[] _frontApron;
    List<Sample> _frontApronFor;
    int _frontApronSurfaceVersion = -1;
    float _frontApronMetresUsed = -1f;

    float FrontApronAt(List<Sample> samples, int i)
    {
        if (samples == null || i < 0 || i >= samples.Count) return 0f;
        if (!ReferenceEquals(_frontApronFor, samples) || _frontApron == null || _frontApron.Length != samples.Count
            || _frontApronSurfaceVersion != SurfaceField.Version || _frontApronMetresUsed != frontStretchApronMetres)
        {
            _frontApron = MeasureFrontApron(samples);
            _frontApronFor = samples;
            _frontApronSurfaceVersion = SurfaceField.Version;
            _frontApronMetresUsed = frontStretchApronMetres;
        }
        return _frontApron[i];
    }

    // The front-stretch apron (m of racing surface below the inside edge) at `distance` round the lap.
    public float FrontApronAtDistance(float distance)
    {
        if (_surfaceCache == null || _surfaceCache.Count < 2) _surfaceCache = SampleCenterline();
        var samples = _surfaceCache;
        if (samples.Count < 2) return 0f;
        float total = samples[samples.Count - 1].distance;
        if (track.closedLoop && total > 0f) distance = ((distance % total) + total) % total;
        int lo = 0, hi = samples.Count - 1;
        while (lo < hi - 1)
        {
            int mid = (lo + hi) >> 1;
            if (samples[mid].distance <= distance) lo = mid;
            else hi = mid;
        }
        float a = FrontApronAt(samples, lo), b = FrontApronAt(samples, hi);
        float denom = samples[hi].distance - samples[lo].distance;
        float t = denom > 0f ? Mathf.Clamp01((distance - samples[lo].distance) / denom) : 0f;
        return Mathf.Lerp(a, b, t);
    }

    float[] MeasureFrontApron(List<Sample> samples)
    {
        int n = samples.Count;
        var apron = new float[n];
        if (track == null || frontStretchApronMetres <= 0f || n < 3 || !FrontStretchRaced) return apron;
        var distance = new float[n];
        var tangent = new Vector2[n];
        for (int i = 0; i < n; i++) { distance[i] = samples[i].distance; tangent[i] = samples[i].tangent; }
        float loopLength = track.closedLoop ? distance[n - 1] : 0f;
        var weight = Draftmaster.Tracks.OvalLanes.FrontStretchWeight(distance, tangent, loopLength);
        float inside = track.LapTurnsLeft() ? -1f : 1f;
        const float step = 0.5f;
        for (int i = 0; i < n; i++)
        {
            if (weight[i] <= 1e-3f) continue;
            var s = samples[i];
            float half = s.width * 0.5f, paved = 0f;
            for (float x = step * 0.5f; x < frontStretchApronMetres; x += step)
            {
                Vector2 lp = s.position + s.normal * (inside * (half + x));
                Vector3 world = transform.TransformPoint(new Vector3(lp.x, lp.y, 0f));
                if (!SurfaceField.TryGetSurface(world, out var surf) || surf != TrackEnvironment.SurfaceType.TarmacRunoff) break;
                paved = Mathf.Min(frontStretchApronMetres, x + step * 0.5f);
            }
            apron[i] = paved * weight[i];
        }
        return apron;
    }

    void BuildSurfaceGrid(List<Sample> samples)
    {
        float maxHalfWidth = 0f, maxStep = 0f;
        Vector2 min = samples[0].position, max = min;
        for (int i = 0; i < samples.Count; i++)
        {
            Vector2 p = samples[i].position;
            min = Vector2.Min(min, p);
            max = Vector2.Max(max, p);
            maxHalfWidth = Mathf.Max(maxHalfWidth, samples[i].width * 0.5f);
            if (i > 0) maxStep = Mathf.Max(maxStep, Vector2.Distance(p, samples[i - 1].position));
        }
        // Far enough that a point anywhere on the road has its nearest sample inside it.
        _gridReach = maxHalfWidth + Mathf.Max(0f, frontStretchApronMetres) + maxStep + 2f;
        _gridMin = min - Vector2.one * (_gridReach + GridCell);
        _gridW = Mathf.CeilToInt((max.x - _gridMin.x + _gridReach + GridCell) / GridCell) + 1;
        _gridH = Mathf.CeilToInt((max.y - _gridMin.y + _gridReach + GridCell) / GridCell) + 1;
        _surfaceGrid = new List<int>[_gridW * _gridH];

        int reachCells = Mathf.CeilToInt(_gridReach / GridCell);
        for (int i = 0; i < samples.Count; i++)
        {
            Vector2 p = samples[i].position;
            int cx = Mathf.FloorToInt((p.x - _gridMin.x) / GridCell);
            int cy = Mathf.FloorToInt((p.y - _gridMin.y) / GridCell);
            for (int y = Mathf.Max(0, cy - reachCells); y <= Mathf.Min(_gridH - 1, cy + reachCells); y++)
            for (int x = Mathf.Max(0, cx - reachCells); x <= Mathf.Min(_gridW - 1, cx + reachCells); x++)
            {
                ref var cell = ref _surfaceGrid[y * _gridW + x];
                (cell ??= new List<int>(8)).Add(i);
            }
        }
    }

    // Nearest-sample test: is local within half-width of this centerline? Outputs |lateral| from it.
    // Public+static: ExtraTrackSpline runs the same test against its own centerline.
    public static bool OnSampleSurface(List<Sample> samples, Vector2 local, out float lateralAbs)
    {
        lateralAbs = 0f;
        if (samples == null || samples.Count < 2) return false;
        float best = float.MaxValue;
        int bi = 0;
        for (int i = 0; i < samples.Count; i++)
        {
            float d = ((Vector2)samples[i].position - local).sqrMagnitude;
            if (d < best) { best = d; bi = i; }
        }
        var s = samples[bi];
        lateralAbs = Mathf.Abs(Vector2.Dot(local - s.position, s.normal));
        return lateralAbs <= s.width * 0.5f;
    }

    static Sample SampleListAt(List<Sample> samples, float distance, bool loop)
    {
        if (samples.Count == 0) return default;
        if (samples.Count == 1) return samples[0];

        float total = samples[samples.Count - 1].distance;
        if (loop && total > 0f) distance = ((distance % total) + total) % total;

        int lo = 0, hi = samples.Count - 1;
        while (lo < hi - 1)
        {
            int mid = (lo + hi) >> 1;
            if (samples[mid].distance <= distance) lo = mid;
            else hi = mid;
        }
        var a = samples[lo];
        var b = samples[hi];
        float denom = b.distance - a.distance;
        float t = denom > 0f ? Mathf.Clamp01((distance - a.distance) / denom) : 0f;
        Vector2 tan = Vector2.Lerp(a.tangent, b.tangent, t);
        if (tan.sqrMagnitude > 0) tan.Normalize();
        else tan = a.tangent;
        Vector2 nrm = new Vector2(tan.y, -tan.x);
        return new Sample
        {
            position = Vector2.Lerp(a.position, b.position, t),
            tangent = tan,
            normal = nrm,
            width = Mathf.Lerp(a.width, b.width, t),
            distance = distance
        };
    }

    public static List<Sample> SampleSegments(
        Vector2 startPos,
        float startHeading,
        TrackInfoV2.TrackSegment[] segments,
        float defaultWidth,
        int minSpp,
        float step,
        bool closedLoop,
        System.Func<TrackInfoV2.TrackSegment, float> widthFn)
    {
        var samples = new List<Sample>();
        if (segments == null || segments.Length == 0) return samples;

        Vector2 pos = startPos;
        float headingDeg = startHeading;
        float cumulativeDistance = 0f;

        EmitSample(samples, pos, headingDeg, widthFn(segments[0]), cumulativeDistance);

        for (int segIndex = 0; segIndex < segments.Length; segIndex++)
        {
            var seg = segments[segIndex];
            if (seg.length <= 0f) continue;

            TrackInfoV2.TrackSegment nextSeg;
            if (segIndex < segments.Length - 1) nextSeg = segments[segIndex + 1];
            else if (closedLoop) nextSeg = segments[0];
            else nextSeg = seg;
            float wA = widthFn(seg);
            float wB = widthFn(nextSeg);
            int spp = Mathf.Max(minSpp, Mathf.CeilToInt(seg.length / step));

            if (seg.type == TrackInfoV2.SegmentType.Straight)
            {
                Vector2 dir = HeadingToDir(headingDeg);
                Vector2 sPos = pos;
                for (int s = 1; s <= spp; s++)
                {
                    float t = s / (float)spp;
                    Vector2 p = sPos + dir * seg.length * t;
                    float w = Mathf.Lerp(wA, wB, t);
                    float d = cumulativeDistance + seg.length * t;
                    EmitSample(samples, p, headingDeg, w, d);
                }
                pos = sPos + dir * seg.length;
                cumulativeDistance += seg.length;
            }
            else // Turn
            {
                float angleRad = seg.angle * Mathf.Deg2Rad;
                if (Mathf.Abs(angleRad) < 0.0001f)
                {
                    Vector2 dir = HeadingToDir(headingDeg);
                    pos += dir * seg.length;
                    cumulativeDistance += seg.length;
                    EmitSample(samples, pos, headingDeg, wB, cumulativeDistance);
                    continue;
                }

                float radius = seg.length / Mathf.Abs(angleRad);
                Vector2 forward = HeadingToDir(headingDeg);
                Vector2 toCentre = (seg.angle >= 0f)
                    ? new Vector2(-forward.y, forward.x)
                    : new Vector2(forward.y, -forward.x);
                Vector2 centre = pos + toCentre * radius;

                Vector2 startRadial = pos - centre;
                float startAngle = Mathf.Atan2(startRadial.y, startRadial.x);

                for (int s = 1; s <= spp; s++)
                {
                    float t = s / (float)spp;
                    float a = startAngle + angleRad * t;
                    Vector2 p = centre + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius;
                    float headingHere = headingDeg + seg.angle * t;
                    float w = Mathf.Lerp(wA, wB, t);
                    float d = cumulativeDistance + seg.length * t;
                    EmitSample(samples, p, headingHere, w, d);
                }

                pos = centre + new Vector2(Mathf.Cos(startAngle + angleRad), Mathf.Sin(startAngle + angleRad)) * radius;
                headingDeg += seg.angle;
                cumulativeDistance += seg.length;
            }
        }

        // Stitch the loop seam: if closed, add samples interpolating final pos back to startPos so the car travels
        // continuously across the join instead of teleporting. Authoring imprecision in segment sums lands here.
        if (closedLoop)
        {
            float closeDist = Vector2.Distance(pos, startPos);
            if (closeDist > 0.01f)
            {
                int spp = Mathf.Max(minSpp, Mathf.CeilToInt(closeDist / step));
                Vector2 dir = (startPos - pos) / closeDist;
                float closeHeading = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg;
                float wA = widthFn(segments[segments.Length - 1]);
                float wB = widthFn(segments[0]);
                Vector2 sPos = pos;
                for (int s = 1; s <= spp; s++)
                {
                    float t = s / (float)spp;
                    Vector2 p = sPos + dir * (closeDist * t);
                    float headingHere = Mathf.LerpAngle(headingDeg, closeHeading, t);
                    float w = Mathf.Lerp(wA, wB, t);
                    float d = cumulativeDistance + closeDist * t;
                    EmitSample(samples, p, headingHere, w, d);
                }
                cumulativeDistance += closeDist;
            }
        }

        return samples;
    }

    static Vector2 HeadingToDir(float headingDeg)
    {
        float r = headingDeg * Mathf.Deg2Rad;
        return new Vector2(Mathf.Cos(r), Mathf.Sin(r));
    }

    static void EmitSample(List<Sample> samples, Vector2 pos, float headingDeg, float width, float distance)
    {
        Vector2 t = HeadingToDir(headingDeg);
        Vector2 n = new Vector2(t.y, -t.x);
        samples.Add(new Sample
        {
            position = pos,
            tangent = t,
            normal = n,
            width = width,
            distance = distance
        });
    }

    void DrawRacingLineCurve(List<Sample> samples, List<TrackInfoV2.RacingLineAnchor> anchors, float lineFactor, Color color)
    {
        Gizmos.color = color;
        Vector3 prev = Vector3.zero;
        float loopLen = samples.Count > 0 ? samples[samples.Count - 1].distance : 0f;
        for (int i = 0; i < samples.Count; i++)
        {
            var s = samples[i];
            Vector2 right = new Vector2(s.tangent.y, -s.tangent.x);
            float lateral = track.GetLateralAt(s.distance, lineFactor, anchors, loopLen);
            Vector2 p = s.position + right * lateral;
            Vector3 w = transform.TransformPoint(new Vector3(p.x, p.y, 0));
            if (i > 0) Gizmos.DrawLine(prev, w);
            prev = w;
        }
    }

    void DrawLaneGizmo(List<Sample> samples, float[] lateral, Color color)
    {
        Gizmos.color = color;
        Vector3 prev = Vector3.zero;
        for (int i = 0; i < samples.Count; i++)
        {
            var s = samples[i];
            Vector2 p = s.position + new Vector2(s.tangent.y, -s.tangent.x) * lateral[i];
            Vector3 w = transform.TransformPoint(new Vector3(p.x, p.y, 0));
            if (i > 0) Gizmos.DrawLine(prev, w);
            prev = w;
        }
    }

    void OnDrawGizmos()
    {
        if (!drawGizmos || track == null) return;
        var samples = SampleCenterline();
        if (samples.Count < 2) return;

        if (drawOvalLanesGizmo && TryGetOvalLanes(samples, out var insideLane, out var outsideLane))
        {
            DrawLaneGizmo(samples, insideLane, insideLaneColor);
            DrawLaneGizmo(samples, outsideLane, outsideLaneColor);
        }

        if (drawCenterlineGizmo)
        {
            Gizmos.color = Color.yellow;
            for (int i = 1; i < samples.Count; i++)
            {
                Vector3 a = transform.TransformPoint(new Vector3(samples[i - 1].position.x, samples[i - 1].position.y, 0));
                Vector3 b = transform.TransformPoint(new Vector3(samples[i].position.x, samples[i].position.y, 0));
                Gizmos.DrawLine(a, b);
            }
        }

        Gizmos.color = Color.green;
        Vector3 sp = transform.TransformPoint(new Vector3(track.startPosition.x, track.startPosition.y, 0));
        Gizmos.DrawCube(sp, Vector3.one * 4f);

        if (track.hasPitLane)
        {
            var pitSamples = SamplePitCenterline();
            Gizmos.color = new Color(1f, 0.6f, 0f);
            for (int i = 1; i < pitSamples.Count; i++)
            {
                Vector3 a = transform.TransformPoint(new Vector3(pitSamples[i - 1].position.x, pitSamples[i - 1].position.y, 0));
                Vector3 b = transform.TransformPoint(new Vector3(pitSamples[i].position.x, pitSamples[i].position.y, 0));
                Gizmos.DrawLine(a, b);
            }

            // Entry/exit markers on the main spline + connector lines to pit ends
            var entrySample = SampleAt(track.pitEntryDistance, samples);
            var exitSample = SampleAt(track.pitExitDistance, samples);
            Vector3 entry = transform.TransformPoint(new Vector3(entrySample.position.x, entrySample.position.y, 0));
            Vector3 exit = transform.TransformPoint(new Vector3(exitSample.position.x, exitSample.position.y, 0));
            Gizmos.color = new Color(0.2f, 1f, 0.4f);
            Gizmos.DrawWireSphere(entry, 4f);
            Gizmos.color = new Color(1f, 0.4f, 0.4f);
            Gizmos.DrawWireSphere(exit, 4f);
            if (pitSamples.Count > 0)
            {
                Vector3 pitStart = transform.TransformPoint(new Vector3(pitSamples[0].position.x, pitSamples[0].position.y, 0));
                Vector3 pitEnd = transform.TransformPoint(new Vector3(pitSamples[pitSamples.Count - 1].position.x, pitSamples[pitSamples.Count - 1].position.y, 0));
                Gizmos.color = new Color(0.2f, 1f, 0.4f, 0.5f);
                Gizmos.DrawLine(entry, pitStart);
                Gizmos.color = new Color(1f, 0.4f, 0.4f, 0.5f);
                Gizmos.DrawLine(exit, pitEnd);
            }
        }

        if (drawRacingLineGizmo && samples.Count >= 2)
        {
            var anchors = track.BuildRacingLineAnchors();
            if (anchors.Count > 0)
            {
                if (drawLeftRightBounds)
                {
                    DrawRacingLineCurve(samples, anchors, -1f, leftLineColor);
                    DrawRacingLineCurve(samples, anchors, +1f, rightLineColor);
                }
                DrawRacingLineCurve(samples, anchors, 0f, idealLineColor);

                Gizmos.color = idealLineColor;
                // The points the ideal line is built from (straight apexes and merged corner exits/entries shape only
                // the side lines, so they get no marker); points the generator added to keep it off the apron are smaller.
                for (int i = 0; i < anchors.Count; i++)
                {
                    var anchor = anchors[i];
                    if (!anchor.InIdeal) continue;
                    var s = SampleAt(anchor.distance, samples);
                    Vector2 right = new Vector2(s.tangent.y, -s.tangent.x);
                    Vector2 p = s.position + right * anchor.ideal;
                    Vector3 w = transform.TransformPoint(new Vector3(p.x, p.y, 0));
                    Gizmos.DrawWireSphere(w, anchor.shapeOnly ? anchorMarkerRadius * 0.5f : anchorMarkerRadius);
                }
            }
        }
    }
}
