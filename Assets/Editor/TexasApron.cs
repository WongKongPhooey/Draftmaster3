using System.Collections.Generic;
using System.IO;
using Draftmaster.Tracks;
using UnityEditor;
using UnityEngine;

// Texas (FortWorth) gets an apron like Daytona's: a paved strip below a double yellow line along the bottom of the
// track. Unlike Daytona's, it is carved out of the existing racing surface rather than added beside it, so the
// outside edge and the outside wall do not move and the paved band is as wide as it was.
//
// Texas's road is hand-shaped and symmetric about its centreline, so taking ApronMetres off the inside means
// narrowing every segment by ApronMetres and moving the centreline ApronMetres/2 outward:
//   - every Turn gets longer by angle x shift (its radius grows by the shift); straights are unchanged;
//   - the start point moves the shift to the right of travel;
//   - the drawn racing-line points keep their place on the ground (offsets drop by the shift) and any that would
//     now sit on the apron are pulled up to SplineDriver.RoadEdgeMargin above the yellow line;
//   - pit road stays exactly where it was: the entry/exit offsets keep their angle round the longer turns and
//     pitStartLateralOffset puts the pit lane's start back on the old centreline;
//   - the infield wall keeps its place (its offset from the new, further-out edge grows by ApronMetres), and the
//     wall gaps in the turns keep their angle;
//   - the trained racing line (Resources/RacingLines/FortWorth.json, with its anchor-pinned side lines) is
//     remapped onto the longer lap the same way, and pulled off the apron with a smoothed clamp.
// Then the apron strip (tarmac run-off for the physics) and the double yellow / white line go in through Daytona's
// own helpers, and the road and environment are rebuilt.
//
// One-shot: it refuses to run on a package whose environment already has an apron strip. Writes
// Temp/texas_apron_result.txt, including how far the outside edge and pit road moved (should be ~0).
public static class TexasApron
{
    public const float ApronMetres = 3.5f;
    const string TrackId = "FortWorth";
    const string PackagePath = "Assets/Resources/TrackPackages/FortWorth.prefab";
    const string TrainedLinePath = "Assets/Resources/RacingLines/FortWorth.json";
    const string ResultPath = "Temp/texas_apron_result.txt";
    const string ApronLabel = "Apron";
    // The trained line's clamp is spread over this many grid samples either side, so it bends onto the yellow line
    // instead of kinking there.
    const int ClampSmoothSamples = 15;

    [MenuItem("Draftmaster/Tracks/Texas/Carve Apron From Track Width")]
    public static void CarveMenu()
    {
        string summary = Carve();
        Debug.Log($"[TexasApron] {summary}");
        Directory.CreateDirectory("Temp");
        File.WriteAllText(ResultPath, summary);
    }

    public static string Carve()
    {
        if (!File.Exists(PackagePath)) return $"no package at {PackagePath}";
        var contents = PrefabUtility.LoadPrefabContents(PackagePath);
        try
        {
            var package = contents.GetComponent<TrackPackage>();
            var builder = package != null ? package.Builder : null;
            var envBuilder = contents.GetComponentInChildren<TrackEnvironmentBuilder>(true);
            if (builder == null || builder.track == null || envBuilder == null || envBuilder.environment == null)
                return "FortWorth package has no TrackBuilder/geometry/environment - left alone.";
            var track = builder.track;
            var env = envBuilder.environment;
            if (env.strips != null)
                foreach (var s in env.strips)
                    if (s.label == ApronLabel) return "FortWorth already has an apron - left alone (one-shot).";

            var notes = new List<string>();
            float shift = ApronMetres * 0.5f;
            var segs = track.segments;
            int n = segs.Length;

            // ---- before: what must not move
            var oldSamples = builder.SampleCenterline();
            float oldLap = oldSamples[oldSamples.Count - 1].distance;
            var oldPit = builder.SamplePitCenterline();
            var oldStarts = SegmentStarts(segs);
            var oldLengths = new float[n];
            for (int i = 0; i < n; i++) oldLengths[i] = segs[i].length;

            // ---- geometry
            float margin = SplineDriver.RoadEdgeMargin;
            int clamped = 0;
            var newWidth = new float[n];
            for (int i = 0; i < n; i++)
                newWidth[i] = (segs[i].width > 0f ? segs[i].width : track.defaultWidth) - ApronMetres;
            for (int i = 0; i < n; i++)
            {
                var seg = segs[i];
                if (seg.type == TrackInfoV2.SegmentType.Turn && !Mathf.Approximately(seg.angle, 0f))
                    seg.length += seg.angle * Mathf.Deg2Rad * shift;   // radius + shift on a left turn, - on a right
                seg.width = newWidth[i];
                float wPrev = newWidth[(i - 1 + n) % n], wNext = newWidth[(i + 1) % n];
                float entryLimit = -Mathf.Min(wPrev, newWidth[i]) * 0.5f + margin;
                float apexLimit = -newWidth[i] * 0.5f + margin;
                float exitLimit = -Mathf.Min(newWidth[i], wNext) * 0.5f + margin;
                var r = seg.racingLine;
                r.idealEntry = Move(r.idealEntry, shift, entryLimit, ref clamped);
                r.idealApex = Move(r.idealApex, shift, apexLimit, ref clamped);
                r.idealExit = Move(r.idealExit, shift, exitLimit, ref clamped);
                r.leftEntry = Move(r.leftEntry, shift, entryLimit, ref clamped);
                r.leftApex = Move(r.leftApex, shift, apexLimit, ref clamped);
                r.leftExit = Move(r.leftExit, shift, exitLimit, ref clamped);
                r.rightEntry = Move(r.rightEntry, shift, entryLimit, ref clamped);
                r.rightApex = Move(r.rightApex, shift, apexLimit, ref clamped);
                r.rightExit = Move(r.rightExit, shift, exitLimit, ref clamped);
                seg.racingLine = r;
                segs[i] = seg;
            }
            track.segments = segs;
            track.defaultWidth -= ApronMetres;
            float h = track.startHeading * Mathf.Deg2Rad;
            track.startPosition += new Vector2(Mathf.Sin(h), -Mathf.Cos(h)) * shift;   // right of travel = outward

            // Pit road: entry/exit nodes keep their angle round the (now longer) turns; the pit lane starts back on
            // the old centreline.
            track.pitEntryOffset = KeepAngle(track.pitEntryOffset, track.pitEntrySegmentIndex, oldLengths, segs);
            track.pitExitOffset = KeepAngle(track.pitExitOffset, track.pitExitSegmentIndex, oldLengths, segs);
            track.pitStartLateralOffset -= shift;
            track.RebakePitDistances();
            EditorUtility.SetDirty(track);
            notes.Add($"road {ApronMetres} m narrower, centreline {shift} m outward, lap {oldLap:0.0} -> (see below); " +
                      $"{clamped} drawn racing-line points pulled off the apron");

            // ---- environment: the infield wall stays put, gaps keep their angle, apron + paint
            env.outerEdgeOffset += ApronMetres;
            if (env.barrierOffsets != null)
                for (int i = 0; i < env.barrierOffsets.Length; i++) env.barrierOffsets[i].outerOffset += ApronMetres;
            if (env.barrierGaps != null)
                for (int i = 0; i < env.barrierGaps.Length; i++)
                {
                    var g = env.barrierGaps[i];
                    if (g.segmentIndex < 0 || g.segmentIndex >= n || oldLengths[g.segmentIndex] <= 0f) continue;
                    float k = segs[g.segmentIndex].length / oldLengths[g.segmentIndex];
                    g.startDistance *= k;
                    g.endDistance *= k;
                    env.barrierGaps[i] = g;
                }
            notes.Add($"infield wall {env.outerEdgeOffset - ApronMetres} -> {env.outerEdgeOffset} m off the edge (same place), " +
                      $"{env.barrierGaps?.Length ?? 0} wall gaps rescaled");
            DaytonaPackageAuthoring.EnsureApron(env, track, builder, notes, ApronMetres);
            var strips = new List<TrackEnvironment.Strip>(env.strips ?? new TrackEnvironment.Strip[0]);
            notes.Add(DaytonaTrackMarkings.AddApronLines(strips, track, ApronMetres));
            env.strips = strips.ToArray();
            EditorUtility.SetDirty(env);
            AssetDatabase.SaveAssets();

            for (int i = envBuilder.transform.childCount - 1; i >= 0; i--)
                Object.DestroyImmediate(envBuilder.transform.GetChild(i).gameObject, true);
            envBuilder.Build();
            builder.Build();

            // ---- after: check
            var newSamples = builder.SampleCenterline();
            float newLap = newSamples[newSamples.Count - 1].distance;
            var newStarts = SegmentStarts(segs);
            float MapToNew(float oldD) => MapDistance(oldD, oldStarts, oldLengths, newStarts, segs, oldLap, newLap);
            float worstOutside = 0f, worstYellow = 0f;
            for (int i = 0; i < oldSamples.Count; i += 5)
            {
                var o = oldSamples[i];
                var s = builder.SampleAt(MapToNew(o.distance), newSamples);
                Vector2 oldOut = o.position + o.normal * (o.width * 0.5f);
                Vector2 newOut = s.position + s.normal * (s.width * 0.5f);
                worstOutside = Mathf.Max(worstOutside, Vector2.Distance(oldOut, newOut));
                Vector2 oldIn = o.position - o.normal * (o.width * 0.5f);
                Vector2 newApron = s.position - s.normal * (s.width * 0.5f + ApronMetres);
                worstYellow = Mathf.Max(worstYellow, Vector2.Distance(oldIn, newApron));
            }
            var newPit = builder.SamplePitCenterline();
            float pitStart = newPit.Count > 0 && oldPit.Count > 0 ? Vector2.Distance(oldPit[0].position, newPit[0].position) : -1f;
            float pitEnd = newPit.Count > 0 && oldPit.Count > 0
                ? Vector2.Distance(oldPit[oldPit.Count - 1].position, newPit[newPit.Count - 1].position) : -1f;
            notes.Add($"lap {oldLap:0.00} -> {newLap:0.00} m; outside edge moved at most {worstOutside:0.000} m, " +
                      $"apron's grass edge vs old infield edge at most {worstYellow:0.000} m; pit road start moved {pitStart:0.000} m, end {pitEnd:0.000} m");

            // ---- trained racing line
            notes.Add(RemapTrainedLine(builder, newSamples, oldLap, newLap, shift, margin, MapToNew));

            PrefabUtility.SaveAsPrefabAsset(contents, PackagePath);
            return "FortWorth apron carved:\n  " + string.Join("\n  ", notes);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(contents);
        }
    }

    // A drawn lateral point kept where it is on the ground (the centreline moved `shift` to the right) and off the apron.
    static float Move(float v, float shift, float limit, ref int clamped)
    {
        v -= shift;
        if (v < limit) { clamped++; return limit; }
        return v;
    }

    // An offset back from a segment's end (or forward, if positive), rescaled so it lands at the same angle round a
    // turn that has grown. Offsets that reach past the segment are left alone.
    static float KeepAngle(float offset, int index, float[] oldLengths, TrackInfoV2.TrackSegment[] segs)
    {
        if (index < 0 || index >= segs.Length || oldLengths[index] <= 0f) return offset;
        if (offset > 0f || -offset > oldLengths[index]) return offset;
        return offset * segs[index].length / oldLengths[index];
    }

    static float[] SegmentStarts(TrackInfoV2.TrackSegment[] segs)
    {
        var starts = new float[segs.Length];
        float d = 0f;
        for (int i = 0; i < segs.Length; i++) { starts[i] = d; d += segs[i].length; }
        return starts;
    }

    // Old lap distance -> new: the same fraction of the same segment. Past the last segment (the seam closure) the
    // remainder maps linearly onto the new remainder.
    static float MapDistance(float oldD, float[] oldStarts, float[] oldLengths, float[] newStarts,
                             TrackInfoV2.TrackSegment[] segs, float oldLap, float newLap)
    {
        oldD = Mathf.Repeat(oldD, oldLap);
        int n = segs.Length;
        for (int i = 0; i < n; i++)
            if (oldD <= oldStarts[i] + oldLengths[i])
                return newStarts[i] + (oldLengths[i] > 0f ? (oldD - oldStarts[i]) / oldLengths[i] * segs[i].length : 0f);
        float oldEnd = oldStarts[n - 1] + oldLengths[n - 1], newEnd = newStarts[n - 1] + segs[n - 1].length;
        float oldRest = Mathf.Max(1e-4f, oldLap - oldEnd);
        return newEnd + (oldD - oldEnd) / oldRest * Mathf.Max(0f, newLap - newEnd);
    }

    static string RemapTrainedLine(TrackBuilder builder, List<TrackBuilder.Sample> newSamples, float oldLap, float newLap,
                                   float shift, float margin, System.Func<float, float> mapToNew)
    {
        if (!File.Exists(TrainedLinePath)) return "no trained line to remap";
        var line = JsonUtility.FromJson<TrainedRacingLine>(File.ReadAllText(TrainedLinePath));
        if (line == null || line.lateral == null || line.lateral.Length < 4) return "trained line unreadable - left alone";
        if (Mathf.Abs(line.trackLength - oldLap) > 2f)
            return $"trained line was for a {line.trackLength:0.0} m lap, not this {oldLap:0.0} m one - left alone";

        // Old grid distances, mapped onto the new lap: a monotonic sample set to resample from.
        int oldCount = line.lateral.Length;
        var mapped = new float[oldCount + 1];
        for (int i = 0; i < oldCount; i++) mapped[i] = mapToNew(i * line.spacing);
        mapped[oldCount] = newLap;   // closes the loop back onto sample 0
        float[] Shifted(float[] src)
        {
            var withEnd = new float[oldCount + 1];
            for (int i = 0; i < oldCount; i++) withEnd[i] = src[i] - shift;
            withEnd[oldCount] = src[0] - shift;
            return TrainedRacingLine.Resample(mapped, withEnd, newLap, line.spacing, out _);
        }

        var lateral = Shifted(line.lateral);
        int count = lateral.Length;
        var limit = new float[count];
        for (int i = 0; i < count; i++)
            limit[i] = -builder.SampleAt(i * line.spacing, newSamples).width * 0.5f + margin;

        int touched = 0;
        float[] OffApron(float[] lat)
        {
            var delta = new float[count];
            for (int i = 0; i < count; i++) delta[i] = Mathf.Max(0f, limit[i] - lat[i]);
            // Moving max then moving mean over the same radius: never less than the raw push anywhere, and smooth.
            var widened = new float[count];
            for (int i = 0; i < count; i++)
            {
                float m = 0f;
                for (int k = -ClampSmoothSamples; k <= ClampSmoothSamples; k++) m = Mathf.Max(m, delta[(i + k + count) % count]);
                widened[i] = m;
            }
            var result = new float[count];
            for (int i = 0; i < count; i++)
            {
                float sum = 0f;
                for (int k = -ClampSmoothSamples; k <= ClampSmoothSamples; k++) sum += widened[(i + k + count) % count];
                float push = sum / (2 * ClampSmoothSamples + 1);
                if (push > 1e-4f) touched++;
                result[i] = lat[i] + push;
            }
            return result;
        }

        line.lateral = OffApron(lateral);
        int sideLines = 0;
        if (line.leftLateral != null && line.leftLateral.Length == oldCount) { line.leftLateral = OffApron(Shifted(line.leftLateral)); sideLines++; }
        else line.leftLateral = null;
        if (line.rightLateral != null && line.rightLateral.Length == oldCount) { line.rightLateral = OffApron(Shifted(line.rightLateral)); sideLines++; }
        else line.rightLateral = null;
        if (line.minLateral != null && line.minLateral.Length == oldCount) line.minLateral = Shifted(line.minLateral);
        else line.minLateral = null;
        if (line.maxLateral != null && line.maxLateral.Length == oldCount) line.maxLateral = Shifted(line.maxLateral);
        else line.maxLateral = null;
        line.trackLength = newLap;

        File.WriteAllText(TrainedLinePath, line.ToCompactJson());
        AssetDatabase.ImportAsset(TrainedLinePath);
        TrainedRacingLines.Invalidate();
        return $"trained line remapped onto the {newLap:0.0} m lap ({oldCount} -> {count} samples, ideal + {sideLines} side lines), " +
               $"{touched} samples eased off the apron";
    }
}
