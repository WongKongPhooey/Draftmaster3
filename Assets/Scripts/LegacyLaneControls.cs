using UnityEngine;

// The Draftmaster 2 control scheme, on or off (OPTIONS > AI Drivers > Controls). On, the player's car drives itself on
// Auto whenever they are racing it and left / right only pick the lane (Draftmaster.Controls.LaneSelect,
// DriveModeController). Kept across runs in PlayerPrefs; default off.
public static class LegacyLaneControls
{
    const string PrefKey = "LegacyLaneControls";
    static int _enabled = -1;   // cached pref: -1 unread

    // Whether the lanes are in play: the setting, or a race holding them on (Forced).
    public static bool Enabled => Forced || Setting;

    // The OPTIONS setting as the player left it, which a forced race does not change.
    public static bool Setting
    {
        get
        {
            if (_enabled < 0) _enabled = PlayerPrefs.GetInt(PrefKey, 0);
            return _enabled == 1;
        }
        set
        {
            _enabled = value ? 1 : 0;
            PlayerPrefs.SetInt(PrefKey, _enabled);
        }
    }

    // Held on for one race whatever the setting says, without saving anything: the TUTORIAL race teaches the lanes
    // (RaceTutorialDirector sets it for its race and clears it when it goes).
    public static bool Forced { get; set; }

    // The lanes leave a car the player is driving alone until the player has put it on Auto themselves: they do not
    // switch Auto on for them. The TUTORIAL race starts the car in its pit box with Auto off, and switching it on is
    // the first thing it teaches (RaceTutorialDirector sets it; DriveModeController clears it once the car is on Auto).
    public static bool WaitForAuto { get; set; }
}
