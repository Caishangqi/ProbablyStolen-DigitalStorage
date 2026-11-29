using System;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Bus;

[TestFixture]
public sealed class BusFilterTests
{
    private static readonly ItemKey Apple = new("apple");
    private static readonly ItemKey Pear = new("pear");
    private static readonly ItemKey Plum = new("plum");

    private static PartitionRule ItemRule(ItemKey key) => PartitionRule.ForSample("i", 0, key);

    // A global rule has no sample; this one is written as a plain field condition.
    private static PartitionRule GlobalRule(ItemKey key) =>
        new("g", 0, null, null, new[] { new PartitionCondition(PartitionFieldRegistry.Item, PartitionOperator.Is, PartitionValue.Of(key.Identifier)) });

    private static BusFilter Filter(PartitionMode mode, PartitionRule[] items, PartitionRule[] globals) =>
        new(ImportBusSlotConfig.New(0).With(mode: mode, itemRules: items, globalRules: globals), CanonicalAttributeSource.Instance);

    [TestCase(PartitionMode.Whitelist)]
    [TestCase(PartitionMode.Blacklist)]
    public void NoRules_MoveEverythingInEitherMode(PartitionMode mode)
    {
        var filter = Filter(mode, Array.Empty<PartitionRule>(), Array.Empty<PartitionRule>());

        Assert.That(filter.MovesEverything, Is.True);
        Assert.That(filter.Admits(Apple), Is.True);
    }

    [Test]
    public void Whitelist_MovesOnlyMatchedItems()
    {
        Assert.That(Filter(PartitionMode.Whitelist, new[] { ItemRule(Apple) }, Array.Empty<PartitionRule>()).Admits(Apple), Is.True);
        Assert.That(Filter(PartitionMode.Whitelist, new[] { ItemRule(Apple) }, Array.Empty<PartitionRule>()).Admits(Pear), Is.False);
        Assert.That(Filter(PartitionMode.Whitelist, Array.Empty<PartitionRule>(), new[] { GlobalRule(Pear) }).Admits(Pear), Is.True);
        Assert.That(Filter(PartitionMode.Whitelist, Array.Empty<PartitionRule>(), new[] { GlobalRule(Pear) }).Admits(Apple), Is.False);
    }

    [Test]
    public void Blacklist_MovesOnlyUnmatchedItems()
    {
        Assert.That(Filter(PartitionMode.Blacklist, new[] { ItemRule(Apple) }, Array.Empty<PartitionRule>()).Admits(Apple), Is.False);
        Assert.That(Filter(PartitionMode.Blacklist, new[] { ItemRule(Apple) }, Array.Empty<PartitionRule>()).Admits(Pear), Is.True);
        Assert.That(Filter(PartitionMode.Blacklist, Array.Empty<PartitionRule>(), new[] { GlobalRule(Pear) }).Admits(Pear), Is.False);
        Assert.That(Filter(PartitionMode.Blacklist, Array.Empty<PartitionRule>(), new[] { GlobalRule(Pear) }).Admits(Apple), Is.True);
    }

    [Test]
    public void ItemAndGlobalRules_CombineWithOr()
    {
        var white = Filter(PartitionMode.Whitelist, new[] { ItemRule(Apple) }, new[] { GlobalRule(Pear) });
        var black = Filter(PartitionMode.Blacklist, new[] { ItemRule(Apple) }, new[] { GlobalRule(Pear) });

        Assert.That((white.Admits(Apple), white.Admits(Pear), white.Admits(Plum)), Is.EqualTo((true, true, false)));
        Assert.That((black.Admits(Apple), black.Admits(Pear), black.Admits(Plum)), Is.EqualTo((false, false, true)));
    }
}
