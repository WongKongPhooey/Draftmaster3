using Draftmaster.Sim;
using NUnit.Framework;

// SINGLE RACE's choice of sessions: the race alone, with qualifying, or with practice too.
public class RaceFormatRulesTests
{
    [Test]
    public void EachFormatAddsASession()
    {
        Assert.IsFalse(RaceFormatRules.HasQualifying(RaceFormat.RaceOnly));
        Assert.IsFalse(RaceFormatRules.HasPractice(RaceFormat.RaceOnly));
        Assert.IsTrue(RaceFormatRules.HasQualifying(RaceFormat.QualifyingAndRace));
        Assert.IsFalse(RaceFormatRules.HasPractice(RaceFormat.QualifyingAndRace));
        Assert.IsTrue(RaceFormatRules.HasQualifying(RaceFormat.FullWeekend));
        Assert.IsTrue(RaceFormatRules.HasPractice(RaceFormat.FullWeekend));
    }

    [Test]
    public void SteppingStopsAtTheEnds()
    {
        Assert.AreEqual(RaceFormat.RaceOnly, RaceFormatRules.StepBy(RaceFormat.RaceOnly, -1));
        Assert.AreEqual(RaceFormat.QualifyingAndRace, RaceFormatRules.StepBy(RaceFormat.RaceOnly, 1));
        Assert.AreEqual(RaceFormat.FullWeekend, RaceFormatRules.StepBy(RaceFormat.QualifyingAndRace, 1));
        Assert.AreEqual(RaceFormat.FullWeekend, RaceFormatRules.StepBy(RaceFormat.FullWeekend, 1));
    }

    [Test]
    public void AnUnknownSavedNumberIsJustTheRace()
    {
        Assert.AreEqual(RaceFormat.RaceOnly, RaceFormatRules.FromSaved(-1));
        Assert.AreEqual(RaceFormat.RaceOnly, RaceFormatRules.FromSaved(99));
        foreach (var f in RaceFormatRules.All) Assert.AreEqual(f, RaceFormatRules.FromSaved((int)f));
    }
}
