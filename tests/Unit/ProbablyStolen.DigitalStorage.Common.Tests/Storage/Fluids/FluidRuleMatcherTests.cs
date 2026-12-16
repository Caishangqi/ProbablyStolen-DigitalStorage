using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using static ProbablyStolen.DigitalStorage.Common.Tests.Storage.Fluids.Fluids;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Storage.Fluids;

[TestFixture]
public sealed class FluidRuleMatcherTests
{
    [Test]
    public void FromSample_AddsOnePresenceConditionPerLiquid()
    {
        var slot = FluidRuleSlot.FromSample(0, Liquids(6, 100), "A");

        Assert.That(slot.Conditions, Has.Count.EqualTo(6));
        Assert.That(slot.Conditions.All(condition => condition.Operator == PartitionOperator.Contains), Is.True);
        Assert.That(FluidRuleMatcher.Accepts(slot, Liquids(6, 3)), Is.True);
        Assert.That(FluidRuleMatcher.Accepts(slot, Liquids(7, 3)), Is.True, "A liquid no condition names is allowed.");
        Assert.That(FluidRuleMatcher.Accepts(slot, Liquids(5, 3)), Is.False, "Every named liquid must be present.");
    }

    [Test]
    public void ConditionsOnlyLimitTheLiquidsTheyName()
    {
        var slot = Slot(new FluidCondition(Water, PartitionOperator.Gt, 0));

        Assert.That(FluidRuleMatcher.Accepts(slot, Mix((Water, 9))), Is.True);
        Assert.That(FluidRuleMatcher.Accepts(slot, Mix((Water, 9), (Mineral, 1))), Is.True);
        Assert.That(FluidRuleMatcher.Accepts(slot, Mix((Mineral, 1))), Is.False);
    }

    [Test]
    public void ASlotWithoutConditionsTakesAnyLiquidButNotAnEmptyBatch()
    {
        var slot = Slot();

        Assert.That(slot.IsPartitioned, Is.False);
        Assert.That(FluidRuleMatcher.Accepts(slot, Mix((Salt, 1))), Is.True);
        Assert.That(FluidRuleMatcher.Accepts(slot, FluidMixture.Empty), Is.False);
    }

    [Test]
    public void AnAbsentLiquidHasAShareOfZero()
    {
        var water = Mix((Water, 100));

        Assert.That(new FluidCondition(Mineral, PartitionOperator.NotContains).IsMetBy(water), Is.True);
        Assert.That(new FluidCondition(Mineral, PartitionOperator.Lt, 50_000).IsMetBy(water), Is.True);
        Assert.That(new FluidCondition(Mineral, PartitionOperator.Le, 0).IsMetBy(water), Is.True);
        Assert.That(new FluidCondition(Mineral, PartitionOperator.Ge, 0).IsMetBy(water), Is.True);
        Assert.That(new FluidCondition(Mineral, PartitionOperator.Range, 0, 50_000).IsMetBy(water), Is.True);
        Assert.That(new FluidCondition(Mineral, PartitionOperator.Contains).IsMetBy(water), Is.False);
        Assert.That(new FluidCondition(Mineral, PartitionOperator.Gt, 0).IsMetBy(water), Is.False);
    }

    [Test]
    public void StrictAndInclusiveOperatorsDifferOnlyAtTheThreshold()
    {
        var exact = Mix((Water, 950), (Alcohol, 50));
        var above = Mix((Water, 949_999), (Alcohol, 50_001));
        var below = Mix((Water, 950_001), (Alcohol, 49_999));

        Assert.That(Met(PartitionOperator.Gt, exact), Is.False);
        Assert.That(Met(PartitionOperator.Ge, exact), Is.True);
        Assert.That(Met(PartitionOperator.Lt, exact), Is.False);
        Assert.That(Met(PartitionOperator.Le, exact), Is.True);
        Assert.That(Met(PartitionOperator.Gt, above), Is.True);
        Assert.That(Met(PartitionOperator.Ge, below), Is.False);
        Assert.That(Met(PartitionOperator.Lt, below), Is.True);
        Assert.That(Met(PartitionOperator.Le, above), Is.False);
    }

    [Test]
    public void RangeIncludesBothEnds()
    {
        var range = new FluidCondition(Alcohol, PartitionOperator.Range, 200_000, 800_000);

        Assert.That(range.IsMetBy(Mix((Water, 8), (Alcohol, 2))), Is.True);
        Assert.That(range.IsMetBy(Mix((Water, 2), (Alcohol, 8))), Is.True);
        Assert.That(range.IsMetBy(Mix((Water, 5), (Alcohol, 5))), Is.True);
        Assert.That(range.IsMetBy(Mix((Water, 801), (Alcohol, 199))), Is.False);
        Assert.That(range.IsMetBy(Mix((Water, 199), (Alcohol, 801))), Is.False);
    }

    [Test]
    public void EveryConditionMustHoldIncludingSeveralOnOneLiquid()
    {
        var slot = Slot(new FluidCondition(Alcohol, PartitionOperator.Gt, 200_000),
            new FluidCondition(Alcohol, PartitionOperator.Lt, 800_000),
            new FluidCondition(Salt, PartitionOperator.NotContains));

        Assert.That(FluidRuleMatcher.Accepts(slot, Mix((Water, 1), (Alcohol, 1))), Is.True);
        Assert.That(FluidRuleMatcher.Accepts(slot, Mix((Water, 9), (Alcohol, 1))), Is.False);
        Assert.That(FluidRuleMatcher.Accepts(slot, Mix((Water, 1), (Alcohol, 1), (Salt, 1))), Is.False);
    }

    [Test]
    public void LargeBatchesCompareWithoutOverflow()
    {
        var litres = 26_214L * FluidKeys.Litre;
        var batch = Mix((Water, litres - 1), (Alcohol, 1));

        Assert.That(new FluidCondition(Water, PartitionOperator.Lt, FluidCondition.Million).IsMetBy(batch), Is.True);
        Assert.That(new FluidCondition(Water, PartitionOperator.Ge, FluidCondition.Million).IsMetBy(batch), Is.False);
    }

    [Test]
    public void Condition_RefusesBoundsThatDoNotFitTheOperator()
    {
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => _ = new FluidCondition(Water, PartitionOperator.Gt, 1_000_001)));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => _ = new FluidCondition(Water, PartitionOperator.Contains, 5)));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => _ = new FluidCondition(Water, PartitionOperator.Ge, 5, 9)));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => _ = new FluidCondition(Water, PartitionOperator.Range, 9, 1_000_001)));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => _ = new FluidCondition(Water, PartitionOperator.Eq, 5)));
        Assert.That(new FluidCondition(Water, PartitionOperator.Range, 5, 5).IsMetBy(Mix((Water, 5), (Salt, 999_995))), Is.True);
        Assert.That(new FluidCondition(Water, PartitionOperator.Range, 9, 5).IsMetBy(Mix((Water, 7), (Salt, 999_993))), Is.False);
    }

    [Test]
    public void PartsPerMillionOf_RoundsHalfUp()
    {
        Assert.That(FluidCondition.PartsPerMillionOf(50_000, 1_000_000), Is.EqualTo(50_000));
        Assert.That(FluidCondition.PartsPerMillionOf(1, 3), Is.EqualTo(333_333));
        Assert.That(FluidCondition.PartsPerMillionOf(2, 3), Is.EqualTo(666_667));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => FluidCondition.PartsPerMillionOf(1, 0)));
    }

    [Test]
    public void FromSample_DefaultsAutoNameToThreeLiquidsAndListsTheSampledOnes()
    {
        var slot = FluidRuleSlot.FromSample(0, Mix((FluidKey.Of("future_liquid"), 1), (Water, 1)), "A");

        Assert.That(slot.AutoNameMax, Is.EqualTo(FluidRuleSlot.DefaultAutoNameMax));
        Assert.That(slot.AutoNameEnabled, Is.True);
        Assert.That(slot.ListedLiquids.Select(key => key.LiquidId), Is.EquivalentTo(new[] { "future_liquid", "water" }));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => slot.WithAutoName(true, FluidRuleSlot.MaxAutoNameMax + 1)));
    }

    [Test]
    public void ListedLiquids_LeaveOutExcludedOnes()
    {
        var slot = Slot(new FluidCondition(Water, PartitionOperator.Ge, 10), new FluidCondition(Salt, PartitionOperator.NotContains),
            new FluidCondition(Water, PartitionOperator.Le, 900_000));

        Assert.That(slot.ListedLiquids, Is.EqualTo(new[] { Water }));
        Assert.That(slot.IsPartitioned, Is.True);
    }

    private static bool Met(PartitionOperator op, FluidMixture batch) => new FluidCondition(Alcohol, op, 50_000).IsMetBy(batch);

    private static FluidRuleSlot Slot(params FluidCondition[] conditions) => new(0, conditions, "A");
}
