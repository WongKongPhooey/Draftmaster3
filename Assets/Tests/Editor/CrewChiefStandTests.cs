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

    Component Build() =>
        (Component)StandType.GetMethod("Build").Invoke(null, new object[] { _root.transform, 0, 3.4f, -0.02f });

    static void SetRoof(Component stand, float alpha) => StandType.GetMethod("SetRoof").Invoke(stand, new object[] { alpha });

    static SpriteRenderer Part(Component stand, string name) =>
        stand.GetComponentsInChildren<SpriteRenderer>(true).FirstOrDefault(r => r.name == name);

    [Test]
    public void TheChiefStandsInTheMiddleOfTheCart_InFrontOfItsFloor()
    {
        var stand = new Vector3(120f, -45f, -0.12f);
        var at = (Vector3)StandType.GetMethod("ChiefSpot").Invoke(null, new object[] { stand });
        Assert.AreEqual(0f, ((Vector2)(at - stand)).magnitude, 1e-4f);
        Assert.Less(at.z, stand.z, "The cart's opaque floor would hide him.");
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
    public void TheChiefIsUnderTheRoofAndOverTheFloor()
    {
        var stand = Build();
        SetRoof(stand, 0.5f);
        int chief = SortingLayer.GetLayerValueFromName("Vehicles");   // the on-foot rig's layer
        Assert.Greater(SortingLayer.GetLayerValueFromID(Part(stand, "RoofCanopy").sortingLayerID), chief);
        Assert.Less(SortingLayer.GetLayerValueFromID(Part(stand, "Console").sortingLayerID), chief);
    }
}
