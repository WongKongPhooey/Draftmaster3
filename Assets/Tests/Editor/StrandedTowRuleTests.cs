using Draftmaster.Sim;
using NUnit.Framework;

// When a stopped player car is offered the tow back to the pits. The damage gate stays for races (grid holds and
// caution queues stop undamaged cars on purpose); practice and qualifying offer it to any car stuck on the
// circuit, after a longer wait so a recoverable spin does not flash the prompt.
public class StrandedTowRuleTests
{
    const float DamageAtLeast = 0.12f, DamagedWait = 3f, UndamagedWait = 6f;

    static bool Offer(float stoppedFor, float damage, bool practiceLike, bool requireDamage = true) =>
        StrandedTowRule.Offer(stoppedFor, damage, practiceLike, requireDamage, DamageAtLeast, DamagedWait, UndamagedWait);

    [Test]
    public void WreckedCar_IsOffered_AfterTheShortWait_InAnySession()
    {
        Assert.IsFalse(Offer(2.9f, 0.3f, practiceLike: false));
        Assert.IsTrue(Offer(3f, 0.3f, practiceLike: false));
        Assert.IsTrue(Offer(3f, 0.3f, practiceLike: true));
    }

    [Test]
    public void LightlyDamagedCar_StoppedInQualifying_IsOffered_AfterTheLongerWait()
    {
        // One moderate hit (~0.05) used to leave a stopped car with no tow at all.
        Assert.IsFalse(Offer(5f, 0.05f, practiceLike: true));
        Assert.IsTrue(Offer(6f, 0.05f, practiceLike: true));
        Assert.IsTrue(Offer(6f, 0f, practiceLike: true));
    }

    [Test]
    public void UndamagedCar_StoppedInARace_IsNeverOffered()
    {
        Assert.IsFalse(Offer(600f, 0.05f, practiceLike: false));
        Assert.IsFalse(Offer(600f, 0f, practiceLike: false));
    }

    [Test]
    public void RequireDamageOff_OffersAnyStoppedCar_AfterTheShortWait()
    {
        Assert.IsTrue(Offer(3f, 0f, practiceLike: false, requireDamage: false));
    }

    // Dry, Daytona 2026-12-22: Auto turned in for fuel and rolled to a stop on pit road, short of its box.
    [Test]
    public void DeadEngine_StoppedOnPitRoadShortOfItsBox_CanBeTowed()
    {
        Assert.IsTrue(StrandedTowRule.MayTowFrom(onPitRoad: true, inOwnBox: false, engineDead: true, towCrewOnIt: false));
        Assert.IsFalse(StrandedTowRule.MayTowFrom(true, inOwnBox: true, engineDead: true, towCrewOnIt: false), "being filled");
        Assert.IsFalse(StrandedTowRule.MayTowFrom(true, false, engineDead: true, towCrewOnIt: true), "already towed");
        Assert.IsFalse(StrandedTowRule.MayTowFrom(true, false, engineDead: false, towCrewOnIt: false), "only parked");
        Assert.IsTrue(StrandedTowRule.MayTowFrom(false, false, engineDead: false, towCrewOnIt: false), "on the circuit");
    }

    [Test]
    public void NotStopped_IsNeverOffered()
    {
        Assert.IsFalse(Offer(-1f, 1f, practiceLike: true));
    }

    [Test]
    public void TowedCar_IsHeld_ForTheImpound_ThenReleased()
    {
        const float At = 50f, Hold = StrandedTowRule.DefaultImpoundSeconds;
        Assert.AreEqual(90f, Hold, "a tow costs a minute and a half");
        Assert.AreEqual(Hold, StrandedTowRule.ImpoundLeft(At, At, Hold), 1e-4f);
        Assert.AreEqual(Hold - 30f, StrandedTowRule.ImpoundLeft(At, At + 30f, Hold), 1e-4f);
        Assert.AreEqual(0f, StrandedTowRule.ImpoundLeft(At, At + Hold, Hold));
        Assert.AreEqual(0f, StrandedTowRule.ImpoundLeft(At, At + Hold + 10f, Hold));
    }

    [Test]
    public void TowedCar_GetsNoOrdinaryStop_UntilTheTowCrewAreDone()
    {
        Assert.IsTrue(StrandedTowRule.CrewHaveCar(true, 27f, beingDriven: false), "held");
        Assert.IsTrue(StrandedTowRule.CrewHaveCar(true, 0f, beingDriven: false), "being repaired");
        Assert.IsFalse(StrandedTowRule.CrewHaveCar(true, 0f, beingDriven: true), "driven out still bent");
        Assert.IsFalse(StrandedTowRule.CrewHaveCar(false, 0f, beingDriven: false), "no tow job on it");
    }

    [Test]
    public void NeverTowed_IsNeverHeld()
    {
        Assert.AreEqual(0f, StrandedTowRule.ImpoundLeft(-1f, 500f, 120f));
        Assert.AreEqual(0f, StrandedTowRule.ImpoundLeft(10f, 10f, 0f));
    }
}
