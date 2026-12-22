#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;

// The runtime half of Draftmaster > AI > Race Soak (RaceSoakRunner, Assets/Editor): rides along an AI-only race
// (AIOnlyRaceWatch) and counts what went wrong, then writes one line per race to Temp/RaceSoak/results.jsonl and
// stops play mode so the runner can start the next race.
//
// What it counts:
//   * wrecked cars - a car CautionWatch reads as wrecking or spun (IsWrecking / IsSpun), once per car per 10 s;
//   * incidents   - wrecked cars within 5 s of each other are one incident (a multi-car crash is one wreck);
//   * cautions    - the race going to RaceStart.Phase.Caution;
//   * hard hits   - barrier hits at 10 m/s+ and car-to-car hits at 8 m/s+ while the race is running;
//   * pit-near     - incidents that began within 150 m of a car pitting (PitStopController.IsPitting);
//   * at the flag - retired cars (AIRetirement), cars with damage 0.25+ and 0.5+ (VehicleDamage.DamageLevel).
// Each incident also records the phase it began in, seconds since the last green (restarts) and the leader's lap.
//
// Editor-only: compiles out of a build. Off unless the runner set FlagKey for this play session.
public class RaceSoakProbe : MonoBehaviour
{
    public const string FlagKey = "debug.racesoak";
    public const string LabelKey = "debug.racesoak.label";
    const float CarRearmSeconds = 10f, IncidentGapSeconds = 5f, TimeoutRealSeconds = 50f * 60f;
    const float BarrierHardMps = 10f, CarHardMps = 8f;

    public static bool Active { get; private set; }
    static string s_label;

    class Incident
    {
        public float time, sinceGreen, distance, leaderLap;
        public string phase;
        public int cars;
        public string nearPit;   // a pitting car within PitNearMetres of the first wrecked car: "#num dist speed", or null
    }

    const float PitNearMetres = 150f;
    readonly Dictionary<Transform, PitStopController> _pits = new();
    int _pitNearIncidents;

    readonly Dictionary<Transform, float> _lastWrecked = new();
    readonly List<Incident> _incidents = new();
    Incident _open;
    float _lastNewWreck = -999f;
    int _wreckedCars, _cautions, _barrierHits, _carHits;
    float _realStart, _greenRealTime = -1f;
    bool _done;
    float _nextNudge;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { Active = false; s_label = null; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (PlayerPrefs.GetInt(FlagKey, 0) != 1) return;
        s_label = PlayerPrefs.GetString(LabelKey, "");
        PlayerPrefs.DeleteKey(FlagKey);
        PlayerPrefs.Save();
        Active = true;
        var go = new GameObject("RaceSoakProbe");
        DontDestroyOnLoad(go);
        go.AddComponent<RaceSoakProbe>();
    }

    void OnEnable()
    {
        _realStart = Time.realtimeSinceStartup;
        RaceStart.PhaseChanged += OnPhase;
        VehicleCollision.AnyBarrierHit += OnBarrier;
        VehicleCollision.AnyCarHit += OnCar;
    }

    void OnDisable()
    {
        RaceStart.PhaseChanged -= OnPhase;
        VehicleCollision.AnyBarrierHit -= OnBarrier;
        VehicleCollision.AnyCarHit -= OnCar;
    }

    void OnPhase(RaceStart.Phase phase)
    {
        if (phase == RaceStart.Phase.Caution) _cautions++;
        if (phase == RaceStart.Phase.Green) _greenRealTime = Time.time;
    }

    void OnBarrier(Transform car, float mps) { if (RaceStart.IsRunning && mps >= BarrierHardMps) _barrierHits++; }
    void OnCar(Transform car, Transform other, float mps) { if (RaceStart.IsRunning && mps >= CarHardMps) _carHits++; }

    void Update()
    {
        if (_done) return;
        Nudge();
        AutoCallsItsOwnStops();

        var cw = CautionWatch.Instance;
        var rt = RacePositionTracker.Instance;
        if (cw != null && rt != null && RaceStart.IsRunning)
        {
            float now = Time.time;
            var order = rt.Order;
            for (int i = 0; i < order.Count; i++)
            {
                var e = order[i];
                if (e == null || e.tf == null) continue;
                if (!(cw.IsWrecking(e.tf) || cw.IsSpun(e.tf))) continue;
                // A car turning into or out of its pit box reads as spun: not a wreck (WG, 2026-12-21).
                if (!_pits.TryGetValue(e.tf, out var myPit)) { myPit = e.tf.GetComponent<PitStopController>(); _pits[e.tf] = myPit; }
                if (myPit != null && myPit.IsPitting) continue;
                if (_lastWrecked.TryGetValue(e.tf, out float last) && now - last < CarRearmSeconds)
                {
                    _lastWrecked[e.tf] = now;   // still in it: keep it armed off
                    continue;
                }
                _lastWrecked[e.tf] = now;
                _wreckedCars++;
                if (_open == null || now - _lastNewWreck > IncidentGapSeconds)
                {
                    _open = new Incident
                    {
                        time = now,
                        sinceGreen = _greenRealTime >= 0f ? now - _greenRealTime : -1f,
                        distance = e.trackDistance,
                        leaderLap = order.Count > 0 && order[0] != null ? order[0].lap : 0,
                        phase = RaceStart.Current.ToString(),
                        nearPit = PittingCarNear(order, e, rt.TrackLength),
                    };
                    if (_open.nearPit != null) _pitNearIncidents++;
                    _incidents.Add(_open);
                }
                _open.cars++;
                _lastNewWreck = now;
            }
        }

        if (RaceDirector.InResults) Finish("flag");
        else if (Time.realtimeSinceStartup - _realStart > TimeoutRealSeconds) Finish("timeout");
    }

    // Josh, 2026-12-21: at Texas, cars slowing on the apron to pit spooked the cars behind into wrecks. The nearest
    // car on its way in, being serviced or leaving within PitNearMetres along the lap of the first car to wreck.
    string PittingCarNear(IReadOnlyList<RacePositionTracker.Entry> order, RacePositionTracker.Entry wrecked, float lapLength)
    {
        string best = null;
        float bestGap = float.MaxValue;
        for (int i = 0; i < order.Count; i++)
        {
            var o = order[i];
            if (o == null || o.tf == null || o == wrecked) continue;
            if (!_pits.TryGetValue(o.tf, out var pit)) { pit = o.tf.GetComponent<PitStopController>(); _pits[o.tf] = pit; }
            if (pit == null || !pit.IsPitting) continue;
            float d = o.trackDistance - wrecked.trackDistance;   // + = the pitting car is up the road
            if (lapLength > 0f)
            {
                if (d > lapLength * 0.5f) d -= lapLength;
                if (d < -lapLength * 0.5f) d += lapLength;
            }
            if (Mathf.Abs(d) > PitNearMetres || Mathf.Abs(d) >= bestGap) continue;
            bestGap = Mathf.Abs(d);
            best = $"#{o.carNumber} {d:+0;-0}m {o.speedMps * 2.237f:0}mph";
        }
        return best;
    }

    // The AI-only race can still stall waiting on the setup sheet or the Auto hand-over: push it along.
    void Nudge()
    {
        if (RaceStart.IsRunning || Time.realtimeSinceStartup < _nextNudge) return;
        _nextNudge = Time.realtimeSinceStartup + 5f;
        if (Time.realtimeSinceStartup - _realStart < 20f) return;
        if (CarSetupPanelUI.IsOpen)
        {
            var panel = FindFirstObjectByType<CarSetupPanelUI>();
            var confirm = typeof(CarSetupPanelUI).GetMethod("Confirm",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            if (panel != null && confirm != null) confirm.Invoke(panel, null);
        }
        var drive = DriveModeController.Current;
        if (drive != null && drive.IsDriving) drive.SetDriving(false);
    }

    // The player's stops are theirs to call, so on Auto the car comes in unasked only once the tank is dry - by then
    // coasting. Nobody is here to press PIT, and it stopped on the Inside lane just after a restart with the field
    // stacking up behind it: two of six cautions in two Texas soak races, 2026-12-22. So it stops as a field car does.
    static void AutoCallsItsOwnStops()
    {
        var drive = DriveModeController.Current;
        if (drive == null || drive.playerCar == null) return;
        var pit = drive.playerCar.GetComponent<PitStopController>();
        if (pit != null) pit.driverCallsStops = drive.IsDriving;
    }

    void Finish(string how)
    {
        _done = true;
        int retired = AIRetirement.RetiredCars != null ? AIRetirement.RetiredCars.Count : 0;
        int dmg25 = 0, dmg50 = 0, cars = 0;
        foreach (var d in FindObjectsByType<VehicleDamage>(FindObjectsSortMode.None))
        {
            cars++;
            if (d.DamageLevel >= 0.25f) dmg25++;
            if (d.DamageLevel >= 0.5f) dmg50++;
        }
        var director = RaceDirector.Instance;
        int laps = director != null ? director.raceLaps : 0;
        float leaderLaps = 0f;
        if (director != null) director.TryLeaderLaps(out leaderLaps);

        var sb = new StringBuilder();
        sb.Append('{');
        sb.Append($"\"label\":\"{s_label}\",\"track\":\"{TrackSelection.CurrentId}\",\"end\":\"{how}\",");
        sb.Append($"\"laps\":{laps},\"leaderLaps\":{leaderLaps:0.0},\"cars\":{cars},");
        sb.Append($"\"simSeconds\":{Time.time:0},\"realSeconds\":{Time.realtimeSinceStartup - _realStart:0},");
        sb.Append($"\"incidents\":{_incidents.Count},\"wreckedCars\":{_wreckedCars},\"cautions\":{_cautions},\"pitNear\":{_pitNearIncidents},");
        sb.Append($"\"barrierHits\":{_barrierHits},\"carHits\":{_carHits},\"retired\":{retired},\"damaged25\":{dmg25},\"damaged50\":{dmg50},");
        sb.Append("\"list\":[");
        for (int i = 0; i < _incidents.Count; i++)
        {
            var n = _incidents[i];
            if (i > 0) sb.Append(',');
            sb.Append($"{{\"t\":{n.time:0},\"lap\":{n.leaderLap},\"d\":{n.distance:0},\"cars\":{n.cars},\"phase\":\"{n.phase}\",\"sinceGreen\":{n.sinceGreen:0},\"nearPit\":\"{n.nearPit}\"}}");
        }
        sb.Append("]}");

        string dir = Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "Temp", "RaceSoak");
        Directory.CreateDirectory(dir);
        File.AppendAllText(Path.Combine(dir, "results.jsonl"), sb + "\n");
        Debug.Log($"[RaceSoak] {s_label} {TrackSelection.CurrentId} ({how}): {_incidents.Count} incidents, {_wreckedCars} wrecked cars, " +
                  $"{_cautions} cautions, {_pitNearIncidents} near a pitting car, {retired} retired, {dmg50} cars 50%+ damaged, {Time.realtimeSinceStartup - _realStart:0} s real");

        UnityEditor.EditorApplication.delayCall += () => UnityEditor.EditorApplication.isPlaying = false;
    }
}
#endif
