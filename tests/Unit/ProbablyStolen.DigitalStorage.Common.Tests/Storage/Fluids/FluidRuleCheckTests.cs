using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using static ProbablyStolen.DigitalStorage.Common.Tests.Storage.Fluids.Fluids;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Storage.Fluids;

[TestFixture]
public sealed class FluidRuleCheckTests
{
    [Test]
    public void NoConditionsAndPresenceOnlyHaveNoIssues()
    {
        Assert.That(FluidRuleCheck.Issues(new FluidCondition[0]), Is.Empty);
        Assert.That(FluidRuleCheck.Issues(new[] { C(Water, PartitionOperator.Contains), C(Alcohol, PartitionOperator.Contains) }),
            Is.Empty);
    }

    [Test]
    public void ASingleLiquidUnderAHundredPercentIsFineBecauseOtherLiquidsFillTheRest()
    {
        Assert.That(FluidRuleCheck.Issues(new[] { C(Water, PartitionOperator.Lt, 1_000_000) }), Is.Empty);
        Assert.That(FluidRuleCheck.Issues(new[] { C(Water, PartitionOperator.Le, 500_000), C(Salt, PartitionOperator.Le, 100_000) }),
            Is.Empty);
    }

    [TestCase(PartitionOperator.Gt, 400_000, PartitionOperator.Lt, 400_000)]
    [TestCase(PartitionOperator.Ge, 600_000, PartitionOperator.Le, 400_000)]
    [TestCase(PartitionOperator.Contains, 0, PartitionOperator.NotContains, 0)]
    [TestCase(PartitionOperator.Gt, 1_000_000, PartitionOperator.Contains, 0)]
    [TestCase(PartitionOperator.Lt, 0, PartitionOperator.Contains, 0)]
    public void ContradictingConditionsOnOneLiquidAreAConflict(PartitionOperator first, int firstPpm, PartitionOperator second,
        int secondPpm)
    {
        var issues = FluidRuleCheck.Issues(new[] { C(Alcohol, first, firstPpm), C(Alcohol, second, secondPpm), C(Water, PartitionOperator.Contains) });

        Assert.That(issues, Has.Count.EqualTo(1));
        Assert.That(issues[0].Kind, Is.EqualTo(FluidRuleIssueKind.Conflict));
        Assert.That(issues[0].Key, Is.EqualTo(Alcohol));
    }

    [Test]
    public void RangeStartingAboveItsEndIsAConflict()
    {
        var issues = FluidRuleCheck.Issues(new[] { new FluidCondition(Alcohol, PartitionOperator.Range, 600_000, 200_000) });

        Assert.That(issues.Select(issue => (issue.Kind, issue.Key)), Is.EqualTo(new[] { (FluidRuleIssueKind.Conflict, (FluidKey?)Alcohol) }));
    }

    [Test]
    public void TouchingInclusiveBoundsAreFine()
    {
        Assert.That(FluidRuleCheck.Issues(new[] { C(Alcohol, PartitionOperator.Ge, 400_000), C(Alcohol, PartitionOperator.Le, 400_000) }),
            Is.Empty);
        Assert.That(FluidRuleCheck.Issues(new[] { new FluidCondition(Alcohol, PartitionOperator.Range, 0, 0) }), Is.Empty);
    }

    [Test]
    public void MinimumsOverTheWholeBatchAreAnIssue()
    {
        Assert.That(Kinds(C(Alcohol, PartitionOperator.Gt, 600_000), C(Water, PartitionOperator.Ge, 400_000)),
            Is.EqualTo(new[] { FluidRuleIssueKind.MinimumsOverWhole }));
        Assert.That(Kinds(C(Alcohol, PartitionOperator.Ge, 600_000), C(Water, PartitionOperator.Ge, 400_000)), Is.Empty);
        Assert.That(Kinds(C(Alcohol, PartitionOperator.Ge, 1_000_000), C(Water, PartitionOperator.Contains)),
            Is.EqualTo(new[] { FluidRuleIssueKind.MinimumsOverWhole }));
    }

    private static FluidRuleIssueKind[] Kinds(params FluidCondition[] conditions) =>
        FluidRuleCheck.Issues(conditions).Select(issue => issue.Kind).ToArray();

    private static FluidCondition C(FluidKey key, PartitionOperator op, int ppm = 0) => new(key, op, ppm);
}
