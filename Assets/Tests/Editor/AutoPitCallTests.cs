using System;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

// The player's car on Auto does not choose when it pits: DriveModeController fits it a PitStopController the first
// time Auto takes it in a race, in the player's box, with driverCallsStops set - it comes in for a stop the player
// booked on the PIT button and, unasked, only once the tank is completely dry. No damage, tyre or demo stops. A booked
// stop can be called off, even with the car already on its way in, until it turns in at the pit entry. The AI field's
// own pit brains keep racing on bent under green unless told otherwise.
//
// The runtime lives in Assembly-CSharp, which this assembly cannot reference, so it is reached by reflection (as
// RaceEndPitInTests). WantsPit is asked directly under green; the caution path needs a safety car and a track.
public class AutoPitCallTests
{
    static Type Runtime(string name)
    {
        var type = Type.GetType(name + ", Assembly-CSharp");
        Assert.IsNotNull(type, $"{name} is missing from Assembly-CSharp.");
        return type;
    }

    static string Source(string relative)
    {
        string path = Path.Combine(Application.dataPath, relative);
        Assert.IsTrue(File.Exists(path), $"{relative} has moved; this test is written against it.");
        return File.ReadAllText(path);
    }

    const BindingFlags Inst = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    // A car with a pit brain, bodywork bent to `damage` and a planned race tank holding `litres`, asked under green
    // whether it wants to pit. `engineBlown`: the car's engine has let go (PlayerVehicleController.EngineBlown).
    static bool WantsPitUnderGreen(float damage, Action<Type, Component> configure, float litres = 50f,
                                   bool engineBlown = false)
    {
        var pitType = Runtime("PitStopController");
        var damageType = Runtime("VehicleDamage");
        var fuelType = Runtime("FuelTank");
        var phaseProp = Runtime("RaceStart").GetProperty("Current", BindingFlags.Public | BindingFlags.Static);
        object before = phaseProp.GetValue(null);
        var go = new GameObject("Car");
        try
        {
            phaseProp.SetValue(null, Enum.Parse(phaseProp.PropertyType, "Green"));
            go.AddComponent(Runtime("SplineDriver"));
            var pit = go.AddComponent(pitType);
            pitType.GetField("forcedPit").SetValue(pit, false);   // the demo stop is not what is under test
            configure(pitType, pit);

            var body = go.AddComponent(damageType);
            damageType.GetProperty("DamageLevel").GetSetMethod(true).Invoke(body, new object[] { damage });
            var fuel = go.AddComponent(fuelType);
            fuelType.GetMethod("PlanForRace").Invoke(fuel, new object[] { 100, 4000f });
            fuelType.GetField("fuelLitres").SetValue(fuel, litres);
            pitType.GetField("_spline", Inst).SetValue(pit, go.GetComponent(Runtime("SplineDriver")));
            pitType.GetField("_bodywork", Inst).SetValue(pit, body);
            pitType.GetField("_fuel", Inst).SetValue(pit, fuel);
            if (engineBlown)
            {
                var carType = Runtime("PlayerVehicleController");
                var car = go.AddComponent(carType);
                carType.GetProperty("EngineBlown").GetSetMethod(true).Invoke(car, new object[] { true });
                pitType.GetField("_car", Inst).SetValue(pit, car);
            }

            return (bool)pitType.GetMethod("WantsPit", Inst).Invoke(pit, null);
        }
        finally
        {
            phaseProp.SetValue(null, before);
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    static readonly Action<Type, Component> AutoCar = (t, c) =>
    {
        t.GetField("tyreStops").SetValue(c, false);
        t.GetField("driverCallsStops").SetValue(c, true);
    };

    [Test]
    public void Field_RacesOnBentUnderGreen_ByDefault()
    {
        Assert.IsFalse(WantsPitUnderGreen(0.5f, (t, c) => { }),
            "The AI field is repaired at a caution, not sent in under green: greenRepairDamage defaults to off.");
    }

    [Test]
    public void AutoCar_NeverChoosesAStop_ShortOfADryTank()
    {
        Action<Type, Component> bentAndCalling = (t, c) =>
        {
            AutoCar(t, c);
            t.GetField("greenRepairDamage").SetValue(c, 0.15f);   // even set, the player calls the stops
        };
        Assert.IsFalse(WantsPitUnderGreen(0.6f, bentAndCalling), "Badly bent: still the player's call.");
        Assert.IsFalse(WantsPitUnderGreen(0f, AutoCar, litres: 0.5f), "Nearly dry is not dry: still the player's call.");
        Assert.IsTrue(WantsPitUnderGreen(0f, AutoCar, litres: 0f), "Completely dry: Auto brings it in.");
    }

    // The engine has quit - dry, or blown - and the car can only coast: Auto brings it in unasked (the PIT call).
    [Test]
    public void AutoCar_ComesIn_WhenTheEngineBlows()
    {
        Assert.IsTrue(WantsPitUnderGreen(0f, AutoCar, engineBlown: true), "Engine blown: Auto brings it in.");
        Assert.IsFalse(WantsPitUnderGreen(0f, (t, c) => { }, engineBlown: true),
            "The AI field's own pit brain is not what decides a blown engine (AIRetirement breaks it down).");
    }

    // Leader on the last lap of a known-length race: no stop, a dead engine's included.
    [TestCase(0.5f, false)]
    [TestCase(0.85f, false)]
    [TestCase(0.95f, true)]
    public void LastLapOfRace_HoldsOffTheDeadEngineStop(float progress, bool lastLap)
    {
        var directorType = Runtime("RaceDirector");
        var instanceProp = directorType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
        object before = instanceProp.GetValue(null);
        var go = new GameObject("RaceDirector");
        try
        {
            var director = go.AddComponent(directorType);
            directorType.GetField("raceLaps").SetValue(director, 10);
            var phase = directorType.GetField("_phase", Inst);
            phase.SetValue(director, Enum.Parse(phase.FieldType, "Racing"));
            directorType.GetProperty("RaceProgress01").GetSetMethod(true).Invoke(director, new object[] { progress });
            instanceProp.GetSetMethod(true).Invoke(null, new object[] { director });

            var pitType = Runtime("PitStopController");
            Assert.AreEqual(lastLap, (bool)pitType.GetProperty("LastLapOfRace").GetValue(null));
            Assert.AreEqual(!lastLap, WantsPitUnderGreen(0f, AutoCar, litres: 0f), "Dry tank.");
            Assert.AreEqual(!lastLap, WantsPitUnderGreen(0f, AutoCar, engineBlown: true), "Blown engine.");
        }
        finally
        {
            instanceProp.GetSetMethod(true).Invoke(null, new object[] { before });
            UnityEngine.Object.DestroyImmediate(go);
        }
    }

    // In the seat, the dead engine presses PIT for the player (once, not on the last lap), and the stop changes a blown
    // engine so the car can leave its box.
    [Test]
    public void DeadEngine_PressesPit_AndTheStopChangesABlownEngine()
    {
        string drive = Source("Scripts/DriveModeController.cs");
        StringAssert.Contains("UpdateDeadEnginePitCall();", drive, "The dead-engine PIT call must run every frame.");
        StringAssert.Contains("_pvc.FuelDry || _pvc.EngineBlown", drive, "Dry or blown both press PIT.");
        StringAssert.Contains("PitStopController.LastLapOfRace", drive, "Not on the last lap.");
        StringAssert.Contains("_car.RepairEngine();", Source("Scripts/AI/PitStopController.cs"),
            "A blown engine brought in must be changed at the stop, or the car never leaves its box.");
    }

    // A badly damaged car pits before it takes a caution's restart - any AI car, but never the player's on Auto.
    [TestCase(0f, false, false)]
    [TestCase(0.05f, false, false)]
    [TestCase(0.25f, false, true)]
    [TestCase(1f, false, true)]
    [TestCase(1f, true, false)]
    public void ADamagedCar_MustPitBeforeTheRestart(float damage, bool playerCalls, bool must)
    {
        var pitType = Runtime("PitStopController");
        var damageType = Runtime("VehicleDamage");
        var go = new GameObject("Car");
        try
        {
            go.AddComponent(Runtime("SplineDriver"));
            var pit = go.AddComponent(pitType);
            if (playerCalls) AutoCar(pitType, pit);
            var body = go.AddComponent(damageType);
            damageType.GetProperty("DamageLevel").GetSetMethod(true).Invoke(body, new object[] { damage });
            pitType.GetField("_bodywork", Inst).SetValue(pit, body);
            Assert.AreEqual(must, (bool)pitType.GetProperty("MustPitBeforeRestart").GetValue(pit));
        }
        finally { UnityEngine.Object.DestroyImmediate(go); }
    }

    [Test]
    public void AutoCar_ComesIn_WhenThePlayerBooksIt()
    {
        Action<Type, Component> booked = (t, c) =>
        {
            AutoCar(t, c);
            t.GetMethod("RequestStop").Invoke(c, null);
        };
        Assert.IsTrue(WantsPitUnderGreen(0f, booked), "The PIT button booked it: in.");
    }

    [Test]
    public void ABookedStop_CanBeCalledOff_UntilTheCarTurnsIn()
    {
        var pitType = Runtime("PitStopController");
        var splineType = Runtime("SplineDriver");
        var stateType = pitType.GetNestedType("State", BindingFlags.NonPublic);
        var go = new GameObject("Car");
        try
        {
            var spline = go.AddComponent(splineType);
            var pit = go.AddComponent(pitType);
            pitType.GetField("_spline", Inst).SetValue(pit, spline);
            var stateField = pitType.GetField("_state", Inst);
            bool Pitting() => (bool)pitType.GetProperty("IsPitting").GetValue(pit);
            bool Cancellable() => (bool)pitType.GetProperty("StopCancellable").GetValue(pit);

            // Booked, not yet acted on.
            pitType.GetMethod("RequestStop").Invoke(pit, null);
            Assert.IsTrue(Cancellable());
            pitType.GetMethod("CancelStop").Invoke(pit, null);
            Assert.IsFalse((bool)pitType.GetProperty("StopRequested").GetValue(pit), "The booking is dropped.");

            // On the run in to the pit entry, still out on the circuit.
            stateField.SetValue(pit, Enum.Parse(stateType, "HeadingToPit"));
            Assert.IsTrue(Cancellable(), "On its way in but not turned in: it can still be called off.");
            Assert.IsFalse((bool)pitType.GetProperty("TurnedIn").GetValue(pit));
            pitType.GetMethod("CancelStop").Invoke(pit, null);
            Assert.IsFalse(Pitting(), "Called off on the run in: the car races on.");

            // Turned in at the pit entry: the stop is made.
            stateField.SetValue(pit, Enum.Parse(stateType, "HeadingToPit"));
            splineType.GetField("usePitLane").SetValue(spline, true);
            Assert.IsFalse(Cancellable(), "Committed to the pit lane: too late to call it off.");
            Assert.IsTrue((bool)pitType.GetProperty("TurnedIn").GetValue(pit), "The PIT button goes down once turned in.");
            pitType.GetMethod("CancelStop").Invoke(pit, null);
            Assert.IsTrue(Pitting(), "Turned in: the stop goes ahead.");
        }
        finally { UnityEngine.Object.DestroyImmediate(go); }
    }

    [Test]
    public void FreshPitBrain_IsNotRunningAStop_AndReleaseIsANoOp()
    {
        var pitType = Runtime("PitStopController");
        var go = new GameObject("Car");
        try
        {
            go.AddComponent(Runtime("SplineDriver"));
            var pit = go.AddComponent(pitType);
            Assert.IsFalse((bool)pitType.GetProperty("RunningServiceStop").GetValue(pit),
                "A racing car is not making a stop, so PlayerPitService must not stand aside for it.");
            pitType.GetMethod("ReleaseForHuman").Invoke(pit, null);
            Assert.IsFalse((bool)pitType.GetProperty("IsPitting").GetValue(pit), "Releasing a racing car leaves it racing.");
        }
        finally { UnityEngine.Object.DestroyImmediate(go); }
    }

    // Taking the wheel - on the run in, or once a stop is done and the car is back racing - leaves nothing of the caution
    // rules behind to refuse the next press of PIT.
    [TestCase("HeadingToPit")]
    [TestCase("Racing")]
    public void TakingTheCarBack_ForgetsTheStopCountedAgainstTheCaution(string state)
    {
        var pitType = Runtime("PitStopController");
        var go = new GameObject("Car");
        try
        {
            var spline = go.AddComponent(Runtime("SplineDriver"));
            var pit = go.AddComponent(pitType);
            pitType.GetField("_spline", Inst).SetValue(pit, spline);
            var stateField = pitType.GetField("_state", Inst);
            stateField.SetValue(pit, Enum.Parse(stateField.FieldType, state));
            var gate = (Draftmaster.Sim.CautionPitGate)pitType.GetField("_cautionGate", Inst).GetValue(pit);
            gate.CommittedToStop(true);
            pitType.GetMethod("ReleaseForHuman").Invoke(pit, null);
            Assert.IsFalse(gate.StopMadeThisCaution);
            Assert.IsFalse((bool)pitType.GetProperty("IsPitting").GetValue(pit));
        }
        finally { UnityEngine.Object.DestroyImmediate(go); }
    }

    [Test]
    public void Auto_FitsThePlayerCalledPitBrain_AndHandsBackCleanly()
    {
        string drive = Source("Scripts/DriveModeController.cs");
        StringAssert.Contains("EnsureAutoPitBrain();", drive, "EnterAuto must give the player's car a pit brain.");
        StringAssert.Contains("pit.driverCallsStops = true;", drive, "Auto must not choose the player's stops.");
        StringAssert.Contains("pit.tyreStops = false;", drive, "No tyre strategy on the player's car.");
        StringAssert.Contains("pit.forcedPit = false;", drive, "No demo stop for the player's car.");
        StringAssert.Contains("pit.boxOverride = PitLane.ReservedBox;", drive, "The player's car stops in the player's box.");
        StringAssert.Contains("pit.ReleaseForHuman();", drive, "Taking the car back mid-stop must drop the stop.");
        StringAssert.Contains("RunningServiceStop", Source("Scripts/OnFoot/PlayerPitService.cs"),
            "PlayerPitService must not service the car a second time while Auto runs the stop.");
    }
}
