using System.Collections.Generic;

namespace Draftmaster.Data
{
    // The 2026 NASCAR Cup Series field, keyed by car number so a livery sprite
    // (Resources/cup26livery<N>) always pairs with the driver who actually runs that car.
    //
    // This is the single place to edit the roster. Every entry here must have a matching
    // cup26livery<N>.png in Resources or the car simply never spawns (GridSpawner only uses
    // numbers it found art for).
    //
    // Stats: only the defining ones are hand-authored. The rest are derived from CurrentAbility
    // in Expand() so a roster line stays one readable row.
    public static class CupRoster2026
    {
        public const string CarsetPrefix = "cup26";

        // One car in the field.
        public class Entry
        {
            public int Number;
            public string First, Last, Short, Team, Manufacturer;
            public int Age, Current, Potential;
            // Defining skills (0-20): aggression, qualifying pace, consistency,
            // road courses, superspeedways, short tracks.
            public int Agg, Qual, Cons, Road, Super, Short_;
            // Part-time: runs only the weekends there is a pit box left over once every full-time car is in
            // (WeekendEntryList). Full-time cars race every round.
            public bool PartTime;
        }

        // A part-time entry: same columns, races only when there is room (see Entry.PartTime).
        static Entry P(int num, string first, string last, string shortName, string team, string manu,
            int age, int cur, int pot, int agg, int qual, int cons, int road, int super, int shortTrack)
        {
            var e = E(num, first, last, shortName, team, manu, age, cur, pot, agg, qual, cons, road, super, shortTrack);
            e.PartTime = true;
            return e;
        }

        static Entry E(int num, string first, string last, string shortName, string team, string manu,
            int age, int cur, int pot, int agg, int qual, int cons, int road, int super, int shortTrack)
        {
            return new Entry
            {
                Number = num, First = first, Last = last, Short = shortName, Team = team, Manufacturer = manu,
                Age = age, Current = cur, Potential = pot,
                Agg = agg, Qual = qual, Cons = cons, Road = road, Super = super, Short_ = shortTrack
            };
        }

        // Drivers go by an initial, never a first name (DriverInitials).
        //
        // Ordered roughly by team. Entries flagged VERIFY are seats that moved (or open/part-time rides)
        // — correct the name/team here if the real 2026 entry list differs.
        //
        // E( ... ) = full-time: in every race. P( ... ) = part-time: fills whatever pit boxes the full-time
        // cars leave free, a different few each track (WeekendEntryList). To move a car between the two, change
        // its E to P or back — nothing else needs touching.
        //                num  first          last              short          team                        manu   age cur pot  AG  Q CO RC SS ST
        static readonly Entry[] Field =
        {
            // Hendrick Motorsports
            E( 5, "K.",      "Larson",         "Larson",       "Hendrick Motorsports",     "CHV", 33, 96, 96, 15, 20, 17, 18, 15, 19),
            E( 9, "C.",      "Elliott",        "Elliott",      "Hendrick Motorsports",     "CHV", 30, 90, 92, 12, 16, 19, 19, 16, 16),
            E(24, "W.",      "Byron",          "Byron",        "Hendrick Motorsports",     "CHV", 28, 92, 95, 12, 18, 19, 15, 19, 16),
            E(48, "A.",      "Bowman",         "Bowman",       "Hendrick Motorsports",     "CHV", 32, 82, 83, 11, 15, 15, 15, 14, 16),

            // Joe Gibbs Racing
            E(11, "D.",      "Hamlin",         "Hamlin",       "Joe Gibbs Racing",         "TYT", 45, 92, 92, 16, 17, 18, 15, 17, 18),
            E(19, "C.",      "Briscoe",        "Briscoe",      "Joe Gibbs Racing",         "TYT", 31, 86, 88, 13, 18, 15, 16, 14, 15),
            E(20, "C.",         "Bell",         "Bell",         "Joe Gibbs Racing",         "TYT", 31, 92, 94, 13, 18, 18, 17, 14, 18),
            E(54, "T.",      "Gibbs",          "Gibbs",        "Joe Gibbs Racing",         "TYT", 23, 82, 92, 15, 16, 13, 15, 14, 14),

            // Team Penske
            E( 2, "A.",      "Cindric",        "Cindric",      "Team Penske",              "FRD", 27, 79, 84, 13, 14, 14, 15, 18, 13),
            E(12, "R.",      "Blaney",         "Blaney",       "Team Penske",              "FRD", 32, 91, 92, 14, 17, 17, 15, 19, 17),
            E(22, "J.",      "Logano",         "Logano",       "Team Penske",              "FRD", 35, 89, 89, 18, 15, 16, 14, 18, 18),

            // Trackhouse Racing
            E( 1, "R.",      "Chastain",       "Chastain",     "Trackhouse Racing",        "CHV", 33, 85, 86, 18, 14, 14, 15, 18, 15),
            E(88, "S.",      "van Gisbergen",  "vanGisbergen", "Trackhouse Racing",        "CHV", 37, 82, 85, 14, 16, 13, 20,  9, 13),
            E(97, "C.",      "Zilisch",        "Zilisch",      "Trackhouse Racing",        "CHV", 20, 76, 95, 14, 17, 12, 18, 12, 14), // VERIFY number
            E(99, "J.",      "Haley",          "Haley",        "Trackhouse Racing",        "CHV", 27, 70, 74, 12, 12, 12, 13, 16, 12), // VERIFY seat

            // 23XI Racing
            E(23, "B.",      "Wallace",        "Wallace",      "23XI Racing",              "TYT", 32, 82, 84, 14, 15, 14, 12, 18, 14),
            E(35, "R.",      "Herbst",         "Herbst",       "23XI Racing",              "TYT", 27, 68, 76, 12, 12, 11, 12, 13, 12),
            E(45, "T.",      "Reddick",        "Reddick",      "23XI Racing",              "TYT", 30, 89, 91, 15, 17, 16, 18, 15, 16),
            E(67, "C.",      "Heim",           "Heim",         "23XI Racing",              "TYT", 23, 76, 90, 13, 15, 14, 14, 13, 16), // VERIFY full-time

            // Richard Childress Racing
            E( 3, "A.",      "Dillon",         "A.Dillon",     "Richard Childress Racing", "CHV", 36, 72, 72, 15, 12, 12, 11, 16, 13),
            E( 8, "K.",      "Busch",          "Busch",        "Richard Childress Racing", "CHV", 40, 84, 84, 17, 15, 14, 16, 13, 18),
            P(33, "A.",      "Hill",           "Hill",         "Richard Childress Racing", "CHV", 31, 66, 72, 14, 12, 11, 11, 14, 12),

            // RFK Racing
            E( 6, "B.",      "Keselowski",     "Keselowski",   "RFK Racing",               "FRD", 42, 83, 83, 15, 14, 15, 12, 19, 16),
            E(17, "C.",      "Buescher",       "Buescher",     "RFK Racing",               "FRD", 33, 82, 83, 11, 15, 17, 15, 16, 15),
            E(60, "R.",      "Preece",         "Preece",       "RFK Racing",               "FRD", 35, 74, 75, 15, 13, 12, 12, 16, 15),

            // Spire Motorsports
            E( 7, "D.",      "Suarez",         "Suarez",       "Spire Motorsports",        "CHV", 34, 74, 75, 14, 13, 12, 15, 16, 12), // VERIFY seat
            E(71, "M.",      "McDowell",       "McDowell",     "Spire Motorsports",        "CHV", 41, 78, 78, 11, 14, 14, 18, 17, 12),
            E(77, "C.",      "Hocevar",        "Hocevar",      "Spire Motorsports",        "CHV", 23, 80, 90, 18, 16, 11, 13, 15, 16),

            // Front Row Motorsports
            E( 4, "N.",      "Gragson",        "Gragson",      "Front Row Motorsports",    "FRD", 27, 71, 76, 16, 12, 11, 12, 15, 13),
            E(34, "T.",      "Gilliland",      "Gilliland",    "Front Row Motorsports",    "FRD", 26, 71, 76, 12, 13, 12, 13, 15, 13),
            E(36, "L.",      "Riggs",          "Riggs",        "Front Row Motorsports",    "FRD", 24, 64, 78, 13, 12, 10, 11, 13, 14), // VERIFY seat
            E(38, "Z.",      "Smith",          "Z.Smith",      "Front Row Motorsports",    "FRD", 27, 70, 76, 12, 12, 12, 12, 14, 14),

            // Legacy Motor Club
            E(42, "J.",         "Nemechek",    "Nemechek",     "Legacy Motor Club",        "TYT", 29, 73, 77, 12, 13, 12, 12, 13, 15),
            E(43, "E.",      "Jones",          "Jones",        "Legacy Motor Club",        "TYT", 30, 76, 78, 11, 13, 14, 12, 17, 14),
            E(84, "J.",      "Johnson",        "Johnson",      "Legacy Motor Club",        "TYT", 50, 72, 72, 13, 12, 14, 12, 15, 16),

            // Kaulig Racing
            E(10, "T.",      "Dillon",         "T.Dillon",     "Kaulig Racing",            "CHV", 34, 66, 67, 12, 11, 12, 11, 14, 12),
            E(16, "A.",      "Allmendinger",   "Allmendinger", "Kaulig Racing",            "CHV", 44, 78, 78, 13, 14, 14, 19, 12, 14),

            // Single-car and part-time entries
            E(21, "J.",      "Berry",          "Berry",        "Wood Brothers Racing",     "FRD", 35, 77, 79, 12, 15, 13, 13, 15, 16),
            E(41, "C.",      "Custer",         "Custer",       "Haas Factory Team",        "FRD", 28, 72, 76, 12, 13, 13, 12, 13, 14),
            E(47, "R.",      "Stenhouse Jr.",  "Stenhouse",    "Hyak Motorsports",         "CHV", 38, 74, 74, 16, 12, 12, 11, 18, 13),
            E(51, "C.",      "Ware",           "Ware",         "Rick Ware Racing",         "FRD", 30, 55, 58, 10,  8,  9, 10, 11,  9),
            E(40, "K.",      "Grala",          "Grala",        "Rick Ware Racing",         "FRD", 27, 58, 64, 11, 10,  9, 14, 12, 10), // VERIFY seat
            P(44, "J.",      "Yeley",          "Yeley",        "NY Racing Team",           "CHV", 49, 50, 50, 10,  7,  9,  9, 12,  9),
            P(50, "J.",      "Bilicki",        "Bilicki",      "Garage 66",                "FRD", 31, 50, 55,  9,  7,  9, 12, 11,  8),
            P(62, "A.",      "Alfredo",        "Alfredo",      "Beard Motorsports",        "CHV", 26, 54, 62, 10,  9,  9, 10, 14,  9),
            P(66, "C.",      "Finchum",        "Finchum",      "Garage 66",                "FRD", 31, 46, 50,  9,  6,  8,  8, 11,  8),
            P(78, "K.",       "Legge",         "Legge",        "Live Fast Motorsports",    "CHV", 45, 52, 54,  9,  8,  9, 15, 10,  8),

            // Fictional — the demo's own driver, the one the player is. A veteran in the last seasons of a
            // championship-winning career, raced the Earnhardt Sr. way: maximum aggression, a master of the
            // draft and the short tracks, still consistent, but the one-lap speed has gone and his ability
            // has peaked (potential = current). Paint: Resources/cup26livery89.
            E(89, "A.",      "Emerson",        "Emerson",      "Emerson Motorsports",      "CHV", 48, 84, 84, 20, 13, 16, 12, 20, 18),
        };

        public static IReadOnlyList<Entry> Entries => Field;

        // Is this car number a part-time entry? False for a number not on the roster.
        public static bool IsPartTime(int carNumber)
        {
            foreach (var e in Field) if (e.Number == carNumber) return e.PartTime;
            return false;
        }

        // The car numbers entered for one weekend, when there are `slots` pit boxes (the player's car counts as
        // one of them). Every full-time car is in; the part-time cars fill what is left, picked by `weekendKey`
        // (the track id) so the same track always gets the same part-timers and the garage lot, the race field
        // and every session of the weekend agree without passing a list around. More full-time cars than
        // slots: all of them are still listed — dropping a full-time car is not this list's call, the spawner
        // takes the first `slots` it is given.
        public static HashSet<int> WeekendEntryList(int slots, string weekendKey)
        {
            var entered = new HashSet<int>();
            var partTime = new List<int>();
            foreach (var e in Field)
            {
                if (e.PartTime) partTime.Add(e.Number);
                else entered.Add(e.Number);
            }

            int room = slots - entered.Count;
            if (room <= 0 || partTime.Count == 0) return entered;

            // Deterministic shuffle keyed on the weekend: a stable FNV-1a hash (string.GetHashCode is not
            // guaranteed stable between runs) seeding System.Random.
            var rng = new System.Random(StableHash(weekendKey));
            for (int i = partTime.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (partTime[i], partTime[j]) = (partTime[j], partTime[i]);
            }
            for (int i = 0; i < partTime.Count && i < room; i++) entered.Add(partTime[i]);
            return entered;
        }

        static int StableHash(string key)
        {
            unchecked
            {
                uint h = 2166136261;
                if (!string.IsNullOrEmpty(key))
                    foreach (char c in key) { h ^= c; h *= 16777619; }
                return (int)(h & 0x7fffffff);
            }
        }

        // Full Driver rows for the database. Stats not in the table above are derived from CurrentAbility
        // so every driver stays internally consistent without 47 hand-tuned rows.
        public static List<Driver> BuildDrivers()
        {
            var list = new List<Driver>(Field.Length);
            foreach (var e in Field) list.Add(Expand(e));
            return list;
        }

        // One expanded Driver row, for callers resolving a single car rather than seeding the table.
        public static Driver BuildDriver(Entry e) => Expand(e);

        // Scale a 0-100 ability onto the 0-20 stat range, nudged by `offset` and clamped.
        static int FromAbility(int ability, int offset)
        {
            int v = (ability / 5) + offset;
            return v < 1 ? 1 : (v > Driver.StatMax ? Driver.StatMax : v);
        }

        static Driver Expand(Entry e)
        {
            return new Driver
            {
                FirstName = e.First, LastName = e.Last, ShortName = e.Short, Nickname = "", Age = e.Age,
                CarNumber = e.Number, TeamName = e.Team, Manufacturer = e.Manufacturer,

                ShortTracks = e.Short_, Superspeedways = e.Super, RoadCourses = e.Road,
                Speedways = FromAbility(e.Current, 0),
                DirtCourses = FromAbility(e.Current, -4),
                OpenWheel = FromAbility(e.Current, -8),

                // Craft: veterans manage fuel/tyres better than their raw pace suggests.
                FuelManagement = FromAbility(e.Current, e.Age >= 35 ? 2 : 0),
                TyreManagement = FromAbility(e.Current, e.Age >= 35 ? 2 : 0),
                Qualifying = e.Qual,
                Consistency = e.Cons,
                Aggression = e.Agg,
                Awareness = FromAbility(e.Current, e.Agg >= 16 ? -2 : 1),
                Adaptability = FromAbility(e.Current, 0),

                // Commercial standing tracks results, with a bonus for long-tenured names.
                SponsorAppeal = FromAbility(e.Current, 1),
                FanAppeal = FromAbility(e.Current, 1),
                Prestige = FromAbility(e.Current, e.Age >= 38 ? 2 : 0),

                CurrentAbility = e.Current, PotentialAbility = e.Potential,
                DebutSeason = 0, PeakAge = 0, Retired = false, RetiredSeason = 0
            };
        }
    }
}
