using UnityEngine;

namespace Draftmaster.Sim
{
    // The player's three lane picks on a road course (legacy lane controls), the rules half. Ovals keep their Inside /
    // Middle / Outside lanes; on a road course, where the inside swaps from corner to corner, a fixed left / middle /
    // right lane never meant much, so the three picks are what to do instead (Josh, 2026-12-10, reworked 2026-12-30: "Attack
    // and Defend to still follow the Ideal line on the straights"). All three run the racing line down the straights:
    //
    //   Defend (-1, left press)  - into a braking zone, the inside is shut: across before the brakes go on, tight through the
    //                              entry, and back out to the line from the corner's slowest point. Only corners the car
    //                              brakes for, with DefendAfterStraight of straight before them; not a chicane or an esse.
    //   Ideal  ( 0)              - the racing line.
    //   Attack (+1, right press) - up onto the bumper of the car in front, in its tow (AttackFollowMph), and out alongside it
    //                              down a straight when there is a run on it, or into a braking zone when close enough to try
    //                              it there: to whichever side has more room (AttackStep). With nobody to attack the driver
    //                              overdrives the car (Overdrive): the tyres go sooner and it runs deep into corners.
    //
    // Pure: AIRacingBehaviour reads it, RoadCourseTacticsTests pin it.
    public static class RoadCourseTactics
    {
        public const int Defend = -1, Ideal = 0, Attack = 1;

        public const float MinCornerDegrees = 20f;     // a run of turning road less than this is a kink: straight
        public const float DefendAfterStraight = 50f;  // m of straight a corner needs before it to be defended
        public const float BrakingDropMph = 12f;       // the plan loses this much into a corner: one that is braked for
        public const float BrakingScan = 400f;         // m before a corner its braking is looked for over
        public const float DefendLeadSeconds = 2.5f;     // s before the brakes go on that the car starts across
        public const float DefendRampOut = 50f;        // m past the slowest point it eases back onto the line over
        public const float DefendOffInside = 2f;       // m in from the inside of the AI's bounds: no car's width left there

        public static string Name(int pick) => pick < 0 ? "Defend" : pick > 0 ? "Attack" : "Ideal";

        public struct Corner
        {
            public float Start, End;        // m along the lap; End may pass the lap's end on a corner across the line
            public int Inside;              // +1 the right of travel (a right-hander), -1 the left
            public float StraightBefore;    // m from the corner before's end to this one's start
            public float BrakeBefore;       // m before Start the car brakes from (FindBraking); negative = past Start
            public float Slowest;           // m past Start the car is at its slowest
            public bool Brakes;             // it is braked for at all
            public bool Defended => Brakes && StraightBefore >= DefendAfterStraight;
        }

        // The lap's corners, from its segments in order: `lengths` in metres, `angles` in degrees (+ left, as
        // TrackInfoV2's turns; 0 for a straight). Consecutive segments turning the same way are one corner; a run that
        // turns less than MinCornerDegrees in all counts as straight. One lap, closing on itself.
        public static Corner[] Corners(float[] lengths, float[] angles)
        {
            var list = new System.Collections.Generic.List<Corner>();
            if (lengths == null || angles == null) return list.ToArray();
            int n = Mathf.Min(lengths.Length, angles.Length);
            float lap = 0f;
            for (int i = 0; i < n; i++) lap += Mathf.Max(0f, lengths[i]);
            float at = 0f;
            int k = 0;
            while (k < n)
            {
                float len = Mathf.Max(0f, lengths[k]);
                if (angles[k] == 0f) { at += len; k++; continue; }
                int sign = angles[k] > 0f ? 1 : -1;
                float start = at, turned = 0f;
                while (k < n && angles[k] != 0f && (angles[k] > 0f ? 1 : -1) == sign)
                {
                    turned += Mathf.Abs(angles[k]);
                    at += Mathf.Max(0f, lengths[k]);
                    k++;
                }
                if (turned >= MinCornerDegrees) list.Add(new Corner { Start = start, End = at, Inside = sign > 0 ? -1 : 1 });
            }
            // A corner across the line: the last run and the first joined, when both turn the same way and touch.
            if (list.Count >= 2)
            {
                var first = list[0];
                var last = list[list.Count - 1];
                if (first.Start <= 0.01f && Mathf.Abs(last.End - lap) <= 0.01f && first.Inside == last.Inside)
                {
                    last.End = lap + first.End;
                    list[list.Count - 1] = last;
                    list.RemoveAt(0);
                }
            }
            for (int i = 0; i < list.Count; i++)
            {
                var c = list[i];
                var prev = list[(i - 1 + list.Count) % list.Count];
                float gap = c.Start - prev.End;
                if (list.Count == 1) gap = lap - (c.End - c.Start);
                else
                {
                    while (gap < 0f) gap += lap;
                    while (gap > lap) gap -= lap;
                }
                c.StraightBefore = gap;
                list[i] = c;
            }
            return list.ToArray();
        }

        // Where `distance` is relative to a corner's start, wrapped into the half-lap either side.
        static float Rel(float distance, float start, float lap)
        {
            float r = distance - start;
            if (lap > 0f)
            {
                r %= lap;
                if (r > 0.5f * lap) r -= lap;
                else if (r < -0.5f * lap) r += lap;
            }
            return r;
        }

        // Where the car brakes for each corner, from its own speed plan (mph at a distance round the lap): the slowest point of
        // the corner, and back from there for as long as the plan was quicker.
        public static void FindBraking(Corner[] corners, float lap, System.Func<float, float> planMph)
        {
            if (corners == null || planMph == null) return;
            const float step = 5f;
            for (int i = 0; i < corners.Length; i++)
            {
                var c = corners[i];
                float slowest = float.MaxValue, at = 0f;
                for (float d = 0f; d <= c.End - c.Start; d += step)
                {
                    float v = planMph(c.Start + d);
                    if (v < slowest - 0.05f) { slowest = v; at = d; }
                }
                float top = slowest, from = at;
                for (float d = at - step; d >= at - BrakingScan; d -= step)
                {
                    float v = planMph(c.Start + d);
                    if (v < top - 0.05f) break;
                    if (v > top + 0.05f) from = d;
                    top = Mathf.Max(top, v);
                }
                c.Slowest = at;
                c.BrakeBefore = -from;
                c.Brakes = top - slowest >= BrakingDropMph;
                corners[i] = c;
            }
        }

        // How far (0..1) Defend is over to the inside at `distance`, and which side that is (+1 right, -1 left; 0 none).
        // Eased across over the last `leadMetres` before the brakes go on - never from before the straight starts - held
        // through the braking and the entry to the slowest point, then eased back onto the line.
        public static float DefendWeight(float distance, float leadMetres, Corner[] corners, float lap, out int inside)
        {
            inside = 0;
            float best = 0f;
            if (corners == null) return 0f;
            for (int i = 0; i < corners.Length; i++)
            {
                var c = corners[i];
                if (!c.Defended) continue;
                float r = Rel(distance, c.Start, lap);
                float rampStart = -Mathf.Min(c.BrakeBefore + Mathf.Max(1f, leadMetres), c.StraightBefore);
                float holdStart = Mathf.Max(-c.BrakeBefore, rampStart + 1f);
                float w;
                if (r < rampStart) w = 0f;
                else if (r < holdStart) w = Smooth((r - rampStart) / (holdStart - rampStart));
                else if (r <= c.Slowest) w = 1f;
                else if (r < c.Slowest + DefendRampOut) w = 1f - Smooth((r - c.Slowest) / DefendRampOut);
                else w = 0f;
                if (w > best) { best = w; inside = c.Inside; }
            }
            return best;
        }

        // Where across the road (m, + right) the inside is shut from, between the AI's bounds.
        public static float DefendLateral(int inside, float lo, float hi)
        {
            float off = Mathf.Min(DefendOffInside, (hi - lo) * 0.5f);
            return inside > 0 ? hi - off : lo + off;
        }

        // How far (m) to where the brakes go on for the next corner that is braked for: 0 in the braking zone up to the
        // slowest point, MaxValue with none. `turnedIn`: in there, and no more than `turnInLead` m short of the corner's start.
        public static float ToBraking(float distance, Corner[] corners, float lap, float turnInLead, out bool turnedIn)
        {
            turnedIn = false;
            float nearest = float.MaxValue;
            if (corners == null) return nearest;
            for (int i = 0; i < corners.Length; i++)
            {
                var c = corners[i];
                if (!c.Brakes) continue;
                float r = Rel(distance, c.Start, lap);
                if (r >= -c.BrakeBefore && r <= c.Slowest) { turnedIn = r >= -turnInLead; return 0f; }
                float to = -c.BrakeBefore - r;
                if (to < 0f) to += lap;
                nearest = Mathf.Min(nearest, to);
            }
            return nearest;
        }

        // The inside (+1 right, -1 left) of the corner the car is in, or else the next one ahead. 0 with no corners.
        public static int NextInside(float distance, Corner[] corners, float lap)
        {
            if (corners == null || corners.Length == 0) return 0;
            int inside = 0;
            float nearest = float.MaxValue;
            for (int i = 0; i < corners.Length; i++)
            {
                var c = corners[i];
                float r = Rel(distance, c.Start, lap);
                if (r >= 0f && r <= c.End - c.Start) return c.Inside;
                float ahead = r < 0f ? -r : lap - r;
                if (ahead < nearest) { nearest = ahead; inside = c.Inside; }
            }
            return inside;
        }

        // ---- Attack ----

        public const float AttackAirM = 1.5f;             // m of air kept to the bumper ahead down a straight
        public const float AttackAirCorner = 3f;          // ...from a second before the brakes, and through the corners
        public const float AttackAirBraking = 0.06f;      // and this many seconds more of it under full braking
        public const float AttackCloseDecel = 1.8f;        // m/s²: the closing speed it carries is what this would shed in the room left
        public const float AttackSideRoom = 0.6f;         // m of daylight a side needs beyond the car's own width
        public const float AttackPassClear = 3f;          // m of air behind the car passed before cutting back to the line
        public const float AttackMoveSeconds = 1.4f;      // what a move out alongside takes
        public const float AttackRunMps = 1f;             // closing this fast is a run
        public const float AttackDiveSeconds = 2.5f;      // before the brakes go on, a move into the braking zone is made
        public const float AttackDiveGapSeconds = 0.2f;   // ...from this close behind (s, bumper to bumper)
        public const float AttackLosingSeconds = 1.2f;    // dropping back this long out of line: over, back in the tow
        public const float AttackRetrySeconds = 1.5f;     // and not out again for this long
        public const float AttackDiveCross = 1.5f;        // m more across the road the roomier side is worth into a braking zone
        public const float AttackLeftBehind = 2.3f;       // cars' widths across from the one it is on, still behind it: that move is over
        public const float AttackDaylight = 0.5f;         // m between the two cars' sides, alongside
        public const float AttackSwapSaves = 1.5f;        // m of road the other side has to save to be swapped to on the way up

        // The air (m) wanted to the bumper ahead. `braking01`: how hard the road ahead is braked for.
        public static float AttackAir(bool straight, float toBrakesM, float mySpeedMps, float braking01) =>
            straight && toBrakesM > mySpeedMps ? AttackAirM : AttackAirCorner + AttackAirBraking * mySpeedMps * Mathf.Clamp01(braking01);

        // The speed (mph) that brings the car up to `airM` off the bumper `gapM` ahead (centre to centre), and holds it there.
        public static float AttackFollowMph(float aheadMph, float gapM, float carLength, float airM)
        {
            float room = gapM - carLength - airM;
            float mps = room > 0f ? Mathf.Sqrt(2f * AttackCloseDecel * room) : Mathf.Max(room * 2.5f, -8f);
            return Mathf.Max(0f, aheadMph + mps * 2.237f);
        }

        public const float AttackGainingMps = 0.4f;       // out there and closing on it slower than this: getting nowhere, out of the tow
        public const float AttackCornerOverlap = 0.7f;    // cars' lengths behind it, at the most, to be alongside at turn-in
        public const float AttackTurnInMetres = 40f;      // before the corner starts the line leaves for it
        public const float AttackTurnInSeconds = 0.25f;    // ...and this long before that, whose corner it is is settled
        public const float AttackTouchAir = 0.9f;         // m off the bumper ahead the brake has the run gone by

        // The braking (m/s²) that takes the run onto a bumper `airM` ahead out before it gets there; 0 while a lift will do it.
        public static float AttackBrake(float closingMps, float airM)
        {
            if (airM < AttackTouchAir) return closingMps > -1f ? 3f : 0f;
            if (closingMps < 0.5f) return 0f;
            float need = closingMps * closingMps / (2f * Mathf.Max(0.3f, airM - AttackTouchAir));
            return need > 1f ? need : 0f;
        }

        // What Attack sees of the car it is after: the nearest ahead in reach, or the one it is alongside.
        public struct AttackView
        {
            public bool Car;               // there is one
            public float Gap;              // m, centre to centre, + ahead of us
            public float ClosingMps;       // + catching it
            public float Across;           // m we are to the right of it (- left)
            public bool HeldUp;            // well off the throttle behind it for a while: there is speed in hand
            public float LeftRoom, RightRoom;   // m of clear road beside it, from its flank to the edge or the next car
            public float LeftNow, RightNow;     // ...where it is this moment, before it goes anywhere
            public float LeftMove, RightMove;   // m across the road we would have to go to be alongside it on that side
            public int Inside;             // of the next corner: takes a tie
            public float SpeedMps;
            public float ToBrakes;         // m to where the brakes go on (ToBraking)
            public bool TurnedIn;          // into a corner that was braked for, up to its slowest point
            public bool Straight;          // on a straight
            public float CarLength, CarWidth;
        }

        public struct AttackMove
        {
            public int Side;               // 0 on the line, else the side (+1 right, -1 left) of the car it is going by
            public float Losing;           // s dropping back while out there
            public float Wait;             // s before the next try
        }

        // One step of the move. On the line, in the tow, until there is a run on the car or a braking zone to try it in;
        // then out to the side with more room, and there until it is by, or it is clear it will not be.
        public static AttackMove AttackStep(AttackMove m, in AttackView v, float dt)
        {
            m.Wait = Mathf.Max(0f, m.Wait - dt);
            float needs = v.CarWidth + AttackSideRoom;
            if (!v.Car) { m.Side = 0; m.Losing = 0f; return m; }
            float across = Mathf.Abs(v.Across);
            // Coming up to the brakes: worth being out there for. Equal down the straight, it is there a quicker car gets by.
            bool dive = !v.TurnedIn && v.ToBrakes < v.SpeedMps * AttackDiveSeconds;
            // Once it has turned in, only half a car or more alongside counts: with a nose in there the corner is theirs.
            bool alongside = v.Gap > -v.CarLength && v.Gap < v.CarLength * (v.TurnedIn ? AttackCornerOverlap + (m.Side != 0 ? 0.2f : 0f) : 1f);
            if (m.Side != 0)
            {
                if (v.Gap < -(v.CarLength + AttackPassClear)) return Back(m, 0f);
                // It has gone off across the road from us, the way the line goes, and we are not up beside it: after it, on the line.
                if (v.Gap > v.CarLength * AttackCornerOverlap && across > v.CarWidth * AttackLeftBehind) return Back(m, 0.5f);
                if (v.Gap < v.CarLength * AttackCornerOverlap) { m.Losing = 0f; return m; }   // well alongside, or by and not yet clear
                // Still behind it and it is off across the road: by on the side it leaves, not across the road ahead of it
                // (Josh, 2026-12-30: "swung completely over to the other side of the track losing a lot of the momentum").
                if (v.Straight && !v.TurnedIn && v.Gap > v.CarLength + AttackTouchAir
                    && (m.Side < 0 ? v.RightRoom : v.LeftRoom) >= needs
                    && (m.Side < 0 ? v.LeftMove - v.RightMove : v.RightMove - v.LeftMove) > AttackSwapSaves) m.Side = -m.Side;
                if (alongside && (v.TurnedIn || v.ClosingMps >= AttackGainingMps)) { m.Losing = 0f; return m; }
                // Still getting out from behind it, the car ahead sets the speed: that is not losing ground.
                if (v.ClosingMps >= AttackGainingMps) m.Losing = 0f;
                else if (across > v.CarWidth || v.Gap > v.CarLength + AttackAirCorner) m.Losing += dt;
                if (m.Losing > AttackLosingSeconds && !dive) return Back(m, AttackRetrySeconds);
                // Not alongside by turn-in: in behind, and the line through the corner.
                if (v.TurnedIn) return Back(m, 0f);
                if (alongside) return m;
                if ((m.Side < 0 ? v.LeftRoom : v.RightRoom) < needs) return Back(m, 0.5f);
                return m;
            }
            // Beside it already, on another line through a corner or as it moved over: hold that side.
            int on = v.Across > 0f ? 1 : -1;
            if (alongside && across > v.CarWidth * 0.8f && (m.Wait <= 0f || v.Gap < v.CarLength * AttackCornerOverlap)) { m.Side = on; m.Losing = 0f; return m; }
            if (m.Wait > 0f && !dive || v.Gap <= 0f || v.TurnedIn) return m;
            float air = v.Gap - v.CarLength;
            bool run = v.Straight && (v.HeldUp && air < 2f * AttackAirM + 1f
                       || v.ClosingMps >= AttackRunMps && air < AttackAirM + v.ClosingMps * AttackMoveSeconds);
            dive &= air < v.SpeedMps * AttackDiveGapSeconds;
            // Half out from behind it close up: that side or none, not across its bumper to the other.
            // Out from behind it already, with a car's width there: that side, whatever is on the other (at Watkins Glen's Turn 1 it
            // crossed 5 m of road behind the car to the roomier side, and was on the brakes before it got there).
            if ((run || dive) && across > v.CarWidth * 0.75f && (on < 0 ? v.LeftNow : v.RightNow) >= needs) m.Side = on;
            else if (run || dive)
                m.Side = across > v.CarWidth * 0.5f && air < AttackAirCorner ? ((on < 0 ? v.LeftRoom : v.RightRoom) >= needs ? on : 0)
                       : NearerSide(in v, needs, run ? 0.5f : AttackDiveCross);
            m.Losing = 0f;
            return m;
        }

        static AttackMove Back(AttackMove m, float wait) => new AttackMove { Side = 0, Losing = 0f, Wait = Mathf.Max(m.Wait, wait) };

        // The side that takes the least steering, if a car fits there; the roomier one when there is no more than `tie` m in it.
        // Into a braking zone too: across behind the car to the roomier side, the brakes were on before it was out from behind it
        // (Josh, 2026-12-31: "It just needed to deviate just enough to get alongside").
        static int NearerSide(in AttackView v, float needs, float tie)
        {
            bool left = v.LeftRoom >= needs, right = v.RightRoom >= needs;
            if (!left || !right || Mathf.Abs(v.LeftMove - v.RightMove) <= tie) return RoomierSide(v.LeftRoom, v.RightRoom, needs, v.Inside);
            return v.LeftMove < v.RightMove ? -1 : 1;
        }

        // The side with more room, if a car fits there; half a metre in it or less is a tie, and the inside takes that.
        public static int RoomierSide(float left, float right, float needs, int inside)
        {
            int side = Mathf.Abs(left - right) <= 0.5f && inside != 0 ? inside : right > left ? 1 : -1;
            if ((side < 0 ? left : right) >= needs) return side;
            return (side < 0 ? right : left) >= needs ? -side : 0;
        }

        // ---- Attack with nobody to attack ----

        public const float OverdriveFromSeconds = 1f, OverdriveFullSeconds = 2f;   // s to the car ahead it comes in over
        public const float OverdriveWear = 0.8f;          // tyre wear on top of the car's own, at full
        public const float OverdriveMistakes = 1f;        // and the driver's own lapses on top of theirs
        public const float OverdriveDeepChance = 0.25f;   // chance a braking zone, at full, on good tyres, of braking too late
        public const float OverdriveDeepWorn = 1f;        // ...more, per unit of grip the tyres have lost

        public static float Overdrive(float gapSeconds) => Mathf.InverseLerp(OverdriveFromSeconds, OverdriveFullSeconds, gapSeconds);

        public static float DeepChance(float overdrive01, float gripLost01) =>
            Mathf.Clamp01(Mathf.Clamp01(overdrive01) * (OverdriveDeepChance + OverdriveDeepWorn * Mathf.Clamp01(gripLost01)));

        static float Smooth(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }
    }
}
