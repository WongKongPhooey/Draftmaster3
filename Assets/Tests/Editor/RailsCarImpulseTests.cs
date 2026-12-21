using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

// A car on rails (SplineDriver driving the transform: the field behind the safety car, the formation lap) takes its
// share of a car-to-car impulse along its path. Before 2026-12-21 the impulse was thrown away and both cars lost speed
// as if they had hit a wall: a car run into from behind was slowed, not shoved forward, and everything behind it
// piled in. By reflection: the runtime types live in Assembly-CSharp.
public class RailsCarImpulseTests
{
    GameObject _go;

    static Type Runtime(string name)
    {
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (asm.GetName().Name != "Assembly-CSharp") continue;
            var t = asm.GetType(name);
            if (t != null) return t;
        }
        Assert.Fail($"{name} is missing from Assembly-CSharp.");
        return null;
    }

    [TearDown]
    public void Clean()
    {
        if (_go != null) UnityEngine.Object.DestroyImmediate(_go);
    }

    Component RailsCarAt(float mph)
    {
        var t = Runtime("SplineDriver");
        _go = new GameObject("RailsCar");
        var s = _go.AddComponent(t);
        var f = t.GetField("_currentMph", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.IsNotNull(f, "SplineDriver._currentMph is gone.");
        f.SetValue(s, mph);
        return s;
    }

    static float Mph(Component s) => (float)s.GetType().GetProperty("CurrentMph").GetValue(s);

    static void Hit(Component s, Vector2 dv, float severity) =>
        s.GetType().GetMethod("ApplyCarImpact").Invoke(s, new object[] { Vector2.zero, Vector2.zero, dv, severity });

    // _lastWorldForward starts as +x: the car's direction of travel here.
    [Test]
    public void ACarHitFromBehindIsShovedForward()
    {
        var s = RailsCarAt(50f);
        Hit(s, new Vector2(5f, 0f), 0.6f);
        Assert.AreEqual(50f + 5f * 2.237f, Mph(s), 0.05f, "the forward impulse is the car's speed gained along its path");
    }

    [Test]
    public void TheCarThatHitItIsSlowedByItsShare()
    {
        var s = RailsCarAt(80f);
        Hit(s, new Vector2(-5f, 0f), 0.6f);
        Assert.AreEqual(80f - 5f * 2.237f, Mph(s), 0.05f);
    }

    [Test]
    public void AContactWithNoImpulseScrubsNoSpeed()
    {
        // The second car of a pair to run the contact gets only the positional push (VehicleCollision hands the
        // impulse out once per pair); it is not slowed again as if by a wall.
        var s = RailsCarAt(60f);
        Hit(s, Vector2.zero, 1f);
        Assert.AreEqual(60f, Mph(s), 0.001f);
    }

    [Test]
    public void SidewaysImpulseLeavesTheSpeedAlongThePath()
    {
        var s = RailsCarAt(60f);
        Hit(s, new Vector2(0f, 4f), 0.5f);
        Assert.AreEqual(60f, Mph(s), 0.001f);
    }
}
