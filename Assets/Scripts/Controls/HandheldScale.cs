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
    // Phones are left alone however their dpi reads — the cap only starts past TabletShortSideInches, which no
    // phone reaches — and so is any screen that reports no dpi, which is what desktops are judged as (a monitor
    // is read from further away, and its dpi is unreliable anyway). Callers pass a dpi of 0 off a handheld.
    //
    // The cap stays a whole number so pixel fonts and 9-slice frames still land on whole screen pixels.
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

        // The largest whole-number scale (screen pixels per kit pixel) a screen of this size and dpi may use, or
        // 0 for no cap: a phone, a desktop, or a dpi the platform didn't report.
        public static int Cap(float screenWidth, float screenHeight, float dpi)
        {
            if (dpi <= 0f) return 0;
            float shortSide = screenWidth < screenHeight ? screenWidth : screenHeight;
            if (shortSide <= 0f || shortSide / dpi < TabletShortSideInches) return 0;
            int cap = (int)System.Math.Floor(dpi * MaxKitPixelInches);
            return cap < 1 ? 1 : cap;
        }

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
