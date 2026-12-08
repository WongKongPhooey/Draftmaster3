using Draftmaster.Weekend;
using UnityEngine;

// Which conversation a booking is, and everything about the player's situation that the content needs but
// the core assembly cannot see: who is paying for the hood, who they are feuding with, how the last race
// finished.
//
// The content itself lives in Core/Conversations — pure and testable. This is the seam where it is handed
// the runtime's facts and turned into the script the venue's host plays.
public static class WeekendScripts
{
    public static WeekendConversation For(WeekendActivity a)
    {
        if (a == null) return null;

        switch (a.kind)
        {
            case ActivityKind.TeamBriefing:
            case ActivityKind.Debrief:
            case ActivityKind.RacePlan:
                return TeamMeetingContent.Build(a);

            case ActivityKind.Orientation:
                return OrientationContent.Build(a, PhoneButtonName(), PhoneWords());

            case ActivityKind.PressConference:
            case ActivityKind.MediaHit:
                return RadioRowContent.Is(a)
                    ? RadioRowContent.Build(a, RaceWeekend.WeekendId, PlayerField()) ?? Press(a)
                    : Press(a);

            case ActivityKind.DriversMeeting:
            case ActivityKind.DriverIntros:
                return CeremonyContent.Build(a);

            case ActivityKind.PitChallenge:
                return PitChallenge.Intro(a);

            case ActivityKind.SponsorDuty:
            case ActivityKind.PhotoShoot:
                return SponsorContent.Build(a, LeadSponsor());

            case ActivityKind.Autographs:
            case ActivityKind.HaulerParade:
            case ActivityKind.GridWalk:
                return SigningContent.Build(a);

            default:
                return null;   // on-track sessions and spectating are not conversations
        }
    }

    // ------------------------------------------------------------------ the phone

    // The key the orientation tells the player to press. Read off the live phone rather than written into
    // the content, so a rebound toggle cannot leave the one conversation that explains the phone naming a
    // key that does nothing. The core assembly cannot see PhoneUI, which is why this is the seam.
    public static string PhoneKeyName()
    {
        var phone = PhoneUI.Instance;
        var key = phone != null ? phone.toggleKey : UnityEngine.InputSystem.Key.P;
        if (key == UnityEngine.InputSystem.Key.None) key = UnityEngine.InputSystem.Key.P;
        return key.ToString().ToUpperInvariant();
    }

    // What the briefing calls the phone button: the key, or the pad's button while a pad is in use. Kept
    // apart from PhoneKeyName, which is the keyboard half of a two-device control hint.
    static string PhoneButtonName() =>
        InputGlyphs.UsingTouch ? "the phone button"
                               : InputGlyphs.Label(PhoneKeyName(), Draftmaster.Controls.PadBindings.Phone);

    // The rest of the phone's controls, worded for the device in the player's hands.
    static OrientationContent.PhoneWords PhoneWords()
    {
        // A phone: the button in the bottom-left corner, taps on the tiles, the arrow by the title to go back.
        if (InputGlyphs.UsingTouch)
            return new OrientationContent.PhoneWords
            {
                move = "Drag",
                open = "a tap",
                back = "the arrow",
                sheet = "the full weekend sheet",
                press = "Tap the phone button, bottom left",
            };
        if (!InputGlyphs.UsingGamepad) return new OrientationContent.PhoneWords();
        return new OrientationContent.PhoneWords
        {
            move = "The d-pad",
            open = InputGlyphs.PadName(Draftmaster.Controls.PadBindings.Confirm),
            back = InputGlyphs.PadName(Draftmaster.Controls.PadBindings.Back),
            sheet = "d-pad down",
        };
    }

    // ------------------------------------------------------------------ the press

    // The question bank is already pure and already scores its own answers, so a press conference becomes a
    // conversation by asking it for its questions and pricing each answer through the same Score() the
    // panel used. Nothing about what an answer is worth changed when the room became a room.
    static WeekendConversation Press(WeekendActivity a)
    {
        var ctx = BuildContext(a);
        bool hit = a.kind == ActivityKind.MediaHit;
        var questions = PressConferenceContent.Build(ctx, a.id, hit ? 1 : 3);

        var c = new WeekendConversation
        {
            statKey = "pressconferences",
            statCount = 1,
            greeting = hit
                ? new[] { "Two minutes, live in thirty seconds. One question, that is all they want." }
                : new[]
                {
                    "Take the middle chair. Water is in front of you.",
                    "Room is about half full and they have been here since the trucks ran.",
                },
            farewell = hit
                ? new[] { "And we are clear. Thanks." }
                : new[] { "That is time. Thank you, everybody." },
        };

        foreach (var q in questions)
        {
            if (q == null || q.answers == null || q.answers.Count == 0) continue;

            var beat = new WeekendBeat
            {
                speaker = string.IsNullOrEmpty(q.outlet) ? q.reporter : $"{q.reporter}, {q.outlet}",
                line = q.text,
                question = q.text,
            };

            foreach (var answer in q.answers)
            {
                var scored = PressConferenceContent.Score(answer, ctx);
                beat.choices.Add(new WeekendChoice
                {
                    text = answer.text,
                    response = PressConferenceContent.Reaction(answer),
                    money = scored.money,
                    appeal = scored.fanAppeal,
                    sponsor = scored.sponsorMood,
                    morale = scored.teamMorale,
                    media = scored.mediaStanding,
                    setup = scored.setupGain,
                    rivalName = scored.rivalName,
                    rivalDelta = scored.rivalDelta,
                    score = Mathf.Clamp01(scored.score),
                });
            }

            c.Add(beat);
        }

        c.headline = o =>
            o.mediaStanding >= 8f ? "You gave them something to write, and they wrote it."
            : o.mediaStanding <= -6f ? "A short room, a shorter answer, and nobody left with a story."
            : o.sponsorMood < 0f ? "Honest. The people paying for the hood will have watched that."
            : "Questions taken, nothing broken. That is a press conference.";
        return c;
    }

    // The drivers radio row can ask the player to name: everybody else entered in the player's championship,
    // keyed by the name they race under so the relationship lands on the same person the track knows.
    static System.Collections.Generic.List<RadioRowContent.FieldDriver> PlayerField()
    {
        var field = new System.Collections.Generic.List<RadioRowContent.FieldDriver>();
        var row = ScoutingLedger.SeriesRow(SeriesCatalog.PlayerSeries);
        if (row == null) return field;

        int me = PlayerDriver.CarNumber;
        foreach (var d in SeriesRoster.Drivers(row))
        {
            if (d == null || (me > 0 && d.CarNumber == me)) continue;
            string key = RosterLookup.LabelName(d);
            if (string.IsNullOrEmpty(key) || DriverRelationships.IsPlayerName(key)) continue;
            string name = $"{d.FirstName} {d.LastName}".Trim();
            field.Add(new RadioRowContent.FieldDriver(string.IsNullOrEmpty(name) ? key : name, key));
        }
        return field;
    }

    // Everything the question bank needs about where the player is standing.
    public static PressContext BuildContext(WeekendActivity a)
    {
        return new PressContext
        {
            series = SeriesCatalog.PlayerSeries,
            trackName = TrackSelection.CurrentDisplayName,
            rivalName = WorstRival(),
            sponsorName = LeadSponsor(),
            weekendId = RaceWeekend.WeekendId,
            raceDay = a != null && WeekendSlots.Day(a.slot) == WeekendSlots.Day(WeekendTimetable.RaceTime(SeriesCatalog.PlayerSeries).slot),
            mediaStanding = WeekendLedger.MediaStanding,
            lastFinish = PlayerStatsLedger.Get("lastfinish"),
            qualifiedWell = QualifiedWell(),
            ranPractice = TeamMeetingContent.RanOwnPractice(),
        };
    }

    // The driver the player is on worst terms with. Negative values are bad blood; anything above the
    // threshold is not a feud worth a question.
    static string WorstRival()
    {
        string me = DriverRelationships.PlayerName;
        string worst = "";
        float lowest = -15f;
        foreach (var (a, b, value) in DriverRelationships.AllPairs())
        {
            string other = a == me ? b : (b == me ? a : null);
            if (other == null) continue;
            if (value < lowest) { lowest = value; worst = other; }
        }
        return worst;
    }

    public static string LeadSponsor()
    {
        var deals = Draftmaster.Sponsors.SponsorBook.Deals;
        for (int i = 0; i < deals.Count; i++)
            if (deals[i] != null && deals[i].IsPlaced && deals[i].IsActive) return deals[i].sponsorName;
        for (int i = 0; i < deals.Count; i++)
            if (deals[i] != null && deals[i].IsActive) return deals[i].sponsorName;
        return "";
    }

    static bool QualifiedWell()
    {
        var grid = RaceWeekend.GridOrder;
        if (grid == null) return false;
        for (int i = 0; i < grid.Count && i < 10; i++)
            if (grid[i] != null && grid[i].isPlayer) return true;
        return false;
    }
}
