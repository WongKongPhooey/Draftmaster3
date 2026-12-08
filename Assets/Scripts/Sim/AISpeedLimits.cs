namespace Draftmaster.Sim
{
    // The systems that limit an AI car's speed, the one that gives way to all the others first.
    public enum AISpeedLimit
    {
        Racing,      // AIRacingBehaviour, under green: the car ahead, a stopped car, a yellow
        Formation,   // FormationController, behind the safety car: the pace lap and a caution
        Pit,         // PitStopController, on pit road: the car ahead, the box, the way out
        Practice,    // PracticeAIStint, on pit road in practice and qualifying
        SafetyCar,   // SafetyCar: its own pace. On no other car
    }

    // An AI car's speed limits (mph), one for each system that sets one: who wins in which phase, and why, is in
    // Docs/AI-Cleanup.md. Each system sets its own while it has the car and clears it when it lets the car go.
    //
    // The one in force is that of the system that outranks the rest, NOT the lowest: a car on pit road keeps to the pit
    // brain's limit, whatever the pace lap last asked of it.
    //
    // With none set, the car carries on at the last one in force - so there is no gap between one system letting go of
    // it and the next taking it - until somebody sets one. That carried limit belongs to the caller.
    public sealed class AISpeedLimits
    {
        const int Count = (int)AISpeedLimit.SafetyCar + 1;
        readonly float[] _mph = new float[Count];
        int _set;   // a bit for each limit that is set

        int Bit(AISpeedLimit which) => 1 << (int)which;

        public bool IsSet(AISpeedLimit which) => (_set & Bit(which)) != 0;

        // One system's own limit; float.MaxValue when it has not set one.
        public float Of(AISpeedLimit which) => IsSet(which) ? _mph[(int)which] : float.MaxValue;

        public void Set(AISpeedLimit which, float mph)
        {
            _mph[(int)which] = mph;
            _set |= Bit(which);
        }

        // Let go of the car. Letting go of the limit in force leaves the car with it, carried.
        public void Clear(AISpeedLimit which, ref float carried)
        {
            if (!IsSet(which)) return;
            if (_set >> (int)which == 1) carried = _mph[(int)which];   // none above it is set: the one in force
            _set &= ~Bit(which);
        }

        public void ClearAll() => _set = 0;

        public float InForce(float carried)
        {
            if (_set == 0) return carried;
            for (int i = Count - 1; i >= 0; i--)
                if ((_set & (1 << i)) != 0) return _mph[i];
            return carried;
        }
    }
}
