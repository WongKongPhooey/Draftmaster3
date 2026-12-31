using UnityEngine;

// Out of the pits on a road course: keep to pit road's side of the track until the next corner, then join the line.
//
// Watkins Glen's pit road comes back on just past Turn 1, on the right, and its drawn end runs on to the middle of a
// 10 m road. The cars coming out of Turn 1 run out to the left - and a car leaving the pits went straight across to
// the racing line in front of them (Josh, 2026-12-31: "they drive across and collide with cars exiting turn 1").
// TrackInfoV2.pitExitHoldUntil says how far round the lap the car stays on the right; 0 (every other track) = it joins
// the line at once, as before.
public partial class SplineDriver
{
    float _pitExitHold;          // 1 = holding the pit side after the exit, eased to 0 to join the line
    bool _pitExitJoining;
    float _pitExitToGo;          // metres still to run to pitExitHoldUntil
    float _pitExitWaited;        // metres run past it, waiting for the line to come over or for a gap

    const float PitExitJoinWithinM = 1f;      // the line this near the held place (or beyond it): join it
    const float PitExitMaxWaitM = 240f;       // past the corner's start, join by here whatever the line and the traffic do
    const float PitExitJoinLookSec = 1.5f;
    const float PitExitJoinPerSec = 0.7f;     // of the way over, a second
    const float PitExitBendM = 4f;            // how gently the end of pit road is bent onto the held place

    float[] _pitExitEase;        // m to the right, per pit sample: the drawn lane's end moved onto the held place

    float PitExitHoldUntil => track != null && track.track != null ? track.track.pitExitHoldUntil : 0f;

    // Out of the pits and keeping to their side, not yet joining the line: where across the road (m, + right) that is.
    public bool HoldingPitExit => !_onPit && _pitExitHold > 0f && !_pitExitJoining;
    public float PitExitHoldLateral => PitInsideLateral(track.SampleAt(DistanceOnTrack, _mainSamples).width);

    // Off the end of pit road. Not on the formation lap: nobody is coming out of the corner, and the field is filing
    // out onto the pace car's train.
    void BeginPitExitHold(float mainDistance)
    {
        ClearPitExitHold();
        if (PitExitHoldUntil <= 0f || !RaceStart.IsRunning || _mainLength <= 0f) return;
        if (_pitSide == 0f) _pitSide = MeasurePitSide();
        if (_pitSide == 0f) return;
        float toGo = Mathf.Repeat(PitExitHoldUntil - mainDistance, _mainLength);
        if (toGo > 0.5f * _mainLength) return;
        _pitExitHold = 1f;
        _pitExitToGo = toGo;
    }

    void ClearPitExitHold()
    {
        _pitExitHold = _pitExitToGo = _pitExitWaited = 0f;
        _pitExitJoining = false;
    }

    // Join the line now: a stopped car in the way, which has to be gone round.
    public void EndPitExitHold() { if (_pitExitHold > 0f) _pitExitJoining = true; }

    void StepPitExitHold(float advanced)
    {
        if (_pitExitHold <= 0f) return;
        if (!_pitExitJoining)
        {
            if (_pitExitToGo > 0f) { _pitExitToGo -= advanced; return; }
            _pitExitWaited += advanced;
            float held = PitExitHoldLateral, line = LateralAt(_distance);
            bool lineIsHere = (held - line) * _pitSide < PitExitJoinWithinM;
            if (_pitExitWaited < PitExitMaxWaitM && (!lineIsHere || ApronTraffic(held, line + lateralOffset + tacticalLateralOffset, PitExitJoinLookSec)))
                return;
            _pitExitJoining = true;
        }
        _pitExitHold = Mathf.MoveTowards(_pitExitHold, 0f, PitExitJoinPerSec * Time.fixedDeltaTime);
    }

    // `lat`, or the held place in its stead (Place, PathPointAhead and the merge off pit road all read it).
    float WithPitExitHold(float lat, float roadWidth) => _pitExitHold > 0f
        ? Mathf.Lerp(lat, PitInsideLateral(roadWidth), _pitExitHold * _pitExitHold * (3f - 2f * _pitExitHold))
        : lat;

    // How far right of the drawn lane pit road is driven at `pitDistance`: 0 but for its last few metres, where a lane
    // drawn on across the track is bent round to run along the held place instead.
    float PitExitEaseAt(float pitDistance)
    {
        if (PitExitHoldUntil <= 0f || _pitSamples == null || _pitSamples.Count < 2) return 0f;
        if (_pitExitEase == null || _pitExitEase.Length != _pitSamples.Count) BuildPitExitEase();
        return SampleAlongPit(_pitExitEase, pitDistance);
    }

    void BuildPitExitEase()
    {
        int n = _pitSamples.Count;
        _pitExitEase = new float[n];
        if (_pitSide == 0f) _pitSide = MeasurePitSide();
        if (_pitSide == 0f || _mainSamples == null || _mainSamples.Count < 2) return;
        for (int i = n - 1; i >= 0; i--)
        {
            var ps = _pitSamples[i];
            var ms = track.SampleAt(track.NearestCenterlineDistance(track.transform.TransformPoint(ps.position)), _mainSamples);
            Vector2 mainRight = new Vector2(ms.tangent.y, -ms.tangent.x), pitRight = new Vector2(ps.tangent.y, -ps.tangent.x);
            float held = Mathf.Abs(PitInsideLateral(ms.width));
            float beyond = Vector2.Dot(ps.position - ms.position, mainRight) * _pitSide - held;   // outside the held place
            if (beyond >= PitExitBendM) break;
            float h = Mathf.Max(PitExitBendM - Mathf.Abs(beyond), 0f) / PitExitBendM;
            float target = Mathf.Max(beyond, 0f) + h * h * PitExitBendM * 0.25f;
            _pitExitEase[i] = (target - beyond) * _pitSide / Mathf.Max(0.5f, Vector2.Dot(mainRight, pitRight));
        }
    }

    float SampleAlongPit(float[] values, float pitDistance)
    {
        int lo = 0, hi = _pitSamples.Count - 1;
        if (pitDistance >= _pitSamples[hi].distance) return values[hi];
        if (pitDistance <= _pitSamples[0].distance) return values[0];
        while (hi - lo > 1)
        {
            int mid = (lo + hi) >> 1;
            if (_pitSamples[mid].distance <= pitDistance) lo = mid; else hi = mid;
        }
        return Mathf.Lerp(values[lo], values[hi], Mathf.InverseLerp(_pitSamples[lo].distance, _pitSamples[hi].distance, pitDistance));
    }
}
