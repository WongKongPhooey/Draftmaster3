using UnityEngine;

namespace Draftmaster.Sim
{
    // A lane change a driver has decided on and is waiting for room to make: the player's lane pick on Auto (legacy
    // lane controls), or a pass the lane AI wants. Pure: SplineDriver reads it, LaneCommitTests pin it.
    //
    // Josh, 2026-12-05: "once you set a lane change, if a gap is immediately available, then it needs to go for it,
    // even if it's uncomfortably close. If there isn't a gap then the lane change waits, but the longer the wait is,
    // the more willing the AI is to attempt a tighter gap" - tied to the driver's Aggression.
    //
    // Eagerness is that willingness, 0 (only a comfortable gap) to 1 (the tightest the car fits). It is not 0 from the
    // off - a gap that is there now is taken even when close, the more so by an aggressive driver - and it climbs
    // with every second spent waiting, to 1 in AggressiveRampSeconds for the most aggressive driver and
    // PatientRampSeconds for the least. What it buys is read off it with Lerp: less room in the other lane, and a
    // move started further into a turn. A car level with this one in the other lane never opens a gap on its own (the
    // two run the same speed), so once the wait has gone on a little the car lifts to drop in behind it (GapHuntCap).
    public static class LaneCommit
    {
        public const float StartEagernessPatient = 0.25f;
        public const float StartEagernessAggressive = 0.6f;
        public const float PatientRampSeconds = 6f;
        public const float AggressiveRampSeconds = 2f;

        // Seconds blocked by a car in the other lane before the car lifts to drop in behind it.
        public const float HuntAfterPatient = 1.2f;
        public const float HuntAfterAggressive = 0.4f;

        // How ready a driver of this aggression (0..1) is to take a tight gap, having waited this long for one.
        public static float Eagerness(float waitedSeconds, float aggression01)
        {
            float a = Mathf.Clamp01(aggression01);
            float start = Mathf.Lerp(StartEagernessPatient, StartEagernessAggressive, a);
            float ramp = Mathf.Lerp(PatientRampSeconds, AggressiveRampSeconds, a);
            return Mathf.Lerp(start, 1f, Mathf.Clamp01(Mathf.Max(0f, waitedSeconds) / ramp));
        }

        // A threshold that tightens with eagerness: `comfortable` at 0, `tightest` at 1.
        public static float Tighten(float comfortable, float tightest, float eagerness) =>
            Mathf.Lerp(comfortable, tightest, Mathf.Clamp01(eagerness));

        // Seconds blocked by a car in the other lane before this driver lifts to make the gap.
        public static float HuntAfterSeconds(float aggression01) =>
            Mathf.Lerp(HuntAfterPatient, HuntAfterAggressive, Mathf.Clamp01(aggression01));

        // Speed (m/s) to hold to drop in behind the car blocking the move, `along` metres from this one (centre to
        // centre, + ahead, - behind) in the other lane, going `blockerMps` to our `myMps`: `liftMps` under its speed.
        // +infinity when the gap is already opening by at least that much on its own - it is ahead and pulling away,
        // or behind and dropping back - so the car is never slowed for a gap that is coming anyway.
        public static float GapHuntCap(float along, float blockerMps, float myMps, float liftMps)
        {
            float lift = Mathf.Max(0.1f, liftMps);
            float opening = along >= 0f ? blockerMps - myMps : myMps - blockerMps;
            if (opening >= lift) return float.PositiveInfinity;
            return Mathf.Max(0f, blockerMps - lift);
        }
    }
}
