using Draftmaster.Sim;
using NUnit.Framework;
using UnityEngine;

// The racecraft rules AIRacingBehaviour reads every FixedUpdate: how a driver's aggression and following
// margin change across a race, how likely they are to make a mistake under pressure on worn tyres, and
// when a lapped car gets out of the leaders' way.
//
// Racing itself can only really be judged in Play Mode, which is not always available (the editor pauses
// when it is unfocused). RaceCraft is deliberately free of MonoBehaviour state so the decisions underneath
// the racing can be pinned down here instead.
public class RaceCraftTests
{
    const float Tol = 1e-4f;

    // ---------------------------------------------------------------- race phase

    [Test]
    public void AnUnknownRaceDistanceRunsTheNeutralMidRaceEnvelope()
    {
        // Practice, qualifying and multiplayer have no race distance. They must not read as an eternal
        // opening lap — that would leave the whole field permanently half a second too cautious.
        Assert.AreEqual(RaceCraft.NeutralProgress,
                        RaceCraft.NormaliseProgress(RaceCraft.UnknownProgress), Tol);
        Assert.AreEqual(1f, RaceCraft.PhaseFollowMargin(RaceCraft.NormaliseProgress(-1f)), Tol);
    }

    [Test]
    public void ProgressIsClampedIntoTheLap()
    {
        Assert.AreEqual(0f, RaceCraft.NormaliseProgress(0f), Tol);
        Assert.AreEqual(1f, RaceCraft.NormaliseProgress(4f), Tol);
    }

    [Test]
    public void DriversSettleInAtTheStartAndThrowEverythingAtItAtTheEnd()
    {
        const float baseAggression = 0.5f;

        float green = RaceCraft.PhaseAggression(baseAggression, 0f);
        float middle = RaceCraft.PhaseAggression(baseAggression, 0.5f);
        float flag = RaceCraft.PhaseAggression(baseAggression, 1f);

        Assert.Less(green, middle, "the opening laps should be more cautious than the middle stint");
        Assert.Greater(flag, middle, "the closing laps should be more aggressive than the middle stint");
        Assert.AreEqual(baseAggression, middle, Tol, "the middle of the race is the driver's own number");
    }

    [Test]
    public void TheFollowingMarginMirrorsTheAggressionEnvelope()
    {
        // Cautious early has to mean a longer safety margin, not just fewer passes — otherwise the field
        // still runs nose-to-tail on lap one and still piles into the first slow car.
        Assert.Greater(RaceCraft.PhaseFollowMargin(0f), 1f, "wider gaps at the green");
        Assert.AreEqual(1f, RaceCraft.PhaseFollowMargin(0.5f), Tol);
        Assert.Less(RaceCraft.PhaseFollowMargin(1f), 1f, "tighter gaps at the flag");
    }

    [Test]
    public void ThePhaseRampIsContinuousAndFlatThroughTheMiddleStint()
    {
        // A step change in how hard the field races would be visible as the whole pack suddenly closing up.
        float prev = RaceCraft.PhaseAggression(0.5f, 0f);
        for (int i = 1; i <= 100; i++)
        {
            float here = RaceCraft.PhaseAggression(0.5f, i / 100f);
            Assert.Less(Mathf.Abs(here - prev), 0.05f, $"aggression jumped at progress {i / 100f:0.00}");
            prev = here;
        }

        // Everything between the settling-in phase and the charge is the driver's own number.
        Assert.AreEqual(RaceCraft.PhaseAggression(0.5f, RaceCraft.SettleFraction + 0.01f),
                        RaceCraft.PhaseAggression(0.5f, 1f - RaceCraft.ChargeFraction - 0.01f), Tol);
    }

    [Test]
    public void PhaseAggressionStaysAValidZeroToOne()
    {
        // ClosingAggressionScale is >1, so a driver already near the top of the scale must not be pushed
        // past it — everything downstream lerps with this value.
        foreach (float a in new[] { 0f, 0.25f, 0.9f, 1f })
            for (int i = 0; i <= 20; i++)
            {
                float v = RaceCraft.PhaseAggression(a, i / 20f);
                Assert.GreaterOrEqual(v, 0f);
                Assert.LessOrEqual(v, 1f);
            }
    }

    // ---------------------------------------------------------------- pressure and mistakes

    [Test]
    public void PressureRisesAsTheCarBehindCloses()
    {
        Assert.AreEqual(0f, RaceCraft.Pressure01(18f, 18f), Tol, "at the edge of range, nothing");
        Assert.AreEqual(0.5f, RaceCraft.Pressure01(9f, 18f), Tol);
        Assert.AreEqual(1f, RaceCraft.Pressure01(0f, 18f), Tol, "on the bumper");
        Assert.AreEqual(1f, RaceCraft.Pressure01(-3f, 18f), Tol, "alongside counts as full pressure");
        Assert.AreEqual(0f, RaceCraft.Pressure01(40f, 18f), Tol, "out of range");
        Assert.AreEqual(0f, RaceCraft.Pressure01(1f, 0f), Tol, "no range configured, no pressure");
    }

    [Test]
    public void BeingLeanedOnAndWornOutBothMakeAMistakeLikelier()
    {
        const float rate = 0.06f, consistency = 0.8f;

        float clean = RaceCraft.MistakeChancePerSecond(rate, consistency, 0f, 0f);
        float pressured = RaceCraft.MistakeChancePerSecond(rate, consistency, 1f, 0f);
        float worn = RaceCraft.MistakeChancePerSecond(rate, consistency, 0f, 1f);
        float both = RaceCraft.MistakeChancePerSecond(rate, consistency, 1f, 1f);

        Assert.Greater(pressured, clean, "a rival in the mirrors should make an error likelier");
        Assert.Greater(worn, clean, "worn tyres should make an error likelier");
        Assert.Greater(both, pressured);
        Assert.Greater(both, worn);
    }

    [Test]
    public void ConsistencyBuysMostOfTheErrorRateAwayButNeverAllOfIt()
    {
        const float rate = 0.06f;
        Assert.Greater(RaceCraft.MistakeChancePerSecond(rate, 0f, 0f, 0f),
                       RaceCraft.MistakeChancePerSecond(rate, 1f, 0f, 0f));
        Assert.Greater(RaceCraft.MistakeChancePerSecond(rate, 1f, 0f, 0f), 0f,
                       "even a metronome has to crack eventually");
    }

    [Test]
    public void TheWorstCaseErrorRateIsStillAnOccasionalWobbleNotAConstantOne()
    {
        // The multipliers have to be dramatic without being twitchy. The default driver on the worst
        // tyres the model produces (TireState bottoms out near 0.88 grip) with a car on the bumper should
        // be a wobble every ten seconds or so at the very most — not one every second.
        float worst = RaceCraft.MistakeChancePerSecond(0.06f, 0.8f, 1f, 0.12f);
        Assert.Less(worst, 0.1f, $"{1f / worst:0}s between mistakes is too twitchy");
        Assert.Greater(worst, 0.02f, "being hounded on dead tyres should visibly cost something");
    }

    [Test]
    public void AZeroBaseRateSwitchesMistakesOffEntirely()
    {
        Assert.AreEqual(0f, RaceCraft.MistakeChancePerSecond(0f, 0f, 1f, 1f), Tol);
    }

    // ---------------------------------------------------------------- blue flags

    [Test]
    public void OnlyACarFurtherRoundTheRaceGetsLetPast()
    {
        const float range = 45f;
        Assert.IsTrue(RaceCraft.ShouldYield(myLap: 3, lapperLap: 4, gapBehindMetres: 20f, range));
        Assert.IsFalse(RaceCraft.ShouldYield(3, 3, 20f, range), "a car on our lap is racing us");
        Assert.IsFalse(RaceCraft.ShouldYield(4, 3, 20f, range), "we are the one doing the lapping");
        Assert.IsFalse(RaceCraft.ShouldYield(3, 4, 80f, range), "too far back to be waved past yet");
        Assert.IsFalse(RaceCraft.ShouldYield(3, 4, -5f, range), "already alongside or ahead");
        Assert.IsFalse(RaceCraft.ShouldYield(3, 4, 20f, 0f), "blue flags switched off");
    }

    [Test]
    public void YieldingFirmsUpAsTheLapperArrives()
    {
        const float range = 45f;
        Assert.AreEqual(0f, RaceCraft.YieldStrength01(range, range), Tol, "nothing at the edge of the range");
        Assert.AreEqual(1f, RaceCraft.YieldStrength01(0f, range), Tol, "full commitment on the bumper");
        Assert.Greater(RaceCraft.YieldStrength01(10f, range), RaceCraft.YieldStrength01(30f, range));
    }

    [Test]
    public void TheLappedCarStepsAwayFromTheLineTheLapperIsUsing()
    {
        Assert.AreEqual(1f, RaceCraft.YieldDirection(myLateral: 2f, lapperLateral: -1f), Tol,
                        "they are inside us, so we go further out");
        Assert.AreEqual(-1f, RaceCraft.YieldDirection(-2f, 1f), Tol);
    }

    [Test]
    public void TwoLappedCarsOnTheSameLineDoNotBothPickTheMiddle()
    {
        // A dead heat has to break by where each car already sits, or a pair of lapped cars converge on
        // each other trying to get out of the way — the opposite of the point.
        Assert.AreEqual(1f, RaceCraft.YieldDirection(1.5f, 1.5f), Tol);
        Assert.AreEqual(-1f, RaceCraft.YieldDirection(-1.5f, -1.5f), Tol);
    }

    [Test]
    public void YieldingLiftsEnoughToCompleteThePassButNeverParksTheCar()
    {
        const float lift = 0.94f;
        Assert.AreEqual(1f, RaceCraft.YieldSpeedFactor(0f, lift), Tol, "no lift at the edge of the range");
        Assert.AreEqual(lift, RaceCraft.YieldSpeedFactor(1f, lift), Tol);
        Assert.Greater(RaceCraft.YieldSpeedFactor(1f, lift), 0.5f, "a yield is a lift, not a stop");

        // An inspector typo must not be able to park a lapped car in front of the leaders.
        Assert.GreaterOrEqual(RaceCraft.YieldSpeedFactor(1f, 0f), 0.5f);
    }

    // ---------------------------------------------------------------- local yellows

    // Grooves 0, 1, 2 at -3.75, 0, +3.75. A lapped car moves a whole groove or not at all: between two is a car in the way
    // of both (Daytona soak race, 2026-12-21).
    [Test]
    public void ACarOffItsColumnAtTheRestartMovesBackOntoIt()
    {
        // Daytona's start columns: the inside groove at -3.6 and the middle at 0.
        Assert.AreEqual(-3.6f, RaceCraft.RestartColumn(-2.3f, -3.6f, 0f, 1.6f), 1e-4f, "made way, inside column");
        Assert.AreEqual(0f, RaceCraft.RestartColumn(1.5f, -3.6f, 0f, 1.6f), 1e-4f, "made way, outside column");
        Assert.AreEqual(0f, RaceCraft.RestartColumn(-1.1f, -3.6f, 0f, 1.6f), 1e-4f, "Wallace, between the two");
        Assert.AreEqual(3f, RaceCraft.RestartColumn(3f, -3.6f, 0f, 1.6f), 1e-4f, "too far across to cut in at the green");
        Assert.AreEqual(-3.6f, RaceCraft.RestartColumn(-3.6f, -3.6f, 0f, 1.6f), 1e-4f);
    }

    [Test]
    public void ACarSlowAwayAtTheGreenIsFollowedAtOnce()
    {
        Assert.AreEqual(0f, RaceCraft.LaunchFollowShare(0f, 50f, 50f, 8f), 1e-4f, "launching together: eased in");
        Assert.AreEqual(0.5f, RaceCraft.LaunchFollowShare(0.5f, 50f, 51f, 8f), 1e-4f);
        Assert.AreEqual(1f, RaceCraft.LaunchFollowShare(0f, 54f, 37f, 8f), 1e-4f, "Larson behind Allmendinger");
        Assert.That(RaceCraft.LaunchFollowShare(0f, 55f, 50f, 8f), Is.InRange(0.3f, 0.7f));
    }

    [Test]
    public void APackCarCalledInWorksItsWayDownToTheInsideGroove()
    {
        Assert.AreEqual(1, RaceCraft.PackPitLane(2, 0, _ => true), "one groove at a time");
        Assert.AreEqual(0, RaceCraft.PackPitLane(1, 0, _ => true));
        Assert.AreEqual(0, RaceCraft.PackPitLane(0, 0, _ => true), "and stays there");
        Assert.AreEqual(2, RaceCraft.PackPitLane(2, 0, _ => false), "never into a car");
        Assert.AreEqual(1, RaceCraft.PackPitLane(0, 2, _ => true), "infield on the right");
    }

    [Test]
    public void APackCarDoesNotCutInWithNoRoomBehind()
    {
        Assert.IsFalse(RaceCraft.PackGapClear(-6.3f, -1f, 1f, 7.5f, 6f, 2f), "a metre off the nose behind");
        Assert.IsTrue(RaceCraft.PackGapClear(-8f, -1f, 1f, 7.5f, 6f, 2f), "half a car length of daylight");
        Assert.IsFalse(RaceCraft.PackGapClear(-8f, 2f, -2f, 7.5f, 6f, 2f), "it is closing");
        Assert.IsTrue(RaceCraft.PackGapClear(6.5f, 0f, 0f, 7.5f, 6f, 2f), "tucking in behind a car");
        Assert.IsFalse(RaceCraft.PackGapClear(0f, 0f, 0f, 7.5f, 6f, 2f), "alongside");
    }

    [Test]
    public void ACarBeingPushedIsInLineNotAlongside()
    {
        // Gragson on Elliott's bumper at Daytona, nudged half a metre off the groove.
        Assert.IsTrue(RaceCraft.InLineNotAlongside(-0.5f, 4.9f, 2f, 5f, 0.75f, 0.4f), "bumper to bumper");
        Assert.IsTrue(RaceCraft.InLineNotAlongside(-0.5f, -4.9f, 2f, 5f, 0.75f, 0.4f), "being pushed");
        Assert.IsFalse(RaceCraft.InLineNotAlongside(-2.1f, 4.9f, 2f, 5f, 0.75f, 0.4f), "clear of it across the road");
        Assert.IsFalse(RaceCraft.InLineNotAlongside(-1.5f, 2f, 2f, 5f, 0.75f, 0.4f), "doors overlapping");
        // Finchum on Logano's bumper: the planned gap read 3.59 m, 0.3 m to the side.
        Assert.IsTrue(RaceCraft.InLineNotAlongside(-0.32f, 3.59f, 2.5f, 5f, 0.75f, 0.4f), "pushing hard, squarely in line");
        Assert.IsFalse(RaceCraft.InLineNotAlongside(-1.5f, 3.59f, 2.5f, 5f, 0.75f, 0.4f), "half out beside it");
    }

    [Test]
    public void ABrushWithTheWallIsNoWreck()
    {
        // Byron at Daytona: 5.5 deg off the road, 184 mph having hit it at 186.
        Assert.IsFalse(RaceCraft.WallHitIsWreck(5.5f, 82.3f, 83.1f, 15f, 0.85f), "driving on at racing speed");
        Assert.IsTrue(RaceCraft.WallHitIsWreck(-48.7f, 72.4f, 78f, 15f, 0.85f), "knocked round by it");
        Assert.IsTrue(RaceCraft.WallHitIsWreck(3f, 60f, 83f, 15f, 0.85f), "straight, but it took its speed");
    }

    [Test]
    public void ALappedCarInAPackYieldsAWholeGrooveOrNone()
    {
        Assert.AreEqual(1, RaceCraft.PackYieldLane(0, 3, 3.75f, -3.75f, -3.7f, l => true), "from the inside: the only groove beside");
        Assert.AreEqual(2, RaceCraft.PackYieldLane(1, 3, 3.75f, 0.1f, -0.1f, l => true), "away from the side the lapper is on");
        Assert.AreEqual(0, RaceCraft.PackYieldLane(1, 3, 3.75f, 0.1f, -0.1f, l => l == 0), "that one full: the other");
        Assert.AreEqual(1, RaceCraft.PackYieldLane(1, 3, 3.75f, 0f, 0.1f, l => false), "no room either side: hold the groove");
        Assert.AreEqual(1, RaceCraft.PackYieldLane(1, 3, 3.75f, 0f, 3.75f, l => true), "the lapper is in the next groove already: hold");
    }

    [Test]
    public void TheYellowZoneRunsFromBeforeTheIncidentToJustPastIt()
    {
        const float lap = 4000f;
        Assert.IsTrue(RaceCraft.InYellowZone(1000f, 1150f, lap, 200f, 40f, out float gap));
        Assert.AreEqual(150f, gap, Tol);
        Assert.IsTrue(RaceCraft.InYellowZone(1180f, 1150f, lap, 200f, 40f, out gap), "just past the scene is still yellow");
        Assert.AreEqual(-30f, gap, Tol);

        Assert.IsFalse(RaceCraft.InYellowZone(900f, 1150f, lap, 200f, 40f, out _), "too far up the road");
        Assert.IsFalse(RaceCraft.InYellowZone(1200f, 1150f, lap, 200f, 40f, out _), "well clear past it");
    }

    [Test]
    public void TheYellowZoneWrapsAcrossTheStartFinishLine()
    {
        const float lap = 4000f;
        // Incident just after the line, car just before it.
        Assert.IsTrue(RaceCraft.InYellowZone(3950f, 50f, lap, 200f, 40f, out float gap));
        Assert.AreEqual(100f, gap, Tol);
        // Incident just before the line, car just across it.
        Assert.IsTrue(RaceCraft.InYellowZone(20f, 3990f, lap, 200f, 40f, out gap));
        Assert.AreEqual(-30f, gap, Tol);
        // Half a lap away either side is never yellow.
        Assert.IsFalse(RaceCraft.InYellowZone(0f, 2000f, lap, 200f, 40f, out _));
    }

    [Test]
    public void AWallHitUpTheRoadFlagsAYellowAtOnce()
    {
        Assert.IsTrue(RaceCraft.WallHitFlagsYellow(250f, 400f, 0f, 4f), "the instant of the hit, not once it stops");
        Assert.IsTrue(RaceCraft.WallHitFlagsYellow(250f, 400f, 3.9f, 4f));
        Assert.IsFalse(RaceCraft.WallHitFlagsYellow(250f, 400f, 4.5f, 4f), "a car that drove on drops the flag");
        Assert.IsFalse(RaceCraft.WallHitFlagsYellow(450f, 400f, 0f, 4f), "beyond the look-ahead");
        Assert.IsFalse(RaceCraft.WallHitFlagsYellow(0f, 400f, 0f, 4f), "the player's own hit is no flag");
    }

    [Test]
    public void TheYellowPaceIsAClearLiftButNeverACrawl()
    {
        Assert.AreEqual(96f, RaceCraft.YellowSpeedCap(160f, 0.6f, 40f), Tol, "down a straight: a big lift");
        Assert.AreEqual(40f, RaceCraft.YellowSpeedCap(55f, 0.6f, 40f), Tol, "a slow corner holds the floor");
        Assert.AreEqual(30f, RaceCraft.YellowSpeedCap(30f, 0.6f, 40f), Tol, "the floor never speeds a car up");
        Assert.GreaterOrEqual(RaceCraft.YellowSpeedCap(160f, 0f, 0f), 32f, "a typo can't park the field");
    }
}
