using System.Collections.Generic;
using Draftmaster.Sim;
using NUnit.Framework;

// Which side lane an oval car splits into (LaneSplit). The cars are where they were in the Texas soak races of
// 2026-12-21, m across from the centreline with the infield negative.
public class LaneSplitTests
{
    const float Mph = 0.44704f;
    const int Inside = 0, Middle = 1, Outside = 2;
    static readonly float[] Lanes = { -8.4f, -4.8f, -1.1f };

    static LaneSplit.Near Car(float along, float lateral, float mph, float line = float.NaN) =>
        new LaneSplit.Near { along = along, lateral = lateral, line = line, mps = mph * Mph };

    [Test]
    public void AFreeLaneIsTaken()
    {
        var cars = new List<LaneSplit.Near> { Car(12.3f, -8.4f, 147.6f, Lanes[Inside]) };
        Assert.AreEqual(Outside, LaneSplit.Pick(Lanes, Outside, -5.7f, 146.8f * Mph, cars));
    }

    // Hamlin on the ideal, Keselowski on the Inside ahead, Cindric in the Outside lane 5 m up: the Middle, not Cindric's.
    [Test]
    public void ALaneWithACarLevelIsNot()
    {
        var cars = new List<LaneSplit.Near>
        {
            Car(5.2f, -1.14f, 143.6f, Lanes[Outside]), Car(12.3f, -8.37f, 147.6f, Lanes[Inside]),
        };
        Assert.AreEqual(Middle, LaneSplit.Pick(Lanes, Outside, -5.73f, 146.8f * Mph, cars));
    }

    // Grala, 9.8 m behind Bell but 8 mph quicker: there by the time the move is made.
    [Test]
    public void ACarBeingClosedOnCounts()
    {
        var cars = new List<LaneSplit.Near>
        {
            Car(9.8f, -1.06f, 142.9f, Lanes[Outside]), Car(12.3f, -9.02f, 143.6f, Lanes[Inside]),
        };
        Assert.AreEqual(Middle, LaneSplit.Pick(Lanes, Outside, -5.72f, 150.6f * Mph, cars));
    }

    [Test]
    public void ACarClosingFromBehindCounts()
    {
        Assert.IsTrue(LaneSplit.Holds(Car(-14f, -4.8f, 165f, Lanes[Middle]), Lanes[Middle], -1.1f, 145f * Mph));
        Assert.IsFalse(LaneSplit.Holds(Car(-14f, -4.8f, 145f, Lanes[Middle]), Lanes[Middle], -1.1f, 145f * Mph));
    }

    // Two cars level on the ideal, the one nearer the infield going Inside: the other is on its far side.
    [Test]
    public void ACarOnTheFarSideIsNotInTheWay()
    {
        Assert.IsFalse(LaneSplit.Holds(Car(1f, -6.9f, 150f), Lanes[Inside], -8f, 150f * Mph));
    }

    [Test]
    public void ACarBetweenUsAndTheLaneIsInTheWay()
    {
        Assert.IsTrue(LaneSplit.Holds(Car(2f, -4.8f, 150f, Lanes[Middle]), Lanes[Inside], -1.1f, 150f * Mph));
    }

    // Boxed in: tucked in behind a car rather than on top of the one alongside.
    [Test]
    public void WithNoLaneFreeItGoesWhereNobodyIsLevel()
    {
        var cars = new List<LaneSplit.Near>
        {
            Car(1f, -1.1f, 150f, Lanes[Outside]), Car(8f, -4.8f, 150f, Lanes[Middle]), Car(-2f, -8.4f, 150f, Lanes[Inside]),
        };
        Assert.AreEqual(Middle, LaneSplit.Pick(Lanes, Outside, -5.2f, 150f * Mph, cars));
    }

    [Test]
    public void ACarNoseToTailIsInLineNotLevel()
    {
        Assert.IsTrue(LaneSplit.InLine(-8.9f, 0.1f));    // McDowell and the car behind it in the Outside lane
        Assert.IsFalse(LaneSplit.InLine(-3f, 0.5f));     // overlapping
        Assert.IsFalse(LaneSplit.InLine(-7f, 3.4f));     // coming up in the next lane
    }
}
