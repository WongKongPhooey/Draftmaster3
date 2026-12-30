using Draftmaster.Sim;
using NUnit.Framework;

// The player's car wrecked past driving: no engine for them or for Auto, on the brakes till it stops, and the tow is
// the only way home.
public class WreckedCarRuleTests
{
    static (float throttle, float brake) Pedals(bool wrecked, float mph, float throttle, float brake)
    {
        WreckedCarRule.Pedals(wrecked, mph, ref throttle, ref brake);
        return (throttle, brake);
    }

    [Test]
    public void ABigHitOrTwoCanStillBeDrivenIn()
    {
        Assert.IsFalse(WreckedCarRule.TooDamagedToDrive(0f, 0f, 0));
        Assert.IsFalse(WreckedCarRule.TooDamagedToDrive(0.18f, 0.05f, 0), "one full-severity hit");
        Assert.IsFalse(WreckedCarRule.TooDamagedToDrive(0.4f, 0.1f, 0));
    }

    [Test]
    public void HeavyDamage_DeepDents_OrAWheelOff_FinishTheCar()
    {
        Assert.IsTrue(WreckedCarRule.TooDamagedToDrive(WreckedCarRule.DamageAtLeast, 0.05f, 0));
        Assert.IsTrue(WreckedCarRule.TooDamagedToDrive(0.3f, WreckedCarRule.DentAtLeast, 0));
        Assert.IsTrue(WreckedCarRule.TooDamagedToDrive(0.1f, 0f, 1));
    }

    [Test]
    public void Wrecked_NoThrottle_BrakedToAStop_AndHeldThere()
    {
        Assert.AreEqual((0f, WreckedCarRule.RollBrake), Pedals(true, 150f, 1f, 0f));
        Assert.AreEqual((0f, 0.8f), Pedals(true, 150f, 1f, 0.8f), "a harder brake still works");
        Assert.AreEqual((0f, 1f), Pedals(true, 0f, 1f, 0f));
    }

    [Test]
    public void NotWrecked_ThePedalsAreTheDrivers()
    {
        Assert.AreEqual((1f, 0f), Pedals(false, 0f, 1f, 0f));
        Assert.AreEqual((0f, 0.1f), Pedals(false, 100f, 0f, 0.1f));
    }

    [Test]
    public void TheTowIsOfferedOnceItHasStopped_OnTheCircuitOrPitRoad()
    {
        // StrandedTow counts a car that cannot move as damage 1, with a dead engine.
        Assert.IsTrue(StrandedTowRule.Offer(3f, 1f, false, true, 0.12f, 3f, 6f));
        Assert.IsTrue(StrandedTowRule.MayTowFrom(onPitRoad: true, inOwnBox: false, engineDead: true, towCrewOnIt: false));
        Assert.IsFalse(StrandedTowRule.MayTowFrom(onPitRoad: true, inOwnBox: true, engineDead: true, towCrewOnIt: false));
    }
}
