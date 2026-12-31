using System.Linq;
using System.Collections.Generic;
using Draftmaster.Controls;
using NUnit.Framework;

// The TUTORIAL race's prompts (RaceTutorialSequence): each step waits for the player to actually do the thing,
// and the script reaches its end when they do. Engine-free; runs headless too.
public class RaceTutorialTests
{
    const float Dt = 0.1f;

    static RaceTutorialInput Driving() => new RaceTutorialInput { dt = Dt, driving = true };

    // Run frames until the step on screen changes or the sequence ends; returns the frames taken.
    static int RunUntilNext(RaceTutorialSequence seq, RaceTutorialInput input, int limit = 2000)
    {
        int start = seq.Index;
        for (int i = 1; i <= limit; i++)
        {
            seq.Tick(input);
            if (seq.Index != start) return i;
        }
        return -1;
    }

    static void ClearGap(RaceTutorialSequence seq)
    {
        // Idle frames through the beat between steps — nothing the player does in it counts.
        var idle = new RaceTutorialInput { dt = Dt };
        for (int i = 0; i < 20 && seq.Current == null && !seq.Finished; i++) seq.Tick(idle);
    }

    [Test]
    public void ThrottleStepWaitsForTheThrottle()
    {
        var seq = new RaceTutorialSequence(new List<TutorialStep>
        {
            new TutorialStep { id = "t", check = TutorialCheck.HoldThrottle, amount = 1f },
        });

        for (int i = 0; i < 50; i++) seq.Tick(Driving());
        Assert.AreEqual(0, seq.Index, "Sitting still finished the throttle step.");

        var on = Driving(); on.throttle = 1f;
        Assert.AreEqual(10, RunUntilNext(seq, on), "One second of throttle should finish it at 0.1 s a frame.");
        Assert.IsTrue(seq.Finished);
    }

    [Test]
    public void PedalsDoNotCountWhileTheAIOrTheSetupSheetHasTheCar()
    {
        var seq = new RaceTutorialSequence(new List<TutorialStep>
        {
            new TutorialStep { id = "t", check = TutorialCheck.HoldThrottle, amount = 0.5f },
        });
        var notDriving = new RaceTutorialInput { dt = Dt, throttle = 1f };
        for (int i = 0; i < 50; i++) seq.Tick(notDriving);
        Assert.AreEqual(0, seq.Index);
    }

    [Test]
    public void FeatheringTheThrottleStillAddsUp()
    {
        var seq = new RaceTutorialSequence(new List<TutorialStep>
        {
            new TutorialStep { id = "t", check = TutorialCheck.HoldThrottle, amount = 1f },
        });
        var on = Driving(); on.throttle = 1f;
        var off = Driving();
        for (int i = 0; i < 9; i++) { seq.Tick(on); seq.Tick(off); }
        Assert.AreEqual(0, seq.Index, "0.9 s banked should not be enough.");
        seq.Tick(on);
        Assert.IsTrue(seq.Finished, "1.0 s banked across taps should be.");
    }

    [Test]
    public void ThereIsABeatBetweenSteps()
    {
        var seq = new RaceTutorialSequence(new List<TutorialStep>
        {
            new TutorialStep { id = "a", check = TutorialCheck.Seconds, amount = 0.1f },
            new TutorialStep { id = "b", check = TutorialCheck.Seconds, amount = 0.1f },
        });
        seq.Tick(Driving());
        Assert.AreEqual(1, seq.Index);
        Assert.IsNull(seq.Current, "The next prompt arrived with no gap.");
        ClearGap(seq);
        Assert.AreEqual("b", seq.Current?.id);
    }

    [Test]
    public void LeavingPitRoadWaitsUntilTheCarIsOffIt()
    {
        var seq = new RaceTutorialSequence(new List<TutorialStep>
        {
            new TutorialStep { id = "l", check = TutorialCheck.LeavePitRoad, amount = 1f },
        });
        var inPits = Driving(); inPits.onPitRoad = true;
        for (int i = 0; i < 100; i++) seq.Tick(inPits);
        Assert.AreEqual(0, seq.Index, "Finished while still on pit road.");
        Assert.AreEqual(1, RunUntilNext(seq, Driving()));
    }

    [Test]
    public void PhoneSkipsStepsItHasNoButtonFor()
    {
        var seq = new RaceTutorialSequence(new List<TutorialStep>
        {
            new TutorialStep { id = "key", check = TutorialCheck.Press, skipOnTouch = true },
            new TutorialStep { id = "next", check = TutorialCheck.Seconds, amount = 5f },
        });
        var phone = Driving(); phone.touch = true;
        seq.Tick(phone);
        Assert.AreEqual("next", seq.Current?.id, "A phone was asked for a key it hasn't got.");
    }

    // The race opens on the crew chief, sat in the box: the welcome is the first step, holds the hand-over
    // back, and is a speech plate rather than a control prompt.
    [Test]
    public void TheCrewChiefWelcomesThePlayerBeforeTheCarIsHandedOver()
    {
        var steps = RaceTutorialScript.Default();
        var first = steps[0];
        Assert.AreEqual("headset", first.speaker, "The first step is not the crew chief talking.");
        Assert.IsTrue(first.holdsStart, "The hand-over does not wait for the welcome.");
        Assert.AreEqual(TutorialCheck.Confirm, first.check);
        StringAssert.StartsWith("Welcome to the world of Draftmaster!", first.text);
        // Only the welcome holds the car. Anything after it that held the hand-over back would leave the player sat
        // in the box for good.
        for (int i = 1; i < steps.Count; i++)
            Assert.IsFalse(steps[i].holdsStart, $"Step '{steps[i].id}' also holds the hand-over back.");
    }

    // Read first, then moved on: no sitting in the car required, but a press too soon after it appears is ignored.
    [Test]
    public void ALineCannotBeWavedAwayTheMomentItAppears()
    {
        var seq = new RaceTutorialSequence(new List<TutorialStep>
        {
            new TutorialStep { id = "hi", speaker = "headset", check = TutorialCheck.Confirm, amount = 0.5f },
        });
        var press = new RaceTutorialInput { dt = Dt, confirmed = true };
        seq.Tick(press);
        Assert.AreEqual(0, seq.Index, "A press on the first frame skipped the line.");
        var idle = new RaceTutorialInput { dt = Dt };
        for (int i = 0; i < 4; i++) seq.Tick(idle);
        seq.Tick(press);
        Assert.IsTrue(seq.Finished, "A press after the delay did not move on — and it should not need the car.");
    }

    // No question up front about Auto or driving it yourself: the two swap any time in a race, and the tutorial teaches
    // both. After the welcome the player switches Auto on to get out of the box.
    [Test]
    public void ThereIsNoDriveStyleQuestion()
    {
        var steps = RaceTutorialScript.Default();
        foreach (var s in steps)
        {
            Assert.AreNotEqual(TutorialCheck.Choose, s.check, $"'{s.id}' still asks the player to choose.");
            Assert.IsNull(s.onlyFor, $"'{s.id}' is still for one answer only.");
        }
        Assert.AreEqual("autoon", steps[1].id, "The step after the welcome is not switching Auto on.");
    }

    // The car is handed over in its box with Auto off. The first task is switching it on - TAB, the pad's Auto button or
    // the AUTO button on a phone - and the race stands still until the player does: nothing leaves the box before it.
    [Test]
    public void TheFirstTaskIsSwitchingAutoOnToLeaveThePitBox()
    {
        var steps = RaceTutorialScript.Default();
        var on = steps[1];
        Assert.AreEqual(TutorialCheck.AutoOn, on.check);
        Assert.AreEqual("TAB", on.keyLabel);
        Assert.IsTrue(on.pauses, "The race does not wait for Auto to be switched on.");
        Assert.IsFalse(on.untilCloseUp, "Switching Auto on can be skipped by the pace lap.");
        Assert.IsNull(on.speaker, "Switching Auto on is a crew chief line, not a control prompt.");
        StringAssert.EndsWith("Tap AUTO and the car will start driving itself.", on.text);
        Assert.IsNull(on.touchText, "A phone says something else.");

        var seq = new RaceTutorialSequence(new List<TutorialStep> { on });
        var off = new RaceTutorialInput { dt = Dt, driving = true, throttle = 1f, brake = 1f };
        for (int i = 0; i < 100; i++) seq.Tick(off);
        Assert.AreEqual("autoon", seq.Current?.id, "Moved on with Auto still off.");
        Assert.IsTrue(seq.Frozen, "The race ran with Auto still off - the pedals let it go.");
        Assert.IsTrue(seq.Tick(new RaceTutorialInput { dt = Dt, auto = true }), "Switching Auto on did not finish it.");
    }

    // A player who does what each prompt asks sees every step that says something, and the script reaches its end.
    [Test]
    public void EveryStepComesUp()
    {
        var walked = Walk(out var seq);
        Assert.IsTrue(seq.Finished, $"The tutorial stalled on '{(seq.Finished ? "" : seq.Steps[seq.Index].id)}'.");
        foreach (var step in seq.Steps)
        {
            if (step.silent) CollectionAssert.DoesNotContain(walked, step.id, $"Silent step '{step.id}' was shown.");
            else CollectionAssert.Contains(walked, step.id, $"Step '{step.id}' was skipped.");
        }
    }

    // The car drives itself out of the box on Auto; the player takes the wheel on pit road and steers out of it onto the
    // track (the end of pit road has to be steered anyway), learns the pedals on the pace lap, and hands it back to Auto
    // for the start - before the green, and before the lane pick.
    [Test]
    public void TheWheelIsTakenOnPitRoadAndHandedBackForTheStart()
    {
        var steps = RaceTutorialScript.Default();
        int At(string id)
        {
            int i = steps.FindIndex(s => s.id == id);
            Assert.GreaterOrEqual(i, 0, $"No '{id}' step.");
            return i;
        }
        Assert.Less(At("autoon"), At("autoout"), "The car goes out on Auto before Auto is switched on.");
        Assert.Less(At("autoout"), At("takeover"), "The wheel is offered before the car has left its box on Auto.");
        Assert.Less(At("takeover"), At("steer"));
        Assert.Less(At("steer"), At("brake"));
        // Josh, 2026-12-30: neither the throttle nor the pit limiter has a prompt.
        Assert.IsFalse(steps.Exists(s => s.id == "throttle" || s.id == "limiter"));
        Assert.Less(At("brake"), At("handback"));
        Assert.Less(At("handback"), At("formation"), "The car is handed back after the green.");
        Assert.Less(At("formation"), At("lanepick"));

        foreach (var id in new[] { "takeover", "steer", "brake", "follow" })
            Assert.IsTrue(steps[At(id)].untilCloseUp, $"'{id}' would hold the start up.");
        var handback = steps[At("handback")];
        Assert.AreEqual(TutorialCheck.AutoOn, handback.check);
        Assert.IsTrue(handback.atPlace, "The hand-back does not wait for the player to catch up.");
        Assert.IsTrue(handback.pauses, "The race does not wait for the player to switch Auto back on.");
        Assert.AreEqual(TutorialCheck.AutoOff, steps[At("takeover")].check);
    }

    // The field closing up for the start ends the lessons wherever the player is in them, and the hand-back comes up.
    [Test]
    public void TheCloseUpEndsTheLessonsAndAsksForAuto()
    {
        var seq = new RaceTutorialSequence(new List<TutorialStep>
        {
            new TutorialStep { id = "gas", check = TutorialCheck.HoldThrottle, amount = 1f, untilCloseUp = true },
            new TutorialStep { id = "wheel", check = TutorialCheck.Steer, amount = 1f, untilCloseUp = true },
            new TutorialStep { id = "back", check = TutorialCheck.AutoOn, atCloseUp = true },
            new TutorialStep { id = "after", check = TutorialCheck.Seconds, amount = 1f },
        });
        var driving = Driving();
        for (int i = 0; i < 5; i++) seq.Tick(driving);
        Assert.AreEqual("gas", seq.Current?.id);

        var closing = driving; closing.closingUp = true;
        for (int i = 0; i < 40 && seq.Current?.id != "back"; i++) seq.Tick(closing);
        Assert.AreEqual("back", seq.Current?.id, "The close-up did not bring the hand-back up.");

        // Latched: the close-up flag dropping (the pace car pitting) does not take the hand-back down.
        for (int i = 0; i < 20; i++) seq.Tick(driving);
        Assert.AreEqual("back", seq.Current?.id, "The hand-back went before the car was on Auto.");
        Assert.IsTrue(seq.Tick(new RaceTutorialInput { dt = Dt, auto = true }));
    }

    // Done with the lessons early: nothing more to do until the field closes up, so the hand-back stays off screen and
    // the car stays the player's until then.
    [Test]
    public void TheHandBackWaitsForTheCloseUp()
    {
        var seq = new RaceTutorialSequence(new List<TutorialStep>
        {
            new TutorialStep { id = "back", check = TutorialCheck.AutoOn, atCloseUp = true },
        });
        for (int i = 0; i < 100; i++) seq.Tick(new RaceTutorialInput { dt = Dt, auto = true });
        Assert.IsNull(seq.Current, "The hand-back came up before the close-up.");
        Assert.AreEqual(0, seq.Index, "Going back to Auto early counted before the close-up.");

        seq.Tick(new RaceTutorialInput { dt = Dt, auto = true, closingUp = true });
        Assert.IsTrue(seq.Finished, "A car already on Auto at the close-up still has the hand-back to do.");
    }

    // Lessons done and still catching the pack: nothing on screen until the player is back in place, then the hand-back,
    // and it stays there (the race standing still) until Auto is on. Being in place earlier on does not count.
    [Test]
    public void TheHandBackComesOnceThePlayerHasCaughtThePack()
    {
        var seq = new RaceTutorialSequence(new List<TutorialStep>
        {
            new TutorialStep { id = "wheel", check = TutorialCheck.Steer, amount = 0.2f },
            new TutorialStep { id = "back", check = TutorialCheck.AutoOn, atPlace = true, pauses = true },
        });
        var early = Driving(); early.inPlace = true; early.steer = 1f;
        while (seq.Index == 0) seq.Tick(early);
        for (int i = 0; i < 100; i++) seq.Tick(Driving());
        Assert.IsNull(seq.Current, "The hand-back came up with the player still catching up.");
        Assert.IsFalse(seq.Frozen);

        var there = Driving(); there.inPlace = true;
        seq.Tick(there);
        Assert.AreEqual("back", seq.Current?.id);
        Assert.IsTrue(seq.Frozen, "The race does not wait for Auto.");
        var frozen = Driving(); frozen.dt = 0f;
        for (int i = 0; i < 50; i++) seq.Tick(frozen);
        Assert.AreEqual("back", seq.Current?.id, "Dropping back a little took the hand-back down.");
        Assert.IsTrue(seq.Tick(new RaceTutorialInput { auto = true }));
    }

    // One short tap of the brake is the whole lesson, even while the race stands still for it - and nothing is not a tap.
    [Test]
    public void ATapOfTheBrakeIsEnough()
    {
        var brake = RaceTutorialScript.Default().Find(s => s.id == "brake");
        var seq = new RaceTutorialSequence(new List<TutorialStep> { brake });
        var off = Driving(); off.dt = 0f;
        for (int i = 0; i < 20; i++) Assert.IsFalse(seq.Tick(off));
        var tap = off; tap.brake = 0.3f;
        Assert.IsTrue(seq.Tick(tap), "One frame of the brake did not finish it.");
    }

    // The hand-back goes up a little before the field starts closing up, so the car is on Auto before the rows bunch.
    [Test]
    public void TheHandBackComesALittleBeforeTheCloseUp()
    {
        const float closeUp = 500f;
        Assert.IsTrue(TutorialCloseUp.Due(true, -1f, closeUp), "Not due with the field closing up.");
        Assert.IsTrue(TutorialCloseUp.Due(false, closeUp + TutorialCloseUp.LeadM - 1f, closeUp));
        Assert.IsTrue(TutorialCloseUp.Due(false, closeUp - 100f, closeUp));
        Assert.IsFalse(TutorialCloseUp.Due(false, closeUp + TutorialCloseUp.LeadM + 1f, closeUp), "Due too early.");
        Assert.IsFalse(TutorialCloseUp.Due(false, -1f, closeUp), "Due with nothing known about the pace car.");
        Assert.Greater(TutorialCloseUp.LeadM, 100f, "No time to hand the car back before the close-up.");
    }

    // A lane pick is a push on the stick while the car drives itself — not one while the player is driving.
    [Test]
    public void ALanePickNeedsTheCarOnAuto()
    {
        var seq = new RaceTutorialSequence(new List<TutorialStep>
        {
            new TutorialStep { id = "pick", check = TutorialCheck.LanePick, amount = 0.1f },
        });
        var manual = Driving(); manual.steerRaw = 1f;
        for (int i = 0; i < 20; i++) seq.Tick(manual);
        Assert.AreEqual(0, seq.Index);
        var auto = new RaceTutorialInput { dt = Dt, auto = true, steerRaw = -1f };
        seq.Tick(auto);
        Assert.IsTrue(seq.Finished);
    }

    // The lane pick is not taught on the pace lap: it stays off screen, and a push of the stick does not count,
    // until the race is green and the car has got to turn 2.
    [Test]
    public void TheLanePickWaitsForTheGreenAndTurnTwo()
    {
        var steps = RaceTutorialScript.Default();
        var pick = steps.Find(s => s.id == "lanepick");
        Assert.IsNotNull(pick);
        Assert.IsTrue(pick.afterTurnTwo, "The lane pick is not held back for turn 2.");
        Assert.Greater(steps.FindIndex(s => s.id == "lanepick"), steps.FindIndex(s => s.id == "formation"),
                       "The lane pick comes up before the race has started.");

        var seq = new RaceTutorialSequence(new List<TutorialStep>
        {
            new TutorialStep { id = "pick", check = TutorialCheck.LanePick, amount = 0.1f, afterTurnTwo = true },
        });
        var push = new RaceTutorialInput { dt = Dt, auto = true, steerRaw = 1f };

        var paceLapTurnTwo = push; paceLapTurnTwo.inTurnTwo = true;      // turn 2 under yellow: not yet
        for (int i = 0; i < 20; i++) seq.Tick(paceLapTurnTwo);
        Assert.IsNull(seq.Current, "The lane pick came up on the pace lap.");
        Assert.AreEqual(0, seq.Index, "A push before the green counted.");

        var greenTurnOne = push; greenTurnOne.green = true;             // green, but still short of turn 2
        for (int i = 0; i < 20; i++) seq.Tick(greenTurnOne);
        Assert.IsNull(seq.Current, "The lane pick came up before turn 2.");
        Assert.AreEqual(0, seq.Index);

        var turnTwo = new RaceTutorialInput { dt = Dt, auto = true, green = true, inTurnTwo = true };
        seq.Tick(turnTwo);
        Assert.AreEqual("pick", seq.Current?.id, "The lane pick did not come up in turn 2.");

        // Past turn 2 now: it stays up until it is done.
        var later = push; later.green = true;
        seq.Tick(later);
        Assert.IsTrue(seq.Finished);
    }

    // Passing turn 2 while the step before is still up still counts: the lane pick follows it straight on.
    [Test]
    public void TurnTwoReachedDuringAnEarlierStepIsRemembered()
    {
        var seq = new RaceTutorialSequence(new List<TutorialStep>
        {
            new TutorialStep { id = "first", check = TutorialCheck.Seconds, amount = 1f },
            new TutorialStep { id = "pick", check = TutorialCheck.LanePick, amount = 0.1f, afterTurnTwo = true },
        });
        seq.Tick(new RaceTutorialInput { dt = Dt, green = true, inTurnTwo = true });
        var away = new RaceTutorialInput { dt = Dt, green = true };
        for (int i = 0; i < 30 && seq.Current?.id != "pick"; i++) seq.Tick(away);
        Assert.AreEqual("pick", seq.Current?.id);
    }

    // PC keyboard prompts teach the arrow keys, not WASD.
    [Test]
    public void KeyboardPromptsShowTheArrowKeys()
    {
        var wasd = new HashSet<string> { "W", "A", "S", "D", "A / D", "W / S" };
        foreach (var s in RaceTutorialScript.Default())
            Assert.IsFalse(s.keyLabel != null && wasd.Contains(s.keyLabel), $"Step '{s.id}' still shows '{s.keyLabel}'.");
        var steps = RaceTutorialScript.Default();
        Assert.AreEqual(RaceTutorialScript.ArrowsLeftRight, steps.Find(s => s.id == "steer").keyLabel);
        Assert.AreEqual(RaceTutorialScript.ArrowDown, steps.Find(s => s.id == "brake").keyLabel);
        Assert.AreEqual(RaceTutorialScript.ArrowsLeftRight, steps.Find(s => s.id == "lanepick").keyLabel);
    }

    // Daytona's turns 1 and 2 are one run of segments called "Turns 1-2 · n/11"; turn 2 is its second half by heading.
    [Test]
    public void TurnTwoIsTheSecondHalfOfACombinedCorner()
    {
        var labels = new[] { "Front Stretch", "Turns 1-2 · 1/3", "Turns 1-2 · 2/3", "Turns 1-2 · 3/3", "Back Stretch", "Turns 3-4" };
        var lengths = new[] { 500f, 100f, 200f, 100f, 500f, 400f };
        var angles = new[] { 0f, 45f, 90f, 45f, 0f, 180f };
        Assert.IsTrue(TurnTwoWindow.Find(labels, lengths, angles, out var w));
        Assert.AreEqual(700f, w.start, 0.01f, "Turn 2 should start halfway round the corner (90 of 180 degrees).");
        Assert.AreEqual(200f, w.length, 0.01f);
        Assert.IsFalse(w.Contains(650f), "Turn 1 counted as turn 2.");
        Assert.IsTrue(w.Contains(750f));
        Assert.IsFalse(w.Contains(950f), "The back straight counted as turn 2.");
        Assert.IsTrue(w.Contains(750f + w.lap), "A distance past one lap did not wrap.");
    }

    [Test]
    public void TurnTwoByNameAndWrappingTheLapStart()
    {
        var named = new[] { "Straight", "Turn 1", "Turn 2", "Straight" };
        var lengths = new[] { 100f, 50f, 60f, 100f };
        var angles = new[] { 0f, 90f, 90f, 0f };
        Assert.IsTrue(TurnTwoWindow.Find(named, lengths, angles, out var w));
        Assert.AreEqual(150f, w.start, 0.01f);
        Assert.AreEqual(60f, w.length, 0.01f);

        // The corner runs over the end of the segment list and back to the start.
        var wrapped = new[] { "Turns 1-2 / 2", "Straight", "Turns 3-4", "Turns 1-2 / 1" };
        Assert.IsTrue(TurnTwoWindow.Find(wrapped, new[] { 100f, 300f, 200f, 100f }, new[] { 90f, 0f, 180f, 90f }, out var v));
        Assert.AreEqual(0f, v.start, 0.01f, "Turn 2 should begin where the list wraps round.");
        Assert.AreEqual(100f, v.length, 0.01f);

        Assert.IsFalse(TurnTwoWindow.Find(new[] { "Straight", "Turns 3-4" }, new[] { 1f, 1f }, new[] { 0f, 180f }, out _),
                       "Found a turn 2 on a track that has none.");
    }

    // ------------------------------------------------------------------ the lap 2 wreck

    // The shipped script with the welcome read and the beat after it cleared.
    static RaceTutorialSequence Started()
    {
        var seq = new RaceTutorialSequence(RaceTutorialScript.Default());
        for (int i = 0; i < 200 && seq.Index == 0; i++)
        {
            var step = seq.Current;
            var input = new RaceTutorialInput { dt = Dt, auto = true };
            input.confirmed = step != null && step.check == TutorialCheck.Confirm;
            seq.Tick(input);
        }
        ClearGap(seq);
        return seq;
    }

    static RaceTutorialInput OnAuto() => new RaceTutorialInput { dt = Dt, auto = true, green = true };

    // Something that happens in the race puts its step up at once, over the script's, which waits where it was.
    [Test]
    public void AnInterjectionGoesUpAtOnceAndTheScriptPicksUpWhereItWas()
    {
        var seq = new RaceTutorialSequence(new List<TutorialStep>
        {
            new TutorialStep { id = "a", check = TutorialCheck.Seconds, amount = 1f },
            new TutorialStep { id = "b", check = TutorialCheck.Seconds, amount = 1f },
        });
        var idle = new RaceTutorialInput { dt = Dt };
        for (int i = 0; i < 5; i++) seq.Tick(idle);   // half way through "a"

        Assert.IsTrue(seq.Interject(new TutorialStep { id = "x", check = TutorialCheck.Press }));
        Assert.AreEqual("x", seq.Current?.id, "The interjection did not go straight up.");
        for (int i = 0; i < 30; i++) seq.Tick(idle);
        Assert.AreEqual("x", seq.Current?.id, "The interjection went before it was done.");
        Assert.AreEqual(0, seq.Index, "The script moved on underneath the interjection.");

        var press = idle; press.pressed = true;
        Assert.IsTrue(seq.Tick(press));
        ClearGap(seq);
        Assert.AreEqual("a", seq.Current?.id);
        Assert.AreEqual(5, RunUntilNext(seq, idle), "Step 'a' did not keep the time it had banked before it was interrupted.");
    }

    [Test]
    public void AnInterjectionAfterTheScriptHasEndedStillShows()
    {
        var seq = new RaceTutorialSequence(new List<TutorialStep>
        {
            new TutorialStep { id = "a", check = TutorialCheck.Seconds, amount = 0.2f },
        });
        var idle = new RaceTutorialInput { dt = Dt };
        for (int i = 0; i < 10; i++) seq.Tick(idle);
        Assert.IsTrue(seq.Finished);

        Assert.IsTrue(seq.Interject(new TutorialStep { id = "x", check = TutorialCheck.Seconds, amount = 0.5f }));
        Assert.IsFalse(seq.Finished, "Finished while an interjection is up.");
        Assert.AreEqual("x", seq.Current?.id);
        for (int i = 0; i < 10; i++) seq.Tick(idle);
        Assert.IsTrue(seq.Finished);
        Assert.IsNull(seq.Current);
    }

    [Test]
    public void AStepWithATimeoutMovesOnByItself()
    {
        var seq = new RaceTutorialSequence(new List<TutorialStep>
        {
            new TutorialStep { id = "a", check = TutorialCheck.Press, timeout = 2f },
        });
        Assert.AreEqual(20, RunUntilNext(seq, new RaceTutorialInput { dt = Dt }));
    }

    [Test]
    public void TheWreckWaitsForTheStartOfTurnTwoOnLapTwo()
    {
        const float turn = 400f;
        Assert.IsTrue(TutorialWreck.ShouldFire(1.4f, true, 50f, turn));
        Assert.IsFalse(TutorialWreck.ShouldFire(0.4f, true, 50f, turn), "Fired on lap 1, before the draft line has been read.");
        Assert.IsFalse(TutorialWreck.ShouldFire(2.4f, true, 50f, turn), "Fired on lap 3.");
        Assert.IsFalse(TutorialWreck.ShouldFire(1.4f, false, 50f, turn), "Fired under caution.");
        Assert.IsFalse(TutorialWreck.ShouldFire(1.4f, true, -1f, turn), "Fired out of turn 2.");
        Assert.IsFalse(TutorialWreck.ShouldFire(1.6f, true, 300f, turn), "Fired late in turn 2, not at its start.");
    }

    // The wreck is placed with turn 2's own window, measured in from where it begins, and round the end of the lap.
    [Test]
    public void TurnTwoMeasuresHowFarIntoItACarIs()
    {
        var w = new TurnTwoWindow { start = 3900f, length = 300f, lap = 4000f };
        Assert.AreEqual(0f, w.Into(3900f), 0.01f);
        Assert.AreEqual(150f, w.Into(50f), 0.01f, "Not counted on round the end of the lap.");
        Assert.Less(w.Into(300f), 0f, "Past turn 2 counted as in it.");
        Assert.IsTrue(w.Contains(3950f));
        Assert.IsFalse(w.Contains(1000f));
    }

    // Under the caution: the pit prompt goes up at once, names the Pit key and the phone's PIT button, and goes the
    // moment a stop is booked - not before.
    [Test]
    public void ThePitPromptGoesOnceTheStopIsBooked()
    {
        var seq = Started();
        int index = seq.Index;
        Assert.IsTrue(seq.Interject(RaceTutorialScript.PitStop()), "No pit prompt.");
        var pit = seq.Current;
        Assert.AreEqual("pitstop", pit?.id);
        Assert.AreEqual("P", pit.keyLabel);
        StringAssert.Contains("We need to make a pit stop!", pit.text);
        StringAssert.Contains("Pit key", pit.text);
        StringAssert.Contains("PIT button", pit.touchText);

        for (int i = 0; i < 100; i++) seq.Tick(OnAuto());
        Assert.AreEqual("pitstop", seq.Current?.id, "The pit prompt went before the stop was booked.");

        var booked = OnAuto();
        booked.pitBooked = true;
        Assert.IsTrue(seq.Tick(booked), "Booking the stop did not finish the pit prompt.");
        Assert.AreEqual(index, seq.Index, "The script moved on while the pit prompt was up.");
    }

    // Past the wreck under its caution: the race waits while the player finds the Broadcast button, and the prompt goes
    // once they are in the broadcast view - not before.
    [Test]
    public void TheReplayPromptWaitsForTheBroadcastButton()
    {
        var seq = Started();
        int index = seq.Index;
        Assert.IsTrue(seq.Interject(RaceTutorialScript.Replay()), "No replay prompt.");
        Assert.AreEqual("Hit the Broadcast button to see replays of what caused that wreck", seq.Current?.text);
        Assert.IsTrue(seq.Frozen, "The race does not wait for it.");

        var caution = new RaceTutorialInput { dt = 0f, auto = true };
        for (int i = 0; i < 100; i++) seq.Tick(caution);
        Assert.AreEqual("replay", seq.Current?.id, "The replay prompt went on its own.");
        caution.broadcasting = true;
        Assert.IsTrue(seq.Tick(caution), "Opening the broadcast view did not finish it.");
        Assert.IsFalse(seq.Frozen);
        Assert.AreEqual(index, seq.Index, "The script moved on while the replay prompt was up.");
    }

    [Test]
    public void TheReplayIsOfferedOnlyPastTheWreckAndUnderItsCaution()
    {
        const float lap = 4000f;
        Assert.AreEqual(-200f, TutorialReplayCall.PastWreck(1000f, 1200f, lap), 0.01f);
        Assert.AreEqual(100f, TutorialReplayCall.PastWreck(50f, 3950f, lap), 0.01f, "Not counted on round the end of the lap.");
        Assert.AreEqual(-100f, TutorialReplayCall.PastWreck(3950f, 50f, lap), 0.01f);

        Assert.IsTrue(TutorialReplayCall.ShouldPrompt(true, true, true));
        Assert.IsFalse(TutorialReplayCall.ShouldPrompt(false, true, true), "Offered with the wreck still ahead.");
        Assert.IsFalse(TutorialReplayCall.ShouldPrompt(true, false, true), "Offered before the caution is out.");
        Assert.IsFalse(TutorialReplayCall.ShouldPrompt(true, true, false), "Offered with no replay to show.");
    }

    [Test]
    public void ThePitPromptGivesUpAfterItsTime()
    {
        var seq = Started();
        seq.Interject(RaceTutorialScript.PitStop());
        int frames = 0;
        while (frames < 2000 && seq.Current != null && seq.Current.id == "pitstop") { seq.Tick(OnAuto()); frames++; }
        Assert.AreEqual(RaceTutorialScript.PitPromptSeconds / Dt, frames, 2f);
    }

    // The prompt goes up on the run in to the pit entry with pit road open, far enough out to be read before the car
    // decides on its stop; the stop is booked for the player just before that, and never once it is too late.
    [Test]
    public void ThePitCallWaitsForTheRunInToAnOpenPitRoad()
    {
        const float decide = 350f, window = 25f, open = 5000f;
        float lead = decide + TutorialPitCall.PromptLeadM;
        Assert.IsTrue(TutorialPitCall.ShouldPrompt(true, true, lead - 1f, open, decide, window));
        Assert.IsTrue(TutorialPitCall.ShouldPrompt(true, true, decide + 1f, open, decide, window));
        Assert.IsFalse(TutorialPitCall.ShouldPrompt(false, true, lead - 1f, open, decide, window), "Prompted under green.");
        Assert.IsFalse(TutorialPitCall.ShouldPrompt(true, false, lead - 1f, open, decide, window), "Prompted with pit road shut.");
        Assert.IsFalse(TutorialPitCall.ShouldPrompt(true, true, lead + 1f, open, decide, window), "Prompted too far out.");
        Assert.IsFalse(TutorialPitCall.ShouldPrompt(true, true, window - 1f, open, decide, window), "Prompted at the entry.");
        Assert.IsFalse(TutorialPitCall.ShouldPrompt(true, true, 500f, 400f, decide, window), "Prompted for a car that gets there after pit road shuts.");

        Assert.IsFalse(TutorialPitCall.MustBook(lead - 1f, decide, window), "Booked before the player had a chance.");
        Assert.IsTrue(TutorialPitCall.MustBook(decide + TutorialPitCall.BookMarginM - 1f, decide, window));
        Assert.IsTrue(TutorialPitCall.MustBook(decide - 100f, decide, window));
        Assert.IsFalse(TutorialPitCall.MustBook(window - 1f, decide, window), "Booked too late to make the entry.");
        Assert.Greater(TutorialPitCall.PromptLeadM, TutorialPitCall.BookMarginM * 5f, "No time to read the prompt.");
    }

    // The shipped script, walked by a player who does what it asks: on Auto out of the box, the wheel taken when asked,
    // and the field closing up for the start once the pace-lap lessons are done. Returns the ids of the steps that came
    // up, in order.
    static List<string> Walk(out RaceTutorialSequence seq)
    {
        var steps = RaceTutorialScript.Default();
        var ids = new HashSet<string>();
        foreach (var s in steps)
        {
            Assert.IsTrue(ids.Add(s.id), $"Two tutorial steps are called '{s.id}'.");
            if (!s.silent) Assert.IsNotEmpty(s.text, $"Step '{s.id}' has no text.");
            if (s.check == TutorialCheck.Press)
                Assert.IsTrue(!string.IsNullOrEmpty(s.pressKey) || s.pressPad != PadButton.None,
                              $"Step '{s.id}' waits for a press of nothing.");
        }

        seq = new RaceTutorialSequence(steps);
        var walked = new List<string>();
        bool auto = false, closingUp = false, green = false;   // handed over in the box with Auto off
        for (int frame = 0; frame < 20000 && !seq.Finished; frame++)
        {
            var step = seq.Current;
            var input = new RaceTutorialInput { dt = Dt, inTurnTwo = true, eventsOver = true };
            if (step != null)
            {
                if (walked.Count == 0 || walked[walked.Count - 1] != step.id) walked.Add(step.id);
                input.throttle = step.check == TutorialCheck.HoldThrottle ? 1f : 0f;
                input.brake = step.check == TutorialCheck.Brake ? 1f : 0f;
                input.steer = step.check == TutorialCheck.Steer ? -1f : 0f;
                input.steerRaw = step.check == TutorialCheck.LanePick ? 1f : 0f;
                input.pressed = step.check == TutorialCheck.Press;
                input.confirmed = step.check == TutorialCheck.Confirm;
                if (step.check == TutorialCheck.AutoOn) auto = true;
                if (step.check == TutorialCheck.AutoOff) auto = false;
            }
            // The pace car gets round to the close-up once the lessons are over, and the green follows the hand-back.
            input.inPlace = walked.Contains("follow");
            if (walked.Contains("handback") && auto) green = closingUp = true;
            input.closingUp = closingUp;
            input.green = green;
            input.auto = auto;
            input.driving = !auto;
            seq.Tick(input);
        }
        return walked;
    }

    // The pace lap says nothing, but still holds the green-flag prompts back until the green.
    [Test]
    public void ThePaceLapIsASilentWaitForTheGreen()
    {
        var formation = RaceTutorialScript.Default().Find(s => s.id == "formation");
        Assert.IsNotNull(formation);
        Assert.IsTrue(formation.silent, "The pace lap puts a prompt on screen.");

        var seq = new RaceTutorialSequence(new List<TutorialStep>
        {
            new TutorialStep { id = "wait", check = TutorialCheck.Green, silent = true },
            new TutorialStep { id = "go", check = TutorialCheck.Seconds, amount = 1f },
        });
        for (int i = 0; i < 20; i++) seq.Tick(new RaceTutorialInput { dt = Dt });
        Assert.AreEqual(0, seq.Index, "The silent step let the script on before the green.");
        Assert.IsNull(seq.Current, "The silent step is on screen.");

        seq.Tick(new RaceTutorialInput { dt = Dt, green = true });
        Assert.AreEqual(1, seq.Index);
    }

    // A prompt that asks for an action stops the race until the player starts on it: the first press of a held
    // control lets it go (the hold is then counted on a running clock), anything else waits for the step to be done.
    [Test]
    public void APausingHoldStepFreezesUntilTheFirstPress()
    {
        var seq = new RaceTutorialSequence(new List<TutorialStep>
        {
            new TutorialStep { id = "gas", check = TutorialCheck.HoldThrottle, amount = 1f, pauses = true },
        });
        seq.Tick(new RaceTutorialInput { dt = 0f, driving = true });
        Assert.IsTrue(seq.Frozen, "The race runs on under the prompt.");

        // Frozen: the clock arrives as 0. The first press lets it go, but a press at a stopped clock holds nothing.
        seq.Tick(new RaceTutorialInput { dt = 0f, driving = true, throttle = 1f });
        Assert.IsFalse(seq.Frozen, "The press did not let the race go.");
        Assert.AreEqual(0, seq.Index, "The hold counted at a stopped clock.");

        for (int i = 0; i < 11; i++) seq.Tick(new RaceTutorialInput { dt = Dt, driving = true, throttle = 1f });
        Assert.IsTrue(seq.Finished);
    }

    // A car still being handed over (no wheel yet) must not leave the player pressing at a race that never restarts.
    [Test]
    public void APressWithoutTheWheelStillLetsTheRaceGo()
    {
        var seq = new RaceTutorialSequence(new List<TutorialStep>
        {
            new TutorialStep { id = "gas", check = TutorialCheck.HoldThrottle, amount = 1f, pauses = true },
        });
        seq.Tick(new RaceTutorialInput { dt = 0f });
        Assert.IsTrue(seq.Frozen);
        seq.Tick(new RaceTutorialInput { dt = 0f, throttle = 1f });
        Assert.IsFalse(seq.Frozen);
    }

    [Test]
    public void APausingTakeOverStepFreezesUntilItIsDone()
    {
        var seq = new RaceTutorialSequence(new List<TutorialStep>
        {
            new TutorialStep { id = "wheel", check = TutorialCheck.AutoOff, pauses = true },
            new TutorialStep { id = "read", check = TutorialCheck.Seconds, amount = 1f },
        });
        for (int i = 0; i < 5; i++) seq.Tick(new RaceTutorialInput { dt = 0f, auto = true });
        Assert.IsTrue(seq.Frozen);
        seq.Tick(new RaceTutorialInput { dt = 0f, driving = true });
        Assert.IsFalse(seq.Frozen, "Taking the wheel did not let the race go.");

        // The next step does not stop the race: there is nothing to do but read it.
        for (int i = 0; i < 9; i++) seq.Tick(new RaceTutorialInput { dt = Dt, driving = true });
        Assert.AreEqual("read", seq.Current?.id);
        Assert.IsFalse(seq.Frozen);
    }

    // Every prompt in the script that asks for something the player does stops the race; the ones that only want
    // reading, or wait on the race itself, do not.
    [Test]
    public void EveryActionPromptStopsTheRace()
    {
        var steps = RaceTutorialScript.Default();
        steps.Add(RaceTutorialScript.PitStop());
        steps.Add(RaceTutorialScript.Replay());
        foreach (var s in steps)
        {
            if (s.speaker != null || s.silent) { Assert.IsFalse(s.pauses, $"'{s.id}' is not a prompt but stops the race."); continue; }
            bool action = s.check == TutorialCheck.HoldThrottle || s.check == TutorialCheck.Steer
                          || s.check == TutorialCheck.Brake || s.check == TutorialCheck.LanePick
                          || s.check == TutorialCheck.Press || s.check == TutorialCheck.AutoOff
                          || s.check == TutorialCheck.PitBooked || s.check == TutorialCheck.BroadcastOn
                          || (s.check == TutorialCheck.AutoOn && s.keyLabel != null);
            Assert.AreEqual(action, s.pauses, action ? $"'{s.id}' asks for an action without stopping the race."
                                                     : $"'{s.id}' stops the race with nothing to do.");
        }
    }

    // "Pause any time" and "that's the basics" close the lesson, so they wait for the wreck and the caution's pit stop
    // rather than telling the player they are done before it.
    [Test]
    public void TheClosingLinesWaitForTheWreckAndThePitStop()
    {
        var steps = RaceTutorialScript.Default();
        foreach (var id in new[] { "pause", "done" })
            Assert.IsTrue(steps.Find(s => s.id == id).afterRaceEvents, $"'{id}' comes up before the pit stop.");

        var seq = new RaceTutorialSequence(new List<TutorialStep>
        {
            new TutorialStep { id = "done", check = TutorialCheck.Seconds, amount = 1f, afterRaceEvents = true },
        });
        for (int i = 0; i < 50; i++) seq.Tick(new RaceTutorialInput { dt = Dt, green = true });
        Assert.IsNull(seq.Current, "The closing line is up with the pit stop still to come.");
        Assert.AreEqual(0, seq.Index);

        seq.Tick(new RaceTutorialInput { dt = Dt, eventsOver = true });
        for (int i = 0; i < 20; i++) seq.Tick(new RaceTutorialInput { dt = Dt });
        Assert.IsTrue(seq.Finished, "The closing line never came once the pit stop was done.");
    }
}
