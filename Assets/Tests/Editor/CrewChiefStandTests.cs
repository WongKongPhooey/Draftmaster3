using System;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

// The crew chief's headset puts the player inside their own pit-box cart (PitBoxStand), whose roof fades off to show
// him at his desk of three consoles and goes back on afterwards. It used to stand him where the pit-box chief NPC was, which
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
        Assert.IsNotNull(Part(stand, "Floor"));
        Assert.AreEqual(0, stand.GetComponentsInChildren<SpriteRenderer>().Count(r => r.name == "Console"),
                        "the consoles are drawn on the floor, not sprites of their own");

        SetRoof(stand, 1f);
        Assert.IsTrue(canopy.enabled);
        Assert.IsFalse(stand.transform.Find("Inside").gameObject.activeSelf);
    }

    [Test]
    public void ThereIsAConsoleOnTheDeskInFrontOfEachChair()
    {
        int count = (int)StandType.GetField("ConsoleCount").GetValue(null);
        var px = (RectInt[])StandType.GetField("ConsolePx").GetValue(null);
        Assert.AreEqual(3, count);
        Assert.AreEqual(count, px.Length);

        var floor = Resources.Load<Sprite>("PitBox/Floor");
        Assert.IsNotNull(floor, "Resources/PitBox/Floor.png");
        var bounds = new RectInt(0, 0, (int)floor.rect.width, (int)floor.rect.height);
        for (int i = 0; i < count; i++)
        {
            Assert.IsTrue(bounds.Contains(px[i].min) && bounds.Contains(px[i].max - Vector2Int.one), $"console {i} is off the drawing");
            if (i > 0) Assert.Less(px[i].yMax, px[i - 1].yMin + 1, "front of the cart first, and no two overlapping");
        }
        foreach (string gone in new[] { "Fuel", "Tyres", "Pace", "Damage" })
            Assert.IsNull(Resources.Load<Sprite>("PitBox/" + gone), $"Resources/PitBox/{gone}.png should be gone");
    }

    [Test]
    public void HeFacesTheConsoleWhoseScreenIsUp([Values(3.4f, -3.4f)] float lateral)
    {
        var stand = Build(lateral);
        SetRoof(stand, 0.5f);
        var spot = (Vector3)StandType.GetMethod("ChiefSpot").Invoke(stand, null);
        var desk = (Vector2)StandType.GetMethod("ChiefFacing").Invoke(stand, new object[] { -1 });
        for (int i = 0; i < 3; i++)
        {
            var centre = (Vector3)StandType.GetMethod("ConsoleCentre").Invoke(stand, new object[] { i });
            var looks = (Vector2)StandType.GetMethod("ChiefFacing").Invoke(stand, new object[] { i });
            Vector2 to = centre - spot;
            Assert.AreEqual(1f, Vector2.Dot(looks.normalized, to.normalized), 1e-3f, $"console {i}");
            Assert.Greater(Vector2.Dot(to, desk), 0f, $"console {i} is across the desk, on the car's side");
        }
        // His own chair is the middle one: that console is straight in front of him.
        var middle = (Vector3)StandType.GetMethod("ConsoleCentre").Invoke(stand, new object[] { 1 });
        Assert.AreEqual(1f, Vector2.Dot(((Vector2)(middle - spot)).normalized, desk.normalized), 0.02f);
    }

    [Test]
    public void AConsoleIsPressedWhereItIsOnTheDrawing()
    {
        var tex = new Texture2D(20, 32, TextureFormat.RGBA32, false);
        var sprite = Sprite.Create(tex, new Rect(0, 0, 20, 32), new Vector2(0.5f, 0.5f), 10f);

        var area = (Rect)StandType.GetMethod("PixelsToMetres").Invoke(null, new object[] { new RectInt(14, 21, 5, 8), sprite });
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
        Assert.Less(SortingLayer.GetLayerValueFromID(Part(stand, "Floor").sortingLayerID), chief);
    }
}
