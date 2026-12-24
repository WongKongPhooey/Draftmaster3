using Draftmaster.Sim;
using NUnit.Framework;

// Downforce: grip that grows with speed squared, and nothing at all for a car without any.
public class DownforceTests
{
    [Test]
    public void ACarWithNoneHasTheSameGripAtEverySpeed()
    {
        foreach (float v in new[] { 0f, 30f, 67f, 100f }) Assert.AreEqual(1f, Downforce.GripScale(0f, v));
    }

    [Test]
    public void ItGrowsWithTheSquareOfSpeed()
    {
        Assert.AreEqual(1f, Downforce.GripScale(0.5f, 0f), 1e-5f);
        Assert.AreEqual(1.5f, Downforce.GripScale(0.5f, Downforce.ReferenceMps), 1e-4f);
        Assert.AreEqual(1.125f, Downforce.GripScale(0.5f, Downforce.ReferenceMps * 0.5f), 1e-4f);
    }

    [Test]
    public void ItIsCapped() => Assert.AreEqual(Downforce.MaxScale, Downforce.GripScale(1.5f, 500f));
}
