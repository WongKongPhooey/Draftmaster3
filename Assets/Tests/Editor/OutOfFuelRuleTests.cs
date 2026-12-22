using Draftmaster.Sim;
using NUnit.Framework;

// A car with a dry tank gets nothing from its engine, whatever the driver (the player, Auto, the caution) asks for, and
// is held once it has coasted to a crawl.
public class OutOfFuelRuleTests
{
    static (float throttle, float brake) Pedals(bool dry, float mph, float throttle, float brake)
    {
        OutOfFuelRule.Pedals(dry, mph, ref throttle, ref brake);
        return (throttle, brake);
    }

    [Test]
    public void Dry_NoThrottleAtAnySpeed_AndItCoastsUnbraked()
    {
        foreach (float mph in new[] { 200f, 60f, 10f })
            Assert.AreEqual((0f, 0f), Pedals(true, mph, 1f, 0f), $"{mph} mph");
        Assert.AreEqual((0f, 0.4f), Pedals(true, 60f, 1f, 0.4f), "the driver's brake still works");
    }

    [Test]
    public void Dry_HeldOnTheBrakesOnceStopped_AndNoReverse()
    {
        Assert.AreEqual((0f, 1f), Pedals(true, 0f, 1f, 0f));
        Assert.AreEqual((0f, 1f), Pedals(true, OutOfFuelRule.HoldBelowMph, 1f, 0f));
        Assert.IsFalse(OutOfFuelRule.MayReverse(true));
    }

    [Test]
    public void WithFuel_ThePedalsAreTheDrivers()
    {
        Assert.AreEqual((1f, 0f), Pedals(false, 0f, 1f, 0f));
        Assert.AreEqual((0f, 1f), Pedals(false, 2f, 0f, 1f));
        Assert.IsTrue(OutOfFuelRule.MayReverse(false));
    }
}
