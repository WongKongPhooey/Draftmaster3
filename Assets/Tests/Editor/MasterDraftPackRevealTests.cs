using System.Collections.Generic;
using System.Linq;
using Draftmaster.MasterDraft;
using NUnit.Framework;

// The pack reveal's order and pace (Core PackReveal). Engine-free: also runs under Tools/HeadlessTests. The drawing
// is covered by PackOpeningScreenTests.
public class MasterDraftPackRevealTests
{
    static CardDefinition Card(Rarity rarity, int overall = 70, bool shiny = false) => new CardDefinition
    {
        id = "c", type = CardType.Car, rarity = rarity, overall = overall, paint = shiny ? "cup26_21_alt1" : null,
    };

    [Test]
    public void ShinyCardsComeLastThenLegendaryThenEpic()
    {
        var cards = new List<CardDefinition>
        {
            Card(Rarity.Common, shiny: true), Card(Rarity.Legendary), Card(Rarity.Common), Card(Rarity.Epic), Card(Rarity.Rare),
            Card(Rarity.Rare, shiny: true),
        };
        PackReveal.Sort(cards);
        CollectionAssert.AreEqual(new[] { false, false, false, false, true, true }, cards.Select(c => c.Shiny).ToArray());
        CollectionAssert.AreEqual(new[] { Rarity.Common, Rarity.Rare, Rarity.Epic, Rarity.Legendary, Rarity.Common, Rarity.Rare },
                                  cards.Select(c => c.rarity).ToArray());
    }

    [Test]
    public void OpenedPacksArriveInRevealOrder()
    {
        var paints = new PaintCatalog(new PaintsFile
        {
            paints = new List<PaintDef> { new PaintDef { id = "cup26_21_alt1", carset = "cup26", number = 21, alt = 1, livery = "l", rarity = 1 } },
        });
        var catalog = new CardCatalog(null, null);
        var p = MasterDraftProfile.New("reveal-order");
        p.coins = 1000000;
        int shinies = 0;
        for (int i = 0; i < 100; i++)
        {
            var tiers = ProfileOps.BuyStandardPack(p, catalog, paints).cards.Select(c => PackReveal.TierOf(c.def)).ToList();
            shinies += tiers.Count(t => t == PullTier.Shiny);
            CollectionAssert.IsOrdered(tiers, $"pack {i}");
        }
        Assert.Greater(shinies, 0);
    }

    [Test]
    public void ThePaceSlowsTowardsTheLastCard()
    {
        var beats = PackReveal.Plan(Enumerable.Range(0, 6).Select(_ => Card(Rarity.Common)).ToList());
        for (int i = 2; i < beats.Length; i++)
            Assert.Greater(beats[i].turn - beats[i - 1].turn, beats[i - 1].turn - beats[i - 2].turn, $"card {i}");
        Assert.AreEqual(PackReveal.LastCharge, beats[5].ChargeTime, 0.001f, "even a plain last card makes you wait");
        Assert.AreEqual(0f, beats[4].ChargeTime, 0.001f);
    }

    [Test]
    public void ABiggerPullWaitsLongerAndTurnsSlower()
    {
        var beats = PackReveal.Plan(new List<CardDefinition>
        {
            Card(Rarity.Common), Card(Rarity.Epic), Card(Rarity.Legendary), Card(Rarity.Common, shiny: true),
        });
        CollectionAssert.AreEqual(new[] { PullTier.Ordinary, PullTier.Epic, PullTier.Legendary, PullTier.Shiny }, beats.Select(b => b.tier));
        for (int i = 1; i < beats.Length; i++)
        {
            Assert.Greater(beats[i].ChargeTime, beats[i - 1].ChargeTime);
            Assert.Greater(beats[i].half, beats[i - 1].half);
            Assert.Greater(beats[i].charge, beats[i - 1].End, "one card at a time");
        }
    }

    [Test]
    public void AnEmptyPackHasNoBeats() => Assert.AreEqual(0, PackReveal.Plan(new List<CardDefinition>()).Length);
}
