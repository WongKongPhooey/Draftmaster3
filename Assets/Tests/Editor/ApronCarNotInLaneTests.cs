using System;
using System.Reflection;
using Draftmaster.Tracks;
using NUnit.Framework;
using UnityEngine;

// A car down on the apron out of the pits still carries the oval lane it was given, but it is 17 m below it. The cars in
// that lane used to brake for it as the car ahead, from 180 to 100 mph going into turn 1 (Texas soak 2026-12-22).
// By reflection: the runtime types live in Assembly-CSharp.
public class ApronCarNotInLaneTests
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    const float Lap = 2000f;
    Component _me, _leaver;

    static Type Runtime(string name)
    {
        var t = Type.GetType(name + ", Assembly-CSharp");
        Assert.IsNotNull(t, $"{name} is missing from Assembly-CSharp.");
        return t;
    }

    static void Set(Component c, string field, object v)
    {
        var f = c.GetType().GetField(field, Any);
        Assert.IsNotNull(f, $"SplineDriver.{field} is gone.");
        f.SetValue(c, v);
    }

    static Component Car(string name, float distance, float lateral, float mph)
    {
        var c = new GameObject(name).AddComponent(Runtime("SplineDriver"));
        Set(c, "_mainLength", Lap);
        Set(c, "_distance", distance);
        Set(c, "_prevLateral", lateral);
        Set(c, "_currentMph", mph);
        Set(c, "ovalLane", OvalLanes.Lane.Inside);
        c.GetType().GetProperty("LaneFollowing", Any).SetValue(c, true);
        Runtime("RaceField").GetMethod("Register").Invoke(null, new object[] { c });
        return c;
    }

    [SetUp]
    public void Field()
    {
        _me = Car("InsideLaneCar", 300f, -1f, 180f);
        _leaver = Car("PitLeaver", 360f, -18f, 60f);
    }

    [TearDown]
    public void Clean()
    {
        foreach (var c in new[] { _me, _leaver })
        {
            if (c == null) continue;
            Runtime("RaceField").GetMethod("Unregister").Invoke(null, new object[] { c });
            UnityEngine.Object.DestroyImmediate(c.gameObject);
        }
    }

    bool Follows(Component me, out float gap)
    {
        MethodInfo find = null;
        foreach (var m in Runtime("OvalTrain").GetMethods(Any))
            if (m.Name == "TryFindAhead" && m.GetParameters().Length == 3) find = m;
        Assert.IsNotNull(find, "OvalTrain.TryFindAhead(self, out gap, out mps) is gone.");
        var args = new object[] { me, 0f, 0f };
        bool found = (bool)find.Invoke(null, args);
        gap = (float)args[1];
        return found;
    }

    [Test]
    public void ACarHeldOnTheApron_IsNotTheCarAheadInTheLane()
    {
        Set(_leaver, "_apronExitBlend", 1f);
        Assert.IsFalse(Follows(_me, out _), "braking for a car on the apron");
    }

    [Test]
    public void OnceItComesBackUp_ItIsFollowed()
    {
        Set(_leaver, "_apronExitBlend", 1f);
        Set(_leaver, "_apronExitMerging", true);
        Assert.IsTrue(Follows(_me, out float gap), "a car merging up into the lane is not seen");
        Assert.AreEqual(60f, gap, 0.5f);
    }

    int Beside(Component me)
    {
        MethodInfo find = null;
        foreach (var m in Runtime("OvalPass").GetMethods(Any))
            if (m.Name == "FindAlongside" && m.ReturnType == typeof(int)) find = m;
        Assert.IsNotNull(find, "OvalPass.FindAlongside(self, window, into, max) is gone.");
        var into = Activator.CreateInstance(find.GetParameters()[2].ParameterType);
        return (int)find.Invoke(null, new[] { me, 9f, into, 8 });
    }

    [Test]
    public void ACarLevelOnTheApron_IsNotBeside()
    {
        Set(_leaver, "_distance", 304f);
        Set(_leaver, "_prevLateral", -4f);
        Assert.AreEqual(1, Beside(_me), "a car in the next lane");
        Set(_leaver, "_apronExitBlend", 1f);
        Assert.AreEqual(0, Beside(_me), "the same car held on the apron");
        Set(_leaver, "_prevLateral", -2f);
        Assert.AreEqual(1, Beside(_me), "one on the apron but close enough to touch");
    }

    [Test]
    public void ACarInTheLane_IsFollowed()
    {
        Assert.IsTrue(Follows(_me, out float gap));
        Assert.AreEqual(60f, gap, 0.5f);
    }

    [Test]
    public void TwoCarsOnTheApron_StillFollowEachOther()
    {
        Set(_leaver, "_apronExitBlend", 1f);
        Set(_me, "_apronExitBlend", 1f);
        Set(_me, "_prevLateral", -18f);
        Assert.IsTrue(Follows(_me, out float gap), "a car on the apron does not see the one ahead of it there");
        Assert.AreEqual(60f, gap, 0.5f);
    }
}
