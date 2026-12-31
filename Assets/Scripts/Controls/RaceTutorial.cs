using System.Collections.Generic;

namespace Draftmaster.Controls
{
    // The TUTORIAL race's script: an ordered list of control prompts, each of which waits until the player has
    // actually done the thing it teaches. Pure, so the order and the "has it been done" rules are tested without
    // a car (RaceTutorialTests); RaceTutorialDirector reads the car and the keys each frame into a
    // RaceTutorialInput, steps this, and draws the current step (a control prompt through ControlHints, a crew
    // chief line or question as a PixelGUI speech plate).
    //
    // A step can ask the player to choose (TutorialCheck.Choose); steps marked `onlyFor` a choice are left out
    // unless that is what was picked, so one script carries every branch.
    //
    // To change what the tutorial teaches, edit RaceTutorialScript.Default below.

    // What a step waits for.
    public enum TutorialCheck
    {
        HoldThrottle,   // throttle held for `amount` seconds
        Steer,          // steering held off-centre for `amount` seconds
        Brake,          // brake held for `amount` seconds; 0 = a tap of it
        LeavePitRoad,   // off pit road (immediately, if the car never was on it), after `amount` seconds of reading
        Green,          // the green flag is out (immediately, if it already is)
        Seconds,        // read for `amount` seconds, nothing to do
        Press,          // the step's key or pad button pressed
        AutoOn,         // the AI has the car
        AutoOff,        // the player has the car back
        Confirm,        // the player read it and pressed on (Enter / A / a tap), no sooner than `amount` seconds in
        Choose,         // the player picked one of the step's `choices`, no sooner than `amount` seconds in
        LanePick,       // on Auto, the player pushed left or right to pick a lane (held `amount` seconds)
        BroadcastOn,    // the player is in the broadcast view (the TV button / key), or the caution is over
        PitBooked,      // a pit stop is booked for the player's car (the PIT button / key), or the car is already pitting
    }

    // One answer to a question step.
    public sealed class TutorialChoice
    {
        public string id;       // what `onlyFor` names
        public string label;    // the card's heading
        public string text;     // what it means, under the heading
    }

    public sealed class TutorialStep
    {
        public string id;
        public string keyLabel;          // the keycap: "W", "A / D"; null = no keycap
        public string padLabel;          // pad label in Xbox naming ("RT", "LEFT STICK"); drawn as icons when it names buttons
        public string text;              // the one line under it
        public string touchText;         // what it says on a phone instead (no keycap); null = same text
        public TutorialCheck check;
        public float amount;             // seconds, for the checks that take one
        public string pressKey;          // Press: the Input System key name ("Tab", "F2")
        public PadButton pressPad;       // Press: the pad button
        public bool skipOnTouch;         // a phone has no such key and no button for it — leave the step out there
        public string speaker;           // someone saying it: "headset" = the crew chief, drawn as a speech plate
                                         // with the HUD's crew chief button beside it. Null = a control prompt.
        public bool holdsStart;          // the car is not handed over in the pit box until this step is done
        public TutorialChoice[] choices; // Choose: the answers, drawn as cards under the line
        public string onlyFor;           // left out unless this choice was picked; null = everyone gets it
        public bool doneIfAuto;          // also done once the AI has the car: with the lanes on it takes over out of the box,
                                         // and a pedal lesson must not wait for a player who no longer has pedals
        public bool afterTurnTwo;        // not shown until the race is green and the car has got to turn 2
        public bool afterRaceEvents;     // not shown until the tutorial's wreck and the caution's pit stop are done
        public bool untilCloseUp;        // a pace-lap lesson: done once the field starts closing up for the start,
                                         // whether or not the player got to it - the start does not wait for it
        public bool atCloseUp;           // not shown until the field starts closing up for the start
        public bool atPlace;             // not shown until the player is back in place on the pace lap, behind the car they line
                                         // up behind - or the field starts closing up, which does not wait for them
        public bool untilPlace;          // done once they are, after PlaceReadSeconds of reading it
        public float timeout;            // > 0: moves on after this many seconds whether or not it was done
        public bool silent;              // nothing on screen: the script just waits here until the step is done
        public bool pauses;              // the race stands still while it is up, until the player starts doing it:
                                         // the first press of a held control, or the whole check for the others
    }

    // One frame of what the car and the player are doing.
    public struct RaceTutorialInput
    {
        public float dt;
        public bool driving;        // the player has the wheel of their own car (not on Auto)
        public bool auto;           // the AI is driving the player's car
        public float throttle, brake, steer;
        public float steerRaw;      // the stick / keys / touch steer as pushed, whoever is driving (lanes read it on Auto)
        public bool onPitRoad;
        public bool green;
        public bool pressed;        // the current step's key or pad button went down this frame
        public bool confirmed;      // Enter / Space / E, the pad's confirm button or a tap on the plate, this frame
        public bool picked;         // Choose: an answer was picked this frame...
        public int chosen;          // ...and this is its index
        public bool touch;          // playing on a touch screen
        public bool inTurnTwo;      // the player's car is in turn 2 (TurnTwoWindow); the director reads it from the green
        public bool broadcasting;   // the broadcast view is up (BroadcastController)
        public bool pitBooked;      // a stop is booked for the player's car, or it is on its way in / in its box
        public bool eventsOver;     // the staged wreck and the caution's pit stop are behind the player (or never coming)
        public bool inPlace;        // on the pace lap, off pit road, close behind the car the player lines up behind (PaceLapAssist.InPlace)
        public bool closingUp;      // the pace lap's field is closing up for the start, or about to (TutorialCloseUp)
    }

    public sealed class RaceTutorialSequence
    {
        // A beat of nothing between one prompt going and the next arriving, so a finished step reads as done.
        public const float Gap = 0.8f;

        // Fraction of full travel that counts as "using" a pedal or the wheel.
        public const float PedalOn = 0.5f;
        public const float SteerOn = 0.3f;
        // A step that only wants a tap of the pedal: any press of it.
        public const float TapOn = 0.1f;
        // The least an `untilPlace` line is up for.
        public const float PlaceReadSeconds = 2f;
        // A lane pick is a deliberate push, not a twitch of the stick.
        public const float LanePush = 0.5f;

        readonly List<TutorialStep> _steps;
        float _held;        // seconds the current step's control has been held
        float _onStep;      // seconds the current step has been up
        bool _placed;       // the player has been in place since the current step came round (atPlace)
        float _gap;         // seconds left of the pause before the next step

        // Steps put in by something that happened in the race (the tutorial's wreck), shown in turn ahead of the
        // script, which waits where it was - its timers paused - until they are done.
        readonly List<TutorialStep> _interjections = new();
        float _iHeld, _iOn;
        bool _engaged, _iEngaged;   // the player has started on the pausing step up (script / interjection)

        public RaceTutorialSequence(List<TutorialStep> steps)
        {
            _steps = steps ?? new List<TutorialStep>();
            SkipOtherBranches();
        }

        public IReadOnlyList<TutorialStep> Steps => _steps;
        public int Index { get; private set; }
        public bool Finished => Index >= _steps.Count && _interjections.Count == 0;
        // The id of the answer picked at the last question, or null before one is answered.
        public string Choice { get; private set; }
        // The race has gone green and the car has since got to turn 2. Latched, whatever step is up at the time, so a
        // step waiting on it still comes up if the step before it ran on past the corner.
        public bool ReachedTurnTwo { get; private set; }
        // The wreck and the pit stop under its caution are done. Latched, as ReachedTurnTwo is.
        public bool EventsOver { get; private set; }
        // The pace lap's field has started closing up for the start. Latched, as ReachedTurnTwo is.
        public bool ClosingUp { get; private set; }
        // The step on screen; null between steps, while the next one waits for turn 2, on a silent step, and once
        // finished.
        public TutorialStep Current =>
            _gap > 0f ? null
            : _interjections.Count > 0 ? _interjections[0]
            : Index >= _steps.Count || Waiting(_steps[Index]) || _steps[Index].silent ? null : _steps[Index];

        // Put steps up now, ahead of the script, for something that has just happened in the race. Each is left out
        // unless it is for the answer picked (onlyFor), as in the script. False when none of them applies, or when
        // an earlier interjection is still up (one event at a time).
        public bool Interject(params TutorialStep[] steps)
        {
            if (steps == null || _interjections.Count > 0) return false;
            foreach (var s in steps)
                if (s != null && (s.onlyFor == null || s.onlyFor == Choice)) _interjections.Add(s);
            if (_interjections.Count == 0) return false;
            _iHeld = _iOn = 0f;
            _iEngaged = false;
            _gap = 0f;   // straight up: the race does not wait for the beat between prompts
            return true;
        }

        bool Waiting(TutorialStep step) =>
            (step.afterTurnTwo && !ReachedTurnTwo) || (step.afterRaceEvents && !EventsOver) || (step.atCloseUp && !ClosingUp)
            || (step.atPlace && !_placed && !ClosingUp);

        // The race should stand still: a pausing step is on screen and the player has not started on it yet. The
        // director freezes the clock on this, so the step's timers stand still with it (dt arrives as 0).
        public bool Frozen
        {
            get
            {
                var step = Current;
                if (step == null || !step.pauses) return false;
                return _interjections.Count > 0 ? !_iEngaged : !_engaged;
            }
        }

        // The player has started on a held step: the control is on this frame. Lets the race go again at the first
        // touch, and the hold is then counted on a running clock. Steps with nothing to hold are started by being
        // done.
        static bool Engaging(TutorialStep step, RaceTutorialInput input)
        {
            switch (step.check)
            {
                // Not gated on having the wheel, as the hold is: a car still being handed over when the race stopped
                // must not leave the player pressing a pedal at a race that never starts again.
                case TutorialCheck.HoldThrottle: return input.throttle >= PedalOn;
                case TutorialCheck.Brake:        return input.brake >= BrakeOn(step);
                case TutorialCheck.Steer:        return System.Math.Abs(input.steer) >= SteerOn;
                case TutorialCheck.LanePick:     return System.Math.Abs(input.steerRaw) >= LanePush;
                default:                         return false;
            }
        }
        // How far through the held control the player is, 0..1 — for a fill bar if the prompt wants one.
        public float HeldFraction
        {
            get
            {
                var s = Index >= _steps.Count ? null : _steps[Index];
                return s == null || s.amount <= 0f ? 0f : System.Math.Min(1f, _held / s.amount);
            }
        }

        // Advance one frame. True when the step on screen was completed this frame.
        public bool Tick(RaceTutorialInput input)
        {
            if (Finished) return false;
            if (input.green && input.inTurnTwo) ReachedTurnTwo = true;
            if (input.eventsOver) EventsOver = true;
            if (input.closingUp) ClosingUp = true;

            // The frame the gap runs out puts the next prompt up; it does not count towards it.
            if (_gap > 0f)
            {
                _gap -= input.dt;
                if (_gap > 0f) return false;
                _gap = 0f;
                // An interjection already done as it comes up (the wreck's hand-back line, for a car that never
                // left Auto) is dropped here, not put up for a frame.
                var still = input; still.dt = 0f;
                while (_interjections.Count > 0 && Done(_interjections[0], still, ref _iHeld, 0f))
                {
                    _interjections.RemoveAt(0);
                    _iHeld = 0f;
                    _iEngaged = false;
                }
                return false;
            }

            if (_interjections.Count > 0)
            {
                var put = _interjections[0];
                _iOn += input.dt;
                if (put.pauses && Engaging(put, input)) _iEngaged = true;
                if (!Done(put, input, ref _iHeld, _iOn)) return false;
                _interjections.RemoveAt(0);
                _iHeld = _iOn = 0f;
                _iEngaged = false;
                _gap = Finished ? 0f : Gap;
                return true;
            }
            if (Index >= _steps.Count) return false;

            var step = _steps[Index];
            if (input.touch && step.skipOnTouch) { Next(withGap: false); return false; }
            if (input.inPlace) _placed = true;
            if (Waiting(step)) return false;   // off screen until the car gets there; nothing done meanwhile counts

            _onStep += input.dt;
            if (step.pauses && Engaging(step, input)) _engaged = true;
            if (!Done(step, input, ref _held, _onStep)) return false;

            Next(withGap: true);
            return true;
        }

        void Next(bool withGap)
        {
            Index++;
            _held = 0f;
            _onStep = 0f;
            _engaged = _placed = false;
            SkipOtherBranches();
            _gap = withGap && Index < _steps.Count ? Gap : 0f;
        }

        // Steps for an answer that was not picked never come up — not even for a frame.
        void SkipOtherBranches()
        {
            while (Index < _steps.Count && _steps[Index].onlyFor != null && _steps[Index].onlyFor != Choice) Index++;
        }

        bool Done(TutorialStep step, RaceTutorialInput input, ref float held, float onStep)
        {
            if (step.doneIfAuto && input.auto) return true;
            if (step.untilCloseUp && ClosingUp) return true;
            if (step.untilPlace && input.inPlace && onStep >= PlaceReadSeconds) return true;
            if (step.timeout > 0f && onStep >= step.timeout) return true;
            switch (step.check)
            {
                case TutorialCheck.HoldThrottle: return Hold(ref held, input.driving && input.throttle >= PedalOn, input.dt, step.amount);
                case TutorialCheck.Brake:        return Hold(ref held, input.driving && input.brake >= BrakeOn(step), input.dt, step.amount);
                case TutorialCheck.Steer:        return Hold(ref held, input.driving && System.Math.Abs(input.steer) >= SteerOn, input.dt, step.amount);
                case TutorialCheck.LeavePitRoad: return !input.onPitRoad && onStep >= step.amount;
                case TutorialCheck.Green:        return input.green;
                case TutorialCheck.Seconds:      return onStep >= step.amount;
                case TutorialCheck.Press:        return input.pressed;
                case TutorialCheck.AutoOn:       return input.auto;
                case TutorialCheck.AutoOff:      return input.driving && !input.auto;
                case TutorialCheck.Confirm:      return input.confirmed && onStep >= step.amount;
                case TutorialCheck.LanePick:     return Hold(ref held, input.auto && System.Math.Abs(input.steerRaw) >= LanePush, input.dt, step.amount);
                case TutorialCheck.BroadcastOn:  return input.broadcasting || input.green;
                case TutorialCheck.PitBooked:    return input.pitBooked;
                case TutorialCheck.Choose:
                    if (onStep < step.amount || step.choices == null) return false;
                    if (!input.picked || input.chosen < 0 || input.chosen >= step.choices.Length) return false;
                    Choice = step.choices[input.chosen].id;
                    return true;
                default:                         return true;
            }
        }

        static float BrakeOn(TutorialStep step) => step.amount > 0f ? PedalOn : TapOn;

        // Held long enough in total; 0 seconds is a tap, done as it is pressed. Letting go keeps what was banked: a learner feathering the throttle out of
        // the box is still learning the throttle.
        static bool Hold(ref float held, bool on, float dt, float seconds)
        {
            if (on) held += dt;
            return seconds > 0f ? held >= seconds : on;
        }
    }

    public static class RaceTutorialScript
    {
        // A crew chief line can't be skipped before it has been on screen this long: the Enter that started the
        // tutorial on the title screen, or an impatient double-tap, would otherwise wave it away unread.
        public const float ConfirmDelay = 0.75f;

        static string Pad(PadButton b) => PadGlyphs.Name(b, PadFamily.Xbox);

        // The keyboard is taught on the arrow keys (WASD drives too). Spelled out: the keycap font has no arrows.
        public const string ArrowDown = "DOWN";
        public const string ArrowsLeftRight = "LEFT / RIGHT";

        // The single race at Daytona in the #89, in the order things happen. The crew chief says hello while the
        // player sits in the car in the box (no setup sheet in the tutorial). The car is handed over with Auto off, and
        // the first task is switching it on - Auto is the lanes - so it
        // drives itself out of the box. On pit road the
        // player takes the wheel, tries the steering and the brake, and drives out onto the track behind the pace car,
        // where nothing is racing them; once back in their place in the pack they hand it back to Auto, and the race
        // teaches the lanes, the draft and the rest. Auto and the wheel can be swapped any time in a race, so there is
        // no question up front about which to use.
        public static List<TutorialStep> Default() => new()
        {
            new TutorialStep
            {
                id = "welcome", speaker = "headset", holdsStart = true,
                text = "Welcome to the world of Draftmaster! I'll be your crew chief as you learn how to race with the best.",
                check = TutorialCheck.Confirm, amount = ConfirmDelay,
            },

            // The car is handed over in its box with Auto off, and the race stands
            // still until the player switches Auto on: that is what gets the car out of the box.
            new TutorialStep
            {
                id = "autoon", keyLabel = "TAB", padLabel = Pad(PadBindings.DriveBroadcast),
                text = "The classic way to play Draftmaster is letting the game control the speed and steering. Tap AUTO and the car will start driving itself.",
                check = TutorialCheck.AutoOn, pauses = true,
            },

            // Out of the box on Auto: nothing to press, so it is read while the car rolls out.
            new TutorialStep
            {
                id = "autoout",
                text = "In Draftmaster 3, you can switch between Auto and Manual driving whenever!",
                check = TutorialCheck.Seconds, amount = 4f,
            },

            // Then the player takes the wheel on pit road: the end of it has to be steered out of onto the track
            // anyway, so that is where the driving starts. Every driving lesson is left behind once the field starts
            // closing up: the start does not wait for one.
            new TutorialStep
            {
                id = "takeover", keyLabel = "TAB", padLabel = Pad(PadBindings.DriveBroadcast),
                text = "Try taking over for a moment. Tap Auto, then either the Gas or Brake to take full control.",
                check = TutorialCheck.AutoOff, pauses = true, untilCloseUp = true,
            },
            new TutorialStep
            {
                id = "steer", keyLabel = ArrowsLeftRight, padLabel = "LEFT STICK",
                text = "Try steering left and right",
                check = TutorialCheck.Steer, amount = 1f, pauses = true, untilCloseUp = true,
            },
            // A tap is enough: it is there to be found, not held.
            new TutorialStep
            {
                id = "brake", keyLabel = ArrowDown, padLabel = Pad(PadBindings.Brake),
                text = "Tap the Brake pedal to slow down",
                check = TutorialCheck.Brake, amount = 0f, pauses = true, untilCloseUp = true,
            },
            new TutorialStep
            {
                id = "follow",
                text = "Follow the car in front round to the start",
                check = TutorialCheck.Seconds, amount = 6f, untilCloseUp = true, untilPlace = true,
            },

            // Caught back up to their place in the pack: back to Auto, and the race waits for it. The field closing up for
            // the start brings it on too, for a player who never got there. Done at once for a car already on Auto.
            new TutorialStep
            {
                id = "handback", keyLabel = "TAB", padLabel = Pad(PadBindings.DriveBroadcast),
                text = "Okay, you can switch back to Auto for the rest of the tutorial now.",
                check = TutorialCheck.AutoOn, atPlace = true, pauses = true,
            },

            // The rest of the pace lap: nothing to say, but the green-flag prompts wait for the green.
            new TutorialStep { id = "formation", check = TutorialCheck.Green, silent = true },

            new TutorialStep
            {
                id = "green",
                text = "Green flag! The car goes flat out for you - you just pick the lanes",
                check = TutorialCheck.Seconds, amount = 5f,
            },
            // The lane pick waits for the race: the first time it matters is down the back straight, so it comes up as
            // the car gets to turn 2.
            new TutorialStep
            {
                id = "lanepick", keyLabel = ArrowsLeftRight, padLabel = "LEFT STICK",
                text = "Steer left or right to pick your lane", touchText = "Tap left or right to pick your lane",
                check = TutorialCheck.LanePick, amount = 0.15f, afterTurnTwo = true, pauses = true,
            },
            new TutorialStep
            {
                id = "draft",
                text = "Pick the lane behind a car to ride its draft - it pulls you along and sets up a pass",
                check = TutorialCheck.Seconds, amount = 8f,
            },

            new TutorialStep
            {
                id = "leaderboard", keyLabel = "F2", padLabel = Pad(PadBindings.Leaderboard),
                text = "Show or hide the leaderboard",
                check = TutorialCheck.Press, pressKey = "F2", pressPad = PadBindings.Leaderboard, skipOnTouch = true, pauses = true,
            },
            new TutorialStep
            {
                id = "pause", keyLabel = "ESC", padLabel = Pad(PadBindings.Pause),
                text = "Pause any time - QUIT TO TITLE ends the tutorial",
                check = TutorialCheck.Seconds, amount = 6f, afterRaceEvents = true,
            },
            new TutorialStep
            {
                id = "done", text = "That's the basics. Bring it home!",
                check = TutorialCheck.Seconds, amount = 5f, afterRaceEvents = true,
            },
        };

        // On lap 2 the leader puts it in the outside wall at the start of turn 2 (TutorialLeaderCrash), a lap after the
        // lane pick and the draft have come up there. Nothing is asked of the player: Auto drives round it.

        // Past the wreck, with the caution out and its replay ready (TutorialReplayCall): the broadcast view loops the
        // wreck until the green.
        public static TutorialStep Replay() => new TutorialStep
        {
            id = "replay", keyLabel = "B", padLabel = Pad(PadBindings.Broadcast),
            text = "Hit the Broadcast button to see replays of what caused that wreck",
            check = TutorialCheck.BroadcastOn, pauses = true,
        };

        // Under the first caution, on the pass with pit road open, as the player's car runs up to the pit entry
        // (TutorialPitCall): the director has put the car on Auto, and this asks for the stop. It goes the moment a
        // stop is booked - by the player, or by the director for them just before the car has to decide
        // (TutorialPitCall.MustBook).
        public static TutorialStep PitStop() => new TutorialStep
        {
            id = "pitstop", keyLabel = "P", padLabel = Pad(PadBindings.Pit),
            text = "We need to make a pit stop! Hit the Pit key to trigger a pit stop",
            touchText = "We need to make a pit stop! Hit the PIT button to trigger a pit stop",
            check = TutorialCheck.PitBooked, timeout = PitPromptSeconds, pauses = true,
        };

        // Longest the pit prompt stays up, should the stop never be booked (no pit brain on the car, say).
        public const float PitPromptSeconds = 30f;
    }

    // When the pace lap's hand-back to Auto goes up: a little before the field starts closing up for the start, so the
    // player has the car back on Auto before the rows bunch. The field closes up once the pace car is within its
    // close-up distance of the pit entry it will take (SafetyCar.ClosingUp, FormationDirector.FieldClosingUp).
    public static class TutorialCloseUp
    {
        // Road (m) ahead of the close-up the prompt goes up: about ten seconds at formation pace.
        public const float LeadM = 300f;

        // `closingUp`: the field is closing up already. `paceCarToPitInM`: how far the pace car has to run to the pit
        // entry it will take (SafetyCar.MetresToPitIn), < 0 when that is not known. `closeUpM`: its close-up distance.
        public static bool Due(bool closingUp, float paceCarToPitInM, float closeUpM) =>
            closingUp || (paceCarToPitInM >= 0f && paceCarToPitInM <= closeUpM + LeadM);
    }

    // The tutorial's pit stop under its first caution: when the prompt goes up and when the director books the stop
    // itself. Distances are road (m) from the player's car to the pit entry, as PitStopController measures them.
    // Under a caution a car on Auto decides on its stop only on the run in - within `decideWithinM` of the entry
    // (PitStopController.DecideWithinM) and further than `entryWindowM` from it - so the prompt goes up PromptLeadM
    // before that, and a stop not booked by BookMarginM before it is booked for the player, so the stop is always made.
    public static class TutorialPitCall
    {
        // Road (m) the prompt is up for, before the car has to decide.
        public const float PromptLeadM = 400f;
        // How far (m) before the car decides the director books the stop for a player who has not.
        public const float BookMarginM = 20f;

        // The caution is out with pit road open, the car will get to the entry before pit road shuts
        // (`openMetresLeft`, FullCourseCaution.PitRoadOpenMetresLeft), and it is on its way to it, not past it.
        public static bool ShouldPrompt(bool caution, bool pitRoadOpen, float toEntryM, float openMetresLeft,
                                        float decideWithinM, float entryWindowM) =>
            caution && pitRoadOpen && toEntryM <= openMetresLeft
            && toEntryM > entryWindowM && toEntryM <= decideWithinM + PromptLeadM;

        // Close enough that the car is about to decide on its stop, and not so close it can no longer make the entry.
        public static bool MustBook(float toEntryM, float decideWithinM, float entryWindowM) =>
            toEntryM > entryWindowM && toEntryM <= decideWithinM + BookMarginM;
    }

    // When the wreck's replay is offered: the player is by the wreck and the caution it brought out is flying.
    public static class TutorialReplayCall
    {
        // Road (m) past where the leader hit the wall that counts as clear of it.
        public const float ClearM = 60f;

        // How far (m) the car is past the wreck, the short way round the lap: < 0 with it still to come.
        public static float PastWreck(float carM, float wreckM, float lapM)
        {
            if (lapM <= 0f) return 0f;
            float past = (carM - wreckM) % lapM;
            if (past < 0f) past += lapM;
            return past > lapM * 0.5f ? past - lapM : past;
        }

        // `replayReady`: the recorder has cut the wreck, a few seconds after the flag; before it the broadcast view
        // has only the live race to show.
        public static bool ShouldPrompt(bool clearOfWreck, bool caution, bool replayReady) =>
            clearOfWreck && caution && replayReady;
    }

    // The tutorial's staged wreck: when the leader goes for the wall. On lap 2 of the race (the leader's second
    // racing lap), under green, and early enough down the back straight that it reaches the outside wall well
    // before turn 3 - in front of a player who starts mid-pack.
    public static class TutorialWreck
    {
        public const int Lap = 2;
        // Share of turn 2 the leader may be into and still be sent at the wall: the start of the corner.
        public const float FireWithin = 0.25f;

        // leaderLaps: racing laps the leader has run, plus its share of the current one (RaceDirector.TryLeaderLaps).
        // intoTurnTwo: metres the leader is into turn 2 (TurnTwoWindow.Into), < 0 when it is not in it.
        public static bool ShouldFire(float leaderLaps, bool green, float intoTurnTwo, float turnTwoLength) =>
            green && leaderLaps >= Lap - 1 && leaderLaps < Lap
            && turnTwoLength > 0f && intoTurnTwo >= 0f && intoTurnTwo <= turnTwoLength * FireWithin;
    }

    // Where turn 2 is, read off a track's segment labels: "Turn 2" names it outright, and a combined corner such
    // as Daytona's "Turns 1-2" is shared out between its turns by how far each turns the car (turn 2 = the second
    // half of the heading change). The part number after the dot in a label ("Turns 1-2 · 3/11") is ignored.
    // Distances are along the spline from the first segment, the frame TrackBuilder.NearestCenterlineDistance uses.
    public struct TurnTwoWindow
    {
        public float start;     // where turn 2 begins
        public float length;    // how far it runs
        public float lap;       // the lap length, for a window that wraps past the end of the segment list

        public bool Contains(float distance) => Into(distance) >= 0f;

        // Metres into turn 2, or -1 when `distance` is not in it.
        public float Into(float distance)
        {
            if (lap <= 0f || length <= 0f) return -1f;
            float d = (distance - start) % lap;
            if (d < 0f) d += lap;
            return d < length ? d : -1f;
        }

        // False when no segment names turn 2.
        public static bool Find(IList<string> labels, IList<float> lengths, IList<float> angles, out TurnTwoWindow window)
        {
            window = default;
            int n = labels == null || lengths == null || angles == null
                ? 0 : System.Math.Min(labels.Count, System.Math.Min(lengths.Count, angles.Count));
            if (n == 0) return false;

            var starts = new float[n];
            float lap = 0f;
            for (int i = 0; i < n; i++) { starts[i] = lap; lap += System.Math.Max(0f, lengths[i]); }

            // The first segment of the corner holding turn 2 (the one whose predecessor is a different corner).
            int first = -1, from = 0, to = 0;
            string name = null;
            for (int i = 0; i < n && first < 0; i++)
            {
                string b = BaseName(labels[i]);
                if (!TurnRange(b, out from, out to) || from > 2 || to < 2) continue;
                if (BaseName(labels[(i - 1 + n) % n]) == b && CountRun(labels, (i + 1) % n, b, n) < n) continue;
                first = i; name = b;
            }
            if (first < 0) return false;

            int count = CountRun(labels, first, name, n);
            float totalAngle = 0f, totalLength = 0f;
            for (int k = 0; k < count; k++)
            {
                int i = (first + k) % n;
                totalAngle += System.Math.Abs(angles[i]);
                totalLength += System.Math.Max(0f, lengths[i]);
            }
            if (totalLength <= 0f) return false;

            // Turn 2's share of the corner, by heading change (by length on a corner that does not turn).
            int turns = to - from + 1;
            float lo = (2 - from) / (float)turns, hi = (3 - from) / (float)turns;
            bool byAngle = totalAngle > 1e-3f;
            float a = Along(lengths, angles, first, count, n, lo * (byAngle ? totalAngle : totalLength), byAngle);
            float z = Along(lengths, angles, first, count, n, hi * (byAngle ? totalAngle : totalLength), byAngle);

            window = new TurnTwoWindow { start = (starts[first] + a) % lap, length = z - a, lap = lap };
            return window.length > 0f;
        }

        // Metres into the corner at which `target` degrees (or metres) of it have gone by.
        static float Along(IList<float> lengths, IList<float> angles, int first, int count, int n, float target, bool byAngle)
        {
            float dist = 0f, acc = 0f;
            for (int k = 0; k < count; k++)
            {
                int i = (first + k) % n;
                float len = System.Math.Max(0f, lengths[i]);
                float part = byAngle ? System.Math.Abs(angles[i]) : len;
                if (part > 0f && acc + part >= target) return dist + len * ((target - acc) / part);
                acc += part;
                dist += len;
            }
            return dist;
        }

        static int CountRun(IList<string> labels, int first, string name, int n)
        {
            int count = 0;
            while (count < n && BaseName(labels[(first + count) % n]) == name) count++;
            return count;
        }

        static string BaseName(string label)
        {
            if (string.IsNullOrEmpty(label)) return "";
            // Up to the first character a turn name does not use: the dot (or slash) before the part number.
            int cut = 0;
            while (cut < label.Length && (char.IsLetterOrDigit(label[cut]) || label[cut] == ' ' || label[cut] == '-')) cut++;
            return label.Substring(0, cut).Trim();
        }

        // "Turn 2" -> 2..2; "Turns 1-2" -> 1..2. Anything else is not a numbered turn.
        static bool TurnRange(string name, out int from, out int to)
        {
            from = to = 0;
            string rest;
            if (name.StartsWith("Turns ", System.StringComparison.Ordinal)) rest = name.Substring(6);
            else if (name.StartsWith("Turn ", System.StringComparison.Ordinal)) rest = name.Substring(5);
            else return false;
            int dash = rest.IndexOf('-');
            if (dash < 0) { if (!int.TryParse(rest.Trim(), out from)) return false; to = from; return true; }
            return int.TryParse(rest.Substring(0, dash).Trim(), out from)
                && int.TryParse(rest.Substring(dash + 1).Trim(), out to) && to >= from;
        }
    }
}
