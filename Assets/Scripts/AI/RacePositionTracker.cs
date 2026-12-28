using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

// Keeps the live running order of the whole field and exposes each entrant's position. Progress =
// lapsCompleted * trackLength + distanceAlongTrack, so it stays correct across the start/finish line.
//
// Enumerates every car tagged "Vehicle" by transform (not via RaceField/SplineDriver), so it works the SAME on
// the host and on clients: a client's AI are NetworkTransform puppets with their brains disabled (so they're not
// in RaceField), but their transforms still move — distance is sampled from the car's world position. Other human
// players are counted too. The safety car is excluded. Renders a small "P x / N" readout for the local player.
public class RacePositionTracker : MonoBehaviour
{
    public static RacePositionTracker Instance { get; private set; }

    [Tooltip("Track the field runs on. Auto-found if empty.")]
    public TrackBuilder track;
    public string playerName = "You";
    [Tooltip("Draw the player's position on-screen.")]
    public bool showHud = true;
    [Tooltip("Authored position readout (auto-wired in editor). 'P x / N' is written here each frame; its panel is hidden until the local player is known.")]
    public Text positionText;
    [Tooltip("How often (s) to rescan the scene for cars joining/leaving. Progress updates every frame regardless.")]
    public float membershipRefresh = 0.5f;

    public class Entry
    {
        public Transform tf;
        public SplineDriver spline;   // present on host AI (precise distance); null/disabled on client puppets
        public bool isPlayer;         // the LOCAL player's car
        public string name;
        public int carNumber;
        public int lap;
        public float prevDist;
        public bool hasPrev;
        public bool seeded;           // its starting lap has been set from where it was first seen
        public float prevProgress;
        public float progress;
        // Where the car is along the centerline measured from segment[0] — the scale every SplineDriver
        // (DistanceOnTrack) works in. `progress` is measured from the start/finish line instead, which is
        // startFinishDistance further on; anything compared against an AI brain's distance must use this.
        public float trackDistance;
        public float speedMps;
        public float gapToLeaderSec;
        public int position;          // 1 = leader
    }

    readonly List<Entry> _entries = new();
    static readonly System.Comparison<Entry> _byProgress = (a, b) => b.progress.CompareTo(a.progress);
    static readonly System.Comparison<Entry> _byRestartOrder = (a, b) =>
    {
        int c = CautionLineup.DisplayKey(a.tf).CompareTo(CautionLineup.DisplayKey(b.tf));
        return c != 0 ? c : b.progress.CompareTo(a.progress);
    };
    readonly Dictionary<Transform, Entry> _byTf = new();
    Entry _playerEntry;
    float _len;
    float _refreshTimer;

    public IReadOnlyList<Entry> Order => _entries;
    public int FieldSize => _entries.Count;
    // Main centerline length (m). Lets callers turn an entry's progress back into a fraction of a lap.
    public float TrackLength => _len;
    public int PlayerPosition => _playerEntry != null ? _playerEntry.position : 0;
    // The local player's lap count (goes up each time they cross the start/finish line); -1 with no player car.
    public int PlayerLap => _playerEntry != null ? _playerEntry.lap : -1;
    // The local player's car; null with no player car.
    public Transform PlayerTransform => _playerEntry != null ? _playerEntry.tf : null;
    public int PositionOf(SplineDriver d)
    {
        if (d == null) return 0;
        for (int i = 0; i < _entries.Count; i++) if (_entries[i].spline == d) return _entries[i].position;
        return 0;
    }

    // A car was picked up and put down somewhere else — a tow back to the pits, a car handed over, a driver
    // moved into another seat. It did not drive there, so the jump in its distance along the track is not
    // progress and must not be scored as one.
    //
    // Laps are counted by watching a car's distance wrap: a big drop is the start/finish line going past,
    // a big rise is a nudge back over it. A teleport is a bigger jump than either, so without this the tow
    // handed the driver a free lap (or took one off them) purely for being dragged home — and the lap clock
    // read that as a line crossing and started timing a lap the car was never on. Forgetting the previous
    // distance skips exactly one wrap test, which is the one that would have been wrong.
    public static void NoteTeleport(Transform tf) => Instance?.ForgetProgressHistory(tf);

    public void ForgetProgressHistory(Transform tf)
    {
        if (tf == null) return;
        if (_byTf.TryGetValue(tf, out var e)) e.hasPrev = false;
    }

    // Give a car a lap back (the free pass or a wave-around under a caution, CautionLineup): its lap count goes up by one
    // without it crossing the line, so its race distance - and everything scored off it, the running order once green,
    // laps down, the race finish - counts the lap. False if the car isn't in the field.
    public bool AwardLap(Transform tf)
    {
        if (tf == null || !_byTf.TryGetValue(tf, out var e)) return false;
        float len = e.spline != null && e.spline.enabled && e.spline.TrackLength > 0f ? e.spline.TrackLength : _len;
        e.lap++;
        e.progress += len;
        e.prevProgress += len;   // not a speed: the car did not drive the lap
        if (LapTimingManager.Instance != null) LapTimingManager.Instance.ShiftLapCount(tf, 1);
        return true;
    }

    // Take back laps a car gained by passing the safety car under a caution (CautionLineup): AwardLap the other way.
    public void TakeLaps(Transform tf, int laps)
    {
        if (laps <= 0 || tf == null || !_byTf.TryGetValue(tf, out var e)) return;
        float len = e.spline != null && e.spline.enabled && e.spline.TrackLength > 0f ? e.spline.TrackLength : _len;
        e.lap -= laps;
        e.progress -= laps * len;
        e.prevProgress -= laps * len;
        if (LapTimingManager.Instance != null) LapTimingManager.Instance.ShiftLapCount(tf, -laps);
    }

    // How far (m) into the race a car is (Entry.progress). False if it isn't in the field.
    public bool TryRaceDistance(Transform tf, out float distance)
    {
        distance = 0f;
        if (tf == null || !_byTf.TryGetValue(tf, out var e) || !e.seeded) return false;
        distance = e.progress;
        return true;
    }

    // Current lap (0-based, as counted across the line) for a car by its transform. 0 if unknown.
    public int LapOf(Transform tf)
    {
        if (tf == null) return 0;
        return _byTf.TryGetValue(tf, out var e) ? e.lap : 0;
    }

    // Move the local-player flag to another car (mid-race team switching). The flag is otherwise sticky —
    // RefreshIdentity never demotes a car once it's been the player — so an explicit hand-over is the only
    // way to transfer it. Position/lap history stays with each car; only "which car is the player" moves.
    public void SetLocalPlayer(Transform tf)
    {
        RefreshMembership();   // make sure the target car has an entry before flagging it
        _playerEntry = null;
        for (int i = 0; i < _entries.Count; i++)
        {
            var e = _entries[i];
            e.isPlayer = e.tf == tf;
            if (e.isPlayer) _playerEntry = e;
        }
    }

    void Awake() { Instance = this; ResolveRefs(); }
    void OnDestroy() { if (Instance == this) Instance = null; }

    void Start()
    {
        if (track == null) track = FindFirstObjectByType<TrackBuilder>();
        if (track != null)
        {
            var s = track.SampleCenterline();
            _len = s.Count > 0 ? s[s.Count - 1].distance : 0f;
        }
        RefreshMembership();
    }

    void Update()
    {
        if (track == null || _len <= 0f) return;

        _refreshTimer -= Time.deltaTime;
        if (_refreshTimer <= 0f) { RefreshMembership(); _refreshTimer = membershipRefresh; }

        for (int i = 0; i < _entries.Count; i++) UpdateProgress(_entries[i]);

        // Under a full-course caution the positions were frozen when the flag came out (CautionLineup): the order is the
        // restart order - cars that stopped dropped from it and back on the tail once going again, cars that pitted
        // wherever they came out - not wherever the cars happen to be on the road while it sorts itself out. A car on pit
        // road or stopped is shown where it would rejoin (CautionLineup.DisplayKey), not at the back of the field.
        if (CautionLineup.Active && RaceStart.IsCaution) _entries.Sort(_byRestartOrder);
        else _entries.Sort(_byProgress);
        for (int i = 0; i < _entries.Count; i++) _entries[i].position = i + 1;

        if (_entries.Count > 0)
        {
            var leader = _entries[0];
            float leadSpeed = Mathf.Max(leader.speedMps, 8f);
            for (int i = 0; i < _entries.Count; i++)
                _entries[i].gapToLeaderSec = Mathf.Max(0f, leader.progress - _entries[i].progress) / leadSpeed;
        }

        UpdateHud();
    }

    readonly List<GameObject> _taggedScratch = new List<GameObject>();

    void RefreshMembership()
    {
        // Into a reused list: the array overload allocated a fresh array on every refresh.
        var cars = _taggedScratch;
        GameObject.FindGameObjectsWithTag("Vehicle", cars);
        for (int i = 0; i < cars.Count; i++)
        {
            var go = cars[i];
            if (go == null) continue;
            if (go.GetComponent<SafetyCar>() != null) continue;          // not a competitor
            var tf = go.transform;
            if (_byTf.ContainsKey(tf)) { RefreshIdentity(_byTf[tf], go); continue; }

            var e = new Entry { tf = tf, spline = go.GetComponent<SplineDriver>() };
            RefreshIdentity(e, go);
            _byTf[tf] = e;
            _entries.Add(e);
        }

        // Also pull registered drivers (single-player AI may not be tagged "Vehicle" but are in RaceField).
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null) continue;
            var go = d.gameObject;
            if (go.GetComponent<SafetyCar>() != null) continue;
            var tf = go.transform;
            if (_byTf.ContainsKey(tf)) continue;
            var e = new Entry { tf = tf, spline = d };
            RefreshIdentity(e, go);
            _byTf[tf] = e;
            _entries.Add(e);
        }

        // Drop despawned cars (destroyed transforms compare == null).
        for (int i = _entries.Count - 1; i >= 0; i--)
        {
            if (_entries[i].tf == null)
            {
                if (_entries[i] == _playerEntry) _playerEntry = null;
                _entries.RemoveAt(i);
            }
        }
        // No player car found by the rule in RefreshIdentity (an enabled PlayerVehicleController with no AI brain): the
        // car may have been on Auto from the first time it was seen - with the lane controls it goes on Auto straight
        // from the pit box - so it carried a SplineInputDriver and was taken for an AI. PlayerVehicleController.Local
        // knows the player's car on Auto too (DriveModeController.AutoCar). Only while nobody is flagged, so a team
        // switch's hand-over (SetLocalPlayer) is never second-guessed.
        if (_playerEntry == null)
        {
            var local = PlayerVehicleController.Local;
            if (local != null && _byTf.TryGetValue(local.transform, out var le))
            {
                le.isPlayer = true;                 // sticky from here, as for a car found the usual way
                RefreshIdentity(le, local.gameObject);   // picks up the player's name
            }
        }

        // Prune dictionary keys whose transform died.
        var dead = new List<Transform>();
        foreach (var kv in _byTf) if (kv.Key == null) dead.Add(kv.Key);
        for (int i = 0; i < dead.Count; i++) _byTf.Remove(dead[i]);
    }

    // Name/number + local-player flag. The local player's car is the only enabled PlayerVehicleController with no
    // AI SplineInputDriver (remote players are disabled; AI carry a SplineInputDriver).
    void RefreshIdentity(Entry e, GameObject go)
    {
        var pvc = go.GetComponent<PlayerVehicleController>();
        bool isLocal = pvc != null && pvc.enabled && go.GetComponent<SplineInputDriver>() == null;
        // Sticky: once a car has been identified as the local player it stays the player. Drive-off /
        // Crew Chief mode hands the car to an AI brain (SplineInputDriver added, PVC driven externally),
        // which would otherwise demote it and lose the player's position/results identity.
        if (e.isPlayer) isLocal = true;
        e.isPlayer = isLocal;
        if (isLocal) _playerEntry = e;

        var player = go.GetComponent<NetworkedCarBindings>();
        if (player != null)
        {
            e.name = isLocal ? playerName : (string.IsNullOrEmpty(player.DisplayLabel) ? "Player" : player.DisplayLabel);
            e.carNumber = player.Number;
            return;
        }

        var label = go.GetComponent<DriverLabel>();
        if (label != null)
        {
            e.name = !string.IsNullOrEmpty(label.driverName) ? label.driverName : go.name;
            e.carNumber = label.carNumber;
            return;
        }

        e.name = isLocal ? playerName : go.name;
    }

    void UpdateProgress(Entry e)
    {
        if (e.tf == null) return;

        // Every car is measured along the MAIN centerline, including on pit road: the pit lane runs beside
        // the main straight, so projecting a pit-lane car onto it gives where it is in the lap, and a car
        // crossing the line in the pit lane is counted at the line, as real timing does. Pit-lane distance
        // is a different scale — swapping to it when a car strayed off the racing surface into the pit band
        // (running wide at the pit mouth) read the jump from ~a full lap to ~0 as a line crossing, and the
        // race finished on the exit of the last corner.
        float len, dist;
        if (e.spline != null && e.spline.enabled && e.spline.TrackLength > 0f)
        {
            len = e.spline.TrackLength;
            dist = PitRoad.IsDrivingDown(e.spline) ? track.NearestCenterlineDistance(e.tf.position) : e.spline.DistanceOnTrack;
        }
        else
        {
            len = _len;
            dist = track.NearestCenterlineDistance(e.tf.position);
        }

        // Distances are measured from the start of segment[0], but the lap rolls at the painted
        // start/finish line — which sits partway down the main straight on most tracks. Rebase so the
        // wrap (and therefore the lap count, lap timing and the race finish) happens at the line.
        e.trackDistance = dist;
        if (len > 0f)
        {
            float sf = (track != null && track.track != null) ? track.track.startFinishDistance : 0f;
            if (sf != 0f) dist = Mathf.Repeat(dist - sf, len);
        }

        // First sight of the car: one sat short of the line has not started the lap yet (RaceLaps.FirstLap).
        if (!e.seeded)
        {
            e.lap = Draftmaster.Sim.RaceLaps.FirstLap(dist, len);
            e.seeded = true;
        }

        bool hadPrev = e.hasPrev;
        if (hadPrev)
        {
            if (e.prevDist - dist > len * 0.5f) e.lap++;          // forward wrap across the line
            else if (dist - e.prevDist > len * 0.5f) e.lap--;     // small backward nudge across the line
        }
        e.prevDist = dist;
        e.hasPrev = true;
        e.progress = e.lap * len + dist;

        float dt = Time.deltaTime;
        // Nothing to measure a speed against: a car that has only just joined the field, or one that was
        // moved rather than driven (NoteTeleport). Dividing the whole jump by one frame is a speed it
        // never did, and it is read as a real one — the lap clock pulls the line crossing back by it.
        if (!hadPrev) e.prevProgress = e.progress;
        if (dt > 0f) e.speedMps = Mathf.Clamp((e.progress - e.prevProgress) / dt, 0f, 200f);
        e.prevProgress = e.progress;
    }

    // Writes the player's running position into the authored readout and hides the panel until it's known.
    void UpdateHud()
    {
        if (positionText == null) return;
        bool show = showHud && _playerEntry != null && _entries.Count > 0;

        // Toggle the backing Panel (the text's parent) so the backdrop hides with the label.
        var panel = positionText.transform.parent;
        var panelGo = (panel != null && panel != transform) ? panel.gameObject : positionText.gameObject;
        if (panelGo.activeSelf != show) panelGo.SetActive(show);

        if (show) positionText.text = $"P{_playerEntry.position} / {_entries.Count}";
    }

    // Locate the authored readout. Runtime fallback + editor baking.
    void ResolveRefs()
    {
        if (positionText == null)
        {
            var t = transform.Find("Panel/PositionText");
            if (t != null) positionText = t.GetComponent<Text>();
        }
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        if (!Application.isPlaying) ResolveRefs();
    }
#endif
}
