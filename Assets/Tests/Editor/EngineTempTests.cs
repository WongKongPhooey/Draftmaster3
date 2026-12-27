using Draftmaster.Sim;
using NUnit.Framework;

// Engine temperature (EngineTemp): pushing overheats the engine in about two laps of Daytona, three quarters of a car
// length back (half of one on the pack tracks) holds it, more room or an empty lane cools it, and slowing down (a caution) cools everything.
public class EngineTempTests
{
    const float Mph = 1f / 2.237f;
    const float PlateMps = 190f * Mph;                 // Daytona's plate speed
    const float DaytonaLapSeconds = 2.5f * 3600f / 190f;  // 2.5 miles at pack speed: ~47 s
    const float Dt = 0.02f;

    // Centre-to-centre gap for a bumper-to-bumper gap of this many car lengths.
    static float Centre(float carLengths) => EngineTemp.CarLength * (1f + carLengths);

    static float SecondsToReach(float fromC, float toC, float cover, float speedShare)
    {
        float t = fromC, s = 0f;
        while (s < 1000f)
        {
            if (fromC < toC ? t >= toC : t <= toC) return s;
            t = EngineTemp.Step(t, cover, speedShare, Dt);
            s += Dt;
        }
        return float.PositiveInfinity;
    }

    [Test]
    public void PushingOverheatsTheEngineInAboutTwoLaps()
    {
        float share = EngineTemp.SpeedShare(PlateMps, PlateMps);
        Assert.AreEqual(1f, share, 1e-5f);
        // On the bumper (touching) and a half metre off it: both bump drafting.
        foreach (float bumper in new[] { 0f, 0.5f / EngineTemp.CarLength })
        {
            float laps = SecondsToReach(EngineTemp.NormalC, EngineTemp.OverheatC,
                                        EngineTemp.Cover(Centre(bumper), 0f), share) / DaytonaLapSeconds;
            Assert.That(laps, Is.InRange(1.5f, 2.6f), $"bumper gap {bumper:0.00} car lengths: overheated in {laps:0.00} laps");
        }
    }

    // Three quarters of a car length back; half of one on the pack tracks, so a line that isn't touching stays cool.
    [TestCase(EngineTemp.HoldCarLengths, EngineTemp.HoldGap)]
    [TestCase(EngineTemp.PackHoldCarLengths, EngineTemp.PackHoldGap)]
    public void AShortWayBackHoldsTheTemperature(float lengths, float holdGap)
    {
        float cover = EngineTemp.Cover(Centre(lengths), 0f, holdGap);
        Assert.AreEqual(EngineTemp.HoldCover, cover, 1e-4f);
        Assert.AreEqual(0f, EngineTemp.Rate(cover, 1f), 1e-4f);
        // Held where it is, hot or not.
        Assert.AreEqual(120f, EngineTemp.Step(120f, cover, 1f, 10f), 1e-3f);
        // A touch closer heats, a touch further cools.
        Assert.Greater(EngineTemp.Rate(EngineTemp.Cover(Centre(lengths - 0.15f), 0f, holdGap), 1f), 0f);
        Assert.Less(EngineTemp.Rate(EngineTemp.Cover(Centre(lengths + 0.15f), 0f, holdGap), 1f), 0f);
    }

    [Test]
    public void ACarLengthBackCools_MoreCleanAirCoolsQuicker_AnEmptyLaneQuickest()
    {
        float oneLength = EngineTemp.Rate(EngineTemp.Cover(Centre(1f), 0f), 1f);
        float twoLengths = EngineTemp.Rate(EngineTemp.Cover(Centre(2f), 0f), 1f);
        float emptyLane = EngineTemp.Rate(0f, 1f);
        Assert.Less(oneLength, 0f, "a car length back should cool");
        Assert.Less(twoLengths, oneLength, "more room should cool quicker");
        Assert.Less(emptyLane, twoLengths, "an empty lane should cool quickest");
        Assert.AreEqual(-EngineTemp.CoolRate, emptyLane, 1e-5f);

        // A car a lane over leaves our grille in clean air; nobody ahead within clean-air range either.
        Assert.AreEqual(0f, EngineTemp.Cover(Centre(0.1f), 3f), 1e-5f);
        Assert.AreEqual(0f, EngineTemp.Cover(Centre(EngineTemp.CleanCarLengths + 0.5f), 0f), 1e-5f);
        // A car behind us covers nothing.
        Assert.AreEqual(0f, EngineTemp.Cover(-Centre(0.1f), 0f), 1e-5f);

        // Pulled out into an empty lane, an overheating engine is back to normal running inside about a lap.
        float s = SecondsToReach(EngineTemp.OverheatC, EngineTemp.CooledC, 0f, 1f);
        Assert.Less(s, DaytonaLapSeconds, $"took {s:0} s to cool in clean air");
    }

    [Test]
    public void UnderCautionEverythingCools_EvenNoseToTail()
    {
        float share = EngineTemp.SpeedShare(55f * Mph, PlateMps);
        Assert.Less(share, 0.1f);
        float noseToTail = EngineTemp.Rate(EngineTemp.Cover(Centre(0f), 0f), share);
        Assert.Less(noseToTail, -0.6f * EngineTemp.CoolRate, $"nose to tail at caution speed: {noseToTail:0.000} °C/s");
        // Heat goes with speed: the same push at a short track's speed heats far slower than at pack speed.
        float slow = EngineTemp.Rate(1f, EngineTemp.SpeedShare(120f * Mph, PlateMps));
        Assert.Less(slow, EngineTemp.Rate(1f, 1f) * 0.5f);
    }

    [Test]
    public void TemperatureStaysBetweenNormalAndMax()
    {
        Assert.AreEqual(EngineTemp.NormalC, EngineTemp.Step(EngineTemp.NormalC, 0f, 1f, 60f), 1e-4f);
        Assert.AreEqual(EngineTemp.MaxC, EngineTemp.Step(EngineTemp.MaxC, 1f, 1f, 600f), 1e-4f);
        Assert.AreEqual(0f, EngineTemp.SpeedShare(0f, PlateMps));
        Assert.AreEqual(1f, EngineTemp.SpeedShare(2f * PlateMps, PlateMps));
    }

    [Test]
    public void AnOverheatedEngineLosesPower()
    {
        Assert.AreEqual(1f, EngineTemp.PowerFactor(EngineTemp.NormalC), 1e-6f);
        Assert.AreEqual(1f, EngineTemp.PowerFactor(EngineTemp.HotC), 1e-6f);
        Assert.AreEqual(1f, EngineTemp.TopSpeedFactor(EngineTemp.OverheatC), 1e-6f);
        Assert.AreEqual(1f - EngineTemp.MaxPowerLoss, EngineTemp.PowerFactor(EngineTemp.MaxC), 1e-6f);
        Assert.AreEqual(1f - EngineTemp.MaxTopSpeedLoss, EngineTemp.TopSpeedFactor(EngineTemp.MaxC), 1e-6f);
        Assert.Less(EngineTemp.PowerFactor(130f), 1f);
        Assert.Greater(EngineTemp.PowerFactor(130f), EngineTemp.PowerFactor(EngineTemp.MaxC));
    }

    // ------------------------------------------------------------------ gauge, warm-up and blowing up

    [Test]
    public void Gauge_ThreeBarsIdling_FullAtMax()
    {
        Assert.AreEqual(3, (int)System.Math.Round(EngineTemp.Gauge01(EngineTemp.NormalC) * 10f));
        Assert.AreEqual(1f, EngineTemp.Gauge01(EngineTemp.MaxC), 1e-6f);
        Assert.Less(EngineTemp.Gauge01(EngineTemp.HotC), EngineTemp.Gauge01(EngineTemp.OverheatC));
        Assert.Less(EngineTemp.Gauge01(EngineTemp.OverheatC), 1f);
    }

    [Test]
    public void IdlingInTheBox_StaysAtNormal()
    {
        float t = EngineTemp.NormalC;
        for (int i = 0; i < 6000; i++) t = EngineTemp.Step(t, 0f, 0f, Dt, GrilleTape.Default, load: 0f);
        Assert.AreEqual(EngineTemp.NormalC, t, 1e-4f);
    }

    [Test]
    public void FlatOutInCleanAir_WarmsUpButStaysOutOfTheAmber()
    {
        float t = EngineTemp.NormalC, after30 = 0f;
        for (int i = 0; i < 6000; i++)   // two minutes at 50 Hz
        {
            t = EngineTemp.Step(t, 0f, 1f, Dt, GrilleTape.Default, load: 1f);
            if (i == 1499) after30 = t;
        }
        Assert.Greater(after30, EngineTemp.NormalC + 6f, "climbs noticeably in the first half minute");
        Assert.AreEqual(EngineTemp.Settle(1f), t, 0.5f);
        Assert.Less(t, EngineTemp.HotC);
    }

    // Josh, 2026-12-27: several laps in the middle of a three-wide pack at half tape should at least reach the amber, and
    // bump drafting should visibly move the gauge.
    static float PackHeat(params int[] lanes)
    {
        float cars = 0f;
        foreach (int lane in lanes)
            for (float gap = 9f; gap < 60f; gap += 9f) cars += EngineTemp.PackHeatFrom(gap, lane * 3.6f);
        return EngineTemp.PackHeat01(cars);
    }

    static float InAPack(float fromC, float seconds, float cover, float packHeat, float tape = GrilleTape.Default)
    {
        float t = fromC;
        for (int i = 0; i < (int)(seconds / Dt); i++)
            t = EngineTemp.Step(t, cover, 1f, Dt, tape, 1f, default, EngineTemp.PackHeatRate, packHeat);
        return t;
    }

    [Test]
    public void TheMiddleOfAThreeWidePackRunsInTheAmber_WithoutOverheating()
    {
        float middle = PackHeat(-1, 0, 1);
        float cover = EngineTemp.Cover(9f, 0f, EngineTemp.PackHoldGap);
        Assert.Greater(InAPack(EngineTemp.Settle(1f), 2f * DaytonaLapSeconds, cover, middle), EngineTemp.HotC, "two laps in it");
        float hours = InAPack(EngineTemp.Settle(1f), 1200f, cover, middle);
        Assert.Less(hours, EngineTemp.CooledC, "an AI car there still counts as cool");
        // The front row, or a car on its own, is not; a short single line runs warmer than clean air but stays out of it.
        Assert.AreEqual(0f, PackHeat(), 1e-6f);
        Assert.Less(InAPack(EngineTemp.Settle(1f), 1200f, cover, PackHeat(0)), EngineTemp.HotC);
        Assert.AreEqual(0f, EngineTemp.PackHeatFrom(-5f, 0f), "a car behind heats nothing");
        // Less tape, less of it.
        Assert.Less(InAPack(EngineTemp.Settle(1f), 1200f, cover, middle, 0.25f), EngineTemp.HotC);
    }

    [Test]
    public void BumperToBumperInAPackMovesTheGauge()
    {
        float warm = EngineTemp.Settle(1f, 0.6f);
        float after10 = InAPack(warm, 10f, 1f, 0.6f);
        Assert.Greater(EngineTemp.Gauge01(after10) - EngineTemp.Gauge01(warm), 0.1f, "more than a bar in ten seconds");
        Assert.Greater(EngineTemp.PackHeatRate, 2f * EngineTemp.HeatRate);
        Assert.Less(InAPack(warm, 10f, 1f, 0.6f), EngineTemp.OverheatC, "ten seconds of pushing is always there to be had");
    }

    [Test]
    public void WarmEngine_CoolsBackToWhatItsWorkHoldsWhenLoadDrops()
    {
        float t = EngineTemp.Settle(1f);
        for (int i = 0; i < 6000; i++) t = EngineTemp.Step(t, 0f, 0.2f, Dt, GrilleTape.Default, load: 0f);
        Assert.AreEqual(EngineTemp.NormalC, t, 0.5f);
    }

    [Test]
    public void PinnedAtMax_BlowsAfterTenSecondsOfFullThrottle()
    {
        float strain = 0f, s = 0f;
        while (!EngineTemp.Blown(strain) && s < 60f) { strain = EngineTemp.StepStrain(strain, EngineTemp.MaxC, 1f, Dt); s += Dt; }
        Assert.AreEqual(EngineTemp.BlowSeconds, s, 0.05f);

        // Half throttle takes twice as long; off the throttle it never goes.
        strain = 0f;
        for (int i = 0; i < (int)(EngineTemp.BlowSeconds / Dt); i++) strain = EngineTemp.StepStrain(strain, EngineTemp.MaxC, 0.5f, Dt);
        Assert.IsFalse(EngineTemp.Blown(strain));
        Assert.AreEqual(0f, EngineTemp.StepStrain(0f, EngineTemp.MaxC, 0f, 1f));
    }

    [Test]
    public void Strain_BleedsAwayOnceCooled_HoldsWhileStillHot()
    {
        Assert.AreEqual(5f, EngineTemp.StepStrain(5f, EngineTemp.OverheatC + 1f, 1f, 1f), 1e-6f);
        Assert.AreEqual(5f - EngineTemp.StrainRecoverRate, EngineTemp.StepStrain(5f, EngineTemp.HotC, 1f, 1f), 1e-6f);
    }

    // ------------------------------------------------------------------ grille tape (the setup sheet's Tape slider)

    static float SecondsToReach(float fromC, float toC, float cover, float speedShare, float tape)
    {
        float t = fromC, s = 0f;
        while (s < 1000f)
        {
            if (t >= toC) return s;
            t = EngineTemp.Step(t, cover, speedShare, Dt, tape);
            s += Dt;
        }
        return float.PositiveInfinity;
    }

    [Test]
    public void HalfTapedIsTheStockCar()
    {
        Assert.AreEqual(0.5f, GrilleTape.Default, 1e-6f);
        foreach (float cover in new[] { 0f, 0.2f, 0.5f, 0.8f, 1f })
            foreach (float share in new[] { 0.3f, 1f })
                Assert.AreEqual(EngineTemp.Rate(cover, share), EngineTemp.Rate(cover, share, GrilleTape.Default), 1e-6f);
        Assert.AreEqual(1f, GrilleTape.TopSpeedFactor(GrilleTape.Default), 1e-6f);
        Assert.AreEqual("50%", GrilleTape.Label(GrilleTape.Default));
    }

    [Test]
    public void NoTapeNeverOverheats_ButLosesStraightLineSpeed()
    {
        foreach (float cover in new[] { 0f, 0.5f, 0.8f, 1f })
            Assert.LessOrEqual(EngineTemp.Rate(cover, 1f, 0f), 0f, $"cover {cover}: an untaped engine heated");
        // Bumper to bumper at pack speed for the whole 1000 s window and it never gets off normal running.
        Assert.IsTrue(float.IsPositiveInfinity(SecondsToReach(EngineTemp.NormalC, EngineTemp.NormalC + 0.1f, 1f, 1f, 0f)));
        Assert.Less(GrilleTape.TopSpeedFactor(0f), 1f);
        Assert.AreEqual(1f - GrilleTape.NoTapeTopSpeedLoss, GrilleTape.TopSpeedFactor(0f), 1e-6f);
    }

    // Three laps is three laps wherever it is: Daytona, Texas and the Glen, roughly (metres a lap, average mph, throttle).
    static readonly object[] Tracks =
    {
        new object[] { "Daytona", 4023f, 190f, 1f },
        new object[] { "Texas", 2414f, 180f, 0.85f },
        new object[] { "Watkins Glen", 3943f, 120f, 0.65f },
    };

    // Laps a cold engine lasts, at this much tape and this far behind the car ahead (car lengths, bumper to bumper; NaN =
    // nobody there): until it is overheating, and until it has blown. Both infinite past 30 laps.
    static (float red, float blown) Laps(float tape, float carLengths, float lapM, float mph, float throttle)
    {
        float v = mph * Mph, t = EngineTemp.NormalC, strain = 0f, red = float.PositiveInfinity;
        float cover = float.IsNaN(carLengths) ? 0f : EngineTemp.Cover(Centre(carLengths), 0f);
        float wake = float.IsNaN(carLengths) ? 0f : GrilleTape.Wake(Centre(carLengths), 0f);
        float share = EngineTemp.SpeedShare(v, mph > 185f ? v : EngineTemp.ReferenceMps);
        for (float laps = 0f; laps < 30f; laps += v * Dt / lapM)
        {
            t = EngineTemp.Step(t, cover, share, Dt, tape, throttle * share, new TapedAir(wake, v, lapM));
            if (t >= EngineTemp.OverheatC && float.IsPositiveInfinity(red)) red = laps;
            strain = EngineTemp.StepStrain(strain, t, throttle, Dt);
            if (EngineTemp.Blown(strain)) return (red, laps);
        }
        return (red, float.PositiveInfinity);
    }

    [TestCaseSource(nameof(Tracks))]
    public void FullTapeLastsAboutThreeLapsOnItsOwn(string track, float lapM, float mph, float throttle)
    {
        var alone = Laps(1f, float.NaN, lapM, mph, throttle);
        TestContext.WriteLine($"{track}: overheating after {alone.red:0.0} laps, blown after {alone.blown:0.0}");
        Assert.That(alone.red, Is.InRange(2f, 3f), "an out lap and a flying lap before it costs any power");
        Assert.That(alone.blown, Is.InRange(3f, 4.2f));
        // In traffic it goes sooner still.
        Assert.Less(Laps(1f, 1f, lapM, mph, throttle).blown, alone.blown - 0.8f);
    }

    [TestCaseSource(nameof(Tracks))]
    public void SeventyPercentTapeLastsAboutThreeLapsCloseBehindACar_AndForEverInCleanAir(string track, float lapM, float mph, float throttle)
    {
        foreach (float gap in new[] { 0f, 1f, 2f })
        {
            var close = Laps(0.7f, gap, lapM, mph, throttle);
            TestContext.WriteLine($"{track}, {gap} car lengths back: overheating after {close.red:0.0} laps, blown after {close.blown:0.0}");
            Assert.That(close.blown, Is.InRange(2.4f, 4.2f), $"{gap} car lengths back");
        }
        foreach (float gap in new[] { float.NaN, GrilleTape.CleanCarLengths, 5f })
            Assert.IsTrue(float.IsPositiveInfinity(Laps(0.7f, gap, lapM, mph, throttle).red), $"{gap} car lengths back");
    }

    [Test]
    public void TapedHeatComesOffInCleanAirNoQuickerThanItWentOn()
    {
        var wake = new TapedAir(1f, PlateMps, 4023f);
        var clean = new TapedAir(0f, PlateMps, 4023f);
        float cover = EngineTemp.Cover(Centre(1.5f), 0f);
        float on = EngineTemp.Rate(cover, 1f, 0.7f, wake), off = EngineTemp.Rate(0f, 1f, 0.7f, clean);
        Assert.Greater(on, 0f);
        Assert.AreEqual(-on, off, 1e-4f);
        // A lane over is clean air; so is a caution, whatever the tape.
        Assert.AreEqual(0f, GrilleTape.Wake(Centre(0.5f), 3f), 1e-5f);
        float caution = 60f * Mph;
        Assert.Less(EngineTemp.Rate(1f, EngineTemp.SpeedShare(caution, PlateMps), 1f, new TapedAir(1f, caution, 4023f)), -0.2f);
    }

    [Test]
    public void MoreTapeNeverRunsCooler_AndHalfTapeIsStillTheStockCar()
    {
        foreach (float gap in new[] { 0f, 1f, 3f, 10f })
        {
            float cover = EngineTemp.Cover(Centre(gap), 0f);
            var air = new TapedAir(GrilleTape.Wake(Centre(gap), 0f), PlateMps, 4023f);
            Assert.AreEqual(EngineTemp.Rate(cover, 1f), EngineTemp.Rate(cover, 1f, GrilleTape.Default, air), 1e-6f);
            float last = float.NegativeInfinity;
            for (int i = 0; i <= 20; i++)
            {
                float r = EngineTemp.Rate(cover, 1f, i / 20f, air);
                Assert.GreaterOrEqual(r, last - 1e-6f, $"{i * 5}% tape, {gap} car lengths back");
                last = r;
            }
        }
    }

    [Test]
    public void MoreTapeIsMoreSpeed_QualifyingTapeIsWorthItAlone()
    {
        float last = 0f;
        for (int i = 0; i <= 20; i++)
        {
            float f = GrilleTape.TopSpeedFactor(i / 20f);
            Assert.Greater(f, last, $"tape {i * 5}%: no faster than {(i - 1) * 5}%");
            last = f;
        }
        Assert.Greater(GrilleTape.TopSpeedFactor(GrilleTape.Qualifying), 1f);
    }
}
