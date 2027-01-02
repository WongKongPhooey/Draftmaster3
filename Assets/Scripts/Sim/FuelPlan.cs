using UnityEngine;

namespace Draftmaster.Sim
{
    // Fuel, scaled to the race. A tank is sized against the race distance rather than in absolute litres per second:
    // run flat out all the way, a full tank lasts one stint of the race plus a couple of laps spare. With no stops
    // required (a very short single race) that is the whole race plus spare, so the field can go the distance without a fuel
    // stop but not with much to play with. With requiredStops = 1 a tank covers half the race plus spare, so it takes
    // a stop to make the distance.
    //
    // With stages (StageRules) it is the longest of them that is split up instead of the race, the run from the last stage
    // end to the flag: a tank filled under the last stage caution covers half of it plus spare, so there is a stop to make
    // between there and the finish as well (Josh, 2026-12-30; until then it lasted to the flag). The stages before it are
    // half as long, so a full tank reaches the end of each. Either way no tank goes further than MaxTankMiles, 45 laps of
    // Daytona, which is what a Cup car does (Josh, 2026-12-27).
    //
    // Burn goes with distance and throttle: flat out burns the planned rate, a lift or a tow burns less (a car never
    // burns less than IdleShare of it - the engine is still turning). That is what makes saving fuel a thing a driver
    // does: lift a little, draft a little more.
    public static class FuelPlan
    {
        // Share of the full-throttle burn a car still uses off the throttle. High enough that a required stop really is
        // one: at 0.25 a car in a tow, or behind the safety car, burnt under half the planned rate and a "half the race"
        // tank went the whole 25 laps at Texas (Josh, 2026-12-07). With it here, not even the best fuel saver
        // (DriverRange) off the throttle all race makes a one-stop race on one tank.
        public const float IdleShare = 0.7f;

        // With a stop required, the spare is at most this share of the race, or of its longest stage: two laps is a lot of a
        // 9-lap road race.
        public const float MaxSpareShare = 0.07f;

        // The furthest a full tank goes flat out in an average driver's hands: 45 laps of Daytona, 112.5 miles.
        public const float MetresPerMile = 1609.344f;
        public const float MaxTankMiles = 112.5f;
        public static float MaxTankLaps(float lapLengthM) =>
            lapLengthM > 0f ? MaxTankMiles * MetresPerMile / lapLengthM : float.PositiveInfinity;

        // Laps one tank has to cover at full throttle. longestStage: RaceDirector.FuelStageLaps (0 = no stages), the run that
        // takes requiredStops to get through; without stages that is the whole race.
        // maxLaps: MaxTankLaps. A race with no stop in it is exempt from that: its tank has to go the distance.
        public static float StintLaps(int raceLaps, int requiredStops, float spareLaps, int longestStage = 0,
                                      float maxLaps = float.PositiveInfinity)
        {
            float spare = Mathf.Max(0f, spareLaps);
            if (requiredStops <= 0) return Mathf.Max(1f, raceLaps + spare);
            int run = longestStage > 0 ? longestStage : raceLaps;
            float plan = run / (requiredStops + 1f) + Mathf.Min(spare, MaxSpareShare * run);
            return Mathf.Min(Mathf.Max(1f, plan), maxLaps);
        }

        // Litres per metre at full throttle that makes a full tank last StintLaps.
        public static float LitresPerMetreFull(float capacityLitres, int raceLaps, float lapLengthM, int requiredStops, float spareLaps,
                                               int longestStage = 0)
        {
            if (capacityLitres <= 0f || raceLaps <= 0 || lapLengthM <= 0f) return 0f;
            return capacityLitres / (StintLaps(raceLaps, requiredStops, spareLaps, longestStage, MaxTankLaps(lapLengthM)) * lapLengthM);
        }

        // The driver's FuelManagement: how far they make a tank go. An average driver (half marks) gets the planned range;
        // the best goes DriverRangeMiles further on a full-size tank (MaxTankMiles) and a zero that much less far, evenly in
        // between: 20 miles from worst to best (Josh, 2026-12-27). A tank scaled down to a short race scales the miles with
        // it, or a poor fuel saver could not reach the end of a 40-mile stage at all.
        public const float DriverRangeMiles = 10f;

        // Range multiplier for a FuelManagement rating out of statMax: 1 at half marks, 1.09 at full, 0.91 at none.
        public static float DriverRange(int fuelManagement, int statMax)
        {
            if (statMax <= 1) return 1f;
            float t = Mathf.Clamp01(fuelManagement / (float)statMax) * 2f - 1f;
            return 1f + DriverRangeMiles / MaxTankMiles * t;
        }

        // Multiplier on the burn per metre that gives that range.
        public static float DriverBurnScale(int fuelManagement, int statMax) => 1f / DriverRange(fuelManagement, statMax);

        // "1 Lap = 8L", for the setup sheet. Under 5 L it keeps a decimal: a lap of Martinsville is less than a litre.
        // Empty when the burn is not known.
        public static string LapLabel(float litresPerLap)
        {
            if (!(litresPerLap > 0f) || float.IsInfinity(litresPerLap)) return "";
            return litresPerLap >= 5f ? $"1 Lap = {Mathf.RoundToInt(litresPerLap)}L"
                                      : $"1 Lap = {Mathf.Max(0.1f, litresPerLap):0.#}L";
        }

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
        // lapsToStageCaution: a stage ends that soon (below 0 = none coming), and everybody can fill up under its caution.
        // A car that gets there stays out for it.
        public static bool ChiefCallsStop(float litres, float litresPerLapFull, float lapsRemaining,
                                          float callAtLaps = 1.5f, float marginLaps = 0.25f, float lapsToStageCaution = -1f)
        {
            if (litresPerLapFull <= 0f) return false;
            float lapsOfFuel = Mathf.Max(0f, litres) / litresPerLapFull;
            if (lapsToStageCaution >= 0f && lapsOfFuel >= lapsToStageCaution + StageCautionLaps) return false;
            if (lapsRemaining >= 0f && lapsOfFuel >= lapsRemaining + Mathf.Max(0f, marginLaps)) return false;
            return lapsOfFuel < callAtLaps;
        }

        // Laps of flat-out fuel (a caution lap burns about three quarters of one) it takes to get from the end of a stage, behind the safety car, to an open pit road.
        public const float StageCautionLaps = 0.7f;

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
