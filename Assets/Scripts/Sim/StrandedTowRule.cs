namespace Draftmaster.Sim
{
    // When a stopped player car is offered the tow back to the pits, lifted out of StrandedTow so it can be
    // pinned in EditMode.
    //
    // A race keeps the damage gate: a race has a grid it holds the field on and caution queues that stop it,
    // and an undamaged car sat still in either is waiting, not stranded. Practice and qualifying have neither —
    // a car stopped on the circuit there is stuck, beached or pointing the wrong way, and the only thing the
    // tow costs is session time the driver is choosing to spend. The damage gate used to apply there as well,
    // and one moderate hit does not reach it (VehicleDamage accrues 0.18 for a full-severity impact), so a car
    // that spun into the wall and stopped was often left with no way back.
    public static class StrandedTowRule
    {
        // `stoppedFor` is how long (s) the car has been below the stopped speed, off the pit surface.
        // `undamagedWait` is longer than `damagedWait` so a spin the driver can drive out of does not flash the
        // prompt up.
        public static bool Offer(float stoppedFor, float damage, bool practiceLike, bool requireDamage,
                                 float damageAtLeast, float damagedWait, float undamagedWait)
        {
            if (stoppedFor < 0f) return false;
            bool wrecked = damage >= damageAtLeast;
            if (wrecked || !requireDamage) return stoppedFor >= damagedWait;
            return practiceLike && stoppedFor >= undamagedWait;
        }

        // Pit road is no place for a tow - a car stopped there is parked - unless its engine is dead (blown, or out of
        // fuel): it cannot get to its box from there either. In the box the crew see to it, so never then.
        public static bool MayTowFrom(bool onPitRoad, bool inOwnBox, bool engineDead, bool towCrewOnIt)
        {
            if (!onPitRoad) return true;
            return engineDead && !inOwnBox && !towCrewOnIt;
        }

        // A towed car is held in its box before the crew may touch it or the driver may take it back out —
        // the truck, the paperwork and the inspection. Without it a tow was a teleport to the box plus a few
        // seconds of panel-beating, which made the wall a shortcut whenever the lap was already lost.
        public const float DefaultImpoundSeconds = 90f;

        // Seconds of the hold still to run, `now - towedAt` after the tow landed. 0 once it is served (and
        // for a car that was never held: towedAt < 0).
        public static float ImpoundLeft(float towedAt, float now, float impoundSeconds)
        {
            if (towedAt < 0f || impoundSeconds <= 0f) return 0f;
            float left = impoundSeconds - (now - towedAt);
            return left > 0f ? left : 0f;
        }

        // Whether a towed car is still the tow crew's, so an ordinary pit stop may not start on it: all through the
        // hold, then until they have finished the repair - unless the driver has got back in and driven it out bent.
        // `onTheirList`: the crew have a job open on this car.
        public static bool CrewHaveCar(bool onTheirList, float impoundLeft, bool beingDriven) =>
            onTheirList && (impoundLeft > 0f || !beingDriven);
    }
}
