using System.Collections.Generic;
using System.Linq;
using Draftmaster.Sim;
using NUnit.Framework;
using UnityEngine;

// AI retirement (AIRetirement): when a car is too damaged to keep going, when a stopped car is retired, and the
// checks that decide where off the circuit it is parked.
public class AIRetirementRuleTests
{
    [Test]
    public void ABrokenCarPushedRoundByTheCautionQueueCountsAsStopped()
    {
        Assert.IsTrue(AIRetirementRule.CountsAsStopped(2f, 4f, false, 0f, 20f), "stopped");
        Assert.IsFalse(AIRetirementRule.CountsAsStopped(40f, 4f, true, 5f, 20f), "still rolling to a stop");
        Assert.IsTrue(AIRetirementRule.CountsAsStopped(40f, 4f, true, 20f, 20f), "pushed round behind the safety car");
        Assert.IsFalse(AIRetirementRule.CountsAsStopped(180f, 4f, false, 100f, 20f), "racing");
    }

    [Test]
    public void ACarBreaksDownOnlyPastTheDamageThreshold()
    {
        Assert.IsFalse(AIRetirementRule.BrokenDown(0.59f, 0.6f));
        Assert.IsTrue(AIRetirementRule.BrokenDown(0.6f, 0.6f));
        Assert.IsTrue(AIRetirementRule.BrokenDown(1f, 0.6f));
    }

    [Test]
    public void ACarWithAWheelOffBreaksDownWhateverItsDamage()
    {
        Assert.IsTrue(AIRetirementRule.BrokenDown(0.1f, 0.6f, 1, true), "a wheel off is the end of it");
        Assert.IsFalse(AIRetirementRule.BrokenDown(0.1f, 0.6f, 0, true));
        Assert.IsFalse(AIRetirementRule.BrokenDown(0.1f, 0.6f, 2, false), "switched off, wheels do not count");
        Assert.IsTrue(AIRetirementRule.BrokenDown(0.7f, 0.6f, 0, true), "the damage threshold still stands");
    }

    [Test]
    public void ACarInsideTheFrameIsInShot()
    {
        // 16:9 frame, 30 m half-height: corners ~60 m from centre.
        Assert.IsFalse(AIRetirementRule.OutOfShot(new Vector2(10f, 5f), 3f, Vector2.zero, 30f, 16f / 9f, 10f));
        Assert.IsFalse(AIRetirementRule.OutOfShot(new Vector2(50f, 0f), 3f, Vector2.zero, 30f, 16f / 9f, 10f));
    }

    [Test]
    public void ACarPastTheFramesCornersAndMarginIsOutOfShot()
    {
        float reach = Mathf.Sqrt(30f * 30f + (30f * 16f / 9f) * (30f * 16f / 9f)) + 3f + 10f;
        var centre = new Vector2(100f, -40f);
        Assert.IsFalse(AIRetirementRule.OutOfShot(centre + Vector2.up * (reach - 0.5f), 3f, centre, 30f, 16f / 9f, 10f));
        Assert.IsTrue(AIRetirementRule.OutOfShot(centre + Vector2.up * (reach + 0.5f), 3f, centre, 30f, 16f / 9f, 10f));
        // Whichever way the view is rolled: the corner circle covers every direction alike.
        Assert.IsTrue(AIRetirementRule.OutOfShot(centre + new Vector2(-1f, 1f).normalized * (reach + 0.5f), 3f,
                                                 centre, 30f, 16f / 9f, 10f));
    }

    [Test]
    public void ARetiringCarMovesOnlyOnceNeitherItNorItsSpotIsInShot()
    {
        Assert.IsTrue(AIRetirementRule.MoveOutOfSight(false, false, 0f, 90f));
        Assert.IsFalse(AIRetirementRule.MoveOutOfSight(true, false, 10f, 90f));
        Assert.IsFalse(AIRetirementRule.MoveOutOfSight(false, true, 10f, 90f));
        Assert.IsFalse(AIRetirementRule.MoveOutOfSight(true, true, 89f, 90f));
    }

    [Test]
    public void AViewThatNeverLooksAwayOnlyHoldsTheCarSoLong()
    {
        Assert.IsTrue(AIRetirementRule.MoveOutOfSight(true, true, 90f, 90f));
        Assert.IsFalse(AIRetirementRule.MoveOutOfSight(true, true, 10000f, 0f));   // 0 = wait for ever
    }

    [Test]
    public void AZeroThresholdMeansCarsNeverBreakDown()
    {
        Assert.IsFalse(AIRetirementRule.BrokenDown(1f, 0f));
    }

    [Test]
    public void ABrokenCarRetiresSoonerThanAStuckOne()
    {
        Assert.IsTrue(AIRetirementRule.Retire(4f, brokenDown: true, brokenWait: 4f, stuckWait: 15f));
        Assert.IsFalse(AIRetirementRule.Retire(4f, brokenDown: false, brokenWait: 4f, stuckWait: 15f));
        Assert.IsTrue(AIRetirementRule.Retire(15f, brokenDown: false, brokenWait: 4f, stuckWait: 15f));
    }

    [Test]
    public void AMovingCarNeverRetires()
    {
        Assert.IsFalse(AIRetirementRule.Retire(-1f, true, 0f, 0f));
    }

    [Test]
    public void SpotsAreTriedBesideTheCarFirstThenAlternatelyAheadAndBehind()
    {
        CollectionAssert.AreEqual(new[] { 0f, 10f, -10f, 20f, -20f }, AIRetirementRule.AlongOffsets(10f, 20f).ToArray());
        CollectionAssert.AreEqual(new[] { 0f }, AIRetirementRule.AlongOffsets(0f, 20f).ToArray());
    }

    [Test]
    public void ASpotMustClearEveryPartOfTheRoad()
    {
        // A straight 15 m wide along x, and a second stretch of the same circuit 40 m away (a road course infield).
        var centres = new List<Vector2>();
        var halves = new List<float>();
        for (int x = 0; x <= 100; x += 2) { centres.Add(new Vector2(x, 0f)); halves.Add(7.5f); }
        for (int x = 0; x <= 100; x += 2) { centres.Add(new Vector2(x, 40f)); halves.Add(7.5f); }

        Assert.IsFalse(AIRetirementRule.ClearOfRoad(new Vector2(50f, 9f), centres, halves, 4f), "beside the first road");
        Assert.IsTrue(AIRetirementRule.ClearOfRoad(new Vector2(50f, 20f), centres, halves, 4f), "between the two");
        Assert.IsFalse(AIRetirementRule.ClearOfRoad(new Vector2(50f, 30f), centres, halves, 4f), "beside the second road");
    }

    [Test]
    public void RetiredCarsKeepTheirDistanceFromEachOther()
    {
        var taken = new List<Vector2> { new Vector2(0f, 0f) };
        Assert.IsFalse(AIRetirementRule.ClearOfOthers(new Vector2(5f, 0f), taken, 8f));
        Assert.IsTrue(AIRetirementRule.ClearOfOthers(new Vector2(9f, 0f), taken, 8f));
        Assert.IsTrue(AIRetirementRule.ClearOfOthers(new Vector2(5f, 0f), null, 8f));
    }

    [Test]
    public void NearestIndexFindsTheClosestSample()
    {
        var centres = new List<Vector2> { new Vector2(0f, 0f), new Vector2(10f, 0f), new Vector2(20f, 0f) };
        Assert.AreEqual(1, AIRetirementRule.NearestIndex(new Vector2(11f, 3f), centres));
        Assert.AreEqual(-1, AIRetirementRule.NearestIndex(Vector2.zero, new List<Vector2>()));
    }

    // Bell at Daytona, 2026-11-21: one head-on folded the front flat at damage 0.23 and the car drove on.
    [Test]
    public void ANoseCrushedPastTheRadiatorBreaksTheCarDownWhateverTheDamageFigure()
    {
        Assert.IsTrue(AIRetirementRule.BrokenDown(0.23f, 0.6f, 0, true, 0.27f, 0.25f));
        Assert.IsFalse(AIRetirementRule.BrokenDown(0.23f, 0.6f, 0, true, 0.05f, 0.25f), "bump-draft dents are not a breakdown");
        Assert.IsFalse(AIRetirementRule.BrokenDown(0.23f, 0.6f, 0, true, 0.9f, 0f), "0 leaves the nose out of it");
        Assert.IsTrue(AIRetirementRule.BrokenDown(0.7f, 0.6f, 0, true, 0f, 0.25f), "the damage figure still counts");
    }

    [Test]
    public void ACarOverlapsSceneryOnlyWhereTheTwoOutlinesMeet()
    {
        var car = new[] { new Vector2(-2.5f, -1f), new Vector2(2.5f, -1f), new Vector2(2.5f, 1f), new Vector2(-2.5f, 1f) };
        var rv = new[] { new Vector2(2f, 0f), new Vector2(12f, 0f), new Vector2(12f, 4f), new Vector2(2f, 4f) };
        Assert.IsTrue(AIRetirementRule.Overlap(car, rv), "its nose is under the RV");
        // Turned 45 degrees off the corner: their bounding boxes overlap, the shapes do not.
        var turned = new[] { new Vector2(2.4f, 2.4f), new Vector2(4.4f, 0.4f), new Vector2(6.4f, 2.4f), new Vector2(4.4f, 4.4f) };
        Assert.IsFalse(AIRetirementRule.Overlap(car, turned));
        var inside = new[] { new Vector2(-0.2f, -0.2f), new Vector2(0.2f, -0.2f), new Vector2(0f, 0.2f) };
        Assert.IsTrue(AIRetirementRule.Overlap(car, inside), "a spectator wholly under it");
    }

    [Test]
    public void TheInfieldIsInsideTheLap()
    {
        var lap = new[] { new Vector2(0f, 0f), new Vector2(100f, 0f), new Vector2(100f, 50f), new Vector2(0f, 50f) };
        Assert.IsTrue(AIRetirementRule.InsidePolygon(new Vector2(50f, 25f), lap));
        Assert.IsFalse(AIRetirementRule.InsidePolygon(new Vector2(50f, 60f), lap));
        Assert.IsFalse(AIRetirementRule.InsidePolygon(new Vector2(50f, 25f), null));
    }

    [Test]
    public void ACarTheCautionQueueDrivesIsStillCheckedForDamage()
    {
        // Daytona, 2026-11-21: the queue switches the car's model off, and "model off" read as "not in play", so cars
        // wrecked past the breakdown line rode round under the caution and broke down at the green.
        Assert.IsTrue(AIRetirementRule.Watched(true, true, false, true), "kinematic in the caution queue");
        Assert.IsTrue(AIRetirementRule.Watched(true, true, true, false), "on its own model");
        Assert.IsFalse(AIRetirementRule.Watched(true, true, false, false), "model off and not queued: parked, retired");
        Assert.IsFalse(AIRetirementRule.Watched(false, true, true, false), "race not running");
        Assert.IsFalse(AIRetirementRule.Watched(true, false, false, true), "not in the scene");
    }

    [Test]
    public void ABrokenCarStillWaitingAtTheGreenIsMovedThen()
    {
        Assert.IsTrue(AIRetirementRule.MoveForRestart(true, true, false), "the green came with it still on the road");
        Assert.IsFalse(AIRetirementRule.MoveForRestart(true, true, true), "still under the caution: wait for the camera");
        Assert.IsFalse(AIRetirementRule.MoveForRestart(true, false, false), "not one retired under a caution");
        Assert.IsFalse(AIRetirementRule.MoveForRestart(false, true, false), "not broken");
    }

    [Test]
    public void APracticeCarStoppedOutOnARunIsTowedAfterTheSameWaits()
    {
        // A car wrecked in practice used to sit where it stopped, flying a yellow for the rest of the session.
        Assert.IsTrue(AIRetirementRule.TowInPractice(true, 4f, wrecked: true, wreckedWait: 4f, stuckWait: 15f));
        Assert.IsFalse(AIRetirementRule.TowInPractice(true, 4f, wrecked: false, wreckedWait: 4f, stuckWait: 15f),
                       "might still get itself going");
        Assert.IsTrue(AIRetirementRule.TowInPractice(true, 15f, wrecked: false, wreckedWait: 4f, stuckWait: 15f));
        Assert.IsFalse(AIRetirementRule.TowInPractice(true, -1f, wrecked: true, wreckedWait: 4f, stuckWait: 15f), "moving");
    }

    [Test]
    public void APracticeCarParkedInItsBoxIsNeverTowed()
    {
        Assert.IsFalse(AIRetirementRule.TowInPractice(false, 999f, wrecked: true, wreckedWait: 4f, stuckWait: 15f));
    }

    [Test]
    public void LightDentsAllRound_RaceOn_HoweverHighTheHitTotal()
    {
        // Daytona 2026-11-22: cars read damage 0.86-1.00 from a pile of light knocks, with 1-7% of the bodywork
        // folded, wheels on, nose and tail intact - and were parked. The fold, not the total, decides now.
        const float Limp = 0.08f, BreakDent = 0.15f;
        Assert.IsFalse(AIRetirementRule.BrokenDown(1f, 0f, 0, true, 0.1f, 0.25f, 0.04f, BreakDent), "light dents, total 1.0");
        Assert.IsFalse(AIRetirementRule.Limping(0.04f, Limp, BreakDent));
        Assert.IsTrue(AIRetirementRule.Limping(0.1f, Limp, BreakDent), "properly bent: limps in for repairs");
        Assert.IsFalse(AIRetirementRule.BrokenDown(0.5f, 0f, 0, true, 0.1f, 0.25f, 0.1f, BreakDent));
        Assert.IsTrue(AIRetirementRule.BrokenDown(0.5f, 0f, 0, true, 0.1f, 0.25f, 0.16f, BreakDent), "folded: finished");
        Assert.IsFalse(AIRetirementRule.Limping(0.2f, Limp, BreakDent), "past the line it is broken, not limping");
        Assert.IsTrue(AIRetirementRule.BrokenDown(0.3f, 0f, 1, true, 0f, 0.25f, 0.02f, BreakDent), "a wheel off still ends it");
        Assert.IsTrue(AIRetirementRule.BrokenDown(0.3f, 0f, 0, true, 0.49f, 0.25f, 0.02f, BreakDent), "so does the nose");
        Assert.IsFalse(AIRetirementRule.Limping(0.2f, 0f, BreakDent), "0 = no limping");
    }

    [Test]
    public void ACarStillBentWhenTheGreenIsSignalledIsFinishedNotRestarted()
    {
        // Daytona 2026-11-27: three cars limping in a race too short to pit restarted at 45 mph in the pack.
        Assert.IsFalse(AIRetirementRule.TooBentToRestart(true, false), "pit road may still open: it can be repaired");
        Assert.IsTrue(AIRetirementRule.TooBentToRestart(true, true), "pit road shut for the restart: finished");
        Assert.IsFalse(AIRetirementRule.TooBentToRestart(false, true), "a straight car restarts");
        Assert.IsFalse(AIRetirementRule.TooBentToRestart(true, true, canStillPit: true), "the pit entry is still ahead of it: it pits");
    }

    [Test]
    public void TheStretchFromPitEntryToPitExitIsAlongsidePitRoad()
    {
        // Daytona: entry 1970, exit 2727 of a 4023 m lap - the start/finish line (~2350) is 78 m from pit road.
        Assert.IsTrue(AIRetirementRule.AlongsidePitRoad(2350f, 1970f, 2727f, 4023f));
        Assert.IsFalse(AIRetirementRule.AlongsidePitRoad(1000f, 1970f, 2727f, 4023f), "the back straight");
        // Texas: entry 2055, exit 507 - across the seam.
        Assert.IsTrue(AIRetirementRule.AlongsidePitRoad(10f, 2055f, 507f, 2367f), "just past the line");
        Assert.IsTrue(AIRetirementRule.AlongsidePitRoad(2300f, 2055f, 507f, 2367f), "the tri-oval");
        Assert.IsFalse(AIRetirementRule.AlongsidePitRoad(1200f, 2055f, 507f, 2367f), "the back straight");
        Assert.IsTrue(AIRetirementRule.AlongsidePitRoad(-20f, 2055f, 507f, 2367f), "a distance short of the seam wraps");
        Assert.IsFalse(AIRetirementRule.AlongsidePitRoad(100f, 500f, 500f, 2367f), "no pit road");
    }
}
