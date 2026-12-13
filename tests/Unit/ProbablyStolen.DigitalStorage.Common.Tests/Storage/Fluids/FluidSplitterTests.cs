using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using static ProbablyStolen.DigitalStorage.Common.Tests.Storage.Fluids.Fluids;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Storage.Fluids;

[TestFixture]
public sealed class FluidSplitterTests
{
    [Test]
    public void Take_ConservesEveryLiquid([Range(0, 40)] int seed)
    {
        var random = new Random(seed);
        var source = Mix((Water, random.Next(1, 3_000_000)), (Alcohol, random.Next(0, 50_000)), (Mineral, random.Next(0, 7)));
        var amount = random.Next(0, (int)source.Total + 2);

        var taken = FluidSplitter.Take(source, amount);
        var left = source.Minus(taken);

        Assert.That(taken.Total, Is.EqualTo(Math.Min(amount, source.Total)));
        foreach (var key in source.Keys)
            Assert.That(taken.Get(key) + left.Get(key), Is.EqualTo(source.Get(key)));
    }

    [Test]
    public void Take_GivesLeftoversToLargestRemaindersThenLargerAmounts()
    {
        // 3 of 6: shares 1.5, 1.0, 0.5. The 0.5 remainders tie; the larger amount wins.
        var taken = FluidSplitter.Take(Mix((Water, 3), (Alcohol, 2), (Mineral, 1)), 3);

        Assert.That(taken.Get(Water), Is.EqualTo(2));
        Assert.That(taken.Get(Alcohol), Is.EqualTo(1));
        Assert.That(taken.Get(Mineral), Is.Zero);
    }

    [Test]
    public void Take_EqualTiesFollowLiquidOrder()
    {
        var taken = FluidSplitter.Take(Mix((Water, 1), (Alcohol, 1)), 1);

        Assert.That(taken.Keys.Single(), Is.EqualTo(Alcohol));
    }

    [Test]
    public void Take_LeavesTraceLiquidsInTheSource()
    {
        var source = Mix((Water, 1_000_000), (Mineral, 1));

        var taken = FluidSplitter.Take(source, 1_000);

        Assert.That(taken.Get(Mineral), Is.Zero);
        Assert.That(taken.Get(Water), Is.EqualTo(1_000));
    }

    [Test]
    public void Take_HandlesBucketSizedAmountsWithoutOverflow()
    {
        var source = Mix((Water, 1_999_999_999), (Alcohol, 1));

        Assert.That(FluidSplitter.Take(source, 1_999_999_999).Total, Is.EqualTo(1_999_999_999));
    }

    [Test]
    public void Take_KeepsTemperatureAndLabels()
    {
        var source = Mix((Water, 10)).WithTemperature(40).WithLabels(new FluidLabels(9900, false, true));

        var taken = FluidSplitter.Take(source, 5);

        Assert.That(taken.TemperatureC, Is.EqualTo(40));
        Assert.That(taken.Labels, Is.EqualTo(source.Labels));
    }
}
