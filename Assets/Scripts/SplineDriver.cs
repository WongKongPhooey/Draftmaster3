using System.Collections.Generic;
using Draftmaster.Sim;
using UnityEngine;

// An AI car's driving brain: it walks the track's spline and works out where the car goes and how fast. This file has
// every field Unity saves, in the order it saves them (do not move one to another file), what the parts share, and the
// step (FixedUpdate). The rest is one file per job:
//   SplineDriver.Line.cs        The line the car drives: the lateral profile, and how far either side of it the car may go.
//   SplineDriver.SpeedPlan.cs   The speed plan along the car's line, and speeding up and slowing down to it.
//   SplineDriver.Placing.cs     Where the car is put on the road each step, and contact with other cars and walls.
//   SplineDriver.Handover.cs    Handovers: who has the car, taking it over where it is, and the merge back to its line.
//   SplineDriver.PitLane.cs     Pit road: holds, boxes, the run-in, the speed plan down it, and where it meets the track.
//   SplineDriver.Apron.cs       An oval's apron: the way into and out of pit road along it.
//   SplineDriver.Lanes.cs       Oval lanes: the lane the car is in, and changing lane.
//   SplineDriver.StartLanes.cs  The two-wide start: the lanes held from the pace lap until the car is up to speed.
//   SplineDriver.Train.cs       Running in line behind the car ahead in an oval lane, and the launch at the green.
public partial class SplineDriver : MonoBehaviour, IVehicleSpeedReadout, ICollisionResponder, IFormationMember
{
    public TrackBuilder track;
    public VehicleInfo vehicleInfo;
    [Tooltip("Scales the target speed at every point on track. <1 slows the car down, >1 speeds it up. Driver stats (qualifying/consistency) feed this.")]
    [Range(0.5f, 1.2f)]
    public float paceMultiplier = 1f;
    [Tooltip("Racing-line variant: -1 = leftmost line, 0 = ideal, +1 = rightmost line. Anything in between blends. Used as seed for the smoothed line.")]
    [Range(-1f, 1f)]
    public float lineFactor = 0f;
    [Tooltip("Use this track's TRAINED racing line as the ideal, when one exists (Resources/RacingLines/<track>.json, written by Draftmaster > AI > Train Racing Lines). That line is what a few hundred simulated laps settled on: late apexes, straight-line braking, the exit opened up — quicker AND more natural than the authored arc. lineFactor still blends off it toward the leftmost/rightmost lines. Off falls back to the authored ideal plus minimum-curvature relaxation.")]
    public bool useTrainedLine = true;

    [Header("Racing Line Smoothing")]
    [Tooltip("How many Gauss-Seidel passes to relax the line toward minimum curvature. 0 = follow authored ideal exactly (rigid). 30-80 = realistic smoothed line.")]
    [Range(0, 200)]
    public int smoothingIterations = 60;
    [Tooltip("Relaxation passes applied to a TRAINED racing line — just enough to round off a kink where the line is clamped to a road narrower than the one it was trained on, without flattening its apexes.")]
    public int trainedLineSmoothingPasses = 30;
    [Tooltip("A racing line copied from a player's lap carries the legal corridor it was driven in (road, kerb, tarmac run-off). On: the car follows that line onto the run-off. Off: the line is kept on the road. Before this switch the line used the run-off but the car was held on the road, so wherever the two parted (Watkins Glen's Turn 1 exit, 11 m) every car was pinned to the road edge at the speed of the wider line, slid and ran into the one ahead.")]
    public bool lineUsesRunOff = false;
    [Tooltip("Where the AI does not race in lanes (road courses), the car may use the whole road, edge to edge less RoadEdgeMargin, and not only the band between the authored leftmost and rightmost lines. Those lines are where lineFactor spreads the field's lines, not the road: at Watkins Glen they held every car to the left 5 m of the 14 m front straight - nobody used the inside into Turn 1 but the player - and to 3.6 m of Turn 1's 10 m exit, where a field coming out two-wide was squeezed single file.")]
    public bool roadCourseFullWidth = true;
    [Tooltip("On an oval whose authored leftmost / rightmost lines pinch (somewhere narrower than 40% of the road - the traced ovals: Michigan, Bristol, Dover, Phoenix, Gateway, Iowa, Bowman Gray), the AI's bounds are the road edge to edge less RoadEdgeMargin. Off = the authored band, which squeezed every car onto the centreline for a quarter of the lap: at Michigan to 1.2 m of 19.5 m mid-Turn 2, a 75 m kink in the line where the field braked to 87 mph and ran into each other.")]
    public bool ovalFullWidth = true;
    [Tooltip("On such a pinched oval, drive the road's minimum-curvature line as the ideal in place of the trained one. Off: quicker (Michigan 41.5 s against 44-45) but it swings across the lanes, and the field touched more (16 cars x 4 laps, two rosters, Dover HARD 1-4 -> 8-10, Phoenix 1 -> 6-7). With the band widened, the trained line races cleanly: passes pinched -> wide Bristol 6-9 -> 25-36, Dover 17-19 -> 51-76, Phoenix 2-5 -> 20-25, Michigan 1-6 -> 21-25.")]
    public bool optimisePinchedOvals = false;
    [Tooltip("On a road course with no trained line (or only a player's recorded lap), drive the road's minimum-curvature line (Draftmaster.Sim.MinCurvatureLine) as the ideal: in from the outside, the inside edge at the apex, out to the outside edge on the exit, edge to edge less RoadEdgeMargin. Off = the authored ideal with its lateral offset smoothed, which follows the centreline's arc and apexed metres wide (Watkins Glen authored apexes average 2.5 m off the inside edge).")]
    public bool optimiseLine = true;
    [Tooltip("On an oval raced in lanes (not a plate pack) at least this long (m), drive the road's minimum-curvature line as the ideal in place of the trained one. Off (huge) by default. Alone it is quicker on the mile-and-up ovals (solo, 2026-11-01: Michigan -2.9 s, Pocono -1.8, Phoenix -1.1, Atlanta -0.9, Charlotte -0.6), but in a field it swings 7 m across the lanes the pack races in: Atlanta passes 15-34 -> 5-6 and hard contacts 0-1 -> 3-6, Charlotte the same way. Short tracks: the trained lines are quicker anyway.")]
    public float optimiseOvalFromMetres = float.MaxValue;
    [Tooltip("How far (m) past the road edge a car avoiding a wreck may go onto the paved run-off, where the track's player-lap line records it (TrainedRacingLine corridor). Only while AIRacingBehaviour sets allowRunOff.")]
    public float runOffEscapeMetres = 8f;
    [Tooltip("How far (m) past the road edge a car may go onto the grass or the infield to get round a wreck that blocks the whole road - the last resort, once there is no way round on the road or the paved run-off. Stopped short of any wall, building or the pit lane on the way (GrassEscapeBand). Only while AIRacingBehaviour or FormationController sets allowGrass.")]
    public float grassEscapeMetres = 15f;
    [Tooltip("Steepest angle (deg) to the road a placed (kinematic) car may travel at while it is getting round a wreck on the grass (allowGrass) - in place of maxPathAngleDeg. A car queued nose to tail behind a pile-up has a metre or two to get out from behind it: at 30 degrees it could never get across, and sat there.")]
    [Range(0f, 80f)] public float grassEscapePathAngleDeg = 75f;
    [Tooltip("Fastest (m/s) a placed (kinematic) car may move sideways while it is getting round a wreck on the grass (allowGrass). grassEscapePathAngleDeg is only for the crawl out from behind a pile-up: at any speed, 75 degrees let the car slide several metres in a few steps without turning (Texas caution, phone 0.8.115: two queued cars jumped onto the infield grass). Just above FormationController.escapeSlewPerSec, so the placed car keeps up with the escape it was planned to drive. 0 = no cap.")]
    public float grassEscapeLateralMaxMps = 4f;
    [Tooltip("Per-pass relaxation factor. 0 = no movement, 1 = full averaging. ~0.3 is stable.")]
    [Range(0f, 1f)]
    public float smoothingRelaxation = 0.3f;
    [Tooltip("Current speed in metres per second. Driven by the simulation when vehicleInfo is assigned; otherwise treated as a constant.")]
    public float speed = 40f;
    [Tooltip("Distance along the spline to spawn at, in metres.")]
    public float startDistance = 0f;
    [Tooltip("Lateral offset from centerline, in metres. Applied on top of any racing-line offset.")]
    public float lateralOffset = 0f;
    [Tooltip("Loop back to the start when the lap completes.")]
    public bool loop = true;
    [Tooltip("Sprite faces +Y by default. Set false if your sprite faces +X.")]
    public bool spriteFacesUp = true;
    [Tooltip("Extra rotation applied to the sprite, in degrees.")]
    public float angleOffsetDeg = 0f;
    [Tooltip("Drive on the pit lane spline instead of the main spline.")]
    public bool usePitLane = false;

    [Header("Pit Grid Spawn")]
    [Tooltip("If true, spawn car in pit lane at qualifyingPosition's pit box.")]
    public bool spawnInPit = false;
    [Tooltip("Grid index. 0 = pole (closest to pit exit). Used to place car in pit box.")]
    public int qualifyingPosition = 0;
    [Tooltip("Distance (m) between pit boxes along pit lane.")]
    public float pitBoxSpacing = 12f;
    [Tooltip("Distance (m) from end of pit lane to the pole-sitter's pit box.")]
    public float pitBoxExitGap = 20f;
    [Tooltip("How much of the pit-lane length the cars actually need to traverse before merging back onto track (sets the auto-exit threshold).")]
    [Range(0.5f, 1f)] public float pitExitThreshold = 0.98f;
    [Tooltip("When on the pit lane and past pitExitThreshold, hop back onto the main spline. Disable for a safety car that drives INTO the pit to park.")]
    public bool autoPitExit = true;
    [Tooltip("On an AI takeover (EngageFromCurrentPose), the car engages on the PIT lane instead of the racing line if it's within this many metres of the pit centerline. Stops a handover in the pit driving through the pit wall onto the track.")]
    public float pitEngageLateralMax = 6f;
    [Tooltip("Crossing between pit road and the track (either way), the car carries on from where it really is and the way it is really pointing, and runs onto the new lane's line along one smooth S-curve laid along the road - the steering aims along the same curve, so neither the car nor its aim point ever jumps. This is the steepest (deg) the curve is allowed to cut across the new lane: the merge is made long enough for the offset it has to make up.")]
    public float pitMergeMaxAngleDeg = 8f;
    [Tooltip("The shortest run (m) a pit-road / track merge is laid over, however little offset there is to make up.")]
    public float pitMergeMinMetres = 30f;

    [Header("Formation Start")]
    [Tooltip("Hold this car perfectly still (parked in its box / at pit exit) while RaceStart.Current is PreGrid. Released automatically once the phase advances to Formation.")]
    public bool freezeUntilFormation = false;
    [Tooltip("While on the pit lane, hold the car stopped: a service stop, or the stop line below reached.")]
    [SerializeField] bool pitStopHold = false;
    [Tooltip("Distance (m) along the pit lane to hard-park at (e.g. the safety car parking near the entrance). -1 = no park; the car drives the pit normally. Once reached the car is pinned here and stopped, regardless of decel/vehicleInfo.")]
    public float pitParkDistance = -1f;

    [Tooltip("Hard-park pin, independent of the race phase (practice cars waiting in their box). Zero speed, transform pinned to the commanded point until cleared.")]
    public bool parkedHold = false;
    [Tooltip("Speed (m/s) a car that has just pulled up in its box settles onto its exact parked spot. The hold starts from wherever the car actually stopped and eases the last bit, rather than jumping onto the spot in one frame.")]
    public float holdSettleSpeed = 1.2f;
    [Tooltip("Rate (deg/s) a car that has just pulled up in its box straightens onto its parked heading.")]
    public float holdSettleDegPerSec = 35f;

    [Header("Oval Pit Apron")]
    [Tooltip("On an oval with a paved apron, how far (m) below the inside edge of the racing surface a car pitting runs - its centre, so 1.8 puts a 2 m car fully on a 3.5 m apron.")]
    public float apronCarOffset = 1.8f;
    [Tooltip("On an oval WITHOUT a paved apron, how far (m) in from the inside edge of the road the pitting car's centre runs - as low as it can go without wheels on the grass.")]
    public float apronEdgeInset = 1.2f;
    [Tooltip("Lateral speed (m/s) a car coming in to pit moves down across the track to the apron.")]
    public float apronDropRate = 3f;
    [Tooltip("Extra run (m) on the apron before braking for pit road starts, so the car is settled down there first.")]
    public float apronSettleM = 40f;
    [Tooltip("A car coming in that is still more than this (m) above the apron lane where it must start braking for pit road waves the stop off and comes round again, instead of braking in the racing lanes.")]
    public float apronWaveOffSlackM = 0.5f;
    [Tooltip("Share of the move per second (0-1 of the blend) a car leaving the pits comes back up onto the racing line once it is on the back straight and clear.")]
    public float apronMergeBlendPerSec = 0.3f;
    [Tooltip("Leaving the pits on an apron oval: the run (m) over which a car coming up off pit road rounds out onto the apron lane. The car comes off pit road early enough - still below the lane - to make that bend without crossing the lane, instead of where pit road crosses it already climbing towards the racing surface.")]
    public float apronExitMergeM = 80f;
    [Tooltip("Longest (m) a car leaving the pits waits on the apron past the start of the back straight for a gap before it merges anyway.")]
    public float apronMergeMaxWaitM = 500f;
    [Tooltip("Seconds of closing speed a car coming from behind is given before the merge back up onto the racing surface is called clear. Shrinks as the wait goes on: over the last fifth of it only a car alongside counts.")]
    public float apronMergeLookSec = 3f;
    [Tooltip("The least width of road (m, up from the apron lane) that has to be clear for that merge: the groove next to the apron, even when the car's own line is still down on the apron. Heim came up into three cars at Daytona, 25 mph slower than they were (soak 2026-12-22).")]
    public float apronMergeReachM = 3.6f;

    [Header("Pit Exit")]
    [Tooltip("In a green race, past the pit exit line, run the rest of pit road as fast as its own bends allow on LEVEL ground, instead of holding the pit speed limit to the end of the lane.")]
    public bool pitExitAtGripLimit = true;
    [Tooltip("A car down on an oval's paved apron (leaving the pits, or dropping down to come in) is held to the corner speed the apron's tighter radius allows on level ground - the apron has no banking.")]
    public bool apronFlatGripCap = true;

    [Tooltip("Braking (m/s²) a car slows for pit road at: from the approach on the track down to the pit limit at the pit speed line. Gentler than the car's full braking, so it does not scrub off speed in a stab.")]
    public float pitEntryDecelMps2 = 6f;

    [Header("Cornering Feel")]
    [Tooltip("Generous temporal smoothing (0..0.97) applied to the racing-line lateral AND the turn-in yaw, so the car flows through corner entry/exit instead of the rear axle snapping at segment boundaries. Higher = smoother but slightly rounds/lags the authored line. Per-FixedUpdate Lerp weight on the OLD value.")]
    [Range(0f, 0.97f)] public float cornerSmoothing = 0.88f;
    [Tooltip("Steepest angle (deg) to the road a car driven along the spline can travel at. A rear-wheel-drive car " +
             "with front-wheel steering cannot move sideways: it gets across the road only by driving forward at an " +
             "angle, so its sideways speed is capped at forward speed x tan(this), and a stopped car does not move " +
             "sideways at all. Without it a car crawling in a caution queue was carried sideways by lane changes, " +
             "yields and contact nudges, and its heading (the direction it moved) whipped from side to side. 0 = off.")]
    [Range(0f, 80f)] public float maxPathAngleDeg = 30f;
    [Tooltip("Fraction of speed bled off on a perfectly square contact (scaled by severity and how head-on the hit is). Keep small for the parade — a hard scrub on a nose-to-tail tap makes the field concertina into a pile-up.")]
    [Range(0f, 1f)] public float contactSpeedScrub = 0.12f;
    // What moves the car (Docs/AI-Cleanup.md): its own dynamic model, with this component only working out where it
    // should go (true), or this component, which places it on its path (false).
    [SerializeField] bool externalMotionController = false;
    [HideInInspector] public float externalActualSpeedMps; // actual car speed fed back by the input provider

    [Header("AI Inputs")]
    [Tooltip("How far off its line the car is (m, + right): where the system driving it has put it across the road.")]
    [SerializeField] float tacticalLateralOffset = 0f;
    [Tooltip("Speed limit (mph) on top of the speed profile, while no system has set one of its own (SetSpeedLimit). float.MaxValue = none.")]
    [SerializeField] float aiMaxSpeedMph = float.MaxValue;
    [Tooltip("Additive speed bonus (mph). Used for drafting/slipstream.")]
    public float aiSpeedBoostMph = 0f;

    [Header("Oval Lanes")]
    [Tooltip("On an oval (any track but a road course), the fixed lane this car drives (Draftmaster.Tracks.OvalLanes, Docs/Oval-Lanes.md). Its line becomes that lane outright - lineFactor, the trained line and tacticalLateralOffset all stand aside on the main track - and its corner speeds are planned off the lane's own curvature, so a car in the outside lane goes round on the outside. None = the normal racing line. Ignored on road courses. Changing it rebuilds the line on the next step.")]
    public Draftmaster.Tracks.OvalLanes.Lane ovalLane = Draftmaster.Tracks.OvalLanes.Lane.None;
    [Tooltip("The player's own lane pick (forcedOvalLane) goes into any gap with this much room (m, centre to centre) to the " +
             "nearest car in the lane ahead and behind: a car length and a little daylight. The AI's lane changes keep the " +
             "train's room rules (OvalPass.TargetLaneClear). The comfortable end: the pick tightens it toward " +
             "playerLaneTightRoomMetres the longer it waits (Draftmaster.Sim.LaneCommit); the fold onto the ideal keeps it.")]
    public float playerLaneRoomMetres = 6f;
    [Tooltip("The tightest gap (m, centre to centre) a waiting lane pick will take: a Cup car is 4.8 m, so this is a few tenths of daylight.")]
    public float playerLaneTightRoomMetres = 5.1f;
    [Tooltip("The cornering load (m/s^2) over the move up to which a lane pick that has waited as long as it will may start: well into a turn. A fresh pick starts at OvalPass.Spec.maxCornerAccel (straights and corner exits) and tightens toward this.")]
    public float playerLaneCornerAccelMax = 30f;
    [Tooltip("How much under the speed of a car level with it in the picked lane (m/s) the car lifts to drop in behind it, at eagerness 0 and 1.")]
    public Vector2 playerLaneHuntLiftMps = new Vector2(2.5f, 4.5f);
    [Tooltip("An AI pass that has waited as long as it will goes into this share of the room a fresh one wants in the other lane (OvalPass.TargetLaneClear). Never below LaneChange.Spec.abortShare, or it would start a move it at once turns back from.")]
    [Range(0.6f, 1f)] public float aiPassTightestShare = 0.75f;
    [Tooltip("The player's lane move runs this much quicker sideways than an AI move (speed and acceleration).")]
    public float playerLaneSpeedScale = 1.3f;

    [Tooltip("Under green, a car holding an oval lane runs single file behind the car ahead in its lane (OvalTrain, Draftmaster.Sim.TrainFollow): a time gap at its own speed, closed on a lift, held without an accordion. Off = it drives its lane at its own pace and only the racing brain's caps slow it.")]
    public bool trainFollowing = true;

    [Tooltip("Oval lane train: after a green flag (start or restart) a car runs flat out until it is up to speed, held off the car ahead only by TrainFollow's launchGap - the time gap is not asked for while the whole field is accelerating, which had every car lifting for the one ahead and the field stacking up behind the front row. Once up to speed the time gap it wants grows back from the gap it has at launchHeadwayGrowth. Off = the time-gap law from the green.")]
    public bool flatOutLaunch = true;
    [Tooltip("Flat-out launch: a car is up to speed at this share of its speed plan, or of the speed of a car ahead that is itself up to speed.")]
    [Range(0.8f, 1f)] public float launchUpToSpeedShare = 0.97f;
    [Tooltip("Flat-out launch: seconds after the green by which every car's launch is over, whatever its speed (and a car that joins later never launches).")]
    public float launchMaxSeconds = 30f;
    [Tooltip("Flat-out launch: a car holds the speed it had at the green until the car directly ahead of it (in its lane, or in its path) is pulling away, then goes - the accordion of a real restart. The leader, with nobody ahead, goes on the green, and each row follows a beat after the one in front, so the rows (6-7 m apart at the green) open out as the speed builds. Off = the whole field floors it at the same instant: the rows never open, and when the front row eases off at the trioval everyone behind has to lift (Texas 2026-11-06: 55% of the field off the throttle 5 s after the green, 0.02 m nose to tail).")]
    public bool staggeredLaunch = true;
    [Tooltip("The staggered launch on road courses as well as on the ovals raced in lanes.")]
    public bool roadCourseStaggeredLaunch = true;
    [Tooltip("Staggered launch: seconds after the car ahead goes before this one does - a driver's reaction, and the time gap each row opens on the one behind it (6.4 m at ~50 mph pace grows by ~15 m by racing speed).")]
    public float launchReactSeconds = 0.1f;
    [Tooltip("Staggered launch, road courses: the same, dealt to each car between these at every green. One reaction for everybody opened every row by the same amount at once.")]
    public Vector2 roadLaunchReactSeconds = new Vector2(0.06f, 0.14f);
    [Tooltip("Staggered launch, behind a free-driven human car: it counts as gone once it is this much (mph) quicker than the speed this car is holding.")]
    public float launchReactMph = 2f;
    [Tooltip("Staggered launch: a car ahead further than this (m, centre to centre) is not waited for.")]
    public float launchWaitGapM = 30f;
    [Tooltip("Staggered launch: the longest (s) any car holds after the green, whatever the car ahead does.")]
    public float launchMaxHoldSeconds = 2.5f;

    [Tooltip("Start lanes (oval lane AI): the pace lap runs two-wide on two of the racing lanes - the inside column on the Inside lane, the outside column on the ideal (the Middle) where it keeps startPairMinGapMetres off the Inside lane all the way round, else on the Outside lane - and after the green each car is given that same lane and keeps to it, with no lane changes, until it is up to speed (its flat-out launch is over). The field is two-wide on the lines it races on from the pace lap to its first move, rather than lining up on lines of its own and splitting onto the racing lanes once up to speed. Off = the racing lanes from the green, columns either side of the racing line on the pace lap.")]
    public bool startLanes = true;
    [Tooltip("Start lanes: the outside column runs the ideal line (the Middle) only where the ideal keeps at least this far (m, centre to centre) off the Inside lane all the way round the lap: a car's width and a little over a metre between the doors. Closer than that the two cars would touch, and the outside column runs the Outside lane instead. Measured 2026-11-23, the ideal comes within 1.3 m of the Inside lane (or crosses it) somewhere on every lane-AI oval, so all of them line up Inside + Outside.")]
    public float startPairMinGapMetres = 3.2f;
    [Tooltip("Start lanes: seconds to ease from the start lane onto the racing lane once up to speed (a smoothstep, so no sideways kick at either end).")]
    public float startLaneReleaseSeconds = 3f;
    [Tooltip("Start lanes: the longest (s) any car keeps to its start lane after the green, up to speed or not.")]
    public float startLaneMaxHoldSeconds = 20f;
    [Tooltip("Start lanes: a car up to speed eases off its start lane only where that and its racing lane stay within this (m) of each other for the whole ease - not into a trioval's dog-legs, where the racing lanes are pulled across toward the apron and the start lanes follow the road.")]
    public float startLaneReleaseMismatchMetres = 0.6f;
    [Tooltip("Start lanes: a car in the low lane waits to ease off it while a car in the high lane within this (m, along the track) still holds - the low lane eases UP onto the inside racing lane, toward the car beside it.")]
    public float startLanePartnerMetres = 9f;

    [Tooltip("Under green, a car in an oval lane train may move to the other lane to pass the car it is following, when it has a run on it and the other lane has room (OvalPass, Draftmaster.Sim.LaneChange; Docs/Oval-Lanes.md stage 3). The move is a smooth blend between the two lane lines at a capped sideways speed and acceleration; it turns back if the room closes while the car is still mostly in its own lane. Off = it stays in its lane.")]
    public bool lanePassing = true;
    [Tooltip("With lanePassing on: single file a lane car runs the ideal racing line (OvalLanes.Lane.Ideal). When a car is alongside it, the one nearer the infield moves to the inside lane (the leftmost AI line) and the other to the outside lane (the rightmost); once clear, each moves back onto the ideal when it has room. A pass from the ideal pulls out to whichever side lane has room. Off = the lane a car is given is the lane it keeps, as stages 1-3 were measured.")]
    public bool idealWhenSingleFile = true;
    [Tooltip("Centre to centre along the track (m) inside which a car counts as alongside, so a car on the ideal moves to its side lane. A Cup car is 4.8 m long: 6.5 m is overlapping by a little under 2 m.")]
    public float alongsideEnterMetres = 6.5f;
    [Tooltip("...and beyond which a car in a side lane is clear of it and may go back to the ideal: 9 m is 4 m of daylight. The gap between the two is so a car drawing level does not flick back and forth.")]
    public float alongsideClearMetres = 9f;
    [Tooltip("A car out of line on a pass stays in its side lane until it is alongsideClearMetres clear ahead of the car it is passing, or this many seconds have gone (the pass has stalled), then goes back to the ideal when there is room.")]
    public float pairPassGiveUpSeconds = 30f;

    [Tooltip("After a green (a start or a restart), each car makes its first lane move of its own choosing - a pass, or tidying up onto another lane - at a time of its own, spread over this many seconds from when it is off its start lane. The whole field used to come free on the same step at the exit of turn 2 and move at once. Never the player's lane pick, nor a move out of the way of a car. 0 = the old way.")]
    public float firstMoveSpreadSeconds = 14f;
    [Tooltip("...and for this long (s) after the green, none starts such a move with a car this close (firstMoveNeighbourMetres) already moving across.")]
    public float firstMovesOrderlySeconds = 45f;
    [Tooltip("Metres along the track, centre to centre, ahead or behind.")]
    public float firstMoveNeighbourMetres = 25f;
    [Tooltip("The player's car, for the same time after a green, also keeps to the lane it was given instead of folding onto the ideal down a straight.")]
    public bool firstMovesHoldFold = true;

    [Tooltip("A move straight across the Middle lane needs nobody in it this close (m, centre to centre) ahead or behind.")]
    public float crossMiddleRoomMetres = 12f;
    [Tooltip("Metres before the next turn the car is back in the player's chosen lane, having run the ideal down the straight.")]
    public float chosenLaneTurnInMarginMetres = 30f;
    [Tooltip("Seconds of ideal the straight must leave room for before the player's chosen lane folds onto it.")]
    public float chosenLaneMinIdealSeconds = 1.5f;

    [Tooltip("Share of two-abreast pairs that split Inside + Outside; the rest run Inside + Middle or Middle + Outside, half each (Josh, 2026-11-28: more variety than every pair on Inside + Outside).")]
    [Range(0f, 1f)] public float pairInsideOutsideShare = 0.4f;

    [Tooltip("A single-file car back onto the ideal where the ideal comes within this much (m) of its lane - the crossing, so the move is a step and the car then follows the ideal's own line.")]
    public float idealFoldCrossMetres = 0.6f;
    [Tooltip("Metres past a turn exit before a single-file car left in a side lane makes a timed move back onto the ideal (the crossing usually comes first).")]
    public float idealFoldExitClearMetres = 40f;

    [Tooltip("A car on the ideal (or about to fold back onto it) treats a car in another lane this close, centre to centre along the track, as running with it if the ideal meets that car's lane within convergeLookMetres: it keeps a side lane instead of diving across that car's nose.")]
    public float convergeCloseMetres = 14f;
    [Tooltip("How far ahead (m) the ideal is checked for running into a close car's lane (convergeCloseMetres).")]
    public float convergeLookMetres = 120f;
    [Tooltip("...and at least this many seconds at the car's speed: a lane move takes about 3 s, so 120 m (1.5 s at 180 mph) saw the lines meet too late to get out of the way. A car about to fold back onto the ideal also gives a closing car this many seconds of closing speed on top of convergeCloseMetres. 0 = the metres alone.")]
    public float convergeLookSeconds = 3.5f;
    [Tooltip("Share of the grip limit this driver takes corners at (1 = right on the limit). Set per driver by AIDriverBinding from their skill, so the field differs in the corners and not just on the straights. Baked into the speed profile at Rebuild.")]
    [Range(0.5f, 1f)] public float cornerCommitment = 1f;
    [Tooltip("The driver's own grip out of the car (AIRatings.DriverGrip): scales the corner speeds planned here, the grip governor and the car's physics alike.")]
    public float driverGrip = 1f;
    // This AI driver's engine against the field's (RaceDifficultyRules.PowerScale, road courses): 1 = the same car as the player's.
    [System.NonSerialized] public float driverPower = 1f;
    [Tooltip("When > 0, GUARANTEES at least this braking rate (mph/sec) regardless of the (possibly weak) decel curve. Set per-frame by the formation/avoidance AI so an emergency slow can actually land. 0 = use the curve.")]
    [HideInInspector] public float aiMinDecelMphPerSec = 0f;
    [Tooltip("Default deceleration used when the vehicle's decel curve is unauthored, in m/s².")]
    public float fallbackDecel = 10f;
    [Tooltip("Default acceleration used when the vehicle's accel curve is unauthored, in m/s².")]
    public float fallbackAccel = 5f;
    [Tooltip("Default flat-corner speed used when the vehicle's cornering curve is unauthored, in mph.")]
    public float fallbackCornerMph = 110f;
    [Tooltip("Scales corner target speeds. Targets are computed from the driven line's real curvature and the same grip the physics uses, so 1.0 = the theoretical limit; keep slightly below 1 for margin, >1 commands past the grip ceiling (physics saturation caps what actually happens).")]
    [Range(0.6f, 2f)] public float cornerSpeedScale = 0.95f;
    [Tooltip("Corner speeds come from the line's curvature and the car's grip and banking alone. Off = a segment's maxSpeed caps them too - on the generated tracks that is a road-car estimate for the marker boards, 30-45 mph under what a Cup car holds on a banked oval.")]
    public bool cornerSpeedFromGrip = true;
    [Tooltip("Under green, a car on the dynamic model is driven to the speed the brain asks for with whatever throttle that takes, not along the brain's accel-curve ramp - the ramp held the throttle at 50-70% down every straight off the plate tracks. Plate tracks always drive this way (TrackConditions.AiFlatOut).")]
    public bool driveToTarget = true;

    [Tooltip("Oval lane cars (not plate packs): the single-file ideal is solved between the Inside and Outside lanes rather than across the whole road, so down a straight it is the Outside line itself (one line, not two a car's width apart) and it never runs nearer the wall than the Outside lane. Off = the ideal uses the whole road, as before 2026-11-28.")]
    public bool idealWithinLanes = true;

    [Tooltip("A car off its racing line toward the inside of a bend coming up (two wide, or on the inside of a pass) takes the tighter radius at the speed it allows, and brakes for it in time. The profile is the line's - without this the inside car arrived at line speed on a smaller radius, ran wide and into the car beside it.")]
    public bool offLineCornerSpeed = true;
    [Tooltip("Road courses: a car with another alongside on the outside of a bend cannot open out onto the racing line, so it plans the speed of the bend it is really driving - the road's own, at its place across it - instead of the line's.")]
    public bool holdPlaceCornerSpeed = true;
    [Tooltip("...times this: it still opens out a little.")]
    public float holdPlaceCornerScale = 1.1f;
    // How much harder than the plan the car brakes for a corner, and so how much later (LaterBraking): 1 = the plan. Set each step
    // by AIRacingBehaviour on a road course.
    [System.NonSerialized] public float brakeLater = 1f;
    // The off-line corner speed counts only as far inside the line as there is road (Attack, committed to a pass).
    [System.NonSerialized] public bool offLineWithinRoad;
    [Tooltip("How far ahead (m) the off-line corner speed looks for a bend.")]
    public float offLineScanMetres = 220f;

    [Tooltip("Metres either side of the brain's own estimate searched when re-locating the car on the centreline each step. Keeps the search local, so a hairpin or a parallel stretch of road can never capture the car.")]
    public float resyncWindow = 40f;

    public float SpeedMps => speed;

    public float CurrentMph => _currentMph;
    /// What the speed profile wants here, before AI follow-caps. Lets behaviours ask "could I be going faster?"
    public float DesiredMph { get; private set; }
    // The speed (mph) the brain is asking for this step after every cap - tactics, formation, pit approach - but
    // before its own accel-curve ramp. A flat-out car (TrackConditions.AiFlatOut) drives to this, not to the ramp.
    public float TargetMph { get; private set; }
    // The speed (mph) worth the brake: the corners ahead and the caps on the car. Never under TargetMph, and over it
    // wherever that is low for some other reason - the pull the plan reckons on, a straight's own speed, a tow just
    // lost - which a lift is enough for. SplineInputDriver brakes to this and lifts to TargetMph.
    public float BrakeMph => Mathf.Max(TargetMph, _brakeMph);
    float _brakeMph;
    public float DistanceOnTrack => _distance >= 0f && _distance < _mainLength ? _distance   // asked by every car of every car
                                  : _mainLength > 0f ? ((_distance % _mainLength) + _mainLength) % _mainLength : _distance;
    // Where it was as this physics step began, before any car moved (OvalLaneDirector marks the whole field, on the pack
    // tracks). Cars move one after another within a step, so DistanceOnTrack of the car ahead is a step on - 1.8 m at
    // 200 mph - for some of the field and not for the rest: more than the air a bump draft is held at.
    public float StepStartDistance
    {
        get
        {
            float now = DistanceOnTrack;
            if (_stepStart < 0f) return now;
            float moved = Mathf.Abs(now - _stepStart);
            if (moved > _mainLength * 0.5f) moved = Mathf.Abs(_mainLength - moved);   // over the line
            return moved < 5f ? _stepStart : now;   // not marked this step (nobody to mark it): where it is now
        }
    }
    float _stepStart = -1f;
    public void MarkStepStart() => _stepStart = DistanceOnTrack;
    public float LateralOnTrack => _prevLateral;
    // Where the car itself is across the road (m, + right), driven by an external motion controller: projected each
    // step in ResyncToCar. The brain's plan (LateralOnTrack) leads it, and through a corner exit they part by metres.
    public float CarLateral => externalMotionController && _hasCarLateral && !_onPit ? _carLateral : _prevLateral;
    float _carLateral;
    bool _hasCarLateral;
    /// Sideways speed across the track (m/s, + = toward + lateral), from the last two steps.
    public float LateralRate { get; private set; }
    public float TrackLength => _mainLength;

    // IFormationMember — lets the formation lap line cars up in grid order (the safety car overrides its grid via
    // qualifyingPosition = FormationOrder.SafetyCarGrid so it leads).
    public int GridPosition => qualifyingPosition;
    float IFormationMember.TrackDistance => DistanceOnTrack;
    float IFormationMember.TrackLateral => LateralOnTrack;
    public float SpeedMph => _currentMph;
    public bool FormationActive => isActiveAndEnabled && _mainLength > 0f;

    // Commanded path state (consumed by BicycleDynamics).
    public Vector2 CommandedLocalPos { get; private set; }
    public float CommandedHeadingDeg { get; private set; }
    public float CommandedSpeedMps { get; private set; }

    public int CurrentSegmentIndex() => _segmentStartDistance != null ? SegmentIndexAt(_distance) : -1;

    public enum CornerPhase { Straight, Approach, Entry, Apex, Exit, PostExit }
    public CornerPhase CurrentPhase { get; private set; }

    const float MphToMps = 1f / 2.237f;
    const float MpsToMph = 2.237f;

    List<TrackBuilder.Sample> _mainSamples;
    List<TrackBuilder.Sample> _pitSamples;

    float _mainLength;
    float _pitLength;
    float _distance;
    bool _onPit;
    bool _prevPlacedOnPit;   // _onPit as of the last Place, to tell a road/pit-lane switch from a sideways move
    float _prevLateral;
    bool _hasPrevLateral;
    float _currentMph;

    EngineGearbox _gearbox; // optional: shapes acceleration (gear torque + shift drive-cut) and feeds engine audio

    void Awake()
    {
        var vl = GetComponent<VehicleLogic>();
        if (vl != null) vl.enabled = false;

        var rb = GetComponent<Rigidbody2D>();
        if (rb != null) rb.bodyType = RigidbodyType2D.Kinematic;

        _gearbox = GetComponent<EngineGearbox>();
    }

    void OnEnable() { RaceField.Register(this); FormationOrder.Register(this); }
    void OnDisable() { RaceField.Unregister(this); FormationOrder.Unregister(this); }

    void Start()
    {
        // Re-resolve the gearbox: GridSpawner adds it AFTER this SplineDriver, so the Awake fetch missed it.
        // Start runs after the whole spawn loop, so it exists now. (Prefab-built cars already had it in Awake.)
        if (_gearbox == null) _gearbox = GetComponent<EngineGearbox>();

        if (_startSeeded) return; // already engaged via EngageFromCurrentPose; keep its seeded distance
        Rebuild();
        if (spawnInPit && _pitLength > 0f)
        {
            usePitLane = true;
            _onPit = true;
            _distance = ComputePitBoxDistance(qualifyingPosition);
        }
        else
        {
            _distance = startDistance;
            _onPit = usePitLane;
        }
        // Pit-box race start is a standing start. The speed field only seeds constant-speed test rigs.
        _currentMph = spawnInPit ? 0f : speed * MpsToMph;
        float capMph = vehicleInfo != null ? vehicleInfo.topSpeed : 200f;
        _currentMph = Mathf.Clamp(_currentMph, 0f, capMph);
        Place();
    }

    // Place the car at startDistance immediately and write the transform, independent of Start() ordering.
    // The networked spawner calls this before NetworkObject.Spawn() so the car captures a valid on-track pose:
    // otherwise the AI input driver's first physics step (which runs before Start) seeds it at the origin.
    public void PlaceAtStartDistance()
    {
        if (track == null) return;
        if (_mainSamples == null || _mainSamples.Count < 2) Rebuild();

        if (spawnInPit && _pitLength > 0f)
        {
            usePitLane = true;
            _onPit = true;
            _distance = ComputePitBoxDistance(qualifyingPosition);
        }
        else
        {
            _distance = startDistance;
            _onPit = usePitLane;
        }
        _currentMph = spawnInPit ? 0f : speed * MpsToMph;
        Place(); // sets CommandedLocalPos/Heading/Speed; skips the transform under externalMotionController

        // Write the transform too (Place skips it when an external model owns motion), so the car physically
        // sits on its start spot and NetworkTransform replicates that pose to clients.
        Vector3 wp = track.transform.TransformPoint(new Vector3(CommandedLocalPos.x, CommandedLocalPos.y, 0f));
        transform.position = new Vector3(wp.x, wp.y, transform.position.z);
        transform.rotation = Quaternion.Euler(0, 0, (spriteFacesUp ? CommandedHeadingDeg - 90f : CommandedHeadingDeg) + angleOffsetDeg);
    }

    public void Rebuild()
    {
        if (track == null) return;
        _pitExitMainPath = -1f;
        _pitSide = 0f;
        _apronApplies = -1;
        _apronGeometryReady = false;
        _pitExitEase = null;
        _mainSamples = track.SampleCenterline();
        _mainLength = _mainSamples.Count > 0 ? _mainSamples[_mainSamples.Count - 1].distance : 0f;
        _pitSamples = track.SamplePitCenterline();
        _pitLength = _pitSamples.Count > 0 ? _pitSamples[_pitSamples.Count - 1].distance : 0f;
        _anchors = track.track != null ? track.track.BuildRacingLineAnchors() : null;
        PrecomputeSegmentSpeeds();
        // Lateral (the smoothed racing line) must exist before the speed profile: corner targets are computed
        // from the curvature of the line the car actually drives, not the raw centerline segments.
        BuildLateralProfile();
        BuildCurvatureProfile();
        BuildSpeedProfile();
        BuildPitSpeedProfile();
    }

    void UpdateCornerPhase()
    {
        if (track == null || track.track == null || track.track.segments == null || _segmentStartDistance == null)
        {
            CurrentPhase = CornerPhase.Straight;
            return;
        }
        var segs = track.track.segments;
        float d = DistanceOnTrack;
        int idx = SegmentIndexAt(d);
        if (idx < 0 || idx >= segs.Length) { CurrentPhase = CornerPhase.Straight; return; }
        var seg = segs[idx];
        if (seg.type == TrackInfoV2.SegmentType.Turn && Mathf.Abs(seg.angle) > 0.5f)
        {
            float into = d - _segmentStartDistance[idx];
            if (into < 0f) into += _mainLength;
            float t = seg.length > 0.01f ? into / seg.length : 0f;
            if (t < 0.3f) CurrentPhase = CornerPhase.Entry;
            else if (t < 0.6f) CurrentPhase = CornerPhase.Apex;
            else CurrentPhase = CornerPhase.Exit;
            return;
        }

        // Straight: classify by proximity of next turn / recent exit.
        float distToNextTurn = float.MaxValue;
        for (int k = 1; k <= segs.Length; k++)
        {
            int n = (idx + k) % segs.Length;
            if (segs[n].type == TrackInfoV2.SegmentType.Turn && Mathf.Abs(segs[n].angle) > 0.5f)
            {
                float gap = _segmentStartDistance[n] - d;
                if (gap < 0f) gap += _mainLength;
                distToNextTurn = gap;
                break;
            }
        }
        float prevExitDist = float.MaxValue;
        for (int k = 1; k <= segs.Length; k++)
        {
            int p = (idx - k + segs.Length) % segs.Length;
            if (segs[p].type == TrackInfoV2.SegmentType.Turn && Mathf.Abs(segs[p].angle) > 0.5f)
            {
                float endP = _segmentStartDistance[p] + segs[p].length;
                float gap = d - endP;
                if (gap < 0f) gap += _mainLength;
                prevExitDist = gap;
                break;
            }
        }
        if (distToNextTurn < 60f) CurrentPhase = CornerPhase.Approach;
        else if (prevExitDist < 30f) CurrentPhase = CornerPhase.PostExit;
        else CurrentPhase = CornerPhase.Straight;
    }

    public int NextTurnSign(float scanDistance)
    {
        if (track == null || track.track == null || track.track.segments == null) return 0;
        if (_segmentStartDistance == null || _mainLength <= 0f) return 0;
        var segs = track.track.segments;
        float d = DistanceOnTrack;
        int curIdx = SegmentIndexAt(d);
        for (int k = 0; k < segs.Length; k++)
        {
            int idx = (curIdx + k) % segs.Length;
            float segStart = _segmentStartDistance[idx];
            float gap = segStart - d;
            if (gap < 0f) gap += _mainLength;
            if (gap > scanDistance) break;
            if (segs[idx].type == TrackInfoV2.SegmentType.Turn && Mathf.Abs(segs[idx].angle) > 0.5f)
                return segs[idx].angle > 0f ? 1 : -1;
        }
        return 0;
    }

    void FixedUpdate()
    {
        if (_mainSamples == null || _mainSamples.Count < 2) return;
        MarkStep();

        // Start lanes: the pace lap's low two-wide lines, held after the green until up to speed.
        StepStartLane();
        // Passing by lane change (lanePassing): may set a new ovalLane, re-laid just below on this same step.
        StepLaneChange();
        // A new oval lane assignment: re-lay the line, and the curvature and speed plan built on it.
        RelayLaneNow();

        // Pre-grid hold: sit parked in the pit box / at the pit exit until the formation lap begins.
        // Still Place() so the pose (and the commanded point feeding any dynamic model) tracks the box,
        // but advance nothing and command zero speed so dynamic-AI cars hold station too.
        if (IsHeldStill)
        {
            speed = 0f;
            _currentMph = 0f;
            Place();
            SettleIntoHold();
            // Pin the body to the box even under a dynamic motion controller. The controller's one-shot
            // seed can latch the wrong pose (its FixedUpdate may run before this Start places the car), and
            // a frozen car has no speed to recover. Writing the transform here guarantees it sits on its box;
            // a zero-velocity PlayerVehicleController preserves it, so they agree regardless of update order.
            if (externalMotionController && track != null)
            {
                Vector3 wp = track.transform.TransformPoint(new Vector3(CommandedLocalPos.x, CommandedLocalPos.y, 0f));
                transform.position = new Vector3(wp.x, wp.y, transform.position.z);
                transform.rotation = Quaternion.Euler(0, 0, (spriteFacesUp ? CommandedHeadingDeg - 90f : CommandedHeadingDeg) + angleOffsetDeg);
            }
            return;
        }
        _wasHeld = false;
        _droveSinceHold = true;

        // Called in on an apron oval: stay on the main spline, down on the apron, until pit road comes down to
        // meet it - committing at the node out on the centreline snapped the car's lane distance tens of metres
        // ahead of the car.
        if (_apronWaveOff && !_onPit) usePitLane = false;
        bool holdForPitJoin = usePitLane && !_onPit && _apronEntryActive && ApronGapToPitJoin() > 0f;
        if (usePitLane != _onPit && !holdForPitJoin)
        {
            // Lane switch — if entering pit, reset tires (service stop). Out-of-pit doesn't touch wear.
            if (usePitLane)
            {
                var tire = GetComponent<TireState>();
                if (tire != null) tire.PitReset();
            }
            _onPit = usePitLane;
            ClearPitApproach();
            _pitLatPath = false;
            _apronExitBlend = 0f;
            ClearPitExitHold();
            // Land on the new lane at the point nearest the car's current position (no teleport to lane start),
            // carrying its current lateral as a bias that eases out — same continuous merge as the pit exit.
            RejoinSplineContinuous(transform.position);
        }

        float length = _onPit ? _pitLength : _mainLength;
        if (length <= 0f) return;

        if (vehicleInfo != null)
        {
            float targetMph;
            float brakeMph = 0f;   // TargetMph
            if (_onPit)
            {
                float pitLimit = track != null && track.track != null ? track.track.pitSpeedLimit : 50f;
                // In a green race the drawn lane's own plan: the limit to the exit line, then as fast as the
                // lane's bends allow on level ground. Otherwise (formation, pace car) the limit to the end.
                float laneMph = pitExitAtGripLimit && RaceStart.IsGreen ? PitSpeedPlanAt(_distance) : pitLimit;
                // Short of the pit speed line the limit is not in force yet, in any phase: the plan brings the car
                // down to it by the line.
                if (track != null && _distance < track.PitSpeedLineDistance) laneMph = Mathf.Max(laneMph, PitSpeedPlanAt(_distance));
                // The car's own limit applies on the lane too: PitStopController's pit ACC queues a car behind
                // slower/stopped lane traffic through it (every other one is at/above the pit limit here).
                targetMph = pitStopHold ? 0f : Mathf.Min(laneMph, SpeedLimitMph); // hold = a service stop at the box
            }
            else if (_speedProfile != null)
            {
                ExpireStalePitApproach();
                // The profile is baked at _profilePace; between (rate-limited) rebuilds the residual
                // ratio keeps the response live, so formation ramps and slider drags act immediately.
                float paceNow = Mathf.Max(0.1f, paceMultiplier);
                float ratio = paceNow / _profilePace;
                if ((ratio > 1.05f || ratio < 0.95f) && Time.time >= _nextProfileRebuildTime)
                {
                    _nextProfileRebuildTime = Time.time + 2f;
                    PrecomputeSegmentSpeeds();
                    BuildSpeedProfile();
                    ratio = 1f;
                }
                // The live pace ratio and a draft boost both scale on top of the baked profile, so both are
                // capped at the grip ceiling here too, or a pace change between rebuilds (or a tow into a
                // corner) would put the car back over it.
                targetMph = LaterBraking(Mathf.Min(ProfileAt(_distance) * ratio + aiSpeedBoostMph, GripLimitAt(_distance)), _distance, ratio);
                float capMph = ApronFlatCapMph();
                if (offLineCornerSpeed) capMph = Mathf.Min(capMph, OffLineCornerCapMph(ratio));
                if (holdPlaceCornerSpeed) capMph = Mathf.Min(capMph, HeldCornerCapMph());
                targetMph = Mathf.Min(targetMph, capMph);
                DesiredMph = targetMph;
                capMph = Mathf.Min(capMph, Mathf.Min(SpeedLimitMph, _pitApproachCapMph));
                targetMph = Mathf.Min(targetMph, capMph);
                brakeMph = Mathf.Min(CornerCapMphAt(_distance, ratio), capMph);
                // An oval lane train: the dynamic model's input driver holds the gap itself (lift first, so it is
                // kept out of TargetMph, which it brakes to); a kinematic car just takes the cap.
                StepTrain();
                if (TrainActive && !externalMotionController && TrainCapMps * MpsToMph < targetMph)
                    targetMph = TrainCapMps * MpsToMph;
            }
            else
            {
                targetMph = 0f;
                DesiredMph = 0f;
            }
            TargetMph = targetMph;
            _brakeMph = brakeMph;
            UpdateSpeedToward(targetMph);
            // Driven to TargetMph (driveToTarget, and flat out on the plate tracks), not along this ramp - so the
            // brain's speed IS the car's. Left to ramp on its own it ran 25 mph ahead of the car, and every closing
            // speed the racing brain judged a pack by was fiction.
            // A dry or wrecked car has no engine to follow the ramp with either. Under a caution it went on reporting the train's
            // speed while it coasted down, so the queue behind never braked for it and shoved it round at 45 mph.
            if (DrivesToTarget || NoDrive)
                _currentMph = externalActualSpeedMps * MpsToMph;
            speed = _currentMph * MphToMps;
        }

        UpdateCornerPhase();

        // Advance along the spline by the ACTUAL car speed when an external dynamic model drives it, so the
        // commanded path point stays with the car (a stalled/contacted car doesn't get left behind by its brain).
        // CommandedSpeedMps still carries the brain's DESIRED speed (set from `speed` in Place) for the provider.
        float advanceSpeed = externalMotionController ? externalActualSpeedMps : speed;
        _distance += advanceSpeed * Time.fixedDeltaTime;
        if (externalMotionController && !_onPit) ResyncToCar();

        // Hard-park target on the pit lane (safety car parking near the entrance). Deterministic: pin the car the
        // instant it reaches the target distance, independent of braking distance or whether vehicleInfo exists —
        // otherwise a kinematic pace car with no decel curve rolls to the pit-spline end and parks out by the exit.
        if (_onPit && pitParkDistance >= 0f && _distance >= pitParkDistance)
        {
            _distance = pitParkDistance;
            _currentMph = 0f;
            speed = 0f;
            HoldOnPitRoad();
            Place();
            return;
        }

        // On an apron oval in a race, leave pit road where it comes up level with the apron and run the apron
        // from there (not the formation lap: the field files out of the pits onto the pace car's train).
        bool apronExit = autoPitExit && _onPit && RaceStart.IsGreen && ApronPitRoad;
        if (apronExit) EnsureApronGeometry();
        apronExit = apronExit && _apronPitCutover >= 0f && _distance >= _apronPitCutover;

        if (autoPitExit && _onPit && _pitLength > 0f && (apronExit || _distance >= _pitLength * pitExitThreshold))
        {
            // Rejoin the main spline WITHOUT a positional jump. The authored pitExitDistance node need not line
            // up with the physical end of the pit lane, so teleporting there warps the car forward (and the
            // lateral discontinuity spikes the lean into a phantom 360). Instead continue from the main-spline
            // point nearest the car's current position, and carry its current lateral as a bias that eases out.
            _onPit = false;
            _pitLatPath = false;
            usePitLane = false;
            // Any pit-only lateral (the wall-side box lane a pit start parks on) must not leak onto the
            // track. Zeroed BEFORE the rejoin so the merge bias absorbs it and eases it out continuously.
            lateralOffset = 0f;
            length = _mainLength;
            // Set before the rejoin so the merge bias is measured against the apron lane, not the racing line.
            _apronExitBlend = apronExit ? 1f : 0f;
            BeginPitExitHold(track.NearestCenterlineDistance(transform.position));
            RejoinSplineContinuous(transform.position);
            if (apronExit) BeginApronExit();
        }
        else if (!_onPit && _apronExitBlend > 0f)
            StepApronExit(advanceSpeed * Time.fixedDeltaTime);
        else if (!_onPit)
            StepPitExitHold(advanceSpeed * Time.fixedDeltaTime);

        if (loop && !_onPit)
        {
            while (_distance >= length) _distance -= length;
            while (_distance < 0f) _distance += length;
        }
        else
        {
            _distance = Mathf.Clamp(_distance, 0f, length);
        }
        Place();
    }

    int SegmentIndexAt(float distance)
    {
        if (_mainLength > 0f) distance = ((distance % _mainLength) + _mainLength) % _mainLength;
        int n = _segmentStartDistance.Length;
        int idx = 0;
        for (int i = 0; i < n; i++)
        {
            if (_segmentStartDistance[i] <= distance) idx = i;
            else break;
        }
        return idx;
    }
}
