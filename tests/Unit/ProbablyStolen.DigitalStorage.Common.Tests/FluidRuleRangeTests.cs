using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

namespace ProbablyStolen.DigitalStorage.Common.Tests;

[TestFixture]
public sealed class FluidRuleRangeTests
{
    private static readonly FluidKey Alcohol = FluidKey.Of("alcohol");
    private static readonly FluidKey Water = FluidKey.Of("water");
    private static readonly FluidKey[] Both = { Alcohol, Water };

    [Test]
    public void PresenceOnly_IsFeasibleWithOpenRanges()
    {
        var range = FluidRuleRange.Of(Both, new[] { Contains(Alcohol), Contains(Water) });

        Assert.That(range.IsFeasible, Is.True);
        Assert.That(range.Shares.Select(share => (share.Lower, share.Upper, share.UpperInclusive)),
            Is.EqualTo(new[] { (0, 1_000_000, true), (0, 1_000_000, true) }));
    }

    [Test]
    public void BoundsCombinePerLiquid()
    {
        var range = FluidRuleRange.Of(Both, new[]
        {
            new FluidCondition(Alcohol, FluidConditionKind.Above, 100_000),
            new FluidCondition(Alcohol, FluidConditionKind.Above, 200_000),
            new FluidCondition(Alcohol, FluidConditionKind.Below, 400_000),
        });

        var alcohol = range.Shares[0];
        Assert.That((alcohol.Lower, alcohol.Upper, alcohol.UpperInclusive), Is.EqualTo((200_000, 400_000, false)));
        Assert.That(range.IsFeasible, Is.True);
    }

    [Test]
    public void CrossedBoundsAreInfeasible()
    {
        var range = FluidRuleRange.Of(Both, new[]
        {
            new FluidCondition(Alcohol, FluidConditionKind.Above, 400_000),
            new FluidCondition(Alcohol, FluidConditionKind.Below, 400_000),
        });

        Assert.That(range.Shares[0].IsOpen, Is.False);
        Assert.That(range.IsFeasible, Is.False);
    }

    [Test]
    public void LowerBoundsThatFillTheBatchAreInfeasible()
    {
        var range = FluidRuleRange.Of(Both, new[]
        {
            new FluidCondition(Alcohol, FluidConditionKind.Above, 600_000),
            new FluidCondition(Water, FluidConditionKind.Above, 400_000),
        });

        Assert.That(range.IsFeasible, Is.False, "Both shares above their bounds would exceed the whole batch.");
    }

    [Test]
    public void UpperBoundsThatCannotReachTheWholeAreInfeasible()
    {
        var range = FluidRuleRange.Of(Both, new[]
        {
            new FluidCondition(Alcohol, FluidConditionKind.Below, 500_000),
            new FluidCondition(Water, FluidConditionKind.Below, 500_000),
        });

        Assert.That(range.IsFeasible, Is.False);
    }

    [Test]
    public void ASingleLiquidIsAlwaysTheWholeBatch()
    {
        Assert.That(FluidRuleRange.Of(new[] { Water }, new[] { new FluidCondition(Water, FluidConditionKind.Above, 999_999) })
            .IsFeasible, Is.True);
        Assert.That(FluidRuleRange.Of(new[] { Water }, new[] { new FluidCondition(Water, FluidConditionKind.Below, 999_999) })
            .IsFeasible, Is.False);
    }

    private static FluidCondition Contains(FluidKey key) => new(key, FluidConditionKind.Contains);
}
