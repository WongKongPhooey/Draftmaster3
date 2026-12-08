using System.Collections.Generic;
using Draftmaster.Sim;
using NUnit.Framework;

// Who is leading (RaceLeader): the race leader, the car the safety car picks up, the car that takes the restart and the car
// the green waves for. Engine-free: also runs in Tools/HeadlessTests.
public class RaceLeaderTests
{
    const float Lap = 2400f;

    struct Runner { public bool gone, pit, caught; }

    class Order : RaceLeader.IRunningOrder
    {
        public readonly List<Runner> cars = new List<Runner>();
        public int pitLookups;
        public Order(params Runner[] field) { cars.AddRange(field); }
        public int Count => cars.Count;
        public bool Running(int i) => !cars[i].gone;
        public bool Caught(int i) => cars[i].caught;
        public bool OnPitRoad(int i) { pitLookups++; return cars[i].pit; }
    }

    static readonly Runner Racing = new Runner(), Stopped = new Runner { gone = true }, Pitting = new Runner { pit = true },
                           CaughtUp = new Runner { caught = true };

    class Road : RaceLeader.IRoad
    {
        readonly List<(int id, float at, bool onTrack)> _cars = new List<(int, float, bool)>();
        public Road Add(int id, float at, bool onTrack = true) { _cars.Add((id, at, onTrack)); return this; }
        public int Count => _cars.Count;
        public int Id(int i) => _cars[i].id;
        public bool OnTrack(int i) => _cars[i].onTrack;
        public float At(int i)
        {
            Assert.IsTrue(_cars[i].onTrack, "measured a car that is not on the track");
            return _cars[i].at;
        }
    }

    // ---- The race leader and the car the safety car picks up ----

    [Test]
    public void WithTheFieldRunning_BothAreFirstPlace_AndNobodyElseIsLookedAt()
    {
        var order = new Order(Racing, Racing, Pitting);
        Assert.AreEqual(0, RaceLeader.RaceLeaderIn(order));
        Assert.AreEqual(0, RaceLeader.PickupLeaderIn(order));
        Assert.AreEqual(2, order.pitLookups);
    }

    [Test]
    public void NeitherIsACarStoppedOnTheTrackOrOnPitRoad()
    {
        var order = new Order(Stopped, Pitting, Racing, Racing);
        Assert.AreEqual(2, RaceLeader.RaceLeaderIn(order));
        Assert.AreEqual(2, RaceLeader.PickupLeaderIn(order));
    }

    [Test]
    public void ACarCaughtInTheCrash_MayBeTheRaceLeader_ButIsNotPickedUp()
    {
        var order = new Order(CaughtUp, Racing);
        Assert.AreEqual(0, RaceLeader.RaceLeaderIn(order));
        Assert.AreEqual(1, RaceLeader.PickupLeaderIn(order));
    }

    [Test]
    public void WithNobodyRunning_ThereIsNeither()
    {
        foreach (var order in new[] { new Order(), new Order(Stopped, Pitting) })
        {
            Assert.AreEqual(-1, RaceLeader.RaceLeaderIn(order));
            Assert.AreEqual(-1, RaceLeader.PickupLeaderIn(order));
        }
        Assert.AreEqual(-1, RaceLeader.PickupLeaderIn(new Order(CaughtUp)));
    }

    // ---- The restart leader ----

    [Test]
    public void BeforeTheFieldDoublesUp_TheRestartLeaderIsTheHeadOfTheQueue()
    {
        // Negative ids: a car spawned in the game has one.
        Assert.IsTrue(RaceLeader.RestartLeaderIn(new[] { -30, 10, 20 }, new RestartSlots(), out int id));
        Assert.AreEqual(-30, id);
    }

    [Test]
    public void OnceItHas_ACarThatJoinsTheHeadOfTheQueueLate_DoesNotTakeTheLead()
    {
        var slots = new RestartSlots();
        slots.Latch(new[] { -1, -2, -3 });
        var queue = new[] { -9, -1, -2, -3 };   // off pit road, ahead of the leader on race distance
        slots.Update(queue);
        Assert.IsTrue(RaceLeader.RestartLeaderIn(queue, slots, out int id));
        Assert.AreEqual(-1, id);
    }

    [Test]
    public void WhenTheRestartLeaderStops_TheNextInTheLineUpTakesOver()
    {
        var slots = new RestartSlots();
        slots.Latch(new[] { 1, 2, 3 });
        var queue = new[] { 3, 2 };
        slots.Update(queue);
        Assert.IsTrue(RaceLeader.RestartLeaderIn(queue, slots, out int id));
        Assert.AreEqual(2, id);
    }

    [Test]
    public void WhenTheRestartLeaderIsSentToTheTail_TheNextInTheLineUpTakesOver()
    {
        var slots = new RestartSlots();
        slots.Latch(new[] { 1, 2, 3 });
        slots.ToTail(1);
        Assert.IsTrue(RaceLeader.RestartLeaderIn(new[] { 1, 2, 3 }, slots, out int id));
        Assert.AreEqual(2, id);
    }

    [Test]
    public void WithAnEmptyQueue_OrNobodyInItWithASlot_ThereIsNoRestartLeader()
    {
        Assert.IsFalse(RaceLeader.RestartLeaderIn(new int[0], new RestartSlots(), out _));
        var slots = new RestartSlots();
        slots.Latch(new int[0]);
        Assert.IsFalse(RaceLeader.RestartLeaderIn(new[] { 1 }, slots, out _));
    }

    [Test]
    public void ThePickupAndRestartLeaders_AreTheSameCar_InAnOrdinaryCaution()
    {
        var queue = new CautionOrder();
        queue.Freeze(new[] { 1, 2, 3, 4 });
        queue.Drop(1);                           // wrecked
        queue.Observe(2, true, 20f, 5000.0);     // pits
        queue.Observe(3, false, 30f, 4990.0);
        queue.Observe(4, false, 30f, 4980.0);
        var byPlace = new List<int> { 1, 2, 3, 4 };
        byPlace.Sort((a, b) => queue.Key(a).CompareTo(queue.Key(b)));   // as RacePositionTracker sorts
        var order = new Order();
        foreach (int id in byPlace)
            order.cars.Add(new Runner { gone = queue.IsDropped(id), pit = queue.IsOnPit(id), caught = queue.IsCaught(id) });

        Assert.IsTrue(RaceLeader.RestartLeaderIn(queue.Queue, new RestartSlots(), out int restart));
        Assert.AreEqual(3, restart);
        Assert.AreEqual(restart, byPlace[RaceLeader.PickupLeaderIn(order)]);
    }

    // ---- The car the green waves for ----

    [Test]
    public void TheGreenIsForTheRestartLeader_NotACarJustOffPitRoadUpTheRoad()
    {
        var road = new Road().Add(1, 1000f).Add(2, 990f).Add(3, 980f).Add(9, 2100f);
        Assert.AreEqual(1000f, RaceLeader.GreenLeaderAt(road, true, 1, Lap));
        // Where the front of the train gives the wrong car: the empty road is ahead of the straggler.
        Assert.AreEqual(2100f, RaceLeader.GreenLeaderAt(road, false, 0, Lap));
    }

    [Test]
    public void WithNoRestartLeaderOnTheTrack_TheGreenIsForTheFrontOfTheTrain()
    {
        var road = new Road().Add(1, 50f, onTrack: false).Add(2, 990f).Add(3, 980f);
        Assert.AreEqual(990f, RaceLeader.GreenLeaderAt(road, true, 1, Lap));
        Assert.AreEqual(990f, RaceLeader.GreenLeaderAt(road, true, 77, Lap));
        Assert.AreEqual(-1f, RaceLeader.GreenLeaderAt(new Road().Add(1, 50f, onTrack: false), true, 1, Lap));
    }

    [Test]
    public void TheFrontOfTheTrain_IsFoundAcrossTheStartFinishLine()
    {
        Assert.AreEqual(40f, RaceLeader.FrontOfTrain(new List<float> { Lap - 60f, Lap - 10f, 40f, 15f }, Lap));
        Assert.AreEqual(500f, RaceLeader.FrontOfTrain(new List<float> { 480f, 500f, 460f }, Lap));
        Assert.AreEqual(100f, RaceLeader.FrontOfTrain(new List<float> { Lap + 100f }, Lap), 1e-3f);
        Assert.AreEqual(-1f, RaceLeader.FrontOfTrain(new List<float>(), Lap));
        Assert.AreEqual(-1f, RaceLeader.FrontOfTrain(new List<float> { 10f }, 0f));
    }

    [Test]
    public void ACarIsFoundOnTheTrackOnly()
    {
        var road = new Road().Add(-1, 10f, onTrack: false).Add(-2, 20f);
        Assert.IsFalse(RaceLeader.TryFind(road, -1, out _));
        Assert.IsFalse(RaceLeader.TryFind(road, 0, out _));
        Assert.IsTrue(RaceLeader.TryFind(road, -2, out float at));
        Assert.AreEqual(20f, at);
    }

    [Test]
    public void TheRoadToTheLine_RunsOnRoundTheLap()
    {
        Assert.AreEqual(100f, RaceLeader.ToLine(200f, 300f, Lap));
        Assert.AreEqual(Lap - 100f, RaceLeader.ToLine(400f, 300f, Lap));
    }

    // ---- Picking the leader up ----

    [Test]
    public void TheLeaderIsPickedUpFromCloseBehind_AcrossTheLineToo()
    {
        Assert.IsTrue(RaceLeader.BehindSafetyCar(30f, Lap - 70f, Lap, 120f, out float behind));
        Assert.AreEqual(100f, behind, 1e-3f);
        Assert.IsFalse(RaceLeader.BehindSafetyCar(500f, 370f, Lap, 120f, out _), "too far back");
        Assert.IsFalse(RaceLeader.BehindSafetyCar(500f, 510f, Lap, 120f, out _), "already past");
        Assert.IsFalse(RaceLeader.BehindSafetyCar(500f, 500f, Lap, 120f, out _), "level");
    }

    [TestCase(0f, 40f, true, TestName = "alongside")]
    [TestCase(-7f, 40f, true, TestName = "alongside, just back")]
    [TestCase(11f, 40f, true, TestName = "just ahead")]
    [TestCase(13f, 40f, false, TestName = "clear ahead")]
    [TestCase(-50f, 60f, true, TestName = "ahead of the leader, coming by")]
    [TestCase(-50f, 45f, false, TestName = "ahead of the leader, following")]
    [TestCase(-120f, 90f, false, TestName = "behind the leader")]
    public void TheSafetyCarWaitsForCarsInTheWay(float gap, float mph, bool blocks) =>
        Assert.AreEqual(blocks, RaceLeader.BlocksPickup(gap, mph, leaderBehind: 100f, safetyCarMph: 40f, sideClearM: 12f, passingMph: 10f));
}
