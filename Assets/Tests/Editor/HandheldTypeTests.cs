using Draftmaster.Controls;
using NUnit.Framework;

// Phone type sizing: a speech bubble is world-space text, and on a handheld it has to come out on screen at
// the same height as the kit's body line whatever the camera's zoom. HandheldType.WorldLineMetres is the
// conversion; these pin it.
public class HandheldTypeTests
{
    // The kit's data face at 3x on a 1080-line phone: 53 px of line.
    const float BodyLinePx = 53f;

    [Test]
    public void MenuRowsOpenOutOnAHandheldOnlyAsFarAsTheScreenHasRoom()
    {
        Assert.That(HandheldType.RowHeight(false, 63f, 84f, 500f, 10), Is.EqualTo(63f), "desktop: as laid out");
        Assert.That(HandheldType.RowHeight(true, 63f, 84f, 105f, 10), Is.EqualTo(73f), "its share of what is spare");
        Assert.That(HandheldType.RowHeight(true, 63f, 84f, 500f, 10), Is.EqualTo(84f), "no taller than a thumb needs");
        Assert.That(HandheldType.RowHeight(true, 63f, 84f, -20f, 10), Is.EqualTo(63f), "no room: never squashed");
        Assert.That(HandheldType.RowHeight(true, 90f, 84f, 500f, 10), Is.EqualTo(90f), "already tall enough");
    }

    [Test]
    public void MustReadPlatesKeepTheKitScaleOnADesktop()
    {
        Assert.That(HandheldType.MustReadScale(false, 2), Is.EqualTo(2));
        Assert.That(HandheldType.MustReadScale(false, 3), Is.EqualTo(3));
        Assert.That(HandheldType.MustReadScale(false, 6), Is.EqualTo(6));
    }

    [Test]
    public void MustReadPlatesGoUpAboutAThirdOnAHandheld()
    {
        Assert.That(HandheldType.MustReadScale(true, 1), Is.EqualTo(2));
        Assert.That(HandheldType.MustReadScale(true, 2), Is.EqualTo(3));   // a 720-line phone, or a capped tablet
        Assert.That(HandheldType.MustReadScale(true, 1.5f), Is.EqualTo(2f));    // a 750-line iPhone
        Assert.That(HandheldType.MustReadScale(true, 2.5f), Is.EqualTo(3.5f));  // a 1440-line phone
        Assert.That(HandheldType.MustReadScale(true, 3), Is.EqualTo(4));
        Assert.That(HandheldType.MustReadScale(true, 4), Is.EqualTo(5));
        Assert.That(HandheldType.MustReadScale(true, 6), Is.EqualTo(8));
        Assert.That(HandheldType.MustReadScale(true, 0), Is.EqualTo(2));   // a bad scale is read as 1
    }

    [Test]
    public void LineFillsTheSameShareOfTheScreenAsTheHudLine()
    {
        const float screenH = 1080f, ortho = 3.5f;
        float metres = HandheldType.WorldLineMetres(BodyLinePx, screenH, ortho);

        // What that many metres projects to through the camera, in screen pixels.
        float onScreen = metres / (2f * ortho) * screenH;
        Assert.That(onScreen, Is.EqualTo(BodyLinePx).Within(0.001f));
    }

    [Test]
    public void ZoomingInShrinksTheWorldSizeSoTheScreenSizeHolds()
    {
        // Indoors the on-foot camera pulls in from 3.5 to 2.5. A fixed world size grew by 40% on screen there;
        // the fitted size shrinks by the same ratio instead.
        float outdoors = HandheldType.WorldLineMetres(BodyLinePx, 1080f, 3.5f);
        float indoors = HandheldType.WorldLineMetres(BodyLinePx, 1080f, 2.5f);
        Assert.That(indoors / outdoors, Is.EqualTo(2.5f / 3.5f).Within(0.0001f));
    }

    [Test]
    public void SmallerThanTheOldDoubledPhoneSize()
    {
        // The old phone rule was 2x the desktop's 0.22 m, which on the paddock camera was ~40% taller than the
        // objective strip's detail line — the "a bit too big" dialogue.
        float metres = HandheldType.WorldLineMetres(BodyLinePx, 1080f, 3.5f);
        Assert.That(metres, Is.LessThan(0.44f));
        Assert.That(metres, Is.GreaterThan(0.22f));
    }

    [TestCase(0f, 1080f, 3.5f)]
    [TestCase(53f, 0f, 3.5f)]
    [TestCase(53f, 1080f, 0f)]
    public void NothingToMeasureAgainstReturnsZero(float linePx, float screenH, float ortho)
    {
        Assert.That(HandheldType.WorldLineMetres(linePx, screenH, ortho), Is.EqualTo(0f));
    }

    // Buttons on a phone: the label is the data face (17.6 UI px a line at 1x), so the plate grows to a line
    // of it plus the button's 4px padding top and bottom, on whole UI pixels.
    [Test]
    public void HandheldButtonFitsOneBodyLineWithPadding()
    {
        // 3x: a 53 px line plus 12 px each side is 77, rounded up to 78 — a whole UI pixel (26 at 1x).
        float h = HandheldType.ButtonHeight(true, 54f, 53f, 12f, 3);
        Assert.That(h, Is.EqualTo(78f));
        Assert.That(h % 3f, Is.EqualTo(0f));
    }

    [Test]
    public void DesktopButtonKeepsItsLaidOutHeight()
    {
        Assert.That(HandheldType.ButtonHeight(false, 54f, 53f, 12f, 3), Is.EqualTo(54f));
    }

    [Test]
    public void HandheldButtonNeverShrinksBelowTheDesktopHeight()
    {
        // A plate already taller than one line plus padding is left alone.
        Assert.That(HandheldType.ButtonHeight(true, 120f, 53f, 12f, 3), Is.EqualTo(120f));
    }

    // The header bar on Master Draft, in screen pixels per design pixel, whatever scale the canvas
    // under it is at: a step over the kit on a phone, the kit's own on a tablet.
    [TestCase(2400f, 1080f, 3f, 400f, 4f)]
    [TestCase(2340f, 1080f, 2f, 400f, 4f)]    // Single Race's canvas drops to 2x here; the header doesn't
    [TestCase(3200f, 1440f, 4f, 515f, 5f)]
    [TestCase(1600f, 720f, 2f, 270f, 3f)]
    [TestCase(2360f, 1640f, 2f, 264f, 3f)]    // iPad
    public void APhonesHeaderBarIsSizedOffTheScreen(float w, float h, float canvas, float dpi, float screenPxPerDesignPx)
    {
        Assert.That(HandheldType.HeaderRatio(true, w, h, canvas, dpi) * canvas, Is.EqualTo(screenPxPerDesignPx).Within(1e-4f));
    }

    // Single Race's bars: screen pixels per design pixel over the canvas's own scale.
    [TestCase(1334f, 750f, 2f, 326f, 2f)]       // iPhone 6
    [TestCase(2532f, 1170f, 3f, 326f, 3.5f)]    // iPhone 12
    [TestCase(1792f, 828f, 2f, 326f, 2.5f)]     // iPhone 11
    [TestCase(2376f, 1060f, 2.5f, 400f, 3f)]    // Josh's phone
    public void SingleRacesBarsTakeATenthOfEveryPhone(float w, float h, float canvas, float dpi, float screenPxPerDesignPx)
    {
        float px = HandheldType.BarRatio(true, w, h, canvas, dpi) * canvas;
        Assert.That(px, Is.EqualTo(screenPxPerDesignPx).Within(1e-4f));
        Assert.That(35f * px / h, Is.InRange(0.09f, 0.11f), "the header's share of the height");
    }

    [Test]
    public void SingleRacesBarsAreAsBeforeOffAPhone()
    {
        Assert.That(HandheldType.BarRatio(false, 1920f, 1080f, 3f, 0f), Is.EqualTo(1f));
        Assert.That(HandheldType.BarRatio(true, 2360f, 1640f, 2f, 264f),
                    Is.EqualTo(HandheldType.HeaderRatio(true, 2360f, 1640f, 2f, 264f)));
    }

    [Test]
    public void ADesktopsHeaderBarIsTheCanvassOwnSizeAndNoneIsEverSmaller()
    {
        Assert.That(HandheldType.HeaderRatio(false, 1920f, 1080f, 3f, 0f), Is.EqualTo(1f));
        Assert.That(HandheldType.HeaderRatio(true, 2360f, 1640f, 2360f / 640f, 264f), Is.EqualTo(1f));
    }
}
