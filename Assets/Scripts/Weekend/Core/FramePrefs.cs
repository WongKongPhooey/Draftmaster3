using System.Collections.Generic;
using UnityEngine;

namespace Draftmaster.Weekend
{
    // PlayerPrefs reads, remembered for the rest of the frame.
    //
    // On Android every PlayerPrefs read is a JNI call into SharedPreferences, and the career state this game
    // keeps in prefs (is a session live, which weekend, which series, has the day been handed over) is asked
    // from Update and OnGUI all over the HUD — several times a frame each. Profiled on device (2026-10-03) that
    // was 4% of the main thread on its own, on a frame with about 3 ms to spare.
    //
    // So the hot getters read through here: the first ask in a frame goes to PlayerPrefs, the rest are free.
    // Anything written through the owning setter calls Invalidate, so a write is seen by the very next read;
    // a write that bypasses the setter (CareerMirror, a prefs stash being restored) is seen a frame later.
    //
    // Outside Play Mode it is a straight read: edit-mode tests write a key and read it back without a frame
    // ever passing, and must see what they wrote.
    public static class FramePrefs
    {
        static readonly Dictionary<(string, int), int> _ints = new();
        static readonly Dictionary<string, string> _strings = new();
        static readonly Dictionary<string, bool> _has = new();
        static int _frame = -1;

        static void NewFrame()
        {
            int frame = Time.frameCount;
            if (frame == _frame) return;
            _ints.Clear();
            _strings.Clear();
            _has.Clear();
            _frame = frame;
        }

        public static int GetInt(string key, int fallback)
        {
            if (!Application.isPlaying) return PlayerPrefs.GetInt(key, fallback);
            NewFrame();
            if (_ints.TryGetValue((key, fallback), out int v)) return v;
            v = PlayerPrefs.GetInt(key, fallback);
            _ints[(key, fallback)] = v;
            return v;
        }

        // "" when the key is not set.
        public static string GetString(string key)
        {
            if (!Application.isPlaying) return PlayerPrefs.GetString(key, "");
            NewFrame();
            if (_strings.TryGetValue(key, out string v)) return v;
            v = PlayerPrefs.GetString(key, "");
            _strings[key] = v;
            return v;
        }

        public static bool HasKey(string key)
        {
            if (!Application.isPlaying) return PlayerPrefs.HasKey(key);
            NewFrame();
            if (_has.TryGetValue(key, out bool v)) return v;
            v = PlayerPrefs.HasKey(key);
            _has[key] = v;
            return v;
        }

        // Forget everything read this frame. Call after writing a key that is read through here.
        public static void Invalidate() => _frame = -1;
    }
}
