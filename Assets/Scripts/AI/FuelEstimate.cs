using Draftmaster.Sim;
using UnityEngine;

// Roughly how many litres a lap will take, worked out before the car has turned a wheel, for the setup sheet
// (CarSetupPanelUI). The same sums the tank burns by (FuelTank): a race is planned off its distance, while practice and
// qualifying burn by the clock. 0 = not known.
public static class FuelEstimate
{
    // Share of the full burn an average second of a practice lap uses.
    const float PracticeShare = 0.75f;

    // The session the car is about to go out in.
    public static float ForSession(PlayerVehicleController car)
    {
        if (!RaceWeekend.IsPracticeLike) return ForRace();
        if (car == null) return 0f;
        var track = car.track != null ? car.track : TrackPackage.ActiveTrack;
        var tank = car.GetComponent<FuelTank>();
        return PracticeLitresPerLap(PitWallPace.LapSeconds(car, track, 1f, 0f),
            tank != null ? tank.litresPerSecAtFull : FuelTank.DefaultLitresPerSecAtFull,
            FuelTank.BurnScaleOf(PlayerDriver.Row()));
    }

    // This weekend's race, whichever session is on: the director is in the scene but switched off outside a race
    // session, so it is looked up rather than read from RaceDirector.Instance.
    public static float ForRace()
    {
        var director = RaceDirector.Instance != null
            ? RaceDirector.Instance
            : Object.FindFirstObjectByType<RaceDirector>(FindObjectsInactive.Include);
        var geometry = TrackCatalog.Geometry(TrackSelection.CurrentId);
        if (director == null || geometry == null) return 0f;

        float lap = geometry.TotalLength();
        return FuelPlan.LitresPerMetreFull(FuelTank.TankLitres, director.raceLaps, lap, RaceLength.RequiredStops,
                                           TrackConditions.FuelSpareLaps, director.FuelStageLaps)
               * lap * FuelTank.TypicalBurnShare * FuelTank.BurnScaleOf(PlayerDriver.Row()) * TrackConditions.FuelUseMultiplier;
    }

    public static float PracticeLitresPerLap(float lapSeconds, float litresPerSecAtFull, float driverBurnScale) =>
        lapSeconds > 0f ? litresPerSecAtFull * PracticeShare * driverBurnScale * TrackConditions.FuelUseMultiplier * lapSeconds : 0f;
}
