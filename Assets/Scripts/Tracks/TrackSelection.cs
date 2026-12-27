using Draftmaster.Data;
using Draftmaster.Weekend;
using UnityEngine;

// Which track the race scene should build. Set before the scene loads (menu, calendar, travel map), read
// by TrackSceneLoader once it's up.
//
// Persisted in PlayerPrefs rather than kept in a static alone, because the weekend deliberately reloads the
// scene several times — PracticeDirector reloads between practice, qualifying and the race, and
// RaceDirector's NEXT WEEKEND reloads again — and a plain static would survive those but not a domain
// reload or a quit mid-weekend.
public static class TrackSelection
{
    const string Key = "track.current";

    // The track id the next/current race scene uses. Falls back to the travel map's current location when
    // nothing has been chosen, so "drive to Martinsville, then race" works without the menu setting it,
    // and to the reference track when even that is unknown.
    public static string CurrentId
    {
        get
        {
            // Through the once-a-frame cache: asked by every AI car every step (the fuel stop before a stage end), and on
            // Android a PlayerPrefs read is a call into Java - 14% of the phone's main thread on its own (2026-12-27).
            string saved = FramePrefs.GetString(Key);
            if (!string.IsNullOrEmpty(saved)) return saved;

            string travel = TravelState.CurrentNodeId;
            if (!string.IsNullOrEmpty(travel) && TrackCatalog.Row(travel) != null) return travel;

            return TrackCatalog.DefaultTrackId;
        }
        set => Select(value);
    }

    public static Track Current => TrackCatalog.Row(CurrentId);
    public static TrackType CurrentType => TrackCatalog.TypeOf(CurrentId);
    public static string CurrentDisplayName => TrackCatalog.DisplayName(CurrentId);

    // Choose the track for the next race scene. Rejects an id with no geometry: better to stay on a track
    // that exists than to load a scene with no road in it.
    public static bool Select(string trackId)
    {
        if (string.IsNullOrEmpty(trackId)) return false;
        // A co-op guest is at whatever track the host is at. CareerMirror writes the id straight into prefs
        // from the host's copy; a local Select here would fight it and stamp the guest's own save.
        if (Coop.IsGuest) return false;
        if (!TrackCatalog.HasGeometry(trackId))
        {
            Debug.LogWarning($"TrackSelection: '{trackId}' has no geometry asset at " +
                             $"Resources/{TrackCatalog.GeometryFolder}/{trackId} — selection unchanged. " +
                             "Generate a starting layout with Draftmaster > Tracks.");
            return false;
        }
        PlayerPrefs.SetString(Key, trackId);
        PlayerPrefs.Save();
        FramePrefs.Invalidate();

        // This is the write the title screen reads back as "where you were", so it is also the moment worth
        // dating: the two are the same fact, and stamping here keeps the track and the date on the CONTINUE
        // row from ever disagreeing.
        CareerSave.Stamp();
        return true;
    }

    // Start a fresh weekend at a track: the selection plus the weekend reset the session flow expects.
    public static bool StartWeekendAt(string trackId)
    {
        if (!Select(trackId)) return false;
        RaceWeekend.ResetWeekend();
        return true;
    }

    public static void Clear()
    {
        PlayerPrefs.DeleteKey(Key);
        PlayerPrefs.Save();
        FramePrefs.Invalidate();
    }
}
