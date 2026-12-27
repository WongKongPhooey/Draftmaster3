using UnityEngine;

namespace Draftmaster.Sim
{
    // Racecraft maths shared by the AI brains, kept free of MonoBehaviour state so it can be unit-tested
    // in EditMode (the racing itself can only be judged in Play Mode, which isn't always available).
    //
    // Four ideas live here:
    //   * Race phase — a field that races identically on lap 1 and on the last lap reads as robotic. Drivers
    //     settle in early (wider gaps, fewer lunges) and throw everything at it over the closing laps.
    //   * Pressure and wear — a mistake is far likelier with a rival filling the mirrors on worn tyres than
    //     it is in clean air, so the error roll keys off both instead of being a flat per-second dice throw.
    //   * Blue flags — a car a lap down that races the leader is the single most immersion-breaking thing an
    //     AI field does. Lapped traffic yields instead.
    //   * Local yellows — a car stopped on the road waves a yellow over the stretch before it: the field lifts
    //     through there and doesn't race each other past the scene.
    public static class RaceCraft
    {
        // ---- Race phase ----

        // Opening share of the race distance run conservatively.
        public const float SettleFraction = 0.15f;
        // Closing share of the race distance run flat out.
        public const float ChargeFraction = 0.25f;
        // Aggression multiplier at the green flag and at the checkered.
        public const float OpeningAggressionScale = 0.55f;
        public const float ClosingAggressionScale = 1.45f;
        // Following-gap multiplier at the green flag and at the checkered (>1 = hang further back).
        public const float OpeningFollowMargin = 1.22f;
        public const float ClosingFollowMargin = 0.85f;

        // Race length is only known in a single-player race with a RaceDirector. Practice, qualifying and
        // multiplayer report unknown; those sessions get the neutral mid-race envelope rather than an
        // eternal opening lap.
        public const float UnknownProgress = -1f;
        public const float NeutralProgress = 0.5f;

        public static float NormaliseProgress(float rawProgress01)
            => rawProgress01 < 0f ? NeutralProgress : Mathf.Clamp01(rawProgress01);

        // 0..1 ramp across the race: OpeningAggressionScale at the green, 1 through the middle stint,
        // ClosingAggressionScale at the flag. Result stays a valid 0..1 aggression. runIn01: how far into the last laps of
        // a stage or the race it is (StageRules.RunIn01) - the closing figure in full, wherever in the race that falls.
        public static float PhaseAggression(float baseAggression01, float raceProgress01, float runIn01 = 0f)
            => Mathf.Clamp01(Mathf.Clamp01(baseAggression01) * Mathf.Lerp(PhaseScale(raceProgress01,
                   OpeningAggressionScale, 1f, ClosingAggressionScale), ClosingAggressionScale, runIn01));

        // Multiplier on the gap the AI insists on holding to the car ahead. Mirrors the aggression
        // envelope inverted — cautious early means a longer safety margin, not just fewer passes.
        public static float PhaseFollowMargin(float raceProgress01, float runIn01 = 0f)
            => Mathf.Lerp(PhaseScale(raceProgress01, OpeningFollowMargin, 1f, ClosingFollowMargin), ClosingFollowMargin, runIn01);

        // Piecewise ramp: opening → mid over SettleFraction, mid → closing over the last ChargeFraction.
        static float PhaseScale(float raceProgress01, float opening, float mid, float closing)
        {
            float p = Mathf.Clamp01(raceProgress01);
            if (p < SettleFraction) return Mathf.Lerp(opening, mid, p / SettleFraction);
            float chargeStart = 1f - ChargeFraction;
            if (p > chargeStart) return Mathf.Lerp(mid, closing, (p - chargeStart) / ChargeFraction);
            return mid;
        }

        // ---- Mistakes ----

        // Even a metronome cracks eventually, so consistency buys at most this much of the base rate away.
        // Without the ceiling a consistency-1.0 driver could never make an error, however hard they're leaned on.
        public const float MaxConsistencyRelief = 0.9f;
        // How much a rival on the bumper multiplies the error rate at full pressure.
        public const float PressureWeight = 1.6f;
        // How much fully worn tyres multiply the error rate.
        public const float WearWeight = 1.2f;

        // 0 = nobody near, 1 = filling the mirrors. Negative gaps (car alongside/ahead) count as full pressure.
        public static float Pressure01(float gapBehindMetres, float pressureRange)
        {
            if (pressureRange <= 0f) return 0f;
            if (gapBehindMetres <= 0f) return 1f;
            return Mathf.Clamp01(1f - gapBehindMetres / pressureRange);
        }

        // Per-second probability of a driver error. gripLoss01 is 1 - tyre grip multiplier.
        public static float MistakeChancePerSecond(float baseRate, float consistency01, float pressure01, float gripLoss01)
        {
            if (baseRate <= 0f) return 0f;
            float skill = 1f - Mathf.Clamp01(consistency01) * MaxConsistencyRelief;
            float heat = 1f + PressureWeight * Mathf.Clamp01(pressure01);
            float wear = 1f + WearWeight * Mathf.Clamp01(gripLoss01);
            return Mathf.Max(0f, baseRate * skill * heat * wear);
        }

        // ---- Blue flags ----

        // Should we get out of the way? Only for a car strictly further round the race than us that is
        // closing from behind and within waving distance.
        public static bool ShouldYield(int myLap, int lapperLap, float gapBehindMetres, float yieldRange)
            => lapperLap > myLap && gapBehindMetres >= 0f && gapBehindMetres <= yieldRange && yieldRange > 0f;

        // How firmly to move over: nothing at the edge of the range, full commitment on the bumper.
        public static float YieldStrength01(float gapBehindMetres, float yieldRange)
        {
            if (yieldRange <= 0f) return 0f;
            return Mathf.Clamp01(1f - Mathf.Max(0f, gapBehindMetres) / yieldRange);
        }

        // Which way to step aside: away from the line the lapper is already using. Dead heat (same
        // lateral) breaks toward the outside of where we sit, so two lapped cars don't both pick centre.
        public static float YieldDirection(float myLateral, float lapperLateral)
        {
            float delta = myLateral - lapperLateral;
            if (Mathf.Abs(delta) < 0.05f) return myLateral >= 0f ? 1f : -1f;
            return delta > 0f ? 1f : -1f;
        }

        // The same in a superspeedway pack, which races in grooves about 3.7 m apart: the groove a lapped car should be in.
        // One groove over from the lapper's or none at all - part of the way over is a car between two trains, in the way
        // of both. `myLane` = stay: the lapper is not in our groove (it goes by in its own), or there is no room beside.
        // laneFree(lane) = a car could move into that groove now.
        public static int PackYieldLane(int myLane, int laneCount, float laneSpacing, float myLateral, float lapperLateral,
                                        System.Func<int, bool> laneFree)
        {
            if (Mathf.Abs(lapperLateral - myLateral) > laneSpacing * 0.5f) return myLane;
            int away = YieldDirection(myLateral, lapperLateral) > 0f ? 1 : -1;
            for (int i = 0; i < 2; i++, away = -away)
            {
                int lane = myLane + away;
                if (lane >= 0 && lane < laneCount && laneFree(lane)) return lane;
            }
            return myLane;
        }

        // Is a car `side` metres across and `gap` metres up (or down) the road in line with us - one we follow or lead -
        // rather than alongside? Overlapping us across the road, and more than `share` of a car length away along it - or
        // more than `squareShare` of one if it is squarely in line, under half a car's width to the side: two cars cannot be
        // beside each other there, however close the gap reads.
        public static bool InLineNotAlongside(float side, float gap, float carWidth, float carLength, float share, float squareShare)
            => Mathf.Abs(side) < carWidth && Mathf.Abs(gap) > carLength * (Mathf.Abs(side) < carWidth * 0.5f ? squareShare : share);

        // Is there room to move into a pack groove with a car in it `gap` metres up the road (- = behind), centre to centre?
        // `behindM` clear of the one behind and `aheadM` clear of the one ahead, plus `leadSeconds` of closing on either.
        public static bool PackGapClear(float gap, float closingBehindMps, float closingAheadMps, float behindM, float aheadM,
                                        float leadSeconds)
            => gap <= -(behindM + Mathf.Max(0f, closingBehindMps) * leadSeconds)
               || gap >= aheadM + Mathf.Max(0f, closingAheadMps) * leadSeconds;

        // Where across the road a car in a pack holds as it gets up to speed off a green: the start column it lined up in
        // (`inside` or `beside`, laterals), or where it is if it stands more than `maxMove` from both.
        public static float RestartColumn(float lateral, float inside, float beside, float maxMove)
        {
            float to = Mathf.Abs(inside - lateral) <= Mathf.Abs(beside - lateral) ? inside : beside;
            return Mathf.Abs(to - lateral) <= maxMove ? to : lateral;
        }

        // The groove a pack car called in to pit should be in: down to the `inside` one, a groove at a time as each is free,
        // and there it stays. laneFree(lane) = a car could move into that groove now.
        public static int PackPitLane(int myLane, int inside, System.Func<int, bool> laneFree)
        {
            if (myLane == inside) return myLane;
            int next = myLane + (inside > myLane ? 1 : -1);
            return laneFree(next) ? next : myLane;
        }

        // Off a green the follow cap is eased in (`eased` 0..1), so a queue launching together is not held up by its own gaps.
        // Not for a car ahead that is not launching with it: `slowMph` or more slower than us, it is followed in full.
        public static float LaunchFollowShare(float eased, float myMph, float aheadMph, float slowMph)
            => Mathf.Max(eased, Mathf.InverseLerp(slowMph * 0.25f, slowMph, myMph - aheadMph));

        // Pace multiplier while yielding: a small lift so the pass actually completes, never a parked car.
        // liftFactor is the multiplier applied at full strength (e.g. 0.94 = 6% off the pace).
        public static float YieldSpeedFactor(float strength01, float liftFactor)
            => Mathf.Lerp(1f, Mathf.Clamp(liftFactor, 0.5f, 1f), Mathf.Clamp01(strength01));

        // ---- Local yellows ----

        // Is a car at myDist inside the yellow zone of an incident at incidentDist? The zone runs from
        // `before` metres up the road of the incident to `after` metres past it, measured along the lap and
        // wrapped across the start/finish line. gap = metres to the incident (+ still ahead, - already past).
        public static bool InYellowZone(float myDist, float incidentDist, float lapLength, float before, float after,
                                        out float gap)
        {
            gap = incidentDist - myDist;
            if (lapLength > 0f)
            {
                gap = Mathf.Repeat(gap, lapLength);
                if (gap >= lapLength * 0.5f) gap -= lapLength;
            }
            return gap <= before && gap >= -after;
        }

        // Does a car that hit the wall `secondsSinceHit` ago, `gapAhead` metres up the road (wrapped, 0..lap),
        // still put a yellow out for the player? Yes from the instant of the hit, for `flagSeconds`, while it is
        // ahead within `lookAhead` — the warning has to come before the wreck stops, not after.
        public static bool WallHitFlagsYellow(float gapAhead, float lookAhead, float secondsSinceHit, float flagSeconds)
            => gapAhead > 0f && gapAhead <= lookAhead && secondsSinceHit >= 0f && secondsSinceHit <= flagSeconds;

        // Is a car that has just hit the wall wrecking, or did it only brush it? Wrecking once it is knocked `turnedDeg`
        // off the road, or has lost speed: down to `keptShare` of what it hit the wall at. Still pointing down the road
        // at racing speed it is driving on, and nobody behind it has anything to brake for.
        public static bool WallHitIsWreck(float yawDeg, float speedMps, float hitSpeedMps, float turnedDeg, float keptShare)
            => Mathf.Abs(yawDeg) >= turnedDeg || speedMps <= hitSpeedMps * keptShare;

        // The speed to hold through a yellow zone: a clear lift off the pace the car would otherwise carry
        // there, never above that pace and never below a crawl that would hold up the field for nothing.
        public static float YellowSpeedCap(float desiredMph, float paceFactor, float floorMph)
        {
            float cap = Mathf.Max(floorMph, desiredMph * Mathf.Clamp(paceFactor, 0.2f, 1f));
            return Mathf.Min(cap, desiredMph);
        }
    }
}
