using System;
using System.Collections.Generic;

namespace Draftmaster.Sim
{
    // Whether what is happening on the track is a crash that wants a full-course caution, judged as it happens: how many
    // cars in one place have just been knocked about, and how badly. Waiting for a car to stop and sit there
    // (CautionRules.Declare) left a 28-car crash at Texas without a flag for 20 seconds, as every car in it kept
    // rolling, and the yellow came out once they had all sorted themselves out (Josh, 2026-12-07).
    //
    // Points, the worst of them for each car, over the last WindowSeconds:
    //   1  damaged (MildDamage or more)
    //   2  wrecking (sideways, past saving), or badly damaged (HeavyDamage)
    //   3  spun right round
    // CautionPoints among cars within NearM of each other is a crash: three cars dented, two cars tangling with one of
    // them sideways, or one car facing the wrong way. Ordinary racing contact leaves no damage to speak of.
    public class CrashTally
    {
        public const float WindowSeconds = 6f;
        public const float NearM = 400f;
        public const float MildDamage = 0.04f;
        public const float HeavyDamage = 0.3f;
        public const int CautionPoints = 3;

        class Car
        {
            public float damage;       // VehicleDamage.DamageLevel when last looked at
            public float distance;     // where it last took a hit or was last seen wrecking (m round the lap)
            public float wreckedAt = float.NegativeInfinity, spunAt = float.NegativeInfinity;
            public readonly Queue<(float at, float gain)> hits = new Queue<(float, float)>();
        }

        readonly Dictionary<int, Car> _cars = new Dictionary<int, Car>();
        readonly List<(float distance, int points)> _scratch = new List<(float, int)>();

        public void Clear() => _cars.Clear();

        // One look at one car. The damage it already has when first seen counts for nothing.
        public void Look(int id, float damage, bool wrecking, bool spun, float distance, float now)
        {
            if (!_cars.TryGetValue(id, out var car)) _cars[id] = car = new Car { damage = damage };
            float gain = damage - car.damage;
            car.damage = damage;
            if (gain > 0f) car.hits.Enqueue((now, gain));
            if (wrecking) car.wreckedAt = now;
            if (spun) car.spunAt = now;
            if (gain > 0f || wrecking || spun) car.distance = distance;
            while (car.hits.Count > 0 && now - car.hits.Peek().at > WindowSeconds) car.hits.Dequeue();
        }

        // A car that is out of it (pit road, retired): what happens to it there is no crash.
        public void Forget(int id) => _cars.Remove(id);

        // There is a crash on a lap of `lap` metres. `cars`: how many are in it.
        public bool IsCrash(float now, float lap, out int cars)
        {
            _scratch.Clear();
            foreach (var car in _cars.Values)
            {
                int points = Points(car, now);
                if (points > 0) _scratch.Add((car.distance, points));
            }
            cars = 0;
            bool crash = false;
            for (int i = 0; i < _scratch.Count; i++)
            {
                int total = 0, near = 0;
                for (int j = 0; j < _scratch.Count; j++)
                {
                    float apart = Math.Abs(_scratch[i].distance - _scratch[j].distance);
                    if (lap > 0f) apart = Math.Min(apart, lap - apart);
                    if (apart > NearM) continue;
                    total += _scratch[j].points;
                    near++;
                }
                if (total < CautionPoints) continue;
                crash = true;
                cars = Math.Max(cars, near);
            }
            return crash;
        }

        // What a car is in it for, for the log; null for nothing.
        public string Why(int id, float now)
        {
            if (!_cars.TryGetValue(id, out var car) || Points(car, now) == 0) return null;
            string what = now - car.spunAt <= WindowSeconds ? "spun, " : now - car.wreckedAt <= WindowSeconds ? "sideways, " : "";
            return $"{what}damage +{Gained(car, now):0.00}";
        }

        static float Gained(Car car, float now)
        {
            float gained = 0f;
            foreach (var hit in car.hits)
                if (now - hit.at <= WindowSeconds) gained += hit.gain;
            return gained;
        }

        static int Points(Car car, float now)
        {
            if (now - car.spunAt <= WindowSeconds) return 3;
            float gained = Gained(car, now);
            if (gained >= HeavyDamage || now - car.wreckedAt <= WindowSeconds) return 2;
            return gained >= MildDamage ? 1 : 0;
        }
    }
}
