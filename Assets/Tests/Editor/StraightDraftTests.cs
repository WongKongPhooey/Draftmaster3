using Draftmaster.Sim;
using NUnit.Framework;
using UnityEngine;

// Down a straight the tow reaches further and is worth more; through a turn it is as it always was
// (Draftmaster.Sim.StraightDraft, read by DraftAero). Engine-free: also runs headless.
public class StraightDraftTests
{
    // Texas (FortWorth) as built: S216, a 20-degree tri-oval kink (R145), S160, Turns 1-2 (160 degrees, R227),
    // the 460 m back straight, Turns 3-4, S160, the other kink. The lap starts at the start/finish line.
    static readonly float[] Lengths = { 216f, 51f, 160f, 635f, 460f, 635f, 160f, 51f };
    static readonly float[] AnglesDeg = { 0f, 20f, 0f, 160f, 0f, 160f, 0f, 20f };
    static float Lap => 216f + 51f + 160f + 635f + 460f + 635f + 160f + 51f;

    static float[] Cum()
    {
        var rad = new float[AnglesDeg.Length];
        for (int i = 0; i < rad.Length; i++) rad[i] = AnglesDeg[i] * Mathf.Deg2Rad;
        return StraightDraft.CumulativeTurn(Lengths, rad);
    }

    static float ShareAt(float d) => StraightDraft.Share(Lengths, Cum(), Lap, d);

    [Test]
    public void BackStraightIsAStraight()
    {
        float mid = 216f + 51f + 160f + 635f + 230f;
        Assert.AreEqual(1f, ShareAt(mid), 1e-4f);
    }

    [Test]
    public void TheTurnsKeepTheTowAsItWas()
    {
        float midTurn12 = 216f + 51f + 160f + 317f;
        float midTurn34 = 216f + 51f + 160f + 635f + 460f + 317f;
        Assert.AreEqual(0f, ShareAt(midTurn12), 1e-4f);
        Assert.AreEqual(0f, ShareAt(midTurn34), 1e-4f);
        Assert.AreEqual(1f, StraightDraft.RangeScale(0f), 1e-5f);
        Assert.AreEqual(1f, StraightDraft.TowScale(0f), 1e-5f);
    }

    [Test]
    public void TriOvalKinkDraftsLikeAStraight()
    {
        Assert.AreEqual(1f, ShareAt(216f + 25f), 1e-4f);
        Assert.AreEqual(1f, ShareAt(0f), 1e-4f);   // start/finish, between the two kinks
    }

    [Test]
    public void RampsInOverTheCornerExit()
    {
        float exit = 216f + 51f + 160f + 635f;     // Turn 2 exit
        float before = ShareAt(exit - 60f), at = ShareAt(exit), after = ShareAt(exit + 60f);
        Assert.Less(before, at);
        Assert.Less(at, after);
        Assert.Greater(at, 0f);
        Assert.Less(at, 1f);
    }

    [Test]
    public void WrapsRoundTheLap()
    {
        Assert.AreEqual(ShareAt(30f), ShareAt(30f + Lap), 1e-4f);
        Assert.AreEqual(ShareAt(Lap - 30f), ShareAt(-30f), 1e-4f);
    }

    [Test]
    public void FullStraightReachesFurtherAndPullsHarder()
    {
        Assert.AreEqual(StraightDraft.RangeGain, StraightDraft.RangeScale(1f), 1e-5f);
        Assert.AreEqual(StraightDraft.TowGain, StraightDraft.TowScale(1f), 1e-5f);
        Assert.Greater(StraightDraft.RangeGain, 1f);
        Assert.Greater(StraightDraft.TowGain, 1f);
    }

    [Test]
    public void ShareFollowsTheAverageRadius()
    {
        float window = 200f;
        Assert.AreEqual(0f, StraightDraft.ShareFromTurning(window / 200f, window), 1e-4f);   // R200: a turn
        Assert.AreEqual(1f, StraightDraft.ShareFromTurning(window / 800f, window), 1e-4f);   // R800: a straight
        Assert.AreEqual(0.5f, StraightDraft.ShareFromTurning(window / 400f, window), 1e-4f); // R400: half way
        Assert.AreEqual(1f, StraightDraft.ShareFromTurning(0f, window), 1e-4f);
    }
}
