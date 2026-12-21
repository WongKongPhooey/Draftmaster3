using System;
using System.IO;
using System.Linq;
using Draftmaster.Weekend;
using UnityEditor;
using UnityEngine;

// Draftmaster > AI > Race Soak: AI-only races back to back, to measure how often the field wrecks. Each race is an
// ordinary Watch AI-Only Race (AIOnlyRaceMenu.Launch, scene field size and distance, Cup); RaceSoakProbe counts
// wrecks, cautions and damage, appends a line to Temp/RaceSoak/results.jsonl at the flag and stops play mode; this
// then starts the next race in the queue. The queue is in EditorPrefs so it survives the domain reloads.
//
//   RaceSoakRunner.Run("FortWorth", "WatkinsGlen", "Daytona", ...)   from execute_code, or the menu items below.
//   Draftmaster > AI > Race Soak > Stop                          finishes the race in progress, starts no more.
//
// The next race starts on an EditorApplication.delayCall, which an unfocused editor does not run: with Unity in the
// background the queue stops after each race until the editor gets focus (or something calls LaunchCurrent).
[InitializeOnLoad]
public static class RaceSoakRunner
{
    const string QueueKey = "Draftmaster.RaceSoak.Queue";
    const string IndexKey = "Draftmaster.RaceSoak.Index";

    public static bool Running => !string.IsNullOrEmpty(EditorPrefs.GetString(QueueKey, ""));
    public static string ResultsPath => Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "Temp", "RaceSoak", "results.jsonl");

    static RaceSoakRunner()
    {
        EditorApplication.playModeStateChanged -= OnPlayModeChanged;
        EditorApplication.playModeStateChanged += OnPlayModeChanged;
    }

    [MenuItem("Draftmaster/AI/Race Soak/Texas, Watkins Glen, Daytona x4", priority = 290)]
    static void RunThree() => Run(Enumerable.Repeat(new[] { "FortWorth", "WatkinsGlen", "Daytona" }, 4).SelectMany(x => x).ToArray());

    [MenuItem("Draftmaster/AI/Race Soak/Stop", priority = 291)]
    public static void Stop()
    {
        EditorPrefs.DeleteKey(QueueKey);
        EditorPrefs.DeleteKey(IndexKey);
        Debug.Log("[RaceSoak] Stopped: no more races will start.");
    }

    public static void Run(params string[] tracks)
    {
        if (tracks == null || tracks.Length == 0 || EditorApplication.isPlayingOrWillChangePlaymode) return;
        EditorPrefs.SetString(QueueKey, string.Join(",", tracks));
        EditorPrefs.SetInt(IndexKey, 0);
        Debug.Log($"[RaceSoak] {tracks.Length} races: {string.Join(", ", tracks)}. Results: {ResultsPath}");
        LaunchCurrent();
    }

    static void OnPlayModeChanged(PlayModeStateChange change)
    {
        if (change != PlayModeStateChange.EnteredEditMode || !Running) return;
        int next = EditorPrefs.GetInt(IndexKey, 0) + 1;
        var queue = EditorPrefs.GetString(QueueKey, "").Split(',');
        if (next >= queue.Length)
        {
            Debug.Log($"[RaceSoak] All {queue.Length} races done. Results: {ResultsPath}");
            Stop();
            return;
        }
        EditorPrefs.SetInt(IndexKey, next);
        // After AIOnlyRaceMenu has put the career's prefs back (it does that on this same callback).
        EditorApplication.delayCall += () => EditorApplication.delayCall += LaunchCurrent;
    }

    internal static void LaunchCurrent()
    {
        if (!Running || EditorApplication.isPlayingOrWillChangePlaymode) return;
        var queue = EditorPrefs.GetString(QueueKey, "").Split(',');
        int i = EditorPrefs.GetInt(IndexKey, 0);
        if (i < 0 || i >= queue.Length) { Stop(); return; }
        string track = queue[i].Trim();
        PlayerPrefs.SetInt(RaceSoakProbe.FlagKey, 1);
        PlayerPrefs.SetString(RaceSoakProbe.LabelKey, $"{i + 1}/{queue.Length}");
        PlayerPrefs.Save();
        try { AIOnlyRaceMenu.Launch(track, RacingSeries.Cup, 0, 0); }
        catch (Exception e) { Debug.LogException(e); Stop(); }
    }
}
