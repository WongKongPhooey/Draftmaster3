using UnityEngine;

namespace Draftmaster.Sim
{
    // What a hard hit from behind in a crash does to the two cars' noses.
    //
    // Every car on an oval points the same way, in the same groove, and the boxes that collide are square: one car run into
    // the back of another met it flat across the whole bumper, with no lever arm to turn either. So a wreck looked like an
    // accordion - six cars nose to tail in a dead straight line, all still pointing down the road (Josh, 2026-12-28). No
    // real hit is that square: the bumper that lands first is a corner of it, and both cars go round.
    //
    // This is the turn the corner would have given, on top of whatever the contact itself did. A pack's ordinary bumps are
    // under these speeds and are left alone. AI cars only (VehicleCollision): the player's car is turned by the contact.
    public static class CrashTurn
    {
        public const float FromMps = 6f;        // closing speed at which a hit turns anybody...
        public const float FromWreckMps = 3.5f; // ...and at which it does when one of the two is already wrecking
        public const float FullMps = 14f;
        public const float KnockLooseMps = 14f;  // ...and at which it takes a car off its path under a caution (FormationController.KnockLoose)
        // deg/s. At 200 mph a driver saves 70 and 90 goes right round (BumpDraft.HookYawDeg); slower it takes more.
        public const float LightYawDeg = 70f, FullYawDeg = 190f;
        public const float StrikerShare = 0.7f; // the car behind goes round less than the one it hit
        public const float SquareM = 0.25f;     // nearer to square than this, which corner landed is anybody's guess
        public const float AgainSeconds = 1f;   // one turn a car this often: a contact lasts several steps

        // The slower a car is going the further round it has to be before it lets go (SpinSlide: 12 degrees at 180 mph, 28 at
        // 130), and a driver caught 170 deg/s at 160 mph. How much more it takes at this speed than at 180.
        const float FullSpeedMps = 80f;
        public const float MostAtLowSpeed = 1.8f;
        public static float SpeedScale(float speedMps) =>
            Mathf.Lerp(MostAtLowSpeed, 1f, Mathf.InverseLerp(FullSpeedMps * 0.5f, FullSpeedMps, speedMps));

        // How far round (0..1) a hit at this closing speed (m/s) turns the pair.
        public static float Share(float closingMps, bool wrecking) =>
            Mathf.InverseLerp(wrecking ? FromWreckMps : FromMps, FullMps, closingMps);

        public static bool Turns(float closingMps, bool wrecking) => closingMps > (wrecking ? FromWreckMps : FromMps);

        // The yaw rate (deg/s, + = nose to the left) given to the car that was hit. offM: how far to its left the striker
        // was (+ = left). A push on the left of the bumper turns the nose right, and the striker's own nose goes the same
        // way. rollSide, rollSize: 0..1 each.
        public static float YawDeg(float closingMps, bool wrecking, float offM, float rollSide, float rollSize)
        {
            if (!Turns(closingMps, wrecking)) return 0f;
            float side = Mathf.Abs(offM) < SquareM ? (rollSide < 0.5f ? -1f : 1f) : -Mathf.Sign(offM);
            return side * Mathf.Lerp(LightYawDeg, FullYawDeg, Share(closingMps, wrecking)) * Mathf.Lerp(0.6f, 1.4f, rollSize);
        }

        // Is this a hit from behind, not a door or a head-on? Both forwards unit vectors; toOther from the one car's centre
        // to the other's. True whichever of the two is in front.
        public static bool EndOn(Vector2 forward, Vector2 otherForward, Vector2 toOther) =>
            Vector2.Dot(forward, otherForward) > 0.8f && Mathf.Abs(Vector2.Dot(forward, toOther.normalized)) > 0.8f;
    }
}
