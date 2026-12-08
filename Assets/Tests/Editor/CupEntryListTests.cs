using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;

// The Cup weekend entry list (CupRoster2026.WeekendEntryList): every full-time car races every round, and the
// part-time cars only fill the pit boxes left over. The race field and the garage lot both read it, so a car
// is never parked in its garage while it is out on pit road.
//
// The roster lives in Assembly-CSharp, which an asmdef can't reference, so it is reached by reflection.
public class CupEntryListTests
{
    static readonly System.Type Roster = System.Type.GetType("Draftmaster.Data.CupRoster2026, Assembly-CSharp");

    static List<(int number, bool partTime)> Entries()
    {
        Assert.IsNotNull(Roster, "CupRoster2026 is gone.");
        var list = new List<(int, bool)>();
        foreach (var e in (IEnumerable)Roster.GetProperty("Entries", BindingFlags.Public | BindingFlags.Static).GetValue(null))
        {
            var t = e.GetType();
            list.Add(((int)t.GetField("Number").GetValue(e), (bool)t.GetField("PartTime").GetValue(e)));
        }
        return list;
    }

    static HashSet<int> EntryList(int slots, string track) =>
        (HashSet<int>)Roster.GetMethod("WeekendEntryList", BindingFlags.Public | BindingFlags.Static)
                            .Invoke(null, new object[] { slots, track });

    static int FullTimeCount => Entries().Count(e => !e.partTime);

    [Test]
    public void EveryFullTimeCarIsEntered()
    {
        var entered = EntryList(FullTimeCount + 3, "Daytona");
        foreach (var e in Entries().Where(e => !e.partTime))
            Assert.IsTrue(entered.Contains(e.number), $"Full-time #{e.number} is not entered.");
    }

    [Test]
    public void PartTimersFillOnlyTheBoxesLeftOver()
    {
        var partTime = new HashSet<int>(Entries().Where(e => e.partTime).Select(e => e.number));
        Assert.Greater(partTime.Count, 3, "Not enough part-time cars on the roster to test with.");

        var entered = EntryList(FullTimeCount + 3, "Daytona");
        Assert.AreEqual(FullTimeCount + 3, entered.Count);
        Assert.AreEqual(3, entered.Count(partTime.Contains));

        var none = EntryList(FullTimeCount, "Daytona");
        Assert.AreEqual(0, none.Count(partTime.Contains), "A part-timer took a box with no room left.");
    }

    [Test]
    public void TheSameTrackAlwaysGetsTheSamePartTimers()
    {
        CollectionAssert.AreEquivalent(EntryList(FullTimeCount + 2, "WatkinsGlen"),
                                       EntryList(FullTimeCount + 2, "WatkinsGlen"));
    }

    [Test]
    public void ThePlayersCarIsFullTime()
    {
        Assert.IsTrue(Entries().Any(e => e.number == 89 && !e.partTime),
                      "#89 Emerson is the player's car and must race every round.");
    }
}
