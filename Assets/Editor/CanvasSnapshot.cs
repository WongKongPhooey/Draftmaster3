using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

// Renders the Game view - world and every Screen Space Overlay canvas - to a PNG, in Play Mode, whether or not the
// editor has focus. The MCP screenshot only captures when the Game view repaints, which an unfocused editor barely
// does, so UI work done over MCP came back as black frames. This flips each overlay canvas to Screen Space Camera on
// the main camera for one render (sorting order kept as plane distance), reads it back, and puts everything back.
//
// IMGUI (OnGUI) is not in it: it draws straight to the screen, outside any camera.
public static class CanvasSnapshot
{
    [MenuItem("Draftmaster/Tools/Snapshot Game View UI (Temp/CanvasSnapshot.png)")]
    static void Menu() => Debug.Log("[CanvasSnapshot] " + Capture("Temp/CanvasSnapshot.png"));

    // Writes the frame to `path` (project-relative or absolute) at width x height; answers the full path or an error.
    public static string Capture(string path, int width = 1920, int height = 1080)
    {
        var cam = Camera.main;
        if (cam == null) return "no main camera";

        var canvases = Object.FindObjectsByType<Canvas>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
        var changed = new List<(Canvas c, RenderMode mode, Camera cam, float plane)>();
        foreach (var c in canvases)
        {
            if (!c.isRootCanvas || c.renderMode != RenderMode.ScreenSpaceOverlay) continue;
            changed.Add((c, c.renderMode, c.worldCamera, c.planeDistance));
        }
        // Higher sorting order draws on top: nearer the camera.
        changed.Sort((a, b) => a.c.sortingOrder.CompareTo(b.c.sortingOrder));
        float near = cam.nearClipPlane + 0.05f;
        for (int i = 0; i < changed.Count; i++)
        {
            var c = changed[i].c;
            c.renderMode = RenderMode.ScreenSpaceCamera;
            c.worldCamera = cam;
            c.planeDistance = near + (changed.Count - i) * 0.01f;
        }

        var rt = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
        var prevTarget = cam.targetTexture;
        var prevActive = RenderTexture.active;
        try
        {
            cam.targetTexture = rt;
            Canvas.ForceUpdateCanvases();
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();
            string full = Path.IsPathRooted(path) ? path : Path.Combine(Directory.GetCurrentDirectory(), path);
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            File.WriteAllBytes(full, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            return full;
        }
        finally
        {
            cam.targetTexture = prevTarget;
            RenderTexture.active = prevActive;
            RenderTexture.ReleaseTemporary(rt);
            foreach (var (c, mode, wc, plane) in changed)
            {
                if (c == null) continue;
                c.renderMode = mode;
                c.worldCamera = wc;
                c.planeDistance = plane;
            }
        }
    }
}
