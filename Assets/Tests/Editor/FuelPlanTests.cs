using Draftmaster.Sim;
using NUnit.Framework;

// Race fuel: a full tank lasts the race (or one stint of it) plus the spare laps flat out, less with a lift.
public class FuelPlanTests
{
    const float Tank = 100f, Lap = 4023f;   // Daytona

    [Test]
    public void FlatOutAFullTankLastsTheRacePlusTheSpare()
    {
        float perMetre = FuelPlan.LitresPerMetreFull(Tank, 60, Lap, 0, 2f);
        float laps = Tank / (perMetre * Lap);
        Assert.AreEqual(62f, laps, 1e-3f);
        // Any race length: the tank is sized to it.
        perMetre = FuelPlan.LitresPerMetreFull(Tank, 5, Lap, 0, 2f);
        Assert.AreEqual(7f, Tank / (perMetre * Lap), 1e-3f);
    }

    // The line under the setup sheet's fuel slider.
    [TestCase(8.2f, "1 Lap = 8L")]
    [TestCase(24.1f, "1 Lap = 24L")]
    [TestCase(2.66f, "1 Lap = 2.7L")]
    [TestCase(3f, "1 Lap = 3L")]
    [TestCase(0.02f, "1 Lap = 0.1L")]
    [TestCase(0f, "")]
    public void TheSetupSheetSaysWhatALapBurns(float litres, string expected)
        => Assert.AreEqual(expected, FuelPlan.LapLabel(litres));

    [Test]
    public void OneRequiredStopHalvesTheStint()
    {
        Assert.AreEqual(32f, FuelPlan.StintLaps(60, 1, 2f), 1e-4f);
        Assert.Less(FuelPlan.StintLaps(60, 1, 2f), 60f, "a stop must be needed to make the distance");
    }

    // Phone, Texas, 25 laps, 2026-12-07: several cars went the distance without a stop.
    [TestCase(9)]    // Watkins Glen
    [TestCase(15)]   // Daytona
    [TestCase(25)]   // Texas
    public void NobodyMakesAOneStopRaceOnOneTank(int laps)
    {
        float stint = FuelPlan.StintLaps(laps, 1, 2f);
        // The best fuel saver, off the throttle the whole way.
        Assert.Less(stint * FuelPlan.DriverRange(20, 20) / FuelPlan.BurnShare(0f), laps);
        // And the worst, flat out, makes it on two.
        Assert.Greater(stint * 2f, laps);
    }

    // A stage caution (StageRules): a tank filled under it takes another stop to get to the flag (Josh, 2026-12-30), and a
    // full one reaches every stage end before that.
    [TestCase(15)]
    [TestCase(25)]
    [TestCase(60)]
    public void ATankFilledAtTheLastStageEndNeedsOneMoreStop(int laps)
    {
        int left = laps - StageRules.EndLap(laps, StageRules.StageEnds(laps));
        float stint = FuelPlan.StintLaps(laps, 1, 2f, StageRules.LongestStage(laps));
        // The best fuel saver, off the throttle the whole way, does not get there; anybody does with the one stop.
        Assert.Less(stint * FuelPlan.DriverRange(20, 20) / FuelPlan.BurnShare(0f), left);
        Assert.Greater(stint * 2f, left);
        Assert.Greater(stint, StageRules.EndLap(laps, 1));
        Assert.AreEqual(FuelPlan.StintLaps(laps, 1, 2f), FuelPlan.StintLaps(laps, 1, 2f, 0));
    }

    // The AI calls its stop with a couple of laps in hand, which is just before the caution the stage ends under.
    [Test]
    public void NobodyStopsUnderGreenJustShortOfAStageCautionTheyCanReach()
    {
        const float perLap = 10f;
        Assert.IsTrue(FuelPlan.ChiefCallsStop(22f, perLap, 20f, 2.5f));
        Assert.IsFalse(FuelPlan.ChiefCallsStop(22f, perLap, 20f, 2.5f, lapsToStageCaution: 0.8f), "gets there with the caution lap in hand");
        Assert.IsTrue(FuelPlan.ChiefCallsStop(22f, perLap, 20f, 2.5f, lapsToStageCaution: 1.8f), "dry behind the safety car");
    }

    // Driven the way a race car is (most of the lap on the throttle), the AI's one call gets it to the end.
    [TestCase(9)]
    [TestCase(15)]
    [TestCase(25)]
    public void OneAiStopMakesTheFinish(int laps)
    {
        float perLap = Tank / FuelPlan.StintLaps(laps, 1, 2f);
        float burn = perLap * FuelPlan.BurnShare(0.7f);
        float fuel = Tank;
        int stops = 0;
        const float step = 0.05f;
        for (float run = 0f; run < laps; run += step)
        {
            float left = laps - run;
            float callAt = FuelPlan.AiCallLaps(left, Tank, perLap, 2.5f);
            bool entry = run % 1f > 1f - step;   // once a lap, at the pit entry
            if (entry && left > 1f && FuelPlan.ChiefCallsStop(fuel, perLap, left, callAt)) { fuel = Tank; stops++; }
            fuel -= burn * step;
            Assert.Greater(fuel, 0f, $"dry after {run:0.0} of {laps} laps");
        }
        Assert.AreEqual(1, stops);
    }

    [Test]
    public void LiftingBurnsLessButNeverNothing()
    {
        Assert.AreEqual(1f, FuelPlan.BurnShare(1f), 1e-6f);
        Assert.AreEqual(FuelPlan.IdleShare, FuelPlan.BurnShare(0f), 1e-6f);
        Assert.Less(FuelPlan.BurnShare(0.7f), 1f);
    }

    [Test]
    public void NoSavingWhileTheTankMakesIt()
    {
        float perLap = 2f;
        Assert.AreEqual(1f, FuelPlan.ThrottleCapToFinish(30f, 10f, perLap, 0.5f), 1e-6f);
    }

    [Test]
    public void ShortOfTheFinishTheDriverLiftsJustEnough()
    {
        float perLap = 2f;
        // 18 litres = 9 laps flat out; 10 laps + 0.5 to go.
        float cap = FuelPlan.ThrottleCapToFinish(18f, 10f, perLap, 0.5f);
        Assert.Less(cap, 1f);
        Assert.Greater(cap, 0.5f, "a lift, not the floor");
        // That throttle makes it: burn share at the cap times laps needed = what is in the tank.
        Assert.AreEqual(18f, FuelPlan.BurnShare(cap) * perLap * 10.5f, 1e-3f);
        // Hopelessly short: held at the floor, not crawling.
        Assert.AreEqual(0.5f, FuelPlan.ThrottleCapToFinish(2f, 10f, perLap, 0.5f), 1e-6f);
    }

    // The player's Auto car with the player on the pit wall: no PIT button to press, so the chief calls the stop.
    // Phone/editor, Daytona 2026-11-25: 14.3 L a lap flat out, the tank ran dry under the chief and the car stopped on
    // the circuit.
    [Test]
    public void ChiefCallsTheStopWhenTheTankIsLowAndWillNotMakeIt()
    {
        const float perLap = 14.3f;
        Assert.IsFalse(FuelPlan.ChiefCallsStop(50f, perLap, 8f), "three laps in the tank: not yet");
        Assert.IsTrue(FuelPlan.ChiefCallsStop(20f, perLap, 8f), "1.4 laps left in it, 8 to go: in");
        Assert.IsTrue(FuelPlan.ChiefCallsStop(0f, perLap, 8f), "dry: in, if it can get there");
    }

    [Test]
    public void ChiefLeavesACarThatMakesTheFinishOut()
    {
        const float perLap = 14.3f;
        // 1.4 laps of fuel, one lap to go: it makes it with margin, so no stop.
        Assert.IsFalse(FuelPlan.ChiefCallsStop(20f, perLap, 1f));
        // Just short of the margin: it would coast over the line, if at all - call it.
        Assert.IsTrue(FuelPlan.ChiefCallsStop(15f, perLap, 1f));
        // Race distance not known yet: the tank alone decides.
        Assert.IsTrue(FuelPlan.ChiefCallsStop(15f, perLap, -1f));
        Assert.IsFalse(FuelPlan.ChiefCallsStop(30f, perLap, -1f));
        // No fuel plan (practice, no race): never.
        Assert.IsFalse(FuelPlan.ChiefCallsStop(0f, 0f, 8f));
    }

    [Test]
    public void TwentyMilesATankBetweenTheBestFuelSaverAndTheWorst()
    {
        const int max = 20;
        float Miles(int rating) => FuelPlan.MaxTankMiles * FuelPlan.DriverRange(rating, max);
        Assert.AreEqual(112.5f, Miles(10), 1e-3f, "45 laps of Daytona");
        Assert.AreEqual(122.5f, Miles(20), 1e-3f);
        Assert.AreEqual(102.5f, Miles(0), 1e-3f);
        // Evenly in between, and never past the ends.
        Assert.AreEqual(117.5f, Miles(15), 1e-3f);
        Assert.AreEqual(Miles(20), Miles(25), 1e-6f);
        Assert.AreEqual(Miles(0), Miles(-3), 1e-6f);
    }

    [Test]
    public void DriverBurnScaleStretchesTheSameTank()
    {
        const int max = 20;
        float perMetre = FuelPlan.LitresPerMetreFull(Tank, 60, Lap, 0, 2f);
        float lapsWorst = Tank / (perMetre * FuelPlan.DriverBurnScale(0, max) * Lap);
        float lapsBest = Tank / (perMetre * FuelPlan.DriverBurnScale(20, max) * Lap);
        Assert.AreEqual(62f * 102.5f / 112.5f, lapsWorst, 1e-3f);
        Assert.AreEqual(62f * 122.5f / 112.5f, lapsBest, 1e-3f);
        // The fuel-save lift reads the driver's own per-lap burn: on the same 85 L with 60 laps to go a 20/20 driver
        // can push harder than a 1/20 one.
        float capWorst = FuelPlan.ThrottleCapToFinish(85f, 60f, perMetre * FuelPlan.DriverBurnScale(1, max) * Lap, 0.5f);
        float capBest = FuelPlan.ThrottleCapToFinish(85f, 60f, perMetre * FuelPlan.DriverBurnScale(20, max) * Lap, 0.5f);
        Assert.Greater(capBest, capWorst);
    }
}
