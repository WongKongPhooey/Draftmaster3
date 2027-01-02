using Draftmaster.Sim;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

// Re-opening the setup sheet mid-session (back in the car after a tow, in practice or qualifying) must not be
// a free pit stop: only what the driver changed goes on the car. SetupAdjustment, read by
// CarSetup.ApplyChangesTo.
public class CarSetupAdjustTests
{
    [Test]
    public void UntouchedFuelSliderKeepsWhatIsLeft()
    {
        Assert.IsFalse(SetupAdjustment.ChangesFuel(12f, 12f));
        Assert.IsFalse(SetupAdjustment.ChangesFuel(12f, 12.2f), "Float noise is not a moved slider.");
    }

    [Test]
    public void MovedFuelSliderFillsToTheNewLoad()
    {
        Assert.IsTrue(SetupAdjustment.ChangesFuel(12f, 13f));
        Assert.IsTrue(SetupAdjustment.ChangesFuel(12f, 4f), "Draining counts as a change too.");
    }

    // The setup sheet sets grille tape on a slider (0-100% in 5% steps, 50% by default); the old soft/hard tyre
    // choice is gone.
    [Test]
    public void SetupPanelHasATapeSliderAndNoTyreChoice()
    {
        const string panelPrefab = "Assets/Resources/UI/CarSetupPanel.prefab";
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(panelPrefab);
        Assert.IsNotNull(prefab, $"{panelPrefab} is missing.");

        var slider = prefab.transform.Find("Panel/Tape/Slider")?.GetComponent<Slider>();
        Assert.IsNotNull(slider, "CarSetupPanel has no Panel/Tape/Slider.");
        Assert.IsNotNull(prefab.transform.Find("Panel/Tape/Value")?.GetComponent<Text>(), "CarSetupPanel has no Panel/Tape/Value.");
        Assert.IsNotNull(prefab.transform.Find("Panel/Tape/Note")?.GetComponent<Text>(), "CarSetupPanel has no Panel/Tape/Note.");
        Assert.IsNotNull(prefab.transform.Find("Panel/Fuel/Hint")?.GetComponent<Text>(), "CarSetupPanel has nowhere to show the litres per lap.");
        Assert.IsNull(prefab.transform.Find("Panel/Subtitle"), "The line under the setup panel's title is back.");
        Assert.IsNull(prefab.transform.Find("Panel/Tyres"), "The soft/hard tyre row is still on the setup panel.");

        var setupType = System.Type.GetType("CarSetup, Assembly-CSharp");
        Assert.IsNotNull(setupType, "CarSetup is missing.");
        var tape = setupType.GetField("tape");
        Assert.IsNotNull(tape, "CarSetup has no tape field.");
        Assert.AreEqual(GrilleTape.Default, (float)tape.GetValue(System.Activator.CreateInstance(setupType)), 1e-6f,
                        "A new setup should open half taped.");
        Assert.IsNull(setupType.GetField("compound"), "CarSetup still carries a tyre compound.");
    }

    // Every SINGLE RACE, and the first session of a career weekend, opens on a full tank and the middle of every
    // other slider.
    [Test]
    public void SessionDefaultsAreAFullTankAndMiddleSettings()
    {
        var setupType = System.Type.GetType("CarSetup, Assembly-CSharp");
        Assert.IsNotNull(setupType, "CarSetup is missing.");
        var make = setupType.GetMethod("SessionDefaults");
        Assert.IsNotNull(make, "CarSetup.SessionDefaults is missing.");
        var setup = make.Invoke(null, null);

        float Field(string name) => (float)setupType.GetField(name).GetValue(setup);
        float fullTank = (float)setupType.GetField("MaxFuel").GetRawConstantValue();
        Assert.AreEqual(fullTank, Field("fuelLitres"), 1e-6f, "fuel");
        Assert.AreEqual(0.5f, Field("tape"), 1e-6f, "tape");
        Assert.AreEqual(0f, Field("balance"), 1e-6f, "balance");
        Assert.AreEqual((SteeringRatio.Min + SteeringRatio.Max) * 0.5f, Field("steeringRatio"), 1e-6f, "steering");
        Assert.AreEqual(Field("steeringRatio"), SteeringRatio.Clamp(Field("steeringRatio")), 1e-6f,
                        "The slider only holds whole ratios.");
    }

    // ------------------------------------------------------------------ the career weekend

    static readonly string[] WeekendInts = { "setup.weekend.id", "setup.weekend.session" };
    static readonly string[] WeekendFloats =
        { "setup.weekend.balance", "setup.weekend.steering", "setup.weekend.tape", "setup.weekend.fuel" };

    // Clears the career weekend's setup for a test; the returned action puts the developer's own back.
    public static System.Action SnapshotWeekendKeys()
    {
        System.Action restore = () => { };
        foreach (var key in WeekendInts)
        {
            string k = key; bool had = PlayerPrefs.HasKey(k); int v = PlayerPrefs.GetInt(k);
            restore += () => { if (had) PlayerPrefs.SetInt(k, v); else PlayerPrefs.DeleteKey(k); };
            PlayerPrefs.DeleteKey(k);
        }
        foreach (var key in WeekendFloats)
        {
            string k = key; bool had = PlayerPrefs.HasKey(k); float v = PlayerPrefs.GetFloat(k);
            restore += () => { if (had) PlayerPrefs.SetFloat(k, v); else PlayerPrefs.DeleteKey(k); };
            PlayerPrefs.DeleteKey(k);
        }
        return restore;
    }

    const int Practice = 0, Qualifying = 1;
    static readonly System.Type SetupType = System.Type.GetType("CarSetup, Assembly-CSharp");

    static void Expect(object setup, float fuel, float tape, float balance, float steering, string when)
    {
        float Field(string name) => (float)SetupType.GetField(name).GetValue(setup);
        Assert.AreEqual(fuel, Field("fuelLitres"), 1e-4f, when + ": fuel");
        Assert.AreEqual(tape, Field("tape"), 1e-4f, when + ": tape");
        Assert.AreEqual(balance, Field("balance"), 1e-4f, when + ": balance");
        Assert.AreEqual(steering, Field("steeringRatio"), 1e-4f, when + ": steering");
    }

    static object Setup(float fuel, float tape, float balance, float steering)
    {
        var setup = System.Activator.CreateInstance(SetupType);
        SetupType.GetField("fuelLitres").SetValue(setup, fuel);
        SetupType.GetField("tape").SetValue(setup, tape);
        SetupType.GetField("balance").SetValue(setup, balance);
        SetupType.GetField("steeringRatio").SetValue(setup, steering);
        return setup;
    }

    static object LoadSession(int weekend, int session) =>
        SetupType.GetMethod("LoadForSession").Invoke(null, new object[] { weekend, session });

    static void SaveSession(object setup, int weekend, int session) =>
        SetupType.GetMethod("SaveForSession").Invoke(setup, new object[] { weekend, session });

    static object ForRace(int weekend) => SetupType.GetMethod("ForRace").Invoke(null, new object[] { weekend });

    // Balance and steering last the weekend; fuel and tape last the session; a new weekend starts over.
    [Test]
    public void HandlingCarriesThroughTheWeekendFuelAndTapeDoNot()
    {
        const int weekend = 424250;
        const float full = 76f, half = 0.5f, mid = 18f;
        var restore = SnapshotWeekendKeys();
        try
        {
            Expect(LoadSession(weekend, Practice), full, half, 0f, mid, "first session");

            SaveSession(Setup(20f, 0.8f, -0.5f, 10f), weekend, Practice);
            Expect(LoadSession(weekend, Practice), 20f, 0.8f, -0.5f, 10f, "back in the car in practice");
            Expect(LoadSession(weekend, Qualifying), full, half, -0.5f, 10f, "qualifying");

            SaveSession(Setup(12f, 1f, 0.3f, 14f), weekend, Qualifying);
            Expect(ForRace(weekend), full, half, 0.3f, 14f, "race with no plan");

            Expect(LoadSession(weekend + 1, Practice), full, half, 0f, mid, "next weekend, practice");
            Expect(LoadSession(weekend + 1, Qualifying), full, half, 0f, mid, "next weekend, qualifying first");
            Expect(ForRace(weekend + 1), full, half, 0f, mid, "next weekend, race first");
        }
        finally { restore(); PlayerPrefs.Save(); }
    }

    // A truck driver makes the race plan before practice: its fuel and tape are the race's alone, and the handling
    // is whatever was confirmed last.
    [Test]
    public void RacePlanKeepsItsFuelAndTapeAndTakesTheLatestHandling()
    {
        const int weekend = 424251;
        string[] ints = { "raceplan.weekend" };
        string[] floats = { "raceplan.tape", "raceplan.fuel", "raceplan.balance", "raceplan.steering" };
        var restore = SnapshotWeekendKeys();
        foreach (var key in ints)
        {
            string k = key; bool had = PlayerPrefs.HasKey(k); int v = PlayerPrefs.GetInt(k);
            restore += () => { if (had) PlayerPrefs.SetInt(k, v); else PlayerPrefs.DeleteKey(k); };
        }
        foreach (var key in floats)
        {
            string k = key; bool had = PlayerPrefs.HasKey(k); float v = PlayerPrefs.GetFloat(k);
            restore += () => { if (had) PlayerPrefs.SetFloat(k, v); else PlayerPrefs.DeleteKey(k); };
        }
        try
        {
            SetupType.GetMethod("SaveAsRacePlan").Invoke(Setup(60f, 0.6f, -0.2f, 9f), new object[] { weekend });
            Expect(ForRace(weekend), 60f, 0.6f, -0.2f, 9f, "the plan as made");
            Expect(LoadSession(weekend, Practice), 76f, 0.5f, -0.2f, 9f, "practice after the plan");

            SaveSession(Setup(15f, 1f, 0.4f, 20f), weekend, Qualifying);
            Expect(ForRace(weekend), 60f, 0.6f, 0.4f, 20f, "the race after qualifying");
        }
        finally { restore(); PlayerPrefs.Save(); }
    }
}
