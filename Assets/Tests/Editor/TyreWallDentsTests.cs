using Draftmaster.Sim;
using NUnit.Framework;
using UnityEngine;

// A tyre wall gives a little where a car is in it, keeps the dent, and never opens up.
public class TyreWallDentsTests
{
    const float Thickness = 1.25f, MaxDent = 0.4f;
    static readonly Vector2 CarHalf = new Vector2(2.5f, 1.25f);

    static TyreWallDents Wall(float length = 20f) => new TyreWallDents(length, Thickness, MaxDent);

    static float At(TyreWallDents w, float[] face, float x) => face[Mathf.RoundToInt(x / w.Length * (w.Columns - 1))];

    [Test]
    public void ACarFlatAgainstIt_PushesTheTyresBackToItsBodywork_OnItsOwnSideOnly()
    {
        var w = Wall();
        // Side on, 0.2 m into the +y face.
        Assert.IsTrue(w.Press(new Vector2(10f, Thickness * 0.5f + CarHalf.y - 0.2f), Vector2.right, CarHalf, 0f, false));
        Assert.AreEqual(0.2f, At(w, w.Right, 10f), 0.01f);
        Assert.AreEqual(0.2f, At(w, w.Right, 8f), 0.01f);
        Assert.AreEqual(0f, At(w, w.Right, 4f), 1e-4f, "Tyres well clear of the car moved.");
        foreach (float d in w.Left) Assert.AreEqual(0f, d);
    }

    [Test]
    public void AHarderHitGoesDeeper_ButNeverPastTheLimit()
    {
        var at = new Vector2(10f, Thickness * 0.5f + CarHalf.x - 0.1f);   // nose first
        var soft = Wall(); soft.Press(at, Vector2.down, CarHalf, 0f, false);
        var hard = Wall(); hard.Press(at, Vector2.down, CarHalf, 0.2f, false);
        Assert.Greater(At(hard, hard.Right, 10f), At(soft, soft.Right, 10f) + 0.1f);

        for (int i = 0; i < 50; i++)
        {
            hard.Press(new Vector2(10f, 0.3f), Vector2.down, CarHalf, 5f, false);
            hard.Press(new Vector2(10f, -0.3f), Vector2.up, CarHalf, 5f, false);
        }
        for (int i = 0; i < hard.Columns; i++)
            Assert.Greater(Thickness - hard.Right[i] - hard.Left[i], Thickness * 0.3f, "The wall was hit open.");
    }

    [Test]
    public void ADentStays_AndRunsOutSmoothly()
    {
        var w = Wall();
        w.Press(new Vector2(10f, Thickness * 0.5f + CarHalf.x - 0.3f), Vector2.down, CarHalf, 0f, false);
        float deep = At(w, w.Right, 10f);
        Assert.IsFalse(w.Press(new Vector2(10f, 5f), Vector2.down, CarHalf, 1f, false), "A car clear of the wall dented it.");
        Assert.AreEqual(deep, At(w, w.Right, 10f));
        float most = TyreWallDents.ShoulderSlope * w.Length / (w.Columns - 1) + 1e-4f;
        for (int i = 1; i < w.Columns; i++) Assert.LessOrEqual(Mathf.Abs(w.Right[i] - w.Right[i - 1]), most);
    }

    [Test]
    public void AHitOnTheEnd_SquashesThatEndOnly_AndTheTyresStayInOrder([Values(0.5f, 2f, 20f)] float length)
    {
        var w = Wall(length);
        Assert.IsTrue(w.Press(new Vector2(-2.5f, 0f), Vector2.right, CarHalf, 1f, true));
        Assert.Greater(w.StartIn, 0f);
        Assert.AreEqual(0f, w.EndIn);
        Assert.AreEqual(length, w.DrawnAt(w.Columns - 1), 1e-3f);
        for (int i = 1; i < w.Columns; i++) Assert.Greater(w.DrawnAt(i), w.DrawnAt(i - 1));
    }
}
