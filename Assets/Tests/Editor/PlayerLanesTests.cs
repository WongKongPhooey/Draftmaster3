using Draftmaster.Sim;
using NUnit.Framework;

// The player's three lanes on a road course (PlayerLanes): the racing line and a lane's spacing either side, moved as
// one set so that near an edge they stay left, middle and right of each other instead of piling onto one side.
public class PlayerLanesTests
{
    // Watkins Glen's 14 m road less the AI's 1.4 m edge margin each side.
    const float Lo = -5.6f, Hi = 5.6f, Spacing = 3.2f;

    static float L(int lane, float line, float lo = Lo, float hi = Hi, float spacing = Spacing)
        => PlayerLanes.Lateral(lane, line, lo, hi, spacing);

    [Test]
    public void MidRoad_TheMiddleLaneIsTheRacingLine_AndTheOthersASpacingEitherSide()
    {
        Assert.AreEqual(0.5f, L(0, 0.5f), 1e-4f);
        Assert.AreEqual(-2.7f, L(-1, 0.5f), 1e-4f);
        Assert.AreEqual(3.7f, L(1, 0.5f), 1e-4f);
    }

    [Test]
    public void RacingLineOnTheLeftEdge_TheSetSlidesIn_RightIsRightOfCentre()
    {
        // Turn 9: the line runs the outside (left) kerb at -5.6.
        float left = L(-1, -5.6f), middle = L(0, -5.6f), right = L(1, -5.6f);
        Assert.AreEqual(-4.6f, left, 1e-4f, "left keeps the edge margin inside the bounds");
        Assert.AreEqual(-1.4f, middle, 1e-4f);
        Assert.AreEqual(1.8f, right, 1e-4f);
        Assert.Greater(right, 0f, "the right lane is right of the centre of the road");
    }

    [Test]
    public void RacingLineOnTheRightEdge_MirrorsIt()
    {
        Assert.AreEqual(4.6f, L(1, 5.48f), 1e-4f);
        Assert.AreEqual(1.4f, L(0, 5.48f), 1e-4f);
        Assert.AreEqual(-1.8f, L(-1, 5.48f), 1e-4f);
    }

    [Test]
    public void TheLanesNeverMerge_AndNeverLeaveTheBounds()
    {
        for (float line = -8f; line <= 8f; line += 0.25f)
        {
            float a = L(-1, line), b = L(0, line), c = L(1, line);
            Assert.AreEqual(Spacing, b - a, 1e-4f, $"line {line}");
            Assert.AreEqual(Spacing, c - b, 1e-4f, $"line {line}");
            Assert.GreaterOrEqual(a, Lo - 1e-4f);
            Assert.LessOrEqual(c, Hi + 1e-4f);
        }
    }

    [Test]
    public void ANarrowRoad_SpreadsTheThreeEvenlyAcrossIt()
    {
        // Watkins Glen's Turn 1 exit: 10 m wide, bounds +-3.6.
        Assert.AreEqual(-3.2f, L(-1, -3f, -3.6f, 3.6f), 1e-4f);
        Assert.AreEqual(0f, L(0, -3f, -3.6f, 3.6f), 1e-4f);
        Assert.AreEqual(3.2f, L(1, -3f, -3.6f, 3.6f), 1e-4f);
        // Narrower than two spacings: even thirds of what there is.
        Assert.AreEqual(-2.5f, L(-1, 1f, -2.5f, 2.5f), 1e-4f);
        Assert.AreEqual(0f, L(0, 1f, -2.5f, 2.5f), 1e-4f);
        Assert.AreEqual(2.5f, L(1, 1f, -2.5f, 2.5f), 1e-4f);
    }
}
