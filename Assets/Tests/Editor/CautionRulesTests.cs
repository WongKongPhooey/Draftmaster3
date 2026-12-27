using Draftmaster.Sim;
using NUnit.Framework;
using UnityEngine;

// Full-course caution rules (FullCourseCaution / SafetyCar.DeployForCaution): when one comes out, when pit road is open,
// and how far the safety car runs from the pickup before it pits.
public class CautionRulesTests
{
    const float Lap = 4000f;

    // The caution comes out: cars drive on at most of their racing pace and come down onto the train gently, off the
    // speed of whatever is really in front of them.
    // Texas, 2026-12-08: the field was checked for being together as the safety car came up to the line just past the
    // pit entry, a lap before its run in, with the caution's pit stops still going on.
    [TestCase(400f, true)]
    [TestCase(2200f, false)]               // just past the entry: a lap to go
    [TestCase(float.MaxValue, false)]      // not the pass it pits on
    public void TheRunInToTheGreen_IsTheLastHalfLapToThePitEntry(float toPit, bool runIn)
    {
        Assert.AreEqual(runIn, CautionRules.OnRunIn(2367f, toPit));
    }

    [Test]
    public void ApproachCap_AFarCarRunsOn_ACloseCarSettlesAtTheSpeedOfTheOneInFront()
    {
        // Right on station behind a car doing 30 m/s: its speed.
        Assert.AreEqual(30f, CautionRules.ApproachCapMps(20f, 20f, 30f, 2f), 1e-4f);
        Assert.AreEqual(30f, CautionRules.ApproachCapMps(5f, 20f, 30f, 2f), 1e-4f, "inside the station: no faster than it");
        // 400 m of room behind a car at 27 m/s (60 mph), shedding 2 m/s^2: sqrt(27^2 + 1600) = 48 m/s.
        Assert.AreEqual(Mathf.Sqrt(27f * 27f + 1600f), CautionRules.ApproachCapMps(420f, 20f, 27f, 2f), 1e-3f);
        // A car in front still running 70 m/s 15 m up the road holds a car behind at 70 m/s, not at the train's pace.
        Assert.GreaterOrEqual(CautionRules.ApproachCapMps(15f, 20f, 70f, 2f), 70f);
    }

    // A car letting others by under a caution runs its let-by margin under this. Daytona, 2026-12-14: ten cars went green
    // 2.7 km behind the train, all at 45 mph behind a yielding car with 1.5 km of empty road ahead of it - the let-by
    // pace was cruise (60) less 15 wherever the car was.
    [Test]
    public void YieldFrom_TheTrainsCruiseInTheTrain_TheApproachSpeedOnTheWayToIt()
    {
        // In the train: the cruise, whatever the plan says.
        Assert.AreEqual(60f, CautionRules.YieldFromMph(false, 60f, 999f, 160f), 1e-4f);
        // A lap back with the road clear to the train: the speed plan at the caution pace (the approach cap is open).
        Assert.AreEqual(160f, CautionRules.YieldFromMph(true, 60f, 999f, 160f), 1e-4f);
        // Closing on the back of the train: the approach cap coming down onto it.
        Assert.AreEqual(85f, CautionRules.YieldFromMph(true, 60f, 85f, 160f), 1e-4f);
        // Never under cruise, and with no speed plan to read, the cruise as before.
        Assert.AreEqual(60f, CautionRules.YieldFromMph(true, 60f, 40f, 160f), 1e-4f);
        Assert.AreEqual(60f, CautionRules.YieldFromMph(true, 60f, 999f, 0f), 1e-4f);
    }

    [Test]
    public void EaseDown_RisesAtOnce_FallsNoFasterThanTheEase()
    {
        Assert.AreEqual(40f, CautionRules.EaseDown(float.PositiveInfinity, 40f, 2f, 0.02f), 1e-4f, "no cap before: straight to it");
        Assert.AreEqual(60f, CautionRules.EaseDown(50f, 60f, 2f, 0.02f), 1e-4f, "rises at once");
        Assert.AreEqual(80f - 0.04f, CautionRules.EaseDown(80f, 40f, 2f, 0.02f), 1e-4f, "falls 2 m/s^2");
        Assert.AreEqual(40f, CautionRules.EaseDown(40.01f, 40f, 2f, 0.02f), 1e-4f, "never past the target");
    }

    [Test]
    public void ApproachPace_IsEightyToNinetyPercent()
    {
        Assert.That(CautionRules.ApproachPace, Is.InRange(0.8f, 0.9f));
    }

    [Test]
    public void ACarStoppedLongEnoughOnAnOvalBringsOutTheCaution()
    {
        Assert.IsTrue(CautionRules.Declare(oval: true, racing: true, raceOver: false, secondsSinceGreen: 60f,
                                           minSecondsAfterGreen: 5f, stoppedSeconds: 2.5f, declareAfterSeconds: 2f));
    }

    [Test]
    public void ACrashBringsOutTheCautionWithNothingStopped()
    {
        Assert.IsTrue(CautionRules.Declare(true, true, false, 60f, 3f, -1f, 1f, crash: true));
        Assert.IsFalse(CautionRules.Declare(false, true, false, 60f, 3f, -1f, 1f, crash: true), "road course");
        Assert.IsFalse(CautionRules.Declare(true, false, false, -1f, 3f, -1f, 1f, crash: true), "already under caution");
        Assert.IsFalse(CautionRules.Declare(true, true, false, 1f, 3f, -1f, 1f, crash: true), "straight after a green");
    }

    [Test]
    public void NoCautionOnARoadCourse()
    {
        Assert.IsFalse(CautionRules.Declare(false, true, false, 60f, 5f, 10f, 2f));
    }

    [Test]
    public void NoCautionOffTheGreen()
    {
        // Pace lap or already under caution.
        Assert.IsFalse(CautionRules.Declare(true, false, false, -1f, 5f, 10f, 2f));
        // The chequer is out.
        Assert.IsFalse(CautionRules.Declare(true, true, true, 60f, 5f, 10f, 2f));
        // Straight after a green.
        Assert.IsFalse(CautionRules.Declare(true, true, false, 3f, 5f, 10f, 2f));
    }

    [Test]
    public void NoCautionOnceTheLeaderHasTheWhiteFlag()
    {
        Assert.IsFalse(CautionRules.OnFinalLap(raceLaps: 10, leaderLaps: 8.9f), "two laps to go");
        Assert.IsTrue(CautionRules.OnFinalLap(10, 9f), "white flag");
        Assert.IsTrue(CautionRules.OnFinalLap(10, 9.6f), "halfway round the last lap");
        Assert.IsTrue(CautionRules.OnFinalLap(12, 11.2f), "last lap of overtime");
        Assert.IsFalse(CautionRules.OnFinalLap(0, 5f), "race distance unknown");
    }

    [Test]
    public void ABriefStopOrNothingStoppedIsNoCaution()
    {
        Assert.IsFalse(CautionRules.Declare(true, true, false, 60f, 5f, 1f, 2f));
        Assert.IsFalse(CautionRules.Declare(true, true, false, 60f, 5f, -1f, 2f));
    }

    // The two-wide line-up: how far a car is short of its place behind the safety car.
    [Test]
    public void ACarFarBehindItsRestartSlotIsStrungOut()
    {
        const float Lap = 2367f;
        Assert.AreEqual(0f, CautionRules.MetresShortOfSlot(26f, Lap, 0, 26f, 9f), 1e-3f, "the leader, in its place");
        Assert.AreEqual(0f, CautionRules.MetresShortOfSlot(26f + 9f * 10, Lap, 21, 26f, 9f), 1e-3f, "row 11, in its place");
        Assert.AreEqual(843f, CautionRules.MetresShortOfSlot(1058f, Lap, 43, 26f, 9f), 1e-3f, "last off pit road (Texas, 2026-12-06)");
        Assert.AreEqual(0f, CautionRules.MetresShortOfSlot(Lap - 5f, Lap, 0, 26f, 9f), 1e-3f, "just in front of the safety car, not a lap behind it");
        Assert.AreEqual(0f, CautionRules.MetresShortOfSlot(900f, Lap, -1, 26f, 9f), 1e-3f, "no slot");
    }

    // The plan from the pickup: round to pit road once with pit road open, then in the next time by.
    [Test]
    public void ThePitsOpenPassIsTheNextPitEntryAtLeastHalfALapOn()
    {
        Assert.That(CautionRules.PitsOpenPass(Lap, 3000f), Is.EqualTo(3000f).Within(0.01f));
        Assert.That(CautionRules.PitsOpenPass(Lap, 2000f), Is.EqualTo(2000f).Within(0.01f));
        // Picked up just short of pit road: the field has not fallen in yet - the pass after.
        Assert.That(CautionRules.PitsOpenPass(Lap, 300f), Is.EqualTo(300f + Lap).Within(0.01f));
        Assert.That(CautionRules.PitsOpenPass(Lap, -1f), Is.LessThan(0f));
    }

    [Test]
    public void TheSafetyCarDrivesByOnThePitsOpenPassAndPitsTheTimeAfter()
    {
        const float window = 25f;
        foreach (float toEntry in new[] { 0f, 300f, 1999f, 2000f, 3000f, 3990f })
        {
            float pass = CautionRules.PitsOpenPass(Lap, toEntry);
            float floor = CautionRules.PitInFloor(Lap, toEntry);
            // Not on the pits-open pass, even at the far end of the commit window...
            Assert.That(pass + window, Is.LessThan(floor), $"to entry {toEntry}");
            // ...but on the next arrival, from the start of the window.
            Assert.That(pass + Lap - window, Is.GreaterThanOrEqualTo(floor), $"to entry {toEntry}");
            // Never more than two and a half laps behind it from the pickup to the pit-in.
            Assert.That(pass + Lap, Is.LessThan(2.5f * Lap), $"to entry {toEntry}");
        }
    }

    [Test]
    public void PitRoadShutsBeforeTheGreenFlagLapComesBackToIt()
    {
        foreach (float toEntry in new[] { 300f, 2000f, 3000f })
        {
            float pass = CautionRules.PitsOpenPass(Lap, toEntry);
            float until = CautionRules.PitsOpenUntil(Lap, toEntry);
            Assert.That(until, Is.GreaterThan(pass), "open as the safety car goes by pit road");
            Assert.That(until, Is.LessThan(pass + Lap - 500f), "shut well before it comes round to it again");
        }
        Assert.AreEqual(float.MaxValue, CautionRules.PitsOpenUntil(Lap, -1f), "no pit entry known: never shut");
        Assert.Less(CautionRules.PitInFloor(Lap, -1f), 0f);
    }

    // ---- Overtime (RaceDirector): a caution out with under two laps left extends the race for two laps of green.

    [Test]
    public void ACautionWithUnderTwoLapsLeftGoesToOvertime()
    {
        Assert.IsTrue(OvertimeRules.Triggers(scheduledLaps: 10, leaderLaps: 8.4f, overtimeRun: false));
        Assert.IsTrue(OvertimeRules.Triggers(10, 9.9f, false));
        // Leader already at the scheduled distance under the caution.
        Assert.IsTrue(OvertimeRules.Triggers(10, 10.3f, false));
    }

    [Test]
    public void ACautionWithTwoOrMoreLapsLeftIsNoOvertime()
    {
        Assert.IsFalse(OvertimeRules.Triggers(10, 7.5f, false));
        Assert.IsFalse(OvertimeRules.Triggers(10, 8f, false));
    }

    [Test]
    public void OvertimeOnlyHappensOnce()
    {
        // A caution after the overtime green finishes the race under caution.
        Assert.IsFalse(OvertimeRules.Triggers(10, 11.2f, overtimeRun: true));
        Assert.IsFalse(OvertimeRules.Triggers(10, 8.4f, overtimeRun: true));
    }

    [Test]
    public void AnUnknownRaceDistanceNeverGoesToOvertime()
    {
        Assert.IsFalse(OvertimeRules.Triggers(0, 0.5f, false));
    }

    [Test]
    public void TheGreenAtTheLineGivesTwoLapsToTheChequer()
    {
        // Leader just short of the line as the green waves: that crossing starts the two laps.
        Assert.AreEqual(12, OvertimeRules.Distance(10, 9.98f));
        // Leader just over it — the same crossing, not counted again.
        Assert.AreEqual(12, OvertimeRules.Distance(10, 10.02f));
    }

    [Test]
    public void AGreenWavedMidLapCountsFromTheNextCrossing()
    {
        // At least two full laps of racing, never fewer.
        Assert.AreEqual(13, OvertimeRules.Distance(10, 10.4f));
        Assert.That(OvertimeRules.Distance(10, 10.4f) - 10.4f, Is.GreaterThanOrEqualTo(2f));
    }

    [Test]
    public void UnderAnOvertimeCautionNobodyTakesTheChequer()
    {
        // However far the leader runs behind the safety car, the distance stays at least two laps past the laps it
        // has completed, so the finish check (completed laps >= distance) can never fire.
        for (float led = 8.1f; led < 15f; led += 0.01f)
        {
            int completed = (int)System.Math.Floor(led);
            Assert.That(OvertimeRules.Distance(10, led), Is.GreaterThanOrEqualTo(completed + 2), $"leader at {led}");
        }
    }

    [Test]
    public void OvertimeNeverShortensTheRace()
    {
        Assert.AreEqual(10, OvertimeRules.Distance(10, 6.5f));
    }

    [Test]
    public void TheSafetyCarComesOutFarEnoughForTheLeaderToSlowToItsPace()
    {
        // From 190 mph to a 60 mph safety car at 6 m/s^2 takes ~540 m; a fixed 80 m had the leader drive past it.
        float gap = CautionRules.PickupGap(190f / 2.237f, 60f / 2.237f, 6f, 80f);
        Assert.Greater(gap, 500f);
        // The leader can brake to the safety car's pace inside that gap.
        Assert.LessOrEqual((190f / 2.237f) * (190f / 2.237f) - (60f / 2.237f) * (60f / 2.237f), 2f * 6f * gap);
    }

    // Pit road shuts half a lap after the pits-open pass, so the safety car has half a lap to run before it comes in.
    [TestCase(2367f, 100f, 2)]   // Texas: 44 s left to run, two-minute repairs with 100 s to go
    [TestCase(4023f, 100f, 1)]   // Daytona: a lap behind the safety car is two and a half minutes
    [TestCase(4023f, 16f, 1)]
    [TestCase(8000f, 16f, 1)]
    public void ABigWreckGetsALongEnoughCautionUpFront(float lap, float longest, int laps)
    {
        float cruise = 60f / 2.237f;
        Assert.AreEqual(laps, CautionRules.ExtraLapsForRepairs(10, longest, lap * 0.5f, lap, cruise, 2));
        Assert.AreEqual(0, CautionRules.ExtraLapsForRepairs(CautionRules.BigWreckCars - 1, longest, lap * 0.5f, lap, cruise, 2),
                        "a few cars are not waited for");
        Assert.AreEqual(0, CautionRules.ExtraLapsForRepairs(10, longest, lap * 0.5f, lap, cruise, 0));
    }

    // Texas: a 2367 m lap, pit entry 419 m before the line, green 40 m short of it, the leader at 50 mph.
    const float Leader = 50f / 2.237f, TexasLap = 2367f;

    [Test]
    public void TheGreenIsAsTheLeaderReachesTheLine()
    {
        // As the close-up begins: the safety car 500 m from pit road, the leader 30 m behind it.
        Assert.AreEqual(40.7f, CautionRules.SecondsToGreen(949f, Leader, 500f, 80f / 2.237f, 40f, 1000f), 0.1f);
        // Safety car in, the leader on its way.
        Assert.AreEqual(10f, CautionRules.SecondsToGreen(40f + 10f * Leader, Leader, 0f, 1f, 40f, 1000f), 0.01f);
        Assert.AreEqual(0f, CautionRules.SecondsToGreen(30f, Leader, 0f, 1f, 40f, 1000f));
        // No telling: it may be now.
        Assert.AreEqual(0f, CautionRules.SecondsToGreen(-1f, Leader, 0f, 1f, 40f, 1000f));
        Assert.AreEqual(0f, CautionRules.SecondsToGreen(900f, Leader, -1f, 1f, 40f, 1000f));
    }

    [Test]
    public void TheGreenIsAsTheSafetyCarPitsIfTheLeaderIsOverTheLineOrALongWayOff()
    {
        Assert.AreEqual(10f, CautionRules.SecondsToGreen(100f, Leader, 300f, 30f, 40f, 1000f), 0.01f);
        Assert.AreEqual(10f, CautionRules.SecondsToGreen(1800f, Leader, 300f, 30f, 40f, 1000f), 0.01f);
    }

    [Test]
    public void ALapStillToRunIsNotNearlyGreen()
    {
        // On a lap added to a caution the safety car has just gone by the pit entry, short of its floor: in next time.
        float toPitIn = CautionRules.MetresToPitIn(TexasLap, 1000f, 50f, 1000f + 50f + TexasLap * 0.5f);
        Assert.AreEqual(50f + TexasLap, toPitIn, 0.01f);
        Assert.AreEqual(50f, CautionRules.MetresToPitIn(TexasLap, 1000f, 50f, 1050f), 0.01f);
        // The leader is coming to the line, but that is not the one it goes green at.
        Assert.Greater(CautionRules.SecondsToGreen(300f, Leader, toPitIn, 60f / 2.237f, 40f, 1000f), 60f);
    }

    [Test]
    public void OnlyACarThatIsNotAheadOfTheLeaderDrivesPastTheWaitingSafetyCar()
    {
        const float lap = 4023f, leader = 5f * lap + 2700f;
        Assert.IsFalse(CautionRules.MayPassSafetyCar(leader + 19f, leader), "P2, by the leader since the flag");
        Assert.IsTrue(CautionRules.MayPassSafetyCar(leader - 3f, leader), "P2, still behind it");
        Assert.IsTrue(CautionRules.MayPassSafetyCar(leader + 300f - lap, leader), "a lapped car up the road of the leader");
    }

    // Daytona on the phone, 2026-12-27: by the safety car, and round to 895 m behind it with a lap in hand.
    [Test]
    public void GoingRoundTheSafetyCarToTheBackOfTheTrainGainsNoLap()
    {
        const float lap = 4023f, pace = 6f * lap + 500f;
        Assert.AreEqual(1, CautionRules.LapsGainedOnSafetyCar(pace + 400f, pace, lap), "just gone by");
        Assert.AreEqual(1, CautionRules.LapsGainedOnSafetyCar(pace + lap - 895f, pace, lap), "round to the back");
        Assert.AreEqual(2, CautionRules.LapsGainedOnSafetyCar(pace + 2f * lap - 895f, pace, lap), "twice");
        Assert.AreEqual(0, CautionRules.LapsGainedOnSafetyCar(pace - 26f, pace, lap), "the leader, behind it");
        Assert.AreEqual(0, CautionRules.LapsGainedOnSafetyCar(pace + 20f, pace, lap), "alongside, being let by");
        Assert.AreEqual(0, CautionRules.LapsGainedOnSafetyCar(pace + 400f - lap, pace, lap), "a lapped car up the road");
        // Taken off once, it is not taken off again on the way round.
        Assert.AreEqual(0, CautionRules.LapsGainedOnSafetyCar(pace + 400f - lap + 3000f, pace + 1000f, lap));
    }

    [Test]
    public void ALeaderAlreadyAtTheSafetyCarsPaceStillGetsTheMinimumGap()
    {
        Assert.AreEqual(80f, CautionRules.PickupGap(60f / 2.237f, 60f / 2.237f, 6f, 80f), 0.01f);
        Assert.AreEqual(80f, CautionRules.PickupGap(0f, 60f / 2.237f, 6f, 80f), 0.01f);
    }
}
