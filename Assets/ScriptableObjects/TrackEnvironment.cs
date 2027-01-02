using UnityEngine;

[CreateAssetMenu(fileName = "TrackEnvironment", menuName = "Racetrack/Track Environment", order = 3)]
public class TrackEnvironment : ScriptableObject
{
    [Header("Strip Decorations (kerbs, gravel, white lines, pit-wall ribbons)")]
    public Strip[] strips;

    [Header("Point Decorations (prefabs placed along the spline)")]
    public Decoration[] decorations;

    [Header("Barriers — auto-generated per segment, both sides")]
    public bool generateBarriers = true;
    [Tooltip("Build the auto barrier on the RIGHT of travel (BarrierSide.Inner - the outside wall on an anticlockwise oval).")]
    public bool innerSideBarrier = true;
    [Tooltip("Build the auto barrier on the LEFT of travel (BarrierSide.Outer - the infield wall on an anticlockwise oval). Off where the infield is open: Daytona's apron runs onto grass. Hand-drawn manual sections are still built.")]
    public bool outerSideBarrier = true;
    [Tooltip("Offset (m) from the RIGHT track edge for the inner barrier. Positive = further right (outboard).")]
    public float innerEdgeOffset = 0f;
    [Tooltip("Offset (m) from the LEFT track edge for the outer barrier. Positive = further left (outboard).")]
    public float outerEdgeOffset = 10f;
    [Tooltip("Per-segment overrides for the inner/outer barrier offset. Any segment not listed uses the global values above.")]
    public BarrierOffsetOverride[] barrierOffsets;
    public float barrierWidth = 1f;
    [Tooltip("Draw barriers as the previous game's SAFER barrier (inner wall, impact absorbers, outer wall, catch " +
             "fence — Resources/Track/SaferBarrierStyle, built off Prefabs/SaferBarrier). Its track-side face sits " +
             "where the plain barrier's did and the collider is unchanged; the extra depth goes outboard. Off = the " +
             "plain barrierMaterial strip.")]
    public bool saferBarrier = true;
    public Material barrierMaterial;
    public int barrierSortingOrder = 2;
    public float barrierUvLengthScale = 1f;
    [Tooltip("Add a solid collider to every barrier section.")]
    public bool barrierColliders = true;
    [Tooltip("Hand-drawn barrier spans. Each replaces the auto barrier on one side from a start segment boundary to an end segment boundary, drawing straight lines through the anchors and any hand-placed points between.")]
    public ManualBarrierSection[] manualSections;

    [Header("Tire Walls — straight single rows of tires, drawn by hand")]
    [Tooltip("Each is one straight line of tires between two points in track-local space. Solid like a barrier, dents a little when hit. Draw them from the Tire Walls section of the Track Environment Builder. Look and softness: Resources/Track/TyreWallStyle.")]
    public TyreWallLine[] tyreWalls;

    [Header("Barrier Gaps — openings for pit lane, service roads, etc.")]
    [Tooltip("Cut openings out of a specific barrier. Pick the barrier (side + segment index, e.g. Inner 2 = Barrier_Inner_2) and the start/end position in metres from the START of that barrier segment. Removes mesh + collider. Works on auto and manual (hand-drawn) sections.")]
    public BarrierGap[] barrierGaps;

    [Header("Runoff Areas — hand-drawn surface polygons (tarmac runoff, grass, gravel)")]
    [Tooltip("Filled polygons placed beside the track. Each is classified by surface type and rendered with that type's material (or a per-area override).")]
    public RunoffArea[] runoffAreas;
    [Tooltip("Default material for Tarmac-runoff areas (used when an area has no override).")]
    public Material tarmacRunoffMaterial;
    [Tooltip("Default material for Grass areas.")]
    public Material grassMaterial;
    [Tooltip("Default material for Gravel areas.")]
    public Material gravelMaterial;
    [Tooltip("Sorting order for runoff meshes. Ground is -100, ExtraTrackSpline ribbons -2, main track 0 — keep runoff between ground and the extra ribbons so escape roads draw over their runoff aprons.")]
    public int runoffSortingOrder = -10;

    [Tooltip("Spacing between strip vertex rows in metres. Lower = smoother strips on tight curves, more triangles.")]
    public float stripSampleSpacing = 2f;

    public enum SplineRef { Main, Pit }

    // Kerb is appended last on purpose: these are serialized by index in authored runoff areas.
    // It is registered by the strip builder (not by a runoff area) so a painted kerb drives like
    // sealed track — a little less grip, but no grass physics and no surface spray.
    public enum SurfaceType { TarmacRunoff, Grass, Gravel, Kerb }
    public enum LateralAnchor { Centerline, LeftEdge, RightEdge }

    [System.Serializable]
    public struct Strip
    {
        public string label;
        public SplineRef useSpline;
        [Tooltip("Anchor for the lateralOffset value: Centerline = distance from track centre; LeftEdge / RightEdge = distance from that edge of the track, so the strip tracks the track edge when width varies.")]
        public LateralAnchor anchor;

        [Header("Span (segment-anchored, like barrier gaps)")]
        [Tooltip("Segment the strip starts on (index into the chosen spline's segments).")]
        public int startSegmentIndex;
        [Tooltip("Strip start, metres from the START of that segment.")]
        public float startDistance;
        [Tooltip("Segment the strip ends on (index into the chosen spline's segments). Same segment as start is fine.")]
        public int endSegmentIndex;
        [Tooltip("Strip end, metres from the START of the end segment.")]
        public float endDistance;
        [Tooltip("Lateral offset from the chosen anchor, metres. Positive = right of travel direction.")]
        public float lateralOffset;
        [Tooltip("Strip width in metres.")]
        public float width;
        [Tooltip("Sorting order. Higher draws above the track surface.")]
        public int sortingOrder;
        public Material material;
        [Tooltip("Texture tiling along the strip length. 1 = one repeat per metre.")]
        public float uvLengthScale;
    }

    public enum BarrierSide { Inner, Outer }

    [System.Serializable]
    public struct BarrierOffsetOverride
    {
        [Tooltip("Track segment index (the N in Barrier_*_N) to override.")]
        public int segmentIndex;
        [Tooltip("Inner-barrier offset (m) from the right track edge for this segment.")]
        public float innerOffset;
        [Tooltip("Outer-barrier offset (m) from the left track edge for this segment.")]
        public float outerOffset;
    }

    [System.Serializable]
    public struct RunoffArea
    {
        [Tooltip("Optional name, e.g. \"Turn 1 gravel trap\".")]
        public string label;
        [Tooltip("Surface type — picks the default material and (later) the grip model.")]
        public SurfaceType surface;
        [Tooltip("Polygon outline in track-local space, in order. 3+ points.")]
        public Vector2[] points;
        [Tooltip("Optional material override. Empty = use the surface type's default material.")]
        public Material materialOverride;
    }

    [System.Serializable]
    public struct BarrierGap
    {
        [Tooltip("Optional name, e.g. \"Pit entry\" or \"Garage access\".")]
        public string label;
        [Tooltip("Which side's barrier to open: Inner or Outer.")]
        public BarrierSide side;
        [Tooltip("Barrier segment to open — the N in Barrier_Inner_N / Barrier_Outer_N (the track segment index).")]
        public int segmentIndex;
        [Tooltip("Gap start, metres from the START of that barrier segment.")]
        public float startDistance;
        [Tooltip("Gap end, metres from the start of that barrier segment.")]
        public float endDistance;
    }

    // Which boundary of a segment an anchor sits on.
    public enum SegmentEnd { Start, End }

    [System.Serializable]
    public struct ManualBarrierSection
    {
        [Tooltip("Optional name, e.g. \"Pit wall\" or \"Turn 5 tyre stack\".")]
        public string label;
        [Tooltip("Which side's barrier this span replaces: Inner or Outer.")]
        public BarrierSide side;

        [Header("Start anchor")]
        [Tooltip("Segment whose boundary the manual barrier starts at.")]
        public int startSegmentIndex;
        [Tooltip("Which end of the start segment to anchor to.")]
        public SegmentEnd startEnd;

        [Header("End anchor")]
        [Tooltip("Segment whose boundary the manual barrier ends at.")]
        public int endSegmentIndex;
        [Tooltip("Which end of the end segment to anchor to.")]
        public SegmentEnd endEnd;

        [Tooltip("Hand-placed track-local points between the two anchors, in order. The barrier is straight lines: startAnchor → points[0] → … → endAnchor.")]
        public Vector2[] manualPoints;
    }

    [System.Serializable]
    public struct TyreWallLine
    {
        [Tooltip("Optional name, e.g. \"Turn 5 exit\".")]
        public string label;
        [Tooltip("One end of the wall's middle line, track-local.")]
        public Vector2 start;
        [Tooltip("The other end.")]
        public Vector2 end;
    }

    [System.Serializable]
    public struct Decoration
    {
        public string label;
        public SplineRef useSpline;
        [Tooltip("Anchor for the lateralOffset value: Centerline, LeftEdge or RightEdge.")]
        public LateralAnchor anchor;
        [Tooltip("Distance along the spline, in metres.")]
        public float distance;
        [Tooltip("Lateral offset from the chosen anchor. Positive = right of travel direction.")]
        public float lateralOffset;
        [Tooltip("Extra rotation in degrees applied on top of the spline tangent.")]
        public float rotationOffset;
        [Tooltip("Optional scale override. Leave (0,0) to use the prefab's own scale.")]
        public Vector2 scale;
        public GameObject prefab;
    }
}
