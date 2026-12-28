using UnityEngine;

namespace Draftmaster.Sim
{
    // Bump drafting on a superspeedway's straights: how an AI car closes on the bumper ahead, and when it leans on it.
    //
    // The follow gap was opened from 6.2 to 7.2 m on 2026-11-21 because bump drafts were landing at 3 m/s and turning
    // cars round. It was the closing speed that did that, not the gap: the cap let a car close at a speed it could shed
    // at 1.2 m/s², and a car lifting in a tow sheds about 0.8. So the last few metres are now closed gently, and a car
    // can be allowed right up to the bumper.
    //
    // A shove lasts a few seconds, then the car hangs back a little before the next. Aggressive drivers rest less.
    // Never in a corner, off a green, across a lane change or with a hot engine (AIRacingBehaviour.MayShove).
    //
    // Swept in the standalone 40-car, 12-lap Daytona model, not in the Unity sims: time touching on the straights
    // 5% -> 14%, bumps there 125 -> 341 a race, those over 3 m/s (which do damage) 7 -> 7.
    public static class BumpDraft
    {
        public const float ShoveSeconds = 5f;
        public const float RestSeconds = 2.75f;          // at middling aggression
        public const float ContactOverlapM = 0.05f;   // aimed this far into the bumper, so the cars do meet
        public const float AlignedM = 0.45f;          // squarely behind only: a bump off a corner turns the car ahead (was 0.6)
        // Over this long before the line opens up for a corner (packCornerLeadSeconds, 3 s). Was 1.5: 4.5 s of road at
        // 198 mph is 400 m, all of Daytona's front stretch, so nobody pushed anywhere but the start of the back straight.
        public const float CornerLeadSeconds = 0.25f;

        public const float BumperDecel = 0.3f;        // m/s² the closing speed is planned on, up close...
        public const float NearRoomM = 10f, FarRoomM = 60f;   // ...from here, and the caller's own rate from there out
        public const float TouchMps = 0.5f;           // closing speed as the bumpers meet (~1 mph)
        public const float TouchPerMetre = 0.4f;      // and how much more is allowed per metre of air left

        // How much faster (m/s) than the car ahead a car may go with this much room (m) to its follow gap and this much
        // air (m) between the bumpers.
        public static float ClosingMps(float room, float air, float farDecel, float runIn01 = 0f)
        {
            if (room <= 0f) return 0f;
            float decel = Mathf.Lerp(BumperDecel, farDecel, Mathf.InverseLerp(NearRoomM, FarRoomM, room));
            float harder = Mathf.Lerp(1f, RunInClosing, runIn01);
            return harder * Mathf.Min(Mathf.Sqrt(2f * decel * room), TouchMps + TouchPerMetre * Mathf.Max(0f, air));
        }

        // The braking (m/s²) that brings a car closing this fast (m/s) with this much air (m) down to a safe bump by the time
        // the bumpers meet; 0 where a lift will do. A car arriving on a 9 mph run got its follow cap in time but 3% brake
        // (the pack's pedal is gentle on purpose, SplineInputDriver.flatOutBrakeGain), met the bumper at 3.5 m/s and turned
        // itself round: two Daytona races of three (2026-12-27).
        public const float SafeBumpMps = 1.5f, CheckAirM = 14f, MinCheckAirM = 0.75f, MaxCheckDecel = 4f, MinCheckDecel = 0.6f;
        // Further into the car ahead than this (m) the nose is past its bumper: brake, gently, until it is dropping back at
        // WedgeBackMps. A lift alone never shed it in a tow, so down the front stretch whole lines sat 1-3 m inside each
        // other for seconds, and turn 1 put the ones in the middle out sideways into the lanes beside (Daytona, 2026-12-27).
        public const float WedgedM = 0.3f, WedgeBackMps = 0.8f, WedgeDecel = 0.6f, WedgePerMetre = 1f, MaxWedgeDecel = 2f;
        public static float CheckDecel(float closingMps, float air)
        {
            if (air < -WedgedM) return closingMps < -WedgeBackMps ? 0f : Mathf.Min(WedgeDecel + WedgePerMetre * (-air - WedgedM), MaxWedgeDecel);
            if (closingMps <= SafeBumpMps || air > CheckAirM || air < -ContactOverlapM) return 0f;
            float need = (closingMps * closingMps - SafeBumpMps * SafeBumpMps) / (2f * Mathf.Max(MinCheckAirM, air));
            return need < MinCheckDecel ? 0f : Mathf.Min(need, MaxCheckDecel);
        }

        // The last laps of a stage or the race (StageRules.RunIn01): shoves this much longer, rests this much shorter.
        public const float RunInShove = 2f, RunInRest = 0.35f;
        // ...closing on the bumper this much quicker (still well under the 3 m/s that does damage as they meet).
        public const float RunInClosing = 1.3f;
        // Centre-to-centre gap a line holds there (m), against LineGap.
        public const float RunInLineGap = 6.6f;
        // Pull-outs without a run, against the rest of the race.
        public const float RunInPullOut = 2f;

        // ---- A line's spacing ----
        // One gap (m, centre to centre) all the way round. It used to be 6.2 on the straights and 8.5 through the corners,
        // and that is not 2.3 m of room, it is 2.3 m for every car in the line: the tenth car had to lose 23 m on the leader
        // in the few seconds before turn 1. The line folded up from the front, the back of it arrived 4-5 m/s too fast and
        // stacked up bumper to bumper, trains of five to eight every lap at both turn entries, and a car that had just run
        // into the one ahead looked as if it had hit something that was not there (Josh, 2026-12-28; phone log of a 40-lap
        // race and 5 Hz logs of 17 more). Pushing is what closes a pair up, not the gap.
        public const float LineGap = 7.2f;
        // A car keeps its place to this many cars ahead of it, not only to the next one. The pair ahead closing up or
        // dropping back is then theirs to do: the third car is where it was either way. And a line slowing down is seen by
        // the car at the back when the front of it slows, instead of one bumper at a time.
        public const int LineCarsWatched = 4;
        // The gap (m) to keep to the car this many places up the line (1 = the next one). next: the gap wanted to that one.
        public static float LineHold(int place, float next, float lineGap) =>
            next + (Mathf.Min(place, LineCarsWatched) - 1) * lineGap;

        // The most cars in one train, the one being pushed included (Josh, 2026-12-27): the third in line knows not to join.
        // A longer one buckles: with a whole lane of ten in contact into turn 1 the cars in the middle were squeezed a metre
        // and more sideways, into the lanes beside them, and twenty were wrecked (Daytona, 2026-12-27).
        public const int MaxPushCars = 2;
        public const float PushingM = 1f;     // this near the bumper (m) with leave to shove, a car is in the train...
        public const float TouchingM = 0.4f;  // ...and this near it without
        public const float SameLineM = 1f;    // lateral (m) within which it is that car's bumper
        // A car is only pushed with this much gap (m, centre to centre) to the next one in its line. Pushed from any closer
        // it goes into the back of that one, which made threes faster than the third car could drop off them.
        public const float PushRoomGap = 6.2f;
        // Centre-to-centre gap (m) the third car keeps: the pair ahead closes up and drops back a metre at a time, and this
        // is the room it takes to stay off its bumper meanwhile.
        public const float ThirdCarGap = 8.5f;
        // The dab of brake (m/s²) that keeps it there. A lift alone did not: in the tow of two cars the third sat on the
        // bumper with the throttle shut, and 43% of trains were three cars or more (Daytona, 2026-12-27). With this much air
        // (m) to the bumper it wants to be dropping back at up to ThirdBackMps, less the nearer it is to its gap.
        public const float ThirdBackMps = 1.5f, ThirdGain = 1.5f, MaxThirdDecel = 2f;
        public static float ThirdCarDecel(float closingMps, float air, float airWanted)
        {
            if (air >= airWanted) return 0f;
            float want = -ThirdBackMps * Mathf.Clamp01((airWanted - air) / Mathf.Max(0.1f, airWanted));
            return Mathf.Clamp((closingMps - want) * ThirdGain, 0f, MaxThirdDecel);
        }

        // Now and then a driver overdoes it: onto the bumper too quickly, not quite square, and still leaning on it into the
        // turn. That is what wrecks a plate race, and with every push done properly there were none: no wreck caution in
        // five 15-lap Daytona races (Josh, 2026-12-27: too few). The chance is per shove; an aggressive driver's is
        // three times a careful one's, and it doubles on the run-in. One AI car to another only: never the player's car.
        public const float OverdoneChance = 0.02f, OverdoneRunIn = 2f;
        public static float OverdoneShare(float aggression01, float runIn01) =>
            OverdoneChance * Mathf.Lerp(0.5f, 1.5f, aggression01) * Mathf.Lerp(1f, OverdoneRunIn, runIn01);
        public const float OverdoneClosing = 4f;     // times the closing speed of a proper one
        public const float OverdoneAlignedM = 0.9f;  // as far off square (m) as it still pushes from
        public const float OverdoneOverlapM = 0.4f;  // aimed this far into the bumper
        // One that lands hooks the car ahead this often: onto a corner of its bumper, turning it round. Square on, even a
        // 5 m/s hit only shoves it forward - 54 overdone pushes in two 20-lap Daytona races wrecked nobody.
        public const float HookChance = 0.06f;
        public const float HookYawDeg = 100f;        // deg/s it is turned at: at 200 mph a driver saves 70, and 90 goes right round
        // offM: how far off square the push is. Dead square it is half as likely, at the limit half as likely again.
        public static float HookShare(float offM) => HookChance * Mathf.Lerp(0.5f, 1.5f, Mathf.Abs(offM) / OverdoneAlignedM);
        // Which way: a push on the left of the bumper (offM of the pusher from the car ahead, + = left) turns the nose right.
        public static float HookYaw(float offM) => offM >= 0f ? -HookYawDeg : HookYawDeg;

        // How long the next shove or rest lasts (s). roll: 0..1.
        public static float PhaseSeconds(bool shove, float aggression01, float roll, float runIn01 = 0f)
            => shove ? ShoveSeconds * Mathf.Lerp(0.8f, 1.2f, roll) * Mathf.Lerp(1f, RunInShove, runIn01)
                     : RestSeconds * (1.5f - Mathf.Clamp01(aggression01)) * Mathf.Lerp(0.75f, 1.25f, roll) * Mathf.Lerp(1f, RunInRest, runIn01);
    }
}
