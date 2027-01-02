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

    // The lane plate must not pass for a button, on PC or phone: both draw this strip, solid under the text and gone
    // at its left and right ends.
    [Test]
    public void ThePlatesStrip_FadesOutAtBothEnds()
    {
        var t = Type.GetType("PixelGUI, Assembly-CSharp");
        Assert.IsNotNull(t, "PixelGUI not found");
        var p = t.GetProperty("FadeEdges", BindingFlags.Public | BindingFlags.Static);
        Assert.IsNotNull(p, "PixelGUI.FadeEdges not found");
        var tex = (UnityEngine.Texture2D)p.GetValue(null);
        int last = tex.width - 1;
        Assert.Less(tex.GetPixel(0, 0).a, 0.02f);
        Assert.Less(tex.GetPixel(last, 0).a, 0.02f);
        Assert.AreEqual(1f, tex.GetPixel(tex.width / 2, 0).a);
        for (int x = 1; x <= last / 2; x++)
        {
            Assert.GreaterOrEqual(tex.GetPixel(x, 0).a, tex.GetPixel(x - 1, 0).a, "the fade must only rise inwards");
            Assert.AreEqual(tex.GetPixel(x, 0).a, tex.GetPixel(last - x, 0).a, 0.005f, "the two ends must match");
        }
    }
}
