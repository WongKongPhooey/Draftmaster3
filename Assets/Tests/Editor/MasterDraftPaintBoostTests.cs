using System.Collections.Generic;
using System.Linq;
using Draftmaster.MasterDraft;
using NUnit.Framework;

// A shiny car's boost to its driver (Core PaintBoosts). Engine-free: also runs under Tools/HeadlessTests.
public class MasterDraftPaintBoostTests
{
    static PaintDef Alt21(int boost = 2) => new PaintDef
    {
        id = "cup26_21_alt1", carset = "cup26", number = 21, alt = 1, livery = "l", rarity = 1, boostTrack = "Superspeedway", boost = boost,
    };

    static CardDefinition Car(string name, int overall, PaintDef paint = null)
    {
        var d = new CardDefinition { id = name, type = CardType.Car, name = name, overall = overall };
        if (paint != null) PaintBoosts.Wear(d, paint);
        return d;
    }

    static CardDefinition Driver(int ssw, int rd) =>
        new CardDefinition { id = "d", type = CardType.Driver, name = "Driver", overall = 80, superspeedways = ssw, roadCourses = rd };

    [Test]
    public void The21AltAddsTwoAtSuperspeedwaysOnly()
    {
        var car = Car("Shiny", 70, Alt21());
        var driver = Driver(14, 11);
        Assert.AreEqual(16, PaintBoosts.Aptitude(driver, car, TrackKind.Superspeedway));
        Assert.AreEqual(11, PaintBoosts.Aptitude(driver, car, TrackKind.RoadCourse));
        Assert.AreEqual(14, driver.superspeedways, "the driver card itself never changes");
        Assert.AreEqual(22, PaintBoosts.Aptitude(Driver(20, 0), car, TrackKind.Superspeedway), "a driver at 20 still gets all of it");
        Assert.AreEqual("SSW +2", PaintBoosts.Short(car));
        Assert.AreEqual("Superspeedway +2", PaintBoosts.Long(car));
    }

    [Test]
    public void APlainCarOrNoCarGivesNothing()
    {
        var driver = Driver(14, 11);
        foreach (var kind in CardText.AllTrackKinds)
        {
            Assert.AreEqual(driver.Aptitude(kind), PaintBoosts.Aptitude(driver, Car("Plain", 70), kind));
            Assert.AreEqual(driver.Aptitude(kind), PaintBoosts.Aptitude(driver, null, kind));
        }
        Assert.AreEqual("", PaintBoosts.Short(Car("Plain", 70)));
    }

    [Test]
    public void ABadTrackNameIsNoBoost()
    {
        var p = Alt21();
        p.boostTrack = "Moon";
        Assert.IsFalse(p.TryGetBoost(out _, out int by));
        Assert.AreEqual(0, by);
    }

    [Test]
    public void AutoFillBreaksACarTieOnTheBoostButNeverPassesABetterCar()
    {
        var p = MasterDraftProfile.New("boost");
        p.Add(Car("Plain", 70));
        var shiny = p.Add(Car("Shiny", 70, Alt21()));
        var plate = new DraftBuild { track = TrackKind.Superspeedway };
        BuildRules.AutoFill(plate, p);
        Assert.AreEqual(shiny.uid, plate.car);

        var road = new DraftBuild { track = TrackKind.RoadCourse };
        BuildRules.AutoFill(road, p);
        Assert.AreNotEqual(shiny.uid, road.car, "the boost is no use here: collection order");

        var better = p.Add(Car("Better", 75));
        BuildRules.AutoFill(plate, p);
        Assert.AreEqual(better.uid, plate.car);
    }

    [Test]
    public void CardsPulledBeforeBoostsPickThemUpAndRetunesFollow()
    {
        var p = MasterDraftProfile.New("old-shiny");
        p.Add(Car("Shiny", 70, Alt21(0)));
        p.Add(Car("Plain", 70));
        var back = MasterDraftProfile.FromJson(p.ToJson());
        Assert.IsFalse(back.cards.Any(c => PaintBoosts.HasBoost(c.def)));

        PaintBoosts.Refresh(back, new PaintCatalog(new PaintsFile { paints = new List<PaintDef> { Alt21(3) } }));
        var car = back.cards.Single(c => c.def.Shiny).def;
        Assert.AreEqual(3, PaintBoosts.For(car, TrackKind.Superspeedway));
        Assert.AreEqual(1, back.cards.Count(c => PaintBoosts.HasBoost(c.def)));

        // And the card keeps it through a save.
        var again = MasterDraftProfile.FromJson(back.ToJson());
        Assert.AreEqual(3, PaintBoosts.For(again.cards.Single(c => c.def.Shiny).def, TrackKind.Superspeedway));
    }
}
