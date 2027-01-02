using System.Collections.Generic;
using UnityEngine;

// Owner-only pace-lap helper for the LOCAL player car. During the formation lap the player drives freely but is
// speed-capped so they can't overtake the car directly ahead, and an on-screen prompt tells them which car to
// line up behind — warning them back into position if they drop out of place.
//
// Works on every peer using WORLD-SPACE car positions: the AI brains run only on the host, so on a client the
// other cars are NetworkTransform puppets with no spline/RaceField entry. We therefore detect "the car ahead"
// from transforms (a forward cone) rather than the spline, and estimate each car's speed from its motion.
// Added at runtime by NetworkedCarBindings for the owning client; it governs ONLY during the Formation phase
// (NetworkedCarBindings owns the PreGrid hold and the Green release).
//
// Under a full-course caution (single player, FullCourseCaution) it holds the player behind whichever car is in
// front of them on the road — the field is in running order then, not grid order — and never above cautionMaxMph.
// Down pit road it lets go: the pit limiter has the car there.
public class PaceLapAssist : MonoBehaviour
{
    // No GUILayout here: skip IMGUI's layout pass - half the OnGUI calls and the GUILayout garbage each frame (profiled 2026-12-17).
    void Awake() => useGUILayout = false;

    [HideInInspector] public PlayerVehicleController pvc;

    [Header("Car-ahead detection")]
    [Tooltip("Forward cone half-angle (deg) within which a car counts as 'ahead' of us.")]
    public float coneHalfAngleDeg = 55f;
    [Tooltip("Range (m) ahead scanned for the car to hold behind.")]
    public float scanRange = 70f;
    [Tooltip("Lateral half-width (m) — a car further off our line than this isn't treated as the one ahead.")]
    public float laneHalfWidth = 7f;

    [Header("No-overtake")]
    [Tooltip("Gap (m) at/under which we cap to the car ahead's speed so we can't overtake.")]
    public float holdGap = 13f;
    [Tooltip("Gap (m) at/under which we back off BELOW the car ahead's speed so we don't tap it.")]
    public float hardGap = 6f;
    [Tooltip("If our locked leader is more than this far ahead (m), prompt the player to close up.")]
    public float catchUpGap = 30f;
    [Tooltip("Out of position on the formation lap - ahead of the car the player should be following - the player is held this far under formation cruise (mph) so that car can come back past. A fixed pace, never a fraction of that car's speed: it is following the player, so each capped the other lower until both stopped dead.")]
    public float outOfPlaceLetBySlowMph = 15f;

    [Header("Caution")]
    [Tooltip("Under a full-course caution the player drives on round at no more than this share of racing pace (the AI field's speed plan at their spot) until they reach the train - as the AI does.")]
    [Range(0.5f, 1f)] public float cautionApproachPace = Draftmaster.Sim.CautionRules.ApproachPace;
    [Tooltip("Under a caution, only if there is no AI speed plan to read: the most the player is let go (mph).")]
    public float cautionMaxMph = 90f;
    [Tooltip("The caution's hold on the player never drops faster than this (m/s^2) - the governor is a hard limit on the car's speed, so a lower cap at the flag was an instant stamp on the brakes.")]
    public float cautionEaseDecelMps2 = Draftmaster.Sim.CautionRules.ApproachDecelMps2;
    [Tooltip("...unless the player is right up behind the car in front (inside holdGap): then it may drop this fast (m/s^2).")]
    public float cautionFirmDecelMps2 = 6f;
    [Tooltip("Under a caution a car within this far (m) across from the player is in their lane: held behind if it is doing over cautionMovingMph.")]
    public float cautionLaneHalfWidth = 2.6f;
    [Tooltip("Under a caution a car slower than this (mph) is an obstacle to drive round, not a car to hold station behind.")]
    public float cautionMovingMph = 15f;
    [Tooltip("Under a caution a car OUT of the player's lane still counts as the one in front unless it is slower than this (mph) — a damaged car limping round, driven past. Nobody passes the train under the caution, in any lane: the lane test alone let a player coming off pit road on the apron run cruise-and-a-half past the whole single-file field and take the lead.")]
    public float cautionPassableMph = 35f;
    [Tooltip("Under a caution, from further back than holdGap the player is eased down onto the car in front as if braking at this rate (m/s^2), so closing up at speed is a firm lift rather than a wall at holdGap.")]
    public float cautionApproachDecelMps2 = 4f;
    [Tooltip("Caught up in the crash (CautionLineup), the player goes to the tail: while a car due ahead is this close behind (m), they are slowed to let it by.")]
    public float cautionLetByBehindM = 250f;
    [Tooltip("How far under the safety car's cruise (mph) the player is held while letting the field by.")]
    public float cautionLetBySlowMph = 15f;

    const float MphToMps = 1f / 2.237f;

    Transform _leader;          // the car we locked onto to line up behind (sticky once acquired)
    int _leaderNumber = -1;
    bool _leaderIsSafety;
    SafetyCar _safetyCar;

    float _cautionGov = Mathf.Infinity;   // the caution hold (m/s), eased down; Infinity = not holding
    readonly Dictionary<int, Vector2> _prevPos = new();
    readonly Dictionary<int, float> _speedMps = new();

    string _promptTitle;
    string _promptText;
    Color _promptColor;
    bool _showPrompt;
    // On the formation lap, off pit road and close behind the car this one lines up behind: the "stay behind" prompt.
    public bool InPlace { get; private set; }
    bool _outOfPosition;        // the prompt is the out-of-position warning: drawn as the design's flashing red box
    string _outOfPositionWho;   // "car #21" / "the safety car", for the box's "Drop in behind ..." line

    void OnDisable()
    {
        // Don't leave the car governed if this component is torn down mid-formation.
        if (pvc != null && !RaceStart.IsGreen) pvc.speedGovernorMps = Mathf.Infinity;
        _showPrompt = false;
        InPlace = false;
    }

    void Update()
    {
        InPlace = false;
        if (pvc == null) return;

        if (!RaceStart.UnderSafetyCar)
        {
            // Not the formation lap — drop our hold + prompt. NetworkedCarBindings owns PreGrid/Green governing.
            _leader = null; _showPrompt = false;
            _cautionGov = Mathf.Infinity;
            _prevPos.Clear(); _speedMps.Clear();
            // Defensive: once green, make sure our last no-overtake cap is lifted so the player is never stranded
            // capped if nothing else releases the governor.
            if (RaceStart.IsGreen) pvc.speedGovernorMps = Mathf.Infinity;
            return;
        }

        // Single-player / host: every car (incl. the safety car) is a spline car in RaceField with a real
        // along-track distance. Pick the leader by TRACK ORDER — the car immediately ahead — instead of a
        // world-space cone that can lock onto a car that's spatially ahead round a bend but behind in the order.
        if (RaceField.Drivers.Count > 0 && pvc.ObstacleTrack != null)
        {
            UpdateSpline();
            return;
        }

        float dt = Mathf.Max(Time.deltaTime, 1e-4f);
        Vector2 myPos = transform.position;
        float hd = pvc.HeadingDeg * Mathf.Deg2Rad;
        Vector2 fwd = new Vector2(Mathf.Cos(hd), Mathf.Sin(hd));
        Vector2 right = new Vector2(fwd.y, -fwd.x);
        float cosCone = Mathf.Cos(coneHalfAngleDeg * Mathf.Deg2Rad);

        Transform nearestAhead = null;
        float nearestFwd = float.MaxValue;

        // Update a car's tracked speed (from motion) and, if it sits ahead in our cone+lane+range, contend to be
        // the nearest car ahead.
        void Consider(Transform t)
        {
            if (t == null || t == transform) return;
            int id = t.GetInstanceID();
            Vector2 cur = t.position;
            float spd = _prevPos.TryGetValue(id, out var prev) ? Vector2.Distance(prev, cur) / dt : 0f;
            _prevPos[id] = cur;
            _speedMps[id] = Mathf.Lerp(_speedMps.TryGetValue(id, out var ps) ? ps : spd, spd, 0.3f);

            Vector2 to = cur - myPos;
            float fwdDist = Vector2.Dot(to, fwd);
            if (fwdDist <= 0.5f || fwdDist > scanRange) return;
            if (Mathf.Abs(Vector2.Dot(to, right)) > laneHalfWidth) return;
            if (to.sqrMagnitude > 1e-4f && Vector2.Dot(to.normalized, fwd) < cosCone) return;
            if (fwdDist < nearestFwd) { nearestFwd = fwdDist; nearestAhead = t; }
        }

        // Multiplayer: the other cars are NetworkTransform puppets (no spline/RaceField entry on a client).
        var ai = NetworkedAICar.All;
        for (int i = 0; i < ai.Count; i++) if (ai[i] != null) Consider(ai[i].transform);
        var players = NetworkedCarBindings.Players;
        for (int i = 0; i < players.Count; i++) if (players[i] != null) Consider(players[i].transform);
        // Single-player (and the host): the AI field are spline cars in RaceField. These lists are empty in the
        // other mode, so scanning both is safe and lets this one helper drive the pace lap in either mode.
        var field = RaceField.Drivers;
        for (int i = 0; i < field.Count; i++) if (field[i] != null) Consider(field[i].transform);
        if (_safetyCar == null) _safetyCar = FindFirstObjectByType<SafetyCar>();
        if (_safetyCar != null) Consider(_safetyCar.transform);

        // No-overtake speed cap: match (or back off under) the car ahead once we're close; otherwise free.
        float gov = Mathf.Infinity;
        if (nearestAhead != null)
        {
            float aheadSpd = _speedMps.TryGetValue(nearestAhead.GetInstanceID(), out var s) ? s : 0f;
            if (nearestFwd < hardGap) gov = aheadSpd * 0.8f;
            else if (nearestFwd < holdGap) gov = aheadSpd;
        }
        pvc.speedGovernorMps = gov;

        // Lock the leader (car to line up behind) — first car ahead we see, then keep it unless it disappears.
        if ((_leader == null || !_leader.gameObject.activeInHierarchy) && nearestAhead != null)
        {
            _leader = nearestAhead;
            _leaderIsSafety = _safetyCar != null && nearestAhead == _safetyCar.transform;
            _leaderNumber = _leaderIsSafety ? -1 : CarNumberOf(nearestAhead);
        }

        UpdatePrompt(myPos, fwd);
    }

    // Spline-based pace hold. The leader is the car directly ahead of the player in GRID ORDER (so the prompt
    // matches the reserved-slot formation); if the player has no grid slot it falls back to the nearest car ahead.
    // Speed-capped to that car (no overtaking) with a prompt to line up behind it.
    void UpdateSpline()
    {
        // Pit road is the limiter's business, on the formation lap as under caution. The field files out of the
        // pit lane to start the formation lap, and nothing read on pit road is a gap: the player's distance is
        // projected onto the main lap while an AI car on the lane reports a pit-lane distance, so the car ahead
        // came out far "behind" and the hold backed the player off to 80% of its speed - stuck
        // well under the limit (Daytona's 55) while the AI ran the lane at it.
        // Under a caution, though, a car past the pit exit line is rejoining the race: from there to the merge it is
        // held behind the train like any car on the track. Let go to the end of the pit road, a player coming out
        // ran flat out down the exit road beside the field and merged in ahead of half of it.
        var track = pvc.ObstacleTrack;
        if (PitRoad.IsUnder(track, transform.position) && !(RaceStart.IsCaution && PastPitExitLine(track)))
        {
            pvc.speedGovernorMps = Mathf.Infinity;
            _cautionGov = Mathf.Infinity;
            _showPrompt = false;
            return;
        }

        if (RaceStart.IsCaution) { UpdateCaution(); return; }
        _cautionGov = Mathf.Infinity;
        var field = RaceField.Drivers;
        float trackLen = 0f;
        for (int i = 0; i < field.Count; i++)
            if (field[i] != null && field[i].TrackLength > trackLen) trackLen = field[i].TrackLength;
        if (trackLen <= 0f) { _showPrompt = false; pvc.speedGovernorMps = Mathf.Infinity; return; }

        float playerDist = pvc.TrackDistance;
        Transform leaderT = null;
        bool leaderSafety = false;
        SafetyCar leaderPaceCar = null;
        float leaderMph = 0f;
        bool leaderOnPit = false;   // its distance is a pit-lane value, not comparable with the player's
        float gap = float.MaxValue; // signed in grid-order mode (+ ahead, - behind); positive-only in fallback

        // Under Auto the AI drives this car on its own SplineDriver and the controller stops projecting itself onto
        // the track (it is no longer an obstacle), so pvc.TrackDistance froze where Auto took over: the gap to the
        // car ahead grew all lap, wrapped past half a lap and read as "behind it" - out of position with the
        // formation exactly right. Read where the brain has the car instead, in the same terms as every other car.
        var ownSpline = GetComponent<SplineDriver>();
        bool autoDriven = ownSpline != null && ownSpline.isActiveAndEnabled && ownSpline.TrackLength > 0f;
        if (autoDriven) playerDist = ownSpline.DistanceOnTrack;

        // Preferred: the car one ROW ahead in the player's own column. The field runs two-wide the whole formation
        // lap (grid slots 2k and 2k+1 share a row), so the car directly ahead in grid order is, for the right-hand
        // column, the row partner ALONGSIDE: drawn level with it the gap jittered either side of zero and the
        // prompt flashed "out of position" with the player exactly in their slot (and held them at 0.8x its speed).
        // The front row falls back to the safety car. The player's own car never counts (under Auto its
        // SplineDriver is in the order too).
        var member = pvc.GridPosition >= 0 ? FormationOrder.RowAhead(pvc.GridPosition, gameObject) : null;
        var sdMember = member as SplineDriver;
        // The front row's car a row ahead is the safety car. Once it has gone in and been put away (inactive, out of
        // the order) there is nobody to follow: the player leads the field to the green. The fallback below would
        // otherwise pick the nearest car "ahead" round the lap - the tail of the field - and say close up behind it.
        var director = FormationDirector.Instance;
        bool frontRowLeads = sdMember == null && pvc.GridPosition >= 0 && pvc.GridPosition <= 1
                             && director != null && director.FieldClosingUp;
        if (sdMember != null)
        {
            float g = sdMember.DistanceOnTrack - playerDist;
            if (g > trackLen * 0.5f) g -= trackLen;
            else if (g < -trackLen * 0.5f) g += trackLen;
            gap = g;
            leaderT = sdMember.transform;
            leaderPaceCar = sdMember.GetComponent<SafetyCar>();
            leaderSafety = leaderPaceCar != null;
            leaderMph = sdMember.CurrentMph;
            leaderOnPit = PitRoad.IsDrivingDown(sdMember);
        }
        else if (!frontRowLeads)
        {
            // Fallback: nearest car ahead in track order.
            SplineDriver leader = null;
            float best = float.MaxValue;
            for (int i = 0; i < field.Count; i++)
            {
                var d = field[i];
                if (d == null || PitRoad.IsDrivingDown(d) || d == ownSpline) continue;
                float g = d.DistanceOnTrack - playerDist;
                if (g <= 0f) g += trackLen;
                if (g > 0f && g < best) { best = g; leader = d; }
            }
            if (leader != null)
            {
                gap = best;
                leaderT = leader.transform;
                leaderPaceCar = leader.GetComponent<SafetyCar>();
                leaderSafety = leaderPaceCar != null;
                leaderMph = leader.CurrentMph;
            }
        }

        float gov = Mathf.Infinity;
        // The pace car peeling off for the pit in the close-up, or gone in: the player on the front row leads the field
        // to the line. It drops off the racing line, slows into the pit entry and its distance turns into a pit-lane
        // value, so it reads "behind" the player - which is right, not out of position, and no reason to hold the
        // player down at the let-by pace to bring it back past.
        bool paceCarLeaving = frontRowLeads
                              || (leaderPaceCar != null && (leaderPaceCar.ClosingUp || leaderPaceCar.Pitted));
        if (frontRowLeads && director != null)
            gov = director.CloseUpLeaderMph * MphToMps;
        if (leaderT != null)
        {
            float aheadMps = leaderMph * MphToMps;
            // A pace car down the pit lane is no longer on the road: its distance is a pit-lane value, not a gap.
            // Nor is a car still filing out of the pit lane ahead of the player.
            bool scInPit = leaderPaceCar != null && leaderPaceCar.Pitted;
            bool noGap = scInPit || leaderOnPit || (paceCarLeaving && gap < 0f);
            // The car we should be behind is behind us (we came out of the pit lane ahead of it). It is following us,
            // so a cap scaled off its speed fed back into itself - Texas, out of the pit exit: player at 0.8x the car
            // behind, that car slowing to stay behind the player, round and round to a standstill on the track. Hold a
            // fixed let-by pace instead; the car closes up on its slot and comes past.
            if (!noGap && gap < -2f)
            {
                float cruise = FormationDirector.Instance != null ? FormationDirector.Instance.cruiseMph : 60f;
                gov = Mathf.Max(5f, cruise - outOfPlaceLetBySlowMph) * MphToMps;
            }
            else if (!noGap && gap <= hardGap) gov = aheadMps * 0.8f;   // at/under buffer (incl. nosing ahead of our slot) — back off
            else if (!noGap && gap < holdGap) gov = aheadMps;      // close — match it, no overtaking
            // The pace car peeling off for the pit in the close-up is not a car to chase: the leader holds formation
            // pace to the line, as the AI does. Chasing it ran the human away from the field just before the green.
            // Once it has pitted the human on pole leads the field to the line at that pace until the green waves.
            // The AI front row eases to the director's close-up pace here; hold the human to the same.
            if (leaderPaceCar != null && (leaderPaceCar.ClosingUp || scInPit))
            {
                float holdMph = FormationDirector.Instance != null ? FormationDirector.Instance.CloseUpLeaderMph : leaderPaceCar.cruiseMph;
                gov = Mathf.Min(gov, holdMph * MphToMps);
            }
            _leader = leaderT;
            _leaderIsSafety = leaderSafety;
            _leaderNumber = leaderSafety ? -1 : CarNumberOf(leaderT);
        }
        pvc.speedGovernorMps = gov;

        _outOfPosition = false;
        if (paceCarLeaving && (frontRowLeads || gap < 0f))
        {
            _leader = null;
            _showPrompt = true;
            _promptTitle = "Pace lap, lead the field to the green";
            _promptText = null;
            _promptColor = new Color(0.55f, 1f, 0.55f);
            return;
        }
        if (leaderT == null) { _showPrompt = false; return; }
        string who = _leaderIsSafety ? "the safety car" : $"car #{_leaderNumber}";
        _showPrompt = true;
        _outOfPosition = gap < -2f;
        _outOfPositionWho = who;
        InPlace = gap >= -2f && gap <= catchUpGap && !leaderOnPit;
        if (gap < -2f) { _promptTitle = "Out of position"; _promptText = $"Drop in behind {who}"; _promptColor = new Color(1f, 0.3f, 0.2f); }
        else if (gap > catchUpGap) { _promptTitle = $"Pace lap, close up behind {who}"; _promptText = null; _promptColor = new Color(1f, 0.85f, 0.2f); }
        else { _promptTitle = $"Pace lap, stay behind {who}"; _promptText = null; _promptColor = new Color(0.55f, 1f, 0.55f); }
    }

    // Caution: hold behind the nearest car in front on the road, whoever it is and whichever lane it is in, capped at
    // cautionMaxMph — no passing under the caution, so where the player comes out of the pits is where they run. Only
    // a stopped or crawling car may be driven round. Once the field doubles up for the restart (CautionLineup.Slot) the
    // player's row partner is drawn level with, not held behind, and the prompt says which line to take. The leader of the train holds the director's close-up pace once
    // the safety car peels off, as the AI front row does. Only reached off pit road: UpdateSpline hands pit road to
    // the limiter first.
    void UpdateCaution()
    {
        var field = RaceField.Drivers;
        float playerDist = pvc.TrackDistance;
        float myLat = pvc.TrackLateral;
        // Caught up in the crash, sent to the tail (free pass, wave-around, penalty) or a lapped car once the restart
        // order is set: back to where the restart order has the player (CautionLineup.MustGiveWay). With a car due ahead
        // coming up behind, the player is slowed to let it by. A car moving over to let the player by is not held behind.
        bool meCaught = CautionLineup.IsCaught(pvc.transform);
        // Waved round for a lap back (the free pass, a wave-around): nobody to hold behind and no speed limit - by the field
        // and the safety car, then flat out round to the back of it.
        bool meWaved = CautionLineup.IsWavedRound(pvc.transform);
        bool mePassing = meWaved && CautionLineup.IsPassingTheField(pvc.transform);
        bool meGiveWay = !meWaved && CautionLineup.MustGiveWay(pvc.transform);
        var tailReason = CautionLineup.TailReasonOf(pvc.transform);
        float lap = 0f;
        for (int i = 0; i < field.Count && lap <= 0f; i++) if (field[i] != null) lap = field[i].TrackLength;
        bool letBy = meGiveWay && CautionLineup.ShouldYield(pvc.transform, playerDist, lap, pvc.ObstacleTrack, cautionLetByBehindM);
        CautionLineup.SetYielding(pvc.transform, letBy);
        // The safety car out of the pits crawling on the inside to pick up the leader: unless the player IS that leader,
        // they drive past it on the outside like the rest of the field.
        var scNow = FormationDirector.Instance != null ? FormationDirector.Instance.SafetyCarInstance : null;
        var passSc = scNow != null && scNow.PassableBy(pvc.transform) ? scNow.Driver : null;
        // Lining up two-wide for the restart: the other car of my row is beside me, not in front of me.
        int mySlot = CautionLineup.Slot(pvc.transform);
        int partnerSlot = mySlot >= 0 ? mySlot ^ 1 : -1;
        SplineDriver partner = null;
        float infield = 0f;
        SplineDriver ahead = null;
        float gap = float.MaxValue;
        for (int i = 0; i < field.Count; i++)
        {
            var d = field[i];
            if (d == null || !d.isActiveAndEnabled || PitRoad.IsDrivingDown(d) || d.TrackLength <= 0f) continue;
            if (d == passSc || mePassing) continue;
            if (infield == 0f && d.GetComponent<SafetyCar>() == null) infield = d.InfieldSide;
            if (partnerSlot >= 0 && CautionLineup.Slot(d.transform) == partnerSlot) { partner = d; continue; }
            if (d.CurrentMph < cautionMovingMph) continue;
            if (CautionLineup.IsYielding(d.transform) && CautionLineup.DueBehind(d.transform, pvc.transform)) continue;
            bool inMyLane = Mathf.Abs(d.LateralOnTrack - myLat) <= cautionLaneHalfWidth;
            if (!inMyLane && d.CurrentMph < cautionPassableMph) continue;
            float g = Mathf.Repeat(d.DistanceOnTrack - playerDist, d.TrackLength);
            if (g <= 0f || g >= d.TrackLength * 0.5f || g >= gap) continue;
            gap = g;
            ahead = d;
        }

        // Most of racing pace, read off the AI field's speed plan where the player is: drive on round until the train.
        float raceMph = 0f;
        for (int i = 0; i < field.Count && raceMph <= 0f; i++)
        {
            var d = field[i];
            if (d == null || !d.isActiveAndEnabled || PitRoad.IsDrivingDown(d) || d.GetComponent<SafetyCar>() != null) continue;
            raceMph = d.RacePaceMphAt(playerDist);
        }
        float gov = meWaved ? float.PositiveInfinity
                  : raceMph > 0f ? raceMph * cautionApproachPace * MphToMps : cautionMaxMph * MphToMps;
        var paceCar = ahead != null ? ahead.GetComponent<SafetyCar>() : null;
        if (ahead != null)
        {
            float aheadMps = ahead.CurrentMph * MphToMps;
            if (gap <= hardGap) gov = Mathf.Min(gov, aheadMps * 0.8f);
            else if (gap < holdGap) gov = Mathf.Min(gov, aheadMps);
            else gov = Mathf.Min(gov, Mathf.Sqrt(aheadMps * aheadMps + 2f * Mathf.Max(cautionApproachDecelMps2, 0.1f) * (gap - holdGap)));
        }
        var sc = FormationDirector.Instance != null ? FormationDirector.Instance.SafetyCarInstance : null;
        bool leading = ahead == null || paceCar != null || gap > catchUpGap * 4f;
        if (sc != null && leading && !meWaved && (sc.ClosingUp || sc.Pitted))
            gov = Mathf.Min(gov, FormationDirector.Instance.CloseUpLeaderMph * MphToMps);
        if (letBy) gov = Mathf.Min(gov, Mathf.Max(5f, (FormationDirector.Instance != null ? FormationDirector.Instance.cruiseMph : 60f) - cautionLetBySlowMph) * MphToMps);
        // The governor clamps the car's speed outright, so let it down gently: from the player's own speed as the flag
        // comes out, then no faster than a lift - firmer only right up behind the car in front.
        if (float.IsPositiveInfinity(_cautionGov)) _cautionGov = Mathf.Max(gov, pvc.SpeedMps);
        float ease = ahead != null && gap < holdGap ? cautionFirmDecelMps2 : cautionEaseDecelMps2;
        _cautionGov = Draftmaster.Sim.CautionRules.EaseDown(_cautionGov, gov, ease, Mathf.Max(Time.deltaTime, 1e-4f));
        pvc.speedGovernorMps = _cautionGov;

        _showPrompt = true;
        _outOfPosition = false;
        _promptColor = new Color(1f, 0.85f, 0.2f);
        if (meWaved)
        {
            bool freePass = tailReason == Draftmaster.Sim.TailReason.FreePass;
            _promptColor = new Color(0.55f, 1f, 0.55f);
            if (mePassing)
            {
                _promptTitle = freePass ? "Free pass: you're waved by" : "Wave-around: you're waved by";
                _promptText = "Pass the field and the safety car on the outside";
            }
            else
            {
                _promptTitle = freePass ? "Free pass: lap back" : "Wave-around: lap back";
                _promptText = "Full speed: catch the back of the field";
            }
            return;
        }
        if (meGiveWay)
        {
            // Why the player is going back: the wreck, the tail rules, or a lap down.
            bool lapBack = tailReason == Draftmaster.Sim.TailReason.FreePass || tailReason == Draftmaster.Sim.TailReason.WaveAround;
            _promptTitle = tailReason == Draftmaster.Sim.TailReason.FreePass ? "Free pass: lap back"
                         : tailReason == Draftmaster.Sim.TailReason.WaveAround ? "Wave-around: lap back"
                         : tailReason == Draftmaster.Sim.TailReason.PitRoadClosed ? "Penalty: pit road was closed"
                         : tailReason == Draftmaster.Sim.TailReason.PitSpeeding ? "Penalty: speeding on pit road"
                         : tailReason == Draftmaster.Sim.TailReason.PassedSafetyCar ? "Penalty: passed the safety car"
                         : meCaught ? "Caught in the wreck"
                         : "Lapped car";
            _promptColor = lapBack ? new Color(0.55f, 1f, 0.55f) : new Color(1f, 0.3f, 0.2f);
            bool lapped = tailReason == Draftmaster.Sim.TailReason.None && !meCaught;
            if (letBy) { _promptText = lapped ? "Move low, let the lead-lap cars by" : "Move low, let the field by"; return; }
            // Back where the order has the player: once lined up two-wide, the double-up instruction below.
            if (mySlot < 0) { _promptText = lapped ? "Restart behind the lead-lap cars" : "Restart from the tail"; return; }
        }
        if (passSc != null && !PitRoad.IsDrivingDown(passSc) && passSc.TrackLength > 0f
            && Mathf.Repeat(passSc.DistanceOnTrack - playerDist, passSc.TrackLength) < 200f)
        {
            _promptTitle = "Caution"; _promptText = "Safety car picking up the leader: pass it on the outside";
            return;
        }
        if (!meGiveWay) _promptTitle = CautionLineup.IsFreePassDue(pvc.transform) ? "Caution: you're the free pass"
                                         : RaceDirector.StageCaution ? $"End of Stage {RaceDirector.StagesDone}" : "Caution";
        if (mySlot >= 0)
        {
            // The columns as on the formation lap (FormationLanes.Column): even slots at -lateral, odd at +lateral.
            bool minusSide = (mySlot & 1) == 0;
            string line = infield == 0f ? "Your" : (infield < 0f) == minusSide ? "The inside" : "The outside";
            _promptText = partner != null ? $"{line} line, beside car #{CarNumberOf(partner.transform)}"
                                          : $"{line} line";
            return;
        }
        if (CautionLineup.WavedCarComingBy(pvc.transform, playerDist, lap)) { _promptText = "Stay low: a car is being waved by"; return; }
        if (RaceDirector.StageNote is string note) { _promptText = note; return; }
        if (ahead == null) { _promptText = "Hold your position"; return; }
        string who = paceCar != null ? "the safety car" : $"car #{CarNumberOf(ahead.transform)}";
        _promptText = gap > catchUpGap ? $"Close up behind {who}" : $"Hold station behind {who}";
    }

    // On the pit road past its exit line (PitLimiter's zone ends there), the stretch where the car rejoins the track.
    bool PastPitExitLine(TrackBuilder track)
    {
        if (track.track == null || !track.track.hasPitLane) return false;
        return track.NearestPitDistance(transform.position) >= track.track.PitExitLineDistance;
    }

    void UpdatePrompt(Vector2 myPos, Vector2 fwd)
    {
        if (_leader == null) { _showPrompt = false; return; }
        float fwdDist = Vector2.Dot((Vector2)_leader.position - myPos, fwd);
        string who = _leaderIsSafety ? "the safety car" : $"car #{_leaderNumber}";
        _showPrompt = true;
        _outOfPosition = fwdDist < -2f;
        _outOfPositionWho = who;
        if (fwdDist < -2f) { _promptTitle = "Out of position"; _promptText = $"Drop in behind {who}"; _promptColor = new Color(1f, 0.3f, 0.2f); }
        else if (fwdDist > catchUpGap) { _promptTitle = $"Pace lap, close up behind {who}"; _promptText = null; _promptColor = new Color(1f, 0.85f, 0.2f); }
        else { _promptTitle = $"Pace lap, stay behind {who}"; _promptText = null; _promptColor = new Color(0.55f, 1f, 0.55f); }
    }

    static int CarNumberOf(Transform t)
    {
        var label = t.GetComponent<DriverLabel>();
        if (label != null) return label.carNumber;
        var ai = t.GetComponent<NetworkedAICar>();
        if (ai != null) return ai.CarNumber.Value;
        var pl = t.GetComponent<NetworkedCarBindings>();
        if (pl != null) return pl.Number;
        return 0;
    }

    void OnGUI()
    {
        if (!_showPrompt) return;
        // Out of position is the design's boxed, flashing red warning; the other formation and caution prompts go
        // in the quest-box-style panel, the heading in the prompt's colour, with where the caution stands (pit
        // road open/closed, green next time by) on the same line: "Caution - Pit Road Closed".
        if (_outOfPosition) { OutOfPositionBox.Draw($"Drop in behind {_outOfPositionWho}"); return; }
        string status = FullCourseCaution.StatusLine;
        RacePromptBox.Draw(_promptTitle, _promptColor, _promptText, status, FullCourseCaution.StatusLineColour(status));
    }
}
