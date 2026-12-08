using Draftmaster.Sim;
using UnityEngine;

// Where the leader is on the road: the field, as Draftmaster.Sim.RaceLeader asks about it. Who the leader is comes from
// FullCourseCaution (the race and pickup leaders) and CautionLineup (the restart leader).
public static class LeaderOnRoad
{
    // Where the car that will take the restart is (m round the lap). False with none, or if it is not out on the track.
    public static bool TryRestartLeader(TrackBuilder track, float lap, out float at)
    {
        at = 0f;
        var leader = CautionLineup.RestartLeader();
        return leader != null && RaceLeader.TryFind(s_road.On(track, lap, false), leader.GetInstanceID(), out at);
    }

    // Metres from the car the green waves for to the painted start/finish line, or -1 with nobody on the track.
    // Under a caution that is the restart leader. The front of the train by where the cars are on the
    // road (the pace lap) could be a car just off pit road after a long repair, half a lap up the road: the real leader
    // went over the line with no green, and it waved on the back straight when the clock ran out (Texas, 2026-12-07).
    public static float GreenLeaderToLine(TrackBuilder track, float lap)
    {
        var restart = RaceStart.IsCaution ? CautionLineup.RestartLeader() : null;
        float at = RaceLeader.GreenLeaderAt(s_road.On(track, lap, false), restart != null,
                                            restart != null ? restart.GetInstanceID() : 0, lap);
        float line = track != null && track.track != null ? track.track.startFinishDistance : 0f;
        return at < 0f ? -1f : RaceLeader.ToLine(at, line, lap);
    }

    // Where the car the safety car is out to pick up is (m round the lap). False if it is not out on the track - and for
    // a car a human drives, anywhere on pit road is not.
    public static bool TryPickupLeader(Transform leader, TrackBuilder track, float lap, out float at)
    {
        at = 0f;
        return leader != null && RaceLeader.TryFind(s_road.On(track, lap, true), leader.GetInstanceID(), out at);
    }

    static readonly Road s_road = new Road();

    // The AI field, then the cars humans drive: a car is in one list or the other, never both (AIHandover).
    sealed class Road : RaceLeader.IRoad
    {
        TrackBuilder _track;
        float _lap;
        bool _humansOffPitRoad;

        public Road On(TrackBuilder track, float lap, bool humansOffPitRoad)
        {
            _track = track;
            _lap = lap;
            _humansOffPitRoad = humansOffPitRoad;
            return this;
        }

        public int Count => RaceField.Drivers.Count + RaceObstacles.All.Count;

        SplineDriver Driver(int i) => i < RaceField.Drivers.Count ? RaceField.Drivers[i] : null;
        PlayerVehicleController Human(int i) => i < RaceField.Drivers.Count ? null : RaceObstacles.All[i - RaceField.Drivers.Count];

        public int Id(int i)
        {
            var d = Driver(i);
            if (d != null) return d.transform.GetInstanceID();
            var p = Human(i);
            return p != null ? p.transform.GetInstanceID() : 0;
        }

        public bool OnTrack(int i)
        {
            if (i < RaceField.Drivers.Count)
            {
                var d = Driver(i);
                return d != null && !d.IsOnPit && d.isActiveAndEnabled
                       && d.qualifyingPosition != FormationOrder.SafetyCarGrid
                       && Mathf.Abs(d.TrackLength - _lap) <= 0.5f;
            }
            var p = Human(i);
            if (p == null || !p.isActiveAndEnabled || p.ObstacleTrack != _track) return false;
            return !_humansOffPitRoad || _track == null || !_track.IsOnPitSurface(p.transform.position);
        }

        public float At(int i)
        {
            var d = Driver(i);
            return d != null ? d.CentreDistanceOnTrack : Human(i).TrackDistance;
        }
    }
}
