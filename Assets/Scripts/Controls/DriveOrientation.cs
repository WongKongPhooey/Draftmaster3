namespace Draftmaster.Controls
{
    // Portrait driving on a phone.
    //
    // The swing camera turns the world until the car's nose points up the screen, so the road runs top to
    // bottom — and a landscape phone then shows a short strip of road ahead and a lot of grass either side.
    // Held upright instead, the same camera shows the road coming, so on a handheld with the swing camera
    // chosen the screen turns to portrait while the player is in the car, and back to the game's landscape
    // the moment they are not (on foot, the fixed camera picked). The car's setup sheet opened from the seat
    // and the race results table stay upright with it (Josh, 2026-12-05: portrait is the chosen view, so the
    // screens that come up in the car follow it rather than spinning the phone round for one panel).
    //
    // Everything drawn over the race lays itself out from the screen's size, so it follows the turn on its
    // own: the kit's scale is taken from the short side (KitScale), which keeps a panel the same size in the
    // hand whichever way up the phone is, and the touch controls were already sized that way.
    //
    // The rules live here, away from the engine, so the tests can pin them; DriveOrientationController reads
    // the game and turns the screen.
    public static class DriveOrientation
    {
        // Whether the screen should be upright right now. `resultsUp` / `setupUp`: the race results table, or the
        // car's setup sheet with the driver sat in the car - both drawn upright too when portrait is the view.
        public static bool WantsPortrait(bool handheld, bool swingCamera, bool inCar, bool resultsUp, bool setupUp = false)
            => handheld && swingCamera && (inCar || resultsUp || setupUp);

        // The kit's whole-number UI scale for a screen this size: design pixels (the 640x360 grid) per screen
        // pixel, taken from the short side so a portrait phone is not handed a scale meant for a screen twice
        // its width. On a landscape screen the short side is the height, which is what it always was.
        // `dpi` is the screen's on a handheld (0 elsewhere): a tablet is held to a phone's size in the hand
        // (HandheldScale) instead of filling its bigger glass with bigger UI, and a phone takes the same share of
        // every phone's screen, in half steps (HandheldScale.PhoneHudScale). Whole numbers everywhere else.
        public static float KitScale(float screenWidth, float screenHeight, float designHeight = 360f, float dpi = 0f)
        {
            float shortSide = screenWidth < screenHeight ? screenWidth : screenHeight;
            if (designHeight <= 0f) return 1f;
            if (HandheldScale.IsPhone(screenWidth, screenHeight, dpi)) return HandheldScale.PhoneHudScale(screenWidth, screenHeight);
            int s = (int)System.Math.Floor(shortSide / designHeight);
            s = HandheldScale.Apply(s, screenWidth, screenHeight, dpi);
            return s < 1 ? 1f : s;
        }

        // The rule for a uGUI canvas on the 640x360 grid: screen pixels per design pixel, off the short
        // side and unrounded, which is exactly what PixelUI's height-matched CanvasScaler gives a landscape
        // screen. Upright, a height match would scale off the long side and blow everything up by the
        // screen's aspect; this keeps a canvas control the same size in the hand either way up.
        // On a tablet (`dpi` given) it is held to the same whole-number cap as KitScale.
        public static float CanvasScale(float screenWidth, float screenHeight, float designHeight = 360f, float dpi = 0f)
        {
            float shortSide = screenWidth < screenHeight ? screenWidth : screenHeight;
            if (designHeight <= 0f || shortSide <= 0f) return 1f;
            return HandheldScale.Apply(shortSide / designHeight, screenWidth, screenHeight, dpi);
        }

        // What to multiply an orthographic camera's size by on a screen this shape, so a metre of track covers
        // as many pixels upright as it did on the same phone held sideways. The size is half the screen's
        // height, so upright it grows by the height over the width; a landscape or square screen is left alone.
        public static float PortraitZoom(float screenWidth, float screenHeight)
            => screenWidth > 0f && screenHeight > screenWidth ? screenHeight / screenWidth : 1f;

        // How far, in degrees, the swing camera's roll is turned away from "nose up the screen" so the car's
        // nose points at the top of the phone itself rather than the top of the picture.
        //
        // Upright the two are the same: 0. On a handheld held sideways the top of the phone is to one side of
        // the picture — the left for LandscapeLeft (turned counter-clockwise from portrait), the right for
        // LandscapeRight — so the nose is put there: -90 or +90. That is what the setup panel shows, and what
        // makes the turn to portrait invisible: the screen turns a quarter one way, this offset drops to 0 the
        // same frame and turns the view a quarter back, and the car and the road stay where they were in the
        // hand. A desktop never turns, so it is always 0 there.
        public static float ViewTurnDegrees(bool handheld, float screenWidth, float screenHeight, bool landscapeRight)
        {
            if (!handheld || screenHeight > screenWidth) return 0f;
            return landscapeRight ? 90f : -90f;
        }

        // How long a scene change waits for the screen to come back round before going anyway. The OS animates
        // the turn over about half a second; a phone with rotation locked, or one that never reports the new
        // size, must not strand the player on the old scene.
        public const float TurnBackTimeout = 2f;

        // Whether a scene change held for the screen to turn back to landscape may now go: the screen is the
        // right way round again (not taller than it is wide), or it has been waited on long enough.
        public static bool ReadyToLeave(float screenWidth, float screenHeight, float waited)
            => screenHeight <= screenWidth || waited >= TurnBackTimeout;

        // Where the race HUD's Tire/Draft/Fuel/Temp plate starts on a screen held upright, in screen pixels.
        // In landscape it hangs `landscapeTop` down the right edge; upright the touch controls' top row
        // (pause, Auto, the headset and the TV, ending at `topRowBottom`; 0 when the controls are away) runs
        // out over that corner and the plate sat hard under the headset and TV. Upright it drops a further
        // UprightMetersDrop kit px, and never comes nearer the row than UprightMetersGap, however deep the
        // screen's notch pushes the row down.
        public const float UprightMetersDrop = 16f;
        public const float UprightMetersGap = 16f;

        public static float UprightMetersTop(float landscapeTop, float topRowBottom, float kitScale)
        {
            float dropped = landscapeTop + UprightMetersDrop * kitScale;
            float clear = topRowBottom > 0f ? topRowBottom + UprightMetersGap * kitScale : 0f;
            return dropped > clear ? dropped : clear;
        }

        // Where the plate starts on a phone held upright, in screen pixels (Josh, 2026-12-15: the caution flag moved
        // off the top-right corner onto the lap counter, which freed the corner for the plate). `controls`: the touch
        // controls are up, so their top row (PIT / LIMIT, pause, Auto) is centred across the top, from `rowTop`.
        // `rowClearX` is where the row stops needing room - the TV slot's left edge, a gap past Auto. A plate whose left
        // edge `plateLeft` is at or right of that stands level with the row's top; one that would run under Auto (a
        // narrow phone, or one whose controls are a size up on the HUD) keeps `fallbackTop`, its spot under the row
        // (UprightMetersTop). With no controls up (a pad) it takes the corner at `cornerTop`. `inCorner` says
        // whether it went up there.
        public static float UprightCornerMetersTop(float cornerTop, float plateLeft, bool controls, float rowTop,
                                                   float rowClearX, float fallbackTop, out bool inCorner)
        {
            if (!controls) { inCorner = true; return cornerTop; }
            inCorner = plateLeft >= rowClearX;
            return inCorner ? rowTop : fallbackTop;
        }
    }

    // Catches a screen left upright that nobody asked to be: every scene outside the car is landscape.
    //
    // Android keeps an app's last requested orientation with its task. Leave the game in the background while
    // driving upright and let the OS reclaim it, and the next launch opens in portrait, title screen and all,
    // with nothing in the new session having turned it - so nothing would ever turn it back.
    //
    // It waits out a turn the OS is still animating, and gives up after a few goes: an unfolded foldable or a
    // tablet is free to ignore the request, and must not be asked for ever.
    public sealed class LandscapeGuard
    {
        public const float Wait = 1f;
        public const int MaxTries = 3;

        float _uprightFor;
        int _tries;

        // True on the frames the screen should be sent back to landscape. `wantPortrait`: the drive has turned
        // the screen upright on purpose.
        public bool Update(bool handheld, bool wantPortrait, float screenWidth, float screenHeight, float dt)
        {
            if (!handheld || wantPortrait || screenHeight <= screenWidth)
            {
                _uprightFor = 0f;
                _tries = 0;
                return false;
            }
            if (_tries >= MaxTries) return false;
            _uprightFor += dt > 0f ? dt : 0f;
            if (_uprightFor < Wait) return false;
            _uprightFor = 0f;
            _tries++;
            return true;
        }
    }

    // Turns to portrait at once and back only after the reason has been gone for a moment. The in-car test
    // blinks false for a frame or two whenever the player's car is swapped (a scene reload, a team switch, the
    // broadcast view handing the car over), and a phone that spins its screen round for each of those — a
    // turn the OS animates over a good half second — would be far worse than one that waits.
    public sealed class PortraitLatch
    {
        public const float DefaultReleaseDelay = 0.75f;

        readonly float _releaseDelay;
        float _unwantedFor;

        public bool Portrait { get; private set; }

        public PortraitLatch(float releaseDelay = DefaultReleaseDelay)
        {
            _releaseDelay = releaseDelay < 0f ? 0f : releaseDelay;
        }

        // `dt` is real time: a paused race (timeScale 0) must still let go if the swing camera is switched off
        // from the pause menu.
        public bool Update(bool wantPortrait, float dt)
        {
            if (wantPortrait)
            {
                Portrait = true;
                _unwantedFor = 0f;
            }
            else if (Portrait)
            {
                _unwantedFor += dt > 0f ? dt : 0f;
                if (_unwantedFor >= _releaseDelay)
                {
                    Portrait = false;
                    _unwantedFor = 0f;
                }
            }
            return Portrait;
        }

        public void Reset()
        {
            Portrait = false;
            _unwantedFor = 0f;
        }
    }
}
