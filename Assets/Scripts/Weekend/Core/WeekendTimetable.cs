using System.Collections.Generic;
using UnityEngine;

namespace Draftmaster.Weekend
{
    // The printed schedule for one race weekend at one track, built from the shape a real modern stock-car
    // weekend has: all three championships practise on Friday and the trucks race that night, the
    // second-tier cars qualify Saturday morning and race Saturday afternoon, and the top series qualifies
    // Saturday afternoon before racing Sunday. Everything else in the three days is the obligations that fill a
    // driver's time around their own two hours in the car - the pre-weekend strategy meeting, hauler parade,
    // media availability, signing sessions, sponsor hospitality, and on race day the mandatory drivers
    // meeting two hours before green followed by driver intros on stage.
    //
    // Whichever series the player is entered in, THEIR sessions become drivable (Practice/Qualifying/Race)
    // and the other two championships' sessions become things to go and watch. The mandatory race-day beats
    // are placed relative to the player's own race, so a truck driver's Friday evening carries the drivers
    // meeting and the intros while Cup's Sunday is somebody else's schedule to watch.
    //
    // Pure and deterministic: same (playerSeries, weekendId) in, same timetable out, every rebuild - which
    // matters because the weekend reloads the race scene between sessions and rebuilds this every time.
    //
    // TWO WAYS A WEEKEND GETS BUILT. If there is an authored plan file for this track and series
    // (Resources/Weekends/<Track>.<Series>.json) then that file IS the weekend and none of the procedural
    // building below runs: what somebody laid out by hand is what plays, including the empty half-days.
    // Without one, the generated schedule here still stands the round up, which is what keeps the rest of
    // the calendar playable while one circuit is being authored. See WeekendPlanLibrary.
    public class WeekendTimetable
    {
        public RacingSeries playerSeries;
        public int weekendId;
        public string trackName = "";

        readonly List<WeekendActivity> _activities = new();
        public IReadOnlyList<WeekendActivity> Activities => _activities;

        // ---------------------------------------------------------------- session schedule

        // When each championship's own sessions run. Minutes from midnight on the slot's day.
        public struct SessionTime
        {
            public WeekendSlot slot;
            public int startMinute;
            public int minutes;
            public SessionTime(WeekendSlot s, int start, int mins) { slot = s; startMinute = start; minutes = mins; }
        }

        // Every championship practises on Friday, whoever the player is entered with. Cup's session used to
        // open Saturday morning, which left a Cup driver's whole first day with nothing to drive — three
        // half-days of hospitality before the car was ever started. It now slots in between the truck
        // qualifying that ends at 14:00 and the National practice that picks up at 15:00, so the circuit
        // runs continuously through Friday afternoon and the first day always has a session in it.
        public static SessionTime PracticeTime(RacingSeries s) => s switch
        {
            RacingSeries.Trucks => new SessionTime(WeekendSlot.FridayAM, 10 * 60, 75),
            RacingSeries.National => new SessionTime(WeekendSlot.FridayPM, 15 * 60, 75),
            _ => new SessionTime(WeekendSlot.FridayPM, 14 * 60, 60),
        };

        public static SessionTime QualifyingTime(RacingSeries s) => s switch
        {
            RacingSeries.Trucks => new SessionTime(WeekendSlot.FridayPM, 13 * 60, 60),
            RacingSeries.National => new SessionTime(WeekendSlot.SaturdayAM, 9 * 60, 60),
            _ => new SessionTime(WeekendSlot.SaturdayPM, 14 * 60, 60),
        };

        public static SessionTime RaceTime(RacingSeries s) => s switch
        {
            RacingSeries.Trucks => new SessionTime(WeekendSlot.FridayPM, 19 * 60, SeriesCatalog.RaceMinutes(RacingSeries.Trucks)),
            RacingSeries.National => new SessionTime(WeekendSlot.SaturdayPM, 16 * 60 + 30, SeriesCatalog.RaceMinutes(RacingSeries.National)),
            _ => new SessionTime(WeekendSlot.SundayPM, 14 * 60, SeriesCatalog.RaceMinutes(RacingSeries.Cup)),
        };

        // ---------------------------------------------------------------- build

        // `demoRound` is the venue's 0-based round on the demo calendar (Draftmaster.Tracks.DemoCalendar), or -1
        // for a track that is not on it. A demo round does not get the whole generated sheet: its weekend
        // carries one quest a day (BuildRoundQuests) on top of the sessions, the team meetings and the race-day
        // ceremony, so the four demo venues share the weekend's quests out between them instead of the opener
        // running every one of them and each round after it repeating the lot.
        public static WeekendTimetable Build(RacingSeries playerSeries, int weekendId, string trackName = "",
                                             int demoRound = -1)
        {
            var t = new WeekendTimetable { playerSeries = playerSeries, weekendId = weekendId, trackName = trackName ?? "" };

            var plan = WeekendPlanLibrary.For(t.trackName, playerSeries);
            if (plan != null)
            {
                t.authored = true;
                WeekendPlanLibrary.Apply(plan, t, playerSeries);
                t.ApplyHouseRules();
                t._activities.Sort(Chronological);
                return t;
            }

            t.BuildSessions();
            t.BuildTeamMeetings();
            if (demoRound >= 0 && demoRound < DemoRounds)
            {
                t.demoRound = demoRound;
                t.BuildRoundQuests(demoRound);
            }
            else
            {
                var rng = WeekendRandom.For(weekendId, (int)playerSeries, 7717);
                t.BuildObligations(ref rng);
            }
            t.BuildRaceDayCeremony();
            t.ApplyHouseRules();
            t._activities.Sort(Chronological);
            return t;
        }

        // What every weekend obeys whoever wrote it, the generator or a plan file: retired kinds come off (the
        // hauler parade — one fan walk too many in a weekend already full of them), and somebody else's
        // practice and qualifying are free to skip. Run after the build, not inside it, so the generator's
        // random draws and every booking id stay exactly what they were.
        void ApplyHouseRules()
        {
            var removed = new HashSet<string>();
            _activities.RemoveAll(a =>
            {
                if (!ActivityKinds.IsRetired(a.kind)) return false;
                removed.Add(a.id);
                return true;
            });
            foreach (var a in _activities)
            {
                if (!string.IsNullOrEmpty(a.requiresId) && removed.Contains(a.requiresId)) a.requiresId = "";
                if (!ActivityKinds.IsOptional(a.kind)) continue;
                a.mandatory = false;
                a.skipMoneyPenalty = 0;
                a.skipAppealPenalty = 0f;
                a.skipReason = "";
            }
        }

        // The demo round this sheet was built for, or -1 for the full generated weekend (or a plan file). A demo
        // round carries only its own share of the quests, so a kind missing from it was never booked here
        // rather than taken off - which is what PhotoShootProgress needs to tell apart.
        public int demoRound = -1;

        // Built from a plan file rather than generated. The schedule screen says so, and the editor tooling
        // uses it to decide whether it is looking at something it is allowed to overwrite.
        public bool authored;

        // Place a booking exactly where an authored plan says, with none of the generated schedule's opinions
        // about where things belong. WeekendPlanLibrary fills in the rest of the fields.
        //
        // Separate from Add() on purpose: Add() is the procedural builder's helper and carries its defaults
        // (the location column is derived from the kind, the series is always the player's). An authored
        // booking states its own series, because half the point of a hand-written weekend is putting the
        // player in a grandstand for somebody else's qualifying.
        public WeekendActivity AddAuthored(WeekendSlot slot, int startMinute, int minutes,
                                           ActivityKind kind, RacingSeries series)
        {
            var a = new WeekendActivity
            {
                slot = slot,
                startMinute = startMinute,
                minutes = minutes,
                kind = kind,
                series = series,
                location = WeekendVenues.For(kind) == WeekendVenue.None
                    ? "Track"
                    : WeekendVenues.ShortLabel(WeekendVenues.For(kind)),
                sponsorExtra = kind == ActivityKind.PhotoShoot,
            };
            a.id = MakeId(a);
            _activities.Add(a);
            return a;
        }

        // The booking at an exact half-day, time and kind — how a plan file's `requires` is turned into the
        // activity id the ledger gates on.
        public WeekendActivity Find(WeekendSlot slot, int startMinute, ActivityKind kind)
        {
            foreach (var a in _activities)
                if (a.slot == slot && a.startMinute == startMinute && a.kind == kind) return a;
            return null;
        }

        public WeekendActivity FirstOfKind(ActivityKind kind)
        {
            foreach (var a in _activities) if (a.kind == kind) return a;
            return null;
        }

        static int Chronological(WeekendActivity a, WeekendActivity b)
        {
            int bySlot = a.slot.CompareTo(b.slot);
            if (bySlot != 0) return bySlot;
            int byTime = a.startMinute.CompareTo(b.startMinute);
            return byTime != 0 ? byTime : string.CompareOrdinal(a.id, b.id);
        }

        // Every championship's practice, qualifying and race. The player's own become drivable; the other
        // two become somewhere to be a spectator.
        void BuildSessions()
        {
            foreach (var s in SeriesCatalog.All)
            {
                bool mine = s == playerSeries;
                string code = SeriesCatalog.ShortCode(s);
                string nick = SeriesCatalog.Nickname(s);

                Add(PracticeTime(s), mine ? ActivityKind.Practice : ActivityKind.SpectatePractice, s,
                    code + " Practice",
                    mine ? "Run the R&D list: long runs, tyre falloff, and a mock qualifying lap at the end."
                         : "Optional. Watch the " + nick + " field from the wall and scout their drivers.",
                    mine ? "Your pit box" : "Pit wall");

                Add(QualifyingTime(s), mine ? ActivityKind.Qualifying : ActivityKind.SpectateQualifying, s,
                    code + " Qualifying",
                    mine ? "One lap that decides where you start. Miss it and you go to the back."
                         : "Optional. Watch the " + nick + " grid get set and scout their drivers.",
                    mine ? "Your pit box" : "Timing stand");

                Add(RaceTime(s), mine ? ActivityKind.Race : ActivityKind.SpectateRace, s,
                    code + " Race",
                    mine ? SeriesCatalog.RaceLaps(s) + " laps. This is what the other two days were for."
                         : "The " + nick + " race. Watching the leaders here is free homework.",
                    mine ? "Your pit box" : "Grandstand");
            }
        }

        // Behind closed doors with the crew chief. The pre-weekend meeting sets the plan; the debrief after
        // your own practice is where the R&D run turns into a setup change; the race plan on race morning is
        // where the race car is settled.
        void BuildTeamMeetings()
        {
            var briefing = Add(new SessionTime(WeekendSlot.FridayAM, 8 * 60, 60), ActivityKind.TeamBriefing, playerSeries,
                "Team Strategy Briefing",
                "The crew chief walks the weekend: what the sim says, what the tyre does here, who to race and who to leave alone.",
                "Hauler lounge");
            briefing.mandatory = true;
            briefing.skipReason = "The crew chief set the weekend's plan without you in the room.";

            // Straight after your own practice ends, while the run sheet is still warm - unless the session ran
            // so late in the half-day that the debrief would not fit, in which case it rolls over lunch into
            // the afternoon, which is exactly what happens at a real track.
            var p = PracticeTime(playerSeries);
            const int debriefMinutes = 45;
            var debrief = FitAfter(p.slot, p.startMinute + p.minutes + 15, debriefMinutes);
            var debriefActivity = Add(debrief, ActivityKind.Debrief, playerSeries,
                "Practice Debrief",
                "Engineers, tyre data, and your own read on the car. Pick what to change before qualifying.",
                "Engineering truck");

            // There is nothing to debrief until the run has been made. Without this the sheet would offer the
            // debrief the moment the clock walked past practice, and a player who had not turned a lap would
            // be sat in the engineering truck going over a session that never happened.
            var practice = PlayerSession(ActivityKind.Practice);
            if (practice != null) debriefActivity.requiresId = practice.id;

            // Race morning: the race plan, first thing, in the motorhome the driver has just woken up in. This
            // is where fuel, tyres and balance for the race are set; once the race session starts the car runs
            // what was agreed here and the pit-box setup panel stays shut.
            var plan = Add(RacePlanTime(playerSeries), ActivityKind.RacePlan, playerSeries,
                "Race Plan",
                "Race morning in the motorhome: fuel, tyres and balance. Once the engines fire, the plan is locked.",
                "Motorhome");
            plan.skipReason = "The crew set the race plan without you.";
        }

        // When the race plan is held: the moment the day opens on the morning of the player's own race. A Cup
        // driver's is Sunday morning. A truck driver races on Friday, whose morning already opens with the
        // strategy briefing, so theirs follows it rather than landing on top of it.
        public static SessionTime RacePlanTime(RacingSeries s)
        {
            var morning = WeekendSlots.MorningOf(RaceTime(s).slot);
            int start = morning == WeekendSlot.FridayAM ? 9 * 60 : WeekendSlots.OpensAt(morning);
            return new SessionTime(morning, start, 30);
        }

        // Media, fans and sponsors. Deliberately booked over the top of sessions in places - the sponsor
        // suite meet-and-greet really is at the same hour as somebody's race, and choosing is the point.
        //
        // Kept lean on purpose. The sheet used to carry a fan queue every half-day from Friday afternoon on and
        // a trip out to the winner's circle in nearly every one, and by Sunday it was the same two walks on a
        // loop. Now there is one signing at the fence on Friday, none on Saturday, and the race-day VIP grid
        // walk at the player's own car (BuildGridWalk); and the sponsor gets three distinct appearances - the
        // shoot, the pit-stop challenge and the suite - rather than seven variations on standing in the circle.
        void BuildObligations(ref WeekendRandom rng)
        {
            // ---- Friday morning: gates open, haulers roll in ----
            Fan(WeekendSlot.FridayAM, 9 * 60, 30, ActivityKind.HaulerParade, "Hauler Parade",
                "Walk the transporters in past the fence with the crew. Cheap goodwill, and the fans remember it.",
                "Main gate", 0);
            SponsorPhotoShoot();

            // ---- Friday afternoon ----
            MediaAvailability(WeekendSlot.FridayPM, 14 * 60 + 15);
            SigningSession();
            BuildPitChallenge();

            // ---- Saturday afternoon ----
            PressConference();
            SuiteMeetAndGreet();

            // ---- Sunday ----
            BroadcastHit();
            GridWalkInterview(13 * 60 + 30);

            BuildGridWalk();
            AddFeature(ref rng);
        }

        // ---------------------------------------------------------------- the demo's quests, a day at a time

        // How many demo rounds have their own share of the quests: Daytona, Texas, Watkins Glen, Martinsville.
        public const int DemoRounds = 4;

        // One quest per day of a demo round, on top of the sessions, the team meetings and the race-day
        // ceremony. Every quest the generated weekend has gets one turn somewhere across the four rounds (the
        // retired hauler parade and its charity-run feature aside), and each round has one sponsor duty and at
        // least one media appearance in it, so no venue is all sponsor or all microphones:
        //
        //   round             Friday               Saturday             Sunday
        //   0 Daytona         sponsor photo shoot  press conference     VIP grid walk
        //   1 Texas           pit-stop challenge   radio row            grid walk interview
        //   2 Watkins Glen    signing session      suite meet & greet   broadcast hit
        //   3 Martinsville    media availability   new livery reveal    podcast taping
        //
        // The opener's three (photo shoot, press conference, VIP grid walk) open the demo wherever it starts:
        // when Daytona took Watkins Glen's place as round 0, they moved with it and Daytona's old three went
        // to Watkins Glen; Texas and Martinsville kept their own.
        //
        // Times are picked clear of a Cup driver's own practice, qualifying, debrief, drivers meeting and
        // intros, because the day's one quest should not be a straight choice against the car. The VIP grid
        // walk is the one that moves: it is held on the morning of the player's own race (GridWalkTime), which
        // for a truck or National driver is Friday or Saturday rather than Sunday.
        void BuildRoundQuests(int round)
        {
            switch (round)
            {
                case 0:
                    SponsorPhotoShoot();
                    PressConference();
                    BuildGridWalk();
                    break;
                case 1:
                    BuildPitChallenge();
                    RadioRow();
                    // Between the drivers meeting (12:00) and the intros (13:30) of a Cup race day, rather than
                    // the generated sheet's 13:30, which sits on top of the intros.
                    GridWalkInterview(13 * 60);
                    break;
                case 2:
                    SigningSession();
                    SuiteMeetAndGreet();
                    BroadcastHit();
                    break;
                default:
                    // Before the truck qualifying at 13:00, rather than the generated 14:15, which sits on top
                    // of the Cup practice.
                    MediaAvailability(WeekendSlot.FridayPM, 12 * 60 + 15);
                    LiveryReveal();
                    PodcastTaping(WeekendSlot.SundayAM, 10 * 60);
                    break;
            }
        }

        // ---------------------------------------------------------------- the quests themselves

        WeekendActivity SponsorPhotoShoot() =>
            Sponsor(WeekendSlot.FridayAM, 9 * 60 + 45, 60, ActivityKind.PhotoShoot, "Sponsor Photo Shoot",
                "Stills for the season's marketing: firesuit on, same three poses, an hour of standing still.",
                "Sponsor hospitality", 1200, "The photographer flew in for that hour and shot an empty backdrop.");

        WeekendActivity MediaAvailability(WeekendSlot slot, int start) =>
            Media(slot, start, 45, ActivityKind.PressConference, "Media Availability",
                "The written press get their twenty minutes. Whatever you say here is the quote of the weekend.",
                "Media centre");

        WeekendActivity SigningSession() =>
            Fan(WeekendSlot.FridayPM, 16 * 60 + 30, 60, ActivityKind.Autographs, "Signing Session",
                "A queue down the midway with hero cards and sharpies. Sign as many as the hour allows.",
                "Souvenir midway", 750);

        WeekendActivity PressConference() =>
            Media(WeekendSlot.SaturdayPM, 13 * 60, 45, ActivityKind.PressConference, "Press Conference",
                "Top table, three microphones, and the story they already decided to write.", "Media centre");

        WeekendActivity SuiteMeetAndGreet()
        {
            var a = Sponsor(WeekendSlot.SaturdayPM, 17 * 60, 60, ActivityKind.SponsorDuty, "Suite Meet & Greet",
                "The people who pay for the hood want an hour of your evening, and the race is on the TV behind them.",
                "Sponsor suite", 2000, "The suite watched the race without the driver whose name is on the door.");
            a.sponsorExtra = true;
            return a;
        }

        WeekendActivity BroadcastHit() =>
            Media(WeekendSlot.SundayAM, 11 * 60 + 30, 20, ActivityKind.MediaHit, "Broadcast Hit",
                "Ninety seconds live on the pre-race show. One question, no second take.", "TV compound");

        WeekendActivity GridWalkInterview(int start) =>
            Media(WeekendSlot.SundayPM, start, 20, ActivityKind.MediaHit, "Grid Walk Interview",
                "Handed a microphone on the grid with the cars firing up behind you.", "Starting grid");

        WeekendActivity SeasonMediaDay() =>
            Media(WeekendSlot.FridayAM, 11 * 60, 45, ActivityKind.PressConference, "Season Media Day",
                "Every outlet at the track in one room, and a season's worth of narrative to set.", "Media centre");

        WeekendActivity LiveryReveal() =>
            Sponsor(WeekendSlot.SaturdayPM, 12 * 60 + 15, 40, ActivityKind.PhotoShoot, "New Livery Reveal",
                "Pull the sheet off the car for the cameras and say the sponsor's name four times.",
                "Display stage", 2500, "The car got unveiled by a marketing manager instead.");

        WeekendActivity RadioRow() =>
            Media(WeekendSlot.SaturdayAM, 10 * 60 + 15, 30, ActivityKind.MediaHit, RadioRowContent.Title,
                "Six stations in a row of folding tables, and every one of them wants you to name a driver.",
                "Radio row");

        WeekendActivity PodcastTaping(WeekendSlot slot, int start) =>
            Media(slot, start, 30, ActivityKind.MediaHit, "Podcast Taping",
                "An hour of questions cut down to twenty minutes people will actually quote.", "Media centre");

        // The sponsor's pit-stop challenge, driven: one run down pit road with the limiter off, a tyre change
        // in the box, and the clock stopped when the car is clean out of it. Friday evening, after the signing
        // and before the trucks race under the lights, because the circuit is empty then - nobody's practice
        // or qualifying is running for it to be in the way of. A bit of fun: optional, no fine for skipping.
        public static SessionTime PitChallengeTime => new SessionTime(WeekendSlot.FridayPM, 17 * 60 + 45, 30);

        void BuildPitChallenge()
        {
            var a = Add(PitChallengeTime, ActivityKind.PitChallenge, playerSeries, "Pit-Stop Challenge",
                "One shot on the clock: flat out down pit road, four tyres in the box, and back out.",
                "Pit road");
            a.appearanceFee = 500;
            a.skipReason = "";
        }

        // When the VIP grid walk is held for each championship: race morning, with the car out and the
        // drivers meeting still ahead. Cup's is Sunday morning; a truck or National driver's race day is
        // Friday or Saturday, so theirs falls in the gap before their own drivers meeting instead.
        public static SessionTime GridWalkTime(RacingSeries s) => s switch
        {
            RacingSeries.Trucks => new SessionTime(WeekendSlot.FridayPM, 15 * 60 + 15, 40),
            RacingSeries.National => new SessionTime(WeekendSlot.SaturdayPM, 12 * 60 + 15, 40),
            _ => new SessionTime(WeekendSlot.SundayAM, 10 * 60, 45),
        };

        // The signing turned round. You stand with the car at your own garage and the pit-pass holders - the
        // sponsor's guests among them - are walked over to you for a signature and a photo by the car. One
        // per weekend, on the day of the player's own race.
        void BuildGridWalk()
        {
            var when = GridWalkTime(playerSeries);
            var a = Fan(when.slot, when.startMinute, when.minutes, ActivityKind.GridWalk, "VIP Grid Walk",
                "Stand with the car. Pit-pass holders are walked over for a signature and a photo before the race.",
                "Your car", 1200);
            a.skipReason = "The VIP guests were walked down to a car with nobody stood next to it.";
        }

        // One rotating headline obligation per weekend, so the sheet is not the same six columns every round.
        void AddFeature(ref WeekendRandom rng)
        {
            switch (rng.Range(0, 5))
            {
                case 0:
                    SeasonMediaDay();
                    break;
                case 1:
                    Fan(WeekendSlot.SaturdayAM, 8 * 60 + 30, 45, ActivityKind.HaulerParade, "Charity Fun Run",
                        "A lap of the infield with two hundred fans in branded t-shirts before it gets hot.", "Infield road", 0);
                    break;
                case 2:
                    LiveryReveal();
                    break;
                case 3:
                    RadioRow();
                    break;
                default:
                    PodcastTaping(WeekendSlot.FridayPM, 12 * 60 + 15);
                    break;
            }
        }

        // The two things the sport requires of whoever is racing that day: the mandatory drivers meeting two
        // hours before the green flag, and intros on stage half an hour before it.
        void BuildRaceDayCeremony()
        {
            var race = RaceTime(playerSeries);

            int meetingStart = race.startMinute - 120;
            var meetingSlot = meetingStart < 12 * 60 ? WeekendSlots.MorningOf(race.slot) : race.slot;
            if (meetingStart >= WeekendSlots.OpensAt(meetingSlot))
            {
                var meeting = Add(new SessionTime(meetingSlot, meetingStart, 30), ActivityKind.DriversMeeting, playerSeries,
                    "Drivers Meeting",
                    "Mandatory. Officials read the rules for this track, then the room empties.",
                    "Drivers meeting room");
                meeting.mandatory = true;
                meeting.skipMoneyPenalty = 5000;
                meeting.skipReason = "Missing the drivers meeting is a fine and a start-at-the-rear penalty.";
            }

            int introStart = race.startMinute - 30;
            var introSlot = introStart < 12 * 60 ? WeekendSlots.MorningOf(race.slot) : race.slot;
            var intros = Add(new SessionTime(introSlot, introStart, 25), ActivityKind.DriverIntros, playerSeries,
                "Driver Introductions",
                "Your name over the PA and a walk down the stage in front of the grandstand.",
                "Front stretch stage");
            intros.mandatory = true;
            intros.skipAppealPenalty = 4f;
            intros.skipReason = "The crowd heard your name and nobody walked out.";
        }

        // ---------------------------------------------------------------- helpers

        // Place something of `minutes` length at `preferredStart` in `slot`. If it would run past the close
        // of that half-day, push it to the opening of the next one; if there is no next one, back it up
        // against the close.
        static SessionTime FitAfter(WeekendSlot slot, int preferredStart, int minutes)
        {
            int start = Mathf.Max(preferredStart, WeekendSlots.OpensAt(slot));
            if (start + minutes <= WeekendSlots.ClosesAt(slot)) return new SessionTime(slot, start, minutes);

            int next = (int)slot + 1;
            if (next < WeekendSlots.Count)
            {
                var nextSlot = (WeekendSlot)next;
                return new SessionTime(nextSlot, WeekendSlots.OpensAt(nextSlot), minutes);
            }
            return new SessionTime(slot, WeekendSlots.ClosesAt(slot) - minutes, minutes);
        }

        WeekendActivity Add(SessionTime when, ActivityKind kind, RacingSeries series,
                            string title, string subtitle, string location)
        {
            var a = new WeekendActivity
            {
                slot = when.slot,
                startMinute = when.startMinute,
                minutes = when.minutes,
                kind = kind,
                series = series,
                title = title,
                subtitle = subtitle,
                // Where it happens is decided by the kind, not by whoever wrote the booking: the player has
                // to walk to it, and a sheet that says "Media centre" while the conversation is waiting at
                // the pit box is a sheet that lies. On-track sessions keep the passed-in label — those are
                // the ones that are not walked to.
                location = WeekendVenues.For(kind) == WeekendVenue.None
                    ? location
                    : WeekendVenues.ShortLabel(WeekendVenues.For(kind)),
                // Every photo shoot is an extra; the one SponsorDuty that is (the suite meet-and-greet) says
                // so where it is booked.
                sponsorExtra = kind == ActivityKind.PhotoShoot,
            };
            a.id = MakeId(a);
            _activities.Add(a);
            return a;
        }

        WeekendActivity Media(WeekendSlot slot, int start, int mins, ActivityKind kind,
                              string title, string subtitle, string location)
        {
            var a = Add(new SessionTime(slot, start, mins), kind, playerSeries, title, subtitle, location);
            a.skipReason = "The press wrote the story without your side of it.";
            return a;
        }

        WeekendActivity Fan(WeekendSlot slot, int start, int mins, ActivityKind kind,
                            string title, string subtitle, string location, int fee)
        {
            var a = Add(new SessionTime(slot, start, mins), kind, playerSeries, title, subtitle, location);
            a.appearanceFee = fee;
            a.skipAppealPenalty = kind == ActivityKind.Autographs || kind == ActivityKind.GridWalk ? 2f : 1f;
            a.skipReason = "The queue waited and then went home.";
            return a;
        }

        // Contracted appearances. The money was spent on your behalf before you got to the track, so not
        // turning up is not free - it comes back out of the deal.
        WeekendActivity Sponsor(WeekendSlot slot, int start, int mins, ActivityKind kind,
                                string title, string subtitle, string location, int fee, string skipReason)
        {
            var a = Add(new SessionTime(slot, start, mins), kind, playerSeries, title, subtitle, location);
            a.appearanceFee = fee;
            a.mandatory = true;
            a.skipMoneyPenalty = fee / 2;
            a.skipReason = skipReason;
            return a;
        }

        // Stable across rebuilds: the same weekend always produces the same ids, so the ledger's record of
        // what has been done survives the scene reloads the weekend does between sessions.
        static string MakeId(WeekendActivity a) =>
            ((int)a.slot) + "." + a.startMinute + "." + ((int)a.kind);

        // ---------------------------------------------------------------- sponsor extras

        // The player told the team manager at the strategy briefing that they want none of the sponsor's
        // weekend: the extras (photo shoots, the suite meet-and-greet) come off the sheet, so there is
        // nothing to walk to and nothing to be marked a no-show for. Anything already attended or already
        // missed stays where it is — that part of the weekend has happened. Idempotent, and re-applied by the
        // runtime every time the sheet is rebuilt, because the build itself knows nothing about the ledger.
        public int WaiveSponsorExtras() =>
            _activities.RemoveAll(a => a.sponsorExtra && !WeekendLedger.IsDone(a.id) && !WeekendLedger.IsMissed(a.id));

        // ---------------------------------------------------------------- career mode

        // Take off the sheet everything the chosen career mode leaves out (CareerModes.Keeps). Like the waiver
        // above, anything already attended or already missed stays — that part of the weekend has happened —
        // and it is re-applied on every rebuild. A booking left behind that named a removed one as its
        // prerequisite is freed of it, so nothing on the sheet waits for a meeting that is no longer there.
        public int ApplyCareerMode(CareerMode mode)
        {
            if (mode == CareerMode.Full) return 0;

            var removed = new HashSet<string>();
            int n = _activities.RemoveAll(a =>
            {
                if (CareerModes.Keeps(mode, a.kind) || WeekendLedger.IsDone(a.id) || WeekendLedger.IsMissed(a.id))
                    return false;
                removed.Add(a.id);
                return true;
            });
            foreach (var a in _activities)
                if (!string.IsNullOrEmpty(a.requiresId) && removed.Contains(a.requiresId)) a.requiresId = "";
            return n;
        }

        // ---------------------------------------------------------------- queries

        public List<WeekendActivity> InSlot(WeekendSlot slot)
        {
            var list = new List<WeekendActivity>();
            foreach (var a in _activities) if (a.slot == slot) list.Add(a);
            return list;
        }

        public WeekendActivity ById(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (var a in _activities) if (a.id == id) return a;
            return null;
        }

        // The player's own drivable session of a given kind (Practice / Qualifying / Race).
        public WeekendActivity PlayerSession(ActivityKind kind)
        {
            foreach (var a in _activities) if (a.kind == kind && a.IsOnTrack) return a;
            return null;
        }

        // Everything on the sheet the given booking would collide with.
        public List<WeekendActivity> ClashesFor(WeekendActivity a)
        {
            var list = new List<WeekendActivity>();
            if (a == null) return list;
            foreach (var other in _activities)
                if (!ReferenceEquals(other, a) && a.ClashesWith(other)) list.Add(other);
            return list;
        }
    }
}
