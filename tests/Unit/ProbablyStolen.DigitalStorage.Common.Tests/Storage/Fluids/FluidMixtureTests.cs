using System;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using static ProbablyStolen.DigitalStorage.Common.Tests.Storage.Fluids.Fluids;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Storage.Fluids;

[TestFixture]
public sealed class FluidMixtureTests
{
    [Test]
    public void Of_DropsZerosAndOrdersLiquids()
    {
        var mixture = Mix((Water, 5), (Alcohol, 0), (Mineral, 2));

        Assert.That(mixture.Keys, Is.EqualTo(new[] { Mineral, Water }));
        Assert.That(mixture.Total, Is.EqualTo(7));
        Assert.That(mixture.Get(Alcohol), Is.Zero);
    }

    [Test]
    public void Of_RejectsNegativeAmountsAndOverflow()
    {
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => Mix((Water, -1))));
        Assert.Throws<OverflowException>(new Action(() => Mix((Water, long.MaxValue), (Alcohol, 1))));
    }

    [Test]
    public void PlusAndMinus_KeepAmounts()
    {
        var bucket = Mix((Water, 10), (Mineral, 1));

        Assert.That(bucket.Plus(Mix((Water, 5))).SameAmounts(Mix((Water, 15), (Mineral, 1))), Is.True);
        Assert.That(bucket.Minus(Mix((Water, 10))).SameAmounts(Mix((Mineral, 1))), Is.True);
        Assert.Throws<InvalidOperationException>(new Action(() => bucket.Minus(Mix((Alcohol, 1)))));
    }

    [Test]
    public void Equals_ComparesAmountsTemperatureAndLabels()
    {
        Assert.That(Mix((Water, 1)), Is.EqualTo(Mix((Water, 1))));
        Assert.That(Mix((Water, 1)).WithTemperature(30), Is.Not.EqualTo(Mix((Water, 1))));
        Assert.That(Mix((Water, 1)).WithLabels(new FluidLabels(1, false, false)), Is.Not.EqualTo(Mix((Water, 1))));
    }
}
