using UnityEngine;
using Draftmaster.Sim;

[RequireComponent(typeof(SplineDriver))]
public class AIRacingBehaviour : MonoBehaviour
{
    [Header("Driver Personality (0 = cautious, 1 = aggressive)")]
    [Range(0f, 1f)] public float aggression01 = 0.5f;
    [Tooltip("0 = wildly inconsistent, 1 = metronome. Drives mistake frequency.")]
    [Range(0f, 1f)] public float consistency01 = 0.8f;
    [Tooltip("The driver's Awareness (0..1, set by AIDriverBinding): how far back and ahead a lane has to be clear before they move into it (AIRatings.AwarenessMargin). 0.5 = the base check.")]
    [Range(0f, 1f)] public float awareness01 = 0.5f;
    [Tooltip("The driver's Adaptability (0..1): how quickly they find the pace at a track in practice (AIRatings.AdaptationPace). 1 = on it at once.")]
    [Range(0f, 1f)] public float adaptability01 = 1f;
    [Tooltip("Multiplier on this driver's tyre wear, from their TyreManagement (AIRatings.TyreWearScale). 1 = the car's own rate.")]
    public float tyreWearScale = 1f;
    float _trackSeconds;   // time on track this session, off pit road (Adaptability)
    TireModel _tyres;
    [Tooltip("Per-second probability of a small mistake at consistency=0. Decays toward zero as consistency rises.")]
    public float mistakeProbabilityPerSecond = 0.06f;
    [Tooltip("Multiplies mistakeProbabilityPerSecond: the single race's difficulty (RaceDifficultyRules.MistakeScale), set by AIDriverBinding. 1 = as the driver is.")]
    public float mistakeScale = 1f;
    [Tooltip("Multiplies the pace this driver carries: the single race's difficulty (RaceDifficultyRules.PaceScale), set by AIDriverBinding. Applied after the plate-pack spread, so it bites on a superspeedway too, and left out of the pace edge between two cars. 1 = as the driver is.")]
    public float difficultyPace = 1f;
    [Tooltip("Length of a single mistake event (sec).")]
    public float mistakeDurationSeconds = 0.7f;
    [Tooltip("Pace multiplier applied during a mistake (e.g. 0.85 = 15% slower). Cars on the dynamic model lift instead (mistakeIsALift).")]
    public float mistakePaceFactor = 0.85f;
    [Tooltip("Extra lateral wobble (m) during a mistake.")]
    public float mistakeWobble = 1.2f;
    [Tooltip("A mistake is a moment of brake fade in the next braking zone - the car brakes at mistakeBrakeScale for 0.25-1 s and runs in deep (NR2003's model) - not a wobble and a pace dip wherever it lands. A dip on a straight is a brake check on the car behind; a wobble is a swerve into the car beside.")]
    public bool mistakeAsBrakeFade = false;
    [Range(0f, 1f)] public float mistakeBrakeScale = 0.75f;
    [Tooltip("Planned braking (m/s²) that counts as a braking zone for an armed brake-fade mistake.")]
    public float mistakeBrakeZoneDecel = 3f;
    [Tooltip("A mistake's pace dip is a lift off the throttle, not the brake. Off: mistakePaceFactor off the target speed at a stroke - 25 mph at Texas, which the car stood on its brakes for half a second to shed, on an empty straight as often as not.")]
    public bool mistakeIsALift = true;
    bool _mistakeArmed;
    SplineInputDriver _input;

    [Header("Race Craft")]
    [Tooltip("Let the race phase shape this driver: settle in over the opening laps (wider gaps, fewer lunges) and throw everything at it over the closing ones. Needs a RaceDirector for the race distance; practice/qualifying/multiplayer run the neutral mid-race envelope.")]
    public bool phaseAwareRacecraft = true;
    [Tooltip("Blue flags: a car a lap or more down eases offline and lifts slightly to let the leaders through instead of racing them. In a superspeedway pack it moves over a whole groove instead, and does not lift.")]
    public bool respectBlueFlags = true;
    [Tooltip("Range behind (m) at which a car on a lap we haven't reached starts being let past.")]
    public float blueFlagRange = 45f;
    [Tooltip("Lateral offset (m) held while getting out of a lapper's way.")]
    public float blueFlagOffset = 2.6f;
    [Tooltip("Pace multiplier at full yield — a small lift so the pass actually completes. 1 = don't lift at all.")]
    [Range(0.6f, 1f)] public float blueFlagLift = 0.94f;
    [Tooltip("Range behind (m) over which a pursuer piles pressure on and makes a mistake likelier. Worn tyres raise the odds too.")]
    public float pressureRange = 18f;
    [Tooltip("On an oval a driver makes no mistakes with a car this close behind (m): the lift for one is a crash, with the car behind flat out on its bumper. 0 = mistakes in traffic too.")]
    public float ovalMistakeClearM = 40f;

    [Header("Detection Ranges (m)")]
    public float lookAheadRange = 70f;
    public float overtakeClosingRange = 25f;
    [Tooltip("Extra overtake-initiation range (m) per mph of closing speed — start easing offline earlier when reeling a slower car in fast, so the AI arrives alongside instead of catching its gearbox then darting.")]
    public float ttcRangePerMph = 0.6f;
    public float minFollowDistance = 5f;
    public float sidewaysRange = 12f;
    public float sidewaysWidth = 3.5f;
    [Tooltip("Distance ahead (m) scanned to pick outside-of-turn passing side.")]
    public float cornerScanDistance = 90f;

    [Header("Rear-end Avoidance")]
    [Tooltip("Range (m) scanned for a slower/stopped car ahead to brake for. Must exceed the braking distance from racing speed, so keep it well above lookAheadRange.")]
    public float brakeScanRange = 130f;
    [Tooltip("Time headway (s) to the car ahead — the gap held even at matched speed scales with our speed. Short enough to sit in the car ahead's draft; the closing-speed braking term still keeps a car from running into a slower one.")]
    public float followHeadwaySeconds = 0.3f;
    [Tooltip("How much the headway grows in a braking zone off a green: x(1 + this) at 1 g of planned braking (NR2003's ai_dlongpad). 0 = the same gap everywhere.")]
    public float followBrakePad = 1f;
    [Tooltip("For how long after a green (the start or a restart) the braking-zone pad applies, in seconds.")]
    public float followBrakePadSeconds = 20f;
    [Tooltip("Braking rate (m/s²) assumed when sizing the safe following gap. Lower = brake earlier / more margin.")]
    public float followDecelMps2 = 11f;
    [Tooltip("Gap (m) at which we back off BELOW the car ahead's speed so we don't tap it.")]
    public float hardFollowGap = 6f;
    [Tooltip("Ovals: a car called in to pit moves to the Inside lane (in a pack, down to the inside groove) while it runs round to the pit entry (the player's lane-pick move, with its room checks), so the drop to the apron is short and below the field.")]
    public bool pitToInsideLane = true;
    [Tooltip("A car in our lane this much slower than us (share of our speed) is braked for along a stopping curve (followStopBrakeShare) instead of being matched at once.")]
    [Range(0.2f, 1f)] public float followCurveBelowShare = 0.7f;
    [Tooltip("Share of followDecelMps2 the stopping curve to a much slower car ahead is planned on. 0 = off: match its speed at once (the old behaviour, a full stop at 186 mph for a car stopped 350 m up the lane).")]
    [Range(0f, 1f)] public float followStopBrakeShare = 0.6f;
    [Tooltip("A wreck still moving (sliding or spinning down the road) is stopped short of as if it kept this share of its speed - it is scrubbing speed fast, but it is not parked.")]
    [Range(0f, 1f)] public float movingWreckSpeedShare = 0.5f;
    [Tooltip("Lateral separation (m) below which a car ahead fully blocks our corridor — the follow cap applies at full strength. A car is ~2 m wide, so below this they would be bumper to bumper.")]
    public float corridorOverlapWidth = 1.6f;
    [Tooltip("Lateral separation (m) beyond which a car ahead no longer caps our speed at all — we're clear to drive past. The cap fades between the two widths. This is what lets a committed overtake actually PASS a slow or wrecked car instead of matching its speed until it fully stops, and what lets a car in the next lane run alongside instead of being held to the speed of the one beside it (it was 3.4 m - a whole lane on an 11 m superspeedway - which strung every pack out single file).")]
    public float corridorClearWidth = 2.4f;
    [Tooltip("The clear width where the AI is NOT racing in lanes (road courses): a pass there runs on an out-in-out line through corners, and 0.4 m to spare touched - Watkins Glen's pack sim went from 4 contacts to 20 at 2.4 m.")]
    public float corridorClearWidthNoLanes = 3.4f;
    [Tooltip("Off the lanes (road courses), a car ahead is in our corridor by whichever is closer - where the two brains plan to be, or where the two cars actually are. Out of Watkins Glen's Turn 1 the outside car runs out to the edge behind its plan and the inside car's brain saw 3.6 m between them while the cars were touching; without the narrow authored bounds that used to file them in, the inside car drove into the back of it.")]
    public bool roadFollowUsesCarPosition = true;
    [Tooltip("Road courses: a car ahead and to one side whose line runs into ours over this long (s) is followed from now. Two columns squeeze onto one apex, and the car behind saw nobody in front of it until it had turned in behind a slower one, 20 mph too quick (Watkins Glen Turn 1 off the green, 2026-12-30). 0 = off.")]
    public float roadMergeLookSeconds = 0f;
    [Tooltip("Stepping out of the start column, centre to centre (m) to a car on the far side of the new line. At alongsideWallGap a car stepped into the slot between the two columns and went into Turn 1 three wide with 0.3 m each side.")]
    public float startStepOutGap = 3.4f;

    [Header("Local Yellows")]
    [Tooltip("Lift through the yellow zone before a car stopped on the road (CautionWatch), and don't pass anyone there but the stopped car.")]
    public bool respectYellows = true;
    [Tooltip("The yellow zone starts this far (m) up the road from the stopped car — room to brake from full speed to the yellow pace before reaching it.")]
    public float yellowZoneBeforeMetres = 200f;
    [Tooltip("...and runs this far (m) past it, so nobody floors it alongside the scene.")]
    public float yellowZoneAfterMetres = 40f;
    [Tooltip("Share of the pace the car would carry at that point of the lap it holds through the zone.")]
    [Range(0.3f, 1f)] public float yellowPaceFactor = 0.6f;
    [Tooltip("Never slower than this (mph) through a yellow zone — a lift, not a crawl.")]
    public float yellowFloorMph = 40f;
    [Tooltip("Under yellow only a car slower than this (mph) — the stopped one — is driven round.")]
    public float yellowPassBelowMph = 20f;
    [Tooltip("Centre-to-centre lateral (m) kept from a stopped car while driving round it (a car is ~2 m wide).")]
    public float stoppedPassClearance = 3.5f;
    [Tooltip("Centre-to-centre lateral (m) kept from a car that is still wrecking - spinning, sideways, bouncing off the wall (CautionWatch.Wrecks). More than a stopped car: where it goes next is anyone's guess, so the field spreads out across the whole road round it.")]
    public float wreckPassClearance = 5.5f;
    [Tooltip("Lateral speed (m/s) used to step out round a stopped car — quicker than a racing line change.")]
    public float stoppedPassLateralSpeed = 3f;
    [Tooltip("Right up against a stopped car and not yet out round it, still roll at this (mph) while steering out. A dead stop there never ends: a car only moves sideways while it is rolling, so it waited forever, became a stopped car itself, and the queue behind it grew all race.")]
    public float stoppedCreepMph = 5f;
    [Tooltip("Inside the yellow zone, start lining up on the wide side of the stopped car this far (m) short of it — whatever cars are in between.")]
    public float stoppedLineUpMetres = 150f;
    [Tooltip("Ovals (any track raced in lanes): a car stopped up the road is no reason to lift. Everyone keeps their speed and swerves round it - lining up on the wide side early, braking only if still in its way - and the field slows when the full-course caution comes out (FullCourseCaution). The yellow-zone lift above is then road courses only. Off = the lift everywhere.")]
    public bool ovalKeepSpeedPastIncidents = true;
    [Tooltip("On an oval, start lining up round a stopped car at least this many seconds of travel short of it (stoppedLineUpMetres is the floor - under two seconds at superspeedway speed).")]
    public float ovalLineUpSeconds = 2.5f;
    [Tooltip("On an oval, the share of followDecelMps2 the last-resort stop short of a stopped car is planned on. 1 = the latest braking that still stops, so the swerve gets every metre first; the road-course yellow plans on 0.6.")]
    [Range(0.3f, 1f)] public float ovalIncidentBrakeShare = 1f;

    // True while this car is inside a yellow zone (for HUDs, telemetry and tests).
    public bool UnderYellow { get; private set; }

    [Header("Rolling Start")]
    [Tooltip("Seconds after the green flag during which the follow-distance speed cap is eased in, so the whole field launches together (a rolling start) instead of accordioning out from the leader. The hard nose-to-tail cap still applies, so cars can't pile in. 0 = off (cars hold full racing gaps from the instant of green).")]
    public float launchWindowSeconds = 3f;
    [Tooltip("Road courses, off a start or restart: seconds after the green the room to the car ahead grows from roadStartAir to the full following distance over. The field comes to the green nose to tail; the full distance asked for as the launch window ran out had every row brake from 100 mph, one after the other, to open it (Watkins Glen, 2026-12-30). 0 = off.")]
    public Vector2 roadStartSpread = new Vector2(0f, 5f);
    [Tooltip("...the air (m, bumper to bumper) it starts from,")]
    public float roadStartAir = 1.3f;
    [Tooltip("...the most (mph) a car runs under the speed of the one ahead to open it: a lift, not the brakes,")]
    public float roadStartOpenMph = 2.5f;
    [Tooltip("...and how much each driver's own share of the full distance varies until then, dealt at every green: rows that are not all alike.")]
    public Vector2 roadStartShare = new Vector2(0.85f, 1.25f);

    [Header("Lanes")]
    [Tooltip("Race in lanes: the road between the AI's bounds is split into lanes at least laneSpacing apart, a pass moves into the lane beside the car being passed (only when it is clear), a car alongside holds its lane, and a car only drops back to the ideal line when that lane is clear. NR2003's minrace/maxrace. Off = the old fixed overtakeLineOffset step.")]
    public bool useLanes = true;
    // Lanes on for this car AND for this kind of track (TrackConditions.AiLanes: ovals, not road courses).
    bool Lanes => useLanes && TrackConditions.AiLanes;

    [Tooltip("Least distance (m) between lane centres: a car's width and the gap a driver leaves beside another.")]
    public float laneSpacing = 2.4f;
    [Tooltip("A lane counts as taken by a car this far (m) behind us or ahead of us, plus a second of closing speed ahead.")]
    public float laneClearBehind = 7f;
    public float laneClearAhead = 6f;
    [Tooltip("A pass is held until the car being passed is this far (m) behind us - clear by a length - or abandoned once it pulls this far ahead, or after passMaxSeconds.")]
    public float passClearMargin = 2.5f;
    public float passAbandonGap = 45f;
    public float passMaxSeconds = 10f;
    [Tooltip("A lane pass that has not got its nose alongside the car it is on (inside alongsideLength) within this many seconds is given up, and the car drops back into line (NR2003 lets a pass set-up run 3.75 s). 0 = held up to passMaxSeconds.")]
    public float passSetupSeconds = 0f;
    bool _passAlongside;

    [Header("Pack Racing (superspeedways - TrackConditions.AiPackRacing)")]
    [Tooltip("Centre-to-centre gap (m) held behind the car ahead in a line: a car is 4.8 m long, so this is a bumper's width - bump-drafting distance.")]
    public float packFollowGap = BumpDraft.LineGap;
    [Tooltip("Centre-to-centre gap (m) held behind the car ahead in a line through the corners: a few metres clear of its bumper, still well inside the tow (DraftAero.PushLinkGap). Bump drafting is for the straights - a car shoved along through a banked turn at full speed is the car that gets turned round, and that was most of the big ones at Daytona. Blended in from packFollowGap by packCornerRadius / packStraightRadius.")]
    public float packCornerFollowGap = BumpDraft.LineGap;   // was 8.5: opening it for the corner ran down the line like a concertina (BumpDraft.LineGap)
    [Tooltip("Driven-line radius (m) at or under which the road ahead is a corner, for packCornerFollowGap. Daytona's and Talladega's turns run ~300 m.")]
    public float packCornerRadius = 450f;
    [Tooltip("Driven-line radius (m) at or over which the road ahead is a straight and the line closes up to packFollowGap again - a bump draft. Between the two the gap blends: Daytona's tri-oval dogleg (~600 m) keeps most of the bump.")]
    public float packStraightRadius = 700f;
    [Tooltip("Seconds of road ahead, at our speed, scanned for a corner. A line takes a few seconds to drop back a couple of metres without a brake stab down it, so the gap starts opening before turn-in; the current position is always in the scan, so it holds to the corner exit.")]
    public float packCornerLeadSeconds = 3f;
    [Tooltip("Centre-to-centre gap (m) held behind the car ahead in a line while this car's engine runs hot (Draftmaster.Sim.EngineTemp.BackOffFromC, until it is back under CooledC): over a car length off the bumper, where the radiator gets air and the engine cools, instead of pushing it into overheating. Inside the push link (DraftAero.PackPushLinkGap, 13 m), or every hot car splits its line in two.")]
    public float packHotFollowGap = 11.5f;
    [Tooltip("The most (mph) a car with a hot engine drops under the speed of the car ahead while it backs off to packHotFollowGap. More than the 2.5 of a car a little too close: it means to go. Under the flat-out brake margin (3 m/s), so it is a lift and never the brake.")]
    public float packHotBackOffMph = 4f;
    [Tooltip("How hard (m/s²) a car is willing to shed closing speed on the car ahead in its line, from a distance (up close: Draftmaster.Sim.BumpDraft.BumperDecel): the closing speed it carries is the speed it could lose at this rate over the room left. Gentle - nobody stands on the brakes in a pack.")]
    public float packCloseDecel = 1.2f;
    [Tooltip("Seconds between lane decisions. A pack changes shape over seconds, not frames.")]
    public float packDecisionInterval = 0.4f;
    [Tooltip("A neighbouring lane is worth moving into when the car that would be ahead of us in it is this much quicker (mph) than the car ahead of us in ours. Was 1.2: every car hopped for any flicker of speed, and the pack never settled.")]
    public float packLaneSwitchMph = 2.5f;
    [Tooltip("Pulling out into an empty lane needs a run: closing on the car ahead by at least this (mph).")]
    public float packRunMph = 3f;
    [Tooltip("Chance per decision that a car right on the bumper of the car ahead, in its tow, pulls out to start a new lane anyway - at aggression 1. Scales down with aggression. Only from back in the pack (packGambleMinCarsAhead). Was 0.08 from anywhere: about four gambles a second across a 40-car field.")]
    public float packPullOutChance = 0.02f;
    [Tooltip("A pull-out without a run (packPullOutChance) is only tried with at least this many cars ahead within 200 m: the cars making a third lane come from further back, not the front rows.")]
    public int packGambleMinCarsAhead = 6;
    [Tooltip("Seconds a car holds its lane after a move before it will choose another (a faster lane, a new lane, a line to join). Patience: a pack settles into its lines. Going with the car ahead of it in its line is not held back by this.")]
    public float packLaneDwellSeconds = 6f;
    [Tooltip("A car that pulled out to make a new lane and is not yet alongside the car it pulled out from behind after this many seconds gives up and drops back into its old lane, if there is room (NR2003 gives up a pass set-up after 135 ticks, 3.75 s).")]
    public float packNewLaneGiveUpSeconds = 3.75f;
    [Tooltip("Off a start or restart in a pack, a car ahead this much slower than us (mph) is followed at once, not eased in over launchWindowSeconds. Three damaged cars slow away at a Daytona restart (39 mph with the row beside them at 50) were driven into by the queue behind them with the throttle open: 11 cars, 4 s after the green (soak 2026-12-22).")]
    public float packLaunchSlowMph = 8f;
    [Tooltip("A pack car that takes the green up to this far (m) off the column it lined up in moves onto it as it gets up to speed. Further off, it holds where it is. 0 = always hold.")]
    public float restartColumnMaxM = 1.6f;
    const float restartColumnMinGapM = 3.2f;   // as FormationController.packColumnMinGapM, which lines them up
    [Tooltip("Room (m, centre to centre) a pack car needs ahead of the next car back in a groove before it moves into it, before any closing speed. A car is 5 m long. At 6 m Hill followed his line across van Gisbergen's nose with 1 m to spare, lost 4 mph out of the tow, and was turned round (Daytona soak, 2026-12-22): 5 of the 49 moves made with under 7 m over five races ended in a hit, 1 of 101 with 7 to 9 m.")]
    public float packClearBehindM = 7.5f;
    [Tooltip("In a pack, a car overlapping us across the road is in line with us (followed or led, not a wall beside us) down to this share of a car length between centres. Under 1, so a bump draft is still nose to tail.")]
    [Range(0.5f, 1f)] public float packInLineShare = 0.75f;
    [Tooltip("The same share for a car squarely in line with us, under half a car's width to the side. The gap is between where the cars are planned to be, and in a hard push that closes to 3.2-3.7 m: the car being pushed became a wall 0.3 m to one side, and its pusher slid out of its groove into the next one (two of the three cautions of a Daytona soak race began that way, 2026-12-22).")]
    [Range(0f, 1f)] public float packSquareInLineShare = 0.4f;
    [Tooltip("Teammates stick together: a lane whose car ahead is a teammate scores this much (mph) better, a car always goes with a teammate leading its line, and never gambles out from behind one without a run.")]
    public float packTeammateBonusMph = 2f;
    [Tooltip("Chance a car on the bumper goes with the car ahead when it changes lane (the line follows its leader), at aggression 0. Aggressive drivers stay put and take the gap a little more often.")]
    public float packFollowLeaderChance = 0.85f;
    [Tooltip("A lane with nobody in it this far (m) ahead is empty: a car alone in it tucks into a line beside it if one is near.")]
    public float packEmptyLaneMetres = 60f;
    [Tooltip("After the green (a start or a restart) a pack holds the two-wide formation it lined up in - no lane picks, no lane changes, no pull-outs - until it is up to this share of race speed, or restartSettleMaxSeconds have passed. Choosing lanes while still accelerating had every car changing its mind.")]
    [Range(0f, 1f)] public float restartSettleSpeedShare = 0.95f;
    public float restartSettleMaxSeconds = 15f;   // 8 s let a Daytona field go while still well short of race speed
    [Tooltip("Off the pack tracks, after the green (a start or a restart) each car holds its side of the road - its share of the width between the AI's bounds, not an offset from the racing line - through the first corner, with no passes and no defending, then races. Without it the outside column turned straight across onto the line at the green and into the inside column.")]
    public bool holdStartSides = true;
    [Tooltip("The side-hold ends this long (s) after the green even if no corner has been completed.")]
    public float startSideHoldMaxSeconds = 30f;
    [Tooltip("Hold sides all the way through the first corner (true) or only to its braking zone (false), where the field files in.")]
    public bool startSideHoldThroughCorner = true;
    [Tooltip("Road courses: chance a car leaves its start column for the middle of the road on the run to the first corner (more for an aggressive driver)...")]
    [Range(0f, 1f)] public float startMiddleChance = 0.4f;
    [Tooltip("...how long after the green (s)...")]
    public Vector2 startMiddleSeconds = new Vector2(1f, 5f);
    [Tooltip("...how far across (m): half way between the columns...")]
    public float startMiddleStep = 3.2f;
    [Tooltip("...and the clear road (m) it wants to the next car there, ahead and behind.")]
    public float startMiddleRoom = 9f;
    [Tooltip("Holding its side off the green, a car held up by the one ahead of it steps out into clear road beside its column and holds that line instead - a third lane, or a fourth, wherever the road is empty. Without it the field ran down to Watkins Glen's Turn 1 neatly two-wide in the left half of the road and the player drove past ten cars in the empty right half.")]
    public bool startSideStepOut = true;
    [Tooltip("Round a stopped car (a wreck, a pile-up), go wherever there is a gap a car fits through - past the other stopped cars on that side, onto the paved run-off where the track records one (SplineDriver.runOffEscapeMetres) - instead of only the side of the road away from the first car, stopping behind it when another car was there.")]
    public bool runOffToAvoid = true;
    [Tooltip("The run-off stays open this long (s) after the avoidance ends, and for as long as the car is still out on it, so it comes back to the road at its own pace.")]
    public float runOffHoldSeconds = 1.5f;
    [Tooltip("When a wreck fills the whole road (and any paved run-off) there is no gap a car fits through: go round it on the grass or across the infield instead (SplineDriver.grassEscapeMetres, stopped short of walls and the pit lane). Only ever the last resort - a gap on the road always wins. Without it the field stopped behind a big pile-up and sat there.")]
    public bool grassToAvoid = true;
    [Tooltip("Fastest (mph) a car drives while it is going round a wreck on the grass.")]
    public float grassEscapeMaxMph = 30f;
    [Tooltip("The grass is only taken by a car at or under this speed (mph). Eight cars went off onto Daytona's infield at " +
             "160 mph and wrecked on it (2026-11-21); an Auto car round one wreck across the road needs it at ~110 mph " +
             "(AutoStoppedCarSimTests).")]
    public float grassEscapeEnterMph = 120f;
    [Tooltip("A car alongside is a wall: whatever the brain wants (a pass, a defence, back to the line, out of a lapper's way), it never aims closer to a car beside it than alongsideWallGap - and a car already closer holds where it is. Without it a car turned across into the one beside it whenever its plan said to.")]
    public bool alongsideIsWall = true;
    [Tooltip("Off the ovals, a car kept off one alongside keeps its place on the road: the line may carry it up to the wall alongsideIsWall sets and no further. Only the target was held before, and the way across is slewed (slower still under braking), so where the racing line swung to an apex it carried the car across with it: at Watkins Glen's green the left column turned in across the right column at Turn 1 (2026-12-30). From the green until the car is through the first corner and has had nobody alongside for startClearSeconds: kept up all race, cars passing round the outside ran 6.7 m wide of Turn 1's apex (GrandstandRaceSimTests).")]
    public bool alongsideHoldsRoad = true;
    [Tooltip("The start is over for a car once its side-hold has ended and nobody has been alongside it for this long (s).")]
    public float startClearSeconds = 1f;
    [Tooltip("...or this long (s) after its side-hold ended, whoever is there: in a tight train somebody always is.")]
    public float startClearMaxSeconds = 6f;
    [Tooltip("Centre-to-centre lateral (m) a car keeps from one alongside. In a pack, a little under the lane spacing. " +
             "Cars are 2 m wide, but a few degrees of yaw puts the corners of two 4.8 m boxes in touch at 2.3-2.4 m: at 2.6 " +
             "Martinsville's hard contacts were all a car on the inside edge and one 2.4 m outside it braking for the turn. " +
             "Short tracks take 3.4 from TrackConditions.AiAlongsideGap (Martinsville: 12 -> 5.7 contacts, HARD 2.3 -> 0.7, " +
             "8% fewer passes, 3-wide 9.6 -> 6%); at Watkins Glen 3.4 was worse (contacts 6 -> 15), so this stays 2.6.")]
    public float alongsideWallGap = 2.6f;
    [Tooltip("Lateral speed (m/s) and acceleration (m/s²) of a lane change in a pack. A move takes about a second: drawn out over two and a half, the car pulling out spent all of it half across its pusher's nose, slowing as it left the draft.")]
    public float packLateralSpeed = 3.2f;
    public float packLateralAccel = 7f;

    [Header("Player's Lane (legacy lane controls)")]
    [Tooltip("Where the player's lane choice is not an oval lane (road courses, ovals without the lane AI), the left and right lanes sit this far (m) either side of the car's racing line, inside the AI's bounds. The middle lane is the racing line itself, except where the line runs near an edge: there all three slide in together (PlayerLanes). On a superspeedway the lanes are the pack's own grooves.")]
    public float playerLaneOffset = 3.2f;
    [Tooltip("Daylight (m) the player's car needs bumper to bumper, ahead and behind, to move into a lane. The player " +
             "takes any gap the car fits in (Josh, 2026-11-21); the AI's own lane changes keep their wider margins.")]
    public float playerLaneDaylight = 0.4f;
    [Tooltip("The player's lane change runs this much quicker sideways than the AI's would (speed and acceleration).")]
    public float playerLaneSpeedScale = 1.3f;
    public const int NoPlayerLane = int.MinValue;
    // The lane the player has picked for this car - -1 left, 0 middle, +1 right (Draftmaster.Controls.LaneSelect) - or
    // NoPlayerLane, when the brain decides where across the road to be. Set by DriveModeController while the
    // Draftmaster 2 control scheme has the player's car on Auto. The brain still owns the speed: it follows, lifts
    // and draws up behind whatever is in the chosen lane; it only stops choosing the lane.
    [System.NonSerialized] public int playerLane = NoPlayerLane;
    public bool HasPlayerLane => playerLane != NoPlayerLane;
    // The lane the line-up for the start or restart put the pick in (DriveModeController), NoPlayerLane when it did not.
    // In a pack a pick still on it at the green holds the formation; any other is the player's own and goes at once.
    [System.NonSerialized] public int playerStartLane = NoPlayerLane;

    [Header("Lateral Field (NR2003 - Docs/NR2003-Internals.md)")]
    [Tooltip("Choose where across the road to be, and the follow cap, from a lateral field: every slot across the road scored by how far the car could get in the next few seconds there - clean air, the tow of a car ahead, the push of a line behind, never further than the car ahead in it allows - with a car alongside a wall. Replaces the pack's lane rules (PackLanes), its follow cap and the side-by-side push. Superspeedway packs only for now.")]
    public bool useLateralField = false;
    [Tooltip("Seconds of progress each slot is scored on.")]
    public float fieldHorizon = 3f;
    [Tooltip("Metres of progress a move across the road must win per metre moved.")]
    public float fieldMoveCost = 0.5f;
    [Tooltip("Metres of progress the slot already aimed for is given over the rest, so a car doesn't wander for nothing.")]
    public float fieldStickiness = 3f;
    [Tooltip("Daylight (m) kept to a car alongside.")]
    public float fieldSideGap = 0.4f;
    [Tooltip("Seconds between fresh decisions about where to be. In between, the aim is held unless the way there closes.")]
    public float fieldDecisionInterval = 0.4f;
    float _fieldDecisionTimer;
    [Tooltip("Use the lateral field off the superspeedways too (road courses and other tracks), not just in a pack.")]
    public bool fieldEverywhere = false;
    [Tooltip("Off the superspeedways: share of the radius change from running off the racing line that a corner costs.")]
    public float fieldOffLineCost = 1f;
    bool UseField => useLateralField && (Pack || fieldEverywhere);

    [Header("Plate Racing")]
    [Tooltip("Share of the drivers' pace difference kept on a plated superspeedway (TrackConditions.AiParity). 1 = all of it.")]
    [Range(0f, 1f)] public float platePaceSpread = 1f;

    [Header("Manoeuvre Strength")]
    [Tooltip("Lateral offset (m) committed during an overtake.")]
    public float overtakeLineOffset = 3f;
    [Tooltip("Off the lanes (road courses), a car much quicker than the one it is passing goes wider, up to this (m), " +
             "reached at passOffsetFullDeltaMph more target pace. At 3 m a pass sat inside the road-course clear width " +
             "(3.4 m), so the passer stayed partly capped to the car it was passing and the quickest car at Watkins Glen " +
             "finished where it started. 0 = off.")]
    public float fastPassOffset = 0f;
    public float passOffsetFullDeltaMph = 8f;
    float _passPaceDelta;
    [Tooltip("Off the lanes, a pass on the same car keeps the side it committed to while that side stays free, instead " +
             "of re-picking every step: the racing line swinging across the road flipped the pick, and each flip threw " +
             "away the run. Off: measured only together with roadChaseHeadwayShare (Docs/AI-NR2003.md, 2026-10-22).")]
    public bool roadPassKeepSide = false;
    SplineDriver _roadPassCar;   // the car a road-course pass is on
    [Tooltip("Off the lanes, a pass that has not got its nose alongside the car it is on (inside alongsideLength) by the " +
             "braking zone of a real corner is given up, and the car takes the line through it behind them. Without it a car " +
             "still a few lengths back held its pass offset the whole way round, so a road-course field ran 3-5 m wide " +
             "of the apex in a queue (Watkins Glen Turn 1, GrandstandRaceSimTests.TurnOneApex_Dynamic_WatkinsGlen). " +
             "On for the watched grandstand race (RaceAsWatchedField); the player's own field is unchanged.")]
    public bool cornerPassNeedsOverlap = false;
    [Tooltip("A corner, for cornerPassNeedsOverlap: the driven line tighter than this radius (m) within cornerPassScan " +
             "metres plus cornerPassLeadSeconds of the car's speed ahead. Fast sweepers stay open to a pass carried round them.")]
    public float cornerPassRadius = 120f;
    public float cornerPassScan = 15f;
    [Tooltip("How long before the corner (s at the current speed) a pass that is not alongside is given up. It has to be " +
             "before the brakes go on: sideways moves under heavy braking run at brakingLateralShare, and a pass dropped at " +
             "the turn-in was still 3 m off the line at the apex.")]
    public float cornerPassLeadSeconds = 4f;
    [Tooltip("Off the lanes (road courses), a driver quicker than the car ahead of it follows it this much closer: the " +
             "time-headway part of the follow gap is scaled by this share. The braking term and hardFollowGap still " +
             "apply. At the full headway the quickest car at Watkins Glen sat 13-20 m behind cars 0.3-0.5 s a lap " +
             "slower - outside any tow and too far back to be alongside by a braking zone - and stalled around P20. " +
             "0.5 (with roadPassKeepSide) got it to 5-8 m and P24 -> P21 on lap 1, but it stalled there and HARD contacts " +
             "doubled (6 -> 12), so 1 = off for now. See Docs/AI-NR2003.md, 2026-10-22.")]
    [Range(0.2f, 1f)] public float roadChaseHeadwayShare = 1f;
    [Tooltip("Base pace (AIDriverBinding's pace multiplier) a driver needs over the car ahead to chase it closer; the " +
             "full closer headway is reached at twice this. The field spans about 0.93-1.04.")]
    public float roadChaseMinPace = 0.01f;
    [Tooltip("Max lateral target offset (m) from side-by-side repulsion.")]
    public float sidewaysMaxPush = 2.5f;
    [Tooltip("Lateral offset (m) when defending an inside line from a faster pursuer.")]
    public float defendLineOffset = 2.5f;
    [Tooltip("Range behind (m) to consider a pursuer threatening enough to defend.")]
    public float defendDetectRange = 35f;
    [Tooltip("Contact threshold: cars within this lateral distance (m) and sidewaysRange long are treated as touching. Triggers harder push + speed scrub.")]
    public float contactLateralWidth = 1.1f;
    [Tooltip("Extra lateral push (m) applied during contact.")]
    public float contactPush = 1.5f;
    [Tooltip("Speed scrub (mph) per second during contact.")]
    public float contactSpeedScrub = 8f;
    [Tooltip("Contact scrub never drags the car below this speed (mph). Stops side-by-side pairs grinding to a halt.")]
    public float contactScrubFloorMph = 30f;

    [Header("Rivalry / Payback")]
    [Tooltip("Allow this driver to deliberately wreck a rival when their relationship has fallen below DriverRelationships.PaybackThreshold (NASCAR Thunder style).")]
    public bool enablePayback = true;
    [Tooltip("No payback within this many seconds of a green (a start or a restart), nor while the field is still getting up to speed.")]
    public float paybackGraceSeconds = 30f;
    [Tooltip("Seconds between grudge scans for a nearby hated rival.")]
    public float paybackScanInterval = 1.5f;
    [Tooltip("Longitudinal range (m) within which a rival can be targeted.")]
    public float paybackRange = 22f;
    [Tooltip("Seconds a payback move is held: steering into the rival, follow caps ignored.")]
    public float paybackDurationSeconds = 2.2f;
    [Tooltip("Per-rival cooldown (s) after an attempt, so a feud produces occasional lunges rather than constant grinding.")]
    public float paybackCooldownSeconds = 45f;
    [Tooltip("Chance per scan of launching payback right at the threshold. Grows as the relationship rots further below it, and with aggression.")]
    [Range(0f, 1f)] public float paybackBaseChance = 0.2f;
    [Tooltip("Extra speed (mph) requested while ramming, so the hit actually lands.")]
    public float paybackSpeedBoost = 6f;
    [Tooltip("Seconds of continuous drafting behind the same car per +1 relationship — working together builds trust (0 = off).")]
    public float draftBondSeconds = 8f;

    [Header("Stuck Recovery")]
    [Tooltip("Below this speed (mph) while the profile wants much more, the car counts as stalled.")]
    public float stallSpeedMph = 15f;
    [Tooltip("Seconds of continuous stall before recovery kicks in.")]
    public float stallTriggerSeconds = 1.5f;
    [Tooltip("Recovery duration: follow-caps are ignored and the car commits to a side to drive around the blockage.")]
    public float stallRecoverySeconds = 2.5f;

    [Header("Smoothness")]
    [Tooltip("Max lateral speed (m/s) the AI uses when changing line. Lower = smoother, like a real steering rate limit.")]
    public float maxLateralSpeed = 1.6f;
    [Tooltip("Under heavy braking a car moves sideways at only this share of its usual rate. Steering across the road while braking hard used up the grip the brakes needed: the grip governor let the brakes off to save the slide, and the car ran into the one ahead (Watkins Glen Turn 1, 75 mph against a 34 mph cap at zero brake).")]
    [Range(0f, 1f)] public float brakingLateralShare = 0.3f;
    [Tooltip("Speed (mph) over target at which braking counts as heavy.")]
    public float heavyBrakingOverMph = 12f;
    [Tooltip("Lateral acceleration (m/s²) used to start and finish a line change. A move eases in, carries maxLateralSpeed, and eases out onto its target instead of starting and stopping dead - which is what read as twitchy, and what upset a car on the limit.")]
    public float maxLateralAccel = 4f;
    [Tooltip("Longitudinal window (m, centre to centre) inside which a car counts as ALONGSIDE: the side-by-side push and the contact response only act on a car this close. About a car length; a car further ahead or behind is a car to follow or pass, not one to steer away from.")]
    public float alongsideLength = 5.2f;
    [Tooltip("Dead zone (m). Tactical changes smaller than this aren't acted on.")]
    public float tacticalDeadzone = 0.25f;
    [Tooltip("Once an overtake direction is committed, hold it for at least this many seconds before reconsidering. Prevents flip-flop.")]
    public float commitHoldSeconds = 1.5f;
    [Tooltip("Once the AI returns to neutral line, wait this long before initiating another manoeuvre.")]
    public float manoeuvreCooldown = 0.6f;

    const float MphToMps = 1f / 2.237f;

    SplineDriver _spline;
    VehicleCollision _collision;
    float _smoothedTactical;
    float _tacticalVelocity;
    bool _alongsidePinned;           // AlongsideWallClamp held the target back from a car alongside this step
    int _greenPick = NoPlayerLane;   // the lane pick the car came to the green on; holding it is holding the formation
    bool _pickedSinceGreen;          // the player has picked another lane since: the pick is live, up to speed or not
    bool _playerLaneMove;            // this step the player's lane pick sets the target (player's Auto car only)
    int _playerLaneBlockedToward;    // ...and a car alongside holds it short of the lane: the way it waits to go (-1 left, +1 right), else 0
    const float PlayerLaneBlockedMetres = 0.25f;   // held short by more than this counts as waiting
    float _alongsidePinnedToward;    // ...and which way it was held back from (+1/-1)
    // The pass under way, in lanes: who is being passed, which lane we are passing in, and for how long.
    SplineDriver _passCar;
    int _passLane = -1;
    float _passTimer;
    float _commitTimer;
    float _commitDir;
    float _cooldownTimer;
    bool _wasManoeuvring;
    bool _passAroundStopped;   // the committed pass is round a stopped car at _passTargetLat
    float _passTargetLat;
    float _passClearance = 3.5f;   // lateral kept from the car at _passTargetLat (stoppedPassClearance / wreckPassClearance)
    float _mistakeTimer;
    float _mistakeWobbleDir;
    float _basePaceMultiplier = 1f;
    float _phaseAggression = 0.5f;
    float _runIn;   // 0..1, into the last laps of a stage or the race (RaceDirector.RunIn01)
    float _stallTimer;
    float _recoveryTimer;
    float _recoveryDir;
    PracticeAIStint _stint;   // practice stints manage lateralOffset themselves — don't fight them
    // Pack racing: the lane this car is in or committed to, whether it is still moving there, the decision clock.
    int _packLane = -1;
    bool _packMoving;
    float _packDecisionTimer;
    float _packDwell;                 // seconds left holding the lane after a move (packLaneDwellSeconds)
    SplineDriver _newLaneRival;       // the car we pulled out from behind to make a new lane (give-up clock)
    int _newLaneFrom = -1;
    float _newLaneTimer;
    SplineDriver _leaderMoveSeen;   // the leader whose current lane change we have already decided about
    int _leaderMoveLane = -1;
    PlayerVehicleController _pvc;
    float _towCarryMph;   // the tow's speed ask (mph), worn away over DraftCarry.Seconds once the tow is gone (TakeTow)
    // The slipstream this car's dynamic model is catching. Looked up late: GridSpawner adds the brain (via
    // AIDriverBinding.Apply) before the dynamic model, so at Awake there is no car to ask yet and the tow read 0.
    float Tow
    {
        get
        {
            if (_pvc == null) _pvc = GetComponent<PlayerVehicleController>();
            return _pvc != null && _pvc.enabled ? _pvc.TowFactor : 0f;
        }
    }
    // Backing off the bumper ahead to cool a hot engine: the pack leaves it alone (MayShove), and the sims read it.
    public bool CoolingEngine => Pack && EngineHot;
    // The engine is running hot (EngineTemp): latched at BackOffC, cleared back under CooledC, so a car backs off the
    // bumper until it has properly cooled rather than flicking back on at the threshold.
    bool _engineHot;
    bool EngineHot
    {
        get
        {
            if (_pvc == null) _pvc = GetComponent<PlayerVehicleController>();
            if (_pvc == null || !_pvc.enabled || !_pvc.enableEngineTemp) return _engineHot = false;
            float t = _pvc.EngineTempC;
            if (t >= Draftmaster.Sim.EngineTemp.BackOffC(_runIn)) _engineHot = true;
            else if (t <= Draftmaster.Sim.EngineTemp.BackInC(_runIn)) _engineHot = false;
            return _engineHot;
        }
    }
    readonly LateralField _field = new LateralField();
    bool _wasGreen;
    float _greenSeconds;
    bool _joinedRunning;   // taken over mid-race (JoinRunningRace): the next green step is not a start
    float _startSideShare = float.NaN;   // 0 = AI left bound, 1 = right; NaN = not holding a side
    SplineDriver.CornerPhase _startSidePrevPhase = SplineDriver.CornerPhase.Approach;
    int _startSideStage;   // 0 = not yet on a straight since the green, 1 = on one, 2 = into the first corner
    float _runOffHold;     // seconds the run-off stays open after an avoidance round a stopped car
    bool _offPavement;     // out past the paved road and run-off, on the grass (grassToAvoid)
    float _grassHold;      // the same for the grass beside the road (grassToAvoid)
    bool _lastEscapeGrass; // the side EscapeSide last picked is out on the grass
    bool _escapeGrass;     // the way round the stopped car now being avoided is out on the grass
    bool _recoveryAroundStopped;   // the stuck recovery under way is round a stopped car, to _passTargetLat
    float _prevUntactical = float.NaN;
    // EscapeSide found a way round, but only on a side a moving car has for the moment: wait behind for it. Falling back
    // to "the wide side, away from the car" then drove the car into the rest of a pile-up that filled that side - the
    // second car round a wreck, held up by the first going round, turned into it (WreckEscapeGreenSimTests).
    bool _escapeWayBusy;   // the racing line's lateral last step (holding a line round a stopped car)
    // A car's body - the same box every car collides as (VehicleCollision, fitted to the 5 x 2.5 m bodywork). These were
    // the old 4.8 x 2 m box, so a wreck was walked past a quarter metre closer than its metal really reached.
    float WreckBodyHalfLength => CarWidth > 0f && _collision != null ? _collision.halfExtents.y : 2.5f;
    float WreckBodyHalfWidth => CarWidth * 0.5f;
    readonly System.Collections.Generic.List<FieldCar> _fieldCars = new System.Collections.Generic.List<FieldCar>(24);
    float _fieldTarget = float.NaN;
    readonly System.Collections.Generic.List<float> _fieldLanes = new System.Collections.Generic.List<float>(6);
    public int PackLane => _packLane;
    public bool PackMoving => _packMoving;
    // Every racing brain by its SplineDriver, so a car can see where the others have committed to go.
    static readonly System.Collections.Generic.Dictionary<SplineDriver, AIRacingBehaviour> _byDriver =
        new System.Collections.Generic.Dictionary<SplineDriver, AIRacingBehaviour>();
    // Pack racing on for this car: a superspeedway, in lanes.
    bool Pack => TrackConditions.AiPackRacing && Lanes;

    // Payback state: the rival currently being lunged at (an AI spline OR the free-driven player),
    // the active-move timer, and per-rival cooldown gates keyed by driver name.
    float _paybackScanTimer;
    float _paybackTimer;
    SplineDriver _paybackRivalSpline;
    PlayerVehicleController _paybackRivalObstacle;
    readonly System.Collections.Generic.Dictionary<string, float> _paybackNextAllowed = new();
    DriverLabel _label;
    float _draftBondTimer;
    string _draftPartnerName;

    void Awake()
    {
        _spline = GetComponent<SplineDriver>();
        if (_spline != null) _basePaceMultiplier = _spline.paceMultiplier;
        _stint = GetComponent<PracticeAIStint>();
        _pvc = GetComponent<PlayerVehicleController>();
        if (_spline != null) _byDriver[_spline] = this;
    }

    // Taken over with the race already running under green (Auto, a team switch - AIHandover.ToAI): the green this brain
    // sees first is not a start or a restart. Counted as one, the car held the side of the road it was handed over on
    // (holdStartSides) or, in a pack, froze its lateral while under race speed (restartSettleMaxSeconds) - which a
    // car braking for a wreck always is, so it slowed right down behind it and never steered round it.
    public void JoinRunningRace()
    {
        _joinedRunning = RaceStart.IsGreen;
        _wasGreen = false;
        _prevUntactical = float.NaN;   // the line moved on while the human drove: no stale step to hold against
    }

    // Parked (pit road, the formation, a handover): no swerve of ours is left on the car's line for whoever drives it next.
    void OnDisable()
    {
        if (_spline == null) return;
        _spline.LetGo(AISystem.Racing);
        _spline.laneAvoidLateral = 0f;
        _spline.avoidingStopped = false;
        _spline.placeHeld = _placedShare = 0f;
        _spline.ClearRoadWalls();
        _spline.holdsPlace = false;
        _spline.forcedOvalLane = Draftmaster.Tracks.OvalLanes.Lane.None;
    }

    void OnDestroy()
    {
        if (_spline != null && _byDriver.TryGetValue(_spline, out var me) && me == this) _byDriver.Remove(_spline);
    }

    // Where another car is headed across the road: the lane it has committed to in a pack, else where it is. Not a car
    // gone down to the apron to pit: called in part way through a lane change it kept that lane as its aim all the way
    // down pit road's queue, and cars up in the lane braked from 185 to 115 mph for it (Daytona soak 2026-12-22).
    float HeadedLateral(SplineDriver other)
    {
        if (Pack && !other.LeftTheLanes && _byDriver.TryGetValue(other, out var b) && b != null && b._packMoving && b._packLane >= 0)
            return LaneLateral(b._packLane);
        return other.LateralOnTrack;
    }

    public void SetBasePace(float baseMul) { _basePaceMultiplier = baseMul; }

    // Another championship's race, watched from the grandstand (GridSpawner.SpawnAmbientField). That field runs on
    // the kinematic brain — it can't spin, slide or bend metal — and is there to be watched, so it races closer and
    // commits to passes harder than the player's own field. Stock, a road-course field ran single file: a chaser
    // stepped 3 m off line, still sat inside the 3.4 m it needed to be clear of the car ahead, and was held to its
    // speed until the move timed out (GrandstandRaceSimTests: 3 places changed hands in 100 s at Watkins Glen).
    //
    // Since the watched race went onto the dynamic model (GridSpawner.DriveWithDynamicModel) nearly every car was on a
    // pass at any moment, and a 5 m pass step held all the way round put half the field up to 4.7 m wide of Watkins
    // Glen's Turn 1 apex. A dynamic field keeps the knobs (on the player's field's racecraft, with the rule below, it
    // hardly passed: 1 place in 150 s) but gives up a pass that is not alongside by the braking zone
    // (cornerPassNeedsOverlap), so the queue behind takes the line (GrandstandRaceSimTests.TurnOneApex_Dynamic_WatkinsGlen).
    public void RaceAsWatchedField(bool dynamicModel)
    {
        cornerPassNeedsOverlap = dynamicModel;
        corridorClearWidthNoLanes = 2.4f;                 // clear by a lane's width, as on an oval
        overtakeLineOffset = 5f;                          // a full car width and more out of the tow
        commitHoldSeconds = 3f;                           // stay with the move until it is alongside
        followHeadwaySeconds = 0.2f;                      // close enough behind to have a run on them
    }

    // Pick up a sideways offset someone else was holding (the formation's column at the green), so the car
    // carries on from where it is instead of jumping to its line.
    public void TakeLateral(float tactical)
    {
        _smoothedTactical = tactical;
        _tacticalVelocity = 0f;
        _packLane = -1;
        _packMoving = false;
        _newLaneRival = null;
        _fieldTarget = float.NaN;
        if (_spline != null) _spline.HandTacticalOffset(AISystem.Racing, tactical);
    }

    // What one physics step has worked out so far, handed from each part of FixedUpdate to the next. Made afresh every step:
    // whatever has to last longer is a field above. A struct passed by reference, so no garbage.
    struct Step
    {
        public float dt;

        // The answer so far: where the car should be and how fast.
        public float desiredTactical;      // m off its line, + right
        public float speedCap;             // mph
        public float speedBoost;           // mph on top of its own pace
        public float stopShortCap;         // mph: the last-resort stop short of a stopped car still in our way
        public float incidentStopCap;      // mph: the same for the car a local yellow is for
        public float blueFlagLiftFactor;   // pace kept while letting a lapper by

        // The pass under way, or wanted.
        public bool wantOvertake;
        public float overtakeDir;          // +1 right, -1 left
        public bool lanePass;              // into a lane (_passLane), held until it is done

        // What else has the car's line.
        public bool fieldOn;               // the lateral field (FieldSolve)...
        public float fieldLat;             // ...and where it wants the car
        public bool holdingStartSide;      // keeping its side of the road off the green

        // Following.
        public float myMpsNow;
        public float headway;              // s
        public float followMargin;         // how wide the gaps are at this stage of the race
        public float launchCapBlend;       // 0-1: how much of the follow cap applies, off the green
        public float scanDist;             // m ahead to look for cars

        // A stopped car up ahead (CautionWatch).
        public bool incidentAhead;
        public float incidentGap;
        public Transform incidentCar;
        public bool keepSpeed;             // an oval: race on past it
        public float lineUpMetres;         // how far short of it to line up to go round
    }

    // One physics step under green. The order matters: each part builds on what the ones before it left in step, and a later
    // one can overrule them.
    void FixedUpdate()
    {
        if (_spline == null || _spline.TrackLength <= 0f) return;
        // The player's lane, as the oval lane AI names it (SplineDriver moves the car into it when it holds lanes) - or,
        // for a car on its way in to pit, the Inside lane.
        _spline.forcedOvalLane = WantedOvalLane();
        _spline.forcedLaneForPit = _spline.forcedOvalLane != Draftmaster.Tracks.OvalLanes.Lane.None
                                   && PlayerOvalLane() == Draftmaster.Tracks.OvalLanes.Lane.None;
        _spline.pitLaneUrgency01 = HeadingInToPit ? _pitStop.EntryUrgency01 : 0f;
        if (!RaceStart.IsGreen)
        {
            StandDown();
            return;
        }
        _lastEscapeGrass = false;

        var step = new Step
        {
            dt = Time.fixedDeltaTime,
            speedCap = float.MaxValue,
            stopShortCap = float.MaxValue,
            incidentStopCap = float.MaxValue,
            blueFlagLiftFactor = 1f,
        };

        // How the race stands.
        CountFromGreen(step.dt);
        SetRacePhase(ref step);
        EaseOffGridStagger(step.dt);
        EaseInFollowCaps(ref step);
        LookForYellow(ref step);
        RunPayback(step.dt);

        // The cars ahead: how fast they let us go, and which to pass.
        SetFollowingDistance(ref step);
        LookToPassCarAhead(ref step);
        FollowCarsAhead(ref step);
        AvoidHumanCars(ref step);
        TakeTow(ref step);
        LineUpRoundWreck(ref step);

        // Where to be across the road.
        HoldPass(ref step);
        DropPassShortOfCorner(ref step);
        AimForPass(ref step);
        AimForPackLane(ref step);
        HoldLaneBesideCar(ref step);
        HoldStartSide(ref step);
        DefendInside(ref step);
        YieldToLapper(ref step);
        AimForPlayerLane(ref step);
        KeepOffCarAlongside(ref step);
        PushOffCarsAlongside(ref step);
        RecoverFromStall(ref step);
        LungeAtRival(ref step);

        // Going there.
        OpenRunOffAndGrass(in step);
        MoveAcross(in step);
        SwerveInOvalLane(in step);
        RunManoeuvreCooldown(in step);

        // How fast.
        // Tyre grip decides two things - the pace the car can carry and how likely its driver is to drop
        // it - so it is looked up once and used for both.
        float grip = CurrentGrip();
        RollForMistake(step.dt, grip);
        SetPace(in step, grip);
        ApplyFinalSpeedCaps(ref step);

        StepBrakingPoint(in step);
        _spline.SetTacticalOffset(AISystem.Racing, _smoothedTactical);
        _spline.SetSpeedLimit(AISystem.Racing, step.speedCap);
        _spline.aiSpeedBoostMph = step.speedBoost;
    }

    // How late this car brakes on a road course. Everybody braking at the same board, nobody got by anybody into a corner
    // (Josh, 2026-12-31: "a mix of braking distances").
    void StepBrakingPoint(in Step step)
    {
        _spline.offLineWithinRoad = false;
        if (!RoadCourseTacticsOn || UnderYellow || RoundAWreck(in step) || PitRoad.IsDrivingDown(_spline)) { _spline.brakeLater = 1f; return; }
        if (HasPlayerLane)
        {
            bool after = playerLane > 0 && _attackCar != null;
            _spline.offLineWithinRoad = after && _attack.Side != 0;
            _spline.brakeLater = after ? attackBrakeLater : 1f;
            return;
        }
        bool braking = _spline.PlannedDecelMps2() > 2f;
        if (_brakeLaterDealt <= 0f || _wasBrakingForCorner && !braking)
            _brakeLaterDealt = Mathf.Lerp(Mathf.Lerp(aiBrakeLater.x, aiBrakeLaterEasy.x, yieldToPlayer01), Mathf.Lerp(aiBrakeLater.y, aiBrakeLaterEasy.y, yieldToPlayer01), Mathf.Clamp01(Mathf.Lerp(Random.value, _phaseAggression, 0.35f)));
        _wasBrakingForCorner = braking;
        // Up behind another car, no later than it: brakes later only with the road to itself or out alongside.
        _spline.brakeLater = Mathf.Lerp(Mathf.Min(1f, _brakeLaterDealt), _brakeLaterDealt, Mathf.InverseLerp(8f, 22f, _inLineGap));
    }
    float _brakeLaterDealt;
    bool _wasBrakingForCorner;
    float _inLineGap = float.MaxValue;   // m to the nearest car ahead in our own line this step (road courses)

    // Alongside the player's car into a corner, and the one behind of the two: a lift, and in behind it, rather than both
    // arriving at the one apex. An easier field does it sooner (yieldToPlayer01) - level with the player, at the lowest setting.
    void GiveUpTheCorner(ref Step step)
    {
        if (!roomForAll || !RoadCourseTacticsOn || HasPlayerLane || UnderYellow || step.holdingStartSide || PitRoad.IsDrivingDown(_spline)) return;
        var ph = _spline.CurrentPhase;
        if (_spline.PlannedDecelMps2() < 2f && ph != SplineDriver.CornerPhase.Entry && ph != SplineDriver.CornerPhase.Apex) return;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var other = drivers[i];
            if (other == null || other == _spline || PitRoad.IsDrivingDown(other)) continue;
            if (System.Math.Abs(other.TrackLength - _spline.TrackLength) > 0.5f) continue;
            float g = LongitudinalGap(_spline, other), across = Mathf.Abs(other.CarLateral - _spline.CarLateral);
            if (g > CarLength + 1f || across < CarWidth * 0.5f || across > CarWidth * 2f || other.CurrentMph < yellowPassBelowMph) continue;
            bool player = _byDriver.TryGetValue(other, out var them) && them != null && them.HasPlayerLane;
            if (!player || g < CarLength * Mathf.Lerp(yieldBehindShare, -0.6f, yieldToPlayer01)) continue;
            step.speedCap = Mathf.Min(step.speedCap, Mathf.Max(20f, other.CurrentMph - yieldMph));
        }
    }
    [Header("Road courses: room")]
    [Tooltip("Cars give each other room: followed before they are in front of us (convergeSeconds), and a corner given up to the player's car alongside.")]
    public bool roomForAll = true;
    [Tooltip("A car ahead and to one side that the two cars' own movement across the road will have in front of us within this long (s) is followed from now: back to the line out of a chicane, both along the one curve but a moment apart. 0 = off.")]
    public float convergeSeconds = 1.2f;
    [Tooltip("...by getting no more than this (mph) under its speed.")]
    public float convergeEaseMph = 4f;
    [Tooltip("...and the air (m) it wants to that car's bumper before it drops in behind.")]
    public float convergeAirM = 2.5f;
    [Tooltip("...with less than this (m) between their sides.")]
    public float convergeMargin = 1.3f;
    [Tooltip("...and one already in front of us, once the start has sorted itself out.")]
    public bool convergeInLine = true;
    float _bodyLatWas = float.NaN, _bodyLatMps;   // how fast the car itself is moving across the road, + right

    // The clear road (m) there will be between us across the road, at the least, over convergeSeconds.
    float ConvergingSeparation(SplineDriver other)
    {
        float now = other.CarLateral - _spline.CarLateral;
        if (!_byDriver.TryGetValue(other, out var them) || them == null) return Mathf.Abs(now);
        float then = now + (them._bodyLatMps - _bodyLatMps) * convergeSeconds;
        return then * now <= 0f ? 0f : Mathf.Min(Mathf.Abs(now), Mathf.Abs(then));
    }

    // Something stopped on the road, or us going round it or getting going again: that has rules of its own.
    bool RoundAWreck(in Step step) => step.incidentAhead || _passAroundStopped || _recoveryTimer > 0f || _spline.allowGrass || _spline.CurrentMph < 40f;

    static float ClosingDecel(float closingMps, float air) => closingMps <= 0f ? 0f : closingMps * closingMps / (2f * Mathf.Max(0.5f, air));

    void TrackBodyAcross(float dt)
    {
        float lat = _spline.CarLateral;
        if (!float.IsNaN(_bodyLatWas) && Mathf.Abs(lat - _bodyLatWas) < 0.5f && dt > 0f)
            _bodyLatMps = Mathf.Lerp(_bodyLatMps, (lat - _bodyLatWas) / dt, Mathf.Clamp01(dt / 0.12f));
        _bodyLatWas = lat;
    }
    [Tooltip("The player's car alongside into a corner gets it once this one is this share of a car length behind (at full difficulty).")]
    public float yieldBehindShare = 0.3f;
    [Tooltip("...by getting this much (mph) under the other's speed.")]
    public float yieldMph = 4f;
    // How readily this driver gives a corner up to the player and leaves the inside alone: the single race's difficulty
    // (RaceDifficultyRules.YieldToPlayer), set by AIDriverBinding. 0 = races them like anybody else.
    [System.NonSerialized] public float yieldToPlayer01;

    // Racing tactics stay off until the green flag. During PreGrid/Formation, FormationController
    // owns the AI's speed cap and line so the field forms up behind the safety car.
    void StandDown()
    {
        _spline.LetGo(AISystem.Racing);
        _wasGreen = false; _joinedRunning = false; _spline.allowRunOff = false; _runOffHold = 0f; _spline.avoidingStopped = false; _spline.placeHeld = _placedShare = 0f;
        _spline.ClearRoadWalls();
        _spline.holdsPlace = false;
        // Under a caution FormationController drives the car, and its own way round a wreck on the grass with it.
        if (!RaceStart.IsCaution) _spline.allowGrass = false;
        _grassHold = 0f; _escapeGrass = false; _recoveryAroundStopped = false; _prevUntactical = float.NaN;
        _playerLaneBlockedToward = 0;
        EndAttack();
        if (_input != null) { _input.mistakeLiftShare = 1f; _input.brakeScale = 1f; }
    }

    // This car's own clock since the green (a start or a restart), counted in physics steps so it runs the same
    // in the headless sims as in the game.
    void CountFromGreen(float dt)
    {
        if (!_wasGreen)
        {
            _wasGreen = true;
            // Joined mid-race: long past the green, so no start hold, restart settle or start brake pad.
            _greenSeconds = _joinedRunning ? 3600f : 0f;
            _greenPick = playerStartLane;
            _pickedSinceGreen = false;
            _startSideShare = float.NaN;
            _diagStartTarget = float.NaN; _diagNext = 0f;
            _startOver = _joinedRunning;
            _startShare = Random.Range(roadStartShare.x, roadStartShare.y);
            _inStartMiddle = false;
            _startMiddleAt = RoadCourseTacticsOn && Random.value < startMiddleChance * Mathf.Lerp(0.6f, 1.4f, aggression01) ? Random.Range(startMiddleSeconds.x, startMiddleSeconds.y) : -1f;
            _startAlone = _startLetGo = 0f;
            _startSideStage = 0;
            _startSidePrevPhase = SplineDriver.CornerPhase.Approach;
            if (holdStartSides && !_joinedRunning && !Pack && !PitRoad.IsDrivingDown(_spline) && _spline.GetLateralBounds(out float sLo, out float sHi) && sHi - sLo > 1f)
                // Where the formation put us (its column, handed over by TakeLateral), not where the car has got to yet.
                _startSideShare = Mathf.Clamp01((_spline.UntacticalLateral + _smoothedTactical - sLo) / (sHi - sLo));
        }
        else _greenSeconds += dt;
        _joinedRunning = false;
    }

    // Race phase. A field that races lap 1 exactly the way it races the last lap reads as a machine, so
    // the drivers settle in over the opening laps - wider gaps, fewer lunges - and throw everything at
    // it over the closing ones. RaceDirector reports -1 wherever the race distance isn't known
    // (practice, qualifying, multiplayer); RaceCraft turns that into the neutral mid-race envelope
    // rather than an eternal opening lap. Everything downstream reads _phaseAggression, not the
    // driver's flat aggression stat.
    void SetRacePhase(ref Step step)
    {
        float raceProgress = phaseAwareRacecraft
            ? RaceCraft.NormaliseProgress(RaceDirector.Progress01)
            : RaceCraft.NeutralProgress;
        _runIn = phaseAwareRacecraft ? RaceDirector.RunIn01 : 0f;
        _phaseAggression = RaceCraft.PhaseAggression(aggression01, raceProgress, _runIn);
        // How keen the driver is to force a lane change it has been waiting on (SplineDriver, Draftmaster.Sim.LaneCommit).
        _spline.laneAggression01 = _phaseAggression;
        step.followMargin = RaceCraft.PhaseFollowMargin(raceProgress, _runIn);
    }

    // The grid-row stagger (lateralOffset) is only a parked-field look. Once racing, ease it off so cars
    // settle onto their real racing line instead of holding a permanent ±2 m offset for the whole race.
    // Not while on the pit lane (box-lane parking uses it) and not in practice (the stint controller owns it).
    void EaseOffGridStagger(float dt)
    {
        if (_stint == null && !PitRoad.IsDrivingDown(_spline) && Mathf.Abs(_spline.lateralOffset) > 0.001f)
            _spline.lateralOffset = Mathf.MoveTowards(_spline.lateralOffset, 0f, maxLateralSpeed * dt);
    }

    // Rolling start: for launchWindowSeconds after green, ease the follow-distance cap in from 0→1 so the
    // field accelerates together off the line (like the released player) instead of the cap pinning each
    // follower to the car ahead and the green crawling back through the pack from the leader. 1 = full cap.
    void EaseInFollowCaps(ref Step step)
    {
        float sinceGreen = RaceStart.SecondsSinceGreen;
        step.launchCapBlend = (launchWindowSeconds > 0f && sinceGreen >= 0f && sinceGreen < launchWindowSeconds)
            ? Mathf.Clamp01(sinceGreen / launchWindowSeconds) : 1f;
    }

    // Local yellow: a car stopped on the road up ahead (CautionWatch). Through its zone we lift well off the
    // pace, take no tow and pass nobody — except the stopped car itself, which still has to be driven round.
    //
    // Not on an oval (keepSpeed): there the field keeps racing at speed past a wreck and swerves round it, and slows
    // once the full-course caution is out. A 40% lift 200 m short of the scene at oval speed was a lift nobody
    // behind was expecting - it caused the pile-ups it was meant to avoid. The incident itself is still seen, so
    // the car lines up round it early (below).
    void LookForYellow(ref Step step)
    {
        var caution = CautionWatch.Instance;
        step.keepSpeed = ovalKeepSpeedPastIncidents && Lanes;
        step.lineUpMetres = step.keepSpeed
            ? Mathf.Max(stoppedLineUpMetres, _spline.CurrentMph * MphToMps * ovalLineUpSeconds)
            : stoppedLineUpMetres;
        step.incidentAhead = respectYellows && !PitRoad.IsDrivingDown(_spline) && caution != null
            && caution.YellowFor(transform, _spline.DistanceOnTrack, _spline.TrackLength,
                                 Mathf.Max(yellowZoneBeforeMetres, step.lineUpMetres + 10f), yellowZoneAfterMetres,
                                 out step.incidentGap, out step.incidentCar);
        UnderYellow = step.incidentAhead && !step.keepSpeed;
    }

    // Rivalry: run down an active payback move; otherwise scan for a nearby hated rival on an interval.
    // Never off a start or restart: a grudge settled while the field is still two wide and getting up to speed walked
    // a car across into its neighbour at Daytona's green, every race, near whoever it hated (2026-11-21). Clear of
    // the green - up to speed and paybackGraceSeconds gone - the field is strung out enough to pick a moment.
    void RunPayback(float dt)
    {
        bool paybackAllowed = _greenSeconds >= paybackGraceSeconds && !RestartSettling(_greenSeconds) && !UnderYellow;
        if (!paybackAllowed && _paybackTimer > 0f) { _paybackTimer = 0f; _paybackRivalSpline = null; _paybackRivalObstacle = null; }
        if (enablePayback && paybackAllowed && !PitRoad.IsDrivingDown(_spline))
        {
            if (_paybackTimer > 0f)
            {
                _paybackTimer -= dt;
                if (_paybackTimer <= 0f) { _paybackRivalSpline = null; _paybackRivalObstacle = null; }
            }
            else
            {
                _paybackScanTimer -= dt;
                if (_paybackScanTimer <= 0f)
                {
                    _paybackScanTimer = paybackScanInterval;
                    ScanForPayback();
                }
            }
        }
    }

    // The gap kept to a car ahead, and how far ahead to look for one.
    void SetFollowingDistance(ref Step step)
    {
        // Detection range must cover the distance we need to brake from our CURRENT speed, otherwise a stopped
        // car is spotted too late to avoid — a fixed brakeScanRange is far too short at racing speed (that's
        // what let the field plough into stationary cars).
        step.myMpsNow = _spline.CurrentMph * MphToMps;
        // How close this track's racing runs (TrackTuning.draftFollowScale): nose to tail on a superspeedway.
        step.headway = followHeadwaySeconds * TrackConditions.AiFollowScale * CarHeadwayScale;
        // NR2003's ai_dlongpad: the gap held to the car ahead grows with the braking coming up, so a line of cars
        // arriving at a corner has the room to brake in that it has no need of down the straight. Only while the
        // field is still bunched off a green (the start, a restart): there it took a 24-car Watkins Glen start from
        // 5-10 contacts (3-7 hard) and 9-15 cars stacked under 30 mph to 1-2 (0) and none, three rosters. Held all
        // race it stopped passes being made on the brakes (WG 6-8 -> 1-2 a run, Martinsville 31-36 -> 16-34) with no
        // rear contacts left to save. The window costs later passes too - a calmer first lap leaves the field more
        // in pace order (WG, four rosters, passes over laps 2-4: none 22, 20 s 13, 45 s 8) - and 12 s let hard
        // contacts back into the start (2/1/0).
        if (followBrakePad > 0f && !Pack && _greenSeconds < followBrakePadSeconds)
            step.headway *= 1f + followBrakePad * Mathf.Clamp01(_spline.PlannedDecelMps2() / 9.81f);
        float dynStopDist = minFollowDistance + step.myMpsNow * step.headway
                            + (step.myMpsNow * step.myMpsNow) / (2f * Mathf.Max(followDecelMps2, 1f)) + 20f;
        // Two-argument Max, nested: the three-argument one is Mathf.Max(params float[]), an array a car a step.
        step.scanDist = Mathf.Max(Mathf.Max(lookAheadRange, brakeScanRange), dynStopDist);
    }

    // Catching the nearest car ahead: whether to pass it, and on which side.
    void LookToPassCarAhead(ref Step step)
    {
        _lineClearsWreck = false;
        if (RaceField.TryGetAhead(_spline, step.scanDist, out var ahead, out float aheadGap))
        {
            float aheadSpeed = ahead.CurrentMph;
            float mySpeed = _spline.CurrentMph;
            float aheadLat = ahead.LateralOnTrack;

            float closingRange = Mathf.Lerp(overtakeClosingRange * 0.7f, overtakeClosingRange * 1.4f, _phaseAggression);
            // Compare against what we COULD do (profile pace), not current speed — once we've matched the
            // leader's speed the current-speed delta is zero and a train forms that never breaks.
            float myPotential = Mathf.Max(mySpeed, _spline.DesiredMph);
            // Closing-rate widening: catching a much-slower car fast → begin the move from further back.
            float closingMph = Mathf.Max(0f, myPotential - aheadSpeed);
            float initiateRange = closingRange + closingMph * ttcRangePerMph;
            // Never shorter than the gap the follow cap below holds us at. It used to be: the cap parked a
            // quicker car ~40 m back (a 0.7 s headway at Watkins Glen speeds) while a pass only started inside
            // ~25 m, so it sat there all race — the pack sim counted zero passes in six laps.
            initiateRange = Mathf.Max(initiateRange, (minFollowDistance + step.myMpsNow * step.headway) * 1.2f + 6f);
            // Quicker than them means quicker than what THEY could do here too. Down a straight both cars want
            // far more than either can reach, so "my target beats their speed" was true for every follower on
            // every straight. Target against target is the fair comparison (the draft boost is part of ours, so a
            // tow is what makes the difference on a straight) — plus a car crawling along, spun or wrecked, which
            // is fair game whatever it could do.
            bool crawling = aheadSpeed < Mathf.Max(mySpeed, _spline.DesiredMph) * 0.7f;
            // Flat out, DesiredMph is far above anything reachable, and off a rolling start every car ahead read as
            // crawling against it - the whole pack tried to drive round itself. Crawling is against what we're doing.
            if (Pack) crawling = aheadSpeed < mySpeed * 0.7f;
            // A car spinning or sideways ahead is a wreck to steer round, whatever its speed down the road.
            bool aheadWrecking = Wrecking(ahead.transform);
            if (aheadWrecking) crawling = true;
            bool quicker = _spline.DesiredMph > ahead.DesiredMph + 1.5f || crawling;
            // Under yellow everyone ahead is lifting too, so "crawling" alone would pass the whole queue. Only
            // the car that is actually stopped, or nearly, gets driven round.
            if (UnderYellow) quicker = aheadSpeed < yellowPassBelowMph || aheadWrecking;
            // In a pack, passing is lane flow (PackLanes below); this is only for driving round a crawling car.
            if (aheadGap < initiateRange && quicker && _cooldownTimer <= 0f && (!Pack || crawling || UnderYellow)
                && (!UseField || UnderYellow))
            {
                bool stoppedCar = aheadSpeed < yellowPassBelowMph || aheadWrecking;
                if (stoppedCar && LineClears(aheadGap)) { _lineClearsWreck = true; return; }
                // A stopped car is driven round on the wide side of the road — the side away from where it sits —
                // not on whichever side the next corner favours. Where it sits is its body (CarLateral), not where its
                // brain still plans to be: a wrecked dynamic car's plan stays out on its line while the car itself has
                // spun to a stop elsewhere (Texas back straight, 2026-11-27: plan 7.7, body 0.0 - Auto went round the
                // plan and hit the car at 57 mph).
                float stoppedLat = stoppedCar ? ahead.CarLateral : aheadLat;
                float aroundAt = stoppedLat;
                float aroundClear = ClearanceFor(ahead.transform, aheadSpeed);
                step.overtakeDir = stoppedCar ? AroundSide(stoppedLat, aheadGap, ref aroundAt, ref aroundClear) : ChooseOvertakeSide(aheadLat);
                if (roadPassKeepSide && !stoppedCar && !Lanes && _commitTimer > 0f && ahead == _roadPassCar
                    && _commitDir != 0f && !SideOccupied(_commitDir))
                    step.overtakeDir = _commitDir;
                // In lanes, a pass goes into the lane beside the car ahead - on the chosen side if it is clear,
                // the other if not - and not at all if neither is: tuck in behind and take the tow instead.
                if (!stoppedCar && Lanes && LaneGeometry(out _, out _, out _))
                {
                    int lane = ChoosePassLane(aheadLat, step.overtakeDir != 0f ? step.overtakeDir : (aheadLat >= _spline.LateralOnTrack ? -1f : 1f));
                    step.overtakeDir = lane < 0 ? 0f : Mathf.Sign(LaneLateral(lane) - _spline.LateralOnTrack + 1e-3f);
                    if (lane >= 0) { _passCar = ahead; _passLane = lane; _passTimer = 0f; _passAlongside = false; }
                }
                step.wantOvertake = step.overtakeDir != 0f; // 0 = both sides blocked → don't dive into traffic, just tuck in
                if (step.wantOvertake) SetPassTarget(stoppedCar, aroundAt, aroundClear);
                if (step.wantOvertake && stoppedCar && (step.keepSpeed || aheadWrecking))
                    step.stopShortCap = Mathf.Min(step.stopShortCap, StopShortCap(aheadGap, stoppedLat, step.keepSpeed ? ovalIncidentBrakeShare : 0.6f,
                                                                        ClearanceFor(ahead.transform, aheadSpeed), aheadSpeed));
                if (step.wantOvertake) _passPaceDelta = _spline.DesiredMph - ahead.DesiredMph;
                if (step.wantOvertake && !Lanes) _roadPassCar = stoppedCar ? null : ahead;
            }
        }
    }

    // Rear-end avoidance: keep a speed-scaled gap and shed our closing speed EARLY so we never plough
    // into a slower / stopped car. reqGap = fixed buffer + time-headway + the distance to bleed our
    // closing speed at followDecelMps2. (The old fixed 6–14 m gap was far too short at racing speeds —
    // that's what caused the start-line pileups.) Aggressive drivers tuck in a touch tighter.
    // The cap keys off cars IN OUR LATERAL CORRIDOR and fades with lateral separation —
    // capping off the nearest-ahead regardless of lateral froze the whole field behind any slow or
    // wrecked car (a committed overtake could never build the speed to actually drive past it).
    // Every car in our corridor counts, not only the nearest one. Keyed off the nearest, a car diagonally ahead
    // that just clipped the corridor (a few per cent of overlap, so almost no cap) hid the car square in front of
    // us behind it, and a start queue drove into the back of each other at full throttle. In a superspeedway pack
    // the line ahead is followed as before - bump drafting off the nearest car in it.
    void FollowCarsAhead(ref Step step)
    {
        _spline.BumperCheckMps2 = 0f;
        TrackBodyAcross(step.dt);
        float fieldCapMph = float.MaxValue;
        step.fieldOn = UseField && !UnderYellow && !PitRoad.IsDrivingDown(_spline) && FieldSolve(out step.fieldLat, out fieldCapMph);
        if (step.fieldOn)
        {
            if (fieldCapMph < float.MaxValue)
                step.speedCap = Mathf.Min(step.speedCap, Mathf.Lerp(_spline.DesiredMph, fieldCapMph, step.launchCapBlend));
        }
        else if (Pack)
        {
            // Every car in the corridor, as off the pack tracks. Keyed off the nearest one, a car diagonally ahead in the
            // middle of a lane change (or only committed to one) hid the car square in front of us: at Daytona the
            // field drove into the back of a slowing line at 5-10 m/s with the throttle open (PackRaceSimTests).
            StepShove(step.dt);
            var field = RaceField.Drivers;
            int carsPushed = 0;
            float check = 0f, lineGap = float.MaxValue, nextHold = 0f;
            _line.Clear();
            for (int i = 0; i < field.Count; i++)
            {
                var other = field[i];
                if (other == null || other == _spline || PitRoad.IsDrivingDown(other)) continue;
                if (System.Math.Abs(other.TrackLength - _spline.TrackLength) > 0.5f) continue;
                float lg = StepGap(_spline, other);
                if (lg <= 0f || lg > step.scanDist) continue;
                float ov = PackCorridorOverlap01(other);
                if (ov <= 0f) continue;
                if (ov > LineOverlap) _line.Add(new LineCar { gap = lg, mph = other.CurrentMph, overlap = ov });
                // Not a car on its way across, nor one backing off to cool its engine: a shove keeps it on the bumper. Nor
                // one that is pushing somebody itself: two to a train (BumpDraft.MaxPushCars), and the third hangs back. Nor
                // one close behind another car: the shove would put it on that bumper, and there are the three.
                bool known = _byDriver.TryGetValue(other, out var lead) && lead != null;
                bool trainFull = known && lead._carsPushed >= BumpDraft.MaxPushCars - 1;
                bool leaveIt = trainFull || known && (lead._packMoving || lead.CoolingEngine || lead._pitHuntCapMph < float.MaxValue || lead._lineGap < BumpDraft.PushRoomGap);
                bool shove = !leaveIt && MayShove(other.CarLateral, known && lead._pvc != null && lead._pvc == PlayerVehicleController.Local);
                if (InTrainWith(lg, shove, other.CarLateral))
                {
                    if (_overdoing && shove && known && !_hookRolled && lg < CarLength) RollForHook(lead, other.CarLateral);
                    carsPushed = Mathf.Max(carsPushed, 1 + (known ? lead._carsPushed : 0));
                    if (known) lead._pushedSteps = PushedForSteps;
                }
                step.speedCap = Mathf.Min(step.speedCap, FollowCap(other.CurrentMph, lg, ov, step.headway, step.followMargin,
                                                         step.launchCapBlend, UnderYellow, shove, trainFull));
                if (ov > LineOverlap)
                {
                    if (lg < lineGap) nextHold = PackHold(shove, trainFull);
                    check = Mathf.Max(check, BumperBrake(other.CurrentMph, lg, trainFull));
                    lineGap = Mathf.Min(lineGap, lg);
                }
            }
            step.speedCap = Mathf.Min(step.speedCap, LineCap(nextHold, step.launchCapBlend));
            _carsPushed = carsPushed;
            _lineGap = lineGap;
            _spline.BumperCheckMps2 = check;
        }
        else
        {
            var field = RaceField.Drivers;
            float myLat = _spline.LateralOnTrack;
            _inLineGap = float.MaxValue;
            bool attacking = AttackPicked && !UnderYellow;
            for (int i = 0; i < field.Count; i++)
            {
                var other = field[i];
                if (other == null || other == _spline || PitRoad.IsDrivingDown(other)) continue;
                if (System.Math.Abs(other.TrackLength - _spline.TrackLength) > 0.5f) continue;
                float lg = LongitudinalGap(_spline, other);
                if (lg <= 0f || lg > step.scanDist) continue;
                float sep = Mathf.Abs(other.LateralOnTrack - myLat);
                if (roadFollowUsesCarPosition && !Lanes) sep = Mathf.Min(sep, Mathf.Abs(other.CarLateral - _spline.CarLateral));
                if (roadMergeLookSeconds > 0f && !Lanes && lg > CarLength && !_passAroundStopped)
                    for (int k = 1; k <= 3; k++)
                    {
                        float at = _spline.DistanceOnTrack + lg + step.myMpsNow * roadMergeLookSeconds * k / 3f;
                        sep = Mathf.Min(sep, Mathf.Abs(other.PlannedLateralAt(at) - _spline.PlannedLateralAt(at)));
                    }
                sep = StoppedBodySeparation(other, sep);
                // Attack closes right up on a car near its own speed; one far slower is braked for as ever.
                if (attacking && other.CurrentMph > _spline.CurrentMph * followCurveBelowShare)
                {
                    // A way up the road and only slowing for the corner, as we will when we get there: not a car to brake for. It had
                    // Attack off the throttle alongside a car at 180 mph for the ones 80 m ahead already braking (Josh, 2026-12-31:
                    // "always seemed to brake earlier").
                    if (lg > CarLength + attackBrakesForMetres
                        && other.CurrentMph > _spline.RacePaceMphAt(_spline.DistanceOnTrack + lg, 1f) - attackCornerSlackMph
                        && ClosingDecel(step.myMpsNow - other.CurrentMph * MphToMps, lg - CarLength) < 6f) continue;
                    // In its place on the road by the time we get there is behind it already.
                    if (_attack.Side == 0)
                        for (float t = 0f; t < 0.9f; t += 0.4f)
                            sep = Mathf.Min(sep, Mathf.Abs(other.CarLateral - _spline.RacingLineLateralAt(_spline.DistanceOnTrack + lg + step.myMpsNow * t)));
                    // Turning in, it comes across to the line: the corner is its, whatever is beside us.
                    if (_turningIn && lg > CarLength * RoadCourseTactics.AttackCornerOverlap)
                        for (float t = 0f; t < 0.9f; t += 0.4f)
                            sep = Mathf.Min(sep, Mathf.Abs(myLat - _spline.RacingLineLateralAt(_spline.DistanceOnTrack + lg + step.myMpsNow * t)));
                    // Beside the one it is on: where the two cars are, not where the other plans to be.
                    if (other == _attackCar && _attack.Side != 0 && lg < CarLength + 1f && !_turningIn) sep = Mathf.Abs(other.CarLateral - _spline.CarLateral);
                    float attackCap = AttackCap(other.CurrentMph, lg, sep, step.launchCapBlend);
                    if (attackCap < step.speedCap) { step.speedCap = attackCap; _attackCapCar = other; }
                    if (lg > CarLength * 0.7f && Mathf.Abs(other.CarLateral - _spline.CarLateral) < CarWidth + 0.2f)
                        _spline.BumperCheckMps2 = Mathf.Max(_spline.BumperCheckMps2,
                            RoadCourseTactics.AttackBrake(step.myMpsNow - other.CurrentMph * MphToMps, lg - CarLength));
                    continue;
                }
                if (roomForAll && convergeSeconds > 0f && RoadCourseTacticsOn && !RoundAWreck(in step) && _greenSeconds > 2f && lg > CarLength * 0.4f && lg < CarLength * 4.5f && other.CurrentMph > yellowPassBelowMph
                    && (Mathf.Abs(other.CarLateral - _spline.CarLateral) > CarWidth * 0.7f || convergeInLine && _greenSeconds > 12f))   // in line already: the following distance's, below
                {
                    float soon = Mathf.InverseLerp(CarWidth + convergeMargin, CarWidth, ConvergingSeparation(other));
                    if (soon > 0f)
                    {
                        // Its own speed by the time there is only a bumper between us, and under it only overlapping it: under it from
                        // further back, each car of a queue went that much slower again than the last, and the tail stopped.
                        // The full air only once the start is over: the rows are closer than that at the green.
                        float air = _greenSeconds > 12f ? convergeAirM : 0.5f;
                        float ease = lg > CarLength + air ? RoadCourseTactics.AttackFollowMph(other.CurrentMph, lg, CarLength, air)
                            : lg > CarLength + 0.5f ? other.CurrentMph : other.CurrentMph - convergeEaseMph;
                        step.speedCap = Mathf.Min(step.speedCap, Mathf.Lerp(_spline.DesiredMph, Mathf.Min(_spline.DesiredMph, ease), soon));
                        _inLineGap = Mathf.Min(_inLineGap, lg);
                    }
                }
                float ov = CorridorOverlap01(sep);
                if (ov <= 0f) continue;
                _inLineGap = Mathf.Min(_inLineGap, lg);
                step.speedCap = Mathf.Min(step.speedCap, FollowCap(other.CurrentMph, lg, ov, step.headway * ChaseHeadwayShare(other),
                                                         step.followMargin, step.launchCapBlend, UnderYellow));
            }
        }
    }

    // The cars ahead in our own line this step (BumpDraft.LineCarsWatched).
    struct LineCar { public float gap, mph, overlap; }
    const float LineOverlap = 0.25f;   // this much of the corridor and it is in our line
    readonly System.Collections.Generic.List<LineCar> _line = new System.Collections.Generic.List<LineCar>(8);

    // The speed (mph) our place in the line allows: so many gaps back from the second, third and fourth cars up it. The next
    // one is FollowCap's. nextHold: the gap we want to that one, which a shove makes smaller.
    float LineCap(float nextHold, float launchCapBlend)
    {
        float cap = float.MaxValue;
        if (UnderYellow || _line.Count < 2) return cap;
        float gapEach = PackFollowGapForRoad() + ExtraLength;
        for (int i = 0; i < _line.Count; i++)
        {
            var car = _line[i];
            int place = 1;
            for (int k = 0; k < _line.Count; k++)
                if (k != i && _line[k].gap < car.gap) place++;
            if (place < 2 || place > BumpDraft.LineCarsWatched) continue;
            // One off the pace (spun, pitting, crawling) is not somebody to keep station with: the wreck code has it.
            if (car.mph < _spline.CurrentMph * 0.75f) continue;
            float room = car.gap - BumpDraft.LineHold(place, nextHold, gapEach);
            float mph = car.mph + (room > 0f ? BumpDraft.ClosingMps(room, car.gap, packCloseDecel, _runIn) / MphToMps
                                             : Mathf.Max(room * 0.6f, -2.5f));
            float blend = RaceCraft.LaunchFollowShare(launchCapBlend, _spline.CurrentMph, car.mph, packLaunchSlowMph);
            mph = Mathf.Lerp(_spline.DesiredMph, mph, blend);
            cap = Mathf.Min(cap, Mathf.Lerp(_spline.DesiredMph, mph, car.overlap));
        }
        return cap;
    }

    // Human player car(s) — driven free with SplineDriver off, so absent from RaceField and invisible to the
    // checks above. Treat the nearest one ahead exactly like a slow/stopped car: shed closing speed early and,
    // if it's much slower, commit to a side to go around instead of rear-ending it.
    void AvoidHumanCars(ref Step step)
    {
        var obstacles = RaceObstacles.All;
        for (int oi = 0; oi < obstacles.Count; oi++)
        {
            var p = obstacles[oi];
            if (p == null || p.ObstacleTrack == null || p.ObstacleTrack != _spline.track) continue;
            float len = _spline.TrackLength;
            if (len <= 0f) continue;
            float pg = p.TrackDistance - _spline.DistanceOnTrack;
            if (pg <= 0f) pg += len;
            if (pg <= 0f || pg > step.scanDist) continue;

            float pSpeedMph = p.SpeedMph;
            // Same lateral-corridor fade as the AI-vs-AI cap: a player car we're already clear of
            // shouldn't pin our speed while we drive past it.
            float pOverlap = CorridorOverlap01(Mathf.Abs(p.TrackLateral - _spline.LateralOnTrack));
            float pClosingMps = Mathf.Max(0f, step.myMpsNow - pSpeedMph * MphToMps);
            float pBrakeDist = (pClosingMps * pClosingMps) / (2f * Mathf.Max(followDecelMps2, 1f));
            float pReqGap = (minFollowDistance + step.myMpsNow * step.headway + pBrakeDist)
                            * Mathf.Lerp(1.15f, 0.85f, _phaseAggression) * step.followMargin;
            bool pPack = Pack && !UnderYellow && pSpeedMph > _spline.CurrentMph * 0.75f;
            if (pPack)
            {
                if (pOverlap > 0.25f)
                    _spline.BumperCheckMps2 = Mathf.Max(_spline.BumperCheckMps2, BumperBrake(pSpeedMph, pg, ObstacleBehind(p, len, CarLength + BumpDraft.TouchingM)));
                if (pOverlap > 0f)
                {
                    // The player's car counts in a train like any other: not a third car behind one that is pushing.
                    bool pTrainFull = ObstacleBehind(p, len, CarLength + BumpDraft.TouchingM);
                    bool pShove = !ObstacleBehind(p, len, BumpDraft.PushRoomGap) && MayShove(p.TrackLateral, byHand: true);
                    _lineGap = Mathf.Min(_lineGap, pg);
                    if (InTrainWith(pg, pShove, p.TrackLateral)) _carsPushed = Mathf.Max(_carsPushed, pTrainFull ? 2 : 1);
                    float pCap = Mathf.Lerp(_spline.DesiredMph, PackFollowCap(pSpeedMph, pg, pShove, pTrainFull), step.launchCapBlend);
                    step.speedCap = Mathf.Min(step.speedCap, Mathf.Lerp(_spline.DesiredMph, pCap, pOverlap));
                }
            }
            else if (pg < pReqGap && pOverlap > 0f)
            {
                float close01 = Mathf.InverseLerp(pReqGap, hardFollowGap, pg);
                float pCap = Mathf.Lerp(pSpeedMph, Mathf.Max(0f, pSpeedMph - 6f), close01);
                pCap = Mathf.Lerp(_spline.DesiredMph, pCap, step.launchCapBlend); // rolling-start ease-in
                pCap = Mathf.Lerp(_spline.DesiredMph, pCap, pOverlap);
                step.speedCap = Mathf.Min(step.speedCap, pCap);
            }
            if (pg < hardFollowGap && pOverlap > 0f && !pPack)
                step.speedCap = Mathf.Min(step.speedCap, Mathf.Lerp(_spline.DesiredMph, pSpeedMph * 0.6f, pOverlap));

            // Go around a much-slower / stopped player when a side is clear of other cars.
            float myPotential = Mathf.Max(_spline.CurrentMph, _spline.DesiredMph);
            if (!step.wantOvertake && pSpeedMph < myPotential - 2f && _cooldownTimer <= 0f
                && (!UnderYellow || pSpeedMph < yellowPassBelowMph))
            {
                bool stoppedCar = pSpeedMph < yellowPassBelowMph || Wrecking(p.transform);
                float aroundAt = p.TrackLateral;
                float aroundClear = ClearanceFor(p.transform, pSpeedMph);
                float side = stoppedCar ? AroundSide(p.TrackLateral, pg, ref aroundAt, ref aroundClear)
                                        : (p.TrackLateral >= _spline.LateralOnTrack ? -1f : 1f);
                if (side != 0f && !SideOccupied(side)) { step.overtakeDir = side; step.wantOvertake = true; }
                else if (!stoppedCar && !SideOccupied(-side)) { step.overtakeDir = -side; step.wantOvertake = true; }
                if (step.wantOvertake) SetPassTarget(stoppedCar, aroundAt, aroundClear);
            }
        }
    }

    // Slipstream: shared DraftAero geometry — the exact field the physics reads. The boost raises the brain's
    // TARGET speed; the dynamic model separately gains real drag reduction (raised ceiling + accel), so the
    // ask and the capability stay matched. Covers AI and human tow sources alike, and ticks the draft bond
    // with whoever is punching the hole in the air.
    void TakeTow(ref Step step)
    {
        var vinfo = _spline.vehicleInfo;
        if (vinfo != null && !PitRoad.IsDrivingDown(_spline))
        {
            DraftAero.Compute(_spline.track, _spline.TrackLength, _spline.DistanceOnTrack, _spline.LateralOnTrack,
                _spline.CurrentMph, gameObject, vinfo, out float towFactor, out var towSource, out _, out float straight);
            float towBoost = 0f;
            if (towFactor > 0f)
            {
                // Down a straight the tow is worth more, as the physics has it (DraftAero.TowWorthScale).
                towBoost = vinfo.draftingMaxBonus * (Pack ? PackAir.TowWorth(towFactor) : towFactor) * TrackConditions.DraftScale
                           * DraftAero.SpeedShare(_spline.CurrentMph * MphToMps)
                           * DraftAero.TowWorthScale(straight);
                step.speedBoost = Mathf.Max(step.speedBoost, towBoost);
                if (towSource != null) AccumulateDraftBond(DriverRelationships.NameOf(towSource), step.dt);
            }
            // Out of the tow with a run: keep asking for it while it lasts. The ask used to drop back to clean-air pace
            // the step the tow went, so a car that pulled out to pass was suddenly over its plan, lifted, and threw the
            // run away before it was alongside. Now the tow's ask wears away over Draftmaster.Sim.DraftCarry.Seconds, as
            // the physics wears away a run carried past top speed (PlayerVehicleController.DraftCarryMps) - and goes
            // at once when the car has no run left (back to its clean pace) or the corner ahead wants the brake at the
            // speed it is doing, so the brake point is the clean one.
            if (_pvc == null) _pvc = GetComponent<PlayerVehicleController>();
            bool dynamic = _pvc != null && _pvc.enabled;
            float speedMph = dynamic ? _pvc.SpeedMph : _spline.CurrentMph;
            float cleanMph = _spline.DesiredMph - _spline.aiSpeedBoostMph;
            _towCarryMph = speedMph > cleanMph
                ? Mathf.Max(towBoost, _towCarryMph * Mathf.Exp(-step.dt / (Pack ? PackAir.CarrySeconds : DraftCarry.Seconds)))
                : towBoost;
            float carry = Mathf.Max(_towCarryMph, dynamic ? _pvc.DraftCarryMps / MphToMps : 0f);
            if (carry > step.speedBoost && _spline.BrakeMph - _spline.aiSpeedBoostMph >= speedMph)
                step.speedBoost = carry;
            // Ask for what the pack's wake and the slingshot let the car do, as for the tow (Draftmaster.Sim.PackAir).
            if (Pack && dynamic)
                step.speedBoost = Mathf.Max(step.speedBoost, TrackConditions.PlateMph
                    * Mathf.Max(PackAir.WakeTopSpeedGain * _pvc.PackWakeFactor, PackAir.SlingTopSpeedGain * _pvc.SlingshotFactor));
        }
        else _towCarryMph = 0f;
    }

    // Under yellow we know exactly where the stopped car is, so we don't wait to see it. The avoidance above
    // only ever looks at the nearest car ahead, and with another car between us and the wreck it was only
    // spotted when that car swerved out of the way — at 80-100 mph, 15 m short of it: the pack sim had cars
    // driving straight through it. So every car in the zone lines up early on the wide side of it, and if it
    // still isn't clear of it in time, brakes to a stop short of it.
    //
    // The same for a car still in the middle of its crash - spinning, sideways, off the wall (CautionWatch.Wrecks):
    // the field sees it coming and spreads out round it across the whole road, each car to the side it is nearer,
    // rather than queueing behind the one car that happened to be closest.
    void LineUpRoundWreck(ref Step step)
    {
        float wreckGap = 0f;
        Transform wreckCar = null;
        var caution = CautionWatch.Instance;
        bool wreckAhead = respectYellows && !PitRoad.IsDrivingDown(_spline) && caution != null
            && caution.WreckFor(transform, _spline.DistanceOnTrack, _spline.TrackLength,
                                Mathf.Max(yellowZoneBeforeMetres, step.lineUpMetres + 10f), yellowZoneAfterMetres,
                                out wreckGap, out wreckCar);
        if (!wreckAhead && step.incidentAhead) { wreckAhead = true; wreckGap = step.incidentGap; wreckCar = step.incidentCar; }
        if (wreckAhead && wreckCar != null && wreckGap > 0f && wreckGap <= step.lineUpMetres
            && TryIncidentLateral(wreckCar, out float incidentLat))
        {
            if (LineClears(wreckGap)) { _lineClearsWreck = true; return; }
            float clearance = ClearanceFor(wreckCar, SpeedOfCar(wreckCar));
            float side = incidentLat < 0f ? 1f : -1f;
            float aroundAt = incidentLat;
            bool waitForWay = false;
            if (runOffToAvoid)
            {
                float edgeClear = clearance;
                float gapSide = EscapeSide(incidentLat, wreckGap, out float edgeLat, ref edgeClear);
                if (gapSide != 0f) { side = gapSide; aroundAt = edgeLat; clearance = edgeClear; }
                else waitForWay = _escapeWayBusy;   // the way round is taken for the moment: stop short, not into it
            }
            if (!waitForWay)
            {
                step.wantOvertake = true;
                step.overtakeDir = side;
                SetPassTarget(true, aroundAt, clearance);
            }

            // Not out of its way yet: never arrive faster than we could stop short of it. On an oval that is planned
            // on the latest braking that stops, so the swerve has every metre first.
            float stopCap = StopShortCap(wreckGap, incidentLat, step.keepSpeed ? ovalIncidentBrakeShare : 0.6f,
                                         ClearanceFor(wreckCar, SpeedOfCar(wreckCar)), SpeedOfCar(wreckCar));
            if (UnderYellow && wreckCar == step.incidentCar) step.incidentStopCap = stopCap;
            else step.stopShortCap = Mathf.Min(step.stopShortCap, stopCap);
        }
    }

    // A pass under way: keep to it, or give it up.
    void HoldPass(ref Step step)
    {
        // A pass already under way when the yellow comes out is abandoned: tuck back in behind. Not the way round
        // the stopped car itself — once alongside it, it is no longer "ahead", and dropping the commitment there
        // would swing us straight back into it.
        if (UnderYellow && !step.wantOvertake && !_passAroundStopped) _commitTimer = 0f;

        // A pass in lanes is held for as long as the pass takes - until the car is behind us by a length, or has
        // pulled away, or it has gone on too long - rather than for a fixed second and a half that could run out
        // with the two cars door to door.
        if (_passCar != null && _passLane >= 0 && !UnderYellow)
        {
            _passTimer += step.dt;
            float g = LongitudinalGap(_spline, _passCar);   // + = they are still ahead
            if (g < alongsideLength) _passAlongside = true;
            bool done = g < -(alongsideLength + passClearMargin) || g > passAbandonGap || _passTimer > passMaxSeconds
                        || !_passCar.isActiveAndEnabled || PitRoad.IsDrivingDown(_passCar)
                        || passSetupSeconds > 0f && !_passAlongside && _passTimer > passSetupSeconds;
            if (done) { _passCar = null; _passLane = -1; _commitTimer = 0f; }   // no fixed-offset tail after it
            else step.lanePass = true;
        }
        else { _passCar = null; _passLane = -1; }

        // Commitment: once we pick a passing side, hold it. Prevents weave.
        if (step.lanePass)
        {
            step.wantOvertake = true;
            step.overtakeDir = Mathf.Sign(LaneLateral(_passLane) - _spline.LateralOnTrack + 1e-3f);
            _commitTimer = commitHoldSeconds;
            _commitDir = step.overtakeDir;
        }
        else if (step.wantOvertake)
        {
            _commitTimer = commitHoldSeconds;
            _commitDir = step.overtakeDir;
        }
        else if (_commitTimer > 0f)
        {
            _commitTimer -= step.dt;
            if (_commitTimer > 0f)
            {
                step.wantOvertake = true;
                step.overtakeDir = _commitDir;
            }
        }
    }

    // Not alongside by the braking zone, no corner: a road-course pass still a length or more behind the car it is on
    // drops in behind it and takes the line, rather than going round the whole corner on its pass offset off the
    // apex. Checked every step through the corner, so a move re-picked there is dropped again; one already
    // alongside keeps its side. Stopped cars and the human (no _roadPassCar) are still driven round.
    void DropPassShortOfCorner(ref Step step)
    {
        if (cornerPassNeedsOverlap && step.wantOvertake && !step.lanePass && !Lanes && !UnderYellow && !_passAroundStopped
            && _roadPassCar != null && LongitudinalGap(_spline, _roadPassCar) > alongsideLength
            && _spline.CurvatureRadiusAhead(cornerPassScan + step.myMpsNow * cornerPassLeadSeconds) < cornerPassRadius)
        {
            step.wantOvertake = false;
            step.overtakeDir = 0f;
            _commitTimer = 0f;
        }
    }

    // Where across the road the pass goes.
    void AimForPass(ref Step step)
    {
        if (!step.wantOvertake) _passAroundStopped = false;
        if (step.wantOvertake && step.lanePass && !_passAroundStopped)
        {
            // Into the passing lane, wherever it is across the road here.
            step.desiredTactical = LaneLateral(_passLane) - _spline.UntacticalLateral;
        }
        else if (step.wantOvertake)
        {
            float offset = overtakeLineOffset;
            if (fastPassOffset > overtakeLineOffset && !Lanes)
                offset = Mathf.Lerp(overtakeLineOffset, fastPassOffset, Mathf.Clamp01(_passPaceDelta / Mathf.Max(passOffsetFullDeltaMph, 0.1f)));
            step.desiredTactical = step.overtakeDir * offset;
            // Round a stopped car, a fixed step off our own line isn't enough: our line often runs along the same
            // edge it has stopped on, and 3 m off it left barely a car's width between the two — the pack sim had
            // the field scraping past it. Aim for a lateral clear of the car itself.
            if (_passAroundStopped)
            {
                float needed = _passTargetLat + step.overtakeDir * _passClearance - _spline.UntacticalLateral;
                if (needed * step.overtakeDir > overtakeLineOffset) step.desiredTactical = needed;
            }
        }
        if (!step.wantOvertake) _roadPassCar = null;
    }

    // Pack racing: the lane is everything. Which lane to be in is decided by how the lanes are flowing (PackLanes);
    // once a car moves it goes all the way - nobody backs out of a lane change in a pack.
    void AimForPackLane(ref Step step)
    {
        if (step.fieldOn && !step.wantOvertake)
            step.desiredTactical = step.fieldLat - _spline.UntacticalLateral;
        else if (Pack && !UnderYellow && !PitRoad.IsDrivingDown(_spline) && !(step.wantOvertake && _passAroundStopped) && RestartSettling(_greenSeconds))
        {
            // Up to speed in the formation it lined up in; lanes are picked once there. Never past a stopped car, though:
            // a car braking for one is "not up to speed yet" by definition, and holding its lateral there meant it slowed
            // right down behind the wreck and never steered round it (AutoStoppedCarSimTests).
            step.desiredTactical = _smoothedTactical;
            // In its column, that is. A car still making way for others in the caution's queue when the green came stood 1.3 to
            // 1.5 m off it, half the field between the two columns, and held there: the columns ran by each other door to
            // door and one restart in three began that way (Daytona soak, 2026-12-22).
            if (restartColumnMaxM > 0f && TryStartGrooves(restartColumnMinGapM, out float insideLat, out float besideLat))
            {
                float here = _spline.LateralOnTrack;
                float column = RaceCraft.RestartColumn(here, insideLat, besideLat, restartColumnMaxM);
                if (column != here) step.desiredTactical = column - _spline.UntacticalLateral;
            }
            _packLane = -1;
            _packMoving = false;
            _newLaneRival = null;
        }
        else if (Pack && !step.wantOvertake && !UnderYellow && !PitRoad.IsDrivingDown(_spline) && !HasPlayerLane && PackLanes(step.dt, out float packLat))
            step.desiredTactical = packLat - _spline.UntacticalLateral;
        else if (Pack) { _packLane = -1; _packMoving = false; }
    }

    // Not passing: no drifting back onto the line across a car alongside.
    void HoldLaneBesideCar(ref Step step)
    {
        // Holding a lane. A car with another alongside stays in the lane it is in - it does not drift back to the
        // ideal line across the other car - and a car only drops back to the ideal line once that lane is clear.
        if (!step.fieldOn && !Pack && !step.wantOvertake && Lanes && !PitRoad.IsDrivingDown(_spline) && LaneGeometry(out _, out _, out _))
        {
            float here = _spline.LateralOnTrack;
            float ideal = _spline.UntacticalLateral;
            bool alongside = AnyAlongside();
            if (alongside || (Mathf.Abs(ideal - here) > laneSpacing * 0.5f && !LaneClear(ideal)))
                step.desiredTactical = LaneLateral(NearestLane(here)) - ideal;
        }

        // The same on a road course, which has no lanes: a car off the racing line does not merge back onto it across
        // a car alongside - it holds its side of the road until it is clear.
        if (!step.fieldOn && !Lanes && !step.wantOvertake && !PitRoad.IsDrivingDown(_spline) && Mathf.Abs(_smoothedTactical) > tacticalDeadzone
            && MergeBlockedAlongside())
            step.desiredTactical = _smoothedTactical;
    }

    // Off the green two-wide: each car keeps its side of the road up to the first corner's braking zone (or through
    // the corner, startSideHoldThroughCorner). Held as a share of the road's width, so the inside car stays on the
    // inside as the racing line swings across - an offset from the line would carry it off the road and back into
    // its neighbour.
    void HoldStartSide(ref Step step)
    {
        if (!float.IsNaN(_startSideShare))
        {
            var ph = _spline.CurrentPhase;
            bool inCorner = ph == SplineDriver.CornerPhase.Entry || ph == SplineDriver.CornerPhase.Apex;
            // The back of the grid can take the green still in the last corner; that one doesn't count.
            if (_startSideStage == 0 && !inCorner && ph != SplineDriver.CornerPhase.Exit) _startSideStage = 1;
            else if (_startSideStage == 1 && inCorner) _startSideStage = 2;
            // Into the braking zone: from a straight, not already in it at the green.
            if (!startSideHoldThroughCorner && _startSideStage == 1 && ph == SplineDriver.CornerPhase.Approach
                && _startSidePrevPhase != SplineDriver.CornerPhase.Approach) _startSideStage = 2;
            _startSidePrevPhase = ph;
            bool through = _startSideStage == 2 && (!startSideHoldThroughCorner
                           || (!inCorner && ph != SplineDriver.CornerPhase.Exit));
            if (through || UnderYellow || PitRoad.IsDrivingDown(_spline) || _greenSeconds >= startSideHoldMaxSeconds
                || !_spline.GetLateralBounds(out float hLo, out float hHi))
                _startSideShare = float.NaN;
            else
            {
                float holdLat = Mathf.Lerp(hLo, hHi, _startSideShare);
                // Some go up the middle, between the columns, each in its own time: the run down to Turn 1 was two rigid lines
                // (Josh, 2026-12-31). Only into room, and only short of the corner's braking.
                if (_startMiddleAt >= 0f && _greenSeconds >= _startMiddleAt && !_inStartMiddle && RoadCourseTacticsOn && !HasPlayerLane)
                {
                    float middle = holdLat < (hLo + hHi) * 0.5f ? holdLat + startMiddleStep : holdLat - startMiddleStep;
                    if (_startSideStage == 2 || _spline.PlannedDecelMps2() > 2f) _startMiddleAt = -1f;   // too late now
                    else if (middle > hLo + 1f && middle < hHi - 1f && StartMiddleClear(middle))
                    {
                        _inStartMiddle = true;
                        _startSideShare = Mathf.InverseLerp(hLo, hHi, middle);
                        holdLat = middle;
                    }
                }
                // Held up by the car ahead: out into clear road beside the column, and that is the side held from
                // here. Only across empty road - never across the other column - and only a real step, not a nudge.
                if (startSideStepOut && step.wantOvertake && !_passAroundStopped && _roadPassCar != null && step.overtakeDir != 0f)
                {
                    float to = _roadPassCar.LateralOnTrack + step.overtakeDir * (corridorClearWidthNoLanes + 0.3f);
                    if ((to - holdLat) * step.overtakeDir > 1f && to >= hLo && to <= hHi && StartLaneClear(holdLat, to))
                    {
                        _startSideShare = Mathf.InverseLerp(hLo, hHi, to);
                        holdLat = to;
                    }
                }
                step.desiredTactical = holdLat - _spline.UntacticalLateral;
                step.holdingStartSide = true;
                _commitTimer = 0f;
                _passCar = null; _passLane = -1;
            }
        }
    }

    // Defending: if a faster pursuer is close behind during the approach to a turn, shift to the inside.
    void DefendInside(ref Step step)
    {
        if (!step.fieldOn && !Pack && !step.holdingStartSide && (_spline.CurrentPhase == SplineDriver.CornerPhase.Approach || _spline.CurrentPhase == SplineDriver.CornerPhase.Entry))
        {
            if (RaceField.TryGetBehind(_spline, defendDetectRange, out var pursuer, out float behindGap))
            {
                float behindSpeed = pursuer.CurrentMph;
                if (behindSpeed > _spline.CurrentMph + 1f && _cooldownTimer <= 0f)
                {
                    int turnSign = _spline.NextTurnSign(cornerScanDistance);
                    if (turnSign != 0)
                    {
                        float insideDir = -turnSign; // inside of turn = opposite of outside
                        float strength = Mathf.Clamp01((defendDetectRange - behindGap) / defendDetectRange);
                        if (yieldToPlayer01 > 0f && _byDriver.TryGetValue(pursuer, out var chasing) && chasing != null && chasing.HasPlayerLane)
                            strength *= 1f - yieldToPlayer01;
                        float block = insideDir * defendLineOffset * strength;
                        // In lanes, only a block into a lane that's free - never across a car alongside.
                        if (!Lanes || LaneClear(_spline.LateralOnTrack + block)) step.desiredTactical += block;
                    }
                }
            }
        }
    }

    // Blue flags. A car a lap down that races the leaders is the single most immersion-breaking thing
    // an AI field does, so lapped traffic gets out of the way instead: ease off the line the lapper is
    // already using and lift just enough that the pass actually completes. This outranks whatever
    // overtake or defence we were about to make - you don't defend against a car that isn't racing you
    // - while stuck recovery and a payback lunge below still override it, and the side-by-side
    // repulsion beneath still applies, so yielding never steers into somebody.
    void YieldToLapper(ref Step step)
    {
        if (respectBlueFlags && !PitRoad.IsDrivingDown(_spline)
            && TryGetLapperBehind(out float lapperLat, out float lapperGap))
        {
            if (Pack && !UnderYellow) { YieldInPack(ref step, lapperLat); return; }
            float yieldStrength = RaceCraft.YieldStrength01(lapperGap, blueFlagRange);
            step.desiredTactical = RaceCraft.YieldDirection(_spline.LateralOnTrack, lapperLat)
                              * blueFlagOffset * yieldStrength;
            step.blueFlagLiftFactor = RaceCraft.YieldSpeedFactor(yieldStrength, blueFlagLift);
            _commitTimer = 0f;   // don't let an overtake commitment resume the moment we're past
        }
    }

    // A lapped car in a superspeedway pack gets out of the way a whole groove at a time, and without lifting. Easing off
    // the line in proportion to how close the lapper was left it half way between two grooves, 6% off the pace, with a
    // train coming by 12 mph quicker 1.8 m to its side - and cars are 2 m wide (Daytona soak race, 2026-12-21: Keselowski
    // into van Gisbergen, Gragson into Nemechek, two of its four cautions). With no groove free it holds its own.
    void YieldInPack(ref Step step, float lapperLat)
    {
        if (_packLane < 0 || _packMoving || _packDwell > 0f || HasPlayerLane || step.wantOvertake
            || RestartSettling(_greenSeconds) || !LaneGeometry(out _, out _, out int count)) return;
        int lane = RaceCraft.PackYieldLane(_packLane, count, LaneSpacing, _spline.LateralOnTrack, lapperLat, _packLaneFree ??= PackLaneClear);
        if (lane != _packLane && MoveTo(lane, out float lateral)) step.desiredTactical = lateral - _spline.UntacticalLateral;
    }
    System.Func<int, bool> _packLaneFree;

    // The player's lane outranks everything the brain chose across the road - except driving round a stopped car,
    // which it still does on its own. Still never across a car alongside (the clamp below): the move waits until
    // there is room.
    // Off a start or restart in a pack the field holds the formation it lined up in until it is up to speed, and so does
    // the player's car while it is on the lane it lined up in: heading for that lane's exact groove at the green (to
    // 5.25 m from 1.73 in two seconds) it was the one car moving across the field - Daytona, P31, contact one second
    // after the green (2026-11-21). A lane the player has actually picked goes from the green (Josh, 2026-12-07).
    void AimForPlayerLane(ref Step step)
    {
        _playerLaneMove = false;
        float placed = 0f;
        StepAttack(in step);
        if (HasPlayerLane)
        {
            if (_greenPick == NoPlayerLane) _greenPick = playerLane;
            if (playerLane != _greenPick) _pickedSinceGreen = true;
        }
        if (HasPlayerLane && !PitRoad.IsDrivingDown(_spline) && !(step.wantOvertake && _passAroundStopped)
            && (_pickedSinceGreen || !(Pack && !UnderYellow && RestartSettling(_greenSeconds)))
            // On a road course the Ideal it came to the green on is its column, two-wide round the first corner with the rest.
            && !(step.holdingStartSide && startSideHoldThroughCorner && !_pickedSinceGreen && playerLane == 0 && RoadCourseTacticsOn)
            && TryPlayerLaneLateral(playerLane, out float playerLaneLat))
        {
            step.desiredTactical = playerLaneLat - _spline.UntacticalLateral;
            _commitTimer = 0f;
            _playerLaneMove = true;
            if (RoadCourseTacticsOn) placed = _attack.Side != 0 ? 1f : playerLane < 0 ? _defendWeight : 0f;
        }
        // Handed over to the line and back over a few tenths: the aim ahead would jump otherwise.
        _placedShare = Mathf.MoveTowards(_placedShare, placed, step.dt / 0.4f);
    }

    // Never across a car alongside (AlongsideWallClamp).
    void KeepOffCarAlongside(ref Step step)
    {
        _alongsidePinned = _playerAlongside = false;
        _playerLaneBlockedToward = 0;
        _spline.ClearRoadWalls();
        if (alongsideIsWall && !PaybackActive && !PitRoad.IsDrivingDown(_spline))
        {
            float wanted = step.desiredTactical;
            step.desiredTactical = AlongsideWallClamp(step.desiredTactical);
            // The player's pick held short of its lane by a car in the way: waiting for the gap (the HUD's arrows).
            float shortBy = wanted - step.desiredTactical;
            if (_playerLaneMove && Mathf.Abs(shortBy) > PlayerLaneBlockedMetres) _playerLaneBlockedToward = shortBy < 0f ? -1 : 1;
        }
    }

    // Side-by-side repulsion + contact response.
    void PushOffCarsAlongside(ref Step step)
    {
        float repulse = 0f;
        float contactScrub = 0f;
        // How much this track's racing shies away from a car alongside (TrackTuning.sideAwareness): fully on a road
        // course, hardly at all in a superspeedway pack, where three wide is how it's done and holding your lane is
        // the courtesy. In a pack contact is leaned on too, not backed out of.
        float sideShy = TrackConditions.AiSideAwareness;
        float contactShy = Pack ? sideShy : 1f;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var other = drivers[i];
            if (other == null || other == _spline) continue;
            if (PaybackActive && other == _paybackRivalSpline) continue; // no self-preservation vs the target
            if (System.Math.Abs(other.TrackLength - _spline.TrackLength) > 0.5f) continue;
            float longGap = LongitudinalGap(_spline, other);
            // Only a car actually alongside. This used to take anything within sidewaysRange (12 m) ahead or
            // behind, so a car drafting nose to tail in the same lane was "in contact" with the one in front:
            // pushed sideways and scrubbed of speed for being in the tow. The field could never pack up.
            // Where the AI doesn't race in lanes (road courses) the wider window stays: through an out-in-out
            // corner it is what keeps a car off the one diagonally ahead of it.
            // In a pack, alongside means really overlapping: a car bump drafting 5 m behind is nose to tail, not door to
            // door - counted as side contact it was scrubbed, and scrubbed the car ahead, from 190 to 150 mph in half a lap.
            float window = Pack ? alongsideLength * 0.75f : Lanes ? Mathf.Min(sidewaysRange, alongsideLength) : sidewaysRange;
            if (Mathf.Abs(longGap) > window) continue;
            float latGap = _spline.LateralOnTrack - LateralOf(other);
            float absLat = Mathf.Abs(latGap);
            float dir = latGap >= 0f ? 1f : -1f;
            // Square in line with us but not alongside is a car to follow, not one rubbing doors: the wide road-course
            // window took the car a few metres ahead in the same column for side contact, scrubbed both of them and
            // shoved them sideways, and down a start queue the scrub ratcheted car after car toward its floor.
            if (absLat < contactLateralWidth && Mathf.Abs(longGap) > alongsideLength) continue;
            if (absLat < contactLateralWidth)
            {
                // Contact: stronger push + speed scrub.
                float overlap = (contactLateralWidth - absLat) / contactLateralWidth;
                repulse += dir * (sidewaysMaxPush + contactPush) * overlap * contactShy;
                contactScrub += contactSpeedScrub * overlap * contactShy;
            }
            else if (!step.fieldOn)
            {
                float threshold = sidewaysWidth * 0.6f;
                if (absLat >= threshold) continue;
                float push = (threshold - absLat) / threshold;
                repulse += dir * push * sidewaysMaxPush * sideShy;
            }
        }
        step.desiredTactical += Mathf.Clamp(repulse, -(sidewaysMaxPush + contactPush), sidewaysMaxPush + contactPush);

        if (startDiag && Pack) StartDiag(step.desiredTactical, step.fieldOn, step.fieldLat, step.wantOvertake, repulse);

        if (contactScrub > 0f)
        {
            float scrubMph = contactScrub * step.dt;
            // Floor stops the ratchet: without it two cars in sustained contact cap each other to zero.
            step.speedCap = Mathf.Min(step.speedCap, Mathf.Max(_spline.CurrentMph - scrubMph, contactScrubFloorMph));
        }
    }

    // Stuck recovery: stalled well below profile pace → ignore follow-caps and commit around the blockage.
    void RecoverFromStall(ref Step step)
    {
        bool stalled = !PitRoad.HasTurnedIn(_spline) && _spline.CurrentMph < stallSpeedMph && _spline.DesiredMph > stallSpeedMph + 10f;
        _stallTimer = stalled ? _stallTimer + step.dt : 0f;
        if (_stallTimer >= stallTriggerSeconds && _recoveryTimer <= 0f)
        {
            _recoveryTimer = stallRecoverySeconds;
            // Pick the side away from whoever is blocking; fall back to drifting toward centerline.
            if (RaceField.TryGetAhead(_spline, minFollowDistance * 2f, out var stallBlocker, out _))
            {
                // Held up by a car that has stopped: out round it on the wide side, clear of it (see below).
                bool stoppedAhead = stallBlocker.CurrentMph < yellowPassBelowMph;
                _recoveryAroundStopped = stoppedAhead;
                float blockerLat = stoppedAhead ? stallBlocker.CarLateral : stallBlocker.LateralOnTrack;   // a stopped car's body
                _recoveryDir = stoppedAhead
                    ? (blockerLat < 0f ? 1f : -1f)
                    : (blockerLat >= _spline.LateralOnTrack ? -1f : 1f);
                float aroundAt = blockerLat;
                float aroundClear = stoppedPassClearance;
                bool waitForWay = false;
                if (stoppedAhead && runOffToAvoid)
                {
                    float gapSide = EscapeSide(blockerLat, LongitudinalGap(_spline, stallBlocker), out float edgeLat, ref aroundClear);
                    if (gapSide != 0f) { _recoveryDir = gapSide; aroundAt = edgeLat; }
                    else waitForWay = _escapeWayBusy;
                }
                if (waitForWay)
                {
                    // The way round is taken for the moment: no recovery into the wreck - look again in a moment.
                    _recoveryTimer = 0f;
                    _recoveryAroundStopped = false;
                }
                else SetPassTarget(stoppedAhead, aroundAt, aroundClear);
            }
            else
            {
                _recoveryDir = _spline.LateralOnTrack >= 0f ? -1f : 1f;
                _recoveryAroundStopped = false;
            }
            _stallTimer = 0f;
        }
        if (_recoveryTimer > 0f)
        {
            _recoveryTimer -= step.dt;
            step.speedCap = float.MaxValue;
            step.desiredTactical = _recoveryDir * overtakeLineOffset;
            // Round a stopped car for the whole recovery, not only the step it began on (_passAroundStopped is dropped
            // the next step, when no pass is wanted): out to clear of it - onto the grass if that is the way round.
            if (_passAroundStopped || _recoveryAroundStopped)
            {
                float needed = _passTargetLat + _recoveryDir * _passClearance - _spline.UntacticalLateral;
                if (needed * _recoveryDir > overtakeLineOffset) step.desiredTactical = needed;
            }
            _commitTimer = Mathf.Max(_commitTimer, commitHoldSeconds);
            _commitDir = _recoveryDir;
        }
    }

    // Payback: steer INTO the rival and drop self-preservation for the duration. Repulsion against
    // the target is skipped above, follow caps are discarded, and a small boost is requested when the
    // rival is ahead so the hit lands. VehicleCollision does the actual damage; the resulting contact
    // sours the relationship further via DriverRelationships.ReportContact.
    void LungeAtRival(ref Step step)
    {
        if (PaybackActive && _recoveryTimer <= 0f)
        {
            if (TryGetRivalTrackPose(out float rivalLat, out float rivalGap) && Mathf.Abs(rivalGap) <= paybackRange)
            {
                step.desiredTactical = _smoothedTactical + (rivalLat - _spline.LateralOnTrack);
                step.speedCap = float.MaxValue;
                if (rivalGap > 0.5f) step.speedBoost = Mathf.Max(step.speedBoost, paybackSpeedBoost);
                _commitTimer = 0f; // a lunge overrides any overtake commitment
            }
            else
            {
                _paybackTimer = 0f; // rival gone (pitted, wrecked clear, out of range) — stand down
                _paybackRivalSpline = null;
                _paybackRivalObstacle = null;
            }
        }
    }

    // How far off the road SplineDriver lets the car go.
    void OpenRunOffAndGrass(in Step step)
    {
        // The run-off is open while driving round a stopped car, a moment after, and for as long as the car is still out
        // on it - so it drives back onto the road rather than having the road edge snap in under it.
        bool avoiding = (_passAroundStopped && (step.wantOvertake || _recoveryTimer > 0f))
                        || (_recoveryAroundStopped && _recoveryTimer > 0f);
        if (avoiding) _runOffHold = runOffHoldSeconds;
        else if (_runOffHold > 0f) _runOffHold -= step.dt;
        bool offRoad = _spline.allowRunOff && _spline.GetRoadBounds(out float roadLo, out float roadHi)
                       && (_spline.LateralOnTrack < roadLo - 0.2f || _spline.LateralOnTrack > roadHi + 0.2f);
        _spline.allowRunOff = runOffToAvoid && !PitRoad.IsDrivingDown(_spline) && (avoiding || _runOffHold > 0f || offRoad);

        // The grass the same way, when the way round is out there: open while going round, a moment after, and for as
        // long as the car is still out on it - and slowly, the grass has none of the road's grip.
        if (!avoiding) _escapeGrass = false;
        bool grassAvoid = avoiding && _escapeGrass;
        if (grassAvoid) _grassHold = runOffHoldSeconds;
        else if (_grassHold > 0f) _grassHold -= step.dt;
        // The apron run in or out of the pits sits outside the road's bounds too, and is not grass: counted as grass, a
        // car that once had the grass open was held at grassEscapeMaxMph the whole way round the apron - and the rest
        // of the field out of the pits queued behind it at 30 mph (Daytona practice, 2026-11-25).
        bool onGrass = _spline.allowGrass && !_spline.OnApronRun
                       && _spline.GetBoundsAhead(0f, true, false, out float paveLo, out float paveHi)
                       && (_spline.LateralOnTrack < paveLo - 0.2f || _spline.LateralOnTrack > paveHi + 0.2f);
        _spline.allowGrass = grassToAvoid && !PitRoad.IsDrivingDown(_spline) && (grassAvoid || _grassHold > 0f || onGrass);
        _offPavement = onGrass;
    }

    // Converge on the desired offset like a driver turning the wheel: accelerate into the move, carry no more
    // than maxLateralSpeed, and slow so as to arrive on the target rather than at full rate. Dead-zone
    // prevents twitching near target. Driving round a stopped car is an avoidance move - quicker throughout.
    //
    // The way round a stopped car is a place across the ROAD (clear of the car), but the offset is laid on the racing
    // line, and where that line moves across the road (setting up the next corner) a slew-limited offset trailed it
    // and the car drifted back in toward the wreck: at Watkins Glen 1.2 m in over the last 45 m, a wheel in the last
    // stopped car (WreckEscapeGreenSimTests). So while going round one, the line's own movement is taken off the
    // offset at once - the car holds its place on the road and only the move itself is slewed.
    void MoveAcross(in Step step)
    {
        float untactical = _spline.UntacticalLateral;
        bool holdRoadLateral = !_spline.LaneFollowing && !PitRoad.IsDrivingDown(_spline)
                               && ((_passAroundStopped && step.wantOvertake) || (_recoveryAroundStopped && _recoveryTimer > 0f));
        if (holdRoadLateral && !float.IsNaN(_prevUntactical))
        {
            float lineMoved = untactical - _prevUntactical;
            if (Mathf.Abs(lineMoved) < 0.5f) _smoothedTactical -= lineMoved;   // larger is a seam (pit merge), not the line
        }
        // Alongside the car it is attacking, or shutting the inside: a place on the road too. And an AI car on a road
        // course held off the player's, beside it on Auto: aimed along the line, it left the room and then turned in across
        // the player anyway (the bus stop at Watkins Glen, 2026-12-30). Not between AI cars: a whole field doing it ran wide
        // of Turn 1 (GrandstandRaceSimTests), and kept side by side through the chicanes they touched more, not less. They give
        // each other room by the one behind seeing it coming (ConvergingSeparation).
        _pinnedShare = Mathf.MoveTowards(_pinnedShare, _alongsidePinned && _playerAlongside && RoadCourseTacticsOn ? 1f : 0f, step.dt / 0.2f);
        float held = Mathf.Max(_placedShare, _pinnedShare);
        // Holding its side off the green: a place on the road, all the way round the first corner. Held as an offset off
        // the line, slewed after it, both columns were carried onto the apex together.
        bool holdsPlace = step.holdingStartSide && startSideHoldThroughCorner && !_playerLaneMove;
        if (holdsPlace) held = 1f;
        _spline.holdsPlace = holdsPlace;
        if (!holdRoadLateral && held > 0f && !float.IsNaN(_prevUntactical))
        {
            float lineMoved = untactical - _prevUntactical;
            if (Mathf.Abs(lineMoved) < 0.5f) _smoothedTactical -= lineMoved * held;
        }
        _spline.placeHeld = held;
        _prevUntactical = untactical;
        float diff = step.desiredTactical - _smoothedTactical;
        if (Mathf.Abs(diff) < tacticalDeadzone) diff = 0f;
        float lateralSpeed = _passAroundStopped ? Mathf.Max(maxLateralSpeed, stoppedPassLateralSpeed) : maxLateralSpeed;
        float lateralAccel = Mathf.Max(0.1f, _passAroundStopped ? maxLateralAccel * 3f : maxLateralAccel);
        if (!_passAroundStopped && brakingLateralShare < 1f)
        {
            float heavy = Mathf.Clamp01((_spline.CurrentMph - _spline.TargetMph) / Mathf.Max(1f, heavyBrakingOverMph));
            lateralSpeed *= Mathf.Lerp(1f, _placedShare > 0f ? tacticBrakingLateralShare : brakingLateralShare, heavy);
        }
        if (Pack && (_packMoving || step.fieldOn))
        {
            lateralSpeed = Mathf.Max(lateralSpeed, packLateralSpeed);
            lateralAccel = Mathf.Max(lateralAccel, packLateralAccel);
        }
        if (_placedShare > 0f)
        {
            lateralSpeed *= tacticLateralSpeed / Mathf.Max(0.1f, maxLateralSpeed);
            lateralAccel = Mathf.Max(lateralAccel, tacticLateralAccel);
        }
        else if (_playerLaneMove)
        {
            lateralSpeed *= playerLaneSpeedScale;
            lateralAccel *= playerLaneSpeedScale;
        }
        float wantVelocity = Mathf.Sign(diff) * Mathf.Min(lateralSpeed, Mathf.Sqrt(2f * lateralAccel * Mathf.Abs(diff)));
        _tacticalVelocity = Mathf.MoveTowards(_tacticalVelocity, wantVelocity, lateralAccel * step.dt);
        float move = _tacticalVelocity * step.dt;
        // Never step past the target: arrive and stop.
        if (diff != 0f && Mathf.Sign(move) == Mathf.Sign(diff) && Mathf.Abs(move) > Mathf.Abs(diff))
        {
            move = diff;
            _tacticalVelocity = 0f;
        }
        // Pinned by a car alongside and on the target: arrived, not coasting. Coasting on here let the leftover lateral speed carry the
        // car past a target pinned where it stood - which is what a car alongside pins it to (AlongsideWallClamp holds
        // "here") - and each step's new "here" was a little closer: at Daytona's green a car ratcheted 1.8 m across
        // into the door of the car beside it while its target said hold (2026-11-21).
        else if (diff == 0f && _alongsidePinned && Mathf.Sign(_tacticalVelocity) == _alongsidePinnedToward)
        {
            move = 0f;
            _tacticalVelocity = 0f;
        }
        _smoothedTactical += move;
        // Out of the pits and keeping to their side (SplineDriver.PitExitHold): that is where we are, whatever we would
        // rather do, so the joining is done from there. Bar going round a stopped car.
        if (_spline.HoldingPitExit)
        {
            if (_passAroundStopped || _recoveryAroundStopped && _recoveryTimer > 0f) _spline.EndPitExitHold();
            else
            {
                _smoothedTactical = _spline.PitExitHoldLateral - untactical;
                _tacticalVelocity = 0f;
            }
        }
        // The line moved us too, and it does not know about the car alongside.
        float at = untactical + _smoothedTactical;
        float keptAt = Mathf.Clamp(at, _spline.roadWallLo, _spline.roadWallHi);
        if (keptAt != at)
        {
            _smoothedTactical = keptAt - untactical;
            _tacticalVelocity = 0f;
        }
        _keptLateral = keptAt;
    }
    float _keptLateral = float.NaN;   // the place across the road MoveAcross left us at

    // A car holding an oval lane ignores the tactical offset - the lane owns its line - so the way round a stopped
    // car goes to SplineDriver as its own offset on top of the lane, out at the avoidance rate and back onto the
    // lane at the ordinary one once the move is done. Without it, all a lane car could do about a wreck in its
    // lane was brake for it.
    void SwerveInOvalLane(in Step step)
    {
        bool avoidingStopped = _passAroundStopped && step.wantOvertake && !PitRoad.IsDrivingDown(_spline);
        _spline.avoidingStopped = avoidingStopped;
        if (_spline.LaneFollowing && !PitRoad.IsDrivingDown(_spline))
        {
            float avoidTarget = avoidingStopped ? step.desiredTactical : 0f;
            float avoidRate = avoidingStopped ? Mathf.Max(maxLateralSpeed, stoppedPassLateralSpeed) : maxLateralSpeed;
            _spline.laneAvoidLateral = Mathf.MoveTowards(_spline.laneAvoidLateral, avoidTarget, avoidRate * step.dt);
        }
        else _spline.laneAvoidLateral = 0f;
    }

    // Manoeuvre cooldown, started once as we settle back to neutral after a move. It used to be re-armed on
    // every neutral frame, so it sat at manoeuvreCooldown forever and no overtake could ever begin — the
    // whole field ran nose to tail and nobody passed.
    void RunManoeuvreCooldown(in Step step)
    {
        bool settled = Mathf.Abs(_smoothedTactical) < tacticalDeadzone && Mathf.Abs(step.desiredTactical) < tacticalDeadzone;
        if (settled && _wasManoeuvring) _cooldownTimer = manoeuvreCooldown;
        _wasManoeuvring = !settled;
        if (_cooldownTimer > 0f) _cooldownTimer -= step.dt;
    }

    // A slip is late, weak brakes into a corner rather than a wander off line. Not in a pack.
    bool MistakeFadesBrakes => mistakeAsBrakeFade && !Pack;

    // Mistake roll. No longer a flat per-second dice throw: a driver with a rival filling the mirrors on
    // worn tyres is far likelier to make an error than the same driver alone on fresh rubber, and even a
    // metronome cracks eventually. The weighting lives in RaceCraft so it can be unit-tested in EditMode.
    // An active mistake adds wobble + a pace dip, as before.
    void RollForMistake(float dt, float grip)
    {
        // Nose to tail on an oval a car that slows for nothing is run into (Texas, 2026-12-08: three of the day's eleven
        // cautions began with one), so there they are for a driver with nobody behind.
        if (ovalMistakeClearM > 0f && _spline.LaneFollowing && GapBehind(ovalMistakeClearM) < ovalMistakeClearM)
        {
            _mistakeTimer = 0f;
            _mistakeArmed = false;
            return;
        }
        if (MistakeFadesBrakes && _mistakeArmed && _mistakeTimer <= 0f && _spline.PlannedDecelMps2() >= mistakeBrakeZoneDecel)
        {
            _mistakeArmed = false;
            _mistakeTimer = Random.Range(0.25f, 1f);
        }
        if (_mistakeTimer > 0f)
        {
            _mistakeTimer -= dt;
            // In a pack a slip is a twitch, not a lurch: three wide, a metre's wander is the wall or the car beside.
            if (!MistakeFadesBrakes) _smoothedTactical += _mistakeWobbleDir * mistakeWobble * (Pack ? 0.25f : 1f) * dt;
        }
        else if (mistakeProbabilityPerSecond > 0f && !_mistakeArmed)
        {
            float perSecond = RaceCraft.MistakeChancePerSecond(
                // Not in a plate pack: there the extra slips broke up the three-wide rows (Talladega 3-wide 34-41% ->
                // 9-20%, Daytona passes 229 -> 123 on one roster), and holding the pack is the point.
                mistakeProbabilityPerSecond * (1f + RoadCourseTactics.OverdriveMistakes * _overdrive) * mistakeScale * (Pack ? 1f : AIRatings.MistakeScale(TrackConditions.AiCautionProneness)),
                consistency01, PressureFromBehind(), 1f - grip);
            if (Random.value < perSecond * dt)
            {
                if (MistakeFadesBrakes) _mistakeArmed = true;   // goes off in the next braking zone
                else
                {
                    _mistakeTimer = mistakeDurationSeconds;
                    _mistakeWobbleDir = Random.value < 0.5f ? -1f : 1f;
                }
            }
        }
    }

    // The pace to carry, as a share of the car's own.
    void SetPace(in Step step, float grip)
    {
        // On a plated superspeedway every car has the same plate: a weaker driver asking for less everywhere just fell
        // out of the draft and never came back, and the pack strung out. Keep only platePaceSpread of the difference.
        float basePace = TrackConditions.AiParity ? 1f + (_basePaceMultiplier - 1f) * platePaceSpread : _basePaceMultiplier;
        float effectivePace = basePace * difficultyPace * TrackConditions.AiPaceMultiplier * grip * step.blueFlagLiftFactor;
        if (_input == null) _input = GetComponent<SplineInputDriver>();
        bool lapse = _mistakeTimer > 0f && !MistakeFadesBrakes;
        bool lift = lapse && mistakeIsALift && _input != null && _input.enabled;
        if (_input != null) _input.mistakeLiftShare = lift ? mistakePaceFactor : 1f;
        if (lapse && !lift) effectivePace *= mistakePaceFactor;
        // Finding the pace at a new track: practice and qualifying only, over the first minutes on track.
        if (!PitRoad.IsDrivingDown(_spline)) _trackSeconds += step.dt;
        if (RaceWeekend.IsPracticeLike) effectivePace *= AIRatings.AdaptationPace(adaptability01, _trackSeconds);
        // Tyre management: the dynamic model's tyres are added by PlayerVehicleController's Start, so found late.
        if (_tyres == null) _tyres = GetComponent<TireModel>();
        if (_tyres != null) _tyres.driverWearScale = tyreWearScale * (1f + RoadCourseTactics.OverdriveWear * _overdrive);
        if (_input != null) _input.brakeScale = _deepTimer > 0f ? deepBrakeScale : _mistakeTimer > 0f && MistakeFadesBrakes ? mistakeBrakeScale : 1f;
        _spline.paceMultiplier = effectivePace;
    }

    // The speed caps with the last word.
    void ApplyFinalSpeedCaps(ref Step step)
    {
        GiveUpTheCorner(ref step);
        _attackCapMph = step.speedCap;
        // Yellow zone: a clear lift off the pace we'd carry here, applied last so nothing above (a recovery, a
        // payback lunge, a tow) can race through the scene. DesiredMph is the profile speed before any cap, so
        // this never ratchets itself down; last step's tow is taken back out of it.
        if (UnderYellow)
        {
            float cleanPace = Mathf.Max(0f, _spline.DesiredMph - _spline.aiSpeedBoostMph);
            step.speedCap = Mathf.Min(step.speedCap, RaceCraft.YellowSpeedCap(cleanPace, yellowPaceFactor, yellowFloorMph));
            step.speedCap = Mathf.Min(step.speedCap, step.incidentStopCap);
            step.speedBoost = 0f;
        }

        // Holding an oval lane under green (Docs/Oval-Lanes.md): the lane train owns the gap to the car ahead
        // (SplineDriver.trainFollowing) and the lane owns the line, so the follow caps above stand aside - they are
        // built for passing and would brake the train in steps. The tow boost stays (it keeps a slower car hanging
        // on in the draft) and so does everything under a yellow.
        if (_spline.LaneFollowing && _spline.trainFollowing && !PitRoad.IsDrivingDown(_spline) && !UnderYellow)
            step.speedCap = float.MaxValue;
        // ...but never past a stopped car we have not yet got out from behind. The train leaves stopped cars to this
        // while the car is steering round one (SplineDriver.avoidingStopped), so it is the only brake for it then.
        step.speedCap = Mathf.Min(step.speedCap, step.stopShortCap);
        if (!Pack || UnderYellow || !HeadingInToPit) _pitHuntCapMph = float.MaxValue;
        step.speedCap = Mathf.Min(step.speedCap, _pitHuntCapMph);
        // The grass speed is for the grass. While the car is still on the road heading for it, the wreck itself is the
        // brake (stopShortCap): capping it the moment the grass opened stood a car on its brakes from 197 mph in the
        // middle of the Daytona pack, a hundred metres short of the wreck, and the cars behind ran into it (2026-11-21).
        if (_spline.allowGrass && _offPavement) step.speedCap = Mathf.Min(step.speedCap, grassEscapeMaxMph);
    }

    // How much more room than a stock car this car needs behind another (VehicleInfo.followHeadwayScale).
    float CarHeadwayScale => _spline.vehicleInfo != null ? _spline.vehicleInfo.followHeadwayScale : 1f;

    // Share of the follow headway kept behind this car: less behind a slower driver on a road course (roadChaseHeadwayShare),
    // so a quicker car runs close enough to it to have a run. Whole headway in lanes, in a pack and under yellow.
    float ChaseHeadwayShare(SplineDriver other)
    {
        if (Lanes || roadChaseHeadwayShare >= 1f || UnderYellow) return 1f;
        if (!_byDriver.TryGetValue(other, out var them) || them == null) return 1f;
        float edge = _basePaceMultiplier - them._basePaceMultiplier;
        float min = Mathf.Max(roadChaseMinPace, 1e-4f);
        return Mathf.Lerp(1f, roadChaseHeadwayShare, Mathf.InverseLerp(min, 2f * min, edge));
    }

    // The speed (mph) a car in our corridor this far (m) ahead allows us, faded by how squarely it sits in our path.
    // float.MaxValue when it allows anything.
    float FollowCap(float blockerMph, float blockGap, float overlap01, float headway, float followMargin,
                    float launchCapBlend, bool underYellow, bool shove = false, bool trainFull = false)
    {
        float cap = float.MaxValue;
        float mySpeedMps = _spline.CurrentMph * MphToMps;
        float closingMps = Mathf.Max(0f, mySpeedMps - blockerMph * MphToMps);
        float brakeDist = (closingMps * closingMps) / (2f * Mathf.Max(followDecelMps2, 1f));
        float reqGap = (minFollowDistance + mySpeedMps * headway + brakeDist)
                       * Mathf.Lerp(1.15f, 0.85f, _phaseAggression) * followMargin;
        if (!Pack && !Lanes && !underYellow && _greenSeconds < roadStartSpread.y && blockerMph > 0.7f * _spline.CurrentMph)
        {
            // Still opening out off the green: onto the gap there is to be by now, not the brakes for the whole of it.
            float grown = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(roadStartSpread.x, roadStartSpread.y, _greenSeconds));
            float air = Mathf.Lerp(roadStartAir, Mathf.Max(roadStartAir, (reqGap - CarLength) * Mathf.Lerp(_startShare, 1f, grown * grown)), grown);
            float opening = RoadCourseTactics.AttackFollowMph(blockerMph, blockGap, CarLength, air);
            // Off the throttle for it, not on the brakes, while there is still air to the bumper ahead and it is not slowing.
            if (blockGap > CarLength + 0.6f * roadStartAir && blockerMph > _spline.CurrentMph - 6f)
                opening = Mathf.Max(opening, blockerMph - roadStartOpenMph);
            return Mathf.Lerp(_spline.DesiredMph, Mathf.Min(_spline.DesiredMph, opening), overlap01);
        }
        if (Pack) launchCapBlend = RaceCraft.LaunchFollowShare(launchCapBlend, _spline.CurrentMph, blockerMph, packLaunchSlowMph);
        bool packFollow = Pack && !underYellow && blockerMph > _spline.CurrentMph * 0.75f;
        if (packFollow)
        {
            // Bump drafting: close up to a bumper's width behind the car ahead and sit there.
            float packCap = Mathf.Lerp(_spline.DesiredMph, PackFollowCap(blockerMph, blockGap, shove, trainFull), launchCapBlend);
            cap = Mathf.Min(cap, Mathf.Lerp(_spline.DesiredMph, packCap, overlap01));
        }
        else if (blockGap < reqGap)
        {
            // Ease from the blocker's speed (at reqGap) down to a touch under it (at hardFollowGap).
            float close01 = Mathf.InverseLerp(reqGap, hardFollowGap, blockGap);
            float followCap = Mathf.Lerp(blockerMph, Mathf.Max(0f, blockerMph - 6f), close01);
            // A car far slower than us - stopped, spun, crawling: brake down to it along a curve that arrives at its speed
            // at hardFollowGap, not to its speed at once. reqGap grows with the closing speed squared, so at 186 mph a car
            // stopped 350 m up the lane asked for 0 straight away; the follower stood on its brakes in the middle of the
            // pack and the cars behind ran into it, one spin taking 10-24 cars with it (Daytona and Texas soak races,
            // 2026-12-21). Following a car near our own speed is left to the ease above.
            if (followStopBrakeShare > 0f && blockerMph < _spline.CurrentMph * followCurveBelowShare)
            {
                float room = Mathf.Max(0f, blockGap - hardFollowGap);
                float blockerMps = blockerMph * MphToMps;
                float curveMph = Mathf.Sqrt(blockerMps * blockerMps + 2f * followDecelMps2 * followStopBrakeShare * room) / MphToMps;
                followCap = Mathf.Max(followCap, Mathf.Min(curveMph, _spline.DesiredMph));
            }
            // Rolling start: blend from our own race pace toward the follow cap over the launch window.
            followCap = Mathf.Lerp(_spline.DesiredMph, followCap, launchCapBlend);
            // Laterally clearing the blocker fades the cap back to race pace — drive past, don't shadow it.
            followCap = Mathf.Lerp(_spline.DesiredMph, followCap, overlap01);
            cap = Mathf.Min(cap, followCap);
        }
        if (blockGap < hardFollowGap && !packFollow)
            cap = Mathf.Min(cap, Mathf.Lerp(_spline.DesiredMph, blockerMph * 0.6f, overlap01));
        return cap;
    }

    // Keep a lateral target off any car alongside: never closer to it than alongsideWallGap, and never further
    // toward it than we already are. Cars alongside, or a little ahead or behind (more behind when it is closing
    // on us), count - the human car too.
    float AlongsideWallClamp(float desiredTactical)
    {
        float here = _spline.LateralOnTrack;
        float baseLat = _spline.UntacticalLateral;
        // Where we put ourselves last step, not where the line has carried that since: a wall that lets a car stay where
        // it is let it stay a line's step further over every step, all the way across (2 m in 0.4 s off Turn 1).
        bool keepPlace = KeepsPlaceOffTheStart;
        if (keepPlace && Mathf.Abs(_keptLateral - here) < 0.5f) here = _keptLateral;
        float target = baseLat + desiredTactical;
        float gap = (TrackConditions.AiAlongsideGap > 0f ? TrackConditions.AiAlongsideGap : alongsideWallGap) + ExtraWidth;
        // In a pack the car beside us in the next lane is a wall a lane away: we hold our lane until it has gone. Kept at
        // 0.9 of the spacing, a car could start a lane change toward one alongside, and at 190 mph the turn-in carried it
        // the last half metre into its door (Daytona, 2026-11-21).
        float gapNeeded = Pack ? LaneSpacing * 0.97f : gap;
        float myMps = _spline.CurrentMph * MphToMps;
        float hi = float.PositiveInfinity, lo = float.NegativeInfinity;
        _playerAlongside = false;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var other = drivers[i];
            if (other == null || other == _spline || PitRoad.IsDrivingDown(other)) continue;
            if (System.Math.Abs(other.TrackLength - _spline.TrackLength) > 0.5f) continue;
            float wasLo = lo, wasHi = hi;
            WallFrom(LongitudinalGap(_spline, other), LateralOf(other), other.CurrentMph * MphToMps - myMps,
                     here, gapNeeded, ref lo, ref hi);
            if ((lo != wasLo || hi != wasHi) && _byDriver.TryGetValue(other, out var them) && them != null && them.HasPlayerLane)
                _playerAlongside = true;
        }
        var obstacles = RaceObstacles.All;
        for (int i = 0; i < obstacles.Count; i++)
        {
            var p = obstacles[i];
            if (p == null || p.ObstacleTrack == null || p.ObstacleTrack != _spline.track) continue;
            WallFrom(SignedGapTo(p.TrackDistance), p.TrackLateral, p.SpeedMph * MphToMps - myMps, here, gapNeeded, ref lo, ref hi);
        }
        _alongsidePinned = false;
        if (!float.IsNaN(_startSideShare)) _startAlone = _startLetGo = 0f;
        else
        {
            _startLetGo += Time.fixedDeltaTime;
            _startAlone = lo == float.NegativeInfinity && hi == float.PositiveInfinity ? _startAlone + Time.fixedDeltaTime : 0f;
            if (_startAlone >= startClearSeconds || _startLetGo >= startClearMaxSeconds) _startOver = true;
        }
        if (keepPlace)
        {
            _spline.roadWallLo = lo > hi ? here : lo;
            _spline.roadWallHi = lo > hi ? here : hi;
        }
        // Squeezed both sides: hold where we are - or in a pack, the middle of the two, since "where we are" is where the
        // car has drifted to and holding it walked the car into one of them.
        if (lo > hi) return (Pack ? (lo + hi) * 0.5f : here) - baseLat;
        float clamped = Mathf.Clamp(target, lo, hi);
        if (clamped != target) { _alongsidePinned = true; _alongsidePinnedToward = Mathf.Sign(target - clamped); }
        return clamped - baseLat;
    }

    // Still sorting itself out off the green: see alongsideHoldsRoad.
    bool KeepsPlaceOffTheStart => alongsideHoldsRoad && !_startOver && !Pack && !_spline.LaneFollowing;
    bool _startOver = true;
    float _startMiddleAt = -1f;       // s after the green this car goes for the middle of the road; under 0 = it doesn't
    bool _inStartMiddle;
    float _startShare = 1f;           // this green's share of the full following distance (roadStartShare)
    float _startAlone, _startLetGo;   // seconds since the side-hold ended: with nobody alongside, and in all

    void WallFrom(float gap, float otherLat, float closingFromBehindMps, float here, float gapNeeded, ref float lo, ref float hi)
    {
        float ahead = alongsideLength + 1.5f;
        float behind = ahead + Mathf.Max(0f, closingFromBehindMps) * 0.5f;
        // The player's own lane pick: only a car actually in the way blocks it - one overlapping us, or within
        // playerLaneDaylight of either bumper. A car-sized hole is enough (Josh, 2026-11-21: "always make the move if
        // there is sufficient space, even if there's barely any gap").
        if (_playerLaneMove) ahead = behind = CarLength + playerLaneDaylight;
        // Attack runs closer alongside than the AI's own gap.
        if (_playerLaneMove && _attack.Side != 0 && RoadCourseTacticsOn) gapNeeded = Mathf.Min(gapNeeded, CarWidth + RoadCourseTactics.AttackDaylight - 0.1f);
        if (gap > ahead || gap < -behind) return;
        float side = otherLat - here;
        if (Mathf.Abs(side) > gapNeeded * 2.5f) return;   // well clear: a lane or more between us
        if (Mathf.Abs(side) < 0.3f) return;   // on top of each other: no side to keep to - the contact response sorts it
        // In line, not alongside: a car overlapping us across the road and more than a length up or down it is one we
        // follow or lead. At Daytona's start the car a row behind in our own column (6.5 m back) counted as a wall the
        // moment we drifted a few tenths off the column - with the real neighbour on the other side that "squeezed"
        // us, the squeezed car held wherever it had drifted to, and drifted on into its neighbour (2026-11-21).
        // In a pack the cars push each other: bumper to bumper the gap is a car length or a touch under it, and that is
        // still nose to tail. Counted as alongside from there, a car nudged 0.3 m off its groove by the bump took the car
        // it was pushing for a wall on one side, had its real neighbour on the other, and steered for the middle of the
        // two - half a lane out, wedged for up to 11 s, until it clipped somebody (both cautions of the 11:17 Daytona
        // soak, 2026-12-22).
        if (RaceCraft.InLineNotAlongside(side, gap, CarWidth, CarLength, Pack ? packInLineShare : 1f,
                                         Pack ? packSquareInLineShare : 1f)) return;
        // Already closer than the gap: off a pack track, hold where we are rather than lurch away. In a pack, "where we
        // are" is where the car has drifted to - the brain follows the dynamic car - so holding it ratcheted a car down
        // the banking into the door of the one beside it at Daytona's green, each step's drift becoming the new wall
        // (2026-11-21). There the wall stays put and the car is steered back out to it.
        if (Pack)
        {
            if (side >= 0f) hi = Mathf.Min(hi, otherLat - gapNeeded);
            else lo = Mathf.Max(lo, otherLat + gapNeeded);
        }
        else if (side >= 0f) hi = Mathf.Min(hi, Mathf.Max(otherLat - gapNeeded, here));
        else lo = Mathf.Max(lo, Mathf.Min(otherLat + gapNeeded, here));
    }

    // Still getting up to speed off a start or restart: under restartSettleSpeedShare of the clean-air race speed here,
    // and inside restartSettleMaxSeconds of the green.
    // Still getting up to speed off the last green (start or restart), for the throttle side (SplineInputDriver).
    public bool SettlingAfterGreen => RestartSettling(_greenSeconds);

    bool RestartSettling(float sinceGreen)
    {
        if (sinceGreen < 0f || sinceGreen >= restartSettleMaxSeconds) return false;
        // Race speed, not what the brain wants this instant: off the start that is still the launch ramp, and 95% of it
        // was ~80 mph - the Daytona field broke formation two seconds after the green and went three wide (2026-11-21).
        // On a plate track race speed is the plate.
        float clean = TrackConditions.PlateMph > 0f
            ? TrackConditions.PlateMph
            : Mathf.Max(0f, _spline.DesiredMph - _spline.aiSpeedBoostMph);
        return _spline.CurrentMph < clean * restartSettleSpeedShare;
    }

    // ---- Lateral field ----

    // Where across the road to be and the follow cap there (mph), from the cars around us (LateralField).
    bool FieldSolve(out float lateral, out float capMph)
    {
        lateral = _spline.LateralOnTrack;
        capMph = float.MaxValue;
        if (!_spline.GetLateralBounds(out float lo, out float hi) || hi - lo < 0.5f) return false;
        var vi = _spline.vehicleInfo;
        var s = LateralField.Settings.Default;
        s.Horizon = fieldHorizon;
        s.MoveCost = fieldMoveCost;
        s.Stickiness = fieldStickiness;
        s.SideGap = fieldSideGap;
        // Plan round the cars as big as they really are: the collider is the bodywork (VehicleCollision), and a
        // field that thought cars were 2 m wide parked them 2.4 m apart, a tenth of a metre inside each other.
        if (_collision == null) _collision = GetComponent<VehicleCollision>();
        if (_collision != null)
        {
            float width = _collision.halfExtents.x * 2f;
            s.CarWidth = width;
            s.CarLength = _collision.halfExtents.y * 2f;
            s.CorridorClear = width + (s.CorridorClear - s.CorridorFull);
            s.CorridorFull = width;
        }
        float myMps = _spline.CurrentMph * MphToMps;
        if (Pack) { s.FollowGap = PackFollowGapHere(); s.CloseDecel = packCloseDecel; s.PushLinkGap = DraftAero.LinkGap; }
        else
        {
            // Away from a pack the field follows at the braking-aware gap and sheds closing speed like a racing car;
            // a corner ahead makes running off the line cost speed.
            s.FollowGap = minFollowDistance + myMps * followHeadwaySeconds * TrackConditions.AiFollowScale * CarHeadwayScale;
            s.CloseDecel = followDecelMps2 * 0.5f;
            s.CornerRadius = _spline.CurvatureRadiusAhead(Mathf.Max(30f, myMps * fieldHorizon));
            s.OffLineCost = fieldOffLineCost;
        }
        if (vi != null)
        {
            s.TowMaxGap = vi.draftingMaxGap * TrackConditions.DraftRangeScale;
            s.TowGain = vi.draftingTopSpeedGain * TrackConditions.DraftScale;
        }
        s.PushGain = RestrictorPlate.PushTopSpeedGain * TrackConditions.PushScale;
        _field.S = s;

        _fieldCars.Clear();
        float ahead = 150f, behind = s.PushLinkGap * s.PushMaxChain;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var other = drivers[i];
            if (other == null || other == _spline || PitRoad.IsDrivingDown(other)) continue;
            if (System.Math.Abs(other.TrackLength - _spline.TrackLength) > 0.5f) continue;
            float g = LongitudinalGap(_spline, other);
            if (g > ahead || g < -behind) continue;
            _fieldCars.Add(new FieldCar { Gap = g, Lateral = other.LateralOnTrack, LateralRate = other.LateralRate,
                                          Speed = other.CurrentMph * MphToMps, Heading = FieldHeading(other) });
        }
        var obstacles = RaceObstacles.All;
        for (int i = 0; i < obstacles.Count; i++)
        {
            var p = obstacles[i];
            if (p == null || p.ObstacleTrack == null || p.ObstacleTrack != _spline.track) continue;
            float g = SignedGapTo(p.TrackDistance);
            if (g > ahead || g < -behind) continue;
            _fieldCars.Add(new FieldCar { Gap = g, Lateral = p.TrackLateral, Speed = p.SpeedMph * MphToMps, Heading = float.NaN });
        }

        // Clean-air speed here: what the profile wants without the tow it was given, and never over the plate.
        float clean = Mathf.Max(0f, _spline.DesiredMph - _spline.aiSpeedBoostMph);
        if (TrackConditions.PlateMph > 0f) clean = Mathf.Min(clean, TrackConditions.PlateMph);
        // A superspeedway pack races in its grooves: the field picks which one.
        System.Collections.Generic.List<float> lanes = null;
        if (Pack && LaneGeometry(out _, out _, out int laneCount))
        {
            _fieldLanes.Clear();
            for (int k = 0; k < laneCount; k++) _fieldLanes.Add(LaneLateral(k));
            lanes = _fieldLanes;
        }
        float here = _spline.LateralOnTrack;
        var r = _field.Solve(here, _spline.CurrentMph * MphToMps, clean * MphToMps, lo, hi,
                             _spline.UntacticalLateral, _fieldTarget, _fieldCars, lanes);
        // A move under way is seen through - a pack doesn't back out of a lane change halfway across - unless the way
        // there has closed. Only a fresh decision once the car has arrived.
        float target = r.TargetLateral;
        float cap = r.SpeedCap;
        _fieldDecisionTimer -= Time.fixedDeltaTime;
        bool decide = _fieldDecisionTimer <= 0f || float.IsNaN(_fieldTarget);
        if (decide) _fieldDecisionTimer = fieldDecisionInterval * Random.Range(0.75f, 1.25f);
        if ((FieldMoving || !decide) && !float.IsNaN(_fieldTarget) && _field.Reachable(here, _fieldTarget) && !r.Squeezed)
        {
            target = _fieldTarget;
            cap = _field.CapAlong(here, target);
        }
        _fieldTarget = target;
        lateral = target;
        if (cap < float.MaxValue) capMph = cap / MphToMps;
        return true;
    }

    // Still on the way to the lateral the field chose.
    bool FieldMoving => !float.IsNaN(_fieldTarget) && Mathf.Abs(_fieldTarget - _spline.LateralOnTrack) > 0.35f;

    // Where another car is going across the road, if it has committed to a move (NaN = staying put).
    float FieldHeading(SplineDriver other)
    {
        if (other.LeftTheLanes || !_byDriver.TryGetValue(other, out var b) || b == null) return float.NaN;
        if (b.FieldMoving) return b._fieldTarget;
        if (b._packMoving && b._packLane >= 0) return LaneLateral(b._packLane);
        return float.NaN;
    }

    // ---- Pack racing ----

    // Bump drafting (Draftmaster.Sim.BumpDraft): this driver's clock, a few seconds leaning on the car ahead and a few
    // hanging back from it.
    bool _shoving;
    float _shoveTimer;
    bool _overdoing;   // this shove is one the driver gets wrong (BumpDraft.OverdoneShare)
    int _carsPushed;   // cars ahead in the train this one is on the back of, 0 = on nobody's bumper
    float _lineGap = float.MaxValue;   // centre-to-centre gap (m) to the car ahead in our line, MaxValue = clear road
    int _pushedSteps;  // steps left of having somebody on our own bumper
    bool _hookRolled;  // this shove has landed, and had its chance of turning the car ahead
    const int PushedForSteps = 4;

    // On the bumper of the car ahead, in its line: leaning on it, or as good as touching without meaning to.
    bool InTrainWith(float gap, bool shove, float aheadLateral)
        => gap < CarLength + (shove ? BumpDraft.PushingM : BumpDraft.TouchingM)
           && Mathf.Abs(aheadLateral - _spline.CarLateral) < BumpDraft.SameLineM;

    // The brake (m/s²) wanted for the bumper ahead: arriving on it too fast, past it, or third in line behind a pair.
    float BumperBrake(float aheadMph, float gap, bool trainFull)
    {
        float closing = (_spline.CurrentMph - aheadMph) * MphToMps, air = gap - CarLength;
        float brake = _overdoing ? 0f : BumpDraft.CheckDecel(closing, air);
        return trainFull && !UnderYellow ? Mathf.Max(brake, BumpDraft.ThirdCarDecel(closing, air, BumpDraft.ThirdCarGap + ExtraLength - CarLength)) : brake;
    }

    // Is a car driven by hand within this gap (centre to centre) of a car ahead in its line itself?
    bool ObstacleBehind(PlayerVehicleController p, float len, float gap)
    {
        var field = RaceField.Drivers;
        for (int i = 0; i < field.Count; i++)
        {
            var other = field[i];
            if (other == null || other == _spline) continue;
            float g = Mathf.Repeat(other.DistanceOnTrack - p.TrackDistance, len);
            if (g > 0f && g < gap && Mathf.Abs(other.CarLateral - p.TrackLateral) < BumpDraft.SameLineM) return true;
        }
        return false;
    }

    void StepShove(float dt)
    {
        if (_pushedSteps > 0) _pushedSteps--;
        _shoveTimer -= dt;
        if (_shoveTimer > 0f) return;
        _shoving = !_shoving;
        _hookRolled = false;
        _shoveTimer = BumpDraft.PhaseSeconds(_shoving, _phaseAggression, Random.value, _runIn);
        _overdoing = _shoving && _pvc != PlayerVehicleController.Local && Random.value < BumpDraft.OverdoneShare(_phaseAggression, _runIn);
    }

    // An overdone push has landed: once a shove, it may turn the car ahead (BumpDraft.HookShare).
    void RollForHook(AIRacingBehaviour lead, float aheadLateral)
    {
        _hookRolled = true;
        float off = _spline.CarLateral - aheadLateral;
        if (lead._pvc == null || !lead._pvc.enabled || Random.value >= BumpDraft.HookShare(off)) return;
        // CarLateral is + to the right of travel, a yaw + to the left.
        lead._pvc.ApplyHook(BumpDraft.HookYaw(-off));
        Debug.Log($"[Push] {name} hooks {lead.name} at {_spline.DistanceOnTrack:0} m, {off:0.0} m off square");
    }

    // May we lean on the car ahead, whose body is at this lateral? Up to speed on a straight that has a while to run,
    // squarely behind it, neither changing lane nor running hot. byHand: the car ahead is a player's, and nobody overdoes
    // a push on one.
    bool MayShove(float aheadLateral, bool byHand = false)
    {
        if (byHand) _overdoing = false;
        if (!_shoving || !Pack || UnderYellow || _packMoving || RestartSettling(_greenSeconds) || EngineHot) return false;
        if (Mathf.Abs(aheadLateral - _spline.CarLateral) > (_overdoing ? BumpDraft.OverdoneAlignedM : BumpDraft.AlignedM)) return false;
        if (_pushedSteps > 0 && _carsPushed == 0) return false;   // somebody is pushing us: that is the train
        if (_overdoing) return true;   // turn or no turn
        float scan = _spline.CurrentMph * MphToMps * (packCornerLeadSeconds + BumpDraft.CornerLeadSeconds);
        return _spline.CurvatureRadiusAhead(Mathf.Max(30f, scan)) >= packStraightRadius;
    }

    // The gap (m, centre to centre) wanted to the next car in our line.
    float PackHold(bool shove, bool trainFull)
    {
        float hold = shove ? CarLength - (_overdoing ? BumpDraft.OverdoneOverlapM : BumpDraft.ContactOverlapM) : PackFollowGapHere();
        return trainFull ? Mathf.Max(hold, BumpDraft.ThirdCarGap + ExtraLength) : hold;
    }

    // The speed (mph) to hold behind a car in our line: close on it gently enough to stop at the gap we keep there (more
    // through a corner - PackFollowGapHere; none, the bumpers touching, for a shove), then sit there - a touch under its
    // speed if we're inside it.
    // trainFull: it is already pushing somebody, so hang back further (BumpDraft.ThirdCarGap).
    float PackFollowCap(float aheadMph, float gap, bool shove = false, bool trainFull = false)
    {
        bool overdone = shove && _overdoing;
        float room = gap - PackHold(shove, trainFull);
        if (room > 0f) return aheadMph + (overdone ? BumpDraft.OverdoneClosing : 1f) * BumpDraft.ClosingMps(room, gap - CarLength, packCloseDecel, _runIn) / MphToMps;
        // Inside a bumper's width: ease back a little, never far under it - asking for 5 mph under the car ahead
        // turned into a brake stab the next car had to match, and so on down the line. Touching is bump drafting.
        // A hot engine drops back more smartly, to get to the air it wants.
        return Mathf.Max(0f, aheadMph + Mathf.Max(room * 0.6f, EngineHot ? -packHotBackOffMph : -2.5f));
    }

    // The centre-to-centre gap to hold behind the car ahead in a line here: a bump draft (packFollowGap) on the
    // straights, a few metres off the bumper (packCornerFollowGap) through the corners - nobody shoves the car ahead
    // round a turn. Cached on the car's track position, since several cars ahead can ask in one step.
    float _packGapAtDistance = float.NaN, _packGapCached;
    float PackFollowGapHere()
    {
        // The gaps were tuned bumper to bumper for a 4.8 m box; the box is now the 5 m bodywork, so the same metres
        // centre to centre left 0.2 m less between bumpers and the bump draft turned into a shove (Daytona, 2026-11-21).
        float gap = PackFollowGapForRoad() + ExtraLength;
        // A hot engine backs off the bumper into air that cools it (EngineTemp) - on the straights too.
        if (!EngineHot) return gap;
        // With the grille taped up the wake reaches further back (GrilleTape): the player's car, on Auto.
        bool taped = _pvc.grilleTape > Draftmaster.Sim.GrilleTape.Default;
        return Mathf.Max(gap, taped ? Draftmaster.Sim.EngineTemp.CarLength + Draftmaster.Sim.GrilleTape.CleanGap : packHotFollowGap);
    }

    float PackFollowGapForRoad()
    {
        float at = _spline.DistanceOnTrack;
        if (at == _packGapAtDistance) return _packGapCached;
        _packGapAtDistance = at;
        float corner = 0f;
        if (packCornerFollowGap > packFollowGap && packStraightRadius > packCornerRadius)
        {
            float scan = Mathf.Max(30f, _spline.CurrentMph * MphToMps * packCornerLeadSeconds);
            corner = Mathf.InverseLerp(packStraightRadius, packCornerRadius, _spline.CurvatureRadiusAhead(scan));
        }
        _packGapCached = Mathf.Lerp(packFollowGap, Mathf.Max(packFollowGap, packCornerFollowGap), corner)
                         - _runIn * (BumpDraft.LineGap - BumpDraft.RunInLineGap);
        return _packGapCached;
    }

    // Which lane to race in, as a lateral. A car stays in its lane unless:
    //   * the car ahead of it in the line moves to another lane - most follow it (that is how lines stay together,
    //     and how a run takes its pusher with it);
    //   * the lane beside is moving faster and there's a hole to drop into;
    //   * it has a run on the car ahead (or, on the bumper in the tow, the nerve) and the lane beside is empty -
    //     it pulls out to make a new lane;
    //   * its own lane is empty ahead and a line runs beside it: tuck in and take the draft.
    // Once it decides, it goes - the move is held until the car is in the lane.
    bool PackLanes(float dt, out float lateral)
    {
        lateral = _spline.LateralOnTrack;
        _pitHuntCapMph = float.MaxValue;
        if (!LaneGeometry(out _, out _, out int count)) return false;
        float here = _spline.LateralOnTrack;
        int cur = NearestLane(here);
        if (_packLane < 0 || _packLane >= count)
        {
            // First pick (the green, a restart): a car between grooves takes the one on its own side of the
            // middle, not the nearest. Two pace-lap columns 1.5 m either side of the centre are both nearest the
            // centre groove, and rounding sent both into it at once.
            _packLane = FirstLane(here, count);
            _packMoving = Mathf.Abs(LaneLateral(_packLane) - here) >= 0.35f;
            lateral = LaneLateral(_packLane);
            return true;
        }

        if (_packMoving)
        {
            if (Mathf.Abs(LaneLateral(_packLane) - here) < 0.35f) _packMoving = false;
            lateral = LaneLateral(_packLane);
            return true;
        }
        _packLane = cur;   // settled: whatever lane we are in is our lane
        if (_packDwell > 0f) _packDwell -= dt;

        // Called in to pit: down to the inside groove and nothing else, as on the lane ovals (pitToInsideLane). From the
        // middle or the outside the drop to the apron is 7-11 m, too far to make in the run-in with cars beside it: 20 of
        // the 24 cars waved off the pit entry in one Daytona fuel window were up there, and one ran dry on its third lap
        // of trying and stopped on the track (soak 2026-12-22).
        if (pitToInsideLane && HeadingInToPit)
        {
            _newLaneRival = null;
            int down = RaceCraft.PackPitLane(cur, _spline.InfieldSide > 0f ? count - 1 : 0, _packLaneFree ??= PackLaneClear);
            if (down != cur) return MoveTo(down, out lateral);
            // No hole there: ease a little under the car nearest in it, so its line slides by until there is one. At the
            // same speed beside a line of cars there never was: 28 wave-offs in one 20-lap Daytona race, and a car
            // called in three times ran dry and was hit at 80 mph (2026-12-27).
            int want = cur + System.Math.Sign((_spline.InfieldSide > 0f ? count - 1 : 0) - cur);
            if (want != cur)
                _pitHuntCapMph = NearestMphInLane(want, 40f) - Draftmaster.Sim.PitLaneMove.LiftMps(_spline.pitLaneUrgency01) / MphToMps;
            lateral = LaneLateral(cur);
            return true;
        }

        float myMph = _spline.CurrentMph;
        var lead = AheadInLane(cur, packEmptyLaneMetres, out float leadGap);
        float leadMph = lead != null ? lead.CurrentMph : float.MaxValue;
        bool leadTeammate = IsTeammate(lead);

        // 0. Made a new lane and it isn't working: not alongside the car we pulled out from behind within
        // packNewLaneGiveUpSeconds - drop back into the line we left while there is still room (NR2003's 3.75 s).
        if (_newLaneRival != null)
        {
            _newLaneTimer += dt;
            bool gone = !_newLaneRival.isActiveAndEnabled || PitRoad.IsDrivingDown(_newLaneRival);
            float g = gone ? 0f : LongitudinalGap(_spline, _newLaneRival);
            if (gone || g < 4.8f || cur == _newLaneFrom) _newLaneRival = null;           // alongside (or back): done
            else if (_newLaneTimer >= packNewLaneGiveUpSeconds)
            {
                _newLaneRival = null;
                if (_newLaneFrom >= 0 && _newLaneFrom < count && PackLaneClear(_newLaneFrom))
                    return MoveTo(_newLaneFrom, out lateral);
            }
        }

        // 1. Our leader is changing lane: decide at once whether to go with it - every step, not on the decision
        // clock, because a pusher that waited the better part of half a second was still on the bumper as the car
        // pulled across its nose. One roll per lane change.
        if (lead != null && leadGap < packFollowGap * 2.2f
            && _byDriver.TryGetValue(lead, out var lb) && lb != null
            && lb._packMoving && lb._packLane >= 0 && lb._packLane < count && lb._packLane != cur
            && (lead != _leaderMoveSeen || lb._packLane != _leaderMoveLane))
        {
            _leaderMoveSeen = lead;
            _leaderMoveLane = lb._packLane;
            float goWith = leadTeammate ? 1f : Mathf.Lerp(packFollowLeaderChance, packFollowLeaderChance * 0.6f, _phaseAggression);
            if (Random.value < goWith && PackLaneClear(lb._packLane))
                return MoveTo(lb._packLane, out lateral);
        }

        _packDecisionTimer -= dt;
        if (_packDecisionTimer > 0f || _packDwell > 0f) { lateral = LaneLateral(_packLane); return true; }
        _packDecisionTimer = packDecisionInterval * Random.Range(0.75f, 1.25f);

        // 2. A quicker lane beside, 3. a new lane with a run, or 4. tuck into a line.
        int best = -1;
        float bestScore = 0f;
        float tow = Tow;
        bool haveRun = lead != null && leadGap < 30f && myMph - leadMph > packRunMph;
        // A gamble without a run: only from back in the pack, and never out from behind a teammate.
        bool nerve = lead != null && !leadTeammate && leadGap < packFollowGap * 1.6f && tow > 0.5f
                     && Random.value < packPullOutChance * _phaseAggression * Mathf.Lerp(1f, BumpDraft.RunInPullOut, _runIn)
                     && CarsAheadWithin(200f) >= packGambleMinCarsAhead;
        bool makingLane = false;
        for (int dir = -1; dir <= 1; dir += 2)
        {
            int lane = cur + dir;
            if (lane < 0 || lane >= count) continue;
            var adj = AheadInLane(lane, packEmptyLaneMetres, out float adjGap);
            float score;
            bool adjTeammate = IsTeammate(adj);
            if (adj != null)
            {
                if (lead == null) score = adjGap < 35f ? 1f + (adjTeammate ? 1f : 0f) : 0f;      // 4: join the line beside
                else
                {
                    score = adj.CurrentMph - leadMph - packLaneSwitchMph;                           // 2: the faster lane
                    if (adjTeammate) score += packTeammateBonusMph;                                 //    a teammate's line
                    if (leadTeammate) score -= packTeammateBonusMph;                                //    leaving one
                }
                if (lead != null && adjGap < leadGap - 2f) score -= 0.5f;                           //    not to sit further back
            }
            else score = (haveRun || nerve) ? 0.5f + Mathf.Max(0f, myMph - leadMph) * 0.1f : 0f;    // 3: make a lane
            if (score > bestScore && PackLaneClear(lane)) { best = lane; bestScore = score; makingLane = adj == null; }
        }
        if (best >= 0)
        {
            if (makingLane && lead != null) { _newLaneRival = lead; _newLaneFrom = cur; _newLaneTimer = 0f; }
            return MoveTo(best, out lateral);
        }

        lateral = LaneLateral(_packLane);
        return true;
    }

    // The two grooves a pack lines up two-wide in for a start or restart: the inside groove and the one beside it (the
    // middle of three) - or the outside groove, where the one beside is under `minGap` (m, centre to centre) from the
    // inside, too close for two cars side by side. At the green each car takes the groove it is in (FirstLane), so the
    // field races on from the lines it lined up on. False off a pack.
    public bool TryStartGrooves(float minGap, out float insideLat, out float besideLat)
    {
        insideLat = besideLat = 0f;
        if (!Pack || TrackConditions.AiPackLanes < 2 || _spline == null || !LaneGeometry(out _, out _, out int count)) return false;
        bool infieldRight = _spline.InfieldSide > 0f;
        int inside = infieldRight ? count - 1 : 0;
        insideLat = LaneLateral(inside);
        besideLat = LaneLateral(inside + (infieldRight ? -1 : 1));
        if (Mathf.Abs(besideLat - insideLat) < minGap) besideLat = LaneLateral(infieldRight ? 0 : count - 1);
        return Mathf.Abs(besideLat - insideLat) >= 0.5f;
    }

    int FirstLane(float lateral, int count)
    {
        if (!LaneGeometry(out float lo, out float hi, out _)) return 0;
        float idx = (lateral - lo) / Mathf.Max(hi - lo, 0.01f) * (count - 1);
        int nearest = Mathf.Clamp(Mathf.RoundToInt(idx), 0, count - 1);
        if (Mathf.Abs(LaneLateral(nearest) - lateral) < LaneSpacing * 0.3f) return nearest;   // already in one
        float mid = 0.5f * (lo + hi);
        return Mathf.Clamp(lateral < mid ? Mathf.FloorToInt(idx) : Mathf.CeilToInt(idx), 0, count - 1);
    }

    bool MoveTo(int lane, out float lateral)
    {
        _packLane = lane;
        _packMoving = true;
        _packDwell = packLaneDwellSeconds * Random.Range(0.8f, 1.2f);
        lateral = LaneLateral(lane);
        return true;
    }

    // Same real team (DriverLabel.teamId, -1 = unaffiliated). Read live, not cached: a team switch re-labels cars.
    static int TeamOf(SplineDriver d)
    {
        if (d == null) return -1;
        var label = d.GetComponent<DriverLabel>();
        return label != null ? label.teamId : -1;
    }
    bool IsTeammate(SplineDriver other)
    {
        if (other == null) return false;
        int mine = TeamOf(_spline);
        return mine >= 0 && TeamOf(other) == mine;
    }

    // Cars on the road ahead of us within this many metres: how far back in the pack we are.
    int CarsAheadWithin(float metres)
    {
        int n = 0;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var other = drivers[i];
            if (other == null || other == _spline || PitRoad.IsDrivingDown(other)) continue;
            if (System.Math.Abs(other.TrackLength - _spline.TrackLength) > 0.5f) continue;
            float g = LongitudinalGap(_spline, other);
            if (g > 0.5f && g <= metres) n++;
        }
        return n;
    }

    // The nearest car ahead of us in this lane, within range.
    SplineDriver AheadInLane(int lane, float range, out float gap)
    {
        gap = float.MaxValue;
        SplineDriver best = null;
        float laneLat = LaneLateral(lane);
        float half = LaneSpacing * 0.5f;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var other = drivers[i];
            if (other == null || other == _spline || PitRoad.IsDrivingDown(other)) continue;
            if (System.Math.Abs(other.TrackLength - _spline.TrackLength) > 0.5f) continue;
            float lg = LongitudinalGap(_spline, other);
            if (lg <= 0.5f || lg > range || lg >= gap) continue;
            if (Mathf.Abs(other.LateralOnTrack - laneLat) > half) continue;
            gap = lg;
            best = other;
        }
        return best;
    }

    // Room to drop into a lane here: nobody in it from a length behind (more if they're closing) to a length ahead
    // (more if we're closing). Tighter than LaneClear - a pack fills every hole - but it never cuts across a car.
    // The speed (mph) a car called in to pit holds to find a hole in the groove below; MaxValue when it isn't looking.
    float _pitHuntCapMph = float.MaxValue;

    // The speed (mph) of the car nearest us, up or down the road, in a pack groove; no limit with none within `range` (m).
    float NearestMphInLane(int lane, float range)
    {
        float laneLat = LaneLateral(lane), nearest = range, mph = float.MaxValue;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var other = drivers[i];
            if (other == null || other == _spline || PitRoad.IsDrivingDown(other)) continue;
            if (System.Math.Abs(other.TrackLength - _spline.TrackLength) > 0.5f) continue;
            float gap = Mathf.Abs(LongitudinalGap(_spline, other));
            if (gap >= nearest || Mathf.Abs(other.LateralOnTrack - laneLat) > LaneSpacing * 0.5f) continue;
            nearest = gap;
            mph = other.CurrentMph;
        }
        return mph;
    }

    bool PackLaneClear(int lane)
    {
        float laneLat = LaneLateral(lane);
        float half = LaneSpacing * 0.8f;
        // Pulling out of a tow costs the tow: judge the gap behind on the speed we'll have once out in the air, or
        // we drop in front of a car that's still in a tow and quicker than we're about to be.
        float tow = Tow;
        var vi = _spline.vehicleInfo;
        float towLoss = vi != null ? vi.draftingTopSpeedGain * TrackConditions.DraftScale * tow : 0f;
        float myMps = _spline.CurrentMph * MphToMps;
        float myOutMps = myMps * (1f - towLoss);
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var other = drivers[i];
            if (other == null || other == _spline || PitRoad.IsDrivingDown(other)) continue;
            if (System.Math.Abs(other.TrackLength - _spline.TrackLength) > 0.5f) continue;
            // In the lane, or committed to moving into it (two cars diving for one hole from either side).
            if (Mathf.Abs(other.LateralOnTrack - laneLat) >= half && Mathf.Abs(HeadedLateral(other) - laneLat) >= half) continue;
            float otherMps = other.CurrentMph * MphToMps;
            float lg = LongitudinalGap(_spline, other);
            float closingBehind = otherMps - myOutMps;   // + = the car behind would close on us
            float closingAhead = myMps - otherMps;      // + = we would close on the car ahead
            if (!RaceCraft.PackGapClear(lg, closingBehind, closingAhead, packClearBehindM, 6f, 2f)) return false;
        }
        var obstacles = RaceObstacles.All;
        for (int i = 0; i < obstacles.Count; i++)
        {
            var p = obstacles[i];
            if (p == null || p.ObstacleTrack == null || p.ObstacleTrack != _spline.track) continue;
            if (Mathf.Abs(p.TrackLateral - laneLat) >= half) continue;
            float closing = p.SpeedMph * MphToMps - myMps;
            float lg = SignedGapTo(p.TrackDistance);
            if (!RaceCraft.PackGapClear(lg, closing, -closing, packClearBehindM, 6f, 1.2f)) return false;
        }
        return true;
    }

    // Lateral separation (m) from a stopped car ahead, by where my car and its body really are: measured to the nearer
    // edge of its body and stated as centre to centre for a straight car (so the corridor widths mean what they always
    // have). A wreck turned across the road reaches ~1 m further than a car-width round its lateral, and a car aimed
    // past one by that was let off the brakes alongside it with a wheel in it - at speed, since the dynamic car runs
    // inside the line it is given. Only the body: the plan of a crashed car carries on along its racing line, and braking
    // for that stopped the player's car dead on Auto beside a wreck well off the line (Watkins Glen, 2026-12-30).
    // A car still moving keeps `sep` as it was.
    float StoppedBodySeparation(SplineDriver other, float sep)
    {
        if (other.CurrentMph >= yellowPassBelowMph) return sep;
        if (!other.BodyLateralExtent(WreckBodyHalfLength, WreckBodyHalfWidth, out float lo, out float hi)) return sep;
        float me = _spline.CarLateral;
        float toBody = me < lo ? lo - me : me > hi ? me - hi : 0f;
        return toBody + WreckBodyHalfWidth;
    }

    // Where another car is across the road: its plan, or its body once it has stopped (its plan is still out on its line).
    float LateralOf(SplineDriver other) =>
        other.CurrentMph < yellowPassBelowMph ? other.CarLateral : other.LateralOnTrack;

    [Tooltip("Road courses: metres of road between the racing line and the nearest edge of a stopped car's body for the car to just drive by on its line, rather than go round it.")]
    public float lineClearOfWreckMetres = 2.3f;
    const float OnLineMetres = 1.5f;   // this near its line, it is on it
    bool _lineClearsWreck;   // this step: driving by a stopped car on our own line

    // Whether our racing line already goes by the stopped car `gap` m up the road, and every other one near it, with room,
    // and we are on that line. Not in lanes, and not for a car still crashing: that one can end up anywhere.
    bool LineClears(float gap)
    {
        if (Lanes || Pack || PitRoad.IsDrivingDown(_spline)) return false;
        if (Mathf.Abs(_spline.CarLateral - _spline.UntacticalLateral) > OnLineMetres) return false;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var o = drivers[i];
            if (o == null || o == _spline || PitRoad.IsDrivingDown(o)) continue;
            if (System.Math.Abs(o.TrackLength - _spline.TrackLength) > 0.5f) continue;
            float g = LongitudinalGap(_spline, o);
            if (g < 0f || g > gap + 30f) continue;
            if (o.CurrentMph >= yellowPassBelowMph)
            {
                if (Wrecking(o.transform)) return false;
                continue;
            }
            if (!o.BodyLateralExtent(WreckBodyHalfLength, WreckBodyHalfWidth, out float lo, out float hi)) return false;
            if (!LineClearOf(g, lo, hi)) return false;
        }
        var obstacles = RaceObstacles.All;
        for (int i = 0; i < obstacles.Count; i++)
        {
            var p = obstacles[i];
            if (p == null || p.ObstacleTrack == null || p.ObstacleTrack != _spline.track) continue;
            float g = SignedGapTo(p.TrackDistance);
            if (g < 0f || g > gap + 30f || p.SpeedMph >= yellowPassBelowMph && !Wrecking(p.transform)) continue;
            // Its body could be at any angle: its whole length either side.
            if (!LineClearOf(g, p.TrackLateral - WreckBodyHalfLength, p.TrackLateral + WreckBodyHalfLength)) return false;
        }
        return true;
    }

    // The line from a car's length short of `gap` to a car's length past it, against a body from lo to hi across the road.
    bool LineClearOf(float gap, float lo, float hi)
    {
        for (float d = -6f; d <= 6f; d += 3f)
        {
            float line = _spline.RacingLineLateralAt(_spline.DistanceOnTrack + gap + d);
            if (line > lo - lineClearOfWreckMetres && line < hi + lineClearOfWreckMetres) return false;
        }
        return true;
    }

    // Which side to drive round a stopped car: the wide side of the road, away from where it sits. 0 when a car
    // is already there — wait behind rather than squeeze through the narrow side.
    // With runOffToAvoid the side is wherever a car fits (EscapeSide), and aroundAt becomes the edge of whatever it is
    // going round - the last stopped car on that side, not only the first.
    float AroundSide(float obstacleLat, float obstacleGap, ref float aroundAt, ref float clearance)
    {
        if (runOffToAvoid)
        {
            float edgeClear = clearance;
            float gapSide = EscapeSide(obstacleLat, obstacleGap, out float edgeLat, ref edgeClear);
            if (gapSide != 0f) { aroundAt = edgeLat; clearance = edgeClear; return gapSide; }
            if (_escapeWayBusy) return 0f;   // the way round is there, just taken for the moment: wait behind
        }
        _lastEscapeGrass = false;
        float pick = obstacleLat < 0f ? 1f : -1f;
        return SideOccupied(pick) ? 0f : pick;
    }

    // Which way round a stopped car at obstacleLat, obstacleGap (m) up the road: on each side, step out past it and past
    // any other stopped or crawling car beside it until there is a car's clearance, and keep that side if the lateral it
    // ends on is still inside the bounds there - the run-off included. A side with a moving car alongside us is shut, as
    // before. Of the two, the nearer to where we are (a little further for one out on the run-off, a little nearer for
    // the side already committed to). 0 when neither has a gap; edgeLat is the lateral of the last car gone round.
    // `clearance` comes in as the room the first car needs (more for one still wrecking) and goes out as the room the
    // last car walked past needs - every car still spinning or sideways counts, at whatever speed.
    float EscapeSide(float obstacleLat, float obstacleGap, out float edgeLat, ref float clearance)
    {
        edgeLat = obstacleLat;
        float firstClear = clearance, bestClear = clearance;
        float myLat = _spline.LateralOnTrack;
        float slowMph = Mathf.Max(yellowPassBelowMph, _spline.CurrentMph * 0.5f);
        float ahead = Mathf.Max(0f, obstacleGap);
        _lastEscapeGrass = false;
        _escapeWayBusy = false;
        if (!_spline.GetBoundsAhead(ahead, true, out float lo, out float hi)) return 0f;
        _spline.GetBoundsAhead(ahead, false, out float roadLo, out float roadHi);
        // The last resort, out on the grass: where a car can stay all the way past the wreck, not only level with it.
        float grassLo = lo, grassHi = hi;
        bool grass = grassToAvoid && _spline.CurrentMph <= grassEscapeEnterMph && _spline.GetBoundsOver(Mathf.Max(0f, ahead - 5f), ahead + 15f, true, true, out grassLo, out grassHi);
        if (!grass) { grassLo = lo; grassHi = hi; }
        bool bestGrass = false;
        float best = float.PositiveInfinity, pick = 0f;
        var drivers = RaceField.Drivers;
        var obstacles = RaceObstacles.All;
        for (int k = 0; k < 2; k++)
        {
            float dir = k == 0 ? 1f : -1f;
            float edge = obstacleLat;
            float edgeClear = firstClear;
            // Walk out across the wreck: every slow or wrecking car within a car's clearance of where we would go
            // pushes it on.
            for (int pass = 0; pass < 8; pass++)
            {
                bool moved = false;
                float target = edge + dir * edgeClear;
                for (int i = 0; i < drivers.Count; i++)
                {
                    var o = drivers[i];
                    if (o == null || o == _spline || PitRoad.IsDrivingDown(o)) continue;
                    if (System.Math.Abs(o.TrackLength - _spline.TrackLength) > 0.5f) continue;
                    bool wrecking = Wrecking(o.transform);
                    if (o.CurrentMph >= slowMph && !wrecking) continue;
                    float g = LongitudinalGap(_spline, o);
                    if (g < 0f || g > ahead + 30f) continue;
                    float oLat = o.CarLateral;   // its body, not its plan (see stoppedLat)
                    float oClear = ClearanceFor(o.transform, o.CurrentMph);
                    // Where its body really reaches on this side: a car turned across the road in a wreck covers far
                    // more of it than a car-width round its path point (2.4 m up its nose), and going round one by
                    // that put the car alongside it with a wheel in it. Stood in as the centre of a straight car with
                    // the same outer edge, so the clearance below means what it always has.
                    if (o.BodyLateralExtent(WreckBodyHalfLength, WreckBodyHalfWidth, out float bodyLo, out float bodyHi))
                    {
                        float outer = (dir > 0f ? bodyHi : bodyLo) - dir * WreckBodyHalfWidth;
                        if ((outer - oLat) * dir > 0f) oLat = outer;
                    }
                    if ((oLat - edge) * dir > 0f && Mathf.Abs(oLat - target) < Mathf.Max(edgeClear, oClear))
                    { edge = oLat; edgeClear = oClear; moved = true; }
                }
                for (int i = 0; i < obstacles.Count; i++)
                {
                    var p = obstacles[i];
                    if (p == null || p.ObstacleTrack == null || p.ObstacleTrack != _spline.track) continue;
                    if (p.SpeedMph >= slowMph && !Wrecking(p.transform)) continue;
                    float g = SignedGapTo(p.TrackDistance);
                    if (g < 0f || g > ahead + 30f) continue;
                    float pClear = ClearanceFor(p.transform, p.SpeedMph);
                    if ((p.TrackLateral - edge) * dir > 0f && Mathf.Abs(p.TrackLateral - target) < Mathf.Max(edgeClear, pClear))
                    { edge = p.TrackLateral; edgeClear = pClear; moved = true; }
                }
                if (!moved) break;
            }
            float to = edge + dir * edgeClear;
            bool onGrass = to < lo || to > hi;
            if (onGrass && (to < grassLo || to > grassHi)) continue;
            // A way round, but a moving car is out there alongside (very likely one going round it ahead of us): not
            // now - and not the other way either, into the rest of the wreck (see _escapeWayBusy).
            if (SideOccupied(dir, slowMph)) { _escapeWayBusy = true; continue; }
            float cost = Mathf.Abs(to - myLat);
            if (to < roadLo || to > roadHi) cost += 4f;
            if (onGrass) cost += 100f;   // only when there is no way round on the road or the run-off at all
            if (_passAroundStopped && _commitDir == dir) cost -= 2f;
            if (cost < best) { best = cost; pick = dir; edgeLat = edge; bestClear = edgeClear; bestGrass = onGrass; }
        }
        if (pick != 0f) clearance = bestClear;
        _lastEscapeGrass = pick != 0f && bestGrass;
        return pick;
    }

    // Room between the two columns for this car: nobody in the middle, or on their way there, near enough to matter. The columns
    // themselves are either side of it with a car's width and a bit to spare.
    bool StartMiddleClear(float middle)
    {
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var o = drivers[i];
            if (o == null || o == _spline || PitRoad.IsDrivingDown(o)) continue;
            if (System.Math.Abs(o.TrackLength - _spline.TrackLength) > 0.5f) continue;
            float g = LongitudinalGap(_spline, o);
            if (g < -(CarLength + startMiddleRoom) || g > CarLength + startMiddleRoom) continue;
            if (_byDriver.TryGetValue(o, out var them) && them != null && (them._inStartMiddle || them.HasPlayerLane && Mathf.Abs(g) < CarLength + 3f)) return false;
            if (Mathf.Abs(o.CarLateral - middle) < CarWidth + 0.7f) return false;
        }
        return true;
    }

    // Nothing in the road between our column (from) and where a start step-out would put us (to), from a few lengths
    // behind to a few ahead: the AI cars, and the human.
    bool StartLaneClear(float from, float to)
    {
        float dir = Mathf.Sign(to - from);
        float a = from + dir * 1.2f, b = to + dir * (Mathf.Max(alongsideWallGap, startStepOutGap) + ExtraWidth);
        float lo = Mathf.Min(a, b), hi = Mathf.Max(a, b);
        float behind = -(alongsideLength + 8f), ahead = overtakeClosingRange;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var o = drivers[i];
            if (o == null || o == _spline || PitRoad.IsDrivingDown(o)) continue;
            if (System.Math.Abs(o.TrackLength - _spline.TrackLength) > 0.5f) continue;
            float g = LongitudinalGap(_spline, o);
            if (g < behind || g > ahead) continue;
            if (o.LateralOnTrack > lo && o.LateralOnTrack < hi) return false;
        }
        var obstacles = RaceObstacles.All;
        for (int i = 0; i < obstacles.Count; i++)
        {
            var p = obstacles[i];
            if (p == null || p.ObstacleTrack == null || p.ObstacleTrack != _spline.track) continue;
            float g = SignedGapTo(p.TrackDistance);
            if (g < behind || g > ahead) continue;
            if (p.TrackLateral > lo && p.TrackLateral < hi) return false;
        }
        return true;
    }

    // Where a stopped car sits across the road: an AI car's body (CarLateral), or the human car's own projection.
    // The most we may carry toward a stopped car `gap` m up the road at `lat` across it, while still not out of its way:
    // whatever stops us short of it braking at `brakeShare` of followDecelMps2. Never a dead stop - a car only moves
    // sideways while it is rolling, and holding 0 inside the last 6 m turned one wreck into a stopped queue. Clear of
    // it already: no cap.
    // A wreck still moving down the road (obstacleMph) is stopped short of as if it kept movingWreckSpeedShare of that speed:
    // read as parked, a car sliding at 170 mph six metres ahead asked the one behind for 5 mph, and that stamp on the brakes
    // in the pack was what the rest of the field ran into (Daytona and Texas soak races, 2026-12-21).
    float StopShortCap(float gap, float lat, float brakeShare, float clearance, float obstacleMph = 0f)
    {
        // Clear of it by where our body is, not where our plan has got to: steering out round it the plan leads the car
        // across by a couple of metres, and reading the plan let a stall recovery at Watkins Glen accelerate to 29 mph
        // with the body still in line with the wreck (2026-11-27).
        if (Mathf.Abs(_spline.CarLateral - lat) >= clearance - 0.8f) return float.MaxValue;
        float room = Mathf.Max(0f, gap - 6f);
        float aheadMps = Mathf.Max(0f, obstacleMph) * movingWreckSpeedShare * MphToMps;
        return Mathf.Max(room > 0f ? 8f : stoppedCreepMph,
                         Mathf.Sqrt(aheadMps * aheadMps + 2f * followDecelMps2 * brakeShare * room) / MphToMps);
    }

    // Whether `car` is in the middle of a crash (CautionWatch.Wrecks).
    static bool Wrecking(Transform car)
    {
        var watch = CautionWatch.Instance;
        return watch != null && watch.IsWrecking(car);
    }

    // Lateral room to keep from `car`: more from one still wrecking at speed than from one sat stopped.
    float ClearanceFor(Transform car, float speedMph) =>
        speedMph >= yellowPassBelowMph && Wrecking(car) ? Mathf.Max(stoppedPassClearance, wreckPassClearance) : stoppedPassClearance;

    // A car's speed (mph): its brain's, or the human car's own.
    static float SpeedOfCar(Transform car)
    {
        if (car == null) return 0f;
        var sd = car.GetComponent<SplineDriver>();
        if (sd != null && sd.enabled) return sd.CurrentMph;
        var pvc = car.GetComponent<PlayerVehicleController>();
        return pvc != null ? pvc.SpeedMph : 0f;
    }

    bool TryIncidentLateral(Transform car, out float lateral)
    {
        lateral = 0f;
        var sd = car.GetComponent<SplineDriver>();
        if (sd != null && sd.enabled) { lateral = sd.CarLateral; return true; }   // its body, not its plan (see stoppedLat)
        var pvc = car.GetComponent<PlayerVehicleController>();
        if (pvc != null && pvc.ObstacleTrack == _spline.track) { lateral = pvc.TrackLateral; return true; }
        return false;
    }

    // Remember what the pass is round. A pass round a moving car keeps the usual fixed offset; round a stopped
    // one the offset is sized off the car itself (see where desiredTactical is set).
    void SetPassTarget(bool stoppedCar, float targetLat, float clearance)
    {
        _passAroundStopped = stoppedCar;
        // Out on the grass if the way round that EscapeSide just found is (the side picked with it).
        _escapeGrass = stoppedCar && _lastEscapeGrass;
        if (stoppedCar) { _passTargetLat = targetLat; _passClearance = clearance; }
    }

    // Pick which side to pass on: the side with road to spare past the car ahead and the fewest cars already on it.
    // Never commit to a side another car already occupies — try the other, and bail if both are blocked.
    // The upcoming turn (its outside, a safer arc) only breaks a tie: it used to decide outright, so before a
    // right-hander every passer went left - the side the racing line already runs along - and a field braking for
    // Watkins Glen's Turn 1 stacked up on the left with the right half of the road empty.
    float ChooseOvertakeSide(float aheadLat)
    {
        float myLat = _spline.LateralOnTrack;
        float leftRoom = 0f, rightRoom = 0f;
        bool haveRoom = _spline.GetLateralRoom(out leftRoom, out rightRoom);
        int turnSign = _spline.NextTurnSign(cornerScanDistance);
        // Outside of the turn - more room, better exit - unless this driver goes for the dive.
        float turnPref = turnSign == 0 ? 0f : (_phaseAggression > 0.75f ? -turnSign : turnSign);

        float bestScore = float.NegativeInfinity, pick = 0f;
        for (int k = 0; k < 2; k++)
        {
            float dir = k == 0 ? 1f : -1f;
            if (SideOccupied(dir)) continue;   // someone's there - not this side
            float score = 0f;
            if (haveRoom)
            {
                // Where the pass would put us, against how much road there is that way: a side the car ahead
                // already fills to the edge scores lowest. It is not ruled out - committed to it, a car boxed against
                // the edge holds the edge instead of drifting back across the road onto the line the queue is on, and
                // ruling it out stacked the Watkins Glen start sim up worse (33 -> 77 contacts in 30 s).
                float room = dir > 0f ? rightRoom : leftRoom;
                float roomPast = room - Mathf.Max(0f, (aheadLat - myLat) * dir);
                score += Mathf.Min(roomPast, 6f);
            }
            else score += (aheadLat >= myLat ? -dir : dir);   // no bounds: away from the car ahead
            score -= 2.5f * SideTraffic(dir);
            score += 1.5f * turnPref * dir;   // the corner only breaks a tie
            if (score > bestScore) { bestScore = score; pick = dir; }
        }
        return pick;   // 0 = boxed in both sides - abort the pass
    }

    // How busy the road is on one side of us up ahead: cars (and the human) between half a car's width and a lane and a
    // half that way, within cornerScanDistance, nearer ones counting for more.
    float SideTraffic(float dir)
    {
        float myLat = _spline.LateralOnTrack;
        float n = 0f;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var other = drivers[i];
            if (other == null || other == _spline || PitRoad.IsDrivingDown(other)) continue;
            if (System.Math.Abs(other.TrackLength - _spline.TrackLength) > 0.5f) continue;
            n += SideWeight(LongitudinalGap(_spline, other), (other.LateralOnTrack - myLat) * dir);
        }
        var obstacles = RaceObstacles.All;
        for (int i = 0; i < obstacles.Count; i++)
        {
            var p = obstacles[i];
            if (p == null || p.ObstacleTrack == null || p.ObstacleTrack != _spline.track) continue;
            n += SideWeight(SignedGapTo(p.TrackDistance), (p.TrackLateral - myLat) * dir);
        }
        return n;
    }

    float SideWeight(float gap, float sideways)
    {
        if (gap < -alongsideLength || gap > cornerScanDistance) return 0f;
        if (sideways < 1f || sideways > 6f) return 0f;
        return 1f - Mathf.Clamp01(gap / cornerScanDistance) * 0.7f;
    }

    // ---- The player's lane (legacy lane controls) ----

    // The oval lane the player's choice is, while this car holds oval lanes: the middle is the Middle lane, and a side
    // lane is the inside or the outside depending on which side the infield is. None while there is no choice.
    // The middle pick was the ideal until the ovals had a Middle lane of their own; at Texas the ideal runs by the wall
    // down the straights and dives across the track into the turns, so a car told "Middle" flicked out to the wall off
    // turn 2 and ran down onto the car inside it into turn 3 (Josh, 2026-11-30).
    // The lane this car is to be moved into, None for its own choice: the player's pick, else the Inside lane for a car
    // that has been called in and is still on the track (pitToInsideLane). From the Inside lane the drop to the apron or
    // pit road is a short one, below the field. Without it a car called in from the Middle or Outside lane cut down
    // through a three-wide field in turns 3 and 4 at Texas, the drop timed to start ~600 m out (Texas soak 2026-12-21:
    // a car beside one dropping steered away, slid and spun at 2013 m, the field stacking up behind it; Josh had seen
    // the same - "cars slow down on the apron to enter the pits, and other cars not pitting end up wrecking").
    Draftmaster.Tracks.OvalLanes.Lane WantedOvalLane()
    {
        var player = PlayerOvalLane();
        if (player != Draftmaster.Tracks.OvalLanes.Lane.None) return player;
        if (pitToInsideLane && HeadingInToPit) return Draftmaster.Tracks.OvalLanes.Lane.Inside;
        return Draftmaster.Tracks.OvalLanes.Lane.None;
    }

    PitStopController _pitStop;
    bool _pitStopLooked;
    bool HeadingInToPit
    {
        get
        {
            if (!_pitStopLooked) { _pitStopLooked = true; _pitStop = GetComponent<PitStopController>(); }
            return _pitStop != null && _pitStop.isActiveAndEnabled && _pitStop.IsPitting && !PitRoad.IsDrivingDown(_spline)
                   && !_spline.PitEntryWavedOff;
        }
    }

    Draftmaster.Tracks.OvalLanes.Lane PlayerOvalLane()
    {
        if (!HasPlayerLane) return Draftmaster.Tracks.OvalLanes.Lane.None;
        if (playerLane == 0) return Draftmaster.Tracks.OvalLanes.Lane.Middle;
        bool insideIsLeft = _spline.LaneInsideSide < 0f;
        return (playerLane < 0) == insideIsLeft ? Draftmaster.Tracks.OvalLanes.Lane.Inside : Draftmaster.Tracks.OvalLanes.Lane.Outside;
    }

    // Where across the road (m lateral, + right of travel) a player's lane (-1, 0, +1) is here, when the car is not
    // holding oval lanes. On a superspeedway: the pack's outer grooves and the one nearest the middle. Elsewhere: the
    // racing line, and playerLaneOffset either side of it - the set slid in off an edge the line runs near
    // (PlayerLanes). Always inside the AI's bounds.
    public bool TryPlayerLaneLateral(int lane, out float lateral)
    {
        lateral = 0f;
        if (_spline == null || !_spline.GetLateralBounds(out float lo, out float hi)) return false;
        lane = lane < 0 ? -1 : lane > 0 ? 1 : 0;
        if (Pack && TrackConditions.AiPackLanes >= 2 && LaneGeometry(out _, out _, out int count))
        {
            int groove = lane < 0 ? 0 : lane > 0 ? count - 1 : (count - 1) / 2;
            lateral = LaneLateral(groove);
        }
        else if (RoadCourseTacticsOn) lateral = RoadCourseLateral(lane, lo, hi);
        // The three move as one set (PlayerLanes): near an edge they slide in together rather than the lane on that
        // side being squashed onto the middle one.
        else lateral = Draftmaster.Sim.PlayerLanes.Lateral(lane, _spline.UntacticalLateral, lo, hi, playerLaneOffset);
        lateral = Mathf.Clamp(lateral, lo, hi);
        return true;
    }

    // ---- Road-course picks: Defend / Ideal / Attack (RoadCourseTactics) ----

    [Tooltip("Road courses, the player's Attack and Defend picks: how fast (m/s) and how sharply (m/s²) the car goes across the road to pull out alongside a car or to shut the inside. Quicker than a line change: it has to be there before the brakes go on.")]
    public float tacticLateralSpeed = 3.2f;
    public float tacticLateralAccel = 7f;
    [Tooltip("The share of that it keeps under heavy braking (brakingLateralShare, for these moves).")]
    [Range(0f, 1f)] public float tacticBrakingLateralShare = 0.5f;
    [Tooltip("Road courses, the player's Attack pick: the most (m) extra room it leaves a car alongside that is planning to move its way.")]
    public float attackPlanLead = 0.4f;
    [Tooltip("...and the most (m) it is placed off where that car is going, rather than where it is.")]
    public float attackLeadMetres = 0.6f;
    [Tooltip("Road courses, how much harder than the plan a car brakes, and so how late (SplineDriver.brakeLater): the player's Attack pick going by or up behind a car...")]
    public float attackBrakeLater = 1.35f;
    [Tooltip("...and beyond this much air (m) a car ahead is not braked for while it does no less than this much (mph) under the corner's own speed there.")]
    public float attackBrakesForMetres = 9f;
    public float attackCornerSlackMph = 12f;
    [Tooltip("...and an AI driver, dealt again for every corner between these: the bold ones nearer the top.")]
    public Vector2 aiBrakeLater = new Vector2(1f, 1.2f);
    [Tooltip("...and in an easy race (yieldToPlayer01 = 1): under 1 is early.")]
    public Vector2 aiBrakeLaterEasy = new Vector2(0.85f, 1.05f);
    [Tooltip("Road courses, Attack in clear air: share of the brakes the driver finds when they go into a corner too deep (RoadCourseTactics.DeepChance), and for how long (s).")]
    [Range(0f, 1f)] public float deepBrakeScale = 0.15f;
    [Tooltip("...and how often: times RoadCourseTactics.DeepChance.")]
    public float deepChanceScale = 1f;
    public Vector2 deepBrakeSeconds = new Vector2(0.45f, 0.7f);   // Watkins Glen: 0.5 s gets away with it, 0.65 runs 4 m wide, 0.8 is 10-20 m off

    // The player has Attack picked on a road course (Defend / Ideal / Attack).
    bool AttackPicked => HasPlayerLane && playerLane > 0 && RoadCourseTacticsOn;

    RoadCourseTactics.AttackMove _attack;   // the move Attack is on
    SplineDriver _attackCar;    // the car it is on, or after
    float _attackAir = RoadCourseTactics.AttackAirCorner;   // m of air it is keeping to the bumper ahead
    SplineDriver _attackCapCar;   // whose speed that was
    float _attackCapMph = float.MaxValue;   // the speed the cars ahead allowed last step
    float _attackLift;          // 0-1: how far off the throttle it has been lately for the car ahead, down a straight
    float _defendWeight;        // 0-1: how far over to the inside Defend is here
    bool _playerAlongside;      // the player's car, on a lane pick, is one of those AlongsideWallClamp is keeping off
    float _pinnedShare;         // 0-1: the same, held off a car alongside (AlongsideWallClamp)
    float _placedShare;         // 0-1: how far the pick has the car at a place on the road, rather than on its line
    float _overdrive;           // 0-1: Attack with nobody to attack - the driver overdriving the car
    float _deepTimer;           // s left of going into a corner too deep for it
    bool _inBraking, _turningIn;
    float _brakingAge;          // s since the corners' braking was last read off the speed plan
    System.Func<float, float> _planMph;

    // For the HUD, the logs and the sims.
    public int AttackSide => _attack.Side;
    public float AttackCapMph => _attackCapMph;
    public float Overdriving => _overdrive;
    public bool RunningDeep => _deepTimer > 0f;

    TrackInfoV2 _cornersFor;
    Draftmaster.Sim.RoadCourseTactics.Corner[] _corners;

    // On a road course the three picks are what to do, not where to be: Defend, Ideal, Attack. Not on an oval, not in
    // a pack, not while holding an oval's lanes.
    bool RoadCourseTacticsOn
    {
        get
        {
            if (_spline == null || _spline.LaneFollowing || Pack) return false;
            var info = _spline.track != null ? _spline.track.track : null;
            return info != null && Draftmaster.Tracks.TrackDimensions.IsRoadCourse(info.name);
        }
    }

    Draftmaster.Sim.RoadCourseTactics.Corner[] RoadCorners()
    {
        var info = _spline.track.track;
        if (_corners != null && _cornersFor == info) return _corners;
        var segs = info.segments;
        int n = segs != null ? segs.Length : 0;
        var lengths = new float[n];
        var angles = new float[n];
        for (int i = 0; i < n; i++)
        {
            lengths[i] = segs[i].length;
            angles[i] = segs[i].type == TrackInfoV2.SegmentType.Turn ? segs[i].angle : 0f;
        }
        _cornersFor = info;
        _brakingAge = float.MaxValue;
        return _corners = Draftmaster.Sim.RoadCourseTactics.Corners(lengths, angles);
    }

    // The corners, with where this car brakes for each. Read off its speed plan again every few seconds: the plan moves with
    // the tyres and the pace.
    RoadCourseTactics.Corner[] BrakingCorners(float dt)
    {
        var corners = RoadCorners();
        _brakingAge += dt;
        if (_brakingAge > 5f)
        {
            _brakingAge = 0f;
            _planMph ??= d => _spline.RacePaceMphAt(d, 1f);
            RoadCourseTactics.FindBraking(corners, _spline.TrackLength, _planMph);
        }
        return corners;
    }

    float RoadCourseLateral(int pick, float lo, float hi)
    {
        float line = _spline.UntacticalLateral;
        _defendWeight = 0f;
        if (_lineClearsWreck) return line;   // the line is the way by a stopped car: not over to the inside, into it
        if (pick == RoadCourseTactics.Defend)
        {
            _defendWeight = RoadCourseTactics.DefendWeight(_spline.DistanceOnTrack, _spline.CurrentMph * MphToMps * RoadCourseTactics.DefendLeadSeconds,
                                                           BrakingCorners(Time.fixedDeltaTime), _spline.TrackLength, out int inside);
            if (inside == 0 || _defendWeight <= 0f) return line;
            float shut = RoadCourseTactics.DefendLateral(inside, lo, hi);
            // The line already nearer the inside than that (the apex): the line.
            if ((line - shut) * inside > 0f) return line;
            return Mathf.Lerp(line, shut, _defendWeight);
        }
        if (pick != RoadCourseTactics.Attack || _attack.Side == 0 || _attackCar == null) return line;
        // Alongside: a car's width and a little daylight off the car itself, and a touch more if it is planning our way.
        // Off its plan it was up to 2 m more than that, all of it across the road.
        // Off where it IS, led by no more than attackLeadMetres: placed off where the racing line was going to take it, the car
        // went to the far edge of the road beside a car that had not moved yet (Josh's test race, 2026-12-31).
        float theirs = _attackCar.CarLateral + Mathf.Clamp(_attackTheirs - _attackCar.CarLateral, -attackLeadMetres, attackLeadMetres);
        float ourWay = Mathf.Clamp((_attackCar.LateralOnTrack - theirs) * _attack.Side, 0f, attackPlanLead);
        return Mathf.Clamp(theirs + _attack.Side * (CarWidth + RoadCourseTactics.AttackDaylight + ourWay), lo, hi);
    }

    // How long (s) until we are up with the car being attacked; 0 once overlapping it.
    float AttackArriveSeconds(float gap, float closingMps)
    {
        float air = gap - CarLength;
        return air <= 0f ? 0f : Mathf.Min(air / Mathf.Max(2.5f, closingMps), 1.5f);
    }

    // Where across the road that car will be by then: as far off the racing line as it is now.
    float AttackCarLateralIn(float seconds)
    {
        float d = _attackCar.DistanceOnTrack, mps = _attackCar.CurrentMph * MphToMps;
        return _attackCar.CarLateral + _spline.RacingLineLateralAt(d + mps * seconds) - _spline.RacingLineLateralAt(d);
    }
    float _attackTheirs;   // where the car being attacked is across the road, or will be when we get there

    void EndAttack()
    {
        _attack = default;
        _attackAir = RoadCourseTactics.AttackAirCorner;
        _attackCar = null;
        _attackLift = 0f;
        _overdrive = 0f;
        _deepTimer = 0f;
        _inBraking = _turningIn = false;
        _attackCapMph = float.MaxValue;
    }

    // The speed (mph) a car ahead in our way allows Attack: up to its bumper, and no more than its speed there. Clear of it
    // across the road, or alongside it on the move by, anything.
    float AttackCap(float aheadMph, float gap, float sep, float launchCapBlend)
    {
        // Tucked in behind, a car the line is about to bring us in behind counts already; pulling out, only until our flank is
        // past its corner. A narrow fade: half of it is nowhere near half the speed difference.
        float clear = CarWidth + (_attack.Side == 0 ? 0.9f : 0.2f), full = CarWidth + (_attack.Side == 0 ? 0.4f : -0.1f);
        if (sep >= clear || _attack.Side != 0 && gap < CarLength && sep > CarWidth) return float.MaxValue;
        float cap = RoadCourseTactics.AttackFollowMph(aheadMph, gap, CarLength, _attackAir);
        if (cap >= _spline.DesiredMph) return float.MaxValue;
        cap = Mathf.Lerp(_spline.DesiredMph, cap, launchCapBlend);
        return Mathf.Lerp(_spline.DesiredMph, cap, Mathf.InverseLerp(clear, full, sep));
    }

    // Attack, once a step while the player has it picked: which car, whether to go by it and on which side
    // (RoadCourseTactics.AttackStep) - and with nobody to go by, the driver overdoing it.
    void StepAttack(in Step step)
    {
        if (!AttackPicked || UnderYellow || PitRoad.IsDrivingDown(_spline) || !_spline.GetLateralBounds(out float lo, out float hi))
        {
            EndAttack();
            return;
        }
        var corners = BrakingCorners(step.dt);
        float lap = _spline.TrackLength, at = _spline.DistanceOnTrack, myMps = step.myMpsNow;
        float reach = Mathf.Max(30f, myMps);
        // On the move already: the same car until it is done. Otherwise the nearest ahead that is in the way of our line.
        bool keep = _attack.Side != 0 && _attackCar != null && _attackCar.isActiveAndEnabled && !PitRoad.IsDrivingDown(_attackCar)
                    && Mathf.Abs(LongitudinalGap(_spline, _attackCar)) < reach;
        if (!keep) { _attackCar = null; _attack.Side = 0; }
        float nearest = float.MaxValue, nearestInWay = reach;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var other = drivers[i];
            if (other == null || other == _spline || PitRoad.IsDrivingDown(other)) continue;
            if (System.Math.Abs(other.TrackLength - lap) > 0.5f) continue;
            float g = LongitudinalGap(_spline, other);
            if (g <= 0f) continue;
            nearest = Mathf.Min(nearest, g);
            if (keep || g >= nearestInWay || other.CurrentMph < yellowPassBelowMph) continue;
            float offTheirLine = Mathf.Abs(other.LateralOnTrack - _spline.RacingLineLateralAt(at + g));
            float offMe = Mathf.Abs(other.LateralOnTrack - _spline.LateralOnTrack);
            if (Mathf.Min(offTheirLine, offMe) > CarWidth + RoadCourseTactics.AttackSideRoom) continue;
            nearestInWay = g;
            _attackCar = other;
        }

        // The line starts across the road for the corner before its first metre: whose corner it is is settled by then.
        float turnInLead = RoadCourseTactics.AttackTurnInMetres + myMps * RoadCourseTactics.AttackTurnInSeconds;
        float toBrakes = RoadCourseTactics.ToBraking(at, corners, lap, turnInLead, out bool turnedIn);
        _turningIn = turnedIn;
        var view = new RoadCourseTactics.AttackView
        {
            Car = _attackCar != null, SpeedMps = myMps, ToBrakes = toBrakes, TurnedIn = turnedIn,
            Inside = RoadCourseTactics.NextInside(at, corners, lap),
            Straight = _spline.CurvatureRadiusAhead(myMps * 0.5f) > attackStraightRadius,
            CarLength = CarLength, CarWidth = CarWidth,
        };
        _attackAir = Mathf.MoveTowards(_attackAir, RoadCourseTactics.AttackAir(view.Straight, toBrakes, myMps, _spline.PlannedDecelMps2() / 9.81f), 4f * step.dt);
        if (_attackCar != null)
        {
            view.Across = _spline.CarLateral - _attackCar.CarLateral;
            view.Gap = LongitudinalGap(_spline, _attackCar);
            view.ClosingMps = myMps - _attackCar.CurrentMph * MphToMps;
            // Off the throttle for the car ahead, not for the road. In the tow behind an equal car that is a touch of a lift,
            // and out of the tow there would be nothing in it.
            bool capped = view.Straight && toBrakes > myMps * 0.5f && _attackCapMph < _spline.DesiredMph - 3f;
            float lifted = capped && _input != null ? 1f - _input.LastThrottle : 0f;
            _attackLift = capped ? Mathf.Lerp(_attackLift, lifted, step.dt / 0.8f) : 0f;
            view.HeldUp = _attackLift > 0.35f;
            // Room beside it here and where it is.
            if (view.Gap > 0f && _spline.GetBoundsAhead(view.Gap, false, false, out float aLo, out float aHi))
            {
                lo = Mathf.Max(lo, aLo);
                hi = Mathf.Min(hi, aHi);
            }
            float theirs = _attackCar.CarLateral;
            // The room there will be, with the car ahead on its way across the road along the line - up to the corner, where
            // everybody turns in. Behind it on a straight, from when we get there: where it is now it will have left.
            float arrive = AttackArriveSeconds(view.Gap, view.ClosingMps);
            bool comingUp = view.Straight && !turnedIn && arrive > 0f;
            _attackTheirs = comingUp ? AttackCarLateralIn(arrive) : theirs;
            float theirLeft = _attackTheirs, theirRight = _attackTheirs;
            if (_attack.Side == 0 || comingUp)
                for (float t = 0.8f; t < 2.5f && myMps * t < toBrakes + 20f; t += 0.8f)
                {
                    if (comingUp && (t < arrive || t > arrive + 1f)) continue;
                    float there = _spline.RacingLineLateralAt(at + view.Gap + myMps * t);
                    theirLeft = Mathf.Min(theirLeft, there);
                    theirRight = Mathf.Max(theirRight, there);
                }
            view.LeftRoom = theirLeft - lo;
            view.RightRoom = hi - theirRight;
            view.LeftNow = theirs - lo;
            view.RightNow = hi - theirs;
            float beside = CarWidth + RoadCourseTactics.AttackDaylight;
            view.LeftMove = Mathf.Abs(_attackTheirs - beside - _spline.CarLateral);
            view.RightMove = Mathf.Abs(_attackTheirs + beside - _spline.CarLateral);
            for (int i = 0; i < drivers.Count; i++)
            {
                var other = drivers[i];
                if (other == null || other == _spline || other == _attackCar || PitRoad.IsDrivingDown(other)) continue;
                if (System.Math.Abs(other.TrackLength - lap) > 0.5f) continue;
                float g = LongitudinalGap(_spline, other);
                float closing = Mathf.Max(0f, other.CurrentMph * MphToMps - myMps);
                if (g < -(CarLength + 1f + closing) || g > Mathf.Max(view.Gap, 0f) + CarLength + 0.15f * myMps) continue;
                float across = other.CarLateral - theirs;
                if (Mathf.Abs(across) < CarWidth * 0.6f) continue;   // in line with it: beside neither flank
                if (across >= 0f) { view.RightRoom = Mathf.Min(view.RightRoom, across - CarWidth); view.RightNow = Mathf.Min(view.RightNow, across - CarWidth); }
                else { view.LeftRoom = Mathf.Min(view.LeftRoom, -across - CarWidth); view.LeftNow = Mathf.Min(view.LeftNow, -across - CarWidth); }
            }
        }
        _attack = RoadCourseTactics.AttackStep(_attack, in view, step.dt);

        // Clear air.
        float gapSeconds = nearest < float.MaxValue ? (nearest - CarLength) / Mathf.Max(5f, myMps) : float.MaxValue;
        float want = _attack.Side == 0 ? RoadCourseTactics.Overdrive(gapSeconds) : 0f;
        _overdrive = Mathf.MoveTowards(_overdrive, want, step.dt * 0.5f);
        bool braking = toBrakes <= 0f;
        if (braking && !_inBraking && Random.value < deepChanceScale * RoadCourseTactics.DeepChance(_overdrive, 1f - CurrentGrip()))
            _deepTimer = Random.Range(deepBrakeSeconds.x, deepBrakeSeconds.y);
        else if (_deepTimer > 0f) _deepTimer -= step.dt;
        _inBraking = braking;
    }
    [Tooltip("Road courses, the player's Attack pick: driven-line radius (m) half a second ahead over which the road is a straight to pull out and pass on.")]
    public float attackStraightRadius = 350f;

    // The player's lane (-1, 0, +1) nearest where the car is now - where the lane controls start it off, so taking
    // over does not swerve it across the road.
    public int NearestPlayerLane()
    {
        if (_spline == null) return 0;
        // On a road course the picks are not places across the road: taking over starts on the Ideal.
        if (RoadCourseTacticsOn) return Draftmaster.Sim.RoadCourseTactics.Ideal;
        if (_spline.LaneFollowing)
        {
            var l = _spline.ovalLane;
            if (l == Draftmaster.Tracks.OvalLanes.Lane.Inside || l == Draftmaster.Tracks.OvalLanes.Lane.Outside)
            {
                bool left = (l == Draftmaster.Tracks.OvalLanes.Lane.Inside) == (_spline.LaneInsideSide < 0f);
                return left ? -1 : 1;
            }
            return 0;
        }
        float here = _spline.LateralOnTrack;
        int best = 0;
        float bestGap = float.MaxValue;
        for (int lane = -1; lane <= 1; lane++)
        {
            if (!TryPlayerLaneLateral(lane, out float lat)) return 0;
            float gap = Mathf.Abs(lat - here);
            if (gap < bestGap - 0.01f) { bestGap = gap; best = lane; }
        }
        return best;
    }

    // Which way the player's lane pick is waiting to move the car (-1 left, +1 right, as the lane controls count them),
    // 0 when it is in its lane, on its way there, or the pick is not a place across the road (a road course's tactics).
    // Holding oval lanes, it waits on the corner and the room (SplineDriver.ChosenLaneWaitSeconds); otherwise on a car
    // alongside in the way (KeepOffCarAlongside). For the HUD's waiting arrows (LaneSelect.HudLabel).
    public int PlayerLaneWaitingToward
    {
        get
        {
            if (!HasPlayerLane || _spline == null || RoadCourseTacticsOn) return 0;
            if (_spline.LaneFollowing)
            {
                var target = _spline.forcedOvalLane;
                if (_spline.ChosenLaneWaitSeconds <= 0f || target == Draftmaster.Tracks.OvalLanes.Lane.None) return 0;
                float d = _spline.CentreDistanceOnTrack;
                float off = _spline.LaneLateralAt(target, d) - _spline.LaneLateralAt(_spline.ovalLane, d);
                return Mathf.Abs(off) < 0.05f ? 0 : off < 0f ? -1 : 1;
            }
            return _playerLaneBlockedToward;
        }
    }

    // What the player's lane is called here (the HUD): inside / middle / outside on an oval, Defend / Ideal / Attack on a road course.
    public string PlayerLaneName(int lane)
    {
        if (RoadCourseTacticsOn) return Draftmaster.Sim.RoadCourseTactics.Name(lane);
        bool insideIsLeft = _spline == null || !_spline.LaneFollowing || _spline.LaneInsideSide < 0f;
        return Draftmaster.Controls.LaneSelect.Name(lane, TrackConditions.AiLanes, insideIsLeft);
    }

    // ---- Lanes ----

    // The lanes across the road here: from the AI's left bound to its right, evenly spaced and at least laneSpacing
    // apart. Daytona's 11 m (bounds ±3.9 m) is four lanes; a narrow road course is two or three.
    float LaneSpacing => TrackConditions.AiLaneSpacing > 0f ? TrackConditions.AiLaneSpacing : laneSpacing;

    bool LaneGeometry(out float lo, out float hi, out int count)
    {
        count = 0;
        float spacing = LaneSpacing;
        if (!_spline.GetLateralBounds(out lo, out hi) || hi - lo < spacing) return false;
        // A superspeedway pack races in fixed grooves, the same distance off the centreline all the way round.
        // Fitted between the bounds instead, the lanes moved with the road's shape through the tri-oval and every
        // car in them was carried across the track without meaning to go anywhere (Talladega: five lanes, pile-ups
        // against the outside one).
        if (Pack && TrackConditions.AiPackLanes >= 2)
        {
            count = TrackConditions.AiPackLanes;
            hi = (count - 1) * 0.5f * spacing;
            lo = -hi;
            return true;
        }
        count = Mathf.FloorToInt((hi - lo) / Mathf.Max(0.5f, spacing)) + 1;
        return count >= 2;
    }

    float LaneLateral(int lane)
    {
        if (!LaneGeometry(out float lo, out float hi, out int count)) return _spline.LateralOnTrack;
        lane = Mathf.Clamp(lane, 0, count - 1);
        float lat = Mathf.Lerp(lo, hi, lane / (float)(count - 1));
        // A fixed groove still has to be on the road here.
        if (Pack && TrackConditions.AiPackLanes >= 2 && _spline.GetLateralBounds(out float bLo, out float bHi))
            lat = Mathf.Clamp(lat, bLo, bHi);
        return lat;
    }

    int NearestLane(float lateral)
    {
        if (!LaneGeometry(out float lo, out float hi, out int count)) return 0;
        return Mathf.Clamp(Mathf.RoundToInt((lateral - lo) / (hi - lo) * (count - 1)), 0, count - 1);
    }

    // Is a lane free for us to drive into: nobody in it from laneClearBehind behind us to laneClearAhead (plus a
    // second of closing speed) ahead? The human car counts too.
    // This car's real width (its collider is its bodywork, VehicleCollision.fitToBodywork), and how much wider that is
    // than the 2 m box every centre-to-centre gap here was tuned against - added on so the daylight stays as tuned.
    float CarWidth
    {
        get
        {
            if (_collision == null) _collision = GetComponent<VehicleCollision>();
            return _collision != null ? _collision.halfExtents.x * 2f : 2.5f;
        }
    }
    float ExtraWidth => Mathf.Max(0f, CarWidth - 2f);
    float CarLength
    {
        get
        {
            if (_collision == null) _collision = GetComponent<VehicleCollision>();
            return _collision != null ? _collision.halfExtents.y * 2f : 5f;
        }
    }
    float ExtraLength
    {
        get
        {
            if (_collision == null) _collision = GetComponent<VehicleCollision>();
            return _collision != null ? Mathf.Max(0f, _collision.halfExtents.y * 2f - 4.8f) : 0.2f;
        }
    }

    [Tooltip("Diagnostics: for 3 s after a pack start, log ([StartDiag]) any car whose lateral target moves off where it " +
             "took the green, or whose car sits off its brain's line - with which part of the brain set the target.")]
    public bool startDiag = true;
    float _diagStartTarget = float.NaN, _diagNext;

    void StartDiag(float desiredTactical, bool fieldOn, float fieldLat, bool wantOvertake, float repulse)
    {
        if (_greenSeconds > 3f || _greenSeconds < _diagNext) return;
        _diagNext = _greenSeconds + 0.25f;
        float target = _spline.UntacticalLateral + desiredTactical;
        if (float.IsNaN(_diagStartTarget)) _diagStartTarget = target;
        if (_input == null) _input = GetComponent<SplineInputDriver>();
        float xt = _input != null ? _input.LastCrossTrackMetres : 0f;
        if (Mathf.Abs(target - _diagStartTarget) < 0.5f && Mathf.Abs(xt) < 0.6f) return;
        // The car alongside, as the brain sees it.
        string side = "-";
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var o = drivers[i];
            if (o == null || o == _spline) continue;
            float g = LongitudinalGap(_spline, o);
            if (Mathf.Abs(g) > alongsideLength) continue;
            side = $"{o.name} lat {o.LateralOnTrack:0.00} gap {g:0.0}";
            break;
        }
        Debug.Log($"[StartDiag] {name} t{_greenSeconds:0.00} brain {_spline.LateralOnTrack:0.00} line {_spline.UntacticalLateral:0.00} " +
                  $"target {target:0.00} (green {_diagStartTarget:0.00}) xtrack {xt:0.00} field {(fieldOn ? fieldLat.ToString("0.00") : "off")} " +
                  $"overtake {wantOvertake} payback {PaybackActive} repulse {repulse:0.00} mph {_spline.CurrentMph:0} | {side}");
    }

    bool LaneClear(float laneLat)
    {
        float closing = Mathf.Max(0f, _spline.CurrentMph) * MphToMps * 0.1f;
        // A car anywhere a car in that lane would touch holds it - not only one within a lane's half-width of its
        // centre. Starting rows sit between the lanes (+-1.8 at Daytona, lanes at 0 and +-3.6), and a car 2.0 m off
        // centre left lane 0 "clear" for the car beside it to move into its door at the green (2026-11-21).
        float halfLane = Mathf.Max(laneSpacing * 0.75f, CarWidth + fieldSideGap);
        float aware = AIRatings.AwarenessMargin(awareness01);
        float laneClearBehind = this.laneClearBehind * aware, laneClearAhead = this.laneClearAhead * aware;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var other = drivers[i];
            if (other == null || other == _spline || PitRoad.IsDrivingDown(other)) continue;
            if (System.Math.Abs(other.TrackLength - _spline.TrackLength) > 0.5f) continue;
            float lg = LongitudinalGap(_spline, other);
            if (lg < -laneClearBehind || lg > laneClearAhead + closing) continue;
            if (Mathf.Abs(other.LateralOnTrack - laneLat) < halfLane) return false;
        }
        var obstacles = RaceObstacles.All;
        for (int i = 0; i < obstacles.Count; i++)
        {
            var p = obstacles[i];
            if (p == null || p.ObstacleTrack == null || p.ObstacleTrack != _spline.track) continue;
            float lg = p.TrackDistance - _spline.DistanceOnTrack;
            float len = _spline.TrackLength;
            if (lg > len * 0.5f) lg -= len; else if (lg < -len * 0.5f) lg += len;
            if (lg < -laneClearBehind || lg > laneClearAhead + closing) continue;
            if (Mathf.Abs(p.TrackLateral - laneLat) < halfLane) return false;
        }
        return true;
    }

    // Is a car alongside between us and our racing line, so drifting back onto it would put us into its door? The
    // human car counts too.
    bool MergeBlockedAlongside()
    {
        float here = _spline.LateralOnTrack;
        float toLine = _spline.UntacticalLateral - here;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var other = drivers[i];
            if (other == null || other == _spline || PitRoad.IsDrivingDown(other)) continue;
            if (System.Math.Abs(other.TrackLength - _spline.TrackLength) > 0.5f) continue;
            if (BlocksMerge(LongitudinalGap(_spline, other), other.LateralOnTrack - here, toLine)) return true;
        }
        var obstacles = RaceObstacles.All;
        for (int i = 0; i < obstacles.Count; i++)
        {
            var p = obstacles[i];
            if (p == null || p.ObstacleTrack == null || p.ObstacleTrack != _spline.track) continue;
            if (BlocksMerge(SignedGapTo(p.TrackDistance), p.TrackLateral - here, toLine)) return true;
        }
        return false;
    }

    bool BlocksMerge(float gap, float fromMe, float toLine) =>
        Mathf.Abs(gap) < alongsideLength && Mathf.Sign(fromMe) == Mathf.Sign(toLine)
        && Mathf.Abs(fromMe) < Mathf.Abs(toLine) + corridorClearWidthNoLanes;

    // Anyone overlapping us alongside, either side?
    bool AnyAlongside()
    {
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var other = drivers[i];
            if (other == null || other == _spline || PitRoad.IsDrivingDown(other)) continue;
            if (System.Math.Abs(other.TrackLength - _spline.TrackLength) > 0.5f) continue;
            if (Mathf.Abs(LongitudinalGap(_spline, other)) < alongsideLength
                && Mathf.Abs(other.LateralOnTrack - _spline.LateralOnTrack) < laneSpacing * 2f)
                return true;
        }
        return false;
    }

    // The lane to pass in: next to the car ahead on the preferred side, else the other side; -1 if neither is
    // clear (or exists). The lane we are already in counts only if it isn't the car ahead's.
    int ChoosePassLane(float aheadLat, float preferDir)
    {
        if (!LaneGeometry(out _, out _, out int count)) return -1;
        int theirs = NearestLane(aheadLat);
        float dir = preferDir >= 0f ? 1f : -1f;
        for (int attempt = 0; attempt < 2; attempt++, dir = -dir)
        {
            int lane = theirs + (int)dir;
            if (lane < 0 || lane >= count) continue;
            if (LaneClear(LaneLateral(lane))) return lane;
        }
        return -1;
    }

    // Is another car alongside or just ahead on the given side, so passing there would clip it?
    bool SideOccupied(float dir) => SideOccupied(dir, -1f);

    // As above, counting only cars doing at least movingMph and not in the middle of a crash: going round a wreck, the
    // stopped and wrecking cars are what is being walked across (EscapeSide), not traffic. Counted, the wreck itself
    // shut the one way round it for good and the field sat behind it.
    bool SideOccupied(float dir, float movingMph)
    {
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var other = drivers[i];
            if (other == null || other == _spline) continue;
            if (System.Math.Abs(other.TrackLength - _spline.TrackLength) > 0.5f) continue;
            float lg = LongitudinalGap(_spline, other); // + = ahead of me
            if (lg < -3f || lg > overtakeClosingRange) continue; // only cars alongside / just ahead
            if (movingMph >= 0f && (other.CurrentMph < movingMph || Wrecking(other.transform))) continue;
            float latGap = LateralOf(other) - _spline.LateralOnTrack;
            if (Mathf.Sign(latGap) == Mathf.Sign(dir) && Mathf.Abs(latGap) < sidewaysWidth) return true;
        }
        return false;
    }

    // The same as the step began, before any car moved: the bumper-to-bumper gaps of a pack.
    static float StepGap(SplineDriver self, SplineDriver other)
    {
        float trackLen = self.TrackLength;
        return Mathf.Repeat(other.StepStartDistance - self.StepStartDistance + trackLen * 0.5f, trackLen) - trackLen * 0.5f;
    }

    static float LongitudinalGap(SplineDriver self, SplineDriver other)
    {
        float trackLen = self.TrackLength;
        float g = other.DistanceOnTrack - self.DistanceOnTrack;
        if (g > trackLen * 0.5f) g -= trackLen;
        else if (g < -trackLen * 0.5f) g += trackLen;
        return g;
    }

    // 1 = the other car sits square in our lateral path, 0 = fully clear, fading in between.
    float CorridorOverlap01(float lateralSeparation)
    {
        float overlap = Lanes ? corridorOverlapWidth : Mathf.Max(corridorOverlapWidth, 2f);
        float clear = Lanes ? corridorClearWidth : corridorClearWidthNoLanes;
        return 1f - Mathf.Clamp01((lateralSeparation - overlap) / Mathf.Max(clear - overlap, 0.1f));
    }

    // How squarely a car ahead sits in our path in a pack, 0..1. A car only counts by its lateral, and the wrong one
    // gets hit, so it counts by the closest of: where its brain plans to be, where the car actually is (the body lags
    // the plan through a lane change), and the lane it has committed to moving into - it will be there before we could
    // shed the speed if we waited for it to arrive. And while we are moving lanes ourselves, a car in the lane we're
    // moving into is followed already.
    float PackCorridorOverlap01(SplineDriver other)
    {
        float myLat = _spline.LateralOnTrack;
        float ov = CorridorOverlap01(Mathf.Abs(other.LateralOnTrack - myLat));
        ov = Mathf.Max(ov, CorridorOverlap01(Mathf.Abs(other.CarLateral - _spline.CarLateral)));
        ov = Mathf.Max(ov, CorridorOverlap01(Mathf.Abs(HeadedLateral(other) - myLat)));
        if (_packMoving && _packLane >= 0)
            ov = Mathf.Max(ov, CorridorOverlap01(Mathf.Abs(other.LateralOnTrack - LaneLateral(_packLane))));
        return ov;
    }

    // ---- Race phase, pressure and blue flags ----

    // Overall tyre grip as a multiplier on pace. TireModel is the full thermal/wear model, TireState the
    // older simple one; a car carrying neither is on fresh rubber.
    float CurrentGrip()
    {
        var tireModel = GetComponent<TireModel>();
        if (tireModel != null) return tireModel.OverallGrip;
        var tire = GetComponent<TireState>();
        return tire != null ? tire.GripMultiplier : 1f;
    }

    // How hard somebody is leaning on us, 0..1 - the nearest car behind within pressureRange, whoever it
    // is. A human on the bumper has to count for as much as an AI one, so the free-driven player cars are
    // scanned too; they are obstacles rather than RaceField entries.
    float PressureFromBehind()
    {
        if (pressureRange <= 0f || PitRoad.IsDrivingDown(_spline)) return 0f;
        float nearest = GapBehind(pressureRange);
        return nearest == float.MaxValue ? 0f : RaceCraft.Pressure01(nearest, pressureRange);
    }

    // Road (m) back to the nearest car behind: an AI car within `range`, or the human at any range. MaxValue for none.
    float GapBehind(float range)
    {
        float nearest = float.MaxValue;
        if (RaceField.TryGetBehind(_spline, range, out _, out float aiGap)) nearest = aiGap;

        var obstacles = RaceObstacles.All;
        for (int i = 0; i < obstacles.Count; i++)
        {
            var p = obstacles[i];
            if (p == null || p.ObstacleTrack == null || p.ObstacleTrack != _spline.track) continue;
            float gap = -SignedGapTo(p.TrackDistance);   // + = behind us
            if (gap > 0f && gap < nearest) nearest = gap;
        }
        return nearest;
    }

    // The nearest car behind that is genuinely further round the race than we are and close enough to be
    // let past. Laps come from RacePositionTracker, which counts line crossings for every car tagged
    // Vehicle - AI and human alike - so being lapped by the player waves the same flag as being lapped by
    // an AI. No tracker (practice, qualifying, a scene without one) means nobody is a lap down: we simply
    // never yield, which is the right answer for a session that isn't scored on laps.
    bool TryGetLapperBehind(out float lapperLat, out float gapBehind)
    {
        lapperLat = 0f;
        gapBehind = 0f;
        if (blueFlagRange <= 0f) return false;

        var rt = RacePositionTracker.Instance;
        if (rt == null) return false;
        int myLap = rt.LapOf(transform);

        float best = float.MaxValue;
        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var other = drivers[i];
            if (other == null || other == _spline || PitRoad.IsDrivingDown(other)) continue;
            if (System.Math.Abs(other.TrackLength - _spline.TrackLength) > 0.5f) continue;
            float gap = -LongitudinalGap(_spline, other);   // + = behind us
            if (gap >= best) continue;
            // Range first, so the lap lookup below only runs for the handful of cars close enough to
            // matter. ShouldYield re-tests it; this is only here to keep the common case a compare.
            if (gap <= 0f || gap > blueFlagRange) continue;
            if (!RaceCraft.ShouldYield(myLap, rt.LapOf(other.transform), gap, blueFlagRange)) continue;
            best = gap;
            lapperLat = other.LateralOnTrack;
            gapBehind = gap;
        }

        var obstacles = RaceObstacles.All;
        for (int i = 0; i < obstacles.Count; i++)
        {
            var p = obstacles[i];
            if (p == null || p.ObstacleTrack == null || p.ObstacleTrack != _spline.track) continue;
            float gap = -SignedGapTo(p.TrackDistance);
            if (gap >= best || gap <= 0f || gap > blueFlagRange) continue;
            if (!RaceCraft.ShouldYield(myLap, rt.LapOf(p.transform), gap, blueFlagRange)) continue;
            best = gap;
            lapperLat = p.TrackLateral;
            gapBehind = gap;
        }

        return best < float.MaxValue;
    }

    // ---- Rivalry / payback ----

    bool PaybackActive => _paybackTimer > 0f && (_paybackRivalSpline != null || _paybackRivalObstacle != null);

    // Continuous clean drafting behind the same partner trickles the relationship upward: +1 per
    // draftBondSeconds. Switching partners resets the clock.
    void AccumulateDraftBond(string partner, float dt)
    {
        if (draftBondSeconds <= 0f || string.IsNullOrEmpty(partner)) return;
        if (partner != _draftPartnerName)
        {
            _draftPartnerName = partner;
            _draftBondTimer = 0f;
        }
        _draftBondTimer += dt;
        if (_draftBondTimer >= draftBondSeconds)
        {
            _draftBondTimer = 0f;
            DriverRelationships.Modify(MyName(), partner, 1f);
        }
    }

    string MyName()
    {
        if (_label == null) _label = GetComponent<DriverLabel>();
        return _label != null && !string.IsNullOrEmpty(_label.driverName) ? _label.driverName : gameObject.name;
    }

    // Look for anyone nearby this driver hates enough to wreck: AI splines first, then the free-driven
    // player (an obstacle, not a RaceField entry). One target max; first qualifying roll wins.
    void ScanForPayback()
    {
        string myName = MyName();

        var drivers = RaceField.Drivers;
        for (int i = 0; i < drivers.Count; i++)
        {
            var other = drivers[i];
            if (other == null || other == _spline || PitRoad.IsDrivingDown(other)) continue;
            if (System.Math.Abs(other.TrackLength - _spline.TrackLength) > 0.5f) continue;
            if (Mathf.Abs(LongitudinalGap(_spline, other)) > paybackRange) continue;
            if (TryLaunchPayback(myName, DriverRelationships.NameOf(other.gameObject)))
            {
                _paybackRivalSpline = other;
                _paybackRivalObstacle = null;
                return;
            }
        }

        var obstacles = RaceObstacles.All;
        for (int i = 0; i < obstacles.Count; i++)
        {
            var p = obstacles[i];
            if (p == null || p.ObstacleTrack != _spline.track) continue;
            if (Mathf.Abs(SignedGapTo(p.TrackDistance)) > paybackRange) continue;
            if (TryLaunchPayback(myName, DriverRelationships.NameOf(p.gameObject)))
            {
                _paybackRivalObstacle = p;
                _paybackRivalSpline = null;
                return;
            }
        }
    }

    bool TryLaunchPayback(string myName, string otherName)
    {
        if (string.IsNullOrEmpty(otherName) || otherName == myName) return false;
        float rel = DriverRelationships.Get(myName, otherName);
        if (rel > DriverRelationships.PaybackThreshold) return false;
        if (_paybackNextAllowed.TryGetValue(otherName, out float next) && Time.time < next) return false;

        // Right at the threshold a cautious driver almost never snaps; deep in the red an aggressive one
        // lunges most scans.
        float depth01 = Mathf.Clamp01((DriverRelationships.PaybackThreshold - rel) / 40f);
        float chance = paybackBaseChance * (0.5f + _phaseAggression) * (0.6f + 0.8f * depth01);
        if (Random.value > chance) return false;

        _paybackNextAllowed[otherName] = Time.time + paybackCooldownSeconds;
        _paybackTimer = paybackDurationSeconds;
        DriverRelationships.DeclarePayback(myName, otherName);
        return true;
    }

    // Rival's lateral position + signed longitudinal gap (+ = rival ahead). False once they're untrackable.
    bool TryGetRivalTrackPose(out float lat, out float gap)
    {
        lat = 0f;
        gap = 0f;
        if (_paybackRivalSpline != null)
        {
            if (PitRoad.IsDrivingDown(_paybackRivalSpline) || !_paybackRivalSpline.isActiveAndEnabled) return false;
            lat = _paybackRivalSpline.LateralOnTrack;
            gap = LongitudinalGap(_spline, _paybackRivalSpline);
            return true;
        }
        if (_paybackRivalObstacle != null)
        {
            if (_paybackRivalObstacle.ObstacleTrack != _spline.track || !_paybackRivalObstacle.isActiveAndEnabled) return false;
            lat = _paybackRivalObstacle.TrackLateral;
            gap = SignedGapTo(_paybackRivalObstacle.TrackDistance);
            return true;
        }
        return false;
    }

    float SignedGapTo(float otherDist)
    {
        float len = _spline.TrackLength;
        float g = otherDist - _spline.DistanceOnTrack;
        if (g > len * 0.5f) g -= len;
        else if (g < -len * 0.5f) g += len;
        return g;
    }
}
