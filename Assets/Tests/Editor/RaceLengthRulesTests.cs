using Draftmaster.Sim;
using Draftmaster.Tracks;
using NUnit.Framework;

public class RaceLengthRulesTests
{
    [Test]
    public void DaytonaRunsTwentyLapsUnlessToldOtherwise() =>
        Assert.AreEqual(20, RaceLengthRules.Laps(200, RaceLengthRules.Default));

    [TestCase(3, 6)] [TestCase(5, 10)] [TestCase(10, 20)] [TestCase(20, 40)] [TestCase(25, 50)] [TestCase(33, 66)] [TestCase(50, 100)] [TestCase(100, 200)]
    public void ALengthIsThatMuchOfTheRealRace(int percent, int laps) =>
        Assert.AreEqual(laps, RaceLengthRules.Laps(200, percent));

    [Test]
    public void EveryTrackHasARaceAtEveryLength()
    {
        foreach (var dim in TrackDimensions.All)
        {
            int last = 0;
            foreach (int p in RaceLengthRules.Percents)
            {
                int laps = RaceLengthRules.Laps(dim.cupLaps, p);
                Assert.GreaterOrEqual(laps, RaceLengthRules.MinLaps, $"{dim.id} at {p}%");
                Assert.GreaterOrEqual(laps, last, $"{dim.id} at {p}%");
                last = laps;
            }
            Assert.AreEqual(dim.cupLaps, last, dim.id);
        }
        Assert.AreEqual(0, RaceLengthRules.Laps(0, 10), "unknown distance: the caller's own");
    }

    [Test]
    public void SteppingStopsAtTheEndsAndALengthNotOnOfferTakesTheNearest()
    {
        Assert.AreEqual(3, RaceLengthRules.StepBy(3, -1));
        Assert.AreEqual(20, RaceLengthRules.StepBy(10, 1));
        Assert.AreEqual(100, RaceLengthRules.StepBy(100, 1));
        Assert.AreEqual(50, RaceLengthRules.Clamp(47));
    }

    [Test]
    public void StagesAreForAFifthOfTheDistanceAndUp()
    {
        Assert.IsFalse(RaceLengthRules.StagesOn(10, true));
        Assert.IsTrue(RaceLengthRules.StagesOn(20, true));
        Assert.IsFalse(RaceLengthRules.StagesOn(100, false));
        // Every track has a stage to end there, whatever its lap count.
        foreach (var dim in TrackDimensions.All)
            Assert.Greater(StageRules.StageEnds(RaceLengthRules.Laps(dim.cupLaps, RaceLengthRules.StagesFromPercent)), 0, dim.id);
    }

    [TestCase(10, 0)] [TestCase(20, 1)] [TestCase(25, 1)] [TestCase(33, 1)] [TestCase(50, 2)] [TestCase(100, 2)]
    public void OneStageEndUpToAThirdOfTheDistanceAndTwoOverIt(int percent, int ends) =>
        Assert.AreEqual(ends, RaceLengthRules.StageEnds(percent));

    [TestCase(5, "10 laps. No pit stop needed.")] [TestCase(10, "20 laps. You will need to pit.")]
    [TestCase(25, "50 laps. You will need to pit.")] [TestCase(33, "66 laps.")] [TestCase(50, "100 laps.")]
    [TestCase(100, "200 laps. Good luck.")]
    public void TheNoteSaysWhatIsNotObvious(int percent, string note) =>
        Assert.AreEqual(note, RaceLengthRules.Note(percent, RaceLengthRules.Laps(200, percent)));

    [TestCase(3, false)] [TestCase(5, false)] [TestCase(10, true)] [TestCase(25, true)] [TestCase(100, true)]
    public void OnlyTheShortestRacesGoTheDistanceOnOneTank(int percent, bool stop)
    {
        int laps = RaceLengthRules.Laps(200, percent);
        float tank = FuelPlan.StintLaps(laps, RaceLengthRules.RequiredStops(percent, 1), 2f);
        if (stop) Assert.Less(tank * FuelPlan.DriverRange(20, 20), laps, "the best fuel saver needs a stop too");
        else Assert.GreaterOrEqual(tank * FuelPlan.DriverRange(0, 20), laps, "the worst fuel saver makes it too");
    }

    // A full tank is a little more than a stage (Josh, 2026-12-27: more than half a tank left at the end of an 18-lap one),
    // and never more than 45 laps of Daytona.
    [Test]
    public void WithStagesATankIsAStageAndABit()
    {
        foreach (var dim in TrackDimensions.All)
            foreach (int p in RaceLengthRules.Percents)
            {
                if (!RaceLengthRules.StagesOffered(p)) continue;
                int laps = RaceLengthRules.Laps(dim.cupLaps, p), stage = StageRules.LongestStage(laps, RaceLengthRules.StageEnds(p));
                float most = FuelPlan.MaxTankLaps(dim.LapMetres);
                float tank = FuelPlan.StintLaps(laps, 1, 2f, stage, most);
                string at = $"{dim.id} at {p}%: {laps} laps, stage {stage}, tank {tank:0.0}";
                Assert.LessOrEqual(tank, most + 1e-3f, at);
                Assert.Less(tank * FuelPlan.DriverRange(20, 20), laps, at + ": the best still stops");
                if (tank >= most - 1e-3f) continue;
                Assert.Less(tank - stage, 0.02f * stage + 1.01f, at + ": more than a bit over");
                // In a pack a green lap burns about 0.84 of a flat-out one.
                Assert.GreaterOrEqual(tank * FuelPlan.DriverRange(0, 20), stage * 0.86f + FuelPlan.StageCautionLaps, at + ": the worst runs dry before the stage ends");
            }
    }

    [TestCase(20, 27)] [TestCase(25, 33)] [TestCase(33, 44)]
    public void TheRunToTheFlagAtDaytonaLeavesATankCloseToEmpty(int percent, int stage)
    {
        int laps = RaceLengthRules.Laps(200, percent);
        Assert.AreEqual(stage, StageRules.LongestStage(laps, RaceLengthRules.StageEnds(percent)));
        float tank = FuelPlan.StintLaps(laps, 1, 2f, stage, 45f);
        Assert.Less((tank - stage) / tank, 0.2f, "share of the tank left, flat out");
    }

    [Test]
    public void NoTankGoesFurtherThanFortyFiveLapsOfDaytona()
    {
        float most = FuelPlan.MaxTankLaps(2.5f * FuelPlan.MetresPerMile);
        Assert.AreEqual(45f, most, 1e-3f);
        Assert.AreEqual(45f, FuelPlan.StintLaps(200, 1, 2f, StageRules.LongestStage(200), most), 1e-3f);
        Assert.AreEqual(45f, FuelPlan.StintLaps(200, 1, 2f, 0, most), 1e-3f, "stages off");
    }
}
