using Draftmaster.Sim;
using NUnit.Framework;

// The pack's wake and the slingshot (Draftmaster.Sim.PackAir). Engine-free: also runs headless.
public class PackAirTests
{
    // Josh, 2026-12-27: could not stay with the pack with the draft gauge around half full.
    [Test]
    public void HalfATowIsEnoughToStayWithThePackAndCloseUp()
    {
        const float line = 198f, plate = 190f;
        float At(float tow, float mph) => plate * (1f + PackAir.TowTopSpeedGain * PackAir.TowWorth(tow)
            * System.Math.Max(PlateDraft.SpeedShare(mph, plate), PackAir.SpeedShare(mph, plate)));
        Assert.Greater(At(0.5f, plate), line + 4f, "closes up");
        Assert.Greater(At(0.25f, plate), line, "holds on");
        Assert.Less(At(0.1f, plate), line, "but a sniff of one is not a tow");
        // A car that has scrubbed off ten mph is towed back up, not dropped...
        Assert.Greater(At(0.5f, 180f), line);
        // ...and a field getting going off the green is not pulled together.
        Assert.AreEqual(0f, PackAir.SpeedShare(150f, plate));
    }

    const float Dt = 0.02f;
    const float LinePush = 0.045f;   // RestrictorPlate.PushTopSpeedGain x the superspeedway pushScale: a full line

    static float ChargeAfter(float charge, float tow, float seconds)
    {
        for (int i = 0; i < (int)System.Math.Round(seconds / Dt); i++) charge = PackAir.StepCharge(charge, tow, Dt);
        return charge;
    }

    [Test]
    public void ACarDroppedOffTheBackIsQuickerThanTheLineItIsChasing()
    {
        for (float gap = 50f; gap <= 450f; gap += 50f)
            Assert.Greater(PackAir.WakeTopSpeedGain * PackAir.Wake(gap), LinePush, $"{gap} m back it never catches up");
    }

    [Test]
    public void TheWakeLeavesACarInLineAloneAndDoesNotReachHalfwayRoundTheLap()
    {
        Assert.AreEqual(0f, PackAir.Wake(7.4f));
        Assert.AreEqual(0f, PackAir.Wake(-20f));
        Assert.AreEqual(0f, PackAir.Wake(PackAir.WakeEndM));
        Assert.AreEqual(0f, PackAir.Wake(float.MaxValue));
        Assert.AreEqual(1f, PackAir.Wake(200f), 1e-5f);
    }

    [Test]
    public void TuckedInTheRunBuildsButIsNotSpent()
    {
        float charge = ChargeAfter(0f, 0.9f, PackAir.ChargeSeconds);
        Assert.AreEqual(0.9f, charge, 1e-3f);
        Assert.AreEqual(0f, PackAir.Slingshot(charge, 0.9f), 1e-3f);
        // Clipping the tow for a moment is not a run.
        Assert.Less(ChargeAfter(0f, 0.9f, 0.2f), 0.2f);
    }

    [Test]
    public void PullingOutSpendsTheRunOverAFewSeconds()
    {
        float charge = 0.9f;
        Assert.AreEqual(0.9f, PackAir.Slingshot(charge, 0f), 1e-5f);
        Assert.Greater(PackAir.Slingshot(ChargeAfter(charge, 0f, 2f), 0f), 0.55f);
        Assert.Less(PackAir.Slingshot(ChargeAfter(charge, 0f, 15f), 0f), 0.05f);
    }

    [Test]
    public void NeverInATowNoRun()
    {
        Assert.AreEqual(0f, PackAir.Slingshot(ChargeAfter(0f, 0f, 10f), 0f));
    }
}
