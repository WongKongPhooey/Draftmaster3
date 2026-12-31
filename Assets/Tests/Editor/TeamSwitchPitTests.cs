using System;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

// Going to a team-mate's car does not get the one left behind out of anything (Josh, 2026-12-30): towed in, it serves its
// hold and its repair before the AI may have it, and a pit stop it was making is carried on and finished. The switch
// handed it to the AI on the spot, and it drove straight out of its box.
//
// Awake/OnEnable do not run in EditMode, so they are called here; Assembly-CSharp is reached by reflection.
public class TeamSwitchPitTests
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    static Type T(string name)
    {
        var type = Type.GetType(name + ", Assembly-CSharp");
        Assert.IsNotNull(type, name + " is missing from Assembly-CSharp.");
        return type;
    }

    static void Set(object target, string field, object value)
    {
        var f = target.GetType().GetField(field, Any);
        Assert.IsNotNull(f, target.GetType().Name + "." + field + " is gone.");
        f.SetValue(target, value);
    }

    static object Get(object target, string member)
    {
        var f = target.GetType().GetField(member, Any);
        if (f != null) return f.GetValue(target);
        var p = target.GetType().GetProperty(member, Any);
        Assert.IsNotNull(p, target.GetType().Name + "." + member + " is gone.");
        return p.GetValue(target);
    }

    static object Call(object target, string method, params object[] args)
    {
        var m = target.GetType().GetMethod(method, Any);
        Assert.IsNotNull(m, target.GetType().Name + "." + method + " is gone.");
        return m.Invoke(target, args);
    }

    static object Static(string type, string method, params object[] args)
    {
        var m = T(type).GetMethod(method, Any);
        Assert.IsNotNull(m, type + "." + method + " is gone.");
        return m.Invoke(null, args);
    }

    [SetUp]
    public void Green() => Static("RaceStart", "ResetToDefault");

    // ---- the tow ----

    [Test]
    public void ATowedCarLeftForATeamMates_StaysWithTheCrewUntilTheyAreDone()
    {
        var car = new GameObject("PlayerCar");
        var switcher = new GameObject("TeamSwitch").AddComponent(T("TeamSwitchController"));
        try
        {
            car.AddComponent<Rigidbody2D>().bodyType = RigidbodyType2D.Kinematic;
            var pvc = (Behaviour)car.AddComponent(T("PlayerVehicleController"));
            var spline = (Behaviour)car.AddComponent(T("SplineDriver"));
            pvc.enabled = spline.enabled = false;   // as PitLaneStart.TowToPits leaves it
            var crew = (Component)Static("PitCrewRepair", "Begin", pvc, true);
            Set(crew, "_towedAt", Time.time);   // a race's hold: with no session set up here it may read as practice, which has none
            Assert.IsTrue((bool)Static("PitCrewRepair", "HasCar", pvc), "just towed in: the crew's");

            Assert.IsTrue((bool)Call(switcher, "LeaveWithTowCrew", car), "the switch leaves it with them");
            Call(crew, "Update");
            Assert.IsFalse(pvc.enabled, "nobody drives it while it is held");
            Assert.IsFalse(spline.enabled, "nor does the AI");
            Assert.IsNotNull(car.GetComponent(T("ParkedCarPin")), "still pinned in its box");
            Assert.IsFalse((bool)Static("TeamSwitchController", "CanSwitchInto", car), "and there is no going back to it yet");

            GameObject given = null;
            Set(crew, "_leftTo", (Action<GameObject>)(go => given = go));
            Call(crew, "Update");
            Assert.IsNull(given, "not before the hold is served");
            Set(crew, "_towedAt", Time.time - 1000f);
            Call(crew, "Update");
            Assert.AreSame(car, given, "then it is handed on");
            Assert.IsFalse(pvc.enabled, "to the AI, not back to a player who has gone");
            Assert.IsTrue((bool)Static("TeamSwitchController", "CanSwitchInto", car), "and can be gone back to");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(car);
            UnityEngine.Object.DestroyImmediate(switcher.gameObject);
            T("PitCrewRepair").GetProperty("Active", Any).SetValue(null, null);
        }
    }

    [Test]
    public void AutoDoesNotTakeACarTheTowCrewHave()
    {
        var car = new GameObject("PlayerCar");
        var drive = new GameObject("Drive").AddComponent(T("DriveModeController"));
        try
        {
            car.AddComponent<Rigidbody2D>();
            var pvc = (Behaviour)car.AddComponent(T("PlayerVehicleController"));
            pvc.enabled = false;
            Set(drive, "playerCar", car);
            Set(drive, "_pvc", pvc);
            Static("PitCrewRepair", "Begin", pvc, true);
            Call(drive, "SetDriving", false);
            Assert.IsTrue((bool)Get(drive, "IsDriving"), "AUTO, or the headset, drove it out of its box");
            Assert.IsFalse(pvc.enabled);
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(car);
            UnityEngine.Object.DestroyImmediate(drive.gameObject);
            T("PitCrewRepair").GetProperty("Active", Any).SetValue(null, null);
        }
    }

    [Test]
    public void TheCrewsCanHaveTwoTowedCarsAtOnce()
    {
        var cars = new[] { new GameObject("PlayerCar"), new GameObject("TeamCar") };
        try
        {
            var pvcs = new Component[2];
            var jobs = new Component[2];
            for (int i = 0; i < 2; i++)
            {
                cars[i].AddComponent<Rigidbody2D>().bodyType = RigidbodyType2D.Kinematic;
                pvcs[i] = cars[i].AddComponent(T("PlayerVehicleController"));
                ((Behaviour)pvcs[i]).enabled = false;
                jobs[i] = (Component)Static("PitCrewRepair", "Begin", pvcs[i], true);
                Set(jobs[i], "_towedAt", Time.time);
                if (i == 0) Static("PitCrewRepair", "LeaveWithCrew", pvcs[0], (Action<GameObject>)(_ => { }));
            }
            Assert.IsTrue((bool)Static("PitCrewRepair", "HasCar", pvcs[0]), "the first was let go when the second came in");
            Assert.IsTrue((bool)Static("PitCrewRepair", "HasCar", pvcs[1]));
            Set(jobs[0], "_towedAt", Time.time - 1000f);
            Call(jobs[0], "Update");
            Assert.IsFalse((bool)Static("PitCrewRepair", "HasCar", pvcs[0]), "done with");
            Assert.IsTrue((bool)Static("PitCrewRepair", "Impounds", pvcs[1]), "and the other still held");
        }
        finally
        {
            foreach (var c in cars) UnityEngine.Object.DestroyImmediate(c);
            T("PitCrewRepair").GetProperty("Active", Any).SetValue(null, null);
        }
    }

    // ---- the team-mate's car ----

    [Test]
    public void StopsMadeByHandFollowTheSwitch()
    {
        var own = new GameObject("PlayerCar");
        var team = new GameObject("TeamCar");
        var drive = new GameObject("Drive").AddComponent(T("DriveModeController"));
        var service = new GameObject("PitService").AddComponent(T("PlayerPitService"));
        try
        {
            foreach (var c in new[] { own, team }) { c.AddComponent<Rigidbody2D>(); c.AddComponent(T("PlayerVehicleController")); }
            Call(drive, "OnEnable");
            Set(drive, "playerCar", own);
            Set(service, "playerCar", own.GetComponent(T("PlayerVehicleController")));
            Set(service, "_serviced", true);
            Call(service, "FollowTheSwitch");
            Assert.IsTrue((bool)Get(service, "_serviced"), "same car: nothing to do");
            Call(drive, "RetargetPlayerCar", team);
            Call(service, "FollowTheSwitch");
            Assert.AreSame(team.GetComponent(T("PlayerVehicleController")), Get(service, "playerCar"), "the crew are still waiting for the other car");
            Assert.IsFalse((bool)Get(service, "_serviced"), "that was the other car's stop");
        }
        finally
        {
            Call(drive, "OnDisable");
            foreach (var go in new[] { own, team, drive.gameObject, service.gameObject }) UnityEngine.Object.DestroyImmediate(go);
        }
    }

    // Josh, 2026-12-31: switched to a team-mate's car, turned Auto off, and the phone went to landscape with no pedals.
    // Those ask PlayerVehicleController.Human, which did not know a team car's own input driver was switched off.
    [Test]
    public void ATeamMatesCarTakenOffAuto_IsThePlayersToDrive()
    {
        var car = new GameObject("TeamCar");
        var drive = new GameObject("Drive").AddComponent(T("DriveModeController"));
        try
        {
            car.AddComponent<Rigidbody2D>();
            var pvc = (Behaviour)car.AddComponent(T("PlayerVehicleController"));
            var spline = (Behaviour)car.AddComponent(T("SplineDriver"));
            var input = (Behaviour)car.AddComponent(T("SplineInputDriver"));
            Set(pvc, "externalInput", true);
            Call(drive, "AdoptOnAuto", car);
            Assert.IsFalse((bool)Static("PlayerVehicleController", "IsHuman", pvc), "on Auto: the AI's");

            input.enabled = false;   // behind the safety car the spline places it, its input driver resting
            Assert.IsFalse((bool)Static("PlayerVehicleController", "IsHuman", pvc), "still the AI's under a caution");
            input.enabled = true;

            Call(drive, "SetDriving", true);
            Assert.IsTrue((bool)Get(drive, "IsDriving"));
            Assert.IsNotNull(car.GetComponent(T("SplineInputDriver")), "a team car keeps its own input driver");
            Assert.IsFalse(spline.enabled);
            Assert.IsTrue((bool)Static("PlayerVehicleController", "IsHuman", pvc), "off Auto, and nobody was driving it");
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(car);
            UnityEngine.Object.DestroyImmediate(drive.gameObject);
        }
    }

    // ---- the pit stop ----

    // `shortBy`: how far (m) short of its box the player leaves the car; 0 = stopped in it, with the crew on it.
    [TestCase("WatkinsGlen", 0f, false)]
    [TestCase("WatkinsGlen", 0f, true)]
    [TestCase("WatkinsGlen", 60f, false)]
    [TestCase("Daytona", 0f, false)]
    [TestCase("Daytona", 60f, false)]
    [TestCase("FortWorth", 0f, true)]
    public void AStopThePlayerLeaves_IsFinishedBeforeTheCarGoes(string trackId, float shortBy, bool tyresOn)
    {
        const float damage = 0.4f;
        const int box = 14;
        var pkg = (GameObject)PrefabUtility.InstantiatePrefab(
            AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Resources/TrackPackages/" + trackId + ".prefab"));
        var go = new GameObject("PlayerCar");
        var mesh = new Mesh();
        Component spline = null;
        try
        {
            var track = pkg.GetComponentInChildren(T("TrackBuilder"), true);
            var info = Resources.Load("Vehicles/Cup24");
            var collision = (Behaviour)go.AddComponent(T("VehicleCollision"));
            collision.enabled = false;   // only its size is read
            Set(collision, "halfExtents", new Vector2(1f, 2.4f));
            spline = go.AddComponent(T("SplineDriver"));
            Set(spline, "track", track);
            Set(spline, "vehicleInfo", info);
            Set(spline, "spriteFacesUp", false);
            Set(spline, "angleOffsetDeg", 180f);
            Set(spline, "usePitLane", true);
            Call(spline, "Awake");
            Call(spline, "OnEnable");
            Call(spline, "Start");

            float pitLen = (float)Get(spline, "PitLength"), park = (float)Get(track, "PitBoxLaneCenterLateral");
            var fit = Static("PitLane", "FitBoxes", track, pitLen, 40);
            Static("PitLane", "Configure", Get(fit, "exitGap"), Get(fit, "spacing"), 40, park);
            float myBox = (float)T("PitLane").GetMethod("BoxDistance", new[] { typeof(int), typeof(float) })
                                             .Invoke(null, new object[] { box, pitLen });

            // Where the player has it: in the box, or on its way down pit road.
            bool inBox = shortBy <= 0f;
            float mph = inBox ? 0f : 30f;
            Set(spline, "startDistance", myBox - shortBy);
            Set(spline, "speed", mph / 2.237f);
            Set(spline, "lateralOffset", inBox ? park : 0f);
            Call(spline, "PlaceAtStartDistance");

            var pvc = go.AddComponent(T("PlayerVehicleController"));
            foreach (var (f, v) in new (string, object)[] { ("vehicleInfo", info), ("track", track), ("spriteFacesUp", false),
                ("angleOffsetDeg", 180f), ("grassTrails", false), ("surfaceSpray", false), ("impactDebris", false) })
                Set(pvc, f, v);
            Call(pvc, "Start");
            var seed = T("PlayerVehicleController").GetMethod("SeedPose", new[] { typeof(Vector2), typeof(float), typeof(float) });
            Assert.IsNotNull(seed, "PlayerVehicleController.SeedPose(pos, heading, mps) is gone.");
            seed.Invoke(pvc, new object[] { (Vector2)go.transform.position, Get(spline, "CommandedHeadingDeg"), mph / 2.237f });

            var body = go.AddComponent(T("VehicleDamage"));
            var panels = new[] { Vector3.zero, Vector3.right, Vector3.up };   // bodywork to straighten: Repair does nothing without
            Set(body, "_mesh", mesh);
            mesh.vertices = panels;
            Set(body, "_base", panels);
            Set(body, "_current", panels.Clone());
            T("VehicleDamage").GetProperty("DamageLevel").GetSetMethod(true).Invoke(body, new object[] { damage });
            var pit = go.AddComponent(T("PitStopController"));
            Call(pit, "Awake");
            Call(pit, "Start");
            Set(pit, "forcedPit", false);
            Set(pit, "tyreStops", false);
            Set(pit, "boxOverride", box);

            // The switch: the AI has the car, and the stop with it.
            Assert.IsTrue((bool)Static("AIHandover", "ToAI", go, 1.5f, 2f));
            var input = go.GetComponent(T("SplineInputDriver"));
            Call(input, "Awake");
            Call(input, "OnEnable");
            Call(pit, "TakeOverOnPitRoad", inBox, tyresOn);

            float dt = Time.fixedDeltaTime, servedFor = 0f, worstOff = 0f, t = 0f, leftWith = float.NaN;
            var log = new StringBuilder();
            string was = "";
            for (; t < 90f && float.IsNaN(leftWith); t += dt)
            {
                Call(input, "FixedUpdate");
                Call(pvc, "FixedUpdate");
                Call(spline, "FixedUpdate");
                Call(pit, "FixedUpdate");
                string state = (string)Get(pit, "StateName");
                float d = (float)Get(spline, "CentreDistanceOnPit"), left = (float)Get(body, "DamageLevel");
                if (state != was) log.Append($" {t:0.0}s {state} at {d - myBox:0.0} m, damage {left:0.00};");
                was = state;
                if (state == "Servicing") { servedFor += dt; worstOff = Mathf.Max(worstOff, Mathf.Abs(d - myBox)); }
                if (d > myBox + 15f) leftWith = left;
            }
            Debug.Log($"[SwitchMidStop] {trackId} {shortBy:0} m short, tyres on {tyresOn}:{log} served {servedFor:0.0} s, " +
                      $"at most {worstOff:0.0} m off its box, gone at {t:0.0} s with damage {leftWith:0.00}");
            Assert.IsFalse(float.IsNaN(leftWith), "It never left its box." + log);
            Assert.AreEqual(0f, leftWith, 0.001f, "It drove off with the damage still on it." + log);
            Assert.Greater(servedFor, 3f, "No stop was made." + log);
            Assert.Less(worstOff, 2.5f, "Not serviced in its own box." + log);
        }
        finally
        {
            if (spline != null) Call(spline, "OnDisable");
            UnityEngine.Object.DestroyImmediate(go);
            UnityEngine.Object.DestroyImmediate(mesh);
            UnityEngine.Object.DestroyImmediate(pkg);
            Static("PitLane", "Clear");
            Static("RaceStart", "ResetToDefault");
        }
    }
}
