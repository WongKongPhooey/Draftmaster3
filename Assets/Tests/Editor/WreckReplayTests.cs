using System.Collections.Generic;
using NUnit.Framework;
using Draftmaster.Sim;

// The caution wreck replay's rules: the rolling tape, the bodywork keys, moving a stand-in between poses, which
// stretch of tape is the wreck, and the looping playhead.
public class WreckReplayTests
{
    static ReplayTape Tape(int capacity, float from, float to, float step)
    {
        var tape = new ReplayTape(capacity);
        for (float t = from; t <= to + 1e-4f; t += step) tape.Add(new ReplayPose(t, t * 10f, 0f, 0f));
        return tape;
    }

    // ---- The tape ----

    [Test]
    public void Tape_DropsTheOldestWhenFull()
    {
        var tape = Tape(5, 0f, 9f, 1f);
        Assert.AreEqual(5, tape.Count);
        Assert.AreEqual(5f, tape.OldestTime, 1e-4f);
        Assert.AreEqual(9f, tape.NewestTime, 1e-4f);
        Assert.AreEqual(7f, tape[2].time, 1e-4f);
    }

    [Test]
    public void Tape_OnlyRunsForward()
    {
        var tape = Tape(10, 0f, 3f, 1f);
        tape.Add(new ReplayPose(2f, 99f, 0f, 0f));
        tape.Add(new ReplayPose(3f, 99f, 0f, 0f));
        Assert.AreEqual(4, tape.Count);
        Assert.AreEqual(30f, tape[3].x, 1e-4f);
    }

    [Test]
    public void Slice_KeepsOnePoseEitherSideOfTheWindow()
    {
        var tape = Tape(100, 0f, 10f, 1f);
        var s = tape.Slice(2.5f, 5.5f);
        Assert.AreEqual(2f, s[0].time, 1e-4f);
        Assert.AreEqual(6f, s[s.Length - 1].time, 1e-4f);
        Assert.AreEqual(5, s.Length);
    }

    [Test]
    public void Slice_OutsideTheTape_IsEmpty()
    {
        var tape = Tape(100, 0f, 10f, 1f);
        Assert.AreEqual(0, tape.Slice(20f, 30f).Length);
        Assert.AreEqual(0, new ReplayTape(10).Slice(0f, 5f).Length);
    }

    // ---- Bodywork keys ----

    [Test]
    public void Keys_HoldTheLatestShapeAtOrBefore()
    {
        var k = new ReplayKeys<string>();
        k.Add(1f, "clean");
        k.Add(5f, "dented");
        k.Add(8f, "wrecked");
        Assert.AreEqual("clean", k.At(0f));     // before the first: the first
        Assert.AreEqual("clean", k.At(4.9f));
        Assert.AreEqual("dented", k.At(5f));
        Assert.AreEqual("wrecked", k.At(100f));
    }

    [Test]
    public void Keys_PruneKeepsWhatWasInForce()
    {
        var k = new ReplayKeys<string>();
        k.Add(1f, "clean");
        k.Add(5f, "dented");
        k.Add(8f, "wrecked");
        k.PruneBefore(6f);
        Assert.AreEqual(2, k.Count);
        Assert.AreEqual("dented", k.At(6f));
    }

    [Test]
    public void Keys_SliceStartsWithTheShapeInForce()
    {
        var k = new ReplayKeys<string>();
        k.Add(1f, "clean");
        k.Add(5f, "dented");
        k.Add(8f, "wrecked");
        k.Add(20f, "repaired");
        var s = k.Slice(3f, 10f);
        Assert.AreEqual(3, s.Count);
        Assert.AreEqual("clean", s.At(3f));
        Assert.AreEqual("wrecked", s.At(10f));
    }

    // ---- Moving a stand-in ----

    [Test]
    public void Sample_InterpolatesBetweenPoses()
    {
        var poses = new[] { new ReplayPose(0f, 0f, 0f, 0f), new ReplayPose(1f, 10f, 4f, 90f) };
        var p = ReplayMotion.Sample(poses, 0.5f);
        Assert.AreEqual(5f, p.x, 1e-4f);
        Assert.AreEqual(2f, p.y, 1e-4f);
        Assert.AreEqual(45f, p.angle, 1e-4f);
        Assert.IsTrue(p.visible);
    }

    [Test]
    public void Sample_TurnsTheShortWayRound()
    {
        // 350 to 10 degrees is a 20 degree turn through 0, not 340 back the other way.
        var poses = new[] { new ReplayPose(0f, 0f, 0f, 350f), new ReplayPose(1f, 1f, 0f, 10f) };
        float a = ReplayMotion.Sample(poses, 0.5f).angle;
        Assert.AreEqual(0f, ((a % 360f) + 360f) % 360f, 1e-3f);
    }

    [Test]
    public void Sample_JumpsATowRatherThanSlidingAcrossTheInfield()
    {
        var poses = new[] { new ReplayPose(0f, 0f, 0f, 0f), new ReplayPose(1f, 500f, 0f, 0f) };
        Assert.AreEqual(0f, ReplayMotion.Sample(poses, 0.4f).x, 1e-4f);
        Assert.AreEqual(500f, ReplayMotion.Sample(poses, 0.6f).x, 1e-4f);
    }

    [Test]
    public void Sample_HiddenUntilTheNextVisiblePose()
    {
        var poses = new[]
        {
            new ReplayPose(0f, 0f, 0f, 0f, false),
            new ReplayPose(1f, 1f, 0f, 0f, true),
        };
        Assert.IsFalse(ReplayMotion.Sample(poses, 0.5f).visible);
        Assert.IsTrue(ReplayMotion.Sample(poses, 1f).visible);
    }

    [Test]
    public void Sample_HoldsAtTheEnds()
    {
        var poses = new[] { new ReplayPose(1f, 3f, 0f, 0f), new ReplayPose(2f, 6f, 0f, 0f) };
        Assert.AreEqual(3f, ReplayMotion.Sample(poses, 0f).x, 1e-4f);
        Assert.AreEqual(6f, ReplayMotion.Sample(poses, 9f).x, 1e-4f);
        Assert.IsFalse(ReplayMotion.Sample(new ReplayPose[0], 1f).visible);
    }

    // ---- Which stretch is the wreck ----

    static readonly ReplayWindow.Settings S = ReplayWindow.Settings.Default;

    [Test]
    public void Window_StartsAtTheFirstHitOfTheWreck_AndFollowsWhoStartedIt()
    {
        // Car 7 into car 3 at 100 s, car 3 into the wall, car 9 piles in; the flag flies at 103 s.
        var hits = new List<ReplayHit>
        {
            new ReplayHit(100f, 7, 12f),
            new ReplayHit(100.4f, 3, 15f),
            new ReplayHit(102f, 9, 10f),
        };
        Assert.IsTrue(ReplayWindow.Choose(103f, hits, 70f, 108f, S, out float start, out float end, out int focus));
        Assert.AreEqual(100f - S.leadInSeconds, start, 1e-4f);
        Assert.AreEqual(103f + S.aftermathSeconds, end, 1e-4f);
        Assert.AreEqual(7, focus);
    }

    [Test]
    public void Window_AnEarlierUnrelatedNudge_IsNotPartOfTheWreck()
    {
        var hits = new List<ReplayHit>
        {
            new ReplayHit(91f, 2, 9f),    // a bump down the back, nine seconds before
            new ReplayHit(100f, 7, 12f),
        };
        ReplayWindow.Choose(101f, hits, 70f, 108f, S, out float start, out _, out int focus);
        Assert.AreEqual(100f - S.leadInSeconds, start, 1e-4f);
        Assert.AreEqual(7, focus);
    }

    [Test]
    public void Window_IgnoresHitsAfterTheFlagAndTooLongBefore()
    {
        var hits = new List<ReplayHit>
        {
            new ReplayHit(50f, 2, 20f),   // last caution's crash
            new ReplayHit(104f, 5, 9f),   // a car nudging the wreck after the flag
        };
        ReplayWindow.Choose(103f, hits, 40f, 108f, S, out float start, out _, out int focus);
        Assert.AreEqual(-1, focus);
        Assert.AreEqual(103f - S.noHitSeconds, start, 1e-4f);
    }

    [Test]
    public void Window_NoHits_ShowsTheSecondsBeforeTheFlag()
    {
        Assert.IsTrue(ReplayWindow.Choose(103f, new List<ReplayHit>(), 70f, 108f, S, out float start, out float end, out int focus));
        Assert.AreEqual(-1, focus);
        Assert.AreEqual(97f, start, 1e-4f);
        Assert.AreEqual(108f, end, 1e-4f);
    }

    [Test]
    public void Window_ClampedToTheTape()
    {
        var hits = new List<ReplayHit> { new ReplayHit(101f, 4, 12f) };
        Assert.IsTrue(ReplayWindow.Choose(102f, hits, 100f, 105f, S, out float start, out float end, out _));
        Assert.AreEqual(100f, start, 1e-4f);
        Assert.AreEqual(105f, end, 1e-4f);
    }

    [Test]
    public void Window_ALongChain_KeepsTheEnd()
    {
        // A wreck that keeps going for 30 s of hits three seconds apart: the clip is the last maxSeconds of it.
        var hits = new List<ReplayHit>();
        for (float t = 70f; t <= 100f; t += 3f) hits.Add(new ReplayHit(t, 1, 10f));
        ReplayWindow.Choose(100f, hits, 0f, 200f, S, out float start, out float end, out _);
        Assert.AreEqual(S.maxSeconds, end - start, 1e-4f);
    }

    [Test]
    public void Window_NoTape_NoClip()
    {
        Assert.IsFalse(ReplayWindow.Choose(103f, null, 103f, 103.5f, S, out _, out _, out _));
    }

    // ---- The loop ----

    [Test]
    public void Loop_FullSpeed_Hold_SlowMotion_Hold_Round()
    {
        const float clip = 10f, slow = 0.5f, hold = 1f;
        Assert.AreEqual(4f, ReplayLoop.Playhead(4f, clip, slow, hold, out bool s1), 1e-4f);
        Assert.IsFalse(s1);
        Assert.AreEqual(10f, ReplayLoop.Playhead(10.5f, clip, slow, hold, out _), 1e-4f);   // held on the last frame
        Assert.AreEqual(2f, ReplayLoop.Playhead(15f, clip, slow, hold, out bool s2), 1e-4f); // 4 s into the slow pass
        Assert.IsTrue(s2);
        // One cycle is 11 + 21 = 32 s: back to full speed from the top.
        Assert.AreEqual(1f, ReplayLoop.Playhead(33f, clip, slow, hold, out bool s3), 1e-4f);
        Assert.IsFalse(s3);
    }

    [Test]
    public void Loop_Restarted_OnlyAtTheTopOfAPass()
    {
        const float clip = 10f, slow = 0.5f, hold = 1f;
        Assert.IsFalse(ReplayLoop.Restarted(3f, 3.1f, clip, slow, hold));
        Assert.IsTrue(ReplayLoop.Restarted(10.9f, 11.1f, clip, slow, hold));   // into the slow pass
        Assert.IsTrue(ReplayLoop.Restarted(31.9f, 32.1f, clip, slow, hold));   // round to full speed
    }

    // ---- Who each pass follows ----

    [Test]
    public void Pass_CountsEveryStartOfTheWreck_FastAndSlow()
    {
        float clip = 10f, slow = 0.5f, hold = 1f;   // fast pass 0-11 s, slow pass 11-32 s, then round again
        Assert.AreEqual(0, ReplayLoop.Pass(0f, clip, slow, hold));
        Assert.AreEqual(0, ReplayLoop.Pass(10.9f, clip, slow, hold));
        Assert.AreEqual(1, ReplayLoop.Pass(11.1f, clip, slow, hold));
        Assert.AreEqual(1, ReplayLoop.Pass(31.9f, clip, slow, hold));
        Assert.AreEqual(2, ReplayLoop.Pass(32.1f, clip, slow, hold));
        Assert.AreEqual(3, ReplayLoop.Pass(43.5f, clip, slow, hold));
    }

    // ---- A team-mate's retirement ----

    [Test]
    public void OnAir_TheCautionsWreckComesBeforeATeamMatesRetirement()
    {
        Assert.AreEqual(ReplayOnAir.Kind.Caution, ReplayOnAir.Pick(true, true, true));
        Assert.AreEqual(ReplayOnAir.Kind.Retirement, ReplayOnAir.Pick(false, false, true), "no caution: a road course");
        Assert.AreEqual(ReplayOnAir.Kind.Retirement, ReplayOnAir.Pick(true, false, true), "caution's own clip not cut yet");
        Assert.AreEqual(ReplayOnAir.Kind.None, ReplayOnAir.Pick(false, true, false), "green: the wreck is old news");
        Assert.AreEqual(ReplayOnAir.Kind.None, ReplayOnAir.Pick(true, false, false));
    }

    [Test]
    public void OnAir_ARetirementOutOfTimeFinishesItsPass()
    {
        Assert.IsTrue(ReplayOnAir.KeepPlaying(true, 3, 2));
        Assert.IsTrue(ReplayOnAir.KeepPlaying(false, 2, 2));
        Assert.IsFalse(ReplayOnAir.KeepPlaying(false, 3, 2));
    }

    [Test]
    public void Retirement_IsCutRoundTheTeamMatesOwnHits_WhicheverSideTheyWereOn()
    {
        // Car 7 is run into by car 2 at 50 s and breaks down at 51; cars 4 and 5 touch elsewhere at 49.
        var hits = new List<ReplayHit> { new ReplayHit(49f, 4, 12f), new ReplayHit(50f, 2, 20f) };
        var taken = new List<ReplayHit> { new ReplayHit(49f, 5, 12f), new ReplayHit(50f, 7, 20f) };
        var mine = ReplayOnAir.Involving(hits, taken, new HashSet<int> { 7 });
        Assert.AreEqual(1, mine.Count);
        Assert.IsTrue(ReplayWindow.Choose(51f, mine, 30f, 56f, ReplayWindow.Settings.Default, out float start, out float end, out int focus));
        Assert.AreEqual(7, focus);
        Assert.AreEqual(47f, start, 1e-3f);
        Assert.AreEqual(56f, end, 1e-3f);
    }

    [Test]
    public void Cast_StartsWithWhoStartedIt_ThenTheWorstHitThree()
    {
        var involved = new List<ReplayCast.Involved>
        {
            new ReplayCast.Involved(0, 0.05f, 9f),    // who started it: first whatever its numbers
            new ReplayCast.Involved(1, 0.10f, 10f),   // 0.35
            new ReplayCast.Involved(2, 0.60f, 20f),   // 1.10 - worst
            new ReplayCast.Involved(3, 0.00f, 0f),    // not in it
            new ReplayCast.Involved(4, 0.30f, 12f),   // 0.60
            new ReplayCast.Involved(5, 0.00f, 30f),   // 0.75 - a hard hit with no damage still counts
            new ReplayCast.Involved(6, 0.02f, 8f),    // 0.22 - fifth worst: left out
        };
        CollectionAssert.AreEqual(new[] { 0, 2, 5, 4 }, ReplayCast.Order(0, involved));
    }

    [Test]
    public void Cast_FewerCarsInIt_FewerPasses_AndNoLeadStillRanks()
    {
        var involved = new List<ReplayCast.Involved>
        {
            new ReplayCast.Involved(7, 0.2f, 0f),
            new ReplayCast.Involved(3, 0.0f, 0f),
        };
        CollectionAssert.AreEqual(new[] { 3, 7 }, ReplayCast.Order(3, involved));
        CollectionAssert.AreEqual(new[] { 7 }, ReplayCast.Order(-1, involved));
        CollectionAssert.AreEqual(new[] { 3 }, ReplayCast.Order(3, null));
    }
}
