using NUnit.Framework;
using Draftmaster.Sim;

// EditMode coverage for the extra sparks of a real crash: racing contact gets none of them, a harder hit throws
// more, and a car sliding broadside sparks more than one running straight.
public class CrashSparksTests
{
    const float Min = 5f, Full = 18f, Scrape = 0.1f;

    [Test]
    public void Strength_RacingContactAndWallScrapeAreNotACrash()
    {
        Assert.AreEqual(0f, CrashSparks.Strength(2f, 0f, Min, Full, Scrape), "door rub");
        Assert.AreEqual(0f, CrashSparks.Strength(1f, 80f, Min, Full, Scrape), "grinding down the wall at full speed");
    }

    [Test]
    public void Strength_GrowsWithTheHit_AndCaps()
    {
        float soft = CrashSparks.Strength(8f, 0f, Min, Full, Scrape);
        float hard = CrashSparks.Strength(14f, 0f, Min, Full, Scrape);
        Assert.Greater(soft, 0f);
        Assert.Greater(hard, soft);
        Assert.AreEqual(1f, CrashSparks.Strength(40f, 60f, Min, Full, Scrape));
        Assert.Greater(CrashSparks.Strength(8f, 50f, Min, Full, Scrape), soft, "speed along the wall adds to a real hit");
    }

    [Test]
    public void Count_NoneWithoutACrash_ThenUpToTheMost()
    {
        Assert.AreEqual(0, CrashSparks.Count(0f, 90));
        Assert.AreEqual(1, CrashSparks.Count(0.001f, 90));
        Assert.AreEqual(45, CrashSparks.Count(0.5f, 90));
        Assert.AreEqual(90, CrashSparks.Count(2f, 90));
    }

    [Test]
    public void StreamBoost_OnlyWhileHot()
    {
        Assert.AreEqual(1f, CrashSparks.StreamBoost(0f, 2.5f));
        Assert.AreEqual(2.5f, CrashSparks.StreamBoost(1f, 2.5f), 1e-5f);
        Assert.AreEqual(1f, CrashSparks.StreamBoost(1f, 0f), "a boost never thins the sparks out");
    }

    [Test]
    public void SlideBoost_StraightIsUnchanged_BroadsideAndBackwardsAreFull()
    {
        Assert.AreEqual(1f, CrashSparks.SlideBoost(0f, 2.5f), 1e-5f);
        Assert.Less(CrashSparks.SlideBoost(8f, 2.5f), 1.05f, "ordinary cornering slip barely counts");
        Assert.AreEqual(2.5f, CrashSparks.SlideBoost(90f, 2.5f), 1e-4f);
        Assert.AreEqual(2.5f, CrashSparks.SlideBoost(-90f, 2.5f), 1e-4f);
        Assert.AreEqual(2.5f, CrashSparks.SlideBoost(180f, 2.5f), 1e-4f);
    }
}
