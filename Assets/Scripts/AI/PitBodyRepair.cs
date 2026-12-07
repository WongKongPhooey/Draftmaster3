using System.Collections.Generic;
using Draftmaster.Sim;
using UnityEngine;

// The bodywork half of a pit stop, after the tyres are on: the wheel men go round the panels and the dents come out
// bit by bit while the car sits there, for as long as the damage takes (PitRepair). A car that leaves early leaves
// with whatever is still bent. Run by both kinds of stop: the AI's (PitStopController) and the player's
// (PlayerPitService).
public class PitBodyRepair
{
    // The bodywork is moved this often (s) rather than every step: under a caution half the field is being repaired.
    const float TickSeconds = 0.1f;

    float _left;   // seconds of work left, as of the last tick
    float _owed;   // seconds worked since

    Transform _car;
    VehicleDamage _body;
    float _startDamage;   // what the car came in with

    // The work on every car being worked on now.
    static readonly Dictionary<Transform, PitBodyRepair> _onCar = new();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void Forget() => _onCar.Clear();

    // Seconds of bodywork left on this car; 0 for one nobody is working on.
    public static float SecondsLeftOn(Transform car) => car != null && _onCar.TryGetValue(car, out var r) ? r.SecondsLeft : 0f;

    // The work under way on this car; null for one nobody is working on.
    public static PitBodyRepair On(Transform car) => car != null && _onCar.TryGetValue(car, out var r) ? r : null;

    // How many cars have more than `seconds` of bodywork to go, and the most any of them has.
    public static int CarsOver(float seconds, out float longest)
    {
        longest = 0f;
        int cars = 0;
        foreach (var pair in _onCar)
        {
            if (pair.Key == null || pair.Value.SecondsLeft <= seconds) continue;
            cars++;
            longest = Mathf.Max(longest, pair.Value.SecondsLeft);
        }
        return cars;
    }

    public bool Running { get; private set; }
    public float SecondsLeft => Running ? Mathf.Max(0f, _left - _owed) : 0f;
    // The damage still on the car, and how much of what it came in with has been put right (0-1).
    public float Damage => _body != null ? _body.DamageLevel : 0f;
    public float Repaired01 => PitRepair.Repaired01(_startDamage, Damage);

    // Work on the car for `dt`. True once there is nothing left to put right. Starts itself on the first call.
    public bool Step(VehicleDamage body, PitCrewBox crew, Transform car, float dt)
    {
        if (body == null) return true;
        if (!Running)
        {
            float seconds = PitRepair.Seconds(body.DamageLevel);
            if (seconds <= 0f)
            {
                if (body.DamageLevel > 0f || body.DentAmount > 0f) body.RepairFull();
                return true;
            }
            Running = true;
            _left = seconds;
            _owed = 0f;
            _car = car;
            _body = body;
            _startDamage = body.DamageLevel;
            if (crew != null) crew.BeginBodywork(car);
        }

        _owed += dt;
        if (_owed >= _left)
        {
            body.RepairFull();
            Stop();
            return true;
        }
        if (_owed >= TickSeconds)
        {
            body.Repair(PitRepair.Share(_owed, _left));
            _left -= _owed;
            _owed = 0f;
        }
        if (_car != null) _onCar[_car] = this;
        return false;
    }

    // The car has gone, or the stop is off. What has been straightened stays straightened.
    public void Stop()
    {
        Running = false;
        if (!ReferenceEquals(_car, null)) _onCar.Remove(_car);
        _car = null;
        _body = null;
    }
}
