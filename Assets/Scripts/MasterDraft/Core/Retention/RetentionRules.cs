using System;
using System.Collections.Generic;

namespace Draftmaster.MasterDraft
{
    // ------------------------------------------------------------------------------------------------ daily rewards

    // A seven-day calendar, claimed once a local day. Missing a day never loses calendar progress - the next claim
    // pays the next slot - but it does end the login streak, which is shown (and counted for the Regular trophy).
    // After day 7 the calendar starts again at day 1.
    public static class DailyRewards
    {
        public const int Days = 7;
        public const int SeasonXpPerClaim = 100;

        static readonly RewardBundle[] Calendar =
        {
            new RewardBundle(2000),
            new RewardBundle(3000),
            new RewardBundle(0, packs: 1),
            new RewardBundle(4000),
            new RewardBundle(5000),
            new RewardBundle(6000),
            new RewardBundle(5000, packs: 2),
        };

        // What calendar slot `step` (0..6) pays, season XP included.
        public static RewardBundle RewardFor(int step)
        {
            var r = Calendar[Math.Max(0, Math.Min(Days - 1, step))].Clone();
            r.seasonXp += SeasonXpPerClaim;
            return r;
        }

        public static bool CanClaim(RetentionState r, int today) => r != null && r.loginLastDay != today;

        // The streak as it stands today: the saved streak if the last claim was today or yesterday, else broken (0).
        public static int StreakToday(RetentionState r, int today) =>
            r == null ? 0 : (r.loginLastDay == today || r.loginLastDay == today - 1) ? r.loginStreak : 0;

        // Claim today's slot. Null (and nothing changes) if today is already claimed.
        public static RewardBundle Claim(MasterDraftProfile p, int today, PaintCatalog paints = null)
        {
            var r = p.retention;
            if (!CanClaim(r, today)) return null;
            r.loginStreak = r.loginLastDay == today - 1 ? r.loginStreak + 1 : 1;
            r.loginBestStreak = Math.Max(r.loginBestStreak, r.loginStreak);
            r.loginLastDay = today;
            r.loginDaysTotal++;
            var reward = RewardFor(r.loginStep);
            r.loginStep = (r.loginStep + 1) % Days;
            return Retention.Grant(p, reward, paints, "daily", r.loginDaysTotal);
        }
    }

    // ------------------------------------------------------------------------------------------------ missions

    public enum MissionKind { Races, TopFive, Win, ShortTrack, Speedway, Superspeedway, RoadCourse, OpenPack, NewCards, Upgrade }

    public sealed class MissionDef
    {
        public readonly string id;
        public readonly MissionKind kind;
        public readonly int target;
        public readonly string title;
        public readonly RewardBundle reward;
        public readonly int weight;

        public MissionDef(string id, MissionKind kind, int target, string title, int coins, int seasonXp, int weight = 10)
        {
            this.id = id;
            this.kind = kind;
            this.target = target;
            this.title = title;
            reward = new RewardBundle(coins, 0, seasonXp);
            this.weight = weight;
        }

        public bool IsVenue => kind == MissionKind.ShortTrack || kind == MissionKind.Speedway
                               || kind == MissionKind.Superspeedway || kind == MissionKind.RoadCourse;
    }

    // Three missions a day, rolled from the pool by the profile's seed and the day (so the same player sees the same
    // three all day, wherever they look). No two of a kind, at most one "race on a ..." mission (which needs the right
    // kind of track on the player's series). One free reroll a day swaps a mission that hasn't been claimed. Claiming
    // all three pays the bonus.
    public static class Missions
    {
        public const int PerDay = 3;
        public const int FreeRerolls = 1;
        public static readonly RewardBundle Bonus = new RewardBundle(0, packs: 1, seasonXp: 300);

        public static readonly MissionDef[] Pool =
        {
            new MissionDef("races2", MissionKind.Races, 2, "Finish 2 races", 2500, 150, 14),
            new MissionDef("races3", MissionKind.Races, 3, "Finish 3 races", 3500, 200, 8),
            new MissionDef("top5", MissionKind.TopFive, 1, "Finish in the top 5", 3000, 200, 12),
            new MissionDef("top5x2", MissionKind.TopFive, 2, "Finish in the top 5 twice", 5000, 250, 5),
            new MissionDef("win", MissionKind.Win, 1, "Win a race", 5000, 250, 8),
            new MissionDef("short", MissionKind.ShortTrack, 1, "Race on a short track", 2500, 150, 5),
            new MissionDef("speedway", MissionKind.Speedway, 1, "Race on a speedway", 2500, 150, 4),
            new MissionDef("plate", MissionKind.Superspeedway, 1, "Race on a superspeedway", 2500, 150, 3),
            new MissionDef("road", MissionKind.RoadCourse, 1, "Race on a road course", 2500, 150, 3),
            new MissionDef("pack", MissionKind.OpenPack, 1, "Open a pack", 2000, 100, 12),
            new MissionDef("packs2", MissionKind.OpenPack, 2, "Open 2 packs", 3000, 150, 5),
            new MissionDef("cards", MissionKind.NewCards, 10, "Collect 10 cards", 2500, 150, 8),
            new MissionDef("upgrade", MissionKind.Upgrade, 1, "Upgrade a car", 3000, 200, 6),
        };

        public static MissionDef Def(string id)
        {
            foreach (var d in Pool) if (d.id == id) return d;
            return null;
        }

        // Roll today's three if the list is from another day. True when it rolled.
        public static bool Refresh(MasterDraftProfile p, int today)
        {
            var r = p.retention;
            if (r.missionDay == today && r.missions.Count == PerDay) return false;
            r.missionDay = today;
            r.missions.Clear();
            r.missionBonusClaimed = false;
            r.missionRerolls = 0;
            var rng = new DraftRng(p.Seed() ^ (long)today * 0x2545F4914F6CDD1DL);
            for (int i = 0; i < PerDay; i++)
            {
                var d = Pick(rng, r.missions, null);
                if (d == null) break;
                r.missions.Add(new MissionState { id = d.id });
            }
            return true;
        }

        // A weighted pick from the pool, skipping kinds already in `taken`, a second venue mission, and `except`.
        static MissionDef Pick(DraftRng rng, List<MissionState> taken, string except)
        {
            var kinds = new HashSet<MissionKind>();
            bool venue = false;
            foreach (var m in taken)
            {
                if (m.id == except) continue;
                var d = Def(m.id);
                if (d == null) continue;
                kinds.Add(d.kind);
                venue |= d.IsVenue;
            }
            int total = 0;
            foreach (var d in Pool)
                if (Allowed(d)) total += d.weight;
            if (total <= 0) return null;
            int roll = rng.Next(total);
            foreach (var d in Pool)
            {
                if (!Allowed(d)) continue;
                if (roll < d.weight) return d;
                roll -= d.weight;
            }
            return null;

            bool Allowed(MissionDef d) => d.id != except && !kinds.Contains(d.kind) && !(venue && d.IsVenue);
        }

        public static bool Complete(MissionState m)
        {
            var d = m != null ? Def(m.id) : null;
            return d != null && m.progress >= d.target;
        }

        // Progress on every unclaimed mission of this kind.
        public static void Record(MasterDraftProfile p, MissionKind kind, int amount = 1)
        {
            if (amount <= 0) return;
            foreach (var m in p.retention.missions)
            {
                var d = Def(m.id);
                if (d == null || d.kind != kind || m.claimed) continue;
                m.progress = Math.Min(d.target, m.progress + amount);
            }
        }

        public static RewardBundle Claim(MasterDraftProfile p, int index, PaintCatalog paints = null)
        {
            var r = p.retention;
            if (index < 0 || index >= r.missions.Count) return null;
            var m = r.missions[index];
            if (m.claimed || !Complete(m)) return null;
            m.claimed = true;
            r.missionsCompleted++;
            return Retention.Grant(p, Def(m.id).reward.Clone(), paints, "mission", r.missionsCompleted);
        }

        public static bool BonusReady(RetentionState r)
        {
            if (r.missionBonusClaimed || r.missions.Count < PerDay) return false;
            foreach (var m in r.missions) if (!m.claimed) return false;
            return true;
        }

        public static RewardBundle ClaimBonus(MasterDraftProfile p, PaintCatalog paints = null)
        {
            var r = p.retention;
            if (!BonusReady(r)) return null;
            r.missionBonusClaimed = true;
            return Retention.Grant(p, Bonus.Clone(), paints, "missionbonus", r.missionDay);
        }

        public static bool CanReroll(RetentionState r, int index) =>
            r.missionRerolls < FreeRerolls && index >= 0 && index < r.missions.Count && !r.missions[index].claimed;

        // Swap mission `index` for one of a kind not already on the list. False if it can't (no reroll left, claimed).
        public static bool Reroll(MasterDraftProfile p, int index)
        {
            var r = p.retention;
            if (!CanReroll(r, index)) return false;
            var rng = new DraftRng(p.Seed() ^ (long)r.missionDay * 0x2545F4914F6CDD1DL ^ (long)(r.missionRerolls + 1) * 0x9E3779B9L);
            var d = Pick(rng, r.missions, r.missions[index].id);
            if (d == null) return false;
            r.missions[index] = new MissionState { id = d.id };
            r.missionRerolls++;
            return true;
        }
    }

    // ------------------------------------------------------------------------------------------------ free packs

    // A free Standard pack every IntervalHours of real time, up to MaxBanked waiting. While the bank is full the clock
    // stops, so leaving them unclaimed earns nothing extra. A brand-new player's first is ready at once.
    public static class FreePacks
    {
        public const int IntervalHours = 4;
        public const int MaxBanked = 2;
        public static readonly long IntervalTicks = TimeSpan.FromHours(IntervalHours).Ticks;

        // Bank whatever the clock has earned since last time.
        public static void Tick(RetentionState r, DateTime utc)
        {
            long now = utc.Ticks;
            if (r.freePackNextUtcTicks <= 0)
            {
                r.freePacksBanked = Math.Max(1, r.freePacksBanked);
                r.freePackNextUtcTicks = now + IntervalTicks;
                return;
            }
            while (r.freePacksBanked < MaxBanked && now >= r.freePackNextUtcTicks)
            {
                r.freePacksBanked++;
                r.freePackNextUtcTicks += IntervalTicks;
            }
            if (r.freePacksBanked >= MaxBanked && r.freePackNextUtcTicks < now) r.freePackNextUtcTicks = now + IntervalTicks;
            // A clock wound back a long way: don't make the player wait longer than one interval from now.
            if (r.freePackNextUtcTicks > now + IntervalTicks) r.freePackNextUtcTicks = now + IntervalTicks;
        }

        // Banked count as of `utc`, without changing anything (badges).
        public static int Peek(RetentionState r, DateTime utc)
        {
            var copy = new RetentionState { freePackNextUtcTicks = r.freePackNextUtcTicks, freePacksBanked = r.freePacksBanked };
            Tick(copy, utc);
            return copy.freePacksBanked;
        }

        // Time until the next one banks; zero while the bank is full.
        public static TimeSpan UntilNext(RetentionState r, DateTime utc)
        {
            var copy = new RetentionState { freePackNextUtcTicks = r.freePackNextUtcTicks, freePacksBanked = r.freePacksBanked };
            Tick(copy, utc);
            if (copy.freePacksBanked >= MaxBanked) return TimeSpan.Zero;
            return TimeSpan.FromTicks(Math.Max(0, copy.freePackNextUtcTicks - utc.Ticks));
        }

        // Move one banked free pack to the unopened pile. Null if none is banked.
        public static RewardBundle Claim(MasterDraftProfile p, DateTime utc)
        {
            var r = p.retention;
            Tick(r, utc);
            if (r.freePacksBanked <= 0) return null;
            if (r.freePacksBanked >= MaxBanked) r.freePackNextUtcTicks = utc.Ticks + IntervalTicks;   // the clock restarts
            r.freePacksBanked--;
            return Retention.Grant(p, new RewardBundle(0, packs: 1), null, "freepack", 0);
        }
    }

    // ------------------------------------------------------------------------------------------------ season

    // Four-week seasons with a 30-tier reward track, climbed with season XP (races, missions, the daily reward). A new
    // season starts the track again; anything reached and not taken in the old one is handed over when it ends rather
    // than lost (Retention.Refresh reports it).
    public static class Season
    {
        public const int LengthDays = 28;
        public const int Tiers = 30;
        public const int XpPerTier = 1000;

        public static int IdFor(int day) => (int)Math.Floor(day / (double)LengthDays);
        public static int Number(int seasonId) => seasonId + 1;
        public static int DaysLeft(int day) => (IdFor(day) + 1) * LengthDays - day;

        // Tiers reached with this much XP (0..Tiers).
        public static int TierFor(int xp) => Math.Max(0, Math.Min(Tiers, xp / XpPerTier));

        // 0..1 through the tier being worked on (1 at the top).
        public static float TierProgress(int xp) =>
            TierFor(xp) >= Tiers ? 1f : (xp % XpPerTier) / (float)XpPerTier;

        public static RewardBundle RewardFor(int tier)
        {
            if (tier < 1 || tier > Tiers) return new RewardBundle();
            if (tier == Tiers) return new RewardBundle(25000, packs: 3, paints: 1);
            if (tier == 15) return new RewardBundle(10000, paints: 1);
            if (tier % 5 == 0) return new RewardBundle(5000, packs: tier >= 20 ? 2 : 1);
            return new RewardBundle(2000 + (tier / 5) * 1000);
        }

        public static bool Claimed(RetentionState r, int tier) => r.seasonClaimed.Contains(tier);

        public static int ClaimableCount(RetentionState r)
        {
            int reached = TierFor(r.seasonXp), n = 0;
            for (int t = 1; t <= reached; t++) if (!Claimed(r, t)) n++;
            return n;
        }

        public static RewardBundle Claim(MasterDraftProfile p, int tier, PaintCatalog paints = null)
        {
            var r = p.retention;
            if (tier < 1 || tier > TierFor(r.seasonXp) || Claimed(r, tier)) return null;
            r.seasonClaimed.Add(tier);
            return Retention.Grant(p, RewardFor(tier), paints, "season" + r.seasonId, tier);
        }

        // Every tier reached and not taken, taken.
        public static RewardBundle ClaimAll(MasterDraftProfile p, PaintCatalog paints = null)
        {
            var total = new RewardBundle();
            int reached = TierFor(p.retention.seasonXp);
            for (int t = 1; t <= reached; t++) total.Add(Claim(p, t, paints));
            return total;
        }
    }

    // ------------------------------------------------------------------------------------------------ trophies

    public sealed class TrophyDef
    {
        public readonly string id;
        public readonly string title;
        public readonly string unit;          // "races" - "25 races"
        public readonly int[] thresholds;     // bronze, silver, gold
        public readonly Func<MasterDraftProfile, int> count;

        public TrophyDef(string id, string title, string unit, int[] thresholds, Func<MasterDraftProfile, int> count)
        {
            this.id = id;
            this.title = title;
            this.unit = unit;
            this.thresholds = thresholds;
            this.count = count;
        }
    }

    // Lifetime milestones in three tiers, each claimed once.
    public static class Trophies
    {
        public const int TierCount = 3;
        public static readonly string[] TierNames = { "Bronze", "Silver", "Gold" };

        public static readonly TrophyDef[] All =
        {
            new TrophyDef("racer", "Racer", "races", new[] { 5, 25, 100 }, p => p.racesRun),
            new TrophyDef("winner", "Winner", "wins", new[] { 1, 10, 50 }, p => p.wins),
            new TrophyDef("frontrunner", "Front Runner", "top 5s", new[] { 5, 25, 100 }, p => p.retention.topFives),
            new TrophyDef("champion", "Champion", "titles", new[] { 1, 3, 10 }, Titles),
            new TrophyDef("packrat", "Pack Rat", "packs opened", new[] { 5, 25, 100 }, p => p.packsOpened),
            new TrophyDef("collector", "Collector", "cards", new[] { 25, 75, 200 }, p => p.cards.Count),
            new TrophyDef("painter", "Painter", "paints", new[] { 3, 10, 25 }, p => p.paints.Count),
            new TrophyDef("mechanic", "Mechanic", "upgrades", new[] { 1, 10, 30 }, p => p.retention.upgrades),
            new TrophyDef("taskmaster", "Taskmaster", "missions", new[] { 5, 25, 100 }, p => p.retention.missionsCompleted),
            new TrophyDef("regular", "Regular", "day streak", new[] { 3, 7, 30 }, p => p.retention.loginBestStreak),
        };

        static readonly RewardBundle[] TierRewards =
        {
            new RewardBundle(2000),
            new RewardBundle(5000, packs: 1),
            new RewardBundle(15000, packs: 2),
        };

        static int Titles(MasterDraftProfile p)
        {
            int n = 0;
            foreach (var s in p.seriesRecords) if (s != null) n += Math.Max(0, s.titles);
            return n;
        }

        public static TrophyDef Def(string id)
        {
            foreach (var d in All) if (d.id == id) return d;
            return null;
        }

        public static RewardBundle RewardFor(int tier) => TierRewards[Math.Max(1, Math.Min(TierCount, tier)) - 1].Clone();

        public static int TierClaimed(RetentionState r, string id)
        {
            foreach (var t in r.trophies) if (t.id == id) return t.tierClaimed;
            return 0;
        }

        // Tiers this trophy's count has reached (0..3).
        public static int TierReached(MasterDraftProfile p, TrophyDef d)
        {
            int c = d.count(p), tier = 0;
            for (int i = 0; i < d.thresholds.Length; i++) if (c >= d.thresholds[i]) tier = i + 1;
            return tier;
        }

        public static int ClaimableCount(MasterDraftProfile p)
        {
            int n = 0;
            foreach (var d in All) n += Math.Max(0, TierReached(p, d) - TierClaimed(p.retention, d.id));
            return n;
        }

        // Claim the next tier of this trophy. Null if it isn't reached.
        public static RewardBundle Claim(MasterDraftProfile p, string id, PaintCatalog paints = null)
        {
            var d = Def(id);
            if (d == null) return null;
            var r = p.retention;
            int claimed = TierClaimed(r, id);
            if (claimed >= TierReached(p, d)) return null;
            int tier = claimed + 1;
            var state = r.trophies.Find(t => t.id == id);
            if (state == null) r.trophies.Add(state = new TrophyState { id = id });
            state.tierClaimed = tier;
            return Retention.Grant(p, RewardFor(tier), paints, "trophy" + id, tier);
        }
    }

    // ------------------------------------------------------------------------------------------------ the facade

    // What happened when the clock was read on entering the mode (Retention.Refresh).
    public class RetentionRefresh
    {
        public bool newDay;            // a day the player hasn't been welcomed on yet
        public bool newMissions;
        public bool newSeason;
        public RewardBundle seasonCarried;   // the old season's untaken tiers, handed over (null if none)
    }

    public static class Retention
    {
        public const int PaintFallbackCoins = 5000;
        public const int RaceSeasonXp = 100, TopFiveSeasonXp = 50, WinSeasonXp = 100;

        // Bring everything up to now: today's missions, this season, the free-pack clock. Call on entering the mode
        // and before showing anything time-based.
        public static RetentionRefresh Refresh(MasterDraftProfile p, DateTime local, DateTime utc, PaintCatalog paints = null)
        {
            var r = p.retention;
            int today = DraftClock.Day(local);
            var report = new RetentionRefresh { newMissions = Missions.Refresh(p, today) };

            int season = Season.IdFor(today);
            if (r.seasonId != season)
            {
                if (r.seasonId != int.MinValue && Season.ClaimableCount(r) > 0)
                {
                    var carried = Season.ClaimAll(p, paints);
                    if (!carried.IsEmpty) report.seasonCarried = carried;
                }
                report.newSeason = r.seasonId != int.MinValue;
                r.seasonId = season;
                r.seasonXp = 0;
                r.seasonClaimed.Clear();
            }

            FreePacks.Tick(r, utc);

            if (r.welcomeDay != today)
            {
                r.welcomeDay = today;
                report.newDay = true;
            }
            return report;
        }

        public static RetentionBadges Badges(MasterDraftProfile p, DateTime local, DateTime utc)
        {
            var r = p.retention;
            int today = DraftClock.Day(local);
            int missions = 0;
            if (r.missionDay == today)
            {
                foreach (var m in r.missions) if (!m.claimed && Missions.Complete(m)) missions++;
                if (Missions.BonusReady(r)) missions++;
            }
            return new RetentionBadges
            {
                daily = DailyRewards.CanClaim(r, today),
                missions = missions,
                season = Season.IdFor(today) == r.seasonId ? Season.ClaimableCount(r) : 0,
                trophies = Trophies.ClaimableCount(p),
                freePacks = FreePacks.Peek(r, utc),
                packsOwned = r.packsOwned,
            };
        }

        // Hand a reward over: coins, packs onto the pile, season XP, and for each paint an alt paint the player hasn't
        // got (picked by the profile's seed and `context`/`n`, so the same claim always gives the same paint), or
        // PaintFallbackCoins when they have them all or there's no catalogue. Returns the bundle as granted.
        public static RewardBundle Grant(MasterDraftProfile p, RewardBundle reward, PaintCatalog paints, string context, int n)
        {
            if (reward == null) return null;
            var r = p.retention;
            var granted = reward.Clone();
            granted.paintIds = new List<string>();
            for (int i = 0; i < reward.paints; i++)
            {
                string id = PickPaint(p, paints, context, n * 31 + i);
                if (id != null && PaintCollection.Award(p.paints, paints, id)) granted.paintIds.Add(id);
                else granted.coins += PaintFallbackCoins;
            }
            granted.paints = granted.paintIds.Count;
            p.coins = (int)Math.Min(int.MaxValue, (long)p.coins + Math.Max(0, granted.coins));
            r.packsOwned += Math.Max(0, granted.packs);
            r.seasonXp += Math.Max(0, granted.seasonXp);
            return granted;
        }

        static string PickPaint(MasterDraftProfile p, PaintCatalog paints, string context, int n)
        {
            if (paints == null) return null;
            var pool = new List<string>();
            foreach (var d in paints.Paints)
                if (d.alt > 0 && !PaintCollection.Owns(p.paints, d.id)) pool.Add(d.id);
            if (pool.Count == 0) return null;
            var rng = new DraftRng(p.Seed() ^ DraftRng.Hash(context ?? "") ^ (long)n * 0x5851F42D4C957F2DL);
            return pool[rng.Next(pool.Count)];
        }

        // --- What the rest of the mode tells us ---------------------------------------------------------------

        // A race finished (any kind: championship round, challenge, quick race). position 1-based, 0 = unclassified.
        public static void RecordRace(MasterDraftProfile p, int position)
        {
            var r = p.retention;
            Missions.Record(p, MissionKind.Races);
            int xp = RaceSeasonXp;
            if (position >= 1 && position <= 5)
            {
                r.topFives++;
                Missions.Record(p, MissionKind.TopFive);
                xp += TopFiveSeasonXp;
            }
            if (position == 1)
            {
                Missions.Record(p, MissionKind.Win);
                xp += WinSeasonXp;
            }
            r.seasonXp += xp;
        }

        // ...and the kind of track it was at (the runtime knows the venue; Core's race scoring doesn't).
        public static void RecordVenue(MasterDraftProfile p, TrackKind kind)
        {
            switch (kind)
            {
                case TrackKind.ShortTrack: Missions.Record(p, MissionKind.ShortTrack); break;
                case TrackKind.Speedway: Missions.Record(p, MissionKind.Speedway); break;
                case TrackKind.Superspeedway: Missions.Record(p, MissionKind.Superspeedway); break;
                case TrackKind.RoadCourse: Missions.Record(p, MissionKind.RoadCourse); break;
            }
        }

        public static void RecordPackOpened(MasterDraftProfile p, int cards)
        {
            Missions.Record(p, MissionKind.OpenPack);
            Missions.Record(p, MissionKind.NewCards, cards);
        }

        public static void RecordUpgrade(MasterDraftProfile p)
        {
            p.retention.upgrades++;
            Missions.Record(p, MissionKind.Upgrade);
        }
    }
}

namespace Draftmaster.MasterDraft
{
    public class ClaimResult
    {
        public bool ok;
        public string error;
        public RewardBundle reward;   // as granted; null for a reroll

        public static ClaimResult Fail(string why) => new ClaimResult { ok = false, error = why };
    }

    // One door for every claim, so a backend is a single call (and online, a single Cloud Code endpoint).
    // `index` picks a mission or season tier; `id` a trophy.
    public static class RetentionOps
    {
        public static ClaimResult Claim(MasterDraftProfile p, ClaimKind kind, int index, string id,
                                        DateTime local, DateTime utc, PaintCatalog paints = null)
        {
            if (p == null) return ClaimResult.Fail("No profile loaded.");
            Retention.Refresh(p, local, utc, paints);
            int today = DraftClock.Day(local);
            RewardBundle reward;
            switch (kind)
            {
                case ClaimKind.Daily:
                    reward = DailyRewards.Claim(p, today, paints);
                    return reward != null ? Ok(reward) : ClaimResult.Fail("Today's reward is already claimed. Back tomorrow!");
                case ClaimKind.Mission:
                    reward = Missions.Claim(p, index, paints);
                    return reward != null ? Ok(reward) : ClaimResult.Fail("That mission isn't finished yet.");
                case ClaimKind.MissionBonus:
                    reward = Missions.ClaimBonus(p, paints);
                    return reward != null ? Ok(reward) : ClaimResult.Fail("Claim all three missions first.");
                case ClaimKind.MissionReroll:
                    return Missions.Reroll(p, index) ? new ClaimResult { ok = true }
                                                     : ClaimResult.Fail("No rerolls left today.");
                case ClaimKind.FreePack:
                    reward = FreePacks.Claim(p, utc);
                    return reward != null ? Ok(reward)
                        : ClaimResult.Fail($"Next free pack in {DraftClock.Short(FreePacks.UntilNext(p.retention, utc))}.");
                case ClaimKind.SeasonTier:
                    reward = index <= 0 ? Season.ClaimAll(p, paints) : Season.Claim(p, index, paints);
                    return reward != null && !reward.IsEmpty ? Ok(reward) : ClaimResult.Fail("Nothing to claim on the season track yet.");
                case ClaimKind.Trophy:
                    reward = Trophies.Claim(p, id, paints);
                    return reward != null ? Ok(reward) : ClaimResult.Fail("Not there yet.");
                default:
                    return ClaimResult.Fail("Unknown claim.");
            }
        }

        static ClaimResult Ok(RewardBundle reward) => new ClaimResult { ok = true, reward = reward };
    }
}
