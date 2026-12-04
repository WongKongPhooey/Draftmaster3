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
        Brake,          // brake held for `amount` seconds
        LeavePitRoad,   // off pit road (immediately, if the car never was on it), after `amount` seconds of reading
        Green,          // the green flag is out (immediately, if it already is)
        Seconds,        // read for `amount` seconds, nothing to do
        Press,          // the step's key or pad button pressed
        AutoOn,         // the AI has the car
        AutoOff,        // the player has the car back
        Confirm,        // the player read it and pressed on (Enter / A / a tap), no sooner than `amount` seconds in
        Choose,         // the player picked one of the step's `choices`, no sooner than `amount` seconds in
        LanePick,       // on Auto, the player pushed left or right to pick a lane (held `amount` seconds)
        PitBooked,      // a pit stop is booked for the player's car (the PIT button / key), or the car is already pitting
    }

    // One answer to a question step.
    public sealed class TutorialChoice
    {
        public string id;       // what `onlyFor` names, and what the director acts on ("lanes", "manual")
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
        public string pressKey;          // Press: the Input System key name ("V", "F2")
        public PadButton pressPad;       // Press: the pad button
        public bool skipOnTouch;         // a phone has no such key and no button for it — leave the step out there
        public string speaker;           // someone saying it: "headset" = the crew chief, drawn as a speech plate
                                         // with the HUD's crew chief button beside it. Null = a control prompt.
        public bool holdsStart;          // the car is not handed over in the pit box until this step is done
        public TutorialChoice[] choices; // Choose: the answers, drawn as cards under the line
        public string onlyFor;           // left out unless this choice was picked; null = everyone gets it
        public bool doneIfAuto;          // also done once the AI has the car: on Lanes it takes over out of the box,
                                         // and a pedal lesson must not wait for a player who no longer has pedals
        public bool afterTurnTwo;        // not shown until the race is green and the car has got to turn 2
        public bool afterRaceEvents;     // not shown until the tutorial's wreck and the caution's pit stop are done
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
        public bool pitBooked;      // a stop is booked for the player's car, or it is on its way in / in its box
        public bool eventsOver;     // the staged wreck and the caution's pit stop are behind the player (or never coming)
    }

    public sealed class RaceTutorialSequence
    {
        // A beat of nothing between one prompt going and the next arriving, so a finished step reads as done.
        public const float Gap = 0.8f;

        // Fraction of full travel that counts as "using" a pedal or the wheel.
        public const float PedalOn = 0.5f;
        public const float SteerOn = 0.3f;
        // A lane pick is a deliberate push, not a twitch of the stick.
        public const float LanePush = 0.5f;

        readonly List<TutorialStep> _steps;
        float _held;        // seconds the current step's control has been held
        float _onStep;      // seconds the current step has been up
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
            (step.afterTurnTwo && !ReachedTurnTwo) || (step.afterRaceEvents && !EventsOver);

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
                case TutorialCheck.Brake:        return input.brake >= PedalOn;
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
            _engaged = false;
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
            if (step.timeout > 0f && onStep >= step.timeout) return true;
            switch (step.check)
            {
                case TutorialCheck.HoldThrottle: return Hold(ref held, input.driving && input.throttle >= PedalOn, input.dt, step.amount);
                case TutorialCheck.Brake:        return Hold(ref held, input.driving && input.brake >= PedalOn, input.dt, step.amount);
                case TutorialCheck.Steer:        return Hold(ref held, input.driving && System.Math.Abs(input.steer) >= SteerOn, input.dt, step.amount);
                case TutorialCheck.LeavePitRoad: return !input.onPitRoad && onStep >= step.amount;
                case TutorialCheck.Green:        return input.green;
                case TutorialCheck.Seconds:      return onStep >= step.amount;
                case TutorialCheck.Press:        return input.pressed;
                case TutorialCheck.AutoOn:       return input.auto;
                case TutorialCheck.AutoOff:      return input.driving && !input.auto;
                case TutorialCheck.Confirm:      return input.confirmed && onStep >= step.amount;
                case TutorialCheck.LanePick:     return Hold(ref held, input.auto && System.Math.Abs(input.steerRaw) >= LanePush, input.dt, step.amount);
                case TutorialCheck.PitBooked:    return input.pitBooked;
                case TutorialCheck.Choose:
                    if (onStep < step.amount || step.choices == null) return false;
                    if (!input.picked || input.chosen < 0 || input.chosen >= step.choices.Length) return false;
                    Choice = step.choices[input.chosen].id;
                    return true;
                default:                         return true;
            }
        }

        // Held long enough in total. Letting go keeps what was banked: a learner feathering the throttle out of
        // the box is still learning the throttle.
        static bool Hold(ref float held, bool on, float dt, float seconds)
        {
            if (on) held += dt;
            return held >= seconds;
        }
    }

    public static class RaceTutorialScript
    {
        // A crew chief line can't be skipped before it has been on screen this long: the Enter that started the
        // tutorial on the title screen, or an impatient double-tap, would otherwise wave it away unread.
        public const float ConfirmDelay = 0.75f;

        // The answers to "how do you want to drive?" — the OPTIONS > Controls setting (LegacyLaneControls).
        public const string Lanes = "lanes";
        public const string Manual = "manual";

        static string Pad(PadButton b) => PadGlyphs.Name(b, PadFamily.Xbox);

        // The keyboard is taught on the arrow keys (WASD drives too). Spelled out: the keycap font has no arrows.
        public const string ArrowUp = "UP";
        public const string ArrowDown = "DOWN";
        public const string ArrowsLeftRight = "LEFT / RIGHT";

        // The single race at Daytona in the #89, in the order things happen: the crew chief says hello and asks
        // how the player wants to drive while they sit in the car in the box (no setup sheet in the tutorial),
        // then pull out of the box on the pit limiter, drive the formation lap behind the pace car, and race —
        // taught for whichever way of driving they picked.
        public static List<TutorialStep> Default() => new()
        {
            new TutorialStep
            {
                id = "welcome", speaker = "headset", holdsStart = true,
                text = "Welcome to the world of Draftmaster! I'll be your crew chief as you learn how to race with the best.",
                check = TutorialCheck.Confirm, amount = ConfirmDelay,
            },
            new TutorialStep
            {
                id = "drivestyle", speaker = "headset", holdsStart = true,
                text = "First things first: how do you want to drive? You can change this any time in OPTIONS.",
                check = TutorialCheck.Choose, amount = ConfirmDelay,
                choices = new[]
                {
                    new TutorialChoice
                    {
                        id = Lanes, label = "Automatic (Lanes)",
                        text = "The classic Draftmaster experience. The car drives itself, you control which racing line.",
                    },
                    new TutorialChoice
                    {
                        id = Manual, label = "Manual",
                        text = "You control the gas, brake and steering. Best suited to controllers and steering wheels.",
                    },
                },
            },

            // Manual: out of the box on the player's own pedals. On Lanes the car is on Auto from the box
            // (DriveModeController puts it there before the green), so there is nothing to pull away with.
            new TutorialStep
            {
                id = "throttle", onlyFor = Manual, keyLabel = ArrowUp, padLabel = Pad(PadBindings.Throttle),
                text = "Hold the throttle to pull out of your pit box",
                touchText = "Hold the right pedal to pull out of your pit box",
                check = TutorialCheck.HoldThrottle, amount = 1.5f, doneIfAuto = true, pauses = true,
            },

            // Manual: steering, and the limiter down pit road.
            new TutorialStep
            {
                id = "steer", onlyFor = Manual, keyLabel = ArrowsLeftRight, padLabel = "LEFT STICK",
                text = "Steer down pit road", touchText = "Steer with the left side of the screen",
                check = TutorialCheck.Steer, amount = 1f, pauses = true,
            },
            new TutorialStep
            {
                id = "limiter", onlyFor = Manual, keyLabel = "L", padLabel = Pad(PadBindings.PitLimiter),
                text = "The pit limiter holds you to pit speed - it lets go at the end of pit road",
                check = TutorialCheck.LeavePitRoad, amount = 4f,
            },

            // Manual: the brake, before the pace lap bunches up.
            new TutorialStep
            {
                id = "brake", onlyFor = Manual, keyLabel = ArrowDown, padLabel = Pad(PadBindings.Brake),
                text = "Brake to keep your place behind the car in front",
                touchText = "Hold the left pedal to brake",
                check = TutorialCheck.Brake, amount = 0.5f, pauses = true,
            },

            // Lanes: the car takes itself out of the box, and left / right pick the lane.
            new TutorialStep
            {
                id = "lanesauto", onlyFor = Lanes,
                text = "The car drives itself out of the box - you don't need the pedals",
                check = TutorialCheck.AutoOn,
            },

            // The pace lap: nothing to say, but the green-flag prompts wait for the green.
            new TutorialStep { id = "formation", check = TutorialCheck.Green, silent = true },

            new TutorialStep
            {
                id = "green", onlyFor = Manual, keyLabel = ArrowUp, padLabel = Pad(PadBindings.Throttle),
                text = "Green flag! Flat out", touchText = "Green flag! Hold the right pedal flat out",
                check = TutorialCheck.Seconds, amount = 5f,
            },
            new TutorialStep
            {
                id = "greenlanes", onlyFor = Lanes,
                text = "Green flag! The car goes flat out for you - you just pick the lanes",
                check = TutorialCheck.Seconds, amount = 5f,
            },
            // The lane pick waits for the race: on the pace lap there is nothing to pick a lane for, and the
            // first time it matters is down the back straight, so it comes up as the car gets to turn 2.
            new TutorialStep
            {
                id = "lanepick", onlyFor = Lanes, keyLabel = ArrowsLeftRight, padLabel = "LEFT STICK",
                text = "Steer left or right to pick your lane", touchText = "Tap left or right to pick your lane",
                check = TutorialCheck.LanePick, amount = 0.15f, afterTurnTwo = true, pauses = true,
            },
            new TutorialStep
            {
                id = "draft", onlyFor = Manual,
                text = "Tuck in behind a car - the draft pulls you along and sets up a pass",
                check = TutorialCheck.Seconds, amount = 8f,
            },
            new TutorialStep
            {
                id = "draftlanes", onlyFor = Lanes,
                text = "Pick the lane behind a car to ride its draft - it pulls you along and sets up a pass",
                check = TutorialCheck.Seconds, amount = 8f,
            },

            // Manual: Auto, and taking the car back.
            new TutorialStep
            {
                id = "auto", onlyFor = Manual, keyLabel = "V", padLabel = Pad(PadBindings.DriveBroadcast),
                text = "Auto - let the AI drive your car for a while", touchText = "Tap AUTO to let the AI drive your car",
                check = TutorialCheck.AutoOn, pressKey = "V", pressPad = PadBindings.DriveBroadcast, pauses = true,
            },
            new TutorialStep
            {
                id = "takeback", onlyFor = Manual, keyLabel = "V", padLabel = Pad(PadBindings.DriveBroadcast),
                text = "Take the wheel back - press it again, then tap the gas or brake",
                touchText = "Tap DRIVE, then a pedal, to take the wheel back",
                check = TutorialCheck.AutoOff, pauses = true,
            },

            // Lanes: driving it yourself for a while, and handing it back.
            new TutorialStep
            {
                id = "lanetakeover", onlyFor = Lanes, keyLabel = "V", padLabel = Pad(PadBindings.DriveBroadcast),
                text = "Want the wheel? Press it, then tap the gas - you're driving",
                touchText = "Tap DRIVE, then a pedal, to drive it yourself",
                check = TutorialCheck.AutoOff, pauses = true,
            },
            new TutorialStep
            {
                id = "lanegiveback", onlyFor = Lanes, keyLabel = "V", padLabel = Pad(PadBindings.DriveBroadcast),
                text = "Press it again to hand the car back to the lanes",
                touchText = "Tap AUTO to hand the car back to the lanes",
                check = TutorialCheck.AutoOn, pauses = true,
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

        // On lap 2 the leader puts it in the outside wall down the back straight (TutorialLeaderCrash), and on Lanes
        // these come up over whatever the script is showing (RaceTutorialSequence.Interject). The first stops the race
        // until the player has taken the wheel; the hand-back line does not, it comes up while they are steering round. Three quick taps of
        // one direction take the car off Auto at once (DriveModeController's quick exit). The second line comes up
        // only for a player who did take the wheel, to hand it back - on Auto it is done before it is shown. Manual
        // drivers are steering already: nothing to take over, so neither line is for them.
        public static TutorialStep[] Wreck() => new[]
        {
            new TutorialStep
            {
                id = "wreck", onlyFor = Lanes, keyLabel = ArrowsLeftRight, padLabel = "LEFT STICK",
                text = "Wreck ahead! Triple-tap left or right to take the wheel and steer round it",
                touchText = "Wreck ahead! Triple-tap left or right to take the wheel",
                check = TutorialCheck.AutoOff, timeout = WreckPromptSeconds, pauses = true,
            },
            new TutorialStep
            {
                id = "wreckhandback", onlyFor = Lanes, keyLabel = "V", padLabel = Pad(PadBindings.DriveBroadcast),
                text = "Clear of it? Press it to hand the car back to the lanes",
                touchText = "Clear of it? Tap AUTO to hand the car back to the lanes",
                check = TutorialCheck.AutoOn, timeout = 15f,
            },
        };

        // How long the wreck prompt stays up for a player who leaves the car on Auto (it steers round on its own).
        public const float WreckPromptSeconds = 10f;

        // Under the first caution, on the pass with pit road open, as the player's car runs up to the pit entry
        // (TutorialPitCall): the director has put the car on Auto, and this asks for the stop. It goes the moment a
        // stop is booked - by the player, or by the director for them just before the car has to decide
        // (TutorialPitCall.MustBook). For everyone, Lanes or Manual: on Auto both have the same PIT button.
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

    // The tutorial's staged wreck: when the leader goes for the wall. On lap 2 of the race (the leader's second
    // racing lap), under green, and early enough down the back straight that it reaches the outside wall well
    // before turn 3 - in front of a player who starts mid-pack.
    public static class TutorialWreck
    {
        public const int Lap = 2;
        // Share of the back straight the leader may be into and still be sent at the wall.
        public const float FireWithin = 0.4f;
        // What the back straight is called in a track's segment labels.
        public static readonly string[] BackStraightNames = { "Back Stretch", "Backstretch", "Back Straight" };

        // leaderLaps: racing laps the leader has run, plus its share of the current one (RaceDirector.TryLeaderLaps).
        // intoStraight: metres the leader is into the back straight, < 0 when it is not on it.
        public static bool ShouldFire(float leaderLaps, bool green, float intoStraight, float straightLength) =>
            green && leaderLaps >= Lap - 1 && leaderLaps < Lap
            && straightLength > 0f && intoStraight >= 0f && intoStraight <= straightLength * FireWithin;

        public static bool FindBackStraight(IList<string> labels, IList<float> lengths, out TrackStretch stretch)
        {
            foreach (var name in BackStraightNames)
                if (TrackStretch.Find(labels, lengths, name, out stretch)) return true;
            stretch = default;
            return false;
        }
    }

    // A named run of a track's segments ("Back Stretch 1/3" .. "3/3"), which may wrap past the end of the segment
    // list. Distances are along the spline from the first segment, as in TurnTwoWindow.
    public struct TrackStretch
    {
        public float start;     // where it begins
        public float length;    // how far it runs
        public float lap;       // the lap length

        // Metres into the stretch, or -1 when `distance` is not on it.
        public float Into(float distance)
        {
            if (lap <= 0f || length <= 0f) return -1f;
            float d = (distance - start) % lap;
            if (d < 0f) d += lap;
            return d < length ? d : -1f;
        }

        // The run of segments whose label starts with `name`. False when none does, or every segment does.
        public static bool Find(IList<string> labels, IList<float> lengths, string name, out TrackStretch stretch)
        {
            stretch = default;
            int n = labels == null || lengths == null ? 0 : System.Math.Min(labels.Count, lengths.Count);
            if (n == 0 || string.IsNullOrEmpty(name)) return false;

            bool Is(int i) => labels[i] != null && labels[i].StartsWith(name, System.StringComparison.OrdinalIgnoreCase);
            var starts = new float[n];
            float lap = 0f;
            for (int i = 0; i < n; i++) { starts[i] = lap; lap += System.Math.Max(0f, lengths[i]); }

            int first = -1;
            for (int i = 0; i < n && first < 0; i++)
                if (Is(i) && !Is((i - 1 + n) % n)) first = i;
            if (first < 0) return false;

            float length = 0f;
            for (int k = 0; k < n && Is((first + k) % n); k++) length += System.Math.Max(0f, lengths[(first + k) % n]);
            stretch = new TrackStretch { start = starts[first], length = length, lap = lap };
            return length > 0f && lap > 0f;
        }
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

        public bool Contains(float distance)
        {
            if (lap <= 0f || length <= 0f) return false;
            float d = (distance - start) % lap;
            if (d < 0f) d += lap;
            return d < length;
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
