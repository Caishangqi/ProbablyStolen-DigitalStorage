using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using static ProbablyStolen.DigitalStorage.Common.Tests.Storage.Fluids.Fluids;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Storage.Fluids;

[TestFixture]
public sealed class FluidBucketSplitTests
{
    private const long Max = FluidBucketCapacity.SafeMaximum;

    [TestCase(0L, 0)]
    [TestCase(1L, 1)]
    [TestCase(Max, 1)]
    [TestCase(Max + 1, 2)]
    [TestCase(3 * Max, 3)]
    [TestCase(3 * Max + 1, 4)]
    public void CountFor_UsesTheFewestBucketsThatHoldTheAmount(long microlitres, int expected)
    {
        Assert.That(FluidBucketSplit.CountFor(microlitres), Is.EqualTo(expected));
    }

    [Test]
    public void Split_SpreadsEvenlyAndAddsUpExactly()
    {
        var labels = new FluidLabels(80, false, true);
        var contents = FluidMixture.Of(Mix((Water, 2 * Max + 7), (Alcohol, Max / 3), (Salt, 2)).Components, 31.5, labels);
        var count = FluidBucketSplit.CountFor(contents.Total);

        var parts = FluidBucketSplit.Split(contents, count);

        Assert.That(parts, Has.Count.EqualTo(3));
        Assert.That(parts.Max(part => part.Total) - parts.Min(part => part.Total), Is.LessThanOrEqualTo(1));
        Assert.That(parts.All(part => part.Total <= Max), Is.True);
        Assert.That(parts.Aggregate(FluidMixture.Empty, (sum, part) => sum.Plus(part)).SameAmounts(contents), Is.True);
        Assert.That(parts.All(part => part.TemperatureC.Equals(31.5) && part.Labels.Equals(labels)), Is.True);
    }

    [Test]
    public void Combine_OfASplitGivesTheContentsBack()
    {
        var contents = FluidMixture.Of(Mix((Water, Max + 11), (Alcohol, 5)).Components, 12.25, new FluidLabels(50, true, true));

        var combined = FluidBucketSplit.Combine(FluidBucketSplit.Split(contents, 2));

        Assert.That(combined, Is.EqualTo(contents));
    }

    [Test]
    public void Combine_SkipsEmptyBucketsAndMixesTemperature()
    {
        var warm = FluidMixture.Of(Water, 100, 40.0);
        var cold = FluidMixture.Of(Water, 300, 0.0);

        var combined = FluidBucketSplit.Combine(new[] { FluidMixture.Empty, warm, cold });

        Assert.That((combined.Total, combined.TemperatureC), Is.EqualTo((400L, 10.0)));
        Assert.That(FluidBucketSplit.Combine(Array.Empty<FluidMixture>()), Is.EqualTo(FluidMixture.Empty));
    }

    [Test]
    public void Split_RefusesABucketCountThatDoesNotMatchTheContents()
    {
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => FluidBucketSplit.Split(Mix((Water, 1)), 0)));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => FluidBucketSplit.Split(FluidMixture.Empty, 1)));
        Assert.That(FluidBucketSplit.Split(FluidMixture.Empty, 0), Is.Empty);
    }
}
