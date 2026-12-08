using Draftmaster.Sim;
using NUnit.Framework;
using UnityEngine;

// Tyre wear scaled to the fuel stint (Draftmaster.Sim.TyrePlan). Engine-free: also runs in Tools/HeadlessTests.
public class TyrePlanTests
{
    // Drives one tyre over a stint, a lap at a time: work per metre by section (straights 0, turns `turnWork`), and
    // the field's average built from the same laps, as TireModel does in a race.
    static float WearOverStint(float stintLaps, float lapM, float turnShare, float turnWork, float myScale)
    {
        float perMetre = TyrePlan.WearPerMetre(stintLaps, lapM);
        var field = new TyrePlan.FieldWork();
        var fieldCarLap = new TyrePlan.FieldWork();
        float wear = 0f, step = 5f;
        int steps = Mathf.RoundToInt(stintLaps * lapM / step);
        for (int s = 0; s < steps; s++)
        {
            float along = (s * step) % lapM;
            float work = along < lapM * turnShare ? turnWork : 0f;
            // The field: an average car running alongside (bunched, the worst case for the average).
            TyrePlan.AddStep(ref fieldCarLap, ref field, work, step, lapM);
            wear += TyrePlan.StepWear(perMetre, step, work * myScale, field.Average);
        }
        return wear;
    }

    [Test]
    public void AnAverageCarUsesStintWearOverAFuelStint()
    {
        // Texas-like: 13-lap race + 2 spare laps, 2367 m laps, half the lap in the turns.
        float stint = FuelPlan.StintLaps(13, 0, 2f);
        Assert.AreEqual(TyrePlan.StintWear, WearOverStint(stint, 2367f, 0.5f, 0.6f, 1f), 0.02f);
    }

    [Test]
    public void TheStintIsTheSameOnLightlyLoadedTurns()
    {
        // Daytona-like: long turns at a fraction of the work. Normalised to the field, a stint is still StintWear;
        // what it costs is the track's grip-loss scale, not the wear.
        float stint = FuelPlan.StintLaps(7, 0, 2f);
        Assert.AreEqual(TyrePlan.StintWear, WearOverStint(stint, 4023f, 0.6f, 0.08f, 1f), 0.02f);
    }

    [Test]
    public void WorkingTheTyresHarderThanTheFieldWearsThemFaster()
    {
        float stint = FuelPlan.StintLaps(13, 0, 2f);
        float hard = WearOverStint(stint, 2367f, 0.5f, 0.6f, 1.25f);
        float easy = WearOverStint(stint, 2367f, 0.5f, 0.6f, 0.8f);
        Assert.AreEqual(TyrePlan.StintWear * (1f + 0.25f * TyrePlan.WorkInfluence), hard, 0.03f);
        Assert.AreEqual(TyrePlan.StintWear * (1f - 0.2f * TyrePlan.WorkInfluence), easy, 0.03f);
    }

    // Josh's Texas race, 2026-12-06: planned for 14.5 flat-out laps a tank, really ~3.2 L a lap - ~24 laps - and the tyres
    // were at 0/10 two thirds of the way. A full tank now ends at 3/10 however far it goes.
    [Test]
    public void AFullTankEndsAtThreeTenthsHoweverFarItGoes()
    {
        const float tank = 76f, lap = 2367f;
        foreach (float litresPerLap in new[] { 5.2f, 4.5f, 3.2f })
        {
            float perMetre = TyrePlan.WearPerMetreOnFuel(litresPerLap / lap, tank);
            float metres = tank / litresPerLap * lap;
            Assert.AreEqual(0.3f, 1f - TyrePlan.StepWear(perMetre, metres, 0.5f, 0.5f), 0.01f, $"{litresPerLap} L a lap");
        }
        // A hard driver on hot tyres with the worst tyre management still gets there above the blowout line.
        float hard = TyrePlan.StintWear * (1f + 0.25f * TyrePlan.WorkInfluence) * TyrePlan.MaxOverheatWear;
        Assert.Less(hard, TyrePlan.BlowoutWear);
    }

    [Test]
    public void ThreeTenthsIsAsSlowAsEmptyUsedToBe()
    {
        Assert.AreEqual(0f, TyrePlan.GripLoss(0f));
        Assert.AreEqual(1f, TyrePlan.GripLoss(0.7f), 1e-4f);
        Assert.Greater(TyrePlan.GripLoss(1f), 1.4f);
    }

    [Test]
    public void ABlowoutIsRolledForOnceALapAndOnlyOnDeadTyres()
    {
        float worn = 0f;
        int rolls = 0;
        for (int i = 0; i < 60; i++) if (TyrePlan.WornLapDone(ref worn, 0.7f, 100f, 2000f)) rolls++;
        Assert.AreEqual(0, rolls, "3/10 is safe");
        for (int i = 0; i < 60; i++) if (TyrePlan.WornLapDone(ref worn, 0.97f, 100f, 2000f)) rolls++;
        Assert.AreEqual(3, rolls, "three laps at 0/10");
        TyrePlan.WornLapDone(ref worn, 0.97f, 1500f, 2000f);
        TyrePlan.WornLapDone(ref worn, 0f, 100f, 2000f);   // new tyres
        Assert.AreEqual(0f, worn);
    }

    [Test]
    public void BeforeTheFieldHasAnAverageWearGoesByDistance()
    {
        float perMetre = TyrePlan.WearPerMetre(10f, 2000f);
        Assert.AreEqual(perMetre * 50f, TyrePlan.StepWear(perMetre, 50f, 0.3f, 0f), 1e-7f);
        Assert.AreEqual(0f, new TyrePlan.FieldWork().Average);
    }

    [Test]
    public void TheFieldAverageTakesWholeLapsOnly()
    {
        var lap = new TyrePlan.FieldWork();
        var field = new TyrePlan.FieldWork();
        TyrePlan.AddStep(ref lap, ref field, 1f, 600f, 1000f);   // turn 1 and 2, hard
        Assert.AreEqual(0f, field.Average, "part of a lap is not the field's yet");
        TyrePlan.AddStep(ref lap, ref field, 0f, 400f, 1000f);   // the straight
        Assert.AreEqual(0.6f, field.Average, 1e-5f);
        Assert.AreEqual(0.0, lap.metres, "the car starts its next lap's total from nothing");
    }

    [Test]
    public void NoPlanNoWear()
    {
        Assert.AreEqual(0f, TyrePlan.WearPerMetre(0f, 2000f));
        Assert.AreEqual(0f, TyrePlan.WearPerMetre(10f, 0f));
        Assert.AreEqual(0f, TyrePlan.StepWear(0f, 50f, 1f, 0.5f));
        Assert.AreEqual(0f, TyrePlan.StepWear(1e-4f, 0f, 1f, 0.5f));
    }
}
