using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

// The free pass driven for real: a whole caution on the game's own running order, caution and safety car
// (RacePositionTracker, FullCourseCaution, SafetyCar, FormationController), with one car a lap down in the middle of the
// pack. Nothing is added to its lap count: once the safety car has the leader it goes by the cars in front of it and the
// safety car on the outside, drives on round at racing speed, and is on the back of the field, on the lead lap, for the
// green - and nobody touches anybody.
public class FreePassSimTests
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    [TestCase("FortWorth", 24, 12)]
    [TestCase("Daytona", 24, 12)]
    [TestCase("FortWorth", 40, 36)]
    [TestCase("Martinsville", 24, 12, Explicit = true, Reason = "Not a finished track. Worth a run by hand after a change here: a short lap shows up what the long ones hide.")]
    public void TheFreePassDrivesItsLapBackAndIsOnTheBackOfTheFieldForTheGreen(string track, int field, int lappedSlot)
    {
        var h = new FormationLapSimTests();
        Type trackerType = T("RacePositionTracker"), lineup = T("CautionLineup");
        var contacts = new List<string>();
        string story = "";
        float greenAt = -1f, wavedAt = -1f, byAt = -1f, backAt = -1f, topMph = 0f;
        float lapsDownAtFlag = 0f, lapsDownAtGreen = 99f, drivenLaps = 0f, countedLaps = 0f, toLastCar = -1f;
        bool lastInLine = false;
        try
        {
            Assert.IsTrue(h.Run(track, field).wentGreen, "never went green");
            Type splineType = T("SplineDriver"), fcType = T("FormationController"), directorType = T("FormationDirector");
            var cars = h._lastCars;
            int n = cars.Count;
            var sc = cars[0].GetComponent("SafetyCar");
            var scStep = Step(sc);
            var director = (Component)directorType.GetProperty("Instance").GetValue(null);
            var directorStep = Step(director);
            var laneStep = Step(Find(h, T("OvalLaneDirector")));
            var splineSteps = cars.ConvertAll(c => Step(c));
            var fcSteps = new List<Action>();
            foreach (var c in cars) { var fc = c.GetComponent(fcType); if (fc != null) fcSteps.Add(Step(fc)); }
            var distProp = splineType.GetProperty("DistanceOnTrack");
            var posProp = splineType.GetProperty("CommandedLocalPos");
            var headProp = splineType.GetProperty("CommandedHeadingDeg");
            var onPitProp = splineType.GetProperty("IsOnPit");
            var mphProp = splineType.GetProperty("CurrentMph");
            float lap = (float)splineType.GetProperty("TrackLength").GetValue(cars[0]);
            float dt = Time.fixedDeltaTime;

            // Racing, two wide as the rows came to the green.
            var slotField = splineType.GetField("qualifyingPosition");
            int me = -1;
            for (int i = 1; i < n; i++)
            {
                int slot = (int)slotField.GetValue(cars[i]);
                if (slot == lappedSlot) me = i;
                splineType.GetField("aiMaxSpeedMph", All).SetValue(cars[i], 200f);
                splineType.GetField("tacticalLateralOffset", All).SetValue(cars[i], (slot & 1) == 0 ? -2.2f : 2.2f);
            }
            Assert.Greater(me, 0);
            void Splines() { for (int i = 0; i < n; i++) if (i > 0 || cars[0].gameObject.activeSelf) splineSteps[i](); }
            for (int s = 0; s < Mathf.RoundToInt(20f / dt); s++) { if (cars[0].gameObject.activeSelf) scStep(); Splines(); }
            for (int s = 0; s < Mathf.RoundToInt(120f / dt) && cars[0].gameObject.activeSelf; s++) { scStep(); splineSteps[0](); }

            var go = new GameObject("RacePositionTracker");
            h._spawned.Add(go);
            var tracker = go.AddComponent(trackerType);
            trackerType.GetField("track").SetValue(tracker, splineType.GetField("track").GetValue(cars[0]));
            Call(tracker, "Awake");
            Call(tracker, "Start");
            var byTf = OnlyTheseCars(tracker, cars);
            var trackerStep = Step(tracker, "Update");
            trackerStep();
            // A lap down, where it is in the pack.
            var entry = byTf[cars[me].transform];
            var lapField = entry.GetType().GetField("lap");
            var progressField = entry.GetType().GetField("progress");
            lapField.SetValue(entry, (int)lapField.GetValue(entry) - 1);
            trackerStep();
            float Progress(int i) => (float)progressField.GetValue(byTf[cars[i].transform]);
            float LeadProgress()
            {
                float best = float.MinValue;
                for (int i = 1; i < n; i++) best = Mathf.Max(best, Progress(i));
                return best;
            }

            var caution = director.gameObject.AddComponent(T("FullCourseCaution"));
            Call(caution, "Awake");
            Call(caution, "OnEnable");
            h._enabled.Add(caution);
            var cautionStep = Step(caution);
            Call(caution, "Declare");
            Assert.AreEqual("Caution", Phase(), "the caution was not declared");
            Assert.IsTrue(Ask(lineup, "IsFreePassDue", cars[me]), "the lapped car is the free pass");
            lapsDownAtFlag = (LeadProgress() - Progress(me)) / lap;

            float startProgress = Progress(me), prevD = (float)distProp.GetValue(cars[me]), driven = 0f;
            var pos = new Vector2[n];
            var fwd = new Vector2[n];
            var touching = new HashSet<int>();
            for (int s = 0; s < Mathf.RoundToInt(900f / dt) && greenAt < 0f; s++)
            {
                float t = s * dt;
                trackerStep();
                cautionStep();
                laneStep();
                foreach (var f in fcSteps) f();
                if (cars[0].gameObject.activeSelf) scStep();
                bool passing = Ask(lineup, "IsPassingTheField", cars[me]), round = Ask(lineup, "IsWavedRound", cars[me]);
                if (passing && wavedAt < 0f) wavedAt = t;
                if (wavedAt >= 0f && round && !passing && byAt < 0f) byAt = t;
                if (byAt >= 0f && !round && backAt < 0f) backAt = t;
                if (round) topMph = Mathf.Max(topMph, (float)mphProp.GetValue(cars[me]));
                // As the green falls the order is let go of: read it first.
                lapsDownAtGreen = (LeadProgress() - Progress(me)) / lap;
                directorStep();
                Splines();
                if (Phase() == "Green") greenAt = t;

                float d = (float)distProp.GetValue(cars[me]);
                driven += Mathf.Repeat(d - prevD + lap * 0.5f, lap) - lap * 0.5f;
                prevD = d;
                for (int i = 0; i < n; i++)
                {
                    pos[i] = (Vector2)posProp.GetValue(cars[i]);
                    float a = (float)headProp.GetValue(cars[i]) * Mathf.Deg2Rad;
                    fwd[i] = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                }
                if (t < 15f || greenAt >= 0f) continue;   // the field is still coming out of racing two wide with no racing brain
                for (int i = 0; i < n; i++)
                for (int j = i + 1; j < n; j++)
                {
                    if (i == 0 && !cars[0].gameObject.activeSelf) continue;
                    if ((bool)onPitProp.GetValue(cars[i]) != (bool)onPitProp.GetValue(cars[j]) || (pos[i] - pos[j]).sqrMagnitude > 64f) continue;
                    int key = i * 1000 + j;
                    if (FormationLapSimTests.Penetration(pos[i], fwd[i], pos[j], fwd[j]) <= 0f) { touching.Remove(key); continue; }
                    if (touching.Add(key)) contacts.Add($"t{t:0.0} {cars[i].name} / {cars[j].name} at {(float)distProp.GetValue(cars[i]):0} m" + (i == me || j == me ? " (the free pass)" : ""));
                }
            }
            trackerStep();
            drivenLaps = driven / lap;
            countedLaps = (Progress(me) - startProgress) / lap;
            // The last car on the road: everybody is ahead of it, counting back from the leader.
            float mine = Progress(me), next = float.MaxValue;
            lastInLine = true;
            for (int i = 1; i < n; i++)
            {
                if (i == me) continue;
                if (Progress(i) < mine - 8f) lastInLine = false;
                else next = Mathf.Min(next, Mathf.Max(0f, Progress(i) - mine));
            }
            toLastCar = next;
            story = $"[FreePassSim] {track}, {field} cars, the lapped car from slot {lappedSlot}: waved at t{wavedAt:0} s, by the safety car at t{byAt:0} s, " +
                    $"back with the field at t{backAt:0} s, green at t{greenAt:0} s; up to {topMph:0} mph; {lapsDownAtFlag:0.00} laps down at the flag, " +
                    $"{lapsDownAtGreen:0.00} at the green; drove {drivenLaps:0.00} laps, counted {countedLaps:0.00}; {toLastCar:0} m behind the next car, " +
                    $"{(lastInLine ? "last in line" : "NOT last in line")}; {contacts.Count} contacts\n  {string.Join("\n  ", contacts)}";
        }
        finally
        {
            h.Despawn();
            lineup.GetMethod("End").Invoke(null, null);
            trackerType.GetProperty("Instance").GetSetMethod(true).Invoke(null, new object[] { null });
        }
        Debug.Log(story);
        Assert.Greater(greenAt, 0f, story);
        Assert.Greater(wavedAt, 0f, story);
        Assert.Greater(byAt, wavedAt, story);
        Assert.Greater(backAt, byAt, story);
        Assert.Less(backAt, greenAt, story);
        Assert.GreaterOrEqual(lapsDownAtFlag, 1f, story);
        Assert.Less(lapsDownAtGreen, 1f, story);
        Assert.AreEqual(drivenLaps, countedLaps, 0.02f, "every lap counted was driven. " + story);
        Assert.IsTrue(lastInLine, story);
        Assert.Less(toLastCar, 80f, story);
        Assert.IsEmpty(contacts, story);
    }

    // ---- Helpers ----

    static Type T(string name) => AIRunLog.Type(name);
    static string Phase() => T("RaceStart").GetProperty("Current").GetValue(null).ToString();
    static bool Ask(Type lineup, string what, Component car) => (bool)lineup.GetMethod(what).Invoke(null, new object[] { car.transform });

    static Component Find(FormationLapSimTests h, Type type)
    {
        foreach (var go in h._spawned) if (go != null && go.TryGetComponent(type, out var c)) return c;
        Assert.Fail($"the sim has no {type.Name}");
        return null;
    }

    // The tracker's field is every car tagged Vehicle in the open scenes too: only the sim's cars, and no looking again.
    static Dictionary<Transform, object> OnlyTheseCars(Component tracker, List<Component> cars)
    {
        var mine = new HashSet<Transform>();
        foreach (var c in cars) mine.Add(c.transform);
        var entries = (System.Collections.IList)tracker.GetType().GetField("_entries", All).GetValue(tracker);
        var byTf = (System.Collections.IDictionary)tracker.GetType().GetField("_byTf", All).GetValue(tracker);
        var kept = new Dictionary<Transform, object>();
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            var tf = (Transform)entries[i].GetType().GetField("tf").GetValue(entries[i]);
            if (mine.Contains(tf)) { kept[tf] = entries[i]; continue; }
            entries.RemoveAt(i);
            byTf.Remove(tf);
        }
        tracker.GetType().GetField("_refreshTimer", All).SetValue(tracker, 1e9f);
        Assert.AreEqual(cars.Count - 1, kept.Count, "cars in the running order");
        return kept;
    }

    static Action Step(Component c, string method = "FixedUpdate")
    {
        var mi = c.GetType().GetMethod(method, All, null, Type.EmptyTypes, null);
        Assert.IsNotNull(mi, $"{c.GetType().Name}.{method} is gone.");
        return (Action)Delegate.CreateDelegate(typeof(Action), c, mi);
    }

    static void Call(Component c, string method)
    {
        var mi = c.GetType().GetMethod(method, All, null, Type.EmptyTypes, null);
        Assert.IsNotNull(mi, $"{c.GetType().Name}.{method} is gone.");
        mi.Invoke(c, null);
    }
}
