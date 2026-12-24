using System.Collections.Generic;
using UnityEngine;
using Draftmaster.Sim;
using Draftmaster.Tracks;

// What a lap of this track is worth to the player's car, in seconds, on tyres with so much grip left and bodywork bent
// so much: how the crew chief's screens (CrewChiefConsole) turn wear and damage into lap time.
//
// It drives the lap rather than guessing at it - RacingLineTrainer's lap simulation round the track's own ideal line,
// with the car's own curves and the same grip, banking, top speed and damage penalties PlayerVehicleController applies.
// Tyres therefore cost a lot round Watkins Glen and next to nothing flat out at Daytona, as they do in the race. The car
// laps alone and perfectly, so the lap itself is quicker than a real one; it is the differences that are used.
public static class PitWallPace
{
    const float MpsToMph = 2.237f;

    // The lap simulation takes one grip for the whole lap; a car with downforce is given what it has at this speed.
    const float TypicalCornerMps = 45f;

    static TrackInfoV2 _track;
    static RacingLineTrainer.Course _course;
    static float[] _line, _banking;
    static readonly RacingLineTrainer.Workspace _ws = new RacingLineTrainer.Workspace();

    // Seconds for a lap with `tyreGrip` of a new set's grip (1 = new) and bodywork `damage` (VehicleDamage.DamageLevel).
    // 0 when the car or the track cannot say.
    public static float LapSeconds(PlayerVehicleController car, TrackBuilder track, float tyreGrip, float damage)
    {
        if (car == null || car.vehicleInfo == null || track == null || !Prepare(track)) return 0f;
        var v = car.vehicleInfo;
        damage = Mathf.Clamp01(damage);

        // The player's car is on Auto whenever anybody is reading these, and an AI car has its own grip and power.
        bool ai = car.externalInput;
        float damageGrip = car.damageImpairsHandling ? 1f - damage * car.damageGripLoss : 1f;
        float flat = v.maxLateralG * (ai ? TrackConditions.AiEffective : TrackConditions.Effective)
                     * car.cardGripScale * Mathf.Max(0.05f, tyreGrip) * damageGrip * BankedGrip.G
                     * Downforce.GripScale(v.downforce, TypicalCornerMps);
        for (int i = 0; i < _banking.Length; i++) _course.bankingGripScale[i] = BankedGrip.CapacityScale(flat, _banking[i]);

        float aiPower = ai ? TrackConditions.AiPowerScale : 1f;
        float stretch = Mathf.Max(1f, aiPower);
        float package = Mathf.Max(0.1f, TrackConditions.PackageSpeedScale);
        float power = TrackConditions.EffectivePower * aiPower * package * car.cardPowerScale;
        float bent = 1f - damage * car.damageTopSpeedLoss;
        float top = v.topSpeed / MpsToMph * bent * stretch * package;
        if (TrackConditions.PlateMph > 0f) top = Mathf.Min(top, TrackConditions.PlateMph / MpsToMph * bent);
        top *= car.cardPowerScale;

        // Engine less what the bent bodywork drags. Where they meet is as fast as the car goes.
        float Pull(float mps) =>
            (v.accelerationCurve != null && v.accelerationCurve.length > 0
                ? Mathf.Max(0f, v.accelerationCurve.Evaluate(mps / stretch * MpsToMph)) : 5f) * power
            - BodyworkDrag.Decel(damage, car.damageDragAdd, mps, car.damageDragRampMph);
        while (top > 20f && Pull(top) < 0f) top -= 0.25f;

        var spline = car.GetComponent<SplineDriver>();
        var limits = new RacingLineTrainer.CarLimits
        {
            lateralAccelMps2 = flat,
            topSpeedMps = top,
            AccelAtMps = Pull,
            DecelAtMps = mps => v.decelerationCurve != null && v.decelerationCurve.length > 0
                ? Mathf.Max(0.1f, v.decelerationCurve.Evaluate(mps / stretch * MpsToMph)) * stretch : 10f,
            cornerSpeedScale = ai && spline != null ? spline.cornerSpeedScale : 1f,
        };
        float t = RacingLineTrainer.LapTime(_course, _line, limits, _ws);
        return t > 1f && t < 1000f ? t : 0f;
    }

    // The track's ideal line, sampled once per track.
    static bool Prepare(TrackBuilder tb)
    {
        var info = tb.track;
        if (info == null) return false;
        if (_track == info && _course != null) return true;
        _track = info;
        _course = null;

        List<TrackBuilder.Sample> samples = tb.SampleCenterline();
        if (samples == null || samples.Count < 10) return false;
        float length = samples[samples.Count - 1].distance;
        // A closed lap ends on the point it started from; twice over, it is a zero-length step.
        if (info.closedLoop && Vector2.Distance(samples[0].position, samples[samples.Count - 1].position) < 0.05f)
            samples.RemoveAt(samples.Count - 1);

        int n = samples.Count;
        var anchors = info.BuildRacingLineAnchors();
        var course = new RacingLineTrainer.Course
        {
            centre = new Vector2[n], right = new Vector2[n], minLateral = new float[n], maxLateral = new float[n],
            bankingGripScale = new float[n], loop = info.closedLoop,
        };
        _line = new float[n];
        _banking = new float[n];
        for (int i = 0; i < n; i++)
        {
            var s = samples[i];
            course.centre[i] = s.position;
            course.right[i] = s.normal;
            _banking[i] = info.BankingAt(s.distance);
            _line[i] = anchors != null && anchors.Count > 0
                ? SplineDriver.ClampToRoad(info.GetLateralAt(s.distance, 0f, anchors, length), s.width) : 0f;
        }
        _course = course;
        return true;
    }
}
