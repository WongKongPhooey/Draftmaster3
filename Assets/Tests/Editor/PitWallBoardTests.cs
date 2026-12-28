using Draftmaster.Sim;
using NUnit.Framework;

// The sums behind the crew chief's screens.
public class PitWallBoardTests
{
    [Test]
    public void TheTankRunsDryOnTheLapItSays()
    {
        // Half way round lap 11 with 13.2 laps in the tank: 23.7 laps run when it coughs, which is lap 24.
        float laps = PitWallBoard.LapsOfFuel(33f, 2.5f);
        Assert.AreEqual(13.2f, laps, 1e-3f);
        Assert.AreEqual(24, PitWallBoard.RunsDryOnLap(10.5f, laps));
        Assert.AreEqual(1, PitWallBoard.RunsDryOnLap(0.2f, 0f), "dry now is dry on this lap");
        Assert.AreEqual(0, PitWallBoard.RunsDryOnLap(3f, PitWallBoard.LapsOfFuel(33f, 0f)), "no burn known, no lap named");
    }

    [Test]
    public void ALappedCarHasALapLessToDrive()
    {
        Assert.AreEqual(5f, PitWallBoard.LapsToGo(25, 20.3f, 20f), 1e-4f);
        Assert.AreEqual(5f, PitWallBoard.LapsToGo(25, 20.3f, 19f), 1e-4f);
        Assert.AreEqual(0f, PitWallBoard.LapsToGo(25, 25f, 25f), 1e-4f);
        Assert.AreEqual(-1f, PitWallBoard.LapsToGo(0, 3f, 3f), 1e-4f);
    }

    [Test]
    public void ARivalIsReadRoughlyAndSteadily()
    {
        for (int car = 0; car < 100; car++)
        {
            float a = PitWallBoard.Rough01(0.5f, car);
            Assert.AreEqual(a, PitWallBoard.Rough01(0.5f, car), "the same car reads the same twice");
            Assert.AreEqual(0.5f, a, PitWallBoard.RoughSpread + PitWallBoard.RoughStep * 0.5f + 1e-4f);
            Assert.That(PitWallBoard.Rough01(1f, car), Is.InRange(0f, 1f));
            Assert.That(PitWallBoard.Rough01(0f, car), Is.InRange(0f, 1f));
        }
    }

    [Test]
    public void AStopCostsPitRoadAndTheBoxLessTheTrackItSkips()
    {
        // 400 m at 20 m/s, 9 s in the box, skipping 400 m done at 80 m/s.
        float cost = PitWallBoard.StopCostSeconds(400f, 20f, 9f, 400f, 80f);
        Assert.AreEqual(24f, cost, 1e-3f);
        Assert.AreEqual(12f, PitWallBoard.PaybackLaps(cost, 2f), 1e-3f);
        Assert.IsTrue(float.IsInfinity(PitWallBoard.PaybackLaps(cost, 0f)));
    }

    [Test]
    public void ALongStopIsCountedInLaps()
    {
        Assert.AreEqual(0, PitWallBoard.LapsLost(25f, 30f));
        Assert.AreEqual(4, PitWallBoard.LapsLost(130f, 30f));
        Assert.AreEqual(1, PitWallBoard.LapsLost(130f, 90f), "behind the safety car");
    }

    [Test]
    public void PaceIsJudgedFromOurSide()
    {
        Assert.AreEqual(PitWallBoard.Pace.Faster, PitWallBoard.Compare(47.5f, 48f));
        Assert.AreEqual(PitWallBoard.Pace.Slower, PitWallBoard.Compare(48.5f, 48f));
        Assert.AreEqual(PitWallBoard.Pace.Level, PitWallBoard.Compare(48.01f, 48f));
        Assert.AreEqual(PitWallBoard.Pace.Unknown, PitWallBoard.Compare(-1f, 48f));
    }

    [Test]
    public void ASlowerCarReadsPlusAgainstUs()
    {
        Assert.AreEqual("+0.25", PitWallBoard.PaceDelta(48.25f, 48f));
        Assert.AreEqual("-0.50", PitWallBoard.PaceDelta(47.5f, 48f));
        Assert.AreEqual("0.00", PitWallBoard.PaceDelta(48f, 48f));
        Assert.AreEqual("0.00", PitWallBoard.PaceDelta(47.998f, 48f), "no minus on nothing");
        Assert.AreEqual("--", PitWallBoard.PaceDelta(-1f, 48f));
        Assert.AreEqual("--", PitWallBoard.PaceDelta(48f, -1f));
    }

    [Test]
    public void AnOldLapIsNotThePreviousOne()
    {
        Assert.IsTrue(PitWallBoard.IsPreviousLap(48f, 40f));
        Assert.IsFalse(PitWallBoard.IsPreviousLap(48f, 120f), "it has been in the pits since");
        Assert.IsFalse(PitWallBoard.IsPreviousLap(-1f, 1f));
    }

    [Test]
    public void OurRowHasAMiddleToStandIn()
    {
        Assert.AreEqual(13, PitWallBoard.CentredRows(13, 44));
        Assert.AreEqual(13, PitWallBoard.CentredRows(14, 44), "an even number has no middle row");
        Assert.AreEqual(9, PitWallBoard.CentredRows(20, 5), "every car shows, first to last");
        Assert.AreEqual(1, PitWallBoard.CentredRows(0, 44));
        Assert.AreEqual(1, PitWallBoard.CentredRows(13, 1));
    }

    [Test]
    public void TheRoofGoesAsTheCameraComesIn()
    {
        Assert.AreEqual(1f, PitWallBoard.RoofAlpha(20f, 2.4f, 8f), 1e-4f);
        Assert.AreEqual(0f, PitWallBoard.RoofAlpha(1.9f, 2.4f, 8f), 1e-4f);
        Assert.That(PitWallBoard.RoofAlpha(5f, 2.4f, 8f), Is.InRange(0.3f, 0.7f));
    }
}
