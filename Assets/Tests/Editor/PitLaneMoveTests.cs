using NUnit.Framework;
using Draftmaster.Sim;

// An oval car called in to pit works its way down to the Inside lane without holding anybody up: Texas, 2026-12-22, where
// cars on their way in braked in the lanes to find a gap and came down in front of quicker cars.
public class PitLaneMoveTests
{
    static readonly TrainFollow.Spec Train = TrainFollow.Spec.Default;
    const float Mph = 1f / 2.237f;

    static bool Clears(float along, float otherMph, float myMph, float urgency) =>
        PitLaneMove.Clears(Train, along, otherMph * Mph, myMph * Mph, PitLaneMove.RoomShare(urgency));

    [Test]
    public void ItDoesNotComeDownInFrontOfAQuickerCar()
    {
        // Reddick ahead of Elliott, the move that brought out the caution at 689 s.
        Assert.IsFalse(Clears(-11f, 162f, 156f, 0f), "11 m ahead of a car 6 mph quicker");
        Assert.IsFalse(Clears(-11f, 162f, 156f, 1f), "not even on the last chance");
        Assert.IsTrue(Clears(-11f, 162f, 162f, 1f), "level on speed, on the last chance");
        Assert.IsTrue(Clears(-25f, 162f, 156f, 0f), "with room to spare");
    }

    [Test]
    public void ItDoesNotDropInOnTheBackOfASlowerCar()
    {
        Assert.IsFalse(Clears(12f, 140f, 160f, 0f));
        Assert.IsTrue(Clears(14f, 160f, 160f, 0f), "a following gap behind a car at its own speed is room enough");
    }

    [Test]
    public void ItNeverTakesAGapACarHardlyFitsIn()
    {
        for (float u = 0f; u <= 1f; u += 0.25f)
            Assert.IsFalse(Clears(-6f, 150f, 150f, u), $"urgency {u}");
    }

    [Test]
    public void LookingForAGapIsALiftNotBraking()
    {
        // T.Dillon: 141 mph of his own with nobody ahead, the car in the way down to 134 and slowing.
        float cap = PitLaneMove.LiftCap(127f * Mph, 141f * Mph, PitLaneMove.LiftMps(0f));
        Assert.Greater(cap, 138f * Mph);
        Assert.Greater(PitLaneMove.LiftCap(100f * Mph, 141f * Mph, PitLaneMove.LiftMps(1f)), 135f * Mph);
        // Nothing to lift for (the gap is opening on its own).
        Assert.IsTrue(float.IsPositiveInfinity(PitLaneMove.LiftCap(float.PositiveInfinity, 60f, 1.2f)));
    }

    [Test]
    public void TheHurryComesOnlyWhenItCannotComeRoundAgain()
    {
        Assert.AreEqual(0f, PitLaneMove.Urgency(2.5f, 0.9f), 1e-4f, "just called in, most of a lap to run");
        Assert.AreEqual(0f, PitLaneMove.Urgency(1.6f, 0.2f), 1e-4f, "another lap in the tank past this entry");
        Assert.AreEqual(1f, PitLaneMove.Urgency(1.2f, 0.5f), 1e-4f, "no lap left past it");
    }
}
