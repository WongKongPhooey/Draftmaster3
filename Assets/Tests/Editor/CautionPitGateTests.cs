using Draftmaster.Sim;
using NUnit.Framework;

// Who may pit around a full-course caution (CautionPitGate, run by PitStopController): a damaged car comes in at the
// first pits-open pass it can make, stops once under the caution, and nobody pits from the green being signalled until
// they are over the restart line. Engine-free: also runs in Tools/HeadlessTests.
public class CautionPitGateTests
{
    const float Lap = 4000f;
    const float Open = float.MaxValue;   // PitRoadOpenMetresLeft under green

    // Drive the gate along the lap from `from` to `to` (metres, `to` may run past Lap) in 10 m steps.
    static void Run(CautionPitGate gate, float from, float to, bool caution, bool signalled)
    {
        for (float d = from; d <= to; d += 10f)
            gate.Step(caution, signalled, true, d % Lap, Lap);
    }

    [Test]
    public void UnderGreen_NothingIsHeldBack()
    {
        var gate = new CautionPitGate();
        Run(gate, 0f, 2000f, caution: false, signalled: false);
        Assert.IsTrue(gate.MayPit(false, true, 300f, Open));
    }

    [Test]
    public void UnderCaution_ADamagedCarMayComeInOnlyWithPitRoadOpen_AndOnAPassItMakesBeforeItShuts()
    {
        var gate = new CautionPitGate();
        Run(gate, 0f, 500f, caution: true, signalled: false);
        Assert.IsFalse(gate.MayPit(true, false, 300f, 0f), "pit road closed while the safety car picks up the leader");
        Assert.IsTrue(gate.MayPit(true, true, 300f, 1500f), "open, and it is at the entry well before it shuts");
        Assert.IsFalse(gate.MayPit(true, true, 300f, 200f), "it would reach the entry after pit road has shut");
    }

    [Test]
    public void ACarThatHasStoppedUnderTheCaution_DoesNotComeInAgainUntilAfterTheRestart()
    {
        var gate = new CautionPitGate();
        Run(gate, 0f, 500f, caution: true, signalled: false);
        gate.CommittedToStop(true);
        Assert.IsTrue(gate.StopMadeThisCaution);
        // Back out, round to the entry again with pit road still open: no second stop.
        Run(gate, 500f, 4500f, caution: true, signalled: false);
        Assert.IsFalse(gate.MayPit(true, true, 300f, 2000f));

        // The green is signalled, the field comes round and goes green at the line; over it, the restart has been run.
        Run(gate, 500f, 3990f, caution: true, signalled: true);
        Assert.IsFalse(gate.MayPit(false, true, 300f, Open), "green waved, not over the restart line yet");
        Run(gate, 3990f, 4100f, caution: false, signalled: false);
        Assert.IsFalse(gate.StopMadeThisCaution);
        Assert.IsTrue(gate.MayPit(false, true, 300f, Open), "racing again after the restart");

        // The next caution is a new one: it may stop under that.
        Run(gate, 100f, 600f, caution: true, signalled: false);
        Assert.IsTrue(gate.MayPit(true, true, 300f, 2000f));
    }

    [Test]
    public void AStopCommittedUnderGreen_DoesNotCountAsTheCautionStop()
    {
        var gate = new CautionPitGate();
        gate.CommittedToStop(false);
        Run(gate, 0f, 500f, caution: true, signalled: false);
        Assert.IsTrue(gate.MayPit(true, true, 300f, 2000f));
    }

    [Test]
    public void OnceTheGreenIsSignalled_NobodyPits_UntilOverTheRestartLine()
    {
        var gate = new CautionPitGate();
        Run(gate, 1000f, 2000f, caution: true, signalled: false);
        Assert.IsFalse(gate.RestartLapHold);

        // "Green next time by": held, and a car already on its way in turns it down.
        gate.Step(true, true, true, 2010f, Lap);
        Assert.IsTrue(gate.RestartLapHold);
        Assert.IsTrue(gate.AbortRunIn);
        Assert.IsFalse(gate.MayPit(true, true, 300f, Open));

        // A car at the back of the train: the green waves at the front while it is still short of the pit entry
        // (3700 m) - pit road is open under green, but not to it on this lap.
        Run(gate, 2020f, 3500f, caution: true, signalled: true);
        Run(gate, 3500f, 3800f, caution: false, signalled: false);
        Assert.IsFalse(gate.MayPit(false, true, 300f, Open), "past the pit entry after the green: still the green lap");

        // Over the line: free to stop on the next pass of the entry.
        Run(gate, 3800f, 4200f, caution: false, signalled: false);
        Assert.IsFalse(gate.RestartLapHold);
        Assert.IsTrue(gate.MayPit(false, true, 300f, Open));
    }

    [Test]
    public void TheLeader_IsFreeOnceItTakesTheGreenAtTheLine()
    {
        var gate = new CautionPitGate();
        Run(gate, 1000f, 3990f, caution: true, signalled: true);
        Assert.IsTrue(gate.RestartLapHold);
        gate.Step(false, false, true, 5f, Lap);   // the green waves as the leader reaches the line
        Assert.IsFalse(gate.RestartLapHold);
    }

    [Test]
    public void OnPitRoad_TheLapDistanceIsNotWatched()
    {
        var gate = new CautionPitGate();
        gate.Step(true, true, true, 3990f, Lap);
        gate.Step(true, true, false, 10f, Lap);   // on pit road, wherever its lap distance says
        gate.Step(true, true, true, 20f, Lap);    // back out: no crossing seen
        Assert.IsTrue(gate.RestartLapHold);
    }

    [Test]
    public void CrossedLine_OnlyForwardsOverTheLine()
    {
        Assert.IsTrue(CautionPitGate.CrossedLine(3995f, 3f, Lap));
        Assert.IsFalse(CautionPitGate.CrossedLine(100f, 110f, Lap));
        Assert.IsFalse(CautionPitGate.CrossedLine(110f, 100f, Lap), "a step back is not a lap");
        Assert.IsFalse(CautionPitGate.CrossedLine(3995f, 3f, 0f));
    }

    [Test]
    public void AStopCalledOffBeforeTurningIn_IsNotCountedAgainstTheCaution()
    {
        var gate = new CautionPitGate();
        Run(gate, 0f, 500f, caution: true, signalled: false);
        gate.CommittedToStop(true);
        Assert.IsFalse(gate.MayPit(true, true, 300f, 1500f), "committed: that is its stop for this caution");
        gate.StopCalledOff();
        Assert.IsFalse(gate.StopMadeThisCaution);
        Assert.IsTrue(gate.MayPit(true, true, 300f, 1500f), "called off before pit road: it may still come in");
    }

    // ---- The player's PIT button (2026-12-30: IN on the button, pit road open, and the car drove by) ----

    [Test]
    public void AStopTheDriverCallsFor_IsMadeWithPitRoadOpen_EvenAfterOneAlready()
    {
        var gate = new CautionPitGate();
        Run(gate, 0f, 500f, caution: true, signalled: false);
        gate.CommittedToStop(true);
        Assert.IsFalse(gate.MayPit(true, true, 300f, 1500f), "nobody asked: one stop a caution");
        Assert.IsTrue(gate.MayPit(true, true, 300f, 1500f, called: true));
        Assert.IsFalse(gate.MayPit(true, false, 300f, 0f, called: true), "pit road shut: not even then");
        Assert.IsFalse(gate.MayPit(true, true, 300f, 200f, called: true), "shuts before it gets there");
        gate.Step(true, true, true, 510f, Lap);
        Assert.IsFalse(gate.MayPit(true, true, 300f, Open, called: true), "green signalled: not even then");
    }

    [Test]
    public void ANewCaution_LiftsTheHoldOfARestartThisCarNeverFinished()
    {
        var gate = new CautionPitGate();
        Run(gate, 1000f, 2000f, caution: true, signalled: true);
        Run(gate, 2010f, 2500f, caution: false, signalled: false);
        Assert.IsTrue(gate.RestartLapHold, "green, and not over the line yet");
        gate.Step(true, false, true, 2510f, Lap);
        Assert.IsFalse(gate.RestartLapHold);
        Assert.IsTrue(gate.MayPit(true, true, 300f, 1500f));
    }

    [Test]
    public void AfterAHumanHasDriven_TheGateStartsAfresh_ButAGreenStillSignalledHolds()
    {
        var gate = new CautionPitGate();
        Run(gate, 0f, 500f, caution: true, signalled: false);
        gate.CommittedToStop(true);
        Run(gate, 510f, 1000f, caution: true, signalled: true);

        gate.Forget();
        gate.Step(true, true, true, 1500f, Lap);
        Assert.IsTrue(gate.RestartLapHold, "taken back on the same green-flag lap");

        gate.Forget();   // the human drives the restart; Auto has the car again laps later
        gate.Step(false, false, true, 1500f, Lap);
        Assert.IsFalse(gate.RestartLapHold);
        Assert.IsFalse(gate.StopMadeThisCaution);
        Assert.IsTrue(gate.MayPit(false, true, 300f, Open));
    }

    // ---- A damaged car never takes the restart ----

    [Test]
    public void ADamagedCar_HitAgainAfterItsStop_ComesInAgain()
    {
        // Texas, 2026-12-07: twelve cars hit again after their stop restarted bent, kept out by their one stop.
        var gate = new CautionPitGate();
        Run(gate, 0f, 500f, caution: true, signalled: false);
        gate.CommittedToStop(true);
        Assert.IsFalse(gate.MayPit(true, true, 300f, 2000f, damaged: false, leaderPickedUp: true));
        Assert.IsTrue(gate.MayPit(true, true, 300f, 2000f, damaged: true, leaderPickedUp: true));
    }

    [Test]
    public void ADamagedCar_ComesInWithPitRoadShut_ButNotBeforeTheSafetyCarHasTheLeader()
    {
        var gate = new CautionPitGate();
        Run(gate, 0f, 500f, caution: true, signalled: false);
        Assert.IsFalse(gate.MayPit(true, false, 300f, 0f, damaged: true, leaderPickedUp: false), "waits for pit road to open");
        Assert.IsTrue(gate.MayPit(true, true, 300f, 200f, damaged: true, leaderPickedUp: true), "shuts before it gets there");
        Assert.IsTrue(gate.MayPit(true, false, 300f, 0f, damaged: true, leaderPickedUp: true), "shut");
    }

    [Test]
    public void ADamagedCar_PitsOnTheGreenFlagLap_AndIsNotTurnedBackOnItsWayIn()
    {
        var gate = new CautionPitGate();
        Run(gate, 1000f, 2000f, caution: true, signalled: true);
        Assert.IsTrue(gate.RestartLapHold);
        Assert.IsTrue(gate.MayPit(true, false, 300f, 0f, damaged: true, leaderPickedUp: true));
        Assert.IsFalse(gate.AbortsRunIn(damaged: true));
        Assert.IsTrue(gate.AbortsRunIn(damaged: false), "everybody else turns it down");
        // The green waves at the front with this car still short of the pit entry: too late to turn off for it now.
        Run(gate, 2000f, 3500f, caution: false, signalled: false);
        Assert.IsFalse(gate.MayPit(false, true, 300f, Open, damaged: true));
        Assert.IsFalse(gate.AbortsRunIn(damaged: true), "already on its way in: it carries on");
        Assert.IsFalse(gate.MayPit(false, true, 300f, Open));
    }

    [Test]
    public void EntryBeforeLine_UntilTheEntryIsPassed()
    {
        // Entry 3700, line at the seam.
        Assert.IsTrue(CautionPitGate.EntryBeforeLine(1000f, 3700f, 0f, Lap));
        Assert.IsFalse(CautionPitGate.EntryBeforeLine(3800f, 3700f, 0f, Lap), "past the entry, the line comes first");
        // Line part-way round the lap (Daytona): entry 1970, line 2350.
        Assert.IsTrue(CautionPitGate.EntryBeforeLine(3900f, 1970f, 2350f, Lap));
        Assert.IsFalse(CautionPitGate.EntryBeforeLine(2100f, 1970f, 2350f, Lap));
        Assert.IsFalse(CautionPitGate.EntryBeforeLine(0f, 100f, 200f, 0f), "no lap");
    }
}
