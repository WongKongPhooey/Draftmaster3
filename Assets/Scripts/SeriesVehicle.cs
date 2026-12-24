using Draftmaster.Data;
using UnityEngine;

// Which car a championship races. The race scene is authored on the stock car (Vehicles/Cup24) and every series drove
// it; the Indy Open Wheel field has a car of its own: lighter, more power and downforce.
//
// Road courses only so far. On an oval Indy still runs the stock car's physics, until the low-downforce speedway car is
// built (IndyRoad would be flat out round Texas and Daytona).
public static class SeriesVehicle
{
    public const string IndyRoad = "Vehicles/IndyRoad";

    // The car to race in place of `stock`: `stock` itself for every series but Indy.
    public static VehicleInfo For(string carset, TrackType track, VehicleInfo stock)
    {
        if (carset != IndyEntryList2024.Carset || track != TrackType.RoadCourse) return stock;
        var indy = Resources.Load<VehicleInfo>(IndyRoad);
        if (indy == null) Debug.LogWarning($"SeriesVehicle: no car at Resources/{IndyRoad}; the Indy field races the stock car.");
        return indy != null ? indy : stock;
    }

    // The player's car is in the scene with the stock car on it. Give it the series' car before it starts, everywhere it
    // keeps a copy.
    public static void GiveToPlayer(VehicleInfo car)
    {
        foreach (var pvc in Object.FindObjectsByType<PlayerVehicleController>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            pvc.vehicleInfo = car;
            var spline = pvc.GetComponent<SplineDriver>();
            if (spline != null) spline.vehicleInfo = car;
            var gearbox = pvc.GetComponent<EngineGearbox>();
            if (gearbox != null) gearbox.vehicleInfo = car;
        }
    }
}
