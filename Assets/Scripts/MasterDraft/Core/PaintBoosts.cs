using System;

namespace Draftmaster.MasterDraft
{
    // What a shiny car does for its driver: an alt paint (PaintDef.boostTrack / boost) adds to the driver card's
    // aptitude for one kind of track while the two are used together, in a build or in the team. The #21's alt is
    // worth +2 at Superspeedways. Any driver gets it, and it goes on top of the 0-20 scale, so the full boost
    // counts even for a driver already at 20.
    //
    // The numbers live in Paints.json. A card carries a copy so the card face can print it, refreshed from the
    // catalogue when a profile loads (Refresh), so retuning a paint reaches the cards already pulled.
    public static class PaintBoosts
    {
        // The boost this car card gives at this kind of track; 0 for no card, a plain card or another track.
        public static int For(CardDefinition car, TrackKind kind) =>
            HasBoost(car) && car.boostTrack == kind ? car.boost : 0;

        public static bool HasBoost(CardDefinition car) => car != null && car.Shiny && car.boost > 0;

        // The driver's aptitude for this kind of track in this car.
        public static int Aptitude(CardDefinition driver, CardDefinition car, TrackKind kind) =>
            driver == null ? 0 : driver.Aptitude(kind) + For(car, kind);

        // "SSW +2" for a card face, "Superspeedway +2" where there's room; "" with no boost.
        public static string Short(CardDefinition car) =>
            HasBoost(car) ? $"{CardText.TrackKindShort(car.boostTrack)} +{car.boost}" : "";
        public static string Long(CardDefinition car) =>
            HasBoost(car) ? $"{CardText.TrackKindName(car.boostTrack)} +{car.boost}" : "";
        public static string Short(PaintDef paint) =>
            paint != null && paint.TryGetBoost(out var kind, out int by) ? $"{CardText.TrackKindShort(kind)} +{by}" : "";

        // Puts a paint on a car card: its livery, name and boost.
        public static void Wear(CardDefinition car, PaintDef paint)
        {
            car.paint = paint.id;
            car.paintLivery = paint.livery;
            car.paintName = paint.DisplayName;
            SetBoost(car, paint);
        }

        // Every shiny card's boost, back in line with the catalogue. Cards pulled before paints had boosts get theirs.
        // A paint the catalogue no longer has keeps what its card says.
        public static void Refresh(MasterDraftProfile profile, PaintCatalog paints)
        {
            if (profile?.cards == null || paints == null) return;
            foreach (var c in profile.cards)
            {
                if (c?.def == null || !c.def.Shiny) continue;
                var paint = paints.Get(c.def.paint);
                if (paint != null) SetBoost(c.def, paint);
            }
        }

        static void SetBoost(CardDefinition car, PaintDef paint)
        {
            bool any = paint.TryGetBoost(out var kind, out int by);
            car.boostTrack = any ? kind : default;
            car.boost = any ? by : 0;
        }
    }
}
