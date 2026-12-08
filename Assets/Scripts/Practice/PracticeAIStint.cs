using UnityEngine;

// Practice-session brain for one AI car: park in the assigned pit box, wait to be released by the
// PracticeDirector, drive out for a stint of N laps, then pit in and park again. Mirrors
// PitStopController's pit-entry mechanics (commit to the lane at the entry node, stop at the
// car's own box) but parks indefinitely instead of servicing and rejoining.
[RequireComponent(typeof(SplineDriver))]
public class PracticeAIStint : MonoBehaviour
{
    [Tooltip("Commit to the pit lane when within this distance (m) of the pit-entry node.")]
    public float pitEntryWindow = 25f;
    [Tooltip("Braking rate (m/s^2) for the run-in to pit road: the car is capped at the speed it can still slow to the pit limit from by the entry node.")]
    public float pitApproachDecel = 7f;
    [Tooltip("How far (m) before the entry node the car starts drifting across to the pit lane's side of the track.")]
    public float pitApproachLeadM = 200f;
    [Tooltip("Lateral speed (m/s) for moving between the parked box lane (PitLane.ParkLateral, wall side) and the pit-lane centerline. Cars DRIVE the centerline so they clear the parked file; they only cut to the box lane at their own box.")]
    public float laneChangeRate = 3f;
    [Tooltip("Braking rate (m/s^2) used to size the approach to the box, so the car arrives AT its box instead of sailing through it.")]
    public float boxApproachDecel = 5f;
    [Tooltip("Speed (mph) the car keeps creeping at over the last few metres into the box.")]
    public float boxCrawlMph = 5f;
    [Tooltip("Shortest run-in (m) over which the car may cut from the centerline to the box lane.")]
    public float minCutWindow = 12f;

    public enum State { Parked, Leaving, OnTrack, HeadingToPit, PittingIn }
    State _state = State.Parked;

    SplineDriver _spline;
    AIRacingBehaviour _ai;
    PlayerVehicleController _pvc;   // dynamic-AI motion model; null on kinematic cars
    PracticeDirector _director;

    int _lapsToRun;
    int _lapsDone;
    float _prevDist;
    bool _hasPrev;

    public State CurrentState => _state;
    public bool IsParked => _state == State.Parked;
    // Runs this car has been sent out on this session.
    public int RunsStarted { get; private set; }
    // Lap length (m) of the track this car runs, 0 before it is bound.
    public float LapMetres => _spline != null ? _spline.TrackLength : 0f;

    // Set by the director: earliest time this car may be sent out again.
    [HideInInspector] public float nextReleaseTime;

    void Awake()
    {
        _spline = GetComponent<SplineDriver>();
        _pvc = GetComponent<PlayerVehicleController>();
    }

    void Start()
    {
        // AIRacingBehaviour is added by AIDriverBinding.Apply() during spawn; grab it now and keep the
        // racing brain off while parked so it doesn't fight the pit hold.
        _ai = GetComponent<AIRacingBehaviour>();
        if (_ai != null) _ai.enabled = false;
    }

    void OnDisable()
    {
        if (_spline != null) _spline.LetGo(Draftmaster.Sim.AISystem.Practice);
    }

    public void Bind(PracticeDirector director) { _director = director; }

    // Which pit box this car parks in. The field parks in the box its grid slot owns; the player's car, brought
    // in by the AI at the end of a session (SessionEndPitIn), parks in the box the player was given.
    [HideInInspector] public int boxOverride = -1;
    int BoxIndex => boxOverride >= 0 ? boxOverride : _spline.qualifyingPosition;

    // The session clock has run out: whatever lap this car is on is its last. A car still leaving its box runs
    // one lap and comes in.
    public void EndAfterThisLap()
    {
        if (_state == State.Leaving || _state == State.OnTrack)
            _lapsToRun = Mathf.Min(_lapsToRun, _lapsDone + 1);
    }

    // Bring this car straight in from wherever it is: on track it heads for pit entry, on pit road it rolls on
    // to its box. Used for the player's car at the end of a session, handed to the AI at the line.
    public void DriveIn()
    {
        _lapsToRun = 0;
        _spline.parkedHold = false;
        _spline.pitStopHold = false;
        _spline.pitParkDistance = -1f;
        _state = PitRoad.IsDrivingDown(_spline) ? State.PittingIn : State.HeadingToPit;
    }

    // Out on a run: left its box and not yet parked back in it.
    public bool OutOnRun => _state != State.Parked;
    // Whether this is the player's own car, brought in by the AI at the end of a session (SessionEndPitIn).
    public bool BringingPlayerIn => boxOverride >= 0;
    // Distance (m) down the pit lane of the centre of this car's box; -1 without a box ladder.
    public float BoxCentre => PitLane.Configured && _spline.PitLength > 0f
        ? PitLane.BoxDistance(BoxIndex, _spline.PitLength) : -1f;

    // Stopped out on the circuit and fetched by the tow truck (AIRetirement, practice and qualifying): put straight
    // into the box and parked, the run over. The crew then have it for `repairSeconds` on top of the usual rest
    // before the director may send it out again. False, leaving the car where it is, without a box to put it in.
    public bool TowToBox(float repairSeconds)
    {
        float box = BoxCentre;
        if (box < 0f) return false;
        if (_ai == null) _ai = GetComponent<AIRacingBehaviour>();
        if (_ai != null) _ai.enabled = false;
        _spline.ClearPitApproach();
        _spline.HandTacticalOffset(Draftmaster.Sim.AISystem.Practice, 0f);
        _spline.SnapToPitBox(box, PitLane.ParkLateral);
        _lapsToRun = 0;
        _hasPrev = false;
        _state = State.Parked;
        _director?.OnStintParked(this);
        nextReleaseTime = Mathf.Max(nextReleaseTime, Time.time) + Mathf.Max(0f, repairSeconds);
        return true;
    }

    public void Release(int laps)
    {
        if (_state != State.Parked) return;
        _lapsToRun = Mathf.Max(1, laps);
        _lapsDone = 0;
        RunsStarted++;
        _hasPrev = false;
        _spline.parkedHold = false;
        _spline.pitParkDistance = -1f;   // release the box stop line, else SplineDriver re-pins the car
        _spline.SetSpeedLimit(Draftmaster.Sim.AISystem.Practice, 200f);    // drop the approach cap so the car can run the lane out
        _spline.pitStopHold = false;
        _state = State.Leaving;
    }

    float ActualSpeedMps => _pvc != null && _pvc.enabled ? _pvc.SpeedMps : _spline.speed;

    // Lateral of a pit-road lane (Draftmaster.Sim.PitLanes): 0 on a road too narrow for two.
    float PitRoadLane(int lane) =>
        _spline.track != null ? Draftmaster.Sim.PitLanes.Lateral(lane, _spline.track.PitDrivingWidth, PitLane.ParkLateral) : 0f;

    void FixedUpdate()
    {
        if (_spline == null || _spline.TrackLength <= 0f) return;

        switch (_state)
        {
            case State.Leaving:
                // SplineDriver drives the pit lane at the pit limit and auto-merges onto the main spline.
                // Pull off the box lane first, so the run down the lane clears the cars still parked in the boxes
                // ahead - into the far lane of a two-lane pit road (Draftmaster.Sim.PitLanes), clear of cars braking
                // down the box-side lane for their boxes; the middle of a one-lane road.
                if (PitRoad.IsDrivingDown(_spline))
                {
                    float outLat = PitRoadLane(Draftmaster.Sim.PitLanes.FarSide);
                    _spline.lateralOffset = Mathf.MoveTowards(_spline.lateralOffset, outLat, laneChangeRate * Time.fixedDeltaTime);
                }
                else
                {
                    if (_ai == null) _ai = GetComponent<AIRacingBehaviour>();
                    if (_ai != null) _ai.enabled = true;
                    _spline.LetGo(Draftmaster.Sim.AISystem.Practice);
                    _hasPrev = false;
                    _state = State.OnTrack;
                }
                break;

            case State.OnTrack:
            {
                // Count start/finish crossings by the distance wrap.
                float d = _spline.DistanceOnTrack;
                if (_hasPrev && _prevDist - d > _spline.TrackLength * 0.5f) _lapsDone++;
                _prevDist = d;
                _hasPrev = true;
                if (_lapsDone >= _lapsToRun) _state = State.HeadingToPit;
                break;
            }

            case State.HeadingToPit:
                if (!PitRoad.IsDrivingDown(_spline))
                {
                    _spline.LetGo(Draftmaster.Sim.AISystem.Practice);
                    var tb = _spline.track;
                    if (tb != null && tb.track != null)
                    {
                        float gap = tb.track.PitEntryDistanceOnLap - _spline.DistanceOnTrack;
                        if (gap < 0f) gap += _spline.TrackLength;
                        if (gap < pitEntryWindow) _spline.usePitLane = true;
                        _spline.ApproachPitEntry(pitApproachDecel, pitApproachLeadM);
                    }
                }
                else
                {
                    if (_ai != null) _ai.enabled = false;   // don't race down the lane
                    _spline.HandTacticalOffset(Draftmaster.Sim.AISystem.Practice, 0f);
                    _state = State.PittingIn;
                }
                break;

            case State.PittingIn:
            {
                // Brake to a stop in this car's assigned box, then pin it there. Drive the centerline
                // down the lane (clear of the parked file) and only cut across to the wall-side box
                // lane inside the last stretch before the car's own box.
                float targetFrac = 0.5f;
                float boxDist = _spline.PitLength * 0.5f;
                if (PitLane.Configured && _spline.PitLength > 0f)
                {
                    boxDist = _spline.PitParkDistanceFor(PitLane.BoxDistance(BoxIndex, _spline.PitLength));
                    targetFrac = boxDist / _spline.PitLength;
                }
                float remaining = boxDist - _spline.PitProgress01 * _spline.PitLength;
                // Window sized from the lateral left to cover — the box lane sits several metres off the
                // centerline, so a fixed short run-in leaves the car stopping in the lane. Under the braking
                // ramp below the time left to the box is sqrt(2d/a), so d = (latRemain/rate)^2 * a/2 covers it.
                float latRemain = Mathf.Abs(PitLane.ParkLateral - _spline.lateralOffset);
                float latTime = latRemain / Mathf.Max(0.1f, laneChangeRate);
                float cutWindow = Mathf.Max(minCutWindow, 0.75f * Mathf.Max(0.5f, boxApproachDecel) * latTime * latTime);
                // Until then, down the box-side lane of a two-lane pit road (the middle of a one-lane one).
                float target = remaining < cutWindow ? PitLane.ParkLateral : PitRoadLane(Draftmaster.Sim.PitLanes.BoxSide);
                _spline.lateralOffset = Mathf.MoveTowards(_spline.lateralOffset, target, laneChangeRate * Time.fixedDeltaTime);
                // Brake FOR the box rather than at it, and pin a stop line there, so the car doesn't roll on
                // into the next car's box.
                float approachMph = Mathf.Sqrt(2f * Mathf.Max(0.5f, boxApproachDecel) * Mathf.Max(0f, remaining - 1f)) * 2.237f;
                _spline.SetSpeedLimit(Draftmaster.Sim.AISystem.Practice, Mathf.Max(boxCrawlMph, approachMph));
                _spline.pitParkDistance = boxDist;
                if (!_spline.pitStopHold && (remaining <= 0.5f || _spline.PitProgress01 >= targetFrac))
                    _spline.pitStopHold = true;
                if (_spline.pitStopHold && ActualSpeedMps < 0.3f)
                {
                    _spline.parkedHold = true;
                    _state = State.Parked;
                    _director?.OnStintParked(this);
                }
                break;
            }
        }
    }
}
