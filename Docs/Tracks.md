# Tracks

How the game holds every track on the Cup, National and Truck calendars without one copy of the
race scene per track.

## The shape of it

A track is one string id — `Daytona`, `Martinsville` — and that id was already the shared key across the
whole game: the `Tracks` table (`Track.Name`), the calendar (`Race.TrackName`), the travel map's circuit
nodes, the geometry asset name, and the legacy per-track scenes. Nothing new was invented; it was just made
resolvable in one call.

Each track is three things, and any of them may be missing while it's being built:

| Piece | Lives at | Made by |
| --- | --- | --- |
| **Catalogue row** — type, length, banking, default laps | `Tracks` table, seeded from `DummyTracks.cs` | Hand-written; 30 rounds already there |
| **Geometry** — the spline `TrackBuilder` builds | `Resources/Tracks/<id>.asset` (`TrackInfoV2`) | `OvalTrackFactory` for ovals, `RoadCourseFactory` for authored layouts |
| **Content package** — everything else specific to this track | `Resources/TrackPackages/<id>.prefab` | `Draftmaster > Tracks` window, then dressed in Prefab Mode |

`TrackCatalog` resolves all three. Ask `HasGeometry` / `HasPackage` before offering a track anywhere —
most of the calendar will be catalogue-only for a long time, and `TrackCatalog.Playable()` is what a
track-select screen should list.

## Why packages instead of 35 scenes

The reference scene this all came out of (`Assets/Scenes/WatkinsGlen.unity`, since deleted) had ~33 root
objects. Roughly two thirds of them are the same in every race: the player car, `GridSpawner`,
`PitLaneStart`, the directors, the HUDs, the camera, the database. The rest — the road, its environment,
the ground, grandstands, the paddock boundary, spawn markers, the RV — belonged to Watkins Glen alone.

With one scene per track, 35 rounds means 35 copies of those shared managers, and every change to the race
flow has to be repeated 35 times. The old `Assets/Levels/Racetracks/` (deleted 2026-10-05) was that problem
already frozen in place: a folder of scenes on the previous system that nothing could cheaply update.

So: **the race scene is authored once and the track is content.**

- `TrackPackage` marks a per-track prefab and holds its `TrackBuilder`.
- `TrackSceneLoader` runs before the scene's own scripts, instantiates the selected track's package, and
  binds it to every component that wants a `TrackBuilder` — there are about fifteen of those
  (`GridSpawner`, `PitLaneStart`, `LapTimingManager`, `RacePositionTracker`, `SplineDriver`, `PitLimiter`,
  the pit and paddock spawners…), and only fields that are still null get filled, so anything deliberately
  wired to another spline is left alone.
- A scene that already contains a track is **left exactly as it is**: the loader adopts its `TrackBuilder`
  so the rest of the game can ask `TrackPackage.ActiveTrack` either way. That is why a package preview left
  saved in `RaceScene` silently pins every race to that one track — clear previews before saving.

`TrackSelection` decides which track loads. It's PlayerPrefs-backed because the weekend deliberately
reloads the scene (practice → qualifying → race, then NEXT WEEKEND), and it falls back to the travel map's
current location, so "drive to Martinsville, then race" works without the menu setting anything.

## Adding a track

1. **Catalogue it.** Add a row to `TrackDimensions` with the venue's published length, width and
   banking; `DummyTracks` derives its calendar rows from that table, so nothing needs typing twice.
   Bump `DatabaseManager.SchemaVersion` if you want the `Tracks` table rebuilt from the new seed.
2. **Generate the layout.** `Draftmaster > Tracks > Track Builder Window`, find the row, press
   **Generate Layout**. That writes `Resources/Tracks/<id>.asset` — a closed lap with a racing line, pit
   road and corner-speed hints. Ovals are solved from the length; a road course needs its corner
   sequence in `RoadCourseLayouts` first. Regenerating an existing asset refills it in place, so its
   GUID (and every reference to it) survives.
3. **Build the package.** Press **Build Package**, which writes `Resources/TrackPackages/<id>.prefab`
   containing the road, an `Environment` root and a `Paddock` root — then dresses it (below), so what comes
   out is drivable and walkable without opening it.
4. **Dress it further, if you want to.** Open the package prefab and move or replace any of the generated
   scenery. Hand edits are safe: re-dressing never touches a piece it didn't make.
5. **Race it.** Press **Race** in the window (or call `TrackSelection.Select("<id>")`) and load
   `Assets/Scenes/RaceScene.unity`.

`Draftmaster > Tracks > Report Calendar Coverage` prints what's built and what's still catalogue-only.

## Dressing a track without doing it thirty-five times

None of the trackside furniture is a creative decision — it all follows from the spline — so
`TrackDressingFactory` derives it and writes **real GameObjects into the package prefab**, which you can then
move, delete or replace by hand.

| Piece | Where it comes from |
| --- | --- |
| Ground plane | `TrackGround`, sized from the bounding box of the road + pit lane, tiled at the pixel standard |
| Walls | A generated `TrackEnvironment` asset (`Resources/Tracks/<id>Environment.asset`) driving the existing `TrackEnvironmentBuilder`, with barrier gaps cut at pit entry and exit. On ovals the outside wall stands 1 m off the racing surface and the infield wall 6 m off (room for the apron); which side is the infield follows the direction the lap turns. Road courses keep both walls at 1 m |
| Grandstands | `Grandstand` quads along every straight ≥ 150 m, on the side facing away from the middle of the circuit |
| Paddock | A `PaddockBoundary` pocket behind the pit lane, with the RV prefab (which carries `SpawnPoint_RV`) and a fallback `PlayerSpawnPoint` in it |
| `Paddock/NPCs` | An empty root — the home for NPCs belonging to this track alone. The paddock regulars are spawned from the pit lane by the shared scene; see `Docs/NPCs-and-Quests.md` §4 |

Two rules make it safe to re-run:

- **Overwrite means "replace what I generated", never "replace what you made."** A piece found outside the
  `Environment`/`Paddock` roots this factory owns is left alone and reported as kept. That's why dressing
  WatkinsGlen — whose package came out of the hand-authored scene, with its ground and stands at the package
  root — adds nothing.
- A hand-made piece doesn't always carry the component that identifies a generated one (Watkins' ground is a
  bare quad, not a `TrackGround`), so the **name** counts as a claim as well as the component.

An oval whose pit lane ends up outside the track, or no longer meets a reshaped lap, can have it re-laid across
the infield with `Draftmaster > Tracks > Fit Infield Pit Road (Selected Track)`. This is the chord fit Daytona
uses: an arc off the racing line before start/finish, a straight held behind the infield wall, and an arc back
on. It only handles anticlockwise laps. Re-dress afterwards so the wall openings move with it.

`Draftmaster > Tracks > Dress All Undressed Packages` fills in every package that's missing pieces; the
window's **Dress** button re-does one (with the Overwrite toggle to replace what was generated before).

What is still hand work, deliberately: kerbs, the pit boxes' furniture, garages, signage, camera towers, and
anything about a track that makes it *that* track.

## Scenery: filling the empty grass

The dressing above is the furniture every track needs. The grass beyond it was left bare; the scenery scatter
fills it with the things that sit round a real track — fans' motorhomes in camps, people at the fence, and
trees.

`Draftmaster > Tracks > Scenery > Scatter Scenery (Open or Selected Package)` writes `SceneryPiece` objects under
the package's `Environment/Scenery` (a `TrackScenery` object holding the settings). A package open on a prefab
stage is scattered in place (and Prefab Mode auto-save writes it); otherwise the selected package is loaded,
scattered and saved. `Scatter Scenery On Every Package` does all of them; `Clear Scenery` removes them.

**What gets scattered** is one shared asset, `Resources/Tracks/SceneryPalette` (re-create the defaults with
`Create Default Scenery Palette`). Each row is a kind: a sprite list, a prefab, or the built-in paper-doll
spectator; its footprint; how many per km of lap and per hectare of allowed ground; its setback band from the
road edge; whether it only goes in camps (a noise field, so pieces bunch with open grass between); how it turns
(along the track, facing it, random, fixed); and an optional group of another row stood round each one. The
defaults, in placement order:

| Row | What |
| --- | --- |
| Spectators | Knots of 2-5 paper-doll fans 14-40 m from the road edge, facing the track. 12 groups per km |
| Greenery | The hand-drawn trees, `tree-1.png` and `tree-2.png` in `Assets/Textures/Environment` (128 px = 10 m across at 12.8 px/m), 4 per hectare, 8-140 m out, unturned. They are translucent and draw over the fans and motorhomes (sorting order 11). To add another tree, save it as `tree-3.png`, give it the same import settings and add it to the row's list. Placed before the camps, so the camps' fans can't eat the piece cap first |
| Fan Motorhomes | The paddock lot's three motorhome sprites, pastel-tinted, 10 x 3.75 m, in camps 30-130 m out, parked along the track or nose-in per camp, 0-3 fans outside each. 18 per hectare of camp |

A row with nothing to draw is skipped and named in the report, so the greenery row can sit there until it's
drawn. Rows are placed in order against one piece cap, so put the cheap or important ones first.

**What it keeps clear of**, measured off the package (`TrackScenery` holds the distances): the racing surface
(12 m from its edge), the pit lane and box lane (30 m), extra spline roads, non-grass run-off polygons, grandstands,
paddock boundaries and lot areas (40 m), placed NPCs and `*_Marker` venues (25 m), anything else hand-placed
(its drawn bounds + 4 m), and the player's RV / spawn points (**220 m** — the drivers' motorhome lot and team
garages are laid out from the RV at play time, so the clearance covers where they will be). Nothing hangs off
the ground plane. A generated wall set further off the road than the road clearance (Daytona's infield wall)
keeps the whole band between road and wall clear, plus the road clearance behind the wall, so scenery stands
behind it.

**The pieces are recipes, not renderers.** A `SceneryPiece` saves which sprite, size, tint and outfit seed it
has; its art is built on enable (edit and play) on a `SceneryArt` child that is never saved — a spectator's
paper-doll frames can't be stored in a prefab anyway, and 500 pieces cost ~300 KB of package. Move or delete
pieces like anything else; tick **locked** to keep one through a re-scatter (the scatter plants round it).
Same seed, same layout; change the seed for another arrangement, `density` to scale every row at that track.

The layout itself is `SceneryLayout` (`Draftmaster.Tracks`, pure): a 2 m occupancy grid over the ground where
every cell knows its distance to the nearest road edge, everything above stamped as blocked, and each kind
taking seeded random cells inside its band. Unit tested in `SceneryLayoutTests` — budgets, setback bands, the
pit lane / blocked shapes, no overlaps, nothing off the ground, spectators face the track, determinism, cap.

No package has been scattered yet — it's a tool, run it where you want it.

## Where the numbers come from

`Draftmaster.Tracks.TrackDimensions` is the one table of real-world measurements: every venue on the
Cup / National / Truck calendars with its published lap length, racing-surface width, turn banking and
straight banking, plus which of the three championships visit it. Widths are authored in **feet**, because
that is how American ovals publish them, and converted once.

It exists because width used to come from the track TYPE - every superspeedway 18 m, every short track
13 m. That is wrong in a way you feel from the driver's seat: **Michigan is 73 feet wide and Dover is 40,
and both are "speedways"**. Bristol and Martinsville are both half-mile bullrings and are not the same
width either (they are, as it happens, both 40 ft - which is also exactly Daytona's width, so the
intuition that a bullring is the narrower road turns out to be false).

Three things derive from that one table, so they cannot drift apart:

- the **catalogue seed** (`DummyTracks` builds its calendar rows from it),
- the **layout generator** (`OvalGeometry.ApplyTrackShape` layers it over the type defaults),
- and the **road-course specs** (`RoadCourseLayouts.Spec`).

Each row carries a `confidence`: `Published` (the venue's own spec), `Measured` (taken off satellite
imagery for this project - Watkins Glen only) or `Estimated` (no published figure; Bowman Gray's width and
the San Diego street circuit's whole layout). `Draftmaster > Tracks > Report Track Dimensions` prints the
table with that column, so what is a real number and what is a guess is visible without opening the source.

**What is exact**: lap length, width, banking. **What is not**: the corner-by-corner shape. A generated
layout drives the right distance at the right speed in the right width of road; it is not a survey.

## The oval generator

`Draftmaster.Tracks.OvalGeometry` (own assembly, unit tested in `OvalGeometryTests`) solves an oval from
its lap length:

- Corner angles are equal arcs summing to exactly 360 degrees, so the heading closes by construction; the
  back stretch is then solved by bisection so the position closes too, and every length is scaled uniformly
  to land the lap on its catalogue distance.
- **Two straights joined by two semicircular ends can only close if they are the same length.** This is
  worth knowing before you try to author a "longer front stretch": a 2.5-mile oval split 56/44 leaves a
  254 m gap, and no corner skew or radius change closes it (measured, not assumed). What makes a real front
  stretch longer is the tri-oval bow, so the **dog-leg is the input and the straight split is the output** -
  give it the kink you want to see and the front stretch comes out longer by however much the bow is worth.
  Martinsville, with no kink, solves to 245.5 m straights; the real ones are 244 m.
- The racing line comes out wide-in / tight-apex / wide-out, with the leftmost and rightmost AI lines
  pinned near the edges so the field can run two and three abreast. That margin scales with the road now -
  a fixed 1.5 m left almost nothing between the lines on a 40 ft track.
- A **tri-oval** (Daytona, Talladega) is a shallow dog-leg on the front stretch - out, across, back - whose
  angles net to zero, so it bulges toward the grandstand without stealing heading from the corners.
- A **paperclip** (Martinsville, Bristol) is `corners = 2`: one continuous 180 at each end.
- Corner speed hints come from `v = sqrt(g*r*(grip + tan bank))`, so a banked 2.5-miler and a flat bullring
  do not claim the same corner speed.

It is a **starting point, not a finished track.** Real ovals have unequal radii and progressive banking.
Generate, then tune the numbers in the inspector with `TrackBuilder`'s racing-line gizmo on.

## Traced geometry, which beats any formula

> **Start with `Docs/Track-Reference.md`.** `Tools/track_reference.py <id>` finds every candidate centreline
> OSM can give (raceway rings, walls read as outer or inside edge, the committed trace), fetches NAIP
> imagery and Wikipedia's figures, measures the game's track against them and writes a trace from the one
> you pick. What follows is how a trace becomes geometry.

A published lap length describes a **distance, not a shape**. "A 1,551 ft back stretch on a 1.022 mile lap"
is equally true of a long thin oval and of a rounded triangle — and Phoenix is the second one, but was
generated as the first: its corners came out 34 m tighter than the real ones and its straights 92 m too
long. No amount of tuning `turnShareOfLap` fixes that, because the input never carried the shape.

A traced centreline does. `Assets/TrackTraces/<id>.json` holds a circuit as OpenStreetMap draws it, and
`Draftmaster > Tracks > Import Traced Geometry For Every Trace` reads the shape back out of it:

1. **Project** lat/lon to metres (longitude scaled by the cosine of the latitude, or every circuit comes
   out stretched along one axis).
2. **Resample** to an even spacing. Mappers click densely round corners and sparsely down straights, so raw
   node spacing measures the tracing rather than the road, and curvature computed off it is nonsense.
3. **Smooth**, then **segment** on degrees-per-metre: a run above the threshold is a corner, below it a
   straight. Slivers are merged, so a wobble in somebody's tracing does not come back as a corner.
4. **Close the lap.** Corner angles fix every heading, so each corner contributes a fixed displacement and
   each straight contributes its length along a fixed direction — closure is linear in the lengths, and
   `LapGeometry` takes the least-norm answer, which disturbs the measured numbers least.
5. **Rescale** to the published lap length. Uniform, so a closed lap stays closed.

**Only the plan view comes from the trace.** Banking is not in OSM at all and width almost never is for
raceways, so those, the pit lane, the speed limits and the lap counts still come from `TrackDimensions`;
the import replaces a track asset's main line and nothing else.

### Tracing from the wall, and following the trace closely

Where OSM's raceway lines are incomplete but the **outer wall** is mapped as one closed `barrier=wall` way,
`Tools/trace_from_wall.py` offsets the wall inward by half the racing surface to get the centreline, checks it
against USGS NAIP imagery (public domain; `--preview` draws it to `Temp/<id>_wall_trace.png`) and writes the trace
with two extra fields:

- `startFinish: "firstNode"` (with `--start=apex` or `--start=lat,lon`): the trace begins on the start/finish
  line, so the importer keeps the lap starting there instead of rotating it to the longest straight.
- `segmentation: "curvature"`: a precise trace is read by `OsmTrackGeometry.SegmentByCurvature` - curvature
  smoothed over 120 m, cut into 20 m pieces, neighbours of the same curvature joined - instead of one arc per
  corner. Daytona read the old way was 7 pieces that missed their own start by 40 m and strayed ~13 m off the
  road; read this way it is 33 pieces within ~3 m of the trace (5.5 m worst). The 120 m window is a trade: at
  40 m the wall's 16 m node spacing reads as 165 m spikes in 300 m turns and the AI lapped 7 s slower.

The lap **seam** still goes on the longest straight (the back stretch at Daytona), with the start/finish line
held by `startFinishDistance`: closed mid-corner, the sampled road read to the AI's grip governor as a hairpin.

Because a corner is now several pieces, the importer judges corners **a run at a time** (`CornerMask`: same
direction, cornering rate, more than 12 degrees together, wrapping the seam) and lays **one** out-in-out line
over the whole run, each piece carrying its share; a one-arc corner gets exactly the line it always did. Turns
are numbered from the start/finish line. A gentle "Bend" carries only its apex point - it used to add entry and
exit points with zero-width bounds, pinching the road shut at both ends of every bend (on every traced track;
fixed on re-import). Pit road comes from the map when it can: `--pit=<wayId>` stores OSM's
mapped pit lane in the trace, the importer lays the trace over the built lap along the front stretch and fits pit
road to it with `PitChordFit.TryFitToLine` - the straight ON the mapped lane, an arc of the largest radius that
fits off the racing line onto it and another back. Daytona: way 352067003, 731 m (542 m straight), within 2.4 m.
Without a mapped lane, a track whose row has `pitChordInsetMetres` gets a chord guessed by `PitChordFit.TryFit`
(straight held that far from the racing line) - which at Daytona came out 240 m deep in the infield, where no
pit road is. Grandstands are laid along runs of straight or gently curved road, not only Straight
segments, so a tri-oval front stretch gets its main grandstand. At Daytona the run holding the start/finish
line is one continuous stand, as at the real track: pieces of ~110 m laid end to end with no gaps, each bent
into an arc (`Grandstand.bendDegrees`) so the stand follows the tri-oval, with `textureOffset` carrying one
crowd across every joint. Other runs, and every other venue, keep separate straight blocks.
`Draftmaster > Tracks > Daytona > Rebuild Grandstands Only` re-lays just the stands (keeps the gate's seat in
one, removes unlocked scenery the stand now covers) without re-running the whole Author step.

Daytona is the first: 11 m wall to yellow line plus a 3.5 m apron strip (`Apron`, registered as tarmac
run-off). `Author Daytona` imports the trace after generating and rebuilds its grandstands, so re-running it
keeps the traced shape. **Retrain the racing line after any re-import** - a trained line is only rejected when
the lap length changes, and a traced lap is rescaled to the published length, so a stale line would be
accepted. Daytona's was removed.

### Closing an oval is not the same problem as closing a road course

Prefer to move **only the straights** — on a hand-measured lap the corners are the part that was actually
surveyed. That works for a rounded triangle or a road course, whose straights point in several directions.

It cannot work for a plain oval. Its two straights are **antiparallel**, so between them they can only move
the far end of the lap along one axis; the perpendicular error has nowhere to go and the solve either fails
or asks for a straight of negative length. On an oval that error *is* the corner radius, so the fallback
lets every segment give a little — for a corner, its arc length and therefore its radius. The straights-only solve is also refused
when it would move a straight by more than 5 m plus ten times the gap: straights a degree or two from
antiparallel (any oval read off a trace) make it all but singular, and Dover's 0.4 m gap once came back as
both straights 286 m longer. Both paths are in
`LapGeometry.Close`, and both are tested.

### Getting the traces

`Assets/TrackTraces/README.md` covers provenance and the ODbL, which is worth settling deliberately before
this ships. The fetch is a manual step on purpose: traces are committed so an import is reproducible,
needs no network, and shows a change to a track's shape as a reviewable diff rather than one appearing
because somebody edited a map.

What identifies a circuit is not its coordinates but a **check against the published lap length** — a
venue has several similar rings near each other (the racing surface, edges traced separately, an infield
road course, a kart track) and only the length test tells them apart.

### The import refuses its own bad readings

How much the closure solve had to move is the honest measure of whether a reading describes the circuit.
A good one is a few metres out. A bad one is hundreds, and the solve then buys closure by moving corner
radii and straight lengths that were measured off the real thing — so past **3% of the lap** the import is
refused and the asset left alone. That is what keeps a poor trace of a road course from replacing a layout
someone authored corner by corner.

Twenty-one venues have a trace and fifteen of them import: Atlanta and Kansas (rewritten 2026-11-18 from
the reference pipeline), Bristol, Bowman Gray, Darlington, Dover, Fort
Worth, Gateway, Iowa, Las Vegas, Michigan, New Hampshire, Phoenix, Pocono and Richmond. The rest are
refused for now. Lime Rock (2026-11-20) imports from the reference pipeline too, raced clockwise like the
Indianapolis road course. Watkins Glen is skipped by name — it is hand-measured off satellite imagery.
Dover, Iowa, Las Vegas and Pocono (2026-11-22) were re-read from the same OSM rings as curvature traces: the old
importer read each end as one arc, which left them 4-7 m RMS off the real tracks; they now measure 0.6, 0.5, 1.0 and
3.1 m. Their start/finish lines were kept where the game had them, so the packages keep their frame.
Road America, Chicago, Indianapolis, Sonoma, Mexico City, Portland, Talladega, IRP and Rockingham (2026-11-22) were
rebuilt from `track_reference.py` candidates (Chicago's from the street centrelines in `Tools/TrackReference/Chicago`),
14-198 m RMS off the real tracks before and 0.4-2.7 m after; Tools/TrackReference/audit.json has each one's flags.

The other venues have **no usable trace at all**, and that is a hole in OSM rather than in the
fetch: (before the reference pipeline's junction search) Talladega had 3,345m of its 4,281m lap drawn as raceway and Daytona 3,368m of 4,023m, the rest
simply absent. Those keep their generated geometry, which is why the generator stays.

## Road courses, and the one oval no formula fits

An oval is a formula. A road course is not - so the ten road and street circuits are **authored corner by
corner** in `RoadCourseLayouts` and solved by `RoadCourseGeometry`. A layout reads in lap order:

```csharp
S("Front Straight", 430),        // a real straight
C("Turn 2 Keyhole", 110, -170),  // 110 m of arc turning 170 degrees RIGHT (negative = right)
L(160),                          // a connector - takes gentle curvature when the lap is solved
```

**Why the connectors matter.** Guess twenty corner angles off a track map and they sum to something like
700 degrees, not the 360 that any simple closed loop must turn through, and the two ends of the circuit
miss each other by hundreds of metres. Both errors have the same honest home: the connecting sections. The
"straights" of a real road course are not straight - Road America's Moraine Sweep and the run down to
Canada Corner both bend, and that gentle curvature is exactly what lets a circuit with eight
ninety-degree right-handers still come back to where it started. So:

1. **Heading.** Named corners keep their authored angles. The leftover is shared across the links by
   length, so a long sweep takes more of the bend than a short link and nothing becomes an accidental
   hairpin.
2. **Position.** The loop is then shut by changing lengths - and this part is *exact, not a search*. A
   piece's displacement is linear in its own length (an arc of fixed angle just changes radius), and a
   length change never moves any heading downstream, so one weighted least-norm solve puts the gap at zero.
   Straights are weighted to give up length four times as readily as curved links.
3. **Length.** Everything is scaled by one factor to hit the published distance. Uniform scaling cannot
   reopen the loop, because a closed shape stays closed when you scale it.

Steps 1 and 2 interact, so they alternate for a handful of passes. Every circuit comes out closing to
under a centimetre, at its exact published lap length, with no self-intersections.

**Pocono is on this path too**, despite being an oval. It is a triangle with three straights of different
lengths and three corners of different radius *and* different banking (14, 8 and 6 degrees) - precisely
what the two-ends oval solver cannot express; it left the lap 1.5 km short of closing. Authored here, each
corner carries its own numbers. The rule is simply: **an authored layout always wins over the oval solver,
whatever the catalogue type says.**

**Watkins Glen is never generated.** It was measured off satellite imagery by hand and is the reference the
others are aiming at; `RoadCourseLayouts.Has` returns false for it and Build All skips it. What the
generated circuits get right is lap distance, width, corner count, and the order and relative severity of
the corners. What they do not get right is the exact position of each apex. To improve one, open the map,
correct the angles and arc lengths in place, and rebuild - the solver re-closes the lap for you, so a
partial correction is always safe to commit.

## Watkins Glen: into and out of the pits

`TrackInfoV2.pitApproachHoldMetres` (150) takes a car called in round the last corner on the pit side.
`TrackInfoV2.pitExitHoldUntil` (925, the start of Turn 2) keeps a car leaving on the right, clear of the cars running
out wide of Turn 1, until the racing line comes across to it in Turn 2 (`SplineDriver.PitExitHold.cs`). It applies to
the AI and to Auto, under green and cautions, not on the formation lap. Both are 0, off, everywhere else.

## Daytona: the tri-oval pit road, the catch fence and a Watkins Glen paddock

Daytona is the second track authored rather than only generated, with Watkins Glen as the blueprint.

**Pit road is a chord, not a parallel lane.** At Daytona the front stretch bows out toward the grandstands
through the tri-oval while pit road runs dead straight across the infield behind it. `TrackDimensions`
gives Daytona a `pitChordInsetMetres` (40 m), and `OvalGeometry.TryBuildChordPitLane` builds the lane as
an arc leaving Turn 4 on the inside, the straight chord, and an arc rejoining Turn 1. Each arc turns through
the same angle as the stretch of corner it replaces at half the corner's radius, so it is inside the racing
surface by construction and meets it tangentially. The angle is solved in closed form
(`a = acos(1 - inset / (R - r))`), so the lane ends **exactly** on the centreline - the generated parallel
lanes at the other ovals miss by tens of metres. Pit road to racing surface runs roughly
2 → 17 → 40 → 86 m (start/finish) → 40 → 14 m along its 1.5 km. The main lap is unchanged, so the trained
racing line still fits. `OvalGeometryTests` covers the exact rejoin, the clearance along the chord and the
non-parallel spread; `FormationLapSimTests` runs a full field through it with no contacts or seams.

**Pitting AI use the apron.** On every oval of a mile or more (`Draftmaster.Tracks.OvalPitApron.Applies` — short
tracks under a mile and road courses are exempt) `SplineDriver` runs pit road off the apron. Called in, a car moves
down to the apron lane (`apronCarOffset` below the yellow line where a paved apron is found in `SurfaceField`, else
`apronEdgeInset` inside the road's inside edge) at race speed, timed so it is down there before the pit-road braking
begins, and joins pit road where the lane comes down level with the apron rather than at the entry node on the
centreline. Going out, it leaves pit road where the lane comes back up level with the apron, holds the apron through
Turns 1-2 to the start of the back straight (`OvalPitApron.BackStraightStart`), and only then merges up, once no car
is alongside or closing in the lanes it crosses (`apronMergeMaxWaitM` caps the wait). Both overrides also reach
`PathPointAhead`, which is what the dynamic AI actually steers at. The exit half only engages where pit road comes
back on the infield side — at the generated ovals whose lanes still end out in the run-off the plain exit stands.
`OvalPitApronTests.Daytona_PitsFromTheApron_AndRejoinsOnTheBackStraight` drives one car through it.

**Pit exit is level ground.** Draw the whole pit exit as pit-lane segments — round the first turn or two below the
apron and back on at the back straight. In a green race the AI drive pit road to the pit speed limit up to the exit
line (`TrackInfoV2.pitExitLineDistance`), then as fast as the lane's own bends allow on LEVEL ground
(`SplineDriver.pitExitAtGripLimit`, plan built by `BuildPitSpeedProfile` off the drawn lane's curvature); outside a
green race they hold the limit to the end, as before. Pit road and the apron carry no banking — the physics only banks
a car on the main road (`TrackBuilder.BankAt`), and pit segments' `banking` is ignored. A car running the paved apron
on the main spline instead (the exit hold above, or the drop on the way in) is capped to the flat-ground speed of the
apron's tighter radius (`SplineDriver.apronFlatGripCap`), so it no longer carries the banked racing line's speed down
there. `OvalPitApronTests.PitRoadPlan_HoldsTheLimitToTheExitLine_ThenRunsAtLevelGroundGrip` checks the plan.

**The catch fence goes all the way round.** Every wall is drawn as the SAFER barrier with its catch fence.
Pit road used to leave across the outside wall, which cut the fence at both ends. Now that pit road is in
the infield, the outside wall has no gaps; only the infield wall opens, where pit road crosses it.
`TrackDressingFactory.PitGaps` now measures each opening (anywhere the wall would stand on pit road or its
box lane) instead of cutting a fixed 35 m window, which a lane peeling gradually off a corner would overrun.

**The paddock is Watkins Glen's, re-laid in the infield.** `Draftmaster > Tracks > Daytona > Author Daytona
(Watkins Glen Blueprint)` (`Assets/Editor/DaytonaPackageAuthoring.cs`) regenerates the geometry, re-cuts the
walls, and lays the paddock out. It reads Watkins Glen's package and places each key area at the same
distance along and back from pit road: the RV (`SpawnPoint_RV`), `Grandstand_Marker` (gate in the paddock,
seat across the track in the front-stretch stand nearest the start/finish), `SponsorSuite_Marker`,
`SigningFence_Marker`, `MeetingRoom_Marker`, `IntroStage_Marker`, `SpawnPoint_VictoryLane` and
`SpawnPoint_PitLaneCenter`. The paddock runs the length of the box lane and is as deep as Watkins Glen's.
The order away from the track is the same as Watkins Glen's: pit road, then the boxes, then the paddock, whose
boundary starts at pit road's paddock-side edge so the boxes are inside it. The boxes are on the LEFT of pit-lane
travel here (`TrackBuilder.pitBoxLaneOnRight` off, set by the Author step from which side the paddock is on).
The left is the default for every package; tick `pitBoxLaneOnRight` on the package's TrackBuilder for the minority
with the boxes on the right of travel — Watkins Glen is one. To start the boxes at a set place, set
`TrackInfoV2.pitEntryLineDistance` (metres along the pit lane; 0 = its start) and `TrackBuilder.pitBoxFirstOffset`
(metres after that line): the first box's back line and the grey strip both start there, and the boxes run toward
the exit at up to 10 m each. Negative (the default) keeps the old fit, backed off the exit by `pitBoxLaneEndOffset`.
The pit-box gizmo draws both lines; a pit-spline strip labelled `PitEntryLine` is painted from the entry line.
Every lateral the
builder publishes (`PitBoxLaneCenterLateral` / `Outer` / `Inner`) carries the sign (`PitBoxSide`), and the
scene-wide `wallSide` on the crew, autograph-fan and sponsor-rep spawners is read relative to it.

**The infield wall stands three track widths in** (33 m off the infield edge of the 11 m surface; added
2026-11-17, `Assets/Editor/DaytonaInfieldWall.cs`). The apron runs onto grass before the wall, as the real
track's does. Pit road crosses the wall's line where the chord peels off the front stretch and where it rejoins,
and the wall opens only there (`PitGaps` with a wall set back more than `SetBackWallOffset` = 20 m cuts no fixed
window round the pit nodes, which are inside the wall). Along the middle of the front stretch the wall runs
between the racing surface and pit road. The infield of the back straight (the longest straight, segment 0) is
paved between the road and the wall with the racing surface's own asphalt — a `TarmacRunoff` run-off area
labelled `Back straight infield (paved)`, so it drives as tarmac. Author Daytona applies both;
`Draftmaster > Tracks > Daytona > Infield Wall + Paved Back Straight (rebuild walls, re-scatter)` applies them
alone (walls rebuilt, paddock untouched) and re-scatters the scenery so the fan RVs and crowd stand behind the
wall. The infield is paved the same way from the end of turn 3 to pit entry (`Turn 3 to pit entry infield
(paved)`; turns 3-4 are one corner, so "the end of turn 3" is where it has turned half of the way from the back
straight's heading to the heading at pit entry - about 1290 m round the lap).

**Paint and outside paving** (added 2026-11-22, `Assets/Editor/DaytonaTrackMarkings.cs`). The bottom of the
track is a double yellow - two 0.15 m yellow strips 0.15 m apart straddling the infield edge - and
TrackBuilder's own white infield edge line is off (`drawLeftEdgeLine`); the white line is a strip along the
apron's grass edge instead. The outside wall stands on an `Outside wall (paved)` strip of the racing surface's
asphalt (road edge to past the back of the SAFER barrier and its fence), so no grass shows under it. The joined
tri-oval stand is pulled in to 5 m off the road (`TriOvalStandSetback`, standard 12) and is 28 m deep (standard
14), with `Tri-oval frontage (paved)` asphalt from the road to its front row. Strips labelled "paved" register
as tarmac run-off like the apron; the paint strips do not. Author Daytona applies all of it;
`Draftmaster > Tracks > Daytona > Apron Lines, Wall Paving + Tri-oval Crowd` applies it alone (walls/strips,
road paint and grandstands rebuilt, paddock untouched). `DaytonaTrackMarkingsTests` checks the result.

Re-run the menu item after regenerating Daytona. Do not follow it with an overwriting `Dress Selected
Package`, which regenerates the paddock pocket from the pit lane.

## Martinsville

Authored the same way: `Draftmaster > Tracks > Martinsville > Author Martinsville (Watkins Glen Blueprint)`.

**Geometry is traced from the inside edge.** OSM's raceway ring at Martinsville closes but runs 10-18 m wide
of both turn apexes; its two inside `barrier=wall` ways follow the pit wall and the yellow line, so
`Tools/trace_from_wall.py --inner` offsets those outward by half the 15 m surface (the turn 3 exit gap is
filled from NAIP imagery, way `-1` in `Tools/osm/Martinsville.json`). Detail in `Assets/TrackTraces/README.md`.
The importer's curvature window now scales with the lap (3%, capped at Daytona's 120 m) — 120 m on an 850 m
lap smeared both turns down the straights. Pit road is fitted to the mapped front-stretch pit lane (r30 arcs;
25 and 30 m radii were added to the fit for short tracks), so it is in the infield and the outside wall is
unbroken; the infield wall stays (Martinsville has one) with gaps where pit road crosses it.

**The paddock is an infield layout, not a rigid copy.** Watkins' paddock is 470 x 76 m; Martinsville's infield
behind pit road is ~254 x 83. So the garage lot box is a 44 m band along pit road, the motorhome box fills the
band behind it to the back-stretch clearance (40 places for 40), both as long as the infield is clear at that
depth, and the walkable boundary and paddock tarmac are that clear infield. Watkins' key-area strip (the 41 m
ahead of its first lot box) keeps its size at the matching end of pit road, the lots stop short of it, and the
rest of Watkins' along-pit-road offsets are squeezed into what is left. Same rule as Daytona: re-run the menu
item after regenerating; never follow it with an overwriting `Dress Selected Package`.

## Texas: dressed after the real Texas Motor Speedway

`Draftmaster > Tracks > Texas > Author Texas (Real Layout)` (`Assets/Editor/TexasPackageAuthoring.cs`) dresses
the FortWorth package to match the top-down aerial (`Assets/RefImages/texas-aerial.png`, calibrated as in
`TexasOverlay.unity`: 0.8414 m/px, 0.24 deg, centre (-143.82, -265.85)). It does **not** touch the geometry,
the walls, the drawn or trained racing lines or the `FortWorthEnvironment` asset - those were hand-fitted to the
same aerial already (the trioval deliberately has no infield wall). What it lays:

- **One main grandstand** from the middle of turn 4 round the whole front stretch to the middle of turn 1, where
  the real one stops against the Speedway Club: 9 bent pieces (overlapping 1.5 m so no grass shows at the joints),
  34 m of seating 5 m off the road, then a 22 m white suites roof. The generic back-stretch stands are gone -
  Texas took its back-stretch seats out for Big Hoss TV in 2014.
- **Landmarks** as flat roofs with drop shadows: the Speedway Club (turn 1), the Lone Star Tower (turn 2), Big Hoss
  TV (a 66 m board at the middle of the back stretch) on the old grandstand deck, the service buildings behind
  it, and the infield garage buildings south of the paddock.
- **The infield**: paved from the box lane back to the far side of Infield Drive (garage compound, the infield
  car park on the turn 1 side, the care centre and skid pad on the turn 4 side), 14 m clear of the racing
  surface; the infield road course ("Holler Loop") across the grass in the south half. Grass stays between the
  front stretch and pit road.
- **The paddock**: Watkins Glen's, laid behind the straight of the infield pit road exactly as Daytona's is
  (`DaytonaPackageAuthoring.LayWatkinsPaddock`) - it lands on the real garage compound. Pit boxes run along the
  straight of pit road only (not its entry/exit arcs), on the infield side.

All of it is `TrackDressingShape` / `Grandstand` recipes that rebuild their meshes on load: visual only, no
colliders, nothing registered with the car physics. Re-running is safe (it replaces `Environment/Grandstands`,
`Environment/TexasDressing` and the pieces the paddock step places) and removes scattered scenery that ends up
under anything it lays. `... > Texas > Report Layout Over Aerial` writes `Temp/texas_layout.png` (the package over
the photo); `... > Texas > Capture Rendered Preview` writes `Temp/texas_preview_*.png` (the package as the game
draws it). Covered by `TexasPackageTests`.

### Texas apron (2026-11-27)

Texas has a 3.5 m apron along the bottom of the track like Daytona's (double yellow on the racing surface's
infield edge, paved apron, white line at the grass) - but **carved out of the old racing surface**, not added
beside it. `Draftmaster > Tracks > Texas > Carve Apron From Track Width` (`Assets/Editor/TexasApron.cs`, one-shot:
it refuses once the environment has an `Apron` strip) did it: every segment 3.5 m narrower and the centreline
1.75 m outward, so the outside edge and outside wall did not move (measured: <= 9 mm) and the paved band is as
wide as before. Turns grew by angle x 1.75 m (lap 2355.6 -> 2366.6 m); drawn racing-line points kept their place
on the ground, the 9 that landed on the apron pulled up to `SplineDriver.RoadEdgeMargin` above the yellow line;
the trained line (`Resources/RacingLines/FortWorth.json`, with its side lines) remapped onto the new lap and eased
off the apron; the infield wall offset grew by 3.5 m (same place) and the wall gaps in the turns kept their angle.
Pit road did not move (0 mm): its entry/exit offsets keep their angle and the new
`TrackInfoV2.pitStartLateralOffset` (-1.75) starts the pit lane on the old centreline.

Texas's ideal line turns left only (2026-11-27): `SplineDriver.TurnOneWayOnly` puts any point of an oval's optimised line that bends against the lap back on its neighbours' chord, and `FortWorth.json`'s `lateral` (what the racing-line ribbon draws) is that same driven line - the old trained one wobbled right at the T1->T2 join. Retraining Texas would put the trained line back on the ribbon.

## Building the whole calendar

`Draftmaster > Tracks > Build All Calendar Tracks` does layout, package and dressing for all 37 generated
venues in one press (Watkins Glen is skipped). Existing packages are left alone - the geometry inside them
is refilled in place, so GUIDs and hand-dressing survive. **Rebuild All Calendar Tracks (replace packages)**
throws the package prefabs away and regenerates them.

> **Do not wrap that loop in `AssetDatabase.StartAssetEditing()`.** It pauses importing, so the `.asset`
> written by `GenerateGeometry` cannot be loaded back by `BuildPackage` on the very next line. The first
> run of this did exactly that: 37 layouts were written, every package silently failed with "no layout,
> generate one first", and the summary still said "built 37".

`BuiltTrackAssetTests` guards that outcome by reading the assets **on disk** - length, width, closure, pit
lane, package wiring - rather than re-running the solver. It reaches them through `SerializedObject`,
because `TrackInfoV2` lives in Assembly-CSharp and an assembly definition cannot reference the predefined
assemblies.

## Making a superspeedway feel like one

`Draftmaster.Tracks.TrackTuning` holds what separates the types, keyed by `TrackKind` (a mirror of
`Draftmaster.Data.TrackType`), with per-track exceptions layered on top (Talladega drafts harder than
Daytona; Bristol eats tyres faster than Martinsville). Read it through `TrackProfile.Current`.

| | Superspeedway | Speedway | Short track | Road course |
| --- | --- | --- | --- | --- |
| Restrictor plate (solo top speed) | 190 mph (Talladega 194) | none | none | none |
| AI flat out all lap | yes | no | no | no |
| AI pack racing (lines, push, no backing out) | yes | no | no | no |
| Draft (tow) | 0.5 (Talladega 0.6) | 1.15 | 0.7 | 1.0 |
| Push from a line behind | 1.0 | 0.3 | 0 | 0 |
| AI side awareness (shying from a car alongside) | 0.15 | 0.6 | 0.45 | 1.0 |
| AI lanes | 3 fixed grooves 3.6 m apart (Talladega 4) | fitted to the road | fitted to the road | off |
| AI following (x headway) | 0.6 | 0.8 | 1.0 | 1.0 |
| Tyre wear | 0.7 | 1.0 | 1.5 | 1.25 |
| Caution proneness | 0.8 | 0.45 | 0.9 | 0.35 |
| Racing zoom | 26 | 22 | 16 | 20 |
| Car package grip | 1 (the plate solves it) | 0.8 | 0.7 (Bristol 0.8) | 1 |
| Car package yaw inertia (player car) | 1.3 | 1.3 | 1.3 | 1 |

Indianapolis is a superspeedway by type but races like an intermediate: no plate, no pack (`ForTrack`).

`TrackConditions.ApplyTrackTuning` (called from `AIPaceCalibration.ApplyFor` when a package binds) copies the
row into `TrackConditions`, which is what the physics and the AI read: `DraftScale`, `AiFollowScale`,
`AiLanes`, `PlateMph`, `TrackGripScale`, `AiFlatOut`, `AiPackRacing`, `PushScale`, `AiSideAwareness`,
`AiLaneSpacing`, `AiPackLanes`. Tyre wear, line spread, caution proneness, grid columns and zoom are still
unread.

### Keeping the pack together (2026-12-27)

Daytona and Talladega only (`AiPackRacing`), player and AI alike. Constants in `Draftmaster.Sim.PackAir`.

A full line runs 198 mph at Daytona and a car on its own 190, so anyone who slipped ~12 m off the line lost ground
for the rest of the race, and a car that pulled out alone never drew level.

- **Wake**: from 8 m to 800 m behind the next car (in full from 20 m), in any lane, the top speed has a floor of up to
  plate + 8% (205 mph), so a dropped car catches the pack. At 12 and 40 m the last dozen cars sat in single file 30 m
  apart, where the floor was worth no more than the line's own speed.
- **Slingshot**: a run builds over 1.5 s in the tow and is spent over about 5 s after pulling out (up to +8% top speed
  and 2 m/s2). `DraftCarry` runs at 12 s here, 6 s elsewhere.
- **Tow**: up to +10% top speed and 2 m/s2, and half a tow is worth three quarters of that (`PackAir.TowWorth`), so a car
  half a lane off the line or 45 m back in it still closes on it. At the plain 5% half a tow made 194 mph and the player
  was dropped with the draft gauge half full. The draft is worth all of it from 95% of the plate speed, not only at it.
  What an AI car asks for is still its own 6 mph, so the pack is no quicker.
- **Hot air**: every car ahead within 35 m, in its own lane or the ones beside it, warms the engine
  (`EngineTemp.PackHeatFrom`): in the middle of a three-wide pack it settles at up to 118 C, in the amber (from 115), and
  at the front at 107. Bumper to bumper heats at 0.7 C/s here, 0.33 elsewhere.
- **Hot engines**: at 122 C an AI car drops back to 11.5 m (at up to 4 mph), out of the push but inside the 13 m push
  link, and stays there until 119.5 C; the car behind leaves it alone meanwhile (`AIRacingBehaviour.CoolingEngine`). On
  these tracks the temperature holds at half a car length (`EngineTemp.PackHoldCarLengths`; three quarters elsewhere),
  so it is the pushing that heats an engine, not sitting in line.

Tuned in a standalone 40-car, 12-lap model of these formulas (8 seeds): first to last at lap 12 1243 m -> 141 m, cars
within 150 m of the leader 36 -> 39.5. Full Unity race (44 cars, 15 laps, two-car trains): first to last 270 m on lap 1, 181 m on lap 4, no spins. One race; before the pack work the field was 2235 m apart by lap 11.

### The car package: ovals and road courses run different cars

NASCAR brings a different package to an oval than to a road course, and so does this. With the road-course
grip (Cup24's 2.0 g x the 1.44 baked conditions) every oval was taken at or near the top speed - Texas's 3-4
held 213 mph on the centreline, the 1.5-milers barely lifted, and the short tracks lapped 15-25% under a real
lap - so the car felt glued down rather than heavy. `TrackTuning.packageGrip` / `packageYawInertia` are the
fix, applied by `ApplyTrackTuning` into `TrackConditions.PackageGripScale` / `PackageYawInertiaScale`:

- **Grip** multiplies `TrackConditions.Effective` (and so `AiEffective`), which every grip consumer reads - the
  player's and the AI's physics, the AI's speed plan, the racing-line overlay. AI and player lose the same share.
  The numbers came from a centreline lap model (Cup24's curves, `BankedGrip`, the generated radii and banking)
  against real Cup laps: x0.8 puts Texas at 29.4 s (real ~28.4), Charlotte 31.5 (30.0), Atlanta 30.9 (30.6),
  Dover 21.8 (22.9), Indianapolis 49.8 (49.5), before the racing line's wider radius; x0.7 on the short tracks
  still leaves Phoenix, Richmond and New Hampshire a little quick. In the headless lap sim an AI car at top pace
  lapped Charlotte, Texas, Bristol and Phoenix with no incidents at either grip, 5-13% slower on the package.
- **Yaw inertia** is the player's car only (`PlayerVehicleController`, the tyre-driven rotation - not how hard a
  hit spins it): slower to take a set into a turn and to snap back. The AI's steering is tuned on the road car.
- A **road course is exactly the road car** (`CarPackageTests` pins Watkins Glen's grip), a plated superspeedway
  keeps grip x1 because `RestrictorPlate` already solves its turns, and a track the catalogue doesn't know keeps
  the road car rather than inheriting the Speedway row's package.
- Tune live with the F1 handling tuner (`PackageGripScale`, `PackageYawInertiaScale` in its Global section).

### The plate

At Daytona and Talladega the whole lap is flat out and the race is the draft. `RestrictorPlate.Solve` makes
that true in the physics, for every car, AI and human:

- **The plate** is a solo top speed (`TrackConditions.PlateMph`); `PlayerVehicleController` clamps to it. The
  tow (`draftingTopSpeedGain x DraftScale`) and the push add to it.
- **The turns are given the grip to take it.** `TrackConditions.TrackGripScale` is raised until the tightest
  turn, in the lowest lane (5 m inside the authored radius), holds plate x (1 + full tow + full push) x 1.04,
  using the same `BankedGrip` and `AIGrip` maths as the physics and the AI's planning, at the *player's* grip.
  It scales both the tyre's peak and its cornering stiffness: with the peak alone a car flat out at Daytona ran
  7-8 degrees of slip and the AI's slide catch lifted for it. Daytona comes out at x1.60, Talladega x1.28.
- **The push.** `DraftAero.Push` counts the cars nose to tail behind a car in its lane (each within 9 m of the
  one in front). The car at the head of a line gets less drag (`RestrictorPlate.PushTopSpeedGain` 3% and
  `PushAccel` at a full push), so a long line runs faster than a short one and a car that pulls out alone
  falls back - unless its pusher goes with it.

### Pack racing (the AI)

With `AiPackRacing` on, `AIRacingBehaviour` races in fixed grooves off the centreline (`AiPackLanes`,
`AiLaneSpacing`) and `SplineDriver` lays its racing line on the centreline (an out-in-out line swung 7 m across
Talladega into every turn and dragged whole lines through the lanes beside them):

- **Flat out.** `SplineDriver` plans the turns at top speed and `SplineInputDriver` drives to the brain's
  target with the throttle wide open (`TargetMph`, not the accel-curve ramp, which held it at 30-40%). Lifting
  is proportional and gentle; full brakes only past `flatOutPanicMps` over target.
- **Bump drafting.** A car closes to `packFollowGap` (7.2 m centre to centre, `BumpDraft.LineGap`) on the car
  ahead in its lane and sits there; inside it, it eases no more than 2.5 mph under it. On the straights it goes
  right up to the bumper and leans on it for ~5 s at a time (`Draftmaster.Sim.BumpDraft`), closing the last few
  metres at 1-2 mph so it doesn't turn the car ahead round. Not in the turns, off a green, mid lane change, with
  a hot engine or behind a car backing off to cool one. On the run-in to a stage end or the flag (Stage racing, in
  `Docs/Race-Weekend.md`) shoves are longer, closer together and quicker, and engines run into the red.
- **One gap all the way round** (2026-12-28). It was 6.2 m on the straights and 8.5 m in the corners, and every car in the
  line had to find that 2.3 m on top of everybody's ahead of it: the tenth had to lose 23 m in the few seconds before
  turn 1. Lines folded up from the front at both turn entries, the back of them arriving 4-5 m/s too fast, in trains of
  up to eight or ten. A car also keeps its place to the second, third and fourth cars up its line
  (`BumpDraft.LineHold`, `AIRacingBehaviour.LineCap`), so a pair closing up or splitting ahead moves nobody behind it, and
  a line slowing down is seen from the back at once.
- **Two to a train** (`BumpDraft.MaxPushCars`). The third car hangs back at 8.5 m with a dab of brake (a lift alone
  doesn't shed anything in the tow of two cars), a car being pushed doesn't start pushing, and nobody pushes a car
  that is itself right behind another - the shove only puts it on that bumper. Long trains buckled into turn 1.
- **Too close** (`BumpDraft.CheckDecel`): arriving on a bumper more than 1.5 m/s quicker, or with the nose past it, a
  car brakes just enough. The pack's own pedal is gentle on purpose and gave 3% to a car about to hit at 3.5 m/s.
- **A push that goes wrong** (`BumpDraft.OverdoneShare`). Now and then, more often for an aggressive driver and on the
  run-in, a shove is made too quickly, not quite square, or held on into the turn. This is where most green-flag wrecks
  come from; the target is about one caution a race, the stage ones not counted. Never on the player's car.
- **What a crash does to the cars in it.** `VehicleCollision` works a hit out from both cars' speeds as of this step, less
  what this step's other hits have already taken: before 2026-12-28 one of the pair was a step out of date, and in a pile
  (the front car jammed against a third) the same hit was paid twice, throwing the striker backwards into the field
  (`CarHitMomentumSimTests`). A hard hit from behind also turns both cars (`Draftmaster.Sim.CrashTurn`, over 6 m/s, or 3.5
  into a car already wrecking): square boxes hit flat, so wrecks used to stack up nose to tail in a straight line. AI cars
  only, on every track. No car brings more speed to a hit than its own speedometer shows (`CarContact.Believable`).
- **Hit under the caution.** The field goes onto its paths behind the safety car the moment the yellow is out, and a car
  on a path cannot turn. A hard hit (over 14 m/s, `CrashTurn.KnockLooseMps`) puts it back on its own model
  (`FormationController.KnockLoose`) until it is straight again, then back in the queue at once: on its own model nothing
  keeps it off the car in front. Forced-crash Daytona races, cars collected after the flag: 11 with nobody knocked loose,
  17 at 8 m/s, 12 at 14 m/s. Having every car within 400 m of the crash brake at once at 9 m/s² was tried as well: 23, a
  pack that tight only runs into itself.
- **Called in to pit** a car goes down a groove at a time as each opens. With no hole beside it, it eases 3 mph under the
  line below (6 on its last lap of fuel, `PitLaneMove.LiftMps`) until one slides up; at the line's own speed none did.
- **Gaps are measured from where everybody was as the step began** (`SplineDriver.StepStartDistance`, marked by
  `OvalLaneDirector`). Cars move one after another inside a physics step, so for part of the field the car ahead read
  a step further on - 1.8 m at 200 mph, more than the air a bump draft is held at - and those cars drove into it.
- **Lanes are decided by flow** (`PackLanes`, every ~0.4 s): go with your leader when it moves (decided the
  moment it commits, ~85% of the time); move to a lane that is running quicker if there's a hole; pull out
  into an empty lane only with a run (or, on the bumper in the tow, on an aggression roll); tuck into a line if
  yours is empty. Once moving, a car goes all the way (`packLateralSpeed` 3.2 m/s) - nobody backs out.
- **A hole** (`PackLaneClear`) is judged on the speed the car will have once out of the tow, and counts cars
  already committed to that lane. A car following another treats a car committed to merging into its lane as
  already there.
- **Fearless.** The side-by-side push, contact push and contact scrub are scaled by `AiSideAwareness` (0.15),
  only a car really overlapping counts as alongside, and a driver's mistake wobble is a quarter size.

Measure with `PackRaceSimTests` (explicit): `DaytonaBaseline` / `TalladegaBaseline` (40 cars, 6 laps, three
rosters, double-file start), `PlateTrack` (one roster with hard contacts and slow-downs traced),
`DaytonaPair` (one car's controls over a lap), `TrackKinds` (one track of each kind). The summary now reports
throttle (flat-out share, lifts per lap, braking), nose-to-tail share, speed range, and contacts split into
nose-to-tail, side and hard (closing faster than `VehicleCollision`'s 3 m/s no-damage speed).

## The authored line: how anchors become a curve

`TrackInfoV2.BuildRacingLineAnchors` turns the segments' entry / apex / exit offsets into points and
`GetLateralAt` interpolates them. Since 2026-11-04 all three lines — ideal, leftmost, rightmost — are built the
same way, each from its own values:

- **Points come from corners.** Straights put no point on any line, nor do shallow bends (a same-direction run
  of turns under `racingLineCornerMinDegrees`, 12°). A straight's apex used to drag the line back to the centre
  mid-straight, so it weaved out of every corner. Tick `keepOnStraight` on a segment to pin its own values.
- **Corners less than `racingLineMergeGap` (100 m) apart run one arc apex to apex** — the first corner's exit
  and the next one's entry drop out (chicanes, doglegs, a tri-oval's kink pair). Touching turns are 0 m apart.
- **Longer gaps keep both points, held inside the gap** (each lead capped at 40% of it, so they never cross).
- **Long straights are driven straight.** Across a gap of `racingLineFlatStraightMin` (300 m) or more, each line
  from the corner's exit point to the next corner's entry point is a straight line, and the arcs either side
  are solved to finish/start lined up with it. Shorter gaps carry the arc across (Texas: the back straight is
  flat, the 160-215 m tri-oval gaps arc).
- **Each line is the minimum-curvature line through its points** — the line that turns least *in the world*.
  An offset held steady from the centre just copies the road (a tri-oval's straight-kink-straight); the
  minimum-curvature line keeps turning through the straights and bows out between kink apexes. With n the
  offset (right +) and k the road's curvature (left +), world curvature is about k − n'', and the line that
  minimises ∫(k − n'')² through the points is n = P + S: P'' = k (the road's bend integrated twice, taken
  against k less its lap mean so it is periodic) plus the cubic spline S through n_i − P(s_i) (periodic, or
  clamped to a long straight's slope). Exact and cheap — one tridiagonal solve per line.
- **Limits** (`ClampLine`: wherever a line leaves its bounds it gets a point on the bound at the worst spot and
  is re-solved, so it bends to meet the bound rather than being clipped; a stretch round a drawn point that is
  itself outside is left as drawn):
  - every line stays on the road (edge less `SplineDriver.RoadEdgeMargin`);
  - the **inside lane** (leftmost on a lap turning left) is never further in than the straight join of its own
    points — a long corner's minimum-curvature line otherwise cuts the infield between apex and exit — and never
    so far out the outside lane cannot fit;
  - the **outside lane** stays at least `racingLineMinLaneGap` (4 m) outside the inside lane. Without it the two
    met at Texas Turn 3's exit and on the front stretch;
  - the **ideal** stays off the apron (`racingLineKeepIdealOffApron`, on): never inside the inside lane (Texas
    Turn 3 cut 8 m in). It may run wide of the outside lane. Tick `racingLineKeepIdealInsideSideLines` to hold it
    inside both.

The `skipEntry` / `skipExit` / `skipApex` flags drop points from all three lines. Oval lanes
(`TrackBuilder.TryGetOvalLanes`) are built from the leftmost/rightmost lines, so they follow these rules too.
Covered by `RacingLineShapingTests` (on Texas: the tri-oval is one left-hand arc for every line, the back
straight is straight, the lanes stay 4 m apart, nothing leaves the road or cuts the apron). The game drives the
*trained* line where one is stored, so retrain a track (pinned: `Train Racing Lines Pinned To Anchors (Selected
Track)`) to see an authored change in a race.

## Training the racing line

The AI's line used to be asserted: the authored ideal (entry / apex / exit offsets on each segment),
relaxed toward minimum curvature. Minimum curvature is not minimum lap time. It rounds every corner
symmetrically, where a quick lap sacrifices entry to straighten the exit, brakes in a straight line and
gets on the power early — so the old line was both slower and, more visibly, *wrong-looking*: every car
tracing the same geometric arc.

So the line is now driven rather than asserted. `Draftmaster > AI > Train Racing Lines (Another Session)`
works through the track assets and, for each one, hands `RacingLineTrainer` a lap:

1. **Simulate.** The driven line's real curvature (Menger, on centreline + lateral) sets a cornering speed
   at every point, `v = √(r·a_lat)`. Friction-circle-limited acceleration and braking passes then relax
   that into speeds the car can actually reach and leave. This is the same model `SplineDriver` bakes for
   its speed profile — so a line that is quicker here is quicker in the game.
2. **Train.** Drive that lap over and over. Each trial nudges one stretch of road and keeps the change only
   if the lap came out faster. A road course takes 40,000–90,000 simulated laps and a couple of minutes; a
   short oval converges in a second.
3. **Store.** The winner is resampled to an even 2 m grid, read straight back out again, and *that* line is
   measured and written to `Assets/Resources/RacingLines/<id>.json` — see *What the storage grid costs*
   below for why measuring the stored line rather than the driven one is not a formality.

Three things decide how much time it finds.

**Coarse-to-fine.** A trial that moves 20 m of road cannot discover the shape of a corner: widening the
entry on its own lengthens the lap and slows it down, and only pays once the apex has come in to meet it.
Early rounds move a whole corner's worth of road at once and find the in-apex-out shape; later rounds shrink
down to polish where the apex sits. Fixed-width bumps found about a third of the available time.

**Two trial shapes, not one.** *Widen* is a raised-cosine bump: it pushes a stretch of road out or pulls it
in. On its own it can only make a corner rounder or tighter where the seed already put it — it can never
**move** an apex, and where the apex sits is the whole difference between a geometric arc and a driver's
line. *Shift* is the same window with its sign flipped either side of the centre, zero value and zero slope
at the centre and at both ends: it slides the line along the road, giving away entry to straighten the exit,
in one move. Each shape is tried at its full amplitude and at 40% of it, so a stretch that is nearly right
is not thrown away for an overshoot.

**Practice is cumulative.** Every session starts from the line the last one found, not from the authored
ideal, so clicking *Another Session* again is another practice session rather than a repeat of the first.
Later sessions skip the coarse end of the anneal (those corner shapes were found on session one) and stagger
their control points somewhere new, so the laps go where a settled line still has time in it. `refinePasses`
in each JSON is how many sessions that line has had; `baselineLapTime` is the authored line it started from,
so the gain quoted in the report is always cumulative and never resets. It is deterministic per session: the
same track, the same seed and the same session number always produce the same line, so a retrain is
reviewable and a test can assert on it.

`SplineDriver` picks the trained line up automatically as its **ideal**, and skips the minimum-curvature
relaxation when it does (relaxing a trained line would drag the late apexes straight back into the arc they
beat). `lineFactor` still blends off it toward the leftmost/rightmost lines, so the field still spreads
across the road. The guard is lap length: a line whose stored length no longer matches the sampled
geometry is rejected outright, because a line trained against an older shape of the road is worse than
none. **Retrain after regenerating geometry** — `Draftmaster > AI > Train Racing Lines (Another Session)`
puts missing and mismatched tracks at the front of its queue, so it is the same click either way.

Each file also carries a `trainerVersion`. That is the optimiser, not the file format: bump
`TrainedRacingLine.CurrentTrainerVersion` after changing how the search works and every stored line goes to
the front of the queue for a session under the new search, keeping the line it already has as its starting
point. Old files still load and still drive — they have just had less practice.

`Draftmaster > AI > Report Trained Racing Lines` prints what is on disk: the authored baseline, where each
line is now, the gain in seconds and percent, how many sessions it has had and how many laps are behind it.

### What the storage grid costs

The line the game drives is not the line the optimiser drove. It is stored on an even grid and read back
with a lerp, and that round trip is not free — not because the line moves (it does not; a few centimetres at
most) but because **curvature is a second derivative, and a second derivative does not care how close two
curves are, it cares how smooth they are.** The resampling error is a ripple one grid step long, and the
three-point curvature estimate works over a window *shorter* than that step, so it reads the ripple as
corners and the speed profile brakes for them.

The size of the effect depends entirely on how the track is sampled relative to the grid:

- **Generated tracks** — ovals and the road-course solver — come out sampled at roughly the grid spacing.
  The stored line lands on the samples it was written from and the round trip costs nothing measurable.
- **Watkins Glen**, hand-measured off satellite imagery, is sampled far finer. On a 3 m grid the round trip
  cost it **1.1 s a lap** — most of what training had found — off a 9 cm difference in where the line sat.

Refining the grid does not fix this on its own (the ripple gets shorter as fast as it gets shallower, so its
second derivative stays put) and neither does a smarter interpolant. What would fix it properly is
estimating curvature over a window comfortably wider than the grid — a change to `StepDistinct` in both
`RacingLineTrainer` and `SplineDriver.BuildCurvatureProfile`, affecting how every car reads every line,
trained or not. **That is worth doing and has not been done**; it wants a play-test, because it will raise
corner speeds slightly everywhere.

What *is* done: the grid is 2 m rather than 3 m, and the tool measures the line **as stored** and quotes
that. Where a session's find does not survive the round trip, the previous line is kept instead — so the
numbers in each file are what the game actually gets, and practice can never hand the AI something slower
than they already had.

### What it is worth, and what limits it

Across all 38 venues, training has found **71.6 s** of lap time over the authored line — a mean of 2.4%,
from about 2.2 million simulated laps. Road courses gain the most (Watkins Glen 7.3%, San Diego 4.9%,
Indianapolis road 4.7%, COTA 4.4%), short tracks a useful amount (IRP 4.9%, Richmond 4.7%), and the big
ovals almost nothing (Gateway 0.2%, Michigan 0.5%, Pocono 0.8%). That ordering is
correct and worth remembering: **on an oval the AI are not limited by the line.** They are up against
`VehicleInfo.topSpeed` and the per-segment `maxSpeed` the oval generator writes into each turn
(`OvalGeometry.CornerSpeedMph`). No line can beat a cap. If ovals need more pace, raise those — or
`TrackConditions.AiPaceMultiplier`, which stretches the whole longitudinal envelope rather than only corner
targets.

Training reads the **live** `TrackConditions` (`AiEffective` grip) and `VehicleInfo` off `Cup24`, so the
line reflects whatever the sliders are set to when the run happens. Dialling the field back down afterwards
with `AiGripMultiplier` / `AiPaceMultiplier` does not invalidate the line: it is still the quickest way
round, just driven slower, and `SplineInputDriver`'s live grip governor caps commanded speed against
whatever grip actually exists.

## Paddock sidecars

Venue markers and lot areas can also be placed as text: `Assets/Resources/Paddocks/<TrackId>.json`, built
into the package by `PaddockSidecar` when `TrackSceneLoader` loads it. The package's own objects always win.
Geometry to place against comes from `Draftmaster > Tracks > Export Geometry For Paddock Layout`, written to
`Tools/TrackExports/<TrackId>.json`; `Tools/paddock_sidecar.py` validates and previews. This is how paddocks
for the unauthored tracks get laid out in parallel overnight — format and workflow in
`Docs/Overnight-Lanes.md`.

## Files

| File | Role |
| --- | --- |
| `Assets/Scripts/Tracks/Core/RacingLineTrainer.cs` | The lap simulator and the coarse-to-fine optimiser that drives it: widen/shift trials, an amplitude ladder, and practice sessions. Pure maths, unit tested. |
| `Assets/Scripts/Tracks/Core/TrainedRacingLine.cs` | The stored line: resample, lookup, the length guard and the trainer-version guard. Plus the runtime cache. |
| `Assets/Editor/RacingLineTrainingMenu.cs` | `TrackInfoV2` + `VehicleInfo` → a lap the trainer can drive; measures what it is about to store and writes the JSON. |
| `Assets/Resources/RacingLines/<id>.json` | One trained line per track: the authored baseline, where the line is now, how many sessions and how many laps. Generated. |
| `Assets/Scripts/Tracks/Core/OvalGeometry.cs` | The solver: spec → segments, pit lane, corner speeds, closure check. Own asmdef, unit tested. |
| `Assets/Scripts/Tracks/Core/TrackTuning.cs` | Per-type feel numbers plus per-track exceptions. |
| `Assets/Scripts/Tracks/Core/TrackDimensions.cs` | Published length, width and banking for every venue on the three calendars. |
| `Assets/Scripts/Tracks/Core/RoadCourseGeometry.cs` | The road-course solver: residual curvature onto the links, exact closure by least-norm. |
| `Assets/Scripts/Tracks/Core/RoadCourseLayouts.cs` | The authored corner sequences, circuit by circuit (plus Pocono). |
| `Assets/Scripts/Tracks/Core/LapGeometry.cs` | A lap as straights and corners: does it close, and make it. Used by both hand-measured and traced geometry. |
| `Assets/Scripts/Tracks/Core/OsmTrackGeometry.cs` | Reading a shape out of a traced centreline: project, resample, smooth, segment. |
| `Assets/Editor/OsmTrackImporter.cs` | Trace JSON → a track asset's main line. Banking and width still come from `TrackDimensions`. |
| `Assets/Editor/LegacyTrackPort.cs` | The other way in: a legacy `TrackInfo` (Phoenix, hand-measured) ported to the spline system. |
| `Assets/TrackTraces/` | The committed traces, one JSON per venue, plus their provenance and licence. |
| `Assets/Scripts/Tracks/RoadCourseFactory.cs` | Adapter: solved road course -> `TrackInfoV2` asset. |
| `Assets/Scripts/Tracks/TrackCatalog.cs` | id → catalogue row, geometry asset, package prefab. DB first, seed list fallback. |
| `Assets/Scripts/Tracks/TrackSelection.cs` | Which track the next race scene builds. |
| `Assets/Scripts/Tracks/TrackProfile.cs` | Game-side view of `TrackTuning`. |
| `Assets/Scripts/Tracks/TrackPackage.cs` | Marks a per-track content prefab; binds it to the scene. |
| `Assets/Scripts/Tracks/TrackSceneLoader.cs` | Loads the selected package into the shared race scene. |
| `Assets/Scripts/Tracks/OvalTrackFactory.cs` | Adapter: solved geometry → `TrackInfoV2` asset. |
| `Assets/Scripts/Tracks/TrackGround.cs` | The ground plane, sized from the spline's bounding box. |
| `Assets/Editor/TrackAuthoringMenu.cs` | The `Draftmaster > Tracks` window and menu items. |
| `Assets/Editor/TrackDressingFactory.cs` | Ground, walls, grandstands and paddock, derived from the geometry. |
| `Assets/Editor/TrackSceneryGenerator.cs` | Scenery scatter: measures the package, runs the layout, writes `SceneryPiece`s; the `TrackScenery` inspector. |
| `Assets/Scripts/Tracks/Core/SceneryLayout.cs` | The scatter's occupancy-grid layout. Pure, unit tested (`SceneryLayoutTests`). |
| `Assets/Scripts/Tracks/SceneryPalette.cs` · `SceneryPiece.cs` · `TrackScenery.cs` | What to scatter; one self-drawing piece; a package's scenery root + settings. |
| `Assets/Editor/RaceSceneSplitter.cs` | Select / preview / edit the track a race is run at. Named for the one-shot split it used to perform. |
| `Assets/Tests/Editor/OvalGeometryTests.cs` | Lap length, closure, tri-oval, paperclip, racing line, pit lane, tuning. |
| `Assets/Tests/Editor/TrackDimensionsTests.cs` | Every venue solves: closure, length, width, corner count, no self-intersection. |
| `Assets/Tests/Editor/BuiltTrackAssetTests.cs` | The built assets on disk measure what they claim, and every package is wired. |
| `Assets/Tests/Editor/OsmTrackGeometryTests.cs` | A lap walked into points comes back as the lap that went in, noise and all; closure on both paths. |
| `Assets/Tests/Editor/RacingLineTrainerTests.cs` | The lap physics against a circle you can do on paper, and the optimiser's contract: never slower, never off the road, never a kink, same answer twice, and a session on top of a session still finds time. |

## The shared race scene

`Assets/Scenes/RaceScene.unity` is the scene every track loads into: the twenty-odd manager roots (player
car, `GridSpawner`, `PitLaneStart`, the directors, HUDs, camera, database) and **no road**. Every
`TrackBuilder` field in it is deliberately null — `TrackSceneLoader` fills them from whichever package
loads.

Watkins Glen is now just another package (`Resources/TrackPackages/WatkinsGlen.prefab`) and loads into
RaceScene like any other round. `Assets/Scenes/WatkinsGlen.unity` — the scene the split was copied from —
**was deleted**; keeping a second scene with a road in it around only invited editing the wrong copy. The
three every-track NPC markers that had been left behind in it (team liaison, chief strategist, PR manager)
were moved into `RaceScene`'s `NPCs` root first, so nothing was lost. The one-shot editor tools that
existed for the split — `RaceSceneSplitter.Split`, `RaceSceneNameFixup`, `WatkinsGlenCoverageAudit` — went
with it.

**To edit a track now:** open `RaceScene`, pick the track with `Select Track For Next Race...`, then
`Edit Selected Package In Context (Race Scene)`. That is the only place track content should be edited.

## Still to do

- **Wire `TrackProfile` into the sim** (draft, tyres, AI spread, camera), as above.
- **Per-track records and laps**: `TrackInfoV2.trackLaps` and the catalogue's `DefaultLaps` both exist and
  currently disagree in places. Pick the catalogue as the authority when the calendar starts driving races.
