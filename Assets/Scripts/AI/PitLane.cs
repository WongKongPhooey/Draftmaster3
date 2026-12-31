using UnityEngine;

// Authoritative pit-box geometry, shared by every car so they all agree where the boxes are. GridSpawner fits the
// boxes to the pit-lane length and publishes the result here; the safety car and the pit-stop logic read it back.
//
// Box 0 sits nearest the pit EXIT (the pole car's box); each higher index steps back toward the pit ENTRANCE, so
// the highest index (LastBox) is the box closest to the START of the pit lane. A car's assigned box = its grid /
// qualifying position (the player uses its reserved slot). The pace car parks past box 0, at the exit end
// (SafetyCar.PitIn; one box pitch before LastBox only when there is no room there).
public static class PitLane
{
    public static bool Configured { get; private set; }
    public static float ExitGap { get; private set; }   // m from the pit-lane end (exit) to box 0 (pole)
    public static float Spacing { get; private set; }    // m between adjacent boxes
    public static int BoxCount { get; private set; } = 1; // total assigned boxes (one per race car)
    // Signed lateral offset (m) of the parked "box lane" from the pit centerline (positive = wall side).
    // Parked cars sit here, in front of their box props; cars DRIVING the lane keep the centerline, so a
    // moving car never shares a line with a parked one.
    public static float ParkLateral { get; private set; }

    // The box of the car the player has now: their own car's, or a team-mate's once they have switched into it
    // (TeamSwitchController). -1 = the player has no pit box this session.
    public static int PlayerBox { get; private set; } = -1;

    // The box kept for the player's own car, whoever is driving it. -1 = none this session.
    public static int ReservedBox { get; private set; } = -1;

    // Raised whenever the ladder changes shape — a field arriving, a field leaving. The pit crews are built
    // from it, and a weekend changes hands several times in one scene: the Trucks practise, then everybody
    // goes away, then the National cars come out. Anything built per box has to be able to follow that.
    public static event System.Action Changed;

    public static void Configure(float exitGap, float spacing, int boxCount, float parkLateral = 0f)
    {
        ExitGap = exitGap;
        Spacing = spacing;
        BoxCount = Mathf.Max(1, boxCount);
        ParkLateral = parkLateral;
        PlayerBox = ReservedBox = -1;   // GridSpawner re-publishes it after reserving the box
        Configured = true;
        Changed?.Invoke();
    }

    // The field has gone: there are no boxes, because there is nobody to have one. Pit road between
    // sessions is empty tarmac, not forty crews stood over nothing.
    public static void Clear()
    {
        if (!Configured) return;
        Configured = false;
        BoxCount = 1;
        PlayerBox = ReservedBox = -1;
        Changed?.Invoke();
    }

    public static void SetPlayerBox(int idx) => PlayerBox = ReservedBox = idx;

    // The player has switched to this car: its box is the one marked, serviced and towed to.
    public static void PlayerSwitchedTo(GameObject car)
    {
        if (Configured && ReservedBox >= 0) PlayerBox = BoxOf(car);
    }

    // Which box a car stops in. The field's cars are told by their pit brain; the player's own has none until Auto fits
    // one, and stops in the box reserved for it.
    public static int BoxOf(GameObject car)
    {
        var stop = car != null ? car.GetComponent<PitStopController>() : null;
        return stop != null ? stop.BoxIndex : ReservedBox;
    }

    // Distance along the pit lane (m) for a box. Box 0 = nearest the exit; higher index = nearer the entrance.
    public static float BoxDistance(int idx, float pitLength) => Mathf.Max(0f, pitLength - ExitGap - idx * Spacing);

    // Same maths against an explicit fit, for callers (the editor preview, the painted lines) working
    // before Configure ran.
    public static float BoxDistance(int idx, float pitLength, in BoxFit fit) =>
        Mathf.Max(0f, pitLength - fit.exitGap - idx * fit.spacing);

    // Distance of the dividing line at boundary `i` — 0 is the line at box 0's exit side, `boxes` the one
    // behind the last box, so a fit of N boxes has N+1 lines. Clamped into [stripFrom, stripTo]: the fit
    // keeps the box CENTRES a margin inside the grey strip, but box 0's front line still lands past its
    // end, and paint hanging off the tarmac reads as a bug.
    public static float BoxLineDistance(int i, float pitLength, in BoxFit fit, float stripFrom, float stripTo) =>
        Mathf.Clamp(BoxDistance(0, pitLength, fit) + fit.spacing * 0.5f - i * fit.spacing, stripFrom, stripTo);

    // The box closest to the START of the pit lane (entrance). The pace car parks here.
    public static int LastBox => Mathf.Max(0, BoxCount - 1);

    // ---- Box fitting ---------------------------------------------------------------------------
    // The single copy of "where do the boxes land". GridSpawner runs it at spawn and publishes the
    // result through Configure; the editor gizmo and the fit debug log run it at edit time, so the
    // preview in the scene view is the same ladder the cars park on.

    public const float BandMargin = 3f;         // keep the end boxes off the grey strip's very edges
    public const float MinSpacing = 4.5f;
    public const float MaxSpacing = 10f;
    const float FallbackExitGap = 12f;          // tracks with no box-lane strip
    const float FallbackSpanFrom = 6f;
    const float FallbackSpacing = 12f;

    public struct BoxFit
    {
        public int boxes;
        public float exitGap;      // m from the pit-lane end to box 0
        public float spacing;      // m between adjacent boxes (clamped)
        public float rawSpacing;   // pre-clamp, for diagnosing a field that doesn't fit
        public float spanFrom;     // first usable distance along the lane (entrance end)
        public float spanTo;       // last usable distance along the lane (exit end)
        public float usable;
        public float Span => Mathf.Max(0, boxes - 1) * spacing;
        public float Overflow => Mathf.Max(0f, Span - usable);
    }

    public static BoxFit FitBoxes(TrackBuilder track, float pitLength, int totalBoxes)
    {
        var fit = new BoxFit
        {
            boxes = Mathf.Max(1, totalBoxes),
            exitGap = FallbackExitGap,
            spacing = FallbackSpacing,
            spanFrom = FallbackSpanFrom,
            spanTo = pitLength - FallbackExitGap,
        };

        // Placed from the pit entry line: the entry-most box's back line sits on the strip start
        // (entry line + pitBoxFirstOffset) and the ladder runs toward the exit, a box per `spacing`.
        // Box CENTRES are computed outright, so no PathPointAheadOfCentre set-back (PitParkDistanceFor
        // already parks the car's body on the centre). A field too long for the strip at MinSpacing runs
        // past the strip end, and the overflow is reported like the exit-fitted ladder's.
        if (track != null && track.HasPitBoxLane && track.BoxesFromEntryLine && pitLength > 0f)
        {
            float start = track.PitBoxLaneFrom(pitLength);
            float end = Mathf.Max(start, track.PitBoxLaneTo(pitLength));
            fit.rawSpacing = (end - start) / fit.boxes;
            fit.spacing = Mathf.Clamp(fit.rawSpacing, MinSpacing, MaxSpacing);
            float box0Centre = start + (fit.boxes - 0.5f) * fit.spacing;
            fit.exitGap = pitLength - box0Centre;
            fit.spanFrom = start + fit.spacing * 0.5f;
            fit.spanTo = Mathf.Max(fit.spanFrom, end - fit.spacing * 0.5f);
            fit.usable = fit.spanTo - fit.spanFrom;
            return fit;
        }

        // The grey strip can start well after the pit entry and end well before the exit ramp, so box 0's
        // exit gap comes from the strip's end offset — a fixed gap would park the pole car on the ramp.
        if (track != null && track.HasPitBoxLane && pitLength > 0f)
        {
            fit.spanFrom = track.PitBoxLaneFrom(pitLength) + BandMargin;
            fit.spanTo = Mathf.Max(fit.spanFrom, track.PitBoxLaneTo(pitLength) - BandMargin);
            fit.exitGap = pitLength - fit.spanTo;
        }
        // An AI car stops with its path point on the stop line and its body centred PathPointAheadOfCentre
        // behind it (SplineDriver.PitParkDistanceFor). Setting the whole ladder back by that much centres the
        // car between its box lines while its stop stays exactly where the fit put it — the nearest box to the
        // exit still stops short of the pit-exit hop.
        fit.exitGap += SplineDriver.PathPointAheadOfCentre;

        fit.usable = Mathf.Max(0f, fit.spanTo - fit.spanFrom);
        fit.rawSpacing = fit.boxes > 1 ? fit.usable / (fit.boxes - 1) : 0f;
        if (pitLength > 0f && fit.boxes > 1) fit.spacing = Mathf.Clamp(fit.rawSpacing, MinSpacing, MaxSpacing);
        return fit;
    }
}
