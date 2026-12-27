using Draftmaster.Controls;
using NUnit.Framework;

// The tablet cap: a tablet draws the phone's UI at a phone's size in the hand, phones and desktops are untouched.
public class HandheldScaleTests
{
    // Screens as the Device Simulator / the devices report them (pixels, dpi).
    const float PhoneW = 2376f, PhoneH = 1060f, PhoneDpi = 400f;          // the Honor test phone
    const float IPhoneW = 2556f, IPhoneH = 1179f, IPhoneDpi = 460f;       // iPhone 15 Pro
    const float IPadW = 2360f, IPadH = 1640f, IPadDpi = 264f;             // iPad 10th gen
    const float IPadProW = 2732f, IPadProH = 2048f, IPadProDpi = 264f;    // iPad Pro 12.9
    const float IPadMiniW = 2266f, IPadMiniH = 1488f, IPadMiniDpi = 326f; // iPad mini

    [Test]
    public void PhonesAreNeverCapped()
    {
        Assert.AreEqual(0, HandheldScale.Cap(PhoneW, PhoneH, PhoneDpi));
        Assert.AreEqual(0, HandheldScale.Cap(IPhoneW, IPhoneH, IPhoneDpi));
        Assert.AreEqual(0, HandheldScale.Cap(1440f, 3088f, 500f), "QHD phone upright");
        Assert.AreEqual(0, HandheldScale.Cap(1600f, 720f, 270f), "cheap 720p phone");
        Assert.AreEqual(2, DriveOrientation.KitScale(PhoneW, PhoneH, 360f, PhoneDpi));
        Assert.AreEqual(2, DriveOrientation.KitScale(PhoneH, PhoneW, 360f, PhoneDpi), "upright");
    }

    [Test]
    public void NoDpiMeansNoCap()
    {
        // Desktops (and anything that doesn't report a dpi) keep the screen-share scale.
        Assert.AreEqual(0, HandheldScale.Cap(3840f, 2160f, 0f));
        Assert.AreEqual(6, DriveOrientation.KitScale(3840f, 2160f, 360f, 0f));
        Assert.AreEqual(4, DriveOrientation.KitScale(IPadW, IPadH, 360f, 0f));
    }

    [Test]
    public void TabletsDropToAPhonesSizeInTheHand()
    {
        Assert.AreEqual(2, DriveOrientation.KitScale(IPadW, IPadH, 360f, IPadDpi));
        Assert.AreEqual(2, DriveOrientation.KitScale(IPadH, IPadW, 360f, IPadDpi), "upright");
        Assert.AreEqual(2, DriveOrientation.KitScale(IPadProW, IPadProH, 360f, IPadProDpi));
        Assert.AreEqual(2, DriveOrientation.KitScale(IPadMiniW, IPadMiniH, 360f, IPadMiniDpi));

        // One kit pixel on the iPad is now within a hair of the phone's touch controls'.
        float phoneInches = 3f / PhoneDpi;
        float ipadInches = DriveOrientation.KitScale(IPadW, IPadH, 360f, IPadDpi) / IPadDpi;
        Assert.AreEqual(phoneInches, ipadInches, phoneInches * 0.05f);
    }

    [Test]
    public void UprightIPadRevCounterIsAboutASixthOfTheWidth()
    {
        // The upright rev counter is 128 kit px: a third of the iPad's width uncapped, about 15% capped.
        float dial = 128f * DriveOrientation.KitScale(IPadH, IPadW, 360f, IPadDpi);
        Assert.That(dial / IPadH, Is.InRange(0.14f, 0.17f));
    }

    [Test]
    public void TheCapStillLeavesTheWholeDesignGrid()
    {
        // Capped, a tablet is never narrower than the 640x360 grid either way up.
        foreach (var (w, h, dpi) in new[] { (IPadW, IPadH, IPadDpi), (IPadProW, IPadProH, IPadProDpi),
                                            (IPadMiniW, IPadMiniH, IPadMiniDpi) })
        {
            float s = DriveOrientation.KitScale(w, h, 360f, dpi);
            Assert.GreaterOrEqual(h / s, 360f);
            Assert.GreaterOrEqual(h / s, 640f, "upright width");
        }
    }

    [Test]
    public void CanvasAndTouchFollowTheSameCap()
    {
        Assert.AreEqual(2f, DriveOrientation.CanvasScale(IPadW, IPadH, 360f, IPadDpi), 1e-4f);
        Assert.AreEqual(2f, TouchLayout.UnitFor(IPadW, IPadH, IPadDpi));
        Assert.AreEqual(2f, TouchLayout.UnitFor(IPadH, IPadW, IPadDpi), "upright");
        // Phones: canvas unrounded, pedals to the nearest half.
        Assert.AreEqual(1060f / 360f, DriveOrientation.CanvasScale(PhoneW, PhoneH, 360f, PhoneDpi), 1e-4f);
        Assert.AreEqual(3f, TouchLayout.UnitFor(PhoneW, PhoneH, PhoneDpi));
    }

    [Test]
    public void ALongThinScreenIsAPhoneWhateverItsDpiSays()
    {
        // The Device Simulator's iPhone 12, 12 Pro and 12 Pro Max report 326 dpi (really 460 / 458).
        Assert.AreEqual(0, HandheldScale.Cap(2532f, 1170f, 326f));
        Assert.AreEqual(0, HandheldScale.Cap(1170f, 2532f, 326f), "upright");
        Assert.AreEqual(0, HandheldScale.Cap(2778f, 1284f, 326f));
        // 16:10 tablets are still tablets.
        Assert.AreEqual(2, HandheldScale.Cap(1920f, 1200f, 240f));
    }

    [Test]
    public void EveryPhoneDrawsTheHudAtTheSameShareOfItsScreen()
    {
        // Short side, long side, dpi, as the Device Simulator reports them: iPhone 6, 11, X, 12, 12 (true dpi),
        // 12 Pro Max, XS Max, Pixel 5, a 720p phone, a QHD phone, Huawei P40 Pro.
        var phones = new[]
        {
            (750f, 1334f, 326f), (828f, 1792f, 326f), (1125f, 2436f, 458f), (1170f, 2532f, 326f), (1170f, 2532f, 460f),
            (1284f, 2778f, 326f), (1242f, 2688f, 458f), (1080f, 2340f, 440f), (720f, 1560f, 320f), (1440f, 3120f, 560f),
            (1200f, 2640f, 530f),
        };
        foreach (var (s, l, dpi) in phones)
        {
            string at = $"{l}x{s} at {dpi} dpi";
            float hud = DriveOrientation.KitScale(l, s, 360f, dpi), touch = TouchLayout.UnitFor(l, s, dpi);
            // Within an eighth of the phone the HUD was tuned on: 2x and 3x on 1060 lines.
            Assert.That(hud / s / (2f / 1060f), Is.InRange(0.875f, 1.125f), $"{at}: gauges and labels");
            Assert.That(touch / s / (3f / 1060f), Is.InRange(0.875f, 1.125f), $"{at}: pedals");
            Assert.AreEqual(1f, DriveOrientation.CanvasScale(l, s, 360f, dpi) * 360f / s, 1e-3f, $"{at}: canvas buttons");
            Assert.AreEqual(hud, DriveOrientation.KitScale(s, l, 360f, dpi), $"{at}: upright");
            // Even the enlarged prompts leave about the 360 design pixels a panel is laid out on (355 on an XS Max;
            // a prompt wider than the screen wraps).
            Assert.GreaterOrEqual(s / HandheldType.MustReadScale(true, hud), 348f, $"{at}: prompts");
        }
    }

    [Test]
    public void ADesktopKeepsWholeSteps()
    {
        foreach (var (w, h, scale) in new[] { (1280f, 720f, 2f), (1920f, 1080f, 3f), (2560f, 1440f, 4f), (1366f, 768f, 2f) })
            Assert.AreEqual(scale, DriveOrientation.KitScale(w, h));
    }
}
