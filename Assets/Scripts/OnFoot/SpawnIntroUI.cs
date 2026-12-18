using System.Collections.Generic;
using System.Text;
using UnityEngine;

// Spawn-in presentation for the on-foot scene open. Two jobs:
//  1. A brief centred title card: "<Track Name> - <Spawn Point Label>" (e.g. "Watkins Glen - Paddock"),
//     fading in, holding, fading out.
//  2. Objective markers for key things (currently the parked car). While the target is on screen the
//     marker floats over it; once it's off screen the marker clamps to the screen edge with an arrow
//     pointing at the target, a live distance label ("100m") and an icon of the target's sprite —
//     for the car that's its actual paint scheme.
// Created by PitLaneStart at spawn; markers are removed as their objective completes (car entered).
public class SpawnIntroUI : MonoBehaviour
{
    [Header("Title Card")]
    public float titleFadeIn = 0.4f;
    public float titleHold = 2.6f;
    public float titleFadeOut = 0.9f;
    public int titleFontSize = 40;

    [Header("Markers")]
    [Tooltip("Distance (px) the edge-clamped marker sits in from the screen border.")]
    public float edgeMargin = 64f;
    [Tooltip("Icon size (px, longest side).")]
    public float iconSize = 44f;
    [Tooltip("Don't show a marker's distance label when the target is closer than this (m).")]
    public float distanceLabelMinMetres = 15f;
    [Tooltip("Distance (px) a marker's name and distance labels keep from the screen border. They are pulled in off the edge rather than clipped.")]
    public float labelScreenPad = 12f;
    [Tooltip("Draw the walking objective as the fixed corner widget (ObjectiveWidget: a boxed 360 arrow, name and " +
             "metres) instead of the edge marker that rides round the screen border toward the target. Off: the " +
             "objective uses the same edge marker as the optional ones (Josh preferred it, 2026-11-29).")]
    public bool objectiveCornerWidget = false;

    [Header("Marker Fly-In")]
    [Tooltip("A marker starts oversized in the middle of the screen and flies out to its resting spot, to pull the eye toward the objective. Seconds that move takes.")]
    public float markerIntroTime = 0.7f;
    [Tooltip("Size multiplier at the start of the fly-out.")]
    public float markerIntroScale = 3f;

    class Marker
    {
        public Transform target;
        // Where the icon was last drawn, in GUI space, so a tap on it can be recognised. Empty until the
        // marker has settled — a marker mid-fly-out is not something anybody is aiming at.
        public Rect hitRect;
        public Sprite icon;
        public float hideWithinMetres;
        public float introTimer;
        // What this one is for ("Your car", "Sponsor photo shoot"), drawn under the icon, and which
        // objective outranks which when more than one is registered.
        public string label;
        public int priority;

        // A companion is not an objective — it is a person, and it is drawn ALONGSIDE whatever the player
        // is due at rather than competing with it for the one slot. Only while they are off screen: a
        // pointer to someone you can already see is clutter.
        public bool companion;
        public Color tint;

        // Measured from this rather than the on-foot player, for a marker that is driven to — the pit box
        // on the way down pit road. The walker is switched off in the car and left where they got in, so
        // their distance means nothing there. Such a marker always shows its distance: on approach every
        // metre is the point of it.
        public Transform measureFrom;
    }

    // The one on screen. The weekend's objectives hang their markers on it rather than drawing a second
    // set of arrows over the top of these.
    public static SpawnIntroUI Instance { get; private set; }

    // Somebody clicked or tapped a marker. The objective strip listens for this: the marker is the thing
    // on screen that stands for "where you are due", so poking it is the natural way to ask what it is
    // again once the strip that said so has timed out.
    public static event System.Action<Transform> MarkerClicked;

    [Tooltip("Minimum size (px) of a marker's tap target. A 44px icon is a small thing to hit on a phone, " +
             "so the hit box is grown to this regardless of how the icon is drawn.")]
    public float markerTapSize = 64f;

    // Draw the card in FRONT of the screen wipe instead of under it, and drop the markers while doing so.
    //
    // For the one moment the game opens on a black screen with an alarm going off: where you are and what
    // day it is is the first thing the player should be reading, and under a full-alpha ScreenFade it is
    // simply not on screen. Objective arrows are left out of that — a pointer to a car nobody can see yet
    // is furniture floating in the dark. Off for everything else, because a wipe that something draws
    // through is not a wipe.
    [HideInInspector] public bool overFade;

    // The two places this UI can sit in the IMGUI stack. Lower draws in front, so the over-black card has
    // to be UNDER ScreenFade's wipe depth to be read off a black screen; the ordinary card takes the
    // default and lets the wipe cover it like everything else.
    public const int FrontOfFadeDepth = ScreenFade.WipeDepth - 100;
    public const int NormalDepth = 0;

    // What the card said when the scene opened — the track, and the day and time the weekend is at. Kept
    // apart from the live title because that gets reused as an objective banner, and "where am I and when
    // is it" is worth being able to ask for later.
    public string SpawnTitle { get; private set; }
    public string SpawnSubtitle { get; private set; }

    string _title;
    string _subtitle;
    float _titleTimer;
    Transform _player;
    readonly List<Marker> _markers = new();
    GUIStyle _titleStyle, _distStyle, _captionStyle;
    Texture2D _px, _arrow;

    public static SpawnIntroUI Create(string title, Transform player, string subtitle = "")
    {
        var go = new GameObject("SpawnIntroUI");
        var ui = go.AddComponent<SpawnIntroUI>();
        ui._title = title;
        ui._subtitle = subtitle;
        ui.SpawnTitle = title;
        ui.SpawnSubtitle = subtitle;
        ui._player = player;
        Instance = ui;
        return ui;
    }

    void OnDestroy() { if (Instance == this) Instance = null; }

    // Register - or re-describe - the marker for a target. One entry per transform: a booking whose venue
    // is the player's own car used to stack a second marker on top of the spawn's, so the same object
    // carried two icons and two distances.
    public void AddMarker(Transform target, Sprite icon, float hideWithinMetres = 0f,
                          string label = "", int priority = 0, Transform measureFrom = null)
    {
        if (target == null) return;

        for (int i = 0; i < _markers.Count; i++)
        {
            if (_markers[i].target != target) continue;
            _markers[i].icon = icon;
            _markers[i].hideWithinMetres = hideWithinMetres;
            _markers[i].label = label;
            _markers[i].priority = priority;
            _markers[i].measureFrom = measureFrom;
            return;   // introTimer is kept: re-describing is not a reason to fly in again, PulseMarker is
        }

        _markers.Add(new Marker
        {
            target = target,
            icon = icon,
            hideWithinMetres = hideWithinMetres,
            label = label,
            priority = priority,
            measureFrom = measureFrom,
        });
    }

    // The marker UI without a title card, for things that mark somewhere from the car — a race with no
    // pit-lane walk-up has never stood one up.
    public static SpawnIntroUI Ensure()
    {
        if (Instance != null) return Instance;
        var go = new GameObject("SpawnIntroUI");
        Instance = go.AddComponent<SpawnIntroUI>();
        return Instance;
    }

    public bool HasMarker(Transform target)
    {
        for (int i = 0; i < _markers.Count; i++)
            if (_markers[i].target == target) return true;
        return false;
    }

    // Whoever this marker's distance is measured from: its own measureFrom, else the walker.
    Transform From(Marker m) => m.measureFrom != null ? m.measureFrom : _player;

    // Someone to keep track of, rather than somewhere to be.
    //
    // The objective slot is deliberately single — two identical pips read as a guess about which one you
    // are due at — but the other player in a co-op career is a different question from "where am I due
    // next", and both answers are wanted at once. So companions live outside that contest: drawn in their
    // own tint, captioned with who they are, and only while they are off screen.
    public void AddCompanionMarker(Transform target, Sprite icon, string label, Color tint)
    {
        if (target == null) return;

        for (int i = 0; i < _markers.Count; i++)
        {
            if (_markers[i].target != target) continue;
            _markers[i].icon = icon;
            _markers[i].label = label;
            _markers[i].tint = tint;
            _markers[i].companion = true;
            return;
        }

        _markers.Add(new Marker
        {
            target = target,
            icon = icon,
            label = label,
            tint = tint,
            companion = true,
        });
    }

    public void RemoveMarker(Transform target)
    {
        _markers.RemoveAll(m => m.target == target);
    }

    // Replay a marker's fly-in. Called when a beat ends and its objective becomes the live one, so the
    // eye gets pulled from the middle of the screen out to the direction the player has to walk.
    public void PulseMarker(Transform target)
    {
        for (int i = 0; i < _markers.Count; i++)
            if (_markers[i].target == target) _markers[i].introTimer = 0f;
    }

    // True while the card on screen is still playing. Anything that wants the banner for its own message
    // waits for this rather than cutting the card off mid-sentence — the first thing the player reads on
    // arriving should be where they are and what day it is.
    public bool TitleBusy => !string.IsNullOrEmpty(_title) &&
                             _titleTimer < titleFadeIn + titleHold + titleFadeOut;

    // Put a message on the card from anywhere, standing the UI up first if the scene never spawned one —
    // a garage or a factory has no PitLaneStart to make it. Deliberately does not touch SpawnTitle: that
    // is the record of where the player came in, not of the last thing announced.
    public static SpawnIntroUI Banner(string text, string subtitle = "")
    {
        var ui = Instance;
        if (ui == null)
        {
            var go = new GameObject("SpawnIntroUI");
            ui = go.AddComponent<SpawnIntroUI>();
            Instance = ui;
        }
        if (ui._player == null && OnFootController.Current != null) ui._player = OnFootController.Current.transform;
        ui.ShowTitle(text, subtitle);
        return ui;
    }

    // Re-use the title card as an objective banner ("HEAD TO YOUR CAR") — same fade-in/hold/fade-out,
    // restarted from the top. Called when a beat finishes and the player needs pointing at the next thing.
    public void ShowTitle(string text, string subtitle = "")
    {
        _title = text;
        _subtitle = subtitle;
        _titleTimer = 0f;
    }

    // "WatkinsGlen" -> "Watkins Glen". For scene/asset names used as a title fallback.
    public static string Nicify(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        var sb = new StringBuilder(s.Length + 4);
        for (int i = 0; i < s.Length; i++)
        {
            if (i > 0 && char.IsUpper(s[i]) && char.IsLower(s[i - 1])) sb.Append(' ');
            sb.Append(s[i]);
        }
        return sb.ToString();
    }

    void Update()
    {
        _titleTimer += Time.unscaledDeltaTime; // title keeps its rhythm even if the game gets paused
        for (int i = 0; i < _markers.Count; i++) _markers[i].introTimer += Time.unscaledDeltaTime;
    }

    void OnGUI()
    {
        if (RacePauseMenu.IsPaused) return;
        EnsureAssets();

        // Set explicitly both ways, because a depth set once sticks to this script for every frame after it.
        GUI.depth = overFade ? FrontOfFadeDepth : NormalDepth;

        if (overFade) { DrawTitle(); return; }

        // The satnav is a whole screen of its own; markers pointing at the paddock behind it are noise there.
        bool markers = !TravelMapScreen.IsOpen;
        if (markers) DrawMarkers();
        DrawTitle();
        if (markers) StepMarkerClicks();
    }

    // A press inside a settled marker's box is a press ON that marker. Done after drawing because the
    // boxes are worked out as each one is drawn, and read off the same IMGUI event stream the rest of the
    // HUD uses — so a touch counts the same as a mouse click.
    void StepMarkerClicks()
    {
        var e = Event.current;
        if (e == null || e.type != EventType.MouseDown || e.button != 0) return;

        for (int i = 0; i < _markers.Count; i++)
        {
            var m = _markers[i];
            if (m.target == null || m.hitRect.width <= 0f) continue;
            if (!m.hitRect.Contains(e.mousePosition)) continue;
            MarkerClicked?.Invoke(m.target);
            e.Use();
            return;
        }
    }

    void DrawTitle()
    {
        if (string.IsNullOrEmpty(_title)) return;
        float total = titleFadeIn + titleHold + titleFadeOut;
        if (_titleTimer >= total) return;

        float a;
        if (_titleTimer < titleFadeIn) a = _titleTimer / Mathf.Max(0.01f, titleFadeIn);
        else if (_titleTimer < titleFadeIn + titleHold) a = 1f;
        else a = 1f - (_titleTimer - titleFadeIn - titleHold) / Mathf.Max(0.01f, titleFadeOut);

        var rect = new Rect(0f, Screen.height * 0.30f - 30f, Screen.width, 60f);
        var shadow = rect; shadow.x += 2f; shadow.y += 2f;
        var prev = _titleStyle.normal.textColor;
        _titleStyle.normal.textColor = new Color(PixelGUI.Ink.r, PixelGUI.Ink.g, PixelGUI.Ink.b, 0.9f * a);
        GUI.Label(shadow, _title, _titleStyle);
        _titleStyle.normal.textColor = new Color(PixelGUI.Text.r, PixelGUI.Text.g, PixelGUI.Text.b, a);
        GUI.Label(rect, _title, _titleStyle);
        _titleStyle.normal.textColor = prev;

        // The line under the name: the day and the time you have arrived at. A weekend is a schedule, and
        // the card is the first place the player is told where they are in it.
        if (string.IsNullOrEmpty(_subtitle)) return;

        var under = new Rect(rect.x, rect.yMax - 6f, rect.width, 24f);
        var underShadow = under; underShadow.x += 2f; underShadow.y += 2f;
        var wasSub = _distStyle.normal.textColor;
        var wasAlign = _distStyle.alignment;
        _distStyle.alignment = TextAnchor.UpperCenter;
        _distStyle.normal.textColor = new Color(PixelGUI.Ink.r, PixelGUI.Ink.g, PixelGUI.Ink.b, 0.9f * a);
        GUI.Label(underShadow, _subtitle, _distStyle);
        _distStyle.normal.textColor = new Color(PixelGUI.Gold.r, PixelGUI.Gold.g, PixelGUI.Gold.b, a);
        GUI.Label(under, _subtitle, _distStyle);
        _distStyle.normal.textColor = wasSub;
        _distStyle.alignment = wasAlign;
    }

    void DrawMarkers()
    {
        // Every box is re-earned each pass. A marker that is not drawn this frame — off the live slot, or
        // a companion the player can already see — must not leave a live tap target behind it.
        for (int i = 0; i < _markers.Count; i++) _markers[i].hitRect = default;

        var cam = Camera.main;
        if (cam == null) return;

        var live = Live();
        if (live != null) DrawMarker(live, cam, offScreenOnly: false);

        // Companions on top of the objective, not instead of it.
        for (int i = 0; i < _markers.Count; i++)
        {
            var c = _markers[i];
            if (!c.companion || c.target == null || From(c) == null) continue;
            DrawMarker(c, cam, offScreenOnly: true);
        }
    }

    void DrawMarker(Marker m, Camera cam, bool offScreenOnly)
    {
        float dist = Vector2.Distance(From(m).position, m.target.position);

        Vector3 sp = cam.WorldToScreenPoint(m.target.position);
        Vector2 gui = new Vector2(sp.x, Screen.height - sp.y); // GUI space runs y-down

        bool onScreen = sp.z > 0f &&
                        gui.x >= edgeMargin && gui.x <= Screen.width - edgeMargin &&
                        gui.y >= edgeMargin && gui.y <= Screen.height - edgeMargin;

        // You can see them; you do not need an arrow telling you where they are.
        if (offScreenOnly && onScreen) return;

        if (UsesWidget(m)) { DrawWidgetMarker(m, cam, gui, onScreen, dist); return; }

        // Where the marker lives once it has settled, plus the direction it points when edge-clamped.
        Vector2 rest;
        Vector2 dir = Vector2.zero;
        if (onScreen)
        {
            rest = new Vector2(gui.x, gui.y - iconSize);
        }
        else
        {
            // Clamp to the screen edge; the arrow points from the marker toward the real position.
            rest = new Vector2(
                Mathf.Clamp(gui.x, edgeMargin, Screen.width - edgeMargin),
                Mathf.Clamp(gui.y, edgeMargin, Screen.height - edgeMargin));
            dir = gui - rest;
            if (dir.sqrMagnitude < 1f) dir = Vector2.right;
        }

        // Fly-in: oversized in the middle of the screen, then shrinking and sliding out to `rest`.
        // Eased so it leaves the centre fast and settles softly at the edge.
        float t = markerIntroTime > 0f ? Mathf.Clamp01(m.introTimer / markerIntroTime) : 1f;
        float ease = 1f - (1f - t) * (1f - t);
        bool settled = t >= 1f;
        float scale = Mathf.Lerp(markerIntroScale, 1f, ease);
        Vector2 pos = settled
            ? rest
            : Vector2.Lerp(new Vector2(Screen.width * 0.5f, Screen.height * 0.5f), rest, ease);

        // Arrow, caption and distance are read-at-a-glance detail - they'd only be clutter mid-flight.
        if (settled && dir != Vector2.zero)
        {
            float ang = Mathf.Atan2(dir.y, dir.x) * Mathf.Rad2Deg; // GUI degrees, y-down
            Vector2 arrowPos = pos + dir.normalized * (iconSize * 0.5f + 12f);
            var mtx = GUI.matrix;
            GUIUtility.RotateAroundPivot(ang, arrowPos);
            GUI.color = Tint(m);
            GUI.DrawTexture(new Rect(arrowPos.x - 11f, arrowPos.y - 11f, 22f, 22f), _arrow);
            GUI.matrix = mtx;
        }

        DrawIcon(pos, m.icon, scale, Tint(m));

        // Only a settled marker is a target: one still flying out from the centre is moving under the
        // finger, and its box would be over the middle of the screen where nobody is aiming.
        if (settled)
        {
            float tap = Mathf.Max(iconSize, markerTapSize);
            m.hitRect = new Rect(pos.x - tap * 0.5f, pos.y - tap * 0.5f, tap, tap);
        }
        else m.hitRect = default;

        if (settled)
        {
            // What it is, then how far away. An unlabelled pip is a guess.
            string distanceText = (!onScreen || dist >= distanceLabelMinMetres || m.measureFrom != null)
                ? $"{Mathf.RoundToInt(dist)}m"
                : null;
            DrawLabels(pos, dir, m.label, distanceText);
        }

        GUI.color = Color.white;
    }

    // The objective while walking, reshaped to the Draftmaster3_UI_Unity design (Liaison_PC, 2026-11-11):
    // where to go and how far is ObjectiveWidget in the corner — a boxed arrow pointing the way, the
    // objective's name and the metres left — rather than an icon pinned to whichever screen edge the target
    // is past. The icon still floats over the target while it is in view, so the thing itself is marked,
    // and the fly-in still pulls the eye: out to the target when it is on screen, into the widget's box
    // when it is not.
    //
    // Only for the objective (companions keep their edge pips, they are people, not places) and only on
    // foot: a marker measured from the car (the pit box on the way down pit road) keeps the old drawing,
    // and the corner is the race HUD's while driving.
    //
    // Off by default since 2026-11-29 (objectiveCornerWidget): the edge marker reads better.
    bool UsesWidget(Marker m) =>
        objectiveCornerWidget && !m.companion && m.measureFrom == null && OnFootController.Current != null;

    void DrawWidgetMarker(Marker m, Camera cam, Vector2 targetGui, bool onScreen, float dist)
    {
        // Which way to walk: from the player to the target, as the screen sees it.
        Vector2 dir = Vector2.zero;
        var from = From(m);
        if (from != null)
        {
            Vector3 fp = cam.WorldToScreenPoint(from.position);
            dir = targetGui - new Vector2(fp.x, Screen.height - fp.y);
        }

        var widget = ObjectiveWidget.Draw(m.label, $"{Mathf.RoundToInt(dist)} m", dir);
        m.hitRect = widget;

        float t = markerIntroTime > 0f ? Mathf.Clamp01(m.introTimer / markerIntroTime) : 1f;
        float ease = 1f - (1f - t) * (1f - t);
        bool settled = t >= 1f;
        if (settled && !onScreen) return;   // nothing to float over; the widget says it all

        // Box of the widget's arrow: where an off-screen objective's icon flies in to.
        var into = new Vector2(widget.x + PixelGUI.Px(14f), widget.center.y);
        Vector2 rest = onScreen ? new Vector2(targetGui.x, targetGui.y - iconSize) : into;
        Vector2 pos = settled ? rest : Vector2.Lerp(new Vector2(Screen.width * 0.5f, Screen.height * 0.5f), rest, ease);
        float scale = Mathf.Lerp(markerIntroScale, onScreen ? 1f : 0.5f, ease);
        DrawIcon(pos, m.icon, scale, Tint(m));
        GUI.color = Color.white;
    }

    // The one objective on screen.
    //
    // Two markers up at once - the car from the pit-lane spawn and whatever the weekend has booked - read
    // as two identical pips with no way to tell them apart, and the player is only ever due at one of them.
    // Highest priority wins, most recently added on a tie, so a booking displaces the standing "get in your
    // car" and hands it straight back when the booking is done.
    Marker Live()
    {
        Marker best = null;
        for (int i = 0; i < _markers.Count; i++)
        {
            var m = _markers[i];
            if (m.target == null || m.companion) continue;   // companions draw themselves, see DrawMarkers
            if (best == null || m.priority >= best.priority) best = m;
        }

        // Close enough that the marker would be sat on top of the thing it points at: draw nothing, rather
        // than falling through to the objective underneath and sending the player back across the paddock
        // the moment they arrive.
        if (best == null) return null;
        var from = From(best);
        if (from == null) return null;
        if (best.hideWithinMetres > 0f &&
            Vector2.Distance(from.position, best.target.position) < best.hideWithinMetres) return null;

        return best;
    }

    // The marker's name and distance, placed so both are always fully on screen.
    //
    // A marker clamped to the BOTTOM edge has no room under it, and the two lines that used to be drawn
    // there went off the bottom of the screen — the one place a label is guaranteed to be needed, because
    // an edge-clamped marker is by definition pointing at something you cannot see. So the block flips: it
    // sits above the icon in the bottom half of the screen and below it in the top half, always toward the
    // middle. Then it is clamped into the frame on both axes, and the caption's box is measured rather
    // than assumed 320px wide, so a long name near the left or right edge is pulled in instead of running
    // off the side.
    void DrawLabels(Vector2 iconPos, Vector2 arrowDir, string caption, string distance)
    {
        bool hasCaption = !string.IsNullOrEmpty(caption);
        bool hasDistance = !string.IsNullOrEmpty(distance);
        if (!hasCaption && !hasDistance) return;

        float captionH = hasCaption ? PixelGUI.LineH : 0f;
        float distanceH = hasDistance ? DistanceLineH : 0f;
        float blockH = captionH + distanceH;

        bool above = iconPos.y > Screen.height * 0.5f;
        float gap = iconSize * 0.72f;

        // The arrow sits on the side the target is on. When the labels want that same side, they go out
        // past it rather than through it.
        bool arrowUp = arrowDir.y < 0f, arrowDown = arrowDir.y > 0f;
        if (arrowDir != Vector2.zero && ((above && arrowUp) || (!above && arrowDown))) gap += 26f;

        float top = above ? iconPos.y - gap - blockH : iconPos.y + gap;
        top = Mathf.Clamp(top, labelScreenPad, Mathf.Max(labelScreenPad, Screen.height - labelScreenPad - blockH));

        if (hasCaption)
        {
            DrawCaption(new Vector2(iconPos.x, top), caption);
            top += captionH;
        }
        if (hasDistance) DrawDistance(new Vector2(iconPos.x, top), distance);
    }

    // One line of the distance readout, in the face it is actually set in.
    float DistanceLineH => _distStyle != null ? _distStyle.fontSize + PixelGUI.Px(4f) : PixelGUI.DataLineH;

    // Pull a label's box in off the screen edge. Measured on the box, not the text's anchor point: a name
    // centred on a marker 20px from the right edge is half off screen however the marker is clamped. One
    // wider than the whole screen is centred and lets both ends run, which is the least bad answer.
    float ClampLabelCentre(float centreX, float width)
    {
        float half = width * 0.5f;
        float min = labelScreenPad + half;
        float max = Screen.width - labelScreenPad - half;
        return max < min ? Screen.width * 0.5f : Mathf.Clamp(centreX, min, max);
    }

    // The marker's name, sat under its icon. Overflows its box rather than wrapping: a caption is one short
    // line by construction, and a wrapped one would collide with the distance readout under it.
    void DrawCaption(Vector2 pos, string text)
    {
        float w = Mathf.Ceil(_captionStyle.CalcSize(PixelGUI.TempContent(text)).x) + PixelGUI.Px(4f);
        var r = new Rect(ClampLabelCentre(pos.x, w) - w * 0.5f, pos.y, w, PixelGUI.LineH);
        var shadow = r; shadow.x += PixelGUI.Px(1f); shadow.y += PixelGUI.Px(1f);
        var prev = _captionStyle.normal.textColor;
        _captionStyle.normal.textColor = PixelGUI.Ink;
        GUI.Label(shadow, text, _captionStyle);
        _captionStyle.normal.textColor = prev;
        GUI.Label(r, text, _captionStyle);
    }

    // Icon centred on pos, aspect kept, over a soft dark backing plate. `sizeMul` drives the fly-in.
    // A marker's colour. Objectives are left exactly as they were; only a companion carries a tint, and a
    // companion added before anyone set one still reads as white rather than invisible.
    static Color Tint(Marker m) => m.companion && m.tint.a > 0f ? m.tint : Color.white;

    void DrawIcon(Vector2 pos, Sprite icon, float sizeMul = 1f, Color? tint = null)
    {
        float size = iconSize * sizeMul;
        float plate = size + 10f * sizeMul;
        // Opaque plate with a cream keyline, the kit's slot treatment: a translucent black square behind a
        // pixel icon picks up whatever is under it and the icon loses its edge.
        float b = PixelGUI.Px(1f);
        var plateRect = new Rect(pos.x - plate * 0.5f, pos.y - plate * 0.5f, plate, plate);
        PixelGUI.Fill(new Rect(plateRect.x - b, plateRect.y - b, plateRect.width + b * 2f, plateRect.height + b * 2f),
                      PixelGUI.Text);
        PixelGUI.Fill(plateRect, PixelGUI.PlateDeep);
        GUI.color = tint ?? Color.white;

        if (icon == null) return;
        Rect tr = icon.textureRect;
        float scale = size / Mathf.Max(tr.width, tr.height);
        float w = tr.width * scale, h = tr.height * scale;
        Rect uv = new Rect(tr.x / icon.texture.width, tr.y / icon.texture.height,
                           tr.width / icon.texture.width, tr.height / icon.texture.height);
        GUI.DrawTextureWithTexCoords(new Rect(pos.x - w * 0.5f, pos.y - h * 0.5f, w, h), icon.texture, uv);
    }

    void DrawDistance(Vector2 pos, string text)
    {
        float w = Mathf.Max(PixelGUI.Px(24f), Mathf.Ceil(_distStyle.CalcSize(PixelGUI.TempContent(text)).x) + PixelGUI.Px(4f));
        var r = new Rect(ClampLabelCentre(pos.x, w) - w * 0.5f, pos.y, w, DistanceLineH);
        var shadow = r; shadow.x += PixelGUI.Px(1f); shadow.y += PixelGUI.Px(1f);
        var prev = _distStyle.normal.textColor;
        _distStyle.normal.textColor = PixelGUI.Ink;
        GUI.Label(shadow, text, _distStyle);
        _distStyle.normal.textColor = prev;
        GUI.Label(r, text, _distStyle);
    }

    void EnsureAssets()
    {
        if (_titleStyle == null)
        {
            // Silkscreen for the location title, VT323 for the distance readouts. Both sized off the kit's
            // cells rather than titleFontSize's raw pixels, so they stay crisp at any display scale.
            _titleStyle = new GUIStyle(PixelGUI.Heading)
            {
                fontSize = 16 * PixelGUI.Scale,
                alignment = TextAnchor.MiddleCenter,
            };
            _titleStyle.normal.textColor = PixelGUI.Text;
            _distStyle = new GUIStyle(PixelGUI.Data) { alignment = TextAnchor.MiddleCenter };
            _captionStyle = new GUIStyle(PixelGUI.HeadingSmall)
            {
                alignment = TextAnchor.UpperCenter,
                wordWrap = false,
                clipping = TextClipping.Overflow,
            };
        }
        if (_px == null)
        {
            _px = new Texture2D(1, 1);
            _px.SetPixel(0, 0, Color.white);
            _px.Apply();
        }
        if (_arrow == null) _arrow = BuildArrowTexture();
    }

    // A small right-pointing triangle, white on transparent. Rotated at draw time.
    static Texture2D BuildArrowTexture()
    {
        const int n = 24;
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
        var clear = new Color(0f, 0f, 0f, 0f);
        for (int y = 0; y < n; y++)
        {
            for (int x = 0; x < n; x++)
            {
                // Triangle: base on the left edge, tip at the right middle.
                float fx = x / (n - 1f);
                float fy = Mathf.Abs(y - (n - 1) * 0.5f) / ((n - 1) * 0.5f); // 0 centre .. 1 edge
                bool inside = fy <= 1f - fx;
                tex.SetPixel(x, y, inside ? Color.white : clear);
            }
        }
        tex.Apply();
        tex.filterMode = FilterMode.Point;   // hard edges, like everything else drawn here
        return tex;
    }
}
