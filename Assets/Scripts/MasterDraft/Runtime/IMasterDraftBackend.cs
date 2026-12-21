using System.Collections.Generic;
using System.Threading.Tasks;
using Draftmaster.MasterDraft;

// Everything Master Draft asks of a server. The UI only ever talks to this, so the offline file backend and
// the Unity Gaming Services one are interchangeable.
//
// The shape is deliberately "send an intent, get the result": the client asks to claim the starter, open a
// pack or accept a trade, and the backend decides what came out. Locally that is ProfileOps running on the
// device; online it must be Cloud Code running the same rules, so a modified client can't print cards.
public interface IMasterDraftBackend
{
    string Name { get; }
    bool SignedIn { get; }
    string PlayerId { get; }

    // The profile as last loaded or changed. Null until LoadProfile has run.
    MasterDraftProfile Profile { get; }

    Task<bool> SignIn();
    Task<MasterDraftProfile> LoadProfile();
    // Persists client-owned choices (team layout, display name). Coins and cards are only ever changed by
    // the operations below.
    Task SaveProfile();

    Task<DraftResult> ClaimStarterPack();
    Task<DraftResult> BuyAndOpenPack(PackKind kind);
    Task<DraftResult> AwardRace(int position);

    // The daily systems (Core/Retention). Refresh brings missions, the season and the free-pack clock up to now and
    // saves; Claim takes a daily reward, mission, bonus, reroll, free pack, season tier or trophy; OpenOwnedPack
    // opens one from the unopened pile. Online the server's clock must decide, not the device's.
    Task<RetentionRefresh> RefreshRetention();
    Task<ClaimResult> Claim(ClaimKind kind, int index = 0, string id = null);
    Task<DraftResult> OpenOwnedPack();

    Task<List<TradeOffer>> ListTradeOffers();
    Task<DraftResult> ProposeTrade(string myCardUid, CardType wantType, Rarity wantMinRarity);
    Task<DraftResult> AcceptTrade(string offerId, string myCardUid);
    Task<bool> CancelTrade(string listingId);
}
