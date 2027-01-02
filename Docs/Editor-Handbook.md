# Editor handbook — how to build content

The other docs in `Docs/` explain how each system *works*. This one is the operator's manual: **what to
click, in what order**, for the jobs that come up while making content. Every entry links out to the deep
doc when there is one.

**Overnight runs**: what Tokenmaxxer can do in parallel (worktree lanes, headless compile and tests), and
the text formats that make it possible — satnav stops, paddock sidecars — are in `Docs/Overnight-Lanes.md`.

`Docs/BuildBook.html` is the same material as a browsable page (the Build Book), styled with the
project's own Iron Oval kit. Open it in a browser; keep the two in step when either changes.

---

## The demo flow (how the scenes hang together)

Press Play on **`Assets/Scenes/TitleScreen.unity`** — it is first in the build list, so it is also what a
build boots into.

```
TitleScreen  ──NEW SEASON / CONTINUE / EXHIBITION──▶  RaceScene   (builds WatkinsGlen — TrackSelection)
     │                                                    │
     │                                                    ├─ pause (Esc) ▸ QUIT TO TITLE ──▶ TitleScreen
     │                                                    └─ RV interior ▸ laptop ──┐
     │                                                                              ▼
     │   travel map ▸ Team HQ ▸ GO INSIDE
     ├───────────────────▶  TeamGarage  ─ laptop ─────────────────────────────▶  GarageScreen
     │                       │  └─ Paint Scheme Designer ▸ paint screen                │
     │                       └─ EXIT door ──▶ back on the road  BACK ◀────────────┘
     │                                                   (returns to whichever scene opened it)
     │
     └──OPTIONS──▶  Options   (name, career, sound)  ── BACK / Esc ──▶  TitleScreen
```

* **NEW SEASON** starts a fresh weekend at `TitleScreenUI.newSeasonTrackId` (WatkinsGlen).
  **CONTINUE** resumes the saved `TrackSelection`; **EXHIBITION** skips practice and qualifying. Both
  fall back to a track that actually has a layout, so neither can load a race scene with no road.
* **Save Anytime** — the pause menu (Esc) has **SAVE GAME** in a career (not for a co-op guest). Progress
  is already PlayerPrefs written as it happens, so it records which objective marker is up
  (`SavedObjective`, per weekend id), flushes, and dates the CONTINUE row (`CareerSave.Stamp`). CONTINUE
  calls `SaveAnytime.RestoreMarker`, which re-books that marker only if nothing is booked and the sheet can
  still do it. Position in the paddock and half-finished conversations are not kept.
* **SINGLE RACE** opens `Assets/Scenes/SingleRace.unity` (`SingleRaceUI`): Track › Series › Car select, built
  to the race-flow design handoff (`Designs/draftmaster3_race_flow_unity_handoff`). Tile grids, whole-number
  Constant Pixel Size canvas (`RaceFlow.ScaleFactor`), PC 4 x 140 / phone 5 x 150 tiles, cars 6 x 92 / 7 x 100.
  Track layouts are traced off each track's own spline at runtime (`RaceFlowArt`), not the handoff's 17 PNGs;
  series stripes and asphalt are drawn too. Rules (towns, tags, filters, grid cursor, scale) in
  `Draftmaster.Tracks.RaceFlow` (headless-tested). Tap selects, tap again or NEXT/RACE moves on; Q/E or the
  shoulders step the ALL/ROAD/OVAL/DIRT filter. A Truck / Challenger / National pick races in that carset's paint
  (`PlayerCarLivery.SingleRaceLivery`) against that championship's own cars and drivers (`SingleRaceField`, read by
  `GridSpawner` and `RosterLookup`); Challenger and National are both the xfi25 field. Indy Open Wheel is the irl24
  cars and their 2024 drivers (`IndyEntryList2024`), and on a road course it races a car of its own (below). Preview the phone layout with `SingleRaceUI.ForceHandheld`.
  The last screen is **RACE SETTINGS**: race weekend (**RACE ONLY**, **QUALIFYING AND RACE**, or **FULL WEEKEND** with
  practice as well), race length (3, 5, 10, 20, 25, 33, 50 or 100% of the Cup race's laps at that track; 10%
  to start with, Daytona 20 laps), stages on or off (greyed out and off under 20%; one stage end up to 33%, two over it) and the AI difficulty. From 10% up a
  tank doesn't last the race, so there is a stop to make, under green if no caution comes along; at 3% and 5% there is
  none. With stages on there is one to make between the last stage end and the flag, on top of any under the stage caution. Rules in `Draftmaster.Sim.RaceLengthRules`, kept by `RaceLength`. The career, the tutorial and Master Draft
  keep their own distances.
  The sessions are the career's (`PracticeDirector`: 20 min practice, 10 min qualifying), each a load of `RaceScene`. One
  ends on its clock or from the pause menu (GO TO QUALIFYING / GO TO RACE) and the next loads; `SingleRaceWeekend` runs
  them and keeps the grid, in memory and apart from the career's saved one. No time set starts last; with no qualifying
  the slot is drawn at random. Race Again keeps the qualifying grid.
* **OPTIONS** opens `Assets/Scenes/Options.unity` (`OptionsUI`), which is where the player sets their
  first and last name. Both halves are saved, and so is the joined name in `career.drivername` — the one
  key the garage plate, the timing tower and every `{playerfirst}` an NPC speaks already read, so nothing
  else had to learn about the screen. The screen draws itself at runtime, like SINGLE RACE; rebuild the
  scene with `Draftmaster > UI > Build Options Scene` and re-wire the title row with
  `Draftmaster > UI > Wire OPTIONS Row To Options Screen`. Add a setting by adding a `MenuRow`.
  Its **CAREER** row opens a page with CAREER MODE and **RESTART DEMO**, which asks first, then wipes the career
  (`CareerReset`) and opens a new one on the first morning at the demo calendar's opener (`CareerRestart`).
  Its **SOUND** row opens a second page of levels — MASTER, ENGINES, EFFECTS, CROWD, PHONE — in 10% steps,
  saved as `Sound.<Channel>` ints (kept by CareerReset). Rules in `Draftmaster.Audio.SoundMix`, values in
  `SoundVolumes`. There is no AudioMixer: MASTER is `AudioListener.volume`, and each voice multiplies its
  own level by its channel (`SoundVolumes.Engines` etc.). A new sound must do the same, or only MASTER
  reaches it.
* **MASTER DRAFT** opens `Assets/Scenes/MasterDraft.unity` (`MasterDraftUI`) — the collectible-card mode:
  Home, Garage, Series, My Team, Packs. A free Starter Pack builds a first team; Go Race hands a Quick
  Race to `RaceScene` in `GameSession.Mode.MasterDraft` (a one-off race like SINGLE RACE, with the team's
  car and crew chief cards trimming the car and pit stops), and the results screen leads back. Offline in v1
  (`MasterDraftOnline.Enabled = false`, profile in `masterdraft.json`, never the career DB). Rebuild the
  scene with `Draftmaster > Master Draft > Build Master Draft Scene`; the title row is wired by
  `Draftmaster > UI > Add MASTER DRAFT Row To Title Screen`. Full guide: `Docs/Master-Draft.md`.
* **The garage sheet is not on the menu.** It is opened from a `LaptopInteractable` — one on the dinette
  table in the RV, one on the desk in the team factory. `GarageScreenLoader` remembers which scene
  opened it so BACK returns there; opened cold it falls back to the title.
* Returning from the garage **reloads** the scene it came from, so a practice session in progress
  restarts. The laptops are for between sessions.
* **The weekend is a schedule, not a straight line.** Arriving at a track puts the three-day timetable up
  (`F10` after that): six half-days, your own practice/qualifying/race, the other two championships'
  sessions to watch, and the media, fan and sponsor obligations booked around them. Your sessions still
  hand off to the race scene exactly as before. `Docs/Race-Weekend.md`.
* **A SINGLE RACE always opens the setup sheet on the same defaults** (`CarSetup.SessionDefaults`): full tank,
  every other slider in the middle (tape 50%, balance neutral, steering 1:18), whatever was run last. So does the
  first session of a career weekend; after it balance and steering carry through the weekend, while fuel and tape
  go back to the defaults each session. A Single Race run with practice or qualifying does the same. Master Draft still opens on the last setup.
* **Indy Open Wheel has its own car on road courses**: `Resources/Vehicles/IndyRoad.asset`, handed to the field and
  the player by `SeriesVehicle` when `GridSpawner` wakes. Lighter, 190 mph, much stronger brakes, and downforce:
  `VehicleInfo.downforce` is grip that grows with speed squared (`Draftmaster.Sim.Downforce`), used by the physics, the
  AI's corner speeds and the racing line alike. `wakeGripLoss` is what another car's wake costs it, `yawInertiaScale`
  how quickly the player's car turns in, `followHeadwayScale` how much more room the AI leave. All neutral on Cup24.
  Tune the asset, then run `AILapSimTests.AnIndyCarLaps...` and `GrandstandRaceSimTests.AnIndyField_...`. On ovals
  Indy still drives the stock car, and its bodywork folds like a Cup car's everywhere.
* **The irl24 cars have their own engine sound**: `Resources/Audio/IndyEngine_Onboard` (the car being driven) and
  `IndyEngine_Trackside` (every other car), built from `Assets/Audio/IndyCarV6_Sound` and picked by the car's paint
  (`SeriesEngineSound`), so ovals and Master Draft have it too. On a layer, `centerRpm` is where the loop is loudest and
  `recordedRpm` the revs its pitch is worked out from; the set's `volume` matches it to the Cup engine.
* **The title menu is one column**: CAREER, SINGLE RACE, MASTER DRAFT, MULTIPLAYER, OPTIONS, **TUTORIAL**.
  TUTORIAL (took RESTART DEMO's place 2026-12-01) is a single race with the picks made — Daytona, Cup,
  the #89 — via `TutorialRace` / `SingleRaceUI.Launch`; the career is parked and restored like any single
  race (`OneOffRacePrefs`). No setup sheet: the crew chief's welcome comes up sat in the box, then
  `RaceTutorialDirector` walks the controls step by step (script: `RaceTutorialScript.Default`), every prompt and
  crew chief line drawn mid-screen (`PixelGUI.Centre`, `ControlHints.Show(mustRead: true)`), not in the bottom strip,
  and a kit scale step up on a phone or tablet (`PixelGUI.MustRead()`, `HandheldType.MustReadScale`: 3 → 4). No
  Auto-or-Manual question (Auto is the lanes, Manual is steering - there is no setting): the car is handed over in its
  box with Auto off and the first prompt has the player switch it on (the race stands still until they do, and
  the AUTO button's green border pulses - `DriveModeController.HighlightAuto`), the
  car drives out of its box on Auto, the player takes the wheel on pit road, tries the steering and taps the brake, and once back in place behind
  their car on the pace lap (`PaceLapAssist.InPlace`; the field closing up for the start, `TutorialCloseUp`, at the latest) is asked to switch Auto back on, the race standing still
  until they do. It starts on 22 L (`CarSetup.TutorialFuel`). The leader is
  wrecked at the start of turn 2 on lap 2 (`TutorialLeaderCrash`), a lap after the lane-pick and draft lines came up there; once the player is past it with the caution out and the replay cut (`TutorialReplayCall`), a prompt points at the Broadcast button (`RaceTutorialScript.Replay`; the race waits for it); under that first caution, on the pits-open run in to the pit entry, the
  car goes on Auto and the pit prompt (`RaceTutorialScript.PitStop`) asks for PIT / `P` — booked for the player just
  before the car decides if they don't (`TutorialPitCall`), handed back after the stop if they were driving. Rows are added,
  renamed or rewired by the `Draftmaster > UI` title-row items (`TitleScreenRowEditor`), which edit the
  scene in place — never rebuild the title screen for a menu change.
* **`CareerReset` clears by deleting everything and putting the settings back**, rather than by naming the
  progress keys: PlayerPrefs cannot be enumerated and a list of career keys goes stale the moment a
  subsystem adds one. Settings, HUD toggles and the signed-in account survive; a new subsystem's keys are
  cleared without anyone remembering to add them.
* Build list order is load-bearing: `TitleScreen`, `RaceScene`, `GarageScreen`, `TeamGarage`, `DemoMenu`
  (multiplayer lobby), `SingleRace`, `Options`, `MasterDraft`. A destination missing from that list makes its title row
  draw disabled.
  `Assets/Tests/Editor/TitleScreenWiringTests.cs` checks the whole chain.
* **`DemoMenu` is currently unreachable** — nothing routes to the multiplayer lobby since the title screen
  became the boot scene. Either give it a title row or uncheck it in the build settings; until then it is
  listed in `SceneNavigationTests.KnownOrphans`.

### Is it still navigable? (run this after any scene or menu change)

Two suites, both runnable from the Test Runner (`Window > General > Test Runner`) or over MCP:

| Suite | Mode | What it proves |
| --- | --- | --- |
| `Assets/Tests/Editor/SceneNavigationTests.cs` | EditMode, ~2s | Every enabled build scene opens, carries no missing scripts, and names only scenes that are in the build list. The exits form one connected graph: everything is reachable from `TitleScreen`, nothing is a dead end, and the title is reachable again from everywhere. |
| `Assets/Tests/PlayMode/NavigationFlowTests.cs` | PlayMode, ~20s | The same routes actually walked with the game running: every title row pressed, the factory laptop and door used, RACE/BACK on the garage sheet, `QUIT TO TITLE` out of a race. Also: every scene comes up without a `Debug.LogError`, with a camera, with no button whose `onClick` calls nothing, and with the clock running (a weekend panel left open used to freeze everything loaded after it). |

The static suite reads the map; the play suite drives it. A route that only exists in code (the pause
menu's `titleSceneName`, the laptop's `GarageScreenLoader.SceneName`) is read off the real type in
`SceneNavigationTests.CodeExits`, so renaming either fails the test rather than silently dropping an edge.

**Writing more play-mode tests: never call `SceneManager.LoadScene` directly.** The play-mode test runner
is a scene object marked `DontSave`, not `DontDestroyOnLoad`, so a single-mode load deletes the object
running your coroutine — the run does not fail, it hangs in play mode forever. Load through
`NavigationFlowTests.Go(sceneName)`, which moves the runner out of the way first.

**Loading screen.** Game code that loads or leaves a heavy scene (the race scene, an on-foot world) calls
`LoadingScreen.Load(name)` instead of `SceneManager.LoadScene` — a self-installing IMGUI card ("Loading" +
bar) that fades up, loads asynchronously, holds over the new scene's first frames and fades off, so the
couple of seconds `RaceScene` takes to build read as loading rather than a hang. It draws in front of
`ScreenFade`. Every title row, SINGLE RACE's commit, the race exits (quit to title, race again, next
weekend, practice reload), Master Draft's race in/out, the factory door and `CoopScene.Load`'s local path use
it; menu-to-menu backs (SINGLE RACE/OPTIONS/MASTER DRAFT back to the title) stay plain loads.

## Which scene do I open?

| Job | Open |
| --- | --- |
| Race managers, HUDs, the every-track NPC cast, the player car | `Assets/Scenes/RaceScene.unity` — the shared race scene. **No road in it**; the track loads as a package at play time. |
| One track's road, scenery, paddock, its own NPCs | that track's package prefab, `Resources/TrackPackages/<id>.prefab` — open `RaceScene`, then `Draftmaster > Tracks > Edit Selected Package In Context (Race Scene)` |
| Team garage on-foot hub ("Team Factory") | `Assets/Menus/TeamGarage.unity` (built by `Tools > Draftmaster > Build Team Garage Scene`) |
| The title menu | `Assets/Scenes/TitleScreen.unity` (built by `Draftmaster > Art > Build Title Screen Scene`) |
| The options screen (the player's name) | nothing to open — it is all code, `Assets/Scripts/UI/OptionsUI.cs`. The scene is a camera and one component (`Draftmaster > UI > Build Options Scene`). |
| The car / driver sheet | `Assets/Scenes/GarageScreen.unity` (built by `Draftmaster > Art > Build Garage Screen Scene`) |
| Judging UI widgets | `Assets/Scenes/IronOvalShowcase.unity` (`Draftmaster > Art > Build Iron Oval Showcase Scene`) |

**The rule:** a thing that exists at every track belongs in the race scene; a thing that is *that track*
belongs in the package prefab. See `Docs/Tracks.md`.

**Placing NPCs, specifically.** Open `RaceScene`, pick the track with
`Draftmaster > Tracks > Select Track For Next Race...`, then
`Draftmaster > Tracks > Edit Selected Package In Context (Race Scene)`. That opens the track package on a
Prefab Mode stage *through* an instance in the race scene, so you place people against the real road with
the managers and HUDs around them, and every edit is saved into the package rather than into the scene.
Track-specific people go under `Paddock/NPCs` in the package. The every-track cast — pit greeter, crew
chief, team liaison, chief strategist, PR manager — lives in `RaceScene`'s own `NPCs` root instead; edit
those with `RaceScene` open and no prefab stage. `Draftmaster > NPCs > Move Selected NPC Into Track
Package` moves one from the scene to the package when you get it the wrong way round.

## Where things live

| What | Path |
| --- | --- |
| Track geometry (`TrackInfoV2`) | `Assets/Resources/Tracks/<id>.asset` |
| Track walls/strips (`TrackEnvironment`) | `Assets/Resources/Tracks/<id>Environment.asset` |
| Track content package | `Assets/Resources/TrackPackages/<id>.prefab` |
| Track catalogue rows (the calendar) | `Assets/Scripts/Database/DummyTracks.cs` |
| Quests | `Assets/Resources/Quests/*.asset` |
| Dialogue pools (random crowd) | `Assets/Resources/Dialogue/*.asset` (claimed by their `trackId`) |
| UI prefabs + theme | `Assets/Resources/UI/` — `PixelUITheme.asset` drives the whole look |
| RV interior / speech box | `Assets/Resources/OnFoot/` |
| Vehicles | `Assets/Resources/Vehicles/` |
| Driver database | `draftmaster.db` in `Application.persistentDataPath` |

---

# Recipes

## 1. Add a new oval

1. Check it is in the calendar: `Assets/Scripts/Database/DummyTracks.cs`. Most of the 35 are already there
   with type, length, banking and laps. If you edit that seed, bump `DatabaseManager.SchemaVersion` so the
   table rebuilds.
2. `Draftmaster > Tracks > Track Builder Window`. Find the row, press **Generate Layout** — writes
   `Resources/Tracks/<id>.asset`. Regenerating refills the asset in place, so its GUID (and every
   reference to it) survives.
3. **Build Package** — writes `Resources/TrackPackages/<id>.prefab` and dresses it. What comes out is
   drivable and walkable without opening it.
4. **Race** — sets `TrackSelection`; open `RaceScene` and press Play.

`Draftmaster > Tracks > Report Calendar Coverage` prints what's built vs catalogue-only.
`Dress All Undressed Packages` fills in every package missing scenery. Detail: `Docs/Tracks.md`.

## 1b. Make a track match the real one

`python -I Tools/track_reference.py <TrackId>` gathers the venue's aerial (USGS NAIP), OSM walls / raceway /
pit lanes, Wikipedia's length / turns / banking and its layout diagrams, fits the game's centreline onto the
real one and says how far off it is (`Tools/TrackReference/<id>/report.md`, overview image in `cache/`).
`--all` writes `Tools/TrackReference/STATUS.md`, every venue worst first. `--write-trace=<n>` turns a
candidate into a trace for `Import Traced Geometry`. In Unity, `Draftmaster > Tracks > Reference > Open Aerial
Overlay For Selected Track` puts the aerial, already lined up, over the package in a new scene. Full guide:
`Docs/Track-Reference.md`.

## 2. Add a road course

The generator refuses road courses — there is no formula for one. Duplicate
`Assets/Resources/Tracks/WatkinsGlen.asset`, rename it `<id>.asset`, edit its segment list (Straight/Turn
with length, angle, banking, width, plus the racing line offsets), then **Build Package** from the Track
Builder Window as above.

## 3. Change a track's scenery

Open the package: `Draftmaster > Tracks > Edit Selected Package (Prefab Mode)`, or **In Context (Race
Scene)** to see it against the managers. Move, delete or replace anything.

Re-dressing (`Dress Selected Package`) only ever replaces pieces **it** generated — those inside the
`Environment` / `Paddock` roots, or carrying its names. Hand-made pieces are kept and reported. Kerbs,
garages, signage and camera towers are hand work by design.

**Filling the empty grass** — fans' motorhomes, spectators at the fence, and (placeholder) trees and bushes — is
`Draftmaster > Tracks > Scenery > Scatter Scenery (Open or Selected Package)`. With a package open in
Prefab Mode / In Context it scatters into that (Prefab Mode auto-save will write it); otherwise it loads,
scatters and saves the selected package. Pieces land under `Environment/Scenery`, keep clear of the road,
pit lane, paddock, RV, stands, run-off and anything hand-placed, and draw themselves on enable. The
`Scenery` object's inspector has the seed, density, clearances and Scatter/Clear buttons; tick `locked` on
a piece to keep it through a re-scatter. What gets scattered is `Resources/Tracks/SceneryPalette` — its
**Greenery** row holds the hand-drawn `tree-1` and `tree-2` from `Textures/Environment` — add more trees to its
list (or a new row) and re-scatter. Every package was scattered 2026-10-24 (seed 1). Detail: `Docs/Tracks.md` § Scenery.

**Daytona is authored, not just dressed.** Its paddock (infield, behind the chord pit road) and Watkins
Glen's key areas in it come from `Draftmaster > Tracks > Daytona > Author Daytona (Watkins Glen Blueprint)`.
Re-run that after regenerating Daytona; do **not** run an overwriting `Dress Selected Package` on it — that
regenerates the paddock pocket and throws the layout away. `... > Daytona > Report Packages` writes
`Temp/track_package_report.txt` comparing the two paddocks. Detail: `Docs/Tracks.md` § Daytona.
**Martinsville likewise**: `Draftmaster > Tracks > Martinsville > Author Martinsville (Watkins Glen Blueprint)`
(traced geometry, infield paddock sized to fit). Same rule. Detail: `Docs/Tracks.md` § Martinsville.
**Texas** is dressed after the real Texas Motor Speedway by `Draftmaster > Tracks > Texas > Author Texas (Real
Layout)` - main grandstand round the front stretch, Speedway Club, Lone Star Tower, Big Hoss TV, paved infield and
road course, Watkins Glen's paddock behind pit road - without touching its hand-shaped geometry, walls or lines.
Check it with `... > Texas > Report Layout Over Aerial` / `Capture Rendered Preview` (Temp pngs). Detail:
`Docs/Tracks.md` § Texas.

## 4. Paint the start/finish line or pit exit line

Strip arrays can't be grown through the MCP property API, so these are menu items:

- `Tools > Track > Add Missing Finish Line Strips` — anchors a strip to `TrackInfoV2.startFinishDistance`.
- `Tools > Track > Add Missing Pit Exit Lines` — anchors to `PitExitLineDistance`, where the pit limiter
  releases.
- `Tools > Track > Rebuild Track Environment` after either.

## 4b. Car colours and the pit box stands

Every pit box gets the team's **pit box** — the cart on the wall the crew chief sits on — painted in that
car's colours: canopy in the primary, stripe in the secondary, car number on the roof. `PitBoxStand`, built
one per box by `PitCrewSpawner` (`spawnStands`, `standLateral`). They appear when the field does, which is
when a session is live; `Draftmaster > Debug > Session Live (spawn the field)` puts cars, boxes, crews and
stands in the scene without walking the weekend to a session.

The player's own cart is where they work as **crew chief** (`C`, or the headset): the camera zooms in on it
(`CrewChiefController.insideZoom`), the roof fades off as it comes in (`roofFadesFrom`, `PitBoxStand.SetRoof`)
and the chief is stood inside at a desk of three consoles, one in front of each chair, that open his screens
(`CrewChiefConsole`; keys `1`-`3`, the pad's interact button steps through them, or tap one).

**Drawing the inside:** paint over `Assets/Resources/PitBox/Floor.png` and keep its name — floor, seating and
desk in one drawing (26 x 32 px, 12.8 px/m: the cart's 22 px and the ladder's 4). Drawn from straight above: up is the
way the cars leave the box, the desk's side (right) is the car's, and the drawing is mirrored where the cart is on the
car's right. The chief, about 8 px tall, has the middle chair (`PitBoxStand.ChairPx`). The consoles have no art: each
is the stretch of desk level with a chair (`PitBoxStand.ConsolePx`, in the floor's pixels, front of the cart first),
tapped there and labelled beside it — move the chairs and move those rectangles with them.

The screens:

- **Fuel & Tyres** (front chair) — litres left, the lap it runs dry on, laps spare or short of the flag; our four
  corners and seconds a lap lost at 75 / 50 / 25 / 0% life; then one table guessing everybody else's fuel, the lap
  it runs out on, and tyre life.
- **Pace** (the chief's own, middle chair) — our last lap against the cars ahead and behind, then the field in
  running order: each car's last lap line to line (a pit stop included) and the gap to ours, `+0.25` = 0.25 s slower
  than us. Gold is the quickest last lap.
- **Damage** (back chair) — bodywork and engine, seconds a lap it costs, and what a stop to repair it costs. A repair
  comes after the tyres and takes longer the more there is to fix (`PitRepair`: 8 s at 10% damage, 32 s at 25%, two
  minutes from 60% up - enough to go a lap down, which the free pass can give back);
  the dents come out as the car sits in its box, and a driver who leaves early takes the rest of them along.

Both tables of cars keep our row (green) in the middle and team-mates (same `DriverLabel.teamId`) in blue. Scroll to
look elsewhere; it comes back to us after 4 s.

Rivals' tanks and tyres are rounded and deliberately a bit wrong (`PitWallBoard.Rough01`, shown with a `~`). The
seconds come from `PitWallPace`, which laps the car round the track's ideal line with that much grip and damage.

The colours come from **`Resources/Cars/CarColours`**, matched most specific first: carset + car number →
team name → carset default → the asset's fallback. You do not type it in:
**`Draftmaster > Cars > Build Car Colours From Liveries`** reads every `<carset>livery<n>` texture and picks
its two colours off the paint (`LiveryPalette` — ignores the outline, the tyres and the glass, and refuses a
"second colour" that is really a shade of the first or a ten-pixel sponsor patch). Correct any it gets
wrong in the asset and tick **Hand Authored** on that row; the seeder never overwrites those, so re-running
it after a repaint is safe.

## 5. See the pit boxes while authoring

`Draftmaster > Debug > Show Pit Boxes` (a checked toggle) draws the box ladder at edit time from the same
`PitLane.FitBoxes` call the spawner makes — so it is where cars and crews actually end up.
`Log Pit Box Lines` dumps distances and local positions for placing the painted dividers;
`Log Pit Fit` explains a "field doesn't fit" layout.

## 6a. Lay out a track's cast for the weekend

`Draftmaster > NPCs > Weekend Cast` (`Ctrl+Shift+W`) is the window for building a race weekend's people.

1. Pick the **half-day** across the top (FRI AM … SUN PM) and the series. That one control is the whole
   preview: the window rebuilds the timetable for that weekend, and the scene view, the NPC Director's
   table and the inspector card all switch to that half-day with it. Everybody who would not be there
   greys out where they stand.

   Who is there on a given half-day is authorable, not guessed: `AppearanceConditions` has a **Which
   half-day** block (six toggles, all on = any time this weekend) next to the session toggles, so "the fan
   fence crowd is Saturday morning" is a rule rather than a comment.
2. **Booked this half-day** lists what is on the sheet: time, title, venue and who is waiting there. Click a
   booking to read the whole conversation the player will have — every beat, every answer, and what each
   answer is worth — then **Open the words** to jump to the content file.
3. **In the paddock this half-day** lists every placed NPC, greyed if they would not appear, with the line
   set that is live for that half-day. Click one to select and frame it in the scene view.
4. The panel underneath edits the selected NPC: **what they say in that half-day**, their quest and its four
   line sets, and the marker/beat fields (interaction, objective banner, trigger). Everything else is behind
   the fold.

**Anchored NPCs are not moved by their transform.** Everyone in the core cast stands off a piece of
geometry — the pit lane, the parked car, the motorhome door — so the marker object itself sits at the
origin and a dotted line runs from it to where they actually stand. Drag the **handle at the stand point**
(not the object): it writes back to `anchorAlong` / `anchorLateral`, the two offsets in the inspector. Set
`anchor = Here` if you want a marker you can move by hand instead. When an anchor cannot resolve — the
track is not in the scene, or `along` has run off the end of the pit lane and is being clamped — the
inspector says so in orange rather than leaving you dragging a dead handle.

Clicking any NPC — in the window, the hierarchy or the scene view — puts the same read-out at the top of the
Inspector: which half-days they are here for (the previewed one in bold) and the clause that stops them when
they are not, where they stand, how you meet them (walk up, or they walk over and from how far), the quest
they hand out and what finishing it takes, whether they are the one who hands the player their day, and the
lines they will actually speak in that half-day. The raw fields are underneath, unchanged.

**Install Core Cast** (also `Draftmaster > NPCs > Install Core Cast`, and the same button in the Director)
stamps the people every track has, whatever series is running — pit greeter, crew
chief, race engineer, chief strategist, PR manager, team liaison — as ordinary editable markers under
`NPCs`. Run it in any track scene or package; it never duplicates what is already there. Everybody else in
the paddock is crowd, scattered around them by `PaddockSpawner`.

**How busy the paddock is:** `PaddockSpawner.totalNpcs` on the `PaddockSpawner` object in `RaceScene` is
the *full-house* headcount, and it is set to 400 — `CrowdPolicy.ComfortableMaxPopulation`, the ceiling
`CrowdBenchmarkTests` measured (report in `Library/CrowdBenchmark.txt`; re-run that suite before raising
it). Ten of them are talkable, the rest walk. Almost all of them are frozen at any moment — `CrowdActor` /
`CrowdDirector` only run the handful within 25 m of an on-foot player, and freeze the lot the instant the
player gets in the car — so what the number actually costs is under 1.2 ms/frame at the tightest paddock on
the calendar (Bowman Gray, 75 x 30 m) and nothing at all while driving.

`scaleWithWeekend` thins that down on the quieter half-days and fills it back up for the busy ones — Friday
morning setup runs 55% of a full house, Sunday afternoon the lot — and any race session (a booked race, a
single race, multiplayer) is always a full house whatever the sheet says. Untick it to spawn the same
headcount in every session.

**Where the crowd stands:** the walkers are a pool, not a cast. A paddock is a few hundred metres long and
thirty deep, so an evenly spread crowd is mostly behind you — walk to one end and three quarters of it is
doing nothing for the scene. Any walker that drifts more than 100 m from an on-foot player is taken out of
the paddock and put back down between 14 m and 45 m away with a freshly rolled outfit, so it reads as
somebody new arriving rather than the same person teleported. The player never sees it: the inner radius is
raised at runtime to the on-foot camera's corner distance, so a respawn is off screen by construction, and
nothing recycles at all while the player is in a car. Talkers, quest givers, drivers, reps and anything
placed by hand are never touched — only the anonymous wanderers.

`CrowdDirector.recycling` holds the knobs (`CrowdRecycleTuning`). `targetNearPlayer` is the one that
matters: it caps how many walkers may be inside the 100 m radius at once (280 of 400), and anyone who
wanders off while the cluster is full is simply left where they are, frozen, until there is room again.
That is what stops the whole paddock piling onto the player. Untick `PaddockSpawner.recycleWalkers` (or
`CrowdRecycleTuning.enabled`) to go back to a crowd that stays where it was spawned. Rules and defaults are
covered by `CrowdRecyclePolicyTests`.

**Dialogue that changes across the weekend:** a marker carries a *set of lines per half-day*
(`PlacedNPC.schedule`). The first set covering the half-day being played wins; anything uncovered falls back
to the marker's default lines. The crew chief ships with three — Friday's practice brief, Saturday's
qualifying trim, Sunday's race brief — and `ScheduledDialogue` swaps them as the weekend's clock advances,
without a scene reload. Write a new one with **Write a FRI AM set** in the window; it starts as a copy of
what they say now.

## 6. Place an NPC

1. Decide where the marker lives: **track-specific** → the package, under `Paddock/NPCs`; **every track** →
   `RaceScene.unity`.
2. Empty GameObject + `PlacedNPC`, or `Draftmaster > NPCs > Add Placed NPC` (drops one at the scene-view
   pivot, parented correctly when a package is open in Prefab Mode).
3. Set the **anchor**: `Here` inside a package, otherwise a geometry anchor (`PitLane`, `ParkedCar`,
   `RVDoor`, `PlayerSpawn`) so one marker works at all 35 tracks. `ParkedCar` needs `followAnchor` on —
   the car is re-parked into its fitted box a few frames after the scene opens.
4. Set the **interaction**: `TalkOnInteract` / `WalkUpCutscene` / `OnCarEntry` / `Silent`, plus lines.
5. Gate it with `AppearanceConditions` — session, series, track, career stats, quest state, inventory,
   career path, repeat scope, chance.

**Which file the marker lives in decides which tracks they appear at.** In the package = that track only;
in `RaceScene` = every track, unless you fill in `AppearanceConditions > Tracks`. Put one in the wrong half
and `Draftmaster > NPCs > Move Selected NPC Into Track Package` moves it, keeping every tuned field.
The motorhome door belongs to the **team liaison**, who is stood up from the weekend's sheet at runtime
(`PlacedNPCDefaults.CreateLiaison`) rather than placed by hand.

**Geometry anchors only resolve with a track loaded.** In the race scene run
`Draftmaster > Tracks > Preview Selected Package In Scene` first — otherwise the gizmo is lying to you.
Edit away; saving the scene puts your edits into the package and takes the track back out.

Check the cast with `Draftmaster > NPCs > Director` (**Ctrl+Shift+N**): flip between Practice / Qualifying /
Race and everyone greys out or lights up, with a reason per row ("not in Race", "wins is 0, needs 5..∞").
`Install Default Pit Cast` turns the runtime greeter / engineer / crew chief into editable markers.

Detail: `Docs/NPCs-and-Quests.md` §0.

## 7. Design what an NPC looks like

`GameObject > 2D Object > Layered NPC (Paper Doll)`, then work in the inspector: per layer pick a style
sheet and a colour, with live Scene-view preview. The preview layers are real children, so what you see is
what builds at runtime. Sprite spec and the greyscale/tint rule: `Docs/NPCs-and-Quests.md` §1.

## 8. Add crowd chatter

`Draftmaster > NPCs > Dialogue Pool (Selected Track)` creates or opens the per-track pool;
`Dialogue Pool (Global)` the shared one; `Seed Global Dialogue Pool From Built-Ins` fills it from the
hardcoded lines. A pool is claimed by its `trackId` field.

## 9. Add a side quest

1. `Assets > Create > Quests > Quest`, saved into `Assets/Resources/Quests/`.
2. Fill in objective type, target, reward (`rewardItemId` makes it a chain link), prerequisites.
3. Put it on an NPC: `QuestGiverNPC` (setting `quest` on a `PlacedNPC` turns it into one) and fill the five
   line sets — `offerLines`, `activeLines`, `turnInLines`, `completedLines`, `lockedLines`.
4. A delivery target is the same component with `isDeliveryTarget` on and `offersQuest` off.

Objective types, stat keys and where quests show: `Docs/NPCs-and-Quests.md` §3.

## 10. Sponsors and car decals

- `Draftmaster > Sponsors > Create Car Sponsor Layout` — the asset saying where the hood / tail / quarter
  panels sit on the livery.
- `Generate Placeholder Decals` — one car-scale logo per brand in the database, so the feature is playable
  before any real art. Overwrite the PNGs later; nothing else changes.
- `Preview Slots On Livery` writes `Temp/SponsorSlotPreview.png`; `Preview Sponsored Car` shows the baked
  result.
- Sponsor art: `Resources/Sponsors/Full|Hood|Small/<key>.png` (import settings are automatic).
- Paint shop at Team HQ: repaintable liveries need `Resources/PaintShop/<livery>_mask.png` +
  `_detail.png` + `_blank.png` (no number in any of them — the number is stamped from `cup20num<n>`); patterns live in `Resources/PaintShop/Patterns/`. `Draftmaster > Team HQ > Install Paint
  Shop In Open Scene` puts the Paint Scheme Designer into TeamGarage.

`Docs/Sponsorship.md`.

## 11. Edit the RV (interior and exterior)

`Draftmaster > RV Interior > Build Prefab` generates `Resources/OnFoot/RVInterior.prefab` once — after that
it is **yours**: open it in Prefab Mode and lay it out, swap the placeholder squares for art. Build refuses
to overwrite; `Force Rebuild` loses hand edits. Same pair for the exterior (`Build RV Prefab`).
Authoring frame: (0,0) is where the player spawns, +Y points at the doorway.

The room's two devices — the cab **satnav** (opens the travel map) and the table **laptop** (opens the
garage sheet) — are generated by `RVInterior` at play time for any room that doesn't already carry one,
so an older prefab still gets them. Put your own `SatnavInteractable` / `LaptopInteractable` in the
prefab to place them yourself; the generated one then stands down. The laptop sits on whatever child is
named `Table`.

## 12. Edit the travel map

`Draftmaster > Travel Map > Build Prefab` once, then edit `Resources/UI/TravelMap.prefab` by hand.
`Sync Node Markers` adds markers for nodes added to `TravelGraph` later without moving existing ones.
Drag the `Node_*` markers where you want them, then `Save And Rebuild Markers And Routes` — it writes the
moved ones into `TravelMapLayout`, recompiles, and re-bakes markers and highways (it reads the open Prefab
Mode stage, so unsaved drags count). `Open (Play Mode)` opens the map without the F9 key. Geography is
real latitude/longitude in `TravelGraph`, projected onto the board. `Docs/Travel-Map.md`.

The shops and junkyards are data: `Assets/Resources/Travel/Stops/<Region>.json`, checked by
`python Tools/validate_travel_stops.py` (`--free-roads` lists roads with room for one). After adding stops,
`Sync Node Markers` then `Save And Rebuild Markers And Routes`. Format: `Docs/Overnight-Lanes.md`.

## 13. Add an app to the phone

One `PhoneApp` subclass plus a line in `PhoneUI.BuildApps()` — the home grid keeps six slots and draws the
spare ones as empty bays, so nothing else moves. Writing to the existing apps from your own system:
`PhoneTasksApp.Push(id, text)` / `Resolve(id)`, `PhoneNotes.Record(...)`. Detail: `Docs/Phone.md`.

## 14. Edit drivers

`Window > Draftmaster > Driver Database` — edits the same SQLite file the game reads, so changes show up in
Play Mode. To change the *schema* or the seeded roster, edit `Assets/Scripts/Database/` and bump
`DatabaseManager.SchemaVersion` to force a rebuild.

## 15. New world art (sprites, props)

The standard is **12.8 px/m**. Import at that PPU — never fix size with transform scale.

- `Draftmaster > Art > Retarget World Sprites to Pixel Standard` — bulk-fix import PPU.
- `Audit Pixel Scale` → writes `Docs/PixelScaleAudit.md`.
- `Report Sprite Scale Compensation` — finds prefabs faking size with scale.
- `Apply Pixel Standard to Open Scene` + `Rebuild Track Generators` after changing materials or tiling.
- `Report Surface Material Usage` — who else uses a material before you retile it.

**The one exception to the standard**: a flat *unit quad* sprite (`Assets/Textures/Environment/WhiteSquare.png`,
4x4 px at **4** px/unit = 1x1 world unit) is stretched to its metres by transform scale on purpose — it is a
building block, not a drawing. Retargeting it to 12.8 px/m does not resize art, it rescales everything built
out of it: it shrank the RV exterior and its interior floor to 4/12.8 of size inside a full-size collider
shell. The retargeter skips it (`PixelSpriteImport.kExcludedFiles`) and the RV builder repairs the import if
it drifts again.

`Docs/PixelArtStandard.md`.

## 16. UI work

- Kit setup: `Draftmaster > Art > Set Up Iron Oval Kit`, then `Verify Iron Oval Kit` (writes
  `Docs/IronOvalKit.md`). Older kit: `Set Up / Verify Pixel UI Kit`.
- Everything reads one asset: `Assets/Resources/UI/PixelUITheme.asset`.
- **Type sizes come from one scale** — `Draftmaster.Controls.UIType`, roles Title / Heading / Body /
  Dialogue / Data / Label; nothing under Label (24px at 1080p). `Docs/Type-Scale.md`. Find text that is
  too small with `Draftmaster > UI > Audit Text Sizes` (writes `Docs/TextSizeAudit.md`).
- Move authored Canvases onto the kit: `Restyle Scene Canvas UI` / `Restyle UI Prefabs`.
- The IMGUI race panels are code (`PixelGUI`), not prefabs — `Docs/IronOvalKit.md`.
- Screens from the design file: `Draftmaster > Art > Build Title Screen Scene` and
  `Build Garage Screen Scene` regenerate `Assets/Scenes/TitleScreen.unity` / `GarageScreen.unity`. The
  race HUD (`IronOvalRaceHUD`) and results screen are code, not scenes. See `Docs/IronOvalKit.md`.
- Demo-flow prefabs: `Draftmaster > UI > Build Demo UI Prefabs` (car setup panel + control hint).
- Font trouble: `Dump Pixel Font Atlas`, `Preview Dialogue Bubble`.

## 17. Paddock, spawns and the garage

**Paddock layout variants** (tracks without a hand-built paddock): `Draftmaster > Tracks > Paddock Variants` —
load a variant into the open package, drag the markers and lots, Save. Generator, per-track counts and
Indianapolis-style hand-only tracks: `Docs/Overnight-Lanes.md`, "Paddock placements".

- `GameObject > Draftmaster > Player Spawn Point` — where the on-foot player starts (labelled, weighted).
- `GameObject > Draftmaster > Paddock Boundary` — the walkable pocket.
- All four `GameObject > Draftmaster` items go through `PaddockAuthoringStage.Place`, which puts the new
  object in **whatever is open** and parents it under the package's paddock root. Without that, an object
  made while a package is open in context is created in the main scene behind the stage — selected, shown
  in the Inspector, and invisible in the Hierarchy — and a root-level sibling of the prefab root is dropped
  when the stage is saved. If you have one of those strays from before, it is sitting in `RaceScene`:
  delete it there and make a new one inside the package.
- `Tools > Draftmaster > Bake Paddock Surface` — bakes the paddock tarmac into the scene as a real object;
  re-run after changing the layout fields.
- `GameObject > Draftmaster > Paddock Lot Area (Motorhomes)` / `(Garages)` — **the footprint of each
  paddock block, drawn in the editor.** Both lots are built at play time out of the live field, so
  without one you set `lineDirection` / `rowGap` / `gapFromMotorhomes` by number and found out in play
  mode. Drop an area into the track package instead (`Draftmaster > Tracks > Edit Selected Package In
  Context`), size its `BoxCollider2D` with Edit Collider, and that rectangle **is** the lot.
  - The box's local **+X is the direction a line of rigs runs**, local **+Y is the way lines stack** and
    the way the bodies point. Rotate the object and the whole block turns with it.
  - The gizmo draws the rectangle, every place a rig will stand and a caption —
    `Motorhomes lot — 43 rigs, 5 line(s) of 9, 5.9m apart (2 place(s) spare)`. Too small a box turns the
    caption red and says `TIGHT`, and the lot logs the same warning at play time rather than quietly
    growing out the back.
  - With an area present the lot **ignores** its own `lineDirection`, `rowCount`, `maxPerRow`, `lineGap`,
    `rowGap` and (garages) `gapFromMotorhomes`; spacing comes from the area's `gap` / `rowGap`. No area =
    the old behaviour exactly, anchored on the player's RV.
  - The walkable pocket is cut to the rectangle plus `walkPad` (4 m) instead of being grown off the
    rigs — so **overlap the box with the paddock next door** or the player is fenced out of a block they
    can see. Still only ever added when the scene already has a `PaddockBoundary`.
  - **The player's RV never moves.** Stood inside the motorhome box it holds the place nearest it and the
    field parks around it; stood outside, the lot fills every place and their rig is simply elsewhere.
  - A garages area stands on its own: it no longer needs the motorhome lot to have laid out a line first.
  - Covered by `Assets/Tests/Editor/PaddockLotAreaTests.cs` (8 EditMode tests).
- `Draftmaster > Paddock > Preview Motorhome Lot` / `Clear Motorhome Lot Preview` — spawns actual RV
  bodies for the un-authored path, anchored on the player's RV (preview objects are `DontSave`, so they
  never hit the scene file). The preview draws the motorhomes only and does **not** know about
  `PaddockLotArea` — with an area authored, the area's own gizmo is what to trust.
- **Popup garages** (`PopupGarageLot`, `PopupGarageRig`, `PopupGarageInterior`) — one team garage per entry,
  parked in lines *behind* the motorhome lot, each a rig with a canopy pitched off its door side and the
  car sat under it. `DriverMotorhomeLot` builds the block once its own row exists (switch it off with
  `buildPopupGarages`), so it inherits the player's RV rotation and the same line direction — the paddock
  reads as tarmac → motorhomes → garages walked through in order. Knobs live on the `PopupGarageLot`
  object at play time: `gapFromMotorhomes`, `lineGap`, `rowGap`, `maxPerRow`, the canopy size, and
  `parkCarsUnderCanopy` — but a `Garages` **Paddock Lot Area** in the track package overrides the
  placement ones and is the way to author it. It brings its own `PaddockBoundary` pocket, overlapping the
  motorhome lot's, so the player can walk straight in.
  - **The car is at the garage whenever it isn't somewhere else.** A driver with a live car in the scene
    (out on track, sat in its pit box) gets an empty canopy; between sessions nothing is spawned on track,
    so every canopy has its bodywork under it.
  - **Walking in blacks the world out**, exactly like the player's motorhome — one opaque quad in front of
    everything, the room drawn in front of that, the player pulled in front of the room (see `RVInterior`
    for the long version). Inside is a meeting table with seats round it, a setup board in the team's
    colours and a bench. Rooms are generated the first time the player comes within
    `interiorBuildRange` (25 m), so forty of them cost nothing until they're walked up to.
- `Tools > Draftmaster > Build Team Garage Scene` — rebuilds `GarageContent` in the open TeamGarage scene:
  floor, team car, the three crew stations, the desk **laptop** (opens the garage sheet) and the **EXIT**
  door (back on the road when you came from the travel map). A re-run wipes hand edits under that root,
  so run it first, then tweak. The paint shop lives under its own `PaintShop` root, which a rebuild leaves
  alone; `Draftmaster > Team HQ > Install Paint Shop In Open Scene` re-adds the TeamCarDisplay to the new car.

### Naming a place

**Places are announced, never lettered.** A location the player walks up to introduces itself on the title
card in the upper middle of the screen — the same card the track name arrives on and the same one an
objective banner uses — and fades after a few seconds. Put a `LocationTitle` on whatever the place is built
under (`title`, optional `subtitle`, `radius`, `forgetRadius`, `minRepeatSeconds`, `onceOnly`), or call
`LocationTitle.Attach(go, "FAN ZONE", 13f, "Signing sessions")` from the builder that makes it. It waits for
whatever is already on the card to finish before it speaks, and re-arms only once the player has walked back
out past `forgetRadius`.

Do **not** float a `TextMesh` with the place's name over it — that reads as a label stuck to the scene.
World text is for signage a real circuit would have (a board, a hoarding, a braking marker):
`PaddockProps.Sign` is for that and says so.

## 17b. The demo's opening: waking up, and being told the day

The demo opens on a **black screen with an alarm clock going off**, then fades in on the driver getting up
in their motorhome. It is `WakeUpSequence`, played by `PitLaneStart` and tuned on its inspector under
**Wake Up**: `wakeUpInRV`, the alarm clip (empty = a synthesised placeholder), how long it rings in the
dark, the fade, the getting-up beat, plus `lyingDownSprite` and `getUpTrigger` for when the real art lands —
with neither, the body is laid on its side and stood back up, which is the placeholder. Any key hits the
clock and brings the picture up early. It plays on the first morning of a weekend only (`weekend.wokeup`),
not on the reloads that practice, qualifying and the race are made of.

**You wake up with nothing booked.** The weekend normally books the next thing on the sheet by itself, but
the first obligation of a weekend is handed over by a person: the team liaison waiting outside the
motorhome door. Until she has said it, `WeekendAppointment` is empty and the objective strip is blank —
`WeekendBriefing` is the rule, `WeekendDirector.BookNextUp` asks it, and the flag that says who does the
handing over is **`givesTheDaysObjective` on a `PlacedNPC`** (on the liaison by default; NPC Director,
Interaction section). Tick it on somebody else and the day is theirs to give; tick it on nobody and the
weekend books for itself as it used to. If nothing in the cast claims it, `PitLaneStart` says so the moment
the cast is up and the booking happens immediately — the empty strip is never a dead end.

**Moving the liaison** (or anyone else in the every-track cast): **Install Core Cast** first — until then
she is built from code at play time and there is nothing in the scene to click (§6a). Once she is a marker,
she stands off the motorhome door rather than at a world position: `anchor = RVDoor`, `anchorAlong` metres
out from it, `anchorLateral` metres to one side, `triggerOffset`/`triggerRadius` where stepping out sets her
off, `stopDistance` how close she walks before she speaks. Her lines still come off the live sheet —
`linesFromTheWeekendSheet` re-reads them when she appears — so a placed marker never goes stale. Keep her
anchored to the door in the shared `RaceScene` and she works at all 38 tracks; to put her on an exact spot
instead, set `anchor = Here` and author the marker **in that track's package**
(`Draftmaster > Tracks > Edit Selected Package`, or `Draftmaster > NPCs > Move Selected NPC Into Track
Package`) — a hand-placed position only means anything at one circuit.

**The phone's first bleep.** Walking to the briefing, 250 m short of the pit box, the crew chief texts
"where are you?", the driver is stopped, and a `P — Check your phone` hint stays up until the phone is
opened; `LEFT SHIFT — Hold to run` follows once it is put away (`ChiefCheckInBeat`, rules in
`ChiefCheckIn`). The phone owns that stop (`PhoneUI.Summon`), which is why P still opens it. To see it without the walk: **`Draftmaster > Demo > Send The Crew Chief's 'Where
Are You' Text`** in play mode.

Re-arm all three beats (alarm, liaison, the chief's text — plus the phone and run hints) for another run with **`Draftmaster > Demo >
Re-arm The Opening (alarm + liaison)`** (it also puts the three days back to Friday morning, since testing
the opening walks the clock on, and empties MESSAGES). If the
liaison herself does not turn up, her appearance flag has been used: `Draftmaster > NPCs > Clear Appearance
Flags`. `Draftmaster > Debug > RV Cutscene > Report State` prints which of the gates said no.

## 18. Change what a race weekend looks like

`F10` in play mode is the timetable, but the weekend leads itself: the team liaison meets the player
outside the motorhome and hands them the day, the objective marker points at it, and finishing one books
the next. **Committing to something books it rather than running it** — the sheet
closes, a marker and a strip name the place and the distance, and the obligation happens when the player
walks up to whoever is waiting there (`T` travels you if you would rather not walk). To change it:

- **Lay a whole weekend out by hand** — `Draftmaster > Weekend > Plan Editor` (`Ctrl+Shift+E`). Writes
  `Assets/Resources/Weekends/<Track>.<Series>.json`: six half-days, whatever you put in them. A track+series
  with a plan file uses ONLY that file and the generated schedule below does not run for it. This is the
  way to author a round; the C# builders are the fallback for tracks nobody has got to yet.
- **Say where something happens at a track** — make a GameObject in the track package and name it
  `PitBox_Marker` (also `Motorhome_`, `DriversRoom_`, `SigningFence_`, `SponsorSuite_`, `IntroStage_`,
  `Grandstand_`). Give it a collider and **its shape is the perimeter the booking starts inside**. Authored
  markers become venue anchors before anything is generated, so that venue is never worked out from the pit
  lane — which is what used to drop a marker on the fence line.
- **Send one booking somewhere specific** — the `Marker Location` field on a booking names the object, so
  `"markerLocation": "Podium_Marker"` sends that one photo shoot to the podium while the rest go to
  hospitality.
- **A venue the player cannot walk to** — give its marker a child called `Seat` (or set `teleportTo`). The
  marker goes where they CAN reach, the child goes where the thing happens, and the marker becomes a gate
  that wipes them across. This is how the grandstands work at a road course.
  `Draftmaster > Weekend > Check Markers In Open Scene` reports the rest.
- **Move a session** (generated tracks) — `WeekendTimetable.PracticeTime / QualifyingTime / RaceTime`.
  Everything else keys off these: the drivers meeting is two hours before your race and intros thirty
  minutes before it, wherever that lands.
- **Add or move an obligation** (generated tracks) — `WeekendTimetable.BuildObligations`. Deliberate clashes
  are the point.
- **Move where something happens** — `WeekendVenues.For` maps each `ActivityKind` to a place; the sheet's
  location column is generated from it, so the two can't disagree.
- **Rewrite what somebody says** — `Core/Conversations/` (`TeamMeetingContent`, `CeremonyContent`,
  `SponsorContent`, `SigningContent`). A beat is a speaker, a line and its answers; each answer carries
  what it is worth. `PressConferenceContent.Pool` still owns the press questions.
- **Rotate a weekend feature** — `WeekendTimetable.AddFeature`, one seeded roll per weekend.
- **Retune the meters** — `WeekendLedger.Apply` and the per-answer values in the conversation content.
  Nothing else touches them.
- **Change who meets the player at the RV** — `PlacedNPCDefaults.CreateLiaison` (the team liaison, who
  names the next booking) and `CreateEngineer` (who meets them instead when the next thing is their own
  session). Both are `PlacedNPC` walk-up beats triggered by stepping out of the motorhome.
- **Move a venue in the world** — `WeekendVenueSites` builds them all off the paddock rectangle; a track
  package can override any one by authoring its own `WeekendVenueAnchor`, which the builder leaves alone.

Rules live in the `Draftmaster.Weekend` assembly and are covered by `WeekendTimetableTests`,
`WeekendActivityContentTests`, `WeekendVenueTests` and `WeekendPlanTests` (EditMode); the paddock the weekend is played in is
covered by `WeekendVenuePresenceTests` (PlayMode — venues exist, hosts are stood at them, the room has a
chair per driver, and booking → objective → walk → talk actually connects). Full guide:
`Docs/Race-Weekend.md`.

---

# Play-mode keys

Pad column uses Xbox names; a PlayStation pad gets its own (A = Cross, B = Circle, X = Square, Y = Triangle,
LB/RB = L1/R1, View = Create, Menu = Options). The pad buttons live in `Draftmaster.Controls.PadBindings`,
and `PadBindingsTests` fails if two shortcuts land on one button in the same context without saying why.
"Car" / "foot" is which context the pad button answers in — the d-pad means different things in each.

| Key | Pad | Panel |
| --- | --- | --- |
| `Esc` | Menu (B closes) | Pause menu (closes the phone first if it's up). On a pad the d-pad moves a cursor and A presses the row |
| `E` / `Space` | A | Interact / talk / advance a line (foot) |
| `Left Shift` | LB (hold) | Run (foot) |
| `P` | View | Phone — on foot only: Schedule, Tasks, Notes, SoBuzz, Messages, Stats (Points + DrivR form guide; ←/→ or LB/RB swaps tab). B backs out |
| `P` | Y | Call a tow when stranded on track (car) |
| `P` | Y | PIT: book a stop (or call off the one booked) in a race, off pit road — same as the PIT button; the tow has the key while one is on offer (car) |
| `T` | Y | Travel to whatever the weekend has you booked in for (foot, only while an appointment is up) |
| `Q` | D-pad up | Bring the objective strip back (foot) |
| click the board's header | RB (hold) | Expand the running-order board to the full field (Tab no longer does — it is Auto) |
| `F1` | D-pad down | Lap timing readout (car) |
| `F2` | D-pad up | Running-order board (car; in practice/qualifying it ranks on best lap) |
| `F3` | LB | TEAM box — mid-race car switch (car) |
| `F4` | D-pad right | Rivalry standings (car) |
| `F5` | — | Driver dossier (dev) |
| `F6` | D-pad left | Tyre temp/wear (car) **and** sponsor board **and** the UI-kit showcase (clash; the last two are dev, keyboard only) |
| `F7` | — | Player telemetry (dev) |
| `F8` | — | Formation-lap diagnostics — gap / closing speed / state per car (dev) |
| `F9` | — | Handling tuner **and** travel-map dev hotkey (clash, dev) |
| `F10` | D-pad down | Race weekend schedule — the three-day timetable (pad opens it on foot; inside it the d-pad selects, A books, B closes) |
| `F11` | X | Live timing for the session you are watching from a grandstand |
| `E` | Y | Get up out of a grandstand seat |
| `C` | X | Crew chief mode — same as the headset button in the bottom-right corner of the HUD. A driving player gets the car back at once when it comes off; behind the safety car (pace lap, caution) the AI keeps it until a pedal tap, so the skip stays on offer |
| `1` – `4` | A (next screen) | Crew chief only: his Fuel / Tyres / Pace / Damage screens — or tap the console in the pit box. The mouse wheel, a drag or the left stick scrolls the field |
| `F` | — (FUEL MAN on the chief's button stack) | Fuel man — race only, car on Auto. Walk the pit box; when the car stops a gold marker comes up at its left rear: stand on it and fuel flows (watch the HUD fuel bar). `E` / Space / A pulls the can — how long it was in is how much fuel the car gets; the car waits for it (20 s if you never connect, then leaves dry). CALL IN books the stop, CHIEF swaps back to the headset, `F` again goes back the way you came (`PitFuelMan`, `Draftmaster.Sim.FuelHose`) |
| `,` / `.` | D-pad left / right | Crew chief only: point the camera at the previous / next car in the running order; past either end it comes back to the chief. The chief stands still while the camera is away |
| `B` | B | Broadcast mode (your race only; pad: from the seat only) — same as the TV button left of the headset: the camera cuts between cars on its own (battles first, the leader often), jumps to any big hit, every fourth cut plants the camera at a fixed spot up the road so the cars fly past it (`tracksideEvery`), and a TV ticker runs along the top (flag-coloured LAP plate, race clock, running order with gaps). A driving player is put on Auto and gets the car back on a pedal tap when it ends. Nothing of the player's own car is on screen: no rev counter, no wheel or pedals, no AUTO or PIT button. Under a full-course caution, once the wreck that brought it out is recorded (5 s after the flag), the wreck replays on a loop — full speed, then slow motion — with a REPLAY plate, until the green; each pass follows the next car: the one that started it, then up to three more of the worst hit (damage taken plus hardest hit, `ReplayCast`), then round again (`WreckReplayRecorder` / `WreckReplayPlayer`, rules in `Draftmaster.Sim.WreckReplayTape`: stand-in cars, the live field keeps running unseen). A team-mate going out of the race (broken down, or stuck and retired) is replayed the same way for about a minute, following them, with or without a caution (`WreckReplayRecorder.RetireClip`, `retireReplaySeconds`); a caution's wreck comes first. While either replay is there to see, watching or not, the TV button has the prompts' gold frame, gently pulsing. `BroadcastController`, rules in `Draftmaster.Sim.BroadcastShots` |
| `Tab` | A | Drive / Auto toggle — AI drives your car, camera stays on it; watch other cars as crew chief (pad: from the seat only) |
| `A` `D` / `←` `→` | Left stick | **Lanes, on Auto** (Draftmaster 2's scheme; no setting since 2026-12-18 — Auto is the lanes, Manual is steering): with Auto on from the seat each press moves the car one lane — inside / middle (ideal) / outside on ovals, left / middle / right of the racing line on road courses, the pack grooves at the plate tracks. The lane shows over AUTO (PC) or in the lane row (phone), on a plate that fades out left and right so it does not look like a button. Auto off (V / the AUTO button, then tap a pedal), these steer; nothing puts a manual car on Auto. Not in an AI-only race being watched. `DriveModeController` → `AIRacingBehaviour.playerLane` / `SplineDriver.forcedOvalLane` |
| `L` | Y | Pit limiter (car) |
| `N` | View | Skip the pace lap — only on Auto during the formation lap: fast-forwards (`FormationSkip`, 8x) until the field is closing up and the green is 15 s off (`stopBeforeGreenSeconds`), then back to normal speed. Under a full-course caution the same skip ("Skip the caution") appears once the safety car has picked up the leader and the player has crossed the start/finish line since the flag, and runs to the same point before the restart. Both stay on offer while Auto is off but the AI still waits for the pedal tap (back from the broadcast, or out of a PIT stop), and the caution one through a swap into a teammate (`CautionLineCrossing`). The caution one is not offered in broadcast mode, and switching to the broadcast stops either one if it is running. Press again to stop; taking the wheel stops it too. Also a tappable prompt along the bottom |

Prompts follow the device touched last, not the one plugged in: world-space keycaps (`InputPromptGlyph`),
the bottom-of-screen hint plate and every panel's key tab swap to the pad's button icon
(`Assets/Resources/UI/Prompts/pad_{xbox|ps}_*.png`, Kenney input prompts) and back again.

Free: `F12`.

## Which camera you drive from

The pause menu's **View** row picks the view, and tapping it flips between the two. **Landscape** (the
default) is the fixed camera the game has always had: square with the world, north up the screen, the car
turning underneath it. **Portrait** is the swing camera (`CameraViewMode.Swinging`, and a phone stands
upright for it) — a chase camera — the whole picture rolls until the car's nose points up the screen, on a spring that trails the
heading through a corner and swings a little past it on the way out, so it reads as being dragged round
behind the car rather than bolted to it. Switching either way eases rather than snaps, so it can be tried
mid-race, and the choice is a setting (`CameraMode` in PlayerPrefs, kept across a demo reset).

Tuning lives on the race camera's `DrivingCameraFeel`, under *Swing camera*: `swingResponseHz` (how
eagerly it chases), `swingDamping` (under 1 is what produces the overshoot), `swingMaxDegPerSecond` (caps
how fast the world is allowed to turn in a spin) and `swingHoldBelowMph` (a crawling car's heading is
noise, so the view holds). Those are new fields, so they read their code defaults until `RaceScene` is
saved — after that the scene's values win, like the rest of the feel. The maths is
`Draftmaster.Sim.CameraSwing`, covered by `Assets/Tests/Editor/CameraSwingTests.cs`.

## On a phone or tablet (Android)

**On-screen driving** (`TouchDriveControls`, rules in `Draftmaster.Controls.TouchDrive`): a steering wheel
under the left thumb, brake and gas under the right, and a pause button at the top centre. The wheel
(`Resources/UI/steering-wheel.png`) is fixed in the bottom-left corner with only its top ~60% on screen: the
thumb turns it about its hub from wherever it landed, 45° either way is full lock, a thumb on the hub holds the
lock, and letting go centres it. The
pause menu's **Steer buttons** toggle (touch devices only, saved in PlayerPrefs `TouchSteerButtons`, **on by default**) swaps the
wheel for pedal-sized `<` and `>` buttons in the same corner — turn it off for the wheel; slide between them, both held cancel. A thumb that
lands on the left side, below the top quarter, steers; anywhere else it presses whichever pedal it is over. The controls show only when all of these hold: on a touch device, in your own car,
nothing modal open, and the pad not the last device touched. Picking up a pad hides them; touching the screen
brings them back. In a one-off race with the car's controls off (towed in, held and repaired) the pause button stays up on
its own, since there is no driver on foot to carry one. Held landscape, the crew chief headset, the broadcast TV
and the team swap buttons stand along the foot of the screen just left of the rev counter (`IronOvalRaceHUD.LandscapeButtonRow`),
wrapping into a second row where the screen is short of room. The phone's back
gesture arrives as `Esc`, so it pauses. The pause menu's rows can be tapped. Everything else in the car
(panels, limiter, tow, crew chief key) needs a pad. On foot there are no touch controls. To try it without a
phone, use Window > General > Device Simulator and click with the mouse.

On **Auto** the brake reads **LIFT** (S / Down, LT on a pad): held, it takes the car off the gas and never brakes, to save
fuel and cool the engine while Auto goes on steering and racing (`DriveModeController.UpdateLift`,
`SplineInputDriver.playerLift`). The gas stays faded.

**A pad paired with the phone** drives exactly as on a PC: an Xbox pad comes up as `XboxOneGamepadAndroid`,
a PlayStation pad as `DualShock4GamepadAndroid` (PlayStation icons), and anything else as a generic
`AndroidGamepad`. All of them feed `Gamepad.current`, and the table above applies unchanged. Android turns
an unclaimed B press into a Back key, which would arrive as a second `Esc`. `PadKeyEchoFilter`, switched on
by `InputDeviceWatcher` on Android only, drops any keyboard press within 0.2 s of a pad button press. Without
it, B would close the pause menu and open it again, and in the car it would pause the game. Covered by
`AndroidPadTests` / `TouchDriveTests`.

---

# Menu reference

### `Draftmaster > Tracks`
| Item | Does |
| --- | --- |
| Track Builder Window | The main authoring window: Generate Layout / Build Package / Dress / Race, per calendar row |
| Create Starter Layouts (Daytona + Martinsville) | Seeds the two example tracks |
| Dress Selected Package · Dress All Undressed Packages | Generate ground, walls, grandstands, paddock from the spline |
| Scenery > Scatter Scenery (Open or Selected Package) · Clear Scenery · Scatter Scenery On Every Package | Fill the open grass with fans' RVs, spectators, greenery from `Resources/Tracks/SceneryPalette` |
| Scenery > Create Default Scenery Palette | Writes the palette with its default rows if it's missing |
| Edit Selected Package (Prefab Mode) · In Context (Race Scene) | Open a package for editing |
| Preview Selected Package In Scene · Clear Package Previews From Scene | Drop a track into the race scene so geometry anchors resolve |
| Select Track For Next Race... | Dropdown of every built track, grouped by type, ticked on the current one. Sets `TrackSelection` |
| Build All Calendar Tracks | Layout + package + dressing for all 37 generated venues (Watkins Glen is skipped) |
| Rebuild All Calendar Tracks (replace packages) | As above, but throws the package prefabs away first |
| Report Track Dimensions | Published length, width, banking and confidence for all 38 venues |
| Report Current Selection | Which track the next race builds, and why — prefs, travel-map fallback, resolved id |
| Clear Package Previews From Scene | Optional now — saving `RaceScene` does the same. Applies hand edits on any track in the scene to its package, then removes the track |
| Report Calendar Coverage | What's built vs catalogue-only |
| Reference > Open Aerial Overlay For Selected Track | New unsaved scene: the package at the origin with its real aerial lined up on top (needs `python -I Tools/track_reference.py <id>` first). `Docs/Track-Reference.md` |
| Reference > Toggle Aerial Over Or Under The Track | Translucent on top (for lining up) or opaque under the road |
| Reference > Open Report For Selected Track | Opens `Tools/TrackReference/<id>/report.md` and the overview image |
| Texas > Author Texas (Real Layout) | Dresses FortWorth after the real track (stands, landmarks, paved infield, road course, Watkins Glen paddock). Geometry, walls and lines untouched. Safe to re-run |
| Texas > Report Layout Over Aerial (Temp png) | `Temp/texas_layout.png`: the package drawn over the calibrated aerial, plus a text dump |
| Texas > Capture Rendered Preview (Temp png) | `Temp/texas_preview_*.png`: the package as the game draws it, from a preview scene (nothing opened or saved) |
| Texas > Clear Orphaned Scenery Art In Open Scenes | Removes stray `SceneryArt` left at the root of a FortWorth preview after a re-author (Author runs it too) |

### `Draftmaster > Build`
| Item | Does |
| --- | --- |
| After Task: Bump Version + Patch / Build And Run On Phone | Tokenmaxxer's phone deploy (`PhoneDeploy`): development APK to the HONOR over wireless adb |
| Build Play Store Bundle (Release .aab) | Release App Bundle at the current version, then the settings go back to a development APK |
| **Build + Upload To Play Internal Testing** | Asks Play for its highest version code and bumps past it, builds the release `.aab` (Development Build off), puts the settings back to a development APK, then uploads to the internal testing track in the background and commits. Setup: `Docs/Play-Internal-Testing.md` |
| Upload Last Bundle To Play Internal Testing | Only the upload, for one that failed after a good build |
| Check Play Upload Setup | Signs in with the service account and logs what each track holds. Changes nothing |

### `Draftmaster > AI`
| Item | Does |
| --- | --- |
| **Watch AI-Only Race…** | Pick track, series and field size, then Start: enters play mode straight into `RaceScene` as a one-off race with the player car on Auto (no setup sheet, formation starts itself). In play: `,` `.` cycle the camera through the running order, `[` `]` game speed 0.25x–4x, `Tab` takes the player car back. The career's track / series / session-live prefs are snapshotted and restored when play stops (`AIOnlyRaceMenu` + `AIOnlyRaceWatch`, editor-only) |
| Watch AI-Only Race (Last Settings) | The same race again without the window |
| Train Racing Line (Selected Track) | One more session for the selected `TrackInfoV2`, picking up its stored line. Writes `Resources/RacingLines/<id>.json` |
| **Train Racing Lines (Another Session)** | **The one to keep clicking.** Anything missing or trained by an older optimiser first, then whichever line has had the least practice. About 3 minutes a click; six clicks covers the calendar |
| Train Racing Lines (Missing Only) | Only tracks with no line, a line that no longer matches its geometry, or one from an older trainer. Resumable |
| Retrain Every Racing Line (From Scratch) | Throws the stored lines away and starts every track from the authored line. Slow, and only needed to measure what a change to the optimiser is worth |
| Report Trained Racing Lines | Per track: the authored baseline, where the line is now, the gain, how many sessions and how many laps |

> The AI's ideal line is trained, not authored: `RacingLineTrainer` drives a simulated lap tens of thousands
> of times and keeps whatever came out quicker. `SplineDriver` picks the result up automatically and skips
> its minimum-curvature relaxation when it does. A line whose stored lap length no longer matches the
> geometry is ignored, so a regenerated track quietly falls back to the authored line until you retrain.
>
> Training is cumulative — each session starts from the line the last one found, so *Another Session* really
> is another practice session and not a repeat of the first. Clicking it during a lull is always safe: it
> can only keep a change that made the lap quicker, and it always stops on a completed track. Full
> explanation in `Docs/Tracks.md` → *Training the racing line*.

### `Draftmaster > NPCs`
Director (**Ctrl+Shift+N**) · Add Placed NPC · Install Default Pit Cast (greeter + chief) ·
Move Selected NPC Into Track Package · Dialogue Pool (Global) ·
Dialogue Pool (Selected Track) · Seed Global Dialogue Pool From Built-Ins · Clear Appearance Flags ·
Clear Career Path Choice.

> `Clear Appearance Flags` is the one to remember: a once-per-weekend / once-ever beat writes a PlayerPrefs
> flag when it plays, and you can't see it again until that's wiped.

### `Draftmaster > Art`
Set Up / Verify Iron Oval Kit · Set Up / Verify Pixel UI Kit · Build Iron Oval Showcase Scene ·
Restyle Scene Canvas UI · Restyle UI Prefabs · Apply Pixel Standard to Open Scene ·
Rebuild Track Generators · Retarget World Sprites to Pixel Standard · Audit Pixel Scale ·
Report Sprite Scale Compensation · Report Surface Material Usage · Dump Pixel Font Atlas ·
Preview / Clear Dialogue Bubble.

### `Draftmaster > Master Draft`
Build Master Draft Scene (safe to re-run — nothing hand-authored in it) · Reveal Offline Profile File ·
Delete Offline Profile (next visit starts from a fresh Starter Pack). `Docs/Master-Draft.md`.

### `Draftmaster > UI`
Build Demo UI Prefabs · Build Car Setup Panel Prefab · Build Control Hint Prefab ·
Add Pit Limiter Chip To Speedometer · Build Speech Box Texture (+ Force Rebuild) ·
Build Single Race Scene · Build Race Flow Fonts (Pixelify Bold 30 for SINGLE RACE's series codes) ·
Build Options Scene · Add SINGLE RACE Row To Title Screen ·
Add MASTER DRAFT Row To Title Screen (wires it to the Master Draft scene) ·
Wire MULTIPLAYER Row To Co-op Join · Wire OPTIONS Row To Options Screen ·
Rename CONTINUE Row To CAREER · Set Up Demo Rows On Title Screen.

### `Draftmaster > UI`
Retarget Fonts In Prefabs (points every authored TMP/legacy label at the theme's faces and snaps its size
onto that face's pixel cell) · Retarget Fonts In Open Scenes (same, for whatever scenes are open — leaves
them dirty for you to check and save).

### `Draftmaster > Demo`
Preview Demo Menu (checked toggle — forces the demo title menu in the editor and development builds) ·
Build Is Demo (checked toggle — the `DRAFTMASTER_DEMO` define on the active build target, which is what
actually ships) · Wipe Career Save (back to day one; in the game, OPTIONS > CAREER > RESTART DEMO).
Add or re-flag the rows themselves with `Draftmaster > UI > Set Up Demo Rows On Title Screen`.

### `Draftmaster > Sponsors`
Generate Placeholder Decals · Create Car Sponsor Layout · Preview Slots On Livery · Preview Sponsored Car.

### `Draftmaster > RV Interior` · `Travel Map` · `Paddock` · `Fights` · `Debug`
Build + Force Rebuild pairs (see recipes) · motorhome lot preview · Clear Seeded Test Rivalries ·
Reset ALL Driver Relationships · Show Pit Boxes · Log Pit Box Lines · Log Pit Fit ·
RV Cutscene > Teleport Player Outside Door / Onto Trigger, Start NPC Conversation, Report State
(play-mode stand-ins for walking the player, since MCP can't move objects during play).

### `Draftmaster > Scene`
Tidy Hierarchy Into Groups (files the open scene's root objects into the same buckets play mode uses —
undoable, save the scene to keep it) · Flatten Hierarchy Groups (undoes it, returning everything to the root).

### `Tools`
`Tools > Track >` Add Missing Finish Line Strips · Add Missing Pit Exit Lines · Rebuild Track Environment ·
Normalise Racing Line Sides.
`Tools > Draftmaster >` Build Team Garage Scene · Bake Paddock Surface · Migrate Strip Distances.

### `GameObject > Draftmaster`
Player Spawn Point · Paddock Boundary. Plus `GameObject > 2D Object > Layered NPC (Paper Doll)`.

### `Window > Draftmaster`
Driver Database.

### `Assets > Create`
| Menu | Asset |
| --- | --- |
| Racetrack > Track Info V2 | Track geometry (spline system) |
| Racetrack > Track Environment | Walls, tire walls, strips, barrier gaps |
| Racetrack > Tyre Wall Style | Look and softness of every tire wall (one exists: `Resources/Track/TyreWallStyle`) |
| Racetrack > New Track | Legacy `TrackInfo` (scrolling system) |
| Vehicle > New Vehicle | `VehicleInfo` |
| Quests > Quest | `QuestInfo` |
| Draftmaster > Dialogue Pool | Crowd lines |
| Draftmaster > Car Sponsor Layout | Decal panel rects |
| Draftmaster > Pixel UI Theme | UI theme |
| NPC > Part Library | Paper-doll parts |
| Sounds > Engine Sound Set · Sounds > Clips · Commentary > Lines | Audio |

---

# Tire walls

One straight row of tires per wall, half a car thick, drawn by hand. Solid like a barrier and it never moves; a car
sinks 20 cm in and leaves a dent (40 cm at most, so it can't open a gap). Dents last until the track is built again.

1. `Draftmaster > Tracks > Edit Selected Package In Context (Race Scene)` and select the object with the
   **Track Environment Builder**.
2. **Tire Walls > Draw Tire Wall**, then click one end and the other in the Scene view. `Esc` stops.
3. **Edit** on a wall, then drag either end. An end snaps to the end of another tire wall, to carry on round a bend.
4. Save the project: the lines live in the track's `<id>Environment.asset`, as hand-drawn barriers do.

The art is `Assets/Textures/Environment/tyrewall.png`, one tile seen from above that repeats left to right. Draw it
16 px tall for the project's pixel size; any size is fitted to the wall. Thickness, softness and dent depth are on
`Resources/Track/TyreWallStyle`.

---

# Gotchas

- **A `PlayerPrefs` read is slow on Android** (a call into Java each time). Anything asked every frame, or by every car
  every physics step, reads through `Draftmaster.Weekend.FramePrefs`, and whoever writes the key calls
  `FramePrefs.Invalidate()`. Three such reads were 30% of the phone's main thread at Daytona (2026-12-27). The same goes
  for `FindFirstObjectByType` in an `Update`.
- **Cars are drawn between physics steps** (`CarRenderPose`): from `LateUpdate` on, a car's transform is where it is drawn,
  up to 20 ms behind where it is. `FixedUpdate` and `Update` always see the true one. Put game logic there, not in
  `LateUpdate`. `CarRenderPose.On = false` turns it off to compare.

- **"Force Rebuild" items destroy hand edits.** The plain `Build …` items refuse to overwrite on purpose.
- **A modal that survives a scene load takes the clock with it.** `WeekendModal` zeroes `Time.timeScale`
  while a weekend panel is up, and those panels are `DontDestroyOnLoad` — so anything that leaves the scene
  while one is open hands the next scene a frozen game (`Update` still runs, so menus respond; nothing
  physical moves). `WeekendDirector.OnSceneLoaded` closes the schedule and calls `WeekendModal.Reset()` on
  every non-additive load. Any NEW panel that freezes the world must be closed on scene change the same way.
- **Nobody speaks without asking.** Every `SpeechBubble.Speak` goes through `SpeechDirector`: one bubble is
  on screen at a time, ambient chatter is dropped rather than queued when anything else is talking, a
  cutscene outranks a conversation, and two conversations take turns. Pass the priority
  (`Draftmaster.Sim.SpeechPriority`) when adding a new speaker, and pass `owner` for a two-hander so the
  player's reply is not queued behind the line it answers. Rules: `Assets/Scripts/Sim/SpeechQueue.cs`.
- **The speaker's name is on a plate of its own.** It is the dialogue box's own window sprite (the kit's
  cream-bordered blue frame) stretched to the name, hung off the box's top-left corner so the two line up
  down the side, with the gold display face and its ink shadow on top. Both plates come from
  `SpeechBubble.BuildPlate`, so a restyle cannot reach one and miss the other; `namePlatePadding` is how
  much frame shows around the letters.
- **Bubbles clamp themselves into the view.** A speaker at the edge of the frame would otherwise put half
  its box off screen. `SpeechBubble.KeepOnScreen` prefers above the head, then below, then slides along the
  edge — so never assume the box is directly over the speaker.
- **A generated screen's buttons are dead unless the binder wires them in `Start`.** `onClick.AddListener`
  at build time is a runtime listener and is not serialised into the saved scene — see
  `GarageScreenUI.WireButtons`. `NavigationFlowTests` fails on any button whose `onClick` calls nothing.
- **Geometry-anchored NPCs need a track in the scene** — preview a package, or author inside the package's
  own Prefab Mode stage.
- **The race scene has no road.** Manager fields pointing at a `TrackBuilder` are filled at load
  (`BindSceneReferences` only fills nulls); serialise a road into the scene and no package can ever load.
- **Road courses are hand-authored.** The oval generator refuses them.
- **Scenes and prefabs are binary-serialised.** Text search won't find a GUID inside one — use the Unity
  MCP tools or the editor.
- **Editing the seeded roster or calendar needs `DatabaseManager.SchemaVersion` bumped**, or the old table
  survives.
- **`F6` drives three panels and `F9` two** (see the key table). Only `F12` is still free — a new panel
  should take it.
- **The UI is one typeface (VT323) and sizes follow the face, not the role.** A bitmap face is drawn for
  one pixel cell — VT323 16, Silkscreen 8, Pixelify Sans 20 — and rendering off whole multiples of it goes
  soft. `IronOvalUI.Snap` and `PixelGUI`'s `LineH` / `DataLineH` exist so layouts re-flow when the theme's
  faces change; lay text rows out with those rather than literals. Changing a theme font slot is therefore
  safe, but a screen authored at the old cell may need its row pitch re-checked. Authored labels hold a
  direct font reference — `Draftmaster > UI > Retarget Fonts …` is what moves them.
- **The runtime hierarchy is grouped, so root paths change in play mode.** `RuntimeHierarchyOrganizer`
  files every root object under `UI`, `Particles`, `Environment`, `Vehicles`, `Characters`, `Directors`,
  `Cameras`, `Lighting`, `Audio`, `Markers` or `Misc` — empty parents at the origin, identity scale, world
  pose preserved. `GameObject.Find("Name")` is unaffected; a hard-coded `"/Name/Child"` path is not.
  Spawning something that should be filed instantly? Call `RuntimeHierarchy.Adopt(go, HierarchyGroup.X)`.
  Something that must stay at the root? Add a `HierarchyIgnore` component. Whole thing off?
  `RuntimeHierarchy.Enabled = false` before the scene loads. DontDestroyOnLoad objects and Netcode
  `NetworkObject`s are left alone by design.
- **Play mode pauses while the editor is unfocused**, so nothing driven by game time ticks while you work
  in another window.
