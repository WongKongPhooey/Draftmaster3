using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using Draftmaster.Controls;
using Draftmaster.Sim;

// The crew chief's three screens, opened from the three consoles on the desk in the pit box (PitBoxStand), one in
// front of each chair - tap or click one, press 1-3, or step through them with the pad's interact button:
//
//   Fuel & Tyres - what is in our tank and the lap it runs dry on; the life in our set and what a worn set costs a
//                  lap here; and roughly the same for everybody else.
//   Pace         - whether the cars either side of us are quicker or slower, and everybody's last lap in running order
//                  against ours.
//   Damage       - how bent the car is, what it costs a lap, and what a stop to put it right would cost.
//
// Our own car is measured; a rival's tank and tyres are the wall's guess (PitWallBoard.Rough01), shown with a ~. The
// seconds come out of PitWallPace. CrewChiefController turns this on while the player has the headset; an open screen
// stays up while the camera is off watching a car. The figures are rebuilt twice a second.
public class CrewChiefConsole : MonoBehaviour
{
    // No GUILayout here: skip IMGUI's layout pass - half the OnGUI calls and the GUILayout garbage each frame (profiled 2026-12-17).
    void Awake() => useGUILayout = false;

    public enum Screens { FuelTyres, Pace, Damage }

    static readonly string[] Titles = { "Fuel and Tyres", "Lap Pace", "Damage" };
    static readonly string[] Names = { "Fuel & Tyres", "Pace", "Damage" };

    const float RefreshSeconds = 0.5f;
    const int NameChars = 13;
    // Four tyres before anybody has had any this session: the pit brain's 6 s floor and the crew's run round the car.
    const float TypicalStopSeconds = 7f;

    bool _on;
    int _open = -1;          // the screen that is up, -1 = none
    PitBoxStand _stand;      // the cart whose consoles are in view, or null

    // One line of a screen. Two cells sit at either edge; a heading or a note has the line to itself.
    struct Line
    {
        public string left, right;
        public Color colour;
        public bool heading;
        public bool plainLeft;   // two readings on the line, rather than a reading and what it is of
    }

    // One line of a screen's table of cars.
    struct Row
    {
        public string pos, name, a, b, c;
        public Color colour, nameColour;
    }

    readonly List<Line> _lines = new();
    readonly List<Row> _rows = new();
    string _tableTitle, _headA, _headB, _headC;
    float _refreshAt;
    // Our own row stays in the middle of the table wherever we are running, with blank rows beyond the ends of the field.
    // Scrolling looks away from it for a while.
    const float ScrollHoldSeconds = 4f;
    int _scroll;             // rows the table is scrolled off our own
    float _scrolledAt;
    int _ourRow;
    float _dragRows, _stickRows;
    Rect _box;               // the screen, in GUI pixels, as last drawn
    int _visibleRows = 1;

    // On the headset. `stand` is the cart when its consoles can be seen and pressed, null when they cannot.
    public void On(PitBoxStand stand)
    {
        _on = true;
        _stand = stand;
    }

    public void Off()
    {
        _on = false;
        _stand = null;
        _open = -1;
    }

    // The screen that is up, -1 = none.
    public int Open => _open;

    // Put a screen up (-1 = none).
    public void Show(int screen)
    {
        _open = screen;
        _refreshAt = 0f;
        _scroll = 0;
        // Both go down the left of the screen.
        if (screen >= 0 && TimingScreenUI.Instance != null) TimingScreenUI.Instance.Hide();
    }

    void Toggle(int screen) => Show(_open == screen ? -1 : screen);

    void Update()
    {
        if (!_on) return;
        if (_open >= 0 && TimingScreenUI.Instance != null && TimingScreenUI.Instance.visible) _open = -1;
        if (PadInput.ModalOpen) return;

        var kb = Keyboard.current;
        if (kb != null)
        {
            if (kb.digit1Key.wasPressedThisFrame) Toggle(0);
            if (kb.digit2Key.wasPressedThisFrame) Toggle(1);
            if (kb.digit3Key.wasPressedThisFrame) Toggle(2);
        }
        // Off the last one, the screens go away.
        if (PadInput.PressedOnFoot(PadBindings.Interact)) Show(_open + 1 < Names.Length ? _open + 1 : -1);

        if (_open >= 0) ReadScroll();
    }

    // The table scrolls by whole rows: a finger dragged on it, or the left stick (the chief does not walk).
    void ReadScroll()
    {
        float rowH = Mathf.Max(1f, PixelGUI.Px(18f));
        if (TouchTaps.Dragging && Touchscreen.current != null)
        {
            Vector2 p = Touchscreen.current.primaryTouch.position.ReadValue();
            if (_box.Contains(new Vector2(p.x, Screen.height - p.y)))
            {
                _dragRows += TouchTaps.DragDelta.y / rowH;
                _scrolledAt = Time.unscaledTime;
            }
        }
        else _dragRows = 0f;
        _scroll += TakeWhole(ref _dragRows);

        float stick = Gamepad.current != null ? Gamepad.current.leftStick.ReadValue().y : 0f;
        _stickRows = Mathf.Abs(stick) > 0.3f ? _stickRows - stick * 14f * Time.unscaledDeltaTime : 0f;
        if (_stickRows != 0f) _scrolledAt = Time.unscaledTime;
        _scroll += TakeWhole(ref _stickRows);
        if (Time.unscaledTime - _scrolledAt > ScrollHoldSeconds) _scroll = 0;
    }

    static int TakeWhole(ref float rows)
    {
        int whole = (int)rows;
        rows -= whole;
        return whole;
    }

    void OnGUI()
    {
        if (!_on || PadInput.ModalOpen) return;
        GUI.depth = -1;   // over the running order, which has the same edge of the screen
        if (_open >= 0) DrawScreen();
        // After the screen, so a console it covers does not take its taps.
        if (_stand != null) DrawConsoles();
    }

    // ---- the consoles in the pit box --------------------------------------------------------------------

    void DrawConsoles()
    {
        var cam = Camera.main;
        if (cam == null) return;
        var style = PixelGUI.Label;
        // The captions go off the side of the cart each console is on, clear of the drawing and of one another.
        Vector3 middle = cam.WorldToScreenPoint(_stand.transform.position);
        Vector3 across = cam.WorldToScreenPoint(_stand.transform.position + _stand.transform.right) - middle;
        bool sideways = Mathf.Abs(across.x) >= Mathf.Abs(across.y);
        float middleY = Screen.height - middle.y;
        for (int i = 0; i < PitBoxStand.ConsoleCount; i++)
        {
            Rect r = _stand.ConsoleOnScreen(cam, i);
            if (r.width <= 0f) continue;
            if (_open >= 0 && _box.Overlaps(r))
            {
                // What is left of it beside the screen; under the screen altogether, the tabs reach it.
                if (_box.xMax > r.center.x) continue;
                r.xMin = _box.xMax;
            }

            string caption = InputGlyphs.UsingTouch || InputGlyphs.UsingGamepad ? Names[i] : $"{i + 1} {Names[i]}";
            float w = PixelGUI.SnapUp(Width(style, caption)) + PixelGUI.Px(6f), h = style.fontSize + PixelGUI.Px(4f);
            float x = r.center.x - w * 0.5f, y = r.center.y - h * 0.5f;
            if (sideways) x = r.center.x < middle.x ? r.xMin - w : r.xMax;
            else y = r.center.y < middleY ? r.yMin - h : r.yMax;
            var plate = new Rect(Mathf.Round(x), Mathf.Round(y), w, h);
            if (_open >= 0 && plate.Overlaps(_box)) plate.x = Mathf.Round(Mathf.Max(r.xMax, _box.xMax));
            PixelGUI.Fill(plate, _open == i ? PixelGUI.Danger : PixelGUI.PlateDeep);
            Draw(plate, caption, style, PixelGUI.Text, TextAnchor.MiddleCenter);
            if (_open == i) PixelGUI.Frame(r, PixelGUI.Gold);
            r = Rect.MinMaxRect(Mathf.Min(r.xMin, plate.xMin), Mathf.Min(r.yMin, plate.yMin),
                                Mathf.Max(r.xMax, plate.xMax), Mathf.Max(r.yMax, plate.yMax));
            if (TouchTaps.Button(r, GUIContent.none, GUIStyle.none)) Toggle(i);
        }
    }

    // ---- the screen -------------------------------------------------------------------------------------

    void DrawScreen()
    {
        if (Time.unscaledTime >= _refreshAt)
        {
            _refreshAt = Time.unscaledTime + RefreshSeconds;
            Rebuild();
            Measure();
        }

        var head = PixelGUI.Heading;
        var dim = PixelGUI.LabelDim;
        var data = PixelGUI.Data;
        float headH = LineH(head), dimH = LineH(dim), rowH = LineH(data);
        float gap = PixelGUI.Px(8f);
        float tabH = PixelGUI.ButtonH(0f);

        const float Margin = 6f;
        float inset = PixelGUI.Px(4f) + PixelGUI.Px(Margin);
        float edge = PixelGUI.Px(8f);
        float top = PixelGUI.Px(36f);   // clear of the lap counter

        float w = PixelGUI.SnapUp(_contentW + inset * 2f);
        float linesH = 0f;
        for (int i = 0; i < _lines.Count; i++) linesH += _lines[i].heading ? dimH + PixelGUI.Px(3f) : rowH;
        bool table = _rows.Count > 0;
        float tableHeadH = table ? dimH * 2f + PixelGUI.Px(8f) : 0f;
        float chrome = inset * 2f + tabH + PixelGUI.Px(6f) + headH + linesH + tableHeadH;

        // Down to the foot of the screen, or to the headset and TV where they stand along it (a landscape phone): the
        // headset is the way out of here.
        float foot = Mathf.Min(Screen.height - edge,
                               (IronOvalRaceHUD.FootButtonsTop(edge, edge + w) ?? Screen.height) - edge);
        float room = foot - top;
        _visibleRows = table ? PitWallBoard.CentredRows(Mathf.FloorToInt((room - chrome) / rowH), _rows.Count) : 0;
        float h = chrome + _visibleRows * rowH;
        if (h > room) top = Mathf.Max(0f, foot - h);   // too tall for its place: up over the lap counter
        _box = new Rect(edge, top, w, h);

        if (Event.current.type == EventType.ScrollWheel && _box.Contains(Event.current.mousePosition))
        {
            _scroll += Event.current.delta.y > 0f ? 3 : -3;
            _scrolledAt = Time.unscaledTime;
            Event.current.Use();
        }
        _scroll = table ? Mathf.Clamp(_scroll, -_ourRow, _rows.Count - 1 - _ourRow) : 0;
        int first = _ourRow + _scroll - _visibleRows / 2;   // may be before the leader or run past the last car

        PixelGUI.Panel(_box, focused: true);
        var c = PixelGUI.PanelContent(_box, Margin);
        float y = c.y;

        float tabGap = PixelGUI.Px(4f);
        float tabW = Mathf.Floor((c.width - tabGap * (Names.Length - 1)) / Names.Length);
        for (int i = 0; i < Names.Length; i++)
            if (PixelGUI.Tab(new Rect(c.x + i * (tabW + tabGap), y, tabW, tabH), Names[i], _open == i) && _open != i)
            {
                Show(i);
                return;
            }
        y += tabH + PixelGUI.Px(6f);

        Draw(new Rect(c.x, y, c.width, headH), Titles[_open], head, null, TextAnchor.MiddleLeft);
        float closeW = Width(head, "X") + PixelGUI.Px(4f);
        var close = new Rect(c.xMax - closeW, y, closeW, headH);
        Draw(close, "X", head, null, TextAnchor.MiddleRight);
        if (TouchTaps.Button(close, GUIContent.none, GUIStyle.none)) { Show(-1); return; }
        y += headH;

        for (int i = 0; i < _lines.Count; i++)
        {
            var l = _lines[i];
            if (l.heading)
            {
                y += PixelGUI.Px(3f);
                Draw(new Rect(c.x, y, c.width, dimH), l.left, dim, null, TextAnchor.MiddleLeft);
                y += dimH;
                continue;
            }
            bool alone = string.IsNullOrEmpty(l.right);
            Draw(new Rect(c.x, y, c.width, rowH), l.left, data, alone || l.plainLeft ? l.colour : PixelGUI.TextDim, TextAnchor.MiddleLeft);
            if (!alone) Draw(new Rect(c.x, y, c.width, rowH), l.right, data, l.colour, TextAnchor.MiddleRight);
            y += rowH;
        }
        if (!table) return;

        y += PixelGUI.Px(4f);
        Draw(new Rect(c.x, y, c.width, dimH), _tableTitle, dim, null, TextAnchor.MiddleLeft);
        if (first > 0 || first + _visibleRows < _rows.Count)
            Draw(new Rect(c.x, y, c.width, dimH), $"{Mathf.Max(first, 0) + 1}-{Mathf.Min(first + _visibleRows, _rows.Count)} of {_rows.Count}", dim, null, TextAnchor.MiddleRight);
        y += dimH;
        float nameX = c.x + _posW + gap;
        float bRight = c.width - (_cW > 0f ? _cW + gap : 0f);
        float aRight = bRight - (_bW > 0f ? _bW + gap : 0f);
        Draw(new Rect(nameX, y, c.width, dimH), "Driver", dim, null, TextAnchor.MiddleLeft);
        Draw(new Rect(c.x, y, aRight, dimH), _headA, dim, null, TextAnchor.MiddleRight);
        Draw(new Rect(c.x, y, bRight, dimH), _headB, dim, null, TextAnchor.MiddleRight);
        Draw(new Rect(c.x, y, c.width, dimH), _headC, dim, null, TextAnchor.MiddleRight);
        y += dimH;
        PixelGUI.Rule(c.x, y + PixelGUI.Px(1f), c.width);
        y += PixelGUI.Px(4f);

        for (int k = first; k < first + _visibleRows; k++)
        {
            if (k < 0 || k >= _rows.Count) { y += rowH; continue; }
            var r = _rows[k];
            Draw(new Rect(c.x, y, _posW, rowH), r.pos, data, r.nameColour, TextAnchor.MiddleLeft);
            Draw(new Rect(nameX, y, c.width, rowH), r.name, data, r.nameColour, TextAnchor.MiddleLeft);
            Draw(new Rect(c.x, y, aRight, rowH), r.a, data, r.colour, TextAnchor.MiddleRight);
            Draw(new Rect(c.x, y, bRight, rowH), r.b, data, r.colour, TextAnchor.MiddleRight);
            Draw(new Rect(c.x, y, c.width, rowH), r.c, data, r.colour, TextAnchor.MiddleRight);
            y += rowH;
        }
    }

    float _contentW, _posW, _bW, _cW;

    // Every column as wide as the widest thing in it, and the screen as wide as its widest line.
    void Measure()
    {
        var data = PixelGUI.Data;
        var dim = PixelGUI.LabelDim;
        float gap = PixelGUI.Px(8f);

        float w = 0f;
        for (int i = 0; i < Names.Length; i++) w = Mathf.Max(w, Width(PixelGUI.TabStyle, Names[i]));
        w = (w + PixelGUI.Px(4f)) * Names.Length + PixelGUI.Px(4f) * (Names.Length - 1);
        w = Mathf.Max(w, Width(PixelGUI.Heading, Titles[_open]) + gap + PixelGUI.Px(16f));

        for (int i = 0; i < _lines.Count; i++)
        {
            var l = _lines[i];
            float lw = Width(l.heading ? dim : data, l.left);
            if (!string.IsNullOrEmpty(l.right)) lw += gap + Width(data, l.right);
            w = Mathf.Max(w, lw);
        }

        _posW = _bW = _cW = 0f;
        if (_rows.Count > 0)
        {
            float nameW = Width(dim, "Driver");
            float aW = Width(dim, _headA);
            _bW = Width(dim, _headB);
            _cW = Width(dim, _headC);
            for (int i = 0; i < _rows.Count; i++)
            {
                var r = _rows[i];
                _posW = Mathf.Max(_posW, Width(data, r.pos));
                nameW = Mathf.Max(nameW, Width(data, r.name));
                aW = Mathf.Max(aW, Width(data, r.a));
                _bW = Mathf.Max(_bW, Width(data, r.b));
                _cW = Mathf.Max(_cW, Width(data, r.c));
            }
            w = Mathf.Max(w, _posW + gap + nameW + gap + aW + (_bW > 0f ? gap + _bW : 0f) + (_cW > 0f ? gap + _cW : 0f));
            w = Mathf.Max(w, Width(dim, _tableTitle) + gap + Width(dim, "88-88 of 88"));
        }
        _contentW = w;
    }

    // ---- what the screens say ---------------------------------------------------------------------------

    // The race as it stands, gathered once per rebuild.
    RacePositionTracker _order;
    RacePositionTracker.Entry _us;
    PlayerVehicleController _car;
    FuelTank _tank;
    TireModel _tyres;
    VehicleDamage _body;
    TrackBuilder _track;
    float _lapLength, _lapsRun, _lapsToGo;   // _lapsToGo -1 = no race distance
    int _raceLaps;

    void Rebuild()
    {
        _lines.Clear();
        _rows.Clear();
        _ourRow = 0;
        if (!Gather())
        {
            Note("No car on track", PixelGUI.TextDim);
            return;
        }
        switch ((Screens)_open)
        {
            case Screens.FuelTyres: BuildFuelTyres(); break;
            case Screens.Pace: BuildPace(); break;
            case Screens.Damage: BuildDamage(); break;
        }
    }

    bool Gather()
    {
        _order = RacePositionTracker.Instance;
        _us = null;
        if (_order == null) return false;
        for (int i = 0; i < _order.Order.Count; i++)
            if (_order.Order[i] != null && _order.Order[i].isPlayer && _order.Order[i].tf != null) { _us = _order.Order[i]; break; }
        if (_us == null) return false;

        _car = _us.tf.GetComponent<PlayerVehicleController>();
        _tank = _us.tf.GetComponent<FuelTank>();
        _tyres = _us.tf.GetComponent<TireModel>();
        _body = _us.tf.GetComponentInChildren<VehicleDamage>();
        _track = _order.track;
        _lapLength = _order.TrackLength;

        var rd = RaceDirector.Instance;
        bool race = rd != null && rd.isActiveAndEnabled && rd.raceLaps > 0 && !RaceWeekend.IsPracticeLike;
        _raceLaps = race ? rd.raceLaps : 0;
        _lapsRun = race ? rd.LapsRun(_us, _lapLength) : 0f;
        _lapsToGo = race ? PitWallBoard.LapsToGo(_raceLaps, rd.LapsRun(_order.Order[0], _lapLength), _lapsRun) : -1f;
        return true;
    }

    // Litres our car takes to do a lap: in a race, what it has really been burning; in practice, which burns by the
    // clock, worked out from the last lap. 0 = not known.
    float LitresPerLap()
    {
        if (_tank == null) return 0f;
        if (_tank.Planned) return _tank.GreenLitresPerMetre * _lapLength;
        float lap = LastLap(_us, out _);
        return lap > 0f ? _tank.litresPerSecAtFull * 0.75f * _tank.driverBurnScale * TrackConditions.FuelUseMultiplier * lap : 0f;
    }

    // Fuel, then tyres, then one table of the field with both.
    void BuildFuelTyres()
    {
        Heading("Fuel");
        BuildFuel();
        Heading("Tyres");
        BuildTyres();
        BuildFieldTable();
    }

    void BuildFuel()
    {
        if (_tank == null) { Note("No fuel reading", PixelGUI.TextDim); return; }

        float perLap = LitresPerLap();
        float laps = PitWallBoard.LapsOfFuel(_tank.fuelLitres, perLap);
        Pair("Fuel left", $"{_tank.fuelLitres:0.0} L ({Percent(_tank.Fraction)})", _tank.Fraction < 0.15f ? PixelGUI.Danger : PixelGUI.Text);
        if (perLap <= 0f)
        {
            Note(_raceLaps > 0 ? "Burn known from the green" : "Burn known after a timed lap", PixelGUI.TextDim);
        }
        else
        {
            Pair("Burn", $"{perLap:0.00} L a lap", PixelGUI.Text);
            Pair("Laps in the tank", $"{laps:0.0}", PixelGUI.Text);
            if (_lapsToGo >= 0f)
            {
                float spare = laps - _lapsToGo;
                Pair("Laps to go", $"{_lapsToGo:0.0}", PixelGUI.Text);
                Pair("Runs out on", $"Lap {PitWallBoard.RunsDryOnLap(_lapsRun, laps)} (of {_raceLaps})",
                     spare >= 0f ? PixelGUI.Text : PixelGUI.Gold);
                if (spare >= 0f) Note($"Good to the flag, {spare:0.0} laps spare", PixelGUI.Confirm);
                else Note($"{-spare:0.0} laps short of the flag", PixelGUI.Danger);
            }
        }
    }

    // Everybody's tank and tyres. Nobody else's car burns fuel outside a race, so then it is only the tyres.
    void BuildFieldTable()
    {
        bool fuel = _raceLaps > 0;
        _tableTitle = "Field, estimated";
        _headA = fuel ? "Fuel" : "";
        _headB = fuel ? "Out" : "";
        _headC = "Tyres";
        var rd = RaceDirector.Instance;
        float perLap = LitresPerLap();
        float leaderRun = fuel ? rd.LapsRun(_order.Order[0], _lapLength) : 0f;
        ForEachCar((e, us) =>
        {
            string left = "", dry = "";
            var tank = us ? _tank : e.tf.GetComponent<FuelTank>();
            if (fuel)
            {
                left = dry = "--";
                if (tank != null)
                {
                    // A rival's burn is anybody's guess: ours, on what they look to have left.
                    float f = us ? tank.Fraction : PitWallBoard.Rough01(tank.Fraction, e.carNumber + 1);
                    left = us ? Percent(f) : "~" + Percent(f);
                    float inTank = PitWallBoard.LapsOfFuel(f * tank.capacityLitres, perLap);
                    float run = rd.LapsRun(e, _lapLength);
                    int dryLap = PitWallBoard.RunsDryOnLap(run, inTank);
                    if (dryLap > 0)
                        dry = inTank >= PitWallBoard.LapsToGo(_raceLaps, leaderRun, run) ? "Flag" : (us ? "L" : "~L") + dryLap;
                }
            }

            var t = us ? _tyres : e.tf.GetComponent<TireModel>();
            if (t == null) return (left, dry, "--", PixelGUI.Text);
            float l = us ? Life(t) : PitWallBoard.Rough01(Life(t), e.carNumber + 101);
            return (left, dry, us ? Percent(l) : "~" + Percent(l),
                    l < 0.15f ? PixelGUI.Danger : l < 0.35f ? PixelGUI.Gold : PixelGUI.Text);
        });
    }

    // The tyre table's lap times, kept until what the tyres lose here changes.
    static readonly float[] WornLife = { 0.75f, 0.5f, 0.25f, 0f };
    readonly float[] _wornLoss = new float[WornLife.Length];
    float _newLap, _lossFor = -1f;

    void BuildTyres()
    {
        if (_tyres == null) { Note("No tyre reading", PixelGUI.TextDim); return; }

        if (_tyres.BlownTyre >= 0)
            Note(_tyres.BlownTyre == TireModel.FR ? "Right front blown" : "Left front blown", PixelGUI.Danger);
        float life = Life(_tyres);
        Pair("Front", $"L {Percent(1f - _tyres.wear[TireModel.FL])}  R {Percent(1f - _tyres.wear[TireModel.FR])}", PixelGUI.Text);
        Pair("Rear", $"L {Percent(1f - _tyres.wear[TireModel.RL])}  R {Percent(1f - _tyres.wear[TireModel.RR])}", PixelGUI.Text);

        Heading("Lost per lap against a new set");
        EnsureWornLoss();
        if (_newLap <= 0f) Note("No estimate here", PixelGUI.TextDim);
        else
        {
            float now = PitWallPace.LapSeconds(_car, _track, _tyres.WearGrip(1f - life), 0f);
            Pair($"Now, {Percent(life)}", Loss(now - _newLap), PixelGUI.Gold);
            // Two to a line, to leave room for the field.
            for (int i = 0; i < WornLife.Length; i += 2)
                _lines.Add(new Line { left = WornAt(i), right = WornAt(i + 1), colour = PixelGUI.Text, plainLeft = true });
        }
    }

    string WornAt(int i) => $"{Percent(WornLife[i])} {Loss(_wornLoss[i])}";

    static float Life(TireModel t) => Mathf.Clamp01(1f - 0.5f * (t.FrontWear + t.RearWear));

    void EnsureWornLoss()
    {
        float grip = _tyres.WearGrip(0.5f);
        if (Mathf.Approximately(grip, _lossFor) && _newLap > 0f) return;
        _lossFor = grip;
        _newLap = PitWallPace.LapSeconds(_car, _track, 1f, 0f);
        for (int i = 0; i < WornLife.Length; i++)
            _wornLoss[i] = _newLap > 0f ? PitWallPace.LapSeconds(_car, _track, _tyres.WearGrip(1f - WornLife[i]), 0f) - _newLap : 0f;
    }

    void BuildPace()
    {
        float ours = PreviousLap(_us);
        Pair("Our last lap", ours > 0f ? LapTimingManager.Format(ours) : "--", PixelGUI.Text);

        int at = -1;
        var order = _order.Order;
        for (int i = 0; i < order.Count; i++) if (order[i] == _us) { at = i; break; }
        Rival("Car ahead", Neighbour(at, -1), ours);
        Rival("Car behind", Neighbour(at, +1), ours);

        float fastest = float.PositiveInfinity;
        for (int i = 0; i < order.Count; i++)
        {
            if (order[i] == null || order[i].tf == null || AIRetirement.IsOutOfRace(order[i].tf)) continue;
            float lap = PreviousLap(order[i]);
            if (lap > 0f) fastest = Mathf.Min(fastest, lap);
        }

        _tableTitle = "Last lap, running order";
        _headA = "Lap";
        _headB = "To us";
        _headC = "";
        ForEachCar((e, us) =>
        {
            float lap = PreviousLap(e);
            return (lap > 0f ? LapTimingManager.Format(lap) : "--", PitWallBoard.PaceDelta(lap, ours), "",
                    lap > 0f && lap <= fastest ? PixelGUI.Gold : PixelGUI.Text);
        });
    }

    // The car `step` places from row `from` of the running order that is still racing.
    RacePositionTracker.Entry Neighbour(int from, int step)
    {
        if (from < 0) return null;
        var order = _order.Order;
        for (int i = from + step; i >= 0 && i < order.Count; i += step)
            if (order[i] != null && order[i].tf != null && !AIRetirement.IsOutOfRace(order[i].tf)) return order[i];
        return null;
    }

    void Rival(string what, RacePositionTracker.Entry e, float ours)
    {
        Heading(what);
        if (e == null)
        {
            Note("Nobody", PixelGUI.TextDim);
            Note("", PixelGUI.TextDim);   // as many lines as with a car there, so the table below stays put
            return;
        }
        float metres = Mathf.Abs(e.progress - _us.progress);
        int lapsApart = _lapLength > 0f ? Mathf.FloorToInt(metres / _lapLength) : 0;
        string gap = lapsApart > 0 ? $"{lapsApart} lap{(lapsApart > 1 ? "s" : "")}" : $"{metres / Mathf.Max(8f, _us.speedMps):0.0} s";
        Pair($"P{e.position} {NameOf(e)}", gap, PixelGUI.Text);

        // Good news is green whichever side of us it is: a slower car ahead is being caught, a slower one behind is not
        // doing the catching.
        float theirs = PreviousLap(e);
        string lap = LapTimingManager.Format(theirs);
        switch (PitWallBoard.Compare(theirs, ours))
        {
            case PitWallBoard.Pace.Faster: Pair(lap, $"{ours - theirs:0.00} s faster", PixelGUI.Danger); break;
            case PitWallBoard.Pace.Slower: Pair(lap, $"{theirs - ours:0.00} s slower", PixelGUI.Confirm); break;
            case PitWallBoard.Pace.Level: Pair(lap, "Same pace", PixelGUI.Text); break;
            default: Note("No lap to compare", PixelGUI.TextDim); break;
        }
    }

    // The car's previous lap line to line, a stop included, in seconds; -1 before its first.
    static float PreviousLap(RacePositionTracker.Entry e) => TimesOf(e)?.previousLap ?? -1f;

    static LapTimingManager.CarTimes TimesOf(RacePositionTracker.Entry e)
    {
        var lt = LapTimingManager.Instance;
        if (lt == null || e == null) return null;
        for (int i = 0; i < lt.Rows.Count; i++)
            if (lt.Rows[i] != null && lt.Rows[i].tf == e.tf) return lt.Rows[i];
        return null;
    }

    // The previous lap if it was a whole one on the track, in seconds; -1 when the car has not just done one.
    static float LastLap(RacePositionTracker.Entry e, out LapTimingManager.CarTimes times)
    {
        times = TimesOf(e);
        return times != null && PitWallBoard.IsPreviousLap(times.lastLap, Time.time - times.lastLapAt) ? times.lastLap : -1f;
    }

    void BuildDamage()
    {
        float damage = _body != null ? _body.DamageLevel : 0f;
        bool wheelOff = _body != null && _body.WheelsOff > 0;
        Pair("Bodywork damage", Percent(damage), damage < 0.02f ? PixelGUI.Confirm : damage < 0.3f ? PixelGUI.Gold : PixelGUI.Danger);
        if (wheelOff) Pair("Wheels", $"{_body.WheelsOff} off", PixelGUI.Danger);
        if (_car != null)
            Pair("Engine", _car.EngineBlown ? "Blown" : _car.EngineOverheating ? "Overheating" : "OK",
                 _car.EngineBlown ? PixelGUI.Danger : _car.EngineOverheating ? PixelGUI.Gold : PixelGUI.Confirm);

        if (wheelOff || (_car != null && (_car.EngineBlown || _car.TooDamagedToDrive)))
        {
            Note("Can't drive back: needs a tow", PixelGUI.Danger);
            return;
        }
        if (damage < 0.005f)
        {
            Note("Nothing to repair", PixelGUI.Confirm);
            return;
        }

        float loss = DamageLoss(damage);
        Pair("Pace lost", loss > 0f ? Loss(loss) + " a lap" : "--", PixelGUI.Gold);

        // The crew start on the bodywork once the tyres are on, so it is time on top of them.
        Heading("Repair");
        float repair = PitRepair.Seconds(damage);
        float stop = repair + (PitStopController.LastStopSeconds > 0f ? PitStopController.LastStopSeconds : TypicalStopSeconds);
        Pair("Time to repair", PitRepair.Clock(repair), PixelGUI.Text);
        Pair("With tyres", PitRepair.Clock(stop), PixelGUI.Text);
        float lap = GreenLap();
        if (RaceStart.IsCaution)
        {
            // The field is crawling round behind the safety car: the sum below is for a stop under green.
            float cruise = FormationDirector.Instance != null ? FormationDirector.Instance.cruiseMph / 2.237f : 0f;
            if (cruise <= 0f || _lapLength <= 0f) return;
            int down = PitWallBoard.LapsLost(StopCost(stop, cruise), _lapLength / cruise);
            if (down == 0) Note("Under caution: no laps lost", PixelGUI.Confirm);
            else Note($"Puts us {Laps(down)} down, even now", PixelGUI.Gold);
            return;
        }
        float cost = lap > 0f ? StopCost(stop, _lapLength / lap) : 0f;
        if (cost <= 0f) return;
        int lost = PitWallBoard.LapsLost(cost, lap);
        Pair("Lost to the stop", lost > 0 ? Laps(lost) : $"{cost:0} s", lost > 0 ? PixelGUI.Danger : PixelGUI.Text);
        if (_lapsToGo < 0f || loss <= 0f) return;
        float payback = PitWallBoard.PaybackLaps(cost, loss);
        if (payback <= _lapsToGo) Note($"Pays for itself in {Mathf.CeilToInt(payback)} laps", PixelGUI.Confirm);
        else if (PitWallBoard.PaybackLaps(repair, loss) <= _lapsToGo) Note("Fix it at the next stop", PixelGUI.Gold);
        else Note("Not worth fixing", PixelGUI.TextDim);
    }

    float _damageFor = -1f, _damageLoss, _undamagedLap;

    // Seconds a lap this much damage costs, worked out again only when the damage has moved.
    float DamageLoss(float damage)
    {
        if (Mathf.Abs(damage - _damageFor) < 0.005f) return _damageLoss;
        _damageFor = damage;
        _undamagedLap = PitWallPace.LapSeconds(_car, _track, 1f, 0f);
        float bent = PitWallPace.LapSeconds(_car, _track, 1f, damage);
        _damageLoss = _undamagedLap > 0f && bent > 0f ? Mathf.Max(0f, bent - _undamagedLap) : 0f;
        return _damageLoss;
    }

    // Our lap under green, in seconds. 0 = cannot say.
    float GreenLap()
    {
        float lap = LastLap(_us, out var times);
        if (times != null && times.bestLap > 0f) lap = times.bestLap;
        if (lap <= 0f) lap = _undamagedLap;
        return Mathf.Max(0f, lap);
    }

    // Seconds lost coming in rather than staying out, with everybody else going round at `trackMps`. 0 = cannot say.
    float StopCost(float boxSeconds, float trackMps)
    {
        var info = _track != null ? _track.track : null;
        if (info == null || !info.hasPitLane || _lapLength <= 0f || trackMps <= 0f) return 0f;
        float skipped = Mathf.Repeat(info.pitExitDistance - info.PitEntryDistanceOnLap, _lapLength);
        return PitWallBoard.StopCostSeconds(info.PitLaneLength, info.pitSpeedLimit / 2.237f, boxSeconds, skipped, trackMps);
    }

    // ---- lines and rows ---------------------------------------------------------------------------------

    void Pair(string left, string right, Color colour) => _lines.Add(new Line { left = left, right = right, colour = colour });
    void Note(string text, Color colour) => _lines.Add(new Line { left = text, colour = colour });
    void Heading(string text) => _lines.Add(new Line { left = text, heading = true });

    // A table row for every car still racing, in running order: ours green, our team-mates' blue, but for a figure with a
    // colour of its own (worn tyres, the quickest lap).
    void ForEachCar(System.Func<RacePositionTracker.Entry, bool, (string a, string b, string c, Color colour)> read)
    {
        var order = _order.Order;
        var ourLabel = _us.tf.GetComponent<DriverLabel>();
        int ourTeam = ourLabel != null && ourLabel.teamId >= 0 ? ourLabel.teamId : 0;   // team 0 is the player's
        for (int i = 0; i < order.Count; i++)
        {
            var e = order[i];
            if (e == null || e.tf == null || AIRetirement.IsOutOfRace(e.tf)) continue;
            bool us = e == _us;
            var label = e.tf.GetComponent<DriverLabel>();
            bool teamMate = !us && label != null && label.teamId == ourTeam;
            var (a, b, c, colour) = read(e, us);
            if (us) _ourRow = _rows.Count;
            Color plain = us ? PixelGUI.Confirm : teamMate ? PixelGUI.Info : PixelGUI.Text;
            _rows.Add(new Row
            {
                pos = "P" + e.position, name = NameOf(e), a = a, b = b, c = c,
                nameColour = us || teamMate ? plain : colour,
                colour = us || colour == PixelGUI.Text ? plain : colour,
            });
        }
    }

    static string NameOf(RacePositionTracker.Entry e) =>
        string.IsNullOrEmpty(e.name) ? "?" : e.name.Length > NameChars ? e.name.Substring(0, NameChars) : e.name;

    static string Percent(float v01) => Mathf.RoundToInt(Mathf.Clamp01(v01) * 100f) + "%";
    static string Laps(int laps) => laps == 1 ? "1 lap" : $"{laps} laps";
    static string Loss(float seconds) => $"+{Mathf.Max(0f, seconds):0.00} s";

    static float LineH(GUIStyle s) => s.fontSize + PixelGUI.Px(2f);

    static float Width(GUIStyle s, string text) =>
        string.IsNullOrEmpty(text) ? 0f : Mathf.Ceil(s.CalcSize(PixelGUI.TempContent(text)).x);

    static void Draw(Rect r, string text, GUIStyle style, Color? colour, TextAnchor align)
    {
        if (string.IsNullOrEmpty(text)) return;
        var wasColour = style.normal.textColor;
        var wasAlign = style.alignment;
        var wasWrap = style.wordWrap;
        if (colour.HasValue) style.normal.textColor = colour.Value;
        style.alignment = align;
        style.wordWrap = false;
        GUI.Label(r, text, style);
        style.normal.textColor = wasColour;
        style.alignment = wasAlign;
        style.wordWrap = wasWrap;
    }
}
