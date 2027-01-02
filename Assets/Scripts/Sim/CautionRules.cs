namespace Draftmaster.Sim
{
    // The full-course caution's rules, lifted out of FullCourseCaution / SafetyCar so they can be pinned in EditMode.
    //
    // On an oval a car stopped on the track brings out the safety car: it picks up the leader, leads the field round
    // to pit road once with pit road open (the one chance to stop), and pits the next time by - the green waves as the
    // leader reaches the line.
    public static class CautionRules
    {
        // Whether a crash (CrashTally), or a car stopped on the track, brings out a full-course caution now.
        // `oval`: only ovals run cautions (a road course keeps its local yellows). `racing`: the race is green — not
        // the pace lap, not already under caution. `secondsSinceGreen`: since the last green (start or restart).
        // `stoppedSeconds`: how long the longest-standing stopped car (that has not already had its caution) has been
        // there; negative = none. `raceOver`: the chequer is out. `crash`: there is a crash happening.
        public static bool Declare(bool oval, bool racing, bool raceOver, float secondsSinceGreen, float minSecondsAfterGreen,
                                   float stoppedSeconds, float declareAfterSeconds, bool crash = false)
        {
            if (!oval || !racing || raceOver) return false;
            if (secondsSinceGreen < minSecondsAfterGreen) return false;
            return crash || (stoppedSeconds >= 0f && stoppedSeconds >= declareAfterSeconds);
        }

        // Whether the leader has taken the white flag: `leaderLaps` (racing laps run, plus the fraction of the current
        // one) has reached the last of `raceLaps`. A crash from here on is never a caution - the race runs green to the
        // chequer, with local yellows only, rather than being sent to overtime by a wreck behind the leader.
        public static bool OnFinalLap(int raceLaps, float leaderLaps) => raceLaps > 0 && leaderLaps >= raceLaps - 1;

        // How far (m) up the road from the race leader the safety car comes out: at least `minGap`, and far enough for a
        // leader at `leaderMps` to come down to the safety car's `cruiseMps` braking at `decelMps2`, plus `minGap` to
        // spare. A fixed 80 m was fine from 140 mph; from a plate pack's 190 it asked for over 3 g and the leader drove
        // straight past the safety car, splitting the field a lap apart.
        public static float PickupGap(float leaderMps, float cruiseMps, float decelMps2, float minGap)
        {
            float closing = UnityEngine.Mathf.Max(0f, leaderMps * leaderMps - cruiseMps * cruiseMps);
            return UnityEngine.Mathf.Max(minGap, closing / (2f * UnityEngine.Mathf.Max(0.5f, decelMps2)) + minGap);
        }

        // When the caution comes out, a car does not stamp on the brakes: it drives on round at this share of its
        // racing pace until it reaches the train behind the safety car (or the car in front that already has).
        public const float ApproachPace = 0.85f;
        // While the safety car waits for the leader the rest of the field drives by it, to come round and join the back of
        // the train: cars a lap or more down, that is. A car further into the race than the leader it is waiting for
        // passed that leader after the flag, and stops behind the safety car to let it by. (P2, level with the leader as
        // the flag flew, went by and all the way round to the back of the queue: a lap up on everybody. Daytona, phone,
        // 2026-12-27.) Both race distances in metres.
        public static bool MayPassSafetyCar(float raceDistance, float leaderRaceDistance) => raceDistance <= leaderRaceDistance;

        // Further (m) up the road of the safety car than this, once it has the leader, and a car has passed it. Short of it,
        // it may be a car just being let by, or the two distances disagreeing over a lap of a line that is not the centreline.
        public const float PassedSafetyCarM = 100f;

        // Laps a car has gained by passing the safety car, for its scoring to give back: nobody is further into the race
        // than the safety car leading it. 0 for everybody who has not.
        public static int LapsGainedOnSafetyCar(float raceDistance, float safetyCarRaceDistance, float lap)
        {
            float over = raceDistance - safetyCarRaceDistance;
            return lap <= 0f || over <= PassedSafetyCarM ? 0 : (int)System.Math.Ceiling(over / lap);
        }

        // Whole laps a car is behind the safety car in the race, counted in passes of it: `roadBehind` is how far back from it
        // the car is on the road (0..lap). Goes down by one as the car drives by it - that is how a car waved round gets its
        // lap back (CautionOrder.StepWave). Rounded, so the two race distances may disagree by anything under half a lap.
        public static int LapsBehindSafetyCar(float safetyCarRaceDistance, float raceDistance, float roadBehind, float lap) =>
            lap <= 0f ? 0 : (int)System.Math.Round((safetyCarRaceDistance - raceDistance - roadBehind) / lap);

        // The gentle lift (m/s^2) from racing pace down to ApproachPace, and from there down onto the train. A pace or
        // speed cap under a caution never falls faster than this, unless a car right in front calls for more.
        public const float ApproachDecelMps2 = 2f;

        // How far (m) up the road from the race leader the safety car comes out under a caution: far enough for the
        // leader, still at `leaderMps` as the flag comes out, to come down to the safety car's `cruiseMps` at a lift
        // gentler than the field's own approach (ApproachDecelMps2), so it never arrives above its arrival envelope
        // and has to brake harder. Placed off the leader's approach pace instead, the leader started out already over
        // that envelope and ran up to the safety car too fast to stop behind it.
        public static float CautionPickupGap(float leaderMps, float cruiseMps, float minGap)
            => PickupGap(leaderMps, cruiseMps, ApproachDecelMps2 * 0.75f, minGap);

        // The fastest (m/s) a car may run with `gapM` of road to the car in front, which is doing `aheadMps`, and
        // wanting to settle `stationM` behind it: it can still come down to that car's speed at `decelMps2` by then.
        // Off the car in front's ACTUAL speed - a car still running ApproachPace up the road holds nobody back.
        public static float ApproachCapMps(float gapM, float stationM, float aheadMps, float decelMps2)
        {
            float room = UnityEngine.Mathf.Max(0f, gapM - stationM);
            float v = UnityEngine.Mathf.Max(0f, aheadMps);
            return UnityEngine.Mathf.Sqrt(v * v + 2f * UnityEngine.Mathf.Max(0.01f, decelMps2) * room);
        }

        // The speed (mph) a car letting others by under a caution runs its let-by margin under (FormationController.MakeWay): the
        // train's `cruiseMph` once it is in the train; still on its approach - driving on round to the train - its approach
        // speed there, the approach cap off the car it is closing on (`approachCapMph`) or its speed plan at the caution's
        // pace (`planMph`, 0 with none), whichever is lower. Never under cruise. Off the cruise wherever it was, a yielding
        // car a lap from the train led everything behind it round at 45 mph and they never got there (Daytona, 2026-12-14).
        public static float YieldFromMph(bool onApproach, float cruiseMph, float approachCapMph, float planMph)
        {
            if (!onApproach || !(planMph > 0f)) return cruiseMph;
            return UnityEngine.Mathf.Max(cruiseMph, UnityEngine.Mathf.Min(approachCapMph, planMph));
        }

        // A cap `dt` seconds on from `previous`, heading for `target`: it may rise at once, but falls no faster than
        // `easeMps2`. Infinity (no cap last step) takes the target straight away.
        public static float EaseDown(float previous, float target, float easeMps2, float dt)
        {
            if (float.IsInfinity(previous) || float.IsNaN(previous) || target >= previous) return target;
            return UnityEngine.Mathf.Max(target, previous - UnityEngine.Mathf.Max(0f, easeMps2) * UnityEngine.Mathf.Max(0f, dt));
        }

        // A caution runs to a fixed plan from the moment the safety car picks up the leader: it leads the field round
        // to pit road once - the pits-open pass, the one chance under this caution to make a stop - and the next time
        // it comes round to the pit entry it dives in, and the green waves as the leader reaches the line. The
        // pits-open pass is the first arrival at the pit entry at least `minPitLapShare` of a lap after the pickup, so
        // the field has had time to fall in behind before pit road opens.
        public const float MinPitLapShare = 0.5f;

        // Metres (safety car travel since the pickup) to its pits-open pass of the pit entry. `toPitEntry`: the road
        // from where it picked up the leader on to the pit entry. Negative = no pit entry known.
        public static float PitsOpenPass(float lap, float toPitEntry)
        {
            if (lap <= 0f || toPitEntry < 0f) return -1f;
            float first = Repeat(toPitEntry, lap);
            return first < lap * MinPitLapShare ? first + lap : first;
        }

        // Pit road is open from the pickup until the safety car is this far (metres since the pickup) round: half a lap
        // past its pits-open pass, so the train strung out behind it gets its pass of the entry too, and shut well
        // before the leader comes round on the green-flag lap. No pit entry: open the whole caution.
        public static float PitsOpenUntil(float lap, float toPitEntry)
        {
            float pass = PitsOpenPass(lap, toPitEntry);
            return pass < 0f ? float.MaxValue : pass + lap * 0.5f;
        }

        // The least the safety car must have covered since the pickup before it may take the pit entry: past the
        // pits-open pass (it drives on by there), short of the next arrival a lap later (the one it takes). Half a lap
        // between the two, so the commit window at either end can never put it on the wrong side. No pit entry: -1.
        public static float PitInFloor(float lap, float toPitEntry)
        {
            float pass = PitsOpenPass(lap, toPitEntry);
            return pass < 0f ? -1f : pass + lap * 0.5f;
        }

        // Whether the safety car, `toPit` metres short of the pass of the pit entry it will take, is on its run in to it.
        // Just past the entry on the pits-open pass it is a lap away from that: the line, a few hundred metres on, read as
        // the run in, and the field was checked for being together with its pit stops still going on - so it always
        // failed, and ran an extra lap (Texas, 2026-12-08).
        public static bool OnRunIn(float lap, float toPit) => lap > 0f && toPit <= lap * 0.5f;

        // Seconds until the green waves at the end of a pace lap or a caution (FormationDirector.FixedUpdate): as the leader
        // reaches `greenBeforeLine` metres short of the line, once the safety car is in - or as the safety car goes in, if
        // the leader is over the line by then or still further than `maxHold` from it. `leaderToLine` is the leader's road
        // to its next pass of the line, `toPitIn` the safety car's to the pass of the pit entry it will take (0 = it is in).
        // With an extra lap to run `toPitIn` is most of a lap, so the leader coming up to the line before then is not the
        // green. Either unknown (negative): 0, the green may be about to wave.
        public static float SecondsToGreen(float leaderToLine, float leaderMps, float toPitIn, float safetyCarMps,
                                           float greenBeforeLine, float maxHold)
        {
            if (leaderToLine < 0f || toPitIn < 0f) return 0f;
            float v = UnityEngine.Mathf.Max(1f, leaderMps);
            float pitIn = toPitIn / UnityEngine.Mathf.Max(1f, safetyCarMps);
            float left = leaderToLine - v * pitIn;   // the leader's road to the line as the safety car goes in
            if (toPitIn > 0f && (left <= greenBeforeLine || left > maxHold)) return pitIn;
            return UnityEngine.Mathf.Max(0f, (leaderToLine - greenBeforeLine) / v);
        }

        // The safety car's road (m) to the pass of the pit entry it will take: its next one (`toPitEntry` on), or a later one
        // when it will not have covered `pitFloor` metres by then (`travelled` so far).
        public static float MetresToPitIn(float lap, float travelled, float toPitEntry, float pitFloor)
        {
            float shortBy = pitFloor - (travelled + toPitEntry);
            return shortBy > 0f && lap > 0f ? toPitEntry + UnityEngine.Mathf.Ceil(shortBy / lap) * lap : toPitEntry;
        }

        // A big wreck: this many cars or more in their boxes for long repairs as pit road shuts, and the caution is made
        // long enough there and then for them to be back with the field, rather than the green being called off later.
        public const int BigWreckCars = 5;
        public const float RepairExitSeconds = 15f;     // out of the box, down pit road and up to speed
        const float RepairClosingMps = 25f;             // how much faster than the safety car a car closing up on the train is

        // Laps to add to a caution for `cars` cars in long repairs, the longest with `longestSeconds` to go, when the
        // safety car is `toPitIn` metres from coming in at `cruiseMps`: the fewest that see it finished and half a lap made
        // up on the train, at most `maxLaps`.
        public static int ExtraLapsForRepairs(int cars, float longestSeconds, float toPitIn, float lap, float cruiseMps, int maxLaps)
        {
            if (cars < BigWreckCars || lap <= 0f || cruiseMps <= 0f) return 0;
            float need = longestSeconds + RepairExitSeconds + lap * 0.5f / RepairClosingMps;
            for (int laps = 0; laps < maxLaps; laps++)
                if ((toPitIn + laps * lap) / cruiseMps >= need) return laps;
            return System.Math.Max(0, maxLaps);
        }

        // How far (m) a car `behind` the safety car (along the road, 0..lap) is short of its place in the two-wide line-up:
        // `paceCarGap` back to the front row and `rowGap` a row. 0 for a car in its place or ahead of it - including one
        // just in front of the safety car, which measures nearly a whole lap behind it.
        public static float MetresShortOfSlot(float behind, float lap, int slot, float paceCarGap, float rowGap)
        {
            if (slot < 0 || lap <= 0f || behind > lap - paceCarGap) return 0f;
            return UnityEngine.Mathf.Max(0f, behind - (paceCarGap + (slot / 2) * rowGap));
        }

        static float Repeat(float t, float length)
        {
            float r = t - (float)System.Math.Floor(t / length) * length;
            return r >= length ? 0f : r;
        }
    }

    // Overtime (RaceDirector): a caution that is out with fewer than two laps left would see the race finish behind
    // the safety car, so the distance is extended — once the field goes green again it gets two laps of racing to
    // the chequer. It happens once a race: a caution after the overtime green finishes the race under caution.
    // Driving into the pits: over the pit entry line, down pit road. Anywhere else a car gets onto pit road - off the track
    // onto the exit lane, across the grass - is not coming in.
    public static class PitEntryLine
    {
        // The furthest (m) a car moves down pit road in a step: further, and it was put there (a tow).
        public const float MaxStep = 20f;

        // `from`, `to`: how far down the pit lane the car was last step and is now. `line`: where the entry line is.
        public static bool Crossed(float from, float to, float line) => from < line && to >= line && to - from <= MaxStep;
    }

    public static class OvertimeRules
    {
        // Laps of green racing the overtime restart is given.
        public const int Laps = 2;
        // A green waved this little way (of a lap) past the line is taken as waved at it — the lap is not counted again.
        public const float AtLineTolerance = 0.05f;

        // Whether the caution out now sends the race to overtime. `scheduledLaps`: the race distance before any
        // extension. `leaderLaps`: racing laps the leader has run, plus the fraction of the current one.
        // `overtimeRun`: the race has already gone green in overtime.
        public static bool Triggers(int scheduledLaps, float leaderLaps, bool overtimeRun)
            => !overtimeRun && scheduledLaps > 0 && scheduledLaps - leaderLaps < Laps;

        // The race distance in overtime if the green waved with the leader here: two laps from the line crossing
        // the green waves at — the next one, unless the leader is only just past the line. Under the caution it
        // is always at least two laps beyond the laps the leader has completed, so nobody takes the chequer
        // behind the safety car. Never shorter than the scheduled distance.
        public static int Distance(int scheduledLaps, float leaderLaps)
        {
            int fromLine = (int)System.Math.Ceiling(leaderLaps - AtLineTolerance);
            int laps = fromLine + Laps;
            return laps > scheduledLaps ? laps : scheduledLaps;
        }
    }
}
