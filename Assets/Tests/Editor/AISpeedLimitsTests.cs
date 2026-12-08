using Draftmaster.Sim;
using NUnit.Framework;

// Which system's speed limit an AI car keeps to (AISpeedLimits). Engine-free: also runs in Tools/HeadlessTests.
public class AISpeedLimitsTests
{
    const float None = float.MaxValue;

    AISpeedLimits _limits;
    float _carried;   // SplineDriver's serialised field: what the car keeps to with no limit set

    [SetUp]
    public void ACarWithNoLimit()
    {
        _limits = new AISpeedLimits();
        _carried = None;
    }

    float InForce => _limits.InForce(_carried);
    void Set(AISpeedLimit which, float mph) => _limits.Set(which, mph);
    void Clear(AISpeedLimit which) => _limits.Clear(which, ref _carried);

    [Test]
    public void WithNoneSetTheCarKeepsToTheCarriedOne()
    {
        Assert.AreEqual(None, InForce);
        _carried = 60f;
        Assert.AreEqual(60f, InForce);
    }

    [Test]
    public void TheLowestDoesNotWin()
    {
        Set(AISpeedLimit.Formation, 12f);
        Set(AISpeedLimit.Pit, 200f);   // let go out of its box
        Assert.AreEqual(200f, InForce);
    }

    [TestCase(AISpeedLimit.Formation, AISpeedLimit.Racing)]
    [TestCase(AISpeedLimit.Pit, AISpeedLimit.Racing)]
    [TestCase(AISpeedLimit.Pit, AISpeedLimit.Formation)]
    [TestCase(AISpeedLimit.Practice, AISpeedLimit.Racing)]
    public void OneSystemCannotUndoAnother_WhicheverRunsLast(AISpeedLimit winner, AISpeedLimit loser)
    {
        Set(winner, 40f);
        Set(loser, None);
        Assert.AreEqual(40f, InForce);
        Set(loser, 5f);
        Set(winner, 41f);
        Assert.AreEqual(41f, InForce);
    }

    [Test]
    public void ALimitOfNoneIsStillALimit()
    {
        _carried = 60f;                     // the pace lap's last
        Set(AISpeedLimit.Racing, None);     // and the racing brain saying go
        Assert.AreEqual(None, InForce);
    }

    [Test]
    public void AtTheGreenTheCarCarriesThePaceLapsLimitUntilTheRacingBrainHasIt()
    {
        Set(AISpeedLimit.Formation, 50f);
        Clear(AISpeedLimit.Formation);
        Assert.AreEqual(50f, InForce);
        Set(AISpeedLimit.Racing, None);
        Assert.AreEqual(None, InForce);
    }

    [Test]
    public void AsACautionComesOutTheCarCarriesTheRacingLimitNotAnOldOneOfTheFormations()
    {
        Set(AISpeedLimit.Formation, 50f);   // the pace lap
        Clear(AISpeedLimit.Formation);
        Set(AISpeedLimit.Racing, 170f);
        Clear(AISpeedLimit.Racing);         // the yellow
        Assert.AreEqual(170f, InForce);
        Set(AISpeedLimit.Formation, 160f);
        Assert.AreEqual(160f, InForce);
    }

    [Test]
    public void ClearingALimitThatWasNotInForceChangesNothing()
    {
        Set(AISpeedLimit.Racing, 150f);
        Set(AISpeedLimit.Pit, 45f);
        Clear(AISpeedLimit.Racing);         // the racing brain switched off on pit road
        Assert.AreEqual(45f, InForce);
        Clear(AISpeedLimit.Pit);
        Assert.AreEqual(45f, InForce);
        Clear(AISpeedLimit.Pit);
        Assert.AreEqual(45f, InForce);
    }

    [Test]
    public void ASystemReadsItsOwnLimit()
    {
        Assert.AreEqual(None, _limits.Of(AISpeedLimit.Pit));
        Set(AISpeedLimit.Racing, 150f);
        Set(AISpeedLimit.Pit, 45f);
        Assert.AreEqual(150f, _limits.Of(AISpeedLimit.Racing));
        Assert.AreEqual(45f, _limits.Of(AISpeedLimit.Pit));
        _limits.ClearAll();
        Assert.IsFalse(_limits.IsSet(AISpeedLimit.Racing));
        Assert.AreEqual(None, _limits.Of(AISpeedLimit.Pit));
        Assert.AreEqual(_carried, InForce);
    }
}
