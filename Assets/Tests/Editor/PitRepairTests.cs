using Draftmaster.Sim;
using NUnit.Framework;

// A damaged car's pit stop is longer, by how damaged it is, and the dents come out over that time.
public class PitRepairTests
{
    [Test]
    public void HeavyDamageIsTwoMinutes_AndLightDamageIsSeconds()
    {
        Assert.AreEqual(0f, PitRepair.Seconds(0f));
        Assert.AreEqual(0f, PitRepair.Seconds(0.01f), "a scuff goes with the tyres");
        Assert.Less(PitRepair.Seconds(0.1f), 10f);
        Assert.That(PitRepair.Seconds(0.25f), Is.InRange(25f, 40f));
        Assert.AreEqual(120f, PitRepair.Seconds(0.6f), 1e-2f);
        Assert.AreEqual(120f, PitRepair.Seconds(1f), 1e-2f);
        Assert.AreEqual(120f, PitRepair.Seconds(3f), 1e-2f);
        for (float d = 0.02f; d < 0.6f; d += 0.02f)
            Assert.Less(PitRepair.Seconds(d), PitRepair.Seconds(d + 0.02f));
    }

    [Test]
    public void TheDamageComesOutBitByBit_AndStoppingAgainIsNoShortCut()
    {
        const float start = 0.5f, dt = 0.1f;
        float left = PitRepair.Seconds(start), damage = start;
        while (left > dt)
        {
            float before = damage;
            damage *= 1f - PitRepair.Share(dt, left);
            left -= dt;
            Assert.Less(damage, before);
            // What is left of the job is what the damage left on the car would take from scratch.
            if (damage >= PitRepair.FreeBelow) Assert.AreEqual(left, PitRepair.Seconds(damage), 0.05f);
        }
        Assert.AreEqual(1f, PitRepair.Share(dt, left), "all of it, at the end");
    }

    [Test]
    public void Clock()
    {
        Assert.AreEqual("8.2 s", PitRepair.Clock(8.2f));
        Assert.AreEqual("1:00", PitRepair.Clock(59.97f));
        Assert.AreEqual("1:32", PitRepair.Clock(91.3f));
        Assert.AreEqual("2:00", PitRepair.Clock(120f));
    }
}
