using UnityEngine;

// Keeps a world-placed piece of the title scenery (the crowd stand) standing behind the outer wall, whatever
// shape the screen is.
//
// TitleTrackBackdrop and TitleCrashScene hang the track off the screen's RIGHT edge, so the wall moves across
// the world as the aspect changes: about a metre and a half left of its 16:9 spot on a 4:3 iPad, a couple of
// metres right on a 19.5:9 phone. The crowd stand was a fixed object, so on an iPad it stood out on the tarmac
// and the crash cars landed in it, and on a phone a strip of grass opened up between the stand and the wall.
// This slides the object sideways so its right edge always sits the same distance from the barrier's back
// face (`grassGapMetres`): a thin strip of grass between the wall and the stand, on any screen.
//
// Play Mode only: in the editor the stand stays where it was authored, so moving it never dirties the scene.
[DefaultExecutionOrder(100)]   // after the backdrop has laid itself out for this frame's screen
public class TitleWallAnchor : MonoBehaviour
{
    [Tooltip("The backdrop whose wall to stand behind. Found in the scene when left empty.")]
    public TitleTrackBackdrop backdrop;
    [Tooltip("The strip of grass, in metres, between the back of the barrier and this object's right edge. " +
             "Negative tucks the object under the barrier instead.")]
    public float grassGapMetres = 0.4f;

    Renderer[] _renderers;

    void Start() => Snap();
    void LateUpdate() => Snap();

    public void Snap()
    {
        if (!Application.isPlaying) return;
        float? x = TargetX();
        if (x == null || Mathf.Approximately(transform.position.x, x.Value)) return;
        var p = transform.position;
        transform.position = new Vector3(x.Value, p.y, p.z);
    }

    // The world x this object's pivot should sit at for the backdrop's current layout; null if there is no
    // backdrop or nothing to measure.
    public float? TargetX()
    {
        if (backdrop == null) backdrop = FindFirstObjectByType<TitleTrackBackdrop>();
        if (backdrop == null) return null;
        backdrop.EnsureBuilt();
        if (!backdrop.HasLayout || backdrop.WorldPerMetre <= 0f) return null;

        if (_renderers == null || _renderers.Length == 0) _renderers = GetComponentsInChildren<Renderer>(true);
        if (_renderers.Length == 0) return null;
        float right = float.NegativeInfinity;
        foreach (var r in _renderers)
            if (r != null) right = Mathf.Max(right, r.bounds.max.x);
        if (float.IsNegativeInfinity(right)) return null;

        // How far the right edge sits from the pivot doesn't change as the object slides.
        float rightFromPivot = right - transform.position.x;
        return backdrop.WallBackWorldX - grassGapMetres * backdrop.WorldPerMetre - rightFromPivot;
    }
}
