using System.Collections.Generic;
using UnityEngine;

namespace Draftmaster.Sim
{
    // Who is leading. There are four answers, and which is right depends on why it is asked (Docs/AI-Cleanup.md):
    //
    //   * the RACE leader: first in the running order of the cars racing, as a caution comes out. The safety car's place
    //     on the road is worked out from it;
    //   * the PICKUP leader: the car the safety car crawls round waiting for, until it has it;
    //   * the RESTART leader: the car that will take the green, by the caution's restart order;
    //   * the GREEN leader: the car the green waves for. The restart leader under a caution; on the pace lap, or with no
    //     restart leader on the track, the car at the FRONT OF THE TRAIN on the road.
    //
    // They can be different cars, on purpose: the front of the train may be a car just off pit road, half a lap up from the
    // one the green is for. So ask here for the one meant, rather than working it out again. Ids are opaque ints (instance
    // ids in the game - negative ones are cars too), so this is testable without a scene.
    public static class RaceLeader
    {
        // The running order, first place first. Asked car by car and no further than it has to be: OnPitRoad costs a search
        // of the pit lane for a car a human drives.
        public interface IRunningOrder
        {
            int Count { get; }
            bool Running(int i);     // still there, and not stopped on the track
            bool OnPitRoad(int i);
            bool Caught(int i);      // stopped under this caution and not going again yet (CautionOrder.IsCaught)
        }

        // Cars on the circuit, in no order.
        public interface IRoad
        {
            int Count { get; }
            int Id(int i);
            bool OnTrack(int i);     // out on the track, to be measured along it
            float At(int i);         // metres round the lap (only for a car OnTrack)
        }

        // The race leader: its index in the running order, -1 with nobody running.
        public static int RaceLeaderIn(IRunningOrder order)
        {
            for (int i = 0; i < order.Count; i++)
                if (order.Running(i) && !order.OnPitRoad(i)) return i;
            return -1;
        }

        // The car the safety car is out to pick up: its index in the running order - under a caution, the restart order - or
        // -1. The race leader's rule, and not a car caught up in the crash either. It is not the restart leader's, which goes
        // by the restart queue alone: a car CautionWatch has flagged as stopped may be rolling too fast to be out of the
        // queue, and the safety car must not wait for it.
        public static int PickupLeaderIn(IRunningOrder order)
        {
            for (int i = 0; i < order.Count; i++)
                if (order.Running(i) && !order.Caught(i) && !order.OnPitRoad(i)) return i;
            return -1;
        }

        // The restart leader: the first car in the two-wide line-up, or in the restart queue before the field doubles up.
        // The line-up and not the queue from then on: a car that joins at the head of the queue late (off pit road, or going
        // again) has the last slot. Never a car on pit road or stopped on the track, as neither is in the queue.
        public static bool RestartLeaderIn(IReadOnlyList<int> queue, RestartSlots slots, out int id)
        {
            id = 0;
            int lead = int.MaxValue;
            for (int i = 0; i < queue.Count; i++)
            {
                int slot = slots.Latched ? slots.SlotOf(queue[i]) : i;
                if (slot < 0 || slot >= lead) continue;
                lead = slot;
                id = queue[i];
            }
            return lead != int.MaxValue;
        }

        // Where the car the green waves for is (m round the lap): the restart leader, if there is one and it is out on the
        // track, else the front of the train. -1 with nobody on the track.
        public static float GreenLeaderAt(IRoad road, bool hasRestartLeader, int restartLeader, float lap) =>
            hasRestartLeader && TryFind(road, restartLeader, out float at) ? at : FrontOfTrain(road, lap);

        // Where one car is (m round the lap). False if it is not out on the track.
        public static bool TryFind(IRoad road, int id, out float at)
        {
            for (int i = 0; i < road.Count; i++)
            {
                if (road.Id(i) != id || !road.OnTrack(i)) continue;
                at = road.At(i);
                return true;
            }
            at = 0f;
            return false;
        }

        static readonly List<float> s_train = new List<float>();
        static float FrontOfTrain(IRoad road, float lap)
        {
            s_train.Clear();
            for (int i = 0; i < road.Count; i++)
                if (road.OnTrack(i)) s_train.Add(road.At(i));
            return FrontOfTrain(s_train, lap);
        }

        // The front of a train of cars on a lap of length `lap`: the car with the widest stretch of empty track ahead
        // of it. The field is one train, so that stretch is the road between its front and its back, wherever the
        // start/finish line happens to cut it. Sorts `distances`. -1 when it is empty.
        public static float FrontOfTrain(List<float> distances, float lap)
        {
            int n = distances.Count;
            if (n == 0 || lap <= 0f) return -1f;
            for (int i = 0; i < n; i++) distances[i] = Mathf.Repeat(distances[i], lap);
            distances.Sort();
            int best = n - 1;
            float widest = distances[0] + lap - distances[n - 1];
            for (int i = 0; i < n - 1; i++)
            {
                float gap = distances[i + 1] - distances[i];
                if (gap > widest) { widest = gap; best = i; }
            }
            return distances[best];
        }

        // A leader's road (m) to its next pass of the start/finish line.
        public static float ToLine(float leaderAt, float startFinish, float lap) => Mathf.Repeat(startFinish - leaderAt, lap);

        // Whether the pickup leader is no more than `metres` behind the safety car, and how far back it is.
        public static bool BehindSafetyCar(float safetyCarAt, float leaderAt, float lap, float metres, out float behind)
        {
            behind = Mathf.Repeat(safetyCarAt - leaderAt, lap);
            return behind > 0f && behind <= metres;
        }

        // Level with the safety car, for moving across in front of the leader: this far (m) back is still alongside.
        const float AlongsideBackM = 8f;

        // Whether another car stops the safety car moving up in front of the leader, `leaderBehind` metres back: one `gap`
        // metres ahead of it (negative = behind) that is alongside or within `sideClearM` ahead, or one between it and the
        // leader that is still coming by, `passingMph` faster than it or more.
        public static bool BlocksPickup(float gap, float mph, float leaderBehind, float safetyCarMph, float sideClearM, float passingMph)
        {
            if (gap > -AlongsideBackM && gap < sideClearM) return true;
            return gap <= -AlongsideBackM && gap > -leaderBehind && mph > safetyCarMph + passingMph;
        }
    }
}
