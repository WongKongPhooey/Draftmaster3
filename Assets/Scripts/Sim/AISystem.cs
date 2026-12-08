namespace Draftmaster.Sim
{
    // The systems that drive an AI car, the one that gives way to all the others first. Who has the car in which race
    // phase is in Docs/AI-Cleanup.md.
    public enum AISystem
    {
        Racing,      // AIRacingBehaviour, under green: the car ahead, a stopped car, a yellow
        Formation,   // FormationController, behind the safety car: the pace lap and a caution
        Pit,         // PitStopController, on pit road: the car ahead, the box, the way out
        Practice,    // PracticeAIStint, on pit road in practice and qualifying
        SafetyCar,   // SafetyCar: on no other car
    }

    // Which system says how far off its line an AI car is (SplineDriver's tactical offset). One number, unlike the speed
    // limits: a car cannot be put somewhere else without driving there, so the offset itself always carries on, and
    // what changes hands is who may move it.
    public sealed class AIOffsetOwner
    {
        // Whoever has it; null when nobody does.
        public AISystem? System { get; private set; }

        // `by` moves the car. It takes the car from a system that gives way to it, and is not heard (false) by one that
        // does not.
        public bool Set(AISystem by)
        {
            if (by < System) return false;   // never, with nobody having it
            System = by;
            return true;
        }

        // A handover: `to` has it now, whoever had it.
        public void HandTo(AISystem to) => System = to;

        // `which` lets go, if it is the one that has it.
        public void LetGo(AISystem which) { if (System == which) System = null; }

        // Nobody has it.
        public void Clear() => System = null;
    }
}
