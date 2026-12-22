using UnityEngine;

namespace Draftmaster.Sim
{
    // Following the car ahead in a single-file oval train (Docs/Oval-Lanes.md, stage 2).
    //
    // A constant-time-headway follower: the gap wanted to the car ahead is a standstill gap plus a time gap at the
    // car's own speed, and the speed asked for is the car ahead's speed plus a share of the gap error:
    //
    //     wanted = standstillGap + headwaySeconds x v
    //     speed  = vAhead + gapGain x (gap - wanted)
    //
    // Two properties make it a train rather than an accordion:
    //  - The headway term is what damps the line. With the car's speed loop lagging by tau seconds, a gap error
    //    passed down the line shrinks at every frequency as long as headwaySeconds x (2 + gapGain x headwaySeconds)
    //    >= 2 tau - here 0.3 s x 2.15 against a speed loop of ~0.2 s, so a lift by the car at the front fades out
    //    down the train instead of growing. (With no lag the transfer from one car's speed to the next is
    //    (s + k) / ((1 + k h) s + k), never above 1.)
    //  - The approach is planned on a lift and a dab of brake. Closing from further back, the speed over the car ahead
    //    is held to what they can take off by the time the gap is right: sqrt(2 x b x (gap - wanted)), where b is
    //    the deceleration a lift gives right now plus approachBrakeDecel. In a tow a lift sheds less (the car ahead
    //    is pushing the air aside), so b is smaller there and the car backs off earlier - the draft pulling it closer
    //    is planned for, not discovered at the bumper. (Until 2026-12-01 it was the lift alone, ~0.6 m/s² in a tow,
    //    and a car closing at a few m/s started backing off tens of metres short of its gap.)
    // The dab is asked for as a deceleration (Command.brakeDecelMps2); past it, braking only comes in when the car
    // is genuinely too quick for the gap (SplineInputDriver brakes gently past a margin), and hard only in an
    // emergency: still closing with less room than a firm stop needs.
    //
    // The launch (a green flag, start or restart): the field goes green nose to tail, far closer than the time gap
    // wants at race speed, and the gap it wants grows with every m/s gained. Held to that law, every car lifted for
    // the one ahead the moment the green fell and the whole field stacked up behind the front row. So until a car is
    // up to speed it is held off only by `launchGap`: flat out, backing off for the car ahead only when it is
    // closing on it too quickly to stop short of launchGap on a lift. Once up to speed the time gap it wants starts
    // from the gap it has and grows by `launchHeadwayGrowth` seconds a second (the caller's headwayLimit) up to
    // headwaySeconds. Opening a gap means running slower than the car ahead, and down a train that adds up: opened
    // at 1 m/s a car, the eighth car in line ran 10 m/s under its plan out of turn 2 at Texas. Growing slowly, the
    // train strings out over a couple of laps, the tail a few mph down, not in one go. Grown in time, not metres, so
    // the gap law keeps its speed term (the damping) the whole way.
    public static class TrainFollow
    {
        [System.Serializable]
        public struct Spec
        {
            public float standstillGap;   // m, centre to centre, at a standstill
            public float headwaySeconds;  // s of time gap at the car's own speed, on top
            public float gapGain;         // 1/s: m/s asked for over the car ahead per metre of gap to spare
            public float liftShare;       // share of a lift's deceleration the approach plans on
            public float approachBrakeDecel; // m/s² of light braking the approach plans on top of the lift (not in a launch)
            public float hardGap;         // m, centre to centre: closing inside this is an emergency
            public float emergencyDecel;  // m/s²: needing more than this to stop closing is an emergency
            public float launchGap;       // m, centre to centre: the only gap a launching car is held to
            public float launchHeadwayGrowth; // s per s: how fast the time gap wanted grows back after a launch
            public float launchHeadwayMin;    // s: the least time gap wanted once a launch is over

            public static Spec Default => new Spec
            {
                standstillGap = 7f,       // a 4.8 m car and 2.2 m of air
                // 0.2 s (2026-11-28, was 0.3): ~22 m centre to centre at Texas speeds, not ~30 - at 0.3 the trains ran five car
                // lengths apart and the field felt strung out (Josh: "generally didn't run very close together").
                // 0.1 s (2026-12-01): at 0.2 the Texas trains still lifted 3.5 car lengths back (Josh: "overly cautious,
                // backing off with quite a lot of space in front"). 0.1 s is ~15 m centre to centre at 80 m/s - two car
                // lengths of air - the least time gap a launch already runs every train at (launchHeadwayMin). The
                // two-train sim at 0.2 damped a leader's lift from 3.5 m at the first follower to 1.4 m at the eighth,
                // so there was margin to spend on the gap.
                // Tried 0.08 s with a 6 m standstill gap (2026-12-18) for closer trains: on the phone at Texas it gave six
                // cautions in 14 minutes, three of them pile-ups within 3 s of the green. Back to 7 m + 0.1 s.
                headwaySeconds = 0.1f,
                gapGain = 0.5f,           // overdamped with the speed loop: settles in ~2 s, no overshoot
                liftShare = 0.8f,
                // A dab of brake (0.1 g) on top of the lift: planned on the lift alone (0.6 m/s² in a full tow) a car
                // closing at 5 m/s started backing off ~20 m before its gap, 10 m/s ~80 m before. With the dab it closes
                // in and matches the car ahead's speed at the gap (Command.brakeDecelMps2).
                approachBrakeDecel = 1f,
                hardGap = 6f,             // 1.2 m bumper to bumper
                emergencyDecel = 4f,
                launchGap = 6f,           // 1.2 m of air: the formation stacks the rows up ~6.4 m apart for the green (7.5 m had
                                          // every car start inside it and lift off the green)
                launchHeadwayGrowth = 0.004f,   // 0.04 -> 0.1 s in 15 s: ~0.26 m/s a car at 65 m/s
                // With no time gap at all the line has no damping: a car merging ahead of the front of a train out of
                // turn 2 at Texas squeezed the cars behind to 0.3 m nose to tail. It was 0.1 s, from when the
                // full law asked 0.3; at the 0.1 s headway of today that is the full law at once - 6 m wanted while
                // launching, 14 m the step after - and each car in turn stood on the brake at 155-170 mph in turn 1 with the
                // train still coming behind it (Texas soak 2026-12-22). 0.04 s asks for ~10 m as a launch ends.
                launchHeadwayMin = 0.04f,   // less than headwaySeconds, or nothing grows back
            };
        }

        public struct Command
        {
            public float speedMps;      // the most this car should be doing for the gap
            public float wantedGap;     // m, centre to centre
            public bool emergency;      // closing too fast for a gentle response: brake as hard as it takes
            // m/s² to brake at to shed the closing speed by the wanted gap, when a lift alone would not (at most the lift
            // plus approachBrakeDecel - the brake carries all of it, as a car on the brake no longer coasts as well);
            // 0 when a lift does it, opening, or launching.
            public float brakeDecelMps2;
        }

        // Backing out of a squeeze: the car being followed is beside this one's nose, not in front of it (overlapped, or a
        // car length up and half a lane across - three wide with the lines coming together). Its gap is centre to centre
        // along the road, so Follow reads a car alongside as one about to be run into and asks for the brakes; the driver
        // only has to drop back a car length. Not when really closing on it.
        public const float SqueezeGap = 12f;        // m along the road: nearer than this
        public const float SqueezeLateral = 1.4f;   // m across, centre to centre: further than this (a car is 2 m wide)
        public const float SqueezeClosing = 4f;     // m/s: closing faster than this is a car about to be hit
        public const float SqueezeEase = 2f;        // m/s under the car alongside: as slow as the driver goes to drop back

        public const float SqueezeClear = 2.2f;     // m across: further than this and the bodies miss
        public const float CarLength = 5f;
        public const float SqueezeLiftDecel = 1f;   // m/s2 a lift sheds, part of it lost in the tow

        // With the bodies still overlapping across the road and the other car's tail ahead of this one's nose, lifting is
        // only for a car that has a second in hand before it gets there, and that a lift slows in time: when the pack
        // checks up it has to brake.
        public static bool Squeezed(float gap, float lateralGap, float closingMps)
        {
            float across = Mathf.Abs(lateralGap);
            if (gap >= SqueezeGap || across <= SqueezeLateral) return false;
            float room = gap - CarLength;
            float limit = across < SqueezeClear && room > 0f
                ? Mathf.Min(SqueezeClosing, Mathf.Min(room, Mathf.Sqrt(2f * SqueezeLiftDecel * room))) : SqueezeClosing;
            return closingMps < limit;
        }

        public static float WantedGap(in Spec s, float speedMps) =>
            s.standstillGap + s.headwaySeconds * Mathf.Max(0f, speedMps);

        // gap: m centre to centre to the car ahead in the lane (along the track). liftDecelMps2: what lifting off
        // the throttle sheds right now (less in a tow). headwayLimit: the most time gap wanted (s; under
        // headwaySeconds while a train opens out after a launch). launching: the car is still getting up to speed
        // after a green - it is held only to launchGap, and only by the approach (the most a lift can take off in the
        // room there is).
        public static Command Follow(in Spec s, float gap, float speedMps, float aheadSpeedMps, float liftDecelMps2,
                                     float headwayLimit = float.MaxValue, bool launching = false)
        {
            float wanted = s.standstillGap + Mathf.Min(s.headwaySeconds, Mathf.Max(0f, headwayLimit)) * Mathf.Max(0f, speedMps);
            if (launching) wanted = Mathf.Min(wanted, s.launchGap);
            var c = new Command { wantedGap = wanted };
            float spare = gap - c.wantedGap;
            float linear = aheadSpeedMps + s.gapGain * spare;
            float dab = launching ? 0f : Mathf.Max(0f, s.approachBrakeDecel);
            float b = Mathf.Max(0.2f, liftDecelMps2 * s.liftShare + dab);
            float approach = aheadSpeedMps + Mathf.Sqrt(2f * b * Mathf.Max(0f, spare));
            // Launching with room to spare, the linear gap term would ask for less than the car ahead is doing as soon
            // as the gap stops growing; the approach alone lets it run flat out until it is genuinely closing in.
            c.speedMps = Mathf.Max(0f, launching && spare > 0f ? approach : Mathf.Min(linear, approach));

            float closing = speedMps - aheadSpeedMps;
            // The steady deceleration that sheds the closing speed by the wanted gap, where it is more than a lift gives:
            // the dab the approach was planned on, so the car matches speed at the gap instead of running past it onto
            // the brake-margin feedback (or, short of it, coasting from far back).
            if (closing > 0f && dab > 0f)
            {
                float need = closing * closing / (2f * Mathf.Max(1f, spare));
                float lift = Mathf.Max(0f, liftDecelMps2);
                if (need > lift) c.brakeDecelMps2 = Mathf.Min(need, lift + dab);
            }
            float room = gap - s.hardGap;
            if (closing > 0f)
                c.emergency = room <= 0f || closing * closing / (2f * room) > s.emergencyDecel;
            return c;
        }
    }
}
