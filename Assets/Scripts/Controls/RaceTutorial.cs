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

        public RaceTutorialSequence(List<TutorialStep> steps)
        {
            _steps = steps ?? new List<TutorialStep>();
            SkipOtherBranches();
        }

        public IReadOnlyList<TutorialStep> Steps => _steps;
        public int Index { get; private set; }
        public bool Finished => Index >= _steps.Count;
        // The id of the answer picked at the last question, or null before one is answered.
        public string Choice { get; private set; }
        // The step on screen; null between steps and once finished.
        public TutorialStep Current => Finished || _gap > 0f ? null : _steps[Index];
        // How far through the held control the player is, 0..1 — for a fill bar if the prompt wants one.
        public float HeldFraction
        {
            get
            {
                var s = Finished ? null : _steps[Index];
                return s == null || s.amount <= 0f ? 0f : System.Math.Min(1f, _held / s.amount);
            }
        }

        // Advance one frame. True when the step on screen was completed this frame.
        public bool Tick(RaceTutorialInput input)
        {
            if (Finished) return false;

            // The frame the gap runs out puts the next prompt up; it does not count towards it.
            if (_gap > 0f)
            {
                _gap -= input.dt;
                if (_gap <= 0f) _gap = 0f;
                return false;
            }

            var step = _steps[Index];
            if (input.touch && step.skipOnTouch) { Next(withGap: false); return false; }

            _onStep += input.dt;
            if (!Done(step, input)) return false;

            Next(withGap: true);
            return true;
        }

        void Next(bool withGap)
        {
            Index++;
            _held = 0f;
            _onStep = 0f;
            SkipOtherBranches();
            _gap = withGap && !Finished ? Gap : 0f;
        }

        // Steps for an answer that was not picked never come up — not even for a frame.
        void SkipOtherBranches()
        {
            while (!Finished && _steps[Index].onlyFor != null && _steps[Index].onlyFor != Choice) Index++;
        }

        bool Done(TutorialStep step, RaceTutorialInput input)
        {
            if (step.doneIfAuto && input.auto) return true;
            switch (step.check)
            {
                case TutorialCheck.HoldThrottle: return Hold(input.driving && input.throttle >= PedalOn, input.dt, step.amount);
                case TutorialCheck.Brake:        return Hold(input.driving && input.brake >= PedalOn, input.dt, step.amount);
                case TutorialCheck.Steer:        return Hold(input.driving && System.Math.Abs(input.steer) >= SteerOn, input.dt, step.amount);
                case TutorialCheck.LeavePitRoad: return !input.onPitRoad && _onStep >= step.amount;
                case TutorialCheck.Green:        return input.green;
                case TutorialCheck.Seconds:      return _onStep >= step.amount;
                case TutorialCheck.Press:        return input.pressed;
                case TutorialCheck.AutoOn:       return input.auto;
                case TutorialCheck.AutoOff:      return input.driving && !input.auto;
                case TutorialCheck.Confirm:      return input.confirmed && _onStep >= step.amount;
                case TutorialCheck.LanePick:     return Hold(input.auto && System.Math.Abs(input.steerRaw) >= LanePush, input.dt, step.amount);
                case TutorialCheck.Choose:
                    if (_onStep < step.amount || step.choices == null) return false;
                    if (!input.picked || input.chosen < 0 || input.chosen >= step.choices.Length) return false;
                    Choice = step.choices[input.chosen].id;
                    return true;
                default:                         return true;
            }
        }

        // Held long enough in total. Letting go keeps what was banked: a learner feathering the throttle out of
        // the box is still learning the throttle.
        bool Hold(bool on, float dt, float seconds)
        {
            if (on) _held += dt;
            return _held >= seconds;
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
                        id = Lanes, label = "Lanes",
                        text = "The car drives itself. You steer left or right to pick your lane - inside, middle or outside.",
                    },
                    new TutorialChoice
                    {
                        id = Manual, label = "Manual",
                        text = "Nothing is done for you. You work the throttle, the brake and the steering yourself.",
                    },
                },
            },

            // Manual: out of the box on the player's own pedals. On Lanes the car is on Auto from the box
            // (DriveModeController puts it there before the green), so there is nothing to pull away with.
            new TutorialStep
            {
                id = "throttle", onlyFor = Manual, keyLabel = "W", padLabel = Pad(PadBindings.Throttle),
                text = "Hold the throttle to pull out of your pit box",
                touchText = "Hold the right pedal to pull out of your pit box",
                check = TutorialCheck.HoldThrottle, amount = 1.5f, doneIfAuto = true,
            },

            // Manual: steering, and the limiter down pit road.
            new TutorialStep
            {
                id = "steer", onlyFor = Manual, keyLabel = "A / D", padLabel = "LEFT STICK",
                text = "Steer down pit road", touchText = "Steer with the left side of the screen",
                check = TutorialCheck.Steer, amount = 1f,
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
                id = "brake", onlyFor = Manual, keyLabel = "S", padLabel = Pad(PadBindings.Brake),
                text = "Brake to keep your place behind the car in front",
                touchText = "Hold the left pedal to brake",
                check = TutorialCheck.Brake, amount = 0.5f,
            },

            // Lanes: the car takes itself out of the box, and left / right pick the lane.
            new TutorialStep
            {
                id = "lanesauto", onlyFor = Lanes,
                text = "The car drives itself out of the box - you don't need the pedals",
                check = TutorialCheck.AutoOn,
            },
            new TutorialStep
            {
                id = "lanepick", onlyFor = Lanes, keyLabel = "A / D", padLabel = "LEFT STICK",
                text = "Steer left or right to pick your lane", touchText = "Tap left or right to pick your lane",
                check = TutorialCheck.LanePick, amount = 0.15f,
            },

            new TutorialStep
            {
                id = "formation", text = "Follow the pace car. No passing until the green flag",
                check = TutorialCheck.Green,
            },

            new TutorialStep
            {
                id = "green", onlyFor = Manual, keyLabel = "W", padLabel = Pad(PadBindings.Throttle),
                text = "Green flag! Flat out", touchText = "Green flag! Hold the right pedal flat out",
                check = TutorialCheck.Seconds, amount = 5f,
            },
            new TutorialStep
            {
                id = "greenlanes", onlyFor = Lanes,
                text = "Green flag! The car goes flat out for you - you just pick the lanes",
                check = TutorialCheck.Seconds, amount = 5f,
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
                check = TutorialCheck.AutoOn, pressKey = "V", pressPad = PadBindings.DriveBroadcast,
            },
            new TutorialStep
            {
                id = "takeback", onlyFor = Manual, keyLabel = "V", padLabel = Pad(PadBindings.DriveBroadcast),
                text = "Take the wheel back - press it again, then tap the gas or brake",
                touchText = "Tap DRIVE, then a pedal, to take the wheel back",
                check = TutorialCheck.AutoOff,
            },

            // Lanes: driving it yourself for a while, and handing it back.
            new TutorialStep
            {
                id = "lanetakeover", onlyFor = Lanes, keyLabel = "V", padLabel = Pad(PadBindings.DriveBroadcast),
                text = "Want the wheel? Press it, then tap the gas - you're driving",
                touchText = "Tap DRIVE, then a pedal, to drive it yourself",
                check = TutorialCheck.AutoOff,
            },
            new TutorialStep
            {
                id = "lanegiveback", onlyFor = Lanes, keyLabel = "V", padLabel = Pad(PadBindings.DriveBroadcast),
                text = "Press it again to hand the car back to the lanes",
                touchText = "Tap AUTO to hand the car back to the lanes",
                check = TutorialCheck.AutoOn,
            },

            new TutorialStep
            {
                id = "leaderboard", keyLabel = "F2", padLabel = Pad(PadBindings.Leaderboard),
                text = "Show or hide the leaderboard",
                check = TutorialCheck.Press, pressKey = "F2", pressPad = PadBindings.Leaderboard, skipOnTouch = true,
            },
            new TutorialStep
            {
                id = "pause", keyLabel = "ESC", padLabel = Pad(PadBindings.Pause),
                text = "Pause any time - QUIT TO TITLE ends the tutorial",
                check = TutorialCheck.Seconds, amount = 6f,
            },
            new TutorialStep
            {
                id = "done", text = "That's the basics. Bring it home!",
                check = TutorialCheck.Seconds, amount = 5f,
            },
        };
    }
}
