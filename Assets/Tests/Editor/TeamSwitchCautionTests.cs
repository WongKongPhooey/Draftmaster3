using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

// EditMode coverage for switching into a team car under a caution (TeamSwitchController):
//  - the TEAM buttons are live under a caution as under green, not before the green;
//  - never into a car still caught up in a crash (CautionWatch: spinning, sliding, stopped on the road);
//  - a team car behind the safety car - kinematic, its FormationController placing it and its input driver off - is
//    the AI's, so the switch adopts it on Auto as it stands rather than waking its dynamic model under its brain;
//  - the human taking a team car's wheel switches its formation brain off (AIHandover.ToHuman), or the next caution
//    turned their car kinematic under them.
//
// Awake/OnEnable do not run in EditMode, so each car is a bare GameObject with the components the checks read.
// TeamSwitchController and the rest live in Assembly-CSharp, which an asmdef can't reference: reached by reflection.
public class TeamSwitchCautionTests
{
    static System.Type T(string name) => System.Type.GetType(name + ", Assembly-CSharp");
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;

    readonly List<GameObject> _made = new();
    object _phaseBefore;

    [SetUp]
    public void SetUp() => _phaseBefore = PhaseProp.GetValue(null);

    [TearDown]
    public void TearDown()
    {
        PhaseProp.SetValue(null, _phaseBefore);
        T("CautionWatch").GetProperty("Instance", Any).SetValue(null, null);
        foreach (var go in _made) if (go != null) Object.DestroyImmediate(go);
        _made.Clear();
    }

    static PropertyInfo PhaseProp => T("RaceStart").GetProperty("Current", Any);
    static void SetPhase(string phase) => PhaseProp.SetValue(null, System.Enum.Parse(T("RaceStart").GetNestedType("Phase"), phase));

    static bool CanSwitchInto(GameObject car) =>
        (bool)T("TeamSwitchController").GetMethod("CanSwitchInto", Any).Invoke(null, new object[] { car });
    static bool AIDriving(GameObject car) =>
        (bool)T("TeamSwitchController").GetMethod("AIDriving", Any).Invoke(null, new object[] { car });

    GameObject Car(string name)
    {
        var go = new GameObject(name);
        _made.Add(go);
        go.AddComponent(T("SplineDriver"));
        return go;
    }

    void Wrecking(GameObject car)
    {
        var watchGo = new GameObject("CautionWatch");
        _made.Add(watchGo);
        var watch = watchGo.AddComponent(T("CautionWatch"));
        T("CautionWatch").GetProperty("Instance", Any).SetValue(null, watch);
        var wrecking = (HashSet<Transform>)T("CautionWatch").GetField("_wrecking", Any).GetValue(watch);
        wrecking.Add(car.transform);
    }

    [Test]
    public void ATeamCarCanBeTakenOverUnderACautionAsUnderGreen()
    {
        var car = Car("Teammate");
        SetPhase("Green");
        Assert.IsTrue(CanSwitchInto(car), "under green");
        SetPhase("Caution");
        Assert.IsTrue(CanSwitchInto(car), "under a caution");
    }

    [Test]
    public void NotBeforeTheGreen()
    {
        var car = Car("Teammate");
        SetPhase("Formation");
        Assert.IsFalse(CanSwitchInto(car), "on the formation lap");
        SetPhase("PreGrid");
        Assert.IsFalse(CanSwitchInto(car), "on the grid");
    }

    [Test]
    public void NotIntoACarStillCaughtUpInTheCrash()
    {
        var wrecked = Car("Wrecked");
        var clean = Car("Clean");
        Wrecking(wrecked);
        SetPhase("Caution");
        Assert.IsFalse(CanSwitchInto(wrecked), "the car in the crash, under the caution");
        Assert.IsTrue(CanSwitchInto(clean), "a team car clear of it");
        SetPhase("Green");
        Assert.IsFalse(CanSwitchInto(wrecked), "the car in the crash, before the yellow is out");
    }

    [Test]
    public void ATeamCarBehindTheSafetyCarIsTheAIs()
    {
        var car = Car("Teammate");
        var input = (Behaviour)car.AddComponent(T("SplineInputDriver"));
        var formation = (Behaviour)car.AddComponent(T("FormationController"));
        input.enabled = false;   // kinematic behind the safety car
        Assert.IsTrue(AIDriving(car), "placed by its formation brain, input driver off");

        formation.enabled = false;
        Assert.IsFalse(AIDriving(car), "no brain driving it");

        input.enabled = true;
        Assert.IsTrue(AIDriving(car), "racing on its input driver");

        ((Behaviour)car.GetComponent(T("SplineDriver"))).enabled = false;
        Assert.IsFalse(AIDriving(car), "its spline brain off: the human's");
    }

    [Test]
    public void TheHumanTakingATeamCarSwitchesItsFormationBrainOff()
    {
        var car = Car("Teammate");
        car.AddComponent(T("PlayerVehicleController"));
        var formation = (Behaviour)car.AddComponent(T("FormationController"));
        Assert.IsTrue(formation.enabled);

        T("AIHandover").GetMethod("ToHuman", Any).Invoke(null, new object[] { car });

        Assert.IsFalse(formation.enabled, "left on, the next caution turns the human's car kinematic under them");
        Assert.IsFalse(((Behaviour)car.GetComponent(T("SplineDriver"))).enabled, "the spline brain is off too");
    }
}
