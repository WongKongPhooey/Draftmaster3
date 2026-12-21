using System.Collections.Generic;
using UnityEngine;

// The effects a caution replay shows again: every particle the car effects emit (tyre smoke, surface spray, contact
// sparks and debris, dragging bodywork, falling bits, a blown engine) and the tyre marks left across grass and gravel.
//
// The effects emit by hand (ParticleSystem.Emit with EmitParams, every velocity in the top-down plane), so each one is
// a single call to put on tape and a single call to play back: the effect scripts emit through ReplayFx.Emit, and
// while a WreckReplayRecorder is listening it keeps each particle - which system, when, and the EmitParams - on a
// rolling tape as long as its own. The marks are TrailRenderers following the rear tyres; TyreTrails reports each
// step it lays one (ReplayFx.Mark). WreckReplayPlayer emits the particles again into copies of the systems, at the
// moment in the clip they first came out, and draws the marks as lines up to the playhead.
public static class ReplayFx
{
    public interface ISink
    {
        void Emitted(ParticleSystem ps, ParticleSystem.EmitParams p, int count);
        void Marked(Object owner, Vector3 left, Vector3 right, bool startsRun, Color color, float width, float lifeSeconds,
                    Material material, int sortingOrder);
    }

    public static ISink Sink;

    // Emit, and put it on the tape.
    public static void Emit(ParticleSystem ps, ParticleSystem.EmitParams p, int count)
    {
        ps.Emit(p, count);
        Sink?.Emitted(ps, p, count);
    }

    // A tyre-mark step: the two rear tyres' points (world), and whether it begins a new run of marks.
    public static void Mark(Object owner, Vector3 left, Vector3 right, bool startsRun, Color color, float width,
                            float lifeSeconds, Material material, int sortingOrder)
    {
        Sink?.Marked(owner, left, right, startsRun, color, width, lifeSeconds, material, sortingOrder);
    }
}

// The particles and marks of one clip, cut from the recorder's tape.
public class ReplayFxClip
{
    public struct Particle
    {
        public float time;
        public int system;     // index into systems
        public int count;
        public ParticleSystem.EmitParams p;
    }

    public class MarkRun
    {
        public Color color;
        public float width, life;
        public Material material;
        public int sortingOrder;
        public readonly List<float> times = new();
        public readonly List<Vector3> left = new();
        public readonly List<Vector3> right = new();
    }

    public readonly List<ParticleSystem> systems = new();   // the live systems (copied for the replay; never touched)
    public readonly List<Particle> particles = new();       // in time order
    public readonly List<MarkRun> marks = new();
}

// The rolling tape behind ReplayFx, kept by WreckReplayRecorder.
public class ReplayFxTape : ReplayFx.ISink
{
    struct Rec
    {
        public float time;
        public int system;
        public int count;
        public ParticleSystem.EmitParams p;
    }

    struct MarkRec
    {
        public float time;
        public int owner;
        public bool start;
        public Vector3 left, right;
    }

    class Owner
    {
        public Color color;
        public float width, life;
        public Material material;
        public int sortingOrder;
    }

    // A big wreck in a full field puts out a few thousand particles a second; past this the oldest go.
    const int MaxParticles = 150000;
    const int MaxMarks = 40000;

    readonly List<ParticleSystem> _systems = new();
    readonly Dictionary<ParticleSystem, int> _systemIndex = new();
    readonly List<Rec> _recs = new();
    int _recStart;
    readonly List<Object> _owners = new();
    readonly List<Owner> _ownerLooks = new();
    readonly Dictionary<Object, int> _ownerIndex = new();
    readonly List<MarkRec> _marks = new();
    int _markStart;

    public bool Recording;

    public void Emitted(ParticleSystem ps, ParticleSystem.EmitParams p, int count)
    {
        if (!Recording || ps == null || count <= 0) return;
        if (!_systemIndex.TryGetValue(ps, out int i))
        {
            i = _systems.Count;
            _systems.Add(ps);
            _systemIndex[ps] = i;
        }
        _recs.Add(new Rec { time = Time.time, system = i, count = count, p = p });
        if (_recs.Count - _recStart > MaxParticles) _recStart = _recs.Count - MaxParticles;
    }

    public void Marked(Object owner, Vector3 left, Vector3 right, bool startsRun, Color color, float width, float lifeSeconds,
                       Material material, int sortingOrder)
    {
        if (!Recording || owner == null) return;
        if (!_ownerIndex.TryGetValue(owner, out int i))
        {
            i = _owners.Count;
            _owners.Add(owner);
            _ownerLooks.Add(new Owner());
            _ownerIndex[owner] = i;
        }
        var look = _ownerLooks[i];
        look.color = color;
        look.width = width;
        look.life = lifeSeconds;
        look.material = material;
        look.sortingOrder = sortingOrder;
        _marks.Add(new MarkRec { time = Time.time, owner = i, start = startsRun, left = left, right = right });
        if (_marks.Count - _markStart > MaxMarks) _markStart = _marks.Count - MaxMarks;
    }

    // Forget everything older than `time`. The lists are compacted only once half of them is dead, so dropping the
    // front costs nothing most samples.
    public void PruneBefore(float time)
    {
        while (_recStart < _recs.Count && _recs[_recStart].time < time) _recStart++;
        if (_recStart > 4096 && _recStart > _recs.Count / 2)
        {
            _recs.RemoveRange(0, _recStart);
            _recStart = 0;
        }
        while (_markStart < _marks.Count && _marks[_markStart].time < time) _markStart++;
        if (_markStart > 1024 && _markStart > _marks.Count / 2)
        {
            _marks.RemoveRange(0, _markStart);
            _markStart = 0;
        }
    }

    // The particles emitted from `start` to `end`, and the marks that are still to be seen in that time (laid from
    // a mark's life before `start`).
    public ReplayFxClip Cut(float start, float end)
    {
        var clip = new ReplayFxClip();
        var systemMap = new Dictionary<int, int>();
        for (int k = _recStart; k < _recs.Count; k++)
        {
            var r = _recs[k];
            if (r.time < start) continue;
            if (r.time > end) break;
            var src = _systems[r.system];
            if (src == null) continue;
            if (!systemMap.TryGetValue(r.system, out int ci))
            {
                ci = clip.systems.Count;
                clip.systems.Add(src);
                systemMap[r.system] = ci;
            }
            clip.particles.Add(new ReplayFxClip.Particle { time = r.time, system = ci, count = r.count, p = r.p });
        }

        var open = new Dictionary<int, ReplayFxClip.MarkRun>();
        for (int k = _markStart; k < _marks.Count; k++)
        {
            var m = _marks[k];
            if (m.time > end) break;
            var look = _ownerLooks[m.owner];
            if (m.time < start - look.life) continue;
            if (m.start || !open.TryGetValue(m.owner, out var run))
            {
                run = new ReplayFxClip.MarkRun
                {
                    color = look.color,
                    width = look.width,
                    life = look.life,
                    material = look.material,
                    sortingOrder = look.sortingOrder,
                };
                open[m.owner] = run;
                clip.marks.Add(run);
            }
            run.times.Add(m.time);
            run.left.Add(m.left);
            run.right.Add(m.right);
        }
        return clip;
    }
}
