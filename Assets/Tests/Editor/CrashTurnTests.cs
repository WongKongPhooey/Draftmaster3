using Draftmaster.Sim;
using NUnit.Framework;
using UnityEngine;

// What a hard hit from behind does to the noses of the two cars (Draftmaster.Sim.CrashTurn).
public class CrashTurnTests
{
    [Test]
    public void AnOrdinaryBumpTurnsNobody()
    {
        Assert.AreEqual(0f, CrashTurn.YawDeg(3f, false, 0.5f, 0.9f, 1f));
        Assert.AreEqual(0f, CrashTurn.YawDeg(5f, false, 0.5f, 0.9f, 1f), "an overdone bump draft has its own rule (BumpDraft.HookShare)");
        Assert.AreEqual(0f, CrashTurn.YawDeg(3f, true, 0.5f, 0.9f, 1f), "leaning on a wrecked car");
    }

    [Test]
    public void IntoAWreckItTakesLess()
    {
        Assert.AreEqual(0f, CrashTurn.YawDeg(5f, false, 0.5f, 0.5f, 0.5f));
        Assert.Greater(Mathf.Abs(CrashTurn.YawDeg(5f, true, 0.5f, 0.5f, 0.5f)), 60f);
    }

    [Test]
    public void TheHarderTheHitTheFurtherRound()
    {
        float last = 0f;
        for (float v = 6.5f; v <= 14f; v += 1.5f)
        {
            float yaw = Mathf.Abs(CrashTurn.YawDeg(v, false, 0.5f, 0.5f, 0.5f));
            Assert.Greater(yaw, last, v + " m/s");
            last = yaw;
        }
        Assert.Greater(last, BumpDraft.HookYawDeg, "a big one goes right round, even with the weakest roll");
    }

    [Test]
    public void TheCornerThatLandsPicksTheSide()
    {
        Assert.Less(CrashTurn.YawDeg(12f, false, 0.6f, 0.9f, 0.5f), 0f, "hit on the left of the bumper: nose to the right");
        Assert.Greater(CrashTurn.YawDeg(12f, false, -0.6f, 0.1f, 0.5f), 0f);
        // Dead square, either way.
        Assert.Less(CrashTurn.YawDeg(12f, false, 0.1f, 0.1f, 0.5f), 0f);
        Assert.Greater(CrashTurn.YawDeg(12f, false, 0.1f, 0.9f, 0.5f), 0f);
    }

    [Test]
    public void ASlowerCarTakesMoreTurning()
    {
        Assert.AreEqual(1f, CrashTurn.SpeedScale(90f), 1e-4f);
        Assert.Greater(CrashTurn.SpeedScale(60f), CrashTurn.SpeedScale(75f));
        Assert.AreEqual(CrashTurn.MostAtLowSpeed, CrashTurn.SpeedScale(10f), 1e-4f);
    }

    [Test]
    public void OnlyNoseToTail()
    {
        Vector2 east = Vector2.right;
        Assert.IsTrue(CrashTurn.EndOn(east, east, new Vector2(5f, 0.5f)));
        Assert.IsTrue(CrashTurn.EndOn(east, east, new Vector2(-5f, 0.5f)), "whichever of the two is in front");
        Assert.IsFalse(CrashTurn.EndOn(east, east, new Vector2(0.5f, 2.5f)), "door to door");
        Assert.IsFalse(CrashTurn.EndOn(east, Vector2.up, new Vector2(4f, 0f)), "into the side of a spun car");
        Assert.IsFalse(CrashTurn.EndOn(east, -east, new Vector2(5f, 0f)), "one of them facing backwards");
    }
}
