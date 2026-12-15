using System.Collections.Generic;

namespace Draftmaster.Controls
{
    // Where a prompt plate centred along the foot of a phone's screen goes while the on-screen driving controls are up
    // (FormationSkip's "Skip the caution"). The bottom of a phone is the controls': the steering in one corner, the
    // pedals in the other, and - held upright - the lane pick and the headset / TV / teammates row stacked over the
    // steering. A plate drawn at the usual prompt strip sat across them, the faded wheel and pedals on Auto included.
    //
    // Held landscape there is a gap between the steering and the pedals wide enough for the plate: it keeps inside it
    // (LandscapeMaxWidth) and steps up over whatever else stands in it (the rev counter, the meter plate, the lap
    // timing strip). Held upright the gap is a thumb's width, so the plate is squeezed onto two lines (TwoLineWidth) and
    // stands over every control its span crosses (Bottom).
    //
    // Screen pixels, top-left origin and y down, like TouchLayout.
    public static class TouchPromptPlace
    {
        // The narrowest a line can be drawn in and still break `text` over two lines: the wider half, at whichever
        // space splits it most evenly. A text with no space can't break, so its own width. `measure` is the width of
        // a string in the face the prompt draws in.
        public static float TwoLineWidth(string text, System.Func<string, float> measure)
        {
            if (string.IsNullOrEmpty(text)) return 0f;
            float best = measure(text);
            for (int i = text.IndexOf(' '); i >= 0; i = text.IndexOf(' ', i + 1))
            {
                string left = text.Substring(0, i).TrimEnd();
                string right = text.Substring(i + 1).TrimStart();
                if (left.Length == 0 || right.Length == 0) continue;
                float wider = System.Math.Max(measure(left), measure(right));
                if (wider < best) best = wider;
            }
            return best;
        }

        // The widest plate centred on the screen that stays `gap` clear of the steering (its right edge) and the
        // pedals (the brake's left edge). Zero when they leave no room.
        public static float LandscapeMaxWidth(float screenWidth, float steerRight, float brakeLeft, float gap)
        {
            float centre = screenWidth * 0.5f;
            float half = System.Math.Min(centre - steerRight, brakeLeft - centre) - gap;
            return half > 0f ? half * 2f : 0f;
        }

        // The foot of a plate spanning xMin..xMax: `bottom`, where it stands with nothing in the way, raised to `gap`
        // above the top of every obstacle the span (widened by `gap` each side) crosses. Every obstacle stands at the
        // foot of the screen, so clearing its top clears it.
        public static float Bottom(float xMin, float xMax, float bottom, float gap, IReadOnlyList<TouchRect> obstacles)
        {
            if (obstacles == null) return bottom;
            float left = xMin - gap, right = xMax + gap;
            for (int i = 0; i < obstacles.Count; i++)
            {
                var o = obstacles[i];
                if (o.width <= 0f || o.height <= 0f) continue;
                if (o.xMax <= left || o.x >= right) continue;
                float clear = o.y - gap;
                if (clear < bottom) bottom = clear;
            }
            return bottom;
        }
    }
}
