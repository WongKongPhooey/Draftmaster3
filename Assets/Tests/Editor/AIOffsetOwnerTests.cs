using Draftmaster.Sim;
using NUnit.Framework;

// Which system may move an AI car across the road (AIOffsetOwner). Engine-free: also runs in Tools/HeadlessTests.
public class AIOffsetOwnerTests
{
    AIOffsetOwner _owner;

    [SetUp]
    public void ACarNobodyHas() => _owner = new AIOffsetOwner();

    [Test]
    public void ACarNobodyHasIsAnybodysToMove([Values] AISystem by)
    {
        Assert.IsTrue(_owner.Set(by));
        Assert.AreEqual(by, _owner.System);
        Assert.IsTrue(_owner.Set(by), "and it goes on moving it");
    }

    [TestCase(AISystem.Formation, AISystem.Racing)]
    [TestCase(AISystem.Pit, AISystem.Racing)]
    [TestCase(AISystem.Pit, AISystem.Formation)]
    [TestCase(AISystem.Practice, AISystem.Racing)]
    public void OneSystemCannotUndoAnother_WhicheverRunsLast(AISystem winner, AISystem loser)
    {
        Assert.IsTrue(_owner.Set(loser));
        Assert.IsTrue(_owner.Set(winner));
        Assert.IsFalse(_owner.Set(loser));
        Assert.AreEqual(winner, _owner.System);
    }

    [Test]
    public void LettingGoOpensItToTheRest()
    {
        _owner.Set(AISystem.Pit);
        _owner.LetGo(AISystem.Pit);
        Assert.IsNull(_owner.System);
        Assert.IsTrue(_owner.Set(AISystem.Racing));
    }

    [Test]
    public void ASystemThatDoesNotHaveItCannotLetItGo()
    {
        _owner.Set(AISystem.Pit);
        _owner.LetGo(AISystem.Racing);   // the racing brain switched off on pit road
        Assert.AreEqual(AISystem.Pit, _owner.System);
    }

    [Test]
    public void AHandoverGoesEitherWay()
    {
        _owner.Set(AISystem.Formation);
        _owner.HandTo(AISystem.Racing);   // the green
        Assert.AreEqual(AISystem.Racing, _owner.System);
        Assert.IsTrue(_owner.Set(AISystem.Racing));
        _owner.HandTo(AISystem.Formation);   // a caution
        Assert.IsFalse(_owner.Set(AISystem.Racing));
        _owner.Clear();
        Assert.IsNull(_owner.System);
    }
}
