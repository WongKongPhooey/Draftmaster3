using System;

namespace Draftmaster.MasterDraft
{
    // The championships packs deal drivers and cars from. Cards carry Name (CardDefinition.series); an empty one is a
    // Cup card, which every card was before 2027-01-02.
    public sealed class CardSeries
    {
        public readonly string Name;      // on the card: "National FRD Pro"
        public readonly string Code;      // in card ids and where a driver card's type goes: "NAT"
        public readonly string Carset;    // its paint in Resources, and the alt paints its cars wear: "xfi25"
        public readonly string[] Makes;   // the manufacturers that race in it

        CardSeries(string name, string code, string carset, params string[] makes)
        {
            Name = name; Code = code; Carset = carset; Makes = makes;
        }

        public static readonly CardSeries Cup = new CardSeries("Cup", "CUP", "cup26", "CHV", "FRD", "TYT");
        public static readonly CardSeries National = new CardSeries("National", "NAT", "xfi25", "CHV", "FRD", "TYT");
        public static readonly CardSeries Truck = new CardSeries("Truck", "TRK", "cts25", "CHV", "FRD", "TYT");
        public static readonly CardSeries Indy = new CardSeries("Indy", "IND", "irl24", "CHV", "HON");

        public static readonly CardSeries[] All = { Cup, National, Truck, Indy };

        // By name; empty or unknown is the Cup.
        public static CardSeries Get(string name) =>
            Array.Find(All, s => string.Equals(s.Name, name, StringComparison.Ordinal)) ?? Cup;

        public static CardSeries Of(CardDefinition def) => Get(def?.series);

        // Cup ids have no series in them ("DRV-12", "CAR-FRD-2"): they are older than the other series, and saved
        // cards hold them.
        public string IdPart => this == Cup ? "" : Code + "-";
        public string ArtPart => this == Cup ? "" : Code.ToLowerInvariant() + "_";

        // A car card's name with the series cut to its code, for a face too narrow for it: "NAT FRD Champion". Any other
        // card's name as it is.
        public static string ShortName(CardDefinition def)
        {
            var s = Of(def);
            return def.type == CardType.Car && s != Cup && def.name != null && def.name.StartsWith(s.Name + " ", StringComparison.Ordinal)
                ? s.Code + def.name.Substring(s.Name.Length) : def.name;
        }

        // A paint set as the Cars tab names it: "Cup '26", or "NAT '25" when it shares its line. A carset no series here
        // races is its own name.
        public static string SetName(string carset, bool brief = false)
        {
            var s = Array.Find(All, x => x.Carset == carset);
            return s == null ? carset ?? "" : $"{(brief && s != Cup ? s.Code : s.Name)} '{carset.Substring(carset.Length - 2)}";
        }
    }
}
