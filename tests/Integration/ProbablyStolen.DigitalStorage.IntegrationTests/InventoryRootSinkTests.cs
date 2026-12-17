using System;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Platform.Logistics;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class InventoryRootSinkTests
{
    private static readonly RootSnapshot Root = new(0, 0, 0, new BoundingSize(1, 1), new ItemKey("apple"), 1);
    private static readonly PlayerSource Player = new("tester");

    [TestCase(false)]
    [TestCase(true)]
    public void ClosedOwnedTarget_AllowsAutomaticExportButNotTerminalGridDrop(bool singleSlot)
    {
        GameInventory target = singleSlot ? new GameSlotInventory() : new GameGridInventory();
        target.Owner = new GameItem("container") { uniqueId = 10 };

        Assert.That(ProbeExport(target), Is.EqualTo(TransferStep.Moved));
        Assert.That(new InventoryRootSink(target).Accept(Root, Actionable.Simulate, Player).Outcome,
            Is.EqualTo(TransferOutcome.Rejected));
    }

    [Test]
    public void AutomaticExport_StillRequiresLiveUnlockedTargetAndOwnedContainerChain()
    {
        var inner = new GameItemElement("inner") { uniqueId = 10 };
        var outer = new GameItem("outer") { uniqueId = 11 };
        new GameGridInventory { Owner = outer }.Place(inner);
        var target = new GameGridInventory { Owner = inner };

        target.InsertLocked = true;
        Assert.That(ProbeExport(target).Outcome, Is.EqualTo(TransferOutcome.Rejected));
        target.InsertLocked = false;

        outer.Owned = false;
        Assert.That(ProbeExport(target).Outcome, Is.EqualTo(TransferOutcome.Rejected));
        outer.Owned = true;

        inner.Destroyed = true;
        Assert.That(ProbeExport(target).Outcome, Is.EqualTo(TransferOutcome.Rejected));
        inner.Destroyed = false;

        target.Alive = false;
        Assert.That(ProbeExport(target).Outcome, Is.EqualTo(TransferOutcome.Rejected));
        target.Alive = true;

        target.Owner = new GameItem(DriveItem.ItemId) { uniqueId = 12 };
        Assert.That(ProbeExport(target).Outcome, Is.EqualTo(TransferOutcome.Rejected));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void AutomaticExport_RechecksNativeSlotAndTargetAfterSearch(bool forwarded)
    {
        var page = new GameGridInventory();
        var item = new GameItem(Root.Key.Identifier);
        page.Place(item);
        var source = new ItemListSource(new[] { item }, new[] { Root.Key });
        Assert.That(source.TryPeekFirst(out var root), Is.True);
        var target = new GameGridInventory { Owner = new GameItem("container") { uniqueId = 10 } };
        var searches = 0;
        target.SlotSearch = moving =>
        {
            searches++;
            if (forwarded) return new SlotMarker(new GameSlotInventory(), moving);
            target.Owner.Owned = false;
            return new SlotMarker(target, moving);
        };

        var result = ExportSink(target).Accept(root, Actionable.Modulate, Player);

        Assert.That(searches, Is.EqualTo(1));
        Assert.That(result.Outcome, Is.EqualTo(TransferOutcome.Rejected));
        Assert.That(page.childItems, Is.EqualTo(new[] { item }));
        Assert.That(target.childItems, Is.Empty);
    }

    [TestCase(true, 9, 3)]
    [TestCase(true, 2, 2)]
    [TestCase(false, 9, 0)]
    public void Export_ClosedOccupiedSingleSlot_UsesNativeAdmissionAndKeepsTheRemainder(bool admitted, int room, int moved)
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var item = new GameItem("apple") { uniqueId = 42, unitCount = 7 };
        new GameGridInventory().Place(item);
        Assert.That(fixture.Store(terminal, item).Status, Is.EqualTo(TerminalInsertionStatus.Success));
        var page = item.parentInventory;
        var shape = item.modifiedShape;
        var target = new GameSlotInventory { Owner = new GameItem("machine") { uniqueId = 20 } };
        var stack = new GameItem("apple") { unitCount = 5 };
        target.Place(stack);
        var admissionChecks = 0;
        target.AdmissionProbe = moving =>
        {
            Assert.That(moving, Is.SameAs(item));
            admissionChecks++;
            return admitted;
        };
        var stackSearches = 0;
        stack.StackSlotSearch = moving =>
        {
            Assert.That(moving.parentInventory, Is.Null);
            stackSearches++;
            return new SlotMarker(target, moving, stack, capacity: room);
        };
        var operation = new TransferOperation(1, "export_bus", 1);
        var key = StorageService.Identify(item)!;
        ExportStep result;
        using (var session = fixture.Storage.BeginExport(terminal, operation))
            result = session.Export(key, target, maxPieces: 1, maxUnits: 3);

        Assert.That(result.Units, Is.EqualTo(moved));
        Assert.That(result.Pieces, Is.EqualTo(moved > 0 ? 1 : 0));
        Assert.That(result.Stop, Is.EqualTo(admitted ? ExportStop.None : ExportStop.Room));
        Assert.That(admissionChecks, Is.EqualTo(1));
        Assert.That(stackSearches, Is.EqualTo(admitted ? 1 : 0));
        Assert.That(target.childItems, Is.EqualTo(new[] { stack }));
        Assert.That(stack.unitCount, Is.EqualTo(5 + moved));
        Assert.That(item.parentInventory, Is.SameAs(page));
        Assert.That(page.childItems, Is.EqualTo(new[] { item }));
        Assert.That(item.modifiedShape, Is.EqualTo(shape));
        Assert.That(item.unitCount, Is.EqualTo(7 - moved));
        using var remounted = fixture.Storage.BeginExport(terminal, operation);
        Assert.That(remounted.ReadStock().Get(key), Is.EqualTo(7 - moved));
    }

    [Test]
    public void Export_StoredRootChangedWithoutAReport_StopsAndKeepsTheCellContents()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var item = new GameItem("apple") { uniqueId = 42, unitCount = 7 };
        new GameGridInventory().Place(item);
        Assert.That(fixture.Store(terminal, item).Status, Is.EqualTo(TerminalInsertionStatus.Success));
        var page = item.parentInventory;
        var key = StorageService.Identify(item)!;
        var cell = fixture.DriveCell!;
        var usage = BasicCellHandler.Instance.LoadView(cell, CellWriteState.Writable).Usage;
        item.identifier = "cider";
        var target = new GameGridInventory { Owner = new GameItem("machine") { uniqueId = 20 } };
        var operation = new TransferOperation(1, "export_bus", 1);

        ExportStep result;
        using (var session = fixture.Storage.BeginExport(terminal, operation))
            result = session.Export(key, target, maxPieces: 1, maxUnits: 7);

        Assert.That((result.Units, result.Stop), Is.EqualTo((0L, ExportStop.Failed)));
        Assert.That(operation.Mismatch, Is.Not.Null);
        Assert.That(item.parentInventory, Is.SameAs(page), "Nothing moved.");
        Assert.That(BasicCellHandler.Instance.LoadView(cell, CellWriteState.Writable).Usage, Is.SameAs(usage));
        Assert.That(usage.Get(StorageService.Identify(item)!).Units, Is.EqualTo(7));
        Assert.That(usage.Contains(key), Is.False);
    }

    [TestCase(false, 2)]
    [TestCase(true, 0)]
    public void Export_DerivedGridUsesNativeMergeAndRevalidatesProvider(bool withdrawDuringSearch, int moved)
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var item = new GameItem("ore") { uniqueId = 42, unitCount = 7 };
        new GameGridInventory().Place(item);
        Assert.That(fixture.Store(terminal, item).Status, Is.EqualTo(TerminalInsertionStatus.Success));
        var page = item.parentInventory;
        var shape = item.modifiedShape;
        var target = new FeedGrid { Owner = new GameItem("furnace") { uniqueId = 20 } };
        var stack = new GameItem("ore") { unitCount = 5 };
        target.Place(stack);
        var sources = fixture.Storage.InventoryPolicies;
        InventoryPolicyFixture.Freeze(sources, batch => InventoryPolicyFixture.Register(batch, "feed",
            new InventoryScope("feed", inventoryTypeNames: new[] { typeof(FeedGrid).FullName! }),
            () => new InventoryTarget(target, InventoryUse.BusExport)));
        sources.Activate("feed", () => true);
        var searches = 0;
        target.Search = moving =>
        {
            Assert.That(moving, Is.SameAs(item));
            Assert.That(moving.parentInventory, Is.Null);
            searches++;
            if (withdrawDuringSearch) sources.Withdraw("feed");
            return new SlotMarker(target, moving, stack, capacity: 2);
        };
        var operation = new TransferOperation(1, "export_bus", 1);
        var key = StorageService.Identify(item)!;
        ExportStep result;
        using (var session = fixture.Storage.BeginExport(terminal, operation))
            result = session.Export(key, target, maxPieces: 1, maxUnits: 3);

        Assert.That(searches, Is.EqualTo(1));
        Assert.That(result.Units, Is.EqualTo(moved));
        Assert.That(result.Pieces, Is.EqualTo(moved > 0 ? 1 : 0));
        Assert.That(result.Stop, Is.EqualTo(withdrawDuringSearch ? ExportStop.Room : ExportStop.None));
        Assert.That(target.childItems, Is.EqualTo(new[] { stack }));
        Assert.That(stack.unitCount, Is.EqualTo(5 + moved));
        Assert.That(item.parentInventory, Is.SameAs(page));
        Assert.That(page.childItems, Is.EqualTo(new[] { item }));
        Assert.That(item.modifiedShape, Is.EqualTo(shape));
        Assert.That(item.unitCount, Is.EqualTo(7 - moved));
        using var remounted = fixture.Storage.BeginExport(terminal, operation);
        Assert.That(remounted.ReadStock().Get(key), Is.EqualTo(7 - moved));
    }

    [TestCase("accept", TransferOutcome.Moved)]
    [TestCase("refuse", TransferOutcome.Rejected)]
    [TestCase("partial", TransferOutcome.Rejected)]
    [TestCase("forward", TransferOutcome.Rejected)]
    [TestCase("lock", TransferOutcome.Rejected)]
    [TestCase("wrong_item", TransferOutcome.Rejected)]
    public void ScrollableDrag_RespectsNativeSearchAndKeepsRejectedRootsStored(string response, TransferOutcome expected)
    {
        var page = new GameGridInventory();
        var item = new GameItem(Root.Key.Identifier) { unitCount = 3 };
        page.Place(item);
        var originalShape = item.modifiedShape;
        var source = new ItemListSource(new[] { item }, new[] { Root.Key });
        Assert.That(source.TryPeekFirst(out var root), Is.True);
        var other = new GameGridInventory();
        var target = new ScrollableMachineInput { Visible = true };
        var searches = 0;
        var probedDetachedRoot = false;
        target.Search = moving =>
        {
            searches++;
            probedDetachedRoot = ReferenceEquals(moving, item) && moving.parentInventory == null;
            switch (response)
            {
                case "refuse": return null;
                case "partial": return new SlotMarker(target, moving, capacity: 1);
                case "forward": return new SlotMarker(other, moving, capacity: moving.unitCount);
                case "lock": target.InsertLocked = true; break;
                case "wrong_item": return new SlotMarker(target, new GameItem(Root.Key.Identifier), capacity: moving.unitCount);
            }
            return new SlotMarker(target, moving, capacity: moving.unitCount);
        };
        var sink = new InventoryRootSink(target, useNativeDragSearch: true);

        var result = sink.Accept(root, Actionable.Modulate, Player);

        Assert.That(searches, Is.EqualTo(1));
        Assert.That(probedDetachedRoot, Is.True);
        Assert.That(result.Outcome, Is.EqualTo(expected));
        var moved = expected == TransferOutcome.Moved;
        Assert.That(sink.MovedUnits, Is.EqualTo(moved ? 3 : 0));
        Assert.That(item.unitCount, Is.EqualTo(3));
        Assert.That(item.parentInventory, Is.SameAs(moved ? (GameInventory)target : page));
        Assert.That(page.childItems, Is.EqualTo(moved ? Array.Empty<GameItem>() : new[] { item }));
        Assert.That(target.childItems, Is.EqualTo(moved ? new[] { item } : Array.Empty<GameItem>()));
        Assert.That(other.childItems, Is.Empty);
        if (!moved) Assert.That(item.modifiedShape, Is.EqualTo(originalShape));
    }

    [TestCase("native", TransferOutcome.Moved)]
    [TestCase("scrollable", TransferOutcome.Moved)]
    [TestCase("proxy", TransferOutcome.Rejected)]
    [TestCase("always_stack", TransferOutcome.Rejected)]
    public void Export_UsesNativeSlotOnlyAndSkipsAlwaysStackBeforeExpel(string scenario, TransferOutcome expected)
    {
        var page = new GameGridInventory();
        var item = new GameItem(Root.Key.Identifier) { unitCount = 3 };
        page.Place(item);
        var source = new ItemListSource(new[] { item }, new[] { Root.Key });
        Assert.That(source.TryPeekFirst(out var root), Is.True);
        var other = new GameGridInventory();
        GameInventory target;
        if (scenario is "scrollable" or "always_stack")
        {
            var scrollable = new ScrollableMachineInput { alwaysStack = scenario == "always_stack" };
            scrollable.Search = moving => new SlotMarker(scrollable, moving, capacity: 3);
            target = scrollable;
        }
        else
        {
            var custom = new CustomInventory();
            custom.Search = moving => new SlotMarker(scenario == "proxy" ? (GameInventory)other : custom, moving, capacity: 3);
            target = custom;
        }
        var detached = 0;
        page.BeforeExpel = _ => detached++;
        var sink = new InventoryRootSink(target, useNativeDragSearch: true, exportUnitLimit: 3);

        Assert.That(BusInventoryEligibility.TryValidate(target, IOBusKind.Export, null, out _, out _), Is.True);
        Assert.That(sink.Accept(root, Actionable.Modulate, Player).Outcome, Is.EqualTo(expected));
        Assert.That(detached, Is.EqualTo(scenario == "always_stack" ? 0 : 1));
        var moved = expected == TransferOutcome.Moved;
        Assert.That(item.parentInventory, Is.SameAs(moved ? target : page));
        Assert.That(sink.MovedUnits, Is.EqualTo(moved ? 3 : 0));
        Assert.That(item.unitCount, Is.EqualTo(3));
        Assert.That(other.childItems, Is.Empty);
    }

    private sealed class CustomInventory : GameInventory
    {
        internal Func<GameItem, SlotMarker?> Search { get; set; } = null!;
        internal override SlotMarker? TryFindOneValidInventorySlot(GameItem item) => Search(item);
    }

    private sealed class FeedGrid : GameGridInventory
    {
        internal Func<GameItem, SlotMarker?> Search { get; set; } = null!;
        internal override SlotMarker? TryFindOneValidInventorySlot(GameItem item) => Search(item);
    }

    private sealed class ScrollableMachineInput : GameGridScrollableInventory
    {
        internal Func<GameItem, SlotMarker?> Search { get; set; } = null!;
        internal override SlotMarker? TryFindOneValidInventorySlot(GameItem item) => Search(item);
    }

    private static TransferStep ProbeExport(GameInventory target) => ExportSink(target).Accept(Root, Actionable.Simulate, Player);

    private static InventoryRootSink ExportSink(GameInventory target) =>
        new(target, useNativeDragSearch: true, exportUnitLimit: 1);
}
