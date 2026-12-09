using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

// A car sliding along a wall into the join between two flush wall pieces must carry on, as along one continuous wall.
//
// Daytona's lap seam is such a join (Barrier_Inner_33_0 ends where Barrier_Inner_0_0 begins). A car clipping the join
// at 30 degrees met the second piece's end face - its normal along the track - and was stopped dead and thrown back
// at the field (2026-12-09). Everything is by reflection: the runtime types live in Assembly-CSharp.
public class WallSeamTests
{
    const float WallFace = 6f, WallThickness = 1f;

    readonly List<GameObject> _made = new List<GameObject>();

    static Type Runtime(string name)
    {
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (asm.GetName().Name != "Assembly-CSharp") continue;
            var t = asm.GetType(name);
            if (t != null) return t;
        }
        Assert.Fail($"{name} is missing from Assembly-CSharp.");
        return null;
    }

    [TearDown]
    public void Clear()
    {
        foreach (var go in _made) if (go != null) UnityEngine.Object.DestroyImmediate(go);
        _made.Clear();
    }

    void Wall(string name, float x0, float x1)
    {
        var wall = new GameObject(name);
        var poly = wall.AddComponent<PolygonCollider2D>();
        poly.points = new[]
        {
            new Vector2(x0, WallFace), new Vector2(x1, WallFace),
            new Vector2(x1, WallFace + WallThickness), new Vector2(x0, WallFace + WallThickness),
        };
        _made.Add(wall);
    }

    // Per-step forward travel (m) of a car run into the wall, and the least of them.
    float Run(bool seam, float startX, float headingDeg, float speed, out float leastStep)
    {
        Clear();
        if (seam) { Wall("Barrier_A", -2000f, 0f); Wall("Barrier_B", 0f, 2000f); }
        else Wall("Barrier_Whole", -2000f, 2000f);
        Physics2D.SyncTransforms();

        var vehicleInfo = Resources.Load("Vehicles/Cup24");
        Assert.IsNotNull(vehicleInfo, "No Cup24 VehicleInfo.");
        var go = new GameObject("Car");
        go.transform.position = new Vector3(startX, 3.4f, 0f);
        _made.Add(go);
        var pvcType = Runtime("PlayerVehicleController");
        var vcType = Runtime("VehicleCollision");
        var pvc = go.AddComponent(pvcType);
        Set(pvc, "vehicleInfo", vehicleInfo);
        Set(pvc, "spriteFacesUp", false);
        Set(pvc, "angleOffsetDeg", 0f);
        Set(pvc, "grassTrails", false);
        Set(pvc, "enableWheelspin", false);
        Set(pvc, "externalInput", true);
        Set(pvc, "damageImpairsHandling", false);
        Set(pvc, "surfaceSpray", false);
        Set(pvc, "impactDebris", false);
        Set(pvc, "applyBanking", false);
        Call(pvc, "Start");
        pvcType.GetMethod("SeedPose").Invoke(pvc, new object[] { new Vector2(startX, 3.4f), headingDeg, speed });
        var vc = go.AddComponent(vcType);
        Call(vc, "Awake");
        Call(vc, "OnEnable");

        var pvcStep = pvcType.GetMethod("FixedUpdate", BindingFlags.Instance | BindingFlags.NonPublic);
        var vcStep = vcType.GetMethod("FixedUpdate", BindingFlags.Instance | BindingFlags.NonPublic);
        var setInput = pvcType.GetMethod("SetInput");
        leastStep = float.MaxValue;
        float lastX = startX;
        for (int s = 0; s < 120; s++)
        {
            setInput.Invoke(pvc, new object[] { 0f, 1f, 0f });
            pvcStep.Invoke(pvc, null);
            Physics2D.SyncTransforms();
            vcStep.Invoke(vc, null);
            Physics2D.SyncTransforms();
            float x = go.transform.position.x;
            leastStep = Mathf.Min(leastStep, x - lastX);
            lastX = x;
        }
        return lastX - startX;
    }

    [Test]
    public void ACarClippingTheJoinBetweenTwoWallPiecesCarriesOn([Values(15f, 30f, 45f)] float headingDeg)
    {
        var failures = new System.Text.StringBuilder();
        for (float startX = -12f; startX <= 0f; startX += 1.5f)
        {
            float whole = Run(false, startX, headingDeg, 84f, out float wholeLeast);
            float joined = Run(true, startX, headingDeg, 84f, out float joinedLeast);
            // Never thrown back along the track, and as far on as along one continuous wall.
            if (joinedLeast < -0.05f || joined < whole * 0.85f)
                failures.Append($"\n  start x {startX:0.0}: forward travel {joined:0.0} m (continuous wall {whole:0.0}), worst step {joinedLeast:0.00} m (continuous {wholeLeast:0.00})");
        }
        Assert.IsEmpty(failures.ToString(), $"At {headingDeg:0}°, a car met the join between two wall pieces and was stopped or thrown back:" + failures);
    }

    static void Set(object target, string field, object value)
    {
        var f = target.GetType().GetField(field, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.IsNotNull(f, $"{target.GetType().Name}.{field} is gone.");
        f.SetValue(target, value);
    }

    static void Call(object target, string method)
    {
        var m = target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        m?.Invoke(target, null);
    }
}
