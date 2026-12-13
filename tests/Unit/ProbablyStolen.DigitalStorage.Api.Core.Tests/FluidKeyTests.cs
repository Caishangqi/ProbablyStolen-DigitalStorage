using System;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Api.Core.Tests;

[TestFixture]
public sealed class FluidKeyTests
{
    [Test]
    public void Equality_UsesTheOrdinalLiquidId()
    {
        Assert.That(FluidKey.Of("water"), Is.EqualTo(FluidKey.Of("water")));
        Assert.That(FluidKey.Of("water") == FluidKey.Of("water"), Is.True);
        Assert.That(FluidKey.Of("water"), Is.Not.EqualTo(FluidKey.Of("Water")));
        Assert.That(FluidKey.Of("water").GetHashCode(), Is.EqualTo(FluidKey.Of("water").GetHashCode()));
    }

    [Test]
    public void CompareTo_OrdersByOrdinalId()
    {
        Assert.That(FluidKey.Of("alcohol").CompareTo(FluidKey.Of("water")), Is.LessThan(0));
        Assert.That(FluidKey.Of("water").CompareTo(null), Is.GreaterThan(0));
    }

    [Test]
    public void Of_RejectsAnEmptyId()
    {
        Assert.Throws<ArgumentException>(new Action(() => FluidKey.Of(" ")));
    }

    [Test]
    public void Identity_ReportsTheLiquid()
    {
        var key = FluidKey.Of("water");

        Assert.That(key.GetId(), Is.EqualTo("water"));
        Assert.That(key.GetPrimaryKey(), Is.EqualTo("water"));
        Assert.That(key.GetKeyType(), Is.SameAs(KeyType.Fluids()));
        Assert.That(FluidKey.Is(key), Is.True);
        Assert.That(FluidKey.Is(new ItemKey("item.apple")), Is.False);
    }
}
