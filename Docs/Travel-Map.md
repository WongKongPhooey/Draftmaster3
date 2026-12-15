# Travel Map — the road trip between races

The breakout loop: after each race, the player drives the USA road map to the next venue, spending a
limited stop budget on detours to useful locations. Geography is **fixed** (learning what lives where is
the game); junkyard **stock rerolls weekly**. All code in `Assets/Scripts/Travel/`.

## Player flow

1. Race results → **END RACE** (the screen's only button in a career) parks every car in its pit box, puts
   the player on foot beside their car in their own box (`RaceDirector.EndRace` → `PitStopController.ParkInBoxNow`,
   `PitLaneStart.EndRaceInBox`), and makes **HIT THE ROAD** the objective (`WeekendObjectiveHUD.CallTheRoad`).
   A race the player **won** stops short of the box: the rest of the field is parked, but the player's car is put
   on the start/finish line with the controls live (`WinnerVictoryLap` → `PitLaneStart.StartVictoryLap`) for
   donuts, or to get out anywhere and walk about (the paddock boundary is lifted meanwhile). From the driving
   seat the tow's prompt slot reads **Head back to the pits** (P / pad North); pressing it fades out and runs
   `EndRaceInBox` as above. Then:
   walk to the motorhome, then the satnav in its cab opens the fullscreen map — an authored Canvas prefab
   (`Assets/Resources/UI/TravelMap.prefab`) with the `TravelMapScreen` binder on its root.
   The sheet's START NEXT WEEKEND jumps straight to the next round of the demo
   calendar — `Draftmaster.Tracks.DemoCalendar`: Daytona → Texas (`FortWorth`) → Watkins Glen → Martinsville, then back round.
   A fresh save starts at the opener (Daytona): `TitleScreenUI.newSeasonTrackId` and `TravelState`'s default node both read `DemoCalendar.Opener`.
   Arriving at a circuit on the map selects that circuit (`TrackSelection.Select`) instead.
   **Tutorial leg** (Daytona → Texas, once per save): the prompt "Stop off at Team HQ to apply new
   parts and sponsors." comes up (notice line + sticky control hint). The car will not move until Team HQ
   (`team_factory`) has been tapped onto the route, HQ cannot be taken off it again, Texas is the only
   destination offered, the budget is the shortest route through HQ + `DetourAllowance`, a hop that would
   leave HQ out of reach is refused, and START RACE WEEKEND waits for it. Rules in
   `Draftmaster.Tracks.TravelTutorialRoute` (pure, tested); progress in `TravelTutorial` (`travel.tutorial.*`
   prefs). Change the waypoints by editing the ids there.
2. **The next race**: parked at a round of the demo calendar, the map books the next round the moment it
   opens (`TravelState.BookNextCalendarRace`), so the route is already drawn. Off the calendar, click any
   circuit node. Stop budget = BFS direct route + `TravelGraph.DetourAllowance` (2).
3. **Route + drive**: the planned route is drawn in light blue from where the car is to the race
   (`TravelRoute`, pure rules in `Draftmaster.Tracks.TravelRoutePlan`, tested). Tap any other place to add
   it as a stop — it slots in wherever it lengthens the drive least and the route is recalculated; tap it
   again to take it off; a stop the budget can't afford is refused. The route never passes through the
   destination on the way to a stop. **GO** (footer) sends an RV sprite (`Resources/Environment/motorhome`)
   down the route: it rolls straight through racetracks (gold) and pulls in at every other place it
   crosses — parts shop, salvage yard, Team HQ — whether or not you added it as a stop. There the footer
   offers **VISIT** (walk it on foot: Landmark scene, or the TeamGarage for HQ) or **CONTINUE**. Each hop
   still costs a stop, and each stop is half a day: the header's clock runs Mon AM → Fri AM
   (`Draftmaster.Tracks.TravelDays`, `TravelState.LegHops`), so 8 stops lands on the next weekend's first
   morning; past 8 it holds at Fri AM, and a tow arrives Fri AM. Stops are stored in `travel.route.stops` and cleared when a new leg is booked.
   Mid-weekend (`WeekendHoldsTheCar`) the map is for browsing only: no route, no flag, no buttons. Minor
   locations are grey "?" dots until first visited — after that they show name + type (`[E]` engine
   shop / `[J]` junkyard) forever. That's the discovery/learning mechanic.
4. **Shop** (on foot, `LandmarkShopPanel` — the map has no side panel): junkyards sell a 3-item salvage roll (deterministic per location+week, 45–70% of book
   price, duds *and* gems in the pool — reading the shelf is a skill); engine shops sell a fixed
   catalog at full price. **Buying installs immediately** and scraps the old part (one part per slot).
5. **Race**: at the destination, START RACE WEEKEND → `RaceWeekend.ResetWeekend()` + scene load
   (falls back to reloading the current scene when the circuit's scene isn't in the build).
6. Out of stops away from the destination → **tow** ($2,000, clamped at $0 — never a softlock).

`F9` toggles the map in any scene (dev hotkey, self-bootstrapped like RacePauseMenu).

## Editing the map layout

The map is a **Canvas prefab** you edit in Prefab Mode (`Assets/Resources/UI/TravelMap.prefab`):

- Each node is a `TravelNodeMarker` child under `MapPlot/Nodes` — **drag it to move the node on the
  map**. The marker's `nodeId` must match a `TravelGraph` node id; its RectTransform position is the
  node's position. Highway lines are rebuilt from marker positions at runtime, so they follow.
  For an in-editor preview, right-click the `TravelMapScreen` component → **Rebuild Edges**.
- Styling (fonts, colors, panel layout, dot/halo/label sizes) is all ordinary uGUI — edit freely,
  but note that **Restyle (Iron Oval) overwrites it**: that pass is the source of truth for the look.
  The canvas is authored at 1920x1080 (scale factor 1 at 1080p), so every type size is a whole
  multiple of its face's pixel cell — Silkscreen 8/16/24, VT323 16/32, Pixelify Sans 20 — and every
  9-slice runs at 2x via `pixelsPerUnitMultiplier = 0.5`. Off-ladder sizes resample into mush.
  Sizes come from the shared type scale (`Docs/Type-Scale.md`), asked for by role: title 72, cash and
  place name 48 (Heading), status line, part list, shop rows and notice 48 (Data, VT323), blurb 40
  (Body, Pixelify), captions, buttons and the key 24 (Label). The side panel is 640 wide and scrolls
  (`SidePanel/Viewport/Content`, a layout group that sizes each row to its wrapped text) in the order place, blurb, buttons, shop, car, so the way on is always on the first screenful; the map window
  is narrower than the 1470x950 board, which pans behind it, and `minZoom` is set so zooming out fits it.
  The node names on the board are the one exception, set small on purpose and zoomed with the board.
- Menu items (`Draftmaster > Travel Map`):
  - **Build Prefab** — one-shot generator (refuses to overwrite an existing prefab).
  - **Sync Node Markers** — after adding nodes to `TravelGraph` in code, adds markers for them
    (never moves existing ones); position the new markers by hand.
  - **Force Rebuild Prefab** — regenerate from `TravelGraph` coords, **losing hand edits**.
  - **Restyle (Iron Oval)** — re-skins the prefab in place from the pixel kit (frames, palette, the
    three pixel faces, header icons, per-node marker sizes, the key, the two pins) and re-bakes the
    highways. **Node positions are not touched** apart from the Team Factory's, so a hand-dragged
    layout survives it. Idempotent — run it whenever the kit or the marker rules change. It also
    repairs a side panel missing its `WalkButton`.
  - **Preview PNG** — renders the map to `Assets/Screenshots/travelmap_preview.png` with a sample
    week dressed into it. The canvas is Screen Space - Overlay, which never shows up in an ordinary
    editor screenshot, so this is how you look at a restyle without entering Play Mode.
    When the side panel overflows it also writes `Temp/travelmap_preview_scrolled.png`, scrolled to the bottom.
  - **Save And Rebuild Markers And Routes** — the whole editing loop in one click. Reads the marker
    positions (from the open Prefab Mode stage when there is one, so unsaved drags count), writes the
    ones that have been moved off their projected spot into `TravelMapLayout`, recompiles, then re-seats
    every marker and re-bakes the highways from the graph that now reads them. Run it with nothing
    dragged and it is just the rebuild — which is also how a change to the coordinates in code reaches
    the prefab. With the stage open it leaves the result dirty rather than writing the asset: **Ctrl+S
    to keep it**. (Saving a prefab asset out from under an open stage re-imports it mid-repaint, which
    poisons Unity's own `PropertyEditor.Styles` and fills the console with `EditorStyles` null
    references — worth knowing before adding another menu item that touches this prefab.)
    Shops and yards are not saved as positions: they are **mounted** on a road, sitting at its midpoint
    and splitting it into two hops. So dragging one saves the ROAD it was dropped nearest (the `MOUNTS`
    table) and it visibly snaps onto that highway when the rebuild runs — drop a junkyard anywhere near a
    different route and it moves there. It takes a real drag (12 board px) to count, roads that already
    carry a shop are skipped so two never land on one, and dropping it back on the road the code mounts
    it on removes the override rather than restating it. The rebuild half runs itself after the recompile, off an
    `EditorApplication.update` tick queued from `[InitializeOnLoadMethod]` — a `delayCall` queued during
    a domain load is dropped before it is pumped, and `RequestScriptCompilation` produces *two* reloads,
    so the pending flag is only cleared once the rebuild is actually running.
  - **Open (Play Mode)** — opens the map without the F9 key (automation convenience).
- **Shops and junkyards are data** (since 2026-11-09): `Assets/Resources/Travel/Stops/<Region>.json`, one
  file per region, read by `TravelGraph.LoadStops` in file-name order. A stop names its `road` (two circuit
  ids) or gives `lat`/`lon` and is mounted on the nearest road with nothing on it. Validator:
  `Tools/validate_travel_stops.py` (`--free-roads`). Format and workflow: `Docs/Overnight-Lanes.md`. The
  team factory and the circuits stay in code.
- `TravelGraph` remains the source of truth for **topology** (edges, BFS routing, shop stock) and now
  for **geography**: every circuit carries its real latitude and longitude, `ProjectCircuits` fits them
  to the board (equirectangular, longitude narrowed by cos of the mean latitude, one scale on both axes)
  and `SpreadOut` pushes any pair closer than 34 board px apart so two tracks in one town stay clickable.
  Hand placement overrides it per id through `TravelMapLayout`, which the menu item above writes.

### How the board reads

The map is a blue field (solid `MapField` navy with the kit's dither tiled over it — an `Image` tint
multiplies, so the bare dither could only ever be darker than the backdrop) inside a cream frame:

- **Dots are flat coloured squares**, sized by importance: racetrack 16px gold, parts shop 12px blue,
  salvage yard 12px rust, grey while a minor location is still a "?". Names are drawn in their dot's
  colour. **Do not put a kit icon on a map dot**: the icons are 16px art with their own colours baked
  in, so a saturated tint at that size is a smudge (a tyre reads as a hole). Icons are used where
  there is room — the factory badge, the two pins, the header.
- **The Team Factory** is a 32px pale wrench on a deep-teal plate inside its own gold frame, which
  stays lit whether or not the state ring is (your shop is never shut).
- **Two pins hop about** instead of a badge per node: `herePin` (the map pin, where you stand) and
  `destPin` (the chequered flag, this week's race), both children of `MapPlot/Nodes` so
  `TravelMapScreen` can park one on a marker by copying its `localPosition`. Neither is a raycast
  target, so they never eat the click on the dot underneath.
- **Roads read in three states** (`TravelMapScreen.TintEdges`): gold and 5px for a road out of where
  you are standing, teal for the factory's four slip roads, steel blue 3px for the rest of the
  country. Lit roads are pushed to the front of the sibling list or the fifty that cross them win.
- **The key** sits at plot-local `(910, -8)` — the largest node-free rectangle on the board, measured
  against every dot and label. Its chips are the dots themselves at map size, so it is a sample of
  the board rather than a second set of symbols.
- `Preview PNG` drives the real `TintEdges` / pin code via `TravelMapScreen.PreviewState`, so the PNG
  shows the live rules rather than a hand-made approximation.

## Systems

- **`TravelGraph`** — code-defined map (DummyDrivers pattern; MCP can't grow SO arrays): 54 circuit
  nodes (id = scene name) + 20 made-up locations on the highways between them, e.g. *Pitt Brothers
  Engine Builders* (a dead-end Maine detour with the premium motors) or *Mojave Boneyard*, plus the
  **Team Factory**. Normalized coords, x west→east, y north→south. `ShortestHops` = BFS, every edge
  costs 1 stop.
- **The Team Factory** (`team_factory`) — your own shop, in the middle of the map at normalized
  `(0.463, 0.574)`. That is not a lattice cell on purpose: the central cells are all taken
  (Indianapolis sits on the dead centre of the board), so the spot is the most central one that still
  has ~95px of clear air round it at the authored 1470x950, labels included. Unlike the shops and
  yards it is not mounted on one highway: `FactoryHub` gives it its own slip roads to the four
  nearest circuits (Indianapolis, Salem, DuQuoin, Nashville Superspeedway), so it is one stop off a
  route through the middle of the country rather than a dead end, and those four roads are drawn in
  its own teal. On the map it is the only teal thing on the board — a wrench on a gold-edged plate,
  twice the size of a circuit — and it is never a grey "?": it is yours, so you always know where it
  is. Move it in code and `Restyle` re-seats the marker (the one node whose position the graph owns
  rather than the prefab). **Collect, don't buy:** `PartCatalog.FactoryStock(week)` is the bench — the shop finishes one
  `factoryOnly` part every `FactoryWeeksPerPart` (2) weeks, in catalogue order (engine, gearbox,
  tyres, chassis), each one better than what the same slot costs on the road. They are free and the
  COLLECT button installs them like any other part. Taken parts are gone for good
  (`TravelState.WasCollected`, keyed by part id, *not* by week like the junkyard shelves), so parts
  pile up on the rack until somebody drives out there — which is the point of the node.
- **`TravelState`** — PlayerPrefs: `travel.node`, `travel.dest`, `travel.stops`, `travel.week`,
  `travel.visited` (CSV), `travel.bought.<week>.<loc>.<part>`, `travel.collected.<part>`. Week ticks when a destination is
  chosen, so junkyard shelves are stable across one leg. Movement feeds `PlayerStatsLedger`
  (`travelstops`, `locations`, `visit.<locationId>`) — locations are immediately quest-able via the
  existing StatThreshold objective, no new quest code.
- **`PartCatalog`** — code-defined parts (engines / gearboxes / tires / chassis) with coarse stat
  mods: `topSpeedAdd` (mph), `accelScale`, `gripAdd` (lateral g), `wearScale`. `junkyardOnly` parts
  (barn-find motor, tired 305) only appear in salvage rolls.
- **`PlayerCarBuild`** — installed part per slot in PlayerPrefs (`car.part.<slot>`).
  `Outfit(VehicleInfo)` returns a runtime **clone** with mods applied (topSpeed, maxLateralG,
  tireWearRate, accel curve values+tangents scaled) — shared VehicleInfo assets are never mutated.
  Hooked in `PlayerVehicleController.Start` for the human car only (`!externalInput`).
- **`PlayerWallet`** — PlayerPrefs cash (`career.cash`, starts $5,000). `RaceDirector` pays
  `PayoutForPosition` (P1 $12,000 → floor $800) on final classification and shows it on the results
  headline.

## Roadside shops (2026-11-09)

Pulling in at a stop loads `Assets/Scenes/Landmark.unity` (made by `Draftmaster > Travel Map > Build Roadside Shop
Scene`: camera, walking player, `LandmarkDirector`; nothing hand-authored). The director builds the interior with
`RoadsideShopBuilder` from a **layout**, one of several per kind of shop, picked per visit
(`Draftmaster.Tracks.ShopLayouts.Pick`: location + travel week, so it is fixed for the week and differs between
places). Three kinds:

- **Fabricator** (`TravelLocationType.Fabricator`, violet `[F]`, one per region): body shells and chassis.
  The bays hold plain shells — `cup25blank` / `xfi25blank` / `cts25blank` / `arc25blank` tinted one flat
  colour, no numbers or logos — and the mid-build ones a bare `cup25chassis` frame with a fabricator at it.
  Stops have a `tier` (1 Standard, 2 Pro, 3 Elite) and sell `PartCatalog.FabricatorStock(tier)`: three shells
  (new `PartSlot.Body`) and three chassis. The shop panel shows each tier's quality against your own fabricator
  (`TeamGarageData.FabricatorRating`, a placeholder 58): worth it when your shop is weak, or for Elite work your
  shop can't build at any price.
- **Engine builder** (the old `EngineShop`, `[E]`): engines on stands, engineers at the ones being built.
  Placeholder engine sprite (drawn in code) until the art exists. Fixed `stock` as before.
- **Junkyard** (`[J]`): the weekly salvage shelf as before, plus **project cars** — this week's wrecks from
  the other ladders (`AltSeriesCatalog`: Rookie Stocks, Dirt Stocks, Single-Make Sports Cars, Sprint Cars,
  Indy Lights), 2-4 per yard per week, priced by damage with a rebuild estimate. Bought ones go on
  `ProjectGarage` (PlayerPrefs). Rebuilding them and racing the result are the next step. Placeholder wreck
  silhouettes (saloon / winged sprint car / open-wheeler) in each series' colour until the sprites exist.

The person behind the counter is a `ShopCounterNPC`: walking up and talking opens the shop panel with their
opening line at the top. Workers are paddock paper dolls you can chat to. The exit door goes back to the road.

**Layouts** live in `Assets/Resources/Travel/Shops/<Kind>.json` (8 variants each), or `<locationId>.json` for a
place with its own floor plans. `python Tools/shop_layouts.py generate|validate|preview` — generate keeps
`authored` variants and fills the rest; the rules are `ShopLayouts.Problems` (no overlaps with a walkway
between, on the floor, door clear, clerk at the counter, someone at every mid-build bay), checked headless by
`RoadsideShopsTests`. **Author / tweak**: `Draftmaster > Travel Map > Shop Layouts` — open the Landmark scene,
Load a variant (built exactly as the game builds it, as DontSave objects), move pieces, add bays/people/props,
flip a bay between finished and mid-build, Save (marked `authored`). Force in Play pins one variant.

## Known limits / next steps

- Only the physics side (PlayerVehicleController) reads the outfitted clone; SplineDriver /
  EngineGearbox on the player car still reference the stock asset (only matters in AI-driven
  Broadcast mode — slightly conservative brain targets).
- Team switch moves the human into a stock car: parts belong to your car, not to you.
- Circuits without spline scenes in the build fall back to re-running the current scene; travel
  position still advances.
- Natural extensions: delivery quests keyed to `visit.<locationId>`, uninstalled-parts inventory +
  garage install UI, calendar-driven destinations instead of free choice, per-shop haggling by
  driver relationship.
