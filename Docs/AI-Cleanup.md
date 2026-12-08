# AI cleanup: the before/after check

Cleaning up the race AI must not change what the cars do. `AIRecordedRunTests` runs ten short seeded sims on the headless
harnesses and compares each with a recording of itself in `Tools/AIRecordedRuns/`. A mismatch names the first step and
car that differ. The code as it was before the cleanup began is tagged `ai-cleanup-start` (local only).

All ten take about 90 seconds. The editor is frozen meanwhile.

## Running it

After every cleanup step:

1. Compile: `python ../Tokenmaxxer/unity_compile.py .`
2. In Unity, Test Runner > EditMode > `AIRecordedRunTests`. Over MCP: `run_tests` with
   `group_names: ["^AIRecordedRunTests\."]` (poll `get_test_job`; it times out while the editor is busy, so just ask again).

Have a scene with no track in it open, such as `TitleScreen`: test runs keep the open scenes loaded, and the check refuses
to run with a second road in the physics.

Over MCP, do not ask for the group `AIRecordedRun` without the rest of the name: that also runs `AIRecordedRunRefresh`,
which writes the recordings over.

## Reading the result

A pass says one of two things in the log:

- *the same to the last bit* - nothing changed.
- *the same as rounded in the file, but not to the last bit* - the arithmetic was reordered somewhere. Harmless, but a
  pure move or rename should not do it.

A failure looks like this (pit speed turned down 0.5% on purpose):

```
pitstop-FortWorth: first difference at step 500 (10.0 s), AdjacentBoxStop0: was 164.3/-2.74/45.0/p, now 164.2/-2.74/44.7/p
  also AdjacentBoxStop1: was 142.9/-2.74/44.9/p, now 142.9/-2.74/44.7/p
  exactly: step 477 (9.54 s), AdjacentBoxStop1: was 133.2/-2.74/50.4/p, now 133.2/-2.74/50.3/p
```

The four values are distance (m) / lateral (m) / speed (mph) / pit state: `-` on the track, `i` turning in, `p` on pit
road, `s` held in its box. The first lines come from the committed recording, which has a row every 25 to 250 steps (50
steps a second). The `exactly` line comes from a copy of every step in `Library/AIRecordedRuns/`, saved each time a run
passes on this machine; it is missing until the first pass. The whole failed run is there too, as `<name>.now.csv`.

*The settings differ* means a tuning value changed, which a cleanup must not do.

## What is recorded

| Run | Covers | Harness |
|---|---|---|
| `formation-WatkinsGlen` | Pit boxes, pace lap, green. 16 cars and the safety car | `FormationLapSimTests` |
| `caution-Daytona`, `caution-FortWorth` | Pit boxes, pace lap, green, 20 s at race pace, full-course caution, four cars stopping while pit road is open, doubling up, restart | `FormationLapSimTests`' field with the game's `FullCourseCaution`, `RacePositionTracker` and `PitStopController` |
| `green-Daytona`, `green-FortWorth`, `green-WatkinsGlen` | The dynamic cars: two wide to the green, 30 s in traffic, and on the ovals the first 8 s of a caution. 15 AI cars and the player's on Auto | `AutoPlayerFlagSimTests` |
| `wreck-WatkinsGlen` | Dynamic cars getting round a wreck that fills the road, under green | `WreckEscapeGreenSimTests` |
| `pitstop-Daytona`, `pitstop-FortWorth`, `pitstop-WatkinsGlen` | Two dynamic cars stopping in neighbouring boxes, under green | `AdjacentBoxStopSimTests` |

The harnesses call `AIRunLog.Begin` and `AIRunLog.Step`, which do nothing unless a recording is on.

## What is pinned or left out

Two runs of the same code match to the last bit. To get there, the recordings (not the game) pin:

- the random seed, the track's tuning, the session and the race phase;
- `FormationController.weaveHz` to 0: **the pace-lap weave is not covered**, as it reads `Time.time`;
- `SplineDriver.pairInsideOutsideShare` to 1: **the share of pairs that do not split inside/outside is not covered**, as
  which pairs those are comes from instance ids, different every run.

Also not covered:

- Physics contacts. The headless sims have no collision response, so damage, spins from a hit and blowouts never happen.
- The caution runs' cars are kinematic. Dynamic cars under a caution are only in the `green` runs, for 8 s. They end
  5 s after the restart's green with the field still at pace speed, so the getaway is only in the `green` runs too.
- `GridSpawner`, `AIDriverBinding` and everything else that only runs in Play Mode.
- `wreck-WatkinsGlen` runs without Watkins Glen's AI tuning, as its harness does.

## Refreshing the recordings

Only when the AI was **meant** to change, and never to make a cleanup pass. From a commit whose behaviour is right:

1. Run `AIRecordedRunRefresh.Record` in the Test Runner. It is explicit, so select it by hand; run one case to refresh one
   recording. Over MCP, use `test_names`, e.g. `AIRecordedRunRefresh.Record("green-Daytona")`.
2. Run `AIRecordedRunTests`: all must pass.
3. Commit `Tools/AIRecordedRuns/` with the change that made it necessary, and say why.

`AIRecordedRunRefresh.TwoRunsMatchExactly` runs each sim twice and compares every step to the last bit (about 3 minutes
for all ten). Use it after changing a harness, or when a run that should match does not.
