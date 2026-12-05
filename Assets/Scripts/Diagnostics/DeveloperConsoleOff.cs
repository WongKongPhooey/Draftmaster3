using UnityEngine;

// Unity's Development Console - the log panel a development build pops up over the game on a phone - has no way to
// close it on a touch screen, and on Josh's phone it covered the screen (2026-12-05). The phone builds are development
// builds for the logcat diagnostics ([CarTrace], [PerfLog], [PitJam]...), which do not need it: everything it shows
// is in logcat already. So it is switched off at boot.
static class DeveloperConsoleOff
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void SwitchOff()
    {
        if (Application.isEditor) return;
        Debug.developerConsoleVisible = false;
        Debug.developerConsoleEnabled = false;
    }
}
