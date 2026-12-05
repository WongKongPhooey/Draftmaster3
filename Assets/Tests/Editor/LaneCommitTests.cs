using NUnit.Framework;
using Draftmaster.Sim;

// A lane change a driver has decided on and is waiting for room to make (Josh, 2026-12-05): a gap there at once is
// taken even when close, the wait makes the driver keener on a tighter one, faster for an aggressive driver, and a
// car level in the other lane is dropped in behind rather than ridden alongside for ever.
public class LaneCommitTests
{
    [Test]
    public void AFreshPickIsAlreadyHalfwayKeen_MoreSoForAnAggressiveDriver()
    {
        float patient = LaneCommit.Eagerness(0f, 0f), hothead = LaneCommit.Eagerness(0f, 1f);
        Assert.Greater(patient, 0f, "a gap that is there now is taken even when it is close");
        Assert.Greater(hothead, patient);
        Assert.Less(hothead, 1f, "not the tightest gap from the off");
    }

    [Test]
    public void TheWaitMakesEveryDriverKeener_AndTheAggressiveOneGetsThereFirst()
    {
        for (float a = 0f; a <= 1f; a += 0.25f)
        {
            float prev = -1f;
            for (float t = 0f; t <= 8f; t += 0.5f)
            {
                float e = LaneCommit.Eagerness(t, a);
                Assert.GreaterOrEqual(e, prev, $"aggression {a}: keenness never drops while waiting (t {t})");
                prev = e;
            }
            Assert.AreEqual(1f, LaneCommit.Eagerness(LaneCommit.PatientRampSeconds, a), 1e-4f, "everyone gets to the tightest gap in the end");
        }
        Assert.AreEqual(1f, LaneCommit.Eagerness(LaneCommit.AggressiveRampSeconds, 1f), 1e-4f);
        Assert.Less(LaneCommit.Eagerness(LaneCommit.AggressiveRampSeconds, 0f), 1f);
        Assert.Less(LaneCommit.HuntAfterSeconds(1f), LaneCommit.HuntAfterSeconds(0f), "the aggressive driver lifts for the gap sooner");
    }

    [Test]
    public void KeennessTightensTheRoomFromComfortableToTightest()
    {
        Assert.AreEqual(6f, LaneCommit.Tighten(6f, 5.1f, 0f), 1e-4f);
        Assert.AreEqual(5.1f, LaneCommit.Tighten(6f, 5.1f, 1f), 1e-4f);
        Assert.AreEqual(5.1f, LaneCommit.Tighten(6f, 5.1f, 3f), 1e-4f, "clamped");
    }

    [Test]
    public void ACarLevelInTheOtherLaneIsDroppedInBehind()
    {
        // Level, same speed: no gap ever comes, so lift under its speed.
        Assert.AreEqual(78f, LaneCommit.GapHuntCap(0f, 80f, 80f, 2f), 1e-4f);
        // Slightly behind us at the same speed: still lift, so it comes by and we tuck in behind.
        Assert.AreEqual(78f, LaneCommit.GapHuntCap(-3f, 80f, 80f, 2f), 1e-4f);
        // Ahead and pulling away quickly enough: the gap is coming anyway.
        Assert.IsTrue(float.IsPositiveInfinity(LaneCommit.GapHuntCap(3f, 83f, 80f, 2f)));
        // Behind and dropping back quickly enough: likewise.
        Assert.IsTrue(float.IsPositiveInfinity(LaneCommit.GapHuntCap(-3f, 77f, 80f, 2f)));
    }
}
