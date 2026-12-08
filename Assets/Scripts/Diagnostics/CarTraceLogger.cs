using UnityEngine;

// Device-side flight recorder for the player's car (Josh, 2026-11-28: "watch me run a race and just track the angle
// my car is pointed at"). Ten times a second, one logcat line tagged [CarTrace] with where the car is round the lap,
// where its line wants it, which way the nose points against the road and against its travel, the steering it is
// given and what lane it holds - so a wobble or a flick at a turn exit can be read off the phone's log after a race:
//   adb logcat -d -v time -s Unity:V | grep CarTrace
//
// Only in a development build on a device (the editor has RaceLogger). Self-installing: no scene wiring.
public class CarTraceLogger : MonoBehaviour
{
    [Tooltip("Lines a second.")]
    public float rateHz = 10f;

    static CarTraceLogger _instance;
    float _nextAt;
    bool _headerDone;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (Application.isEditor || !Debug.isDebugBuild || _instance != null) return;
        var go = new GameObject("CarTraceLogger");
        DontDestroyOnLoad(go);
        _instance = go.AddComponent<CarTraceLogger>();
    }

    void FixedUpdate()
    {
        if (Time.time < _nextAt) return;
        _nextAt = Time.time + 1f / Mathf.Max(0.5f, rateHz);

        var pvc = PlayerVehicleController.Local;   // Human misses the car while it is on Auto
        if (pvc == null || !pvc.isActiveAndEnabled) return;
        var sd = pvc.GetComponent<SplineDriver>();
        if (sd == null || sd.track == null || sd.TrackLength <= 0f) return;

        if (!_headerDone)
        {
            _headerDone = true;
            Debug.Log("[CarTrace] t,d,lat,lineLat,err,roadHdg,nose,noseVsRoad,slip,yawRate,steer,mph,lane,forced,changing,turn,auto,onPit,fps");
        }

        float d = sd.CentreDistanceOnTrack;
        float lat = sd.CarLateral;
        float lineLat = PitRoad.IsDrivingDown(sd) ? lat : sd.LaneTargetLateralAt(d);
        var s = sd.track.SampleAt(d);
        Vector2 t = sd.track.transform.TransformDirection(new Vector3(s.tangent.x, s.tangent.y, 0f));
        float roadHdg = Mathf.Atan2(t.y, t.x) * Mathf.Rad2Deg;
        float nose = pvc.HeadingDeg;
        float fps = Time.unscaledDeltaTime > 0f ? 1f / Time.unscaledDeltaTime : 0f;
        Debug.Log($"[CarTrace] {Time.time:0.0},{d:0.0},{lat:0.00},{lineLat:0.00},{lat - lineLat:+0.00;-0.00},{roadHdg:0.0},{nose:0.0}," +
                  $"{Mathf.DeltaAngle(roadHdg, nose):+0.0;-0.0},{pvc.SlipAngleDeg:+0.0;-0.0},{pvc.YawRateDeg:+0.0;-0.0},{pvc.SteerInput:+0.00;-0.00}," +
                  $"{pvc.SpeedMph:0},{sd.ovalLane},{sd.forcedOvalLane},{(sd.LaneChanging ? 1 : 0)},{(sd.InCornerAt(d) ? 1 : 0)}," +
                  $"{(pvc.externalInput ? 1 : 0)},{(PitRoad.IsDrivingDown(sd) ? 1 : 0)},{fps:0}");
    }
}
