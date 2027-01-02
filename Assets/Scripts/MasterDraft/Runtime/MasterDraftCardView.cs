using Draftmaster.MasterDraft;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// Draws a card procedurally on the 640x360 kit canvas: a frame in the rarity's colour, the OVR (not on cars), the type, the
// name and the stats that matter for that type. No art is needed.
//
// ART HOOK: if a sprite exists at Resources/MasterDraft/Cards/<artKey> (CardDefinition.artKey, e.g.
// "driver_12", "car_FRD_2"), it is drawn in the portrait box behind the name. Drop art in
// and it appears; nothing else changes.
//
// SHINY: a car card wearing an alternate paint (CardDefinition.Shiny — a pack's alt paint pull) shows the paint's
// livery between the name and the stats, reads ALT where the type goes, and carries MasterDraftCardShine: a holo
// frame, a sweeping sheen and twinkling glitter. Its boost to the driver (PaintBoosts) is printed as "SSW +2": in place
// of the stat line on a small card, on the rarity line on a big one.
public static class MasterDraftCardView
{
    public const string ArtFolder = "MasterDraft/Cards/";

    // Small driver cards stack three stat lines; this pulls them 2px closer at the Data size (TMP line
    // spacing is in hundredths of an em: 12.5 at 16px = 2px).
    const float SmallStatLineSpacing = -12.5f;

    public static readonly Color EpicPurple = new Color32(0xa0, 0x6c, 0xe8, 0xff);

    public static Color RarityColour(Rarity r)
    {
        var t = PixelUITheme.Instance;
        switch (r)
        {
            case Rarity.Legendary: return t != null ? t.gold : new Color(0.95f, 0.76f, 0.3f);
            case Rarity.Epic: return EpicPurple;
            case Rarity.Rare: return t != null ? t.info : new Color(0.29f, 0.56f, 0.88f);
            default: return t != null ? t.textDim : Color.grey;
        }
    }

    public static string TypeShort(CardType t) => t switch
    {
        CardType.Driver => "DRV",
        CardType.Car => "CAR",
        _ => "CC",
    };

    // The top right corner of a face: a driver's series ("TRK"; a car has its own in its name), "ALT" on a shiny car.
    static string Corner(CardDefinition d) =>
        d.Shiny ? "ALT" : d.type == CardType.Driver ? CardSeries.Of(d).Code : TypeShort(d.type);

    // Space between the two stat columns on a car or crew chief face.
    const float StatColumnGap = 10f;

    // The stats a card face prints, as rows of one or two cells. A driver gets their three highest stats, one per row
    // (CardText.DriverFaceStats — at least one is always a Short Track / Speedway / Superspeedway / Road
    // Course aptitude); cars and crew chiefs get two rows of up to two.
    static CardText.FaceStat[][] StatRows(CardDefinition d)
    {
        static CardText.FaceStat S(string label, int value) => new CardText.FaceStat(label, value, false);
        switch (d.type)
        {
            case CardType.Driver:
            {
                var stats = CardText.DriverFaceStats(d);
                var rows = new CardText.FaceStat[stats.Length][];
                for (int i = 0; i < stats.Length; i++) rows[i] = new[] { stats[i] };
                return rows;
            }
            case CardType.Car:
                return new[] { new[] { S("PWR", d.power), S("HND", d.handling) }, new[] { S("DRF", d.draft), S("REL", d.reliability) } };
            default:
                return new[] { new[] { S("PIT", d.pitSpeed), S("STR", d.strategy) }, new[] { S("SET", d.setup) } };
        }
    }

    // Prints the first `rowCount` stat rows at the bottom left of the face: in each column the short names on the left
    // edge ("Stats") and the values on the right edge ("StatValues"). A second column that doesn't fit (the narrow
    // small faces) is left off. height 0 = just tall enough for the rows. Returns the height used.
    static float PrintStats(RectTransform inner, CardText.FaceStat[][] rows, int rowCount, Vector2 offset, float width,
                            float height = 0f, float lineSpacing = 0f)
    {
        var t = PixelUITheme.Instance;
        var colour = t != null ? t.textDim : Color.grey;
        int columns = 1;
        for (int r = 0; r < rowCount; r++) columns = Mathf.Max(columns, rows[r].Length);

        float columnW = width;
        for (int c = 0; c < columns; c++)
        {
            string names = "", values = "";
            for (int r = 0; r < rowCount; r++)
            {
                if (r > 0) { names += "\n"; values += "\n"; }
                // A space holds an empty cell's line: TMP drops a trailing empty one, which would sink the row above.
                bool empty = c >= rows[r].Length;
                names += empty ? " " : rows[r][c].label;
                values += empty ? " " : rows[r][c].value.ToString();
            }

            string suffix = c == 0 ? "" : (c + 1).ToString();
            var name = IronOvalUI.Label(inner, "Stats" + suffix, names, IronOvalUI.Role.Data, colour);
            var value = IronOvalUI.Label(inner, "StatValues" + suffix, values, IronOvalUI.Role.Data, colour);
            name.lineSpacing = value.lineSpacing = lineSpacing;
            name.textWrappingMode = value.textWrappingMode = TextWrappingModes.NoWrap;
            name.overflowMode = value.overflowMode = TextOverflowModes.Overflow;

            if (c == 0)
            {
                if (height <= 0f) height = Mathf.Round(name.GetPreferredValues(names).y);
                if (columns > 1)
                {
                    float split = Mathf.Floor((width - (columns - 1) * StatColumnGap) / columns);
                    if (split >= name.GetPreferredValues("PWR 99").x) columnW = split;
                    else columns = 1;
                }
            }

            var at = offset + new Vector2(c * (columnW + StatColumnGap), 0f);
            BottomLeft(name.rectTransform, at, new Vector2(columnW, height));
            BottomLeft(value.rectTransform, at, new Vector2(columnW, height));
            value.alignment = TextAlignmentOptions.BottomRight;
        }
        return height;
    }

    // Every stat, for the detail view.
    public static string FullStats(CardDefinition d)
    {
        switch (d.type)
        {
            case CardType.Driver:
                return $"{CardSeries.Of(d).Name}  #{d.carNumber}  {d.team}\n" +
                       $"Short Tracks {d.shortTracks}   Speedways {d.speedways}\n" +
                       $"Superspeedways {d.superspeedways}   Road Courses {d.roadCourses}\n" +
                       $"Dirt {d.dirtCourses}\n" +
                       $"Qualifying {d.qualifying}   Consistency {d.consistency}\n" +
                       $"Aggression {d.aggression}   Awareness {d.awareness}\n" +
                       $"Tyre Management {d.tyreManagement}";
            case CardType.Car:
                return (d.Shiny ? $"Alt paint: {d.paintName}\n" : "") +
                       (PaintBoosts.HasBoost(d) ? $"Driver boost: {PaintBoosts.Long(d)}\n" : "") +
                       $"Power {d.power}   Handling {d.handling}\nDraft {d.draft}   Reliability {d.reliability}";
            default:
                return $"Pit Speed {d.pitSpeed}   Strategy {d.strategy}\nSetup {d.setup}";
        }
    }

    // Builds a card at `size` under `parent`. faceDown draws the back only (pack opening). compact picks the small
    // face (stats stacked under the name, no rarity line) whatever the size; by default cards under 100 px wide get it.
    public static RectTransform Build(Transform parent, CardDefinition d, Vector2 size, bool faceDown = false, bool? compact = null)
    {
        var t = PixelUITheme.Instance;
        var root = new GameObject("Card", typeof(RectTransform), typeof(Image));
        root.transform.SetParent(parent, false);
        var rt = (RectTransform)root.transform;
        rt.sizeDelta = size;
        var frame = root.GetComponent<Image>();
        frame.color = faceDown || d == null ? (t != null ? t.plateLight : Color.grey)
                    : d.Shiny ? MasterDraftCardShine.Holo[0] : RarityColour(d.rarity);

        var inner = Box(rt, "Inner", t != null ? t.plateDeep : Color.black, 3f);

        if (faceDown || d == null)
        {
            var back = IronOvalUI.Label(inner, "Back", "Master\nDraft", IronOvalUI.Role.Header, t != null ? t.goldShade : Color.yellow);
            Fill(back.rectTransform, 2f);
            back.alignment = TextAlignmentOptions.Center;
            return rt;
        }

        bool small = compact ?? size.x < 100f;
        float pad = 6f;

        // Art hook — behind the text, top half.
        var art = string.IsNullOrEmpty(d.artKey) ? null : Resources.Load<Sprite>(ArtFolder + d.artKey);
        if (art != null)
        {
            var img = new GameObject("Art", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            img.transform.SetParent(inner, false);
            img.sprite = art;
            img.preserveAspect = true;
            img.raycastTarget = false;
            var art_ = img.rectTransform;
            art_.anchorMin = new Vector2(0f, 0.45f);
            art_.anchorMax = new Vector2(1f, 1f);
            art_.offsetMin = new Vector2(pad, 0f);
            art_.offsetMax = new Vector2(-pad, -pad);
        }

        // Cars, alt paints included, don't print their rating; drivers and crew chiefs do.
        if (d.type != CardType.Car)
        {
            var ovr = IronOvalUI.Label(inner, "OVR", d.overall.ToString(), IronOvalUI.Role.Header, RarityColour(d.rarity));
            TopLeft(ovr.rectTransform, new Vector2(pad, -pad), new Vector2(40f, 18f));
        }

        var type = IronOvalUI.Label(inner, "Type", Corner(d), IronOvalUI.Role.Data, t != null ? t.textDim : Color.grey);
        TopLeft(type.rectTransform, new Vector2(size.x - 6f - 40f - pad, -pad), new Vector2(40f, 18f));
        type.alignment = TextAlignmentOptions.TopRight;

        var name = IronOvalUI.Label(inner, "Name", d.name, IronOvalUI.Role.Body, t != null ? t.text : Color.white);
        TopLeft(name.rectTransform, new Vector2(pad, -pad - 20f), new Vector2(size.x - 6f - 2 * pad, 36f));
        name.textWrappingMode = TextWrappingModes.Normal;
        name.overflowMode = TextOverflowModes.Ellipsis;
        // Two lines is all there is: "National FRD Champion" takes three on most faces and would lose its trim.
        if (d.type == CardType.Car && name.GetPreferredValues(d.name, name.rectTransform.sizeDelta.x, 1000f).y > 2.5f * name.GetPreferredValues("A").y)
            name.text = CardSeries.ShortName(d);

        var stats = StatRows(d);
        if (small && d.type == CardType.Driver)
        {
            // All three stats, stacked at the bottom with the lines pulled 2px closer (caps and digits only,
            // so nothing collides); the name takes what is left above them — two lines on every small size
            // in use (74x90 the tightest), one with an ellipsis if a card is ever smaller.
            float innerH = size.y - 6f;
            const float statsBottom = 3f;
            float statsH = PrintStats(inner, stats, stats.Length, new Vector2(pad, statsBottom), size.x - 6f - 2 * pad,
                                      lineSpacing: SmallStatLineSpacing);

            float line = name.GetPreferredValues("A").y;
            float statsTop = innerH - statsBottom - statsH;
            float nameTop = Mathf.Clamp(statsTop - Mathf.Ceil(2f * line), pad + Mathf.Round(line), pad + 20f);
            TopLeft(name.rectTransform, new Vector2(pad, -nameTop),
                    new Vector2(size.x - 6f - 2 * pad, Mathf.Min(36f, statsTop - nameTop)));
            name.textWrappingMode = TextWrappingModes.Normal;   // TopLeft resets it
        }
        else if (small)
        {
            string boost = PaintBoosts.Short(d);
            if (boost.Length > 0)
            {
                var stat = IronOvalUI.Label(inner, "Stats", boost, IronOvalUI.Role.Data, MasterDraftCardShine.CalloutColour);
                BottomLeft(stat.rectTransform, new Vector2(pad, pad), new Vector2(size.x - 6f - 2 * pad, 18f));
                stat.overflowMode = TextOverflowModes.Ellipsis;
                stat.textWrappingMode = TextWrappingModes.NoWrap;
            }
            else PrintStats(inner, stats, 1, new Vector2(pad, pad), size.x - 6f - 2 * pad, 18f);
        }
        else
        {
            PrintStats(inner, stats, stats.Length, new Vector2(pad, pad + 16f), size.x - 6f - 2 * pad, size.y * 0.45f);

            string alt = PaintBoosts.HasBoost(d) ? "  " + PaintBoosts.Short(d) : d.Shiny ? "  Alt Paint" : "";
            var rarity = IronOvalUI.Label(inner, "Rarity", CardText.RarityName(d.rarity) + alt,
                                          IronOvalUI.Role.Data, RarityColour(d.rarity));
            BottomLeft(rarity.rectTransform, new Vector2(pad, pad), new Vector2(size.x - 6f - 2 * pad, 16f));
        }

        if (d.Shiny)
        {
            if (art == null) ShinyLivery(inner, d, name, size, small, pad);
            MasterDraftCardShine.Add(rt, frame, inner, type, root.GetInstanceID());
        }
        return rt;
    }

    // The alt paint itself, centred in the gap between the name and the stats: whole-pixel scale where it fits, else
    // shrunk to fit. A small card's name drops to one line to make the room.
    static void ShinyLivery(RectTransform inner, CardDefinition d, TMP_Text name, Vector2 size, bool small, float pad)
    {
        var sprite = string.IsNullOrEmpty(d.paintLivery) ? null : Resources.Load<Sprite>(d.paintLivery);
        if (sprite == null) return;

        float innerW = size.x - 6f, innerH = size.y - 6f;
        float nameH = 36f;
        if (small)
        {
            nameH = Mathf.Ceil(name.GetPreferredValues("A").y);
            name.rectTransform.sizeDelta = new Vector2(name.rectTransform.sizeDelta.x, nameH);
            name.textWrappingMode = TextWrappingModes.NoWrap;
            name.overflowMode = TextOverflowModes.Ellipsis;
        }
        float top = innerH - (pad + 20f + nameH) - 2f;
        float bottom = small ? pad + 20f : pad + 16f + 36f;   // over the stat line(s)
        float bandH = top - bottom, bandW = innerW - 2f * pad;
        if (bandH < 8f) return;

        float k = Mathf.Min(bandH / sprite.rect.height, bandW / sprite.rect.width);
        if (k >= 1f) k = Mathf.Floor(k);
        float w = Mathf.Round(sprite.rect.width * k), h = Mathf.Round(sprite.rect.height * k);

        var img = new GameObject("Livery", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        img.transform.SetParent(inner, false);
        img.sprite = sprite;
        img.preserveAspect = true;
        img.raycastTarget = false;
        BottomLeft(img.rectTransform, new Vector2(Mathf.Round((innerW - w) / 2f), Mathf.Round(bottom + (bandH - h) / 2f)),
                   new Vector2(w, h));
    }

    // A filled child rect inset from its parent.
    public static RectTransform Box(RectTransform parent, string name, Color colour, float inset)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.color = colour;
        img.raycastTarget = false;
        var rt = (RectTransform)go.transform;
        Fill(rt, inset);
        return rt;
    }

    // A hollow rectangle of four bars — the selection frame. Needs no sprite, so it can't go missing.
    public static RectTransform Outline(RectTransform target, Color colour, float thickness, float outset)
    {
        var go = new GameObject("Focus", typeof(RectTransform));
        go.transform.SetParent(target, false);
        var rt = (RectTransform)go.transform;
        Fill(rt, -outset);
        Bar(rt, colour, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -thickness), Vector2.zero);
        Bar(rt, colour, new Vector2(0f, 0f), new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, thickness));
        Bar(rt, colour, new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(thickness, 0f));
        Bar(rt, colour, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-thickness, 0f), Vector2.zero);
        return rt;
    }

    static void Bar(RectTransform parent, Color colour, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
    {
        var go = new GameObject("Bar", typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var img = go.GetComponent<Image>();
        img.color = colour;
        img.raycastTarget = false;
        var rt = (RectTransform)go.transform;
        rt.anchorMin = aMin;
        rt.anchorMax = aMax;
        rt.offsetMin = oMin;
        rt.offsetMax = oMax;
    }

    public static void Fill(RectTransform rt, float inset)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(inset, inset);
        rt.offsetMax = new Vector2(-inset, -inset);
    }

    static void TopLeft(RectTransform rt, Vector2 offset, Vector2 size)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = offset;
        rt.sizeDelta = size;
        if (rt.TryGetComponent<TMP_Text>(out var text)) { text.alignment = TextAlignmentOptions.TopLeft; text.textWrappingMode = TextWrappingModes.NoWrap; }
    }

    static void BottomLeft(RectTransform rt, Vector2 offset, Vector2 size)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 0f);
        rt.pivot = new Vector2(0f, 0f);
        rt.anchoredPosition = offset;
        rt.sizeDelta = size;
        if (rt.TryGetComponent<TMP_Text>(out var text)) text.alignment = TextAlignmentOptions.BottomLeft;
    }
}
