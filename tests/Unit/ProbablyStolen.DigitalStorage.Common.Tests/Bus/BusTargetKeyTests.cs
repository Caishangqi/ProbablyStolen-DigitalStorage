using System;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Bus;

[TestFixture]
public sealed class BusTargetKeyTests
{
    [TestCase("store:main")]
    [TestCase("store:back")]
    [TestCase("store:showcase")]
    [TestCase("item:1:0")]
    [TestCase("item:2147483647:12")]
    public void ValidText_RoundTrips(string text)
    {
        Assert.That(BusTargetKey.TryParse(text, out var key), Is.True);
        Assert.That(key.ToText(), Is.EqualTo(text));
    }

    [Test]
    public void Factories_ProduceTheExpectedText()
    {
        Assert.That(BusTargetKey.Store(StoreGrid.Showcase).ToText(), Is.EqualTo("store:showcase"));
        Assert.That(BusTargetKey.Item(42, 3).ToText(), Is.EqualTo("item:42:3"));
        Assert.That(BusTargetKey.Item(42, 3), Is.EqualTo(BusTargetKey.Item(42, 3)));
        Assert.That(BusTargetKey.Item(42, 3) == BusTargetKey.Item(42, 4), Is.False);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("store:front")]
    [TestCase("STORE:main")]
    [TestCase("item:0:0")]
    [TestCase("item:-5:0")]
    [TestCase("item:5:-1")]
    [TestCase("item:5")]
    [TestCase("item:5:1:2")]
    [TestCase("item:05:1")]
    [TestCase("item: 5:1")]
    [TestCase("item:+5:1")]
    [TestCase("item:99999999999:1")]
    [TestCase("box:5:1")]
    public void InvalidText_IsRejected(string? text)
    {
        Assert.That(BusTargetKey.TryParse(text, out _), Is.False);
    }

    [Test]
    public void ItemFactory_RejectsNonPositiveIdsAndNegativeOrdinals()
    {
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => BusTargetKey.Item(0, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => BusTargetKey.Item(-101, 0)));
        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => BusTargetKey.Item(1, -1)));
    }
}
