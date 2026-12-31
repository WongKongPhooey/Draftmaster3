using UnityEngine;
using UnityEngine.InputSystem;
using Draftmaster.Controls;

// The way out of a car that is no longer going anywhere.
//
// Put it in the wall hard enough and the session used to be over in the only sense that mattered: the car
// sat across the kerbs with a folded nose and nothing to do about it. This watches for that — stopped, on
// the circuit, not in the pit lane — and offers the tow. Press the key and the screen goes dark, the truck
// does the rest, and the driver is stood in their own box with the car in front of them, still bent. The
// crew start on it there (PitCrewRepair), which is the part that makes the crash cost something.
//
// The key is P, which is also the phone's. They never overlap: the phone is an on-foot thing and this is
// only ever offered from the driving seat, so at any moment exactly one of them is listening. On a pad it
// is the pit limiter's button (PadBindings.Tow), which only arms inside the pit lane — and a car in the pit
// lane is never offered a tow.
//
// Self-installing like the rest of the in-race furniture: it finds the PitLaneStart that owns the
// on-foot/car handover and needs no wiring.
public class StrandedTow : MonoBehaviour
{
    public static StrandedTow Instance { get; private set; }

    [Header("Key")]
    public Key towKey = Key.P;

    [Header("What counts as stranded")]
    [Tooltip("At or below this speed (mph) the car is not going anywhere under its own power.")]
    public float stoppedBelowMph = 4f;
    [Tooltip("Seconds the car has to have been stopped before the offer appears. Long enough that a spin " +
             "the driver can drive out of does not get one.")]
    public float stoppedForSeconds = 3f;
    [Tooltip("In a race, only offer the tow to a car that is actually damaged. Off = any stopped car can call one. " +
             "Practice and qualifying offer it to any stopped car (StrandedTowRule).")]
    public bool requireDamage = true;
    [Tooltip("Damage level at or above which a stopped car counts as wrecked rather than parked.")]
    public float damageAtLeast = 0.12f;
    [Tooltip("Practice/qualifying: seconds an UNDAMAGED car has to have been stopped before the offer appears — " +
             "longer than stoppedForSeconds, so a spin the driver is about to drive out of does not get one.")]
    public float undamagedStoppedForSeconds = 6f;

    PitLaneStart _pits;
    PlayerVehicleController _car;
    VehicleDamage _bodywork;
    float _stoppedSince = -1f;
    bool _offering;
    bool _towing;
    float _searchTimer;

    // The tow is on offer: P (and the pad's button) are the tow's, not the PIT button's (DriveModeController).
    public bool Offering => _offering;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (Instance != null) return;
        var go = new GameObject("StrandedTow");
        DontDestroyOnLoad(go);
        go.AddComponent<StrandedTow>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
    }

    void OnDestroy() { if (Instance == this) Instance = null; }

    void Update()
    {
        if (_towing) return;

        if (!Rebind()) { Offer(false); return; }

        if (!Stranded()) { Offer(false); return; }

        Offer(true);

        var kb = Keyboard.current;
        if ((kb != null && towKey != Key.None && kb[towKey].wasPressedThisFrame) ||
            PadInput.PressedDriving(PadBindings.Tow)) Tow();
    }

    // The scene's handover owner and the car it owns. Both die on a scene load, so this re-looks now and
    // then rather than caching once — the same shape TrackMiniMap uses for its TrackBuilder.
    bool Rebind()
    {
        // The player has switched to a team-mate's car (PitLaneStart.AdoptCar).
        if (_pits != null && _pits.car != null && _pits.car != _car)
        {
            _car = _pits.car;
            _bodywork = _car.GetComponentInChildren<VehicleDamage>();
            _stoppedSince = -1f;
        }
        if (_pits == null || _car == null)
        {
            _searchTimer -= Time.unscaledDeltaTime;
            if (_searchTimer > 0f) return false;
            _searchTimer = 1f;

            _pits = FindAnyObjectByType<PitLaneStart>();
            _car = _pits != null ? _pits.car : null;
            _bodywork = _car != null ? _car.GetComponentInChildren<VehicleDamage>() : null;
        }
        return _pits != null && _car != null;
    }

    // Stopped, on the circuit, with the player actually driving it. The pit lane is excluded outright: a
    // car sat in its own box is not stranded, it is parked, and offering a tow there would be nonsense. Except a car
    // with a dead engine, or too damaged to drive, short of its box (StrandedTowRule.MayTowFrom).
    // Whether the car also has to be damaged depends on the session — see StrandedTowRule.
    bool Stranded()
    {
        // A race winner's lap of the empty circuit offers its own way back on this key (WinnerVictoryLap).
        if (!_pits.IsDriving || RacePauseMenu.IsPaused || WinnerVictoryLap.Active) return false;

        // The player is in a team-mate's car: this one is the AI's.
        var drive = DriveModeController.Current;
        if (drive != null && drive.PlayerCar != null && drive.PlayerCar != _car.gameObject) { _stoppedSince = -1f; return false; }

        // Moving: nothing below matters, and where the car is standing takes some finding.
        if (_car.SpeedMph > stoppedBelowMph) { _stoppedSince = -1f; return false; }

        // A blown engine is only changed by the tow's crew, so in the box does not count for that one.
        if (!Draftmaster.Sim.StrandedTowRule.MayTowFrom(PitRoad.IsUnder(_pits.track, _car.transform.position),
                                                        !_car.EngineBlown && InOwnBox(),
                                                        _car.EngineBlown || _car.CannotMove, PitCrewRepair.OnJob(_car)))
        {
            _stoppedSince = -1f;
            return false;
        }

        if (_stoppedSince < 0f) _stoppedSince = Time.time;
        float damage = _bodywork != null ? _bodywork.DamageLevel : 0f;
        // A car with a wheel off is wrecked whatever its damage figure says (VehicleDamage.WheelsOff).
        if (_bodywork != null && _bodywork.WheelsOff > 0) damage = Mathf.Max(damage, 1f);
        // So is a car out of fuel, or too damaged to drive: it is not going anywhere under its own power either.
        if (_car.CannotMove) damage = Mathf.Max(damage, 1f);
        // And a car whose engine has blown.
        if (_car.EngineBlown) damage = Mathf.Max(damage, 1f);
        return Draftmaster.Sim.StrandedTowRule.Offer(Time.time - _stoppedSince, damage, RaceWeekend.IsPracticeLike,
                                                     requireDamage, damageAtLeast, stoppedForSeconds,
                                                     undamagedStoppedForSeconds);
    }

    // Where a stop would fill it: being served by Auto's pit brain, or stood fully inside the box (PlayerPitService).
    bool InOwnBox()
    {
        var stop = _car.GetComponent<PitStopController>();
        if (stop != null && stop.InServiceStop) return true;
        var body = _car.GetComponent<VehicleCollision>();
        return PlayerPitBoxMarker.Ensure().CarFullyInside(_car.transform,
                                                          body != null ? body.halfExtents : new Vector2(1.25f, 2.5f));
    }

    void Offer(bool show)
    {
        if (show == _offering) return;
        _offering = show;

        // Urgent: a sticky hint queues behind whatever is already up, and the driver cannot get past this one
        // without it — left in the queue it never showed while another hint held the slot.
        if (show)
            ControlHints.ShowSticky("tow", towKey.ToString().ToUpperInvariant(), InputGlyphs.Pad(PadBindings.Tow),
                                    "Call a tow back to the pits", urgent: true, onPress: Tow,
                                    icon: PixelGUI.ActionIcon.Tow);
        else
            ControlHints.Hide("tow");
    }

    // Dark, move, light. The cut hides the teleport, which is the only reason it is here — a car and a
    // driver both jumping half a lap in one frame reads as a bug however well it is explained.
    void Tow()
    {
        _towing = true;
        Offer(false);

        ScreenFade.Cut(() =>
        {
            if (_pits != null) _pits.TowToPits();
            _stoppedSince = -1f;
            _towing = false;
        }, outSeconds: 0.5f, holdSeconds: 0.7f);
    }
}
