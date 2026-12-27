using System.Collections.Generic;
using UnityEngine;

public static class RaceField
{
    static readonly List<SplineDriver> _drivers = new();
    public static IReadOnlyList<SplineDriver> Drivers => _drivers;

    // A car out on the track, for the loops that ask every car about every other one.
    public readonly struct Car
    {
        public readonly SplineDriver Driver;
        public readonly GameObject Go;
        public Car(SplineDriver d) { Driver = d; Go = d.gameObject; }
        // The same object, without Unity's (native) null-aware comparison.
        public bool Is(GameObject go) => ReferenceEquals(Go, go);
    }

    static readonly List<Car> _racing = new();
    static TrackBuilder _racingTrack;
    static float _racingStep = -1f;

    // The cars out on `track`'s main road now: active, not driving down pit road. Worked out once a physics step. Asked
    // car by car inside each loop, "is it active, is it on pit road, is it on this track, is it me" was four calls into
    // the engine for every pair of cars in the field, several loops over (44 cars at Daytona, 2026-12-27). Where the cars
    // ARE is not kept: read it from Driver. Outside Play Mode (EditMode tests) time stands still, so it is worked out
    // every time.
    public static List<Car> RacingOn(TrackBuilder track)
    {
        float now = Time.fixedTime;
        if (now == _racingStep && ReferenceEquals(track, _racingTrack) && Application.isPlaying) return _racing;
        _racingStep = now;
        _racingTrack = track;
        _racing.Clear();
        for (int i = 0; i < _drivers.Count; i++)
        {
            var d = _drivers[i];
            if (d == null || !d.isActiveAndEnabled || PitRoad.IsDrivingDown(d)) continue;
            if (d.track != track || d.TrackLength <= 0f) continue;
            _racing.Add(new Car(d));
        }
        return _racing;
    }

    public static void Register(SplineDriver d)
    {
        if (d == null) return;
        if (!_drivers.Contains(d)) _drivers.Add(d);
        _racingStep = -1f;
    }

    public static void Unregister(SplineDriver d)
    {
        if (d == null) return;
        _drivers.Remove(d);
        _racingStep = -1f;
    }

    public static bool TryGetAhead(SplineDriver self, float maxRange, out SplineDriver ahead, out float gap)
    {
        ahead = null;
        gap = float.MaxValue;
        if (self == null || self.TrackLength <= 0f) return false;
        float selfDist = self.DistanceOnTrack;
        float trackLen = self.TrackLength;
        for (int i = 0; i < _drivers.Count; i++)
        {
            var d = _drivers[i];
            if (d == self || d == null) continue;
            if (PitRoad.IsDrivingDown(d)) continue; // on the pit lane: DistanceOnTrack is a pit-spline value, not a racing-line position
            if (System.Math.Abs(d.TrackLength - trackLen) > 0.5f) continue;
            float g = d.DistanceOnTrack - selfDist;
            if (g <= 0f) g += trackLen;
            if (g > 0f && g <= maxRange && g < gap) { gap = g; ahead = d; }
        }
        return ahead != null;
    }

    public static bool TryGetBehind(SplineDriver self, float maxRange, out SplineDriver behind, out float gap)
    {
        behind = null;
        gap = float.MaxValue;
        if (self == null || self.TrackLength <= 0f) return false;
        float selfDist = self.DistanceOnTrack;
        float trackLen = self.TrackLength;
        for (int i = 0; i < _drivers.Count; i++)
        {
            var d = _drivers[i];
            if (d == self || d == null) continue;
            if (PitRoad.IsDrivingDown(d)) continue; // on the pit lane: DistanceOnTrack is a pit-spline value, not a racing-line position
            if (System.Math.Abs(d.TrackLength - trackLen) > 0.5f) continue;
            float g = selfDist - d.DistanceOnTrack;
            if (g <= 0f) g += trackLen;
            if (g > 0f && g <= maxRange && g < gap) { gap = g; behind = d; }
        }
        return behind != null;
    }
}
