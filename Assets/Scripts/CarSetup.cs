using Draftmaster.Data;
using Draftmaster.Sim;
using UnityEngine;

// The choices the driver makes before rolling out: grille tape, fuel load, handling balance and steering ratio.
// Authored by the pre-race setup panel (CarSetupPanelUI), applied to the car's own components — there is no
// separate "setup" system to keep in sync, each field just writes the thing that already models it:
//   tape     → PlayerVehicleController.grilleTape (engine heat out of clean air vs straight-line speed; GrilleTape)
//   fuel     → FuelTank.fuelLitres   (mass, and the engine cuts when dry)
//   balance  → PlayerVehicleController.understeerBias (front/rear grip split)
//   steering → PlayerVehicleController.steeringRatio  (1:8 = the car as it always steered; see SteeringRatio)
// Persisted to PlayerPrefs. In a career the first session of a weekend opens on SessionDefaults; after that balance
// and steering carry through the weekend, while fuel and tape go back to the defaults at each session. In a career
// race the car runs the race plan (SaveAsRacePlan / ForRace), set on race morning in the motorhome.
[System.Serializable]
public class CarSetup
{
    // An empty slider is a splash (10 L), a full one the whole 76 L tank (FuelTank.TankLitres). The old 1-20 L
    // range was a practice load, so a race refilled the car to a full tank whatever the driver chose (Josh, 2026-11-21).
    public const float MinFuel = 10f;
    public const float MaxFuel = FuelTank.TankLitres;

    // Balance maps onto the car's understeer bias. Neutral matches PlayerVehicleController's own default
    // (mildly stable), and the swing stays well inside its [-0.3, 0.3] range so no setting is undriveable.
    public const float NeutralBias = 0.05f;
    public const float BalanceSwing = 0.15f;

    [Tooltip("Grille tape 0..1 (GrilleTape). 0.5 = default; more = faster on the straights but hotter (0.7 races in clean air only, 1 lasts about three laps); 0 = never overheats, slower on the straights.")]
    [Range(0f, 1f)] public float tape = GrilleTape.Default;
    [Range(MinFuel, MaxFuel)] public float fuelLitres = 12f;
    [Tooltip("-1 = full oversteer (loose, rotates), 0 = as the team left it, +1 = full understeer (stable, pushes).")]
    [Range(-1f, 1f)] public float balance = 0f;

    [Tooltip("Steering ratio 1:N. 8 = baseline; higher = slower rack, less sensitive. Defaults per track: ovals 1:12, road courses 1:8.")]
    [Range(SteeringRatio.Min, SteeringRatio.Max)] public float steeringRatio = SteeringRatio.Baseline;

    public float UndersteerBias => NeutralBias + balance * BalanceSwing;

    public string SteeringRatioLabel => SteeringRatio.Label(steeringRatio);

    public string TapeLabel => GrilleTape.Label(tape);

    // Human-readable balance for the panel label.
    public string BalanceLabel
    {
        get
        {
            if (balance <= -0.66f) return "Loose";
            if (balance <= -0.2f) return "Slight oversteer";
            if (balance < 0.2f) return "Neutral";
            if (balance < 0.66f) return "Slight understeer";
            return "Tight";
        }
    }

    public CarSetup Clone() => new CarSetup
    {
        tape = tape, fuelLitres = fuelLitres, balance = balance, steeringRatio = steeringRatio,
    };

    // Push the setup onto a car. Adds a FuelTank if the car hasn't got one (only the crew-chief HUD did that
    // before, so a car that never opened it had no tank to fill).
    public void ApplyTo(GameObject car)
    {
        if (car == null) return;

        // A fresh set of tyres on the car it rolls out in.
        var tires = car.GetComponent<TireModel>();
        if (tires == null) tires = car.AddComponent<TireModel>();
        tires.PitReset();

        var tank = car.GetComponent<FuelTank>();
        if (tank == null) tank = car.AddComponent<FuelTank>();
        tank.fuelLitres = Mathf.Clamp(fuelLitres, 0f, tank.capacityLitres);
        tank.loadChosen = true;   // the race starts on this, not brimmed

        var pvc = car.GetComponent<PlayerVehicleController>();
        if (pvc != null)
        {
            pvc.understeerBias = UndersteerBias;
            pvc.steeringRatio = SteeringRatio.Clamp(steeringRatio);
            pvc.grilleTape = GrilleTape.Clamp(tape);
        }
    }

    // Push only what the driver changed against `before` (what the panel opened on) onto a car that has been
    // run on. The car sat in its box after a tow is as worn and as light as it came in, and re-applying the
    // whole setup would hand it a fresh set and a full load for crashing. Rules in SetupAdjustment; the tyres stay
    // on, the tape, balance and steering are settings and always apply.
    public void ApplyChangesTo(GameObject car, CarSetup before)
    {
        if (car == null) return;
        if (before == null) { ApplyTo(car); return; }

        if (SetupAdjustment.ChangesFuel(before.fuelLitres, fuelLitres))
        {
            var tank = car.GetComponent<FuelTank>();
            if (tank == null) tank = car.AddComponent<FuelTank>();
            tank.fuelLitres = Mathf.Clamp(fuelLitres, 0f, tank.capacityLitres);
            tank.loadChosen = true;
        }

        var pvc = car.GetComponent<PlayerVehicleController>();
        if (pvc != null)
        {
            pvc.understeerBias = UndersteerBias;
            pvc.steeringRatio = SteeringRatio.Clamp(steeringRatio);
            pvc.grilleTape = GrilleTape.Clamp(tape);
        }
    }

    const string KeyTape = "setup.tape";
    const string KeyFuel = "setup.fuel";
    const string KeyBalance = "setup.balance";
    // The steering ratio is remembered per kind of track, not once: what suits Daytona's long banked turns
    // is too slow for the Glen's esses, and the next oval should open on the last oval's choice.
    const string KeySteeringOval = "setup.steering.oval";
    const string KeySteeringRoad = "setup.steering.road";

    // The track the next drive is on — the one the race scene builds.
    static bool CurrentIsRoadCourse => TrackSelection.CurrentType == TrackType.RoadCourse;

    static string SteeringKey(bool roadCourse) => roadCourse ? KeySteeringRoad : KeySteeringOval;

    static float LoadSteering(string key, bool roadCourse) =>
        SteeringRatio.Clamp(PlayerPrefs.GetFloat(key, SteeringRatio.DefaultFor(roadCourse)));

    public void Save()
    {
        if (GameSession.CareerActive)
        {
            SaveForSession(RaceWeekend.WeekendId, (int)RaceWeekend.Current);
            return;
        }
        PlayerPrefs.SetFloat(KeyTape, GrilleTape.Clamp(tape));
        PlayerPrefs.SetFloat(KeyFuel, fuelLitres);
        PlayerPrefs.SetFloat(KeyBalance, balance);
        PlayerPrefs.SetFloat(SteeringKey(CurrentIsRoadCourse), SteeringRatio.Clamp(steeringRatio));
        PlayerPrefs.Save();
    }

    // The setup a player who has never opened the sheet would get — the defaults Load falls back to, ignoring
    // anything saved. The tutorial race starts on it, with no sheet, so a learner never drives somebody else's
    // experiment.
    public const float TutorialFuel = 22f;   // L: 10 more than the sheet's 12 (Josh, 2026-12-30)
    public static CarSetup Defaults()
    {
        bool road = CurrentIsRoadCourse;
        return new CarSetup
        {
            tape = GrilleTape.Default,
            fuelLitres = TutorialFuel,
            balance = 0f,
            steeringRatio = SteeringRatio.Clamp(SteeringRatio.DefaultFor(road)),
        };
    }

    // What the sheet opens on in every SINGLE RACE and in the first session of a career weekend, whatever was run
    // last (Josh, 2026-12-23): a full tank and every other slider in the middle of its range. Steering is the middle
    // of the slider too, not the track's default.
    public static CarSetup SessionDefaults() => new CarSetup
    {
        tape = GrilleTape.Default,
        fuelLitres = MaxFuel,
        balance = 0f,
        steeringRatio = SteeringRatio.Middle,
    };

    public static CarSetup Load()
    {
        if (GameSession.CareerActive) return LoadForSession(RaceWeekend.WeekendId, (int)RaceWeekend.Current);

        bool road = CurrentIsRoadCourse;
        return new CarSetup
        {
            tape = GrilleTape.Clamp(PlayerPrefs.GetFloat(KeyTape, GrilleTape.Default)),
            fuelLitres = Mathf.Clamp(PlayerPrefs.GetFloat(KeyFuel, 12f), MinFuel, MaxFuel),
            balance = Mathf.Clamp(PlayerPrefs.GetFloat(KeyBalance, 0f), -1f, 1f),
            steeringRatio = LoadSteering(SteeringKey(road), road),
        };
    }

    // ---- the career weekend
    //
    // Kept apart from the setup above, so a single race cannot change the career's car. Balance and steering are the
    // driver's taste and carry from one session to the next, race included; they are stamped with the weekend, so
    // the next one starts from the defaults. Fuel and tape depend on the session, so they are stamped with that as
    // well: kept through a tow or a pit stop, back to the defaults when the next session starts.
    // A co-op guest is in the host's weekend, whose id can match one of the guest's own, so it keeps its own copy.
    static string WeekendKey(string name) => (Coop.IsGuest ? "setup.guestweekend." : "setup.weekend.") + name;

    static bool HasWeekend(int weekendId) =>
        PlayerPrefs.HasKey(WeekendKey("id")) && PlayerPrefs.GetInt(WeekendKey("id")) == weekendId;

    void SaveHandling(int weekendId)
    {
        // A new weekend: whatever fuel and tape were stored belong to the last one.
        if (!HasWeekend(weekendId)) PlayerPrefs.DeleteKey(WeekendKey("session"));
        PlayerPrefs.SetInt(WeekendKey("id"), weekendId);
        PlayerPrefs.SetFloat(WeekendKey("balance"), balance);
        PlayerPrefs.SetFloat(WeekendKey("steering"), SteeringRatio.Clamp(steeringRatio));
    }

    // Puts this weekend's balance and steering on; leaves the setup alone when none has been chosen yet.
    void LoadHandling(int weekendId)
    {
        if (!HasWeekend(weekendId)) return;
        balance = Mathf.Clamp(PlayerPrefs.GetFloat(WeekendKey("balance"), balance), -1f, 1f);
        steeringRatio = SteeringRatio.Clamp(PlayerPrefs.GetFloat(WeekendKey("steering"), steeringRatio));
    }

    public void SaveForSession(int weekendId, int session)
    {
        SaveHandling(weekendId);
        PlayerPrefs.SetInt(WeekendKey("session"), session);
        PlayerPrefs.SetFloat(WeekendKey("tape"), GrilleTape.Clamp(tape));
        PlayerPrefs.SetFloat(WeekendKey("fuel"), fuelLitres);
        PlayerPrefs.Save();
    }

    public static CarSetup LoadForSession(int weekendId, int session)
    {
        var setup = SessionDefaults();
        setup.LoadHandling(weekendId);
        if (HasWeekend(weekendId) && PlayerPrefs.GetInt(WeekendKey("session"), -1) == session)
        {
            setup.tape = GrilleTape.Clamp(PlayerPrefs.GetFloat(WeekendKey("tape"), setup.tape));
            setup.fuelLitres = Mathf.Clamp(PlayerPrefs.GetFloat(WeekendKey("fuel"), setup.fuelLitres), MinFuel, MaxFuel);
        }
        return setup;
    }

    // ---- the race plan
    //
    // Agreed on race morning in the motorhome (the RacePlan booking). Its fuel and tape are kept apart from the
    // sessions', so a session driven after it (a truck driver's Friday qualifying) cannot change the race load. Its
    // balance and steering are the weekend's: whichever sheet was confirmed last is what the race runs.
    // Stamped with the weekend it was made for: last week's plan is not this week's.
    const string KeyPlanWeekend = "raceplan.weekend";
    const string KeyPlanTape = "raceplan.tape";
    const string KeyPlanFuel = "raceplan.fuel";
    const string KeyPlanBalance = "raceplan.balance";
    const string KeyPlanSteering = "raceplan.steering";

    public void SaveAsRacePlan(int weekendId)
    {
        PlayerPrefs.SetInt(KeyPlanWeekend, weekendId);
        PlayerPrefs.SetFloat(KeyPlanTape, GrilleTape.Clamp(tape));
        PlayerPrefs.SetFloat(KeyPlanFuel, fuelLitres);
        PlayerPrefs.SetFloat(KeyPlanBalance, balance);
        PlayerPrefs.SetFloat(KeyPlanSteering, SteeringRatio.Clamp(steeringRatio));
        SaveHandling(weekendId);
        PlayerPrefs.Save();
    }

    // The race plan made for this weekend, or null when nobody sat down to make one.
    public static CarSetup LoadRacePlan(int weekendId)
    {
        if (!PlayerPrefs.HasKey(KeyPlanWeekend) || PlayerPrefs.GetInt(KeyPlanWeekend) != weekendId) return null;
        return new CarSetup
        {
            tape = GrilleTape.Clamp(PlayerPrefs.GetFloat(KeyPlanTape, GrilleTape.Default)),
            fuelLitres = Mathf.Clamp(PlayerPrefs.GetFloat(KeyPlanFuel, MaxFuel), MinFuel, MaxFuel),
            balance = Mathf.Clamp(PlayerPrefs.GetFloat(KeyPlanBalance, 0f), -1f, 1f),
            // A plan saved before the ratio existed opens on the track's default.
            steeringRatio = LoadSteering(KeyPlanSteering, CurrentIsRoadCourse),
        };
    }

    // What the car runs in the race: fuel and tape off the plan (a full tank and half tape when nobody made one),
    // balance and steering as the driver last set them this weekend.
    public static CarSetup ForRace(int weekendId)
    {
        var setup = LoadRacePlan(weekendId) ?? SessionDefaults();
        setup.LoadHandling(weekendId);
        return setup;
    }

    public static void ClearRacePlan()
    {
        PlayerPrefs.DeleteKey(KeyPlanWeekend);
        PlayerPrefs.DeleteKey(KeyPlanTape);
        PlayerPrefs.DeleteKey(KeyPlanFuel);
        PlayerPrefs.DeleteKey(KeyPlanBalance);
        PlayerPrefs.DeleteKey(KeyPlanSteering);
        PlayerPrefs.Save();
    }
}
