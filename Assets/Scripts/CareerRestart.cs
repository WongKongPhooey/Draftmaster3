using UnityEngine;

// RESTART DEMO (OPTIONS > CAREER): throw the career away and open a fresh one on its first morning — no money, no
// stats, no championship, no quests, nobody met. CareerReset does the wipe; this is the wipe plus the way back in.
public static class CareerRestart
{
    // Returns null once the race scene is loading, else why it could not. Everything that can stop it is checked before
    // anything is wiped: a restart that cannot open the new career must not have eaten the old one.
    public static string Start(string raceSceneName = "RaceScene", string preferredTrackId = null)
    {
        string track = OpeningTrack(preferredTrackId ?? Draftmaster.Tracks.DemoCalendar.Opener);
        if (string.IsNullOrEmpty(track)) return "No track has a layout yet.";
        if (string.IsNullOrEmpty(raceSceneName) || !Application.CanStreamedLevelBeLoaded(raceSceneName))
            return $"{raceSceneName} isn't in the build settings yet.";

        GameSession.CurrentMode = GameSession.Mode.SinglePlayer;
        CareerReset.ClearAll();
        // After the wipe, not before: StartWeekendAt writes the selection the wipe would have eaten.
        TrackSelection.StartWeekendAt(track);
        RaceWeekend.SessionLive = false;
        LoadingScreen.Load(raceSceneName);
        return null;
    }

    // Where a season starts: the preferred track when it has a layout to race on, otherwise the first one on the
    // calendar that does. Null when nothing has.
    public static string OpeningTrack(string preferredTrackId)
    {
        if (!string.IsNullOrEmpty(preferredTrackId) && TrackCatalog.HasGeometry(preferredTrackId)) return preferredTrackId;
        foreach (var row in TrackCatalog.All)
            if (row != null && TrackCatalog.HasGeometry(row.Name)) return row.Name;
        return null;
    }
}
