using NUnit.Framework;
using Draftmaster.Sim;

// The player's stop booked for them after a wreck that did more than 15% damage (DriveModeController).
public class WreckDamageCallTests
{
    [Test]
    public void OneWreckPastFifteenPercent_CallsOnce()
    {
        var call = new WreckDamageCall();
        Assert.IsFalse(call.Step(0f, 0.02f));    // what it had already
        Assert.IsFalse(call.Step(10f, 0.10f));   // first hit: 8%
        Assert.IsTrue(call.Step(11f, 0.20f));    // second hit 1 s later: 18% in this wreck
        Assert.IsFalse(call.Step(12f, 0.30f));   // more of the same wreck: already called
    }

    [Test]
    public void ScrapesSpreadOut_AreSeparateWrecks()
    {
        var call = new WreckDamageCall();
        call.Step(0f, 0f);
        Assert.IsFalse(call.Step(10f, 0.10f));
        Assert.IsFalse(call.Step(20f, 0.20f));   // 10 s later: a new wreck of 10%
        Assert.IsFalse(call.Step(40f, 0.30f));
        Assert.IsTrue(call.Step(42f, 0.36f));    // 16% in this one
    }

    [Test]
    public void ExactlyFifteen_IsNotMoreThanFifteen()
    {
        var call = new WreckDamageCall();
        call.Step(0f, 0f);
        Assert.IsFalse(call.Step(1f, 0.15f));
    }

    [Test]
    public void AfterARepair_TheNextWreckCanCallAgain()
    {
        var call = new WreckDamageCall();
        call.Step(0f, 0f);
        Assert.IsTrue(call.Step(1f, 0.3f));
        Assert.IsFalse(call.Step(2f, 0.05f));    // repaired in the pits
        Assert.IsFalse(call.Step(3f, 0.1f));
        Assert.IsTrue(call.Step(4f, 0.25f));
    }

    [Test]
    public void DamageAlreadyOnTheCarAtTheStart_IsNotAWreck()
    {
        var call = new WreckDamageCall();
        Assert.IsFalse(call.Step(0f, 0.5f));
        Assert.IsFalse(call.Step(1f, 0.5f));
    }
}
