using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

// Texas (FortWorth): the outside wall stands on asphalt, as Daytona's does - a strip of the racing surface's material
// from the road's outside edge to past the back of the SAFER barrier and catch fence, so no grass shows between the
// road and the wall or under it (DaytonaTrackMarkings.AddWallPaving). Labelled "paved", so the physics reads it as
// tarmac run-off.
//
// Adds or replaces only that one strip in FortWorthEnvironment; geometry, walls and every other strip are left as
// they are. Safe to run again. Writes Temp/texas_wall_paving_result.txt.
public static class TexasWallPaving
{
    const string PackagePath = "Assets/Resources/TrackPackages/FortWorth.prefab";
    const string ResultPath = "Temp/texas_wall_paving_result.txt";

    [MenuItem("Draftmaster/Tracks/Texas/Pave Under Outside Wall")]
    public static void ApplyMenu()
    {
        string summary = Apply();
        Debug.Log($"[TexasWallPaving] {summary}");
        Directory.CreateDirectory("Temp");
        File.WriteAllText(ResultPath, summary);
    }

    public static string Apply()
    {
        if (!File.Exists(PackagePath)) return $"no package at {PackagePath}";
        var contents = PrefabUtility.LoadPrefabContents(PackagePath);
        try
        {
            var package = contents.GetComponent<TrackPackage>();
            var builder = package != null ? package.Builder : null;
            var envBuilder = contents.GetComponentInChildren<TrackEnvironmentBuilder>(true);
            if (builder == null || builder.track == null || envBuilder == null || envBuilder.environment == null)
                return "FortWorth package has no TrackBuilder/geometry/environment - left alone.";
            var env = envBuilder.environment;

            var strips = new List<TrackEnvironment.Strip>(env.strips ?? new TrackEnvironment.Strip[0]);
            string note = DaytonaTrackMarkings.AddWallPaving(strips, env, builder);
            env.strips = strips.ToArray();
            EditorUtility.SetDirty(env);
            AssetDatabase.SaveAssets();

            for (int i = envBuilder.transform.childCount - 1; i >= 0; i--)
                Object.DestroyImmediate(envBuilder.transform.GetChild(i).gameObject, true);
            envBuilder.Build();

            PrefabUtility.SaveAsPrefabAsset(contents, PackagePath);
            return "FortWorth: " + note;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }
}
