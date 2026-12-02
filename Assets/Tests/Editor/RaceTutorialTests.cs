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
        // Only the talk in the box holds the car: the welcome and the Lanes / Manual question. Anything after it
        // that held the hand-over back would leave the player sat in the box for good.
        for (int i = 2; i < steps.Count; i++)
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

    // The second thing the crew chief does is ask how the player wants to drive: Lanes or Manual, each explained,
    // before the car is handed over.
    [Test]
    public void TheFirstQuestionIsLanesOrManual()
    {
        var steps = RaceTutorialScript.Default();
        var ask = steps[1];
        Assert.AreEqual(TutorialCheck.Choose, ask.check, "The step after the welcome is not a question.");
        Assert.AreEqual("headset", ask.speaker);
        Assert.IsTrue(ask.holdsStart, "The car is handed over before the player has chosen how to drive.");
        Assert.AreEqual(2, ask.choices.Length);
        Assert.AreEqual(RaceTutorialScript.Lanes, ask.choices[0].id);
        Assert.AreEqual(RaceTutorialScript.Manual, ask.choices[1].id);
        foreach (var c in ask.choices)
        {
            Assert.IsNotEmpty(c.label);
            Assert.IsNotEmpty(c.text, $"'{c.label}' is offered without saying what it means.");
        }
    }

    // Each answer gets its own lesson and never sees the other's.
    [TestCase(0, RaceTutorialScript.Lanes)]
    [TestCase(1, RaceTutorialScript.Manual)]
    public void EachAnswerOnlyGetsItsOwnSteps(int answer, string id)
    {
        var walked = Walk(answer, out var seq);
        Assert.IsTrue(seq.Finished, $"The {id} tutorial stalled on '{(seq.Finished ? "" : seq.Steps[seq.Index].id)}'.");
        Assert.AreEqual(id, seq.Choice);
        foreach (var step in seq.Steps)
        {
            if (step.onlyFor == null) CollectionAssert.Contains(walked, step.id, $"Everyone's step '{step.id}' was skipped.");
            else if (step.onlyFor == id) CollectionAssert.Contains(walked, step.id, $"{id} missed its step '{step.id}'.");
            else CollectionAssert.DoesNotContain(walked, step.id, $"{id} was shown the other answer's '{step.id}'.");
        }
        if (id == RaceTutorialScript.Lanes) CollectionAssert.Contains(walked, "lanepick");
        else CollectionAssert.Contains(walked, "brake");
    }

    [Test]
    public void NoAnswerNoProgress()
    {
        var seq = new RaceTutorialSequence(RaceTutorialScript.Default());
        var press = Driving(); press.confirmed = true;
        for (int i = 0; i < 100; i++) seq.Tick(press);   // reads the welcome, then sits on the question
        Assert.AreEqual("drivestyle", seq.Current?.id, "The question went by without an answer.");
        Assert.IsNull(seq.Choice);
    }

    // Seen in play: on Lanes the car goes onto Auto almost as soon as it rolls out of the box (on the pace lap the lanes
    // take over anywhere off pit road), so a lesson that needs the player's own pedals or wheel after that would wait
    // for ever. Here the AI has the car from the moment the box talk ends.
    [Test]
    public void LanesTakingTheCarStraightOutOfTheBoxDoesNotStall()
    {
        var seq = new RaceTutorialSequence(RaceTutorialScript.Default());
        bool auto = false;
        for (int frame = 0; frame < 20000 && !seq.Finished; frame++)
        {
            var step = seq.Current;
            var input = Driving();
            input.green = true;
            if (step != null)
            {
                if (!step.holdsStart) auto = true;   // the lanes have it
                input.confirmed = step.check == TutorialCheck.Confirm;
                input.picked = step.check == TutorialCheck.Choose;
                input.chosen = 0;
                input.pressed = step.check == TutorialCheck.Press;
                input.steerRaw = step.check == TutorialCheck.LanePick ? -1f : 0f;
                if (step.id == "lanetakeover") auto = false;
                if (step.id == "lanegiveback") auto = true;
            }
            input.auto = auto;
            input.driving = !auto;
            seq.Tick(input);
        }
        Assert.IsTrue(seq.Finished, seq.Finished ? "" : $"Lanes stalled on '{seq.Steps[seq.Index].id}'.");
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

    // The shipped script, walked by a player who does what it asks, answering the question with `answer`.
    // Returns the ids of the steps that came up, in order.
    static List<string> Walk(int answer, out RaceTutorialSequence seq)
    {
        var steps = RaceTutorialScript.Default();
        var ids = new HashSet<string>();
        foreach (var s in steps)
        {
            Assert.IsTrue(ids.Add(s.id), $"Two tutorial steps are called '{s.id}'.");
            Assert.IsNotEmpty(s.text, $"Step '{s.id}' has no text.");
            if (s.check == TutorialCheck.Press)
                Assert.IsTrue(!string.IsNullOrEmpty(s.pressKey) || s.pressPad != PadButton.None,
                              $"Step '{s.id}' waits for a press of nothing.");
        }

        seq = new RaceTutorialSequence(steps);
        var walked = new List<string>();
        bool auto = false;
        for (int frame = 0; frame < 20000 && !seq.Finished; frame++)
        {
            var step = seq.Current;
            var input = Driving();
            input.green = true;
            if (step != null)
            {
                if (walked.Count == 0 || walked[walked.Count - 1] != step.id) walked.Add(step.id);
                input.throttle = step.check == TutorialCheck.HoldThrottle ? 1f : 0f;
                input.brake = step.check == TutorialCheck.Brake ? 1f : 0f;
                input.steer = step.check == TutorialCheck.Steer ? -1f : 0f;
                input.steerRaw = step.check == TutorialCheck.LanePick ? 1f : 0f;
                input.pressed = step.check == TutorialCheck.Press;
                input.confirmed = step.check == TutorialCheck.Confirm;
                input.picked = step.check == TutorialCheck.Choose;
                input.chosen = answer;
                if (step.check == TutorialCheck.AutoOn) auto = true;
                if (step.check == TutorialCheck.AutoOff) auto = false;
            }
            input.auto = auto;
            input.driving = !auto;
            seq.Tick(input);
        }
        return walked;
    }
}
