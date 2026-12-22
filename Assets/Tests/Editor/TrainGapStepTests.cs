using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

// The gap a car follows by is taken with both cars at the same point of the physics step. The field steps one car after
// another; a car stepping after the one ahead used to read that one a step further on (1.3 m at 145 mph), and held the
// 6 m launch gap at 4.7 m - in contact (Texas soak 2026-12-22). By reflection: the runtime types live in Assembly-CSharp.
public class TrainGapStepTests
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    const float Lap = 2000f;
    GameObject _a, _b;

    static Type Spline()
    {
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (asm.GetName().Name != "Assembly-CSharp") continue;
            var t = asm.GetType("SplineDriver");
            if (t != null) return t;
        }
        Assert.Fail("SplineDriver is missing from Assembly-CSharp.");
        return null;
    }

    [TearDown]
    public void Clean()
    {
        if (_a != null) UnityEngine.Object.DestroyImmediate(_a);
        if (_b != null) UnityEngine.Object.DestroyImmediate(_b);
    }

    static Component Car(out GameObject go, float distance)
    {
        go = new GameObject("TrainCar");
        var c = go.AddComponent(Spline());
        Set(c, "_mainLength", Lap);
        Set(c, "_distance", distance);
        return c;
    }

    static void Set(Component c, string field, float v)
    {
        var f = c.GetType().GetField(field, Any);
        Assert.IsNotNull(f, $"SplineDriver.{field} is gone.");
        f.SetValue(c, v);
    }

    static void Begin(Component c) => c.GetType().GetMethod("MarkStep", Any).Invoke(c, null);
    static void Advance(Component c, float m) => Set(c, "_distance", (float)c.GetType().GetField("_distance", Any).GetValue(c) + m);
    static float Moved(Component me, Component ahead) =>
        (float)me.GetType().GetMethod("MovedThisStep", Any).Invoke(me, new object[] { ahead });

    [Test]
    public void ACarAheadThatHasStepped_IsTakenBackToWhereItWas()
    {
        var ahead = Car(out _a, 500f);
        var me = Car(out _b, 494f);
        for (int step = 0; step < 5; step++)
        {
            Begin(ahead); Advance(ahead, 1.3f);
            Begin(me);
            Assert.AreEqual(1.3f, Moved(me, ahead), 1e-3f, $"step {step}");
            Advance(me, 1.3f);
        }
    }

    [Test]
    public void ACarAheadWhoseTurnComesLater_HasNotMoved()
    {
        var me = Car(out _a, 494f);
        var ahead = Car(out _b, 500f);
        for (int step = 0; step < 5; step++)
        {
            Begin(me);
            Assert.AreEqual(0f, Moved(me, ahead), 1e-3f, $"step {step}");
            Advance(me, 1.3f);
            Begin(ahead); Advance(ahead, 1.3f);
        }
    }

    [Test]
    public void AcrossTheLine_AndACarPlacedElsewhere()
    {
        var ahead = Car(out _a, Lap - 1f);
        var me = Car(out _b, Lap - 8f);
        Begin(ahead); Set(ahead, "_distance", 0.3f);
        Begin(me);
        Assert.AreEqual(1.3f, Moved(me, ahead), 1e-2f, "over the start line");
        Begin(ahead); Set(ahead, "_distance", 900f);
        Begin(me);
        Assert.AreEqual(0f, Moved(me, ahead), 1e-3f, "a car put somewhere else is not driving there");
    }
}
