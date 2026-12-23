using System;
using System.Collections.Generic;
using Draftmaster.Controls;
using Draftmaster.MasterDraft;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// MASTER DRAFT's front door and its daily systems (Core/Retention), in the Draftmaster3_UI_Unity design's language
// (the dark header bar and the bottom tab bar of Reference/Collection_PC, the sealed-pack art of PackSealed_PC):
//
//  * The chrome: a header bar (screen title on the left, unopened packs and coins on the right) and a bottom tab
//    bar with an icon per screen and a red count badge where something is waiting to be claimed.
//  * Home, the hub the mode opens on: the player plate (level, streak), the seven-day reward calendar, the free-pack
//    timer, a big Go Racing button, today's three missions, the season track and the trophy cabinet.
//  * Packs: the free pack, the unopened pile, the Standard Pack to buy, the Starter Pack until it's opened.
//  * Overlays: Daily (the welcome popup on the first visit of a day), Reward (what a claim paid, the coins counting
//    up over a burst), Season (all thirty tiers) and Trophies.
//
// Every claim goes through the backend (IMasterDraftBackend.Claim) - nothing here changes the profile itself.
public partial class MasterDraftUI
{
    static class HubStyle
    {
        static Color Hex(uint rgba) => new Color32((byte)(rgba >> 24), (byte)(rgba >> 16), (byte)(rgba >> 8), (byte)rgba);

        public static readonly Color Panel = Hex(0x161b29ff);
        public static readonly Color PanelDeep = Hex(0x10131dff);
        public static readonly Color Badge = Hex(0xd8432fff);
        public static readonly Color Red = Hex(0xc4452fff);
        public static readonly Color RedDeep = Hex(0x8e2f20ff);
        public static readonly Color Grey = Hex(0x3a4152ff);
        public static readonly Color Bronze = Hex(0xc07a45ff);
        public static readonly Color Silver = Hex(0xc8cdd8ff);
        public static readonly Color Medal = Hex(0xe8b13cff);
        public static readonly Color BurstA = Hex(0x2a1c48ff);
        public static readonly Color BurstB = Hex(0x1b1430ff);
        public static readonly Color Dim = new Color(0f, 0f, 0f, 0.72f);
        public static readonly Color Milestone = Hex(0x221838ff);
        public static readonly Color PackFoil = Hex(0x5b3a92ff);

        public static Color TierColour(int tier) => tier >= 3 ? Medal : tier == 2 ? Silver : tier == 1 ? Bronze : CollectionStyle.LockedMark;
    }

    const float ChromeHeaderH = 30f, TabBarH = 30f, TabCapW = 24f;
    static readonly Vector2 TallContentPos = new Vector2(20f, -36f), TallContentSize = new Vector2(600f, 268f);

    static readonly string[] TabIcons = { "flag", "wrench-set", "trophy", "headset", null };   // null = the pack glyph

    RectTransform _header, _headerRight, _modalLayer;
    readonly List<(TMP_Text label, Func<string> text)> _liveTexts = new();
    readonly List<GameObject> _blinkers = new();
    float _liveNext, _blinkNext;
    bool _blinkOn = true;
    string _liveSignature;

    // The reward popup's queue, and where it goes back to.
    class RewardShow { public string title; public RewardBundle reward; }
    readonly Queue<RewardShow> _rewards = new();
    Overlay _rewardReturn = Overlay.None;
    float _rewardTime;
    TMP_Text _rewardCoins;
    int _rewardCoinTarget;

    static DateTime LocalNow => LocalMasterDraftBackend.LocalNow;
    static DateTime UtcNow => LocalMasterDraftBackend.UtcNow;
    int Today => DraftClock.Day(LocalNow);

    bool TallLayout => _overlay == Overlay.None && (_tab == Tab.Home || _tab == Tab.Packs)
                       || _overlay == Overlay.Season || _overlay == Overlay.Trophies
                       || (_overlay == Overlay.Daily || _overlay == Overlay.Reward) && (_tab == Tab.Home || _tab == Tab.Packs);

    // ------------------------------------------------------------------ the header's size

    // The header bar - the menu's, Card Detail's and Open Packs' - is drawn bigger on a phone, off the screen's size
    // (HandheldType.HeaderRatio), its small Silkscreen values go to the data face and its Exit / Back plate gets
    // taller. What is under it moves down by HeaderExtra.
    //
    // Lays the header out for a phone (or not) whatever the device: previews and tests. Null = PixelGUI.Handheld.
    public bool? ForceHandheld { get => _forceHandheld; set { _forceHandheld = value; if (_root != null) Rebuild(); } }
    bool? _forceHandheld;

    float _headerScale = 1f;
    float _headerRightX;   // left edge of the coins and packs, from their right margin (<= 0)
    public float HeaderScale => _headerScale;
    bool BigHeader => _headerScale > 1f;
    float HeaderExtra => Mathf.Ceil(ChromeHeaderH * _headerScale - 0.01f) - ChromeHeaderH;
    Vector2 HeaderShift => new Vector2(0f, -HeaderExtra);

    // The canvas is 640x360, Expand (BuildChrome), so its scale is the smaller of the two fits.
    float HeaderScaleNow() => HandheldType.HeaderRatio(_forceHandheld ?? PixelGUI.Handheld, Screen.width, Screen.height,
        Mathf.Min(Screen.width / HandheldType.DesignWidth, Screen.height / HandheldType.DesignHeight), PixelGUI.HandheldDpi);

    // Scales a header Strip, keeping it exactly as wide as the screen.
    void ScaleHeader(RectTransform header)
    {
        float half = 0.5f / _headerScale;
        header.anchorMin = new Vector2(0.5f - half, 1f);
        header.anchorMax = new Vector2(0.5f + half, 1f);
        header.localScale = new Vector3(_headerScale, _headerScale, 1f);
    }

    // ------------------------------------------------------------------ chrome

    void BuildHubChrome()
    {
        _header = Strip(_root, "Header", true, ChromeHeaderH);
        _headerRight = new GameObject("Right", typeof(RectTransform)).GetComponent<RectTransform>();
        _headerRight.SetParent(_header, false);
        _headerRight.anchorMin = _headerRight.anchorMax = _headerRight.pivot = new Vector2(1f, 1f);
        _headerRight.anchoredPosition = new Vector2(-14f, 0f);
        _headerRight.sizeDelta = new Vector2(300f, ChromeHeaderH);

        var bar = Strip(_root, "TabBar", false, TabBarH);
        _tabsRow = new GameObject("Tabs", typeof(RectTransform)).GetComponent<RectTransform>();
        _tabsRow.SetParent(bar, false);
        _tabsRow.anchorMin = Vector2.zero;
        _tabsRow.anchorMax = Vector2.one;
        _tabsRow.offsetMin = new Vector2(TabCapW, 0f);
        _tabsRow.offsetMax = new Vector2(-TabCapW, -3f);   // under the bar's dark top edge
    }

    void DrawHubChrome()
    {
        var p = P;
        var badges = p != null ? Retention.Badges(p, LocalNow, UtcNow) : default;

        // Header, right to left: coins, then unopened packs (free ones banked count too).
        ClearChildren(_headerRight);
        _headerRightX = 0f;
        if (p != null)
        {
            float x = 0f;
            x = HeaderValue(x, $"{p.coins:N0}", PackStyle.Gold, icon: T.Icon("money"));
            int packs = badges.Packs + (p.starterClaimed ? 0 : 1);
            x = HeaderValue(x - 14f, packs == 1 ? "1 pack" : $"{packs} packs", PackStyle.Purple, icon: null);
            _headerRightX = x;
        }

        // Tabs: icon and name, the open one lifted, a red count where something is waiting.
        ClearChildren(_tabsRow);
        int n = TabNames.Length;
        for (int i = 0; i < n; i++)
        {
            var tab = (Tab)i;
            bool selected = tab == _tab && (_overlay == Overlay.None || TallLayout);
            int count = p == null ? 0 : tab == Tab.Home ? badges.Home : tab == Tab.Packs ? badges.Packs + (p.starterClaimed ? 0 : 1) : 0;
            DrawTab(i, n, tab, selected, count);
        }

        // Pad shoulder keycaps at the ends of the bar.
        var barRt = (RectTransform)_tabsRow.parent;
        foreach (Transform c in barRt)
            if (c.name.StartsWith("Cap_")) Discard(c.gameObject);
        if (InputGlyphs.UsingGamepad)
        {
            Keycap(barRt, "Cap_L", InputGlyphs.PadName(PadButton.LeftShoulder), true);
            Keycap(barRt, "Cap_R", InputGlyphs.PadName(PadButton.RightShoulder), false);
        }

        // Home: an Exit pill before the title (touch has no Esc).
        var oldPill = _header.Find("Button_home.exit");
        if (oldPill != null) { oldPill.SetParent(null); Discard(oldPill.gameObject); }
        if (_tab == Tab.Home && _overlay == Overlay.None && P != null)
        {
            // Not a focus item (Esc does this from the keyboard and pad): a plain button.
            var size = BigHeader ? new Vector2(46f, 21f) : new Vector2(40f, 14f);
            var pill = Plate(_header, "Button_home.exit", HubStyle.Grey, new Vector2(10f, BigHeader ? -3f : -7f), size);
            Frame(pill, CollectionStyle.Shadow, 2f, 2f);
            var cap = BigHeader
                ? Text(pill, "Exit", IronOvalUI.Role.Data, PackStyle.Cream, new Vector2(0f, -3f), new Vector2(size.x, 16f))
                : Small(pill, "Exit", PackStyle.Cream, new Vector2(0f, -2f), new Vector2(size.x, 10f), tracked: true);
            cap.alignment = TextAlignmentOptions.Top;
            pill.GetComponent<Image>().raycastTarget = true;
            var exit = pill.gameObject.AddComponent<Button>();
            exit.transition = Selectable.Transition.None;
            exit.navigation = new Navigation { mode = Navigation.Mode.None };
            exit.onClick.AddListener(() => { if (!_busy && !_leaving) LeaveToTitle(); });
        }
    }

    float HeaderValue(float right, string text, Color colour, Sprite icon)
    {
        var label = BigHeader ? Text(_headerRight, text, IronOvalUI.Role.Data, colour, Vector2.zero, new Vector2(200f, 16f))
                              : Small(_headerRight, text, colour, Vector2.zero, new Vector2(200f, 10f));
        float w = Mathf.Ceil(label.GetPreferredValues(text).x) + 2f;
        TopLeft(label.rectTransform, new Vector2(300f + right - w, BigHeader ? -7f : -11f), new Vector2(w, BigHeader ? 16f : 10f));
        float x = right - w - 5f;
        if (icon != null)
        {
            var img = IronOvalUI.Tile(_headerRight, "Icon", icon);
            TopLeft(img.rectTransform, new Vector2(300f + x - 12f, -9f), new Vector2(12f, 12f));
            img.raycastTarget = false;
            return x - 12f;
        }
        PackGlyph(_headerRight, new Vector2(300f + x - 9f, -8f), new Vector2(9f, 12f));
        return x - 9f;
    }

    void DrawTab(int i, int n, Tab tab, bool selected, int count)
    {
        var rt = new GameObject("Tab_" + TabNames[i], typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
        rt.SetParent(_tabsRow, false);
        rt.anchorMin = new Vector2(i / (float)n, 0f);
        rt.anchorMax = new Vector2((i + 1) / (float)n, 1f);
        rt.offsetMin = new Vector2(1f, 0f);
        rt.offsetMax = new Vector2(-1f, 0f);
        var img = rt.GetComponent<Image>();
        img.color = selected ? CollectionStyle.TabSelected : new Color(0f, 0f, 0f, 0f);
        if (selected)
        {
            var top = Plate(rt, "Lit", PackStyle.Gold, Vector2.zero, Vector2.zero);
            top.anchorMin = new Vector2(0f, 1f);
            top.anchorMax = Vector2.one;
            top.offsetMin = new Vector2(0f, -2f);
            top.offsetMax = Vector2.zero;
        }

        // Icon and caption centred together.
        var group = new GameObject("Face", typeof(RectTransform)).GetComponent<RectTransform>();
        group.SetParent(rt, false);
        group.anchorMin = group.anchorMax = group.pivot = new Vector2(0.5f, 0.5f);
        Color ink = selected ? PackStyle.Cream : CollectionStyle.Meta;
        var label = Small(group, TabNames[i], ink, Vector2.zero, new Vector2(120f, 10f), tracked: true);
        float lw = Mathf.Ceil(label.GetPreferredValues(TabNames[i]).x) + 2f;
        float total = 12f + 5f + lw;
        group.sizeDelta = new Vector2(total, 12f);
        group.anchoredPosition = new Vector2(0f, -1f);
        string icon = TabIcons[i];
        if (icon != null && T.Icon(icon) != null)
        {
            var im = IronOvalUI.Tile(group, "Icon", T.Icon(icon), ink);
            TopLeft(im.rectTransform, Vector2.zero, new Vector2(12f, 12f));
            im.raycastTarget = false;
        }
        else PackGlyph(group, new Vector2(2f, 0f), new Vector2(9f, 12f));
        TopLeft(label.rectTransform, new Vector2(17f, -1f), new Vector2(lw, 10f));

        if (count > 0) CountBadge(rt, count, new Vector2(0.5f, 1f), new Vector2(total / 2f + 3f, -4f));

        var button = rt.gameObject.AddComponent<Button>();
        button.transition = Selectable.Transition.None;
        button.navigation = new Navigation { mode = Navigation.Mode.None };
        button.onClick.AddListener(() =>
        {
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            if (_overlay == Overlay.Reward || _overlay == Overlay.Daily) return;
            SetTab(tab);
        });
    }

    // A red count, its top-left at `pos` from `anchor` of the parent.
    static RectTransform CountBadge(RectTransform parent, int count, Vector2 anchor, Vector2 pos)
    {
        string text = count > 99 ? "99+" : count.ToString();
        var badge = Plate(parent, "Badge", HubStyle.Badge, Vector2.zero, Vector2.zero);
        var label = Small(badge, text, PackStyle.Cream, Vector2.zero, new Vector2(40f, 10f));
        float w = Mathf.Ceil(label.GetPreferredValues(text).x) + 2f;
        badge.anchorMin = badge.anchorMax = anchor;
        badge.pivot = new Vector2(0f, 1f);
        badge.anchoredPosition = pos;
        badge.sizeDelta = new Vector2(w + 6f, 11f);
        Frame(badge, CollectionStyle.Shadow, 1f, 1f);
        TopLeft(label.rectTransform, new Vector2(3f, -1f), new Vector2(w, 10f));
        label.name = "Count";
        return badge;
    }

    static void Keycap(RectTransform bar, string name, string text, bool left)
    {
        var cap = Plate(bar, name, PackStyle.Cream, Vector2.zero, new Vector2(18f, 14f));
        cap.anchorMin = cap.anchorMax = cap.pivot = new Vector2(left ? 0f : 1f, 0.5f);
        cap.anchoredPosition = new Vector2(left ? 4f : -4f, -1f);
        var label = Small(cap, text, CollectionStyle.Ink, Vector2.zero, new Vector2(18f, 10f));
        TopLeft(label.rectTransform, new Vector2(0f, -2f), new Vector2(18f, 10f));
        label.alignment = TextAlignmentOptions.Top;
    }

    // The design's little pack: a purple foil body with a gold rim, the crimped top, and the red-and-cream band.
    static void PackGlyph(Transform parent, Vector2 pos, Vector2 size)
    {
        var body = Plate(parent, "PackGlyph", HubStyle.PackFoil, pos, size);
        Frame(body, PackStyle.Gold, 1f, 0f);
        float crimp = Mathf.Max(2f, Mathf.Round(size.y * 0.16f));
        Plate(body, "Crimp", PackStyle.Gold, new Vector2(0f, 0f), new Vector2(size.x, crimp));
        float band = Mathf.Max(2f, Mathf.Round(size.y * 0.14f));
        var b = Plate(body, "Band", Color.white, new Vector2(1f, -Mathf.Round(size.y * 0.5f)), new Vector2(size.x - 2f, band)).GetComponent<Image>();
        if (size.x >= 16f)
        {
            b.sprite = StripSprite;
            b.type = Image.Type.Tiled;
            b.pixelsPerUnitMultiplier = 1f;
        }
        else b.color = PackStyle.Red;
    }

    // ------------------------------------------------------------------ per-rebuild state

    void PrepareHub()
    {
        _headerScale = HeaderScaleNow();
        ScaleHeader(_header);
        _liveTexts.Clear();
        _blinkers.Clear();
        _rewardCoins = null;
        if (_modalLayer != null) Discard(_modalLayer.gameObject);
        _modalLayer = null;
        if (P != null) _liveSignature = LiveSignature();
    }

    void Live(TMP_Text label, Func<string> text)
    {
        label.text = text();
        _liveTexts.Add((label, text));
    }

    // What, changing, should redraw the screen: a free pack banking, the day turning over.
    string LiveSignature()
    {
        var r = P.retention;
        return $"{FreePacks.Peek(r, UtcNow)}|{Today}";
    }

    // Update's share: countdowns twice a second, blinking frames, the reward count-up.
    void HubUpdate(float dt)
    {
        if (P == null) return;
        // The screen changed size (a fold, the Simulator): the header is sized off it.
        if (!_busy && _overlay != Overlay.Reveal && !Mathf.Approximately(_headerScale, HeaderScaleNow())) Rebuild();
        float now = Time.unscaledTime;
        if (now >= _liveNext)
        {
            _liveNext = now + 0.5f;
            foreach (var (label, text) in _liveTexts)
                if (label != null) label.text = text();
            if (!_busy && _overlay != Overlay.Reveal && _overlay != Overlay.CarDetail)
            {
                string sig = LiveSignature();
                if (sig != _liveSignature)
                {
                    bool newDay = !sig.EndsWith("|" + P.retention.missionDay);
                    _liveSignature = sig;
                    if (newDay && S?.Backend != null) RefreshRetentionThenRebuild();
                    else Rebuild();
                }
            }
        }
        if (now >= _blinkNext)
        {
            _blinkNext = now + 0.5f;
            _blinkOn = !_blinkOn;
            foreach (var go in _blinkers) if (go != null) go.SetActive(_blinkOn);
        }
        if (_overlay == Overlay.Reward && _rewardCoins != null)
        {
            _rewardTime += dt;
            float f = Mathf.Clamp01(_rewardTime / 0.7f);
            f = Mathf.Floor(f * 14f) / 14f;   // stepped, like the rest of the kit
            _rewardCoins.text = $"+{Mathf.RoundToInt(_rewardCoinTarget * f):N0}";
        }
    }

    async void RefreshRetentionThenRebuild()
    {
        if (_busy || S?.Backend == null) return;
        _busy = true;
        await S.Backend.RefreshRetention();
        if (this == null) return;
        _busy = false;
        _liveSignature = LiveSignature();
        Rebuild();
    }

    // On entering the mode: bring the daily systems up to now, then the welcome popup if today's reward is waiting.
    async System.Threading.Tasks.Task EnterRetention(bool showWelcome)
    {
        if (S?.Backend == null) return;
        RetentionRefresh report;
        try { report = await S.Backend.RefreshRetention(); }
        catch (Exception e) { Debug.LogException(e); return; }
        if (this == null || P == null) return;
        if (showWelcome && _overlay == Overlay.None && DailyRewards.CanClaim(P.retention, Today))
        {
            _tab = Tab.Home;
            _overlay = Overlay.Daily;
        }
        if (report?.seasonCarried != null)
            QueueReward($"Season {Season.Number(P.retention.seasonId - 1)} Rewards", report.seasonCarried);
    }

    // ------------------------------------------------------------------ claims

    async void ClaimRetention(ClaimKind kind, int index, string id, string title, string focusKey)
    {
        if (_busy || S?.Backend == null) return;
        _busy = true;
        ClaimResult r;
        try { r = await S.Backend.Claim(kind, index, id); }
        catch (Exception e) { Debug.LogException(e); r = ClaimResult.Fail("That couldn't be claimed."); }
        if (this == null) return;
        _busy = false;
        _lastFocusKey = focusKey;
        if (!r.ok)
        {
            SetStatus(r.error);
            Rebuild();
            return;
        }
        if (kind == ClaimKind.MissionReroll) SetStatus("New mission rolled.");
        if (r.reward != null && !r.reward.IsEmpty) ShowReward(title, r.reward);
        else Rebuild();
    }

    // The free pack, straight into the pack-opening screen.
    async void OpenFreePack()
    {
        if (_busy || S?.Backend == null) return;
        _busy = true;
        var claim = await S.Backend.Claim(ClaimKind.FreePack);
        if (this == null) return;
        _busy = false;
        if (!claim.ok) { SetStatus(claim.error); Rebuild(); return; }
        OpenOwned();
    }

    async void OpenOwned()
    {
        if (_busy || S?.Backend == null) return;
        _busy = true;
        SetStatus("Opening…", 0f);
        var result = await S.Backend.OpenOwnedPack();
        if (this == null) return;
        _busy = false;
        if (!result.ok) { SetStatus(result.error); Rebuild(); return; }
        SetStatus("");
        StartPackOpening(PackKind.Standard, result.cards, "");
    }

    void QueueReward(string title, RewardBundle reward)
    {
        if (reward == null || reward.IsEmpty) return;
        _rewards.Enqueue(new RewardShow { title = title, reward = reward });
        if (_overlay != Overlay.Reward)
        {
            _rewardReturn = _overlay == Overlay.Daily ? Overlay.None : _overlay;
            _overlay = Overlay.Reward;
            _rewardTime = 0f;
        }
    }

    void ShowReward(string title, RewardBundle reward)
    {
        QueueReward(title, reward);
        _lastFocusKey = "reward.ok";
        Rebuild();
    }

    void CollectReward()
    {
        if (_rewards.Count > 0) _rewards.Dequeue();
        _rewardTime = 0f;
        if (_rewards.Count == 0)
        {
            _overlay = _rewardReturn;
            _rewardReturn = Overlay.None;
        }
        Rebuild();
    }

    // ------------------------------------------------------------------ Home

    void BuildHub()
    {
        var p = P;
        var r = p.retention;
        BuildPlayerPlate(p, new Vector2(0f, 0f), new Vector2(292f, 52f));
        BuildDailyPanel(p, new Vector2(0f, -60f), new Vector2(292f, 86f));
        BuildFreePackPanel(p, new Vector2(0f, -154f), new Vector2(292f, 50f));
        BuildRaceButton(p, new Vector2(0f, -214f), new Vector2(292f, 48f));

        BuildMissionsPanel(p, new Vector2(304f, 0f), new Vector2(296f, 152f));
        BuildSeasonPanel(r, new Vector2(304f, -160f), new Vector2(296f, 60f));
        BuildTrophyPanel(p, new Vector2(304f, -228f), new Vector2(296f, 34f));
    }

    RectTransform Panel(Transform parent, string name, Vector2 pos, Vector2 size, Color? colour = null)
    {
        var rt = Plate(parent, name, colour ?? HubStyle.Panel, pos, size);
        Frame(rt, CollectionStyle.Edge, 2f, 0f);
        return rt;
    }

    static RectTransform ProgressBar(Transform parent, Vector2 pos, Vector2 size, float fraction, Color fill)
    {
        var track = Plate(parent, "Bar", CollectionStyle.Shadow, pos, size);
        float w = Mathf.Round(Mathf.Clamp01(fraction) * (size.x - 2f));
        if (w > 0f) Plate(track, "Fill", fill, new Vector2(1f, -1f), new Vector2(w, size.y - 2f));
        return track;
    }

    TMP_Text PanelTitle(RectTransform panel, string text, Vector2 pos, Color? colour = null) =>
        Small(panel, text, colour ?? PackStyle.Gold, pos, new Vector2(200f, 10f), tracked: true);

    TMP_Text RightText(RectTransform parent, string text, Color colour, float right, float y, float width = 180f)
    {
        var label = Small(parent, text, colour, new Vector2(right - width, y), new Vector2(width, 10f));
        label.alignment = TextAlignmentOptions.TopRight;
        return label;
    }

    void BuildPlayerPlate(MasterDraftProfile p, Vector2 pos, Vector2 size)
    {
        var plate = Panel(_content, "Player", pos, size, HubStyle.PanelDeep);
        var name = Text(plate, p.displayName, IronOvalUI.Role.Header, PackStyle.Cream, new Vector2(10f, -6f), new Vector2(170f, 18f));
        name.overflowMode = TextOverflowModes.Ellipsis;
        Small(plate, $"Level {p.level}", PackStyle.Gold, new Vector2(10f, -30f), new Vector2(60f, 10f), tracked: true);
        ProgressBar(plate, new Vector2(72f, -31f), new Vector2(100f, 8f), RaceRewards.LevelProgress(p), CollectionStyle.Ready);

        int streak = DailyRewards.StreakToday(p.retention, Today);
        var heart = IronOvalUI.Tile(plate, "Streak", T.Icon("heart"), streak > 0 ? HubStyle.Badge : CollectionStyle.LockedMark);
        TopLeft(heart.rectTransform, new Vector2(size.x - 92f, -7f), new Vector2(12f, 12f));
        Small(plate, streak == 1 ? "1 day streak" : $"{streak} day streak", streak > 0 ? PackStyle.Cream : CollectionStyle.Meta,
              new Vector2(size.x - 76f, -8f), new Vector2(70f, 10f));
        RightText(plate, $"{p.racesRun} races  {p.wins} wins", CollectionStyle.Meta, size.x - 8f, -24f);
        RightText(plate, $"{p.cards.Count} cards  {p.paints.Count} paints", CollectionStyle.Meta, size.x - 8f, -37f);
    }

    // ---- daily reward calendar

    void BuildDailyPanel(MasterDraftProfile p, Vector2 pos, Vector2 size)
    {
        var panel = Panel(_content, "Daily", pos, size);
        var r = p.retention;
        bool can = DailyRewards.CanClaim(r, Today);
        PanelTitle(panel, "Daily Reward", new Vector2(8f, -7f));
        Live(RightText(panel, "", CollectionStyle.Meta, size.x - 8f, -7f),
             () => "New in " + DraftClock.Short(DraftClock.UntilNextDay(LocalNow)));

        DailyTiles(panel, r, can, new Vector2(8f, -21f), 36f, 38f, 4f);

        if (can)
            DetailButton(panel, "home.daily", $"Claim Day {r.loginStep + 1}", new Vector2(8f, -64f), new Vector2(size.x - 20f, 15f),
                         HubStyle.Red, PackStyle.Cream, () => ClaimRetention(ClaimKind.Daily, 0, null, $"Day {r.loginStep + 1} Reward", "home.daily"), true);
        else
        {
            var done = Small(panel, $"Claimed - Day {r.loginStep + 1} tomorrow", CollectionStyle.Ready, new Vector2(0f, -68f), new Vector2(size.x, 10f), tracked: true);
            done.alignment = TextAlignmentOptions.Top;
        }
    }

    // The seven days: taken ones ticked, today's in a blinking gold frame when it's waiting.
    void DailyTiles(RectTransform parent, RetentionState r, bool can, Vector2 origin, float w, float h, float gap)
    {
        // Slots before loginStep were taken this week (the calendar restarts after day 7).
        for (int d = 0; d < DailyRewards.Days; d++)
        {
            bool taken = d < r.loginStep;
            bool today = can && d == r.loginStep;
            var reward = DailyRewards.RewardFor(d);
            bool big = d == DailyRewards.Days - 1;
            var tile = Plate(parent, "Day_" + (d + 1), taken ? HubStyle.PanelDeep : big ? HubStyle.Milestone : CollectionStyle.TabPlate,
                             origin + new Vector2(d * (w + gap), 0f), new Vector2(w, h));
            Frame(tile, today ? PackStyle.Gold : CollectionStyle.Edge, 1f, 0f);
            if (today)
            {
                var glow = Plate(tile, "Glow", Color.clear, Vector2.zero, new Vector2(w, h));
                Frame(glow, PackStyle.Gold, 2f, 2f);
                _blinkers.Add(glow.gameObject);
            }
            var day = Small(tile, $"Day {d + 1}", today ? PackStyle.Gold : CollectionStyle.Meta, new Vector2(0f, -3f), new Vector2(w, 10f));
            day.alignment = TextAlignmentOptions.Top;

            float iy = -14f;
            if (taken)
            {
                var tick = Small(tile, "Got", CollectionStyle.Ready, new Vector2(0f, iy - 1f), new Vector2(w, 10f), tracked: true);
                tick.alignment = TextAlignmentOptions.Top;
            }
            else if (reward.packs > 0) PackGlyph(tile, new Vector2(w / 2f - 5f, iy), new Vector2(10f, 13f));
            else
            {
                var coin = IronOvalUI.Tile(tile, "Coin", T.Icon("money"));
                TopLeft(coin.rectTransform, new Vector2(w / 2f - 6f, iy), new Vector2(12f, 12f));
                coin.raycastTarget = false;
            }
            string amount = reward.packs > 0 ? (reward.packs == 1 ? "Pack" : $"x{reward.packs}") : ShortCoins(reward.coins);
            var a = Small(tile, amount, taken ? CollectionStyle.Meta : PackStyle.Cream, new Vector2(0f, -h + 10f), new Vector2(w, 10f));
            a.alignment = TextAlignmentOptions.Top;
        }
    }

    static string ShortCoins(int coins) =>
        coins >= 1000 ? (coins % 1000 == 0 ? $"{coins / 1000}K" : $"{coins / 1000f:0.#}K") : coins.ToString();

    // ---- free pack

    void BuildFreePackPanel(MasterDraftProfile p, Vector2 pos, Vector2 size)
    {
        var panel = Panel(_content, "FreePack", pos, size);
        var r = p.retention;
        int banked = FreePacks.Peek(r, UtcNow);
        PackGlyph(panel, new Vector2(10f, -9f), new Vector2(24f, 32f));
        PanelTitle(panel, "Free Pack", new Vector2(44f, -10f));
        Live(Small(panel, "", banked > 0 ? CollectionStyle.Ready : CollectionStyle.Meta, new Vector2(44f, -26f), new Vector2(150f, 10f)),
             () =>
             {
                 int b = FreePacks.Peek(r, UtcNow);
                 return b > 0 ? (b == 1 ? "Ready to open!" : $"{b} ready to open!")
                              : "Next in " + DraftClock.Short(FreePacks.UntilNext(r, UtcNow));
             });
        if (banked > 0)
        {
            var glow = Plate(panel, "Glow", Color.clear, new Vector2(10f, -9f), new Vector2(24f, 32f));
            Frame(glow, PackStyle.Gold, 1f, 2f);
            _blinkers.Add(glow.gameObject);
        }
        DetailButton(panel, "home.free", banked > 0 ? "Open" : "Wait", new Vector2(size.x - 78f, -16f), new Vector2(64f, 16f),
                     banked > 0 ? HubStyle.Red : HubStyle.Grey, PackStyle.Cream, OpenFreePack, banked > 0);
        if (banked > 0) CountBadge(panel, banked, new Vector2(0f, 1f), new Vector2(28f, -4f));
    }

    // ---- go racing

    void BuildRaceButton(MasterDraftProfile p, Vector2 pos, Vector2 size)
    {
        Plate(_content, "RaceShadow", CollectionStyle.Shadow, pos + new Vector2(4f, -4f), size);
        var rt = Plate(_content, "Race", HubStyle.Red, pos, size);
        Frame(rt, CollectionStyle.Shadow, 3f, 3f);
        var stripe = Plate(rt, "Stripe", Color.white, new Vector2(0f, -size.y + 6f), new Vector2(size.x, 6f)).GetComponent<Image>();
        stripe.sprite = StripSprite;
        stripe.type = Image.Type.Tiled;
        stripe.pixelsPerUnitMultiplier = 1f;
        var flag = IronOvalUI.Tile(rt, "Flag", T.Icon("flag"), PackStyle.Cream);
        TopLeft(flag.rectTransform, new Vector2(12f, -10f), new Vector2(16f, 16f));
        Text(rt, "Go Racing", IronOvalUI.Role.Header, PackStyle.Cream, new Vector2(36f, -7f), new Vector2(200f, 20f));

        string sub = "Series and challenges";
        if (p.championships != null && p.championships.Count > 0 && p.championships[0] != null)
        {
            var c = p.championships[0];
            var def = S?.Series?.Get(c.seriesId);
            sub = $"Continue {(def != null ? def.name : c.seriesId)}";
        }
        Small(rt, sub, PackStyle.Cream, new Vector2(36f, -27f), new Vector2(size.x - 48f, 10f));
        AddItem(rt, "home.race", () => SetTab(Tab.Series));
    }

    // ---- missions

    void BuildMissionsPanel(MasterDraftProfile p, Vector2 pos, Vector2 size)
    {
        var panel = Panel(_content, "Missions", pos, size);
        var r = p.retention;
        PanelTitle(panel, "Daily Missions", new Vector2(8f, -7f));
        Live(RightText(panel, "", CollectionStyle.Meta, size.x - 8f, -7f),
             () => "New in " + DraftClock.Short(DraftClock.UntilNextDay(LocalNow)));

        bool current = r.missionDay == Today;
        if (!current || r.missions.Count == 0)
        {
            Small(panel, "Rolling today's missions…", CollectionStyle.Meta, new Vector2(8f, -26f), new Vector2(260f, 10f));
            return;
        }

        bool canReroll = r.missionRerolls < Missions.FreeRerolls;
        for (int i = 0; i < r.missions.Count; i++)
        {
            var m = r.missions[i];
            var d = Missions.Def(m.id);
            if (d == null) continue;
            float y = -20f - i * 36f;
            var row = Plate(panel, "Mission_" + i, m.claimed ? HubStyle.PanelDeep : CollectionStyle.TabPlate, new Vector2(6f, y), new Vector2(size.x - 12f, 32f));
            bool done = Missions.Complete(m);
            Small(row, d.title, m.claimed ? CollectionStyle.Meta : PackStyle.Cream, new Vector2(6f, -5f), new Vector2(170f, 10f));
            ProgressBar(row, new Vector2(6f, -19f), new Vector2(126f, 7f), m.progress / (float)d.target, done ? CollectionStyle.Ready : PackStyle.Gold);
            Small(row, $"{Math.Min(m.progress, d.target)}/{d.target}", CollectionStyle.Meta, new Vector2(138f, -18f), new Vector2(40f, 10f));

            var coin = IronOvalUI.Tile(row, "Coin", T.Icon("money"));
            TopLeft(coin.rectTransform, new Vector2(176f, -4f), new Vector2(10f, 10f));
            Small(row, ShortCoins(d.reward.coins), PackStyle.Gold, new Vector2(188f, -5f), new Vector2(40f, 10f));
            Small(row, $"{d.reward.seasonXp} XP", HubStyle.Silver, new Vector2(176f, -18f), new Vector2(50f, 10f));

            int index = i;
            var bpos = new Vector2(row.sizeDelta.x - 56f, -9f);
            if (m.claimed)
            {
                var got = Small(row, "Done", CollectionStyle.Ready, new Vector2(bpos.x, -12f), new Vector2(50f, 10f), tracked: true);
                got.alignment = TextAlignmentOptions.Top;
            }
            else if (done)
                DetailButton(row, "ms." + i, "Claim", bpos, new Vector2(50f, 14f), HubStyle.Red, PackStyle.Cream,
                             () => ClaimRetention(ClaimKind.Mission, index, null, "Mission Complete", "ms." + index), true);
            else if (canReroll)
                DetailButton(row, "ms." + i, "Swap", bpos, new Vector2(50f, 14f), HubStyle.Grey, PackStyle.Cream,
                             () => ClaimRetention(ClaimKind.MissionReroll, index, null, "", "ms." + index), true);
            if (done && !m.claimed)
            {
                var glow = Plate(row, "Glow", Color.clear, Vector2.zero, row.sizeDelta);
                Frame(glow, PackStyle.Gold, 1f, 0f);
                _blinkers.Add(glow.gameObject);
            }
        }

        // The all-three bonus.
        float by = -20f - Missions.PerDay * 36f;
        PackGlyph(panel, new Vector2(10f, by - 3f), new Vector2(9f, 12f));
        Small(panel, r.missionBonusClaimed ? "Bonus claimed" : "Finish all 3: bonus pack + 300 XP",
              r.missionBonusClaimed ? CollectionStyle.Ready : CollectionStyle.Meta, new Vector2(24f, by - 4f), new Vector2(200f, 10f));
        if (Missions.BonusReady(r))
            DetailButton(panel, "ms.bonus", "Claim", new Vector2(size.x - 62f, by - 3f), new Vector2(50f, 12f), HubStyle.Red, PackStyle.Cream,
                         () => ClaimRetention(ClaimKind.MissionBonus, 0, null, "All Missions Done", "ms.bonus"), true);
    }

    // ---- season

    void BuildSeasonPanel(RetentionState r, Vector2 pos, Vector2 size)
    {
        var panel = Panel(_content, "Season", pos, size);
        int tier = Season.TierFor(r.seasonXp);
        PanelTitle(panel, $"Season {Season.Number(r.seasonId)}", new Vector2(8f, -7f));
        Live(RightText(panel, "", CollectionStyle.Meta, size.x - 8f, -7f), () =>
        {
            int left = Season.DaysLeft(Today);
            return left == 1 ? "Ends tomorrow" : $"{left} days left";
        });
        Text(panel, $"Tier {tier}", IronOvalUI.Role.Header, PackStyle.Cream, new Vector2(8f, -19f), new Vector2(80f, 18f));
        Small(panel, $"of {Season.Tiers}", CollectionStyle.Meta, new Vector2(64f, -24f), new Vector2(40f, 10f));
        ProgressBar(panel, new Vector2(108f, -24f), new Vector2(size.x - 116f, 8f), Season.TierProgress(r.seasonXp), EpicPurple());
        string next = tier >= Season.Tiers ? "Track complete!" : $"Next: {Season.RewardFor(tier + 1).Describe()}";
        Small(panel, next, CollectionStyle.Meta, new Vector2(8f, -44f), new Vector2(size.x - 16f, 10f));
        int claimable = Season.ClaimableCount(r);
        if (claimable > 0) CountBadge(panel, claimable, new Vector2(1f, 1f), new Vector2(-24f, 6f));
        AddItem(panel, "home.season", () => { _overlay = Overlay.Season; _lastFocusKey = null; Rebuild(); });
    }

    static Color EpicPurple() => MasterDraftCardView.EpicPurple;

    // ---- trophies

    void BuildTrophyPanel(MasterDraftProfile p, Vector2 pos, Vector2 size)
    {
        var panel = Panel(_content, "Trophies", pos, size);
        var icon = IronOvalUI.Tile(panel, "Icon", T.Icon("trophy"), PackStyle.Gold);
        TopLeft(icon.rectTransform, new Vector2(8f, -9f), new Vector2(16f, 16f));
        PanelTitle(panel, "Trophies", new Vector2(30f, -13f));
        int got = 0;
        foreach (var t in Trophies.All) got += Trophies.TierClaimed(p.retention, t.id);
        RightText(panel, $"{got} / {Trophies.All.Length * Trophies.TierCount}", CollectionStyle.Meta, size.x - 12f, -13f);
        int claimable = Trophies.ClaimableCount(p);
        if (claimable > 0) CountBadge(panel, claimable, new Vector2(1f, 1f), new Vector2(-24f, 6f));
        AddItem(panel, "home.trophies", () => { _overlay = Overlay.Trophies; _lastFocusKey = null; Rebuild(); });
    }

    // ------------------------------------------------------------------ Packs

    const float ShopPackW = 132f, ShopPackH = 172f;

    void BuildShop()
    {
        var p = P;
        var r = p.retention;
        var tiles = new List<Action<Vector2>>();
        if (!p.starterClaimed)
            tiles.Add(at => ShopPack(at, "pack.starter", "Starter", PackStyle.StarterBody, $"{PackGenerator.StarterSize} cards",
                                     "A team that can race", "Free", "Open", HubStyle.Red, true, () => OpenPack(PackKind.Starter), 0, null));
        int banked = FreePacks.Peek(r, UtcNow);
        tiles.Add(at => ShopPack(at, "pack.free", "Free", PackStyle.StandardBody, $"{PackGenerator.StandardSize} cards",
                                 "Every 4 hours", null, banked > 0 ? "Open" : "Wait", banked > 0 ? HubStyle.Red : HubStyle.Grey,
                                 banked > 0, OpenFreePack, banked,
                                 () =>
                                 {
                                     int b = FreePacks.Peek(r, UtcNow);
                                     return b > 0 ? "Ready!" : DraftClock.Short(FreePacks.UntilNext(r, UtcNow));
                                 }));
        tiles.Add(at => ShopPack(at, "pack.owned", "Reward", PackStyle.StandardBody, $"{PackGenerator.StandardSize} cards",
                                 "Won from rewards", r.packsOwned == 1 ? "1 waiting" : $"{r.packsOwned} waiting",
                                 "Open", r.packsOwned > 0 ? HubStyle.Red : HubStyle.Grey, r.packsOwned > 0, OpenOwned, r.packsOwned, null));
        int price = Economy.PriceOf(PackKind.Standard);
        tiles.Add(at => ShopPack(at, "pack.standard", "Standard", PackStyle.StandardBody, $"{PackGenerator.StandardSize} cards",
                                 "1 Rare+ guaranteed", $"{price:N0} coins", "Buy", p.coins >= price ? HubStyle.Red : HubStyle.Grey,
                                 true, () => OpenPack(PackKind.Standard), 0, null));

        float pitch = ShopPackW + 18f;
        float x0 = Mathf.Round((600f - (tiles.Count * pitch - 18f)) / 2f);
        for (int i = 0; i < tiles.Count; i++) tiles[i](new Vector2(x0 + i * pitch, -6f));

        var note = Small(_content, "Packs come from the daily reward, missions, the season track and trophies",
                         CollectionStyle.Meta, new Vector2(0f, -252f), new Vector2(600f, 10f));
        note.alignment = TextAlignmentOptions.Top;
    }

    void ShopPack(Vector2 pos, string key, string name, Color body, string size, string promise, string price,
                  string action, Color buttonPlate, bool enabled, Action open, int count, Func<string> live)
    {
        Plate(_content, key + ".shadow", CollectionStyle.Shadow, pos + new Vector2(5f, -5f), new Vector2(ShopPackW, ShopPackH));
        var pack = Plate(_content, key + ".pack", body, pos, new Vector2(ShopPackW, ShopPackH));
        Frame(pack, PackStyle.Gold, 3f, 3f);
        var brand = Small(pack, "Draftmaster 3", PackStyle.Gold, new Vector2(0f, -9f), new Vector2(ShopPackW, 10f), tracked: true);
        brand.alignment = TextAlignmentOptions.Top;
        PackWordAt(pack, name, -38f, ShopPackW);
        PackWordAt(pack, "Pack", -60f, ShopPackW);
        var strip = Plate(pack, "Strip", Color.white, new Vector2((ShopPackW - 56f) / 2f, -88f), new Vector2(56f, 6f)).GetComponent<Image>();
        strip.sprite = StripSprite;
        strip.type = Image.Type.Tiled;
        strip.pixelsPerUnitMultiplier = 1f;
        var s1 = Small(pack, size, PackStyle.Small, new Vector2(0f, -108f), new Vector2(ShopPackW, 10f), tracked: true);
        s1.alignment = TextAlignmentOptions.Top;
        var s2 = Small(pack, promise, PackStyle.Small, new Vector2(0f, -121f), new Vector2(ShopPackW, 10f));
        s2.alignment = TextAlignmentOptions.Top;
        var tag = Small(pack, price ?? "", PackStyle.Gold, new Vector2(0f, -146f), new Vector2(ShopPackW, 10f), tracked: true);
        tag.alignment = TextAlignmentOptions.Top;
        if (live != null) Live(tag, live);
        if (count > 0)
        {
            CountBadge(pack, count, new Vector2(1f, 1f), new Vector2(-14f, 8f));
            var glow = Plate(pack, "Glow", Color.clear, Vector2.zero, new Vector2(ShopPackW, ShopPackH));
            Frame(glow, PackStyle.Cream, 1f, 5f);
            _blinkers.Add(glow.gameObject);
        }
        DetailButton(_content, key, action, pos + new Vector2(10f, -ShopPackH - 16f), new Vector2(ShopPackW - 20f, 18f),
                     buttonPlate, PackStyle.Cream, open, enabled);
    }

    void PackWordAt(RectTransform pack, string word, float y, float width)
    {
        var shadow = Text(pack, word, IronOvalUI.Role.Body, PackStyle.Shadow, new Vector2(2f, y - 2f), new Vector2(width, 24f));
        shadow.alignment = TextAlignmentOptions.Top;
        var text = Text(pack, word, IronOvalUI.Role.Body, PackStyle.Cream, new Vector2(0f, y), new Vector2(width, 24f));
        text.alignment = TextAlignmentOptions.Top;
        text.name = "PackName";
    }

    // ------------------------------------------------------------------ modal popups (Daily, Reward)

    // A dim layer over the whole screen and a centred window on it; the screen underneath was drawn first.
    RectTransform Modal(Vector2 size, bool burst)
    {
        _modalLayer = new GameObject("Modal", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
        _modalLayer.SetParent(_root, false);
        _modalLayer.SetAsLastSibling();
        MasterDraftCardView.Fill(_modalLayer, 0f);
        var dim = _modalLayer.GetComponent<Image>();
        dim.color = HubStyle.Dim;
        dim.raycastTarget = true;

        var centre = new GameObject("Centre", typeof(RectTransform)).GetComponent<RectTransform>();
        centre.SetParent(_modalLayer, false);
        centre.anchorMin = centre.anchorMax = centre.pivot = new Vector2(0.5f, 0.5f);
        centre.sizeDelta = Vector2.zero;
        if (burst)
        {
            var b = new GameObject("Burst", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            b.transform.SetParent(centre, false);
            b.sprite = BurstSprite;
            b.raycastTarget = false;
            var brt = b.rectTransform;
            brt.anchorMin = brt.anchorMax = brt.pivot = new Vector2(0.5f, 0.5f);
            brt.sizeDelta = new Vector2(360f, 360f);
        }
        Plate(centre, "Shadow", CollectionStyle.Shadow, new Vector2(-size.x / 2f + 6f, size.y / 2f - 6f), size);
        var win = Plate(centre, "Window", PackStyle.Screen, new Vector2(-size.x / 2f, size.y / 2f), size);
        Frame(win, PackStyle.Gold, 3f, 3f);
        var bar = Plate(win, "TitleBar", PackStyle.Bar, Vector2.zero, new Vector2(size.x, 24f));
        Plate(bar, "Edge", CollectionStyle.Shadow, new Vector2(0f, -22f), new Vector2(size.x, 2f));
        return win;
    }

    void ModalTitle(RectTransform win, string title)
    {
        var t = Text(win, title, IronOvalUI.Role.Header, PackStyle.Cream, new Vector2(0f, -3f), new Vector2(win.sizeDelta.x, 18f));
        t.alignment = TextAlignmentOptions.Top;
    }

    void BuildDailyModal()
    {
        var r = P.retention;
        bool can = DailyRewards.CanClaim(r, Today);
        if (!can) { _overlay = Overlay.None; BuildHub(); return; }
        _items.Clear();   // the hub underneath is a picture, not a menu
        _navOverride = null;
        var win = Modal(new Vector2(380f, 168f), burst: false);
        ModalTitle(win, "Daily Reward");
        int streak = DailyRewards.StreakToday(r, Today);
        var sub = Small(win, streak > 0 ? $"{streak} day streak - keep it going!" : "Log in every day for bigger rewards",
                        PackStyle.Small, new Vector2(0f, -32f), new Vector2(380f, 10f));
        sub.alignment = TextAlignmentOptions.Top;
        DailyTiles(win, r, true, new Vector2(15f, -50f), 46f, 54f, 4f);
        var reward = DailyRewards.RewardFor(r.loginStep);
        var what = Small(win, $"Today: {reward.Describe()} + {reward.seasonXp} season XP", PackStyle.Gold,
                         new Vector2(0f, -112f), new Vector2(380f, 10f));
        what.alignment = TextAlignmentOptions.Top;
        DetailButton(win, "daily.claim", "Claim", new Vector2(110f, -132f), new Vector2(160f, 18f), HubStyle.Red, PackStyle.Cream,
                     () => ClaimRetention(ClaimKind.Daily, 0, null, $"Day {r.loginStep + 1} Reward", "home.race"), true);
    }

    void BuildRewardModal()
    {
        if (_rewards.Count == 0) { _overlay = _rewardReturn; _rewardReturn = Overlay.None; Rebuild(); return; }
        _items.Clear();
        _navOverride = null;
        var show = _rewards.Peek();
        var b = show.reward;

        var lines = new List<(string icon, bool pack, string text, Color colour, bool coins)>();
        if (b.coins > 0) lines.Add(("money", false, $"+{b.coins:N0}", PackStyle.Gold, true));
        if (b.packs > 0) lines.Add((null, true, b.packs == 1 ? "+1 Pack" : $"+{b.packs} Packs", PackStyle.Purple, false));
        foreach (var id in b.paintIds ?? new List<string>())
        {
            var paint = Paints?.Get(id);
            lines.Add(("star", false, "Shiny paint: " + (paint != null ? paint.DisplayName : id), EpicPurple(), false));

        }
        if (b.seasonXp > 0) lines.Add(("trophy", false, $"+{b.seasonXp} Season XP", HubStyle.Silver, false));

        float h = 84f + lines.Count * 24f;
        var win = Modal(new Vector2(300f, h), burst: true);
        ModalTitle(win, string.IsNullOrEmpty(show.title) ? "Reward" : show.title);
        float y = -36f;
        foreach (var l in lines)
        {
            var row = new GameObject("Line", typeof(RectTransform)).GetComponent<RectTransform>();
            row.SetParent(win, false);
            var label = Text(row, l.text, IronOvalUI.Role.Header, l.colour, Vector2.zero, new Vector2(260f, 20f));
            float w = Mathf.Ceil(label.GetPreferredValues(l.coins ? $"+{b.coins:N0}" : l.text).x) + 2f;
            float total = 20f + w;
            TopLeft(row, new Vector2(Mathf.Round((300f - total) / 2f), y), new Vector2(total, 20f));
            if (l.pack) PackGlyph(row, new Vector2(2f, -2f), new Vector2(12f, 16f));
            else
            {
                var icon = IronOvalUI.Tile(row, "Icon", T.Icon(l.icon), l.icon == "trophy" ? l.colour : Color.white);
                TopLeft(icon.rectTransform, new Vector2(0f, -2f), new Vector2(16f, 16f));
                icon.raycastTarget = false;
            }
            TopLeft(label.rectTransform, new Vector2(20f, 0f), new Vector2(w + 40f, 20f));
            if (l.coins)
            {
                _rewardCoins = label;
                _rewardCoinTarget = b.coins;
                label.text = _rewardTime >= 0.7f ? l.text : "+0";
            }
            y -= 24f;
        }
        string more = _rewards.Count > 1 ? $"Next ({_rewards.Count - 1} more)" : "Collect";
        DetailButton(win, "reward.ok", more, new Vector2(70f, -h + 34f), new Vector2(160f, 18f), HubStyle.Red, PackStyle.Cream,
                     CollectReward, true);
    }

    // Sixteen rays in two purples, three bands of light fading out - built once, pixel-filtered.
    static Sprite _burst;
    static Sprite BurstSprite
    {
        get
        {
            if (_burst != null) return _burst;
            const int n = 96;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[n * n];
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = x - n / 2f + 0.5f, dy = y - n / 2f + 0.5f;
                float rad = Mathf.Sqrt(dx * dx + dy * dy) / (n / 2f);
                float ang = (Mathf.Atan2(dy, dx) / (2f * Mathf.PI) + 1f) % 1f;
                bool ray = ((int)(ang * 16f)) % 2 == 0;
                float a = rad < 0.45f ? 1f : rad < 0.7f ? 0.66f : rad < 0.95f ? 0.33f : 0f;
                var c = ray ? HubStyle.BurstA : HubStyle.BurstB;
                c.a = a;
                px[y * n + x] = c;
            }
            tex.SetPixels32(px);
            tex.Apply();
            _burst = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f), 100f);
            return _burst;
        }
    }

    // ------------------------------------------------------------------ Season track

    void BuildSeasonTrack()
    {
        var r = P.retention;
        int tier = Season.TierFor(r.seasonXp);
        Text(_content, $"Tier {tier} of {Season.Tiers}", IronOvalUI.Role.Header, PackStyle.Cream, new Vector2(0f, -2f), new Vector2(160f, 18f));
        ProgressBar(_content, new Vector2(150f, -7f), new Vector2(220f, 8f), Season.TierProgress(r.seasonXp), EpicPurple());
        string xp = tier >= Season.Tiers ? "Complete!" : $"{r.seasonXp % Season.XpPerTier} / {Season.XpPerTier} XP";
        Small(_content, xp, CollectionStyle.Meta, new Vector2(378f, -6f), new Vector2(100f, 10f));
        int claimable = Season.ClaimableCount(r);
        if (claimable > 0)
            DetailButton(_content, "season.all", $"Claim All ({claimable})", new Vector2(470f, -3f), new Vector2(126f, 15f), HubStyle.Red, PackStyle.Cream,
                         () => ClaimRetention(ClaimKind.SeasonTier, 0, null, $"Season {Season.Number(r.seasonId)}", "season.all"), true);

        const float W = 56f, H = 70f, PitchX = 60f, PitchY = 76f;
        for (int t = 1; t <= Season.Tiers; t++)
        {
            int col = (t - 1) % 10, row = (t - 1) / 10;
            var pos = new Vector2(col * PitchX, -28f - row * PitchY);
            bool reached = t <= tier, claimed = Season.Claimed(r, t), ready = reached && !claimed;
            bool milestone = t % 5 == 0;
            var reward = Season.RewardFor(t);
            var tile = Plate(_content, "Tier_" + t, claimed ? HubStyle.PanelDeep : milestone ? HubStyle.Milestone : CollectionStyle.TabPlate, pos, new Vector2(W, H));
            Frame(tile, ready ? PackStyle.Gold : milestone ? EpicPurple() * 0.7f : CollectionStyle.Edge, ready ? 2f : 1f, 0f);
            Small(tile, t.ToString(), reached ? PackStyle.Cream : CollectionStyle.Meta, new Vector2(4f, -4f), new Vector2(20f, 10f));
            if (!reached)
            {
                var lockLabel = Small(tile, "", CollectionStyle.LockedMark, new Vector2(W - 24f, -4f), new Vector2(20f, 10f));
                lockLabel.alignment = TextAlignmentOptions.TopRight;
            }

            // The headline prize, drawn: a paint (star), packs, or coins.
            float iy = -20f;
            if (reward.paints > 0)
            {
                var star = IronOvalUI.Tile(tile, "Icon", T.Icon("star"));
                TopLeft(star.rectTransform, new Vector2(W / 2f - 8f, iy), new Vector2(16f, 16f));
            }
            else if (reward.packs > 0) PackGlyph(tile, new Vector2(W / 2f - 6f, iy), new Vector2(12f, 16f));
            else
            {
                var coin = IronOvalUI.Tile(tile, "Icon", T.Icon("money"));
                TopLeft(coin.rectTransform, new Vector2(W / 2f - 8f, iy), new Vector2(16f, 16f));
            }
            string caption = reward.paints > 0 ? "Paint" : reward.packs > 0 ? (reward.packs == 1 ? "Pack" : $"{reward.packs} Packs") : ShortCoins(reward.coins);
            var c = Small(tile, caption, claimed ? CollectionStyle.Meta : PackStyle.Cream, new Vector2(0f, -41f), new Vector2(W, 10f));
            c.alignment = TextAlignmentOptions.Top;
            if (reward.coins > 0 && (reward.packs > 0 || reward.paints > 0))
            {
                var extra = Small(tile, "+" + ShortCoins(reward.coins), PackStyle.Gold, new Vector2(0f, -53f), new Vector2(W, 10f));
                extra.alignment = TextAlignmentOptions.Top;
            }
            if (claimed)
            {
                var got = Small(tile, "Got", CollectionStyle.Ready, new Vector2(0f, -53f), new Vector2(W, 10f), tracked: true);
                got.alignment = TextAlignmentOptions.Top;
            }
            if (ready)
            {
                var glow = Plate(tile, "Glow", Color.clear, Vector2.zero, new Vector2(W, H));
                Frame(glow, PackStyle.Cream, 1f, 3f);
                _blinkers.Add(glow.gameObject);
            }

            int tierN = t;
            AddItem(tile, "tier." + t, () =>
            {
                if (ready) ClaimRetention(ClaimKind.SeasonTier, tierN, null, $"Tier {tierN}", "tier." + tierN);
                else if (claimed) SetStatus($"Tier {tierN}: claimed.");
                else SetStatus($"Tier {tierN}: {Season.RewardFor(tierN).Describe()}. {tierN * Season.XpPerTier - r.seasonXp:N0} XP to go.");
            });
        }
    }

    // ------------------------------------------------------------------ Trophies

    void BuildTrophies()
    {
        var p = P;
        const float W = 296f, H = 48f, PitchY = 53f;
        for (int i = 0; i < Trophies.All.Length; i++)
        {
            var d = Trophies.All[i];
            int col = i % 2, row = i / 2;
            var pos = new Vector2(col * (W + 8f), -row * PitchY);
            int claimed = Trophies.TierClaimed(p.retention, d.id), reached = Trophies.TierReached(p, d);
            bool ready = reached > claimed;
            var cell = Panel(_content, "Trophy_" + d.id, pos, new Vector2(W, H), claimed >= Trophies.TierCount ? HubStyle.Milestone : HubStyle.Panel);

            var cup = IronOvalUI.Tile(cell, "Cup", T.Icon("trophy"), HubStyle.TierColour(claimed));
            TopLeft(cup.rectTransform, new Vector2(8f, -8f), new Vector2(16f, 16f));
            Small(cell, d.title, PackStyle.Cream, new Vector2(30f, -7f), new Vector2(120f, 10f), tracked: true);

            int count = d.count(p);
            int target = claimed < Trophies.TierCount ? d.thresholds[Math.Min(claimed, d.thresholds.Length - 1)] : d.thresholds[d.thresholds.Length - 1];
            string goal = claimed >= Trophies.TierCount ? "All three earned"
                : $"{Trophies.TierNames[claimed]}: {target} {Unit(d, target)}";
            Small(cell, goal, CollectionStyle.Meta, new Vector2(30f, -20f), new Vector2(160f, 10f));
            ProgressBar(cell, new Vector2(30f, -34f), new Vector2(140f, 7f), count / (float)Math.Max(1, target),
                        HubStyle.TierColour(Math.Min(Trophies.TierCount, claimed + 1)));
            Small(cell, $"{Math.Min(count, target)}/{target}", CollectionStyle.Meta, new Vector2(176f, -33f), new Vector2(60f, 10f));

            // Three medals: filled when taken, outlined when reached and waiting.
            for (int m = 0; m < Trophies.TierCount; m++)
            {
                bool have = m < claimed, waiting = !have && m < reached;
                var medal = Plate(cell, "Medal_" + m, have ? HubStyle.TierColour(m + 1) : HubStyle.PanelDeep,
                                  new Vector2(W - 70f + m * 12f, -7f), new Vector2(9f, 9f));
                Frame(medal, waiting ? PackStyle.Gold : CollectionStyle.Shadow, 1f, 0f);
            }
            if (ready)
            {
                string id = d.id;
                DetailButton(cell, "tr." + d.id, "Claim", new Vector2(W - 62f, -26f), new Vector2(50f, 13f), HubStyle.Red, PackStyle.Cream,
                             () => ClaimRetention(ClaimKind.Trophy, 0, id, $"{d.title} {Trophies.TierNames[claimed]}", "tr." + id), true);
                var glow = Plate(cell, "Glow", Color.clear, Vector2.zero, new Vector2(W, H));
                Frame(glow, PackStyle.Gold, 1f, 0f);
                _blinkers.Add(glow.gameObject);
            }
            else AddItem(cell, "tr." + d.id, () => SetStatus($"{d.title}: {count} {Unit(d, count)} so far."));
        }
    }

    // "1 win", "10 wins"; multi-word units ("top 5s", "packs opened") read fine either way.
    static string Unit(TrophyDef d, int n) =>
        n == 1 && d.unit.EndsWith("s") && d.unit.IndexOf(' ') < 0 ? d.unit.Substring(0, d.unit.Length - 1) : d.unit;
}
