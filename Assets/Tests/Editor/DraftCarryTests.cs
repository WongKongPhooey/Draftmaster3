using Draftmaster.Sim;
using NUnit.Framework;

// Pulling out of a tow to pass keeps the run for a few seconds instead of losing it in one physics step
// (Draftmaster.Sim.DraftCarry, read by PlayerVehicleController's forward-speed ceiling). Engine-free: also runs headless.
public class DraftCarryTests
{
    const float Top = 80f;      // m/s, ~179 mph: the car's clean-air top speed
    const float Dt = 0.02f;     // a physics step

    // The car's forward speed stepped at full throttle with nothing but the ceiling holding it (the accel curve and the
    // tow's extra pull would push it past its top speed otherwise), as PlayerVehicleController steps it.
    static float StepAtFullThrottle(ref float carried, float speed, float topMps)
    {
        float ceiling = DraftCarry.Ceiling(topMps, System.Math.Min(carried, speed), Dt);
        speed = System.Math.Min(speed + 2f * Dt, ceiling);
        carried = DraftCarry.Carried(ceiling, speed);
        return speed;
    }

    [Test]
    public void ARunOutOfTheTowIsKeptLongEnoughToGetPast()
    {
        // In the tow at 83 m/s (~186 mph, 3 m/s on the car ahead), then out of it: its own top speed is back to Top.
        float speed = 83f, carried = 83f, gained = 0f, afterOneSecond = 0f;
        for (int i = 1; i <= 500; i++)   // 10 s
        {
            speed = StepAtFullThrottle(ref carried, speed, Top);
            gained += (speed - Top) * Dt;   // on a car holding Top in clean air
            if (i == 50) afterOneSecond = speed - Top;
        }
        // Most of the run is still there a second after pulling out (it used to be gone in one step)...
        Assert.Greater(afterOneSecond, 0.8f * 3f);
        // ...and it is worth more than two car lengths on the car it is passing (it gained nothing at all before).
        Assert.Greater(gained, 12f);
        // But it is worn away: ten seconds on, the car is back near its own top speed.
        Assert.Less(speed - Top, 0.7f);
    }

    [Test]
    public void SoloTopSpeedDoesNotMove()
    {
        // Never towed: full throttle levels off exactly at top speed, however long it is held.
        float speed = 70f, carried = 0f;
        for (int i = 0; i < 2000; i++) speed = StepAtFullThrottle(ref carried, speed, Top);
        Assert.AreEqual(Top, speed, 1e-4f);
        Assert.AreEqual(0f, DraftCarry.Surplus(carried, Top), 1e-4f);
    }

    [Test]
    public void ARisingCeilingIsTakenAtOnce()
    {
        // Finding a tow: the new, higher top speed is the ceiling straight away (nothing to carry).
        Assert.AreEqual(88f, DraftCarry.Ceiling(88f, 80f, Dt), 1e-5f);
        Assert.AreEqual(88f, DraftCarry.Ceiling(88f, 0f, Dt), 1e-5f);
    }

    [Test]
    public void ACarThatLiftsOrBrakesBanksNothing()
    {
        // Carrying a run, then on the brakes to 60 m/s: what it carries is what it is doing, under its top speed - the
        // next step's ceiling is plain top speed, not the old run.
        float carried = DraftCarry.Carried(84f, 60f);
        Assert.AreEqual(60f, carried, 1e-5f);
        Assert.AreEqual(Top, DraftCarry.Ceiling(Top, carried, Dt), 1e-5f);
        Assert.AreEqual(0f, DraftCarry.Surplus(carried, Top), 1e-5f);
    }

    [Test]
    public void TheSurplusHalvesInAboutFourSeconds()
    {
        // Exponential, time constant DraftCarry.Seconds: e^-(t/6) = 0.5 at t = 6 ln 2 = 4.16 s, whatever the step size.
        float carried = Top + 4f;
        for (int i = 0; i < 208; i++) carried = DraftCarry.Ceiling(Top, carried, Dt);   // 4.16 s
        Assert.AreEqual(2f, carried - Top, 0.02f);
        float big = DraftCarry.Ceiling(Top, Top + 4f, 4.16f);
        Assert.AreEqual(2f, big - Top, 0.02f);
    }
}
