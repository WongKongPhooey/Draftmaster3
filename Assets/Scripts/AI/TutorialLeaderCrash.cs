using Draftmaster.Controls;
using UnityEngine;

// The TUTORIAL race's staged wreck. On lap 2, at the start of turn 2 (TutorialWreck.ShouldFire), the race leader is
// driven into the outside wall on purpose: flat out, aimed at a point past the wall a little up the road,
// then on the brakes against it once it has hit, until it has stopped. The stopped car is what the rest of the race
// already knows how to handle - the field steers round it, CautionWatch sees a stopped car and the caution comes
// out, AIRetirement deals with it if it is too bent to go on. Nothing else about the car is changed.
//
// It only ever takes one car, once, and only one the AI is racing on its own dynamic model (SplineInputDriver on,
// PlayerVehicleController taking its inputs): never the player's, not even on Auto, and not a car the caution's
// queue is driving. If the leader is the player, or the leader laps 2 past turn 2 before it can be sent, there
// is no wreck. Turn 2 on lap 2 is a lap after the tutorial's lane pick and draft lines came up there, so they are read
// before the wreck.
//
// Crashed is the cue for the tutorial's replay prompt (RaceTutorialDirector): the moment the leader hits the wall.
// Added by RaceTutorialDirector beside itself, so it lives and dies with the tutorial race.
[DefaultExecutionOrder(-35)]   // after SplineInputDriver (-50) and AIRetirement (-40) set the car's inputs, before the car (0) reads them
public class TutorialLeaderCrash : MonoBehaviour
{
    [Tooltip("How far up the road (m) the leader aims for the wall. Shorter = a steeper, harder hit.")]
    public float aimAheadMetres = 60f;
    [Tooltip("How far past the outside edge of the road (m) the aim point is, so the car is still pointing at the wall when it gets there.")]
    public float aimPastEdgeMetres = 8f;
    [Tooltip("Steering (-1..1) per degree the nose is off the aim point.")]
    public float steerPerDegree = 0.05f;
    [Tooltip("Most steering the leader uses on the way to the wall: a turn at the wall, not a spin on the way there.")]
    [Range(0f, 1f)] public float maxSteer = 0.35f;
    [Tooltip("Seconds it drives at the wall before braking anyway, should it somehow not have hit it.")]
    public float aimSeconds = 5f;
    [Tooltip("Longest (s) it is held on the brakes after the hit before the AI has the car back.")]
    public float holdSeconds = 30f;

    enum State { Armed, Aiming, Stopping, Over }
    State _state;
    float _since;           // seconds in the current state
    Transform _leader;
    PlayerVehicleController _car;
    SplineInputDriver _input;
    float _outside;         // lateral sign (along TrackBuilder.Sample.normal) of the outside of the track

    TrackBuilder _road;     // the road _turnTwo was read off
    TurnTwoWindow _turnTwo;
    bool _hasTurnTwo;

    // The leader has hit the wall (or been driving at it aimSeconds without, and gone for the brakes).
    public bool Crashed { get; private set; }
    // Nothing more will happen: the wreck is done, or the chance for it has gone.
    public bool Over => _state == State.Over;
    public Transform Leader => _leader;

    void OnEnable() => VehicleCollision.AnyBarrierHit += OnBarrierHit;
    void OnDisable() => VehicleCollision.AnyBarrierHit -= OnBarrierHit;

    void OnBarrierHit(Transform car, float closingMps)
    {
        if (_state != State.Aiming || car == null || _leader == null) return;
        if (car != _leader && !car.IsChildOf(_leader)) return;
        Debug.Log($"[TutorialWreck] {_leader.name} hit the wall at {closingMps:0.0} m/s closing");
        BeginStopping();
    }

    void Update()
    {
        if (_state != State.Armed) return;
        if (!TutorialRace.Active) { _state = State.Over; return; }
        if (!RaceStart.IsGreen) return;

        var director = RaceDirector.Instance;
        var tracker = RacePositionTracker.Instance;
        if (director == null || tracker == null || tracker.Order.Count == 0 || !director.TryLeaderLaps(out float laps)) return;
        if (laps < TutorialWreck.Lap - 1) return;
        if (laps >= TutorialWreck.Lap)
        {
            Debug.Log("[TutorialWreck] lap 2 went by without a leader to send at the wall - no wreck");
            _state = State.Over;
            return;
        }

        var road = TrackPackage.ActiveTrack;
        if (!TurnTwo(road))
        {
            Debug.Log("[TutorialWreck] no turn 2 named on this track - no wreck");
            _state = State.Over;
            return;
        }

        var leader = tracker.Order[0];
        if (leader == null || leader.tf == null || leader.isPlayer) return;
        float into = _turnTwo.Into(road.NearestCenterlineDistance(leader.tf.position));
        if (!TutorialWreck.ShouldFire(laps, RaceStart.IsGreen, into, _turnTwo.length)) return;

        var car = leader.tf.GetComponent<PlayerVehicleController>();
        var input = leader.tf.GetComponent<SplineInputDriver>();
        var spline = leader.tf.GetComponent<SplineDriver>();
        if (!Racing(car, input) || spline == null || car == PlayerVehicleController.Local) return;

        _leader = leader.tf;
        _car = car;
        _input = input;
        _outside = spline.InfieldSide > 0f ? -1f : 1f;
        _state = State.Aiming;
        _since = 0f;
        Debug.Log($"[TutorialWreck] lap {laps + 1f:0.00}: {_leader.name} (leader) sent at the outside wall, {into:0} m into turn 2");
    }

    void FixedUpdate()
    {
        if (_state != State.Aiming && _state != State.Stopping) return;
        // Taken off its own model (the caution's queue, a retirement) or gone: it is somebody else's car now.
        if (_leader == null || !Racing(_car, _input) || _road == null) { Finish(); return; }

        _since += Time.fixedDeltaTime;
        if (_state == State.Aiming && _since >= aimSeconds)
        {
            Debug.Log($"[TutorialWreck] {_leader.name} has not hit the wall after {aimSeconds:0} s - braking");
            BeginStopping();
        }
        if (_state == State.Stopping && _since >= holdSeconds) { Finish(); return; }

        float steer = SteerAtWall();
        if (_state == State.Aiming) _car.SetInput(steer, 1f, 0f);
        else _car.SetInput(steer, 0f, 1f);
    }

    void BeginStopping()
    {
        _state = State.Stopping;
        _since = 0f;
        Crashed = true;
    }

    void Finish()
    {
        if (_state == State.Over) return;
        _state = State.Over;
        Debug.Log("[TutorialWreck] the AI has its car back");
    }

    static bool Racing(PlayerVehicleController car, SplineInputDriver input) =>
        car != null && car.isActiveAndEnabled && car.externalInput && input != null && input.isActiveAndEnabled;

    // Nose at a point past the outside edge, aimAheadMetres up the road.
    float SteerAtWall()
    {
        Vector3 pos = _leader.position;
        float d = _road.NearestCenterlineDistance(pos);
        var ahead = _road.SampleAt(d + aimAheadMetres);
        Vector2 aim = ahead.position + ahead.normal * (_outside * (ahead.width * 0.5f + aimPastEdgeMetres));
        Vector3 aimWorld = _road.transform.TransformPoint(new Vector3(aim.x, aim.y, 0f));
        Vector2 to = (Vector2)(aimWorld - pos);
        if (to.sqrMagnitude < 1e-4f) return 0f;
        float bearing = Mathf.Atan2(to.y, to.x) * Mathf.Rad2Deg;
        float error = Mathf.DeltaAngle(_car.HeadingDeg, bearing);
        // PlayerVehicleController turns the wheel by -steerIn (see SplineInputDriver): a target to the left of the
        // nose (positive error) wants a negative input.
        return -Mathf.Clamp(error * steerPerDegree, -maxSteer, maxSteer);
    }

    bool TurnTwo(TrackBuilder road)
    {
        if (road == null || road.track == null || road.track.segments == null) return false;
        if (road != _road)
        {
            _road = road;
            var segs = road.track.segments;
            var labels = new string[segs.Length];
            var lengths = new float[segs.Length];
            var angles = new float[segs.Length];
            for (int i = 0; i < segs.Length; i++) { labels[i] = segs[i].label; lengths[i] = segs[i].length; angles[i] = segs[i].angle; }
            _hasTurnTwo = TurnTwoWindow.Find(labels, lengths, angles, out _turnTwo);
        }
        return _hasTurnTwo;
    }
}
