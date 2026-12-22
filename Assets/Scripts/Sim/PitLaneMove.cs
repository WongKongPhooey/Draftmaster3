using UnityEngine;

namespace Draftmaster.Sim
{
    // An oval car called in to pit, working its way down to the Inside lane through the field (SplineDriver.
    // TryStartPitLane). Pure: PitLaneMoveTests pin it.
    //
    // It used to make the player's lane pick (LaneCommit): into any gap a car fits in, and 6-10 mph under the car beside
    // it to make one. At Texas (soak logs 2026-12-22) that was the field being held up and wrecked by cars on their way
    // in: T.Dillon, nobody ahead of him, braked from 141 to 127 mph in turn 1 with two cars behind him in his lane, and
    // Reddick came down 7 m ahead of Elliott, who was 6 mph quicker. Of 95 such moves with a car under 15 m behind, a
    // quarter cost that car 12 mph or more. So a car coming in takes only a gap that makes nobody lift, and eases by
    // no more than a lift of the throttle to find one. There is another lap for it (SplineDriver.PitEntryWavedOff) -
    // until the fuel says there is not (Urgency).
    public static class PitLaneMove
    {
        // Share of a full following gap wanted either side of it: with laps in hand, and on the last chance.
        public const float PatientShare = 0.9f;
        public const float LastChanceShare = 0.6f;
        // Seconds of closing speed added to that gap.
        public const float ClosingSeconds = 3f;
        // The most (m/s) it eases under the speed it would be doing anyway: 3 mph, and 6 on the last chance.
        public const float PatientLiftMps = 1.2f;
        public const float LastChanceLiftMps = 2.5f;

        // Laps of fuel over what gets it to the pit entry. A lap is a full one flat out, so at 0.9 it can just about go
        // round again.
        public const float LastChanceLaps = 0.9f;
        public const float NoHurryLaps = 1.15f;

        // How much this pass of the pit entry matters: 0 with fuel to come round again, 1 without.
        public static float Urgency(float lapsOfFuel, float lapsToEntry) =>
            Mathf.InverseLerp(NoHurryLaps, LastChanceLaps, lapsOfFuel - lapsToEntry);

        public static float RoomShare(float urgency01) => Mathf.Lerp(PatientShare, LastChanceShare, urgency01);
        public static float LiftMps(float urgency01) => Mathf.Lerp(PatientLiftMps, LastChanceLiftMps, urgency01);

        // Whether a car `along` metres off in the lane moved to (centre to centre, + ahead, - behind) leaves room: the
        // following gap of whichever of the two is behind, and more when that one is the quicker.
        public static bool Clears(in TrainFollow.Spec train, float along, float otherMps, float myMps, float share)
        {
            float rear = along >= 0f ? myMps : otherMps, front = along >= 0f ? otherMps : myMps;
            float room = TrainFollow.WantedGap(train, rear) + Mathf.Max(0f, rear - front) * ClosingSeconds;
            return Mathf.Abs(along) >= share * room;
        }

        // The speed (m/s) to hold to find a gap: `huntCapMps` (LaneCommit.GapHuntCap, under the car in the way), but no
        // further under `naturalMps` - what the car would be doing anyway - than the lift.
        public static float LiftCap(float huntCapMps, float naturalMps, float liftMps) =>
            Mathf.Max(huntCapMps, naturalMps - liftMps);
    }
}
