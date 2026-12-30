using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

// Where wrecked cars are parked (InfieldParking, called by AIRetirement). Josh, 2026-12-30: at Daytona cars had been
// parked on the wrong side of the inside wall and on top of RVs. Always the infield grass, behind a solid wall, never
// on scenery - checked here from cars stopped all the way round the lap, by its own means rather than the search's.
//
// Assembly-CSharp cannot be referenced from an asmdef, so its types are reached by reflection.
public class InfieldParkingTests
{
    const float CarLength = 5f, CarWidth = 2f;
    const float StopEveryMetres = 150f;

    GameObject _package;

    static Type Runtime(string name)
    {
        var type = Type.GetType(name + ", Assembly-CSharp");
        Assert.IsNotNull(type, $"{name} is missing from Assembly-CSharp.");
        return type;
    }

    static object Field(object o, string name) => o.GetType().GetField(name).GetValue(o);

    [TearDown]
    public void TearDown()
    {
        if (_package != null) UnityEngine.Object.DestroyImmediate(_package);
        Runtime("InfieldParking").GetMethod("Forget").Invoke(null, null);
        Runtime("SurfaceField").GetMethod("Clear").Invoke(null, null);
    }

    Component Load(string trackId)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Resources/TrackPackages/{trackId}.prefab");
        Assert.IsNotNull(prefab, $"no {trackId} package");
        _package = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        Physics2D.SyncTransforms();
        Runtime("InfieldParking").GetMethod("Forget").Invoke(null, null);
        return _package.GetComponentInChildren(Runtime("TrackBuilder"), true);
    }

    // The settings AIRetirement ships with.
    static object ShippedRules()
    {
        var go = new GameObject("Rules");
        try
        {
            var retire = go.AddComponent(Runtime("AIRetirement"));
            object rules = Activator.CreateInstance(Runtime("InfieldParking").GetNestedType("Rules"));
            void Copy(string to, string from) => rules.GetType().GetField(to).SetValue(rules, Field(retire, from));
            Copy("wallSearchMetres", "barrierSearchMetres");
            Copy("behindWallMetres", "behindBarrierMetres");
            Copy("roadClearanceMetres", "roadClearanceMetres");
            Copy("pitClearanceMetres", "pitClearanceMetres");
            Copy("sceneryClearanceMetres", "sceneryClearanceMetres");
            Copy("spacingMetres", "spacingMetres");
            Copy("alongStepMetres", "alongStepMetres");
            return rules;
        }
        finally { UnityEngine.Object.DestroyImmediate(go); }
    }

    static bool TryFind(Component track, Vector2 from, List<Vector2> taken, object rules, out Vector2 spot, out float heading)
    {
        var args = new object[] { track, from, new Vector2(CarLength, CarWidth), taken, rules, null, null };
        bool found = (bool)Runtime("InfieldParking").GetMethod("TryFind").Invoke(null, args);
        spot = (Vector2)args[5];
        heading = (float)args[6];
        return found;
    }

    struct Road { public Vector2 at; public float half, distance; }

    static List<Road> ReadRoad(Component track)
    {
        var road = new List<Road>();
        foreach (var s in (IEnumerable)track.GetType().GetMethod("SampleCenterline").Invoke(track, null))
            road.Add(new Road
            {
                at = track.transform.TransformPoint((Vector2)Field(s, "position")),
                half = (float)Field(s, "width") * 0.5f,
                distance = (float)Field(s, "distance"),
            });
        return road;
    }

    static bool Inside(List<Road> lap, Vector2 p)
    {
        bool inside = false;
        for (int i = 0, j = lap.Count - 1; i < lap.Count; j = i++)
        {
            Vector2 a = lap[i].at, b = lap[j].at;
            if ((a.y > p.y) != (b.y > p.y) && p.x < (b.x - a.x) * (p.y - a.y) / (b.y - a.y) + a.x) inside = !inside;
        }
        return inside;
    }

    static bool WallBetween(Vector2 a, Vector2 b)
    {
        foreach (var hit in Physics2D.LinecastAll(a, b))
            if (!hit.collider.isTrigger && hit.collider.name.StartsWith("Barrier_")) return true;
        return false;
    }

    // Points all over the car, half a metre apart.
    static List<Vector2> CarPoints(Vector2 at, float headingDeg)
    {
        var points = new List<Vector2>();
        var turn = Quaternion.Euler(0f, 0f, headingDeg);
        for (float x = -CarLength * 0.5f; x <= CarLength * 0.5f + 0.01f; x += 0.5f)
            for (float y = -CarWidth * 0.5f; y <= CarWidth * 0.5f + 0.01f; y += 0.5f)
                points.Add(at + (Vector2)(turn * new Vector3(x, y, 0f)));
        return points;
    }

    // What is wrong with a car parked there; null when nothing is.
    string Fault(List<Road> road, List<SpriteRenderer> sprites, Vector2 spot, float heading)
    {
        if (!Inside(road, spot)) return "outside the lap, not in the infield";

        Road nearest = road[0];
        float best = float.MaxValue;
        foreach (var r in road)
        {
            float d = Vector2.Distance(r.at, spot) - r.half;
            if (d < best) { best = d; nearest = r; }
        }
        if (best < 3f) return $"{best:F1} m from the road";
        if (!WallBetween(nearest.at, spot)) return "no wall between it and the road";

        var points = CarPoints(spot, heading);
        var surface = Runtime("SurfaceField").GetMethod("TryGetSurface");
        foreach (var p in points)
        {
            var args = new object[] { p, null };
            if ((bool)surface.Invoke(null, args) && args[1].ToString() != "Grass") return $"on {args[1]}, not grass";
            foreach (var c in Physics2D.OverlapPointAll(p))
                if (!c.isTrigger) return $"on {c.name}";
        }
        foreach (var sprite in sprites)
        {
            if (Vector2.Distance(sprite.bounds.center, spot) > sprite.bounds.extents.magnitude + CarLength) continue;
            var box = sprite.localBounds;
            foreach (var p in points)
            {
                Vector3 local = sprite.transform.InverseTransformPoint(new Vector3(p.x, p.y, sprite.transform.position.z));
                if (Mathf.Abs(local.x - box.center.x) <= box.extents.x && Mathf.Abs(local.y - box.center.y) <= box.extents.y)
                    return $"on top of {sprite.transform.parent.name} {sprite.name}";
            }
        }
        return null;
    }

    List<SpriteRenderer> Sprites()
    {
        var sprites = new List<SpriteRenderer>();
        foreach (var s in _package.GetComponentsInChildren<SpriteRenderer>())
            if (s.GetComponent(Runtime("TrackReferenceImage")) == null) sprites.Add(s);
        return sprites;
    }

    [TestCase("Daytona")]
    [TestCase("FortWorth")]
    [TestCase("WatkinsGlen")]
    public void AWreckAnywhereOnTheLap_IsParkedOnTheInfieldGrass_BehindTheWall_OffTheScenery(string trackId)
    {
        var track = Load(trackId);
        var road = ReadRoad(track);
        var sprites = Sprites();
        Assert.Greater(sprites.Count, 100, "the package's scenery is not drawn, so there is nothing to check against");
        var rules = ShippedRules();

        var faults = new List<string>();
        float farthest = 0f, next = 0f;
        double slowest = 0;
        int stops = 0;
        foreach (var r in road)
        {
            if (r.distance < next) continue;
            next = r.distance + StopEveryMetres;
            stops++;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            bool found = TryFind(track, r.at, new List<Vector2>(), rules, out var spot, out var heading);
            slowest = Math.Max(slowest, clock.Elapsed.TotalMilliseconds);
            if (!found) { faults.Add($"{r.distance:F0} m: nowhere to park"); continue; }
            farthest = Mathf.Max(farthest, Vector2.Distance(r.at, spot));
            string fault = Fault(road, sprites, spot, heading);
            if (fault != null) faults.Add($"{r.distance:F0} m: parked at {spot}, {fault}");
        }
        TestContext.WriteLine($"{trackId}: {stops} stops, farthest spot {farthest:F0} m away, slowest search {slowest:F1} ms");
        Assert.IsEmpty(faults, string.Join("\n", faults));
    }

    [Test]
    public void APileUp_FindsEveryCarItsOwnGoodSpot()
    {
        var track = Load("Daytona");
        var road = ReadRoad(track);
        var sprites = Sprites();
        var rules = ShippedRules();
        var taken = new List<Vector2>();
        Vector2 wreck = road[road.Count / 3].at;
        for (int i = 0; i < 20; i++)
        {
            Assert.IsTrue(TryFind(track, wreck, taken, rules, out var spot, out var heading), $"no room for car {i + 1}");
            Assert.IsNull(Fault(road, sprites, spot, heading), $"car {i + 1} at {spot}");
            foreach (var other in taken) Assert.Greater(Vector2.Distance(other, spot), CarLength, "two cars in one spot");
            taken.Add(spot);
        }
    }
}
