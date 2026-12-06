using Draftmaster.Sim;
using NUnit.Framework;

// Bent bodywork drags with speed, and never holds a car at a standstill (Draftmaster.Sim.BodyworkDrag).
public class BodyworkDragTests
{
    const float Full = 3f, RampMph = 30f;

    [Test]
    public void AWreckedCarAtRestIsNotHeld()
    {
        Assert.AreEqual(0f, BodyworkDrag.Decel(1f, Full, 0f, RampMph));
    }

    [Test]
    public void RacingSpeedPaysInFull()
    {
        Assert.AreEqual(3f, BodyworkDrag.Decel(1f, Full, 80f, RampMph), 1e-4f);
        Assert.AreEqual(1.5f, BodyworkDrag.Decel(0.5f, Full, 80f, RampMph), 1e-4f);
        Assert.AreEqual(3f, BodyworkDrag.Decel(1f, Full, -20f, RampMph), 1e-4f, "rolling backwards too");
        Assert.AreEqual(0f, BodyworkDrag.Decel(0f, Full, 80f, RampMph));
    }

    // The bug: floored on grass, fully damaged. PlayerVehicleController's numbers for the Cup car (8 m/s2 off the line,
    // grassPower 0.55, wheelspin throwing away up to 0.6 of it below 9 m/s, grass drag ramped to an 8 mph crawl) -
    // it has to get going faster than the 4 mph the tow calls stopped.
    [Test]
    public void AFullyDamagedCarDrivesOutOfTheGrass()
    {
        const float dt = 0.02f;
        float crawl = 8f / 2.237f;
        float Push(float speed)
        {
            float spin = speed < 9f ? 1f - speed / 9f : 0f;
            return 8f * 0.55f * (1f - 0.6f * spin);
        }
        float grassRamp = 6f * crawl / Push(crawl);

        float v = 0f;
        for (int i = 0; i < 500; i++)
        {
            float drag = 6f * System.Math.Min(1f, v / grassRamp) + BodyworkDrag.Decel(1f, Full, v, RampMph);
            v = System.Math.Max(0f, v + Push(v) * dt - drag * dt);
        }
        Assert.Greater(v * 2.237f, 4.5f);
        Assert.Less(v * 2.237f, 8f, "still slower than an undamaged car");
    }
}
