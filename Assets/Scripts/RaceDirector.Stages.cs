using System.Collections.Generic;
using Draftmaster.Sim;
using UnityEngine;

// Stage racing (Draftmaster.Sim.StageRules): a third of the way in, stage 1 ends. The field races to the line as if it
// were the finish, the first eight score 8 points down to 1, and once the main group is over the line a caution comes
// out (FullCourseCaution reads StageCautionDue) so everybody can stop before the race goes on. A long race has two stage
// ends, at a quarter and half way. Points only on a road course, which has no full-course cautions to throw.
//
// The laps up to a stage end, and to the chequer, are the run-in (RunIn01): the AI races harder and stops looking after
// its engine (AIRacingBehaviour).
//
// A single race has them only at a fifth of the real distance or more, one stage end up to a third of it and two over
// that, and can switch them off (RaceLength).
//
// Not in Master Draft, which pays on the finish alone, nor in the tutorial, whose wreck is staged on lap two.
public partial class RaceDirector
{
    [Header("Stages")]
    [Tooltip("Split races of ten laps or more into stages (Draftmaster.Sim.StageRules).")]
    public bool stageRacing = true;
    [Tooltip("How long (s) the stage result stands in the caution prompt before it goes back to who to follow.")]
    public float stageNoteSeconds = 9f;

    const float RunInNoteSeconds = 5f;

    public struct StagePlace { public Transform tf; public string name; public int carNumber; public bool isPlayer; public int stage, position, points; }

    readonly List<StagePlace> _stagePlaces = new();       // every scoring place of every stage run so far
    readonly List<RacePositionTracker.Entry> _stageOver = new();   // across the line at the end of the stage being run, in order
    readonly HashSet<Transform> _stageCrossed = new();
    int _stagesDone;
    float _stageWonAt = -1f, _stageDoneAt = -1f, _runInAt = -1f;
    float _runIn01;
    bool _stageCautionDue, _stageCautionOut;

    bool StagesOn => stageRacing && !GameSession.IsMasterDraft && !TutorialRace.Active && RaceLength.StagesAllowed;
    int StageLaps => _scheduledLaps > 0 ? _scheduledLaps : raceLaps;
    // How many stages end before the race's last one: by the share of the real distance in a single race, else by the laps.
    int StageEnds => !StagesOn ? 0 : RaceLength.InForce ? RaceLengthRules.StageEnds(RaceLength.Percent) : StageRules.StageEnds(StageLaps);
    static bool StageCautions => TrackCatalog.TypeOf(TrackSelection.CurrentId) != Draftmaster.Data.TrackType.RoadCourse;

    // The lap the stage now being run ends on; 0 in the race's last stage, or a race without any.
    public int StageEndLap => StageRules.EndLap(StageLaps, _stagesDone + 1, StageEnds);

    // The stage a full tank is sized to (FuelPlan.StintLaps), 0 for none. A road course's stages end without a caution to
    // fill up under, so with a single stage end there the tank goes by the race.
    public int FuelStageLaps =>
        StageCautions || StageEnds > 1 ? StageRules.LongestStage(StageLaps, StageEnds) : 0;

    // Laps the leader has to go to the next stage caution; -1 with none to come.
    public float LapsToStageCaution =>
        StageCautions && StageEndLap > 0 && Progress01 >= 0f ? Mathf.Max(0f, StageEndLap - StageLaps * Progress01) : -1f;

    // The lap the last stage caution comes out on, 0 for a race with none: a tank filled there has to last to the finish.
    public int FinalStageFrom => StageCautions ? LastStageEndLap : 0;

    public IReadOnlyList<StagePlace> StagePlaces => _stagePlaces;

    static RaceDirector Live => Instance != null && Instance.isActiveAndEnabled ? Instance : null;

    // Stages finished and scored so far.
    public static int StagesDone => Live != null ? Live._stagesDone : 0;

    // This race has stages, and the one being run now: 1 or 2, 0 in the last run to the flag or a race without any.
    public static bool HasStages => Live != null && Live.StageEnds > 0;
    public static int CurrentStage => Live != null && Live.StageEndLap > 0 ? Live._stagesDone + 1 : 0;

    // The lap the race's last stage end comes on; 0 for a race without any.
    public int LastStageEndLap => StageRules.EndLap(StageLaps, StageEnds, StageEnds);

    // The main group has finished the stage and the caution should come out now.
    public static bool StageCautionDue => Live != null && Live._stageCautionDue;

    // The caution that is out came out for the end of a stage: nobody has wrecked.
    public static bool StageCaution => Live != null && Live._stageCautionOut && RaceStart.IsCaution;

    // 0..1 over the last laps of a stage or the race, under green: race as if there were no tomorrow.
    public static float RunIn01 => Live != null && RaceStart.IsGreen ? Live._runIn01 : 0f;

    // How the stage came out, for the caution prompt; null once it has been up long enough.
    public static string StageNote
    {
        get
        {
            var d = Live;
            if (d == null || !StageCaution || Time.time - d._stageDoneAt > d.stageNoteSeconds) return null;
            string won = null;
            foreach (var p in d._stagePlaces)
            {
                if (p.stage != d._stagesDone) continue;
                if (p.isPlayer) return $"You finished it P{p.position}: {p.points} point{(p.points == 1 ? "" : "s")}";
                if (p.position == 1) won = $"Won by car #{p.carNumber}";
            }
            return won;
        }
    }

    // FullCourseCaution has put the stage caution out.
    public static void StageCautionOut()
    {
        if (Live == null) return;
        Live._stageCautionDue = false;
        Live._stageCautionOut = true;
        Debug.Log($"[Stage] caution for the end of stage {Live._stagesDone}");
    }

    public int StagePointsOf(Transform car)
    {
        int total = 0;
        if (car != null) foreach (var p in _stagePlaces) if (p.tf == car) total += p.points;
        return total;
    }

    void StartStages()
    {
        _stagePlaces.Clear();
        ClearStage();
        _stagesDone = 0;
        _stageDoneAt = _runInAt = -1f;
        _runIn01 = 0f;
        _stageCautionDue = _stageCautionOut = false;
    }

    void ClearStage()
    {
        _stageOver.Clear();
        _stageCrossed.Clear();
        _stageWonAt = -1f;
    }

    void UpdateStages(RacePositionTracker rt)
    {
        if (RaceStart.IsCaution) _stageCautionDue = false;   // a wreck beat it to the flag: one caution does for both
        else _stageCautionOut = false;

        int end = StageEndLap;
        if (end > 0) StepStageFinish(rt, end);

        end = StageEndLap;
        float was = _runIn01;
        _runIn01 = TryLeaderLaps(rt, out float leaderLaps) ? StageRules.RunIn01(leaderLaps, end > 0 ? end : raceLaps) : 0f;
        if (_runIn01 > 0f && was <= 0f) _runInAt = Time.time;
    }

    // Take the cars over the line in the order they cross it, and close the stage once the main group is home.
    void StepStageFinish(RacePositionTracker rt, int end)
    {
        float nextGap = float.PositiveInfinity;
        for (int i = 0; i < rt.Order.Count; i++)
        {
            var e = rt.Order[i];
            if (e == null || e.tf == null || _stageCrossed.Contains(e.tf)) continue;
            int laps = RacingLaps(e);
            if (laps >= end)
            {
                if (_stageOver.Count == 0) _stageWonAt = Time.time;
                _stageCrossed.Add(e.tf);
                _stageOver.Add(e);
            }
            else if (laps == end - 1 && !AIRetirement.IsOutOfRace(e.tf) && !PitRoad.IsOn(e.spline, rt.track, e.tf.position))
                nextGap = Mathf.Min(nextGap, (e.lap + 1) * rt.TrackLength - e.progress);
        }
        if (!StageRules.GroupHome(_stageOver.Count, nextGap, _stageWonAt >= 0f ? Time.time - _stageWonAt : 0f)) return;

        // Strung out, and the flag comes out with places still to settle: the running order settles them.
        for (int i = 0; i < rt.Order.Count && _stageOver.Count < StageRules.PlacesPaid; i++)
        {
            var e = rt.Order[i];
            if (e != null && e.tf != null && !AIRetirement.IsOutOfRace(e.tf) && _stageCrossed.Add(e.tf)) _stageOver.Add(e);
        }

        _stagesDone++;
        _stageDoneAt = Time.time;
        var log = new System.Text.StringBuilder($"[Stage] end of stage {_stagesDone} on lap {end} of {StageLaps}, {_stageOver.Count} cars over the line:");
        for (int i = 0; i < _stageOver.Count && i < StageRules.PlacesPaid; i++)
        {
            var e = _stageOver[i];
            int points = StageRules.Points(i + 1);
            _stagePlaces.Add(new StagePlace { tf = e.tf, name = e.name, carNumber = e.carNumber, isPlayer = e.isPlayer,
                                              stage = _stagesDone, position = i + 1, points = points });
            log.Append($" #{e.carNumber} {points}");
        }
        Debug.Log(log.ToString());
        ClearStage();
        _stageCautionDue = StageCautions && !RaceStart.IsCaution;
    }

    // "Stage 1 - 2 laps to go", as the run-in starts.
    void DrawRunInNote()
    {
        if (_runInAt < 0f || Time.time - _runInAt > RunInNoteSeconds || !RaceStart.IsGreen || RacePauseMenu.IsPaused) return;
        string what = StageEndLap > 0 ? $"Stage {_stagesDone + 1}" : _stagesDone > 0 ? "Final stage" : "Race";
        RacePromptBox.Draw(what, PixelGUI.Gold, $"{Mathf.RoundToInt(StageRules.RunInLaps)} laps to go", null);
    }
}
