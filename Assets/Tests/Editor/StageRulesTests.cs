using Draftmaster.Sim;
using NUnit.Framework;

// Stage racing (Draftmaster.Sim.StageRules). Engine-free: also runs headless.
public class StageRulesTests
{
    [TestCase(5, 0, 0, 0)]      // a five-lap career race: no room for a caution in it
    [TestCase(15, 1, 5, 0)]     // Daytona
    [TestCase(25, 1, 8, 0)]     // Texas
    [TestCase(60, 2, 15, 30)]
    public void OneStageEndIsAtAThirdAndTwoAreAtAQuarterAndHalf(int laps, int ends, int first, int second)
    {
        Assert.AreEqual(ends, StageRules.StageEnds(laps));
        Assert.AreEqual(first, StageRules.EndLap(laps, 1));
        Assert.AreEqual(second, StageRules.EndLap(laps, 2));
    }

    [Test]
    public void TheFirstEightScoreEightDownToOne()
    {
        int total = 0;
        for (int p = 1; p <= 40; p++) total += StageRules.Points(p);
        Assert.AreEqual(8, StageRules.Points(1));
        Assert.AreEqual(1, StageRules.Points(8));
        Assert.AreEqual(0, StageRules.Points(9));
        Assert.AreEqual(0, StageRules.Points(0));
        Assert.AreEqual(36, total);
    }

    [Test]
    public void TheCautionWaitsForTheMainGroup()
    {
        Assert.IsFalse(StageRules.GroupHome(0, 5f, 0f), "nobody has finished the stage");
        Assert.IsFalse(StageRules.GroupHome(20, 8f, 2f), "the pack is still crossing");
        Assert.IsFalse(StageRules.GroupHome(3, 400f, 2f), "eight places pay and only three are settled");
        Assert.IsTrue(StageRules.GroupHome(30, 200f, 3f), "the pack is home, a straggler is 200 m back");
        Assert.IsTrue(StageRules.GroupHome(3, 400f, StageRules.MaxWaitSeconds), "strung out: it does not wait for ever");
        Assert.IsTrue(StageRules.GroupHome(5, float.PositiveInfinity, 1f), "there is nobody else to come");
    }

    [Test]
    public void TheLastTwoLapsAreTheRunIn()
    {
        Assert.AreEqual(0f, StageRules.RunIn01(2.9f, 5));
        Assert.AreEqual(1f, StageRules.RunIn01(3.3f, 5));
        Assert.AreEqual(1f, StageRules.RunIn01(5f, 5));
        Assert.AreEqual(0f, StageRules.RunIn01(3.3f, 0), "no stage to run in to");
    }

    [Test]
    public void OnTheRunInDriversShoveLongerRestLessAndRunTheEngineHotter()
    {
        Assert.Greater(BumpDraft.PhaseSeconds(true, 0.5f, 0.5f, 1f), BumpDraft.PhaseSeconds(true, 0.5f, 0.5f));
        Assert.Less(BumpDraft.PhaseSeconds(false, 0.5f, 0.5f, 1f), 0.5f * BumpDraft.PhaseSeconds(false, 0.5f, 0.5f));
        Assert.Greater(BumpDraft.ClosingMps(3f, 3f, 1.2f, 1f), BumpDraft.ClosingMps(3f, 3f, 1.2f));
        Assert.Less(BumpDraft.ClosingMps(0.05f, 0f, 1.2f, 1f), 1.5f, "meets the bumper well under the 3 m/s that does damage");
        Assert.AreEqual(EngineTemp.BackOffFromC, EngineTemp.BackOffC(0f));
        Assert.AreEqual(EngineTemp.CooledC, EngineTemp.BackInC(0f));
        Assert.Greater(EngineTemp.BackOffC(1f), EngineTemp.OverheatC);
        // Still short of the top of the gauge, where the engine blows.
        Assert.Less(EngineTemp.BackOffC(1f), EngineTemp.MaxC - 3f);
        Assert.Less(EngineTemp.BackInC(1f), EngineTemp.BackOffC(1f));
    }
}
