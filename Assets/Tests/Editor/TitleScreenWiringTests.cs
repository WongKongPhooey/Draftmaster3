using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// The demo's front-to-back route is data, not code — which row runs which command, where each one goes,
// and which scene the game boots into all live in scene assets and the build settings. A row whose
// destination is missing from the build settings draws disabled instead of throwing, which is only
// visible in play mode and reads as "the button does nothing" — so the whole chain is checked here
// rather than by pressing it:
//
//   TitleScreen (boot) → RaceScene at WatkinsGlen, or → TeamGarage
//   RV laptop / factory laptop → GarageScreen → BACK to whichever of those opened it
//
// Nothing here names TitleScreenUI's type: this assembly can't reference Assembly-CSharp, so components
// are read the way the inspector reads them, through SerializedObject, and looked up by type name.
public class TitleScreenWiringTests
{
    const string TitleScenePath = "Assets/Scenes/TitleScreen.unity";
    const string GarageScenePath = "Assets/Scenes/GarageScreen.unity";
    const string FactoryScenePath = "Assets/Menus/TeamGarage.unity";

    // TitleScreenUI.Command, in declaration order.
    const int NewSeason = 0;
    const int Continue = 1;
    const int Exhibition = 2;
    const int LoadScene = 3;
    const int NotWired = 4;
    const int RestartDemo = 5;
    const int JoinCoop = 6;
    const int Tutorial = 7;

    Scene _title;

    // Additive: the editor keeps whatever scene it had open while these run.
    [SetUp]
    public void OpenTitle()
    {
        _title = EditorSceneManager.OpenScene(TitleScenePath, OpenSceneMode.Additive);
    }

    [TearDown]
    public void CloseTitle()
    {
        if (_title.IsValid() && _title.isLoaded) EditorSceneManager.CloseScene(_title, true);
    }

    [Test]
    public void EveryMenuDestinationIsInTheBuildSettings()
    {
        var menu = Menu();
        Assert.IsTrue(InBuild(TitleScenePath), "TitleScreen itself has to be in the build settings to be loaded back into.");
        Assert.IsTrue(InBuild(SceneAsset(menu.FindProperty("raceSceneName").stringValue)),
                      "The race scene the season rows load is not in the build settings.");

        var rows = menu.FindProperty("rows");
        for (int i = 0; i < rows.arraySize; i++)
        {
            var row = rows.GetArrayElementAtIndex(i);
            if (row.FindPropertyRelative("command").enumValueIndex != LoadScene) continue;

            string label = row.FindPropertyRelative("label").stringValue;
            string scene = row.FindPropertyRelative("sceneName").stringValue;
            Assert.IsNotEmpty(scene, $"The {label} row loads a scene but names none.");
            Assert.IsTrue(InBuild(SceneAsset(scene)),
                          $"The {label} row loads '{scene}', which is not in the build settings — it will draw disabled.");
        }
    }

    [Test]
    public void SeasonRowsHaveSomewhereToRace()
    {
        var menu = Menu();
        Assert.AreEqual(Continue, CommandOf(menu, "CAREER"), "CAREER should resume the selected track.");

        // There is deliberately no NEW SEASON row: CAREER is the only door into the career, and a second
        // row that also opened one was picked by mistake more often than it was picked on purpose. The
        // one-race door is SINGLE RACE, which picks a track and a driver — EXHIBITION, which jumped
        // straight in on whatever was selected, is off the menu for the same reason.
        Assert.IsFalse(HasRow(menu, "NEW SEASON"),
                       "NEW SEASON is back on the title menu; CAREER is the career door.");

        // newSeasonTrackId is still the opening round: TUTORIAL starts there, and both rows that resume
        // a selection fall back to it when the saved track has no layout (OpeningTrack). The race scene
        // builds its road from that id, so it needs both halves of a track — the spline asset and the
        // package of scenery bound to it.
        string trackId = menu.FindProperty("newSeasonTrackId").stringValue;
        Assert.IsNotEmpty(trackId, "No opening track; the career would fall back to whatever the calendar starts with.");
        Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<Object>($"Assets/Resources/Tracks/{trackId}.asset"),
                         $"'{trackId}' has no geometry at Assets/Resources/Tracks/{trackId}.asset.");
        Assert.IsNotNull(AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Resources/TrackPackages/{trackId}.prefab"),
                         $"'{trackId}' has no content package at Assets/Resources/TrackPackages/{trackId}.prefab.");
    }

    // The demo boots into the title screen, so it has to be the first enabled scene in the list —
    // everything downstream is reached from it.
    [Test]
    public void TheGameBootsIntoTheTitleScreen()
    {
        foreach (var scene in EditorBuildSettings.scenes)
        {
            if (!scene.enabled) continue;
            Assert.AreEqual(TitleScenePath, scene.path,
                            $"The first enabled build scene is '{scene.path}', so the game boots into that, not the title.");
            return;
        }
        Assert.Fail("No scene in the build settings is enabled.");
    }

    // The car sheet is a thing in the world now, opened from a laptop the player walks up to. A GARAGE
    // row on the title menu would put it back where the player never stands.
    [Test]
    public void TheTitleMenuDoesNotOpenTheGarageDirectly()
    {
        var menu = Menu();
        var rows = menu.FindProperty("rows");
        for (int i = 0; i < rows.arraySize; i++)
        {
            var row = rows.GetArrayElementAtIndex(i);
            if (row.FindPropertyRelative("command").enumValueIndex != LoadScene) continue;
            Assert.AreNotEqual(SceneName(GarageScenePath), row.FindPropertyRelative("sceneName").stringValue,
                               $"The '{row.FindPropertyRelative("label").stringValue}' row opens the garage screen from the menu; " +
                               "it belongs behind a laptop in the RV or the factory.");
        }
    }

    // The factory used to have a row of its own on the title menu. It is reached from the laptop in the
    // factory and in the RV now, like the car sheet next to it, so the row has gone — but the scene it
    // opened is still a place the player walks into, and a scene missing from the build settings fails
    // at the point of loading rather than here. So what is checked is the half that survived: TeamGarage
    // is still in the build, and nothing on the title menu is a shortcut to it.
    [Test]
    public void TheFactoryIsReachedFromALaptopAndNotTheTitleMenu()
    {
        Assert.IsTrue(InBuild(FactoryScenePath),
                      "The factory is not in the build settings, so the laptop that opens it loads nothing.");

        var rows = Menu().FindProperty("rows");
        for (int i = 0; i < rows.arraySize; i++)
        {
            var row = rows.GetArrayElementAtIndex(i);
            if (row.FindPropertyRelative("command").enumValueIndex != LoadScene) continue;
            Assert.AreNotEqual(SceneName(FactoryScenePath), row.FindPropertyRelative("sceneName").stringValue,
                               $"The '{row.FindPropertyRelative("label").stringValue}' row opens the factory from the " +
                               "menu; it belongs behind a laptop in the RV or the factory.");
        }
    }

    // BACK (the sheet's close X) goes wherever GarageScreenLoader remembers; titleSceneName is the
    // fallback for a cold open, so it still has to name a real scene.
    [Test]
    public void GarageScreenFallsBackToTheTitle()
    {
        var garage = EditorSceneManager.OpenScene(GarageScenePath, OpenSceneMode.Additive);
        try
        {
            var ui = Find(garage, "GarageScreenUI");
            Assert.AreEqual(SceneName(TitleScenePath), ui.FindProperty("titleSceneName").stringValue);
        }
        finally
        {
            if (garage.IsValid() && garage.isLoaded) EditorSceneManager.CloseScene(garage, true);
        }
    }

    // The factory is the walk-in half of the garage: a laptop to open the sheet on, and a door back out,
    // because nothing else in that scene changes scene and the pause menu doesn't arm itself there.
    [Test]
    public void TheFactoryHasALaptopAndAWayOut()
    {
        var factory = EditorSceneManager.OpenScene(FactoryScenePath, OpenSceneMode.Additive);
        try
        {
            Assert.IsNotNull(FindOrNull(factory, "LaptopInteractable"),
                             "The team factory has no laptop, so the garage sheet can't be opened there.");

            var door = Find(factory, "SceneDoorInteractable");
            Assert.AreEqual(SceneName(TitleScenePath), door.FindProperty("sceneName").stringValue,
                            "The factory's exit door should lead back to the title screen.");
        }
        finally
        {
            if (factory.IsValid() && factory.isLoaded) EditorSceneManager.CloseScene(factory, true);
        }
    }

    // The RV's laptop isn't in a scene to read — RVInterior generates the room when PitLaneStart hands it
    // a spawn point. So build one the way the game does and look at what came out. Both devices are
    // checked: the satnav is the pattern the laptop copies, and losing either is the same silent failure.
    [Test]
    public void TheRvInteriorCarriesALaptopAndASatnav()
    {
        var type = System.Type.GetType("RVInterior, Assembly-CSharp");
        Assert.IsNotNull(type, "RVInterior is missing from Assembly-CSharp.");

        var host = new GameObject("RVInteriorUnderTest");
        var player = new GameObject("PlayerUnderTest");
        try
        {
            var rv = host.AddComponent(type);
            var initialise = type.GetMethod("Initialize");
            Assert.IsNotNull(initialise, "RVInterior.Initialize is gone; this test builds the room through it.");
            initialise.Invoke(rv, new object[] { Vector3.zero, player.transform, null, null });

            Assert.IsTrue(HasComponent(host, "LaptopInteractable"),
                          "The RV interior built no laptop, so there is no way into the garage sheet from a race weekend.");
            Assert.IsTrue(HasComponent(host, "SatnavInteractable"),
                          "The RV interior built no satnav.");
        }
        finally
        {
            Object.DestroyImmediate(host);
            Object.DestroyImmediate(player);
        }
    }

    // The menu is drawn by the layout in the scene and driven by the list on the component, and the two
    // are edited separately — a row dragged up the column doesn't move in the list. When they disagree
    // the cursor jumps around the menu instead of walking down it, which is only visible by pressing the
    // arrow keys. So the walk order the binder computes is checked against the column itself.
    [Test]
    public void ArrowKeysWalkTheMenuInTheOrderItIsDrawn()
    {
        var menu = Menu();
        var drawn = DrawnRowLabels();

        CollectionAssert.AreEqual(drawn, WalkOrder(menu),
                                  "Pressing DOWN does not move down the menu: the walk order and the column disagree.");

        // With the list and the column currently in the same order, that alone would also pass if the
        // binder just read the list. So turn the list upside down: the menu should still walk top to
        // bottom, because that is what the player sees.
        Reverse(menu);
        try
        {
            CollectionAssert.AreEqual(drawn, WalkOrder(menu),
                                      "The arrow keys follow the rows list rather than the column the player reads.");
        }
        finally
        {
            Reverse(menu);
        }
    }

    // There used to be two menus — the full release's column, and a shorter demo one built from the same
    // rows by a per-row build flag. The demo's is the menu now: the flag, the DemoMode class behind it and
    // the code that hid rows are all gone, so the column in the scene is the column the player reads and
    // nothing at runtime can change its membership.
    //
    // Which means the scene is the only thing left to check. The retired rows must not be in it — nothing
    // would hide one that came back, it would simply be on the menu — and TUTORIAL must be, wired to
    // the Tutorial command. Draftmaster > UI > Make The Demo Menu The Only Menu takes the
    // retired ones out of a scene that still has them.
    [Test]
    public void TheMenuIsTheDemoColumn()
    {
        var menu = Menu();
        var drawn = WalkOrder(menu);

        CollectionAssert.AreEqual(DrawnRowLabels(), drawn,
                                  "The menu the binder walks is not the column the scene draws.");

        foreach (string retired in new[] { "NEW SEASON", "EXHIBITION", "TEAM FACTORY" })
            CollectionAssert.DoesNotContain(drawn, retired,
                                            $"The title menu draws the retired {retired} row.");

        // TUTORIAL took RESTART DEMO's place (2026-12-01): Draftmaster > UI > Replace RESTART DEMO Row With
        // TUTORIAL.
        CollectionAssert.DoesNotContain(drawn, "RESTART DEMO", "RESTART DEMO is back on the title menu.");
        CollectionAssert.Contains(drawn, "TUTORIAL", "The title menu has no TUTORIAL row.");
        Assert.AreEqual(Tutorial, CommandOf(menu, "TUTORIAL"),
                        "The TUTORIAL row does not run the tutorial command.");
    }

    // The CAREER row's subtitle says where the career is sat and when it was last written. TitleScreenUI
    // fills it at runtime by looking for a child of the row called "Chapter" — by name, so that the builder
    // does not have to know about a line the design added by hand. Rename or delete that child and the
    // subtitle silently keeps whatever placeholder copy the scene was saved with, which is exactly the bug
    // it replaced, so the name is checked here rather than trusted.
    [Test]
    public void TheContinueRowCarriesTheSubtitleTheMenuFillsIn()
    {
        var rows = Menu().FindProperty("rows");

        for (int i = 0; i < rows.arraySize; i++)
        {
            var row = rows.GetArrayElementAtIndex(i);
            if (row.FindPropertyRelative("command").enumValueIndex != Continue) continue;

            var rect = row.FindPropertyRelative("rect").objectReferenceValue as RectTransform;
            Assert.IsNotNull(rect, "The CAREER row has no rect, so there is nothing to hang a subtitle on.");

            var subtitle = rect.Find(SubtitleName);
            Assert.IsNotNull(subtitle,
                             $"The CAREER row has no '{SubtitleName}' child — the menu has nowhere to write " +
                             "which track the career is at and when it was last saved.");
            Assert.IsNotNull(subtitle.GetComponent<TMPro.TextMeshProUGUI>(),
                             $"'{SubtitleName}' under the CAREER row is not a text object.");
            return;
        }

        Assert.Fail("The menu has no CAREER row to carry a subtitle.");
    }

    // TitleScreenUI.SubtitleName.
    const string SubtitleName = "Chapter";

    // The bottom-right keyboard legend is there for a keyboard player and only them: it carries
    // KeyboardLegend (which hides it on a phone and while a pad is in use) and never takes a click meant
    // for the menu.
    [Test]
    public void TheKeyboardLegendIsPcOnlyAndClickThrough()
    {
        Component legend = null;
        foreach (var root in _title.GetRootGameObjects())
            foreach (var c in root.GetComponentsInChildren<MonoBehaviour>(true))
                if (legend == null && c != null && c.GetType().Name == "KeyboardLegend") legend = c;
        Assert.IsNotNull(legend, "TitleScreen has no KeyboardLegend — run Draftmaster > UI > Title Keyboard Legend.");
        Assert.IsNotNull(legend.GetComponent<CanvasGroup>(), "The legend has no CanvasGroup to hide it with.");
        foreach (var g in legend.GetComponentsInChildren<UnityEngine.UI.Graphic>(true))
            Assert.IsFalse(g.raycastTarget, $"Legend piece '{g.name}' would swallow clicks.");
    }

    // A row that is drawn but missing from the list can never be selected — the cursor steps over a
    // visible line and Enter on it does nothing.
    [Test]
    public void EveryDrawnMenuRowIsWiredIntoTheList()
    {
        var rows = Menu().FindProperty("rows");
        var wired = new List<string>();
        for (int i = 0; i < rows.arraySize; i++)
        {
            var rect = rows.GetArrayElementAtIndex(i).FindPropertyRelative("rect").objectReferenceValue;
            Assert.IsNotNull(rect, $"Row '{rows.GetArrayElementAtIndex(i).FindPropertyRelative("label").stringValue}' has no rect.");
            wired.Add(RowLabel(rect.name));
        }

        foreach (string drawn in DrawnRowLabels())
            Assert.Contains(drawn, wired, $"The menu draws a '{drawn}' row that is not in TitleScreenUI.rows.");
        Assert.AreEqual(DrawnRowLabels().Count, wired.Count, "TitleScreenUI.rows holds rows the menu does not draw.");
    }

    // The arrow on the selected row flashes, and it flashes because of a component on the cursor itself
    // (IronOvalBlink). The scene cannot hold onto one — the reference does not survive a save, which is
    // why TitleScreenUI.EnsureBlink puts one back at load — so what is checked here is the two halves the
    // menu needs for that to land: every row has a cursor to blink, and the binder still installs the
    // blink on it. Either half missing gives the same bug, a selection that sits there solid, and it is
    // only visible by watching the menu in play mode.
    [Test]
    public void EveryMenuRowGetsAFlashingCursor()
    {
        var menu = Menu();
        var installed = new List<Object>();
        try
        {
            var drawn = new List<(string label, GameObject cursor, bool had)>();
            var rows = menu.FindProperty("rows");
            for (int i = 0; i < rows.arraySize; i++)
            {
                var row = rows.GetArrayElementAtIndex(i);
                string label = row.FindPropertyRelative("label").stringValue;

                var cursor = row.FindPropertyRelative("cursor").objectReferenceValue as GameObject;
                Assert.IsNotNull(cursor, $"Row '{label}' has no cursor wired, so selecting it draws no arrow at all.");

                drawn.Add((label, cursor, cursor.GetComponent(BlinkType) != null));
            }
            Assert.IsNotEmpty(drawn, "The menu draws no rows at all.");

            InstallCursorBlinks(menu);

            foreach (var (label, cursor, had) in drawn)
            {
                var blink = cursor.GetComponent(BlinkType);
                Assert.IsNotNull(blink, $"The menu left the '{label}' cursor without a blink, so that row's arrow " +
                                        "sits there solid instead of flashing.");
                Assert.Greater(new SerializedObject(blink).FindProperty("interval").floatValue, 0f,
                               $"The '{label}' cursor's blink has no interval, so it never toggles.");
                if (!had) installed.Add(blink);
            }
        }
        finally
        {
            foreach (var component in installed) Object.DestroyImmediate(component);
        }
    }

    // IronOvalBlink, named rather than referenced: this assembly cannot see Assembly-CSharp.
    const string BlinkType = "IronOvalBlink";

    // What Start() does about the blink, driven the way WalkOrder drives RebuildOrder — through the binder
    // itself, so the test fails when the menu stops installing them rather than when the scene stops
    // carrying them, which it cannot (see TitleScreenUI.InstallCursorBlinks).
    static void InstallCursorBlinks(SerializedObject menu)
    {
        var binder = menu.targetObject;

        var rebuild = binder.GetType().GetMethod("RebuildOrder", Flags);
        Assert.IsNotNull(rebuild, "TitleScreenUI.RebuildOrder is gone; nothing sorts the rows into the order they are drawn.");
        rebuild.Invoke(binder, null);

        var install = binder.GetType().GetMethod("InstallCursorBlinks", Flags);
        Assert.IsNotNull(install, "TitleScreenUI.InstallCursorBlinks is gone — nothing puts the flash on the " +
                                  "selection arrow, so the menu opens on a still arrow whatever the scene holds.");
        install.Invoke(binder, null);
    }

    // MASTER DRAFT was a NotWired placeholder until the mode existed; it now opens the mode's menu scene,
    // sits between SINGLE RACE and MULTIPLAYER, and that scene's BACK leads home to the title screen.
    [Test]
    public void MasterDraftRowOpensTheMasterDraftMenu()
    {
        const string masterDraftScenePath = "Assets/Scenes/MasterDraft.unity";
        var menu = Menu();
        Assert.AreEqual(LoadScene, CommandOf(menu, "MASTER DRAFT"), "MASTER DRAFT is not wired to load a scene.");

        var rows = menu.FindProperty("rows");
        string scene = null;
        for (int i = 0; i < rows.arraySize; i++)
        {
            var row = rows.GetArrayElementAtIndex(i);
            if (row.FindPropertyRelative("label").stringValue == "MASTER DRAFT")
                scene = row.FindPropertyRelative("sceneName").stringValue;
        }
        Assert.AreEqual(SceneName(masterDraftScenePath), scene, "MASTER DRAFT loads the wrong scene.");
        Assert.IsTrue(InBuild(masterDraftScenePath), "MasterDraft.unity is not in the build settings, so the row draws disabled.");

        var drawn = DrawnRowLabels();
        int at = drawn.IndexOf("MASTER DRAFT");
        Assert.Greater(at, 0, "MASTER DRAFT is not drawn on the menu.");
        Assert.AreEqual("SINGLE RACE", drawn[at - 1], "MASTER DRAFT should sit directly under SINGLE RACE.");
        if (at + 1 < drawn.Count) Assert.AreEqual("MULTIPLAYER", drawn[at + 1], "MASTER DRAFT should sit directly above MULTIPLAYER.");

        var masterDraft = EditorSceneManager.OpenScene(masterDraftScenePath, OpenSceneMode.Additive);
        try
        {
            var ui = Find(masterDraft, "MasterDraftUI");
            Assert.AreEqual(SceneName(TitleScenePath), ui.FindProperty("titleSceneName").stringValue,
                            "Backing out of Master Draft should lead to the title screen.");
        }
        finally
        {
            if (masterDraft.IsValid() && masterDraft.isLoaded) EditorSceneManager.CloseScene(masterDraft, true);
        }
    }

    // ------------------------------------------------------------------ helpers

    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic;

    // The row labels in the order the arrow keys would step through them.
    static List<string> WalkOrder(SerializedObject menu)
    {
        var binder = menu.targetObject;

        var rebuild = binder.GetType().GetMethod("RebuildOrder", Flags);
        Assert.IsNotNull(rebuild, "TitleScreenUI.RebuildOrder is gone; the menu no longer sorts its rows by where they are drawn.");
        rebuild.Invoke(binder, null);

        var order = (int[])binder.GetType().GetField("_order", Flags).GetValue(binder);
        Assert.IsNotNull(order, "TitleScreenUI built no walk order.");

        menu.Update();
        var rows = menu.FindProperty("rows");
        var walked = new List<string>();
        foreach (int i in order)
            walked.Add(rows.GetArrayElementAtIndex(i).FindPropertyRelative("label").stringValue);
        return walked;
    }

    // Flips the rows list in place. Applied to the live component so the binder sees it; run twice it
    // puts the list back exactly as it was, which is why the caller does.
    static void Reverse(SerializedObject menu)
    {
        var rows = menu.FindProperty("rows");
        for (int i = 0; i < rows.arraySize - 1; i++) rows.MoveArrayElement(rows.arraySize - 1, i);
        menu.ApplyModifiedPropertiesWithoutUndo();
    }

    // Every row the column draws, top first, whatever build it belongs to.
    List<string> DrawnRowLabels()
    {
        var menu = MenuColumn();
        var found = new List<RectTransform>();
        foreach (RectTransform child in menu)
            if (child.name.StartsWith("Row_")) found.Add(child);
        Assert.IsNotEmpty(found, "The title menu draws no rows.");

        found.Sort((a, b) => b.anchoredPosition.y.CompareTo(a.anchoredPosition.y));

        var labels = new List<string>();
        foreach (var rect in found) labels.Add(RowLabel(rect.name));
        return labels;
    }

    RectTransform MenuColumn()
    {
        foreach (var root in _title.GetRootGameObjects())
        {
            var menu = root.transform.Find("Column/Menu") as RectTransform;
            if (menu != null) return menu;
        }
        Assert.Fail("The title screen has no Column/Menu to draw rows in.");
        return null;
    }

    static string RowLabel(string objectName) =>
        objectName.StartsWith("Row_") ? objectName.Substring("Row_".Length).Replace('_', ' ') : objectName;

    SerializedObject Menu() => Find(_title, "TitleScreenUI");

    static SerializedObject Find(Scene scene, string typeName)
    {
        var found = FindOrNull(scene, typeName);
        if (found == null) Assert.Fail($"{scene.name} has no {typeName}.");
        return found;
    }

    static SerializedObject FindOrNull(Scene scene, string typeName)
    {
        foreach (var root in scene.GetRootGameObjects())
            foreach (var behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
                if (behaviour != null && behaviour.GetType().Name == typeName)
                    return new SerializedObject(behaviour);
        return null;
    }

    static bool HasComponent(GameObject root, string typeName)
    {
        foreach (var behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
            if (behaviour != null && behaviour.GetType().Name == typeName) return true;
        return false;
    }

    // Is the row on the menu at all? CommandOf fails the test when it is missing, which is right when a row
    // is expected and wrong when its absence is the thing being asserted.
    static bool HasRow(SerializedObject menu, string label)
    {
        var rows = menu.FindProperty("rows");
        for (int i = 0; i < rows.arraySize; i++)
            if (rows.GetArrayElementAtIndex(i).FindPropertyRelative("label").stringValue == label) return true;
        return false;
    }

    static int CommandOf(SerializedObject menu, string label)
    {
        var rows = menu.FindProperty("rows");
        for (int i = 0; i < rows.arraySize; i++)
        {
            var row = rows.GetArrayElementAtIndex(i);
            if (row.FindPropertyRelative("label").stringValue == label)
                return row.FindPropertyRelative("command").enumValueIndex;
        }
        Assert.Fail($"The title screen has no {label} row.");
        return -1;
    }

    static bool InBuild(string scenePath)
    {
        foreach (var scene in EditorBuildSettings.scenes)
            if (scene.enabled && scene.path == scenePath) return true;
        return false;
    }

    static string SceneName(string path) => System.IO.Path.GetFileNameWithoutExtension(path);

    // SceneManager.LoadScene takes a bare name; the build list holds paths. Resolve one to the other so the
    // check fails on a genuinely missing scene rather than on the two spellings disagreeing.
    static string SceneAsset(string sceneName)
    {
        foreach (var scene in EditorBuildSettings.scenes)
            if (SceneName(scene.path) == sceneName) return scene.path;
        return sceneName;
    }
}
