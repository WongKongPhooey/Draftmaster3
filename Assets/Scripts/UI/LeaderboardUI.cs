using System.Collections.Generic;
using UnityEngine;
using Draftmaster.Controls;

// On-screen running order: P, car number, driver, gap to leader. Shows a compact top-N plus the player's
// own row by default; hold Tab for the full field.
//
// In a practice or qualifying session the rows come from LapTimingManager instead and are ranked by best
// lap, with the lap time in the right column: half the field is sat in its pit box at any moment, so
// track position — and any gap computed from it — is meaningless there. Best lap is what decides the
// session, and it's the same order PracticeDirector captures as the race grid.
//
// Drawn with the Iron Oval kit (PixelGUI): a framed plate, a Silkscreen header and VT323 rows, whose fixed
// advance is what keeps the four columns lined up without any tab work. Layout is in UI pixels scaled by
// PixelGUI.Scale, so the board is the same size relative to the screen at 1080p and 4K.
public class LeaderboardUI : MonoBehaviour
{
    // No GUILayout here: skip IMGUI's layout pass - half the OnGUI calls and the GUILayout garbage each frame (profiled 2026-12-17).
    void Awake() => useGUILayout = false;

    [Tooltip("Rows shown in the compact view.")]
    public int compactRows = 12;
    // Renamed from expandKey when Tab went to the Auto toggle (2026-12-04): the tower is F2's alone on a keyboard,
    // and the full field is a click on its header. The Tab saved in the scenes is dropped with the old name.
    [Tooltip("Hold this key to expand to the full field. None: click the header instead.")]
    public KeyCode fullFieldKey = KeyCode.None;
    [Tooltip("Press to show/hide the board. Every session starts with it hidden (SessionHud).")]
    public KeyCode toggleKey = KeyCode.F2;
    [Tooltip("Row height in UI pixels, before PixelGUI.Scale.")]
    public float rowHeight = 16f;
    [Tooltip("Board width in UI pixels, before PixelGUI.Scale.")]
    public float width = 148f;
    [Tooltip("Extra width in practice/qualifying, where the right column is a lap time rather than a gap.")]
    public float lapTimeExtraWidth = 26f;
    [Tooltip("Top-left corner in UI pixels, before PixelGUI.Scale.")]
    public Vector2 origin = new Vector2(8f, 36f);

    bool _visible;

    // One drawn line, built either from the running order or from the timing rows.
    struct Row
    {
        public int position;
        public int carNumber;
        public string name;
        public string right;      // gap to leader, or best lap in a practice-like session
        public bool isPlayer;
    }

    readonly List<Row> _rows = new();
    readonly List<LapTimingManager.CarTimes> _timing = new();

    // Set by SessionHud on scene load and as the car heads out.
    public bool Visible { get => _visible; set => _visible = value; }

    void Update()
    {
        if (!LegacyKeys.Down(toggleKey) && !PadInput.PressedDriving(PadBindings.Leaderboard)) return;
        _visible = !_visible;
    }

    bool _expandedByTap;

    void OnGUI()
    {
        if (!_visible) return;

        // The timing tower belongs to the player's own session. Another championship's cars are on track
        // for a good part of the weekend, and their running order is not something to draw over somebody
        // walking across the paddock.
        if (!RaceWeekend.SessionLive) return;
        // The results table is the finishing order now.
        if (RaceDirector.InResults) return;

        bool byLap = RaceWeekend.IsPracticeLike && BuildFromLapTimes();
        if (!byLap && !BuildFromRunningOrder()) return;

        // Held, so it can't clash with anything that acts on a press; a fight has the same button for a hook.
        bool expanded = _expandedByTap || LegacyKeys.Held(fullFieldKey) ||
                        (!DriverFight.IsActive && PadInput.IsHeld(PadBindings.LeaderboardExpand));
        int n = _rows.Count;
        int show = expanded ? n : Mathf.Min(compactRows, n);

        float pad = PixelGUI.Px(6f);
        // Never tighter than a line of the face actually needs, whatever the inspector says.
        float row = Mathf.Max(PixelGUI.Px(rowHeight), PixelGUI.DataLineH);
        float w = PixelGUI.Px(width + (byLap ? lapTimeExtraWidth : 0f));
        float x = PixelGUI.Px(origin.x), y = PixelGUI.Px(origin.y);

        int playerRow = PlayerRowIndex();
        // No row of their own when the player isn't in a car yet (still walking to it) — nothing to pin.
        bool playerOutsideWindow = !expanded && playerRow >= 0 && playerRow >= show;
        float h = (show + 1) * row + pad * 2f + (playerOutsideWindow ? row + pad : 0f);
        PixelGUI.Panel(new Rect(x, y, w + pad * 2f, h));
        // Not written to the pref: a phone has no F2 to bring it back, so it returns with the next session.
        if (PixelGUI.KeyTab(new Rect(x, y, w + pad * 2f, h),
                            toggleKey == KeyCode.None ? "" : toggleKey.ToString(), PadBindings.Leaderboard))
        {
            _visible = false;
            return;
        }

        float rx = x + pad, ry = y + pad;
        var headerRect = new Rect(rx, ry, w, row);
        GUI.Label(headerRect, Header(byLap, expanded, n), PixelGUI.HeadingSmall);
        // A tap (or click) on the header opens the full field, another folds it - the keyboard's way in too.
        if (TouchTaps.Button(headerRect, GUIContent.none, GUIStyle.none)) _expandedByTap = !_expandedByTap;
        ry += row;

        for (int i = 0; i < show; i++)
        {
            DrawRow(rx, ry, w, row, _rows[i]);
            ry += row;
        }

        // Keep the player's row on screen even when they are running outside the compact window.
        if (playerOutsideWindow)
        {
            PixelGUI.Rule(rx, ry + PixelGUI.Px(2f), w);
            DrawRow(rx, ry + pad, w, row, _rows[playerRow]);
        }
    }

    string Header(bool byLap, bool expanded, int n)
    {
        if (byLap)
        {
            string session = RaceWeekend.IsQualifying ? "Qualifying" : "Practice";
            return expanded ? $"{session} · {n} Cars" : $"{session} · Best Lap";
        }
        return expanded ? $"Order · {n} Cars" : (InputGlyphs.UsingTouch ? "Order · Tap = Full" : "Order · Tab = Full");
    }

    // Practice/qualifying: rank on best lap, show the lap itself. False when timing isn't up yet, so the
    // caller falls back to the running order rather than drawing an empty plate.
    bool BuildFromLapTimes()
    {
        var lt = LapTimingManager.Instance;
        if (lt == null) return false;
        lt.RankByBest(_timing);
        if (_timing.Count == 0) return false;

        _rows.Clear();
        for (int i = 0; i < _timing.Count; i++)
        {
            var c = _timing[i];
            _rows.Add(new Row
            {
                position = i + 1,
                carNumber = c.carNumber,
                name = c.name,
                right = LapTimingManager.Format(c.bestLap),
                isPlayer = c.isPlayer,
            });
        }
        return true;
    }

    bool BuildFromRunningOrder()
    {
        var t = RacePositionTracker.Instance;
        if (t == null || t.Order.Count == 0) return false;

        _rows.Clear();
        var order = t.Order;
        for (int i = 0; i < order.Count; i++)
        {
            var e = order[i];
            _rows.Add(new Row
            {
                position = e.position,
                carNumber = e.carNumber,
                name = e.name,
                right = e.position == 1 ? "LEADER" : $"+{e.gapToLeaderSec:0.0}",
                isPlayer = e.isPlayer,
            });
        }
        return true;
    }

    int PlayerRowIndex()
    {
        for (int i = 0; i < _rows.Count; i++) if (_rows[i].isPlayer) return i;
        return -1;
    }

    void DrawRow(float x, float y, float w, float h, Row e)
    {
        var rowRect = new Rect(x, y, w, h);
        // The kit keeps red for alarm, so the player's own row is marked with the accent as a low-alpha band
        // rather than a recoloured label.
        if (e.isPlayer) PixelGUI.Fill(rowRect, new Color(PixelGUI.Gold.r, PixelGUI.Gold.g, PixelGUI.Gold.b, 0.22f));

        string num = e.carNumber > 0 ? $"#{e.carNumber}" : "";
        GUI.Label(new Rect(x + PixelGUI.Px(2f), y, w, h),
                  $"{e.position,2} {num,-4}{Trim(e.name, 11),-12}{e.right}",
                  e.isPlayer ? PixelGUI.Data : PixelGUI.Row);
    }

    static string Trim(string s, int len) => string.IsNullOrEmpty(s) ? "" : (s.Length <= len ? s : s.Substring(0, len));
}
