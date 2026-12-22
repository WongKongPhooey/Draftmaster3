using Draftmaster.Sim;
using NUnit.Framework;
using UnityEngine;

// The rules an AI car gets going again by after a crash (RecoveryTurn).
public class RecoveryTurnTests
{
    [Test]
    public void TheLockPutsTheCarOnItsTurningCircleAndLessOfItAtSpeed()
    {
        float slow = RecoveryTurn.LockDeg(3f, 2.8f, 7f, 4.5f, 28f);
        Assert.AreEqual(7f, 2.8f / Mathf.Tan(slow * Mathf.Deg2Rad), 0.01f);
        float fast = RecoveryTurn.LockDeg(20f, 2.8f, 7f, 4.5f, 28f);
        Assert.AreEqual(4.5f, 20f * 20f * Mathf.Tan(fast * Mathf.Deg2Rad) / 2.8f, 0.01f);
        Assert.AreEqual(10f, RecoveryTurn.LockDeg(3f, 2.8f, 7f, 4.5f, 10f), 1e-4f, "never more lock than the car has");
    }

    [Test]
    public void ASlidingCarIsBrakedUntilItStopsOrRollsTheWayItPoints()
    {
        Assert.IsTrue(RecoveryTurn.Gathering(false, 90f, 10f), "sideways");
        Assert.IsTrue(RecoveryTurn.Gathering(false, 180f, 3f), "rolling backwards");
        Assert.IsTrue(RecoveryTurn.Gathering(true, 40f, 10f), "not straight yet");
        Assert.IsFalse(RecoveryTurn.Gathering(true, 20f, 10f), "rolling the way it points");
        Assert.IsFalse(RecoveryTurn.Gathering(true, 180f, 0.5f), "stopped");
    }

    [Test]
    public void TheWayRoundIsNotSwappedWhileFacingBackwards()
    {
        Assert.AreEqual(1f, RecoveryTurn.Side(0f, 175f));
        Assert.AreEqual(1f, RecoveryTurn.Side(1f, -175f));
        Assert.AreEqual(-1f, RecoveryTurn.Side(1f, -60f));
    }

    [Test]
    public void AWallDoesNotTurnACarAtRest()
    {
        Assert.AreEqual(0f, RecoveryTurn.WallSwingRate(0f, 6f));
        Assert.AreEqual(2f, RecoveryTurn.WallSwingRate(5f, 6f), 1e-4f);
        Assert.AreEqual(6f, RecoveryTurn.WallSwingRate(60f, 6f), 1e-4f);
    }

    [Test]
    public void OnlySeveralSecondsOfGoingNowhereIsStuck()
    {
        var s = new RecoveryTurn.Stuck();
        for (int i = 0; i < 35; i++) s.Step(Vector2.zero, true, 0.1f, 4f);
        Assert.IsFalse(s.Is, "three and a half seconds");
        for (int i = 0; i < 10; i++) s.Step(Vector2.zero, true, 0.1f, 4f);
        Assert.IsTrue(s.Is, "four and a half");
        s.Step(new Vector2(2f, 0f), true, 0.1f, 4f);
        Assert.IsTrue(s.Is, "not off the spot yet");
        s.Step(new Vector2(3.5f, 0f), true, 0.1f, 4f);
        Assert.IsFalse(s.Is, "free");
    }

    [Test]
    public void ACarWaitingOrDrivingIsNotStuck()
    {
        var waiting = new RecoveryTurn.Stuck();
        var driving = new RecoveryTurn.Stuck();
        for (int i = 0; i < 100; i++)
        {
            waiting.Step(Vector2.zero, false, 0.1f, 4f);
            driving.Step(new Vector2(i * 0.5f, 0f), true, 0.1f, 4f);
        }
        Assert.IsFalse(waiting.Is);
        Assert.IsFalse(driving.Is);
    }
}
