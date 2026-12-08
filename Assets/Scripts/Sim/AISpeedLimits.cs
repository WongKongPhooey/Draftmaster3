namespace Draftmaster.Sim
{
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
        const int Count = (int)AISystem.SafetyCar + 1;
        readonly float[] _mph = new float[Count];
        int _set;   // a bit for each limit that is set

        int Bit(AISystem which) => 1 << (int)which;

        public bool IsSet(AISystem which) => (_set & Bit(which)) != 0;

        // One system's own limit; float.MaxValue when it has not set one.
        public float Of(AISystem which) => IsSet(which) ? _mph[(int)which] : float.MaxValue;

        public void Set(AISystem which, float mph)
        {
            _mph[(int)which] = mph;
            _set |= Bit(which);
        }

        // Let go of the car. Letting go of the limit in force leaves the car with it, carried.
        public void Clear(AISystem which, ref float carried)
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
