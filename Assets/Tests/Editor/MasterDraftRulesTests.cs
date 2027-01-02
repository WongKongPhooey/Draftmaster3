using System.Collections.Generic;
using System.Linq;
using Draftmaster.MasterDraft;
using NUnit.Framework;
using UnityEngine;

// Master Draft's pure rules (Assets/Scripts/MasterDraft/Core): packs, team legality,
// coin rewards and the saved profile. The catalogue is built from generated stand-ins, the same path the
// game takes when the career database isn't ready.
public class MasterDraftRulesTests
{
    static CardCatalog Catalog() => new CardCatalog(null, null);

    static MasterDraftProfile NewProfile(string id = "test-player") => MasterDraftProfile.New(id);

    // ------------------------------------------------------------------ packs

    [Test]
    public void StarterPackAlwaysHasEveryCardTypePacksDeal()
    {
        var catalog = Catalog();
        for (long seed = 0; seed < 1500; seed++)
        {
            var cards = PackGenerator.Open(PackKind.Starter, catalog, seed * 7919 + 3);
            Assert.AreEqual(PackGenerator.StarterSize, cards.Count, $"seed {seed}: wrong size");
            foreach (var t in PackGenerator.DealtTypes)
                Assert.IsTrue(cards.Any(c => c.type == t), $"seed {seed}: no {t} card");
            Assert.IsTrue(cards.All(c => CardText.IsKnown(c.type)), $"seed {seed}: a card of a retired type");
        }
    }

    // Crew chiefs are out of the packs for now (2027-01-02), and nobody asks for one in a trade either.
    [Test]
    public void NoPackHoldsACrewChief()
    {
        var catalog = Catalog();
        Assert.IsTrue(catalog.HasAny(CardType.CrewChief), "the catalogue still has them, so the packs are what leave them out");
        for (long seed = 0; seed < 1500; seed++)
            foreach (var kind in new[] { PackKind.Starter, PackKind.Standard })
                Assert.IsFalse(PackGenerator.Open(kind, catalog, seed * 7919 + 3).Any(c => c.type == CardType.CrewChief),
                               $"{kind} pack, seed {seed}");

        for (int i = 0; i < 50; i++)
        {
            var p = NewProfile("bots" + i);
            TradeRules.EnsureBotOffers(p, catalog);
            Assert.IsFalse(p.botOffers.Any(o => o.wantType == CardType.CrewChief || o.giving.type == CardType.CrewChief));
        }
    }

    [Test]
    public void PacksAreDeterministicPerSeed()
    {
        var catalog = Catalog();
        var a = PackGenerator.Open(PackKind.Standard, catalog, 42).Select(c => c.id).ToList();
        var b = PackGenerator.Open(PackKind.Standard, catalog, 42).Select(c => c.id).ToList();
        CollectionAssert.AreEqual(a, b);
    }

    [Test]
    public void StandardPackSizeAndRarityBounds()
    {
        var catalog = Catalog();
        var counts = new int[4];
        int packs = 2000;
        for (long seed = 0; seed < packs; seed++)
        {
            var cards = PackGenerator.Open(PackKind.Standard, catalog, seed);
            Assert.AreEqual(PackGenerator.StandardSize, cards.Count);
            Assert.IsTrue(cards.Any(c => c.rarity >= Rarity.Rare), $"seed {seed}: no Rare-or-better feature card");
            Assert.IsTrue(cards.All(c => CardText.IsKnown(c.type)), $"seed {seed}: a card of a retired type");
            foreach (var c in cards) counts[(int)c.rarity]++;
        }

        // Commons are the bulk, Legendaries are rare but do drop.
        int total = packs * PackGenerator.StandardSize;
        Assert.Greater(counts[(int)Rarity.Common], total * 0.35, "too few commons");
        Assert.Greater(counts[(int)Rarity.Legendary], 0, "no legendary in 2000 packs");
        Assert.Less(counts[(int)Rarity.Legendary], total * 0.08, "legendaries too common");
    }

    [Test]
    public void StarterIsClaimableExactlyOnce()
    {
        var catalog = Catalog();
        var profile = NewProfile();
        var first = ProfileOps.ClaimStarter(profile, catalog);
        Assert.IsTrue(first.ok, first.error);
        Assert.AreEqual(PackGenerator.StarterSize, first.cards.Count);
        Assert.AreEqual(PackGenerator.StarterSize, profile.cards.Count);
        Assert.IsTrue(profile.starterClaimed);

        var second = ProfileOps.ClaimStarter(profile, catalog);
        Assert.IsFalse(second.ok);
        Assert.AreEqual(PackGenerator.StarterSize, profile.cards.Count, "a second claim added cards");
    }

    [Test]
    public void StarterBuildsALegalTeam()
    {
        var catalog = Catalog();
        for (int i = 0; i < 200; i++)
        {
            var profile = NewProfile("p" + i);
            ProfileOps.ClaimStarter(profile, catalog);
            var problems = TeamRules.Validate(profile.team, profile);
            Assert.IsEmpty(problems, $"profile p{i}: " + string.Join("; ", problems));
            Assert.Greater(TeamRules.Rating(profile.team, profile), 0, $"profile p{i}: no OVR");
        }
    }

    [Test]
    public void StandardPackCostsCoinsAndRefusesWhenBroke()
    {
        var catalog = Catalog();
        var profile = NewProfile();
        profile.coins = Economy.StandardPackPrice + 10;
        var bought = ProfileOps.BuyStandardPack(profile, catalog);
        Assert.IsTrue(bought.ok, bought.error);
        Assert.AreEqual(10, profile.coins);
        Assert.AreEqual(PackGenerator.StandardSize, profile.cards.Count);

        var broke = ProfileOps.BuyStandardPack(profile, catalog);
        Assert.IsFalse(broke.ok);
        Assert.AreEqual(10, profile.coins);
        Assert.AreEqual(PackGenerator.StandardSize, profile.cards.Count);
    }

    [Test]
    public void CardUidsAreUniqueAcrossPacks()
    {
        var catalog = Catalog();
        var profile = NewProfile();
        profile.coins = 100000;
        ProfileOps.ClaimStarter(profile, catalog);
        for (int i = 0; i < 20; i++) ProfileOps.BuyStandardPack(profile, catalog);
        Assert.AreEqual(profile.cards.Count, profile.cards.Select(c => c.uid).Distinct().Count());
    }

    // ------------------------------------------------------------------ team

    static (MasterDraftProfile, MasterDraftTeam) LegalTeam()
    {
        var catalog = Catalog();
        var p = NewProfile();
        var rng = new DraftRng(5);
        var d1 = p.Add(catalog.Pick(CardType.Driver, Rarity.Epic, rng));
        var car = p.Add(catalog.Pick(CardType.Car, Rarity.Rare, rng));
        var cc = p.Add(catalog.Pick(CardType.CrewChief, Rarity.Rare, rng));
        var team = new MasterDraftTeam { activeDriver = d1.uid, car = car.uid, crewChief = cc.uid };
        p.team = team;
        return (p, team);
    }

    [Test]
    public void ALegalTeamValidates()
    {
        var (p, team) = LegalTeam();
        Assert.IsEmpty(TeamRules.Validate(team, p));
        Assert.Greater(TeamRules.Rating(team, p), 0);

        // The crew chief is optional.
        team.crewChief = "";
        Assert.IsEmpty(TeamRules.Validate(team, p));
        Assert.Greater(TeamRules.Rating(team, p), 0);
    }

    [Test]
    public void TeamValidationGivesReadableReasons()
    {
        var (p, team) = LegalTeam();

        team.car = "";
        StringAssert.Contains("car", string.Join(" ", TeamRules.Validate(team, p)));

        // A car in the driver slot, and a card that isn't owned.
        (p, team) = LegalTeam();
        team.activeDriver = team.car;
        StringAssert.Contains("not a Driver", string.Join(" ", TeamRules.Validate(team, p)));
        (p, team) = LegalTeam();
        team.crewChief = "nope";
        StringAssert.Contains("not in your collection", string.Join(" ", TeamRules.Validate(team, p)));

        // Too many drivers on the bench.
        (p, team) = LegalTeam();
        var rng = new DraftRng(9);
        var catalog = Catalog();
        for (int i = 0; i < TeamRules.MaxBench + 1; i++) team.bench.Add(p.Add(catalog.Pick(CardType.Driver, Rarity.Common, rng)).uid);
        StringAssert.Contains("Bench", string.Join(" ", TeamRules.Validate(team, p)));
    }

    [Test]
    public void BestBuildTakesTheHighestRatedCardOfEachType()
    {
        var p = NewProfile();
        Assert.IsFalse(TeamRules.BestBuild(p).Complete, "an empty collection has no build");
        Assert.AreEqual(0, TeamRules.BestBuild(p).Rating);

        p.Add(new CardDefinition { id = "d1", type = CardType.Driver, name = "D1", overall = 70 });
        var d2 = p.Add(new CardDefinition { id = "d2", type = CardType.Driver, name = "D2", overall = 91 });
        p.Add(new CardDefinition { id = "d3", type = CardType.Driver, name = "D3", overall = 91 });   // tie: earlier uid wins
        var car = p.Add(new CardDefinition { id = "c1", type = CardType.Car, name = "C1", overall = 80 });
        p.Add(new CardDefinition { id = "c2", type = CardType.Car, name = "C2", overall = 60 });
        var build = TeamRules.BestBuild(p);
        Assert.AreSame(d2, build.driver);
        Assert.AreSame(car, build.car);
        Assert.IsNull(build.crewChief);
        Assert.IsTrue(build.Complete, "a crew chief is optional");
        Assert.AreEqual((int)System.Math.Round((91 * 2 + 80) / 3.0), build.Rating);

        var chief = p.Add(new CardDefinition { id = "cc", type = CardType.CrewChief, name = "CC", overall = 50 });
        build = TeamRules.BestBuild(p);
        Assert.AreSame(chief, build.crewChief);
        Assert.IsTrue(build.Complete);
        Assert.AreEqual((int)System.Math.Round(91 * 0.5 + 80 * 0.25 + 50 * 0.25), build.Rating);
    }

    [Test]
    public void BestDriverForTrackUsesTheAptitude()
    {
        var p = NewProfile();
        var road = p.Add(new CardDefinition { id = "a", type = CardType.Driver, name = "Road", overall = 70, roadCourses = 19, superspeedways = 8 });
        var plate = p.Add(new CardDefinition { id = "b", type = CardType.Driver, name = "Plate", overall = 90, roadCourses = 9, superspeedways = 18 });
        var drivers = new[] { road, plate };
        Assert.AreSame(road, TeamRules.BestDriverFor(TrackKind.RoadCourse, drivers));
        Assert.AreSame(plate, TeamRules.BestDriverFor(TrackKind.Superspeedway, drivers));
        // Tie on aptitude goes to the higher OVR.
        Assert.AreSame(plate, TeamRules.BestDriverFor(TrackKind.ShortTrack, drivers));
        Assert.IsNull(TeamRules.BestDriverFor(TrackKind.ShortTrack, new CardInstance[0]));
    }

    // ------------------------------------------------------------------ economy + profile

    [Test]
    public void CoinRewardsFollowTheFinish()
    {
        Assert.AreEqual(Economy.WinnerCoins, Economy.ForFinish(1));
        Assert.AreEqual(Economy.WinnerCoins - Economy.CoinsLostPerPlace, Economy.ForFinish(2));
        Assert.AreEqual(Economy.MinimumFinishCoins, Economy.ForFinish(40));
        Assert.AreEqual(Economy.MinimumFinishCoins, Economy.ForFinish(0), "DNF pays the minimum");

        var p = NewProfile();
        int before = p.coins;
        var r = ProfileOps.AwardRace(p, 1);
        Assert.AreEqual(before + r.awarded, p.coins);
        Assert.AreEqual(1, p.wins);
        Assert.AreEqual(1, p.racesRun);
    }

    [Test]
    public void ProfileRoundTripsThroughJson()
    {
        var catalog = Catalog();
        var p = NewProfile("round-trip");
        ProfileOps.ClaimStarter(p, catalog);
        TradeRules.EnsureBotOffers(p, catalog);
        var spare = TradeRules.Tradeable(p);
        if (spare.Count > 0) TradeRules.Propose(p, spare[0].uid, CardType.Driver, Rarity.Rare);

        var back = MasterDraftProfile.FromJson(p.ToJson());
        Assert.IsNotNull(back);
        Assert.AreEqual(p.ToJson(), back.ToJson());
        Assert.AreEqual(p.cards.Count, back.cards.Count);
        Assert.AreEqual(p.team.bench, back.team.bench);
        Assert.AreEqual(p.cards[0].def.name, back.cards[0].def.name);
        Assert.IsTrue(back.starterClaimed);
        Assert.AreEqual(MasterDraftProfile.CurrentSchema, back.schemaVersion);

        Assert.IsNull(MasterDraftProfile.FromJson(""));
        Assert.IsNull(MasterDraftProfile.FromJson("not json"));
    }

    [Test]
    public void RetiredActionCardsLeaveTheCollectionOnLoad()
    {
        var catalog = Catalog();
        var p = NewProfile("old-actions");
        ProfileOps.ClaimStarter(p, catalog);
        int kept = p.cards.Count;
        // Type 3 was Action. A save from before the action cards were removed still holds some.
        var action = p.Add(new CardDefinition { id = "ACT-PushToPass", type = (CardType)3, name = "Push To Pass" });
        p.team.bench.Add(action.uid);
        p.myListings.Add(new TradeOffer { id = "mine-" + action.uid, mine = true, myCardUid = action.uid });

        var back = MasterDraftProfile.FromJson(p.ToJson());
        Assert.AreEqual(kept, back.cards.Count);
        Assert.IsNull(back.Find(action.uid));
        Assert.IsFalse(back.team.Uses(action.uid));
        Assert.IsEmpty(back.myListings);
        Assert.IsEmpty(TeamRules.Validate(back.team, back));
    }

    // ------------------------------------------------------------------ trades

    [Test]
    public void AcceptingABotOfferSwapsTheCards()
    {
        var catalog = Catalog();
        var p = NewProfile("trader");
        TradeRules.EnsureBotOffers(p, catalog);
        Assert.AreEqual(TradeRules.BotOfferCount, p.botOffers.Count);

        var offer = p.botOffers[0];
        var rng = new DraftRng(3);
        var mine = p.Add(catalog.Pick(offer.wantType, Rarity.Legendary, rng));
        Assert.GreaterOrEqual(mine.def.rarity, offer.wantMinRarity);

        var result = TradeRules.Accept(p, offer.id, mine.uid);
        Assert.IsTrue(result.ok, result.error);
        Assert.IsNull(p.Find(mine.uid));
        Assert.AreEqual(offer.giving.id, p.cards.Single().def.id);
        Assert.IsFalse(p.botOffers.Contains(offer));
    }

    [Test]
    public void TradesRefuseTheWrongCardOrATeamCard()
    {
        var catalog = Catalog();
        var p = NewProfile("trader2");
        TradeRules.EnsureBotOffers(p, catalog);
        var offer = p.botOffers[0];
        var wrongType = (CardType)(((int)offer.wantType + 1) % PackGenerator.TypeWeights.Length);
        var rng = new DraftRng(4);
        var wrong = p.Add(catalog.Pick(wrongType, Rarity.Legendary, rng));
        Assert.IsFalse(TradeRules.Accept(p, offer.id, wrong.uid).ok);

        var right = p.Add(catalog.Pick(offer.wantType, Rarity.Legendary, rng));
        p.team.activeDriver = right.uid;
        Assert.IsFalse(TradeRules.Accept(p, offer.id, right.uid).ok, "traded away a card in the team");
        Assert.IsNotNull(p.Find(right.uid));
    }

    // ------------------------------------------------------------------ race effects

    [Test]
    public void CarsAreNamedBySeriesAndManufacturer()
    {
        var cars = CardFactory.Cars().ToList();
        foreach (var car in cars) StringAssert.StartsWith($"{car.series} {car.manufacturer} ", car.name);
        Assert.AreEqual(cars.Count, cars.Select(c => c.name).Distinct().Count(), "each trim has its own name");
        Assert.AreEqual("Cup FRD Pro", cars.Single(c => c.id == "CAR-FRD-1").name);
        Assert.AreEqual("Truck FRD Pro", cars.Single(c => c.id == "CAR-TRK-FRD-1").name);
        Assert.AreEqual(cars.Count, cars.Select(c => c.id).Distinct().Count());
        Assert.AreEqual(cars.Count, cars.Select(c => c.artKey).Distinct().Count());
        Assert.AreEqual("NAT FRD Champion", CardSeries.ShortName(cars.Single(c => c.id == "CAR-NAT-FRD-3")));
        Assert.AreEqual("Cup FRD Pro", CardSeries.ShortName(cars.Single(c => c.id == "CAR-FRD-1")));
    }

    [Test]
    public void EverySeriesRacesItsOwnMakesAtEveryRarity()
    {
        var cars = CardFactory.Cars().ToList();
        foreach (var series in CardSeries.All)
        {
            var own = cars.Where(c => CardSeries.Of(c) == series).ToList();
            CollectionAssert.AreEquivalent(series.Makes, own.Select(c => c.manufacturer).Distinct().ToList(), series.Name);
            foreach (string make in series.Makes)
                Assert.AreEqual(4, own.Where(c => c.manufacturer == make).Select(c => c.rarity).Distinct().Count(), $"{series.Name} {make}");
        }
        CollectionAssert.Contains(CardSeries.Indy.Makes, "HON");
        CollectionAssert.DoesNotContain(CardSeries.Cup.Makes, "HON");

        // Same trim and make, same car: a series is not an advantage.
        foreach (var car in cars.Where(c => c.manufacturer == "CHV"))
        {
            var cup = cars.Single(c => c.id == "CAR-CHV-" + (int)car.rarity);
            Assert.AreEqual((cup.power, cup.handling, cup.draft, cup.reliability, cup.overall),
                            (car.power, car.handling, car.draft, car.reliability, car.overall), car.name);
        }
    }

    [Test]
    public void DriversFromEverySeriesAreTheirOwnCards()
    {
        // The same number in two series, one of them on a Drivers row numbered alike.
        DriverSource D(string series, int id, string last) => new DriverSource
            { id = id, series = series, firstName = "A.", lastName = last, carNumber = 11, currentAbility = 60, manufacturer = "CHV" };
        var catalog = new CardCatalog(new[] { D(null, 11, "Cup"), D("National", 0, "National"), D("Truck", 0, "Truck"), D("Indy", 0, "Indy") });

        Assert.AreEqual("A. Cup", catalog.Find("DRV-11").name, "Cup cards keep the ids saved cards hold");
        Assert.AreEqual("A. National", catalog.Find("DRV-NAT-11").name);
        Assert.AreEqual("A. Truck", catalog.Find("DRV-TRK-11").name);
        Assert.AreEqual("A. Indy", catalog.Find("DRV-IND-11").name);
        Assert.AreSame(CardSeries.Truck, CardSeries.Of(catalog.Find("DRV-TRK-11")));
        Assert.AreSame(CardSeries.Cup, CardSeries.Of(new CardDefinition()), "a card saved before the other series came in");

        var seen = new HashSet<string>();
        for (long seed = 0; seed < 300; seed++)
            foreach (var c in PackGenerator.Open(PackKind.Standard, catalog, seed))
                seen.Add(c.type + " " + c.series);
        foreach (var series in CardSeries.All)
        {
            CollectionAssert.Contains(seen, "Driver " + series.Name);
            CollectionAssert.Contains(seen, "Car " + series.Name);
        }
    }

    [Test]
    public void ACardKeepsItsSeriesThroughASave()
    {
        var p = MasterDraftProfile.New("series");
        string uid = p.Add(CardFactory.Cars().Single(c => c.id == "CAR-IND-HON-3")).uid;
        var read = MasterDraftProfile.FromJson(p.ToJson()).Find(uid).def;
        Assert.AreSame(CardSeries.Indy, CardSeries.Of(read));
        Assert.AreEqual("Indy HON Champion", read.name);
    }

    [Test]
    public void SavedCarsWithAnOlderNameAreRenamedOnLoad()
    {
        var p = MasterDraftProfile.New("rename");
        var ford = CardFactory.Cars().Single(c => c.id == "CAR-FRD-1");
        ford.name = "Ford Mustang Pro";
        ford.power = 50;
        string uid = p.Add(ford).uid;
        string other = p.Add(new CardDefinition { id = "DRV-1", type = CardType.Driver, name = "Ford Driver" }).uid;
        p.botOffers.Add(new TradeOffer { id = "o1", giving = ford.Clone(), wantType = CardType.Car });

        var read = MasterDraftProfile.FromJson(p.ToJson());
        Assert.AreEqual("Cup FRD Pro", read.Find(uid).def.name);
        Assert.AreEqual(50, read.Find(uid).def.power, "the card keeps the stats it was pulled with");
        Assert.AreEqual("Cup FRD Pro", read.botOffers[0].giving.name);
        Assert.AreEqual("Ford Driver", read.Find(other).def.name);
    }

    [Test]
    public void CarAndChiefEffectsStayModest()
    {
        foreach (var car in CardFactory.Cars())
        {
            foreach (float f in new[] { TeamEffects.PowerScale(car), TeamEffects.GripScale(car), TeamEffects.DraftScale(car) })
            {
                Assert.LessOrEqual(Mathf.Abs(f - 1f), TeamEffects.CarSwing + 1e-5f, car.name);
            }
        }
        var best = new CardDefinition { type = CardType.CrewChief, pitSpeed = 99, strategy = 99, setup = 99 };
        var worst = new CardDefinition { type = CardType.CrewChief, pitSpeed = 1, strategy = 1, setup = 1 };
        Assert.Less(TeamEffects.PitTimeScale(best), 1f);
        Assert.Greater(TeamEffects.PitTimeScale(worst), 1f);
        Assert.GreaterOrEqual(TeamEffects.PitTimeScale(best), 1f - TeamEffects.PitSwing - 1e-5f);
        Assert.Less(TeamEffects.FuelBurnScale(best), 1f);
        Assert.Less(TeamEffects.TyreWearScale(best), 1f);
        Assert.AreEqual(1f, TeamEffects.PowerScale(null));
        Assert.AreEqual(1f, TeamEffects.PitTimeScale(null));

        // A better car is stronger: the Champion trim out-powers the Club trim of the same make.
        var cars = CardFactory.Cars().Where(c => c.manufacturer == "CHV").OrderBy(c => c.rarity).ToList();
        Assert.Greater(TeamEffects.PowerScale(cars.Last()), TeamEffects.PowerScale(cars.First()));
    }
}
