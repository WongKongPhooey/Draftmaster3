using Draftmaster.Sim;
using Draftmaster.Tracks;
using NUnit.Framework;

public class RaceLengthRulesTests
{
    [Test]
    public void DaytonaRunsTwentyLapsUnlessToldOtherwise() =>
        Assert.AreEqual(20, RaceLengthRules.Laps(200, RaceLengthRules.Default));

    [TestCase(3, 6)] [TestCase(5, 10)] [TestCase(10, 20)] [TestCase(25, 50)] [TestCase(50, 100)] [TestCase(75, 150)] [TestCase(100, 200)]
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
        Assert.AreEqual(25, RaceLengthRules.StepBy(10, 1));
        Assert.AreEqual(100, RaceLengthRules.StepBy(100, 1));
        Assert.AreEqual(50, RaceLengthRules.Clamp(47));
    }

    [Test]
    public void StagesAreForAQuarterDistanceAndUp()
    {
        Assert.IsFalse(RaceLengthRules.StagesOn(10, true));
        Assert.IsTrue(RaceLengthRules.StagesOn(25, true));
        Assert.IsFalse(RaceLengthRules.StagesOn(100, false));
        // Every track has a stage to end there, whatever its lap count.
        foreach (var dim in TrackDimensions.All)
            Assert.Greater(StageRules.StageEnds(RaceLengthRules.Laps(dim.cupLaps, 25)), 0, dim.id);
    }

    [TestCase(3, false)] [TestCase(5, false)] [TestCase(10, true)] [TestCase(25, true)] [TestCase(100, true)]
    public void OnlyTheShortestRacesGoTheDistanceOnOneTank(int percent, bool stop)
    {
        int laps = RaceLengthRules.Laps(200, percent);
        float tank = FuelPlan.StintLaps(laps, RaceLengthRules.RequiredStops(percent, 1), 2f);
        if (stop) Assert.Less(tank * 1.2f, laps, "the best fuel saver needs a stop too");
        else Assert.GreaterOrEqual(tank, laps);
    }
}
