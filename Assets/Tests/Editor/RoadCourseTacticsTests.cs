using Draftmaster.Sim;
using NUnit.Framework;

// The player's road-course picks (RoadCourseTactics): Defend leans to the inside of corners at the end of a straight,
// Attack takes the clearest line - the ideal, then the inside, then the outside.
public class RoadCourseTacticsTests
{
    // A made-up lap: 200 m straight, a 90 right (100 m), a chicane (left 40 m straight off it, then right 40 m), 30 m of
    // straight, a 60 left (80 m), a 10-degree kink (20 m) and 300 m of straight home. 810 m.
    static readonly float[] Lengths = { 200f, 100f, 40f, 40f, 30f, 80f, 20f, 300f };
    static readonly float[] Angles  = {   0f, -90f, 45f, -45f, 0f, 60f, -10f,   0f };
    const float Lap = 810f;

    static RoadCourseTactics.Corner[] Corners() => RoadCourseTactics.Corners(Lengths, Angles);

    [Test]
    public void CornersRunTurnToTurn_AndAKinkIsStraight()
    {
        var c = Corners();
        Assert.AreEqual(4, c.Length);
        Assert.AreEqual(200f, c[0].Start, 1e-3f); Assert.AreEqual(300f, c[0].End, 1e-3f); Assert.AreEqual(1, c[0].Inside);
        Assert.AreEqual(300f, c[1].Start, 1e-3f); Assert.AreEqual(-1, c[1].Inside);
        Assert.AreEqual(340f, c[2].Start, 1e-3f); Assert.AreEqual(1, c[2].Inside);
        Assert.AreEqual(410f, c[3].Start, 1e-3f); Assert.AreEqual(-1, c[3].Inside);
        // The kink and the run home are straight before the first corner: 20 + 300 + 200.
        Assert.AreEqual(520f, c[0].StraightBefore, 1e-3f);
    }

    [Test]
    public void OnlyCornersAfterAStraightAreDefended_NotTheChicane()
    {
        var c = Corners();
        Assert.IsTrue(c[0].Defended);
        Assert.IsFalse(c[1].Defended, "the chicane's first half comes straight off the right-hander");
        Assert.IsFalse(c[2].Defended, "and its second half straight off the first");
        Assert.IsFalse(c[3].Defended, "30 m of straight is not enough");
    }

    [Test]
    public void DefendCoversTheInsideFromBeforeTurnInToTheCornersEnd_ThenLetsGo()
    {
        var c = Corners();
        Assert.AreEqual(0f, RoadCourseTactics.DefendWeight(20f, c, Lap, out _), 1e-4f, "mid-straight, well before");
        float easing = RoadCourseTactics.DefendWeight(200f - 100f, c, Lap, out int side);
        Assert.That(easing, Is.GreaterThan(0f).And.LessThan(1f));
        Assert.AreEqual(1, side);
        Assert.AreEqual(1f, RoadCourseTactics.DefendWeight(200f - 60f, c, Lap, out _), 1e-4f);
        Assert.AreEqual(1f, RoadCourseTactics.DefendWeight(290f, c, Lap, out _), 1e-4f, "through the corner");
        Assert.AreEqual(0f, RoadCourseTactics.DefendWeight(300f + 40f, c, Lap, out _), 1e-4f, "back on the line");
        Assert.AreEqual(0f, RoadCourseTactics.DefendWeight(450f, c, Lap, out _), 1e-4f, "the left after a short straight");
    }

    [Test]
    public void DefendNeverStartsBeforeTheStraightDoes()
    {
        // A left then a right 60 m apart: the right's lean starts where the left ends, not on top of it.
        var c = RoadCourseTactics.Corners(new[] { 300f, 100f, 60f, 100f, 300f }, new[] { 0f, 90f, 0f, -90f, 0f });
        Assert.AreEqual(60f, c[1].StraightBefore, 1e-3f);
        Assert.AreEqual(1f, RoadCourseTactics.DefendWeight(399f, c, 860f, out int side), 1e-4f);
        Assert.AreEqual(-1, side, "still on the left-hander's inside as it ends");
        Assert.That(RoadCourseTactics.DefendWeight(401f, c, 860f, out side), Is.GreaterThan(0.9f));
        Assert.AreEqual(-1, side, "the left-hander's lean eases off before the right-hander's takes over");
        Assert.AreEqual(1f, RoadCourseTactics.DefendWeight(440f, c, 860f, out side), 1e-4f);
        Assert.AreEqual(1, side);
    }

    [Test]
    public void AttackTakesTheIdealFirst_ThenTheInside_ThenTheOutside()
    {
        Assert.AreEqual(0, RoadCourseTactics.AttackLine(0, 5f, 1, true, true, true));
        Assert.AreEqual(1, RoadCourseTactics.AttackLine(0, 5f, 1, false, true, true), "inside of a right-hander");
        Assert.AreEqual(-1, RoadCourseTactics.AttackLine(0, 5f, -1, false, true, true), "inside of a left-hander");
        Assert.AreEqual(-1, RoadCourseTactics.AttackLine(0, 5f, 1, false, true, false), "inside full: the outside");
        Assert.AreEqual(0, RoadCourseTactics.AttackLine(0, 5f, 1, false, false, false), "nothing clear: follow");
    }

    [Test]
    public void AttackHoldsAClearLineForAMoment_ButLeavesABlockedOneAtOnce()
    {
        Assert.AreEqual(1, RoadCourseTactics.AttackLine(1, 0.3f, 1, true, true, true), "just moved: stays");
        Assert.AreEqual(0, RoadCourseTactics.AttackLine(1, 2f, 1, true, true, true), "past the car: back to the ideal");
        Assert.AreEqual(-1, RoadCourseTactics.AttackLine(1, 0.1f, 1, false, true, false), "blocked: moves now");
    }

    [Test]
    public void NextInsideIsTheCornerTheCarIsIn_OrTheNextOne()
    {
        var c = Corners();
        Assert.AreEqual(1, RoadCourseTactics.NextInside(100f, c, Lap));
        Assert.AreEqual(1, RoadCourseTactics.NextInside(250f, c, Lap));
        Assert.AreEqual(-1, RoadCourseTactics.NextInside(320f, c, Lap));
        Assert.AreEqual(1, RoadCourseTactics.NextInside(700f, c, Lap), "round the line to the first corner");
    }

    [Test]
    public void ACornerAcrossTheLineIsOneCorner()
    {
        var c = RoadCourseTactics.Corners(new[] { 50f, 400f, 50f }, new[] { -40f, 0f, -40f });
        Assert.AreEqual(1, c.Length);
        Assert.AreEqual(450f, c[0].Start, 1e-3f);
        Assert.AreEqual(550f, c[0].End, 1e-3f);
        Assert.AreEqual(400f, c[0].StraightBefore, 1e-3f);
        Assert.AreEqual(1f, RoadCourseTactics.DefendWeight(20f, c, 500f, out int side), 1e-4f);
        Assert.AreEqual(1, side);
    }
}
