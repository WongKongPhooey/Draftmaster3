using Unity.Netcode;
using UnityEngine;

// Orchestrates the pre-race formation lap:
//   PreGrid   — AI parked in pit boxes, safety car parked at the pit exit (set up here in Awake/Start).
//   Formation — fired when the player, sat in their car (PitLaneStart.PlayerEnteredCar), first touches the
//               accelerator. The safety car laps at cruise pace; the AI field forms a weaving train behind it
//               (FormationController).
//   Green     — the safety car pits, the leader takes the field on to the line in close-up rows, and the green
//               waves as the leader reaches greenBeforeLineM short of it. AI race; the player is released.
//
// Also enforces the player's hold-station pace cap during the formation lap (toggle with
// enforceHoldStation — off = free-follow, where the player drives unrestricted).
//
// A full-course caution (FullCourseCaution, added here at Start) reuses the same safety car and the same restart:
// once the safety car pits again, the green waves as the leader reaches the line.
public class FormationDirector : MonoBehaviour
{
    public static FormationDirector Instance { get; private set; }

    [Header("Scene refs")]
    public TrackBuilder track;
    public PitLaneStart pitLaneStart;
    public PlayerVehicleController playerCar;

    [Header("Safety car")]
    public GameObject safetyCarPrefab;
    public VehicleInfo safetyCarVehicle;
    [Tooltip("Optional material for the safety car sprite. Left empty keeps the prefab material.")]
    public Material safetyCarLivery;
    public Color safetyCarTint = Color.white;
    public Color rooflightColor = new Color(1f, 0.55f, 0f, 1f);
    public Vector2 safetyCarScale = new Vector2(1f, 1f);
    public int safetyCarSortingOrder = 6;
    [Tooltip("Distance (m) along the main spline, past the pit-exit node, to start the safety car. Wants to be " +
             "at least FormationController.paceCarGap: at the old 4m the leader emerged from the pit lane already " +
             "inside its following cushion and had to brake immediately, which is the disturbance the train " +
             "behind then amplified. Pit-in is triggered by proximity to the authored entry node, so a larger " +
             "offset here does NOT push the safety car past its pit entry.")]
    public float safetyCarStartOffset = 28f;

    [Header("Pace")]
    [Tooltip("Formation cruise pace (mph). Shared with the AI FormationControllers via Instance.")]
    public float cruiseMph = 60f;
    [Tooltip("Pace (mph) the front row eases down to from the moment the safety car speeds up to peel off, until the " +
             "green — a real leader backs the field up into the restart zone. Everything behind runs faster than " +
             "this (FormationController.closeUpBonusMph) until it is stacked up in rows. Never above cruise.")]
    public float closeUpLeaderMph = 50f;
    public float CloseUpLeaderMph => Mathf.Min(cruiseMph, closeUpLeaderMph);
    [Tooltip("How far (m) before the pit entry or the line the safety car starts to peel away and the field starts " +
             "closing up (handed to SafetyCar.closeUpDistanceM). Longer stacks the rows up tighter — the back of a " +
             "strung-out train closes on the front at only FormationController.closeUpBonusMph — but brings more " +
             "side-by-side pairs into corners: 700-900 m grazed pairs in Watkins Glen's last corner " +
             "(FormationLapSimTests).")]
    public float closeUpDistanceM = 500f;

    [Header("Green flag")]
    [Tooltip("The green waves when the leader is this far (m) short of the start/finish line, after the safety car " +
             "has pitted. The leader holds formation pace until then, so the field has the run from the pit entry " +
             "to the line to close up into tight two-wide rows.")]
    public float greenBeforeLineM = 40f;
    [Tooltip("If the leader is further than this (m) from the line when the safety car pits — or has already crossed " +
             "it — the green waves at once rather than parading another long stretch. Also capped at 80% of a lap, " +
             "which is what a leader who has just crossed the line reads as. It was half a lap: at Martinsville the " +
             "safety car pits with the leader 62% of a lap from the line, and the green waved on the back straight.")]
    public float maxHoldAfterPitInM = 1000f;
    [Tooltip("Backstop (s): wave the green this long after the safety car pits whatever the leader is doing (a " +
             "human leader who has stopped on the track).")]
    public float maxHoldAfterPitInSeconds = 60f;

    [Header("Debug")]
    [Tooltip("If > 0, auto-start the formation lap this many seconds after load, without the on-foot enter step (for testing). 0 = off.")]
    public float debugAutoStartAfterSeconds = 0f;
    float _debugTimer;

    [Header("Player")]
    [Tooltip("ON: hold the player in station during the formation lap — free to drive any speed, but speed-capped so they can't overtake the car directly ahead, with an on-screen prompt to line up (same as multiplayer). OFF: no restriction at all.")]
    public bool enforceHoldStation = true;
    [Tooltip("ON: climbing into the car only readies the formation lap — the safety car and the field stay parked " +
             "until the player first presses the accelerator, so nobody drives off while they are still settling in. " +
             "OFF: the formation lap starts the moment the player gets in.")]
    public bool waitForThrottle = true;
    [Tooltip("Throttle (0..1) the player has to press to start the formation lap when waitForThrottle is on.")]
    [Range(0.01f, 1f)] public float throttleToStart = 0.1f;

    SafetyCar _safetyCar;
    const float StalledMps = 4f, StalledSeconds = 5f;
    float _stillFor;
    float _lastToLine;           // the leader's road to the line, a step ago
    float _heldSincePitIn = -1f; // seconds the field has run on since the safety car pitted; -1 = not pitted yet
    float _greenMsgTimer;
    bool _awaitingThrottle; // player is in the car; the formation lap starts on their first press of the accelerator

    // True while the leader has slowed in the close-up zone before the line. FormationControllers read this to
    // pack the field into tight two-wide rows for the final run to the green.
    // Stays true after the safety car has pitted, while the leader brings the field to the line.
    public bool FieldClosingUp => _safetyCar != null && (_safetyCar.ClosingUp || (_safetyCar.Pitted && RaceStart.UnderSafetyCar));
    // The one safety car, for a caution to send back out (null if none was spawned).
    public SafetyCar SafetyCarInstance => _safetyCar;

    void Awake()
    {
        // Practice and qualifying have no formation lap or safety car — PracticeDirector owns those
        // sessions. Disabling here (before OnEnable/Start) skips the safety-car spawn and subscriptions.
        //
        // Nor is there a lap to form up for when the player is not in the car at all: the paddock between
        // sessions, or another championship's session running past while the player is on foot. Without
        // this the safety car is spawned onto an empty circuit and sits at pit exit for three days.
        if (RaceWeekend.IsPracticeLike || !RaceWeekend.SessionLive)
        {
            enabled = false;
            return;
        }
        Instance = this;
        RaceStart.Current = RaceStart.Phase.PreGrid;
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (pitLaneStart != null) pitLaneStart.PlayerEnteredCar -= BeginFormation;
    }

    void OnEnable()  => RaceStart.PhaseChanged += OnPhaseChanged;
    void OnDisable() => RaceStart.PhaseChanged -= OnPhaseChanged;

    // SP, or the MP host, owns the phase write. MP clients take each phase from the host's replicated
    // gate (NetworkedCarBindings) — their local cosmetic safety car must never flip the race itself.
    static bool PhaseAuthority =>
        !GameSession.IsMultiplayer ||
        (NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer);

    // Fires on every peer the instant the race goes green (locally in SP / on the host, or via the host's
    // RPC on a client): release the SP human and flash the banner so all players see GREEN together.
    void OnPhaseChanged(RaceStart.Phase phase)
    {
        if (phase == RaceStart.Phase.Formation && logFieldAtGreen) StartCoroutine(LogPaceLap());
        if (phase != RaceStart.Phase.Green) return;
        if (playerCar != null) playerCar.speedGovernorMps = Mathf.Infinity;
        _greenMsgTimer = 3.5f;
        if (logFieldAtGreen)
        {
            LogField("green");
            StartCoroutine(LogFieldLater(3f, "green+3s"));
        }
    }

    [Tooltip("Diagnostics: log every car's place, lane and speed every 5 s on the pace lap, at the green and 3 s after it ([GreenDiag] lines in the device log).")]
    public bool logFieldAtGreen = true;

    System.Collections.IEnumerator LogPaceLap()
    {
        while (RaceStart.Current == RaceStart.Phase.Formation)
        {
            LogField("pace");
            yield return new WaitForSeconds(5f);
        }
    }

    System.Collections.IEnumerator LogFieldLater(float seconds, string tag)
    {
        yield return new WaitForSeconds(seconds);
        LogField(tag);
    }

    // One line per car, in running order: tracker position / lap / progress, brain distance and lateral, the
    // tactical offset, speed - what the field actually looks like, to read against what the screen showed.
    void LogField(string tag)
    {
        var sb = new System.Text.StringBuilder();
        var rt = RacePositionTracker.Instance;
        sb.Append($"[GreenDiag] {tag} t{Time.time:0.0} phase {RaceStart.Current} plate {TrackConditions.PlateMph:0} pack {TrackConditions.AiPackRacing}");
        if (rt != null)
        {
            sb.Append($" tracker len {rt.TrackLength:0} player P{rt.PlayerPosition}/{rt.FieldSize}\n");
            foreach (var e in rt.Order)
            {
                var sd = e.spline;
                var rb = e.tf != null ? e.tf.GetComponent<AIRacingBehaviour>() : null;
                sb.Append($"  P{e.position,2} {e.name}{(e.isPlayer ? " (YOU)" : "")} lap {e.lap} prog {e.progress:0} trackD {e.trackDistance:0} {e.speedMps * 2.237f:0} mph");
                if (sd != null && sd.enabled)
                    sb.Append($" | slot {sd.qualifyingPosition} brain d {sd.DistanceOnTrack:0} lat {sd.LateralOnTrack:0.0} tac {sd.tacticalLateralOffset:0.0} off {sd.lateralOffset:0.0} {sd.CurrentMph:0} mph ext {sd.externalMotionController}" +
                              $" oval {sd.ovalLane}{(sd.LaneFollowing ? "" : "(not following)")} start {sd.StartLaneSide}{(sd.LaunchHolding ? " holding" : "")}");
                if (rb != null) sb.Append($" lane {rb.PackLane}{(rb.PackMoving ? "->" : "")}");
                sb.Append('\n');
            }
        }
        else sb.Append(" (no RacePositionTracker)\n");
        Debug.Log(sb.ToString());
    }

    void Start()
    {
        if (track == null) track = FindFirstObjectByType<TrackBuilder>();

        if (pitLaneStart != null) pitLaneStart.PlayerEnteredCar += BeginFormation;
        else Debug.LogWarning("FormationDirector: no PitLaneStart wired — the formation lap will never start.");

        // Single-player pace lap: the player drives any speed but is held in station (can't pass the car ahead)
        // with the same prompt as multiplayer. PaceLapAssist governs it; we no longer hard-cap to pace below.
        // (Multiplayer attaches its own PaceLapAssist via NetworkedCarBindings for the owning client.)
        if (!GameSession.IsMultiplayer && playerCar != null && enforceHoldStation)
        {
            var assist = playerCar.GetComponent<PaceLapAssist>();
            if (assist == null) assist = playerCar.gameObject.AddComponent<PaceLapAssist>();
            assist.pvc = playerCar;
        }

        SpawnSafetyCar();

        // Full-course cautions on ovals: same safety car, same restart.
        if (GetComponent<FullCourseCaution>() == null) gameObject.AddComponent<FullCourseCaution>();

        // On Auto, the offer to fast-forward the pace lap to just before the green.
        if (GetComponent<FormationSkip>() == null) gameObject.AddComponent<FormationSkip>();
    }

    void SpawnSafetyCar()
    {
        if (safetyCarPrefab == null || track == null || track.track == null)
        {
            Debug.LogWarning("FormationDirector: missing safetyCarPrefab / track — no safety car spawned.");
            return;
        }

        var go = Instantiate(safetyCarPrefab);
        go.name = "SafetyCar";
        go.transform.localScale = new Vector3(safetyCarScale.x, safetyCarScale.y, 1f);

        // Strip anything that would try to move/control it — it rides a kinematic SplineDriver only.
        DisableIfPresent<MonoBehaviour>(go, "PlayerVehicleController");
        DisableIfPresent<MonoBehaviour>(go, "SplineInputDriver");
        DisableIfPresent<MonoBehaviour>(go, "AIRacingBehaviour");
        DisableIfPresent<MonoBehaviour>(go, "AIDriverBinding");
        DisableIfPresent<MonoBehaviour>(go, "FormationController");
        DisableIfPresent<MonoBehaviour>(go, "VehicleLogic");
        DisableIfPresent<MonoBehaviour>(go, "MovementOnFoot");

        var sr = go.GetComponentInChildren<SpriteRenderer>();
        if (sr != null)
        {
            if (safetyCarLivery != null) sr.sharedMaterial = safetyCarLivery;
            sr.color = safetyCarTint;
            sr.sortingOrder = safetyCarSortingOrder;
        }

        var spline = go.GetComponent<SplineDriver>();
        if (spline == null) spline = go.AddComponent<SplineDriver>();
        spline.track = track;
        spline.vehicleInfo = safetyCarVehicle;
        spline.loop = true;
        spline.lineFactor = 0f;
        spline.spriteFacesUp = false;
        spline.angleOffsetDeg = 180f;
        spline.externalMotionController = false; // kinematic: SplineDriver writes the transform itself
        spline.aiMaxSpeedMph = cruiseMph;
        spline.startDistance = SafetyCarStartDistance(track, safetyCarStartOffset);
        spline.qualifyingPosition = FormationOrder.SafetyCarGrid; // leads the formation order (below every car)

        _safetyCar = go.GetComponent<SafetyCar>();
        if (_safetyCar == null) _safetyCar = go.AddComponent<SafetyCar>();
        _safetyCar.cruiseMph = cruiseMph;
        _safetyCar.closeUpDistanceM = closeUpDistanceM;
        _safetyCar.rooflightColor = rooflightColor;
    }

    // Where the safety car starts: `offset` metres past wherever the field actually comes onto the track. That
    // is normally the authored pit-exit node, but the pit lane is authored separately and can run on well past
    // it — at Bristol the lane rejoins 140 m after the node, so the first seven cars filed out AHEAD of the pace
    // car and it drove into the back of them. Start past whichever of the two comes later.
    public static float SafetyCarStartDistance(TrackBuilder track, float offset, float pitExitThreshold = 0.98f)
    {
        float node = track.track.pitExitDistance;
        var main = track.SampleCenterline();
        var pit = track.SamplePitCenterline();
        if (main.Count < 2 || pit.Count < 2) return node + offset;
        float lap = main[main.Count - 1].distance;
        float pitLen = pit[pit.Count - 1].distance;
        if (lap <= 0f || pitLen <= 0f) return node + offset;

        // The same point SplineDriver hands a pit-lane car back to the main spline at (pitExitThreshold).
        var exit = track.SamplePitAt(pitLen * pitExitThreshold, pit);
        float rejoin = track.NearestCenterlineDistance(track.transform.TransformPoint(new Vector3(exit.position.x, exit.position.y, 0f)));
        float past = Mathf.Repeat(rejoin - node + lap * 0.5f, lap) - lap * 0.5f; // + = rejoin is after the node
        float from = past > 0f ? rejoin : node;
        return Mathf.Repeat(from + offset, lap);
    }

    void BeginFormation()
    {
        // Multiplayer enters the formation lap through the host's lobby gate (NetworkedCarBindings), which
        // flips the phase AND replicates it. Flipping it here as well would leave clients behind, so skip.
        if (GameSession.IsMultiplayer) return;
        if (RaceStart.Current != RaceStart.Phase.PreGrid) return;
        if (waitForThrottle && PlayerCar != null) { _awaitingThrottle = true; return; }
        StartFormation();
    }

    void StartFormation()
    {
        _awaitingThrottle = false;
        if (RaceStart.Current != RaceStart.Phase.PreGrid) return;
        RaceStart.Current = RaceStart.Phase.Formation;
    }

    public PlayerVehicleController PlayerCar =>
        playerCar != null ? playerCar : (pitLaneStart != null ? pitLaneStart.car : null);

    // Whether the parked field should now roll off on the formation lap. The car's own resolved throttle is the
    // trigger. A car the AI is driving (V / crew-chief headset) goes at once: its controller sits pinned until the
    // formation lap begins, so it would never press the pedal and the race would never start. So does a missing
    // car, for the same reason.
    public static bool ThrottleStartsFormation(PlayerVehicleController car, float threshold)
    {
        if (car == null || !car.enabled || !car.gameObject.activeInHierarchy || car.externalInput) return true;
        return car.ThrottleInput >= threshold;
    }

    void GoGreen()
    {
        // The MP host flips green here; NetworkedCarBindings sees the change and replicates it. Clients don't
        // write the phase off their local safety car — they wait for that RPC.
        if (!PhaseAuthority) return;
        RaceStart.Current = RaceStart.Phase.Green;
    }

    // After the safety car pits, the leader takes the field on to the line and the green waves as it gets there —
    // at the end of the formation lap, and again at the end of a caution.
    void FixedUpdate()
    {
        if (_safetyCar == null || !_safetyCar.Pitted || !RaceStart.UnderSafetyCar)
        {
            _heldSincePitIn = -1f;   // a caution's restart starts its own count
            return;
        }
        bool first = _heldSincePitIn < 0f;
        _heldSincePitIn = first ? 0f : _heldSincePitIn + Time.fixedDeltaTime;

        var sc = _safetyCar.GetComponent<SplineDriver>();
        float lap = sc != null ? sc.TrackLength : 0f;
        float toLine = lap > 0f ? LeaderToLine(sc.track, lap) : -1f;
        float maxHold = Mathf.Min(maxHoldAfterPitInM, lap * 0.8f);
        // The clock is for a leader that has stopped: one still rolling gets the green at the line, however long it takes.
        bool still = !first && _lastToLine - toLine < StalledMps * Time.fixedDeltaTime;
        _stillFor = still ? _stillFor + Time.fixedDeltaTime : 0f;
        _lastToLine = toLine;
        bool green = toLine < 0f                                   // nobody out on the track to lead
                     || toLine <= greenBeforeLineM
                     || (first && toLine > maxHold)                // a long way off, or already over the line
                     || (_heldSincePitIn >= maxHoldAfterPitInSeconds && _stillFor >= StalledSeconds)
                     || _heldSincePitIn >= 3f * maxHoldAfterPitInSeconds;
        if (!green) return;
        if (toLine > greenBeforeLineM)
            Debug.Log($"[Start] green {toLine:0} m short of the line, {_heldSincePitIn:0} s after the safety car pitted");
        GoGreen();
    }

    // About how long (s) until the green waves, at the end of the pace lap or a caution (CautionRules.SecondsToGreen).
    // Meant for the close-up (FieldClosingUp): it takes the leader to be at close-up pace. 0 when there is no telling.
    public float SecondsToGreen()
    {
        if (_safetyCar == null || !RaceStart.UnderSafetyCar) return 0f;
        var sc = _safetyCar.Driver;
        float lap = sc != null ? sc.TrackLength : 0f;
        if (lap <= 0f) return 0f;
        float seconds = Draftmaster.Sim.CautionRules.SecondsToGreen(
            LeaderToLine(sc.track, lap), CloseUpLeaderMph / 2.237f,
            _safetyCar.MetresToPitIn, Mathf.Max(CloseUpLeaderMph, sc.CurrentMph) / 2.237f,
            greenBeforeLineM, Mathf.Min(maxHoldAfterPitInM, lap * 0.8f));
        // A leader that has stopped: the backstop clock waves it.
        if (_heldSincePitIn >= 0f && _stillFor > 0f) seconds = Mathf.Min(seconds, Mathf.Max(0f, maxHoldAfterPitInSeconds - _heldSincePitIn));
        return seconds;
    }

    // Metres from the leader of the field to the painted start/finish line, or -1 with nobody on the track.
    // Under a caution the leader is the head of the restart order. The front of the train by where the cars are on the
    // road (the pace lap) could be a car just off pit road after a long repair, half a lap up the road: the real leader
    // went over the line with no green, and it waved on the back straight when the clock ran out (Texas, 2026-12-07).
    static readonly System.Collections.Generic.List<float> s_field = new System.Collections.Generic.List<float>();
    static float LeaderToLine(TrackBuilder track, float lap)
    {
        var restartLeader = RaceStart.IsCaution ? CautionLineup.RestartLeader() : null;
        s_field.Clear();
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var d = drivers[i];
            if (d == null || d.IsOnPit || !d.isActiveAndEnabled) continue;
            if (d.qualifyingPosition == FormationOrder.SafetyCarGrid) continue;
            if (Mathf.Abs(d.TrackLength - lap) > 0.5f) continue;
            if (restartLeader != null && d.transform == restartLeader) return ToLine(d.CentreDistanceOnTrack);
            s_field.Add(d.CentreDistanceOnTrack);
        }
        var humans = RaceObstacles.All;
        for (int i = 0; i < humans.Count; i++)
        {
            var p = humans[i];
            if (p == null || !p.isActiveAndEnabled || p.ObstacleTrack != track) continue;
            if (restartLeader != null && p.transform == restartLeader) return ToLine(p.TrackDistance);
            s_field.Add(p.TrackDistance);
        }
        float lead = LeaderDistance(s_field, lap);
        return lead < 0f ? -1f : ToLine(lead);

        float ToLine(float from) =>
            Mathf.Repeat((track != null && track.track != null ? track.track.startFinishDistance : 0f) - from, lap);
    }

    // The front of a train of cars on a lap of length `lap`: the car with the widest stretch of empty track ahead
    // of it. The field is one train, so that stretch is the road between its front and its back, wherever the
    // start/finish line happens to cut it. Sorts `distances`. -1 when it is empty.
    public static float LeaderDistance(System.Collections.Generic.List<float> distances, float lap)
    {
        int n = distances.Count;
        if (n == 0 || lap <= 0f) return -1f;
        for (int i = 0; i < n; i++) distances[i] = Mathf.Repeat(distances[i], lap);
        distances.Sort();
        int best = n - 1;
        float widest = distances[0] + lap - distances[n - 1];
        for (int i = 0; i < n - 1; i++)
        {
            float gap = distances[i + 1] - distances[i];
            if (gap > widest) { widest = gap; best = i; }
        }
        return distances[best];
    }

    void Update()
    {
        if (debugAutoStartAfterSeconds > 0f && RaceStart.Current == RaceStart.Phase.PreGrid)
        {
            _debugTimer += Time.deltaTime;
            if (_debugTimer >= debugAutoStartAfterSeconds) StartFormation();
        }
        if (_awaitingThrottle)
        {
            if (RaceStart.Current != RaceStart.Phase.PreGrid) _awaitingThrottle = false;
            else if (ThrottleStartsFormation(PlayerCar, throttleToStart)) StartFormation();
        }
        if (_greenMsgTimer > 0f) _greenMsgTimer -= Time.deltaTime;
    }

    void OnGUI()
    {
        if (_awaitingThrottle) DrawThrottlePrompt();
        if (_greenMsgTimer <= 0f) return;

        // The green flag, in the kit's banner shape: kerb-edged plate across the screen with the call in
        // Silkscreen. Gain green, which is the palette's "you may go" colour.
        float alpha = Mathf.Clamp01(_greenMsgTimer);
        float h = PixelGUI.Px(34f);
        float y = Mathf.Round(Screen.height * 0.18f);
        float kerb = PixelGUI.Px(4f);

        var prevGui = GUI.color;
        GUI.color = new Color(1f, 1f, 1f, alpha);
        PixelGUI.Fill(new Rect(0f, y, Screen.width, h), PixelGUI.PlateDeep);
        PixelGUI.Kerb(new Rect(0f, y - kerb, Screen.width, kerb));
        PixelGUI.Kerb(new Rect(0f, y + h, Screen.width, kerb));

        var style = PixelGUI.Heading;
        var prevAlign = style.alignment;
        var prevColour = style.normal.textColor;
        style.alignment = TextAnchor.MiddleCenter;
        style.normal.textColor = new Color(PixelGUI.Confirm.r, PixelGUI.Confirm.g, PixelGUI.Confirm.b, alpha);
        GUI.Label(new Rect(0f, y, Screen.width, h), "Green · go!", style);
        style.alignment = prevAlign;
        style.normal.textColor = prevColour;
        GUI.color = prevGui;
    }

    // Nothing moves until the player does, so say so: a slim plate low on screen while the field waits.
    void DrawThrottlePrompt()
    {
        float h = PixelGUI.Px(22f);
        float y = Mathf.Round(Screen.height * 0.72f);
        PixelGUI.Fill(new Rect(0f, y, Screen.width, h), PixelGUI.PlateDeep);

        var style = PixelGUI.Heading;
        var prevAlign = style.alignment;
        var prevColour = style.normal.textColor;
        style.alignment = TextAnchor.MiddleCenter;
        style.normal.textColor = PixelGUI.Confirm;
        GUI.Label(new Rect(0f, y, Screen.width, h), "Accelerate to start the pace lap", style);
        style.alignment = prevAlign;
        style.normal.textColor = prevColour;
    }

    static void DisableIfPresent<T>(GameObject go, string typeName) where T : Behaviour
    {
        foreach (var c in go.GetComponentsInChildren<T>(true))
            if (c.GetType().Name == typeName) c.enabled = false;
    }
}
