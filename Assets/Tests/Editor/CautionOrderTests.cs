using System.Collections.Generic;
using System.Linq;
using Draftmaster.Sim;
using NUnit.Framework;

// The restart order under a full-course caution (CautionOrder, run by CautionLineup): the running order at the flag;
// a car that stops is dropped from it and, once it is back up to 30 mph, takes whatever place it is in on the road (the
// field lands in the order it comes out of the crash - Josh, 2026-11-21); a car that pits loses its place and takes
// whatever place it is in on the road when it leaves pit road.
public class CautionOrderTests
{
    const float Racing = 60f;      // m/s - well above the rejoin speed
    const float Crawl = 8f;        // m/s (~18 mph) - moving, but not yet back up to 30 mph
    const float Stopped = 0f;

    static List<int> Restart(CautionOrder order, IEnumerable<int> cars) => cars.OrderBy(order.Key).ToList();

    [Test]
    public void TheOrderAtTheFlagIsTheRestartOrder()
    {
        var o = new CautionOrder();
        o.Freeze(new[] { 5, 3, 9, 1 });
        CollectionAssert.AreEqual(new[] { 5, 3, 9, 1 }, Restart(o, new[] { 1, 9, 3, 5 }));
    }

    // The running order shown under the caution: a car on pit road is shown where it would come out as things stand,
    // not behind the whole field (the player pitting from third read 40th all the way down pit road, 2026-12-09).
    [Test]
    public void ACarOnPitRoadIsShownWhereItWouldRejoin()
    {
        var o = new CautionOrder();
        o.Freeze(new[] { 1, 2, 3, 4, 5 });
        o.Observe(1, false, Racing, 5000);
        o.Observe(2, false, Racing, 4950);
        o.Observe(3, true, Racing, 4900);    // pitting from third, level with where it was
        o.Observe(4, false, Racing, 4850);
        o.Observe(5, false, Racing, 4800);
        Assert.Greater(o.Key(3), o.Key(5), "the restart order proper still has no place for it");
        var shown = new[] { 1, 2, 3, 4, 5 }.OrderBy(o.DisplayKey).ToList();
        CollectionAssert.AreEqual(new[] { 1, 2, 3, 4, 5 }, shown);

        // Slow down pit road: shown falling back through the field as the cars on the track go by.
        o.Observe(3, true, 20f, 4820);
        CollectionAssert.AreEqual(new[] { 1, 2, 4, 3, 5 }, new[] { 1, 2, 3, 4, 5 }.OrderBy(o.DisplayKey).ToList());
        o.Observe(3, true, 20f, 4700);
        CollectionAssert.AreEqual(new[] { 1, 2, 4, 5, 3 }, new[] { 1, 2, 3, 4, 5 }.OrderBy(o.DisplayKey).ToList());
    }

    [Test]
    public void ACarOnPitRoadSentToTheTailIsShownInTheTail()
    {
        var o = new CautionOrder();
        o.Freeze(new[] { 1, 2, 3 });
        o.Observe(1, false, Racing, 5000);
        o.Observe(2, false, Racing, 4950);
        o.Observe(3, false, Racing, 4900);
        o.SendToTail(1, TailReason.PitRoadClosed);
        o.Observe(1, true, Racing, 5100);
        CollectionAssert.AreEqual(new[] { 2, 3, 1 }, new[] { 1, 2, 3 }.OrderBy(o.DisplayKey).ToList());
    }

    [Test]
    public void TheThresholdsAreThirtyMphToRejoin()
    {
        var o = new CautionOrder();
        Assert.AreEqual(30f / 2.237f, o.RejoinMps, 0.01f);
        Assert.Less(o.StopMps, 2f, "stopped means stopped, not slow");
    }

    [Test]
    public void ACarThatStopsIsDroppedFromTheOrder_AndHoldsNoPlaceWhileItCrawls()
    {
        var o = new CautionOrder();
        o.Freeze(new[] { 1, 2, 3, 4 });
        o.Observe(2, false, Stopped, 900);
        Assert.IsFalse(o.IsQueued(2));
        Assert.IsTrue(o.IsDropped(2));
        Assert.IsTrue(o.IsCaught(2));
        CollectionAssert.AreEqual(new[] { 1, 3, 4, 2 }, Restart(o, new[] { 1, 2, 3, 4 }));

        o.Observe(2, false, Crawl, 905);   // going again, but not yet up to speed
        Assert.IsTrue(o.IsDropped(2), "still out of the order below 30 mph");
        CollectionAssert.AreEqual(new[] { 1, 3, 4 }, o.Queue);
    }

    [Test]
    public void ASlowCarThatNeverStopsKeepsItsPlace()
    {
        var o = new CautionOrder();
        o.Freeze(new[] { 1, 2, 3 });
        o.Observe(1, false, Crawl, 1000);
        o.Observe(2, false, Crawl, 990);
        CollectionAssert.AreEqual(new[] { 1, 2, 3 }, o.Queue);
        Assert.IsFalse(o.IsCaught(1));
    }

    [Test]
    public void BackUpToThirtyMph_AStoppedCarTakesItsPlaceOnTheRoad_NotTheBack()
    {
        var o = new CautionOrder();
        o.Freeze(new[] { 1, 2, 3, 4, 5 });
        o.Observe(2, false, Racing, 1500);   // through the crash
        o.Observe(4, false, Racing, 1200);
        o.Observe(5, false, Racing, 900);    // still behind it
        o.Observe(1, false, Stopped, 1000);
        o.Observe(3, false, Stopped, 980);
        o.Observe(3, false, Racing, 990);    // 3 gets going: behind 2 and 4, ahead of 5
        o.Observe(1, false, Racing, 1010);   // then the old leader, just ahead of 3
        CollectionAssert.AreEqual(new[] { 2, 4, 1, 3, 5 }, o.Queue);
        Assert.IsFalse(o.IsCaught(1), "placed by the road - nobody behind it is due past");
        Assert.IsTrue(o.Behind(5, 3));
    }

    [Test]
    public void ACarThatStopsAgainAfterRejoiningIsDroppedAgain()
    {
        var o = new CautionOrder();
        o.Freeze(new[] { 1, 2, 3 });
        o.Observe(1, false, Stopped, 1000);
        o.Observe(1, false, Racing, 1001);
        o.Observe(1, false, Stopped, 1002);
        CollectionAssert.AreEqual(new[] { 2, 3 }, o.Queue);
        o.Observe(1, false, Racing, 1003);
        CollectionAssert.AreEqual(new[] { 2, 3, 1 }, o.Queue);
    }

    [Test]
    public void ACarOnPitRoadLosesItsPlace_AndAStopInThePitBoxIsNotAStop()
    {
        var o = new CautionOrder();
        o.Freeze(new[] { 1, 2, 3 });
        o.Observe(1, true, 20f, 1000);
        o.Observe(1, true, Stopped, 1050);   // in the box
        Assert.IsFalse(o.IsQueued(1));
        Assert.IsFalse(o.IsDropped(1));
        Assert.IsFalse(o.IsCaught(1));
        Assert.IsTrue(o.HasPitted(1));
        CollectionAssert.AreEqual(new[] { 2, 3, 1 }, Restart(o, new[] { 1, 2, 3 }));
    }

    [Test]
    public void OffPitRoad_ACarTakesWhateverPlaceItIsInOnTheRoad()
    {
        var o = new CautionOrder();
        o.Freeze(new[] { 1, 2, 3, 4, 5 });
        // The leader pits; by the time it leaves pit road 2 and 3 have gone by the pit exit, 4 and 5 have not.
        o.Observe(1, true, 20f, 1000);
        o.Observe(2, false, Racing, 1300);
        o.Observe(3, false, Racing, 1250);
        o.Observe(4, false, Racing, 1150);
        o.Observe(5, false, Racing, 1100);
        o.Observe(1, false, 25f, 1200);
        CollectionAssert.AreEqual(new[] { 2, 3, 1, 4, 5 }, o.Queue);
        Assert.IsFalse(o.IsCaught(1));
    }

    [Test]
    public void OffPitRoadBehindEverybody_ACarGoesToTheBack()
    {
        var o = new CautionOrder();
        o.Freeze(new[] { 1, 2, 3 });
        o.Observe(2, true, 20f, 1000);
        o.Observe(1, false, Racing, 1400);
        o.Observe(3, false, Racing, 1300);
        o.Observe(2, false, 25f, 1100);
        CollectionAssert.AreEqual(new[] { 1, 3, 2 }, o.Queue);
    }

    [Test]
    public void OffPitRoad_RaceDistanceCountsTheLaps_ALappedCarIsNotAhead()
    {
        var o = new CautionOrder();
        o.Freeze(new[] { 1, 2, 3 });   // 3 is a lap down
        o.Observe(1, true, 20f, 5000);
        o.Observe(2, false, Racing, 5400);
        o.Observe(3, false, Racing, 5400 - 2500 + 100);   // physically just ahead of the pit exit, a lap down
        o.Observe(1, false, 25f, 5100);
        CollectionAssert.AreEqual(new[] { 2, 1, 3 }, o.Queue);
    }

    [Test]
    public void AStoppedCarThatGetsToPitRoadIsPlacedWhereItComesOut_NotAtTheBack()
    {
        var o = new CautionOrder();
        o.Freeze(new[] { 1, 2, 3, 4 });
        o.Observe(1, false, Stopped, 1000);
        o.Observe(1, false, Crawl, 1010);   // limps on, never back to 30 mph
        o.Observe(1, true, Crawl, 1020);    // onto pit road
        o.Observe(2, false, Racing, 1300);
        o.Observe(3, false, Racing, 1100);
        o.Observe(4, false, Racing, 1050);
        o.Observe(1, false, 25f, 1200);
        CollectionAssert.AreEqual(new[] { 2, 1, 3, 4 }, o.Queue);
        Assert.IsFalse(o.IsCaught(1), "placed by where it came out: nobody is due to pass it");
    }

    [Test]
    public void ACarRejoinedAtTheBackThatPitsIsPlacedWhereItComesOut()
    {
        var o = new CautionOrder();
        o.Freeze(new[] { 1, 2, 3 });
        o.Observe(1, false, Stopped, 1000);
        o.Observe(1, false, Racing, 1005);
        CollectionAssert.AreEqual(new[] { 2, 3, 1 }, o.Queue);
        o.Observe(1, true, 20f, 1010);
        o.Observe(2, false, Racing, 1300);
        o.Observe(3, false, Racing, 1100);
        o.Observe(1, false, 25f, 1200);
        CollectionAssert.AreEqual(new[] { 2, 1, 3 }, o.Queue);
    }

    [Test]
    public void CarsOutOfTheQueueSortAfterIt_PitRoadThenUnseenThenStopped()
    {
        var o = new CautionOrder();
        o.Freeze(new[] { 1, 2, 3 });
        o.Observe(1, false, Stopped, 1000);
        o.Observe(2, true, 20f, 990);
        CollectionAssert.AreEqual(new[] { 3, 2, 7, 1 }, Restart(o, new[] { 7, 1, 2, 3 }));
    }

    [Test]
    public void ACarTheFreezeNeverSawTakesItsPlaceOnTheRoadOnceItIsUpToSpeed()
    {
        var o = new CautionOrder();
        o.Freeze(new[] { 1, 2 });
        o.Observe(1, false, Racing, 3500);
        o.Observe(2, false, Racing, 2500);
        o.Observe(7, false, Racing, 3000);
        CollectionAssert.AreEqual(new[] { 1, 7, 2 }, o.Queue);
    }

    [Test]
    public void DroppedFromTheStart_ACarStoppedAtTheFlagHoldsNoPlace()
    {
        var o = new CautionOrder();
        o.Freeze(new[] { 1, 2 });
        o.Drop(1);
        Assert.IsTrue(o.IsCaught(1));
        CollectionAssert.AreEqual(new[] { 2, 1 }, Restart(o, new[] { 1, 2 }));
    }

    [Test]
    public void TheNextFreezeStartsClean()
    {
        var o = new CautionOrder();
        o.Freeze(new[] { 1, 2 });
        o.Drop(1);
        o.Observe(2, true, 20f, 1000);
        o.Freeze(new[] { 2, 1 });
        Assert.IsFalse(o.IsCaught(1));
        Assert.IsFalse(o.IsDropped(1));
        Assert.IsFalse(o.HasPitted(2));
        CollectionAssert.AreEqual(new[] { 2, 1 }, o.Queue);
    }

    // ---- Two-wide for the restart (RestartSlots) ----

    [Test]
    public void NoSlotsUntilTheLineUpIsSet()
    {
        var slots = new RestartSlots();
        slots.Update(new[] { 1, 2, 3 });
        Assert.IsFalse(slots.Latched);
        Assert.AreEqual(-1, slots.SlotOf(1));
    }

    [Test]
    public void TheLineUpIsTheRestartQueue_LeaderOnSlotZero()
    {
        var o = new CautionOrder();
        o.Freeze(new[] { 4, 9, 2, 7, 5 });
        var slots = new RestartSlots();
        slots.Latch(o.Queue);
        Assert.IsTrue(slots.Latched);
        Assert.AreEqual(0, slots.SlotOf(4));
        Assert.AreEqual(1, slots.SlotOf(9));   // row 1, the other column
        Assert.AreEqual(2, slots.SlotOf(2));
        Assert.AreEqual(3, slots.SlotOf(7));
        Assert.AreEqual(4, slots.SlotOf(5));
        Assert.AreEqual(-1, slots.SlotOf(99));
    }

    [Test]
    public void DoublesUpOncePitRoadHasShutAndEmptied_OrAtTheCloseUpWhatever()
    {
        Assert.IsFalse(RestartSlots.ShouldLatch(false, 0, false), "pit road still open (or the safety car still picking up)");
        Assert.IsFalse(RestartSlots.ShouldLatch(true, 1, false), "a car still on pit road takes a place when it comes off it");
        Assert.IsTrue(RestartSlots.ShouldLatch(true, 0, false));
        Assert.IsTrue(RestartSlots.ShouldLatch(false, 2, true), "closing up for the green: two-wide whatever");
    }

    [Test]
    public void ACarInItsBoxForALongRepairDoesNotHoldUpTheLineUp()
    {
        var o = new CautionOrder();
        o.Freeze(new[] { 1, 2, 3 });
        o.Observe(1, false, 30f, 1000.0);
        o.Observe(2, true, 0f, 900.0);
        o.SetStaying(2, true);
        o.SetStaying(1, true);   // not on pit road: nothing to stay in
        Assert.AreEqual(0, o.OnPitCount);
        Assert.IsTrue(o.IsOnPit(2), "still out of the queue");
        // Nearly done: waited for again, then back in the queue as it leaves.
        o.SetStaying(2, false);
        Assert.AreEqual(1, o.OnPitCount);
        o.SetStaying(2, true);
        o.Observe(2, false, 20f, 950.0);
        Assert.AreEqual(0, o.OnPitCount);
        Assert.IsTrue(o.IsQueued(2));
    }

    [Test]
    public void ACarStillOnPitRoadHoldsUpTheLineUp()
    {
        var o = new CautionOrder();
        o.Freeze(new[] { 1, 2, 3 });
        o.Observe(2, true, 20f, 1000);
        Assert.AreEqual(1, o.OnPitCount);
        Assert.IsFalse(RestartSlots.ShouldLatch(true, o.OnPitCount, false));
        o.Observe(2, false, 25f, 900);   // out behind the others
        Assert.AreEqual(0, o.OnPitCount);
        Assert.IsTrue(RestartSlots.ShouldLatch(true, o.OnPitCount, false));
    }

    [Test]
    public void ACarLeavingTheQueueMovesNobodyElse_ACarJoiningGoesToTheTail()
    {
        var o = new CautionOrder();
        o.Freeze(new[] { 1, 2, 3, 4, 5 });
        var slots = new RestartSlots();
        slots.Latch(o.Queue);

        // Car 2 stops: it gives up its slot, and nobody behind it changes column.
        o.Observe(2, false, Stopped, 1000);
        slots.Update(o.Queue);
        Assert.AreEqual(-1, slots.SlotOf(2));
        Assert.AreEqual(0, slots.SlotOf(1));
        Assert.AreEqual(2, slots.SlotOf(3));
        Assert.AreEqual(3, slots.SlotOf(4));
        Assert.AreEqual(4, slots.SlotOf(5));

        // Back up to speed (nobody else seen on the road here: the tail), and the next slot at the tail.
        o.Observe(2, false, Racing, 1000);
        slots.Update(o.Queue);
        Assert.AreEqual(5, slots.SlotOf(2));
    }

    [Test]
    public void TheNextCautionStartsSingleFileAgain()
    {
        var slots = new RestartSlots();
        slots.Latch(new[] { 1, 2 });
        slots.Clear();
        Assert.IsFalse(slots.Latched);
        Assert.AreEqual(-1, slots.SlotOf(1));
    }

    // ---- NASCAR tail rules: free pass, wave-around, pit road closed, lapped cars behind the lead lap ----

    const float Lap = 2500f;

    // Five cars at the flag: 1 and 2 on the lead lap, 3 a lap down, 4 a lap down, 5 two laps down.
    static CautionOrder FieldWithLappedCars(params int[] stopped)
    {
        var o = new CautionOrder();
        o.Freeze(new[] { 1, 2, 3, 4, 5 }, new double[] { 10000, 9900, 7400, 7200, 4000 }, Lap);
        foreach (var id in stopped) o.Drop(id);
        return o;
    }

    static void RunAll(CautionOrder o, double shift = 0)
    {
        o.Observe(1, false, Racing, 10000 + shift);
        o.Observe(2, false, Racing, 9900 + shift);
        o.Observe(3, false, Racing, 7400 + shift);
        o.Observe(4, false, Racing, 7200 + shift);
        o.Observe(5, false, Racing, 4000 + shift);
    }

    [Test]
    public void LapsDownCountWholeLapsOnTheLeader()
    {
        var o = FieldWithLappedCars();
        Assert.AreEqual(0, o.LapsDown(2, 10000));
        Assert.AreEqual(1, o.LapsDown(3, 10000));
        Assert.AreEqual(1, o.LapsDown(4, 10000));
        Assert.AreEqual(2, o.LapsDown(5, 10000));
    }

    [Test]
    public void TheFreePassIsTheFirstCarALapDown_AndIsWavedRoundToTheTail()
    {
        var o = FieldWithLappedCars();
        Assert.AreEqual(3, o.PickFreePass());
        RunAll(o);
        var waved = new List<int>();
        o.SettleRestart(null, waved);
        CollectionAssert.AreEqual(new[] { 3 }, waved);
        Assert.AreEqual(TailReason.FreePass, o.TailReasonOf(3));
        Assert.AreEqual(WaveStage.Passing, o.WaveOf(3));
        Assert.AreEqual(1, o.LapsDown(3, 10100), "nothing is added to its race distance: it drives the lap");
        // Lead lap, then the lapped cars, then the free pass at the tail.
        CollectionAssert.AreEqual(new[] { 1, 2, 4, 5, 3 }, o.Queue);
        Assert.IsTrue(o.MustGiveWay(3), "drops back on the road to the tail");
        Assert.IsTrue(o.IsLapped(4));
        Assert.IsTrue(o.IsLapped(5));
        Assert.IsFalse(o.IsLapped(3), "the free pass is going round for its lap");
        Assert.IsFalse(o.MustGiveWay(2));
    }

    [Test]
    public void CarsSpawnedAtRuntimeGetTheFreePassToo()
    {
        // Unity gives anything spawned at runtime a negative instance id: the whole AI field.
        var o = new CautionOrder();
        o.Freeze(new[] { -10, -20, -30, 40 }, new double[] { 10000, 9900, 7400, 7200 }, Lap);
        Assert.AreEqual(-30, o.PickFreePass());
        Assert.IsTrue(o.HasFreePass);
        var waved = new List<int>();
        o.SettleRestart(null, waved);
        CollectionAssert.AreEqual(new[] { -30 }, waved);
        Assert.AreEqual(TailReason.FreePass, o.TailReasonOf(-30));
        Assert.IsTrue(o.IsLapped(40));

        // And the scene's own car (the player's), behind an AI leader.
        o.Freeze(new[] { -10, 40, -30 }, new double[] { 10000, 7400, 7200 }, Lap);
        Assert.AreEqual(40, o.PickFreePass());
        waved.Clear();
        o.SettleRestart(null, waved);
        CollectionAssert.AreEqual(new[] { 40 }, waved);
    }

    [Test]
    public void NoFreePassWhenTheFirstCarALapDownBroughtTheCautionOut()
    {
        var o = FieldWithLappedCars(stopped: 3);
        Assert.AreEqual(-1, o.PickFreePass());
        Assert.IsTrue(o.FreePassWithheld);
        RunAll(o);
        var waved = new List<int>();
        o.SettleRestart(null, waved);
        CollectionAssert.IsEmpty(waved, "not passed down to the next car a lap down either");
    }

    [Test]
    public void NoFreePassWithEveryoneOnTheLeadLap()
    {
        var o = new CautionOrder();
        o.Freeze(new[] { 1, 2, 3 }, new double[] { 10000, 9500, 8000 }, Lap);
        Assert.AreEqual(-1, o.PickFreePass());
        Assert.IsFalse(o.FreePassWithheld);
    }

    [Test]
    public void ALappedCarAheadOfTheRestartLeaderThatStayedOut_IsWavedAround()
    {
        var o = FieldWithLappedCars();
        o.PickFreePass();   // 3
        RunAll(o);
        // The leader and 2 pit; 4 (a lap down) and 5 stay out. Back on the road, 4 is lined up ahead of the leader,
        // 5 behind everybody.
        var behindPaceCar = new Dictionary<int, float> { { 4, 20f }, { 1, 60f }, { 2, 70f }, { 3, 300f }, { 5, 400f } };
        o.Observe(1, true, 20f, 10050);
        o.Observe(2, true, 20f, 9950);
        o.Observe(1, false, Racing, 10100);
        o.Observe(2, false, Racing, 10090);
        var waved = new List<int>();
        o.SettleRestart(behindPaceCar, waved);
        CollectionAssert.AreEqual(new[] { 3, 4 }, waved, "free pass first, then the wave-around");
        Assert.AreEqual(TailReason.WaveAround, o.TailReasonOf(4));
        Assert.AreEqual(TailReason.None, o.TailReasonOf(5), "behind the leader on the road: no wave-around");
        Assert.IsTrue(o.IsLapped(5));
        CollectionAssert.AreEqual(new[] { 1, 2, 5, 3, 4 }, o.Queue);
    }

    [Test]
    public void ALappedCarThatPitted_IsNotWavedAround()
    {
        var o = FieldWithLappedCars();
        RunAll(o);
        o.Observe(4, true, 20f, 7250);
        o.Observe(4, false, Racing, 7300);
        var behindPaceCar = new Dictionary<int, float> { { 4, 20f }, { 1, 60f }, { 2, 70f }, { 3, 300f }, { 5, 400f } };
        var waved = new List<int>();
        o.SettleRestart(behindPaceCar, waved);
        Assert.IsFalse(waved.Contains(4));
        Assert.IsTrue(o.IsLapped(4));
    }

    // The leaders pit and the lapped cars stay out: a car one lap down is then just up the road of the restart leader, so a
    // little under a lap behind it by race distance. It is still a lap down - it drops back behind them all for the
    // restart - and was getting nothing (Josh, Texas on the phone, 2027-01-02).
    [Test]
    public void TheFreePassLinedUpJustAheadOfTheRestartLeader_IsStillWavedRound()
    {
        var o = FieldWithLappedCars();
        o.PickFreePass();   // 3
        RunAll(o);
        o.Observe(1, true, 20f, 12000);
        o.Observe(2, true, 20f, 11990);
        o.Observe(1, false, Racing, 12600);
        o.Observe(2, false, Racing, 12590);
        o.Observe(3, false, Racing, 10160);   // 60 m up the road of the leader, 2440 m behind it in the race
        o.Observe(4, false, Racing, 10140);   // the same, 20 m back
        o.Observe(5, false, Racing, 7500);    // two laps down, behind the leader on the road
        var behindPaceCar = new Dictionary<int, float> { { 3, 20f }, { 4, 40f }, { 1, 80f }, { 2, 90f }, { 5, 180f } };
        var waved = new List<int>();
        o.SettleRestart(behindPaceCar, waved);
        CollectionAssert.AreEqual(new[] { 3, 4 }, waved, "the free pass, then the wave-around");
        Assert.AreEqual(TailReason.FreePass, o.TailReasonOf(3));
        Assert.AreEqual(TailReason.WaveAround, o.TailReasonOf(4));
        Assert.IsTrue(o.IsLapped(5));
        CollectionAssert.AreEqual(new[] { 1, 2, 5, 3, 4 }, o.Queue);
    }

    // Really back on the lead lap: the leader lost a whole lap on pit road, and the car is right behind it on the road.
    [Test]
    public void ACarBackOnTheLeadLapByItself_IsNotWavedRound()
    {
        var o = FieldWithLappedCars();
        o.PickFreePass();   // 3
        RunAll(o);
        o.Observe(1, false, Racing, 10500);
        o.Observe(3, false, Racing, 10300);
        var behindPaceCar = new Dictionary<int, float> { { 1, 40f }, { 3, 240f } };
        var waved = new List<int>();
        o.SettleRestart(behindPaceCar, waved);
        Assert.IsFalse(waved.Contains(3));
        Assert.IsFalse(o.IsLapped(3));
    }

    // Still in its box for a long repair as the order is set: it is waved round all the same, and nobody waits for it there.
    [Test]
    public void TheFreePassOnPitRoadAsTheRestartIsSet_GoesRoundOnceItIsOut()
    {
        var o = FieldWithLappedCars();
        o.PickFreePass();   // 3
        RunAll(o);
        o.Observe(3, true, 0f, 7450);
        o.SetStaying(3, true);
        var waved = new List<int>();
        o.SettleRestart(null, waved);
        CollectionAssert.AreEqual(new[] { 3 }, waved);
        CollectionAssert.DoesNotContain(o.Queue, 3, "no place until it is off pit road");
        Assert.AreEqual(0, o.PassingCount, "the field does not wait to double up for it there");
        o.Observe(3, false, Racing, 10300);
        CollectionAssert.AreEqual(new[] { 1, 2, 4, 5, 3 }, o.Queue);
    }

    // Waved as soon as the safety car has the leader. It goes by the safety car - one lap of it fewer behind - and it is back
    // with the field when it has the next car ahead close in front of it, and not before it is well away from the front.
    [Test]
    public void TheFreePassPassesTheSafetyCarAndDrivesRoundToTheBackOfTheField()
    {
        var o = FieldWithLappedCars();
        o.PickFreePass();   // 3
        RunAll(o);
        Assert.IsTrue(o.WaveFreePass());
        Assert.IsFalse(o.WaveFreePass(), "once");
        Assert.AreEqual(TailReason.FreePass, o.TailReasonOf(3));
        Assert.AreEqual(1, o.PassingCount);

        // The safety car 30 m up the road of the leader, 10130 m into the race. The car is coming up through the train.
        const float sc = 10130f;
        void Step(float raceDistance, float ahead)
        {
            float behind = (float)(((sc - raceDistance) % Lap + Lap) % Lap);
            o.StepWave(3, CautionRules.LapsBehindSafetyCar(sc, raceDistance, behind, Lap), behind, ahead);
        }
        Step(sc - Lap - 200f, 10f);
        Step(sc - Lap - 5f, 5f);
        Assert.AreEqual(WaveStage.Passing, o.WaveOf(3), "still behind the safety car");
        Step(sc - Lap + 10f, 2000f);
        Assert.AreEqual(WaveStage.Passing, o.WaveOf(3), "alongside: not clear of it");
        Step(sc - Lap + 30f, 2000f);
        Assert.AreEqual(WaveStage.Rounding, o.WaveOf(3));
        Assert.AreEqual(0, o.PassingCount);
        Step(sc - Lap + 100f, 20f);
        Assert.AreEqual(WaveStage.Rounding, o.WaveOf(3), "a car just off pit road is not the back of the field");
        Step(sc - 500f, 200f);
        Assert.AreEqual(WaveStage.Rounding, o.WaveOf(3));
        Step(sc - 300f, 40f);
        Assert.AreEqual(WaveStage.Joined, o.WaveOf(3));

        o.Observe(3, false, Racing, sc - 300f);
        var waved = new List<int>();
        o.SettleRestart(null, waved);
        CollectionAssert.DoesNotContain(waved, 3, "one lap back, not two");
        Assert.AreEqual(0, o.LapsDown(3, 10100));
        Assert.AreEqual(3, o.Queue[o.Queue.Count - 1]);
    }

    // Two laps down it gets one of them back.
    [Test]
    public void TwoLapsDownTheFreePassGetsOneBack()
    {
        var o = FieldWithLappedCars();
        o.PickFreePass();
        RunAll(o);
        o.WaveFreePass();
        o.StepWave(3, 2, 100f, 10f);
        Assert.AreEqual(WaveStage.Passing, o.WaveOf(3));
        o.StepWave(3, 1, Lap - 40f, 2000f);
        Assert.AreEqual(WaveStage.Rounding, o.WaveOf(3));
    }

    // It drove by the safety car while that was still waiting for the leader: it has its lap already.
    [Test]
    public void AFreePassThatIsRoundAlready_IsNotSentRoundAgain()
    {
        var o = FieldWithLappedCars();
        o.PickFreePass();
        RunAll(o);
        o.WaveFreePass();
        o.StepWave(3, 0, 400f, 9f);
        o.StepWave(3, 0, 400f, 9f);
        Assert.AreEqual(WaveStage.Joined, o.WaveOf(3));
    }

    [Test]
    public void AFreePassNotByTheFieldAsItClosesUp_StaysALapDown()
    {
        var o = FieldWithLappedCars();
        o.PickFreePass();
        RunAll(o);
        o.WaveFreePass();
        var ended = new List<int>();
        o.EndPassing(ended);
        CollectionAssert.AreEqual(new[] { 3 }, ended);
        Assert.AreEqual(0, o.PassingCount);
        Assert.AreEqual(1, o.LapsDown(3, 10100));
    }

    [Test]
    public void TheRestartIsSettledOnce()
    {
        var o = FieldWithLappedCars();
        o.PickFreePass();
        RunAll(o);
        var waved = new List<int>();
        o.SettleRestart(null, waved);
        o.SettleRestart(null, waved);
        CollectionAssert.AreEqual(new[] { 3 }, waved);
    }

    [Test]
    public void IntoThePitsWithPitRoadClosed_ACarRestartsFromTheTail()
    {
        var o = new CautionOrder();
        o.Freeze(new[] { 1, 2, 3, 4 });
        o.Observe(1, false, Racing, 1400);
        o.Observe(2, false, Racing, 1300);
        o.Observe(3, false, Racing, 1200);
        o.Observe(4, false, Racing, 1100);
        o.PitRoadClosed = true;
        o.Observe(2, true, 20f, 1310, crossedPitEntryLine: true);
        Assert.AreEqual(TailReason.PitRoadClosed, o.TailReasonOf(2));
        o.PitRoadClosed = false;
        // Out again ahead of 3 and 4 on the road - but it restarts from the tail all the same.
        o.Observe(2, false, Racing, 1250);
        CollectionAssert.AreEqual(new[] { 1, 3, 4, 2 }, o.Queue);
        Assert.IsTrue(o.MustGiveWay(2));
    }

    [Test]
    public void OnPitRoadWithoutCrossingThePitEntryLine_IsNotPitting()
    {
        var o = new CautionOrder();
        o.Freeze(new[] { 1, 2 });
        o.Observe(1, false, Racing, 1400);
        o.Observe(2, false, Racing, 1300);
        o.PitRoadClosed = true;
        o.Observe(2, true, Racing, 1310, crossedPitEntryLine: false);
        o.Observe(2, false, Racing, 1320);
        Assert.AreEqual(TailReason.None, o.TailReasonOf(2));
    }

    // Only over the entry line: a car that gets onto pit road past it - off the track onto the exit lane - never crossed it.
    [Test]
    public void OnlyDrivingOverThePitEntryLineIsComingIn()
    {
        const float line = 141f;
        Assert.IsTrue(PitEntryLine.Crossed(140.5f, 141.2f, line), "over the line");
        Assert.IsFalse(PitEntryLine.Crossed(139f, 140f, line), "short of it");
        Assert.IsFalse(PitEntryLine.Crossed(700f, 701f, line), "on the exit lane");
        Assert.IsFalse(PitEntryLine.Crossed(141.5f, 140.5f, line), "backwards over it");
        Assert.IsFalse(PitEntryLine.Crossed(0f, 400f, line), "towed to its box");
    }

    [Test]
    public void IntoThePitsWithPitRoadOpen_IsNoPenalty()
    {
        var o = new CautionOrder();
        o.Freeze(new[] { 1, 2 });
        o.Observe(2, false, Racing, 1300);
        o.Observe(2, true, 20f, 1310, crossedPitEntryLine: true);
        Assert.AreEqual(TailReason.None, o.TailReasonOf(2));
    }

    [Test]
    public void ACarAlreadyOnPitRoadWhenTheFlagFlew_IsNotPenalised()
    {
        var o = new CautionOrder();
        o.Freeze(new[] { 1, 2 });
        o.PitRoadClosed = true;
        o.Observe(2, true, 20f, 1310, crossedPitEntryLine: true);
        Assert.AreEqual(TailReason.None, o.TailReasonOf(2));
    }

    [Test]
    public void ThePenalisedLineUpBehindTheFreePassAndWaveArounds()
    {
        var o = FieldWithLappedCars();
        o.PickFreePass();   // 3
        RunAll(o);
        o.SendToTail(2, TailReason.PitSpeeding);   // penalised first...
        var waved = new List<int>();
        o.SettleRestart(null, waved);             // ...then the free pass goes to the tail - ahead of it
        CollectionAssert.AreEqual(new[] { 1, 4, 5, 3, 2 }, o.Queue);
    }

    [Test]
    public void ATailCarThatPitsOrStopsStaysInTheTail()
    {
        var o = new CautionOrder();
        o.Freeze(new[] { 1, 2, 3 });
        o.Observe(1, false, Racing, 1400);
        o.Observe(2, false, Racing, 1300);
        o.Observe(3, false, Racing, 1200);
        o.SendToTail(1, TailReason.PitSpeeding);
        o.Observe(1, false, Stopped, 1400);
        Assert.IsFalse(o.IsQueued(1));
        o.Observe(1, false, Racing, 1410);
        CollectionAssert.AreEqual(new[] { 2, 3, 1 }, o.Queue);
        o.Observe(1, true, 20f, 1420);
        o.Observe(1, false, Racing, 1500);
        CollectionAssert.AreEqual(new[] { 2, 3, 1 }, o.Queue);
    }

    [Test]
    public void ADamagedCarStillOut_GoesToTheTail_AndLosesItsSlotIfTheFieldHasDoubledUp()
    {
        var order = new CautionOrder();
        order.Freeze(new[] { -11, -12, -13, -14 });
        var slots = new RestartSlots();
        slots.Latch(order.Queue);
        Assert.AreEqual(1, slots.SlotOf(-12));

        order.SendToTail(-12, TailReason.Damaged);
        slots.ToTail(-12);
        slots.Update(order.Queue);
        CollectionAssert.AreEqual(new[] { -11, -13, -14, -12 }, order.Queue);
        Assert.IsTrue(order.MustGiveWay(-12), "it lets the field by");
        Assert.AreEqual(4, slots.SlotOf(-12), "the last slot");
        Assert.AreEqual(2, slots.SlotOf(-13), "nobody else is moved");

        // A lap back after that does not move it up among the cars that are sound.
        order.SendToTail(-12, TailReason.WaveAround);
        Assert.AreEqual(TailReason.Damaged, order.TailReasonOf(-12));
    }

    [Test]
    public void ToTail_BeforeTheFieldDoublesUp_GivesNoSlot()
    {
        var slots = new RestartSlots();
        slots.ToTail(5);
        Assert.AreEqual(-1, slots.SlotOf(5));
    }
}
