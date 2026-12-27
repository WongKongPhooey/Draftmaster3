using UnityEngine;

namespace Draftmaster.Sim
{
    // Fuel, scaled to the race. A tank is sized against the race distance rather than in absolute litres per second:
    // run flat out all the way, a full tank lasts one stint of the race plus a couple of laps spare. With no stops
    // required (today's setting) that is the whole race plus spare, so the field can go the distance without a fuel
    // stop but not with much to play with. With requiredStops = 1 a tank covers half the race plus spare, so it takes
    // a stop to make the distance.
    //
    // Burn goes with distance and throttle: flat out burns the planned rate, a lift or a tow burns less (a car never
    // burns less than IdleShare of it - the engine is still turning). That is what makes saving fuel a thing a driver
    // does: lift a little, draft a little more.
    public static class FuelPlan
    {
        // Share of the full-throttle burn a car still uses off the throttle. High enough that a required stop really is
        // one: at 0.25 a car in a tow, or behind the safety car, burnt under half the planned rate and a "half the race"
        // tank went the whole 25 laps at Texas (Josh, 2026-12-07). With it here, not even the best fuel saver
        // (MaxDriverRangeGain) off the throttle all race makes a one-stop race on one tank.
        public const float IdleShare = 0.7f;

        // With a stop required, the spare is at most this share of the race: two laps is a lot of a 9-lap road race.
        public const float MaxSpareShare = 0.07f;

        // Laps one tank has to cover at full throttle. finalStageFrom: the lap the last stage caution comes out on
        // (RaceDirector.FinalStageFrom, 0 = none) - a tank filled under it has to reach the finish.
        public static float StintLaps(int raceLaps, int requiredStops, float spareLaps, int finalStageFrom = 0)
        {
            float spare = Mathf.Max(0f, spareLaps);
            if (requiredStops > 0) spare = Mathf.Min(spare, MaxSpareShare * raceLaps);
            float plan = Mathf.Max(1f, raceLaps / (float)(Mathf.Max(0, requiredStops) + 1) + spare);
            return finalStageFrom > 0 ? Mathf.Max(plan, raceLaps - finalStageFrom) : plan;
        }

        // Litres per metre at full throttle that makes a full tank last StintLaps.
        public static float LitresPerMetreFull(float capacityLitres, int raceLaps, float lapLengthM, int requiredStops, float spareLaps,
                                               int finalStageFrom = 0)
        {
            if (capacityLitres <= 0f || raceLaps <= 0 || lapLengthM <= 0f) return 0f;
            return capacityLitres / (StintLaps(raceLaps, requiredStops, spareLaps, finalStageFrom) * lapLengthM);
        }

        // The driver's FuelManagement: how far they make a tank go. The worst (1/20) gets exactly the planned range -
        // the plan's promise that a full tank lasts the stint plus the spare laps flat out holds for every driver -
        // and range climbs evenly to MaxDriverRangeGain more for the best (20/20 goes 20% further on the same tank).
        public const float MaxDriverRangeGain = 0.2f;

        // Range multiplier for a FuelManagement rating on a 1..statMax sheet: 1 at 1 (or below), 1.2 at statMax.
        public static float DriverRange(int fuelManagement, int statMax)
        {
            if (statMax <= 1) return 1f;
            float t = Mathf.Clamp01((fuelManagement - 1f) / (statMax - 1f));
            return 1f + MaxDriverRangeGain * t;
        }

        // Multiplier on the burn per metre that gives that range.
        public static float DriverBurnScale(int fuelManagement, int statMax) => 1f / DriverRange(fuelManagement, statMax);

        // Share of the full-throttle burn at this throttle.
        public static float BurnShare(float throttle01) => IdleShare + (1f - IdleShare) * Mathf.Clamp01(throttle01);

        // The most throttle a driver can use on average and still make lapsRemaining (+ marginLaps) on what is in the
        // tank: 1 while flat out makes it, less as it falls short, never under minThrottle (a car that slow is no use).
        public static float ThrottleCapToFinish(float litres, float lapsRemaining, float litresPerLapFull,
                                                float marginLaps, float minThrottle = 0.5f)
        {
            if (litresPerLapFull <= 0f || lapsRemaining <= 0f) return 1f;
            float lapsOfFuel = Mathf.Max(0f, litres) / litresPerLapFull;          // at full throttle
            float need = lapsRemaining + Mathf.Max(0f, marginLaps);
            if (lapsOfFuel >= need) return 1f;
            float share = lapsOfFuel / need;                                       // the burn share that just makes it
            float t = (share - IdleShare) / (1f - IdleShare);
            return Mathf.Clamp(t, Mathf.Clamp01(minThrottle), 1f);
        }

        // The crew chief's fuel call, for a car on Auto that nobody can call in by hand (the player is on the pit wall,
        // away from the PIT button): bring it in once the tank is down to callAtLaps of flat-out running and will not
        // make the finish (lapsRemaining + marginLaps). callAtLaps covers the worst run to the pit entry - just past
        // it, a whole lap - with some to spare. lapsRemaining below 0 = race distance not known: the tank alone decides.
        public static bool ChiefCallsStop(float litres, float litresPerLapFull, float lapsRemaining,
                                          float callAtLaps = 1.5f, float marginLaps = 0.25f)
        {
            if (litresPerLapFull <= 0f) return false;
            float lapsOfFuel = Mathf.Max(0f, litres) / litresPerLapFull;
            if (lapsRemaining >= 0f && lapsOfFuel >= lapsRemaining + Mathf.Max(0f, marginLaps)) return false;
            return lapsOfFuel < callAtLaps;
        }

        // How many laps of fuel the AI is called in with. earlyLaps leaves room for a waved-off entry, but a car that
        // comes in before a full tank will make the finish only has to come in again, so until then it stays out to
        // lateLaps.
        public static float AiCallLaps(float lapsRemaining, float tankLitres, float litresPerLapFull,
                                       float earlyLaps, float lateLaps = 1.5f)
        {
            if (lapsRemaining < 0f || litresPerLapFull <= 0f) return earlyLaps;
            return lapsRemaining > tankLitres / litresPerLapFull ? Mathf.Min(earlyLaps, lateLaps) : earlyLaps;
        }
    }
}
