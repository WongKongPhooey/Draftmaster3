using UnityEngine;

// What every tyre wall looks like and how soft it is. The walls themselves are drawn per track
// (TrackEnvironment.tyreWalls, in the Track Environment Builder's inspector).
//
// The material's texture is one tile of the wall seen from above, tiling left to right along it. It is fitted to the
// wall's thickness, whatever size it is drawn at: 16 px tall is the project's 12.8 px/m.
//
// One instance lives at Resources/Track/TyreWallStyle.asset (Default).
[CreateAssetMenu(fileName = "TyreWallStyle", menuName = "Racetrack/Tyre Wall Style", order = 5)]
public class TyreWallStyle : ScriptableObject
{
    public const string ResourcePath = "Track/TyreWallStyle";

    [Tooltip("Material with the tileable tyre wall texture. Tiles left to right along the wall; its height is the wall's thickness.")]
    public Material material;
    [Tooltip("Thickness of the wall (m). A car is 2.5 m wide.")]
    public float thickness = 1.25f;
    [Tooltip("How far (m) a car sinks into the tyres before the wall stops it. The tyres fold back to its bodywork.")]
    public float softness = 0.2f;
    [Tooltip("The deepest a dent can get (m). Always short of the middle of the wall, so a hit never opens a gap.")]
    public float maxDent = 0.4f;
    [Tooltip("Sorting order added to the barriers' for the tyres.")]
    public int sortingOffset = 0;

    static TyreWallStyle _default;

    public static TyreWallStyle Default =>
        _default != null ? _default : _default = Resources.Load<TyreWallStyle>(ResourcePath);
}
