using Draftmaster.Controls;
using NUnit.Framework;

// The tablet cap: a tablet draws the phone's UI at a phone's size in the hand, phones and desktops are untouched.
public class HandheldScaleTests
{
    // Screens as the Device Simulator / the devices report them (pixels, dpi).
    const float PhoneW = 2400f, PhoneH = 1080f, PhoneDpi = 400f;          // the Honor test phone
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
        Assert.AreEqual(3, DriveOrientation.KitScale(PhoneW, PhoneH, 360f, PhoneDpi));
        Assert.AreEqual(3, DriveOrientation.KitScale(PhoneH, PhoneW, 360f, PhoneDpi), "upright");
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

        // One kit pixel on the iPad is now within a hair of the phone's.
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
            int s = DriveOrientation.KitScale(w, h, 360f, dpi);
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
        // Phones as before: canvas unrounded, pedals rounded up.
        Assert.AreEqual(3f, DriveOrientation.CanvasScale(PhoneW, PhoneH, 360f, PhoneDpi), 1e-4f);
        Assert.AreEqual(4f, TouchLayout.UnitFor(IPhoneW, IPhoneH, IPhoneDpi));
    }
}
