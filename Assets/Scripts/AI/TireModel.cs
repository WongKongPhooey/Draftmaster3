using UnityEngine;
using Draftmaster.Sim;

// Four-tyre wear + temperature model. Each tyre (FL, FR, RL, RR) tracks accumulated wear (0..1) and a working
// temperature. Grip = wear-grip × temp-grip:
//   • wear drops grip linearly, to the vehicle's tireMinGrip by the end of a stint and on past it (TyrePlan.GripLoss),
//   • temperature has a window — cold tyres are greasy, an optimal band is full grip, overheated tyres go off.
// Cornering load transfers to the OUTSIDE tyres, so they heat and wear faster (visible in the UI as one side
// going red/worn first). Fed each physics step by PlayerVehicleController; read by it for per-axle grip and by
// the AI (SplineDriver / AIRacingBehaviour) for pace.
//
// Temperatures move SLOWLY. Rubber has thermal mass: a tyre takes most of a lap to come in and most of another
// to go cold, so the readout is something a driver manages over a stint rather than a needle that tracks the
// steering. thermalInertia below is that knob, and it is deliberately separate from heatRate/coolRate so that
// slowing the swing does not move the temperatures a hot lap settles at. The maths itself is in
// Draftmaster.Sim.TyreThermal, where it can be unit-tested.
public class TireModel : MonoBehaviour
{
    // Index: 0 = FL, 1 = FR, 2 = RL, 3 = RR.
    public const int FL = 0, FR = 1, RL = 2, RR = 3;

    // Rubber choice. Soft is the REFERENCE compound — its multipliers are 1.0, so every existing tuning value
    // in this file and in VehicleInfo still means what it used to. Hard trades a slice of peak grip and slower
    // warm-up for tyres that last.
    public enum Compound { Soft, Hard }

    [Header("Compound")]
    [Tooltip("Fitted compound. Soft = maximum grip, wears fast, warms quickly. Hard = a little less grip, warms slowly, lasts.")]
    public Compound compound = Compound.Soft;
    [Tooltip("Peak grip multiplier for the hard compound (soft = 1.0).")]
    [Range(0.85f, 1f)] public float hardGripScale = 0.955f;
    [Tooltip("Wear-rate multiplier for the hard compound (soft = 1.0). Below 1 = lasts longer.")]
    [Range(0.2f, 1f)] public float hardWearScale = 0.7f;
    [Tooltip("Heating multiplier for the hard compound (soft = 1.0). Below 1 = takes longer to switch on.")]
    [Range(0.4f, 1f)] public float hardHeatScale = 0.8f;

    [Header("State (read-only telemetry)")]
    [Range(0f, 1f)] public float[] wear = new float[4];
    public float[] tempC = new float[4];

    [Header("Temperature model (°C)")]
    public float ambientC = 25f;
    [Tooltip("Temperature of peak grip.")]
    public float optimalC = 90f;
    [Tooltip("At/below this temperature grip has fallen to coldGrip.")]
    public float coldC = 25f;
    [Tooltip("At/above this temperature grip has fallen to hotGrip.")]
    public float overheatC = 135f;
    [Range(0.5f, 1f)] public float coldGrip = 0.82f;
    [Range(0.5f, 1f)] public float hotGrip = 0.72f;
    [Tooltip("Heating per unit of tyre work per second.")]
    public float heatRate = 60f;
    [Tooltip("Cooling toward ambient per second (scaled up by airflow at speed). Sets, with heatRate, WHERE a tyre settles for a given amount of work — the ratio of the two is the equilibrium temperature.")]
    public float coolRate = 0.225f;
    [Tooltip("Extra cooling per (m/s) of airflow.")]
    public float airCool = 0.015f;
    [Tooltip("Thermal mass: divides heating AND cooling together, so the tyre takes longer to reach the SAME temperature. 1 = instant-feeling tyres that snap to temperature inside a corner; 8 = rubber that comes in over about a lap and goes cold about as slowly. Raise for lazier tyres; the settling temperatures don't move.")]
    [Range(1f, 20f)] public float thermalInertia = 8f;

    [Header("Scrub heat (steering)")]
    [Tooltip("Extra front-tyre heating at full scrub lock, in the same units as tyre work. This is what makes weaving down a straight warm the fronts up — lateral load alone can't tell a car sawing at the wheel from one tracking straight.")]
    public float scrubHeatFront = 0.35f;
    [Tooltip("Front-wheel angle (°) counting as full scrub. Small on purpose: an oval is steered in fractions of a degree, so measuring against the car's full lock would read every amount of steering as none.")]
    public float scrubFullLockDeg = 5f;
    [Tooltip("Share of the scrub heat the rear tyres get. The fronts do the scrubbing, so keep this well under 1 — it is the gap between the axles that shows up as a weave warming the fronts first.")]
    [Range(0f, 1f)] public float scrubHeatRearShare = 0.3f;

    [Header("Wear model")]
    [Tooltip("Grip floor at fully-worn tyre. Falls back to VehicleInfo.tireMinGrip.")]
    [Range(0.5f, 1f)] public float minWearGrip = 0.85f;
    [Tooltip("Multiplies the vehicle's tireWearRate.")]
    public float wearRateScale = 1f;
    [Tooltip("Base wear rate per unit work per second if no vehicle wear rate is set.")]
    public float baseWearRate = 0.0006f;
    [Tooltip("Temperature (°C) above which wear accelerates.")]
    public float overheatWearStartC = 110f;
    [Tooltip("Extra wear multiplier per °C above the overheat-wear threshold.")]
    public float overheatWearPerDeg = 0.03f;

    [Header("Load transfer")]
    [Tooltip("Fraction of axle load that shifts to the outside tyre at full lateral load.")]
    [Range(0f, 0.9f)] public float lateralTransfer = 0.5f;

    float _wearRate = 0.0006f;
    // The driver's own wear (AI: TyreManagement, set by AIRacingBehaviour every step). 1 = the car's rate.
    [System.NonSerialized] public float driverWearScale = 1f;

    void Awake()
    {
        for (int i = 0; i < 4; i++) tempC[i] = ambientC;
        _wearRate = baseWearRate;
    }

    // Called by PlayerVehicleController with the vehicle's tyre params so grip floor + wear rate match the car.
    public void Configure(VehicleInfo vi)
    {
        if (vi == null) return;
        minWearGrip = vi.tireMinGrip;
        _wearRate = vi.tireWearRate > 0f ? vi.tireWearRate * wearRateScale : baseWearRate;
    }

    // frontWork / rearWork: 0..1 how hard each axle's tyres are working this step (slip force / grip ceiling).
    // latNorm: signed lateral load (+ = cornering loads the right-hand tyres). speedMps for friction heat + airflow.
    // steerDeg: front-wheel angle, for the scrub heat the fronts pick up from being turned.
    public void Tick(float dt, float frontWork, float rearWork, float speedMps, float latNorm, float steerDeg = 0f)
    {
        if (dt <= 0f) return;
        latNorm = Mathf.Clamp(latNorm, -1f, 1f) * lateralTransfer;
        float rightFrac = 0.5f + 0.5f * latNorm; // >0.5 when loaded right
        float leftFrac = 0.5f - 0.5f * latNorm;

        // Per-tyre work: axle work split L/R by load, ×2 so the two sides average back to the axle work.
        float wFL = frontWork * 2f * leftFrac;
        float wFR = frontWork * 2f * rightFrac;
        float wRL = rearWork * 2f * leftFrac;
        float wRR = rearWork * 2f * rightFrac;

        // Scrub heat from steering, split L/R on the same load fractions so the loaded outside tyre takes the
        // bigger share of it. Heat only — the wear numbers are tuned against lateral work and stay that way.
        float scrub = TyreThermal.Scrub01(steerDeg, scrubFullLockDeg);
        float scrubF = scrubHeatFront * scrub;
        float scrubR = scrubF * scrubHeatRearShare;

        // A race: wear planned against the fuel stint (TyrePlan), each axle's work measured against the field's.
        float metres = Mathf.Max(0f, speedMps) * dt;
        float avgF = 0f, avgR = 0f;
        if (PlanForRace())
        {
            TyrePlan.AddStep(ref _lapFront, ref s_fieldFront, frontWork, metres, _planLapM);
            TyrePlan.AddStep(ref _lapRear, ref s_fieldRear, rearWork, metres, _planLapM);
            avgF = s_fieldFront.Average;
            avgR = s_fieldRear.Average;
        }

        StepTyre(FL, wFL, scrubF * 2f * leftFrac, dt, speedMps, metres, avgF);
        StepTyre(FR, wFR, scrubF * 2f * rightFrac, dt, speedMps, metres, avgF);
        StepTyre(RL, wRL, scrubR * 2f * leftFrac, dt, speedMps, metres, avgR);
        StepTyre(RR, wRR, scrubR * 2f * rightFrac, dt, speedMps, metres, avgR);
        StepBlowout(frontWork, speedMps, metres, steerDeg);
    }

    // ---- Blowouts (TyrePlan) ----
    // The tyre that has let go (FL or FR), or -1. New tyres (PitReset) put it right. The car has next to no front grip
    // left (AxleGripFront) and grinds along on the rim (DamageDragSparks).
    public int BlownTyre { get; private set; } = -1;
    float _wornMetres;
    bool _blowoutDue;
    float _blownAt;

    void StepBlowout(float frontWork, float speedMps, float metres, float steerDeg)
    {
        if (BlownTyre >= 0 || !Planned || RaceStart.IsCaution) return;
        // Once round every lap the gauge has read 0/10, a chance of it; due, it goes in the next turn, at speed.
        if (TyrePlan.WornLapDone(ref _wornMetres, Mathf.Max(FrontWear, RearWear), metres, _planLapM)
            && Random.value < TyrePlan.BlowoutChancePerLap) _blowoutDue = true;
        if (!_blowoutDue || speedMps < 20f || frontWork <= Mathf.Max(0.02f, s_fieldFront.Average)) return;
        _blowoutDue = false;
        BlownTyre = steerDeg >= 0f ? FR : FL;   // the outside front: steering left loads the right
        _blownAt = Time.time;
        Debug.Log($"[Tyre] {name} blew its {(BlownTyre == FR ? "right" : "left")} front at {speedMps * 2.237f:0} mph " +
                  $"(wear front {FrontWear:0.00}, rear {RearWear:0.00})");
    }

    // Long enough after the blowout for the driver to know about it, and drive to it (OverallGrip). Until then an AI car
    // carries the speed it always did into the turn, and goes straight on.
    bool BlowoutNoticed => BlownTyre >= 0 && Time.time - _blownAt > 2.5f;

    void StepTyre(int i, float work, float scrubWork, float dt, float speedMps, float metres, float fieldAverageWork)
    {
        work = Mathf.Max(0f, work);

        // Heat: friction power ≈ (work + scrub) × speed, cooling toward ambient and faster with airflow, the
        // whole exchange slowed by the tyre's thermal mass.
        float heatWork = (work + Mathf.Max(0f, scrubWork)) * CompoundHeat;
        tempC[i] = TyreThermal.Step(tempC[i], ambientC, heatWork, speedMps,
                                    heatRate, coolRate, airCool, thermalInertia, dt);

        // Wear: scales with work and accelerates when the tyre runs hot.
        float overheat = 1f + Mathf.Max(0f, tempC[i] - overheatWearStartC) * overheatWearPerDeg;
        if (_wearPerMetre > 0f) overheat = Mathf.Min(overheat, TyrePlan.MaxOverheatWear);
        float driver = driverWearScale * CompoundWear * overheat;
        if (_wearPerMetre > 0f)
        {
            // Planned: the global wear slider still scales it, relative to its default.
            float slider = TrackConditions.TireWearMultiplier / TrackConditions.DefaultTireWearMultiplier;
            wear[i] = Mathf.Clamp01(wear[i] + TyrePlan.StepWear(_wearPerMetre, metres, work, fieldAverageWork) * driver * slider);
            return;
        }
        // x StintWear: the grip loss comes sooner on the gauge now (TyrePlan.GripLoss), so the pace falls away as it did.
        wear[i] = Mathf.Clamp01(wear[i] + _wearRate * driver * TrackConditions.TireWearMultiplier * TrackConditions.TyreWearScale * work * dt * 60f * TyrePlan.StintWear);
    }

    // ---- Race tyres (Draftmaster.Sim.TyrePlan) ----
    // Planned from the first step of a race, as the fuel is (FuelTank): wear per metre so an average car's tyres lose
    // TyrePlan.StintWear over the distance its tank really lasts. Practice and qualifying keep the work-rate model above.
    float _wearPerMetre;
    float _planLapM;
    TyrePlan.FieldWork _lapFront, _lapRear;   // this car's running total for the lap it is on
    int _plannedFor;
    // The field's average work per metre for the race running now, front and rear axles, every car's TireModel adding its whole laps.
    static TyrePlan.FieldWork s_fieldFront, s_fieldRear;
    static int s_fieldFor;
    SplineDriver _spline;
    PlayerVehicleController _pvc;

    public bool Planned => _wearPerMetre > 0f;

    bool PlanForRace()
    {
        var rd = RaceDirector.Instance;
        bool race = rd != null && rd.isActiveAndEnabled && rd.raceLaps > 0 && !RaceWeekend.IsPracticeLike && RaceStart.IsRunning;
        if (!race) { _wearPerMetre = 0f; _plannedFor = 0; return false; }
        int id = rd.GetInstanceID();
        if (_plannedFor == id && _wearPerMetre > 0f) { PlanOnFuel(); return true; }

        if (_spline == null) _spline = GetComponent<SplineDriver>();
        if (_pvc == null) _pvc = GetComponent<PlayerVehicleController>();
        float lap = _spline != null && _spline.TrackLength > 0f ? _spline.TrackLength
                  : _pvc != null ? DraftAero.TrackLengthFor(_pvc.track) : 0f;
        if (lap <= 0f) return false;
        float stintLaps = FuelPlan.StintLaps(rd.raceLaps, RaceLength.RequiredStops, TrackConditions.FuelSpareLaps, rd.FuelStageLaps,
                                               FuelPlan.MaxTankLaps(lap));
        _wearPerMetre = TyrePlan.WearPerMetre(stintLaps, lap);
        _planLapM = lap;
        _lapFront = default; _lapRear = default;
        _plannedFor = id;
        if (s_fieldFor != id) { s_fieldFront = default; s_fieldRear = default; s_fieldFor = id; }
        PlanOnFuel();
        return _wearPerMetre > 0f;
    }

    // The distance this car's tank is really lasting (FuelTank.GreenLitresPerMetre), once it has a fuel plan.
    void PlanOnFuel()
    {
        if (_fuel == null) _fuel = GetComponent<FuelTank>();
        if (_fuel == null) return;
        float onFuel = TyrePlan.WearPerMetreOnFuel(_fuel.GreenLitresPerMetre, _fuel.capacityLitres);
        if (onFuel > 0f) _wearPerMetre = onFuel;
    }
    FuelTank _fuel;

    // Compound multipliers. Soft is the reference (1.0) so the tuned defaults keep their meaning.
    public float CompoundGrip => compound == Compound.Hard ? hardGripScale : 1f;
    public float CompoundWear => compound == Compound.Hard ? hardWearScale : 1f;
    public float CompoundHeat => compound == Compound.Hard ? hardHeatScale : 1f;

    // Fit a compound. Called by the pre-race setup panel and by a pit stop that changes rubber; resets the
    // tyres because you can't swap compound without swapping the tyre.
    public void SetCompound(Compound c)
    {
        compound = c;
        PitReset();
    }

    public float TyreGrip(int i)
    {
        return WearGrip(wear[i]) * TempGrip(tempC[i]) * CompoundGrip;
    }

    // The share of a new tyre's grip left in one worn this much, at this track (1 = new).
    public float WearGrip(float wear01) =>
        Mathf.LerpUnclamped(1f, minWearGrip, TyrePlan.GripLoss(wear01) * TrackConditions.TyreGripLossScale);

    float TempGrip(float t)
    {
        if (t <= optimalC)
            return Mathf.Lerp(coldGrip, 1f, Mathf.Clamp01(Mathf.InverseLerp(coldC, optimalC, t)));
        return Mathf.Lerp(1f, hotGrip, Mathf.Clamp01(Mathf.InverseLerp(optimalC, overheatC, t)));
    }

    public float AxleGripFront => 0.5f * (TyreGrip(FL) + TyreGrip(FR)) * (BlownTyre >= 0 ? TyrePlan.BlownFrontGrip : 1f);
    public float AxleGripRear => 0.5f * (TyreGrip(RL) + TyreGrip(RR));
    // What the AI drives to. With a tyre gone (and the driver onto it) the front is the limit.
    public float OverallGrip => 0.25f * (TyreGrip(FL) + TyreGrip(FR) + TyreGrip(RL) + TyreGrip(RR))
                                * (BlowoutNoticed ? TyrePlan.BlownFrontGrip : 1f);
    public float FrontWear => 0.5f * (wear[FL] + wear[FR]);
    public float RearWear => 0.5f * (wear[RL] + wear[RR]);

    public void PitReset()
    {
        for (int i = 0; i < 4; i++) { wear[i] = 0f; tempC[i] = ambientC; }
        BlownTyre = -1;
        _blowoutDue = false;
        _wornMetres = 0f;
    }
}
