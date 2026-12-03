using System;
using NUnit.Framework;
using UnityEngine;

// The crew chief's headset puts the player at their own pit box: just off the front of the team's pit-box cart
// (PitBoxStand), on the same line across the lane as the cart, so out of the car's way and right beside the box.
// It used to stand him where the pit-box chief NPC was, which the paddock boundary could push tens of metres off
// pit road, and then let the boundary clamp drag the walking body further still — the middle of nowhere.
//
// CrewChiefController lives in Assembly-CSharp, which an asmdef can't reference, so it is reached by reflection.
public class CrewChiefStandTests
{
    static readonly Type ChiefType = Type.GetType("CrewChiefController, Assembly-CSharp");
    static readonly Type StandType = Type.GetType("PitBoxStand, Assembly-CSharp");

    static Vector3 BesideStand(Vector3 standPos, Vector3 standUp)
    {
        Assert.IsNotNull(ChiefType, "CrewChiefController is gone from Assembly-CSharp; this test is out of date.");
        var method = ChiefType.GetMethod("BesideStand");
        Assert.IsNotNull(method, "CrewChiefController has no BesideStand rule.");
        return (Vector3)method.Invoke(null, new object[] { standPos, standUp });
    }

    static float CartLength()
    {
        Assert.IsNotNull(StandType, "PitBoxStand is gone from Assembly-CSharp; this test is out of date.");
        return (float)StandType.GetField("LengthM").GetValue(null);
    }

    [Test]
    public void Chief_StandsJustOffTheFrontOfTheCart_OnItsLineAcrossTheLane()
    {
        // A box on a lane running 30 degrees off the x axis.
        Vector3 stand = new Vector3(120f, -45f, -0.12f);
        Vector3 up = Quaternion.Euler(0f, 0f, 30f) * Vector3.up;

        Vector3 at = BesideStand(stand, up);
        Vector3 off = at - stand;
        float along = Vector2.Dot(off, up);
        float across = Vector2.Dot(off, new Vector2(up.y, -up.x));

        Assert.Greater(along, CartLength() * 0.5f, "The chief is stood inside the cart.");
        Assert.Less(along, CartLength() * 0.5f + 1.5f, "The chief is not beside the cart any more.");
        Assert.AreEqual(0f, across, 1e-4f, "The chief has drifted across the lane off the cart's line.");
    }

    [Test]
    public void Chief_IgnoresAnyTiltOutOfThePlane()
    {
        Vector3 stand = new Vector3(3f, 4f, 0f);
        Vector3 flat = BesideStand(stand, Vector3.up);
        Vector3 tilted = BesideStand(stand, new Vector3(0f, 1f, 0.2f));

        Assert.AreEqual(stand.z, flat.z, 1e-5f, "Standing beside the cart moved him towards or away from the camera.");
        Assert.AreEqual(0f, ((Vector2)(flat - tilted)).magnitude, 1e-4f, "A tilted cart frame put him somewhere else.");
    }
}
