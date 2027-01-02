using System;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

// SINGLE RACE's four screens (SingleRaceUI, built to Designs/draftmaster3_race_flow_unity_handoff) opened in the
// editor with no scene: the track grid with its filters, the series grid, the car grid, the cursor, taps and BACK.
// SingleRaceUI lives in Assembly-CSharp, which an asmdef can't reference, so it is reached by reflection.
public class SingleRaceScreenTests
{
    static readonly Type UiType = Type.GetType("SingleRaceUI, Assembly-CSharp", throwOnError: true);

    GameObject _go;
    Component _ui;

    [SetUp]
    public void SetUp()
    {
        _go = new GameObject("SingleRaceScreenTest");
        _ui = _go.AddComponent(UiType);
        Call("Open");
    }

    [TearDown]
    public void TearDown()
    {
        if (_go != null) Object.DestroyImmediate(_go);
    }

    object Call(string method, params object[] args)
    {
        foreach (var m in UiType.GetMethods(BindingFlags.Public | BindingFlags.Instance))
            if (m.Name == method && m.GetParameters().Length == args.Length) return m.Invoke(_ui, args);
        throw new MissingMethodException(UiType.Name, method);
    }

    T Get<T>(string property) =>
        (T)UiType.GetProperty(property, BindingFlags.Public | BindingFlags.Instance).GetValue(_ui);

    string Step => Get<string>("StepName");
    int Count => Get<int>("OptionCount");
    int Index => Get<int>("SelectedIndex");

    Transform Find(string name)
    {
        foreach (var t in _go.GetComponentsInChildren<Transform>(false))
            if (t.name == name) return t;
        return null;
    }

    static string Text(Transform t)
    {
        foreach (var c in t.GetComponents<Component>())
        {
            var prop = c.GetType().GetProperty("text");
            if (prop != null && prop.PropertyType == typeof(string)) return (string)prop.GetValue(c);
        }
        return null;
    }

    [Test]
    public void TheTrackScreenListsEveryBuiltTrackAsTiles()
    {
        Assert.AreEqual("Track", Step);
        Assert.AreEqual("SELECT TRACK", Get<string>("TitleText"));
        Assert.Greater(Count, 30, "Fewer than 31 tracks on the track screen.");
        Assert.AreEqual(Count, Get<int>("TileCount"), "Every track should be a tile.");
        Assert.IsNotNull(Find("Tile_0"));
        Assert.IsNotNull(Find("Back")?.GetComponent<Button>(), "No BACK button.");
        Assert.IsNotNull(Find("Next")?.GetComponent<Button>(), "No NEXT button.");
        foreach (var f in new[] { "ALL", "ROAD", "OVAL", "DIRT" })
            Assert.IsNotNull(Find("Filter_" + f)?.GetComponent<Button>(), $"No {f} filter chip.");
        StringAssert.EndsWith($"/ {Count}", Text(Find("Position")));
    }

    [Test]
    public void TrackTilesCarryTheirLayoutTagLengthAndTown()
    {
        var tile = Find("Tile_0");
        var layout = tile.Find("Art/Layout")?.GetComponent<RawImage>();
        Assert.IsNotNull(layout, "No layout on the first track tile.");
        Assert.IsNotNull(layout.texture, "The first track's layout wasn't drawn from its spline.");
        Assert.AreEqual(FilterMode.Point, layout.texture.filterMode);
        StringAssert.EndsWith(" MI", Text(tile.Find("Art/Length/LengthText")));
        CollectionAssert.Contains(new[] { "ROAD", "STREET", "OVAL", "DIRT" }, Text(tile.Find("Art/Type")));
        StringAssert.Contains(", ", Text(tile.Find("Place")));
    }

    [Test]
    public void FiltersNarrowTheTrackList()
    {
        int all = Count;
        Call("StepFilter", 1);   // ROAD
        Assert.AreEqual("ROAD", Get<string>("FilterName"));
        int road = Count;
        Call("StepFilter", 1);   // OVAL
        int oval = Count;
        Assert.Greater(road, 0);
        Assert.Greater(oval, road, "More ovals than road courses on the calendar.");
        Assert.LessOrEqual(road + oval, all);
        StringAssert.StartsWith($"{oval} TRACKS", Text(Find("Context")));
    }

    [Test]
    public void TheCursorMovesAndATapSelectsThenConfirms()
    {
        int cols = Get<int>("Columns");
        Assert.GreaterOrEqual(cols, 1);
        // The screen opens on the selected track; a tap on that tile would confirm it, so only tap when it is another.
        if (Index != 0) Call("TapTile", 0);
        Assert.AreEqual(0, Index);
        Assert.AreEqual("Track", Step);
        Call("MoveCursor", 1, 0);
        Assert.AreEqual(1, Index);
        Call("MoveCursor", 0, 1);
        Assert.AreEqual(1 + cols, Index);

        // Back to the first tile, a built track the cursor has left (with one column, a narrow Game view, it now
        // sits on tile 2, so tapping 2 would confirm).
        int other = 0;
        Call("TapTile", other);
        Assert.AreEqual(other, Index, "A tap on another tile selects it.");
        Assert.AreEqual("Track", Step, "The first tap only selects.");
        Call("TapTile", other);
        Assert.AreEqual("Series", Step, "Tapping the selected tile moves on.");
    }

    [Test]
    public void AnUnbuiltTrackIsGreyedAndCannotBePicked()
    {
        int unbuilt = -1;
        for (int i = 0; i < Get<int>("TileCount"); i++)
            if (Text(Find("Tile_" + i).Find("Place")) == Draftmaster.Tracks.RaceFlow.NotBuiltNote) { unbuilt = i; break; }
        Assert.GreaterOrEqual(unbuilt, 3, "The three built venues come first, then the greyed-out rest.");
        Call("TapTile", unbuilt);
        Call("TapTile", unbuilt);
        Assert.AreEqual("Track", Step, "An unbuilt track moved on to the series.");
    }

    [Test]
    public void SeriesThenCarThenBack()
    {
        Call("ConfirmSelection");
        Assert.AreEqual("Series", Step);
        Assert.AreEqual("SELECT SERIES", Get<string>("TitleText"));
        Assert.AreEqual(7, Count, "The seven championships of the world.");
        var cupCar = Find("Tile_" + Index).Find("Art/Car")?.GetComponent<RawImage>()?.texture;
        Assert.IsNotNull(cupCar, "The Cup tile should show its blank car instead of its code.");
        StringAssert.StartsWith("cup2", cupCar.name,
                                "Series Select should open on the Cup, the field that's seeded.");

        Call("ConfirmSelection");
        Assert.AreEqual("Car", Step);
        Assert.AreEqual("SELECT CAR", Get<string>("TitleText"));
        Assert.Greater(Count, 20, "The Cup field should be on the car screen.");
        Assert.IsNotNull(Find("Next")?.GetComponent<Button>(), "No NEXT button on the car screen.");
        StringAssert.Contains(" > ", Text(Find("Context")), "No Track > Series breadcrumb.");
        Assert.IsNotNull(Find("You"), "The player's car has no YOU chip.");
        Assert.IsNotNull(Find("Tile_0").Find("Art/Livery")?.GetComponent<Image>()?.sprite,
                         "The first car has no livery.");

        Find("Back").GetComponent<Button>().onClick.Invoke();
        Assert.AreEqual("Series", Step, "BACK from cars goes to series.");
        Call("GoBack");
        Assert.AreEqual("Track", Step, "BACK from series goes to tracks.");
    }

    [Test]
    public void RaceSettingsShowTheCarItsTeamAndTheDifficulty()
    {
        Call("ConfirmSelection");   // track
        Call("ConfirmSelection");   // series: the Cup
        Call("ConfirmSelection");   // car
        Assert.AreEqual("Settings", Step);
        Assert.AreEqual("RACE SETTINGS", Get<string>("TitleText"));
        Assert.IsNotNull(Find("Race")?.GetComponent<Button>(), "No RACE button on the last screen.");
        StringAssert.Contains(" > #", Text(Find("Context")), "No Track > Series > #number breadcrumb.");
        StringAssert.StartsWith("#", Text(Find("CarNumber")));
        Assert.IsFalse(string.IsNullOrEmpty(Text(Find("CarName"))), "The chosen car has no driver name.");
        StringAssert.DoesNotContain("#", Text(Find("CarName")), "The number is on its own line, not by the driver's name.");
        Assert.IsNotNull(Find("PlayerCar")?.Find("Livery")?.GetComponent<Image>()?.sprite, "The chosen car has no livery.");
        Assert.IsNull(Find("PlayerCar").Find("Asphalt"), "The chosen car sits in a grey box.");

        // Every team-mate gets a card, or the screen says there are none.
        int mates = Get<int>("TeammateCount"), cards = 0;
        foreach (var t in _go.GetComponentsInChildren<Transform>(false))
            if (t.name.StartsWith("Teammate_")) cards++;
        Assert.AreEqual(mates, cards);
        if (mates == 0) Assert.IsNotNull(Find("NoTeammates"));

        // Left / right step the difficulty; a bar sets it outright; it stops at 50% and 100%.
        Call("SetDifficulty", 100);   // ...and makes it the one left / right changes
        Call("MoveCursor", 1, 0);
        Assert.AreEqual(100, Get<int>("Difficulty"));
        Call("MoveCursor", -1, 0);
        Assert.AreEqual(95, Get<int>("Difficulty"));
        Assert.AreEqual("95%", Text(Find("DifficultyValue")));
        Find("Bar_60").GetComponent<Button>().onClick.Invoke();
        Assert.AreEqual(60, Get<int>("Difficulty"));
        for (int i = 0; i < 3; i++) Find("DifficultyDown").GetComponent<Button>().onClick.Invoke();
        Assert.AreEqual(50, Get<int>("Difficulty"));

        // BACK goes to the cars, and coming back in keeps the setting.
        Find("Back").GetComponent<Button>().onClick.Invoke();
        Assert.AreEqual("Car", Step);
        Call("ConfirmSelection");
        Assert.AreEqual(50, Get<int>("Difficulty"));
    }

    [Test]
    public void RaceSettingsOfferTheRaceAloneQualifyingOrTheFullWeekend()
    {
        for (int i = 0; i < 3; i++) Call("ConfirmSelection");
        Assert.AreEqual("Settings", Step);
        Assert.AreEqual("Sessions", Get<string>("SettingName"), "The cursor opens on the top setting.");
        foreach (var format in Draftmaster.Sim.RaceFormatRules.All)
        {
            Find("Format_" + format).GetComponent<Button>().onClick.Invoke();
            Assert.AreEqual(format, Get<Draftmaster.Sim.RaceFormat>("Format"));
            Assert.AreEqual(Draftmaster.Sim.RaceFormatRules.Note(format), Text(Find("FormatNote")), "The note is cut short.");
        }

        // Left / right step through them and stop at the ends; up / down leave for the next setting.
        Call("MoveCursor", 1, 0);
        Assert.AreEqual(Draftmaster.Sim.RaceFormat.FullWeekend, Get<Draftmaster.Sim.RaceFormat>("Format"));
        Call("MoveCursor", -1, 0);
        Assert.AreEqual(Draftmaster.Sim.RaceFormat.QualifyingAndRace, Get<Draftmaster.Sim.RaceFormat>("Format"));
        Call("MoveCursor", 0, 1);
        Assert.AreEqual("Length", Get<string>("SettingName"));
        Call("MoveCursor", 0, -1);
        Assert.AreEqual("Sessions", Get<string>("SettingName"));

        // BACK to the cars and in again keeps the choice.
        Call("GoBack");
        Call("ConfirmSelection");
        Assert.AreEqual(Draftmaster.Sim.RaceFormat.QualifyingAndRace, Get<Draftmaster.Sim.RaceFormat>("Format"));
    }

    [Test]
    public void RaceSettingsOfferTheLengthsAndStagesFromAFifthOfTheDistance()
    {
        for (int i = 0; i < 3; i++) Call("ConfirmSelection");
        Assert.AreEqual("Settings", Step);
        Call("SetLength", 10);
        foreach (int p in new[] { 3, 5, 10, 20, 25, 33, 50, 100 }) Assert.IsNotNull(Find("Length_" + p)?.GetComponent<Button>(), p + "%");
        StringAssert.StartsWith(Get<int>("RaceLaps") + " laps", Text(Find("LengthNote")));

        // Under a fifth of the distance the stages are greyed out, and off.
        Assert.IsFalse(Find("StagesOn").GetComponent<Button>().interactable);
        Assert.IsFalse(Find("StagesOff").GetComponent<Button>().interactable);
        Assert.IsFalse(Get<bool>("StagesOn"));
        Call("SetStages", true);
        Assert.IsFalse(Get<bool>("StagesOn"));
        Call("MoveCursor", 0, 1);
        Assert.AreEqual("Difficulty", Get<string>("SettingName"), "Down goes past the greyed-out stages.");
        Call("MoveCursor", 0, -1);
        Assert.AreEqual("Length", Get<string>("SettingName"));

        // From 20% they can be switched, and the choice is kept through a shorter length.
        Call("MoveCursor", 1, 0);
        Assert.AreEqual(20, Get<int>("LengthPercent"));
        Assert.IsTrue(Find("StagesOn").GetComponent<Button>().interactable);
        Find("StagesOn").GetComponent<Button>().onClick.Invoke();
        Assert.IsTrue(Get<bool>("StagesOn"));
        Call("MoveCursor", -1, 0);
        Assert.IsFalse(Get<bool>("StagesOn"));
        Find("Length_5").GetComponent<Button>().onClick.Invoke();
        Assert.AreEqual(5, Get<int>("LengthPercent"));
        Find("Length_100").GetComponent<Button>().onClick.Invoke();
        Assert.IsFalse(Get<bool>("StagesOn"), "switched off at 20%, still off at 100%");
    }

    // The Challenger Series fields the xfi25 cars: every tile a car with that carset's paint and a driver's name.
    [Test]
    public void TheChallengerSeriesFieldsTheXfi25Cars()
    {
        Call("ConfirmSelection");
        int challenger = -1;
        for (int i = 0; i < Count; i++)
            if (Find("Tile_" + i).Find("Art/Car")?.GetComponent<RawImage>()?.texture?.name == "xfi25livery7") challenger = i;
        Assert.GreaterOrEqual(challenger, 0, "No series tile shows the xfi25 car.");

        Call("TapTile", challenger);
        Call("ConfirmSelection");
        Assert.AreEqual("Car", Step);
        Assert.AreEqual(Draftmaster.Weekend.SeriesEntryLists2025.For(Draftmaster.Weekend.RacingSeries.National).Count, Count);
        for (int i = 0; i < Count; i++)
        {
            var livery = Find("Tile_" + i).Find("Art/Livery")?.GetComponent<Image>()?.sprite;
            Assert.IsNotNull(livery, $"Car tile {i} has no paint.");
            StringAssert.StartsWith("xfi25livery", livery.name);
        }
    }

    // Indy Open Wheel fields the irl24 cars: the drivers that paint was drawn for, each in their own.
    [Test]
    public void IndyFieldsTheIrl24Cars()
    {
        Call("ConfirmSelection");
        int indy = -1;
        for (int i = 0; i < Count; i++)
            if (Find("Tile_" + i).Find("Art/Car")?.GetComponent<RawImage>()?.texture?.name == "irl24livery10") indy = i;
        Assert.GreaterOrEqual(indy, 0, "No series tile shows the irl24 car.");

        Call("TapTile", indy);
        Call("ConfirmSelection");
        Assert.AreEqual("Car", Step);
        Assert.AreEqual("IOW", Get<string>("SelectedSeriesCode"));
        Assert.AreEqual(34, Count);
        var paint = new System.Collections.Generic.HashSet<string>();
        for (int i = 0; i < Count; i++)
        {
            var tile = Find("Tile_" + i);
            var livery = tile.Find("Art/Livery")?.GetComponent<Image>()?.sprite;
            Assert.IsNotNull(livery, $"Car tile {i} has no paint.");
            StringAssert.StartsWith("irl24livery", livery.name);
            Assert.AreEqual("#" + livery.name.Substring("irl24livery".Length), Text(tile.Find("Number")));
            Assert.IsTrue(paint.Add(livery.name), livery.name + " is entered twice.");
        }

        // Palou has team-mates to swap to on the race settings screen (Ganassi ran five cars).
        for (int i = 0; i < Count; i++)
            if (Text(Find("Tile_" + i).Find("Number")) == "#10") { Call("TapTile", i); break; }
        Call("ConfirmSelection");
        Assert.AreEqual("Settings", Step);
        Assert.AreEqual(4, Get<int>("TeammateCount"));
    }

    // The handoff's phone layout: bigger tiles, no keycaps, no "TAP A ..." hint, a taller footer button.
    [Test]
    public void ThePhoneLayoutUsesBiggerTilesAndNoKeycaps()
    {
        UiType.GetProperty("ForceHandheld").SetValue(_ui, true);
        Assert.AreEqual(150f, ((RectTransform)Find("Tile_0")).sizeDelta.x);
        Assert.IsNull(Find("Key_ENTER"), "A phone shows no ENTER keycap.");
        Assert.IsNull(Find("Key_ESC"), "A phone shows no ESC keycap.");
        // No "tap a ..." line on the track, series or car screen.
        foreach (var step in new[] { "Track", "Series", "Car" })
        {
            Assert.AreEqual(step, Step);
            Assert.AreEqual(0, Find("Hints").childCount, $"The {step} screen still has a hint in its footer.");
            if (step != "Car") Call("ConfirmSelection");
        }
        Call("GoBack");
        Call("GoBack");
        Assert.AreEqual(26f, ((RectTransform)Find("Next")).sizeDelta.y);

        UiType.GetProperty("ForceHandheld").SetValue(_ui, false);
        Assert.AreEqual(140f, ((RectTransform)Find("Tile_0")).sizeDelta.x);
        Assert.IsNotNull(Find("Key_ENTER"), "PC shows the ENTER keycap on NEXT.");
    }

    [Test]
    public void AnEmptySeriesStillOffersThePlayersOwnCar()
    {
        Call("ConfirmSelection");
        // Find a series with no field ("NO FIELD" chip).
        int empty = -1;
        for (int i = 0; i < Count; i++)
            if (Text(Find("Tile_" + i).Find("Art/Field/FieldText")) == "NO FIELD") { empty = i; break; }
        Assume.That(empty, Is.GreaterThanOrEqualTo(0), "Every series has a field.");

        Call("TapTile", empty);
        Call("ConfirmSelection");
        Assert.AreEqual("Car", Step);
        Assert.AreEqual(1, Count);
        Assert.IsNotNull(Find("You"));
    }

    // On a phone the header bar is sized off the screen, never smaller than the tiles' scale; it still spans the screen, and the grid starts under it.
    [Test]
    public void ThePhoneHeaderSpansTheScreenAndTheGridStartsUnderIt()
    {
        UiType.GetProperty("ForceHandheld").SetValue(_ui, false);
        Assert.AreEqual(1f, Find("Header").localScale.x);
        Assert.AreEqual(-35f, ((RectTransform)Find("Grid")).anchoredPosition.y);

        UiType.GetProperty("ForceHandheld").SetValue(_ui, true);
        var header = (RectTransform)Find("Header");
        float scale = header.localScale.x;
        Assert.GreaterOrEqual(scale, 1f);
        float width = ((RectTransform)Find("Screen")).sizeDelta.x;
        Assert.That(header.sizeDelta.x * scale, Is.InRange(width, width + scale), "The bar spans the screen.");
        float gridTop = -((RectTransform)Find("Grid")).anchoredPosition.y;
        Assert.That(gridTop, Is.InRange(35f * scale - 0.1f, 35f * scale + 1f));
    }

    // The footer matches it, button and all, on every step: it sits on the bottom edge, the button stays on the screen and
    // the grid stops where the footer starts.
    [Test]
    public void ThePhoneFooterMatchesTheHeaderAndStaysOnTheScreen()
    {
        UiType.GetProperty("ForceHandheld").SetValue(_ui, false);
        Assert.AreEqual(1f, Find("Footer").localScale.x);

        UiType.GetProperty("ForceHandheld").SetValue(_ui, true);
        float scale = Find("Header").localScale.x;
        Assert.GreaterOrEqual(scale, 1f);
        foreach (var name in new[] { "Next", "Next", "Next", "Race" })
        {
            var screen = ((RectTransform)Find("Screen")).sizeDelta;
            var foot = (RectTransform)Find("Footer");
            Assert.AreEqual(scale, foot.localScale.x, 1e-4f, "The footer matches the header.");
            Assert.That(foot.sizeDelta.x * scale, Is.InRange(screen.x, screen.x + scale), "The bar spans the screen.");
            float top = -foot.anchoredPosition.y, bottom = top + foot.sizeDelta.y * scale;
            Assert.That(bottom, Is.InRange(screen.y - 1f, screen.y + 0.1f), "The bar sits on the bottom edge.");

            var grid = (RectTransform)Find("Grid");
            Assert.AreEqual(top, -grid.anchoredPosition.y + grid.sizeDelta.y, 1f, "The grid stops at the footer.");

            var button = (RectTransform)Find(name);
            Assert.AreEqual(foot, button.parent);
            Assert.LessOrEqual((button.anchoredPosition.x + button.sizeDelta.x) * scale, screen.x, name + " runs off the side.");
            Assert.GreaterOrEqual(-button.anchoredPosition.y, 0f, name + " pokes out of the top of the bar.");
            Assert.LessOrEqual(-button.anchoredPosition.y + button.sizeDelta.y, foot.sizeDelta.y, name + " runs off the bottom.");
            if (name == "Next") Call("ConfirmSelection");
        }
    }
}
