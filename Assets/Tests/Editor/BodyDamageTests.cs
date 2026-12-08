using Draftmaster.Sim;
using NUnit.Framework;

// The damage figure a hit adds (VehicleDamage.DamageLevel).
public class BodyDamageTests
{
    const float Accrual = 0.18f;

    [Test]
    public void ARealHitCountsInFull()
    {
        Assert.AreEqual(0.18f, BodyDamage.Gain(1f, Accrual, 0.08f), 1e-4f, "flat into the wall");
        Assert.AreEqual(0.07f, BodyDamage.Gain(0.4f, Accrual, 0.014f), 0.01f, "a decent knock");
    }

    [Test]
    public void LeaningOnACarForSecondsAddsOnlyWhatShows()
    {
        float damage = 0f;
        for (int step = 0; step < 100; step++) damage += BodyDamage.Gain(0.4f, Accrual, 0.00004f);
        Assert.Less(damage, 0.03f);
    }

    [Test]
    public void AHitThatFoldsNothingMoreAddsNothing()
    {
        Assert.AreEqual(0f, BodyDamage.Gain(1f, Accrual, 0f));
        Assert.AreEqual(0f, BodyDamage.Gain(1f, Accrual, -0.01f));
    }

    [Test]
    public void TwoCarsOnRailsEasingBackTogetherAreNotHittingEachOther()
    {
        Assert.AreEqual(0f, BodyDamage.ClosingMps(12f, true, true, 6f));
        Assert.AreEqual(0f, BodyDamage.ClosingMps(6f, false, true, 6f));
        Assert.AreEqual(12f, BodyDamage.ClosingMps(12f, false, false, 6f), "racing, it is all real");
        Assert.AreEqual(8f, BodyDamage.ClosingMps(20f, true, true, 6f), "nor does being on rails hide a real hit");
    }
}
