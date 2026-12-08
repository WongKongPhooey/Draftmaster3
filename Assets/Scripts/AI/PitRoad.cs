using UnityEngine;

// Who is on pit road. There are three questions, and which is right depends on why it is asked (Docs/AI-Cleanup.md):
//
//   * is the car COMMITTED to pit road: its AI has turned in (HasTurnedIn), or is driving down it (IsDrivingDown);
//   * is it PHYSICALLY on pit road: what is under it (IsUnder). The only answer for a car a human drives;
//   * is it ABOUT to pit: its stop is booked or being made (IsStopping).
//
// Pit road starts and ends on the track. There a car racing past is as near pit road as one in it, so being near it is not
// being on it: a caution once put the inside line of the pack onto pit road at 150 mph (Texas, 2026-12-07). Ask here, rather
// than measuring how far a car is from pit road.
public static class PitRoad
{
    // ---- Committed ----

    // The AI is driving down pit road, from the pit entry until it is handed back to the track - the ends that are on the
    // track included. Its distances are along pit road, not round the lap. Means nothing for a car a human has (its brain is
    // switched off): IsOn.
    public static bool IsDrivingDown(SplineDriver brain) => brain.IsOnPit;

    // Turned in at the pit entry and past calling it off, or driving down pit road. On an oval a car can have turned in and
    // still be on the apron, short of pit road.
    public static bool HasTurnedIn(SplineDriver brain) => brain.usePitLane || brain.IsOnPit;

    // ---- Physically ----

    // Pit road or its boxes are under this point, and the track is not.
    public static bool IsUnder(TrackBuilder track, Vector3 worldPos) => track != null && track.IsOnPitSurface(worldPos);

    // Any car: by its AI if that has the car, or else by what is under it.
    public static bool IsOn(SplineDriver brain, TrackBuilder track, Vector3 worldPos) =>
        brain != null && brain.enabled ? IsDrivingDown(brain) : IsUnder(track, worldPos);

    // Within `reach` m of pit road (`lane` is any AI car's brain on that track), and not just a car going past it on the
    // track at speed. Wider than IsUnder: it takes in the ends that are on the track, and the ground either side. For
    // cars in the way of one on pit road, and for which lane to take a car over on.
    public static bool IsAlong(SplineDriver lane, Vector3 worldPos, float mph, float reach, out float distance, out float lateral)
    {
        if (!lane.ProjectOntoPit(worldPos, out distance, out lateral)) return false;
        // To the nearest point of it. How far across alone also takes in everything in line with its two ends, at any range.
        if (Vector2.Distance(lane.track.transform.InverseTransformPoint(worldPos), lane.PitPointLocal(distance)) >= reach) return false;
        return mph <= LimitMph(lane.track) + OverLimitMph || !lane.track.IsOnMainRoad(worldPos);
    }

    const float OverLimitMph = 15f;   // this far over the pit limit and on the track, a car is racing past

    static float LimitMph(TrackBuilder track) =>
        track.track != null && track.track.pitSpeedLimit > 0 ? track.track.pitSpeedLimit : 50f;

    // ---- About to ----

    // A stop booked and not called off, or under way: from the run in until the car is back on the track.
    public static bool IsStopping(PitStopController pit) => pit != null && (pit.StopRequested || pit.IsPitting);
}
