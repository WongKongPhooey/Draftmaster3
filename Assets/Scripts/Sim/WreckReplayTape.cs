using System;
using System.Collections.Generic;

namespace Draftmaster.Sim
{
    // The rules behind the caution wreck replay (WreckReplayRecorder records, WreckReplayPlayer plays back,
    // BroadcastController shows it on TV while the caution runs).
    //
    // A replay is not a re-run of the physics - the car model is not deterministic, so the same inputs would not
    // give the same crash. It is a recording of what was drawn: every car's position and heading a few dozen times
    // a second, kept on a rolling tape, and the bodywork's shape each time it changed. Playing it back is moving
    // stand-in cars through those poses.
    //
    // Engine-free so the rules are tested without a scene.

    // One car at one moment.
    public struct ReplayPose
    {
        public float time;      // Time.time it was taken
        public float x, y;      // world position (m)
        public float angle;     // heading, degrees about z
        public bool visible;    // on screen: in the scene and drawn (a parked safety car, a retired car are not)

        public ReplayPose(float time, float x, float y, float angle, bool visible = true)
        {
            this.time = time;
            this.x = x;
            this.y = y;
            this.angle = angle;
            this.visible = visible;
        }
    }

    // A contact hard enough to be part of a wreck: which car (an index the caller chose) and how hard.
    public struct ReplayHit
    {
        public float time;
        public int car;
        public float closingMps;

        public ReplayHit(float time, int car, float closingMps)
        {
            this.time = time;
            this.car = car;
            this.closingMps = closingMps;
        }
    }

    // One car's recent motion: a ring of poses, the oldest dropped as new ones come in.
    public sealed class ReplayTape
    {
        readonly ReplayPose[] _ring;
        int _head;    // where the next pose goes
        int _count;

        public ReplayTape(int capacity)
        {
            _ring = new ReplayPose[Math.Max(2, capacity)];
        }

        public int Count => _count;
        public int Capacity => _ring.Length;
        public float OldestTime => _count > 0 ? this[0].time : float.NaN;
        public float NewestTime => _count > 0 ? this[_count - 1].time : float.NaN;

        // Oldest first.
        public ReplayPose this[int i] => _ring[(_head - _count + i + _ring.Length * 2) % _ring.Length];

        // A pose no later than the newest is ignored: the tape only runs forward.
        public void Add(ReplayPose pose)
        {
            if (_count > 0 && pose.time <= NewestTime) return;
            _ring[_head] = pose;
            _head = (_head + 1) % _ring.Length;
            if (_count < _ring.Length) _count++;
        }

        public void Clear()
        {
            _head = 0;
            _count = 0;
        }

        // The poses from `start` to `end`, plus the one either side of the window, so a playhead anywhere inside it
        // has something to interpolate from and to. Empty when the tape has nothing near the window.
        public ReplayPose[] Slice(float start, float end)
        {
            int first = -1, last = -1;
            for (int i = 0; i < _count; i++)
            {
                float t = this[i].time;
                if (t <= start) first = i;           // the last one at or before the start
                if (t >= end) { last = i; break; }   // the first one at or after the end
            }
            if (first < 0) first = 0;
            if (last < 0) last = _count - 1;
            if (_count == 0 || this[first].time > end || this[last].time < start) return Array.Empty<ReplayPose>();
            var poses = new ReplayPose[last - first + 1];
            for (int i = 0; i < poses.Length; i++) poses[i] = this[first + i];
            return poses;
        }
    }

    // Step-wise values on a timeline - a car's bodywork, which changes in jumps when it is hit, not smoothly.
    public sealed class ReplayKeys<T>
    {
        readonly List<float> _times = new();
        readonly List<T> _values = new();

        public int Count => _times.Count;
        public float TimeAt(int i) => _times[i];
        public T ValueAt(int i) => _values[i];

        // A key no later than the newest replaces it: one shape per moment.
        public void Add(float time, T value)
        {
            int n = _times.Count;
            if (n > 0 && time <= _times[n - 1])
            {
                _values[n - 1] = value;
                return;
            }
            _times.Add(time);
            _values.Add(value);
        }

        // What it was at `time`: the latest key at or before it. Before the first key, the first (the earliest known
        // is the best guess). Default when empty.
        public T At(float time)
        {
            int n = _times.Count;
            if (n == 0) return default;
            if (time < _times[0]) return _values[0];
            int lo = 0, hi = n - 1;
            while (lo < hi)
            {
                int mid = (lo + hi + 1) >> 1;
                if (_times[mid] <= time) lo = mid; else hi = mid - 1;
            }
            return _values[lo];
        }

        // Drop every key before `time` except the latest of them: it is still what the value was at `time`.
        public void PruneBefore(float time)
        {
            int keepFrom = 0;
            for (int i = 0; i < _times.Count; i++)
                if (_times[i] <= time) keepFrom = i;
            if (keepFrom <= 0) return;
            _times.RemoveRange(0, keepFrom);
            _values.RemoveRange(0, keepFrom);
        }

        // The keys that matter from `start` to `end`: the one in force at the start, and every change up to the end.
        public ReplayKeys<T> Slice(float start, float end)
        {
            var slice = new ReplayKeys<T>();
            int n = _times.Count;
            if (n == 0) return slice;
            int from = 0;
            for (int i = 0; i < n; i++)
                if (_times[i] <= start) from = i;
            for (int i = from; i < n && _times[i] <= end; i++) slice.Add(_times[i], _values[i]);
            if (slice.Count == 0) slice.Add(_times[from], _values[from]);   // every key is after the end
            return slice;
        }
    }

    public static class ReplayMotion
    {
        // Further than this (m) between two poses is a tow or a retirement moving the car, not driving: the stand-in
        // jumps rather than sliding across the infield.
        public const float TeleportMetres = 15f;

        // Where the car was at `time`, between the recorded poses either side of it. Before the first or after the last,
        // held there. A pose that is not visible hides the car until the next visible one.
        public static ReplayPose Sample(ReplayPose[] poses, float time)
        {
            if (poses == null || poses.Length == 0) return new ReplayPose(time, 0f, 0f, 0f, false);
            if (time <= poses[0].time) return WithTime(poses[0], time);
            int n = poses.Length;
            if (time >= poses[n - 1].time) return WithTime(poses[n - 1], time);

            int lo = 0, hi = n - 1;   // poses[lo].time <= time < poses[hi].time
            while (hi - lo > 1)
            {
                int mid = (lo + hi) >> 1;
                if (poses[mid].time <= time) lo = mid; else hi = mid;
            }
            var a = poses[lo];
            var b = poses[hi];
            float span = b.time - a.time;
            float f = span > 0f ? (time - a.time) / span : 0f;

            if (!a.visible || !b.visible) return WithTime(f < 1f ? a : b, time);
            float dx = b.x - a.x, dy = b.y - a.y;
            if (dx * dx + dy * dy > TeleportMetres * TeleportMetres) return WithTime(f < 0.5f ? a : b, time);

            return new ReplayPose(time, a.x + dx * f, a.y + dy * f, LerpAngle(a.angle, b.angle, f), true);
        }

        // From a to b the short way round, in degrees.
        public static float LerpAngle(float a, float b, float f)
        {
            float d = (b - a) % 360f;
            if (d > 180f) d -= 360f;
            else if (d < -180f) d += 360f;
            return a + d * f;
        }

        static ReplayPose WithTime(ReplayPose p, float time)
        {
            p.time = time;
            return p;
        }
    }

    // Which stretch of tape is the wreck that brought the caution out.
    public static class ReplayWindow
    {
        public struct Settings
        {
            public float leadInSeconds;     // shown before the first hit: the cars racing into it
            public float aftermathSeconds;  // shown after the flag: the cars coming to rest
            public float lookBackSeconds;   // a hit this long before the flag is too old to be this caution's
            public float chainGapSeconds;   // hits this close together are one wreck
            public float noHitSeconds;      // a caution with no hits (a car stopped on the track): this long before the flag
            public float maxSeconds;        // never longer than this; the end is kept, the start is cut

            public static Settings Default => new Settings
            {
                leadInSeconds = 3f,
                aftermathSeconds = 5f,
                lookBackSeconds = 15f,
                chainGapSeconds = 4f,
                noHitSeconds = 6f,
                maxSeconds = 20f,
            };
        }

        // The clip for a caution flown at `flagTime`, cut from a tape that runs `tapeStart`..`tapeEnd`. `focus` is the
        // car of the first hit in the wreck (who started it - who the camera follows), -1 when there were no hits.
        // False when the tape has too little of it to show.
        public static bool Choose(float flagTime, IReadOnlyList<ReplayHit> hits, float tapeStart, float tapeEnd,
                                  Settings s, out float start, out float end, out int focus)
        {
            focus = -1;
            end = Math.Min(flagTime + s.aftermathSeconds, tapeEnd);

            // The last hit at or before the flag, then back through every hit chained to it: the wreck.
            int last = -1;
            if (hits != null)
                for (int i = 0; i < hits.Count; i++)
                {
                    float t = hits[i].time;
                    if (t > flagTime || t < flagTime - s.lookBackSeconds) continue;
                    if (last < 0 || t >= hits[last].time) last = i;
                }

            if (last < 0)
            {
                start = flagTime - s.noHitSeconds;
            }
            else
            {
                float first = hits[last].time;
                focus = hits[last].car;
                bool grew = true;
                while (grew)
                {
                    grew = false;
                    for (int i = 0; i < hits.Count; i++)
                    {
                        float t = hits[i].time;
                        if (t < first && t >= first - s.chainGapSeconds && t >= flagTime - s.lookBackSeconds)
                        {
                            first = t;
                            focus = hits[i].car;
                            grew = true;
                        }
                    }
                }
                start = first - s.leadInSeconds;
            }

            if (end - start > s.maxSeconds) start = end - s.maxSeconds;
            if (start < tapeStart) start = tapeStart;
            return end - start >= 1f;
        }
    }

    // What a broadcast shows in place of its usual round of the cars: the wreck that brought a caution out, or a team-mate's
    // retirement (Josh, 2027-01-01). The caution's wreck always comes first; a retirement is for when there is none, which
    // on a road course is most of the time.
    public static class ReplayOnAir
    {
        public enum Kind { None, Caution, Retirement }

        public static Kind Pick(bool underCaution, bool cautionClip, bool retirementClip)
            => underCaution && cautionClip ? Kind.Caution : retirementClip ? Kind.Retirement : Kind.None;

        // A retirement's time on air is up (`offered` false): the pass on screen when it ran out is still seen to its end.
        public static bool KeepPlaying(bool offered, int pass, int passWhenLastOffered)
            => offered || pass == passWhenLastOffered;

        // The hits that involve any of `cars`, whichever side of the contact they were on: `hits` holds the car that ran into
        // something, `taken` the car that was run into.
        public static List<ReplayHit> Involving(IReadOnlyList<ReplayHit> hits, IReadOnlyList<ReplayHit> taken, ICollection<int> cars)
        {
            var mine = new List<ReplayHit>();
            for (int i = 0; hits != null && i < hits.Count; i++) if (cars.Contains(hits[i].car)) mine.Add(hits[i]);
            for (int i = 0; taken != null && i < taken.Count; i++) if (cars.Contains(taken[i].car)) mine.Add(taken[i]);
            return mine;
        }
    }

    // Who a caution replay follows, pass by pass: the car that started the wreck, then up to `others` more of the cars in
    // it, the worst hit first, then round to the start again (Josh, 2026-12-21).
    public static class ReplayCast
    {
        // A car in the clip: an index the caller chose, the damage it took over the clip (0..1) and its hardest hit (m/s).
        public struct Involved
        {
            public int car;
            public float damage;
            public float impactMps;

            public Involved(int car, float damage, float impactMps)
            {
                this.car = car;
                this.damage = damage;
                this.impactMps = impactMps;
            }
        }

        // A hit this hard (m/s closing) ranks with a car wrecked outright (damage 1).
        public const float ImpactForFullDamage = 40f;

        // How badly the wreck treated a car: damage taken, plus its hardest hit on the same scale.
        public static float Score(Involved c) => Math.Max(0f, c.damage) + Math.Max(0f, c.impactMps) / ImpactForFullDamage;

        // The order the passes follow: `lead` first (none when below 0), then the `others` worst-hit of `involved`, worst
        // first. A car with no damage and no hit was not in it. Ties keep the order given.
        public static List<int> Order(int lead, IReadOnlyList<Involved> involved, int others = 3)
        {
            var cast = new List<int>();
            if (lead >= 0) cast.Add(lead);
            if (involved == null || others <= 0) return cast;
            var ranked = new List<Involved>();
            for (int i = 0; i < involved.Count; i++)
            {
                var c = involved[i];
                if (c.car == lead || Score(c) <= 0f) continue;
                bool dup = false;
                for (int j = 0; j < ranked.Count; j++) if (ranked[j].car == c.car) { dup = true; break; }
                if (!dup) ranked.Add(c);
            }
            // Stable: insertion sort by score, worst first.
            for (int i = 1; i < ranked.Count; i++)
            {
                var x = ranked[i];
                int j = i - 1;
                while (j >= 0 && Score(ranked[j]) < Score(x)) { ranked[j + 1] = ranked[j]; j--; }
                ranked[j + 1] = x;
            }
            for (int i = 0; i < ranked.Count && i < others; i++) cast.Add(ranked[i].car);
            return cast;
        }
    }

    // The playhead of a looping replay: the wreck at full speed, a hold on the last frame, the wreck again in slow
    // motion, a hold, and round again - until the caution ends.
    public static class ReplayLoop
    {
        // Seconds into the clip after `elapsed` seconds of watching. `slow` says whether this is a slow-motion pass.
        public static float Playhead(float elapsed, float clipSeconds, float slowSpeed, float holdSeconds, out bool slow)
        {
            slow = false;
            if (clipSeconds <= 0f) return 0f;
            if (slowSpeed <= 0f) slowSpeed = 1f;
            if (holdSeconds < 0f) holdSeconds = 0f;
            if (elapsed < 0f) elapsed = 0f;

            float fast = clipSeconds + holdSeconds;
            float slowPass = clipSeconds / slowSpeed + holdSeconds;
            float t = elapsed % (fast + slowPass);
            if (t < fast) return Math.Min(t, clipSeconds);
            slow = true;
            return Math.Min((t - fast) * slowSpeed, clipSeconds);
        }

        // How many passes have started before this one (0 for the first): fast and slow passes both count, so the
        // camera can move on to the next car of the cast (ReplayCast) each time the wreck starts again.
        public static int Pass(float elapsed, float clipSeconds, float slowSpeed, float holdSeconds)
        {
            if (clipSeconds <= 0f) return 0;
            if (slowSpeed <= 0f) slowSpeed = 1f;
            if (holdSeconds < 0f) holdSeconds = 0f;
            if (elapsed < 0f) elapsed = 0f;
            float fast = clipSeconds + holdSeconds;
            float cycle = fast + clipSeconds / slowSpeed + holdSeconds;
            int cycles = (int)Math.Floor(elapsed / cycle);
            return cycles * 2 + (elapsed - cycles * cycle >= fast ? 1 : 0);
        }

        // Whether the loop has just come round to the start of a pass (between `prevElapsed` and `elapsed`), so the
        // camera can cut rather than whip across the track.
        public static bool Restarted(float prevElapsed, float elapsed, float clipSeconds, float slowSpeed, float holdSeconds)
        {
            float before = Playhead(prevElapsed, clipSeconds, slowSpeed, holdSeconds, out bool wasSlow);
            float now = Playhead(elapsed, clipSeconds, slowSpeed, holdSeconds, out bool isSlow);
            return now < before || isSlow != wasSlow;
        }
    }
}
