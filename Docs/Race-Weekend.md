# The race weekend

A weekend is three days at one track, played as **six half-days**: Friday morning and afternoon, Saturday
morning and afternoon, Sunday morning and afternoon. Three championships share the venue — **Trucks**,
**National** and **Cup** — and the player is entered in exactly one of them. Their own practice, qualifying
and race are the only sessions they drive; the other two championships' six sessions are things to go and
watch, and everything else in the three days is what actually fills a driver's time: strategy meetings,
media, signing sessions, sponsor obligations, and on race day the mandatory drivers meeting and the walk
down the intro stage.

**You do not have to open anything.** Arriving at a track puts the day and time under the spawn card
("Watkins Glen - RV" / "FRIDAY - 9:30 AM").

**The first morning starts with nothing booked.** You wake up to an alarm in your own motorhome and the
objective strip is empty — the day is handed over by a person, not by the sheet. Step out of the door and
the team liaison walks over to tell you where you are due, and *that* is what books it and puts the marker
up. From then on the weekend leads itself: follow the marker, do the thing, and the next booking is already
live with its own marker before the result card has faded. `T` travels you there if you would rather not
walk.

**Friday and Saturday end in bed.** When the last thing on a Friday or Saturday afternoon is done, the sheet
does not roll itself over to the next morning (it still does at lunchtime). A toast says the day is done,
the marker points at your motorhome and then at the bed inside it, and the bed gets a prompt — `E` / pad
interact, or tap it on a phone. Sleeping fades to black, moves the clock to the next morning, puts you
beside the bed and plays the same alarm-and-card wake-up the career opens on; then the day's first booking
goes up. Rule: `Core/WeekendBedtime.cs` (tested in `WeekendBedtimeTests`), checked in
`WeekendDirector.BookNextUp`; runtime: `PitLaneStart.GoToSleep` / `StepBedtime`, `BedInteractable` (built
on the room's `Bed` by `RVInterior`). The F10 sheet's SKIP button still jumps the night without sleeping.

**Your phone goes off on the way to the briefing.** The first booking is the crew chief's strategy briefing
at the pit box. 280 m short of it (`ChiefCheckIn.TriggerMetres`; just after setting off from the RV at
Watkins Glen) the phone bleeps, the chief texts to ask where you are, **the driver stops where they
stand**, and a control hint reads **`P` - Check your phone** (View / Create on a pad) until they take it out.
The phone opens with MESSAGES highlighted, reading "1 unread message". **Hold to run is taught after that**,
once the phone has been put away again — `PitLaneStart` holds the run hint while
`ChiefCheckInBeat.HoldsRunHint` is true, which is the whole walk to the briefing until the lesson is over.
Putting the phone away also offers **Optional — Find the team e-scooter** (`ScooterErrand`): the team scooter
is parked beside your RV (`EScooterSpawner`), and riding it is the quick way across. Optional objectives
(`OptionalObjectives`) get their own light-blue marker at the screen edge alongside the booking's, and a line
under OPTIONAL in the phone's Tasks app; the quest strip and Tab only ever show the booking. The errand ends
when you step on the team scooter or the briefing stops being the booking.
The stop applies in every build (`ChiefCheckInBeat.HoldPlayerForPhone`), not only the demo. Once per save;
it holds off while a conversation, a wipe or a menu has the player, and it does not fire if `T` dropped you
straight at the pit box (the beat stays armed for the next briefing walk; the run hint is released as soon
as the briefing stops being the booking). Rule and
words: `Core/ChiefCheckIn.cs` (tested in `ChiefCheckInTests`); runtime: `ChiefCheckInBeat.cs`. Re-armed by
**Draftmaster > Demo > Re-arm The Opening**; **Draftmaster > Demo > Send The Crew Chief's 'Where Are You'
Text** fires it on the spot in play mode.

Who hands the day over is a flag on the NPC (`givesTheDaysObjective`), not a hard-coded role — see
`Docs/Editor-Handbook.md` §17b. With nobody claiming it, the weekend goes back to booking the next thing
itself the moment the paddock's cast is up.

Press **F10** to open the timetable when you want to change what you are doing — it is also on the pause
menu and on the phone (`SCHEDULE` tile). It no longer opens itself over your
first steps.

---

## 1. What the timetable looks like

The schedule screen is six half-day tabs across the top, everything booked in the selected half-day down
the left, and the highlighted booking down the right with the button that commits to it.

The clock at the top right is what makes it a schedule rather than a menu. Every booking has a **start time
and a length**. Doing something moves the clock to the end of it, and anything in that half-day that started
before the clock and was never attended is **MISSED**. Two things booked over the same hour cannot both be
done — the rail says `CLASHES WITH …` so the trade is visible before you commit.

Row markers:

| Mark | Meaning |
|---|---|
| `[ ]` | available, optional |
| `[!]` | available, an **obligation** — skipping it costs money, appeal or sponsor mood |
| `[x]` | done |
| `[-]` | missed |

Gold rows are your own sessions. `SKIP TO <next>` gives up the rest of the half-day and moves the day on;
everything left unattended in it is swept up as a no-show first. Optional bookings it walks past are no
longer free: each takes a small toll from the meter it belongs to (`WeekendSkip.TollFor` — team morale for
your own sessions and team meetings, press for media, fan appeal for signings, sponsor mood for sponsor
duties; somebody else's session and an hour off cost nothing). At the circuit the skip then fast travels you
back to your motorhome — `WeekendDirector.SkipAhead` reloads the race scene with nothing routed, which always
opens in the RV — and a summary card lists what was skipped and what every meter lost.

**Career mode** (title → OPTIONS → CAREER → CAREER MODE) trims the sheet: **Full** is everything above;
**Minimal** keeps your practice, qualifying and race plus the team meetings that change the car (strategy
briefing, debrief, the first weekend's orientation); **Driving Only** keeps just the three sessions. Rules in
`Draftmaster.Weekend.CareerModes`, applied by `WeekendTimetable.ApplyCareerMode` each time `WeekendDirector`
builds the sheet. Removed bookings never route, pay or fine; anything already attended or missed stays. It
trims the sheet, not the paddock — the walk to the car is still there. Tests: `CareerModeTests`.

**Slimmed (2026-10-04).** The **hauler parade is gone** — `ActivityKinds.IsRetired`, dropped from every
weekend generated or authored by `WeekendTimetable.ApplyHouseRules` (the enum value stays so old ledger ids and
plan files still parse; the generator's "charity fun run" used the same kind and went with it). **Somebody
else's practice and qualifying are optional** (`ActivityKinds.IsOptional`): still on the F10 sheet to book,
but `WeekendSchedulePlan.NextWorthDoing` never routes you to one, and they carry no penalty for not going.
Their race is still routed as before.

**The demo spreads the quests out (2026-11-17).** The four demo-calendar venues — Daytona, Texas
(`FortWorth`), Watkins Glen, Martinsville, in that order since 2026-12-15 (Daytona took over as the opener) (`Draftmaster.Tracks.DemoCalendar`) — do not each run the
whole generated sheet. Each round keeps every session (yours and the two championships you watch), the team
meetings (briefing, debrief, race plan) and the race-day drivers meeting and intros, and carries **one quest
a day** on top (`WeekendTimetable.BuildRoundQuests`, picked by the `demoRound` argument `WeekendDirector`
passes from `DemoCalendar.RoundOf`):

| Round | Friday | Saturday | Sunday |
|---|---|---|---|
| Daytona | Sponsor Photo Shoot | Press Conference | VIP Grid Walk |
| Texas | Pit-Stop Challenge | Radio Row | Grid Walk Interview |
| Watkins Glen | Signing Session | Suite Meet & Greet | Broadcast Hit |
| Martinsville | Media Availability | New Livery Reveal | Podcast Taping |

The opener's three moved to Daytona with the opener slot (Watkins Glen took Daytona's old three); Texas and
Martinsville kept theirs. No quest repeats across the four, each round has one sponsor duty and at least one media appearance, and
times sit clear of a Cup driver's own sessions and meetings (the VIP grid walk follows the player's race
morning, so a truck or National driver has it on Friday or Saturday). Any other track — a travel-map detour —
still gets the full generated weekend. With fewer bookings a round with no shoot reads as "never had one"
for the sponsor-poach beat (`PhotoShootProgress`). Tests: `DemoRoundQuestsTests`.

**Scouting.** The reason to watch: every driver's stats on the RV laptop (garage sheet) read `??` until
scouted. A session uncovers some for every driver in its field — your own practice 1, qualifying 1, race 2
(4 a weekend, so your field is fully known on the 5th weekend); a watched session of another series 1. What
it shows first is what it would show (qualifying → QUALIFYING, race → racecraft, practice → this track type's
aptitude), then a fixed per-driver order. Rules `Draftmaster.Weekend.DriverScouting` (pure, tunable constants),
save `ScoutingLedger` (`scout.<NAME>` bitmask per driver, wiped by CareerReset), hooked in
`WeekendDirector.Finish`/`FinishRoutedSession` — the result card says how many stats were uncovered. The
National (Xfinity) and Truck fields are the real 2025 full-time entry lists (`SeriesEntryLists2025`, real
numbers, teams, makes, ages; talent order from each driver's record in that series). They have no rows in the
Drivers table, so `SimulatedField` gives them stable generated ratings for the laptop. Real careers are kept
per driver per series (`SeriesCareers2025`, Tests: `RealSeriesFieldsTests`). Tests: `DriverScoutingTests`.

**SKIP TO HERE (phone SCHEDULE).** Tap a booking on the phone's calendar (or left/right + confirm) for a card:
what it is, when/where, fee or no-show cost, and SKIP TO HERE. `WeekendSkip.CanSkipTo` allows only forward
skips to something still to come and refuses to pass one of your own unrun driving sessions (skipping *to* one
is fine); `SkipToActivity` moves the clock to the booking's start, charging everything in between exactly like
the half-day skip. `WeekendDirector.SkipTo` books the target as the objective and fast travels to the RV with
the summary card. The pause menu's WEEKEND SCHEDULE row was removed — the phone is the schedule (F10 still
opens the full sheet). Tests in `WeekendSkipTests`.

**Developer weekend panel.** Turn on `Esc > Debug stats` and a `[+] WEEKEND` box appears under the FPS readout
during a career weekend (host only; `WeekendDebugPanel`). **SKIP QUEST** credits the current objective — the
session being driven, or the booking the marker points at — as attended with a neutral outcome and books the
next one (`WeekendDirector.DevSkipQuest`; refused mid-conversation or while sat in a grandstand; a session
skipped from the car lands back at the RV, with no race result or classification). **JUMP TO** lists every
booking; picking one moves the weekend straight there, forwards or back — everything before it counts as
attended, everything from it on is reopened, no penalties, tolls or outcomes — then fast travels to the RV
with it booked (`WeekendDirector.DevJumpTo` → `WeekendLedger.DevJumpTo`). `END OF WEEKEND` walks off Sunday.
Tests in `WeekendDevJumpTests`.

## 2. The session schedule

This is the shape of a modern compressed stock-car weekend: all three championships practise on Friday and
the trucks race that night, the second-tier cars qualify Saturday morning and race Saturday afternoon, and
the top series qualifies Saturday afternoon before racing Sunday. **Every series practises on Friday**, so
whichever one you are entered in, the first day of the weekend always has a session in it - Cup practice
slots between the truck qualifying that ends at 14:00 and the National practice that picks up at 15:00.

| | Practice | Qualifying | Race |
|---|---|---|---|
| **Trucks** | Fri 10:00 | Fri 13:00 | **Fri 19:00** |
| **National** | Fri 15:00 | Sat 09:00 | **Sat 16:30** |
| **Cup** | Fri 14:00 | Sat 14:00 | **Sun 14:00** |

Whichever row is yours becomes drivable and the other two become `WATCH`. The two mandatory race-day beats
are placed **relative to your own race**, not to Sunday: the drivers meeting is two hours before your green
flag and driver introductions are thirty minutes before it. A truck driver's race day is Friday, and their
Sunday is two other people's races to watch.

Change which championship you are in with the `SERIES:` control in the schedule footer. It is only
available on a weekend nothing has happened in yet — once Friday morning has been spent you are in the
series you are in.

### The circuit belongs to whoever is running

**Cars are on track for a session and at no other time.** The table above is not just the player's
calendar — it is who has the circuit. During the truck practice the trucks are out; during Cup qualifying
the Cup cars are out; and at 09:30 on the Friday, when the player is walking to a sponsor's awning, the
track is empty, because every other driver in the paddock is doing the same kind of thing.

Which of the two it is does not depend on the player's seat. `WeekendTrackSessions.RunningAt(sheet, slot,
minute)` reads the booking with cars on it straight off the timetable, so a `watch-*` row counts exactly as
much as a `session-*` one: a Cup driver stood at the fence on Friday morning sees the truck field go past,
and **cannot take part in it** — the pit-lane prompt only offers the car for the player's own booked
session, and the TEAM panel offers nothing outside it.

| What the clock is on | What is on track |
|---|---|
| The player's own practice / qualifying / race | The full field, the formation lap, the session's director — the normal race scene |
| Another championship's session | That series' cars, circulating; the player is on foot and can only watch |
| Anything else — meetings, media, signings, sponsors, rest | Nothing. The player's own car is parked scenery in the pit box |

`GridSpawner` follows the sheet rather than the scene load: it subscribes to `WeekendLedger.Changed`, so an
obligation that runs to 10:00 ends with the trucks already going past, and the field is cleared again the
moment the session it belongs to is over. Somebody else's field is deliberately much cheaper than the
player's — `ambientCount` cars (16 by default, against a 43-car race) on the kinematic `SplineDriver`
brain rather than the full dynamic model, in that series' own carset (`cts25` / `xfi25` / `cup26`).

**A race watched from the grandstand is the exception: it runs the full dynamic model**, the same
`PlayerVehicleController` + `SplineInputDriver` pipeline as the player's own field
(`GridSpawner.DriveWithDynamicModel`). The player is not driving, so it costs no more than their own race,
and pack racing needs it — the restrictor plate, flat-out turns, the tow the pack brain reads and the push
all live in the dynamic car; on the kinematic brain a Daytona truck field strung out single file from the
green. The whole grid rolls off the last corner at one speed (the slowest slot's race pace), not each car
at its own pace, which had the front row pulling away from rows still in the corner.

It keeps the watched field's racecraft (`AIRacingBehaviour.RaceAsWatchedField`: 5 m pass step, close
headway, 3 s commitment) so it still races, but on the dynamic model that put nearly every car on a pass
at all times, and the ones on the outside held the 5 m step round the whole corner — at Watkins Glen the
field missed Turn 1's apex by up to 4.7 m (2026-10-28). So the dynamic watched field also turns on
`cornerPassNeedsOverlap`: on a road course, a pass not alongside the car it is on by the braking zone of a
real corner (line radius under `cornerPassRadius`, `cornerPassLeadSeconds` ahead) is given up and the car
takes the line behind. Widest at the apex 3.9 m outside the line → 1.0 m; places changed in 150 s 41 → 15
(the player's own field: 10–19). Ovals race in lanes and are untouched; the player's own field has the
switch off. Measured by `GrandstandRaceSimTests.TurnOneApex_Dynamic_WatkinsGlen` (diagnostic) and locked by
`TheDynamicWatchedField_TakesTurnOneApex_AtWatkinsGlen`.

**The handover happens behind a blackout.** Giving pit road from one championship to the next is a lot of
things moving at once — a field cleared off the lap, another one stood up around it, the box ladder
refitted, and a crew and a pit stand rebuilt in the new colours on every box — and watched from the paddock
it read as the world glitching rather than as a session starting. So `GridSpawner` now calls
`WeekendTrackChangeover.Begin()` the moment it has claimed a handover and waits at `HoldingOff` until the
screen is black; it clears, spawns and refits behind that, then `Done()` fades back up. The objective for
the session that just took the circuit (`WeekendObjectiveHUD`'s marker, strip and banner) is held for the
same window, so **"head to your Cup practice" goes up over a pit lane that already has the cars and the
crews in it**, rather than being pulsed at a black rectangle while they are still being stood up behind it.

The decisions are pure and tested in `WeekendHandover` (core assembly, `WeekendHandoverTests`): it only
wipes for a player **on foot in the paddock** — never in multiplayer, never from a grandstand seat (that
owns the camera and runs its own wipes), and never over a fade something else already started. It also
waits for the player to be free — a result card up, a panel open, mid-conversation — before taking the
lights off them, and gives up after `WaitLimitSeconds` (15 s), at which point the handover just happens in
the open, exactly as it did before. Sitting black is capped at `StageLimitSeconds` (6 s), so a spawner
destroyed mid-handover cannot leave the screen dark.

## 3. What you can do with the rest of the time

**Every obligation is a place you walk to.** Committing to something on the sheet does not run it — it
books it. The schedule closes, an objective strip appears at the top of the screen naming the place and the
distance left, and the obligation itself starts when you are stood there and press the action button on
whoever is waiting. The world stays live throughout: nothing freezes, the crowd keeps moving, and you can
walk away mid-sentence, which counts as not having done it.

| Where | What happens there |
|---|---|
| **The pit box** | The pre-weekend plan meeting with the crew chief, where a broadcaster catches you for a media hit (on a radio-row weekend a reporter walks over and asks you to name one of four drivers from your field — a compliment or a dig, moving your relationship with whoever you name; `RadioRowContent`), and the race-day VIP grid walk with the car. |
| **Your motorhome** | Session debriefs and the race-morning race plan, with the engineer sat in the cab's passenger seat by the satnav (`DebriefSeat` in `Resources/OnFoot/RVInterior.prefab`). |
| **The drivers' room** | The drivers meeting and the press conference. A top table, and a chair for every driver entered in all three championships. |
| **The fan fence** | Signing sessions. A barrier along the public edge of the paddock with the crowd behind it — you sign from the inside. |
| **The hospitality tent** | Sponsor appearances and photo shoots, under the awning in the middle of the paddock. |
| **The intro stage** | Driver introductions, on the platform at the end of pit road. |
| **A grandstand** | Watching somebody else's session, sat in the crowd with the cars going past. |

`T` travels you to the venue if you would rather not walk. The clock cost of a booking is the hour it
takes, charged when it is done — the walk is free either way.

**The chain.** `WeekendSchedulePlan.NextWorthDoing()` is the one line of the sheet that matters at any
moment: the earliest booking that is not done, not missed and allowed by the clock. `WeekendDirector.BookNextUp`
puts it in `WeekendAppointment` on arrival, again once the venues are built, and again the moment anything
is settled — so the weekend plays as one thing after another. A booking you make yourself on F10 stands;
it is only replaced when the clock has moved past it.

| Activity | What it is | Scored on |
|---|---|---|
| **Rookie orientation** | Not on the generated schedule (removed 2026-10-03); a hand-authored plan can still book `team-orientation`. The crew chief shows you the phone: the key that opens it, TASKS for what is outstanding, NOTES for who asked you for what. | Team morale, and a crib sheet left in the phone's NOTES |
| **Team strategy briefing** | The crew chief lays out the weekend and asks what you want the car to be. | Setup knowledge, team morale |
| **Race plan** | Race morning, first thing (Cup: Sunday 08:00; National: Saturday 08:00; trucks: Friday 09:00, after the strategy briefing), in the motorhome you woke up in. The engineer asks one question, then the setup sheet opens (`CarSetupPanelUI`, titled RACE PLAN): fuel, tyres, balance. Confirming saves it as the weekend's race plan (`CarSetup.SaveAsRacePlan`, stamped with the weekend id). Practice and qualifying still offer the setup panel at the pit box — and again every time the driver gets back in after a tow or a climb-out (titled ADJUST SETUP; only what changed goes on, so a tow is not a free set of tyres — `CarSetup.ApplyChangesTo`) and after every completed pit stop (PIT STOP SETUP; car held in the box, full setup applied, tank filled to the chosen load). The **race does not** — `PitLaneStart` applies `CarSetup.ForRace` (fuel and tape off the plan, or a full tank and 50% tape if the player skipped the meeting; balance and steering as last confirmed on any sheet this weekend). Replaced the old race-morning "race plan meeting" at the pit box (2026-10-16). | Setup knowledge, team morale |
| **Practice debrief** | The same question with data behind it. Worth far more if you actually ran the practice session. | Setup knowledge |
| **Press conference** / **media availability** / **broadcast hit** | A reporter asks, three answers on the desk. | Press standing, fans, sponsor mood, rivalry |
| **Signing session** | A queue at the fence, one person at a time, each holding something, and a window with a clock on it. At least ten fans (one per 5 min of window, capped at the cast of 12), and the window is cut into one slot fewer than there are fans. Sign it and move (1 slot), sign it and ask their name or pose for the photo (2 slots), or wave and keep walking (free). Plain signatures alone leave the last fan unreached, so reaching the whole fence takes at least one wave, plus another wave for every name or photo — a photo with every fan meets half of them; 3 photos, 4 waves and 3 plain signatures clears a fence of ten. The sponsor's rep counts the heads, but a queue that got a signature and nothing else costs you fan support, and waving past costs a little with every fan; stop to talk and the people you did reach are worth far more. | Fan appeal, sponsor mood, `autographs` counter |
| **VIP grid walk** | Race morning (Cup: Sunday 10:00; trucks/National: before their own drivers meeting). The signing turned round: you stay with the car at your garage and pit-pass holders — fans and the sponsor's guests — are walked over to you one at a time (`GridWalkCrowd`). Same window arithmetic as the fence, its own cast of twelve, and the photo is taken *with the car*, which the sponsor counts too. | Fan appeal, sponsor mood, `autographs` counter |
| **Sponsor photo shoot** | The photographer wants hero or human, and the brand's rep wants the cap in every frame. | Sponsor mood, fans, crew morale |
| **Pit-stop challenge** | Friday 17:45, booked at the team's garage, optional. The crew chief brings the car to the top of pit road (`PitChallengeRun`, borrowing it through `PitLaneStart.BeginChallengeDrive`). 3-2-1, limiter off, run the lane flat out, stop fully inside the green box, sit through a 4 s tyre change, and the clock stops when every corner of the car is past one edge of the box. Overshoot by 12 m or reach the lane's end without stopping = no time. Graded against a par worked out from the run-in distance (`PitChallenge.Par`); per-track best in PlayerPrefs `pitchallenge.best.<track>`. | Fan appeal, sponsor mood, a cash bonus for a quick time, `pitchallenges` counter |
| **Suite meet & greet** | A guest asks something and one of the answers is the line the brand paid for. The funny one is not it. | Sponsor mood — the off-message answers buy fans and press instead |
| **Watch practice / qualifying / race** | Sit down in a grandstand and watch it. At a track whose grandstand marker is authored with a seat you are put in it, the camera pans out onto a view over the circuit, the real field circulates in front of you and the sheet's hour plays out at 10x (a **race** is run for real instead: sitting down puts the whole field two wide coming off the last corner already at racing speed — no formation lap — the green waves as you arrive and the chequered flag comes out five minutes later — `GrandstandRace` / `GrandstandRaceDirector`, live timing ranked by race order with gaps) — `F11` for live timing, `E` to walk back — which is what completes the booking. Where the stand is only a seat in the paddock it is the broadcast instead: the session simulated down the right-hand side of a screen that still shows the track, with `SPEED`, `SKIP` and `SEEN ENOUGH` (Esc). | Setup knowledge (homework), team morale, **scouting** (below) |
| **Drivers meeting** | Mandatory, in the drivers' room with the field sat around you. Officials read four notes; one of them will catch somebody out at this track today. Say which. | Setup knowledge, morale |
| **Driver introductions** | Mandatory, on the stage. Your name over the PA — decide what to give the crowd. | Fan appeal, sponsor mood |

### The drinks machine

Not an obligation — a thing in the paddock. A vending machine stands at the side of the grandstand
(`VendingMachineSpawner` puts it off the end of the stand nearest you, or beside the grandstand seat where
the stands are outside the paddock). Walk up, press the action button, and a popup lists what is in it.

The machine is restocked every race weekend: four cans off a longer rack, each one pairing a random career
attribute it raises with a random one it takes the same amount off, somewhere between **+1 and +3**. It is a
trade, never a freebie — the can that buys you Driving costs you Business. **One can per weekend**, and the
swing lasts until the weekend id moves on (`RaceWeekend.ResetWeekend`), at which point it is simply gone.

The rules are `Draftmaster.Progression.WeekendDrinks`, rolled deterministically from the weekend id
(`WeekendRandom`) so the machine still has Friday's cans in it after the scene reloads for qualifying and
the race. The swing is held as an **overlay**, not written into the `stat.` ledger CareerPath pays its
starting grants into: read an attribute with `WeekendDrinks.EffectiveStat(key, weekendId)` to get the career
value plus whatever is in the player's hand. That is on purpose — a ledger write needs a revert, and a
missed revert dents a career permanently over a can of pop. Covered by `WeekendDrinksTests`.

### The e-scooter

Also not an obligation. The team's e-scooter is parked at the mouth of your own garage — straight out in
front of the canopy, off the walkway end of the rig (`EScooterSpawner.ParkingSpot`), which is on the way to
the one place the weekend keeps sending you. Nothing in the game mentions it; it introduces itself with a
title card when you walk near, and the ordinary action button gets you on and off it. (It replaced the
golf cart of 2026-09; the driving model and the dodge logic kept their `CartDrive` / `CartDodge` names.)

**It rides like the race car, on one stick.** Push forward to accelerate, back to brake (and, once
stopped and held, to paddle backwards), left and right to steer. The arithmetic is `CartDrive`: a top speed
of 7 u/s against a 3.5 walk (the cart did 8 — the scooter is a little slower), 7.5 m/s² on the throttle and
16 on the brake, a coast down rather than a dead stop off the pedals, 1.5 u/s backwards after
`reverseDelay` (0.4 s) of held brake so that stopping is never an accidental lurch, and 320 deg/s of lock
that has full bite from 1 u/s — nimble enough to thread between people, but a stopped scooter still cannot
pivot on the spot, and a reversing one steers the other way. Every knob is on the `EScooter` component and
is re-read each step, so it can be tuned in play mode.

The body is still `OnFootController`'s: the scooter implements `IRiddenVehicle` and hands the walker a
velocity each fixed step instead of moving a transform of its own, so the paddock boundary, bumping into
people and co-op all carry over unchanged, and the walker tells the scooter what it actually managed
(`Moved`) so riding into a fence kills the speed there rather than storing it up. The run modifier is
switched off while you are on it, the rider's legs stop (you are stood on the deck), the scooter is
walk-through when parked, and stepping off leaves it standing at your left hand. Its deck and stem are
painted in the team's own colours, read off the garage it was parked against.

**People get out of the way.** Every step the scooter is moving, `CartDodge.ScatterFrom` sweeps the stretch
of ground it will cover in the next `dodgeLookahead` (0.4 s) and anybody within `dodgeClearance` (0.7 m) of
that line jumps square across it, toward whichever side they are already nearer — through the paddock
boundary and `PaddockObstacles`, so nobody dives through a fence or into a motorhome. They hold clear
while the scooter keeps threatening them, then carry on: a `PaddockWalker` is handed back where it now
stands with a fresh route, and anybody posted somewhere (a marshal, a fan at the fence) walks back to their
spot. Covered by `EScooterTests` and `CartDriveTests`.

A second, stock-painted **paddock e-scooter** is left somewhere random every time the scene loads
(`EScooterSpawner.ParkPaddockScooter` / `PickRandomSpot`): a point inside the walkable paddock boundaries
(grandstand `ViewingPocket_*` boundaries excluded), on ground `PaddockObstacles` says is clear of motorhomes,
garages and keep-out floors, and at least `paddockSeparation` (15 m) from the team scooter. It rides exactly
like the team scooter. With no boundary drawn it scatters round the team garage; with no clear ground it is
skipped. `parkPaddockScooter` on the spawner switches it off.

## 4. What it is all worth

Five meters run across the weekend, shown on the schedule rail and on the phone.

| Meter | Range | What it does |
|---|---|---|
| **FANS** | 0–100 | `Draftmaster.Fans.FanAppeal` — the existing meter. Decides how many autograph seekers turn up along the pit wall in the race scene, and shows on the race results screen. |
| **SPONSOR** | −100…+100 | Multiplies the sponsor payout at the race: `WeekendLedger.SponsorPayoutMultiplier`, up to +30% / −40%. |
| **TEAM** | −100…+100 | `CrewSharpness01` and a share of `CarPreparation01`. |
| **PRESS** | −100…+100 | Warms or chills the room — a friendly press rewards a bold answer harder and punishes a dull one harder. |
| **SETUP** | 0–100% | Pace banked from practice, briefings, debriefs and homework: `WeekendLedger.CarPreparation01`. |

Money moves too. Appearances pay a fee just for turning up, a good session pays a bonus on top, and
**no-showing a contracted appearance takes half the fee back** and drops sponsor mood. Missing the drivers
meeting is a $5,000 fine.

Nothing here is free. Backing your crew in public buys morale and prints nothing. Taking a swing at the
driver who wrecked you is the clip of the weekend, costs the sponsor's afternoon, and moves that driver's
`DriverRelationships` entry — which the AI reads for payback in the race.

## 5. The championships you are not driving in

Three series share every venue and the player is entered in one. The other two run their whole weekend
whether the player watches from a grandstand, spends the hour signing hats, or never leaves the motorhome —
and those results are now kept. `SeasonChampionships` is the season: the list of rounds the player has
turned up to, and three points tables folded back out of it.

**Almost nothing about a result is stored.** `SeriesSimulator` is deterministic from `(series, round)`, so
a list of round numbers is a complete record of three championships — which is also why the race the player
sat and watched in the stand is, by construction, the race in the standings. The one fact that cannot be
recomputed is written down: the player's own finishing position on the rounds they actually drove.

| The result of | Comes from |
|---|---|
| The two series the player is not in | Simulated in full — grid, classification, retirements, cautions |
| The player's own series, on a round they drove | The same simulated field with the player cut into it at the position they finished; everybody they beat drops a place, and the grid shuffles the same way behind their qualifying position |
| The player's own series, on a round they skipped | Simulated like the other two; the player scores nothing |

The field is the simulator's roster rather than the cars that were actually on track, because the race
scene's AI is a shuffled handful of database drivers who change from round to round, and a championship
table needs the same thirty-odd names every week to be worth reading.

**Points** are the modern stock-car scale (`ChampionshipPoints`): 40 for a win, 35 for second, then down a
point at a time to one for 36th, plus a point for pole. Ties break on wins, then best finish, then poles.

**You do not know Sunday's result on Friday.** Everything the player can read goes through
`SeasonChampionships.HasRun(series, round)`, which puts that series' race slot against the weekend ledger's
clock — so the standings fill in across the three days in the order the races actually run, and a result
that lands while the player is under the hospitality awning is news when they next look at their phone.

Where it surfaces:

- **The phone, `POINTS` tile** — this weekend's three races (the winner, or when it is due), a results feed,
  and the three tables with the player's own championship first. The tile badges results that have come in
  since they last looked; their own race is not news.
- **The schedule rail** — a race row reads `WON BY #21 Junior Kemp` once it has been run, over the points
  leader of the championship it counts towards.
- `GrandstandSpectate.LastWinner(series)` answers for every race that has run, not only the ones watched.

A round goes on the calendar in `WeekendDirector` the first time the weekend's timetable is built, and the
player's own result is recorded by `RaceDirector` when the race classifies — but only for a race the
weekend routed there, so a one-off started from track select is nobody's round.
`SeasonChampionships.StartNewSeason()` rolls all three tables over; nothing calls it yet, which is where a
season-end flow hooks in. Covered by `Assets/Tests/Editor/SeasonChampionshipTests.cs` (23 tests).

## 6. How it hangs together in code

```
Assets/Scripts/Weekend/
  Core/                            ← Draftmaster.Weekend asmdef: pure, testable, no scenes
    RacingSeries.cs                Trucks / National / Cup + SeriesCatalog (names, field sizes, purses)
    WeekendSlot.cs                 six half-days, their clock windows, time formatting
    WeekendActivity.cs             one booking: kind, series, start time, length, obligation + penalty
    WeekendTimetable.cs            builds the whole sheet from (playerSeries, weekendId) — deterministic
    WeekendLedger.cs               what has been done/missed, the clock cursor, the five meters (PlayerPrefs)
    WeekendOutcome.cs              what one completed activity did
    SeriesSimulator.cs             the other two championships' sessions: results + broadcast timeline
    WeekendTrackSessions.cs        which championship has cars on the circuit at a given slot + minute
    GrandstandWatch.cs             how long a watched session takes at 10x, and where the camera frames it
    GrandstandRace.cs              a watched race's rules: 5-minute clock, laps, flag, classification, gaps
    SeriesWeekendResult.cs         one championship's round, classified and priced - the player cut in
    ChampionshipPoints.cs          what a finishing position is worth
    SeasonChampionships.cs         the season: rounds run, three points tables, what has been read
    ChiefCheckIn.cs                when the chief texts "where are you?" on the walk to the briefing
    PressConferenceContent.cs      the question bank and what each tone trades away
    WeekendRandom.cs               seeded xorshift so every rebuild is identical
    WeekendVenue.cs                which place each kind of booking happens in, and what it is called
    WeekendConversation.cs         beats, answers and what an answer is worth — the shape of an obligation
    Conversations/                 TeamMeetingContent, CeremonyContent, SponsorContent, SigningContent
  WeekendDirector.cs               owns the timetable, books activities, settles outcomes  (Assembly-CSharp)
  WeekendTrackState.cs             the same question answered live: who is out, and is the player one of
                                   them — plus the hold a grandstand takes on the circuit while it watches
  WeekendScheduleUI.cs             the sheet (F10)
  WeekendAppointment.cs            the booking you have said yes to and not turned up for yet
  WeekendObjectiveHUD.cs           where you are due, how far, and T to travel there
  FastTravelTutorial.cs            T is locked until the career's first team meeting is over, then taught
                                   once with a prompt (rules: Core/FastTravelUnlock.cs)
  WeekendResultCard.cs             what that hour did (a corner card in the world; modal only after a session)
  WeekendModal.cs                  one owner of Time.timeScale across stacked panels
  Venues/
    WeekendVenueAnchor.cs          a place in the paddock, and how close counts as being there
    WeekendVenueSites.cs           builds them all into whatever track is loaded
    WeekendVenueHost.cs            the person you talk to — plays a conversation in speech bubbles
    WeekendScripts.cs              which conversation a booking is, plus the runtime facts it needs
    GrandstandSeat.cs              sit down and watch
    WeekendMarker.cs               where a booking happens: the perimeter, the teleport, the vantage
    WeekendMarkerGate.cs           the door at the end of a teleport
    PaddockProps.cs / PaddockPerson.cs   flat blocked-out props, and people to stand in them
  Activities/GrandstandSpectate.cs the simulated session, played beside the live world
  Activities/GrandstandVisit.cs    the in-world seat: holds the session open at 10x, F11 timing, E back
  Activities/GrandstandRaceDirector.cs  a watched race: scores the grid-started field to the flag
  Activities/GrandstandCamera.cs   the pan out onto the marker's vantage, and giving the camera back
Assets/Scripts/UI/Phone/PhoneScheduleApp.cs      the in-play schedule: calendar, tap a booking for its card + SKIP TO HERE
Assets/Scripts/UI/Phone/PhoneChampionshipApp.cs  the three championships and what has come in (POINTS tab of STATS)
Assets/Scripts/Weekend/ChiefCheckInBeat.cs       the phone's first bleep: the chief's text and the P prompt
```

The split is deliberate. `Core/` holds every rule and is covered by
`Assets/Tests/Editor/WeekendTimetableTests.cs` and `WeekendActivityContentTests.cs` (26 tests). The runtime
layer is the only thing that knows about scenes, `PlayerWallet`, `PlayerStatsLedger` and
`DriverRelationships` — it installs those as callbacks on the ledger at boot (`WeekendLedger.MoneyHook` and
friends), because the core assembly cannot reference Assembly-CSharp.

### Where a booking happens

```
schedule → Begin(activity) → WeekendAppointment.Make(activity)     (not on-track)
                             objective strip: "Head to the drivers' room — 86 m"  [T] travels there
        → player walks up to the WeekendVenueHost at that venue and presses E
        → WeekendScripts.For(activity) → a WeekendConversation, played through SpeechBubble +
          DialogueChoiceUI, answer by answer
        → WeekendDirector.Finish(activity, outcome, inWorld: true) → corner card → ledger
```

`WeekendVenueSites` builds the places out of what the track already has: the pit box marker, the player's
own motorhome from `DriverMotorhomeLot`, the paddock rectangle (`PaddockSpawner.TryGetArea`) for the room,
the fence, the tent and the stage, and every generated `Grandstand` gets a seat. A track package can author
a `WeekendVenueAnchor` of its own and the builder will leave that venue alone — same rule as the rest of
the track dressing.

### Crossing scene loads

Your own sessions are not panels — they hand off to the race scene:

```
schedule → Begin(activity) → RaceWeekend.Current = Practice/Qualifying/Race
                             WeekendDirector.PendingRouteId = activity.id
                             load RaceScene
        ← PracticeDirector "END SESSION"  (or RaceDirector classifying the race)
          → WeekendDirector.FinishRoutedSession(outcome) → result card (GOT IT; a hint points at the phone's SCHEDULE app — the F10 sheet no longer reopens)
```

`PendingRouteId` is in PlayerPrefs, not a static, because the weekend reloads the scene between practice,
qualifying and the race. Qualifying still captures `RaceWeekend.GridOrder` exactly as before; skipping it
means starting the race from the back.

`WeekendModal` exists because `Destroy()` is deferred to the end of the frame: with per-panel timescale
save/restore, the incoming panel's `Awake` runs before the outgoing panel's `OnDestroy` and the game starts
running underneath an open menu. One depth counter, saved once in and restored once out.

## 7. Adding to it

**A new activity kind:** add to `ActivityKind` and the right `ActivityKinds.Is*` group (that alone gives it
a tag and a colour on the sheet), give it a venue in `WeekendVenues.For`, book it in
`WeekendTimetable.BuildObligations` (and give it a demo round in `BuildRoundQuests`), and add a case to `WeekendScripts.For` returning a
`WeekendConversation`. The content goes in `Core/Conversations/` — beats of speaker, line and answers,
where each answer carries what it is worth. Nothing else needs writing: the venue's host plays it, and the
ledger takes the outcome. `WeekendVenueTests` will fail the build if a kind has no venue or a beat has
fewer than two answers.

**An obligation that is a window rather than a list of questions:** set `minuteBudget` on the
conversation to the length of the booking, `minuteStep` to the cheapest answer, and give each answer its
`minutes`. The venue host then closes the conversation the moment there is no room left to bring the next
beat forward, and speaks `timeUpFarewell` instead of `farewell` when it does. Price the window as a whole
in `epilogue`, which is handed the settled outcome and how many beats were actually answered — that is
where the signing fence charges for the people who never reached the front. `SigningContent` is the worked
example.

**A new press question:** one entry in `PressConferenceContent.Pool`. Situational questions go in the
`if` blocks at the top so the shuffle is choosing between relevant questions. Answers are tagged with a
`PressTone` and the scoring is per-tone, so a new question needs no new scoring code.

**A rotating weekend feature:** `WeekendTimetable.AddFeature` picks one headline obligation per weekend off
a seeded roll — add a case.

**Retuning what things are worth:** all of it is in `WeekendLedger.Apply` and the `Settle()` on each runner.
Nothing else touches the meters.

## 8. Gotchas

- **The timetable must stay deterministic.** It is rebuilt from `(playerSeries, weekendId)` on every scene
  load, and the ledger records completion against `WeekendActivity.id`, which is built from
  `slot.startMinute.kind`. Move a booking's start time and the ledger loses track of it mid-weekend.
- **Everything must fit its half-day.** `EveryBooking_FitsInsideItsHalfDay` asserts this; use
  `FitAfter(...)` for anything placed relative to a session, which rolls it into the next half-day rather
  than letting it overrun.
- **Car numbers are partitioned mod 3** across the three championships (Cup `1+3i`, National `2+3i`, Trucks
  `3+3i`) so no number is entered twice at the same venue. Change the numbering and the collision test
  catches it.
- **Obligations do not freeze the world any more.** They are conversations in the paddock: the crowd keeps
  moving and the player can walk off mid-sentence, which leaves the booking unattended rather than done.
  Anything that must stop the world (the schedule, the post-session result card) goes through
  `WeekendModal`, and `WeekendDirector.OnSceneLoaded` resets it on every load — a panel that survives a
  scene change would otherwise carry `Time.timeScale = 0` into the next scene.
- **A venue with no host can never be attended.** `WeekendVenueSites.StaffTheVenues` stands somebody at
  each one; `WeekendVenuePresenceTests` (PlayMode) fails if any venue is missing a host or an anchor.
- The **signing queue and the drivers meeting's live note are seeded off the booking id**, so walking away
  and coming back cannot re-roll a better hour out of them.

---

## 8. Authoring a weekend (the plan files)

A weekend does not have to be the generated one. Drop a JSON file at

```
Assets/Resources/Weekends/<Track>.<Series>.json      e.g. WatkinsGlen.Cup.json
Assets/Resources/Weekends/<Track>.json               all three series at that circuit
```

and **that file is the weekend** — six half-days, whatever you put in them, empty ones included. The
procedural builder in `WeekendTimetable` does not run for a track+series that has a plan. A track without
one still generates its schedule as before, so the calendar stays playable while one round is authored.

Open **Draftmaster > Weekend > Plan Editor** (`Ctrl+Shift+E`): pick the track and series, add bookings to
half-days, and save. Problems are listed in red as you type — a booking before the half-day opens, one that
runs past its close, an event id that does not exist.

### The file

```json
{
  "track": "WatkinsGlen",
  "series": "Cup",
  "slots": [
    { "slot": "FridayAM", "events": [
        { "event": "sponsor_event-photoshoot", "start": "09:45", "area": "photoshoot" },
        { "event": "watch-qualifying", "start": "10:00", "series": "Trucks" }
    ]},
    { "slot": "FridayPM", "events": [] }
  ]
}
```

`event` and `start` are the only required fields. Everything else — title, subtitle, length, appearance fee,
penalties — falls back to `WeekendEventCatalog`, so a booking is one line unless it is doing something
unusual. **Draftmaster > Weekend > List Event Ids** prints the vocabulary; the groups are
`session-*` (you drive), `watch-*` (needs `"series"`), `team-*`, `official-*`, `media-*`, `fan_event-*`,
`sponsor_event-*`, `rest`.

Optional per-booking overrides: `minutes`, `title`, `subtitle`, `fee`, `skipMoney`, `skipAppeal`,
`skipReason`, `mandatory` (0 default / 1 force / 2 force off), `requires` (an event id that must have
happened first), and `area`.

### Markers: where a booking actually happens

Venues used to be worked out from the pit lane at runtime, which is how a grandstand marker ended up on the
fence line at the edge of pit road. A track now says where its places are, by having objects there.

**Make a GameObject in the track package and name it `PitBox_Marker`.** That is now the pit box: the
objective arrow points at it, and the booking starts when the player is inside it. Recognised names —

`PitBox_Marker` · `Motorhome_Marker` · `DriversRoom_Marker` · `SigningFence_Marker` ·
`SponsorSuite_Marker` · `IntroStage_Marker` · `Grandstand_Marker`

Matching ignores case, spaces and underscores, so `Pitbox_Marker` and `pit_box_marker` are the same request.
Several aliases work too (`Hospitality_Marker`, `Signing_Marker`, `Stage_Marker`, `PhotoShoot_Marker`).

**The size is the perimeter.** Give the object a Collider2D and its shape *is* the arrival test — a box the
shape of the pit stall means standing anywhere in the stall counts. Any collider works, including a rotated
box or a polygon. With no collider it falls back to a Renderer's bounds, and with neither to
`fallbackRange` as a plain radius.

**Overriding per booking.** The `Marker Location` field on a booking is the name of the object to use:

```json
{ "event": "sponsor_event-photoshoot", "start": "09:45", "markerLocation": "Podium_Marker" }
```

Left blank it falls back to the venue's default name, which the Plan Editor shows under the field along with
whether an object of that name is actually in the open scene. A marker whose name matches no venue —
`Podium_Marker` — is still a marker; it just has to be asked for like this.

### Places you cannot walk to

The grandstands at a road course are across the track, behind a boundary the player is clamped inside. So a
marker can split *where you go* from *where you end up*: give it a **`teleportTo`**, or simply a child object
called **`Seat`** (also `Destination`, `Inside`, `Teleport`), and the marker becomes a gate.

Put the marker at the paddock exit where the player can reach it, put the child in the grandstand seat. Walk
into the marker, press the action button, and a wipe puts you there. `WeekendMarkerGate` is added
automatically — nothing to wire.

A marker with a teleport is **exempt** from the reachability rule, because being at the edge is the point.
One *without* a teleport that sits outside the boundary is still reported as a fault.

### Sitting down to watch

Arriving in the stand does **not** complete the booking; getting up to leave does. The booking stays the
appointment while the player sits there (the objective marker is taken down meanwhile — it would only point
at the gate), and pressing **`E`** (pad `Y`) wipes them back to the gate and, at black, settles it: the clock
jumps to the end of the hour, the result card and the next booking come up with the screen. Leaving any other
way — a cutscene, another gate, walking 25 m out of the seat — leaves it undone. If the player committed to
something else off `F10` while sat there, `E` does not settle the watch (it would book over their choice).
The rest is `GrandstandVisit`:

- **The camera pans out.** It comes back tight on the player where the wipe left them, then pulls back over
  `cameraPanSeconds` onto the marker's **vantage**: a child called **`View`** (also `Vantage`, `Camera`) at
  the point the shot settles on, with **`Camera Zoom`** as the half-height in metres it ends at. Select the
  marker and both the seat handle and a green box showing exactly what will be on screen are in the scene
  view — *Add camera vantage* makes one, *Frame the shot* puts the scene view where the player's camera will
  be. With no vantage authored the camera goes 55% of the way from the seat to the nearest point on the
  centreline and picks a zoom off the distance, which is a workable view of the road at every venue.
  Get out of the seat and walk more than 3.5 m and the camera hands itself back to the ordinary on-foot
  follow — a fixed wide frame with the player walking out of the bottom of it is worse than no shot.
- **The track map is up in the stand.** `TrackMiniMap` shows while `GrandstandVisit.Watching`, bottom right
  at `standMapSize` (no speedometer to clear), so the cars out of the vantage's shot are still somewhere on
  screen. No pip for the player's parked car; in a watched race the leader
  (`GrandstandRaceDirector.Leader`) gets the green one. Same pause-menu toggle as in the car.
- **`F11` is the timing screen** for whatever is on track: the same `TimingScreenUI` the crew chief opens,
  timing the real ambient field off `LapTimingManager`. Three columns — position, driver, best lap — under
  a `LIVE TIMING` heading and a line with the championship and session on the left and the session clock on
  the right. Every size is measured off the face it is drawn in; a field longer than the screen shows the
  front of the order plus the player's own row.
- **The session runs at 10x.** The sheet's hour is played out against a compressed clock — ten weekend
  minutes a minute, floored at 20 s and capped at six minutes, so no session ever asks the player to sit
  through more than that (`GrandstandWatch`, tested by `GrandstandWatchTests`). The cars are never sped up;
  it is the session's *length* that is compressed. While it runs, the seat **holds the circuit**
  (`WeekendTrackState.Hold`) — the player may sit down before the session's hour on the sheet, and
  completing the booking moves the clock past it. When the compressed clock runs out the hold goes **cold**
  (`WeekendTrackState.HoldEmpty`), the field comes in, and the prompt says to head back; it is not handed
  back to the clock until `E`, because the clock has not moved yet and would put the same field straight
  back out.

Authored markers are never moved by the boundary rule either: where you put it is where it stays, and a bad
one is reported rather than quietly dragged inside.

### Checks

- `Draftmaster > Weekend > Validate All Plans` — every shipped file, with line-level problems.
- `Draftmaster > Weekend > Check Markers In Open Scene` — markers outside the boundary with no teleport to
  excuse them, duplicate names, markers with no size, and every venue still being guessed at runtime.
- `WeekendPlanTests` (EditMode) fails the build on a bad plan file, an event id that does not resolve, any
  `ActivityKind` the catalogue cannot express, and any venue whose default marker name does not resolve back
  to it.
- `WeekendVenuePresenceTests` (PlayMode) fails if any marker lands outside the walkable paddock.

## 9. Stage racing (2026-12-27)

A race of ten laps or more is run in stages: stage 1 ends a third of the way in (lap 17 of 50 at Daytona). A race of
thirty or more, or a single race over 33% of the real distance, has two stage ends instead, at a quarter and half way.
Rules in `Draftmaster.Sim.StageRules`, run by `RaceDirector` (`RaceDirector.Stages.cs`).

- **The finish of a stage** is raced like the finish of the race. The first eight over the line score 8 points down to 1.
- **The caution** comes out once the main group is over the line: at the first 150 m hole behind a car that has finished
  the stage (once eight have), or 12 s after the winner. `FullCourseCaution` runs it like any other, prompt "End of
  Stage 1", with the player's place and points for its first 9 s. A wreck caution already out does for both. Broadcast
  mode has no wreck to replay under it and stays with the field (unless a team-mate has just gone out).
- **Stops**: any AI car that can't reach the finish on its fuel comes in under it. The player's stop is their own call, as ever.
- **Fuel**: a full tank is half the longest stage - the run from the last stage end to the flag - plus up to two laps
  (7% of the stage at most; `FuelPlan.StintLaps`, `RaceDirector.FuelStageLaps`). So one filled under the last stage
  caution does not last to the flag: there is a stop to make in that run too, under green unless another caution comes
  along. The earlier stages are half as long, so a full tank reaches the end of each. A 40-lap Daytona race: stage 1 is
  13 laps, the run to the flag 27, the tank 15.4 flat out. Tyres are planned on the same stint. Road courses go by the
  same rule, with no caution to fill up under. No tank goes further than 112.5 miles, 45 laps of
  Daytona, stages or not, so the longest races have green-flag stops as well. The driver's FuelManagement moves that
  by 10 miles either way, 20/20 to 0/20 with 10/20 in the middle; on a tank scaled down to a short stage the miles
  scale with it (`FuelPlan.DriverRange`, about 9%). An AI car, or the crew chief, that can reach the caution on its
  fuel does not stop just short of it.
- **The run-in** (`RaceDirector.RunIn01`): the last two laps of a stage and of the race. AI aggression goes to its
  closing-laps figure, and on the pack tracks shoves are longer, closer together and quicker, cars run closer through the
  turns and pull out more, and a hot engine is only backed off at 127 C instead of 122 (power goes from 125, the engine
  blows at 135).
- **Points** show in a Stage column on the results table. They are not added to the championship: a career race is five
  laps, too short for a stage. Give career races ten laps or more and `SeasonChampionships.RecordPlayerRace` is where
  they would go.
- **The HUD** has `STAGE 1` or `STAGE 2` over the lap count in place of `LAP` until that stage ends, and counts to the end
  of it with the race distance after: `14/18(67)`. The last run to the flag is `LAP` and `40/67` again.
- **Single races** have stages only at 20% of the real distance or more - one stage end at 20, 25 and 33%, two at 50 and
  100% - and RACE SETTINGS can switch them off there
  (`RaceLength`, `Draftmaster.Sim.RaceLengthRules`). Under that a race is one run; from 10% up there is still a fuel stop
  to make, under green unless a caution comes along, and at 3% and 5% there is none.
- **Road courses** score the stage without a caution (they have local yellows only). Not in Master Draft, or the tutorial.
- Off: `stageRacing` on the RaceDirector.
