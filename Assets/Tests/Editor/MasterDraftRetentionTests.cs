using System;
using System.Collections.Generic;
using System.Linq;
using Draftmaster.MasterDraft;
using NUnit.Framework;

// Master Draft's daily systems (Core/Retention): the daily reward calendar and login streak, daily missions, the
// free-pack timer, the season track and trophies, and how they ride in the profile. Engine-free, so it also runs
// under `dotnet test Tools/HeadlessTests`.
public class MasterDraftRetentionTests
{
    static readonly DateTime Monday = new DateTime(2026, 12, 21, 9, 0, 0);

    static MasterDraftProfile Profile(string id = "local-test") => MasterDraftProfile.New(id);

    static PaintCatalog Paints() => new PaintCatalog(new PaintsFile
    {
        paints = new List<PaintDef>
        {
            new PaintDef { id = "cup26_9", carset = "cup26", number = 9, alt = 0, rarity = 1, livery = "l9" },
            new PaintDef { id = "cup26_9_alt1", carset = "cup26", number = 9, alt = 1, rarity = 3, livery = "l9a" },
            new PaintDef { id = "cup26_5_alt1", carset = "cup26", number = 5, alt = 1, rarity = 2, livery = "l5a" },
        },
    });

    // ------------------------------------------------------------------ clock

    [Test]
    public void DayCountsLocalMidnights()
    {
        Assert.AreEqual(0, DraftClock.Day(new DateTime(2026, 12, 14, 0, 0, 1)));
        Assert.AreEqual(7, DraftClock.Day(Monday));
        Assert.AreEqual(7, DraftClock.Day(new DateTime(2026, 12, 21, 23, 59, 59)));
        Assert.AreEqual(-1, DraftClock.Day(new DateTime(2026, 12, 13, 12, 0, 0)));
        Assert.AreEqual(TimeSpan.FromHours(15), DraftClock.UntilNextDay(Monday));
        Assert.AreEqual("4h 0m", DraftClock.Short(TimeSpan.FromHours(4)));
        Assert.AreEqual("12m", DraftClock.Short(TimeSpan.FromMinutes(12.5)));
    }

    // ------------------------------------------------------------------ daily reward

    [Test]
    public void DailyClaimsOncePerDay()
    {
        var p = Profile();
        int coins = p.coins;
        var r = DailyRewards.Claim(p, 7);
        Assert.IsNotNull(r);
        Assert.AreEqual(coins + DailyRewards.RewardFor(0).coins, p.coins);
        Assert.AreEqual(DailyRewards.SeasonXpPerClaim, p.retention.seasonXp);
        Assert.IsNull(DailyRewards.Claim(p, 7), "twice in a day");
        Assert.IsFalse(DailyRewards.CanClaim(p.retention, 7));
        Assert.IsTrue(DailyRewards.CanClaim(p.retention, 8));
    }

    [Test]
    public void StreakBreaksButCalendarKeepsItsPlace()
    {
        var p = Profile();
        DailyRewards.Claim(p, 10);
        DailyRewards.Claim(p, 11);
        DailyRewards.Claim(p, 12);
        Assert.AreEqual(3, p.retention.loginStreak);
        Assert.AreEqual(3, p.retention.loginStep);
        Assert.AreEqual(0, DailyRewards.StreakToday(p.retention, 14), "a missed day shows a broken streak");

        DailyRewards.Claim(p, 14);
        Assert.AreEqual(1, p.retention.loginStreak, "streak restarts");
        Assert.AreEqual(3, p.retention.loginBestStreak);
        Assert.AreEqual(4, p.retention.loginStep, "the calendar carries on from day 4, not day 1");
    }

    [Test]
    public void CalendarWrapsAfterDaySevenAndDaySevenPaysPacks()
    {
        var p = Profile();
        RewardBundle last = null;
        for (int d = 0; d < DailyRewards.Days; d++) last = DailyRewards.Claim(p, d);
        Assert.Greater(last.packs, 0, "day 7 is the big one");
        Assert.AreEqual(0, p.retention.loginStep);
        Assert.AreEqual(3, p.retention.packsOwned, "day 3's pack and day 7's two");
    }

    // ------------------------------------------------------------------ missions

    [Test]
    public void MissionsRollThreeDistinctKindsSameAllDay()
    {
        var p = Profile();
        Assert.IsTrue(Missions.Refresh(p, 7));
        var ids = p.retention.missions.Select(m => m.id).ToList();
        Assert.AreEqual(Missions.PerDay, ids.Count);
        var kinds = ids.Select(i => Missions.Def(i).kind).ToList();
        Assert.AreEqual(kinds.Count, kinds.Distinct().Count(), "no two of a kind");
        Assert.LessOrEqual(ids.Count(i => Missions.Def(i).IsVenue), 1, "at most one venue mission");

        Assert.IsFalse(Missions.Refresh(p, 7), "same day: kept");
        CollectionAssert.AreEqual(ids, p.retention.missions.Select(m => m.id).ToList());

        var again = Profile();
        Missions.Refresh(again, 7);
        CollectionAssert.AreEqual(ids, again.retention.missions.Select(m => m.id).ToList(), "seeded by player and day");
    }

    [Test]
    public void MissionsVaryAcrossDays()
    {
        var p = Profile();
        var seen = new HashSet<string>();
        for (int d = 0; d < 20; d++)
        {
            Missions.Refresh(p, d);
            foreach (var m in p.retention.missions) seen.Add(m.id);
        }
        Assert.Greater(seen.Count, 6);
    }

    [Test]
    public void RacesProgressMissionsAndClaimPays()
    {
        var p = Profile();
        p.retention.missionDay = 7;
        p.retention.missions = new List<MissionState>
        {
            new MissionState { id = "races2" }, new MissionState { id = "win" }, new MissionState { id = "pack" },
        };
        Retention.RecordRace(p, 1);
        Assert.AreEqual(1, p.retention.missions[0].progress);
        Assert.IsTrue(Missions.Complete(p.retention.missions[1]));
        Assert.IsNull(Missions.Claim(p, 0), "1/2 isn't done");

        Retention.RecordRace(p, 12);
        Assert.AreEqual(2, p.retention.missions[0].progress);
        Retention.RecordRace(p, 12);
        Assert.AreEqual(2, p.retention.missions[0].progress, "progress stops at the target");

        int coins = p.coins;
        var r = Missions.Claim(p, 0);
        Assert.AreEqual(coins + Missions.Def("races2").reward.coins, p.coins);
        Assert.IsNull(Missions.Claim(p, 0), "claimed once");
        Missions.Claim(p, 1);
        Assert.IsFalse(Missions.BonusReady(p.retention));

        ProfileOps.OpenOwnedPack(p, null);   // nothing owned: fails, records nothing
        Retention.RecordPackOpened(p, 6);
        Missions.Claim(p, 2);
        Assert.IsTrue(Missions.BonusReady(p.retention));
        int packs = p.retention.packsOwned;
        Assert.IsNotNull(Missions.ClaimBonus(p));
        Assert.AreEqual(packs + 1, p.retention.packsOwned);
        Assert.IsNull(Missions.ClaimBonus(p));
        Assert.AreEqual(3, p.retention.missionsCompleted);
    }

    [Test]
    public void RerollSwapsOnceAndAvoidsDuplicates()
    {
        var p = Profile();
        Missions.Refresh(p, 7);
        string before = p.retention.missions[1].id;
        Assert.IsTrue(Missions.Reroll(p, 1));
        Assert.AreNotEqual(before, p.retention.missions[1].id);
        var kinds = p.retention.missions.Select(m => Missions.Def(m.id).kind).ToList();
        Assert.AreEqual(kinds.Count, kinds.Distinct().Count());
        Assert.IsFalse(Missions.Reroll(p, 0), "one a day");
        Missions.Refresh(p, 8);
        Assert.IsTrue(Missions.CanReroll(p.retention, 0), "fresh reroll tomorrow");
    }

    // ------------------------------------------------------------------ free packs

    [Test]
    public void FreePackFirstIsReadyThenEveryFourHoursUpToTwo()
    {
        var r = new RetentionState();
        var t0 = new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);
        FreePacks.Tick(r, t0);
        Assert.AreEqual(1, r.freePacksBanked, "a new player's first is ready");

        var p = Profile();
        p.retention = r;
        Assert.IsNotNull(FreePacks.Claim(p, t0));
        Assert.AreEqual(0, r.freePacksBanked);
        Assert.AreEqual(1, r.packsOwned);
        Assert.IsNull(FreePacks.Claim(p, t0.AddHours(1)));
        Assert.AreEqual(TimeSpan.FromHours(3), FreePacks.UntilNext(r, t0.AddHours(1)));

        Assert.AreEqual(1, FreePacks.Peek(r, t0.AddHours(4)));
        Assert.AreEqual(2, FreePacks.Peek(r, t0.AddDays(3)), "banks at most two");
        FreePacks.Tick(r, t0.AddDays(3));
        Assert.AreEqual(TimeSpan.Zero, FreePacks.UntilNext(r, t0.AddDays(3)), "clock stops while full");

        FreePacks.Claim(p, t0.AddDays(3));
        Assert.AreEqual(1, r.freePacksBanked);
        Assert.AreEqual(TimeSpan.FromHours(4), FreePacks.UntilNext(r, t0.AddDays(3)), "taking from a full bank restarts the clock");
    }

    [Test]
    public void FreePackClockWoundBackWaitsNoMoreThanOneInterval()
    {
        var r = new RetentionState { freePacksBanked = 0, freePackNextUtcTicks = new DateTime(2027, 6, 1).Ticks };
        var now = new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);
        Assert.AreEqual(TimeSpan.FromHours(4), FreePacks.UntilNext(r, now));
    }

    // ------------------------------------------------------------------ season

    [Test]
    public void SeasonTiersFromXp()
    {
        Assert.AreEqual(0, Season.TierFor(999));
        Assert.AreEqual(1, Season.TierFor(1000));
        Assert.AreEqual(Season.Tiers, Season.TierFor(1_000_000));
        Assert.AreEqual(0.5f, Season.TierProgress(2500), 1e-4);
        Assert.AreEqual(0, Season.IdFor(0));
        Assert.AreEqual(0, Season.IdFor(27));
        Assert.AreEqual(1, Season.IdFor(28));
        Assert.AreEqual(21, Season.DaysLeft(7));
        for (int t = 1; t <= Season.Tiers; t++) Assert.IsFalse(Season.RewardFor(t).IsEmpty, "tier " + t);
    }

    [Test]
    public void SeasonClaimOnlyReachedTiersOnce()
    {
        var p = Profile();
        p.retention.seasonXp = 2500;
        Assert.AreEqual(2, Season.ClaimableCount(p.retention));
        Assert.IsNull(Season.Claim(p, 3));
        Assert.IsNotNull(Season.Claim(p, 2));
        Assert.IsNull(Season.Claim(p, 2));
        var all = Season.ClaimAll(p);
        Assert.AreEqual(Season.RewardFor(1).coins, all.coins);
        Assert.AreEqual(0, Season.ClaimableCount(p.retention));
    }

    [Test]
    public void NewSeasonHandsOverUntakenTiersAndResets()
    {
        var p = Profile();
        var paints = Paints();
        Retention.Refresh(p, Monday, Monday.ToUniversalTime(), paints);
        Assert.AreEqual(0, p.retention.seasonId);
        p.retention.seasonXp = 5000;
        Season.Claim(p, 1);
        int coins = p.coins;

        var next = Monday.AddDays(Season.LengthDays);
        var report = Retention.Refresh(p, next, next.ToUniversalTime(), paints);
        Assert.IsTrue(report.newSeason);
        Assert.IsNotNull(report.seasonCarried);
        Assert.Greater(p.coins, coins, "tiers 2-5 paid out, not lost");
        Assert.AreEqual(1, p.retention.seasonId);
        Assert.AreEqual(0, p.retention.seasonXp);
        Assert.AreEqual(0, p.retention.seasonClaimed.Count);
    }

    [Test]
    public void RacesEarnSeasonXp()
    {
        var p = Profile();
        Retention.RecordRace(p, 20);
        Assert.AreEqual(Retention.RaceSeasonXp, p.retention.seasonXp);
        Retention.RecordRace(p, 1);
        Assert.AreEqual(2 * Retention.RaceSeasonXp + Retention.TopFiveSeasonXp + Retention.WinSeasonXp, p.retention.seasonXp);
        Assert.AreEqual(1, p.retention.topFives);
    }

    // ------------------------------------------------------------------ rewards

    [Test]
    public void PaintRewardsGiveAnUnownedAltThenCoins()
    {
        var p = Profile();
        var paints = Paints();
        var a = Retention.Grant(p, new RewardBundle(0, paints: 1), paints, "t", 1);
        Assert.AreEqual(1, a.paintIds.Count);
        StringAssert.Contains("_alt", a.paintIds[0]);
        var b = Retention.Grant(p, new RewardBundle(0, paints: 1), paints, "t", 2);
        Assert.AreEqual(1, b.paintIds.Count);
        Assert.AreNotEqual(a.paintIds[0], b.paintIds[0]);
        int coins = p.coins;
        var c = Retention.Grant(p, new RewardBundle(0, paints: 1), paints, "t", 3);
        Assert.AreEqual(0, c.paints, "has every alt");
        Assert.AreEqual(coins + Retention.PaintFallbackCoins, p.coins);
    }

    // ------------------------------------------------------------------ trophies

    [Test]
    public void TrophiesClaimTierByTier()
    {
        var p = Profile();
        p.racesRun = 30;
        var racer = Trophies.Def("racer");
        Assert.AreEqual(2, Trophies.TierReached(p, racer));
        Assert.AreEqual(2, Trophies.ClaimableCount(p));
        Assert.IsNotNull(Trophies.Claim(p, "racer"));
        Assert.AreEqual(1, Trophies.TierClaimed(p.retention, "racer"));
        Assert.IsNotNull(Trophies.Claim(p, "racer"));
        Assert.IsNull(Trophies.Claim(p, "racer"));
        Assert.AreEqual(0, Trophies.ClaimableCount(p));
        Assert.IsNull(Trophies.Claim(p, "nope"));
        Assert.AreEqual(Trophies.All.Length, Trophies.All.Select(t => t.id).Distinct().Count());
    }

    // ------------------------------------------------------------------ the facade, badges, save

    [Test]
    public void ClaimDispatchAndBadges()
    {
        var p = Profile();
        var utc = Monday.ToUniversalTime();
        var badges = Retention.Badges(p, Monday, utc);
        Assert.IsTrue(badges.daily);

        var daily = RetentionOps.Claim(p, ClaimKind.Daily, 0, null, Monday, utc);
        Assert.IsTrue(daily.ok);
        Assert.IsFalse(RetentionOps.Claim(p, ClaimKind.Daily, 0, null, Monday.AddHours(2), utc).ok);
        Assert.AreEqual(Missions.PerDay, p.retention.missions.Count, "claim refreshes first");

        badges = Retention.Badges(p, Monday, utc);
        Assert.IsFalse(badges.daily);
        Assert.AreEqual(1, badges.freePacks);
        Assert.AreEqual(1, badges.Packs - badges.packsOwned);
        Assert.IsTrue(RetentionOps.Claim(p, ClaimKind.FreePack, 0, null, Monday, utc).ok);
        Assert.IsTrue(RetentionOps.Claim(p, ClaimKind.MissionReroll, 0, null, Monday, utc).ok);
        Assert.IsFalse(RetentionOps.Claim(p, ClaimKind.MissionReroll, 1, null, Monday, utc).ok);

        var welcome = Retention.Refresh(p, Monday.AddDays(1), utc.AddDays(1));
        Assert.IsTrue(welcome.newDay);
        Assert.IsFalse(Retention.Refresh(p, Monday.AddDays(1).AddHours(1), utc.AddDays(1)).newDay);
    }

    [Test]
    public void OwnedPackOpensFromThePile()
    {
        var p = Profile();
        Assert.IsFalse(ProfileOps.OpenOwnedPack(p, null).ok);
        Assert.AreEqual(0, p.retention.packsOwned);
    }

    [Test]
    public void RetentionSurvivesSaveAndLoadAndOldSaves()
    {
        var p = Profile();
        DailyRewards.Claim(p, 7);
        Missions.Refresh(p, 7);
        p.retention.seasonClaimed.Add(1);
        p.retention.seasonXp = 1200;
        var back = MasterDraftProfile.FromJson(p.ToJson(false), null, out _);
        Assert.AreEqual(7, back.retention.loginLastDay);
        Assert.AreEqual(1, back.retention.loginStreak);
        Assert.AreEqual(3, back.retention.missions.Count);
        CollectionAssert.AreEqual(new[] { 1 }, back.retention.seasonClaimed);

        // A save from before the daily systems has no "retention" key.
        string json = p.ToJson(false);
        int at = json.IndexOf(",\"retention\":", StringComparison.Ordinal);
        Assert.Greater(at, 0);
        int depth = 0, end = at + ",\"retention\":".Length;
        for (; end < json.Length; end++)
        {
            if (json[end] == '{') depth++;
            else if (json[end] == '}' && --depth == 0) { end++; break; }
        }
        var old = MasterDraftProfile.FromJson(json.Remove(at, end - at), null, out _);
        Assert.IsNotNull(old.retention);
        Assert.IsTrue(DailyRewards.CanClaim(old.retention, 7));
        Assert.AreEqual(0, old.retention.missions.Count);
    }
}
