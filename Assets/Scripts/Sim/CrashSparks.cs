using UnityEngine;

namespace Draftmaster.Sim
{
    // A real crash throws far more sparks than two cars rubbing doors. These are the numbers that tell the two
    // apart, lifted out of the FX components (ImpactParticles, DamageDragSparks) so they can be pinned in EditMode:
    //
    //   * Strength - how big a crash a contact is, 0..1. Nothing at all below `minClosing`, so racing contact and
    //     a long scrape down the wall stay as they were. Speed along the wall adds to a hit that is hard enough.
    //   * Count - sparks in the burst for a crash of that strength.
    //   * StreamBoost - how much thicker the ordinary contact sparks run while the car is still "hot" from a crash.
    //   * SlideBoost - how much thicker a dented car's dragging bodywork sparks when it is going sideways or
    //     backwards: the whole flank is on the road rather than one hanging corner.
    public static class CrashSparks
    {
        public static float Strength(float closingMps, float scrapeMps, float minClosing, float fullClosing, float scrapeWeight)
        {
            if (closingMps <= minClosing) return 0f;
            if (fullClosing <= minClosing) return 1f;
            float v = closingMps + Mathf.Max(0f, scrapeMps) * Mathf.Max(0f, scrapeWeight);
            return Mathf.Clamp01((v - minClosing) / (fullClosing - minClosing));
        }

        public static int Count(float strength, int max)
        {
            if (strength <= 0f || max <= 0) return 0;
            return Mathf.Max(1, Mathf.RoundToInt(max * Mathf.Clamp01(strength)));
        }

        public static float StreamBoost(float heat, float maxBoost) =>
            Mathf.Lerp(1f, Mathf.Max(1f, maxBoost), Mathf.Clamp01(heat));

        // `slideDeg` is the angle between the way the car points and the way it is travelling. 1 running straight,
        // `maxBoost` once it is broadside or further round.
        public static float SlideBoost(float slideDeg, float maxBoost)
        {
            float t = Mathf.Clamp01(1f - Mathf.Cos(slideDeg * Mathf.Deg2Rad));
            return Mathf.Lerp(1f, Mathf.Max(1f, maxBoost), t);
        }
    }
}
