using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

// NASCAR Thunder 2004-style driver relationships. Every driver pair carries a score from -100 (hated
// enemy) to +100 (trusted ally), persisted across races in PlayerPrefs. Car-to-car contact drops the
// pair's score (scaled by closing severity, reported by VehicleCollision); races without incident slowly
// heal it (RaceDirector calls RegenTowardNeutral on classification). When a score falls below
// PaybackThreshold, AIRacingBehaviour may deliberately wreck the rival on track.
//
// Identity is the car's DriverLabel name (the player car's label is set by TeamSwitchController /
// falls back to RacePositionTracker.playerName), so scores survive between sessions as long as the
// driver-name pool produces the same names.
//
// Only the career keeps them (GameSession.CareerActive). A single race - and Master Draft, and the lobby race - holds its
// grudges for that race alone: every pair starts at 0, contact in the race still builds them, and nothing reaches
// PlayerPrefs (Josh, 2026-11-21).
public static class DriverRelationships
{
    public const float Min = -100f;
    public const float Max = 100f;

    // Standing thresholds. Crossing these is what the HUD feed announces.
    public const float AllyThreshold = 40f;      // above: helps in the draft (future use), friendly feed lines
    public const float RivalThreshold = -30f;    // below: a declared rivalry
    public const float PaybackThreshold = -60f;  // below: the AI will consider wrecking them on purpose

    // Contact tuning: drop = base + severity-scaled, per genuine impact (severity is VehicleCollision's
    // 0..1 closing-speed severity). A pair can only log one contact per cooldown window, so a grinding
    // side-by-side scrape doesn't nuke the relationship in a single corner.
    const float ContactBaseDrop = 3f;
    const float ContactSeverityDrop = 14f;
    const float PairContactCooldown = 1.5f;

    const string PrefPrefix = "rel.";
    const string IndexKey = "rel.index";

    public enum Standing { Furious, Rival, Neutral, Ally }

    static readonly Dictionary<string, float> _values = new();       // pairKey -> score (cache over PlayerPrefs)
    static readonly Dictionary<string, float> _pairContactTime = new();
    static HashSet<string> _index;                                    // all persisted pair keys
    static readonly Dictionary<string, float> _raceOnly = new();     // pairKey -> score, outside the career; cleared each race

    static bool Persist => GameSession.CareerActive;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void HookSceneLoads()
    {
        SceneManager.sceneLoaded -= ClearRaceOnly;
        SceneManager.sceneLoaded += ClearRaceOnly;
    }

    static void ClearRaceOnly(Scene scene, LoadSceneMode mode)
    {
        if (mode == LoadSceneMode.Single) _raceOnly.Clear();
    }

    // (nameA, nameB, newValue, delta) — fired on every score change.
    public static event Action<string, string, float, float> Changed;
    // (striker, victim, severity) — fired once per logged contact, striker = car that drove into the other.
    public static event Action<string, string, float> ContactReported;
    // (attacker, target) — fired when an AI commits to a deliberate payback move.
    public static event Action<string, string> PaybackDeclared;

    public static Standing StandingOf(float value)
    {
        if (value <= PaybackThreshold) return Standing.Furious;
        if (value <= RivalThreshold) return Standing.Rival;
        if (value >= AllyThreshold) return Standing.Ally;
        return Standing.Neutral;
    }

    public static float Get(string a, string b)
    {
        string key = PairKey(a, b);
        if (key == null) return 0f;
        if (!Persist) return _raceOnly.TryGetValue(key, out float r) ? r : 0f;
        if (_values.TryGetValue(key, out float v)) return v;
        v = PlayerPrefs.GetFloat(PrefPrefix + key, 0f);
        _values[key] = v;
        return v;
    }

    public static void Modify(string a, string b, float delta)
    {
        string key = PairKey(a, b);
        if (key == null || Mathf.Approximately(delta, 0f)) return;
        float v = Get(a, b);
        float nv = Mathf.Clamp(v + delta, Min, Max);
        if (Mathf.Approximately(nv, v)) return;
        Store(key, nv);
        Changed?.Invoke(a, b, nv, nv - v);
        QuestManager.OnRelationshipChanged(a, b, nv);
    }

    // Contact entry point, called by VehicleCollision for genuine impacts (closing speed above the damage
    // threshold). frontHit = the contact point lies ahead of the reporter along its direction of travel,
    // i.e. the reporter drove INTO the other car; when false, blame is swapped to the other car. Both cars'
    // colliders report the same impact — the per-pair cooldown keeps only the first.
    public static void ReportContact(GameObject reporterCar, GameObject otherCar, float severity, bool frontHit)
    {
        if (!RaceStart.IsGreen) return;   // formation shuffling / pit-box nudges don't start feuds
        if (reporterCar == null || otherCar == null) return;
        if (reporterCar.GetComponent<SafetyCar>() != null || otherCar.GetComponent<SafetyCar>() != null) return;

        string a = NameOf(reporterCar);
        string b = NameOf(otherCar);
        string key = PairKey(a, b);
        if (key == null) return;

        float now = Time.time;
        if (_pairContactTime.TryGetValue(key, out float last) && now - last < PairContactCooldown) return;
        _pairContactTime[key] = now;

        if (!frontHit) (a, b) = (b, a);   // the other car came to us — they're the striker

        float drop = ContactBaseDrop + ContactSeverityDrop * Mathf.Clamp01(severity);
        Modify(a, b, -drop);
        ContactReported?.Invoke(a, b, severity);
        RivalryFeed.Ensure();

        bool playerStriker = IsPlayerName(a);
        bool playerVictim = IsPlayerName(b);
        if (playerStriker) PlayerStatsLedger.Increment("contacts.caused");
        if (playerVictim) PlayerStatsLedger.Increment("contacts.received");
        if (playerStriker || playerVictim)
            QuestManager.OnPlayerContact(playerStriker ? b : a, severity, playerStriker);
    }

    // AIRacingBehaviour announces a committed payback move here (for the feed, quests, and the ledger).
    public static void DeclarePayback(string attacker, string target)
    {
        Debug.Log($"[Payback] {attacker} -> {target} (relationship {Get(attacker, target):0})");
        PaybackDeclared?.Invoke(attacker, target);
        RivalryFeed.Ensure();
        if (IsPlayerName(target)) PlayerStatsLedger.Increment("paybacks.against");
    }

    // Time heals: pull every stored pair toward neutral by `amount`. Called once per race classification.
    public static void RegenTowardNeutral(float amount)
    {
        if (amount <= 0f || !Persist) return;   // outside the career nothing outlives the race to heal
        foreach (var key in LoadIndex())
        {
            float v = _values.TryGetValue(key, out float c) ? c : PlayerPrefs.GetFloat(PrefPrefix + key, 0f);
            float nv = Mathf.MoveTowards(v, 0f, amount);
            if (!Mathf.Approximately(nv, v)) Store(key, nv);
        }
        PlayerPrefs.Save();
    }

    // Every persisted pair, for standings UI / quest checks. Names are the stored lower-case halves.
    public static IEnumerable<(string a, string b, float value)> AllPairs()
    {
        if (!Persist)
        {
            foreach (var kv in _raceOnly)
            {
                int cut = kv.Key.IndexOf('|');
                if (cut > 0) yield return (kv.Key.Substring(0, cut), kv.Key.Substring(cut + 1), kv.Value);
            }
            yield break;
        }
        foreach (var key in LoadIndex())
        {
            int bar = key.IndexOf('|');
            if (bar <= 0) continue;
            float v = _values.TryGetValue(key, out float c) ? c : PlayerPrefs.GetFloat(PrefPrefix + key, 0f);
            yield return (key.Substring(0, bar), key.Substring(bar + 1), v);
        }
    }

    // One-off: every grudge back to neutral, once per device (Josh, 2026-11-21). A day of Daytona start wrecks had piled
    // contact blame into the table, and the grudges past PaybackThreshold had the field wrecking each other at the green.
    // Run a second time ("b") the same day: single races still wrote to the table then, and had filled it again.
    const string ResetOnceKey = "relationships.reset.20261121b";

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void ResetOnce()
    {
        if (PlayerPrefs.GetInt(ResetOnceKey, 0) == 1) return;
        int pairs = 0, deep = 0;
        foreach (var key in LoadIndex())
        {
            pairs++;
            if (PlayerPrefs.GetFloat(PrefPrefix + key, 0f) <= PaybackThreshold) deep++;
        }
        ResetAll();
        PlayerPrefs.SetInt(ResetOnceKey, 1);
        PlayerPrefs.Save();
        Debug.Log($"[Payback] relationships reset to neutral: {pairs} pairs cleared, {deep} were at payback level");
    }

    public static void ResetAll()
    {
        foreach (var key in LoadIndex()) PlayerPrefs.DeleteKey(PrefPrefix + key);
        PlayerPrefs.DeleteKey(IndexKey);
        PlayerPrefs.Save();
        _values.Clear();
        _raceOnly.Clear();
        _index = null;
    }

    // The display name a car competes under. AI carry a DriverLabel from spawn; the player car falls back
    // to the position tracker's player name so player relationships persist regardless of which car the
    // player currently drives (TeamSwitchController labels swapped cars explicitly).
    public static string NameOf(GameObject car)
    {
        if (car == null) return "";
        var label = car.GetComponent<DriverLabel>();
        if (label != null && !string.IsNullOrEmpty(label.driverName)) return label.driverName;
        if (car.GetComponent<PlayerVehicleController>() != null)
        {
            var rt = RacePositionTracker.Instance;
            return rt != null && !string.IsNullOrEmpty(rt.playerName) ? rt.playerName : "You";
        }
        return car.name;
    }

    // The single answer to "what is the player filed under?". Everything that reads or writes a player
    // relationship must go through this, or the same feud ends up split across two identities.
    //
    // The player's CAR label wins, because that is what NameOf reports when contact is logged on track —
    // TeamSwitchController stamps it with the roster driver whose car they're in (or their career name).
    // The position tracker is only the fallback, and it is not reliable on its own: it starts life holding
    // the "You" placeholder and is only renamed once the car has been labelled, so a paddock conversation
    // that read it early keyed a different person than the racing did.
    //
    // Worked out once per frame: drafting partners call Modify -> QuestManager -> IsPlayerName for every car on
    // every physics step, and a scene-wide find each time was a measurable slice of a 40-car race start on a
    // phone (simpleperf, 0.4.1). Several physics steps share a frame, so they share the answer too.
    public static string PlayerName
    {
        get
        {
            // Straight read outside Play Mode, where the frame never advances and a test renames the car.
            if (!Application.isPlaying) return ResolvePlayerName();
            int frame = Time.frameCount;
            if (_playerNameFrame == frame && _playerName != null) return _playerName;
            _playerNameFrame = frame;
            _playerName = ResolvePlayerName();
            return _playerName;
        }
    }
    static string _playerName;
    static int _playerNameFrame = -1;

    static string ResolvePlayerName()
    {
        var car = UnityEngine.Object.FindObjectOfType<PlayerVehicleController>();
        if (car != null)
        {
            var label = car.GetComponent<DriverLabel>();
            if (label != null && !string.IsNullOrEmpty(label.driverName)) return label.driverName;
        }
        var rt = RacePositionTracker.Instance;
        return rt != null && !string.IsNullOrEmpty(rt.playerName) ? rt.playerName : "You";
    }

    public static bool IsPlayerName(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        return string.Equals(name.Trim(), PlayerName.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    // ---- internals ----

    static void Store(string key, float value)
    {
        if (!Persist) { _raceOnly[key] = value; return; }
        _values[key] = value;
        PlayerPrefs.SetFloat(PrefPrefix + key, value);
        if (LoadIndex().Add(key))
            PlayerPrefs.SetString(IndexKey, string.Join("\n", _index));
        PlayerPrefs.Save();
    }

    static HashSet<string> LoadIndex()
    {
        if (_index == null)
        {
            _index = new HashSet<string>();
            var raw = PlayerPrefs.GetString(IndexKey, "");
            foreach (var k in raw.Split('\n'))
                if (!string.IsNullOrEmpty(k)) _index.Add(k);
        }
        return _index;
    }

    // Order-independent, case-insensitive pair key: "alowercase|blowercase". Null for degenerate pairs.
    static string PairKey(string a, string b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return null;
        string la = a.Trim().ToLowerInvariant();
        string lb = b.Trim().ToLowerInvariant();
        if (la.Length == 0 || lb.Length == 0 || la == lb) return null;
        return string.CompareOrdinal(la, lb) <= 0 ? la + "|" + lb : lb + "|" + la;
    }
}
