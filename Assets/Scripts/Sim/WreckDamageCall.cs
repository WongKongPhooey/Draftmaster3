namespace Draftmaster.Sim
{
    // When a wreck has hurt the player's car badly enough that the stop is booked for them (Josh, 2026-12-21: "if the
    // player receives more than 15% damage in a wreck, then Pit should automatically be set to In").
    //
    // A wreck is a run of damage with no quiet spell longer than QuietSeconds in it: the hits of one crash add up, a
    // scrape a lap later starts a new one. Damage going down (a repair) starts afresh from the repaired level. The call
    // is made once a wreck - Step answers true on the step its damage first passes Threshold.
    public struct WreckDamageCall
    {
        public const float Threshold = 0.15f;
        public const float QuietSeconds = 5f;

        float _base, _last, _lastHitAt;
        bool _started, _called;

        public float WreckDamage => _started ? _last - _base : 0f;

        public bool Step(float time, float damage)
        {
            if (!_started)
            {
                _started = true;
                _base = _last = damage;
                _lastHitAt = float.NegativeInfinity;
                return false;
            }
            if (damage < _last - 1e-4f)
            {
                // Repaired: a new baseline.
                _base = _last = damage;
                _called = false;
                return false;
            }
            if (damage > _last + 1e-4f)
            {
                // A new wreck when the last hit was long enough ago.
                if (time - _lastHitAt > QuietSeconds)
                {
                    _base = _last;
                    _called = false;
                }
                _last = damage;
                _lastHitAt = time;
            }
            if (_called || _last - _base <= Threshold) return false;
            _called = true;
            return true;
        }
    }
}
