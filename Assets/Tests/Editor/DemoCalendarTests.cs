using Draftmaster.Tracks;
using NUnit.Framework;
using UnityEngine;

// The demo's four rounds: finishing one has to move the career on, not reload the venue just raced.
public class DemoCalendarTests
{
    [Test]
    public void Rounds_RunDaytona_Texas_WatkinsGlen_Martinsville()
    {
        CollectionAssert.AreEqual(new[] { "Daytona", "FortWorth", "WatkinsGlen", "Martinsville" }, DemoCalendar.Rounds);
        Assert.AreEqual("Daytona", DemoCalendar.Opener);
    }

    [Test]
    public void After_WalksTheCalendarInOrder_AndWrapsAtTheEnd()
    {
        Assert.AreEqual("FortWorth", DemoCalendar.After("Daytona"));
        Assert.AreEqual("WatkinsGlen", DemoCalendar.After("FortWorth"));
        Assert.AreEqual("Martinsville", DemoCalendar.After("WatkinsGlen"));
        Assert.AreEqual("Daytona", DemoCalendar.After("Martinsville"));
    }

    [Test]
    public void After_AnOffCalendarTrack_RejoinsAtTheOpener()
    {
        Assert.AreEqual("Daytona", DemoCalendar.After("Bristol"));
        Assert.AreEqual("Daytona", DemoCalendar.After(null));
    }

    [Test]
    public void EveryRound_HasGeometryAndAPackage()
    {
        foreach (var id in DemoCalendar.Rounds)
        {
            Assert.IsNotNull(Resources.Load<ScriptableObject>("Tracks/" + id), $"no geometry for {id}");
            Assert.IsNotNull(Resources.Load<GameObject>("TrackPackages/" + id), $"no package for {id}");
        }
    }
}
