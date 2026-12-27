namespace Draftmaster.Controls
{
    // A tablet gets the phone's UI at the phone's size, not the phone's UI blown up to fill the glass.
    //
    // The kit scales off the screen's short side (short side / 360 lines), so the UI covers the same share
    // of every screen. That is right on a phone and on a monitor, but a tablet is a phone with more glass:
    // the same share of an iPad is two to three times the size in the hand — a rev counter a third of the
    // screen wide, pedals the size of a palm. So on a screen that is physically big (short side wider than
    // TabletShortSideInches) one kit pixel is held to MaxKitPixelInches, about what it is on a phone
    // (1080 lines at ~400 dpi drawn at 3x is 0.0075 in), and the rest of the screen becomes room.
    //
    // Phones are left alone however their dpi reads: the cap only starts past TabletShortSideInches, and never on a
    // screen as long and thin as PhoneAspect. The shape matters because a dpi can be wrong: the Device Simulator's
    // iPhone 12 says 326 where the phone is 460, which made it 3.6 in across, a tablet, and drew its whole HUD a
    // third smaller than every other phone's. So is any screen that reports no dpi, which is what desktops are judged as (a monitor
    // is read from further away, and its dpi is unreliable anyway). Callers pass a dpi of 0 off a handheld.
    //
    // The cap stays a whole number so pixel fonts and 9-slice frames still land on whole screen pixels. A phone's
    // own scale is PhoneHudScale, below.
    //
    // It is for what is drawn OVER the game — the HUD, gauges, touch controls and the panels that pop up on
    // them (PixelGUI.Scale, DriveOrientation.CanvasScale, TouchLayout.UnitFor). Full-screen menus (the title
    // screen, Single Race, options) are compositions laid out to fill the screen, and stay on their own
    // CanvasScaler: capping one shrank the whole title screen into its top-left corner.
    public static class HandheldScale
    {
        // Largest physical size, in inches, of one kit pixel on a tablet. 0.009 in puts an iPad (264 dpi) at
        // 2x, a rev counter about 15% of its width upright, the same size in the hand as on a phone.
        public const float MaxKitPixelInches = 0.009f;

        // A screen whose short side is narrower than this is a phone and never capped. Phones run to about
        // 3.1 in across; the smallest tablet (an iPad mini) is 4.7.
        public const float TabletShortSideInches = 3.5f;

        // Long side over short side from which a screen is a phone's whatever its dpi says. Tablets run from 1.33 to
        // about 1.78; phones since 2018 are 2 or more. Older 16:9 phones are told by their size alone.
        public const float PhoneAspect = 1.9f;

        // The largest whole-number scale (screen pixels per kit pixel) a screen of this size and dpi may use, or
        // 0 for no cap: a phone, a desktop, or a dpi the platform didn't report.
        public static int Cap(float screenWidth, float screenHeight, float dpi)
        {
            if (dpi <= 0f) return 0;
            float shortSide = screenWidth < screenHeight ? screenWidth : screenHeight;
            float longSide = screenWidth < screenHeight ? screenHeight : screenWidth;
            if (shortSide <= 0f || shortSide / dpi < TabletShortSideInches) return 0;
            if (longSide / shortSide >= PhoneAspect) return 0;
            int cap = (int)System.Math.Floor(dpi * MaxKitPixelInches);
            return cap < 1 ? 1 : cap;
        }

        // The two sizes a phone's in-race UI is drawn at, both a fixed share of the screen's short side so one phone
        // looks like the next. They are Josh's 1060-line test phone's, where the HUD was tuned: 2 for what is read
        // (gauges, labels, plates), 3 for what a thumb presses (pedals, wheel, the top row).
        //
        // To the nearest HALF step, not the nearest whole one. Phones run from 720 lines to 1440, and on the small
        // ones a whole step is half the UI: an iPhone 6 (750 lines) could only be given 1x, too small to read, or
        // 2x, half as big again as an iPhone 12's. At 1.5x a pixel face loses a little of its crispness.
        public const float PhoneHudLines = 540f;      // the short side, in kit pixels, a phone's HUD is laid out on
        public const float PhoneTouchLines = 360f;    // and its touch controls
        public const float MinPhoneHudScale = 1.5f;   // the 8 px label is unreadable below this

        // A handheld (a dpi was given) that is not a tablet.
        public static bool IsPhone(float screenWidth, float screenHeight, float dpi) =>
            dpi > 0f && Cap(screenWidth, screenHeight, dpi) == 0;

        public static float PhoneHudScale(float screenWidth, float screenHeight)
        {
            float s = HalfStep((screenWidth < screenHeight ? screenWidth : screenHeight) / PhoneHudLines);
            return s < MinPhoneHudScale ? MinPhoneHudScale : s;
        }

        public static float HalfStep(float scale) => (float)System.Math.Floor(scale * 2f + 0.5f) * 0.5f;

        // `scale` held to the cap for this screen; unchanged where there is none.
        public static int Apply(int scale, float screenWidth, float screenHeight, float dpi)
        {
            int cap = Cap(screenWidth, screenHeight, dpi);
            return cap > 0 && scale > cap ? cap : scale;
        }

        public static float Apply(float scale, float screenWidth, float screenHeight, float dpi)
        {
            int cap = Cap(screenWidth, screenHeight, dpi);
            return cap > 0 && scale > cap ? cap : scale;
        }
    }
}
