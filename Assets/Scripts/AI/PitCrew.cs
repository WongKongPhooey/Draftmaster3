using System.Collections;
using System.Collections.Generic;
using UnityEngine;

// A pit crew servicing one pit box. Five members wait on the wall side of the box; when the assigned car stops
// in the box the crew run out to their work stations, hold their gear for the duration of the stop, then walk
// back to standby. The four wheel men work ONE SIDE AT A TIME, the way a NASCAR stop runs: two to a corner on
// the side of the car FURTHEST FROM THE PADDOCK (a changer on the wheel, a carrier a step further out), and once
// those wheels are on they run round the car and do the paddock-side pair. That is right side first on an
// anti-clockwise oval and left side first at a clockwise track like Watkins Glen. The fueller stays at the left rear — that is where the
// filler is — and never changes sides. A sixth man — the sign man (PitCrewSignMan) — goes out earlier, on the
// car's APPROACH, and holds the stop/go board over the nose until the crew are done. The car's own pit logic (PitStopController for the AI, PlayerPitService for the human)
// calls SignalApproach/BeginService/EndService, and holds the car in the box until the crew report all four
// wheels on (PitCrewBox.TyresDone, via PitCrewBox.StopComplete) — so a stop lasts as long as both sides take,
// and the car never drives off with the crew still running round to the second pair.
//
// Boxes register themselves by box index (= a car's grid / qualifying position) so a pitting car can find its
// crew with no scene wiring. PitCrewSpawner builds the boxes from the shared PitLane geometry.

// Static lookup from box index -> crew box. Also supports a spatial nearest lookup for the human player, whose
// box index isn't always known to the service code.
public static class PitCrewRegistry
{
    static readonly Dictionary<int, PitCrewBox> _boxes = new();

    public static void Register(int boxIndex, PitCrewBox box) => _boxes[boxIndex] = box;
    // Only drops the slot if it still holds THIS box. Crews are rebuilt whenever the pit ladder changes, and the
    // replacement registers under the same index in the same frame the old one is Destroy()ed — whose OnDestroy
    // runs at the end of that frame. An unconditional Remove took the new crew out of the registry, so stops
    // found no crew: the car was serviced on the floor timer with the crew stood on the wall.
    public static void Unregister(int boxIndex, PitCrewBox box)
    {
        if (_boxes.TryGetValue(boxIndex, out var b) && (b == box || b == null)) _boxes.Remove(boxIndex);
    }

    public static PitCrewBox ForBox(int boxIndex) => _boxes.TryGetValue(boxIndex, out var b) && b != null ? b : null;

    public static PitCrewBox Nearest(Vector3 worldPos)
    {
        PitCrewBox best = null;
        float bestSq = float.MaxValue;
        foreach (var b in _boxes.Values)
        {
            if (b == null) continue;
            float sq = (b.transform.position - worldPos).sqrMagnitude;
            if (sq < bestSq) { bestSq = sq; best = b; }
        }
        return best;
    }
}

// One crew member. Walks (in its box's local space) between a standby spot on the pit wall and a work station at
// the car, animating a paper-doll walk cycle and showing its held gear (wheel / fuel can) while on the job.
public class PitCrewMember : MonoBehaviour
{
    [Tooltip("They run rather than stroll — a wheel man has both corners of one side to reach inside a single stop.")]
    public float moveSpeed = 4.2f;
    public float arriveRadius = 0.1f;
    public float frameRate = 10f;
    [Tooltip("Walk art faces -Y, so +90 lines the drawn facing up with the movement angle (same as PaddockWalker).")]
    public float spriteFacingOffsetDeg = 90f;
    public float turnRate = 720f;
    [Tooltip("Seconds at the car's corner before the held wheel disappears — the moment it 'goes on' the car: off with the old one, on with the new, five lug nuts. A wheel man fits two in a stop, one per side, and the stop waits for both. A fueller (and the sign man) keep what they are holding for the whole stop.")]
    public float wheelFitSeconds = 1.5f;
    [Tooltip("Turn to face the car on arrival instead of keeping the walk-in heading. The sign man does — he works facing the nose he is holding the board over.")]
    public bool faceCarWhenWorking;
    [Tooltip("Repair work: how far (m) either side of his spot along the car a man shuffles while he works a panel.")]
    public float repairShuffle = 0.35f;
    [Tooltip("Repair work: seconds he stays on one spot before shuffling to the next (random between x and y).")]
    public Vector2 repairPause = new(0.8f, 2.2f);
    [Tooltip("Repair work: shuffle speed as a fraction of moveSpeed — a step along the panel, not a run.")]
    public float repairShuffleSpeed = 0.3f;

    NPCLayeredAppearance _appearance;
    SpriteRenderer _itemRenderer;
    Vector3 _standbyLocal, _workLocal, _targetLocal;
    readonly List<Vector3> _path = new();   // waypoints to the current target (walks around the car)
    Vector3 _carCenterLocal;                // serviced car's footprint, box-local (axis-aligned approx)
    Vector2 _carHalf;
    bool _hasCar;
    bool _working;
    bool _keepsGear;    // holds the same thing all stop (fuel can, sign) rather than fitting it and letting go
    bool _gearSpent;    // the held wheel is on the car; empty-handed until restocked at standby
    float _workTimer;
    bool _repairing;        // working the bodywork of a parked car rather than a stop: no gear, faces the car
    bool _repairOnStation;  // reached his repair spot once — from here on he only shuffles along the panel
    Vector3 _repairAxisLocal;
    float _repairTimer;
    float _frameTimer;
    int _frame;

    public bool IsWorking => _working;
    // The wheel he carried out is on the car. His box waits on all four of these before sending the crew
    // round for the other side.
    public bool WheelFitted => _gearSpent;
    // Where (box-local) he is currently working — which side of the car that is, is the whole point here.
    public Vector3 WorkStation => _workLocal;
    // Out on a repair (PitCrewBox.BeginRepair) rather than a stop.
    public bool IsRepairing => _repairing;
    // Where (box-local) he waits on the wall between stops.
    public Vector3 StandbyLocal => _standbyLocal;

    public void Init(Vector3 standbyLocal, Vector3 workLocal, NPCLayeredAppearance appearance, SpriteRenderer itemRenderer, bool keepsGear)
    {
        _appearance = appearance;
        _itemRenderer = itemRenderer;
        _keepsGear = keepsGear;
        _standbyLocal = standbyLocal;
        _workLocal = workLocal;
        _targetLocal = standbyLocal;
        transform.localPosition = standbyLocal;
        ShowItem(true);   // crew always stand ready with their wheel / fuel can in hand
    }

    // Dress this member in the car's colours (CarColours' primary and secondary), as everyone over the wall
    // is on a real pit road. Paper-doll members take the uniform on the layers TeamUniform names; a member
    // still standing in for missing art is a plain blob, so the blob itself takes the primary.
    public void WearTeamColours(Color primary, Color secondary)
    {
        if (_appearance != null && _appearance.WearTeamColours(primary, secondary) > 0) return;

        // Not the gear — that is a wheel or a fuel can, and it lives on a child renderer.
        var body = GetComponent<SpriteRenderer>();
        if (body != null) body.color = primary;
    }

    // Where (box-local) this member works the current stop. The box calls this on BeginService with the
    // serviced car's ACTUAL corner positions, so the crew run to the car wherever it stopped in the box.
    public void SetWorkTarget(Vector3 workLocal) => _workLocal = workLocal;

    // The serviced car's footprint (box-local, axis-aligned — parked cars sit along the lane). Routes to
    // the far side detour around the nearer bumper instead of walking across the top of the car.
    public void SetCarRect(Vector3 centerLocal, Vector2 half)
    {
        _carCenterLocal = centerLocal;
        _carHalf = half;
        _hasCar = true;
    }

    // A repair rather than a stop: no gear in his hands, square to the car once he is at it, and shuffling
    // along `axisLocal` (box-local, the car's length) around his spot so he reads as working the panel in
    // front of him rather than stood there. SetWorking does the walking out and back.
    public void SetRepairing(bool repairing, Vector3 axisLocal = default)
    {
        _repairing = repairing;
        _repairOnStation = false;
        _repairTimer = 0f;
        axisLocal.z = 0f;
        _repairAxisLocal = axisLocal.sqrMagnitude > 1e-6f ? axisLocal.normalized : Vector3.up;
        _gearSpent = false;
        ShowItem(true);
    }

    public void SetWorking(bool working)
    {
        _working = working;
        if (!working) _repairOnStation = false;
        _targetLocal = working ? _workLocal : _standbyLocal;
        BuildPath(transform.localPosition, _targetLocal);
        if (working) _workTimer = 0f;
    }

    // Move a man who is already on the job to a NEW station without sending him back to the wall first: the
    // run round the car to the other side. `withFreshWheel` puts a wheel back in his hands on the way, or he
    // would arrive at the second corner empty-handed, having left the first one on the car.
    public void SendToStation(Vector3 workLocal, bool withFreshWheel)
    {
        _workLocal = workLocal;
        _targetLocal = workLocal;
        _working = true;
        _workTimer = 0f;
        if (withFreshWheel && !_keepsGear) _gearSpent = false;
        BuildPath(transform.localPosition, _targetLocal);
        ShowItem(!_gearSpent);
    }

    // Straight line unless it would cross the car: then walk to the nearer bumper line on THIS side,
    // across past the bumper, and down the far side — an L/U route around the footprint's edge.
    void BuildPath(Vector3 from, Vector3 to)
    {
        _path.Clear();
        if (_hasCar && SegmentCrossesCar(from, to))
        {
            const float endMargin = 0.7f;
            float top = _carCenterLocal.y + _carHalf.y + endMargin;
            float bot = _carCenterLocal.y - _carHalf.y - endMargin;
            // Round whichever bumper makes the shorter total detour.
            float costTop = Mathf.Abs(from.y - top) + Mathf.Abs(to.y - top);
            float costBot = Mathf.Abs(from.y - bot) + Mathf.Abs(to.y - bot);
            float endY = costTop <= costBot ? top : bot;
            _path.Add(new Vector3(from.x, endY, 0f));
            _path.Add(new Vector3(to.x, endY, 0f));
        }
        _path.Add(to);
    }

    // 2D segment vs the car's AABB (slab test). Endpoints sit at the stations beside the car — outside
    // the rect because its half-width is kept under the station lateral.
    bool SegmentCrossesCar(Vector3 a, Vector3 b)
    {
        Vector2 min = new(_carCenterLocal.x - _carHalf.x, _carCenterLocal.y - _carHalf.y);
        Vector2 max = new(_carCenterLocal.x + _carHalf.x, _carCenterLocal.y + _carHalf.y);
        Vector2 d = new(b.x - a.x, b.y - a.y);
        Vector2 p = new(a.x, a.y);
        float t0 = 0f, t1 = 1f;
        for (int axis = 0; axis < 2; axis++)
        {
            float da = axis == 0 ? d.x : d.y;
            float pa = axis == 0 ? p.x : p.y;
            float mn = axis == 0 ? min.x : min.y;
            float mx = axis == 0 ? max.x : max.y;
            if (Mathf.Abs(da) < 1e-6f)
            {
                if (pa < mn || pa > mx) return false;
            }
            else
            {
                float ta = (mn - pa) / da, tb = (mx - pa) / da;
                if (ta > tb) (ta, tb) = (tb, ta);
                t0 = Mathf.Max(t0, ta);
                t1 = Mathf.Min(t1, tb);
                if (t0 > t1) return false;
            }
        }
        return true;
    }

    void Update() => Step(Time.deltaTime);

    // The whole tick, taking its own delta so it can be driven a frame at a time from a test.
    public void Step(float dt)
    {
        Vector3 cur = transform.localPosition;
        Vector3 target = _path.Count > 0 ? _path[0] : _targetLocal;
        Vector3 to = target - cur;
        to.z = 0f;
        float dist = to.magnitude;

        if (dist > arriveRadius)
        {
            Vector3 dir = to / dist;
            // Never step past the station: at a long frame (or a coarse test delta) a crew running at
            // moveSpeed can overshoot by more than arriveRadius and hop back and forth over it forever.
            // Shuffling along the panel on a repair is a step sideways, still square to the car — not a turn
            // and a run.
            bool shuffling = _repairing && _working && _repairOnStation;
            float speed = shuffling ? moveSpeed * Mathf.Clamp01(repairShuffleSpeed) : moveSpeed;
            transform.localPosition = cur + dir * Mathf.Min(speed * dt, dist);
            if (shuffling && _hasCar) FaceLocal(_carCenterLocal - transform.localPosition, dt);
            else FaceLocal(dir, dt);
            Animate(dt);
            ShowItem(!_gearSpent);       // carry the wheel to the car; run back empty-handed after fitting it
        }
        else if (_path.Count > 0)
        {
            _path.RemoveAt(0);           // waypoint reached — head for the next leg
        }
        else
        {
            transform.localPosition = new Vector3(_targetLocal.x, _targetLocal.y, cur.z);
            _frame = 0;
            _appearance?.SetFrame(0);

            if (_working)
            {
                // Standing at the station, the walk-in heading is meaningless — the sign man in particular
                // has to be square to the car, because what he is holding points where he is looking.
                if ((faceCarWhenWorking || _repairing) && _hasCar) FaceLocal(_carCenterLocal - transform.localPosition, dt);

                // On a repair, keep moving along the panel: a beat on one spot, then a step to another near
                // his station. The station itself never changes, so he can't wander off down the car.
                if (_repairing)
                {
                    _repairOnStation = true;
                    _repairTimer -= dt;
                    if (_repairTimer <= 0f)
                    {
                        float lo = Mathf.Max(0.05f, Mathf.Min(repairPause.x, repairPause.y));
                        float hi = Mathf.Max(lo, Mathf.Max(repairPause.x, repairPause.y));
                        _repairTimer = Random.Range(lo, hi);
                        _targetLocal = _workLocal + _repairAxisLocal * Random.Range(-repairShuffle, repairShuffle);
                        BuildPath(transform.localPosition, _targetLocal);
                    }
                }

                // At the corner: the wheel goes on after a beat and the held one disappears.
                _workTimer += dt;
                if (!_keepsGear && !_repairing && !_gearSpent && _workTimer >= wheelFitSeconds) _gearSpent = true;
            }
            else
            {
                _gearSpent = false;      // back at standby: restocked with a fresh wheel
            }
            ShowItem(!_gearSpent);
        }
    }

    void FaceLocal(Vector3 dir, float dt)
    {
        if (dir.sqrMagnitude < 0.0001f) return;
        // Members live under a rotated box; rotate them in local space so facing reads in the box frame.
        float ang = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg + spriteFacingOffsetDeg;
        float z = Mathf.MoveTowardsAngle(transform.localEulerAngles.z, ang, turnRate * dt);
        transform.localRotation = Quaternion.Euler(0f, 0f, z);
    }

    void Animate(float dt)
    {
        if (_appearance == null || _appearance.FrameCount == 0) return;
        _frameTimer += dt;
        float step = 1f / Mathf.Max(0.01f, frameRate);
        while (_frameTimer >= step)
        {
            _frameTimer -= step;
            _frame++;
            _appearance.SetFrame(_frame);
        }
    }

    void ShowItem(bool show)
    {
        // A wheel or a fuel can has no part in straightening bodywork.
        if (_itemRenderer != null) _itemRenderer.enabled = show && !_repairing;
    }
}

// A pit box's crew. Owns its members and toggles them between standby and work on BeginService/EndService.
// Members are added in station order: 4 wheel men (front changer, rear changer, front carrier, rear carrier),
// then the fueller — BeginService relies on that order to put a pair on each corner of whichever side is being
// worked. A stop runs the NASCAR way rather than four corners at once: the wheels furthest from the paddock first,
// and the moment those are on, the four wheel men run round the car for the pair on the paddock side. The sign man is held
// separately because he does not keep their timing: he leaves the wall on SignalApproach, before the car is
// even stopped, and stays out a beat past EndService with the board up.
public class PitCrewBox : MonoBehaviour
{
    [Tooltip("Half the car length the wheel stations straddle (m). Set by PitCrewSpawner.")]
    public float wheelLongitudinal = 1.8f;
    [Tooltip("Lateral offset (m) of a wheel station from the car centre. Set by PitCrewSpawner.")]
    public float wheelLateral = 1.2f;
    [Tooltip("How far behind the rear wheel station the fueller stands (m).")]
    public float fuellerBehind = 1.0f;
    [Tooltip("How far ahead of the front wheel station the sign man stands (m) — clear of the nose, holding the board back over it.")]
    public float signStandoff = 1.9f;
    [Tooltip("How far off the car's centreline the sign man stands, as a signed fraction of the wheel station lateral (the spawner signs it with the crew's wall side). He is in front of the car, not in front of the driver.")]
    public float signLateralFrac = 0.6f;

    [Tooltip("Work the wheels furthest from the paddock first and then send the crew round for the pair on the paddock side, the way a NASCAR stop runs. Off = one man on each of the four corners, all at once.")]
    public bool oneSideAtATime = true;
    [Tooltip("Which side of the box the paddock is on, in the box's own X: -1 = left of the lane as the cars drive it (an anti-clockwise oval), +1 = right of it (a clockwise track such as Watkins Glen). The crew open a stop on the other side. Set by PitCrewSpawner.")]
    public float paddockSide = -1f;
    [Tooltip("Gap (m) along the car between the two men on one corner: the changer on the wheel and the carrier a step further out towards the bumper.")]
    public float carrierOffset = 0.7f;
    [Tooltip("Send the crew round for the second side after this long (s) even if a wheel man never got his wheel on, so one member who cannot reach his corner can't strand the stop on one side. Kept clear of a slow but healthy first side: a run out from the far wall plus a wheel change is ~4 s.")]
    public float sideChangeTimeout = 6f;

    [Tooltip("Repair work: how far (m) in front of the nose the fifth man works, clear of the bodywork.")]
    public float repairNoseStandoff = 0.9f;

    [Tooltip("How often (s) the crew check who is racing out of their box once they are dressed, and change kit when the box changes hands — the next championship's field taking over pit road.")]
    public float redressInterval = 0.5f;
    [Tooltip("Give up on an announced arrival after this long (s) and put the board back up. A car that called the box and then wrecked, pitted through, or ran out of race must not leave a man standing in the lane holding a sign forever.")]
    public float approachTimeout = 30f;

    // Members 0..3 are the wheel men (two to a corner); member 4 is the fueller, who works one place all stop.
    const int WheelMen = 4;

    int _boxIndex = -1;
    readonly List<PitCrewMember> _members = new();
    PitCrewSignMan _signMan;
    Transform _servicingCar;
    bool _approaching;
    float _approachExpires;
    bool _dressed;
    Color _primary = Color.white, _secondary = Color.white;
    bool _servicing;         // a stop is running (true even for a stop with no car handed over)
    bool _onSecondSide;      // the first pair of wheels is on and the crew have gone round
    bool _leftFirst;         // this stop opened on the car's left: the paddock is on its right
    float _sideTimer;
    readonly Vector3[] _firstStations = new Vector3[WheelMen];    // the side away from the paddock
    readonly Vector3[] _secondStations = new Vector3[WheelMen];   // the paddock side
    bool _repairing;         // the crew are out round a parked car straightening it (PitCrewRepair)
    bool _onBodywork;        // the tyres are on and the wheel men are straightening the car (PitBodyRepair)
    Vector3 _fuellerLocal;   // this stop's fuel station (box-local): the car's left rear

    public bool IsServicing => _servicingCar != null;
    public bool IsSignDown => _signMan != null && _signMan.IsDown;
    public int BoxIndex => _boxIndex;
    // The crew have finished the side away from the paddock and gone round for the other pair.
    public bool OnSecondSide => _onSecondSide;
    // The wheel men are on the car's LEFT-hand wheels, whichever half of the stop that is at this track.
    public bool WorkingLeftSide => _servicing && oneSideAtATime && _leftFirst != _onSecondSide;
    // A stop is running and all four wheels are on: the first pair, then the second pair after the
    // run round the car (or all four corners at once with the sequence off). The car may leave.
    public bool TyresDone => _servicing && (_onBodywork || ((!oneSideAtATime || _onSecondSide) && AllWheelsFitted));
    // The crew are out round a parked car working on its bodywork.
    public bool IsRepairing => _repairing;

    // ---- The player as the fueller (PitFuelMan) ----
    // The player has taken this box's fuel can: the crew's own fueller stands aside (hidden) for as long as they
    // have it, and is back on the wall - or straight out to the car, if a stop is on - the moment they give it
    // back. He is still handed his station on every stop, so he knows where to go if that happens mid-stop.
    public bool PlayerFuels { get; private set; }

    public void SetPlayerFueller(bool on)
    {
        PlayerFuels = on;
        var m = Fueller;
        if (m != null && m.gameObject.activeSelf == on) m.gameObject.SetActive(!on);
    }

    // The crew's own fueller (member 4), or null on a box built without one.
    public PitCrewMember Fueller => _members.Count > WheelMen ? _members[WheelMen] : null;

    // Where the fueller waits on the wall (world), for the player to start from. The box's centre without one.
    public Vector3 FuellerStandby
    {
        get
        {
            var m = Fueller;
            return m != null ? transform.TransformPoint(m.StandbyLocal) : transform.position;
        }
    }

    // A stop is on: the fuel station at the serviced car's left rear (world), behind the rear wheel by
    // fuellerBehind - where the filler is, and where the fueller works the whole stop.
    public bool HasFuelStation => _servicing;
    public Vector3 FuelStation => transform.TransformPoint(_fuellerLocal);

    public void Configure(int boxIndex)
    {
        _boxIndex = boxIndex;
        PitCrewRegistry.Register(boxIndex, this);
    }

    public void AddMember(PitCrewMember m)
    {
        if (m == null) return;
        _members.Add(m);
        if (_dressed) m.WearTeamColours(_primary, _secondary);   // a late arrival still wears the kit
    }

    public void SetSignMan(PitCrewSignMan man)
    {
        _signMan = man;
        if (_dressed && _signMan != null) _signMan.WearTeamColours(_primary, _secondary);
    }

    void Start() => StartCoroutine(DressCrew());

    // The crew wear their car's colours, like the pit box stand behind them: five people in the same kit is
    // what says whose stop this is when the field is all in the lane at once. The car is not there yet when
    // the box is built, so keep asking until it is (PitBoxCars answers everyone from one shared scan).
    //
    // And keep asking after that. A weekend hands pit road from one championship to the next inside one
    // scene, and when the next field needs the same number of boxes the crews are not rebuilt — so a box
    // that dressed once and stopped looking stood the Cup car's crew in the trucks' colours. Whoever is in
    // the box now is who they wear.
    //
    // If nothing ever claims the box, the crew keep the outfit they rolled — a paddock face in their own
    // clothes reads better than five people washed the fallback grey.
    IEnumerator DressCrew()
    {
        GameObject dressedFor = null;
        var wait = new WaitForSeconds(Mathf.Max(0.05f, redressInterval));
        while (true)
        {
            var car = PitBoxCars.Car(_boxIndex);
            if (car != null && car != dressedFor)
            {
                dressedFor = car;
                CarColours.For(car, out _primary, out _secondary);
                _dressed = true;
                for (int i = 0; i < _members.Count; i++)
                    if (_members[i] != null) _members[i].WearTeamColours(_primary, _secondary);
                if (_signMan != null) _signMan.WearTeamColours(_primary, _secondary);
            }
            // Fast until the first car turns up, so the crew are in kit by the time anyone looks at them.
            if (dressedFor == null) yield return null;
            else yield return wait;
        }
    }

    // The car has committed to this box and is coming down the lane. Only the sign man moves: he walks out
    // ahead of the box and puts the board down over the spot the nose is going to stop on, which is the whole
    // point of him. The rest of the crew stay on the wall until there is a car to work on.
    //
    // Idempotent — the pit logic shouts this every frame of the run-in, and re-sending the man would restart
    // his walk each time.
    public void SignalApproach(Transform car)
    {
        if (_approaching || _servicingCar != null || _signMan == null) return;
        _approaching = true;
        _approachExpires = Time.time + Mathf.Max(0f, approachTimeout);

        // No car to measure yet, so he sets up on the box's own nominal car: centred on the box, facing back
        // down it. BeginService moves him the last half-metre onto wherever the car actually stopped.
        _signMan.SetCarRect(Vector3.zero, NominalCarHalf);
        _signMan.SetWorkTarget(NominalSignStation);
        _signMan.Lower();
    }

    // Half-extents (box-local) of a car parked square in the box: the footprint the crew route around.
    // Half-width stays just inside the wheel stations so those remain reachable endpoints; half-length runs
    // a touch past them, roughly the bodywork.
    Vector2 NominalCarHalf => new(Mathf.Max(0.4f, wheelLateral - 0.15f), wheelLongitudinal + 0.4f);

    // Where the sign man stands for a car parked square in the box (box-local: +Y is up the lane = car
    // forward, +X the wall side the crew work from).
    Vector3 NominalSignStation => new(wheelLateral * signLateralFrac, wheelLongitudinal + signStandoff, 0f);

    // The crew go out to a parked, damaged car and stay round it for as long as the repair runs: one man on
    // each corner and one at the nose, square to the car, with nothing in their hands, each shuffling along
    // the panel in front of him. Unlike a stop there is no sequence — nobody changes sides and nothing is
    // fitted — because the job is minutes of bodywork, not a set of tyres. The sign man stays on the wall:
    // nobody is going anywhere.
    //
    // Calling it again re-measures the car (a second tow lands it somewhere new). A stop takes priority —
    // the crew will not walk off a car mid-stop to start on another — so this returns false while one runs.
    public bool BeginRepair(Transform car)
    {
        if (car == null || _servicing) return false;
        _repairing = true;

        CarAxes(car, out Vector3 fwd, out Vector3 side);
        Vector3 origin = car.position;
        Vector3 f = fwd * wheelLongitudinal;
        Vector3 r = side * wheelLateral;

        Vector3 carLocal = ToBoxLocal(origin);
        var carHalf = NominalCarHalf;
        // The way each man shuffles along his panel, box-local: down the car's length for the four on its
        // sides, across it for the man at the nose.
        Vector3 alongLocal = transform.InverseTransformDirection(fwd);
        Vector3 acrossLocal = transform.InverseTransformDirection(side);

        for (int i = 0; i < _members.Count; i++)
        {
            var m = _members[i];
            if (m == null) continue;
            Vector3 station = i switch
            {
                < WheelMen => origin + Corner(i, f, r),
                WheelMen => origin + fwd * (wheelLongitudinal + repairNoseStandoff),   // the nose
                _ => origin - fwd * (wheelLongitudinal + repairNoseStandoff),          // anyone else: the tail
            };
            m.SetCarRect(carLocal, carHalf);
            m.SetWorkTarget(ToBoxLocal(station));
            m.SetRepairing(true, i < WheelMen ? alongLocal : acrossLocal);
            m.SetWorking(true);
        }
        return true;
    }

    // Which corner of a car being straightened wheel man `i` takes, off its centre: right front, right rear, left front,
    // left rear.
    static Vector3 Corner(int i, Vector3 halfLength, Vector3 side) =>
        (i % 2 == 0 ? halfLength : -halfLength) + (i < 2 ? side : -side);

    // Mid-stop, with the tyres on: the four wheel men take a corner each and beat the bodywork out, the way they do on a
    // towed-in car (BeginRepair), until EndService sends the car. The stop is still running - the fueller stays on his
    // can and the board stays down.
    public void BeginBodywork(Transform car)
    {
        if (!_servicing || _onBodywork || car == null) return;
        _onBodywork = true;

        CarAxes(car, out Vector3 fwd, out Vector3 side);
        Vector3 alongLocal = transform.InverseTransformDirection(fwd);
        for (int i = 0; i < _members.Count && i < WheelMen; i++)
        {
            var m = _members[i];
            if (m == null) continue;
            m.SetWorkTarget(ToBoxLocal(car.position + Corner(i, fwd * wheelLongitudinal, side * wheelLateral)));
            m.SetRepairing(true, alongLocal);
            m.SetWorking(true);
        }
    }

    // Back from the panels to being a stop's crew.
    void EndBodywork()
    {
        if (!_onBodywork) return;
        _onBodywork = false;
        for (int i = 0; i < _members.Count && i < WheelMen; i++) _members[i]?.SetRepairing(false);
    }

    // The repair is done, or the driver has got back in: the crew walk back to the wall and pick their
    // gear back up. Does nothing unless a repair is what they were out for, so it can never cut a stop short.
    public void EndRepair()
    {
        if (!_repairing) return;
        _repairing = false;
        for (int i = 0; i < _members.Count; i++)
        {
            if (_members[i] == null) continue;
            _members[i].SetRepairing(false);
            _members[i].SetWorking(false);
        }
    }

    public void BeginService(Transform car)
    {
        // A stop overrides a repair: same men, back to their stop jobs and their gear.
        if (_repairing)
        {
            _repairing = false;
            for (int i = 0; i < _members.Count; i++) _members[i]?.SetRepairing(false);
        }
        EndBodywork();

        _servicingCar = car;
        _approaching = false;
        _servicing = true;
        _onSecondSide = false;
        _sideTimer = 0f;

        // Measure both sides off the serviced car's ACTUAL pose, so the crew run to the car wherever it
        // stopped in the box rather than to a fixed spot. With no car handed over, fall back to one parked
        // square in the box: nose up the lane, right-hand side towards the box's own +X.
        bool haveCar = car != null;
        Vector3 origin = haveCar ? car.position : transform.position;
        Vector3 fwd = transform.up, side = transform.right;
        if (haveCar) CarAxes(car, out fwd, out side);

        Vector3 f = fwd * wheelLongitudinal;
        Vector3 r = side * wheelLateral;
        Vector3 step = fwd * carrierOffset;
        // The side away from the paddock is worked first. Read off the car's own right, so a car that stopped
        // facing the wrong way still has its far side done first.
        _leftFirst = Vector3.Dot(side, transform.right * paddockSide) > 0f;
        Vector3 away = _leftFirst ? -r : r;
        FillStations(_firstStations, origin, f, away, step);
        FillStations(_secondStations, origin, f, -away, step);

        // Publish the car's footprint so members route around the bumpers instead of over the roof — which
        // is what makes the change of sides a run around the nose or the tail. Half-width sits just inside
        // the wheel stations (they must stay reachable endpoints); half-length a touch beyond them, roughly
        // the bodywork.
        Vector3 carLocal = ToBoxLocal(origin);
        var carHalf = NominalCarHalf;

        // The filler is on the left rear, so that is where the fueller works for the whole stop.
        Vector3 fuellerStation = ToBoxLocal(origin - f - fwd * fuellerBehind - r);
        _fuellerLocal = fuellerStation;

        for (int i = 0; i < _members.Count; i++)
        {
            if (_members[i] == null) continue;
            _members[i].SetCarRect(carLocal, carHalf);
            if (i < WheelMen)
                // One side first, two men to a corner. With the sequence turned off, the old layout:
                // one man on each of the four corners, all of them at once.
                _members[i].SetWorkTarget(oneSideAtATime ? _firstStations[i]
                                                         : i < 2 ? _firstStations[i] : _secondStations[i - 2]);
            else if (i == WheelMen)
                _members[i].SetWorkTarget(fuellerStation);
        }

        // The sign man was already out on the nominal box; nudge him onto the real nose so the board
        // sits over the car that actually turned up rather than the one the box was drawn for.
        if (haveCar && _signMan != null)
        {
            // Same lateral sense as the nominal station: + is the car's right-hand side (box +X).
            Vector3 signLocal = ToBoxLocal(
                car.position + fwd * (wheelLongitudinal + signStandoff) + side * (wheelLateral * signLateralFrac));
            _signMan.SetCarRect(carLocal, carHalf);
            _signMan.SetWorkTarget(signLocal);
        }

        for (int i = 0; i < _members.Count; i++) _members[i]?.SetWorking(true);
        // A stop nobody announced (a car that crawled in without calling ahead) still gets its board down.
        _signMan?.Lower();
    }

    // Which way a car is actually pointing, and its right-hand side, in world space.
    //
    // NOT transform.right. The racing cars are drawn nose-left and carry angleOffsetDeg 180, so their local
    // +X is the TAIL — reading it as forward sent the sign man to hold his board over the boot, and turned
    // the whole crew round with him: wheel men starting on the left, the fueller at the right front. The
    // heading is read back the same way the car's own controller writes it. A bare transform with neither
    // controller on it (a test rig) is taken as nose along +X.
    public static void CarAxes(Transform car, out Vector3 forward, out Vector3 right)
    {
        bool facesUp = false;
        float offset = 0f;
        var pvc = car.GetComponent<PlayerVehicleController>();
        var spline = car.GetComponent<SplineDriver>();
        if (pvc != null && (pvc.enabled || spline == null)) { facesUp = pvc.spriteFacesUp; offset = pvc.angleOffsetDeg; }
        else if (spline != null) { facesUp = spline.spriteFacesUp; offset = spline.angleOffsetDeg; }

        float heading = (car.eulerAngles.z + (facesUp ? 90f : 0f) - offset) * Mathf.Deg2Rad;
        forward = new Vector3(Mathf.Cos(heading), Mathf.Sin(heading), 0f);
        right = new Vector3(forward.y, -forward.x, 0f);   // a quarter turn clockwise of forward
    }

    // The four wheel men on ONE side of the car, in member order: the front and rear changers on the wheels
    // themselves, then their two carriers a step further out towards the bumpers, so a pair sharing a corner
    // don't stand in the same place. `side` is the lateral out to the side being worked.
    void FillStations(Vector3[] into, Vector3 origin, Vector3 halfLength, Vector3 side, Vector3 step)
    {
        into[0] = ToBoxLocal(origin + halfLength + side);
        into[1] = ToBoxLocal(origin - halfLength + side);
        into[2] = ToBoxLocal(origin + halfLength + side + step);
        into[3] = ToBoxLocal(origin - halfLength + side - step);
    }

    // Members walk in the box's local frame, and they are flat, so drop the depth on the way in.
    Vector3 ToBoxLocal(Vector3 world)
    {
        Vector3 local = transform.InverseTransformPoint(world);
        local.z = 0f;
        return local;
    }

    public void EndService()
    {
        _servicingCar = null;
        _approaching = false;
        _servicing = false;
        _onSecondSide = false;
        _sideTimer = 0f;
        EndBodywork();
        for (int i = 0; i < _members.Count; i++) _members[i]?.SetWorking(false);
        _signMan?.Raise();   // board up = GO; he holds it there a beat before following them back
    }

    void Update()
    {
        if (_servicing) StepService(Time.deltaTime);

        // The car that announced itself never arrived. Put the board up rather than leave a man in the lane.
        if (!_approaching || _servicingCar != null || Time.time < _approachExpires) return;
        _approaching = false;
        _signMan?.Raise();
    }

    // Half way through a stop the first pair of wheels is on, and the four wheel men run round the car for the
    // paddock-side pair, each picking a fresh wheel out of the pit box on the way. The hand-off is driven by the
    // men themselves rather than a clock, so it happens when the first side is genuinely finished at whatever
    // pace they are moving; sideChangeTimeout is only the backstop for one who never reaches his corner.
    // Takes its own delta so a test can drive it a frame at a time.
    public void StepService(float dt)
    {
        if (!oneSideAtATime || _onSecondSide || _onBodywork) return;
        _sideTimer += dt;
        if (!AllWheelsFitted && _sideTimer < sideChangeTimeout) return;

        _onSecondSide = true;
        for (int i = 0; i < _members.Count && i < WheelMen; i++)
            _members[i]?.SendToStation(_secondStations[i], withFreshWheel: true);
    }

    // Every wheel man has left the wheel he carried out on the car — on the first side, before the crew go
    // round. Sending them round hands each a fresh wheel, so the same test then reads the second side.
    bool AllWheelsFitted
    {
        get
        {
            for (int i = 0; i < _members.Count && i < WheelMen; i++)
                if (_members[i] != null && !_members[i].WheelFitted) return false;
            return true;
        }
    }

    // Whether a stop that has been running `elapsed` seconds is finished and the car may go: at least
    // `minSeconds` (fuel, the stop's own floor) AND all four tyres on. The tyres are the crew's — the car waits
    // while they run round for the second pair — unless there is no crew to wait for (a scene without a
    // pit crew), or they have overrun `minSeconds` by `crewWaitSeconds`, the backstop for a crew that cannot
    // finish (a man who never reaches his corner, a box that is not being ticked). Used by every stop: the
    // AI's (PitStopController) and the player's (PlayerPitService).
    public static bool StopComplete(PitCrewBox crew, float elapsed, float minSeconds, float crewWaitSeconds)
    {
        if (elapsed < minSeconds) return false;
        if (crew == null || !crew._servicing) return true;
        return crew.TyresDone || elapsed >= minSeconds + Mathf.Max(0f, crewWaitSeconds);
    }

    void OnDestroy()
    {
        if (_boxIndex >= 0) PitCrewRegistry.Unregister(_boxIndex, this);
    }
}
