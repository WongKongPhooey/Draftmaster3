using Draftmaster.Sim;
using NUnit.Framework;

// SINGLE RACE > RACE SETTINGS difficulty (RaceDifficultyRules): 50-100% in 5% steps, 100% the field as it is, and every
// lever easing off together going down - never past the career's lowest AI STRENGTH for pace.
public class RaceDifficultyRulesTests
{
    [Test]
    public void FullDifficultyChangesNothing()
    {
        Assert.AreEqual(100, RaceDifficultyRules.Default);
        Assert.AreEqual(1f, RaceDifficultyRules.PaceScale(100), 1e-6f);
        Assert.AreEqual(1f, RaceDifficultyRules.AggressionScale(100), 1e-6f);
        Assert.AreEqual(1f, RaceDifficultyRules.MistakeScale(100), 1e-6f);
        Assert.AreEqual(1f, RaceDifficultyRules.PowerScale(100), 1e-6f);
        Assert.AreEqual(0f, RaceDifficultyRules.YieldToPlayer(100), 1e-6f);
        Assert.AreEqual(1f, RaceDifficultyRules.Fill(100), 1e-6f);
    }

    [Test]
    public void TheBottomMatchesTheCareersSlowestField()
    {
        // OPTIONS > AI STRENGTH at its lowest, 80%, is x0.80 grip and power (AIDifficultyRules.StrengthScale).
        Assert.AreEqual(0.80f, RaceDifficultyRules.PaceScale(RaceDifficultyRules.Min), 1e-6f,
                        "50% should be as slow as the career's slowest field.");
        Assert.Less(RaceDifficultyRules.AggressionScale(50), 1f);
        Assert.Greater(RaceDifficultyRules.MistakeScale(50), 1f);
        Assert.AreEqual(0f, RaceDifficultyRules.Fill(50), 1e-6f);
    }

    [Test]
    public void EveryLeverEasesOffStepByStep()
    {
        for (int p = RaceDifficultyRules.Min; p < RaceDifficultyRules.Max; p += RaceDifficultyRules.Step)
        {
            int q = p + RaceDifficultyRules.Step;
            Assert.Less(RaceDifficultyRules.PaceScale(p), RaceDifficultyRules.PaceScale(q), $"pace {p} vs {q}");
            Assert.Less(RaceDifficultyRules.PowerScale(p), RaceDifficultyRules.PowerScale(q), $"engine {p} vs {q}");
            Assert.GreaterOrEqual(RaceDifficultyRules.YieldToPlayer(p), RaceDifficultyRules.YieldToPlayer(q), $"giving way {p} vs {q}");
            Assert.Less(RaceDifficultyRules.AggressionScale(p), RaceDifficultyRules.AggressionScale(q), $"aggression {p} vs {q}");
            Assert.Greater(RaceDifficultyRules.MistakeScale(p), RaceDifficultyRules.MistakeScale(q), $"mistakes {p} vs {q}");
        }
    }

    [Test]
    public void StepsStopAtTheEndsAndOddValuesClamp()
    {
        Assert.AreEqual(95, RaceDifficultyRules.StepBy(100, -1));
        Assert.AreEqual(100, RaceDifficultyRules.StepBy(100, +1));
        Assert.AreEqual(50, RaceDifficultyRules.StepBy(50, -1));
        Assert.AreEqual(55, RaceDifficultyRules.StepBy(50, +3), "a step is a step, whatever the sign's size");
        Assert.AreEqual(50, RaceDifficultyRules.Clamp(10));
        Assert.AreEqual(100, RaceDifficultyRules.Clamp(140));
        Assert.AreEqual("85%", RaceDifficultyRules.Format(85));
    }

    [Test]
    public void EveryValueHasADescription()
    {
        for (int p = RaceDifficultyRules.Min; p <= RaceDifficultyRules.Max; p += RaceDifficultyRules.Step)
            Assert.IsFalse(string.IsNullOrEmpty(RaceDifficultyRules.Describe(p)), p.ToString());
        Assert.AreNotEqual(RaceDifficultyRules.Describe(100), RaceDifficultyRules.Describe(50));
    }
}
