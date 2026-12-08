using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using NUnit.Framework;
using UnityEngine;

// What every car of a headless AI sim did, step by step: distance (m), lateral (m), speed (mph) and pit state. The sims
// (FormationLapSimTests, AutoPlayerFlagSimTests, WreckEscapeGreenSimTests, AdjacentBoxStopSimTests) call Begin once their
// cars are built and Step after every physics step; both do nothing unless a recording is on (Current), which only
// AIRecordedRunTests switches on. Guide: Docs/AI-Cleanup.md.
public class AIRunLog
{
    public static AIRunLog Current;

    const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

    public readonly string name;
    public readonly int sampleEvery;            // steps between two rows of the file
    public readonly List<string> cars = new List<string>();
    readonly List<Row> _rows = new List<Row>(); // every step
    readonly List<Func<Cell>> _read = new List<Func<Cell>>();
    readonly List<Transform> _tf = new List<Transform>();
    string _settings = "";
    uint _bits = 2166136261;                    // FNV over the exact bits of every car at every step

    public struct Cell { public float distance, lateral, mph; public char pit; }
    class Row { public char phase; public Cell[] cells; public uint bits; }

    public AIRunLog(string name, int sampleEvery)
    {
        this.name = name;
        this.sampleEvery = sampleEvery;
    }

    public int Steps => _rows.Count;

    // ---- Recording ----

    // The cars to record, once they are built. Also takes out what would differ from one run to the next:
    //   * FormationController.weaveHz - the weave reads Time.time, which is whatever the editor's clock says;
    //   * SplineDriver.pairInsideOutsideShare - below 1 a side-by-side pair's lanes are hashed from the two cars'
    //     instance ids, which Unity hands out afresh every run.
    public void Begin(IReadOnlyList<Component> splines)
    {
        Assert.AreEqual(0, cars.Count, "The recording has already begun.");
        _settings = Settings();
        var fcType = Type("FormationController");
        var pvcType = Type("PlayerVehicleController");
        foreach (var s in splines)
        {
            Field(s.GetType(), "pairInsideOutsideShare").SetValue(s, 1f);
            var fc = s.GetComponent(fcType);
            if (fc != null) Field(fcType, "weaveHz").SetValue(fc, 0f);

            cars.Add(s.name);
            _tf.Add(s.transform);
            var pvc = s.GetComponent(pvcType);
            var distance = Getter<float>(s, "DistanceOnTrack");
            var lateral = Getter<float>(s, "CarLateral");
            var mph = Getter<float>(s, "CurrentMph");
            var onPit = Getter<bool>(s, "IsOnPit");
            var mps = pvc != null ? Getter<float>(pvc, "SpeedMps") : null;
            var heading = Field(s.GetType(), "usePitLane");
            var hold = Field(s.GetType(), "pitStopHold");
            var dynamicCar = Field(s.GetType(), "externalMotionController");
            _read.Add(() => new Cell
            {
                distance = distance(),
                lateral = lateral(),
                // A car on its dynamic model is going as fast as the model; one the spline moves, as fast as the spline.
                mph = pvc != null && ((Behaviour)pvc).enabled && (bool)dynamicCar.GetValue(s) ? mps() * 2.237f : mph(),
                pit = onPit() ? ((bool)hold.GetValue(s) ? 's' : 'p') : (bool)heading.GetValue(s) ? 'i' : '-',
            });
        }
    }

    public void Step()
    {
        if (_read.Count == 0) return;
        var row = new Row { phase = PhaseNow(), cells = new Cell[_read.Count] };
        for (int i = 0; i < _read.Count; i++)
        {
            var c = _read[i]();
            row.cells[i] = c;
            Hash(c.distance); Hash(c.lateral); Hash(c.mph); Hash(c.pit);
            Vector3 p = _tf[i].position;
            Hash(p.x); Hash(p.y); Hash(_tf[i].eulerAngles.z);
        }
        row.bits = _bits;
        _rows.Add(row);
    }

    void Hash(float f) => Hash((uint)BitConverter.ToInt32(BitConverter.GetBytes(f), 0));
    void Hash(uint u)
    {
        unchecked { for (int k = 0; k < 4; k++) { _bits = (_bits ^ (u & 0xff)) * 16777619; u >>= 8; } }
    }

    // RaceStart.GreenTime for a sim `t` seconds after its green. RaceStart takes it off Time.time, which does not move in
    // edit mode and starts anywhere, so the launch window is either just begun or over: begun for the first second.
    public static float GreenTimeAt(float t) => t <= 1f ? Time.time : -1f;

    // ---- Coverage ----

    // The phases the run went through, in order ("FGCG": formation, green, caution, green).
    public string Phases
    {
        get
        {
            var sb = new StringBuilder();
            foreach (var r in _rows) if (sb.Length == 0 || sb[sb.Length - 1] != r.phase) sb.Append(r.phase);
            return sb.ToString();
        }
    }

    // How many cars, from the `firstCar`th on, were ever in `pit` state during `phase`.
    public int CarsSeen(char phase, char pit, int firstCar = 0)
    {
        int seen = 0;
        for (int i = firstCar; i < cars.Count; i++)
            for (int s = 0; s < _rows.Count; s++)
                if (_rows[s].phase == phase && _rows[s].cells[i].pit == pit) { seen++; break; }
        return seen;
    }

    // ---- The file ----

    static string Num(float v, string format)
    {
        string s = v.ToString(format, CultureInfo.InvariantCulture);
        return s == "-0" || s == "-0.0" || s == "-0.00" ? s.Substring(1) : s;
    }

    // distance / lateral / mph / pit, as the file has it. This rounding is what "the same" means.
    static string Text(Cell c) => $"{Num(c.distance, "0.0")}/{Num(c.lateral, "0.00")}/{Num(c.mph, "0.0")}/{c.pit}";

    public string ToText()
    {
        var sb = new StringBuilder();
        sb.Append($"# {name}. Every {sampleEvery} steps, each car: distance m / lateral m / mph / pit (- on the track, i turning in, p on pit road, s held in its box)\n");
        sb.Append($"# settings: {_settings}\n");
        sb.Append($"# steps: {_rows.Count}\n");
        sb.Append($"# bits: {_bits:x8}\n");
        sb.Append("step,phase,").Append(string.Join(",", cars)).Append('\n');
        for (int i = 0; i < _rows.Count; i++)
        {
            if ((i + 1) % sampleEvery != 0 && i != _rows.Count - 1) continue;
            sb.Append(i + 1).Append(',').Append(_rows[i].phase);
            foreach (var c in _rows[i].cells) sb.Append(',').Append(Text(c));
            sb.Append('\n');
        }
        return sb.ToString();
    }

    static string BitsIn(string text)
    {
        foreach (var line in text.Split('\n')) if (line.StartsWith("# bits: ")) return line.Trim();
        return "";
    }

    // Null when the two files say the same; else the first step and car that differ.
    public static string Compare(string was, string now, out bool sameBits)
    {
        sameBits = BitsIn(was) == BitsIn(now);
        var a = was.Replace("\r", "").TrimEnd('\n').Split('\n');
        var b = now.Replace("\r", "").TrimEnd('\n').Split('\n');
        string[] header = null;
        for (int i = 0; i < Mathf.Max(a.Length, b.Length); i++)
        {
            if (i >= a.Length || i >= b.Length)
                return $"one run goes on past the other: {StepsIn(was)} in the baseline, {StepsIn(now)} now, the same up to there.";
            if (a[i].StartsWith("# bits") || a[i].StartsWith("# steps")) continue;
            if (a[i] == b[i]) { if (a[i].StartsWith("step,")) header = a[i].Split(','); continue; }
            if (a[i].StartsWith("# settings"))
                return $"the settings differ, so the runs cannot be compared (a tuning value, or the fixed timestep, has changed)\n  was {a[i]}\n  now {b[i]}";
            if (header == null) return $"the runs do not have the same cars\n  was {a[i]}\n  now {b[i]}";
            var x = a[i].Split(',');
            var y = b[i].Split(',');
            if (x[0] != y[0]) return $"one run stops short of the other: {StepsIn(was)} in the baseline, {StepsIn(now)} now, the same up to there.";
            string when = $"step {x[0]} ({int.Parse(x[0]) * Time.fixedDeltaTime:0.0} s)";
            var sb = new StringBuilder();
            int differ = 0;
            for (int c = 1; c < x.Length && c < y.Length; c++)
            {
                if (x[c] == y[c]) continue;
                differ++;
                if (differ == 1) sb.Append($"first difference at {when}, {header[c]}: was {x[c]}, now {y[c]}");
                else if (differ <= 4) sb.Append($"\n  also {header[c]}: was {x[c]}, now {y[c]}");
            }
            if (differ > 4) sb.Append($"\n  and {differ - 4} more in that row");
            return sb.ToString();
        }
        return null;
    }

    static string StepsIn(string text)
    {
        foreach (var line in text.Split('\n')) if (line.StartsWith("# steps: ")) return line.Substring(9).Trim() + " steps";
        return "?";
    }

    // Two recordings of this session, step for step and to the last bit. Null when they match.
    public static string CompareExactly(AIRunLog a, AIRunLog b)
    {
        for (int s = 0; s < Mathf.Min(a.Steps, b.Steps); s++)
        {
            if (a._rows[s].phase != b._rows[s].phase) return $"step {s + 1}: phase {a._rows[s].phase} then {b._rows[s].phase}";
            for (int i = 0; i < a.cars.Count; i++)
                if (!a._rows[s].cells[i].Equals(b._rows[s].cells[i]))
                    return $"step {s + 1} ({(s + 1) * Time.fixedDeltaTime:0.00} s), {a.cars[i]}: {Text(a._rows[s].cells[i])} then {Text(b._rows[s].cells[i])}";
            if (a._rows[s].bits != b._rows[s].bits) return $"step {s + 1}: a car's position or heading";
        }
        return a.Steps != b.Steps ? $"{a.Steps} steps then {b.Steps}" : null;
    }

    // ---- Every step of the last run that matched, kept on this machine (Library, never committed) ----

    // With it a mismatch is pinned to the very step; the committed file only has a row every `sampleEvery`.
    public void SaveEveryStep(string path, string baseline)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        using var w = new StreamWriter(path);
        w.Write(BitsIn(baseline) + "\n");
        w.Write(string.Join(",", cars) + "\n");
        foreach (var r in _rows)
        {
            w.Write(r.phase);
            foreach (var c in r.cells) { w.Write(','); w.Write(Text(c)); }
            w.Write('\n');
        }
    }

    // The first step this run parts from the one saved, or null when there is nothing (current) to compare it with.
    public string FirstStepFrom(string path, string baseline)
    {
        if (!File.Exists(path)) return null;
        using var r = new StreamReader(path);
        if (r.ReadLine() != BitsIn(baseline) || r.ReadLine() != string.Join(",", cars)) return null;
        for (int s = 0; s < _rows.Count; s++)
        {
            string line = r.ReadLine();
            if (line == null) return null;
            var was = line.Split(',');
            if (was[0][0] != _rows[s].phase) return $"exactly: step {s + 1}, phase was {was[0]}, now {_rows[s].phase}";
            for (int i = 0; i < cars.Count; i++)
            {
                string now = Text(_rows[s].cells[i]);
                if (was[i + 1] != now) return $"exactly: step {s + 1} ({(s + 1) * Time.fixedDeltaTime:0.00} s), {cars[i]}: was {was[i + 1]}, now {now}";
            }
        }
        return null;
    }

    // ---- What the run was made with ----

    static string Settings()
    {
        var sb = new StringBuilder("fixedDeltaTime=" + Time.fixedDeltaTime.ToString("0.#####", CultureInfo.InvariantCulture));
        foreach (var f in Type("TrackConditions").GetFields(BindingFlags.Static | BindingFlags.Public))
            if (!f.IsLiteral && !f.IsInitOnly)
                sb.Append($" {f.Name}={string.Format(CultureInfo.InvariantCulture, "{0}", f.GetValue(null))}");
        return sb.ToString();
    }

    static Func<object> s_phase;
    static char PhaseNow()
    {
        if (s_phase == null) { var p = Type("RaceStart").GetProperty("Current"); s_phase = () => p.GetValue(null); }
        string s = s_phase().ToString();
        return s == "PreGrid" ? 'P' : s[0];   // Formation, Green, Caution
    }

    public static Type Type(string name)
    {
        var t = System.Type.GetType(name + ", Assembly-CSharp");
        Assert.IsNotNull(t, $"{name} is missing from Assembly-CSharp.");
        return t;
    }

    static FieldInfo Field(Type type, string name)
    {
        var f = type.GetField(name, All);
        Assert.IsNotNull(f, $"{type.Name}.{name} is gone.");
        return f;
    }

    static Func<T> Getter<T>(object target, string property)
    {
        var p = target.GetType().GetProperty(property, All);
        Assert.IsNotNull(p, $"{target.GetType().Name}.{property} is gone.");
        return (Func<T>)Delegate.CreateDelegate(typeof(Func<T>), target, p.GetGetMethod(true));
    }
}
