using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using static ProbablyStolen.DigitalStorage.Common.Tests.Storage.Fluids.Fluids;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Storage.Fluids;

[TestFixture]
public sealed class FluidRuleMatcherTests
{
    [Test]
    public void FromSample_SixAndSevenLiquidsEachMakeTheirOwnRecipe()
    {
        var six = FluidRuleSlot.FromSample(0, Liquids(6, 100), "A");
        var seven = FluidRuleSlot.FromSample(1, Liquids(7, 100), "B");

        Assert.That(six.Conditions, Has.Count.EqualTo(6));
        Assert.That(six.Conditions.All(condition => condition.Kind == FluidConditionKind.Contains), Is.True);
        Assert.That(FluidRuleMatcher.Accepts(six, Liquids(6, 3)), Is.True);
        Assert.That(FluidRuleMatcher.Accepts(six, Liquids(7, 3)), Is.False);
        Assert.That(FluidRuleMatcher.Accepts(seven, Liquids(6, 3)), Is.False);
        Assert.That(FluidRuleMatcher.Accepts(seven, Liquids(7, 3)), Is.True);
    }

    [Test]
    public void Match_ReportsExtraAndMissingLiquids()
    {
        var slot = FluidRuleSlot.FromSample(0, Mix((Water, 9), (Mineral, 1)), "Mineral water");

        var extra = FluidRuleMatcher.Match(Mix((Water, 9), (Mineral, 1), (Salt, 1)), slot);
        var missing = FluidRuleMatcher.Match(Mix((Water, 9)), slot);

        Assert.That(extra.Accepted, Is.False);
        Assert.That(extra.ExtraComponents, Is.EqualTo(new[] { Salt }));
        Assert.That(missing.MissingComponents, Is.EqualTo(new[] { Mineral }));
        Assert.That(FluidRuleMatcher.Match(FluidMixture.Empty, slot).IsEmptyBatch, Is.True);
    }

    [Test]
    public void Match_UpperAndLowerBoundsOnOneLiquid()
    {
        var wine = FluidRuleSlot.FromSample(0, Mix((Water, 95), (Alcohol, 5)), "Wine");
        var slot = wine.WithRecipe(wine.BaseRecipe, new[]
        {
            new FluidCondition(Water, FluidConditionKind.Contains),
            new FluidCondition(Alcohol, FluidConditionKind.Above, 40_000),
            new FluidCondition(Alcohol, FluidConditionKind.Below, 60_000),
        });

        Assert.That(FluidRuleMatcher.Accepts(slot, Mix((Water, 95), (Alcohol, 5))), Is.True);
        Assert.That(FluidRuleMatcher.Accepts(slot, Mix((Water, 97), (Alcohol, 3))), Is.False);
        Assert.That(FluidRuleMatcher.Match(Mix((Water, 93), (Alcohol, 7)), slot).FailedConditions.Single().Kind,
            Is.EqualTo(FluidConditionKind.Below));
    }

    [Test]
    public void IsMetBy_ThresholdIsExclusiveAndExact()
    {
        var above = new FluidCondition(Alcohol, FluidConditionKind.Above, 50_000);
        var below = new FluidCondition(Alcohol, FluidConditionKind.Below, 50_000);

        Assert.That(above.IsMetBy(Mix((Water, 950), (Alcohol, 50))), Is.False);
        Assert.That(below.IsMetBy(Mix((Water, 950), (Alcohol, 50))), Is.False);
        Assert.That(above.IsMetBy(Mix((Water, 949_999), (Alcohol, 50_001))), Is.True);
        Assert.That(below.IsMetBy(Mix((Water, 950_001), (Alcohol, 49_999))), Is.True);
    }

    [Test]
    public void PartsPerMillionOf_ConvertsAReferenceBatch()
    {
        Assert.That(FluidCondition.PartsPerMillionOf(50_000, 1_000_000), Is.EqualTo(50_000));
        Assert.That(FluidCondition.PartsPerMillionOf(1, 3), Is.EqualTo(333_333));
        Assert.That(FluidCondition.PartsPerMillionOf(2, 3), Is.EqualTo(666_667));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => FluidCondition.PartsPerMillionOf(1, 0)));
    }

    [Test]
    public void Slot_RejectsConditionsOutsideTheRecipe()
    {
        Assert.Throws<ArgumentException>(new Action(() => new FluidRuleSlot(0, new[] { Water },
            new[] { new FluidCondition(Alcohol, FluidConditionKind.Contains) }, "A")));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => new FluidCondition(Water, FluidConditionKind.Above, 1_000_001)));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => new FluidCondition(Water, FluidConditionKind.Contains, 5)));
    }

    [Test]
    public void FromSample_DefaultsAutoNameToThreeLiquids()
    {
        Assert.That(FluidRuleSlot.FromSample(0, Liquids(6, 1), "A").AutoNameMax, Is.EqualTo(3));
        Assert.That(FluidRuleSlot.FromSample(0, Liquids(2, 1), "A").AutoNameMax, Is.EqualTo(2));
        Assert.That(FluidRuleSlot.FromSample(0, Liquids(2, 1), "A").AutoNameEnabled, Is.True);
    }

    [Test]
    public void Sample_KeepsUnknownLiquidIds()
    {
        var slot = FluidRuleSlot.FromSample(0, Mix((FluidKey.Of("future_liquid"), 1)), "A");

        Assert.That(slot.BaseRecipe.Single().LiquidId, Is.EqualTo("future_liquid"));
    }
}
