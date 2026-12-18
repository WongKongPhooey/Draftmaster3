using Draftmaster.Sim;
using UnityEngine;

// What the player is told about their damaged car while it is in the pits: how much of it is repaired, how much damage
// is left and how long the car will be sat there. One panel, centred, for every way a car gets repaired - a stop the
// player drove in for or one Auto made (PlayerPitService), and a tow (PitCrewRepair).
public static class RepairReadout
{
    // Damage a stop charges time for. Less goes with the tyres and needs no telling.
    public static bool WorthSaying(VehicleDamage body) => body != null && body.DamageLevel >= PitRepair.FreeBelow;

    // Where the panel's top edge sits: 30% down the screen, centred across it, so on a landscape screen and on a phone
    // held upright alike it lands just above the parked car the camera has in the middle.
    public static float Y => Mathf.Round(Screen.height * 0.30f);

    // The crew are on the bodywork.
    public static void Working(float y, PitBodyRepair job) => Working(y, job.Repaired01, job.Damage, job.SecondsLeft);

    public static void Working(float y, float repaired01, float damage01, float secondsLeft) =>
        Draw(y, $"Repairing…  {PitRepair.RepairedPercent(repaired01)}% repaired", repaired01,
             damage01, $"{PitRepair.Clock(secondsLeft)} left");

    // They have yet to start on it: `title` is what the car is waiting for first.
    public static void ToCome(float y, string title, float damage01) => ToCome(y, title, damage01, PitRepair.Seconds(damage01));

    public static void ToCome(float y, string title, float damage01, float seconds) =>
        Draw(y, title, 0f, damage01, $"then {PitRepair.Clock(seconds)} of repairs");

    static void Draw(float y, string title, float repaired01, float damage01, string time)
    {
        if (Event.current.type != EventType.Repaint) return;
        // A size up on a phone or tablet, as every other prompt is (PixelGUI.MustRead); desktop unchanged.
        using (PixelGUI.MustRead()) DrawPanel(y, title, repaired01, damage01, time);
    }

    static void DrawPanel(float y, string title, float repaired01, float damage01, string time)
    {
        string damage = $"Damage {PitRepair.DamagePercent(damage01)}%";
        GUIStyle head = PixelGUI.Heading, label = PixelGUI.Label;
        float inset = PixelGUI.Px(4f + 6f), gap = PixelGUI.Px(4f);
        float headH = head.fontSize + PixelGUI.Px(2f), barH = PixelGUI.Px(8f), labelH = PixelGUI.LineH;

        // Never narrower than the stop's other callouts, so the panel does not jump about as the clock ticks.
        float text = Mathf.Max(head.CalcSize(PixelGUI.TempContent(title)).x,
                               label.CalcSize(PixelGUI.TempContent(damage)).x + PixelGUI.Px(16f) + label.CalcSize(PixelGUI.TempContent(time)).x);
        float w = Mathf.Max(PixelGUI.Px(240f), PixelGUI.SnapUp(text) + inset * 2f);
        float h = inset * 2f + headH + gap + barH + gap + labelH;
        var box = new Rect(Mathf.Round((Screen.width - w) * 0.5f), Mathf.Round(y), w, h);
        PixelGUI.Panel(box);

        float x = box.x + inset, width = box.width - inset * 2f, top = box.y + inset;
        Text(new Rect(x, top, width, headH), title, head, PixelGUI.Gold, TextAnchor.MiddleCenter);
        top += headH + gap;
        PixelGUI.Bar(new Rect(x, top, width, barH), repaired01, PixelGUI.Confirm);
        top += barH + gap;
        Text(new Rect(x, top, width, labelH), damage, label,
             damage01 < PitRepair.FreeBelow ? PixelGUI.Confirm : damage01 < 0.3f ? PixelGUI.Gold : PixelGUI.Danger, TextAnchor.MiddleLeft);
        Text(new Rect(x, top, width, labelH), time, label, PixelGUI.Text, TextAnchor.MiddleRight);
    }

    static void Text(Rect r, string text, GUIStyle style, Color colour, TextAnchor align)
    {
        var prevAlign = style.alignment;
        var prevColour = style.normal.textColor;
        style.alignment = align;
        style.normal.textColor = colour;
        GUI.Label(r, text, style);
        style.alignment = prevAlign;
        style.normal.textColor = prevColour;
    }
}
