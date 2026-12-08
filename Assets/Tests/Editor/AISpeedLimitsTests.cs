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
    void Set(AISystem which, float mph) => _limits.Set(which, mph);
    void Clear(AISystem which) => _limits.Clear(which, ref _carried);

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
        Set(AISystem.Formation, 12f);
        Set(AISystem.Pit, 200f);   // let go out of its box
        Assert.AreEqual(200f, InForce);
    }

    [TestCase(AISystem.Formation, AISystem.Racing)]
    [TestCase(AISystem.Pit, AISystem.Racing)]
    [TestCase(AISystem.Pit, AISystem.Formation)]
    [TestCase(AISystem.Practice, AISystem.Racing)]
    public void OneSystemCannotUndoAnother_WhicheverRunsLast(AISystem winner, AISystem loser)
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
        Set(AISystem.Racing, None);     // and the racing brain saying go
        Assert.AreEqual(None, InForce);
    }

    [Test]
    public void AtTheGreenTheCarCarriesThePaceLapsLimitUntilTheRacingBrainHasIt()
    {
        Set(AISystem.Formation, 50f);
        Clear(AISystem.Formation);
        Assert.AreEqual(50f, InForce);
        Set(AISystem.Racing, None);
        Assert.AreEqual(None, InForce);
    }

    [Test]
    public void AsACautionComesOutTheCarCarriesTheRacingLimitNotAnOldOneOfTheFormations()
    {
        Set(AISystem.Formation, 50f);   // the pace lap
        Clear(AISystem.Formation);
        Set(AISystem.Racing, 170f);
        Clear(AISystem.Racing);         // the yellow
        Assert.AreEqual(170f, InForce);
        Set(AISystem.Formation, 160f);
        Assert.AreEqual(160f, InForce);
    }

    [Test]
    public void ClearingALimitThatWasNotInForceChangesNothing()
    {
        Set(AISystem.Racing, 150f);
        Set(AISystem.Pit, 45f);
        Clear(AISystem.Racing);         // the racing brain switched off on pit road
        Assert.AreEqual(45f, InForce);
        Clear(AISystem.Pit);
        Assert.AreEqual(45f, InForce);
        Clear(AISystem.Pit);
        Assert.AreEqual(45f, InForce);
    }

    [Test]
    public void ASystemReadsItsOwnLimit()
    {
        Assert.AreEqual(None, _limits.Of(AISystem.Pit));
        Set(AISystem.Racing, 150f);
        Set(AISystem.Pit, 45f);
        Assert.AreEqual(150f, _limits.Of(AISystem.Racing));
        Assert.AreEqual(45f, _limits.Of(AISystem.Pit));
        _limits.ClearAll();
        Assert.IsFalse(_limits.IsSet(AISystem.Racing));
        Assert.AreEqual(None, _limits.Of(AISystem.Pit));
        Assert.AreEqual(_carried, InForce);
    }
}
