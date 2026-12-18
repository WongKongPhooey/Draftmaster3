using System;
using System.Reflection;
using NUnit.Framework;

// The plate over the PC AUTO button (DriveModeController.HintPlateWidth): the lane pick sits on a plate exactly as wide
// as the button, and only a message too long for that widens it. Reached by reflection, as the test assembly does not
// reference Assembly-CSharp.
public class AutoHintPlateTests
{
    const float ButtonW = 78f;   // AUTO's 72 px face and its 3 px border each side

    static float Width(float buttonW, float textW)
    {
        var t = Type.GetType("DriveModeController, Assembly-CSharp");
        Assert.IsNotNull(t, "DriveModeController not found");
        var m = t.GetMethod("HintPlateWidth", BindingFlags.Public | BindingFlags.Static);
        Assert.IsNotNull(m, "DriveModeController.HintPlateWidth not found");
        return (float)m.Invoke(null, new object[] { buttonW, textW });
    }

    [Test]
    public void ALabelThatFits_IsExactlyTheButtonsWidth()
    {
        Assert.AreEqual(ButtonW, Width(ButtonW, 40f));
        Assert.AreEqual(ButtonW, Width(ButtonW, ButtonW - 8f));
    }

    [Test]
    public void ALongerMessage_WidensThePlate_ToAWholeEvenWidth()
    {
        float w = Width(ButtonW, 95.3f);
        Assert.GreaterOrEqual(w, 95.3f + 8f);
        Assert.AreEqual(0f, w % 2f);
    }
}
