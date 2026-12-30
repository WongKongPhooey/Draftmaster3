using System.Collections.Generic;
using UnityEngine;

namespace Draftmaster.Sim
{
    // When an AI car's race is over, and where it is parked once it is — lifted out of AIRetirement so it can be
    // pinned in EditMode.
    //
    // Two ways out. A car bent past `breakdownDamage`, or with a wheel off (WheelHubs), stops working: the engine
    // is gone, it rolls to a stop, and after a short wait (`brokenWait`) it is retired. A car that is not broken but has sat stopped on the circuit
    // for `stuckWait` — beached, wedged against a wall, pointing the wrong way with nobody able to get it going —
    // is retired too. Either way it is then lifted off the circuit to the far side of the infield wall, out of the
    // race, and stops raising yellows.
    public static class AIRetirementRule
    {
        // Whether bodywork this damaged (VehicleDamage.DamageLevel, 0..1) has stopped the car working.
        // A threshold of 0 or less disables breakdowns.
        public static bool BrokenDown(float damage, float breakdownDamage) =>
            breakdownDamage > 0f && damage >= breakdownDamage;

        // The same, with the wheels counted: a car that has lost a wheel (VehicleDamage.WheelsOff — the bodywork
        // folded in past the point where it joins the axle, see WheelHubs) is finished whatever its damage figure
        // says, unless `wheelOffBreaksDown` is off.
        public static bool BrokenDown(float damage, float breakdownDamage, int wheelsOff, bool wheelOffBreaksDown) =>
            (wheelOffBreaksDown && wheelsOff > 0) || BrokenDown(damage, breakdownDamage);

        // And the nose: a front end folded back `frontCrush` metres (VehicleDamage.EndCrush) has taken the radiator
        // and the engine with it. The damage figure can't see that - it adds at most ~0.18 a hit, so one big head-on
        // that smashed the front flat scored 0.23 and the car drove on (Bell, Daytona, 2026-11-21).
        // A threshold of 0 or less leaves the nose out of it.
        public static bool BrokenDown(float damage, float breakdownDamage, int wheelsOff, bool wheelOffBreaksDown,
                                      float frontCrush, float breakdownFrontCrush) =>
            (breakdownFrontCrush > 0f && frontCrush >= breakdownFrontCrush)
            || BrokenDown(damage, breakdownDamage, wheelsOff, wheelOffBreaksDown);

        // And the denting you can see: `dent` is VehicleDamage.DentAmount, the mean fold of the bodywork (0..1). The
        // damage figure is a running total of every hit, so light dents all round add up to 1.0 on a car that is
        // plainly fine; the fold is what tells a wreck from a scuffed car.
        public static bool BrokenDown(float damage, float breakdownDamage, int wheelsOff, bool wheelOffBreaksDown,
                                      float frontCrush, float breakdownFrontCrush, float dent, float breakdownDent) =>
            (breakdownDent > 0f && dent >= breakdownDent)
            || BrokenDown(damage, breakdownDamage, wheelsOff, wheelOffBreaksDown, frontCrush, breakdownFrontCrush);

        // Whether a car this dented (DentAmount) still runs but limps (slowed, in for repairs): from `limpDent` up to
        // the breakdown line. 0 or less disables limping.
        public static bool Limping(float dent, float limpDent, float breakdownDent) =>
            limpDent > 0f && dent >= limpDent && !(breakdownDent > 0f && dent >= breakdownDent);

        // Whether a car stopped for `stoppedFor` seconds (negative = moving) is retired now. A broken-down car goes
        // after `brokenWait`; one that could still drive only after the longer `stuckWait`.
        public static bool Retire(float stoppedFor, bool brokenDown, float brokenWait, float stuckWait)
        {
            if (stoppedFor < 0f) return false;
            return stoppedFor >= (brokenDown ? brokenWait : stuckWait);
        }

        // Whether a car counts as stopped for that wait: down to `stoppedBelowMph` - or broken down under a caution
        // `sinceBroke` seconds ago and still rolling after `rollSeconds`, which is the caution's queue pushing it round.
        public static bool CountsAsStopped(float mph, float stoppedBelowMph, bool brokeUnderCaution, float sinceBroke,
                                           float rollSeconds) =>
            mph <= stoppedBelowMph || (brokeUnderCaution && rollSeconds > 0f && sinceBroke >= rollSeconds);

        // The order spots along the track are tried in, as metres from where the car stopped: right beside it
        // first, then alternately further ahead and behind in `step` metre steps out to `max`.
        public static IEnumerable<float> AlongOffsets(float step, float max)
        {
            yield return 0f;
            if (step <= 0f) yield break;
            for (float d = step; d <= max + 1e-3f; d += step)
            {
                yield return d;
                yield return -d;
            }
        }

        // Whether `point` keeps at least `margin` metres from the edge of the road everywhere — measured against
        // every centreline sample, not only the nearest stretch, so a spot in a road course's infield is not
        // sat on another part of the same circuit. `centres` and `halfWidths` are parallel.
        public static bool ClearOfRoad(Vector2 point, IReadOnlyList<Vector2> centres, IReadOnlyList<float> halfWidths,
                                       float margin)
        {
            if (centres == null) return true;
            for (int i = 0; i < centres.Count; i++)
            {
                float half = halfWidths != null && i < halfWidths.Count ? halfWidths[i] : 0f;
                float clear = half + margin;
                if ((point - centres[i]).sqrMagnitude < clear * clear) return false;
            }
            return true;
        }

        // Whether `point` is at least `minGap` metres from every spot already taken by another retired car.
        public static bool ClearOfOthers(Vector2 point, IReadOnlyList<Vector2> taken, float minGap)
        {
            if (taken == null) return true;
            for (int i = 0; i < taken.Count; i++)
                if ((point - taken[i]).sqrMagnitude < minGap * minGap) return false;
            return true;
        }

        // Whether a circle of `radius` metres at `point` is wholly outside a camera frame centred on `viewCentre`,
        // `halfHeight` metres from centre to top edge and `aspect` (width over height) wide, with `margin` metres to
        // spare. Tested against the circle through the frame's corners, so it holds whichever way the view is rolled
        // (the swing camera turns the picture with the car).
        public static bool OutOfShot(Vector2 point, float radius, Vector2 viewCentre, float halfHeight, float aspect,
                                     float margin)
        {
            float h = Mathf.Max(0f, halfHeight);
            float w = h * Mathf.Max(0.01f, aspect);
            float reach = Mathf.Sqrt(h * h + w * w) + Mathf.Max(0f, radius) + Mathf.Max(0f, margin);
            return (point - viewCentre).sqrMagnitude > reach * reach;
        }

        // Whether a car waiting out of sight to be moved to its parking spot should be moved now: as soon as
        // nobody can see it go or arrive, or — so a car stopped in a fixed view (a grandstand seat, a camera
        // following it) cannot hold a caution out for ever — once it has waited `forceAfter` seconds
        // (0 or less = wait for ever).
        public static bool MoveOutOfSight(bool carInShot, bool spotInShot, float waited, float forceAfter)
        {
            if (!carInShot && !spotInShot) return true;
            return forceAfter > 0f && waited >= forceAfter;
        }

        // Whether the retirement checks look at a car this step: the race is running and the car is in the scene, and
        // either its own model drives it or a caution's queue does. Under a caution FormationController switches the
        // car's model off and drives it kinematically - which is exactly the car the "too damaged to restart" check is
        // for. Reading "model off" as "not in play" skipped that check every caution, so wrecked cars rode round in
        // the queue and broke down in the middle of the restarting pack (Daytona, 2026-11-21: damage 1.00, a wheel off
        // and a crushed nose, all at the green).
        public static bool Watched(bool raceRunning, bool active, bool modelOn, bool queuedUnderCaution) =>
            raceRunning && active && (modelOn || queuedUnderCaution);

        // Whether a broken car still waiting out of shot to be moved, since the caution it was retired under, goes now
        // whoever is looking: the restart has come, and left on the road it breaks down in the middle of the pack.
        public static bool MoveForRestart(bool brokenDown, bool waitingSinceCaution, bool underCaution) =>
            brokenDown && waitingSinceCaution && !underCaution;

        // Whether a car limping under a caution (Limping) is finished rather than restarted: the green has been
        // signalled, so pit road has shut and nobody will repair it before the restart. Left in the queue it was
        // handed back its own model at the green and limped at limpMph in the middle of a pack going flat out - the
        // car behind ran into it (Daytona, 2026-11-27: three cars dented 0.08-0.12 in a 5-lap race too short to
        // pit, 45 mph at the restart, Larson lost a wheel on them 3 s after the green).
        // Not while it can still get to the pit entry first (`canStillPit`, PitStopController.CanPitBeforeRestart): a
        // damaged car pits before the restart, pit road shut or not.
        public static bool TooBentToRestart(bool limping, bool greenSignalled, bool canStillPit = false) =>
            limping && greenSignalled && !canStillPit;

        // Whether lap distance `d` lies on the stretch beside pit road, from the pit entry round to the pit exit
        // (either may sit past the start/finish seam). A car stopped there is retired to its pit box: an oval's
        // front stretch bows out from pit road through the tri-oval (Daytona 78 m at the start/finish line, Texas
        // 74 m), so distance to pit road alone sent wrecks right by the line over the infield wall instead.
        public static bool AlongsidePitRoad(float d, float pitEntry, float pitExit, float lap)
        {
            if (lap <= 0f) return false;
            d = Repeat(d, lap);
            pitEntry = Repeat(pitEntry, lap);
            pitExit = Repeat(pitExit, lap);
            if (Mathf.Approximately(pitEntry, pitExit)) return false;
            return pitEntry < pitExit ? d >= pitEntry && d <= pitExit : d >= pitEntry || d <= pitExit;
        }

        static float Repeat(float v, float lap) => ((v % lap) + lap) % lap;

        // Practice and qualifying: whether an AI car out on a run is towed back to its pit box. There is no retiring
        // from a practice session - a car that has stopped on the circuit (crashed, beached, facing the wrong way)
        // is fetched by the truck and the crew fix it for its next run. Only a car out on a run (not parked in its
        // box) counts; the waits are the race's (Retire): short for a car too damaged or dry to drive on, longer
        // for one that might still get itself going.
        public static bool TowInPractice(bool outOnRun, float stoppedFor, bool wrecked, float wreckedWait, float stuckWait) =>
            outOnRun && Retire(stoppedFor, wrecked, wreckedWait, stuckWait);

        // Whether `point` is inside the closed outline (even-odd). The lap's centreline is one: inside it is the infield.
        public static bool InsidePolygon(Vector2 point, IReadOnlyList<Vector2> outline)
        {
            bool inside = false;
            if (outline == null) return false;
            for (int i = 0, j = outline.Count - 1; i < outline.Count; j = i++)
            {
                Vector2 a = outline[i], b = outline[j];
                if ((a.y > point.y) != (b.y > point.y) && point.x < (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x)
                    inside = !inside;
            }
            return inside;
        }

        // Whether two convex outlines overlap (either winding; just touching is not overlapping): a car's rectangle
        // against a piece of scenery, neither of them square to the world.
        public static bool Overlap(IReadOnlyList<Vector2> a, IReadOnlyList<Vector2> b) => !Separated(a, b) && !Separated(b, a);

        static bool Separated(IReadOnlyList<Vector2> a, IReadOnlyList<Vector2> b)
        {
            for (int i = 0, j = a.Count - 1; i < a.Count; j = i++)
            {
                Vector2 side = a[i] - a[j];
                Vector2 axis = new Vector2(-side.y, side.x);
                if (axis.sqrMagnitude < 1e-12f) continue;
                Span(a, axis, out float aMin, out float aMax);
                Span(b, axis, out float bMin, out float bMax);
                if (aMax <= bMin || bMax <= aMin) return true;
            }
            return false;
        }

        static void Span(IReadOnlyList<Vector2> points, Vector2 axis, out float min, out float max)
        {
            min = float.MaxValue;
            max = float.MinValue;
            for (int i = 0; i < points.Count; i++)
            {
                float d = Vector2.Dot(points[i], axis);
                min = Mathf.Min(min, d);
                max = Mathf.Max(max, d);
            }
        }

        // Index of the centreline sample nearest `point`; -1 for an empty list.
        public static int NearestIndex(Vector2 point, IReadOnlyList<Vector2> centres)
        {
            int best = -1;
            float bestSq = float.MaxValue;
            if (centres == null) return best;
            for (int i = 0; i < centres.Count; i++)
            {
                float sq = (point - centres[i]).sqrMagnitude;
                if (sq < bestSq) { bestSq = sq; best = i; }
            }
            return best;
        }
    }
}
