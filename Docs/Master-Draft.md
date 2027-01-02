# Master Draft

> **Being reworked (2026-11-09)** to the Draftmaster 2 model — collect cars, level them, series with restrictions, challenges that unlock cars. Brief and row plan: `Docs/MasterDraft-Rework.md`. This page describes the card mode until that lands.

The collectible-card mode, reached from the title screen's **MASTER DRAFT** row (between SINGLE RACE and
MULTIPLAYER). Collect drivers and cars from packs, build a team and race it. Inspired by FIFA
Ultimate Team (squad, packs, trading) and the Pokémon TCG app (pack opening, collection).

**Three card types only: Driver, Car, Crew Chief.** Action cards (and the in-race hand they were played from)
were removed 2026-11-20. `CardType` value 3 was Action and is never reused; a saved profile that still holds
type-3 cards has them dropped from the collection, team and trade listings on load
(`MasterDraftProfile.Sanitise`).

**Crew chiefs are out of the packs for now (2027-01-02).** No pack deals one and no bot trade gives or asks for one, so
a crew chief is optional: a team or build races with a driver and a car, on stock pit stops, fuel and tyre wear. Crew
chief cards already collected stay and still work, and the Garage tab and slots are still there. To put them back, set
the third number of `PackGenerator.TypeWeights` to 25.

Master Draft is meant to be an **online** mode, unlike the career, which plays offline. v1 is
**offline-playable with online built and switched off** (`MasterDraftOnline.Enabled = false`), so the
rules can be played and debugged before anything is exposed to a server.

Status as of 2026-10-31: phases 1-5 of the first build are done — rules, runtime services, menu scene,
race integration and this doc. **Nothing past EditMode tests has been run:** the menu screens and the race
HUD have not been play-tested (see "Play-test checklist").

---

## The player's route

```
TitleScreen ─MASTER DRAFT─▶ MasterDraft.unity ─ Home / Garage / Series / My Team / Packs
                                │  (first visit of a day: the Daily Reward popup over Home)
                                │  Esc/B from Home, or Home's Exit ──▶ TitleScreen
                                └─ Series ▸ a node ▸ Start Championship / Start Challenge ──▶ RaceScene
                                                       └─ results ▸ Back to Master Draft ──▶ MasterDraft.unity
```

### The Garage collects Builds, Cars, Drivers, Crew Chiefs and Numbers (2026-11-14)

The Garage's top row is **Builds / Cars / Drivers / Crew Chiefs / Numbers** (`GarageTab`), not rarity tabs. Rarity is a
cycler on the right, next to Sort (and the carset Set, on Builds).

* **Cars** are paint schemes, each named after a fictional primary sponsor: `Assets/Resources/MasterDraft/Paints.json`
  (Core `PaintCatalog`), hand-authored. The first 53 are every Cup '26 blank paint in Resources
  (`cup26livery9blank.png`, the `alt1` blanks too); after them come the 13 National, Truck and Indy alternates, for those
  series' shiny cars. `sponsor` is empty until named; the card reads "No. 9 paint"
  until then. `rarity` is the DM2 star rating of the same number in DM2's newest Cup carset that has it
  (`rarityFrom`, "cup24_9"); #35 and #40 had none and are Common. The profile's `paints` list holds the ids collected.
  **Alt paints come out of packs (2026-11-21):** each car card a pack deals has a one-in-six chance
  (`PackGenerator.AltPaintOneIn`, its own RNG stream so a seed's cards don't change) of wearing one of the
  catalogue's alternate paints (`alt > 0`). That card is **shiny** (`CardDefinition.Shiny`, with `paint` /
  `paintLivery` / `paintName`): `MasterDraftCardView` shows the paint's livery and "ALT", and
  `MasterDraftCardShine` gives it a holo frame, a sweeping sheen and twinkling glitter; the pack reveal holds on it
  and calls out "Shiny Alt Paint!". Opening it adds the paint to `profile.paints` (a duplicate is just the card).
  Only alt paints are awarded this way. A car wears an alt of its own series.
  **An alt paint boosts its driver (2026-12-26):** `boostTrack` / `boost` in `Paints.json` add aptitude points at one
  kind of track to whichever driver is used with that car card, in a build or in My Team (Core `PaintBoosts`). The
  #21 alt gives +2 at Superspeedways; #77 the same, #22 and #45 Speedways, #24 Road Courses, #41 Short Tracks; the other series' alts are +2 each, spread over the four. It goes
  on top of the 0-20 scale (20 becomes 22). The shiny card prints it ("SSW +2"), the Cars tab shows it even before the
  paint is collected, Builds shows the driver's boosted figure ("SSW 16 (+2)"), and Auto Fill uses it to split cars
  level on OVR. Cards already pulled pick up changes to `Paints.json` on load. A paint paid as a reward only joins the
  Cars tab: it isn't on a car card, so it boosts nobody. **No race reads driver card stats yet, so neither does the
  boost.** Coverage: `MasterDraftPaintBoostTests`. `Draftmaster > Master Draft > Give Every Paint (Offline Profile)` (not in
  Play Mode) fills the list for testing. Coverage: `MasterDraftAltPaintTests` (headless), `PackOpeningScreenTests.Shiny_*`.
* **Builds (2026-11-21):** the player's **five builds** (`profile.builds`, Core `Garage/Builds.cs` — `DraftBuild` +
  `BuildRules`). Each is a driver, car and crew chief card from the collection plus a car number, kept for a kind of
  track: a new profile has **Short Tracks, Speedways, Superspeedways, Road Courses, Dirt** (the five `TrackKind`s,
  the driver aptitudes). A row of build tabs picks one; under it the three card slots and the number.
  * Confirm on a card slot opens the picker — drivers sorted by aptitude for the build's track, then OVR; cars
    and chiefs by OVR. One card may sit in several builds (they're alternatives).
  * **Number**: follows the driver card's number until `<` / `>` pick one (0-99, wraps); confirm on the number
    puts it back to the driver's. Numbers aren't collectible yet (the Numbers tab), so any number goes.
  * **Auto Fill** (also R / pad North) = best driver for the track + best car + best chief, number back to the
    driver's. **Track** moves the build round to the next kind of track (two of a kind are named "Road Courses 2").
    **Clear** empties it.
  * A missing build is created and auto-filled on load (an older save gets five filled from its cards); the
    Starter Pack fills any empty build. A card that leaves the collection leaves every build.
  * **Builds are not used by a race yet** — series and challenge rounds race DM2 garage cars, and the card-mode
    Quick Race that read `profile.team` was removed. Picking the build that matches the venue's track type is
    the obvious next hook (`MasterDraftRaceHost`).
  * Coverage: `MasterDraftBuildsTests` (headless) and the `Builds_*` cases in `GarageScreenTests` (EditMode).
* **Drivers (2026-11-21):** every driver card in the collection — each copy its own card — on the scrolling
  five-across grid, best OVR first, as card faces (`MasterDraftCardView`, compact face). No Sort/Rarity cyclers.
  The header reads "n collected". Confirm opens the card's Detail (Make Active / Bench); Back returns to the card.
* **Crew Chiefs (2026-11-21, replaced the Teams tab):** every crew chief card in the collection, laid out exactly
  like Drivers (each copy, best OVR first, compact card faces, no cyclers, "n collected"). Confirm opens the card's
  Detail (Use This Chief).
* **Numbers:** "coming soon".

### The Series tab is an overworld (2026-11-13)

The tabs run **Home, Garage, Series, My Team, Packs**. The card mode's **Go Race** and the weekly
**Challenges** tab are gone.

**Series** is a branching tree read left to right, like a roguelike map. The rules are in `Core/SeriesTree.cs` and
the screen is `Runtime/MasterDraftUI.SeriesMap.cs`. The tree is on the left and the picked node's panel is on the
right.

* **The data is the master copy.** `Assets/Resources/MasterDraft/Series.json` and `Challenges.json` are edited by
  hand; the DM2 export of them is retired (`Tools/masterdraft_export.py` now writes only `Cars.json`). A series, a
  challenge event (all its chapters on one tile) or a single chapter is on the tree when it has a `"tree"`
  placement: `col`, `row`, `branch`, `after` (ids of what opens it), `unlockPoints`, `starterCar`, `icon`.
  `SeriesTree.Build` reads the placements. Anything without one is off the tree: DM2's 75 series and 5 events stay
  in the files as a pool to place or delete.
* **The ladder (2026-11-13):** Rookie Midgets → Legend Cars or Late Models. Legend Cars → ARCA Regionals or Super
  Late Models. Late Models → Super Late Models, Sprint Cars (Dirt), or the **Snowball Derby** challenge (one race,
  40 laps at Martinsville against 10 for a Late Models round there). The series are in the `ladder` menu.
* **Clearing a series:** finish its championship with at least `unlockPoints` points (0 = rounds × 30, about 7th
  place every round), or win the title. A node opens once **any** of its `after` entries is cleared. A challenge
  is cleared once every chapter it covers is won. `SeriesRecord.bestPoints` holds the best score.
* **The data says what it means:** nothing on the tree has a level gate (`minLevel` 0) and challenges on it list
  every week. `SeriesTree.Validate` (run by `MasterDraftSeriesTreeTests`) flags anything that doesn't, plus unknown
  ids, parents not left of children, shared cells, unknown carsets and starter cars.
* **Car types:** a series can take only some carsets (`restriction.carsets`), and a branch can hand over a free
  `starterCar`. The catalogue has no midget, legend, late model, ARCA or sprint cars yet, so the ladder takes any
  car for now. Sprint Cars (Dirt) races short ovals: there are no dirt tracks.
* **Tiles are square icon boxes** (30 kit px, icon 24x24). The row pitch fits exactly 4 rows in the window
  (`MapVisibleRows`); keep a part of the tree within 4 consecutive `row` values and it never scrolls vertically. Icons are PNGs in
  `Assets/Resources/MasterDraft/TreeIcons/`, which import as point-filtered sprites
  (`Assets/Editor/SeriesTreeIconImport.cs`). A tile shows its node's `icon`, else its series' DM2 menu id
  (`rookies`, `superspeedways`, `cookie_cutters`, `short_tracks`, `seasons`, `team`, `manufacturer`, `type`,
  `rarity`, `class`), else `challenge`. Until the PNG exists the tile shows two letters ("SS"). The state is the
  border (gold running, green cleared) and dimming (locked). Challenges get an orange corner. The name is in the
  panel.
* **Controls on the map:** arrows / d-pad walk the tree, picking as they go and scrolling the window. Enter
  steps into the panel. Tapping a node picks it.

1. **First visit**: a free **Starter Pack** waits in Packs (Home shows an "Open Starter Pack" shortcut).
   Opening it gives 12 cards and **builds a team automatically** (`TeamRules.AutoBuild`), so GO RACE works
   at once. My Team can change it.
2. **My Team**: active driver + bench (up to 5 drivers), one car, and a crew chief if they own one. Hints show the best team driver for each track type the venues cover.
3. **Go Race**: Quick Race only. Pick a track (every built venue, like SINGLE RACE), see each team driver's
   aptitude for that track's type (the best is tagged and preselected), pick one, GO. The **Online** tab is
   visible but says "Coming soon".
4. **The race**: one race, driven start to finish, exactly like SINGLE RACE (no paddock, no on-foot, no
   career writes). At the flag the results screen shows the coins earned and **Back to Master Draft**.
5. **Packs**: Standard Packs cost coins. Trading is shelved for launch (see Trades).

---

### Home and the daily systems (2026-12-21)

The mode opens on **Home**, a hub, and has the usual mobile reasons to come back each day. The rules are pure
and clock-in (`Core/Retention/`, headless-tested in `MasterDraftRetentionTests`); every claim is a backend intent
(`IMasterDraftBackend.RefreshRetention / Claim / OpenOwnedPack`), so online they move to Cloud Code and the
**server's clock** decides. The screens are `MasterDraftUI.Hub.cs`.

| System | Rule |
| --- | --- |
| Daily reward | A 7-day calendar, one claim per local day: 2K, 3K, a pack, 4K, 5K, 6K, 5K + 2 packs, each + 100 season XP. Missing a day never loses calendar progress (the next claim pays the next day) but breaks the login streak. After day 7 it restarts. The first visit of a day opens it as a popup |
| Daily Challenges (`Missions` in code and saves) | Three a day from a weighted pool (`Missions.Pool`: finish races, top 5, win, a kind of track, open packs, collect cards, upgrade a car), seeded by player and day, no two of a kind, at most one "race on a ..." mission. Coins + season XP each; all three claimed pays a bonus pack + 300 XP. The three are fixed for the day; there is no swap |
| Free pack | A Standard pack every 4 hours of real time, up to 2 banked; the clock stops while the bank is full. A new player's first is ready at once. Opens straight into the pack screen |
| Unopened packs | `retention.packsOwned`: rewards pay packs, opened from Packs whenever the player likes. The header shows packs and coins |
| Season track | 28-day seasons (Season 1 started Monday 14 Dec 2026), 30 tiers at 1,000 season XP each. Coins every tier, a pack every 5th, a shiny alt paint at 15 and 30. Races pay 100 XP (+50 top 5, +100 win). Tiers reached and not taken when a season ends are paid out, not lost. Free track only, nothing paid |
| Trophies | Ten lifetime counts (races, wins, top 5s, titles, packs opened, cards, paints, upgrades, daily challenges, best streak), each Bronze / Silver / Gold, claimed one tier at a time |
| Badges | Red counts on the tab bar (Home: daily reward + daily challenges + season + trophies; Packs: free + unopened) |

A paint reward picks an alt paint the player hasn't got (seeded, so a claim always gives the same one), or 5,000
coins when they have them all. Daily challenge progress comes from `RaceRewards.Finish` / `ProfileOps.AwardRace` (races),
`ProfileOps.Open` (packs, cards), `UpgradeSelectedCar` (upgrades) and `MasterDraftRaceHost.RecordVenue` (the kind
of track, which Core's scoring doesn't know). Dev: `LocalMasterDraftBackend.ClockOffset` moves the clock.

Not done: local push notifications ("your free pack is ready", "keep your streak") need the
`com.unity.mobile.notifications` package, which isn't installed; `FreePacks.UntilNext` and
`DraftClock.UntilNextDay` are the times to schedule them at.

## Rules and numbers

All the rules are pure C# in `Assets/Scripts/MasterDraft/Core/` (asmdef `Draftmaster.MasterDraft`, no scene
access, seeded RNG — `DraftRng`, splitmix64, so a seed gives the same pack everywhere).

### Cards

| Type | Built from | Stats on the card |
| --- | --- | --- |
| Driver | Cup: `Draftmaster.Data.Driver` rows (DatabaseManager; `DummyDrivers.Build()` when the DB isn't up), retired drivers excluded. National, Truck and Indy: their entry lists, rated by `SimulatedField` | OVR = `CurrentAbility`; the five aptitudes ShortTracks / Speedways / Superspeedways / RoadCourses / DirtCourses (0-20); Qualifying, Consistency, Aggression, Awareness, TyreManagement |
| Car | The makes in each series (`CardSeries.Makes`) × 4 trims, generated (`CardFactory.Cars`): 44 | Power, Handling, Draft, Reliability (0-100). CHV leans power, FRD draft, TYT handling, HON handling and draft; a trim is worth the same in every series. Named series + manufacturer code + trim ("Cup FRD Pro"), never a real model; saved cards with an older name are renamed on load. Trims Club / Pro / Elite / Champion = Common…Legendary |
| Crew Chief | `Staff` rows with `StaffRole.CrewChief`; 16 generated names when there are none | PitSpeed, Strategy, Setup (0-100), spread ±6 around the staff rating, fixed per name |

**Series (2027-01-02, Core `CardSeries`):** packs deal drivers and cars from Cup, National, Truck and Indy. `series` on
the card names it (empty on cards saved before, = Cup). A driver card prints the series code in its top right corner
(CUP / NAT / TRK / IND); a car has it in its name, cut to the code where the name would take three lines. Somebody who
races in two series (K. Larson: Cup and Indy) has a card in each. Nobody is weighted: a pack picks type and rarity, then
any card that fits. The Truck field and most of the National one rate below Rare, so they are Common; about 38% of driver
cards are Cup, 27% Indy, 20% National and 15% Truck. Cars are 27% each for the three-make series and 18% Indy.
Coverage: `MasterDraftRulesTests`, `MasterDraftAltPaintTests`, `MasterDraftPaintTests` (headless), `PackSeriesFieldsTests`
(the real fields, Unity only).

Every card has a definition id (`DRV-12`, `CAR-FRD-2`, `CC-mike-hutchins`; outside the Cup `DRV-TRK-11`, by car number,
and `CAR-TRK-FRD-2`) and every
copy a per-profile uid (`c17`). A copy stores a **snapshot** of its definition, so a collection doesn't
change when the career database ages its drivers.

**Rarity from OVR** (all types): Legendary ≥ 90, Epic ≥ 82, Rare ≥ 72, else Common
(`CardFactory.RarityFor`). Cars use their trim's rarity.

**Card art hook**: drop a sprite at `Resources/MasterDraft/Cards/<artKey>` (`driver_<id>`,
`car_<MAKE>_<trim>`, outside the Cup `driver_trk_<number>` / `car_trk_<MAKE>_<trim>`, `chief_<slug>`) and `MasterDraftCardView` draws it on the card.
Until then cards are procedural: rarity-coloured frame, OVR (drivers and crew chiefs only, not cars or alt paints), type, name, stat lines — a driver card prints their three highest stats (track aptitudes and craft), at least one always Short Track, Speedway, Superspeedway or Road Course (`CardText.DriverFaceStats`); cars and crew chiefs two lines. Stat names sit on the left, their values on the right.

### Packs

| Pack | Price | Cards | Guarantees |
| --- | --- | --- | --- |
| Starter | Free, **once per profile** | 12 | 1 Rare-or-nearest driver, 1 Common driver, 1 car (a legal team on its own), 9 wildcards |
| Standard | 500 coins | 6 | Last slot Rare or better |

Ordinary slots: rarity weights Common 60 / Rare 28 / Epic 10 / Legendary 2; type weights Driver 50 / Car 25
/ Crew Chief 0 (out for now), so two drivers to each car. Feature slot: 0 / 75 / 20 / 5. Guarantees are built by filling the guaranteed
slots first — there is no re-roll loop. A pool with nothing at the wanted rarity falls back to the nearest
rarity. The seed for a profile's Nth pack is `Hash(playerId) ^ N × 0x5DEECE66D`, so a pack can be re-derived
and audited. Cards are revealed commons first, then Rare, Epic and
Legendary, with shiny cards after everything whatever their rarity (`PackReveal.Sort`).

**The pack opening screen** (`MasterDraftUI.PackOpening.cs`, to the design handoff's `PackSealed_PC`): a
full-screen layer — "Open Packs" header bar, the dark stage with diagonal stripes, the sealed pack floating over
its shadow (stepped 4 px bob) and a blinking "Click or press Enter". Confirm or a tap tears it open; the cards are
dealt face down showing a playing-card back (procedural: cream border, red lattice, the 3 medallion) and turn
over one at a time, left to right, slowing towards the end (`PackReveal.Plan` holds all the timings): the gaps grow,
the last card always waits a beat, and an Epic, Legendary or shiny lifts and shakes face down with a glow in its colour
(0.8 / 1.4 / 1.6 s), then turns slowly and gets a call-out. The rest of the pack dims for a Legendary or shiny. Confirm, R or Esc
skips to the opened pack (the cards are already saved). The opened layout is a placeholder until the design
settles. EditMode coverage: `PackOpeningScreenTests`.

**The Card Detail screen** (`MasterDraftUI.CardDetail.cs`, to the design handoff's `CardDetail_PC`): what a card
on the Card Collection grid opens — a full-screen layer with the card large on the left (rarity, number, livery,
driver, team / make, carset, and "Class D" with a pip per class climbed where the design has "LV 2"), **Car
Stats** (four rows of ten pips), the **Trait** box (the car's DM2 driver type), and the **Upgrade** panel (gears
bar to the next class, its coin cost, and the button: "Need 30 more gears" / "Need 4,000 more coins" / "Upgrade
to Class C"). **Set as race car** makes it the profile's selected car; opening a card no longer does. The stat
names, values and trait lines are **placeholders** (`Core/Garage/CarStats.cs`, nothing reads them in a race yet):
a base from rarity plus a fixed per-car spread, and a per-class gain table — the pips each class up adds show in
green with "+N" before it's bought. Tune the tables there. Coverage: `GarageScreenTests` (EditMode) and
`MasterDraftCollectionTests` (headless).

### Team

Active driver + bench ≤ 4 (5 drivers), exactly 1 car, at most 1 crew chief, all owned, none used twice
(`TeamRules.Validate` returns readable reasons). **Team OVR** = driver 50% + car 25% + chief 25%; with no chief,
driver two thirds + car one third.

### In the race

* **Car card**: power, grip and draft each move by at most ±3% (stat 75 = stock, ±25 = full swing) —
  `PlayerVehicleController.cardPowerScale / cardGripScale / cardDraftScale`, all 1 outside Master Draft.
* **Crew chief**: pit-stop service time ±10% (PitSpeed), fuel burn ±5% (Strategy), tyre wear ±5% (Setup).
  Stat 50 = stock.
* **Driver card**: who the player races as — car number (and so livery, via `PlayerCarLivery`) and name.
  Its stats do not change the human's car; they choose which driver suits the track.

### Economy

| | Coins |
| --- | --- |
| New profile | 500 |
| Standard Pack | 500 |
| Win | 500, −25 per place, minimum 50 (DNF = 50) |

### Trades (shelved for launch, 2026-12-23)

The Trades tab is gone from the menu, so nobody can trade in the game. The rules (`TradeRules`), the backend calls
and the saved listings stay, tested, for when it comes back; the old screens are in git history. How it works:

A trade offer gives one card and wants any card of a type at a minimum rarity. Offline, the board holds 6
generated **bot offers** (refilled when empty) so the flow works; listing your own card works too but
nobody answers until online. Cards in the team or already listed can't be traded.

---

## Online

`MasterDraftOnline.Enabled` (static readonly, `false`) is the one switch. While it is off, Home shows an
**OFFLINE / DEV** badge, the session uses `LocalMasterDraftBackend`, the Online race tab is "Coming soon"
and the (shelved) trade board is bots.

Everything goes through `IMasterDraftBackend` (sign in, load/save profile, claim starter, buy and open a
pack, award a race, list/propose/accept/cancel trades) — intents in, results out, so the server can own the
outcome.

* **`LocalMasterDraftBackend`** — `Application.persistentDataPath/masterdraft.json`, written atomically
  after every change. **Separate from the career's `draftmaster.db`**; Master Draft never touches the career
  schema.
* **`UgsMasterDraftBackend`** — skeleton. Signs in for real (anonymous Unity Authentication; Core and
  Authentication come with `com.unity.services.multiplayer`, as `NetworkLauncher` uses them). Cloud Save,
  Economy and Cloud Code are **not installed**; their calls are TODO stubs inside `#if MASTERDRAFT_UGS` and,
  without that define, every call falls through to the local file and local rules.

### Before online launch

1. **Server-authoritative packs and trades.** Pack opening, starter claims, race payouts and trade swaps
   must run in **Cloud Code** using the same rules as `ProfileOps` / `PackGenerator` / `TradeRules` (port or
   share them), with the server choosing the seed. Today the client rolls its own packs — a modified
   client can print cards.
2. **UGS project setup** (dashboard, by hand): link the Unity project to a UGS project and environment;
   enable Authentication, Cloud Save, Cloud Code (and Economy if coins move there — a `COINS` currency);
   install `com.unity.services.cloudsave` and `com.unity.services.cloudcode` (check versions against the
   6000.3 pin); add `MASTERDRAFT_UGS` to the scripting define symbols; replace each TODO in
   `UgsMasterDraftBackend`.
3. **Cloud Save access classes**: cards and coins writable only by the server; the client writes only its
   team layout and display name.
4. **Anti-cheat**: race results are self-reported — cap and rate-limit payouts server-side; online races
   should report results from the host/server, not the player. Validate team legality server-side.
5. **Online racing** via the existing `NetworkLauncher` lobby (Netcode for GameObjects + Multiplayer
   Services), with each player's team applied by its owner and the hand kept per player.
6. **Real trade board** (only if trading comes back): other players' listings, escrow of listed cards, atomic swap between two players'
   data.

---

## File map

| Path | What |
| --- | --- |
| `Assets/Scripts/MasterDraft/Core/` (asmdef `Draftmaster.MasterDraft`) | Pure rules |
| `  CardModel.cs` | `CardType`, `Rarity`, `TrackKind` (mirrors `Draftmaster.Data.TrackType`), `CardDefinition`, `CardInstance` |
| `  CardCatalog.cs` | `DriverSource` / `CrewChiefSource` DTOs, `CardCatalog` pools, `CardFactory` |
| `  CardSeries.cs` | Cup / National / Truck / Indy: names, codes, makes, paint set |
| `  PackGenerator.cs` | Starter / Standard packs |
| `  PackReveal.cs` | The reveal's order and pace |
| `  PaintBoosts.cs` | What a shiny car adds to its driver |
| `  TeamRules.cs` | `MasterDraftTeam`, validation, rating, best driver, auto-build |
| `  RaceEffects.cs` | `TeamEffects` (car / chief trims) |
| `  MasterDraftProfile.cs` | Profile + JSON (through `ProfileJson`, installed by the runtime), `Economy`, `DraftResult`, `ProfileOps` transactions |
| `  TradeRules.cs` | `TradeOffer`, bot offers, accept / propose / cancel |
| `  DraftRng.cs` | Seeded RNG + stable string hash |
| `Assets/Scripts/MasterDraft/Runtime/` (Assembly-CSharp) | Runtime |
| `  IMasterDraftBackend.cs`, `LocalMasterDraftBackend.cs`, `UgsMasterDraftBackend.cs`, `MasterDraftOnline.cs` | Backends + switch |
| `  MasterDraftSession.cs` | DontDestroyOnLoad singleton: backend, catalogue, profile, race hand-off |
| `  MasterDraftSources.cs` | DB rows → card sources |
| `  MasterDraftUI.cs`, `MasterDraftCardView.cs` | The menu scene's screens; procedural cards |
| `  MasterDraftUI.PackOpening.cs` | The pack opening screen (sealed pack, deal, flip) |
| `  MasterDraftUI.CardDetail.cs` | The Card Detail screen (stats, trait, upgrade, set as race car) |
| `  MasterDraftUI.SeriesMap.cs` | The Series tab's tree map (tiles, links, scrolling, tree navigation) |
| `  MasterDraftUI.Hub.cs` | The chrome (header bar, bottom tab bar with badges), Home, Packs, and the Daily / Reward / Season / Trophies screens |
| `Assets/Scripts/MasterDraft/Core/Retention/` | `RetentionModel.cs` (saved state, `RewardBundle`, `DraftClock`), `RetentionRules.cs` (daily reward, Daily Challenges, free packs, season, trophies, `RetentionOps.Claim`) |
| `Assets/Scripts/MasterDraft/Core/SeriesTree.cs` | The series tree: nodes, open/cleared rules, starter cars, `Apply`, `Validate` |
| `Assets/Resources/MasterDraft/SeriesTree.json` | The tree (hand-authored) |
| `  MasterDraftRaceLauncher.cs` | GO → RaceScene |
| `  MasterDraftRaceHost.cs` | Team trims (car, crew chief), race distance + class step, payout |
| `Assets/Editor/MasterDraftSceneBuilder.cs` | Scene builder + profile menu items |
| `Assets/Scenes/MasterDraft.unity` | Camera + `MasterDraftUI`; nothing hand-authored |
| `  MasterDraftJsonInstaller.cs` | Installs JsonUtility into `ProfileJson` (Core is engine-free) |
| `Assets/Tests/Editor/MasterDraftRulesTests.cs` | Rules tests — also run headless by `Tools/HeadlessTests` (`dotnet test`, no Unity); `TitleScreenWiringTests.MasterDraftRowOpensTheMasterDraftMenu` |

**Core has no engine references** (`noEngineReferences: true`), so its rules compile and test with plain
`dotnet test Tools/HeadlessTests` — which is what lets overnight `code`-lane rows work on the rules in
parallel without the Editor (Docs/Overnight-Lanes.md). Keep it that way: an engine service the rules need
goes through a hook the runtime installs, the way the profile's JSON does.

Touched outside the mode: `GameSession` (`Mode.MasterDraft` appended, `IsMasterDraft`, `IsOneOffRace`;
`OnFootAllowed` = not a one-off race), `PlayerCarLivery` + `GridSpawner` (ask `IsOneOffRace`),
`PlayerVehicleController` (three `card*Scale` fields, 1 by default), `RaceDirector` (`PlayerFinishPosition`,
`ClassifiedCount`, Master Draft results branch), `PadBindings` (Play card / Next card), `TitleScreenRowEditor`
(row wired to LoadScene `MasterDraft`), `TitleScreen.unity` (that row), build settings (scene added at 7).

## Menu items

| Item | Does |
| --- | --- |
| `Draftmaster > Master Draft > Build Master Draft Scene` | (Re)writes `Assets/Scenes/MasterDraft.unity` and adds it to the build. Safe to re-run — the scene holds nothing hand-authored |
| `Draftmaster > Master Draft > Reveal Offline Profile File` | Shows `masterdraft.json` |
| `Draftmaster > Master Draft > Delete Offline Profile` | Wipes it — the next visit starts with a fresh Starter Pack |
| `Draftmaster > UI > Add MASTER DRAFT Row To Title Screen` | Wires the title row in place (LoadScene `MasterDraft`). Never rebuild the title screen for this |

## Controls

**Menu**: arrows / WASD / d-pad move to the nearest item; Enter / Space / E / A select; Esc / Backspace / B
back (overlay → screen → Home → title); Tab / Shift+Tab, 1-5 or LB/RB change screen; R / Y = Reveal All
while opening a pack, Auto Pick on My Team, Claim All on the season track. Every item is tappable; the bottom tab
bar is too.

**Race**: no Master Draft controls — the team's cards apply on their own.

## Play-test checklist (not done yet)

* Menu: first visit → Series tree opens on Take The Wheel → start it with the dmc15 starter → after the
  championship, the next two nodes open (or don't, under 90 pts); Open Wheel / Cup offer their starter car;
  tree scrolls with arrows, pad and touch.
* Race: the car card's power/grip/draft trim and the crew chief's pit/fuel/tyre trim are applied.
* Flag: coins paid once; Back to Master Draft shows the Race Result; the career's track/driver are
  unchanged on returning to CAREER.
* Daily systems: a finished race moves the race / top-5 / win / track-kind daily challenges and season XP; the Daily
  Reward popup comes back the next day (set `LocalMasterDraftBackend.ClockOffset`); the free pack timer counts
  down and banks.

## Open questions

* Driver card stats beyond identity — should they scale the human's car (it would make the card choice matter
  more but blur skill)? Today they only guide which driver to pick.
* Duplicates: quick-sell for coins? Upgrade by combining?
* Series: Quick Race uses whatever series the career has selected; should Master Draft pick its own (Cup)?
