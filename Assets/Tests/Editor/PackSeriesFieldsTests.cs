using System;
using System.Collections.Generic;
using System.Linq;
using Draftmaster.MasterDraft;
using NUnit.Framework;
using UnityEngine;

// The catalogue packs are really dealt from (MasterDraftSources): every championship's field is in it, each driver
// once, in a car there is paint for. The rules on made-up drivers are in MasterDraftRulesTests. Named apart from the MasterDraft* tests, which run without Unity. MasterDraftSources is in
// Assembly-CSharp, which an asmdef can't reference, so it is reached by reflection.
public class PackSeriesFieldsTests
{
    static object Call(string method) =>
        Type.GetType("MasterDraftSources, Assembly-CSharp", throwOnError: true).GetMethod(method).Invoke(null, null);

    [Test]
    public void EverySeriesFieldIsInThePacks()
    {
        var sources = (List<DriverSource>)Call("Drivers");
        var catalog = (CardCatalog)Call("BuildCatalog");
        var drivers = catalog.All.Where(c => c.type == CardType.Driver).ToList();
        Assert.AreEqual(sources.Count, drivers.Count, "a driver was dropped for sharing an id");

        foreach (var (series, atLeast) in new[] { (CardSeries.Cup, 30), (CardSeries.National, 30), (CardSeries.Truck, 25), (CardSeries.Indy, 30) })
        {
            var field = drivers.Where(d => CardSeries.Of(d) == series).ToList();
            Assert.GreaterOrEqual(field.Count, atLeast, series.Name);
            foreach (var d in field)
            {
                Assert.IsFalse(string.IsNullOrWhiteSpace(d.name), d.id);
                Assert.IsFalse(string.IsNullOrWhiteSpace(d.team), d.id);
                if (series == CardSeries.Cup) continue;   // the career's rows: a made-up driver can have any number
                CollectionAssert.Contains(series.Makes, d.manufacturer, d.id);
                Assert.IsNotNull(Resources.Load<Sprite>($"{series.Carset}livery{d.carNumber}"), $"{d.id}: no paint");
            }
        }
        foreach (Rarity r in Enum.GetValues(typeof(Rarity)))
            TestContext.WriteLine($"{r}: " + string.Join(", ", CardSeries.All.Select(s => $"{s.Name} {drivers.Count(d => d.rarity == r && CardSeries.Of(d) == s)}")));
    }
}
