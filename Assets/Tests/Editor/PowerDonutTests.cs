using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

// A donut held on the gas and brake together has to get going: it used to stall at about 6 mph, because the wheelspin
// faded with the speed of the car's own swing. Drives the real PlayerVehicleController on open tarmac, by reflection
// (the runtime types live in Assembly-CSharp).
public class PowerDonutTests
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    GameObject _car;
    Component _pvc;
    Type _type;
    MethodInfo _step;

    [TearDown]
    public void Despawn()
    {
        if (_car != null) UnityEngine.Object.DestroyImmediate(_car);
    }

    void Spawn(float donutMaxMph, float startMps = 0f)
    {
        Despawn();
        _type = Type.GetType("PlayerVehicleController, Assembly-CSharp");
        Assert.IsNotNull(_type);
        var info = Resources.Load("Vehicles/Cup24");
        Assert.IsNotNull(info, "No Cup24 VehicleInfo.");
        _car = new GameObject("DonutCar");
        _pvc = _car.AddComponent(_type);
        Set("vehicleInfo", info);
        Set("grassTrails", false);
        Set("surfaceSpray", false);
        Set("impactDebris", false);
        Set("enableWheelspin", true);
        Set("externalInput", true);   // the pedals come from SetInput
        if (donutMaxMph >= 0f) Set("donutMaxMph", donutMaxMph);
        _type.GetMethod("Start", Any).Invoke(_pvc, null);
        _type.GetMethod("SeedPose").Invoke(_pvc, new object[] { Vector2.zero, 0f, startMps });
        _step = _type.GetMethod("FixedUpdate", Any);
    }

    void Set(string field, object value)
    {
        var f = _type.GetField(field, Any);
        Assert.IsNotNull(f, $"PlayerVehicleController.{field} is gone.");
        f.SetValue(_pvc, value);
    }

    float Get(string property) => Convert.ToSingle(_type.GetProperty(property).GetValue(_pvc));

    void Drive(float steer, float gas, float brake, float seconds, Action each = null)
    {
        int steps = Mathf.RoundToInt(seconds / Time.fixedDeltaTime);
        for (int i = 0; i < steps; i++)
        {
            _type.GetMethod("SetInput").Invoke(_pvc, new object[] { steer, gas, brake });
            _step.Invoke(_pvc, null);
            each?.Invoke();
        }
    }

    // Steady speed (mph), yaw (deg/s) and the size (m) of the ring over the last 4 s of a held donut.
    (float mph, float yaw, float ring) Donut(float donutMaxMph, float steer)
    {
        Spawn(donutMaxMph);
        Drive(steer, 1f, 1f, 3f);
        float mph = 0f, yaw = 0f; int n = 0;
        Vector2 lo = Vector2.one * 1e6f, hi = -lo;
        Drive(steer, 1f, 1f, 4f, () =>
        {
            mph += Get("SpeedMph"); yaw += Get("YawRateDeg"); n++;
            Vector2 p = _car.transform.position;
            lo = Vector2.Min(lo, p); hi = Vector2.Max(hi, p);
        });
        return (mph / n, yaw / n, Mathf.Max(hi.x - lo.x, hi.y - lo.y));
    }

    [Test]
    public void GasAndBrakeTogetherHoldAQuickDonut()
    {
        var old = Donut(0f, 1f);
        var now = Donut(-1f, 1f);   // the shipped settings
        var half = Donut(-1f, 0.7f);
        Debug.Log($"[PowerDonut] before {old}, now {now}, less lock {half}");
        Assert.Less(old.mph, 8f, "the pivot it replaces");
        Assert.Greater(now.mph, 15f, "the donut is still slow");
        Assert.Less(now.mph, 21f);
        Assert.Greater(Mathf.Abs(now.yaw), 1.5f * Mathf.Abs(old.yaw), "it turns no quicker than it did");
        Assert.Less(now.ring, 8f, "it has to stay a donut, not a lap of the car park");
        Assert.Greater(half.ring, now.ring, "less lock is a wider ring");
    }

    [Test]
    public void ItTurnsTheWayItIsSteered()
    {
        Assert.Less(Donut(-1f, 1f).yaw, -100f);
        Assert.Greater(Donut(-1f, -1f).yaw, 100f);
    }

    [Test]
    public void WheelsStraightIsABurnoutOnTheSpot()
    {
        Spawn(-1f);
        Drive(0f, 1f, 1f, 3f);
        Assert.Less(_car.transform.position.magnitude, 0.5f);
        Assert.Greater(Get("Wheelspin"), 0.9f);
    }

    [Test]
    public void GasAloneIsUnchanged()
    {
        Spawn(0f);
        Drive(1f, 1f, 0f, 3f);
        Vector3 off = _car.transform.position;
        Spawn(-1f);
        Drive(1f, 1f, 0f, 3f);
        Assert.Less(Vector3.Distance(off, _car.transform.position), 1e-3f);
    }

    [Test]
    public void BrakingFromSpeedWithTheGasHeldStillStops()
    {
        Spawn(-1f, 40f);
        Drive(0f, 1f, 1f, 12f);
        Assert.Less(Get("SpeedMph"), 1f);
    }

    [Test]
    public void RollingInAtTwentyEightMphGoesStraightIntoTheDonut()
    {
        Spawn(-1f, 28f / 2.237f);
        float fastest = 0f;
        Drive(1f, 1f, 1f, 3f, () => fastest = Mathf.Max(fastest, Get("SpeedMph")));
        Assert.Less(fastest, 31f, "it must not throw the car");
        Assert.Less(Get("YawRateDeg"), -150f);
        Assert.Less(Get("SpeedMph"), 21f);
        Assert.IsFalse((bool)_type.GetProperty("IsSpinSliding").GetValue(_pvc));
    }

    [Test]
    public void LettingGoOfTheBrakeDrivesAwayWithoutAJump()
    {
        Spawn(-1f);
        Drive(1f, 1f, 1f, 4f);
        float last = Get("SpeedMph"), jump = 0f;
        Drive(0f, 1f, 0f, 3f, () => { float v = Get("SpeedMph"); jump = Mathf.Max(jump, Mathf.Abs(v - last)); last = v; });
        Assert.Less(jump, 3f, "mph in one step");
        Assert.Greater(last, 15f);
    }
}
