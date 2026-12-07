using Draftmaster.Sim;
using NUnit.Framework;

// When a crash brings out the caution by itself, before anything has stopped (FullCourseCaution).
public class CrashTallyTests
{
    const float Lap = 2367f;
    CrashTally _tally;

    [SetUp]
    public void Field()
    {
        _tally = new CrashTally();
        for (int id = 0; id < 10; id++) _tally.Look(id, 0f, false, false, 1000f - 10f * id, 0f);
    }

    void Hit(int id, float damage, float distance, float now) => _tally.Look(id, damage, false, false, distance, now);
    bool Crash(float now) => _tally.IsCrash(now, Lap, out _);

    [Test]
    public void ThreeCarsMildlyDamagedTogetherIsACrash()
    {
        Hit(0, 0.06f, 1000f, 10f);
        Hit(1, 0.05f, 990f, 11f);
        Assert.IsFalse(Crash(11f), "two cars rubbing");
        Hit(2, 0.05f, 1100f, 12f);
        Assert.IsTrue(_tally.IsCrash(12f, Lap, out int cars));
        Assert.AreEqual(3, cars);
        Assert.IsFalse(Crash(30f), "long over");
    }

    [Test]
    public void RacingContactIsNoCrash()
    {
        for (int id = 0; id < 10; id++) Hit(id, 0.02f, 1000f, 10f);
        Assert.IsFalse(Crash(10f));
    }

    [Test]
    public void SeparateScrapesRoundTheLapAreNoCrash()
    {
        Hit(0, 0.1f, 100f, 10f);
        Hit(1, 0.1f, 900f, 10f);
        Hit(2, 0.1f, 1700f, 10f);
        Assert.IsFalse(Crash(10f));
    }

    [Test]
    public void ACrashAcrossTheEndOfTheLapIsOneCrash()
    {
        Hit(0, 0.1f, Lap - 50f, 10f);
        Hit(1, 0.1f, 20f, 10f);
        Hit(2, 0.1f, 60f, 10f);
        Assert.IsTrue(Crash(10f));
    }

    [Test]
    public void TwoCarsTanglingWithOneSidewaysIsACrash_OneAloneIsNot()
    {
        _tally.Look(0, 0.1f, true, false, 1000f, 10f);
        Assert.IsFalse(Crash(10f));
        Hit(1, 0.05f, 990f, 10.5f);
        Assert.IsTrue(Crash(10.5f));
    }

    [Test]
    public void ACarSpunRightRoundIsACrashOnItsOwn()
    {
        _tally.Look(0, 0f, true, true, 1000f, 10f);
        Assert.IsTrue(Crash(10f));
    }

    [Test]
    public void DamageACarAlreadyHadAndRepairsCountForNothing()
    {
        for (int id = 20; id < 24; id++) _tally.Look(id, 0.8f, false, false, 500f, 10f);
        Assert.IsFalse(Crash(10f), "already bent");
        for (int id = 20; id < 24; id++) _tally.Look(id, 0f, false, false, 500f, 11f);
        Assert.IsFalse(Crash(11f), "mended");
    }

    [Test]
    public void SmallKnocksAddUpOnlyWithinTheWindow()
    {
        for (int id = 0; id < 3; id++) { Hit(id, 0.03f, 1000f, 10f); Hit(id, 0.06f, 1000f, 30f); }
        Assert.IsFalse(Crash(30f));
        for (int id = 0; id < 3; id++) Hit(id, 0.08f, 1000f, 31f);
        Assert.IsTrue(Crash(31f));
    }
}
