using Draftmaster.Sim;
using NUnit.Framework;

// Closing on the bumper ahead for a bump draft (Draftmaster.Sim.BumpDraft). Engine-free: also runs headless.
public class BumpDraftTests
{
    const float FarDecel = 1.2f;       // AIRacingBehaviour.packCloseDecel
    const float DamageMps = 3f;        // VehicleCollision.damageMinSpeed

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
}
