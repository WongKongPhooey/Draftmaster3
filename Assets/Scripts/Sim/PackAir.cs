using UnityEngine;

namespace Draftmaster.Sim
{
    // What keeps a superspeedway field in one pack (pack tracks only: TrackConditions.AiPackRacing - Daytona, Talladega).
    //
    // A line nose to tail runs at the plate plus the push: 190 mph x (1 + 0.045) = 198 at Daytona. The ordinary tow is
    // worth at most 5% and fades from the bumper, so a car on its own had to be within ~12 m of the car ahead just to
    // match the line. One slip further back than that and it ran slower than the pack for the rest of the race, and a
    // car that pulled out to pass lost tow and push together and never drew level. Two things put that right:
    //
    //   * the pack's WAKE: a field of cars drags the air along with it. A car that has dropped off the back runs
    //     quicker than the line it is chasing, wherever it is across the road, until it is back on the pack. It is a
    //     floor under the top speed, not added to the tow and push, so a car already in line goes no faster for it.
    //   * the SLINGSHOT: a car tucked in builds up a run, and keeps it for a few seconds when it pulls out. On its own
    //     it gets alongside and then stalls out; with a car going with it to push, it clears the car it is passing.
    //
    //   * the TOW is worth more than elsewhere, and half of one nearly as much as a whole: at a half tow the plain 5% made
    //     194 mph against the line's 198, so a car half a lane off the line, or a few lengths back in it, was dropped with
    //     its draft gauge half full (Josh, 2026-12-27). At half a tow the car can now run 204, so it closes up. How fast an
    //     AI car asks to go is still its own business (AIRacingBehaviour.TakeTow), so the pack itself is no quicker.
    //
    // Player and AI alike. Tuned in a 40-car, 12-lap model of Daytona built on these formulas, not in the Unity sims:
    // first to last 1240 m -> 140 m at lap 12.
    public static class PackAir
    {
        // ---- Wake ----
        public const float WakeTopSpeedGain = 0.08f;   // share of top speed: 205 mph against the line's 198
        public const float WakeAccel = 0.8f;           // m/s² under throttle, to get there
        // Centre to centre: nothing this close, the tow has it. Was 12 to 40: at 30 m the wake was worth just the line's
        // own speed, so the last dozen cars sat 30 m apart in single file for the whole race (Daytona, 2026-12-27).
        public const float WakeNearM = 8f;
        public const float WakeFullM = 20f;            // all of it from here...
        public const float WakeFadeM = 400f;           // ...to here
        public const float WakeEndM = 800f;            // and none past here: about nine seconds back

        // 0..1 from the gap (m, centre to centre) to the nearest car ahead in any lane.
        public static float Wake(float gapM)
        {
            if (gapM <= WakeNearM || gapM >= WakeEndM) return 0f;
            return Mathf.InverseLerp(WakeNearM, WakeFullM, gapM) * (1f - Mathf.InverseLerp(WakeFadeM, WakeEndM, gapM));
        }

        // ---- Tow ----
        public const float TowTopSpeedGain = 0.1f;     // share of top speed for a full tow
        public const float TowAccel = 2f;              // m/s² under throttle

        // What a tow (the gauge, 0..1) is worth: 0.44 of it all at a quarter, 0.75 at half.
        public static float TowWorth(float tow)
        {
            float miss = 1f - Mathf.Clamp01(tow);
            return 1f - miss * miss;
        }

        // The draft is worth all it can be from 95% of the plate speed (180 mph at Daytona), and nothing for this under 82%,
        // so a field still getting going off the green has only PlateDraft's share.
        public const float ShareFrom = 0.82f, ShareFull = 0.95f;
        public static float SpeedShare(float speedMps, float plateMps) =>
            plateMps <= 0f ? 0f : Mathf.InverseLerp(ShareFrom, ShareFull, speedMps / plateMps);

        // ---- Slingshot ----
        public const float SlingTopSpeedGain = 0.08f;  // share of top speed, for a full tow's run
        public const float SlingAccel = 2f;            // m/s² under throttle
        public const float ChargeSeconds = 1.5f;       // tucked in this long for the whole run
        public const float ReleaseSeconds = 5f;        // time constant it is worn away with, once out of the tow
        // DraftCarry.Seconds on a pack track: with nobody lifting, the speed built in line lasts longer.
        public const float CarrySeconds = 12f;

        // One step of the run a car has built up (0..1): up to the tow it is in, down again once that has gone.
        public static float StepCharge(float charge, float tow, float dt)
        {
            tow = Mathf.Clamp01(tow);
            if (tow >= charge) return Mathf.Min(tow, charge + dt / ChargeSeconds);
            return tow + (charge - tow) * Mathf.Exp(-dt / ReleaseSeconds);
        }

        // How much of the run is being used (0..1): nothing while the car is still in the tow that built it.
        public static float Slingshot(float charge, float tow) => Mathf.Clamp01(charge - Mathf.Clamp01(tow));
    }
}
