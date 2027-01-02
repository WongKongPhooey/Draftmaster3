using System;
using System.Collections;
using System.IO;
using Draftmaster.Data;
using SQLite;
using UnityEngine;
using UnityEngine.Networking;

public class DatabaseManager : MonoBehaviour
{
    public static DatabaseManager Instance { get; private set; }

    [Tooltip("File name of the SQLite database on disk (under Application.persistentDataPath).")]
    public string databaseFileName = "draftmaster.db";

    [Tooltip("If true, look for a pre-seeded copy of databaseFileName in StreamingAssets and copy it to persistentDataPath on first launch.")]
    public bool seedFromStreamingAssets = true;

    [Tooltip("If true, overwrite the on-disk database with the StreamingAssets copy every launch. Useful while iterating on the seed db; leave off in production.")]
    public bool forceReseedEveryLaunch = false;

    public SQLiteConnection Connection { get; private set; }
    public bool IsReady { get; private set; }
    public event Action Ready;

    string DbPath => Path.Combine(Application.persistentDataPath, databaseFileName);

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        DontDestroyOnLoad(gameObject);
        StartCoroutine(InitialiseRoutine());
    }

    IEnumerator InitialiseRoutine()
    {
        if (seedFromStreamingAssets && (forceReseedEveryLaunch || !File.Exists(DbPath)))
        {
            yield return CopySeedFromStreamingAssets();
        }

        Connection = new SQLiteConnection(DbPath, SQLiteOpenFlags.ReadWrite | SQLiteOpenFlags.Create | SQLiteOpenFlags.FullMutex);
        CreateTables(Connection);
        IsReady = true;
        Ready?.Invoke();
    }

    // Bump when a model's columns change in a way that needs a clean rebuild of its table.
    // 4: Driver gained CarNumber/TeamName/Manufacturer/ShortName and the seed became the real 2026 Cup field.
    const int SchemaVersion = 5;   // 5: Tracks table reseeded from TrackDimensions (every Cup/National/Truck venue)

    // Register table schemas here as model classes are added. CreateTable is idempotent — safe to call every launch.
    static void CreateTables(SQLiteConnection db)
    {
        // On a schema bump, drop tables whose columns changed so they're recreated + reseeded fresh
        // (sqlite-net only ADDs missing columns; it won't drop/rename old ones, which would leave stale data).
        const string key = "DbSchemaVersion";
        if (PlayerPrefs.GetInt(key, 1) < SchemaVersion)
        {
            db.DropTable<Driver>();
            PlayerPrefs.SetInt(key, SchemaVersion);
            PlayerPrefs.Save();
        }

        db.CreateTable<Driver>();
        SeedDriversIfEmpty(db);

        // Additive tables: CreateTable is idempotent, seed only when empty — no schema-version bump needed.
        // Fully-qualified: legacy global-namespace types (e.g. GarageUI's `Series`/`Entry`) otherwise shadow the models.
        db.CreateTable<Draftmaster.Data.Series>();
        SeedSeriesIfEmpty(db);

        db.CreateTable<Draftmaster.Data.Team>();
        SeedTeamsIfEmpty(db);

        db.CreateTable<Draftmaster.Data.Sponsor>();
        SeedSponsorsIfEmpty(db);

        db.CreateTable<Draftmaster.Data.Track>();
        SeedTracksIfEmpty(db);

        // Per-team staff: seeded after Teams exist (reads them to build a roster each).
        db.CreateTable<Draftmaster.Data.Staff>();
        SeedStaffIfEmpty(db);

        // Transactional tables — schema only; populated by season generation / the race sim, not statically seeded.
        db.CreateTable<Draftmaster.Data.Entry>();
        db.CreateTable<Draftmaster.Data.Race>();
        db.CreateTable<Draftmaster.Data.Result>();
        db.CreateTable<Draftmaster.Data.Contract>();
        db.CreateTable<Draftmaster.Data.DriverContract>();
        db.CreateTable<Draftmaster.Data.Standing>();
        db.CreateTable<Draftmaster.Data.Career>();
        db.CreateTable<Draftmaster.Data.Transaction>();

        // Real careers per driver per series, seeded to the end of 2025; results are added here from now on.
        db.CreateTable<Draftmaster.Data.DriverSeriesStats>();
        ShortenFirstNames(db);
        if (db.Table<Draftmaster.Data.DriverSeriesStats>().Count() == 0) db.InsertAll(SeriesCareers.SeedRows());
    }

    static void SeedDriversIfEmpty(SQLiteConnection db)
    {
        if (db.Table<Driver>().Count() == 0)
        {
            db.InsertAll(DummyDrivers.Build());
            return;
        }

        // A save seeded before a car joined the roster (A. Emerson's #89) would never meet it, because
        // seeding only runs on an empty table. Add any roster car the table has no row for — additive only,
        // so a driver edited in the Driver Database window keeps its edits.
        var have = new System.Collections.Generic.HashSet<int>();
        foreach (var d in db.Table<Driver>()) have.Add(d.CarNumber);
        var missing = new System.Collections.Generic.List<Driver>();
        foreach (var d in DummyDrivers.Build())
            if (d.CarNumber > 0 && !have.Contains(d.CarNumber)) missing.Add(d);
        if (missing.Count > 0) db.InsertAll(missing);
    }

    // A save made before drivers went by an initial ("K. Larson") still has their first names: shorten them, and
    // carry over what is filed under the old name (scouted stats, the player's own name when it is a driver's).
    static void ShortenFirstNames(SQLiteConnection db)
    {
        bool renamed = false;
        foreach (var d in db.Table<Driver>().ToList())
        {
            string initial = Draftmaster.Weekend.DriverInitials.Of(d.FirstName);
            if (initial == (d.FirstName ?? "")) continue;
            Rename(d.FirstName + " " + d.LastName, initial + " " + d.LastName);
            d.FirstName = initial;
            db.Update(d);
            renamed = true;
        }

        // The careers are keyed by name. Nothing adds to them yet, so old rows are dropped and seeded again.
        bool stale = false;
        foreach (var row in db.Table<Draftmaster.Data.DriverSeriesStats>().ToList())
        {
            string shortened = Draftmaster.Weekend.DriverInitials.Shorten(row.DriverName);
            if (shortened == row.DriverName) continue;
            Rename(row.DriverName, shortened);
            stale = true;
        }
        if (stale) db.DeleteAll<Draftmaster.Data.DriverSeriesStats>();

        if (renamed || stale) PlayerPrefs.Save();
    }

    static void Rename(string from, string to)
    {
        ScoutingLedger.Rename(from, to);
        if (PlayerDriver.CareerName == from.Trim()) PlayerPrefs.SetString(PlayerDriver.NameKey, to.Trim());
    }

    static void SeedSeriesIfEmpty(SQLiteConnection db)
    {
        if (db.Table<Draftmaster.Data.Series>().Count() > 0) return;
        db.InsertAll(DummySeries.Build());
    }

    static void SeedTeamsIfEmpty(SQLiteConnection db)
    {
        if (db.Table<Draftmaster.Data.Team>().Count() > 0) return;
        db.InsertAll(DummyTeams.Build());
    }

    static void SeedSponsorsIfEmpty(SQLiteConnection db)
    {
        if (db.Table<Draftmaster.Data.Sponsor>().Count() == 0)
        {
            db.InsertAll(DummySponsors.Build());
            return;
        }

        // Same as drivers: a save seeded before a brand joined the list (Aces & Spades) would never meet it.
        // Add any seeded brand the table has no row for, by name — additive only.
        var have = new System.Collections.Generic.HashSet<string>();
        foreach (var s in db.Table<Draftmaster.Data.Sponsor>()) have.Add(s.Name);
        var missing = new System.Collections.Generic.List<Draftmaster.Data.Sponsor>();
        foreach (var s in DummySponsors.Build())
            if (!have.Contains(s.Name)) missing.Add(s);
        if (missing.Count > 0) db.InsertAll(missing);
    }

    static void SeedTracksIfEmpty(SQLiteConnection db)
    {
        if (db.Table<Draftmaster.Data.Track>().Count() > 0) return;
        db.InsertAll(DummyTracks.Build());
    }

    static void SeedStaffIfEmpty(SQLiteConnection db)
    {
        if (db.Table<Draftmaster.Data.Staff>().Count() > 0) return;
        foreach (var team in db.Table<Draftmaster.Data.Team>())
            db.InsertAll(DummyStaff.ForTeam(team));
    }

    IEnumerator CopySeedFromStreamingAssets()
    {
        string source = Path.Combine(Application.streamingAssetsPath, databaseFileName);
#if UNITY_ANDROID && !UNITY_EDITOR
        using (var req = UnityWebRequest.Get(source))
        {
            yield return req.SendWebRequest();
            if (req.result == UnityWebRequest.Result.Success)
            {
                File.WriteAllBytes(DbPath, req.downloadHandler.data);
            }
            else
            {
                Debug.Log($"No seed db at {source} ({req.error}) — starting with empty database.");
            }
        }
#else
        if (File.Exists(source))
        {
            File.Copy(source, DbPath, overwrite: true);
        }
        else
        {
            Debug.Log($"No seed db at {source} — starting with empty database.");
        }
        yield break;
#endif
    }

    void OnDestroy()
    {
        if (Instance == this)
        {
            Connection?.Close();
            Connection?.Dispose();
            Instance = null;
        }
    }
}
