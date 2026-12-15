using System.Collections.Generic;
using Draftmaster.Controls;
using NUnit.Framework;

// Where FormationSkip's "Skip the caution" plate goes on a phone with the touch driving controls up: inside the gap
// between the steering and the pedals held landscape, squeezed onto two lines and stood over the controls held
// upright. Never across a control either way.
public class TouchPromptPlaceTests
{
    // The prompt's face is fixed-advance: 7 kit px a character, at the phone's MustRead scale of 3.
    const float CharW = 21f;
    static float Measure(string s) => s.Length * CharW;

    // The plate round the line: the tap icon, its gap, the panel's insets (PixelGUI.MeasurePrompt at scale 3).
    const float Chrome = 48f + 24f + 48f;
    const float Gap = 18f;

    static TouchLayout Layout(float w, float h) =>
        new TouchLayout(new TouchRect(0f, 0f, w, h), TouchLayout.UnitFor(w, h));

    static List<TouchRect> Controls(TouchLayout l, bool upright, TouchSteerMode mode, bool laneRow)
    {
        var list = new List<TouchRect>();
        if (mode == TouchSteerMode.Buttons) { list.Add(l.steerLeft); list.Add(l.steerRight); }
        else list.Add(l.wheel);
        list.Add(l.brake);
        list.Add(l.throttle);
        if (laneRow) list.Add(l.UprightLane(mode));
        if (upright) list.Add(l.UprightRow(mode, laneRow, false));
        return list;
    }

    [Test]
    public void TwoLineWidth_BreaksAtTheMostEvenSpace()
    {
        // "Skipping the" / "caution..." beats "Skipping" / "the caution...".
        Assert.AreEqual(12 * CharW, TouchPromptPlace.TwoLineWidth("Skipping the caution...", Measure));
        Assert.AreEqual(8 * CharW, TouchPromptPlace.TwoLineWidth("Skip the caution", Measure));
    }

    [Test]
    public void TwoLineWidth_OneWord_IsItsOwnWidth()
    {
        Assert.AreEqual(7 * CharW, TouchPromptPlace.TwoLineWidth("Skipped", Measure));
        Assert.AreEqual(0f, TouchPromptPlace.TwoLineWidth("", Measure));
    }

    [Test]
    public void Bottom_SpanMissingEveryObstacle_StaysPut()
    {
        var obstacles = new List<TouchRect> { new TouchRect(0f, 500f, 100f, 100f), new TouchRect(900f, 400f, 100f, 200f) };
        Assert.AreEqual(580f, TouchPromptPlace.Bottom(300f, 700f, 580f, Gap, obstacles));
    }

    [Test]
    public void Bottom_StepsOverTheTallestObstacleTheSpanCrosses()
    {
        var obstacles = new List<TouchRect> { new TouchRect(0f, 500f, 310f, 100f), new TouchRect(900f, 300f, 100f, 300f) };
        Assert.AreEqual(500f - Gap, TouchPromptPlace.Bottom(300f, 700f, 580f, Gap, obstacles), "the left one only");
        Assert.AreEqual(300f - Gap, TouchPromptPlace.Bottom(300f, 890f, 580f, Gap, obstacles), "the gap reaches the right one");
    }

    // Held landscape (Josh's phone's cover screen, and a small handset): the one-line plate fits between the steering
    // and the pedals, so it never has to step over them.
    [TestCase(2376f, 1060f, TouchSteerMode.Buttons)]
    [TestCase(2376f, 1060f, TouchSteerMode.Wheel)]
    [TestCase(1600f, 720f, TouchSteerMode.Wheel)]
    [TestCase(2400f, 1080f, TouchSteerMode.Buttons)]
    public void Landscape_PlateFitsTheGapBetweenSteeringAndPedals(float w, float h, TouchSteerMode mode)
    {
        var l = Layout(w, h);
        float steerRight = l.SteerRight(mode);
        float room = TouchPromptPlace.LandscapeMaxWidth(w, steerRight, l.brake.x, Gap);
        float plate = Chrome + Measure("Skipping the caution...");
        Assert.GreaterOrEqual(room, plate, "one line fits the gap");

        float x = (w - plate) * 0.5f;
        Assert.Greater(x, steerRight);
        Assert.Less(x + plate, l.brake.x);
    }

    // Held upright the gap is too narrow: the two-line plate stands clear above every control its span crosses.
    [TestCase(1060f, 2376f, TouchSteerMode.Buttons, false)]
    [TestCase(1060f, 2376f, TouchSteerMode.Buttons, true)]
    [TestCase(1060f, 2376f, TouchSteerMode.Wheel, false)]
    [TestCase(1080f, 2400f, TouchSteerMode.Wheel, true)]
    [TestCase(720f, 1600f, TouchSteerMode.Buttons, false)]
    public void Upright_TwoLinePlate_ClearsEveryControl(float w, float h, TouchSteerMode mode, bool laneRow)
    {
        var l = Layout(w, h);
        float room = TouchPromptPlace.LandscapeMaxWidth(w, l.SteerRight(mode), l.brake.x, Gap);
        float plate = Chrome + TouchPromptPlace.TwoLineWidth("Skipping the caution...", Measure) + CharW;
        Assert.Less(room, plate, "upright, not even two lines fit between the steering and the pedals");

        float plateH = 2f * 54f + 48f;
        float x = (w - plate) * 0.5f;
        var controls = Controls(l, true, mode, laneRow);
        float bottom = TouchPromptPlace.Bottom(x, x + plate, h - 36f, Gap, controls);
        var box = new TouchRect(x, bottom - plateH, plate, plateH);

        foreach (var c in controls) Assert.IsFalse(box.Overlaps(c), $"{box} over {c}");
        Assert.Greater(box.y, h * 0.5f, "still in the lower half, not up over the car");
    }
}
