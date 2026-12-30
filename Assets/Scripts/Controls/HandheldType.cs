namespace Draftmaster.Controls
{
    // One size of type for everything a phone player reads.
    //
    // On a desktop the screen is big enough that a little drift between surfaces goes unnoticed. On a phone
    // it does not: the objective strip at the top of the screen read right, the quest tracker under it read
    // tiny and the speech bubbles read huge, because each was sized by a different rule — the IMGUI panels
    // on the kit's whole-number scale, the world-space bubble in metres (so it grew and shrank with the
    // camera's zoom), and the tracker's title in the kit's smallest label face.
    //
    // The objective strip is the reference, because it is the one that felt right in the hand: its detail
    // line is the data face at one cell (16 UI px on the 640x360 grid), its title the display face at two
    // cells. Everything else on a handheld is brought to those two sizes. The arithmetic lives here, away
    // from the engine, so the tests can pin it.
    public static class HandheldType
    {
        // The kit's authored grid height, as PixelGUI.DesignHeight.
        public const float DesignHeight = 360f;

        // How tall, in world metres, a line of world-space text has to be to come out `linePx` screen
        // pixels tall through an orthographic camera of half-height `orthoSize` on a screen `screenHeightPx`
        // high. This is what ties a speech bubble to the HUD: the bubble is sized from the camera it is seen
        // through, so zooming indoors or out on the paddock no longer changes how big the words read.
        // Returns 0 when there is nothing to measure against, so the caller can keep its own default.
        public static float WorldLineMetres(float linePx, float screenHeightPx, float orthoSize)
        {
            if (linePx <= 0f || screenHeightPx <= 0f || orthoSize <= 0f) return 0f;
            return linePx / screenHeightPx * 2f * orthoSize;
        }

        // How tall a button has to be. On a handheld a button's label is set in the same body face as the
        // dialogue and quest text, so its plate is grown to hold one line of that (`linePx`) with `padPx`
        // above and below, rounded up to a whole UI pixel of `scale` so the 9-slice frame stays on the grid.
        // Never shorter than the height the caller laid out for the desktop, and on a desktop exactly that.
        public static float ButtonHeight(bool handheld, float desktopPx, float linePx, float padPx, float scale)
        {
            if (!handheld) return desktopPx;
            if (scale < 1f) scale = 1f;
            float fit = System.MathF.Ceiling((linePx + padPx * 2f) / scale) * scale;
            return fit > desktopPx ? fit : desktopPx;
        }

        // How tall a row of a menu that is a stack of rows (the pause menu) is. A desktop's is what was laid out. On a
        // handheld each row takes its share of the screen height left over (`sparePx` between `rows`), up to `thumbPx`,
        // so rows a finger has to hit are as tall as the screen allows and the stack still fits. Never shorter than
        // laid out, and whole pixels.
        public static float RowHeight(bool handheld, float desktopPx, float thumbPx, float sparePx, int rows)
        {
            if (!handheld || sparePx <= 0f || rows <= 0 || desktopPx >= thumbPx) return desktopPx;
            float grown = desktopPx + System.MathF.Floor(sparePx / rows);
            return grown < thumbPx ? grown : thumbPx;
        }

        // The kit scale a must-read plate (the TUTORIAL race's prompts and crew chief lines) is drawn at. On a
        // desktop it is the kit's own: a monitor's plates are big enough. On a handheld the kit scale gives the
        // same pixel size as a 1080p monitor on glass a few centimetres tall, so these go up about a third - one
        // whole step at the usual phone scale of 3 (3 -> 4), more on denser screens - and stay on whole numbers so
        // the pixel faces keep their cells. A phone on a half step (HandheldScale.PhoneHudScale) goes up by half, to a
        // half step.
        public static float MustReadScale(bool handheld, float kitScale)
        {
            if (kitScale < 1f) kitScale = 1f;
            if (!handheld) return kitScale;
            int whole = (int)kitScale;
            if (kitScale != whole) return System.MathF.Floor(kitScale * 1.5f * 2f) * 0.5f;
            int step = whole / 3;
            return whole + (step < 1 ? 1 : step);
        }

        // The grid a full-screen menu is authored on, as the kit's.
        public const float DesignWidth = 640f;

        // How much bigger than the rest of its canvas a full-screen menu's header bar (Master Draft) is drawn. The bar is sized off the screen, not off the canvas under it: on a phone it
        // is the must-read size - the kit scale that fits the screen, plus a step - so it covers the same share of every
        // phone, even where the canvas had to drop to a smaller number to fit what is on it. A tablet has the glass already, so its bar is the kit scale with no step. A
        // desktop's is the canvas's own.
        // `canvasScale` = screen pixels per design pixel of that canvas; `dpi` as HandheldScale takes it. Never below 1.
        public static float HeaderRatio(bool handheld, float screenWidth, float screenHeight, float canvasScale, float dpi)
        {
            if (!handheld || canvasScale <= 0f) return 1f;
            int kit = (int)System.MathF.Min(screenWidth / DesignWidth, screenHeight / DesignHeight);
            if (kit < 1) kit = 1;
            bool tablet = HandheldScale.Cap(screenWidth, screenHeight, dpi) > 0;
            float ratio = MustReadScale(!tablet, kit) / canvasScale;
            return ratio > 1f ? ratio : 1f;
        }

        // The same for Single Race's header and footer bars, which hold what a thumb presses (Back, the filters, Next):
        // on a phone they are the size of the touch controls (HandheldScale.PhoneTouchLines), to the nearest half step,
        // so they take about a tenth of the height each on every one. HeaderRatio's extra step is a bigger share of a
        // small screen: 14% of an iPhone 6's.
        public static float BarRatio(bool handheld, float screenWidth, float screenHeight, float canvasScale, float dpi)
        {
            if (!handheld || canvasScale <= 0f || HandheldScale.Cap(screenWidth, screenHeight, dpi) > 0)
                return HeaderRatio(handheld, screenWidth, screenHeight, canvasScale, dpi);
            float fit = System.MathF.Min(screenWidth / DesignWidth, screenHeight / HandheldScale.PhoneTouchLines);
            float ratio = HandheldScale.HalfStep(fit) / canvasScale;
            return ratio > 1f ? ratio : 1f;
        }
    }
}
