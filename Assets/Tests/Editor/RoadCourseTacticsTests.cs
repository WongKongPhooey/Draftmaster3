using Draftmaster.Sim;
using NUnit.Framework;
using UnityEngine;

// The player's road-course picks (RoadCourseTactics). Both run the racing line down the straights: Defend shuts the inside
// into a braking zone, Attack closes onto the bumper ahead and goes by on whichever side has more room.
public class RoadCourseTacticsTests
{
    // A made-up lap: 200 m straight, a 90 right (100 m), a chicane (left 40 m straight off it, then right 40 m), 30 m of
    // straight, a 60 left (80 m), a 10-degree kink (20 m) and 300 m of straight home. 810 m.
    static readonly float[] Lengths = { 200f, 100f, 40f, 40f, 30f, 80f, 20f, 300f };
    static readonly float[] Angles  = {   0f, -90f, 45f, -45f, 0f, 60f, -10f,   0f };
    const float Lap = 810f;

    // The plan (mph): 160 down to 70 at the first right's middle (250 m), braked for from 100 m before it starts; every other
    // corner is taken at 120, which a lift is enough for.
    static float Plan(float d)
    {
        d = Mathf.Repeat(d, Lap);
        if (d < 100f) return 160f;
        if (d < 250f) return Mathf.Lerp(160f, 70f, (d - 100f) / 150f);
        if (d < 300f) return Mathf.Lerp(70f, 120f, (d - 250f) / 50f);
        return d < 510f ? 120f : Mathf.Lerp(120f, 160f, (d - 510f) / 250f);
    }

    static RoadCourseTactics.Corner[] Corners()
    {
        var c = RoadCourseTactics.Corners(Lengths, Angles);
        RoadCourseTactics.FindBraking(c, Lap, Plan);
        return c;
    }

    // Behind a car on a straight, with room both sides.
    static RoadCourseTactics.AttackView Behind(float gap, float closing) => new RoadCourseTactics.AttackView
    {
        Car = true, Gap = gap, ClosingMps = closing, LeftRoom = 4f, RightRoom = 7f, Inside = -1, SpeedMps = 60f,
        ToBrakes = 500f, Straight = true, CarLength = 5f, CarWidth = 2.5f,
    };
    static int Side(RoadCourseTactics.AttackView v) => RoadCourseTactics.AttackStep(default, v, 0.02f).Side;

    [Test]
    public void DownAStraightAttackTakesTheSideWithTheLeastSteering_NotTheRoomiest()
    {
        var v = Behind(8f, 3f);                       // 4 m of room on the left, 7 m on the right
        v.LeftMove = 1f; v.RightMove = 5f;
        Assert.AreEqual(-1, Side(v));
        v.LeftRoom = 2f;                              // no car's width there: the other one after all
        Assert.AreEqual(1, Side(v));
        // Into the brakes, no run on it: the same, unless the roomier side is hardly any further (Josh, 2026-12-31: "deviate just
        // enough to get alongside").
        v.LeftRoom = 4f; v.ClosingMps = 0.5f; v.Gap = 12f; v.ToBrakes = 100f;
        Assert.AreEqual(-1, Side(v));
        v.RightMove = 2f;
        Assert.AreEqual(1, Side(v));
        // Clear of it to one side already, with room there: never across behind it to the other.
        v.Across = -2.8f; v.LeftNow = 4f;
        Assert.AreEqual(-1, Side(v));
    }

    [Test]
    public void ACarCrossingTheRoadAheadIsPassedOnTheSideItLeaves()
    {
        var going = new RoadCourseTactics.AttackMove { Side = -1 };
        var v = Behind(9f, 4f);
        v.Across = -3f; v.LeftMove = 6f; v.RightMove = 0.5f;
        Assert.AreEqual(1, RoadCourseTactics.AttackStep(going, v, 0.02f).Side);
        v.LeftMove = 1.5f;                            // little in it: no dithering
        Assert.AreEqual(-1, RoadCourseTactics.AttackStep(going, v, 0.02f).Side);
        v.LeftMove = 6f; v.Gap = 4f;                  // overlapping: far too late
        Assert.AreEqual(-1, RoadCourseTactics.AttackStep(going, v, 0.02f).Side);
    }

    [Test]
    public void CornersRunTurnToTurn_AndAKinkIsStraight()
    {
        var c = Corners();
        Assert.AreEqual(4, c.Length);
        Assert.AreEqual(200f, c[0].Start, 1e-3f); Assert.AreEqual(300f, c[0].End, 1e-3f); Assert.AreEqual(1, c[0].Inside);
        Assert.AreEqual(300f, c[1].Start, 1e-3f); Assert.AreEqual(-1, c[1].Inside);
        Assert.AreEqual(340f, c[2].Start, 1e-3f); Assert.AreEqual(1, c[2].Inside);
        Assert.AreEqual(410f, c[3].Start, 1e-3f); Assert.AreEqual(-1, c[3].Inside);
        // The kink and the run home are straight before the first corner: 20 + 300 + 200.
        Assert.AreEqual(520f, c[0].StraightBefore, 1e-3f);
    }

    [Test]
    public void BrakingIsReadOffTheSpeedPlan()
    {
        var c = Corners();
        Assert.IsTrue(c[0].Brakes);
        Assert.AreEqual(100f, c[0].BrakeBefore, 6f);
        Assert.AreEqual(50f, c[0].Slowest, 6f);
        Assert.IsFalse(c[1].Brakes); Assert.IsFalse(c[3].Brakes, "flat through it");
    }

    [Test]
    public void OnlyCornersBrakedForAfterAStraightAreDefended()
    {
        var c = Corners();
        Assert.IsTrue(c[0].Defended);
        Assert.IsFalse(c[1].Defended, "the chicane's first half comes straight off the right-hander");
        Assert.IsFalse(c[3].Defended);
        var bend = c[0];
        bend.Brakes = false;
        Assert.IsFalse(bend.Defended, "a bend nobody brakes for is no place to be passed into");
    }

    [Test]
    public void DefendIsOnTheLineDownTheStraight_ShutForTheBraking_AndLetsGoAtTheSlowestPoint()
    {
        var c = Corners();
        float W(float d, out int side) => RoadCourseTactics.DefendWeight(d, 80f, c, Lap, out side);
        Assert.AreEqual(0f, W(700f, out _), 1e-4f, "down the straight");
        Assert.AreEqual(0f, W(15f, out _), 1e-4f, "still the straight");
        Assert.That(W(60f, out int inside), Is.GreaterThan(0f).And.LessThan(1f), "on its way over");
        Assert.AreEqual(1, inside);
        Assert.AreEqual(1f, W(106f, out _), 1e-4f, "as the brakes go on");
        Assert.AreEqual(1f, W(200f, out _), 1e-4f, "at turn-in");
        Assert.That(W(270f, out _), Is.LessThan(1f), "off the slowest point it runs out to the line");
        Assert.AreEqual(0f, W(310f, out _), 1e-4f);
        Assert.AreEqual(0f, W(450f, out _), 1e-4f, "the left nobody brakes for");
    }

    [Test]
    public void ToBrakingCountsDownToTheBrakePoint_AndKnowsTurnIn()
    {
        var c = Corners();
        Assert.AreEqual(50f, RoadCourseTactics.ToBraking(50f, c, Lap, 30f, out bool turned), 6f);
        Assert.IsFalse(turned);
        Assert.AreEqual(0f, RoadCourseTactics.ToBraking(150f, c, Lap, 30f, out turned), 1e-4f);
        Assert.IsFalse(turned, "braking, 50 m short of it");
        RoadCourseTactics.ToBraking(175f, c, Lap, 30f, out turned);
        Assert.IsTrue(turned);
        Assert.Greater(RoadCourseTactics.ToBraking(270f, c, Lap, 30f, out turned), 300f, "past the slowest point: the next one round");
        Assert.IsFalse(turned);
    }

    [Test]
    public void DefendNeverStartsBeforeTheStraightDoes()
    {
        var c = new[] { new RoadCourseTactics.Corner { Start = 460f, End = 560f, Inside = 1, StraightBefore = 60f, BrakeBefore = 40f, Slowest = 50f, Brakes = true } };
        Assert.AreEqual(0f, RoadCourseTactics.DefendWeight(399f, 150f, c, 860f, out _), 1e-4f);
        Assert.AreEqual(1f, RoadCourseTactics.DefendWeight(421f, 150f, c, 860f, out _), 1e-4f);
    }

    [Test]
    public void DefendLeavesNoCarsWidthInside()
    {
        // The AI's bounds stand 1.4 m off the edge of the road; the car is 2.5 m wide.
        float centre = RoadCourseTactics.DefendLateral(1, -5.6f, 5.6f);
        Assert.Less(5.6f + 1.4f - (centre + 1.25f), 2.5f);
        Assert.AreEqual(-centre, RoadCourseTactics.DefendLateral(-1, -5.6f, 5.6f), 1e-4f);
    }

    [Test]
    public void AttackClosesOntoTheBumperAhead_AndHoldsThere()
    {
        Assert.Greater(RoadCourseTactics.AttackFollowMph(150f, 25f, 5f, RoadCourseTactics.AttackAirM), 160f, "15 m of air: keep coming");
        Assert.AreEqual(150f, RoadCourseTactics.AttackFollowMph(150f, 6.5f, 5f, RoadCourseTactics.AttackAirM), 0.5f, "a metre and a half off it: its speed");
        Assert.Less(RoadCourseTactics.AttackFollowMph(150f, 5.2f, 5f, RoadCourseTactics.AttackAirM), 149f, "too close: ease back");
        Assert.Greater(RoadCourseTactics.AttackAir(true, 60f, 67f, 1f), RoadCourseTactics.AttackAir(true, 500f, 67f, 0f) + 3f, "more air into the brakes");
        // Driven: from 30 m back to the bumper without touching it.
        float gap = 30f;
        for (int i = 0; i < 700; i++) gap -= (RoadCourseTactics.AttackFollowMph(150f, gap, 5f, RoadCourseTactics.AttackAirM) - 150f) / 2.237f * 0.02f;
        Assert.That(gap, Is.InRange(6.4f, 7f));
    }

    [Test]
    public void AttackBrakesTheRunOutBeforeTheBumper()
    {
        Assert.AreEqual(0f, RoadCourseTactics.AttackBrake(2f, 10f), 1e-4f, "a lift will do");
        Assert.AreEqual(0f, RoadCourseTactics.AttackBrake(0f, 1.5f), 1e-4f, "holding station");
        Assert.Greater(RoadCourseTactics.AttackBrake(4f, 2f), 5f);
        Assert.Greater(RoadCourseTactics.AttackBrake(0f, 0.2f), 0f, "about to touch");
        Assert.AreEqual(0f, RoadCourseTactics.AttackBrake(-2f, 0.2f), 1e-4f, "dropping off it already");
    }

    [Test]
    public void AttackStaysInTheTowUntilThereIsARun_ThenTakesTheRoomierSide()
    {
        Assert.AreEqual(0, Side(Behind(25f, 4f)), "too far back to pull out yet: the tow is worth more");
        Assert.AreEqual(1, Side(Behind(11f, 4f)), "a run: out to the side with more room");
        Assert.AreEqual(0, Side(Behind(6.5f, 0f)), "no quicker: stay in the tow");
        var held = Behind(6.5f, 0f);
        held.HeldUp = true;
        Assert.AreEqual(1, Side(held), "on its bumper with speed in hand");
        held.Across = -1.5f;
        Assert.AreEqual(-1, Side(held), "half out to its left already: not across its bumper to the right");
        held.Across = 0f;
        held.Straight = false;
        Assert.AreEqual(0, Side(held), "not round a bend");
        var other = Behind(11f, 4f);
        other.LeftRoom = 7f; other.RightRoom = 4f;
        Assert.AreEqual(-1, Side(other));
    }

    [Test]
    public void ATieGoesToTheInside_AndNoRoomMeansNoMove()
    {
        Assert.AreEqual(-1, RoadCourseTactics.RoomierSide(5f, 5.3f, 3.1f, -1));
        Assert.AreEqual(1, RoadCourseTactics.RoomierSide(5f, 6f, 3.1f, -1), "clearly more room outside");
        Assert.AreEqual(0, RoadCourseTactics.RoomierSide(2f, 3f, 3.1f, 1));
    }

    [Test]
    public void AttackTriesItIntoABrakingZone_OnlyWhenCloseEnough()
    {
        var v = Behind(12f, 0f);
        v.Straight = false;
        v.ToBrakes = 60f;
        Assert.AreEqual(1, Side(v));
        v.Gap = 30f;
        Assert.AreEqual(0, Side(v), "too far back: the line through the corner");
        v.Gap = 12f; v.TurnedIn = true; v.ToBrakes = 0f;
        Assert.AreEqual(0, Side(v), "turned in: too late");
    }

    [Test]
    public void AMoveIsSeenThrough_OrGivenUp()
    {
        var m = new RoadCourseTactics.AttackMove { Side = 1 };
        RoadCourseTactics.AttackMove Go(RoadCourseTactics.AttackView v, float seconds)
        {
            var at = m;
            for (float t = 0f; t < seconds; t += 0.02f) at = RoadCourseTactics.AttackStep(at, v, 0.02f);
            return at;
        }
        var beside = Behind(2f, -1f);
        beside.TurnedIn = true;
        Assert.AreEqual(1, Go(beside, 3f).Side, "alongside: held through the corner");
        Assert.AreEqual(1, Go(Behind(-6f, 3f), 0.1f).Side, "past, but not clear of its nose");
        Assert.AreEqual(0, Go(Behind(-8.5f, 3f), 0.1f).Side, "clear: back to the line");
        var beside0 = Behind(2f, 0f);
        beside0.Across = -2.6f; beside0.TurnedIn = true;
        Assert.AreEqual(-1, Side(beside0), "beside it without having pulled out: that side is held");
        var early = Behind(8f, 1f);
        early.TurnedIn = true;
        Assert.AreEqual(0, Go(early, 0.1f).Side, "not alongside by turn-in: in behind");
        var nose = Behind(4.8f, 1f);
        nose.TurnedIn = true;
        Assert.AreEqual(0, Go(nose, 0.1f).Side, "a nose alongside at turn-in: their corner");
        var gone = Behind(6f, 1f);
        gone.Across = 6.5f;
        Assert.AreEqual(0, Go(gone, 0.1f).Side, "it has gone off across the road: after it");
        Assert.AreEqual(1, Go(Behind(6f, -2f), 1.5f).Side, "not out from behind it yet: keep going");
        var out_ = Behind(8f, -2f);
        out_.Across = 3.2f;
        var losing = Go(out_, 1.5f);
        Assert.AreEqual(0, losing.Side, "dropping back: into the tow again");
        out_.ToBrakes = 100f;
        Assert.AreEqual(1, Go(out_, 1.5f).Side, "dropping back, but the brakes are coming: stay out");
        var again = Behind(8f, -2f);
        again.ToBrakes = 100f;
        Assert.AreEqual(1, RoadCourseTactics.AttackStep(losing, again, 0.02f).Side, "and out again for them without the wait");
        Assert.Greater(losing.Wait, 0f, "and not straight out again");
    }

    [Test]
    public void ClearAirIsOverdriven_AndWornTyresMakeItWorse()
    {
        Assert.AreEqual(0f, RoadCourseTactics.Overdrive(0.5f), 1e-4f, "a car to attack");
        Assert.AreEqual(1f, RoadCourseTactics.Overdrive(float.MaxValue), 1e-4f, "nobody");
        Assert.AreEqual(0f, RoadCourseTactics.DeepChance(0f, 0.2f), 1e-4f);
        Assert.Greater(RoadCourseTactics.DeepChance(1f, 0.1f), RoadCourseTactics.DeepChance(1f, 0f));
    }

    [Test]
    public void NextInsideIsTheCornerTheCarIsIn_OrTheNextOne()
    {
        var c = Corners();
        Assert.AreEqual(1, RoadCourseTactics.NextInside(100f, c, Lap));
        Assert.AreEqual(1, RoadCourseTactics.NextInside(250f, c, Lap));
        Assert.AreEqual(-1, RoadCourseTactics.NextInside(320f, c, Lap));
        Assert.AreEqual(1, RoadCourseTactics.NextInside(700f, c, Lap), "round the line to the first corner");
    }

    [Test]
    public void ACornerAcrossTheLineIsOneCorner()
    {
        var c = RoadCourseTactics.Corners(new[] { 50f, 400f, 50f }, new[] { -40f, 0f, -40f });
        Assert.AreEqual(1, c.Length);
        Assert.AreEqual(450f, c[0].Start, 1e-3f);
        Assert.AreEqual(550f, c[0].End, 1e-3f);
        Assert.AreEqual(400f, c[0].StraightBefore, 1e-3f);
        c[0].Brakes = true; c[0].BrakeBefore = 60f; c[0].Slowest = 80f;
        Assert.AreEqual(1f, RoadCourseTactics.DefendWeight(20f, 100f, c, 500f, out int side), 1e-4f);
        Assert.AreEqual(1, side);
    }
}
