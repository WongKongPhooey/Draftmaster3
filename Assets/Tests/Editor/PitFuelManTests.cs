using System;
using System.Reflection;
using Draftmaster.Sim;
using NUnit.Framework;
using UnityEngine;

// The player as the fuel man (PitFuelMan, CrewChiefController's fuel-can job). When the car stops, a marker comes up
// at its left rear; stood on it, the can goes in and fuel flows until the player pulls it, and the car waits for that.
//
// The rules are Draftmaster.Sim.FuelHose, tested directly. The crew side - where the marker goes, and the crew's own
// fueller standing aside while the player has his job - lives in Assembly-CSharp and is reached by reflection, as
// PitCrewSideOrderTests does.
public class PitFuelManTests
{
    const float Rate = 7f;
    const float Dt = 0.02f;

    // ---- the hose ----

    [Test]
    public void Nothing_flows_until_the_fuel_man_is_on_the_marker()
    {
        var hose = new FuelHose();
        float poured = 0f;
        for (int i = 0; i < 50; i++) poured += hose.Step(Dt, atMarker: false, disconnect: false, 76f, Rate);
        Assert.AreEqual(0f, poured, "Fuel went in with nobody at the car.");
        Assert.AreEqual(FuelHose.Phase.Waiting, hose.State);
        Assert.IsFalse(hose.EverConnected);
    }

    [Test]
    public void A_pull_before_the_can_is_in_does_nothing()
    {
        var hose = new FuelHose();
        hose.Step(Dt, atMarker: false, disconnect: true, 76f, Rate);
        Assert.AreEqual(FuelHose.Phase.Waiting, hose.State, "A key mashed on the run over ended the stop.");
        hose.Step(Dt, atMarker: true, disconnect: false, 76f, Rate);
        Assert.AreEqual(FuelHose.Phase.Connected, hose.State, "Stood on the marker, the can should go in.");
    }

    [Test]
    public void How_long_the_can_is_in_is_how_much_fuel_the_car_gets()
    {
        var hose = new FuelHose();
        hose.Step(Dt, atMarker: true, disconnect: false, 76f, Rate);   // the can goes in
        float poured = 0f;
        for (int i = 0; i < 100; i++) poured += hose.Step(Dt, atMarker: true, disconnect: false, 76f - poured, Rate);   // 2 s
        hose.Step(Dt, atMarker: true, disconnect: true, 76f - poured, Rate);                                       // pulled

        Assert.AreEqual(2f * Rate, poured, 0.01f, "Two seconds of flow should be two seconds' worth of fuel.");
        Assert.AreEqual(poured, hose.Litres, 1e-4f);
        Assert.AreEqual(FuelHose.Phase.Done, hose.State);
        Assert.AreEqual(0f, hose.Step(Dt, atMarker: true, disconnect: false, 76f, Rate), "Fuel flowed after the can came out.");
    }

    [Test]
    public void A_full_tank_takes_no_more_but_the_can_stays_in_until_pulled()
    {
        var hose = new FuelHose();
        hose.Step(Dt, atMarker: true, disconnect: false, 3f, Rate);
        float room = 3f, poured = 0f;
        for (int i = 0; i < 200; i++)
        {
            float p = hose.Step(Dt, atMarker: true, disconnect: false, room, Rate);
            room -= p;
            poured += p;
        }
        Assert.AreEqual(3f, poured, 1e-4f, "More went in than the tank had room for.");
        Assert.IsTrue(hose.Connected, "The can came out on its own: pulling it is the player's call.");
        Assert.IsFalse(hose.CarMayGo(20f), "The car left with the can still in it.");
    }

    [Test]
    public void The_car_waits_for_the_fuel_man_but_not_for_ever()
    {
        var hose = new FuelHose();
        for (int i = 0; i < 500; i++) hose.Step(Dt, atMarker: false, disconnect: false, 76f, Rate);   // 10 s
        Assert.IsFalse(hose.CarMayGo(20f), "The car left before the fuel man had had his chance.");
        for (int i = 0; i < 600; i++) hose.Step(Dt, atMarker: false, disconnect: false, 76f, Rate);   // 22 s
        Assert.IsTrue(hose.CarMayGo(20f), "A fuel man who never came stranded the car in its box.");
    }

    [Test]
    public void Connected_the_car_waits_however_long_it_takes()
    {
        var hose = new FuelHose();
        hose.Step(Dt, atMarker: true, disconnect: false, 76f, Rate);
        for (int i = 0; i < 3000; i++) hose.Step(Dt, atMarker: true, disconnect: false, 0f, Rate);   // 60 s
        Assert.IsFalse(hose.CarMayGo(20f), "The connect wait let the car drive off with the can in.");
    }

    [Test]
    public void At_marker_is_within_the_radius()
    {
        Assert.IsTrue(FuelHose.AtMarker(new Vector2(1f, 1f), new Vector2(1.5f, 1f), 0.7f));
        Assert.IsFalse(FuelHose.AtMarker(new Vector2(1f, 1f), new Vector2(2f, 1f), 0.7f));
    }

    // ---- the crew ----

    static Type Runtime(string name)
    {
        var type = Type.GetType(name + ", Assembly-CSharp");
        Assert.IsNotNull(type, $"{name} is missing from Assembly-CSharp.");
        return type;
    }

    static object Invoke(object target, string method, params object[] args)
    {
        var m = target.GetType().GetMethod(method, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.IsNotNull(m, $"{target.GetType().Name}.{method} is missing.");
        return m.Invoke(target, args);
    }

    static object Property(object target, string name)
    {
        var p = target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        Assert.IsNotNull(p, $"{target.GetType().Name}.{name} is missing.");
        return p.GetValue(target);
    }

    // A box at the origin with its five members, and a car parked square in it with its nose up the lane (+Y), so its
    // right-hand side is box +X and its left -X.
    sealed class Rig : IDisposable
    {
        public readonly GameObject BoxGo, CarGo;
        public readonly Component Box;
        public readonly Component[] Members = new Component[5];

        public Rig()
        {
            BoxGo = new GameObject("PitCrewBox");
            Box = BoxGo.AddComponent(Runtime("PitCrewBox"));
            CarGo = new GameObject("Car");
            CarGo.transform.SetPositionAndRotation(Vector3.zero, Quaternion.Euler(0f, 0f, 90f));
            for (int i = 0; i < 5; i++)
            {
                var go = new GameObject(i == 4 ? "Fueller" : "WheelMan");
                go.transform.SetParent(BoxGo.transform, false);
                Members[i] = go.AddComponent(Runtime("PitCrewMember"));
                var standby = new Vector3(4.8f, 2.4f - 1.2f * i, 0f);
                Invoke(Members[i], "Init", standby, standby, null, null, i == 4);
                Invoke(Box, "AddMember", Members[i]);
            }
        }

        public void Dispose()
        {
            UnityEngine.Object.DestroyImmediate(CarGo);
            UnityEngine.Object.DestroyImmediate(BoxGo);
        }
    }

    [Test]
    public void The_fuel_marker_is_at_the_car_s_left_rear()
    {
        using var rig = new Rig();
        Assert.IsFalse((bool)Property(rig.Box, "HasFuelStation"), "No stop on, so no marker.");
        Invoke(rig.Box, "BeginService", rig.CarGo.transform);

        Assert.IsTrue((bool)Property(rig.Box, "HasFuelStation"));
        var at = (Vector3)Property(rig.Box, "FuelStation");
        Assert.Less(at.x, -1f, "The marker is not on the car's left-hand side.");
        Assert.Less(at.y, -2f, "The marker is not behind the rear wheel.");

        // The same spot the fallback (no crew to ask) works out from the car alone, with the crew's measurements.
        float lng = (float)rig.Box.GetType().GetField("wheelLongitudinal").GetValue(rig.Box);
        float lat = (float)rig.Box.GetType().GetField("wheelLateral").GetValue(rig.Box);
        float behind = (float)rig.Box.GetType().GetField("fuellerBehind").GetValue(rig.Box);
        var leftRear = (Vector3)Runtime("PitFuelMan").GetMethod("LeftRear", BindingFlags.Public | BindingFlags.Static)
                                                     .Invoke(null, new object[] { rig.CarGo.transform, lng, lat, behind });
        Assert.AreEqual(at.x, leftRear.x, 0.01f);
        Assert.AreEqual(at.y, leftRear.y, 0.01f);

        Invoke(rig.Box, "EndService");
        Assert.IsFalse((bool)Property(rig.Box, "HasFuelStation"), "The marker outlived the stop.");
    }

    [Test]
    public void The_crew_s_fueller_stands_aside_while_the_player_has_the_can()
    {
        using var rig = new Rig();
        var fueller = rig.Members[4].gameObject;

        Invoke(rig.Box, "SetPlayerFueller", true);
        Assert.IsTrue((bool)Property(rig.Box, "PlayerFuels"));
        Assert.IsFalse(fueller.activeSelf, "Two fuel men at the car: the crew's own is still there.");
        for (int i = 0; i < 4; i++) Assert.IsTrue(rig.Members[i].gameObject.activeSelf, "A wheel man went with him.");

        var standby = (Vector3)Property(rig.Box, "FuellerStandby");
        Assert.AreEqual(4.8f, standby.x, 0.01f, "The player should start where the fueller waits on the wall.");
        Assert.AreEqual(2.4f - 4.8f, standby.y, 0.01f);

        Invoke(rig.Box, "SetPlayerFueller", false);
        Assert.IsTrue(fueller.activeSelf, "The crew's fueller never came back when the player gave the can back.");
    }
}
