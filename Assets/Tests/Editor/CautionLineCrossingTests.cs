using Draftmaster.Sim;
using NUnit.Framework;

// When the caution skip may be offered: once the player has crossed the line since the caution came out, in whichever
// car they are in (CautionLineCrossing, used by FormationSkip).
public class CautionLineCrossingTests
{
    static CautionLineCrossing<string> Caution()
    {
        var line = new CautionLineCrossing<string>();
        line.Note("mine", 10);
        line.Note("lapped teammate", 7);
        line.Note("leading teammate", 11);
        return line;
    }

    [Test]
    public void CrossedOnceThePlayersCarStartsAnotherLap()
    {
        var line = Caution();
        Assert.IsFalse(line.Step("mine", 10), "crossed before the line");
        Assert.IsTrue(line.Step("mine", 11));
    }

    [Test]
    public void ALappedTeammateIsHeldToItsOwnLapCount()
    {
        var line = Caution();
        line.Step("mine", 10);
        Assert.IsFalse(line.Step("lapped teammate", 7), "crossed by swapping cars");
        Assert.IsTrue(line.Step("lapped teammate", 8), "a car laps down never read as having crossed the line");
    }

    [Test]
    public void SwappingIntoACarALapAheadIsNotACrossing()
    {
        var line = Caution();
        line.Step("mine", 10);
        Assert.IsFalse(line.Step("leading teammate", 11));
        Assert.IsTrue(line.Step("leading teammate", 12));
    }

    [Test]
    public void OnceCrossedASwapToATeammateAndBackKeepsIt()
    {
        var line = Caution();
        line.Step("mine", 11);
        Assert.IsTrue(line.Step("lapped teammate", 7), "the swap took the skip away");
        Assert.IsTrue(line.Step("mine", 11));
    }

    [Test]
    public void ACarNotNotedHasToCrossFromWhereItWasFirstSeen()
    {
        var line = Caution();
        Assert.IsFalse(line.Step("late", 3));
        Assert.IsTrue(line.Step("late", 4));
        Assert.IsTrue(line.Step(null, -1), "a frame with no player car forgot the crossing");
    }

    [Test]
    public void TheNextCautionStartsAfresh()
    {
        var line = Caution();
        line.Step("mine", 11);
        line.Reset();
        Assert.IsFalse(line.Crossed);
        line.Note("mine", 20);
        Assert.IsFalse(line.Step("mine", 20));
        Assert.IsTrue(line.Step("mine", 21));
    }
}
