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
   (The tests are `[Explicit]`: the recordings on disk are from 2026-12-08 and the AI has changed since, so record first.)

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

# Who is leading

The rules are in `Draftmaster.Sim.RaceLeader` (engine-free; `RaceLeaderTests`, also in `Tools/HeadlessTests`).
`LeaderOnRoad` feeds it the cars on the road, `FullCourseCaution` the running order and `CautionLineup` the restart queue.
Ask one of these for the leader you mean; do not work it out again.

| Leader | Who it is | Ask | Used for |
|---|---|---|---|
| **Race leader** | First in the running order, skipping cars flagged as stopped (`CautionWatch`) or on pit road | `FullCourseCaution.RaceLeaderAt` | As a caution comes out: where to put a safety car with no pit lane to drive out of, and no caution if there is nobody to lead |
| **Pickup leader** | The same from the restart order, also skipping cars caught up in the crash | `SafetyCar.PickupLeader`, which `FullCourseCaution` keeps up to date until the safety car has it | The safety car crawls until this car is close behind and the move across is clear; everyone else drives past |
| **Restart leader** | Lowest slot in the two-wide line-up, or head of the restart queue before that | `CautionLineup.RestartLeader`, `LeaderOnRoad.TryRestartLeader` | The front row that cars late off pit road close up to; the wave-around if the safety car is already in |
| **Green leader** | Under a caution the restart leader. On the pace lap, or with no restart leader on the track, the front of the train: the car with the most empty road ahead | `LeaderOnRoad.GreenLeaderToLine` | Waving the green, and `SecondsToGreen` |

**Nobody gains a lap round the safety car** (2026-12-27). While it waits for the pickup leader the rest of the field
drives past it, but not a car that is further into the race than that leader (`CautionRules.MayPassSafetyCar`): it queues
behind the safety car and lets the leader by. One that gets past all the same has the lap taken off as the safety car
picks the leader up, and restarts from the tail (`CautionRules.LapsGainedOnSafetyCar`, `TailReason.PassedSafetyCar`);
the player too. Before this, P2 level with the leader at the flag drove round to the back of the queue a lap up.

**The free pass drives its lap back** (2027-01-02). Nothing is added to a lap count. Once the safety car has the leader, the
free pass (the first car a lap down at the flag) goes to the tail of the restart order and is waved round: the field and the
safety car move down to the inside at their own speed, it goes by on the outside (`FormationController.cautionWavePassMph`
over the train), then runs racing pace round to the back of the field (`CautionOrder.WaveStage`, `CautionLineup.StepWaves`).
The wave-arounds do the same once pit road has shut. The field does not double up until they are by, and the safety car stays
out one more lap (`maxExtraCautionLaps`) for one that is not within 100 m of the back of the field yet. The player has no speed
limit while waved round. Two rules keep it from sticking or causing a touch: a car level with a waved car and outside of it
drops back so that one can come out (`FallInSingleFile`), and a car still closing fast on the one ahead stays in line behind
it instead of moving low (`ClosingOnCarOutsideOf`). `FreePassSimTests` drives it at Texas, Daytona and Martinsville.

## Where they differ on purpose

- **Pickup and restart leader.** Normally the same car. The pickup leader also skips cars `CautionWatch` has flagged (8 mph
  or under), which hold their place in the queue until 3 mph: the safety car must not wait for a wreck. The restart
  leader goes by line-up slots, which are only set long after the pickup.
- **Restart leader and head of the queue.** A car that joins the head of the queue after the field has doubled up takes the
  last slot, so it does not lead.
- **Restart leader and front of the train.** A car just off pit road can be half a lap up the road with nothing ahead of it.
  Taking it for the leader waved the green on the back straight (Texas, 2026-12-07).

First on the position board (`RacePositionTracker.Order[0]`) is none of these: it may be stopped or in the pits. It is right
for scoring and display, which is what still uses it (race distance, mini-map, broadcast, the tutorial's crash).

## What each one was

| Before | Now |
|---|---|
| `FormationController.TryLeaderDistance` | Where the restart leader is: `LeaderOnRoad.TryRestartLeader` |
| `FormationDirector.LeaderToLine` | `LeaderOnRoad.GreenLeaderToLine` |
| `FormationDirector.LeaderDistance` | `RaceLeader.FrontOfTrain` |
| `FullCourseCaution.LeaderTrackDistance` | `FullCourseCaution.RaceLeaderAt` |
| `FullCourseCaution.RestartLeader` (really the pickup leader) | `FullCourseCaution.PickupLeader` |
| `SafetyCar.LeaderToPickUp` (a yes or no, not a car) | `SafetyCar.CanPickUpLeader` |
| `CautionLineup.RestartLeader` | The same, by `RaceLeader.RestartLeaderIn` |
| `CautionLineup.SettleRestart`'s own search for the leader | `CautionLineup.RestartLeader` |

Two differences cannot show in a race. The safety car's lookup now ignores a car on another circuit, as the others did.
`SettleRestart` used the order as of the last frame, and now uses the queue as it is.

## Left alone

A human's car on pit road counts as on the track when the front of the train is looked for, so on the pace lap it can be
taken for the leader. An AI car there does not count. Fixing it would change when the green waves, so it is not cleanup.

# Who is on pit road

The answers are in `PitRoad` (`Assets/Scripts/AI/PitRoad.cs`; `PitEntryEngageTests`, about 20 seconds). Pit road starts and
ends on the track, and there a car racing past is as near pit road as one in it. So ask `PitRoad`; do not measure how far a
car is from pit road. `PitEntryEngageTests.EverythingAsksPitRoad` fails if a script reads the flags underneath itself.

| Question | Ask | True for |
|---|---|---|
| **Committed** | `IsDrivingDown(brain)` | An AI car from the pit entry until it is handed back to the track, the ends on the track included. Its distances are along pit road |
| | `HasTurnedIn(brain)` | The same, and an AI car told to pit that is still on the apron short of pit road |
| **Physically on it** | `IsUnder(track, position)` | Pit road or its boxes under that point, and not the track. The track wins where they overlap |
| | `IsOn(brain, track, position)` | Any car: `IsDrivingDown` while the AI has it, or else `IsUnder` |
| | `IsAlong(lane, position, mph, reach)` | Within `reach` of pit road, unless it is on the track at more than 15 mph over the pit limit |
| **About to pit** | `IsStopping(pit)` | A stop booked, or being made |

## Who asks what

| Question | Callers |
|---|---|
| `IsDrivingDown` | Every loop over the AI field that wants only the cars on the track, or only those on pit road: `AIRacingBehaviour`, `FormationController`, `CautionLineup`, `SafetyCar`, `OvalLaneDirector`, `OvalPass`, `OvalTrain`, `RaceField`, `SplineDriver`, `DraftAero`, `PaceLapAssist`, `LeaderOnRoad`, `PitStopController`, `GrandstandRaceDirector`. An AI car about itself: those, `SplineInputDriver`, `PracticeAIStint`, `AIRetirement`, `PlayerVehicleController`, `DriveModeController`. Also `RacePositionTracker`, `TeamSwitchController`, `BroadcastController` and the diagnostics |
| `HasTurnedIn` | `FormationController` (who drives the car), `PitStopController` (whether a stop can still be called off), `SafetyCar` (whether it is out on the track), `AIRacingBehaviour` (a stalled car) |
| `IsUnder` | The human's car: `PitLimiter`, `PlayerPitService`, `PaceLapAssist`, `StrandedTow`, `SessionEndPitIn`, `RaceEndPitIn`, `SafetyCar`, `LeaderOnRoad`, `PlayerLapRecorder`. `AIRetirement`: a car the AI may have left there |
| `IsOn` | Everything that goes through the running order: `CautionWatch`, `FullCourseCaution`, `CautionLineup`, `LapTimingManager`. Also `RaceLogger` |
| `IsAlong` | Which lane a car is taken over on: `SplineDriver.EngageFromCurrentPose`. Cars in the way of one on pit road: the human's in `FormationController` and `SafetyCar`, stopped and retired ones in `PitStopController` |
| `IsStopping` | `DriveModeController`, `RaceTutorialDirector` |

`PitLimiter.InPitZone` is `IsUnder`, short of the pit exit line.

## What changed

- **A car racing past is not in the way on pit road.** `FormationController` and `SafetyCar` took a human's car for one on
  pit road if it was within 7 m of it, so the safety car could wait for cars going past on the track.
- **Nor is a car in line with the ends of pit road.** Those checks, and `PitStopController`'s for stopped cars, only
  measured how far across from pit road a car was, which is nothing for any car in line with it, however far off.
- **Texas's front-stretch apron is the track.** Where it meets pit road, at the pit entry and exit, a car on it was on both.
- **`RaceLogger`** asked the brain of a car a human was driving, which still says where the AI last had it.

## Left alone

- **A slow car on the track at the pit entry or exit, handed to Auto, is put on pit road.** Within 15 mph of the pit limit
  it could be pitting. Pace speed (60 mph) is within that on all three tracks, so Auto pressed low on the track there under a caution
  takes the car down pit road. Fixing it would change what Auto does, so it is not cleanup.
- `AIRetirement.PitBoxNearby` measures how far a broken-down car is from pit road, which is what it means to ask.
- `CautionLineup`, `PitLimiter` and `PaceLapAssist` measure how far down pit road a car is, having asked whether it is on it.

# Whose speed limit a car keeps to

## Before: who won

Every system wrote the same field, `SplineDriver.aiMaxSpeedMph`, and the last to write won. It stayed won after that system
had finished with the car, until another wrote. In practice they took turns:

| Phase | Where the car is | Who won | Because |
|---|---|---|---|
| Grid (PreGrid) | In its box | Nobody; the car is held | Nothing runs |
| Pace lap | Pit road and track | `FormationController` | The racing and pit brains only run once the race is on |
| | The safety car | `SafetyCar` | Nothing else writes to it, in any phase |
| Green | Track | `AIRacingBehaviour` | The formation only runs behind a safety car |
| | Pit road, for a stop or to park | `PitStopController` | It switches the racing brain off there |
| | Pit road or track, with no racing brain | The last limit the car had | Nothing else writes. The kinematic sims run on this |
| Caution | Track | `FormationController` | The racing brain only runs under green |
| | Still crashing, or out of fuel | `FormationController` (cruise speed), or the last limit the car had | The formation leaves it to its own model |
| | Turned in, not on pit road yet (an oval's apron) | `FormationController`'s last one | It has let go, and the pit brain has not started |
| | Pit road, for a stop | `PitStopController` | The formation leaves a car making a stop alone |
| | Pit road, for anything else | `FormationController` | The pit brain is idle |
| Practice, qualifying | Pit road | `PracticeAIStint` | It switches the racing brain off there |
| | Track | `AIRacingBehaviour` | The stint only writes on pit road |
| The player takes the car back | | No limit | `FormationController` or `PitStopController` lifts it |

**The lowest did not always win, and must not.** A car leaving its box is let go at 200 mph however low its last limit was, the
field drives off at the green although the pace lap's 60 mph was the last limit it had, and the racing brain lifts its own
limit altogether to get round a stopped car.

The weak spot was two of them running at once. Scripts with no set order run in any order, so a brain left on by
mistake would have undone the right one's limit, with nothing to show for it.

## Now: each has its own

`SplineDriver` holds one limit for each system (`Draftmaster.Sim.AISpeedLimits`, engine-free; `AISpeedLimitsTests`, also in
`Tools/HeadlessTests`). The car keeps to the highest one in this table that is set, whichever was set last and whichever is
lowest. `aiMaxSpeedMph` is private, so nothing can write to it from outside.

| Limit (`AISystem`) | Set by | While | Cleared |
|---|---|---|---|
| `SafetyCar` | `SafetyCar` (and `FormationDirector`, making one) | Always | Never: no other car has it |
| `Practice` | `PracticeAIStint` | On pit road in practice and qualifying | On the track, or switched off |
| `Pit` | `PitStopController` | On pit road for a stop or to park | On the track, on a pace lap, or switched off |
| `Formation` | `FormationController` | Behind the safety car | At the green, when turned in for a stop, or switched off |
| `Racing` | `AIRacingBehaviour` | Under green | Not under green, or switched off |

- **Read** the limit in force with `SplineDriver.SpeedLimitMph`; **set** your own with `SetSpeedLimit` and
  clear it with `LetGo`.
- **With none set, the car carries on at the last one in force.** That is how a limit stayed won before, and it is kept: there
  is no gap at the green or the pit exit between one system letting go and the next one starting. `aiMaxSpeedMph` is
  where it is carried, and where a prefab's own value starts.
- **`float.MaxValue` is a limit.** The racing brain sets it to say go, over what the pace lap left; clearing would carry that on.
- **When the player takes the car back**, `ResetSpeedLimits` drops them all.

A headless sim that stands in for a brain writes `aiMaxSpeedMph` by reflection. That works only while no system's limit is set.

## What changed

Nothing found. While one system has the car it is limited as it was; with two running at once, the higher in the table now
wins every time, where it was whichever ran last. No case of that turned up: each switches the other off, or waits for it.

# Who puts a car where it is on the road

A car is placed by three things: how far it is off its line (the tactical offset), whether it is on rails or driving
itself, and whether it is held in its box. `SplineDriver` keeps all three. Each can only be changed by the methods below,
so a handover from one system to the next has a name.

## How far off its line

The tactical offset (m, + right) is added to the car's line. Every system wrote to the field, `tacticalLateralOffset`, and
the last to write won.

| Phase | Where the car is | Who has it | How it got it |
|---|---|---|---|
| Grid (PreGrid) | In its box | Nobody | `FormationController` puts it back on its line |
| Pace lap | Pit road and track | `Formation` | By moving it: its column, and round stopped cars |
| | The safety car | `SafetyCar`, always | No other system runs on it |
| Green | Track | `Racing` | `FormationController` hands it the column at the green (`TakeLateral`). After a stop, by moving the car |
| | Track, holding an oval lane | `Racing`, but the car does not use it | The lane is the line. The swerve round a stopped car is `laneAvoidLateral` instead |
| | Pit road, for a stop or to park | `Pit` | Takes it on pit road: the offset becomes the car's pit-road lateral (`HandTacticalOffsetToPitRoad`) |
| Caution | Track | `Formation` | Takes it as it is, from `Racing`, and from `Pit` after a stop. From an oval lane, where the car is: `OvalLaneDirector` works out how far that is off its line |
| | Still crashing, or out of fuel | `Racing` or `Formation`, not moving it | The car is on its own model |
| | Turned in, not on pit road yet (an oval's apron) | Nobody | `FormationController` has let go |
| | Pit road, for a stop | `Pit` | As under green |
| | Pit road, for anything else | `Formation` | The pit brain is idle |
| Practice, qualifying | Pit road, coming in | `Practice` | Puts it back on its line |
| | Track | `Racing` | By moving it, once `PracticeAIStint` has let go |
| Auto, or a team switch | Track | `Racing`, then `Formation` if behind the safety car | `AIHandover` hands it how far off its line the player was (`FoldMergeIntoTactical`) |
| | Standing on pit road | `Pit` | `PullOutOfBox`: the offset becomes its pit-road lateral |
| The player takes the car back | | Nobody | Each brain lets go as it is switched off |
| Retired to its box, towed, or parked after the race | | Nobody | Put back on its line (`SnapToPitBox`, `HoldInPitBox`) |

Now:

- **Read** it with `SplineDriver.TacticalOffset`, and who has it with `TacticalOffsetOwner`.
- **The system that has the car moves it** with `SetTacticalOffset`. That also takes it from a system that gives way to it,
  in the order of the speed limits (`AISystem`): `Racing`, `Formation`, `Pit`, `Practice`, `SafetyCar`. A system it
  outranks is not heard.
- **A handover the other way** is `HandTacticalOffset`, carrying on from where the car is or from an offset given. Or the
  one that has it lets go (`LetGo`, which also clears its speed limit), and the next to move the car has it.
- **The offset always carries on.** Unlike the speed limits there is one, not one for each system: a car is where it is.
  `LeaveTacticalOffset` is nobody's, and puts the car back on its line unless told otherwise.

The rules are in `Draftmaster.Sim.AIOffsetOwner` (engine-free; `AIOffsetOwnerTests`, also in `Tools/HeadlessTests`).

Nothing found to change: no two systems moved a car at once, but for the pit brain and the formation on the one step
after a stop under a caution, where the formation still wins.

## What moves it

Either the car's own dynamic model (`PlayerVehicleController`, steered by `SplineInputDriver`), with `SplineDriver` only
working out where it should go, or `SplineDriver` itself, which places it on its path. The field is
`externalMotionController`.

| Phase | Where the car is | What moves it | Set by |
|---|---|---|---|
| Spawned | | The model. `SplineDriver` for traffic and a kinematic online field | `GridSpawner`, `NetworkedAICar` |
| | The safety car | `SplineDriver`, always | `FormationDirector` |
| Grid (PreGrid) | In its box | The model, held where it is | `FormationController` |
| Pace lap | Pit road and track | `SplineDriver` | `FormationController`, as the phase starts |
| Green | Pit road and track | The model, from the pose `SplineDriver` had it in | `FormationController`, as the phase starts |
| Caution | Pit road and track, stops included | `SplineDriver`, from where the model had it (`EngageKeepingLane`) | `FormationController`, as the phase starts |
| | Still crashing | The model, until it has stopped or 8 s | `FormationController` puts off the handover |
| | Out of fuel | The model | `FormationController` hands it back |
| | Broken down | The model | `AIRetirement` hands it back (`LeaveTheQueue`) |
| Practice, qualifying | Pit road and track | The model | `GridSpawner` |
| Auto, or a team switch | | `SplineDriver` latches on to where it is (`EngageFromCurrentPose`), then the model in the same step | `AIHandover`. Behind the safety car `FormationController` takes it on from there |
| The player takes the car back | | The model, with `SplineDriver` switched off | `AIHandover` |

A kinematic car (`FormationController.kinematic`) is `SplineDriver`'s in every phase.

Now:

- **Read** it with `SplineDriver.MovedByModel`.
- **Hand the car over** with `HandToModel` or `HandToSpline`. Whoever does it also switches the model on or off.
  `SplineInputDriver` calls `HandToModel` as it is switched on, so for a car that has one, switching it on is the handover.

Nothing found to change: only `FormationController` and `AIRetirement` change it during a race, and `AIRetirement` switches
`FormationController` off first.

## Whether it is held on pit road

A held car (`pitStopHold`) stops on pit road and stays. `SplineDriver` holds one itself as it reaches its stop line
(`pitParkDistance`), which keeps a car that arrives late from rolling on into the next box. A car there for good is parked
as well (`parkedHold`).

| When | Held by | Released by |
|---|---|---|
| A stop, green or caution | `PitStopController`, at its box | `PitStopController`, once it is serviced and the way out is clear |
| Auto takes a car standing on pit road | `PitStopController` (`PullOutOfBox`) | The same |
| The player takes the car back during a stop | | `PitStopController` (`ReleaseForHuman`) |
| After the race | `PitStopController`, and parked | Not released. The player's car: `PitStopController` as the AI brings it in (`ParkNow`), `PitLaneStart` as it is put in its box or out on the line |
| Retired to its box, or the race skipped to the end | `SplineDriver` (`SnapToPitBox`), and parked | Not released |
| Practice, qualifying: a run is over, or the car is towed in | `PracticeAIStint`, and parked | `PracticeAIStint`, for its next run. The player's car: `SessionEndPitIn` |
| The safety car has gone in | `SplineDriver`, at its stop line | `SafetyCar`, for the next caution |
| On the grid (PreGrid) | Not held: `freezeUntilFormation` keeps it still | The pace lap |

`FormationController`, `AIRacingBehaviour` and `OvalLaneDirector` never hold or release a car, so a held one stays with the
system in the table through any change of phase.

Now:

- **Read** it with `SplineDriver.HeldOnPitRoad`.
- **Hold** the car with `HoldOnPitRoad`.
- **Release** it with `ReleaseOnPitRoad`, or `Unpark` if it may be parked. Both lift the stop line too: every release did,
  as a car released on its stop line is stopped by it again on the next step.

Nothing found to change. `pitParkDistance` and `parkedHold` are still written directly, to lay a stop line and to park.

# What the racing brain does each step

`AIRacingBehaviour.FixedUpdate` is a list of parts, each its own method, in the order they run. Read it there. The methods
follow it in the same order.

- **The order is the priority.** Each part changes what the ones before it left, so a later one has the last word: the player's
  lane beats a blue flag, and recovering from a stall beats both.
- **`Step` is what they hand on**: where to be across the road, the speed cap, the pass. It is made afresh every step and passed
  by reference, so it costs no garbage. Anything that has to last longer is a field.

Nothing changed: the code was moved as it was.

# What the formation brain does each step

`FormationController.FixedUpdate` is set out the same way, with its own `Step`. First whether the car is its to drive (one still
crashing, in for a stop or out of fuel is not), then pit road, how fast, where across the road, and last the planner, which
keeps it off the cars around.

Nothing changed: the code was moved as it was.

# What the pit brain does each step

`PitStopController.FixedUpdate` picks one method for where the car is in its stop:

| State | Method |
|---|---|
| `Racing` | `DecideToPit` |
| `HeadingToPit` | `RunInToPitRoad` on the track, `DriveToBox` on pit road |
| `Servicing` | `WaitForService` |
| `Leaving` | `WaitForGap` in the box, `PullOut` on pit road, `RejoinTrack` back on the track |
| `Parked` | `StayParked` |

`DriveToBox` is the long one: a list of parts in the order they run, handing on a `BoxRun` as the racing brain's do a `Step`.

Nothing changed: the code was moved as it was.

# Where to find things in `SplineDriver`

It is one class in ten files. `SplineDriver.cs` has the step (`FixedUpdate`), what the parts share, and a list of the other nine
at the top.

- **Every field Unity saves stays in `SplineDriver.cs`**, new ones included, so their order never depends on which file the
  compiler reads first.
- Everything else goes in the file for its job, private fields too.

Nothing changed: the code was moved as it was.
