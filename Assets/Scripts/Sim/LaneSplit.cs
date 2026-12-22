using System.Collections.Generic;
using UnityEngine;

namespace Draftmaster.Sim
{
    // Which side lane an oval car splits into at once - a car level with it, or the ideal line about to run into a car
    // close by (SplineDriver.StepPairLanes). Those moves are made even mid-corner and never turned back, so the lane has
    // to be one nobody is in. Pure: laterals and speeds in, a lane index out.
    //
    // Texas soak races, 2026-12-21: most full-course cautions began with a light touch door to door in a turn. A car on
    // the ideal with an Inside car 12 m up the road took the Outside lane whoever was in it (Hamlin across into Cindric,
    // Grala across into Bell), and a car counted the ones nose to tail with it in its own lane as level with it, so it
    // moved over for them into a car coming up in the Middle (McDowell into Preece).
    public static class LaneSplit
    {
        public const float InLineAlong = 5.2f;     // m, centre to centre: a 4.8 m car length and a little - not overlapping
        public const float InLineLateral = 1.2f;   // m across: one behind the other
        public const float Room = 9f;              // m, centre to centre, a lane must be clear ahead and behind
        public const float ClosingSeconds = 2f;    // s of closing speed on top of Room (a move takes ~2.5 s)
        public const float Overlap = 6.5f;         // m: level with us, or as good as
        public const float LaneWidth = 2f;         // m across: a car this near a lane's line is in it

        // A car near this one: + along = ahead. `line` = the lateral of the side lane it holds or is moving to; NaN for a
        // car on the ideal (it is about to split too) or in no lane.
        public struct Near
        {
            public float along, lateral, line, mps;
        }

        // Nose to tail with us rather than level: a car in our train, which the train's gap looks after.
        public static bool InLine(float along, float lateralGap) =>
            Mathf.Abs(along) >= InLineAlong && Mathf.Abs(lateralGap) < InLineLateral;

        // Whether `car` is in the way of moving from `myLateral` to the lane at `lane`.
        public static bool Holds(in Near car, float lane, float myLateral, float myMps)
        {
            float closing = car.along >= 0f ? myMps - car.mps : car.mps - myMps;
            if (Mathf.Abs(car.along) >= Room + Mathf.Max(0f, closing) * ClosingSeconds) return false;
            if (!float.IsNaN(car.line) && Mathf.Abs(car.line - lane) < LaneWidth) return true;
            // On the far side of us from the lane: not in the way of it.
            float way = Mathf.Sign(lane - myLateral);
            float across = (car.lateral - myLateral) * way;
            if (across <= 0f) return false;
            if (Mathf.Abs(car.lateral - lane) < LaneWidth) return true;
            return Mathf.Abs(car.along) < Overlap && across < Mathf.Abs(lane - myLateral);   // between us and it
        }

        // The lane to take: `wanted` if it is free, else the nearest free one. With none free, the nearest that has nobody
        // level with us in it (the train's gap drops us in behind whoever is ahead there), else `wanted`.
        public static int Pick(float[] lanes, int wanted, float myLateral, float myMps, List<Near> cars)
        {
            if (!Held(lanes[wanted], myLateral, myMps, cars, float.MaxValue)) return wanted;
            int best = Nearest(lanes, myLateral, myMps, cars, float.MaxValue);
            if (best < 0) best = Nearest(lanes, myLateral, myMps, cars, Overlap);
            return best < 0 ? wanted : best;
        }

        static int Nearest(float[] lanes, float myLateral, float myMps, List<Near> cars, float within)
        {
            int best = -1;
            for (int i = 0; i < lanes.Length; i++)
            {
                if (Held(lanes[i], myLateral, myMps, cars, within)) continue;
                if (best < 0 || Mathf.Abs(lanes[i] - myLateral) < Mathf.Abs(lanes[best] - myLateral)) best = i;
            }
            return best;
        }

        static bool Held(float lane, float myLateral, float myMps, List<Near> cars, float within)
        {
            for (int i = 0; i < cars.Count; i++)
                if (Mathf.Abs(cars[i].along) < within && Holds(cars[i], lane, myLateral, myMps)) return true;
            return false;
        }
    }
}
