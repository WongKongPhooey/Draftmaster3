using Draftmaster.Sim;
using NUnit.Framework;

// Closing on the bumper ahead for a bump draft (Draftmaster.Sim.BumpDraft). Engine-free: also runs headless.
public class BumpDraftTests
{
    const float FarDecel = 1.2f;       // AIRacingBehaviour.packCloseDecel
    const float DamageMps = 3f;        // VehicleCollision.damageMinSpeed

    [Test]
    public void ACarArrivingOnARunIsBrakedToASafeBumpByTheTimeTheBumpersMeet()
    {
        // The two that wrecked: 3.7 m/s quicker, seconds off the bumper.
        float air = 9f, closing = 3.7f;
        const float dt = 0.02f;
        while (air > 0f && closing > 0f)
        {
            closing -= BumpDraft.CheckDecel(closing, air) * dt;
            air -= closing * dt;
        }
        Assert.Less(closing, 2f);
        Assert.AreEqual(0f, BumpDraft.CheckDecel(1.4f, 0.5f), "An ordinary bump draft is left alone.");
        Assert.AreEqual(0f, BumpDraft.CheckDecel(2.5f, 12f), "Far enough back that a lift will do.");
        Assert.LessOrEqual(BumpDraft.CheckDecel(12f, 1f), BumpDraft.MaxCheckDecel);
    }

    [Test]
    public void TheThirdCarInLineDropsBackOffThePairAndStaysOff()
    {
        Assert.AreEqual(2, BumpDraft.MaxPushCars, "Two to a train.");
        const float dt = 0.02f, wanted = 3.5f, tow = 0.3f;   // m/s² the tow of the two ahead still pulls it along at, off the throttle
        float air = 0f, closing = 0.5f, t = 0f;
        for (; t < 12f; t += dt)
        {
            closing += (tow - BumpDraft.ThirdCarDecel(closing, air, wanted)) * dt;
            air -= closing * dt;
        }
        Assert.Greater(air, 1.2f, "Still on the bumper.");
        Assert.Greater(closing, -0.5f);
        Assert.AreEqual(0f, BumpDraft.ThirdCarDecel(0f, wanted, wanted), "At its gap it is left alone.");
        Assert.LessOrEqual(BumpDraft.ThirdCarDecel(5f, 0f, wanted), BumpDraft.MaxThirdDecel, "A dab, not a stab.");
    }

    [Test]
    public void ANosePastTheBumperAheadIsBrakedBackOutOfIt()
    {
        float air = -1.2f, closing = 0f, t = 0f;
        const float dt = 0.02f;
        for (; air < -BumpDraft.WedgedM && t < 10f; t += dt)
        {
            closing -= BumpDraft.CheckDecel(closing, air) * dt;
            air -= closing * dt;
        }
        Assert.Less(t, 2.5f);
        Assert.Greater(closing, -1.2f, "Eased out, not stood on the brakes in front of the car behind.");
        Assert.AreEqual(0f, BumpDraft.CheckDecel(0.3f, -BumpDraft.ContactOverlapM), "Leaning on it is left alone.");
    }

    [Test]
    public void TheBumpersMeetFarUnderDamageSpeed()
    {
        Assert.Less(BumpDraft.ClosingMps(BumpDraft.ContactOverlapM, 0f, FarDecel), DamageMps * 0.25f);
        Assert.Less(BumpDraft.ClosingMps(2f, 2f, FarDecel), DamageMps * 0.5f);
    }

    [Test]
    public void ACarStillClosesUpFromFurtherBack_AndNotAtAllInsideItsGap()
    {
        Assert.Greater(BumpDraft.ClosingMps(20f, 21f, FarDecel), 3f);
        Assert.AreEqual(0f, BumpDraft.ClosingMps(0f, 1.4f, FarDecel));
        Assert.AreEqual(0f, BumpDraft.ClosingMps(-1f, 0.4f, FarDecel));
        float last = 0f;
        for (float room = 1f; room <= 80f; room += 1f)
        {
            float v = BumpDraft.ClosingMps(room, room, FarDecel);
            Assert.GreaterOrEqual(v, last, $"slower with more room, at {room} m");
            last = v;
        }
    }

    [Test]
    public void AggressiveDriversLeaveTheBumperAloneForLess()
    {
        Assert.Less(BumpDraft.PhaseSeconds(false, 0.9f, 0.5f), BumpDraft.PhaseSeconds(false, 0.1f, 0.5f));
        Assert.Greater(BumpDraft.PhaseSeconds(false, 1f, 0f), 1f);
        Assert.AreEqual(BumpDraft.ShoveSeconds, BumpDraft.PhaseSeconds(true, 0.3f, 0.5f), 1e-4f);
    }

    // A push goes wrong now and then: more for a hard charger, more on the run-in, and most do no harm.
    [Test]
    public void AnAggressiveDriverOverdoesItMoreAndTheRunInDoublesIt()
    {
        Assert.Greater(BumpDraft.OverdoneShare(1f, 0f), 2f * BumpDraft.OverdoneShare(0f, 0f));
        Assert.AreEqual(2f * BumpDraft.OverdoneShare(0.5f, 0f), BumpDraft.OverdoneShare(0.5f, 1f), 1e-5f);
        Assert.Less(BumpDraft.OverdoneShare(1f, 1f), 0.1f);
    }

    [Test]
    public void OffSquareHooksMoreOftenAndTurnsTheNoseAwayFromThePush()
    {
        Assert.Greater(BumpDraft.HookShare(0.8f), BumpDraft.HookShare(0f));
        Assert.AreEqual(BumpDraft.HookShare(0.8f), BumpDraft.HookShare(-0.8f), 1e-6f);
        Assert.Less(BumpDraft.HookYaw(0.5f), 0f, "pushed on the left of the bumper: nose to the right");
        Assert.Greater(BumpDraft.HookYaw(-0.5f), 0f);
    }

    // The pair ahead closes up to push and drops back again: the third car's place does not move, so neither does anybody's
    // behind it.
    [Test]
    public void ThePairAheadClosingUpMovesNobodyBehindIt()
    {
        const float each = BumpDraft.LineGap;
        Assert.AreEqual(each, BumpDraft.LineHold(1, each, each), 1e-4f);
        Assert.AreEqual(2f * each, BumpDraft.LineHold(2, each, each), 1e-4f, "to the car being pushed, whatever the pusher does");
        // The pusher itself: on the bumper of the next car, and that much nearer the one beyond.
        float shove = BumpDraft.LineHold(2, 5f, each);
        Assert.AreEqual(5f + each, shove, 1e-4f, "or its place in the line would hold it off the bumper");
        Assert.AreEqual(BumpDraft.LineHold(BumpDraft.LineCarsWatched, each, each), BumpDraft.LineHold(9, each, each), 1e-4f);
    }

    [Test]
    public void ALineIsRoomierThanATouchAndTighterOnTheRunIn()
    {
        Assert.Greater(BumpDraft.LineGap, BumpDraft.PushRoomGap, "or no car in a line could ever be pushed");
        Assert.Greater(BumpDraft.RunInLineGap, BumpDraft.PushRoomGap);
        Assert.Less(BumpDraft.RunInLineGap, BumpDraft.LineGap);
    }
}
