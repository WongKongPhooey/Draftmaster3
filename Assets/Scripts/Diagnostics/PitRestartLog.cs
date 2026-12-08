using System.Collections.Generic;
using UnityEngine;

// What a race log needs to answer "who hit whom on pit road" and "who took the restart bent". AIIncidentRecorder
// skips cars on pit road, and nothing else says what a car's bodywork was like when the green flew.
//
//   [PitHit]     a car-to-car contact on pit road: both cars, where, how hard.
//   [Restart]    at the green after a caution, one line per car still bent: its damage, and whether it stopped under
//                that caution. Then one line counting them.
//   [RestartHit] a hard contact or wall hit in the first seconds after that green: the car's damage AT the green, so a
//                wreck can be put down to a car that came to it bent, or not.
//
// The repair itself is logged by PitStopController ([PitStop]). Development builds and the editor only.
public class PitRestartLog : MonoBehaviour
{
    const float RestartWindow = 25f;      // s after the green that a hit counts as the restart's
    const float HitGap = 2f;              // s between lines for one car: a shunt is one event
    const float PitMinClosing = 0.5f;     // m/s; below it the cars are leaning, not hitting
    const float RestartMinSeverity = 0.1f;
    const float BentDamage = 0.02f;       // as PitStopController.cautionRepairDamage: what a car is meant to come in for

    class Car
    {
        public SplineDriver spline;
        public VehicleCollision collision;
        public VehicleDamage body;
        public float nextPitLine, nextRestartLine;
        public float damageAtGreen, dentAtGreen;
        public bool stopped;              // under the caution just gone
        public System.Action<VehicleCollision.ContactEvent> onContact;
    }

    static PitRestartLog _instance;
    readonly Dictionary<Transform, Car> _cars = new();
    readonly List<Transform> _gone = new();
    float _nextScan, _restartAt = -999f;
    bool _underCaution;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Install()
    {
        if (_instance != null || (!Application.isEditor && !Debug.isDebugBuild)) return;
        var go = new GameObject("PitRestartLog");
        DontDestroyOnLoad(go);
        _instance = go.AddComponent<PitRestartLog>();
    }

    // PitStopController, as a stop ends: the car has had its repair for this caution.
    public static void Stopped(Transform car)
    {
        if (_instance != null && car != null && RaceStart.IsCaution && _instance._cars.TryGetValue(car, out var c)) c.stopped = true;
    }

    void FixedUpdate()
    {
        if (Time.time >= _nextScan) { _nextScan = Time.time + 2f; Scan(); }

        bool caution = RaceStart.IsCaution;
        if (caution == _underCaution) return;
        _underCaution = caution;
        if (caution) { foreach (var c in _cars.Values) c.stopped = false; }
        else if (RaceStart.IsGreen) LogRestart();
    }

    void LogRestart()
    {
        _restartAt = Time.time;
        int bent = 0, unstopped = 0;
        foreach (var kv in _cars)
        {
            var c = kv.Value;
            if (kv.Key == null || c.body == null) continue;
            c.damageAtGreen = c.body.DamageLevel;
            c.dentAtGreen = c.body.DentAmount;
            if (c.damageAtGreen < BentDamage && c.body.WheelsOff == 0) continue;
            if (!kv.Key.gameObject.activeInHierarchy) continue;
            bent++;
            if (!c.stopped) unstopped++;
            Debug.Log($"[Restart] {kv.Key.name} bent at the green: damage {c.damageAtGreen:0.00}, dents {c.dentAtGreen:0.00}, " +
                      $"wheels off {c.body.WheelsOff}, {(c.stopped ? "STOPPED under the caution" : "did not stop")}{Place(c)}");
        }
        Debug.Log($"[Restart] green: {bent} of {_cars.Count} cars bent, {unstopped} of them did not stop under the caution");
    }

    static string Place(Car c)
    {
        if (c.spline == null) return "";
        return PitRoad.IsDrivingDown(c.spline) ? $", on pit road at {c.spline.CentreDistanceOnPit:0} m" : $", at {c.spline.DistanceOnTrack:0} m";
    }

    void Hit(Transform tf, Car c, VehicleCollision.ContactEvent e)
    {
        if (tf == null || c.spline == null || !RaceStart.IsRunning) return;
        float now = Time.time;

        if (e.otherIsCar && PitRoad.IsDrivingDown(c.spline) && e.closingSpeed >= PitMinClosing && now >= c.nextPitLine)
        {
            c.nextPitLine = now + HitGap;
            var other = Nearest(tf, out float gap);
            Debug.Log($"[PitHit] {Describe(tf, c)} hit {(other != null ? Describe(other, _cars[other]) : "?")} " +
                      $"({gap:0.0} m apart): closing {e.closingSpeed:0.0} m/s, severity {e.severity:0.00}, " +
                      (RaceStart.IsCaution ? "caution" : "green"));
        }

        float since = now - _restartAt;
        if (since <= RestartWindow && RaceStart.IsGreen && !PitRoad.IsDrivingDown(c.spline)
            && e.severity >= RestartMinSeverity && now >= c.nextRestartLine)
        {
            c.nextRestartLine = now + HitGap;
            var other = e.otherIsCar ? Nearest(tf, out _) : null;
            string with = !e.otherIsCar ? "the wall"
                        : other != null ? $"{other.name} (damage at green {_cars[other].damageAtGreen:0.00})" : "a car";
            Debug.Log($"[RestartHit] +{since:0.0} s {tf.name} (damage at green {c.damageAtGreen:0.00}, " +
                      $"{(c.stopped ? "stopped" : "did not stop")}) hit {with}: severity {e.severity:0.00}{Place(c)}");
        }
    }

    string Describe(Transform tf, Car c)
    {
        var stop = tf.GetComponent<PitStopController>();
        return $"{tf.name} [pit d {c.spline.CentreDistanceOnPit:0.0}, lat {c.spline.CarLateral:0.0}, " +
               $"{OvalTrain.SpeedOf(c.spline) * 2.237f:0} mph, {(stop != null ? stop.StateName : "no stop")}" +
               $"{(PitRoad.IsDrivingDown(c.spline) ? "" : ", not on pit road")}]";
    }

    Transform Nearest(Transform to, out float gap)
    {
        Transform best = null;
        gap = float.MaxValue;
        foreach (var kv in _cars)
        {
            if (kv.Key == null || kv.Key == to || kv.Value.spline == null) continue;
            float d = Vector2.Distance(kv.Key.position, to.position);
            if (d < gap) { gap = d; best = kv.Key; }
        }
        return best;
    }

    // Cars come and go: the grid builds over several frames, and a scene reload replaces the lot.
    void Scan()
    {
        _gone.Clear();
        foreach (var kv in _cars) if (kv.Key == null) _gone.Add(kv.Key);
        foreach (var t in _gone) _cars.Remove(t);

        foreach (var col in FindObjectsByType<VehicleCollision>(FindObjectsSortMode.None))
        {
            var tf = col.transform;
            if (_cars.ContainsKey(tf)) continue;
            var car = new Car { collision = col, spline = col.GetComponent<SplineDriver>(), body = col.GetComponentInChildren<VehicleDamage>() };
            car.onContact = e => Hit(tf, car, e);
            col.Contacted += car.onContact;
            _cars[tf] = car;
        }
    }
}
