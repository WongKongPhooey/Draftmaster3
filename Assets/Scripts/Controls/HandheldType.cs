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
        public static float ButtonHeight(bool handheld, float desktopPx, float linePx, float padPx, int scale)
        {
            if (!handheld) return desktopPx;
            if (scale < 1) scale = 1;
            float fit = System.MathF.Ceiling((linePx + padPx * 2f) / scale) * scale;
            return fit > desktopPx ? fit : desktopPx;
        }

        // The kit scale a must-read plate (the TUTORIAL race's prompts and crew chief lines) is drawn at. On a
        // desktop it is the kit's own: a monitor's plates are big enough. On a handheld the kit scale gives the
        // same pixel size as a 1080p monitor on glass a few centimetres tall, so these go up about a third - one
        // whole step at the usual phone scale of 3 (3 -> 4), more on denser screens - and stay on whole numbers so
        // the pixel faces keep their cells.
        public static int MustReadScale(bool handheld, int kitScale)
        {
            if (kitScale < 1) kitScale = 1;
            if (!handheld) return kitScale;
            int step = kitScale / 3;
            return kitScale + (step < 1 ? 1 : step);
        }
    }
}
