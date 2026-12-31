using System;
using Draftmaster.Data;
using UnityEngine;

// The engine a carset makes, where it isn't the stock car's. The race scene is authored with the Cup V8 on every car;
// the irl24 cars have the Indy V6 (Assets/Audio/IndyCarV6_Sound), one set for the car being driven and one for the cars
// heard from outside. It goes by the paint rather than by the race, so they have it on ovals too, where they still drive
// as stock cars (SeriesVehicle), and in Master Draft.
public static class SeriesEngineSound
{
    public const string IndyOnboard = "Audio/IndyEngine_Onboard";
    public const string IndyTrackside = "Audio/IndyEngine_Trackside";

    // Null = the carset has no engine of its own, so it keeps the one in the scene.
    public static EngineSoundSet Onboard(string carset) => Load(carset, IndyOnboard);
    public static EngineSoundSet Trackside(string carset) => Load(carset, IndyTrackside);

    static EngineSoundSet Load(string carset, string path)
    {
        if (!string.Equals(carset, IndyEntryList2024.Carset, StringComparison.OrdinalIgnoreCase)) return null;
        var set = Resources.Load<EngineSoundSet>(path);
        if (set == null) Debug.LogWarning($"SeriesEngineSound: no sounds at Resources/{path}; {carset} keeps the stock car's engine.");
        return set;
    }

    // The player's car, by the livery it is wearing.
    public static void GiveToPlayer(GameObject car)
    {
        var engine = car.GetComponent<EngineAudio>();
        if (engine == null) return;
        var set = Onboard(CarsetWorn(car));
        if (set != null) engine.Use(set);
    }

    // "irl24livery12" -> "irl24". Null when the car wears no carset livery.
    static string CarsetWorn(GameObject car)
    {
        var damage = car.GetComponentInChildren<VehicleDamage>();
        var sr = car.GetComponentInChildren<SpriteRenderer>();
        Sprite worn = damage != null && damage.sourceSprite != null ? damage.sourceSprite : sr != null ? sr.sprite : null;
        int at = worn != null ? worn.name.IndexOf("livery", StringComparison.OrdinalIgnoreCase) : -1;
        return at > 0 ? worn.name.Substring(0, at) : null;
    }
}
