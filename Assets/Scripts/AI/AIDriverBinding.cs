using System.Collections.Generic;
using Draftmaster.Data;
using Draftmaster.Sim;
using UnityEngine;

[RequireComponent(typeof(SplineDriver))]
public class AIDriverBinding : MonoBehaviour
{
    public Driver driver;
    public VehicleInfo vehicleInfo;

    // Share of the grip limit the lowest-strength driver corners at (the best take all of it), before the
    // track-type aptitude's own deficit (AIRatings.AptitudeCommitmentSpread).
    public const float MinCornerCommitment = AIRatings.MinCornerCommitment;

    SplineDriver _spline;

    // This event's rolls, per driver id (NR2003: the band is rolled once when the event loads and kept for it).
    // Practice, qualifying and the race at one track all re-spawn the field, and must not re-roll it — a driver
    // who is off the pace on Friday is off it on Sunday. Cleared when the track changes.
    static string _eventTrackId;
    static readonly Dictionary<int, Vector2> _eventRolls = new();

    public static void ResetEventRolls() { _eventTrackId = null; _eventRolls.Clear(); }

    static Vector2 EventRolls(int driverId, string trackId)
    {
        if (_eventTrackId != trackId) { _eventTrackId = trackId; _eventRolls.Clear(); }
        if (!_eventRolls.TryGetValue(driverId, out var rolls))
        {
            rolls = new Vector2(Random.value, Random.value);
            _eventRolls[driverId] = rolls;
        }
        return rolls;
    }

    // The driver's 0-20 aptitude for the kind of track being raced.
    public static int TrackAptitude(Driver d, TrackType type)
    {
        switch (type)
        {
            case TrackType.ShortTrack:    return d.ShortTracks;
            case TrackType.Superspeedway: return d.Superspeedways;
            case TrackType.RoadCourse:    return d.RoadCourses;
            case TrackType.DirtCourse:    return d.DirtCourses;
            default:                      return d.Speedways;
        }
    }

    void Awake()
    {
        _spline = GetComponent<SplineDriver>();
    }

    public void Apply()
    {
        if (_spline == null) return;

        if (vehicleInfo != null) _spline.vehicleInfo = vehicleInfo;

        var racing = GetComponent<AIRacingBehaviour>();
        if (racing == null) racing = gameObject.AddComponent<AIRacingBehaviour>();

        if (GetComponent<TireState>() == null) gameObject.AddComponent<TireState>();

        if (driver != null)
        {
            // NR2003-style event ratings: strength blends raw speed with this track type's aptitude and is rolled
            // inside a band whose width is the driver's consistency; aggression gets a small roll of its own.
            string trackId = TrackSelection.CurrentId;
            var rolls = EventRolls(driver.Id, trackId);
            int aptitude = TrackAptitude(driver, TrackSelection.CurrentType);
            var ratings = AIRatings.ForEvent(driver.Qualifying, aptitude,
                                             driver.Consistency, driver.Aggression, Driver.StatMax, rolls.x, rolls.y);

            // The maths is AIRatings', shared with the headless pack sim so it races the same field.
            // The player's AI AGGRESSION setting scales the rolled temperament (OPTIONS > AI DRIVERS).
            ratings.aggression01 = AIDifficultyRules.Aggression(ratings.aggression01, AIDifficulty.AggressionPercent);
            // A single race's difficulty (RACE SETTINGS, RaceDifficultyRules): every AI car, the teammates too, never
            // the player's own - slower, more forgiving and more error-prone together. 100% outside a single race.
            int difficulty = RaceDifficulty.InForcePercent;
            float difficultyPace = RaceDifficultyRules.PaceScale(difficulty);
            ratings.aggression01 = Mathf.Clamp01(ratings.aggression01 * RaceDifficultyRules.AggressionScale(difficulty));
            racing.mistakeScale = RaceDifficultyRules.MistakeScale(difficulty);
            racing.difficultyPace = difficultyPace;
            racing.yieldToPlayer01 = Draftmaster.Tracks.TrackDimensions.IsRoadCourse(trackId) ? RaceDifficultyRules.YieldToPlayer(difficulty) : 0f;
            _spline.driverPower = Draftmaster.Tracks.TrackDimensions.IsRoadCourse(trackId) ? RaceDifficultyRules.PowerScale(difficulty) : 1f;
            _spline.lineFactor = AIRatings.LineFactor(ratings.aggression01);
            racing.aggression01 = ratings.aggression01;
            _spline.trainStyleSeed = TrainStyle.SeedOf(driver.Id);   // their own gap and place in an oval lane
            racing.consistency01 = ratings.consistency01;
            // The rest of the sheet: how they look after tyres, how much room they want, how fast they settle in.
            // (FuelManagement is read by FuelTank when the race is planned: FuelPlan.DriverRange.)
            racing.tyreWearScale = AIRatings.TyreWearScale(driver.TyreManagement / (float)Driver.StatMax);
            racing.awareness01 = Mathf.Clamp01(driver.Awareness / (float)Driver.StatMax);
            racing.adaptability01 = Mathf.Clamp01(driver.Adaptability / (float)Driver.StatMax);

            // Per-session noise on top of the event roll: a little day-to-day variation.
            float basePace = AIRatings.BasePace(ratings.strength01, ratings.consistency01, Random.value);
            _spline.paceMultiplier = basePace;
            racing.SetBasePace(basePace);

            // How close to the grip limit they corner. Pace can't do this: it is capped at the limit, and every
            // car sits above it, so without it the whole field cornered identically, strung out ~5 lengths
            // apart and never passed.
            // The track-type aptitude also counts on its own here, so a specialist is worth ~2 s a lap at Watkins Glen.
            _spline.cornerCommitment = AIRatings.CornerCommitment(ratings.strength01, ratings.consistency01, Random.value,
                                                                TrackConditions.AiSpreadScale,
                                                                Mathf.Clamp01(aptitude / (float)Driver.StatMax));
            _spline.driverGrip = AIRatings.DriverGrip(ratings.strength01) * difficultyPace;

            gameObject.name = $"AI_{driver.LastName}_{driver.Id}";
        }

        _spline.Rebuild();
    }
}
