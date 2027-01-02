using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

// A tyre wall stops a car like a barrier, stays where it was drawn, and keeps a dent. Real cars (VehicleCollision and
// PlayerVehicleController), by reflection: the runtime types live in Assembly-CSharp.
public class TyreWallTests
{
    const float Middle = 6f;   // the wall's middle line is y = 6; the car comes from y < 6

    readonly List<GameObject> _made = new List<GameObject>();

    static Type Runtime(string name)
    {
        var t = Type.GetType(name + ", Assembly-CSharp");
        Assert.IsNotNull(t, $"{name} is missing from Assembly-CSharp.");
        return t;
    }

    [TearDown]
    public void Clear()
    {
        foreach (var go in _made) if (go != null) UnityEngine.Object.DestroyImmediate(go);
        _made.Clear();
    }

    Component Tyres(Vector2 a, Vector2 b)
    {
        var style = Resources.Load("Track/TyreWallStyle");
        Assert.IsNotNull(style, "No Resources/Track/TyreWallStyle.");
        var parent = new GameObject("TyreWalls");
        _made.Add(parent);
        return (Component)Runtime("TyreWall").GetMethod("Build").Invoke(null,
            new object[] { parent.transform, "Barrier_Tyre_0", a, b, style, 2, true });
    }

    void Barrier(float faceY)
    {
        var wall = new GameObject("Barrier_Behind");
        wall.AddComponent<PolygonCollider2D>().points = new[]
        {
            new Vector2(-100f, faceY), new Vector2(100f, faceY), new Vector2(100f, faceY + 1f), new Vector2(-100f, faceY + 1f),
        };
        _made.Add(wall);
    }

    // Runs a car at the wall for a second and a half; the furthest (y) any corner of it got, and where it ended.
    float Run(Vector2 from, float headingDeg, float speed, out Transform car)
    {
        Physics2D.SyncTransforms();
        var info = Resources.Load("Vehicles/Cup24");
        var go = new GameObject("Car");
        go.transform.position = from;
        _made.Add(go);
        var pvcType = Runtime("PlayerVehicleController");
        var vcType = Runtime("VehicleCollision");
        var pvc = go.AddComponent(pvcType);
        foreach (var (field, value) in new (string, object)[]
                 {
                     ("vehicleInfo", info), ("spriteFacesUp", false), ("angleOffsetDeg", 0f), ("grassTrails", false),
                     ("enableWheelspin", false), ("externalInput", true), ("damageImpairsHandling", false),
                     ("surfaceSpray", false), ("impactDebris", false), ("applyBanking", false),
                 })
            pvcType.GetField(field, Any).SetValue(pvc, value);
        pvcType.GetMethod("Start", Any).Invoke(pvc, null);
        pvcType.GetMethod("SeedPose").Invoke(pvc, new object[] { from, headingDeg, speed });
        var vc = go.AddComponent(vcType);
        vcType.GetMethod("Awake", Any).Invoke(vc, null);
        vcType.GetMethod("OnEnable", Any).Invoke(vc, null);

        var drive = pvcType.GetMethod("FixedUpdate", Any);
        var collide = vcType.GetMethod("FixedUpdate", Any);
        var input = pvcType.GetMethod("SetInput");
        var box = go.GetComponent<BoxCollider2D>();
        float furthest = float.MinValue;
        for (int s = 0; s < 75; s++)
        {
            input.Invoke(pvc, new object[] { 0f, 1f, 0f });
            drive.Invoke(pvc, null);
            Physics2D.SyncTransforms();
            collide.Invoke(vc, null);
            Physics2D.SyncTransforms();
            for (int k = 0; k < 4; k++)
            {
                var corner = box.offset + Vector2.Scale(box.size * 0.5f, new Vector2((k & 1) * 2 - 1, (k & 2) - 1));
                furthest = Mathf.Max(furthest, go.transform.TransformPoint(corner).y);
            }
        }
        car = go.transform;
        return furthest;
    }

    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    static float Deepest(Component wall)
    {
        var dents = Runtime("TyreWall").GetProperty("Dents").GetValue(wall);
        float deepest = 0f;
        foreach (var face in new[] { "Left", "Right" })
            foreach (float d in (float[])dents.GetType().GetField(face).GetValue(dents)) deepest = Mathf.Max(deepest, d);
        return deepest;
    }

    [Test]
    public void ACarIsStoppedByTheTyres_WhichDentButDoNotMove([Values(20f, 45f, 90f)] float headingDeg, [Values(15f, 60f)] float speed)
    {
        var wall = Tyres(new Vector2(-100f, Middle), new Vector2(100f, Middle));
        var at = wall.transform.position;
        float furthest = Run(new Vector2(0f, 1f), headingDeg, speed, out var car);

        Assert.Less(furthest, Middle, "The car got past the middle of the tyres.");
        Assert.AreEqual(at, wall.transform.position);
        Assert.IsNull(wall.GetComponent<Rigidbody2D>());
        float dent = Deepest(wall);
        Assert.Greater(dent, 0.1f, "No dent.");
        Assert.LessOrEqual(dent, 0.4f + 1e-3f);
    }

    [Test]
    public void TheMeshShowsTheDent()
    {
        var wall = Tyres(new Vector2(-20f, Middle), new Vector2(20f, Middle));
        var mesh = wall.GetComponent<MeshFilter>().sharedMesh;
        var before = mesh.vertices;
        Run(new Vector2(0f, 1f), 90f, 30f, out _);
        var after = mesh.vertices;
        float most = 0f;
        for (int i = 0; i < before.Length; i++) most = Mathf.Max(most, Vector3.Distance(before[i], after[i]));
        Assert.Greater(most, 0.1f);
    }

    // Tyres across the middle of a long barrier edge must not switch off the rest of that edge.
    [Test]
    public void TheBarrierBehindIsStillSolidBesideTheTyres()
    {
        Barrier(7f);
        Tyres(new Vector2(-8f, 6.375f), new Vector2(8f, 6.375f));
        float furthest = Run(new Vector2(30f, 1f), 60f, 40f, out _);
        Assert.Less(furthest, 7.1f, "The car went into the barrier beside the tyres.");
    }

    // Two walls drawn end to end: a car scraping along them over the join is not thrown back.
    [Test]
    public void AJoinBetweenTwoTyreWallsDoesNotCatchACar([Values(-9f, -6f, -3f, 0f)] float startX, [Values(0f, 12f)] float bendDeg)
    {
        float r = bendDeg * Mathf.Deg2Rad;
        Tyres(new Vector2(-200f, Middle), new Vector2(0f, Middle));
        Tyres(new Vector2(0f, Middle), new Vector2(200f * Mathf.Cos(r), Middle + 200f * Mathf.Sin(r)));
        Run(new Vector2(startX, 3.2f), 20f, 60f, out var car);
        Assert.Greater(car.position.x - startX, 45f, "The car was caught on the join.");
    }
}
