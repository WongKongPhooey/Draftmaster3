using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Draftmaster.Tracks
{
    // The line RacingLineTrainer settled on, in a form the game can read back.
    //
    // Stored as JSON text rather than a ScriptableObject on purpose: it is generated output, so it wants to
    // diff in a pull request, and it wants to be regenerable without touching a binary asset. One file per
    // track at Assets/Resources/RacingLines/<trackId>.json.
    //
    // The lateral samples are resampled to an even spacing along the lap, so reading one back is an index and
    // a lerp instead of a search — SplineDriver asks for a few thousand of them every time it rebuilds.
    [Serializable]
    public class TrainedRacingLine
    {
        public const int CurrentVersion = 1;

        // Bumped whenever RacingLineTrainer's search changes, so the batch tool can tell a line that was
        // found by an older, weaker optimiser from one that is up to date. Separate from `version`, which is
        // the FILE format: an old file still reads fine, it has just had less practice.
        public const int CurrentTrainerVersion = 3;

        public int version = CurrentVersion;
        public string trackId;
        public string vehicle;
        public string trainedUtc;
        public int trainerVersion;

        public float trackLength;         // sampled centreline length the line was trained against (m)
        public float spacing;             // metres between stored lateral samples
        public float baselineLapTime;     // the authored line the very FIRST session started from (s)
        public float seedLapTime;         // what THIS session started from (s) — the previous line, on a refine
        public float trainedLapTime;      // what it got down to (s)
        public float lateralAccelMps2;    // the grip it was trained against
        public float drivenLength;        // length of the trained line itself (m)
        public int lapsSimulated;         // laps driven in this session
        public int totalLapsSimulated;    // laps driven across every session that went into this line
        public int refinePasses;          // sessions THIS trainer has run on top of its first one

        public float[] lateral;

        // Optional (anchor-pinned training): the leftmost and rightmost AI lines, trained the same way on the same
        // grid, each pinned through its authored entry / apex / exit points. The oval AI's inside and outside lanes
        // (TrackBuilder.TryGetOvalLanes) read these when they are present.
        public bool anchorPinned;
        public float[] leftLateral;
        public float[] rightLateral;
        public bool HasSideLines => lateral != null && leftLateral != null && rightLateral != null &&
                                    leftLateral.Length == lateral.Length && rightLateral.Length == lateral.Length;
        public float LeftAt(float distance) => GridAt(leftLateral, distance);
        public float RightAt(float distance) => GridAt(rightLateral, distance);

        // Optional: the legal corridor this line was taken in, per sample on the same grid (m, + right). A line
        // copied from the player's lap uses tarmac run-off where they did, which is legal (LapTimingManager
        // counts paved run-off and kerbs) but outside the painted road the AI is normally held inside. When
        // these are present, SplineDriver keeps the car inside THEM instead of the road. Empty on trained lines.
        public float[] minLateral;
        public float[] maxLateral;
        public bool HasCorridor => minLateral != null && maxLateral != null && lateral != null &&
                                   minLateral.Length == lateral.Length && maxLateral.Length == lateral.Length;

        // The corridor at a distance, as (min, max). Only valid when HasCorridor. The narrower of the two
        // neighbouring samples, so interpolating never widens it past what was probed.
        public Vector2 CorridorAt(float distance)
        {
            int n = lateral.Length;
            if (trackLength > 0f) distance = ((distance % trackLength) + trackLength) % trackLength;
            float f = distance / spacing;
            int i0 = Mathf.FloorToInt(f);
            i0 = ((i0 % n) + n) % n;
            int i1 = (i0 + 1) % n;
            return new Vector2(Mathf.Max(minLateral[i0], minLateral[i1]), Mathf.Min(maxLateral[i0], maxLateral[i1]));
        }

        // What the AI gained over the line it used to drive — measured from the authored ideal, not from
        // whatever the last session happened to start on, so it stays the cumulative number after a refine.
        public float Baseline => baselineLapTime > 0.01f ? baselineLapTime : seedLapTime;
        public float GainSeconds => Baseline - trainedLapTime;

        // Up to date AND still fits the road: what the batch tool skips.
        public bool IsCurrent(float sampledLength)
            => MatchesLength(sampledLength) && trainerVersion >= CurrentTrainerVersion;

        // Usable against a track of this sampled length? Geometry gets regenerated; a line trained against an
        // older shape of the road is worse than no line at all, so a length that has moved is a hard reject.
        public bool MatchesLength(float sampledLength)
        {
            if (lateral == null || lateral.Length < 4 || trackLength <= 1f || spacing <= 0.01f) return false;
            return Mathf.Abs(sampledLength - trackLength) <= Mathf.Max(2f, trackLength * 0.01f);
        }

        // Read the line back where the road is.
        //
        // Worth knowing what this costs, because it is not what it looks like. Corner speed comes from the
        // CURVATURE of the driven line at both ends — the trainer sets v = sqrt(r * a_lat) and so does
        // SplineDriver's speed profile — and curvature is a second derivative. A second derivative does not
        // care how CLOSE two curves are, it cares how SMOOTH they are. Resampling puts the line back within a
        // few centimetres of where training left it and can still cost real lap time, because the resampling
        // error is a ripple one grid step long and differentiating a ripple twice is not a small number.
        // Refining the grid does not help (the ripple gets shorter as fast as it gets shallower) and neither
        // does a smarter interpolant — what would fix it is estimating curvature over a window comfortably
        // wider than the grid, which is a change to how every car reads every line, trained or not.
        //
        // So the tool measures the line THROUGH THIS FUNCTION before writing it, quotes that lap time, and
        // keeps the previous line where the round trip cost more than the session found. See Docs/Tracks.md,
        // "What the storage grid costs".
        public float LateralAt(float distance) => GridAt(lateral, distance);

        float GridAt(float[] lateral, float distance)
        {
            if (lateral == null || lateral.Length == 0 || spacing <= 0.01f) return 0f;
            int n = lateral.Length;
            if (trackLength > 0f) distance = ((distance % trackLength) + trackLength) % trackLength;

            float f = distance / spacing;
            int i0 = Mathf.FloorToInt(f);
            float t = f - i0;
            i0 = ((i0 % n) + n) % n;
            int i1 = (i0 + 1) % n;
            return Mathf.Lerp(lateral[i0], lateral[i1], t);
        }

        // Resample an arbitrary (unevenly spaced) trained profile onto the even grid this stores.
        public static float[] Resample(float[] sampleDistance, float[] sampleLateral, float loopLength,
                                       float spacing, out int count)
        {
            count = 0;
            if (sampleDistance == null || sampleLateral == null || sampleDistance.Length < 2 ||
                sampleDistance.Length != sampleLateral.Length || loopLength <= 1f || spacing <= 0.01f)
                return new float[0];

            count = Mathf.Max(4, Mathf.CeilToInt(loopLength / spacing));
            var outLat = new float[count];
            int cursor = 0;
            int n = sampleDistance.Length;
            for (int i = 0; i < count; i++)
            {
                float d = i * spacing;
                while (cursor < n - 2 && sampleDistance[cursor + 1] < d) cursor++;
                int a = cursor, b = Mathf.Min(cursor + 1, n - 1);
                float da = sampleDistance[a], db = sampleDistance[b];
                float t = (db - da) > 1e-4f ? Mathf.Clamp01((d - da) / (db - da)) : 0f;
                outLat[i] = Mathf.Lerp(sampleLateral[a], sampleLateral[b], t);
            }
            return outLat;
        }

        // Generated numbers do not need seven significant figures, and the JSON is checked in.
        public void RoundForStorage()
        {
            Round(lateral);
            Round(leftLateral);
            Round(rightLateral);
        }

        static void Round(float[] values)
        {
            if (values == null) return;
            for (int i = 0; i < values.Length; i++)
            {
                float r = Mathf.Round(values[i] * 1000f) / 1000f;
                values[i] = Mathf.Abs(r) < 1e-6f ? 0f : r;   // and no "-0"
            }
        }

        // Written by hand rather than through JsonUtility because JsonUtility spells every float out to its
        // full round-trip precision: a millimetre of lateral offset arrives as 0.10999999940395355, and 39
        // tracks of that is a megabyte of noise in the repo. One line per track, three decimals, still plain
        // JSON — TrainedRacingLines reads it straight back with JsonUtility.FromJson.
        public string ToCompactJson()
        {
            var sb = new StringBuilder((lateral != null ? lateral.Length * 7 : 0) + 512);
            sb.Append('{');
            sb.Append("\"version\":").Append(version);
            Field(sb, "trackId", trackId);
            Field(sb, "vehicle", vehicle);
            Field(sb, "trainedUtc", trainedUtc);
            sb.Append(",\"trainerVersion\":").Append(trainerVersion);
            Field(sb, "trackLength", trackLength);
            Field(sb, "spacing", spacing);
            Field(sb, "baselineLapTime", baselineLapTime);
            Field(sb, "seedLapTime", seedLapTime);
            Field(sb, "trainedLapTime", trainedLapTime);
            Field(sb, "lateralAccelMps2", lateralAccelMps2);
            Field(sb, "drivenLength", drivenLength);
            sb.Append(",\"lapsSimulated\":").Append(lapsSimulated);
            sb.Append(",\"totalLapsSimulated\":").Append(totalLapsSimulated);
            sb.Append(",\"refinePasses\":").Append(refinePasses);
            Array(sb, "lateral", lateral);
            if (anchorPinned) sb.Append(",\"anchorPinned\":true");
            if (HasSideLines)
            {
                Array(sb, "leftLateral", leftLateral);
                Array(sb, "rightLateral", rightLateral);
            }
            if (HasCorridor)
            {
                Array(sb, "minLateral", minLateral);
                Array(sb, "maxLateral", maxLateral);
            }
            sb.Append('}');
            return sb.ToString();
        }

        static void Array(StringBuilder sb, string name, float[] values)
        {
            sb.Append(",\"").Append(name).Append("\":[");
            if (values != null)
                for (int i = 0; i < values.Length; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(values[i].ToString("0.###", CultureInfo.InvariantCulture));
                }
            sb.Append(']');
        }

        static void Field(StringBuilder sb, string name, string value)
            => sb.Append(",\"").Append(name).Append("\":\"")
                 .Append((value ?? string.Empty).Replace("\\", "\\\\").Replace("\"", "\\\"")).Append('"');

        static void Field(StringBuilder sb, string name, float value)
            => sb.Append(",\"").Append(name).Append("\":")
                 .Append(value.ToString("0.####", CultureInfo.InvariantCulture));
    }

    // Runtime lookup. Loads once per track id and caches the miss as well as the hit, so a track with no
    // trained line does not hit Resources on every rebuild.
    public static class TrainedRacingLines
    {
        public const string ResourceFolder = "RacingLines";

        static readonly Dictionary<string, TrainedRacingLine> _cache = new Dictionary<string, TrainedRacingLine>();

        public static TrainedRacingLine For(string trackId)
        {
            if (string.IsNullOrEmpty(trackId)) return null;
            if (_cache.TryGetValue(trackId, out var cached)) return cached;

            TrainedRacingLine line = null;
            var text = Resources.Load<TextAsset>(ResourceFolder + "/" + trackId);
            if (text != null && !string.IsNullOrEmpty(text.text))
            {
                try { line = JsonUtility.FromJson<TrainedRacingLine>(text.text); }
                catch (Exception e)
                {
                    Debug.LogWarning($"[TrainedRacingLines] '{trackId}' failed to parse: {e.Message}");
                    line = null;
                }
                if (line != null && (line.version > TrainedRacingLine.CurrentVersion || line.lateral == null || line.lateral.Length < 4))
                    line = null;
            }

            _cache[trackId] = line;
            return line;
        }

        // Editor tooling calls this after writing a line so the next rebuild picks up the new one.
        public static void Invalidate() => _cache.Clear();
    }
}
