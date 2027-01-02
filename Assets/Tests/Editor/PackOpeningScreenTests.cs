using System;
using System.Collections.Generic;
using System.Reflection;
using Draftmaster.MasterDraft;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

// The Master Draft pack opening screen (MasterDraftUI.PackOpening.cs) built in the editor against a test profile
// and a hand-made pack: no session, no backend, no scene — MasterDraftUI.BuildOfflinePack, with the animation
// clock moved on by AdvancePack. Checks the sealed screen (pack, stripes, blinking prompt, bob), that the cards are
// dealt face down and turn over one at a time, and that confirm skips to the opened pack.
//
// Not named MasterDraft*Tests: those compile into Tools/HeadlessTests, and this needs Unity. MasterDraftUI lives in
// Assembly-CSharp, which an asmdef can't reference, so it is reached by reflection (as SeriesScreenTests is).
public class PackOpeningScreenTests
{
    static readonly Type UiType = Type.GetType("MasterDraftUI, Assembly-CSharp", throwOnError: true);

    GameObject _go;
    Component _ui;

    [SetUp]
    public void SetUp()
    {
        _go = new GameObject("PackOpeningScreenTest");
        _ui = _go.AddComponent(UiType);
    }

    [TearDown]
    public void TearDown()
    {
        if (_go != null) Object.DestroyImmediate(_go);
    }

    object Call(string method, params object[] args) =>
        UiType.GetMethod(method, BindingFlags.Public | BindingFlags.Instance).Invoke(_ui, args);

    T Get<T>(string property) =>
        (T)UiType.GetProperty(property, BindingFlags.Public | BindingFlags.Instance).GetValue(_ui);

    string Stage => Get<string>("PackStageName");
    int FaceUp => Get<int>("PackCardsFaceUp");
    int Crunches => Get<int>("PackCrunches");
    Transform Layer => _go.transform.Find("Canvas/PackOpening");

    Transform Find(string name)
    {
        foreach (var t in Layer.GetComponentsInChildren<Transform>(true))
            if (t.name == name) return t;
        return null;
    }

    // Six cards, the third an Epic.
    static List<CardInstance> TestPack()
    {
        var cards = new List<CardInstance>();
        for (int i = 0; i < 6; i++)
        {
            var def = new CardDefinition
            {
                id = "DRV-" + i, type = CardType.Driver, name = "Driver " + i, overall = 60 + i,
                rarity = i == 2 ? Rarity.Epic : Rarity.Common,
            };
            cards.Add(new CardInstance("uid" + i, def));
        }
        return cards;
    }

    static MasterDraftProfile TestProfile() => new MasterDraftProfile
    {
        schemaVersion = MasterDraftProfile.CurrentSchema,
        playerId = "pack-test",
        coins = 5000,
    };

    void Open() => Call("BuildOfflinePack", TestProfile(), TestPack(), PackKind.Standard);

    [Test]
    public void Sealed_PackFloatsOverItsShadowAndThePromptBlinks()
    {
        Open();
        Assert.AreEqual("Sealed", Stage);
        Assert.IsNotNull(Layer, "the pack screen covers the menu");
        Assert.IsNotNull(Find("Stripes"), "striped stage");
        Assert.IsNotNull(Find("Header"), "Open Packs header bar");
        var pack = (RectTransform)Find("Pack");
        var shadow = (RectTransform)Find("PackShadow");
        var prompt = Find("Prompt").GetComponent<CanvasGroup>();
        Assert.IsNotNull(pack);
        Assert.IsNotNull(shadow);
        Assert.IsNull(Find("PackCard0"), "no cards until the pack is opened");

        float restY = pack.anchoredPosition.y;
        float shadowY = shadow.anchoredPosition.y;
        Assert.AreEqual(1f, prompt.alpha, "prompt on");

        Call("AdvancePack", 0.65f);
        Assert.AreEqual(restY + 4f, pack.anchoredPosition.y, 0.01f, "bob: 4 px up for the second half of the cycle");
        Assert.AreEqual(shadowY, shadow.anchoredPosition.y, 0.01f, "the shadow stays put");
        Assert.AreEqual(0f, prompt.alpha, "prompt off for the second half of the blink");

        Call("AdvancePack", 0.6f);
        Assert.AreEqual(restY, pack.anchoredPosition.y, 0.01f);
        Assert.AreEqual(1f, prompt.alpha);
        Assert.AreEqual("Sealed", Stage, "the pack waits for the player");
    }

    [Test]
    public void Opened_CardsAreDealtFaceDownThenFlipOneAtATime()
    {
        Open();
        Call("ConfirmPack");
        Assert.AreEqual("Opening", Stage);

        // Through the tear and into the deal.
        for (int i = 0; i < 20 && Stage == "Opening"; i++) Call("AdvancePack", 0.05f);
        Assert.AreEqual("Dealing", Stage);
        Assert.AreEqual(0, FaceUp);
        for (int i = 0; i < 6; i++)
        {
            var card = Find("PackCard" + i);
            Assert.IsNotNull(card, $"card {i} dealt");
            Assert.IsTrue(card.Find("Back").gameObject.activeSelf, $"card {i} shows its back");
            Assert.IsFalse(card.Find("Card").gameObject.activeSelf, $"card {i} face hidden");
        }

        var flipped = new bool[6];
        int last = 0;
        bool sawEpicCallout = false, sawEpicGlow = false;
        for (int step = 0; step < 700 && Stage != "Revealed"; step++)
        {
            Call("AdvancePack", 0.02f);
            if (Stage == "Revealed") break;
            int up = FaceUp;
            Assert.AreEqual(up, Crunches, "a crunch as each card's face turns up, the title logo's sound");
            Assert.GreaterOrEqual(up, last, "cards never turn back over");
            Assert.LessOrEqual(up - last, 1, "one card at a time");
            last = up;

            var glow = Find("PackCard2").Find("Glow").GetComponent<UnityEngine.UI.Image>();
            if (glow.enabled)
            {
                sawEpicGlow = true;
                Assert.AreEqual(2, up, "the Epic glows while it is next, face down");
            }
            Assert.IsFalse(Find("PackCard0").Find("Glow").GetComponent<UnityEngine.UI.Image>().enabled, "a Common never glows");

            int turning = 0;
            for (int i = 0; i < 6; i++)
            {
                var slot = Find("PackCard" + i);
                if (slot.localScale.x < 0.999f) { turning++; flipped[i] = true; }
                bool faceShown = slot.Find("Card").gameObject.activeSelf;
                Assert.AreNotEqual(faceShown, slot.Find("Back").gameObject.activeSelf, $"card {i}: back or face, never both");
                if (i >= up + 1) Assert.IsFalse(faceShown, $"card {i} still face down while card {up} is next");
            }
            Assert.LessOrEqual(turning, 1, "only one card mid-flip");
            if (Find("Caption").GetComponent<TMPro.TMP_Text>().text.Contains("Epic")) sawEpicCallout = true;
        }

        Assert.AreEqual("Revealed", Stage);
        Assert.AreEqual(6, FaceUp);
        Assert.AreEqual(6, Crunches, "one crunch per card, no more");
        for (int i = 0; i < 6; i++) Assert.IsTrue(flipped[i], $"card {i} turned over (scaled about its centre)");
        Assert.IsTrue(sawEpicCallout, "the Epic gets a call-out");
        Assert.IsTrue(sawEpicGlow, "and glows before it turns over");
        Assert.IsNotNull(Find("Button_pack.done"), "Done once the pack is open");
        Assert.IsNotNull(Find("Button_pack.again"), "a bought pack offers another");
    }

    [Test]
    public void Confirm_SkipsTheAnimationToTheOpenedPack()
    {
        Open();
        Call("ConfirmPack");                 // open
        Call("AdvancePack", 0.1f);
        Call("ConfirmPack");                 // skip
        Assert.AreEqual("Revealed", Stage);
        Assert.AreEqual(6, FaceUp);
        Assert.AreEqual(0, Crunches, "a skip turns the cards over silently");
        for (int i = 0; i < 6; i++)
        {
            var slot = Find("PackCard" + i);
            Assert.AreEqual(1f, slot.localScale.x, 0.001f);
            Assert.IsTrue(slot.Find("Card").gameObject.activeSelf);
        }
    }

    // ------------------------------------------------------------------ shiny (alt paint) cars

    static readonly Type ShineType = Type.GetType("MasterDraftCardShine, Assembly-CSharp", throwOnError: true);

    // The test pack with card 4 swapped for a car in the #21 alt paint (a livery that ships in Resources).
    static List<CardInstance> ShinyPack()
    {
        var cards = TestPack();
        cards[4] = new CardInstance("uid4", new CardDefinition
        {
            id = "CAR-CHV-1", type = CardType.Car, name = "Cup CHV Pro", overall = 74, rarity = Rarity.Rare,
            power = 78, handling = 73, draft = 73, reliability = 78,
            paint = "cup26_21_alt1", paintLivery = "cup26livery21blankalt1", paintName = "No. 21 alt paint",
            boostTrack = TrackKind.Superspeedway, boost = 2,
        });
        return cards;
    }

    [Test]
    public void Shiny_AnAltPaintCarGlittersAndGetsACallout()
    {
        Call("BuildOfflinePack", TestProfile(), ShinyPack(), PackKind.Standard);
        Call("ConfirmPack");
        const string callout = "Shiny Alt Paint!   Superspeedway +2";
        bool sawCallout = false, sawDim = false;
        for (int step = 0; step < 700 && Stage != "Revealed"; step++)
        {
            Call("AdvancePack", 0.02f);
            var caption = Find("Caption");   // none until the cards are dealt
            if (caption != null && caption.GetComponent<TMPro.TMP_Text>().text == callout) sawCallout = true;
            var first = Find("PackCard0");
            if (Stage == "Flipping" && first.GetComponent<CanvasGroup>().alpha < 0.9f)
            {
                sawDim = true;
                Assert.AreEqual(1f, Find("PackCard4").GetComponent<CanvasGroup>().alpha, "the shiny itself stays lit");
            }
        }
        Assert.AreEqual("Revealed", Stage);
        Assert.IsTrue(sawCallout, "the shiny car gets a call-out as it turns over");
        Assert.IsTrue(sawDim, "the rest of the pack dims behind it");
        Assert.AreEqual(1f, Find("PackCard0").GetComponent<CanvasGroup>().alpha, "and comes back");
        Assert.AreEqual("SSW +2", Find("PackCard4").Find("Card/Inner/Stats").GetComponent<TMPro.TMP_Text>().text, "the boost is on the card");
        Assert.AreEqual(callout, Find("Caption").GetComponent<TMPro.TMP_Text>().text, "and over the opened pack");

        // Only the alt paint card shines.
        for (int i = 0; i < 6; i++)
        {
            var face = Find("PackCard" + i).Find("Card");
            Assert.AreEqual(i == 4, face.GetComponent(ShineType) != null, $"card {i}");
        }

        var shiny = Find("PackCard4").Find("Card");
        var shine = shiny.GetComponent(ShineType);
        Assert.IsNotNull(shiny.Find("Inner/Livery"), "the alt paint is shown on the card");
        Assert.AreEqual("ALT", shiny.Find("Inner/Type").GetComponent<TMPro.TMP_Text>().text);
        Assert.IsNull(shiny.Find("Inner/OVR"), "no rating on an alt paint");
        Assert.IsNotNull(shiny.Find("Inner/Sheen"), "a sheen layer");
        Assert.IsNotNull(shiny.Find("Inner/Sparkle0"), "glitter");

        // Run its clock: the frame steps through the holo colours, the sheen sweeps, the glitter twinkles.
        var tick = ShineType.GetMethod("Tick");
        var frameColour = ShineType.GetProperty("FrameColour");
        var sheenShowing = ShineType.GetProperty("SheenShowing");
        var sparklesShowing = ShineType.GetProperty("SparklesShowing");
        var colours = new HashSet<Color>();
        bool sheenOn = false, sheenOff = false;
        int maxSparkles = 0;
        for (int i = 0; i < 300; i++)
        {
            tick.Invoke(shine, new object[] { 0.02f });
            colours.Add((Color)frameColour.GetValue(shine));
            if ((bool)sheenShowing.GetValue(shine)) sheenOn = true; else sheenOff = true;
            maxSparkles = Math.Max(maxSparkles, (int)sparklesShowing.GetValue(shine));
        }
        Assert.GreaterOrEqual(colours.Count, 4, "holo frame cycles");
        Assert.IsTrue(sheenOn && sheenOff, "the sheen comes and goes");
        Assert.Greater(maxSparkles, 0, "glitter twinkles");
    }

    [Test]
    public void CardFace_CarsPrintNoRatingButDriversAndCrewChiefsDo()
    {
        var build = Type.GetType("MasterDraftCardView, Assembly-CSharp", throwOnError: true).GetMethod("Build");
        foreach (var size in new[] { new Vector2(74f, 90f), new Vector2(150f, 200f) })   // small and big faces
            foreach (var type in new[] { CardType.Driver, CardType.Car, CardType.CrewChief })
            {
                var def = new CardDefinition { id = "X", type = type, name = "Card", overall = 74, rarity = Rarity.Rare };
                var face = (Transform)build.Invoke(null, new object[] { _go.transform, def, size, false, null });
                Assert.AreEqual(type != CardType.Car, face.Find("Inner/OVR") != null, $"{type} at {size}");
            }
    }

    [Test]
    public void CardFace_StatNamesSitLeftAndValuesRight()
    {
        var build = Type.GetType("MasterDraftCardView, Assembly-CSharp", throwOnError: true).GetMethod("Build");
        foreach (var size in new[] { new Vector2(74f, 90f), new Vector2(116f, 112f), new Vector2(150f, 200f) })
            foreach (var type in new[] { CardType.Driver, CardType.Car, CardType.CrewChief })
            {
                var def = new CardDefinition
                {
                    id = "X", type = type, name = "Card", overall = 74, rarity = Rarity.Rare,
                    superspeedways = 91, speedways = 88, qualifying = 85,
                    power = 81, handling = 72, draft = 63, reliability = 54, pitSpeed = 81, strategy = 72, setup = 63,
                };
                var face = (Transform)build.Invoke(null, new object[] { _go.transform, def, size, false, null });
                string at = $"{type} at {size}";
                var inner = (RectTransform)face.Find("Inner");
                float right = size.x - 6f - 6f;   // the frame, then the padding
                float lastRight = 0f;
                float? topRow = null;
                foreach (var suffix in new[] { "", "2" })
                {
                    var names = inner.Find("Stats" + suffix)?.GetComponent<TMPro.TMP_Text>();
                    if (names == null) { Assert.AreEqual("2", suffix, at); continue; }
                    var values = inner.Find("StatValues" + suffix).GetComponent<TMPro.TMP_Text>();
                    Assert.AreEqual(TMPro.TextAlignmentOptions.BottomLeft, names.alignment, at);
                    Assert.AreEqual(TMPro.TextAlignmentOptions.BottomRight, values.alignment, at);
                    StringAssert.IsMatch(@"^[A-Z \n]+$", names.text, at);
                    StringAssert.IsMatch(@"^[0-9 \n]+$", values.text, at);
                    Assert.AreEqual(names.text.Split('\n').Length, values.text.Split('\n').Length, at);
                    Assert.Less(names.GetPreferredValues(names.text).x + values.GetPreferredValues(values.text).x,
                                names.rectTransform.sizeDelta.x, at + ": name and value don't touch");
                    foreach (var text in new[] { names, values })
                    {
                        text.ForceMeshUpdate();
                        topRow ??= text.textInfo.lineInfo[0].baseline;
                        Assert.AreEqual(topRow.Value, text.textInfo.lineInfo[0].baseline, 0.1f, at + ": the top row lines up");
                    }
                    lastRight = values.rectTransform.anchoredPosition.x + values.rectTransform.sizeDelta.x;
                }
                Assert.AreEqual(right, lastRight, 1f, at + ": values end at the right edge");
            }
    }
}
