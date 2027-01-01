using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using UnityEngine;

// The player's local yellow at Watkins Glen (CautionWatch.CautionAhead): a crash up the road puts it out as it happens,
// whether or not the crashed car ever comes to a stop. Josh, 2027-01-01: the localised yellow had gone. A crashed AI car
// now brakes, then drives itself round at up to 11 mph, so it was "stopped" (8 mph) late or not at all: in this spin 3.6 s
// after it, with the player 30 m short of the wreck.
public class WatkinsGlenLocalYellowTests
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    static System.Type T(string name) => System.Type.GetType(name + ", Assembly-CSharp", true);
    static object Get(object o, string prop) => o.GetType().GetProperty(prop, All).GetValue(o);
    static void SetField(object o, string field, object value) => o.GetType().GetField(field, All).SetValue(o, value);

    [Test]
    public void ACarSpinningUpTheRoadPutsTheYellowOut()
    {
        const float PlayerAt = 1250f, CrashAt = 1500f;
        var h = new AutoPlayerFlagSimTests { TrackId = "WatkinsGlen" };
        var random = Random.state;
        var trackerGo = new GameObject("RacePositionTracker");
        var watchGo = new GameObject("CautionWatch (player flag)");
        var instance = T("RacePositionTracker").GetProperty("Instance", All);
        try
        {
            var sim = h.Build(false, 1, 0);
            h.RunFormation(sim, 0.1f);
            h.Green(sim);
            h.Run(sim, 14f, null, null);   // the start's own rules are over

            var player = sim.cars[sim.playerIndex];
            var crasher = sim.cars.Find(c => c != player);
            Place(player, PlayerAt, 110f);
            Place(crasher, CrashAt, 110f);

            // A watch of its own, with a running order to read. The sim's watch has none, and no player's flag.
            var tracker = trackerGo.AddComponent(T("RacePositionTracker"));
            SetField(tracker, "track", player.spline.GetType().GetField("track", All).GetValue(player.spline));
            SetField(tracker, "_len", (float)Get(player.spline, "TrackLength"));
            var entries = (IList)tracker.GetType().GetField("_entries", All).GetValue(tracker);
            var entryOf = new Dictionary<AutoPlayerFlagSimTests.Car, object>();
            foreach (var c in sim.cars)
            {
                var e = System.Activator.CreateInstance(T("RacePositionTracker").GetNestedType("Entry"));
                SetField(e, "tf", c.spline.transform);
                SetField(e, "spline", c.spline);
                SetField(e, "isPlayer", c == player);
                entries.Add(e);
                entryOf[c] = e;
            }
            var watch = watchGo.AddComponent(T("CautionWatch"));

            bool Flag()
            {
                h.Run(sim, Time.fixedDeltaTime, null, null);
                foreach (var kv in entryOf)
                {
                    SetField(kv.Value, "trackDistance", (float)Get(kv.Key.spline, "DistanceOnTrack"));
                    SetField(kv.Value, "speedMps", (float)Get(kv.Key.pvc, "SpeedMps"));
                }
                var was = instance.GetValue(null);
                instance.GetSetMethod(true).Invoke(null, new object[] { tracker });
                try { watch.GetType().GetMethod("Tick").Invoke(watch, new object[] { sim.clock }); }
                finally { instance.GetSetMethod(true).Invoke(null, new[] { was }); }
                return (bool)Get(watch, "CautionAhead");
            }

            int second = Mathf.RoundToInt(1f / Time.fixedDeltaTime);
            for (int s = 0; s < second; s++)
                Assert.IsFalse(Flag(), $"a yellow with nobody crashed, {s * Time.fixedDeltaTime:0.00} s in");

            // Knocked sideways where it is, at the speed it is doing.
            var tf = crasher.spline.transform;
            float mps = (float)Get(crasher.pvc, "SpeedMps"), heading = (float)Get(crasher.pvc, "HeadingDeg");
            Seed(crasher, tf.position, heading + 90f, mps);

            float firstAt = -1f, lastAt = -1f, slowest = float.MaxValue, stoppedAt = -1f;
            var log = new StringBuilder();
            for (int s = 0; s < 30 * second; s++)
            {
                float t = s * Time.fixedDeltaTime;
                bool up = Flag();
                float mph = (float)Get(crasher.pvc, "SpeedMps") * 2.237f;
                slowest = Mathf.Min(slowest, mph);
                if (up && firstAt < 0f) firstAt = t;
                if (up) lastAt = t;
                if (stoppedAt < 0f && ((ICollection)Get(watch, "Incidents")).Count > 0) stoppedAt = t;
                if (s % second == 0) log.Append($"\n  t{t:0} crashed car d{Get(crasher.spline, "DistanceOnTrack"):0} {mph:0} mph, player d{Get(player.spline, "DistanceOnTrack"):0}, yellow {up}");
            }
            string report = $"[WGYellow] out at {firstAt:0.00} s, last seen {lastAt:0.0} s; slowest {slowest:0.0} mph, counted as stopped at {stoppedAt:0.0} s (-1 = never){log}";
            Debug.Log(report);
            Assert.That(firstAt, Is.InRange(0f, 0.25f), "the yellow comes out as the car spins\n" + report);
            Assert.Less(lastAt, 25f, "and goes in once the player is past it or it is racing again\n" + report);
        }
        finally
        {
            Object.DestroyImmediate(watchGo);
            Object.DestroyImmediate(trackerGo);
            h.Despawn();
            Random.state = random;
        }
    }

    static void Place(AutoPlayerFlagSimTests.Car c, float distance, float mph)
    {
        var type = c.spline.GetType();
        SetField(c.spline, "startDistance", distance);
        SetField(c.spline, "speed", mph / 2.237f);
        SetField(c.spline, "lateralOffset", 0f);
        SetField(c.spline, "tacticalLateralOffset", 0f);
        type.GetMethod("ClearMerge", All).Invoke(c.spline, null);
        c.racing.GetType().GetMethod("TakeLateral").Invoke(c.racing, new object[] { 0f });
        type.GetMethod("PlaceAtStartDistance").Invoke(c.spline, null);
        Seed(c, c.spline.transform.position, (float)type.GetProperty("CommandedHeadingDeg").GetValue(c.spline), mph / 2.237f);
    }

    static void Seed(AutoPlayerFlagSimTests.Car c, Vector2 at, float headingDeg, float mps) =>
        c.pvc.GetType().GetMethod("SeedPose", new[] { typeof(Vector2), typeof(float), typeof(float) })
            .Invoke(c.pvc, new object[] { at, headingDeg, mps });
}
