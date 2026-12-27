using Draftmaster.Tracks;
using NUnit.Framework;

// The rules behind SINGLE RACE's Track / Series / Car select screens (Draftmaster.Tracks.RaceFlow), engine-free so
// they also run in Tools/HeadlessTests. The screen itself is covered by SingleRaceScreenTests.
public class RaceFlowTests
{
    [Test]
    public void EveryCalendarVenueHasAPlace()
    {
        foreach (var dim in TrackDimensions.All)
            Assert.IsTrue(RaceFlow.HasPlace(dim.id), $"{dim.id} has no town for its track tile.");
        Assert.AreEqual("Watkins Glen, NY", RaceFlow.Place("WatkinsGlen"));
        Assert.AreEqual("USA", RaceFlow.Place("Nowhere", "USA"));
    }

    [Test]
    public void TagsAndFiltersFollowTheDesign()
    {
        Assert.AreEqual(RaceFlow.TrackTag.Street, RaceFlow.Tag("SanDiego", roadCourse: true, dirt: false));
        Assert.AreEqual(RaceFlow.TrackTag.Road, RaceFlow.Tag("WatkinsGlen", true, false));
        Assert.AreEqual(RaceFlow.TrackTag.Oval, RaceFlow.Tag("Daytona", false, false));
        Assert.AreEqual(RaceFlow.TrackTag.Dirt, RaceFlow.Tag("Eldora", false, true));

        // ROAD includes the street circuits.
        Assert.IsTrue(RaceFlow.Passes(RaceFlow.TrackFilter.Road, RaceFlow.TrackTag.Street));
        Assert.IsFalse(RaceFlow.Passes(RaceFlow.TrackFilter.Oval, RaceFlow.TrackTag.Road));
        Assert.IsTrue(RaceFlow.Passes(RaceFlow.TrackFilter.All, RaceFlow.TrackTag.Dirt));

        Assert.AreEqual(RaceFlow.TrackFilter.Dirt, RaceFlow.StepFilter(RaceFlow.TrackFilter.All, -1));
        Assert.AreEqual(RaceFlow.TrackFilter.All, RaceFlow.StepFilter(RaceFlow.TrackFilter.Dirt, 1));
    }

    [Test]
    public void LabelsReadLikeTheReference()
    {
        Assert.AreEqual("2.45 MI", RaceFlow.Miles(2.45f));
        Assert.AreEqual("3.0 MI", RaceFlow.Miles(3f));
        Assert.AreEqual("2.439 MI", RaceFlow.Miles(2.439f));
        Assert.AreEqual("48 CARS", RaceFlow.FieldChip(48));
        Assert.AreEqual("NO FIELD", RaceFlow.FieldChip(0));
        Assert.AreEqual("No field entered", RaceFlow.FieldLine(0));
        Assert.AreEqual("9 / 17", RaceFlow.Position(8, 17));
        Assert.AreEqual("van Gisbergen", RaceFlow.Surname("Shane", "van Gisbergen", null));
        Assert.AreEqual("Emerson", RaceFlow.Surname(null, null, "#89 Ace Emerson"));
        Assert.AreEqual(0xc4452fu, RaceFlow.SeriesColour("CUP", 0));
        Assert.AreEqual("OPEN WHEEL", RaceFlow.SeriesKind(1));
    }

    [Test]
    public void SeriesTilesShowTheirChampionsCar()
    {
        Assert.AreEqual("arc25livery28", RaceFlow.SeriesCarSprites("NSS")[0]);
        Assert.AreEqual("cup26livery5", RaceFlow.SeriesCarSprites("Cup")[0], "codes match any case");
        Assert.AreEqual("cts25livery45", RaceFlow.SeriesCarSprites(" TRK ")[0]);
        Assert.AreEqual("xfi25livery7", RaceFlow.SeriesCarSprites("CHL")[0]);
        Assert.AreEqual("irl24livery10", RaceFlow.SeriesCarSprites("IOW")[0]);
        Assert.AreEqual(0, RaceFlow.SeriesCarSprites("XYZ").Count);
        Assert.AreEqual(0, RaceFlow.SeriesCarSprites(null).Count);
    }

    [Test]
    public void TheCursorWalksTheGrid()
    {
        // 9 cars, 6 across: row 0 = 0..5, row 1 = 6..8.
        Assert.AreEqual(1, RaceFlow.Move(0, 9, 6, 1, 0));
        Assert.AreEqual(6, RaceFlow.Move(5, 9, 6, 1, 0), "right crosses the row end");
        Assert.AreEqual(0, RaceFlow.Move(0, 9, 6, -1, 0), "left stops at the first tile");
        Assert.AreEqual(8, RaceFlow.Move(4, 9, 6, 0, 1), "down with nothing below lands on the last tile");
        Assert.AreEqual(7, RaceFlow.Move(7, 9, 6, 0, 1), "down from the last row stays");
        Assert.AreEqual(2, RaceFlow.Move(8, 9, 6, 0, -1));
        Assert.AreEqual(1, RaceFlow.Move(1, 9, 6, 0, -1), "up from the first row stays");
    }

    [Test]
    public void ColumnsAndScaleFollowTheHandoff()
    {
        Assert.AreEqual(4, RaceFlow.Columns(640 - 8, 140, 10, 4));
        Assert.AreEqual(6, RaceFlow.Columns(640 - 8, 92, 8, 6));
        Assert.AreEqual(5, RaceFlow.Columns(800 - 8, 150, 10, 5));
        Assert.AreEqual(3, RaceFlow.Columns(480, 140, 10, 4));
        Assert.AreEqual(1, RaceFlow.Columns(50, 140, 10, 4));

        Assert.AreEqual(3, RaceFlow.ScaleFactor(1920, 1080, false));
        Assert.AreEqual(2, RaceFlow.ScaleFactor(1366, 768, false));
        Assert.AreEqual(4, RaceFlow.ScaleFactor(2560, 1440, false));
        Assert.AreEqual(3, RaceFlow.ScaleFactor(2400, 1080, true));
        Assert.AreEqual(1, RaceFlow.ScaleFactor(500, 300, false));
    }

    // (width, height, factor, track tiles across): the iPhone 12's tiles are the reference.
    [TestCase(2532, 1170, 3f, 5)]     // iPhone 12
    [TestCase(1334, 750, 2f, 4)]      // iPhone 6: was 1x, tiles half this size
    [TestCase(1792, 828, 2f, 5)]      // iPhone 11
    [TestCase(2376, 1060, 2.5f, 5)]   // Josh's phone
    [TestCase(1920, 1080, 3f, 4)]     // iPhone 8 Plus
    [TestCase(3040, 1440, 3.5f, 5)]   // Galaxy S10
    [TestCase(1136, 640, 1.5f, 4)]    // iPod touch
    public void APhonesTilesCoverTheSameShareOfItsScreen(int w, int h, float factor, int across)
    {
        Assert.AreEqual(factor, RaceFlow.PhoneScaleFactor(w, h));
        Assert.AreEqual(across, RaceFlow.Columns((int)(w / factor) - 8, 150, 10, 5));
        Assert.That(150f * factor / h, Is.InRange(0.34f, 0.42f), "a tile's share of the height");
        float grid = across * 150f + (across - 1) * 10f;
        Assert.That(grid * factor / w, Is.InRange(0.8f, 1f), "the grid fills the width");
    }

    [Test]
    public void OnlyTheBuiltVenuesCanBePicked()
    {
        foreach (var id in new[] { "WatkinsGlen", "Daytona", "FortWorth" })
            Assert.IsTrue(RaceFlow.IsAuthored(id), id);
        foreach (var id in new[] { "Martinsville", "Talladega", "Phoenix", "", null })
            Assert.IsFalse(RaceFlow.IsAuthored(id), id ?? "null");
    }

    [Test]
    public void SingleRaceIs60KmOnAnOvalAnd50KmOnARoadCourse()
    {
        Assert.AreEqual(15, RaceFlow.SingleRaceLaps(4023f, roadCourse: false), "Daytona");
        Assert.AreEqual(25, RaceFlow.SingleRaceLaps(2367f, roadCourse: false), "Texas");
        Assert.AreEqual(71, RaceFlow.SingleRaceLaps(847f, roadCourse: false), "Martinsville");
        Assert.AreEqual(13, RaceFlow.SingleRaceLaps(3879f, roadCourse: true), "Watkins Glen");
        Assert.AreEqual(1, RaceFlow.SingleRaceLaps(150000f, roadCourse: false), "never less than a lap");
        Assert.AreEqual(0, RaceFlow.SingleRaceLaps(0f, roadCourse: true), "unknown length: caller's default");
    }
}
