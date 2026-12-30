using System.Collections.Generic;

namespace Draftmaster.MasterDraft
{
    // How big a moment a card is when it turns over, weakest first.
    public enum PullTier { Ordinary = 0, Epic = 1, Legendary = 2, Shiny = 3 }

    // One card's turn in the reveal, seconds from the start of the flipping.
    public readonly struct PackBeat
    {
        public readonly PullTier tier;
        public readonly float charge;   // the card lifts and shakes, still face down (= turn when it just flips)
        public readonly float turn;     // it starts to turn over
        public readonly float half;     // seconds from flat to edge-on, and again from edge-on to face up

        public PackBeat(PullTier tier, float charge, float turn, float half)
        {
            this.tier = tier;
            this.charge = charge;
            this.turn = turn;
            this.half = half;
        }

        public float FaceUp => turn + half;
        public float End => turn + 2f * half;
        public float ChargeTime => turn - charge;
    }

    // The pack reveal's order and pace. The best is kept for last (Sort), and the pace drops towards it (Plan): the
    // gap between cards grows through the pack, the last card always waits a beat, and a big pull is held face down,
    // shaking, before it turns over slowly. Pure, so the timing is tested headless; MasterDraftUI.PackOpening.cs
    // draws it.
    public static class PackReveal
    {
        public const float Lead = 0.35f;          // before the first card
        public const float Rest = 0.2f;           // a card face up before anything else happens
        public const float SlowdownGap = 0.4f;    // extra wait before the last card; earlier cards get a share of it
        public const float FlipHalf = 0.12f;

        // Indexed by PullTier.
        static readonly float[] ChargeTimes = { 0f, 0.8f, 1.4f, 1.6f };
        static readonly float[] FlipHalves = { FlipHalf, 0.22f, 0.35f, 0.4f };
        static readonly float[] Holds = { 0f, 0.5f, 0.8f, 0.8f };   // face up, before the next card

        // The last card of a pack with no big pull at the end still makes the player wait a moment.
        public const float LastCharge = 0.5f, LastFlipHalf = 0.18f;

        public static PullTier TierOf(CardDefinition d)
        {
            if (d == null) return PullTier.Ordinary;
            if (d.Shiny) return PullTier.Shiny;
            return d.rarity >= Rarity.Legendary ? PullTier.Legendary
                 : d.rarity == Rarity.Epic ? PullTier.Epic : PullTier.Ordinary;
        }

        // Commons first, then Rare, Epic and Legendary; shiny cards after all of them, whatever their rarity.
        public static void Sort(List<CardDefinition> cards) => cards.Sort((a, b) =>
            a.Shiny != b.Shiny ? a.Shiny.CompareTo(b.Shiny)
            : a.rarity != b.rarity ? a.rarity.CompareTo(b.rarity)
            : a.overall.CompareTo(b.overall));

        // When each card charges and turns, in the order given. One at a time: a beat starts after the last one ends.
        public static PackBeat[] Plan(IReadOnlyList<CardDefinition> cards)
        {
            int n = cards?.Count ?? 0;
            var beats = new PackBeat[n];
            float t = Lead;
            for (int i = 0; i < n; i++)
            {
                var tier = TierOf(cards[i]);
                bool last = i == n - 1;
                float through = n > 1 ? i / (float)(n - 1) : 1f;
                float charge = ChargeTimes[(int)tier], half = FlipHalves[(int)tier];
                if (last && tier == PullTier.Ordinary) { charge = LastCharge; half = LastFlipHalf; }

                t += SlowdownGap * through * through;
                beats[i] = new PackBeat(tier, t, t + charge, half);
                t = beats[i].End + Rest + Holds[(int)tier];
            }
            return beats;
        }
    }
}
