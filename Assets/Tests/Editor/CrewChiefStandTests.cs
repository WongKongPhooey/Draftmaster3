using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

// The crew chief's headset puts the player inside their own pit-box cart (PitBoxStand), whose roof fades off to show
// him among his four consoles and goes back on afterwards. It used to stand him where the pit-box chief NPC was, which
// the paddock boundary could push tens of metres off pit road - the middle of nowhere.
//
// PitBoxStand lives in Assembly-CSharp, which an asmdef can't reference, so it is reached by reflection.
public class CrewChiefStandTests
{
    static readonly Type StandType = Type.GetType("PitBoxStand, Assembly-CSharp");

    GameObject _root;

    [SetUp]
    public void SetUp()
    {
        Assert.IsNotNull(StandType, "PitBoxStand is gone from Assembly-CSharp; this test is out of date.");
        _root = new GameObject("CrewChiefStandTests");
    }

    [TearDown] public void TearDown() => UnityEngine.Object.DestroyImmediate(_root);

    Component Build(float lateral = 3.4f) =>
        (Component)StandType.GetMethod("Build").Invoke(null, new object[] { _root.transform, 0, lateral, -0.02f });

    static void SetRoof(Component stand, float alpha) => StandType.GetMethod("SetRoof").Invoke(stand, new object[] { alpha });

    static SpriteRenderer Part(Component stand, string name) =>
        stand.GetComponentsInChildren<SpriteRenderer>(true).FirstOrDefault(r => r.name == name);

    [Test]
    public void TheChiefIsAtHisDeskLookingAtTheCar_InFrontOfTheFloor([Values(3.4f, -3.4f)] float lateral)
    {
        _root.transform.rotation = Quaternion.Euler(0f, 0f, 35f);
        var stand = Build(lateral);
        var at = (Vector3)StandType.GetMethod("ChiefSpot").Invoke(stand, null);
        var looks = (Vector2)StandType.GetMethod("ChiefFacing").Invoke(stand, new object[] { -1 });
        Vector2 toCar = (_root.transform.position - stand.transform.position).normalized;   // the car is the box's origin
        Vector2 off = at - stand.transform.position;

        Assert.AreEqual(1f, Vector2.Dot(looks, toCar), 1e-3f);
        Assert.AreEqual(1f, Vector2.Dot(off.normalized, toCar), 1e-3f, "the desk is down the car's side");
        Assert.Less(off.magnitude, 0.3f);
        Assert.Less(at.z, stand.transform.position.z, "The cart's opaque floor would hide him.");
    }

    [Test]
    public void AClosedCartHasNothingBuiltInsideIt()
    {
        var stand = Build();
        SetRoof(stand, 1f);
        Assert.IsNull(stand.transform.Find("Inside"), "forty closed carts should not carry forty interiors");
    }

    [Test]
    public void TheRoofFadesOffAndComesBack()
    {
        var stand = Build();
        var canopy = stand.transform.Find("Canopy").GetComponent<MeshRenderer>();

        SetRoof(stand, 0.4f);
        Assert.IsFalse(canopy.enabled, "the solid canopy would hide the fade");
        Assert.AreEqual(0.4f, Part(stand, "RoofCanopy").color.a, 1e-4f);
        Assert.AreEqual(4, stand.GetComponentsInChildren<SpriteRenderer>().Count(r => r.name == "Console"));

        SetRoof(stand, 1f);
        Assert.IsTrue(canopy.enabled);
        Assert.IsFalse(stand.transform.Find("Inside").gameObject.activeSelf);
    }

    [Test]
    public void EveryConsoleIsDrawnAndCanBePressed()
    {
        var names = (string[])StandType.GetField("ConsoleArt").GetValue(null);
        Assert.AreEqual(4, names.Length);
        Assert.IsNotNull(Resources.Load<Sprite>("PitBox/Floor"), "Resources/PitBox/Floor.png");
        foreach (string name in names)
        {
            var sprite = Resources.Load<Sprite>("PitBox/" + name);
            Assert.IsNotNull(sprite, $"Resources/PitBox/{name}.png");
            Assert.IsTrue(sprite.texture.isReadable, $"{name}: the tap area is read off its pixels (Read/Write)");
            var area = (Rect)StandType.GetMethod("DrawnArea").Invoke(null, new object[] { sprite });
            Assert.Greater(area.width, 0f, $"{name} has nothing drawn on it");
        }
    }

    [Test]
    public void HeTurnsToTheConsoleWhoseScreenIsUp([Values(3.4f, -3.4f)] float lateral)
    {
        var stand = Build(lateral);
        SetRoof(stand, 0.5f);
        var spot = (Vector3)StandType.GetMethod("ChiefSpot").Invoke(stand, null);
        var names = (string[])StandType.GetField("ConsoleArt").GetValue(null);
        var consoles = stand.GetComponentsInChildren<SpriteRenderer>().Where(r => r.name == "Console").ToArray();
        for (int i = 0; i < names.Length; i++)
        {
            var sr = consoles.First(r => r.sprite.name.StartsWith(names[i]));
            var area = (Rect)StandType.GetMethod("DrawnArea").Invoke(null, new object[] { sr.sprite });
            Vector2 to = sr.transform.TransformPoint(area.center) - spot;
            var looks = (Vector2)StandType.GetMethod("ChiefFacing").Invoke(stand, new object[] { i });
            Assert.AreEqual(1f, Vector2.Dot(looks.normalized, to.normalized), 1e-3f, names[i]);
        }
    }

    [Test]
    public void AConsoleIsPressedWhereItIsDrawn()
    {
        var tex = new Texture2D(20, 32, TextureFormat.RGBA32, false);
        tex.SetPixels32(new Color32[20 * 32]);
        for (int x = 14; x < 19; x++)
            for (int y = 21; y < 29; y++) tex.SetPixel(x, y, Color.white);
        tex.Apply();
        var sprite = Sprite.Create(tex, new Rect(0, 0, 20, 32), new Vector2(0.5f, 0.5f), 10f);

        var area = (Rect)StandType.GetMethod("DrawnArea").Invoke(null, new object[] { sprite });
        Assert.AreEqual(0.4f, area.xMin, 1e-4f);
        Assert.AreEqual(0.9f, area.xMax, 1e-4f);
        Assert.AreEqual(0.5f, area.yMin, 1e-4f);
        Assert.AreEqual(1.3f, area.yMax, 1e-4f);

        UnityEngine.Object.DestroyImmediate(sprite);
        UnityEngine.Object.DestroyImmediate(tex);
    }

    [Test]
    public void TheChiefIsUnderTheRoofAndOverTheFloor()
    {
        var stand = Build();
        SetRoof(stand, 0.5f);
        int chief = SortingLayer.GetLayerValueFromName("Vehicles");   // the on-foot rig's layer
        Assert.Greater(SortingLayer.GetLayerValueFromID(Part(stand, "RoofCanopy").sortingLayerID), chief);
        Assert.Less(SortingLayer.GetLayerValueFromID(Part(stand, "Console").sortingLayerID), chief);
    }
}
