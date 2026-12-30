using System.Reflection;
using NUnit.Framework;
using UnityEngine;

// EditMode coverage for FormationSkip.Offered — when the "skip the pace lap" / "skip the caution" prompt is up
// (and, since a skip in progress stops the moment it isn't, when fast-forwarding ends).
//
// FormationSkip and RaceStart live in Assembly-CSharp, which an asmdef can't reference, so they're reached by
// reflection.
public class FormationSkipTests
{
    static System.Type T(string name) => System.Type.GetType(name + ", Assembly-CSharp");

    static object Phase(string name) => System.Enum.Parse(T("RaceStart+Phase") ?? T("RaceStart").GetNestedType("Phase"), name);

    static bool Offered(bool multiplayer = false, string phase = "Formation", bool greenNear = false, bool auto = true,
                        bool onFoot = false, bool leaderCaught = false, bool crossedLine = false,
                        bool finished = false, bool onPitRoad = false, bool broadcasting = false) =>
        (bool)T("FormationSkip").GetMethod("Offered")
            .Invoke(null, new object[] { multiplayer, Phase(phase), greenNear, auto, onFoot, leaderCaught, crossedLine,
                                         finished, onPitRoad, broadcasting });

    [Test]
    public void OfferedOnThePaceLapWithTheCarOnAuto()
    {
        Assert.IsTrue(Offered());
    }

    [Test]
    public void NotOfferedWhileThePlayerIsDriving()
    {
        Assert.IsFalse(Offered(auto: false), "the skip is an Auto-only option");
    }

    [Test]
    public void EndsOnceTheGreenIsNear()
    {
        Assert.IsFalse(Offered(greenNear: true), "skipping ran on into the green");
    }

    [Test]
    public void NeverUnderGreenOrBeforeThePaceLap()
    {
        Assert.IsFalse(Offered(phase: "PreGrid"), "offered before the pace lap had begun");
        Assert.IsFalse(Offered(phase: "Green"), "offered in the race");
        Assert.IsFalse(Offered(phase: "Green", leaderCaught: true, crossedLine: true), "offered in the race");
    }

    [Test]
    public void NotInMultiplayerOrOnFoot()
    {
        Assert.IsFalse(Offered(multiplayer: true), "a co-op guest can't be fast-forwarded by the host's clock");
        Assert.IsFalse(Offered(onFoot: true), "offered with the player out of the car");
    }

    // ---- caution laps behind the safety car

    [Test]
    public void OfferedUnderACautionOnceTheLeaderIsCaughtAndThePlayerHasCrossedTheLine()
    {
        Assert.IsTrue(Offered(phase: "Caution", leaderCaught: true, crossedLine: true));
    }

    [Test]
    public void NotUnderACautionWhileTheSafetyCarIsStillPickingUpTheLeader()
    {
        Assert.IsFalse(Offered(phase: "Caution", leaderCaught: false, crossedLine: true),
            "offered before the leader had caught the safety car");
    }

    [Test]
    public void NotUnderACautionUntilThePlayerHasCrossedTheLine()
    {
        Assert.IsFalse(Offered(phase: "Caution", leaderCaught: true, crossedLine: false),
            "offered before the player had crossed the line under the caution");
        Assert.IsFalse(Offered(phase: "Caution"), "offered as the caution came out");
    }

    [Test]
    public void CautionSkipEndsNearTheRestartOrWhenThePlayerDrives()
    {
        Assert.IsFalse(Offered(phase: "Caution", leaderCaught: true, crossedLine: true, greenNear: true),
            "skipping ran on into the restart");
        Assert.IsFalse(Offered(phase: "Caution", leaderCaught: true, crossedLine: true, auto: false),
            "the caution skip is an Auto-only option");
        Assert.IsFalse(Offered(phase: "Caution", leaderCaught: true, crossedLine: true, multiplayer: true),
            "a co-op guest can't be fast-forwarded by the host's clock");
        Assert.IsFalse(Offered(phase: "Caution", leaderCaught: true, crossedLine: true, onFoot: true),
            "offered with the player out of the car");
    }

    [Test]
    public void CautionSkipEndsWhenThePlayerTakesTheChequer()
    {
        Assert.IsFalse(Offered(phase: "Caution", leaderCaught: true, crossedLine: true, finished: true),
            "a race that ended under caution kept fast-forwarding past the player's finish");
    }

    // A stop under the caution is the player's to watch: the skip stops as the car turns onto pit road, and is on
    // offer again once it is back out. The formation lap, which starts in the pit lane, is not held to it.
    [Test]
    public void TheCautionSkipStopsOnPitRoad()
    {
        Assert.IsTrue(Offered(phase: "Caution", leaderCaught: true, crossedLine: true));
        Assert.IsFalse(Offered(phase: "Caution", leaderCaught: true, crossedLine: true, onPitRoad: true),
                       "the caution skip ran on down pit road");
        Assert.IsTrue(Offered(onPitRoad: true), "the pace lap skip was held up in the pit lane");
    }

    // Broadcast mode replays the wreck under the caution, so the skip is put away. The pace lap's stays.
    [Test]
    public void TheCautionSkipIsNotOfferedInBroadcastMode()
    {
        Assert.IsTrue(Offered(phase: "Caution", leaderCaught: true, crossedLine: true));
        Assert.IsFalse(Offered(phase: "Caution", leaderCaught: true, crossedLine: true, broadcasting: true),
                       "the caution skip was on offer over the broadcast");
        Assert.IsTrue(Offered(broadcasting: true), "the pace lap skip went with it");
    }

    // Back from the broadcast (or out of a stop PIT made for them) a player who had been driving has Auto off and the AI
    // still driving until they tap a pedal: the skip was missing for as long as they did not.
    [Test]
    public void OfferedWhileTheAIWaitsForThePedalTap()
    {
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        var phase = T("RaceStart").GetProperty("Current", Any);
        var current = T("DriveModeController").GetProperty("Current", Any);
        object phaseBefore = phase.GetValue(null), currentBefore = current.GetValue(null);
        var go = new GameObject("FormationSkipTest");
        try
        {
            var drive = go.AddComponent(T("DriveModeController"));
            var skip = go.AddComponent(T("FormationSkip"));
            current.SetValue(null, drive);
            phase.SetValue(null, Phase("Formation"));
            bool OfferedNow() => (bool)T("FormationSkip").GetMethod("OfferedNow", Any).Invoke(skip, null);

            T("DriveModeController").GetField("_driving", Any).SetValue(drive, true);
            Assert.IsFalse(OfferedNow(), "offered with the player at the wheel");

            T("DriveModeController").GetField("_driving", Any).SetValue(drive, false);
            Assert.IsTrue(OfferedNow(), "not offered on Auto");

            var handBack = T("DriveModeController").GetField("_handBack", Any).GetValue(drive);
            handBack.GetType().GetMethod("Arm").Invoke(handBack, new object[] { 0f, 0f });
            Assert.IsTrue(OfferedNow(), "not offered while the AI waits for the pedal tap");
        }
        finally
        {
            phase.SetValue(null, phaseBefore);
            current.SetValue(null, currentBefore);
            Object.DestroyImmediate(go);
        }
    }

    // Off the crew chief's headset behind the safety car, a player who had been driving was given the wheel outright and
    // the skip went with it. The AI keeps the car until the pedal tap, as after the broadcast; under green it is theirs
    // at once.
    [TestCase("Formation", true)]
    [TestCase("Caution", true)]
    [TestCase("Green", false)]
    public void ComingOffTheHeadsetLeavesTheCarWithTheAIBehindTheSafetyCar(string phaseName, bool aiKeepsTheCar)
    {
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
        var phase = T("RaceStart").GetProperty("Current", Any);
        object phaseBefore = phase.GetValue(null);
        var go = new GameObject("HeadsetHandBackTest");
        try
        {
            var driveType = T("DriveModeController");
            var chiefType = T("CrewChiefController");
            var drive = go.AddComponent(driveType);
            var chief = go.AddComponent(chiefType);
            driveType.GetField("_driving", Any).SetValue(drive, false);
            chiefType.GetField("driveMode", Any).SetValue(chief, drive);
            chiefType.GetField("_active", Any).SetValue(chief, true);
            chiefType.GetField("_wasDriving", Any).SetValue(chief, true);
            phase.SetValue(null, Phase(phaseName));

            chiefType.GetMethod("Exit", Any, null, new[] { typeof(bool) }, null).Invoke(chief, new object[] { true });

            Assert.AreEqual(!aiKeepsTheCar, (bool)driveType.GetProperty("IsDriving").GetValue(drive));
            Assert.AreEqual(aiKeepsTheCar, (bool)driveType.GetProperty("HandBackPending").GetValue(drive));
        }
        finally
        {
            phase.SetValue(null, phaseBefore);
            Object.DestroyImmediate(go);
        }
    }
}
