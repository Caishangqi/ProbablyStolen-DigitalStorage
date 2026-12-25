using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Logistics;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class BusLinkIndexTests
{
    private sealed class Bus
    {
    }

    private static readonly BusTargetKey Shelf = BusTargetKey.Item(10, 0);
    private static readonly BusTargetKey Oven = BusTargetKey.Item(20, 1);

    private static BusConfig Links(params (int Ordinal, BusTargetKey? Target)[] slots)
    {
        var config = BusConfig.Empty;
        foreach (var (ordinal, target) in slots)
            config = config.With(target is { } key ? BusSlotConfig.New(ordinal).With(target: key) : BusSlotConfig.New(ordinal));
        return config;
    }

    [Test]
    public void LinkedTo_FindsOnlySlotsOfTheAskedKind()
    {
        var index = new BusLinkIndex<Bus>();
        var import = new Bus();
        var export = new Bus();
        index.Set(import, IOBusKind.Import, Links((0, Shelf), (1, Oven)));
        index.Set(export, IOBusKind.Export, Links((4, Shelf)));

        Assert.That(index.LinkedTo(Shelf, IOBusKind.Export), Is.EqualTo(new[] { (export, 4) }));
        Assert.That(index.LinkedTo(Shelf, IOBusKind.Import), Is.EqualTo(new[] { (import, 0) }));
        Assert.That(index.LinkedTo(Oven, IOBusKind.Export), Is.Empty);
    }

    [Test]
    public void Set_ReplacesTheBusLinks()
    {
        var index = new BusLinkIndex<Bus>();
        var bus = new Bus();
        index.Set(bus, IOBusKind.Export, Links((0, Shelf)));

        index.Set(bus, IOBusKind.Export, Links((0, Oven), (1, null)));

        Assert.That(index.LinkedTo(Shelf, IOBusKind.Export), Is.Empty);
        Assert.That(index.LinkedTo(Oven, IOBusKind.Export), Is.EqualTo(new[] { (bus, 0) }));
    }

    [Test]
    public void SlotThatIsOff_IsNotALink()
    {
        var index = new BusLinkIndex<Bus>();
        index.Set(new Bus(), IOBusKind.Export, BusConfig.Of(new[] { BusSlotConfig.New(0).With(target: Shelf, enabled: false) }));

        Assert.That(index.LinkedTo(Shelf, IOBusKind.Export), Is.Empty);
    }

    [Test]
    public void RemoveAndClear_ForgetLinks()
    {
        var index = new BusLinkIndex<Bus>();
        var (first, second) = (new Bus(), new Bus());
        index.Set(first, IOBusKind.Import, Links((0, Shelf)));
        index.Set(second, IOBusKind.Import, Links((0, Shelf)));

        index.Remove(first);
        Assert.That(index.LinkedTo(Shelf, IOBusKind.Import), Is.EqualTo(new[] { (second, 0) }));

        index.Clear();
        Assert.That(index.LinkedTo(Shelf, IOBusKind.Import), Is.Empty);
    }
}
