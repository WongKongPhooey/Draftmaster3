using Draftmaster.Sim;
using NUnit.Framework;

// The close draft: a couple of car lengths off the bumper ahead on a superspeedway, a car is sucked up to it - and the
// rows of a rolling start are not.
public class CloseDraftTests
{
    const float Plate = 190f / 2.237f;
    static float Gap(float carLengthsOfAir) => CloseDraft.CarLengthM + carLengthsOfAir * CloseDraft.CarLengthM;

    [Test]
    public void FullFromHalfACarLength_GoneByTwoAndAHalf()
    {
        Assert.AreEqual(1f, CloseDraft.Share(Gap(0.2f), 0f), 1e-5f);
        Assert.AreEqual(1f, CloseDraft.Share(Gap(0.5f), 0f), 1e-5f);
        Assert.AreEqual(0.5f, CloseDraft.Share(Gap(1.5f), 0f), 1e-5f);
        Assert.AreEqual(0f, CloseDraft.Share(Gap(2.5f), 0f), 1e-5f);
        Assert.AreEqual(0f, CloseDraft.Share(Gap(4f), 0f), 1e-5f);
        Assert.AreEqual(0f, CloseDraft.Share(-3f, 0f), "a car behind pulls nobody");
    }

    [Test]
    public void OnlyOnTheLineOfTheCarAhead()
    {
        Assert.AreEqual(0.5f, CloseDraft.Share(Gap(0.5f), 0.7f), 1e-5f);
        Assert.AreEqual(0f, CloseDraft.Share(Gap(0.5f), 1.4f), "a lane over");
        Assert.AreEqual(CloseDraft.Share(Gap(1f), 0.3f), CloseDraft.Share(Gap(1f), -0.3f), 1e-6f);
    }

    [Test]
    public void NothingOffARollingStart_AllOfItAtPackSpeed()
    {
        Assert.AreEqual(0f, CloseDraft.OnShare(51f / 2.237f, Plate), "the green");
        Assert.AreEqual(0f, CloseDraft.OnShare(140f / 2.237f, Plate));
        Assert.AreEqual(1f, CloseDraft.OnShare(165f / 2.237f, Plate), 1e-5f);
        Assert.AreEqual(1f, CloseDraft.OnShare(195f / 2.237f, Plate), 1e-5f);
        Assert.AreEqual(0f, CloseDraft.OnShare(190f / 2.237f, 0f), "no plate, no close draft");
    }
}
