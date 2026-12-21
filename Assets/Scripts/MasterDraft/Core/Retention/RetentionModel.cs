using System;
using System.Collections.Generic;

namespace Draftmaster.MasterDraft
{
    // The reasons to come back to Master Draft each day, the way the big mobile games do it: a daily reward calendar
    // and login streak, three daily missions, a free pack that refills on a timer, a season track that resets every
    // four weeks, and trophies for lifetime milestones. This file is the saved state and the shared pieces; the rules
    // are in RetentionRules.cs. Everything is pure and clock-in (the caller passes the time), so it tests headless and
    // can move into Cloud Code unchanged - online, the server's clock must be the one passed, or a player could wind
    // their phone's clock forward for rewards.
    //
    // One currency, as the rest of the mode (coins); rewards are coins, packs (opened from the Packs tab whenever the
    // player likes), season XP and, rarely, a shiny alt paint.

    // What the mode counts days in. Day 0 is Monday 14 December 2026, so the first season is Season 1. The daily reset
    // is the player's own local midnight (pass local time), the free-pack timer runs on real elapsed time (pass UTC).
    public static class DraftClock
    {
        public static readonly DateTime Epoch = new DateTime(2026, 12, 14);

        public static int Day(DateTime local) => (int)Math.Floor((local.Date - Epoch).TotalDays);

        // Time left until the next local midnight.
        public static TimeSpan UntilNextDay(DateTime local) => local.Date.AddDays(1) - local;

        // "5h 12m", "12m", "45s" - a countdown short enough for a tile.
        public static string Short(TimeSpan t)
        {
            if (t < TimeSpan.Zero) t = TimeSpan.Zero;
            if (t.TotalDays >= 1) return $"{(int)t.TotalDays}d {t.Hours}h";
            if (t.TotalHours >= 1) return $"{(int)t.TotalHours}h {t.Minutes}m";
            if (t.TotalMinutes >= 1) return $"{(int)t.TotalMinutes}m";
            return $"{Math.Max(0, (int)Math.Ceiling(t.TotalSeconds))}s";
        }
    }

    // A reward: any mix of coins, packs (into the player's unopened pile), season XP and shiny alt paints. When it has
    // been granted, `paintIds` names the paints that were actually handed over (a paint the player already had all of
    // becomes PaintFallbackCoins instead, added to `coins`).
    [Serializable]
    public class RewardBundle
    {
        public int coins;
        public int packs;
        public int seasonXp;
        public int paints;
        public List<string> paintIds = new();

        public RewardBundle() { }

        public RewardBundle(int coins, int packs = 0, int seasonXp = 0, int paints = 0)
        {
            this.coins = coins;
            this.packs = packs;
            this.seasonXp = seasonXp;
            this.paints = paints;
        }

        public bool IsEmpty => coins <= 0 && packs <= 0 && seasonXp <= 0 && paints <= 0;

        public RewardBundle Clone() => new RewardBundle(coins, packs, seasonXp, paints)
        {
            paintIds = new List<string>(paintIds ?? new List<string>()),
        };

        public void Add(RewardBundle other)
        {
            if (other == null) return;
            coins += other.coins;
            packs += other.packs;
            seasonXp += other.seasonXp;
            paints += other.paints;
            if (other.paintIds != null) (paintIds ??= new List<string>()).AddRange(other.paintIds);
        }

        // "5,000 coins + 1 pack" - the headline, no season XP (shown on its own bar).
        public string Describe()
        {
            var parts = new List<string>();
            if (coins > 0) parts.Add($"{coins:N0} coins");
            if (packs > 0) parts.Add(packs == 1 ? "1 pack" : $"{packs} packs");
            if (paints > 0) parts.Add(paints == 1 ? "Shiny paint" : $"{paints} shiny paints");
            if (parts.Count == 0 && seasonXp > 0) parts.Add($"{seasonXp} season XP");
            return string.Join(" + ", parts);
        }
    }

    [Serializable]
    public class MissionState
    {
        public string id = "";
        public int progress;
        public bool claimed;
    }

    [Serializable]
    public class TrophyState
    {
        public string id = "";
        public int tierClaimed;   // 0 = none; 1 bronze, 2 silver, 3 gold
    }

    // Everything the daily systems remember, in the profile (MasterDraftProfile.retention).
    [Serializable]
    public class RetentionState
    {
        // --- Daily reward calendar and login streak
        public int loginLastDay = int.MinValue;   // DraftClock day of the last claim
        public int loginStep;                     // the calendar slot the next claim pays (0..6)
        public int loginStreak;                   // consecutive days claimed, ending on loginLastDay
        public int loginBestStreak;
        public int loginDaysTotal;

        // --- Daily missions
        public int missionDay = int.MinValue;     // the day the list was rolled for
        public List<MissionState> missions = new();
        public bool missionBonusClaimed;
        public int missionRerolls;                // used today
        public int missionsCompleted;             // lifetime, claimed

        // --- Free pack timer and the unopened pile
        public long freePackNextUtcTicks;         // 0 = never started (a new player's first one is ready)
        public int freePacksBanked;
        public int packsOwned;                    // unopened Standard packs won as rewards

        // --- Season track
        public int seasonId = int.MinValue;
        public int seasonXp;
        public List<int> seasonClaimed = new();   // tiers (1-based) already taken

        // --- Trophies and the lifetime counts only they need
        public List<TrophyState> trophies = new();
        public int upgrades;
        public int topFives;

        // --- The welcome card on the first visit of a day
        public int welcomeDay = int.MinValue;

        public void RestoreLists()
        {
            missions ??= new List<MissionState>();
            missions.RemoveAll(m => m == null || string.IsNullOrEmpty(m.id));
            seasonClaimed ??= new List<int>();
            trophies ??= new List<TrophyState>();
            trophies.RemoveAll(t => t == null || string.IsNullOrEmpty(t.id));
        }

        public void Sanitise()
        {
            RestoreLists();
            loginStep = Math.Max(0, Math.Min(DailyRewards.Days - 1, loginStep));
            loginStreak = Math.Max(0, loginStreak);
            loginBestStreak = Math.Max(loginBestStreak, loginStreak);
            loginDaysTotal = Math.Max(0, loginDaysTotal);
            missionRerolls = Math.Max(0, missionRerolls);
            missionsCompleted = Math.Max(0, missionsCompleted);
            foreach (var m in missions) m.progress = Math.Max(0, m.progress);
            freePacksBanked = Math.Max(0, Math.Min(FreePacks.MaxBanked, freePacksBanked));
            if (freePackNextUtcTicks < 0) freePackNextUtcTicks = 0;
            packsOwned = Math.Max(0, packsOwned);
            seasonXp = Math.Max(0, seasonXp);
            var seen = new HashSet<int>();
            seasonClaimed.RemoveAll(t => t < 1 || t > Season.Tiers || !seen.Add(t));
            var ids = new HashSet<string>(StringComparer.Ordinal);
            trophies.RemoveAll(t => !ids.Add(t.id));
            foreach (var t in trophies) t.tierClaimed = Math.Max(0, Math.Min(Trophies.TierCount, t.tierClaimed));
            upgrades = Math.Max(0, upgrades);
            topFives = Math.Max(0, topFives);
        }
    }

    // Which claim a backend call is for (IMasterDraftBackend.Claim).
    public enum ClaimKind { Daily = 0, Mission = 1, MissionBonus = 2, MissionReroll = 3, FreePack = 4, SeasonTier = 5, Trophy = 6 }

    // How many things are waiting to be claimed - the red count badges on the menu's tabs.
    public struct RetentionBadges
    {
        public bool daily;
        public int missions;     // completed and unclaimed, plus the all-three bonus once it's earned
        public int season;       // tiers reached and not taken
        public int trophies;     // trophy tiers reached and not taken
        public int freePacks;    // banked free packs
        public int packsOwned;   // unopened packs

        public int Home => (daily ? 1 : 0) + missions + season + trophies;
        public int Packs => freePacks + packsOwned;
    }
}
