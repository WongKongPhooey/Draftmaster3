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

    // The longest stage, the run from the last stage end to the flag, takes a stop to get through (Josh, 2026-12-30), and
    // no tank goes further than 45 laps of Daytona.
    [Test]
    public void WithStagesTheRunToTheFlagNeedsAStop()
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
                Assert.Less(tank * FuelPlan.DriverRange(20, 20) / FuelPlan.BurnShare(0f), stage,
                            at + ": the best fuel saver goes from the last stage end to the flag on one tank");
                if (tank >= most - 1e-3f) continue;
                // A green lap burns about 0.84 of a flat-out one in a pack, 0.9 out of it. One stop does for the worst.
                Assert.GreaterOrEqual(2f * tank * FuelPlan.DriverRange(0, 20), stage * 0.9f, at + ": the worst needs two");
                // The stages before it: everybody gets to the caution at the end of one on a full tank. A road course has none.
                if (dim.kind == TrackKind.RoadCourse) continue;
                int first = StageRules.EndLap(laps, 1, RaceLengthRules.StageEnds(p));
                Assert.GreaterOrEqual(tank * FuelPlan.DriverRange(0, 20), first * 0.9f + FuelPlan.StageCautionLaps,
                                      at + ": the worst runs dry before stage 1 ends");
            }
    }

    [TestCase(20, 27, 15.39f)] [TestCase(25, 33, 18.5f)] [TestCase(33, 44, 24f)] [TestCase(50, 50, 27f)] [TestCase(100, 100, 45f)]
    public void ATankAtDaytonaIsHalfTheRunToTheFlagAndABit(int percent, int stage, float tank)
    {
        int laps = RaceLengthRules.Laps(200, percent);
        Assert.AreEqual(stage, StageRules.LongestStage(laps, RaceLengthRules.StageEnds(percent)));
        Assert.AreEqual(tank, FuelPlan.StintLaps(laps, 1, 2f, stage, 45f), 1e-2f);
    }

    // A whole staged race on the AI's own calls: full at the green, topped up under each stage caution, then once more on
    // the way to the flag. A road course has no stage cautions, so its stops are all under green. Nobody runs dry, good or
    // poor at saving fuel.
    [Test]
    public void EverybodyStopsBetweenTheLastStageEndAndTheFlag()
    {
        const float capacity = 76f, step = 0.05f;
        foreach (var dim in TrackDimensions.All)
            foreach (int p in new[] { 20, 25, 33, 50 })
                foreach (int rating in new[] { 0, 10, 20 })
                {
                    int laps = RaceLengthRules.Laps(dim.cupLaps, p), ends = RaceLengthRules.StageEnds(p);
                    float tank = FuelPlan.StintLaps(laps, 1, 2f, StageRules.LongestStage(laps, ends), FuelPlan.MaxTankLaps(dim.LapMetres));
                    float perLap = capacity / tank * FuelPlan.DriverBurnScale(rating, 20), fuel = capacity;
                    int stage = 1, stops = 0, early = 0;
                    bool cautions = dim.kind != TrackKind.RoadCourse;
                    string at = $"{dim.id} at {p}%, driver {rating}/20: {laps} laps, tank {tank:0.0}";
                    for (int i = 1; i <= laps / step; i++)
                    {
                        float run = i * step, left = laps - run;
                        fuel -= perLap * 0.86f * step;
                        Assert.Greater(fuel, 0f, $"{at}: dry after {run:0.0}");
                        int end = StageRules.EndLap(laps, stage, ends);
                        if (!cautions && end > 0 && run >= end) { stage++; end = StageRules.EndLap(laps, stage, ends); }
                        // Pit road opens most of a lap after the stage ends; the field fills up.
                        if (cautions && end > 0 && run >= end + FuelPlan.StageCautionLaps) { stage++; fuel = capacity; continue; }
                        if (i % 20 != 19 || left <= 1f) continue;   // the pit entry, once a lap
                        float toCaution = cautions && end > 0 ? UnityEngine.Mathf.Max(0f, end - run) : -1f;
                        if (!FuelPlan.ChiefCallsStop(fuel, perLap, left, FuelPlan.AiCallLaps(left, capacity, perLap, 2.5f),
                                                     lapsToStageCaution: toCaution)) continue;
                        fuel = capacity;
                        if (end > 0) early++; else stops++;
                    }
                    Assert.GreaterOrEqual(stops, 1, at + ": no stop after the last stage end");
                    if (cautions && tank < FuelPlan.MaxTankLaps(dim.LapMetres) - 1e-3f)
                    {
                        Assert.AreEqual(1, stops, at + ": stops on the run to the flag");
                        Assert.AreEqual(0, early, at + ": stopped under green before a stage end");
                    }
                }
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
