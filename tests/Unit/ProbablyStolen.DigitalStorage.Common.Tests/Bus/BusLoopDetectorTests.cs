using System;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Tests.Bus;

[TestFixture]
public sealed class BusLoopDetectorTests
{
    private static readonly ItemKey Apple = new("apple");
    private static readonly ItemKey Pear = new("pear");

    private static BusFilter Filter(IOBusKind kind, PartitionRule[] items, PartitionRule[]? globals = null,
        PartitionMode mode = PartitionMode.Whitelist) =>
        new(kind, BusSlotConfig.New(0).With(mode: mode, itemRules: items, globalRules: globals ?? Array.Empty<PartitionRule>()),
            CanonicalAttributeSource.Instance);

    private static PartitionRule Sample(ItemKey key) => PartitionRule.ForSample("s", 0, key);

    private static PartitionRule Global() =>
        new("g", 0, null, null, new[] { new PartitionCondition(PartitionFieldRegistry.Item, PartitionOperator.Is, PartitionValue.Of("pear")) });

    [Test]
    public void ImportSlotTakingEverything_MayLoop()
    {
        Assert.That(BusLoopDetector.MayLoop(Filter(IOBusKind.Import, Array.Empty<PartitionRule>()),
            Filter(IOBusKind.Export, new[] { Sample(Apple) }), new[] { Apple }), Is.True);
    }

    [Test]
    public void ImportSlotAdmittingAnExportSample_MayLoop()
    {
        Assert.That(BusLoopDetector.MayLoop(Filter(IOBusKind.Import, new[] { Sample(Apple) }),
            Filter(IOBusKind.Export, new[] { Sample(Apple) }), new[] { Apple }), Is.True);
        Assert.That(BusLoopDetector.MayLoop(Filter(IOBusKind.Import, new[] { Sample(Pear) }, mode: PartitionMode.Blacklist),
            Filter(IOBusKind.Export, new[] { Sample(Apple) }), new[] { Apple }), Is.True);
    }

    [Test]
    public void ExportGlobalRule_MayLoop()
    {
        Assert.That(BusLoopDetector.MayLoop(Filter(IOBusKind.Import, new[] { Sample(Apple) }),
            Filter(IOBusKind.Export, Array.Empty<PartitionRule>(), new[] { Global() }), Array.Empty<ItemKey>()), Is.True);
    }

    [Test]
    public void DisjointLists_DoNotLoop()
    {
        Assert.That(BusLoopDetector.MayLoop(Filter(IOBusKind.Import, new[] { Sample(Pear) }),
            Filter(IOBusKind.Export, new[] { Sample(Apple) }), new[] { Apple }), Is.False);
    }

    [Test]
    public void EmptyExportList_SendsNothingSoCannotLoop()
    {
        Assert.That(BusLoopDetector.MayLoop(Filter(IOBusKind.Import, Array.Empty<PartitionRule>()),
            Filter(IOBusKind.Export, Array.Empty<PartitionRule>()), Array.Empty<ItemKey>()), Is.False);
    }
}
