# Legacy scrolling system (Phoenix scene)

Simulates racing through a **visual illusion of movement** — the player car stays near screen centre
while environment objects scroll past via shader texture offsets and transform positioning. There is
no 3D track geometry.

1. **VehicleLogic** updates each car's speed, `locationOnTrack` and turn logic every FixedUpdate.
2. The player vehicle publishes speed to **RaceManager** (`playerSpeedMetres`, `motionOffset`,
   `playerLocation`).
3. **EnvironmentObjectV2** reads `RaceManager.playerLocation` for visibility, positioning and shader
   scroll offset (`_MotionOffset`).
4. **EnvironmentManager** shifts the environment root on X via `RaceManager.playerXShift` to keep the
   player centred.
5. **CameraManager** follows via Cinemachine and applies Dutch rotation for banking through turns;
   also owns zoom and the FPS cap.

Environment objects have a lifecycle: invisible → slide in (100m before start) → shader scrolling →
slide out (100m after end) → invisible, bounded by `specificStartLocation` / `specificEndLocation`.
Scrollable objects derive `_MotionOffset` deterministically from `RaceManager.playerLocation /
scrollDivisor`, the divisor computed from the material name ("ScrollingMaterial512" = 512px) as
`(pixelSize / 512f) * 40f`, or from a per-object `scrollSpeedOverride`. Non-scrollable objects are
positioned purely by transform offset from `playerLocation`, have no visibility lifecycle, and are
always visible.

Other scripts: **InputManager** (action maps InCar/OnFoot, direction vector), **MovementOnFoot**
(Rigidbody2D on-foot movement). VehicleLogic also handles drafting and wrecking.

**Player switching.** `setAsPlayer()` on VehicleLogic or MovementOnFoot switches between vehicles and
an on-foot character mid-race. `RaceManager.setPlayer()` is the central switch point — it updates
`playerLocation` immediately, resets all EnvironmentObjectV2 states, updates the camera and sets the
Cinemachine follow target. Input maps switch separately via `InputManager.ChangeInputMap`
("InCar" vs "OnFoot").

**Vehicle & track data.** TrackInfo and VehicleInfo ScriptableObjects in `Assets/ScriptableObjects/`,
instances in `Resources/Tracks/` and `Resources/Vehicles/`. TrackInfo defines turn positions, lengths,
angles, steering angles, racing lines (lowest/ideal/highest), pit lane curves and speed profiles.
VehicleInfo defines accel/decel AnimationCurves and top speed. VehicleLogic calculates dynamic racing
lines per turn from a random high/mid/low selection, with speed curves derived from the chosen line
and track banking.

## What is left, and what keeps it alive

Checked 2026-12-08, when the last scripts nothing used were deleted. Every legacy script still in the
project is held by an asset, or is used by the code of one that is. "Pulled in by" below means the
code of that script refers to it, so it cannot go until that script does.

### Assets in the shipped game

Four prefabs and two lines of live code are the only reasons any of this is still in a build.

| Held by | Used by | Scripts kept alive |
|---|---|---|
| `Prefabs/SaferBarrier.prefab` | `Resources/Track/SaferBarrierStyle.asset` (all track walls) | `EnviroMovement`, and through it the Draftmaster 2 group below |
| `Prefabs/StaticCrowd.prefab` | `Scenes/TitleScreen.unity` | `EnviroMovement`, same again |
| `Prefabs/NetworkedPlayerCar.prefab` | `RaceScene` and `DefaultNetworkPrefabs.asset` | `VehicleLogic`, `NetworkedVehicle`, and through them the scrolling group below |
| `Prefabs/Playable/TaylorEmerson.prefab` | `RaceScene` (the on-foot player) | `MovementOnFoot` (disabled) and through it the scrolling group; `PlayerDialogue`, `DialogueHandler`, `DialogueManager` |
| code: `GridSpawner` | `RaceScene` | `DriverNames` (surname fallback), which pulls in `AltPaints` and `ModData` |
| code: `SplineDriver.Awake` | every AI car | `VehicleLogic` (it switches one off if the car has one) |

Six live scripts also name `MovementOnFoot` in code, mostly to switch it off: `CrewChiefController`,
`PitLaneStart`, `PaddockSpawner`, `PaddockObstacles`, `NPCFactory` and `CoopBodies`.

### The two groups

Each group is one knot: its scripts read each other's static fields, so one way in holds all of it.

- **Scrolling group** (11): `VehicleLogic`, `RaceManager`, `MovementOnFoot`, `CameraManager`,
  `EnvironmentManager`, `EnvironmentObjectV2`, `HUDManager`, `InputManager`, `DialogueManager`,
  `RaceControl`, `TrackInfo`. Any of the first three brings in the rest.
- **Draftmaster 2 group** (28): `Movement`, `AIMovement`, `CameraRotate`, `RaceHUD`, `Ticker`,
  `SpawnField`, `RaceControl`, `RaceModifiers`, `MomentsCriteria`, `ModData`, `SeriesData`, `EventData`,
  `DriverNames`, `AltPaints`, `GridSelector`, `GameData`, `GarageUI`, `GarageUIFunctions`, `MainMenuUI`,
  `NavButton`, `AlertManager`, `UIAnimate`, `PlayFabManager`, `CommentaryManager`, `CommentaryLines`,
  `ControlCarMovement`, `FontScale`, `TrackInfo`. `EnviroMovement` reads `Movement.playerZ` and
  `CameraRotate.carSpeedOffset`, and that alone brings in all 28.

### Assets outside the build

| Script | Held by |
|---|---|
| `RaceManager`, `VehicleLogic` | all four `Assets/Tracks` scenes (`Phoenix`, `Phoenix2D`, `PhoenixInfield`, `WatkinsGlen`) |
| `Ticker` | all four `Assets/Tracks` scenes, `Prefabs/UI/Scoreboard.prefab` |
| `CameraManager`, `CameraActions`, `TriggerActions`, `InputManager`, `DialogueManager` | `Tracks/Phoenix`, `Tracks/PhoenixInfield`, `Tracks/WatkinsGlen` |
| `MovementOnFoot` | the same three scenes, `Prefabs/NetworkedPlayerOnFoot.prefab` |
| `EnvironmentManager`, `EnvironmentObject` | `Tracks/Phoenix`, `Tracks/WatkinsGlen` |
| `HUDManager`, `ScrollingTexture` | `Tracks/Phoenix` |
| `PlayerDialogue` | `Tracks/Phoenix`, `Prefabs/NetworkedPlayerOnFoot.prefab` |
| `DialogueHandler` | `Tracks/Phoenix`, `Prefabs/DialogueCanvas.prefab` |
| `NetworkedOnFoot` | `Prefabs/NetworkedPlayerOnFoot.prefab` (in `DefaultNetworkPrefabs.asset` and `Tracks/Phoenix`) |
| `CommentaryManager` | `Tracks/Phoenix2D` |
| `CommentaryLines` | `Audio/CommentaryLines.asset` (used by `Tracks/Phoenix2D`) |
| `TrackInfo` | `LegacyTrackData/PhoenixLegacy.asset`; the editor's `LegacyTrackPort` also reads it |
| `EnviroToggle` | `Tracks/Phoenix2D`, `Tracks/PhoenixInfield`, and the next row's prefabs |
| `EnviroMovement` | `Prefabs/Environment/InfieldTarmac`, `Prefabs/Environment/DarkApron`, `Prefabs/WalledPit` (nothing uses these three) |
| `CurvedLinePoint`, `CurvedLineRenderer` | `Tracks/Phoenix`, `Sandbox/CurvedLines/CurvedLine.unity`; pulls in `LineSmoother` |
| `HUDFunctions` | `Prefabs/UI/HUD.prefab`, `Prefabs/UI/Scoreboard.prefab` |
| `UIAnimate` | `Prefabs/UI/Scoreboard.prefab`, `Prefabs/UI/TrackSelector.prefab` (nothing uses this one) |
| `ControlsHandler` | `Prefabs/UI/Controls.prefab`; pulls in the Draftmaster 2 group |
| `MenuButton` | `Prefabs/UI/CautionMenu.prefab`; pulls in the menu half of that group |
| `NavButton` | `Prefabs/UI/PauseMenu.prefab` |

The `Prefabs/UI` rows are used only by the `Assets/Tracks` scenes, unless marked as unused.

### Cutting further

Deleting `Assets/Tracks` on its own frees only the small scripts held there. The big groups go when:

1. `EnviroMovement` comes off `SaferBarrier` and `StaticCrowd`, and the `Assets/Tracks` scenes, the unused
   prefabs and the `Prefabs/UI` ones above are deleted. That frees the Draftmaster 2 group, bar the three
   `GridSpawner` uses.
2. `NetworkedPlayerCar` leaves `RaceScene` and the network prefab list, `MovementOnFoot` and `PlayerDialogue`
   come off `TaylorEmerson`, and the code lines above are removed. That frees the scrolling group.

Both need scene and prefab edits and a play-test, so neither was part of the 2026-12-08 sweep.

### Unused, but kept on purpose

Nothing reaches these either. They are not legacy, so the sweep left them:

- `AI/BicycleDynamics`: an optional AI car model, replaced by `SplineInputDriver`. Left because race AI files
  were off limits.
- `Database/SeasonRollover`, `DriverProgression`, `NewGenGenerator` and `Database/DriverNames`: drivers ageing,
  retiring and being replaced between seasons. Built, but never hooked up to the end of a season.

---

This is the previous iteration. The active system is spline-based — see `CLAUDE.md`
and `Docs/Tracks.md`. This file exists so the detail stays available without being loaded
into every session.
