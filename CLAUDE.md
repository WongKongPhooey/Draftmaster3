# CLAUDE.md

Draftmaster3 is a 2D NASCAR-style racing game in Unity 6 (6000.4.3f1), URP. Open it in the
Editor — it is not built from the CLI. There is no CI; testing is Play Mode plus EditMode tests.

**`Docs/Editor-Handbook.md` is the index** — task-by-task click order for building content, the
full Draftmaster menu reference, the play-mode key map, and the standing gotchas. Start there.
It links the rest: `Docs/Tracks.md` (track pipeline), `Docs/Race-Weekend.md`,
`Docs/NPCs-and-Quests.md` (paper-doll characters, dialogue, quests),
`Docs/Track-Reference.md` (real-world reference + accuracy check for any venue),
`Docs/Rivalry-and-TeamSwitch.md`, `Docs/Sponsorship.md`, `Docs/AI-NR2003.md` (AI roadmap from NR2003),
`Docs/Master-Draft.md` (the card mode), `Docs/Overnight-Lanes.md` (parallel overnight work: worktree lanes,
headless compile/tests, satnav stop and paddock sidecar data).

**Compile and test without Unity**: `python ../Tokenmaxxer/unity_compile.py .` builds every assembly with
`dotnet` (~20 s); `dotnet test Tools/HeadlessTests -nologo` runs the engine-free rules tests.

## Hazards

- **`using UnityEditor` in runtime scripts** (RaceManager, VehicleLogic, EnvironmentObjectV2)
  breaks standalone builds. Wrap editor-only code in `#if UNITY_EDITOR`.
- **Scenes, prefabs and ScriptableObjects are binary-serialised.** grep cannot find GUIDs and a
  text edit corrupts them. Go through the Unity MCP tools.
- **Saving `RaceScene` puts track edits into the package and takes the track out of the scene.**
  `RaceSceneSplitter` applies whatever was hand-edited on a track instance (moved, changed, added
  objects/components) to `Resources/TrackPackages/<id>.prefab`, then removes it; closing an Edit In
  Context stage does the same. Nothing is kept back, so there is no apply-then-clear step. Builder output
  (meshes, children of TrackBuilder/TrackGround/Grandstand…) is not carried over. As a backstop,
  `TrackSceneLoader` swaps out a baked track that doesn't match the selection at runtime.
- **Never re-run a full scene builder for a small change** — builders overwrite hand edits.
- **`WatkinsGlen` is hand-measured off satellite imagery and is never regenerated.**

## Active system: spline-based tracks

- **TrackInfoV2** (`Assets/ScriptableObjects/`, instances in `Assets/Resources/Tracks/`) — a track
  as an ordered list of `TrackSegment`s (Straight or Turn) with length, angle, banking, width, plus
  an embedded `SegmentRacingLine` (ideal / leftmost / rightmost lateral offsets at entry/apex/exit).
- **TrackBuilder** — generates road mesh, edge lines and pit lane from a TrackInfoV2 at edit time.
  Centerline sampling via `SampleCenterline()` / `SampleAt(distance)`. Racing-line gizmo: yellow
  centerline, green ideal, blue leftmost, red rightmost.
- **SplineDriver** — AI/test driver walking the spline on a VehicleInfo's accel/decel/cornering
  curves. Looks ahead `brakingLookahead` metres to brake for slower segments, applies racing-line
  offset via `lineFactor` (-1 leftmost, 0 ideal, +1 rightmost), heading follows its actual path (no
  cosmetic lean).
- **AIDriverBinding** — binds a `Draftmaster.Data.Driver` row to a SplineDriver: Aggression skews
  `lineFactor`; Qualifying/Consistency set `paceMultiplier`.
- **GridSpawner** — instantiates N AI cars, waits on `DatabaseManager.IsReady`, pulls a shuffled
  driver pool, applies bindings.
- **DatabaseManager** (`Assets/Scripts/Database/`) — singleton over sqlite-net-pcl at
  `Application.persistentDataPath/draftmaster.db`. Seeds dummy drivers on first launch via
  `DummyDrivers.Build()`. Models in `Assets/Scripts/Database/Models/`, namespace `Draftmaster.Data`.

### Multi-track structure

A track is one string id (`Daytona`) shared by the `Tracks` table, the calendar, the travel map and
the assets. `TrackCatalog` resolves it to three things: a catalogue row, geometry at
`Resources/Tracks/<id>.asset`, and a content package at `Resources/TrackPackages/<id>.prefab`.
`TrackSceneLoader` drops the selected package (`TrackSelection`) into the shared race scene
(`Assets/Scenes/RaceScene.unity` — managers, no road, all `TrackBuilder` fields null) and binds it
to everything holding a `TrackBuilder` — so the race scene is authored once and the track is
content, rather than one scene per round. `TrackDressingFactory` generates each package's ground,
walls, grandstands and paddock from the spline, and never overwrites hand-authored pieces.

**All 38 venues on the Cup / National / Truck calendars are built.** Real published length, width
and banking live in `Draftmaster.Tracks.TrackDimensions`, which the catalogue seed and both
generators derive from. Ovals are solved from lap length by `OvalGeometry`; the ten road/street
circuits — plus Pocono, a triangle no oval formula closes — are authored corner by corner in
`RoadCourseLayouts` and solved by `RoadCourseGeometry`.
`Draftmaster > Tracks > Build All Calendar Tracks` rebuilds the lot. Full pipeline in `Docs/Tracks.md`.

## The race weekend

Six half-days (Fri/Sat/Sun, AM and PM) at one track shared by three championships — Trucks,
National and Cup. The player is entered in one: their practice/qualifying/race are drivable and hand
off to the race scene, the other two championships' sessions are watched from a grandstand, and the
rest is media, signing sessions, sponsor duties and the race-day ceremony, booked against a clock
where things clash.

**Obligations are places, not panels**: committing on the `F10` sheet books an appointment and points
an objective marker at it, and the thing itself happens in the paddock as a conversation with whoever
is waiting — crew chief at the pit box, engineer in your motorhome, official in the drivers' room,
fans through the fence, rep under the hospitality awning.

**The circuit belongs to whoever is running**: `WeekendTrackSessions` / `WeekendTrackState` read the
sheet's clock, so `GridSpawner` puts a field out only for a designated practice, qualifying or race —
the player's own (the full race scene) or another championship's (a cheap kinematic field they cannot
join — except a race watched from the grandstand, which runs the full dynamic model) — and nothing at all during meetings, media, signings and sponsor duties. The two championships
the player is not in run every round whether anybody watches; `SeasonChampionships` folds those
results into three points tables, gated so Sunday's result is not readable on Friday.

Code: `Assets/Scripts/Weekend/Core/` (asmdef `Draftmaster.Weekend`) holds the pure rules — timetable,
ledger, support-race sim, season championships, press bank, venue map, conversation content.
`Assets/Scripts/Weekend/` holds the runtime (director, schedule screen, `Venues/` builder + hosts).
Full guide: `Docs/Race-Weekend.md`.

## Master Draft (card mode)

The title's **MASTER DRAFT** row opens `Assets/Scenes/MasterDraft.unity`: a collectible-card mode (packs,
a team of driver / car / crew chief cards) whose Quick Race runs `RaceScene` in
`GameSession.Mode.MasterDraft` — a one-off race (`GameSession.IsOneOffRace`) where the car and crew chief
cards trim the player's car and pit stops (`MasterDraftRaceHost`). Action cards were removed 2026-11-20. Pure
rules in `Assets/Scripts/MasterDraft/Core/` (asmdef `Draftmaster.MasterDraft`), runtime in
`Assets/Scripts/MasterDraft/Runtime/`. Online is built but off (`MasterDraftOnline.Enabled`); offline the
profile is `persistentDataPath/masterdraft.json`, never the career DB. Full guide: `Docs/Master-Draft.md`.

## Scenes

- **`Assets/Scenes/`** — the live scenes, and what is in the build: `TitleScreen` (boot),
  `RaceScene` (the shared race scene), `GarageScreen`, `SingleRace`, `MasterDraft`, `DemoMenu`, `IronOvalShowcase`.
- **`Assets/Menus/TeamGarage.unity`** — the on-foot team factory hub (in the build).
- **`Assets/Tracks/`** — the pre-spline prototype scenes on the legacy scrolling system (Phoenix,
  Phoenix2D, PhoenixInfield, an old WatkinsGlen). Not in the build, not part of the spline system.
- The Draftmaster 2 scenes (`Assets/Levels/` racetracks, scenarios, account screens, and the old
  `Assets/Menus/` UI flow) and their DM2-only scripts and UI prefabs were deleted 2026-10-05 — they
  are in git history if ever needed. Only `Assets/Levels/Racetracks/Phoenix/` lighting data survives,
  because `Assets/Tracks/Phoenix*.unity` still bakes against it.

**`Assets/Scenes/RaceScene.unity` is the current development/test scene.** It holds no road — the
track arrives as a package. To edit track content (scenery, paddock, per-track NPCs), open
`RaceScene` and use `Draftmaster > Tracks > Edit Selected Package In Context (Race Scene)`; edits
land in the package, not the scene. The every-track NPC cast lives in `RaceScene`'s own `NPCs` root.
Phoenix is wired to the legacy scrolling system.

There is no `WatkinsGlen.unity` — it was deleted 2026-09-01 because a second scene with a road in it
both confused "which scene do I open" and could never load a package. Watkins Glen lives on as
`Resources/TrackPackages/WatkinsGlen.prefab` like every other venue.

### Demo flow

`TitleScreen` (build index 0) → `RaceScene` (builds whatever `TrackSelection` names), or
TitleScreen → **SingleRace** → RaceScene (pick track, series and driver, then RACE SETTINGS — team-mates, race only / with qualifying / full weekend (`SingleRaceWeekend`), race length as a share of the real distance and stages from 20% of it (`RaceLength`), and an AI-only difficulty, 50–100%, `RaceDifficulty` — `SingleRaceUI`, the only
in-game way to reach the other 37 venues), or TitleScreen → TeamGarage ("Team Factory"). The garage
sheet (`Assets/Scenes/GarageScreen.unity`) is **not** on the title menu — a `LaptopInteractable` in
the RV interior or the factory opens it, and `GarageScreenLoader` remembers which scene to return to.
`Esc > QUIT TO TITLE` in a race scene closes the loop. Asserted by
`Assets/Tests/Editor/TitleScreenWiringTests.cs`; diagram in `Docs/Editor-Handbook.md`.

## Legacy scrolling system (Phoenix scene)

The previous iteration: no 3D track geometry, the player car sits near screen centre and the
environment scrolls past via shader texture offsets (`_MotionOffset`) and transform positioning.
VehicleLogic + EnvironmentObjectV2 + RaceManager + EnvironmentManager + CameraManager, plus
InputManager and MovementOnFoot. Still live in the `Assets/Tracks/` prototype scenes, and is
still entangled with the live game (the TaylorEmerson on-foot prefab carries a disabled
MovementOnFoot, RaceScene's network prefab list holds the old VehicleLogic car), so many scripts in
`Assets/Scripts/` belong to it — check references before removing anything.
`Draftmaster > Tools > Report Unused Scripts` lists runtime scripts no shipped asset reaches and
dumps the asset reference graph to `Temp/AssetEdges.txt` (binary scenes can't be grepped for GUIDs). Full detail, including the scroll-divisor formula, the object
lifecycle and player switching: **`Docs/Legacy-Scrolling.md`**.

## Conventions

- All game physics runs in **FixedUpdate**, not Update.
- `playerLocation` is metres along the track, reset to 0 each lap via `updateTurnCount`.
- `playerXShift` is set to `-player.transform.position.x` on switch, then zeroed in LateUpdate once
  the player reaches x=0.
- Speed is stored in mph (`speed`); `speedMetres = speed / 2.237f`.
- Materials encode pixel width in their name (parsed by `GetNumbersFromString`), default 128.
- PlayerPrefs is used extensively (track records, settings, fuel, progression).

## External services

**PlayFab** (leaderboards, player data, via PlayFabManager) — **Vivox** (voice, integration status
unclear) — **Netcode for GameObjects** (installed, not active in current scenes).
