using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Logistics;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class BusTargetSubscriptionsTests
{
    private const BusWatchEvents ImportEvents = BusWatchEvents.Add | BusWatchEvents.ChangeAmount;
    private const BusWatchEvents ExportEvents = BusWatchEvents.RemoveEnd | BusWatchEvents.ChangeAmount;

    private readonly List<(GameItem Bus, int Slot)> _marked = new();
    private BusTransferScope _scope = null!;
    private BusTargetSubscriptions _subscriptions = null!;
    private GameGridInventory _grid = null!;
    private GameItem _item = null!;

    [SetUp]
    public void SetUp()
    {
        _marked.Clear();
        _scope = new BusTransferScope();
        _subscriptions = new BusTargetSubscriptions((bus, slot, _) => _marked.Add((bus, slot)), _scope);
        _grid = new GameGridInventory(4, 4);
        _item = new GameItem("apple");
    }

    [Test]
    public void ImportSlot_HooksAddAndAmountOnly()
    {
        var bus = new GameItem("bus");

        _subscriptions.Ensure(_grid, bus, 0, ImportEvents, IOBusKind.Import);

        Assert.That(_grid.onSlotAddItemEndFunc, Is.Not.Null);
        Assert.That(_grid.onSlotChangeAmountItemFunc, Is.Not.Null);
        Assert.That(_grid.onSlotRemoveItemEndFunc, Is.Null);
    }

    [Test]
    public void StackMergedIntoTarget_MarksTheImportSlot()
    {
        var bus = new GameItem("bus");
        _subscriptions.Ensure(_grid, bus, 2, ImportEvents, IOBusKind.Import);

        _grid.onSlotChangeAmountItemFunc!(_item, _grid, null);

        Assert.That(_marked, Is.EqualTo(new[] { (bus, 2) }));
    }

    [Test]
    public void EachSlot_IsMarkedOnlyForItsOwnEvents()
    {
        var import = new GameItem("import");
        var export = new GameItem("export");
        _subscriptions.Ensure(_grid, import, 0, ImportEvents, IOBusKind.Import);
        _subscriptions.Ensure(_grid, export, 1, ExportEvents, IOBusKind.Export);

        _grid.onSlotAddItemEndFunc!(_item, _grid, null);
        Assert.That(_marked, Is.EqualTo(new[] { (import, 0) }));

        _marked.Clear();
        _grid.onSlotRemoveItemEndFunc!(_item, _grid, null);
        Assert.That(_marked, Is.EqualTo(new[] { (export, 1) }));
    }

    [Test]
    public void SharedGrid_KeepsOneDelegatePerCallback()
    {
        _subscriptions.Ensure(_grid, new GameItem("a"), 0, ImportEvents, IOBusKind.Import);
        _subscriptions.Ensure(_grid, new GameItem("b"), 3, ImportEvents, IOBusKind.Import);

        Assert.That(_grid.onSlotAddItemEndFunc!.GetInvocationList(), Has.Length.EqualTo(1));
        Assert.That(_grid.onSlotChangeAmountItemFunc!.GetInvocationList(), Has.Length.EqualTo(1));
    }

    [Test]
    public void Releasing_RemovesOnlyCallbacksNoSlotNeeds()
    {
        var import = new GameItem("import");
        var export = new GameItem("export");
        _subscriptions.Ensure(_grid, import, 0, ImportEvents, IOBusKind.Import);
        _subscriptions.Ensure(_grid, export, 0, ExportEvents, IOBusKind.Export);

        _subscriptions.Release(import, 0);
        Assert.That(_grid.onSlotAddItemEndFunc, Is.Null);

        Assert.That(_grid.onSlotRemoveItemEndFunc, Is.Not.Null);
        Assert.That(_grid.onSlotChangeAmountItemFunc, Is.Not.Null);

        _subscriptions.ReleaseBus(export);
        Assert.That(_grid.onSlotRemoveItemEndFunc, Is.Null);
        Assert.That(_grid.onSlotChangeAmountItemFunc, Is.Null);
    }

    [Test]
    public void RelinkingASlot_MovesItsWatch()
    {
        var bus = new GameItem("bus");
        var other = new GameGridInventory(2, 2);
        _subscriptions.Ensure(_grid, bus, 0, ImportEvents, IOBusKind.Import);

        _subscriptions.Ensure(other, bus, 0, ImportEvents, IOBusKind.Import);

        Assert.That(_grid.onSlotAddItemEndFunc, Is.Null);
        Assert.That(other.onSlotAddItemEndFunc, Is.Not.Null);
    }

    [Test]
    public void Clear_RemovesEveryDelegate()
    {
        _subscriptions.Ensure(_grid, new GameItem("a"), 0, ImportEvents, IOBusKind.Import);
        _subscriptions.Ensure(_grid, new GameItem("b"), 0, ExportEvents, IOBusKind.Export);

        _subscriptions.Clear();

        Assert.That(_grid.onSlotAddItemEndFunc, Is.Null);
        Assert.That(_grid.onSlotRemoveItemEndFunc, Is.Null);
        Assert.That(_grid.onSlotChangeAmountItemFunc, Is.Null);
    }

    [Test]
    public void BusMoves_DoNotWakeAnySlot()
    {
        var import = new GameItem("import");
        var export = new GameItem("export");
        _subscriptions.Ensure(_grid, import, 0, ImportEvents, IOBusKind.Import);
        _subscriptions.Ensure(_grid, export, 0, ExportEvents, IOBusKind.Export);

        using (_scope.Enter(IOBusKind.Export))
        {
            _grid.onSlotAddItemEndFunc!(_item, _grid, null);
            _grid.onSlotChangeAmountItemFunc!(_item, _grid, null);
        }

        Assert.That(_marked, Is.Empty, "Neither the import slot nor the export bus's own slot wakes on its merge.");

        _marked.Clear();
        using (_scope.Enter(IOBusKind.Import)) _grid.onSlotRemoveItemEndFunc!(_item, _grid, null);
        Assert.That(_marked, Is.Empty);

        _grid.onSlotRemoveItemEndFunc!(_item, _grid, null);
        Assert.That(_marked, Is.EqualTo(new[] { (export, 0) }), "Outside any bus move every watcher is woken.");
    }

    [TestCase("unchanged")]
    [TestCase("detached")]
    [TestCase("reparented")]
    [TestCase("stale-parent")]
    [TestCase("depleted")]
    [TestCase("resubscribed")]
    [TestCase("own-transfer")]
    [TestCase("decoding")]
    public void SetUnitCount_IgnoresChangesOutsideTheSameLiveSubscription(string scenario)
    {
        var bus = new GameItem("export");
        _subscriptions.Ensure(_grid, bus, 0, ExportEvents, IOBusKind.Export);
        _grid.Place(_item);
        _item.unitCount = 5;
        var before = _subscriptions.CaptureUnitCount(_item);
        var other = new GameGridInventory();
        _subscriptions.Ensure(other, new GameItem("other-export"), 0, ExportEvents, IOBusKind.Export);

        if (scenario == "detached" || scenario == "reparented") _grid.Expel(_item);
        if (scenario == "reparented") other.Place(_item);
        if (scenario == "stale-parent") _grid.childItems.Remove(_item);
        if (scenario == "resubscribed")
        {
            _subscriptions.Release(bus, 0);
            _subscriptions.Ensure(_grid, bus, 0, ExportEvents, IOBusKind.Export);
        }

        _marked.Clear();
        using var transfer = scenario == "own-transfer" ? _scope.Enter(IOBusKind.Import) : null;
        SaveManager.IsDecoding = scenario == "decoding";
        try
        {
            if (scenario is "own-transfer" or "decoding")
            {
                var readsBefore = _grid.ChildItemsReads;
                Assert.That(_subscriptions.CaptureUnitCount(_item).Target, Is.Null);
                Assert.That(_grid.ChildItemsReads, Is.EqualTo(readsBefore));
            }
            _item.unitCount = scenario == "depleted" ? 0 : scenario == "unchanged" ? 5 : 4;
            _subscriptions.NotifyUnitCountChanged(_item, before);
        }
        finally { SaveManager.IsDecoding = false; }

        Assert.That(_marked, Is.Empty);
    }

    [Test]
    public void SetUnitCount_IgnoresCallsOffTheBusThread()
    {
        _subscriptions.Ensure(_grid, new GameItem("export"), 0, ExportEvents, IOBusKind.Export);
        _grid.Place(_item);
        _item.unitCount = 5;
        var before = _subscriptions.CaptureUnitCount(_item);
        var readsBefore = _grid.ChildItemsReads;
        var offThread = Task.Run(() =>
        {
            var state = _subscriptions.CaptureUnitCount(_item);
            _item.unitCount = 4;
            _subscriptions.NotifyUnitCountChanged(_item, before);
            return state;
        }).GetAwaiter().GetResult();

        Assert.That(offThread.Target, Is.Null);
        Assert.That(_marked, Is.Empty);
        Assert.That(_grid.ChildItemsReads, Is.EqualTo(readsBefore));
    }
}
