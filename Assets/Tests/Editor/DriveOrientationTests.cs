using Draftmaster.Controls;
using NUnit.Framework;

// Portrait driving on a phone: the swing camera turns the screen upright while the player is in the car, the
// kit's UI scale follows the short side so panels stay the same size in the hand, and the race camera is
// opened out so the car keeps its size. DriveOrientation holds those rules; these pin them.
public class DriveOrientationTests
{
    // --- when the screen turns ---------------------------------------------------------------------------

    [Test]
    public void PortraitOnlyForAHandheldInTheCarWithTheSwingCamera()
    {
        Assert.IsTrue(DriveOrientation.WantsPortrait(handheld: true, swingCamera: true, inCar: true, resultsUp: false));

        Assert.IsFalse(DriveOrientation.WantsPortrait(false, true, true, false), "a desktop is never turned");
        Assert.IsFalse(DriveOrientation.WantsPortrait(true, false, true, false), "the fixed camera stays landscape");
        Assert.IsFalse(DriveOrientation.WantsPortrait(true, true, false, false), "on foot stays landscape");
        Assert.IsTrue(DriveOrientation.WantsPortrait(true, true, true, true), "the results table stays upright");
        Assert.IsTrue(DriveOrientation.WantsPortrait(true, true, false, true), "...with the AI bringing the car in");
        Assert.IsTrue(DriveOrientation.WantsPortrait(true, true, false, false, setupUp: true), "the setup sheet from the seat");
        Assert.IsFalse(DriveOrientation.WantsPortrait(true, false, false, true, true), "the fixed camera: all landscape");
        Assert.IsFalse(DriveOrientation.WantsPortrait(false, true, false, true, true), "a desktop: all landscape");
    }

    // --- the latch -----------------------------------------------------------------------------------------

    [Test]
    public void TurnsUprightAtOnce()
    {
        var latch = new PortraitLatch();
        Assert.IsTrue(latch.Update(true, 0.016f));
    }

    [Test]
    public void AOneFrameBlinkDoesNotSpinTheScreen()
    {
        // The player's car is swapped (reload, team switch, broadcast hand-over): the in-car test drops out
        // for a frame or two and comes straight back.
        var latch = new PortraitLatch();
        latch.Update(true, 0.016f);
        Assert.IsTrue(latch.Update(false, 0.016f));
        Assert.IsTrue(latch.Update(false, 0.016f));
        Assert.IsTrue(latch.Update(true, 0.016f));

        // And the blink before does not count towards the next one.
        for (int i = 0; i < 40; i++) Assert.IsTrue(latch.Update(false, 0.016f), $"frame {i}");
    }

    [Test]
    public void TurnsBackOnceTheReasonHasStayedGone()
    {
        var latch = new PortraitLatch(0.5f);
        latch.Update(true, 0.016f);
        Assert.IsTrue(latch.Update(false, 0.3f));
        Assert.IsFalse(latch.Update(false, 0.3f));
        Assert.IsFalse(latch.Portrait);
    }

    [Test]
    public void APausedFrameStillCountsTowardsLettingGo()
    {
        // Real time is passed in, so this is only about a zero or junk dt not wedging the latch upright.
        var latch = new PortraitLatch(0.5f);
        latch.Update(true, 0.016f);
        latch.Update(false, 0f);
        latch.Update(false, -1f);
        Assert.IsTrue(latch.Portrait);
        Assert.IsFalse(latch.Update(false, 0.6f));
    }

    [Test]
    public void ResetLetsGoAtOnce()
    {
        var latch = new PortraitLatch();
        latch.Update(true, 0.016f);
        latch.Reset();
        Assert.IsFalse(latch.Portrait);
    }

    // --- upright without being asked -------------------------------------------------------------------------

    [Test]
    public void AScreenLeftUprightIsSentBackToLandscape()
    {
        // Killed in the background mid-drive: the next launch opens the title screen in portrait.
        var guard = new LandscapeGuard();
        Assert.IsFalse(guard.Update(true, false, 1060f, 2376f, 0.5f), "could still be turning");
        Assert.IsTrue(guard.Update(true, false, 1060f, 2376f, 0.6f));
        Assert.IsFalse(guard.Update(true, false, 2376f, 1060f, 5f), "landscape: done");
    }

    [Test]
    public void TheDriveAndTheDesktopAreLeftAlone()
    {
        var guard = new LandscapeGuard();
        Assert.IsFalse(guard.Update(true, true, 1060f, 2376f, 5f), "upright on purpose");
        Assert.IsFalse(guard.Update(false, false, 1060f, 2376f, 5f), "a tall desktop window");
        // Time spent driving upright does not count once the drive is over.
        Assert.IsFalse(guard.Update(true, false, 1060f, 2376f, 0.5f));
    }

    [Test]
    public void AScreenThatWillNotTurnIsNotAskedForEver()
    {
        var guard = new LandscapeGuard();
        int asked = 0;
        for (int i = 0; i < 100; i++) if (guard.Update(true, false, 2156f, 2344f, 0.5f)) asked++;
        Assert.AreEqual(LandscapeGuard.MaxTries, asked);
        // Folded and turned, then left upright again: a fresh start.
        guard.Update(true, false, 2376f, 1060f, 0.5f);
        Assert.IsTrue(guard.Update(true, false, 1060f, 2376f, 1.5f));
    }

    // --- UI scale -----------------------------------------------------------------------------------------

    [Test]
    public void LandscapeScaleIsUnchanged()
    {
        // What PixelGUI always did: height over the 360-line design grid, rounded down.
        Assert.AreEqual(3, DriveOrientation.KitScale(1920f, 1080f));
        Assert.AreEqual(2, DriveOrientation.KitScale(1280f, 720f));
        Assert.AreEqual(6, DriveOrientation.KitScale(3840f, 2160f));
        Assert.AreEqual(1, DriveOrientation.KitScale(640f, 300f));
    }

    [Test]
    public void TheSamePhoneUprightKeepsTheSameScale()
    {
        // A 2400x1080 phone turned upright: the height would have made it 6x, twice the panels, on a screen
        // only 180 design pixels wide.
        Assert.AreEqual(DriveOrientation.KitScale(2400f, 1080f), DriveOrientation.KitScale(1080f, 2400f));
        Assert.AreEqual(3, DriveOrientation.KitScale(1080f, 2400f));
    }

    [Test]
    public void UprightPhoneStillHasTheWholeDesignWidth()
    {
        // Short side over scale is at least the 360-pixel design height, so a panel authored to fit the
        // landscape grid's height (the pause menu, the running order) fits across an upright phone.
        foreach (var w in new[] { 720f, 1080f, 1170f, 1440f })
        {
            float s = DriveOrientation.KitScale(w, w * 2.2f);
            Assert.GreaterOrEqual(w / s, 360f, $"{w} wide");
        }
    }

    [Test]
    public void CanvasScaleMatchesTheLandscapeHeightAndHoldsUpright()
    {
        // Landscape: what the height-matched CanvasScaler always gave (height over 360, unrounded).
        Assert.AreEqual(3f, DriveOrientation.CanvasScale(1920f, 1080f), 1e-4f);
        Assert.AreEqual(1000f / 360f, DriveOrientation.CanvasScale(2000f, 1000f), 1e-4f);
        // Upright, the same phone keeps the same scale instead of growing by its aspect (2400/360 = 6.67x).
        Assert.AreEqual(DriveOrientation.CanvasScale(2400f, 1080f), DriveOrientation.CanvasScale(1080f, 2400f), 1e-4f);
        Assert.AreEqual(3f, DriveOrientation.CanvasScale(1080f, 2400f), 1e-4f);
        // No screen yet: a usable 1, not zero or infinity.
        Assert.AreEqual(1f, DriveOrientation.CanvasScale(0f, 0f));
    }

    // --- the swing camera's turn -------------------------------------------------------------------------

    [Test]
    public void SidewaysPhonePutsTheNoseAtTheTopOfThePhone()
    {
        // LandscapeLeft has the top of the phone on the left of the picture; LandscapeRight on the right.
        Assert.AreEqual(-90f, DriveOrientation.ViewTurnDegrees(true, 2400f, 1080f, landscapeRight: false));
        Assert.AreEqual(90f, DriveOrientation.ViewTurnDegrees(true, 2400f, 1080f, landscapeRight: true));
    }

    [Test]
    public void UprightPhoneAndDesktopAreNoseUp()
    {
        Assert.AreEqual(0f, DriveOrientation.ViewTurnDegrees(true, 1080f, 2400f, false), "upright phone");
        Assert.AreEqual(0f, DriveOrientation.ViewTurnDegrees(false, 1920f, 1080f, false), "desktop never turns");
    }

    [Test]
    public void TurningUprightCancelsTheScreensTurn()
    {
        // The nose sits at the top of the phone before the turn and after it: the view's roll changes by
        // exactly the quarter turn the screen makes, in the opposite sense, so nothing moves in the hand.
        float before = DriveOrientation.ViewTurnDegrees(true, 2400f, 1080f, false);
        float after = DriveOrientation.ViewTurnDegrees(true, 1080f, 2400f, false);
        Assert.AreEqual(90f, after - before);
    }

    // --- camera zoom ----------------------------------------------------------------------------------------

    [Test]
    public void LandscapeCameraIsLeftAlone()
    {
        Assert.AreEqual(1f, DriveOrientation.PortraitZoom(2400f, 1080f));
        Assert.AreEqual(1f, DriveOrientation.PortraitZoom(1000f, 1000f));
        Assert.AreEqual(1f, DriveOrientation.PortraitZoom(0f, 1000f));
    }

    [Test]
    public void UprightCameraKeepsPixelsPerMetre()
    {
        const float ortho = 12f;
        // Landscape: the short side (1080) spans 2 x ortho metres.
        float landscapePxPerM = 1080f / (2f * ortho);

        float upright = ortho * DriveOrientation.PortraitZoom(1080f, 2400f);
        float uprightPxPerM = 2400f / (2f * upright);

        Assert.That(uprightPxPerM, Is.EqualTo(landscapePxPerM).Within(0.0001f));
    }

    // --- leaving the scene ---------------------------------------------------------------------------------

    [Test]
    public void ASceneChangeWaitsWhileTheScreenIsStillUpright()
    {
        Assert.IsFalse(DriveOrientation.ReadyToLeave(1080f, 2400f, 0f));
        Assert.IsFalse(DriveOrientation.ReadyToLeave(1080f, 2400f, DriveOrientation.TurnBackTimeout * 0.5f));
    }

    [Test]
    public void ASceneChangeGoesOnceTheScreenIsBackToLandscape()
    {
        Assert.IsTrue(DriveOrientation.ReadyToLeave(2400f, 1080f, 0f));
        Assert.IsTrue(DriveOrientation.ReadyToLeave(1000f, 1000f, 0f), "square is not upright");
    }

    [Test]
    public void ASceneChangeIsNeverHeldForever()
    {
        Assert.IsTrue(DriveOrientation.ReadyToLeave(1080f, 2400f, DriveOrientation.TurnBackTimeout),
            "a phone with rotation locked must still let the player out");
    }

    // --- the meter plate under the top row -----------------------------------------------------------------

    [Test]
    public void UprightTheMeterPlateDropsBelowItsLandscapeSpot()
    {
        // 1060 px wide phone: kit scale 2, landscape top Px(96) = 192; the top row ends well above it.
        float top = DriveOrientation.UprightMetersTop(192f, 90f, 2f);
        Assert.That(top, Is.EqualTo(192f + DriveOrientation.UprightMetersDrop * 2f));
    }

    [Test]
    public void UprightTheMeterPlateKeepsItsGapUnderADeepTopRow()
    {
        // A notch pushes the top row (pause, Auto, TV) down to 200 px: the plate stays a full gap under it.
        float top = DriveOrientation.UprightMetersTop(192f, 200f, 2f);
        Assert.That(top, Is.EqualTo(200f + DriveOrientation.UprightMetersGap * 2f));
    }

    [Test]
    public void UprightWithTheControlsAwayTheMeterPlateStillDrops()
    {
        Assert.That(DriveOrientation.UprightMetersTop(192f, 0f, 2f),
                    Is.EqualTo(192f + DriveOrientation.UprightMetersDrop * 2f));
    }

    // --- the meter plate in the top-right corner -------------------------------------------------------------

    [Test]
    public void UprightTheMeterPlateGoesUpBesideTheTopRowWhenItClearsAuto()
    {
        // Josh's 1060 px phone: kit 2, touch unit 3. Plate 236 px wide at x 808; the TV slot (a gap past Auto) starts
        // at 758, so the plate stands level with the row's top at 18 px.
        float top = DriveOrientation.UprightCornerMetersTop(16f, 808f, true, 18f, 758f, 224f, out bool corner);
        Assert.IsTrue(corner);
        Assert.That(top, Is.EqualTo(18f));
    }

    [Test]
    public void UprightTheMeterPlateStaysUnderTheRowWhereItWouldRunUnderAuto()
    {
        // 1080 px phone, kit and touch unit both 3: plate at x 702 against a TV slot at 768 - it would cover Auto.
        float top = DriveOrientation.UprightCornerMetersTop(24f, 702f, true, 18f, 768f, 336f, out bool corner);
        Assert.IsFalse(corner);
        Assert.That(top, Is.EqualTo(336f));
    }

    [Test]
    public void UprightWithTheControlsAwayTheMeterPlateTakesTheCorner()
    {
        float top = DriveOrientation.UprightCornerMetersTop(24f, 702f, false, 0f, 0f, 336f, out bool corner);
        Assert.IsTrue(corner);
        Assert.That(top, Is.EqualTo(24f));
    }
}
