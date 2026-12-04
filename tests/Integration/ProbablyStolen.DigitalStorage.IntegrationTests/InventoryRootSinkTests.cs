using System.Linq;
using NUnit.Framework;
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

    private static TransferStep ProbeExport(GameInventory target) => ExportSink(target).Accept(Root, Actionable.Simulate, Player);

    [Test]
    public void HopperCapsNativeContainerSearchBeforeDescentAndReleasesItsGuard()
    {
        using var fixture = new IoPortTransferFixture();
        var machine = fixture.AddTerminal();
        var item = new GameItem("apple");
        new GameGridInventory().Place(item);
        Assert.That(fixture.Store(machine, item).Status, Is.EqualTo(TerminalInsertionStatus.Success));
        var target = new GameGridInventory();
        var branch = target;
        var containers = Enumerable.Range(0, 17).Select(_ => new GameItem("bag")).ToArray();
        foreach (var bag in containers)
        {
            branch.Place(bag);
            branch = new GameGridInventory { Owner = bag };
        }
        target.SlotSearch = moving =>
        {
            for (var i = 0; i < containers.Length; i++)
                Assert.That(HopperDestination.CanSearchContainer(containers[i], moving), Is.EqualTo(i < 16));
            for (var i = containers.Length; i < 32; i++)
                Assert.That(HopperDestination.CanSearchContainer(containers[0], moving), Is.True);
            Assert.That(HopperDestination.CanSearchContainer(containers[0], moving), Is.False);
            return new SlotMarker(target, moving);
        };
        Assert.That(fixture.Storage.ExportHopperItems(machine, target, _ => true, 0, () => true, new HopperExport(), out _), Is.EqualTo(1));
        Assert.That(HopperDestination.CanSearchContainer(containers[16], item), Is.True);
    }

    [Test]
    public void ColdHopperStockLoadsInBatchesAndKeepsUnitsAcrossItemVariants()
    {
        using var fixture = new IoPortTransferFixture();
        var machine = fixture.AddTerminal();
        for (var i = 0; i < 96; i++)
        {
            var variant = i % 2 == 0 ? "a" : "b";
            var item = new GameItem("apple") { ReadIdentityComponent = () => variant };
            new GameGridInventory().Place(item);
            Assert.That(fixture.Store(machine, item).Status, Is.EqualTo(TerminalInsertionStatus.Success));
        }
        BasicCellHandler.Invalidate(fixture.DriveCell!);
        var target = new GameGridInventory();
        target.SlotSearch = item => new SlotMarker(target, item);
        var scan = new HopperExport();
        int Run(out string? message) =>
            fixture.Storage.ExportHopperItems(machine, target, _ => true, 3, () => true, scan, out message);
        Assert.That(Run(out var loading), Is.Zero);
        Assert.That(loading, Is.EqualTo("hopper_interface_loading"));
        var moved = 0;
        var calls = 0;
        do
        {
            var batch = Run(out loading);
            Assert.That(batch, Is.LessThanOrEqualTo(HopperExport.MaxAttempts));
            moved += batch;
            Assert.That(++calls, Is.LessThan(40));
        } while (scan.HasMore || loading == "hopper_interface_loading");
        Assert.That(moved, Is.EqualTo(93));
        Assert.That(target.childItems.Count, Is.EqualTo(moved));
    }

    [TestCase(true, 0, 7)]
    [TestCase(true, 2, 5)]
    [TestCase(false, 2, 0)]
    public void HopperUsesTheSlotSelectedInsideThePairedOutletsInventory(bool insideTarget, int keep, int expected)
    {
        using var fixture = new IoPortTransferFixture();
        var machine = new GameItem(HopperInterfaceItem.ItemId);
        fixture.Grid.Place(machine);
        fixture.Grid.Touch(machine, fixture.Controller);
        var item = new GameItem("apple") { unitCount = 7 };
        new GameGridInventory().Place(item);
        Assert.That(fixture.Store(machine, item).Status, Is.EqualTo(TerminalInsertionStatus.Success));
        var page = item.parentInventory;
        var target = new GameGridInventory();
        target.Place(new GameItem("outlet_hopper"));
        var container = new GameItem("container");
        (insideTarget ? target : new GameGridInventory()).Place(container);
        var nested = new GameGridInventory { Owner = container };
        target.SlotSearch = nested.SlotSearch = moving => new SlotMarker(nested, moving, null, moving.unitCount);

        var moved = fixture.Storage.ExportHopperItems(machine, target, id => id == "apple", keep, () => true, new HopperExport(), out _);

        Assert.That(moved, Is.EqualTo(expected));
        Assert.That(nested.childItems.Sum(root => root.unitCount), Is.EqualTo(expected));
        Assert.That(page.childItems.Sum(root => root.unitCount), Is.EqualTo(7 - expected));
    }

    [Test]
    public void HopperCanWithdrawFromAHealthyCellBesideAnUnavailableOne()
    {
        using var fixture = new IoPortTransferFixture();
        var machine = new GameItem(HopperInterfaceItem.ItemId);
        fixture.Grid.Place(machine);
        fixture.Grid.Touch(machine, fixture.Controller);
        var item = new GameItem("apple");
        new GameGridInventory().Place(item);
        Assert.That(fixture.Store(machine, item).Status, Is.EqualTo(TerminalInsertionStatus.Success));
        var unavailable = fixture.Left[0].childItem!;
        var drive = fixture.DriveCell!.parentInventory.GetParentItem();
        fixture.AddDriveNamedBay(drive).Place(unavailable);
        CellHealth.Set(unavailable, new CellHealthState(CellHealthStatus.Unavailable, CellUnavailableReason.InvalidLayout));
        Assert.That(fixture.Storage.Mount(machine).Network.StorageUnavailable, Is.True);
        var target = new GameGridInventory();
        target.SlotSearch = moving => new SlotMarker(target, moving);
        Assert.That(fixture.Storage.ExportHopperItems(machine, target, id => id == "apple", 0, () => true, new HopperExport(), out _), Is.EqualTo(1));
        Assert.That(item.parentInventory, Is.SameAs(target));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void HopperPlacesOnlyUnitsAboveKeepInAnEmptySlot(bool linkStaysActive)
    {
        using var fixture = new IoPortTransferFixture();
        var machine = fixture.AddTerminal();
        var item = new GameItem("apple") { unitCount = 7 };
        new GameGridInventory().Place(item);
        Assert.That(fixture.Store(machine, item).Status, Is.EqualTo(TerminalInsertionStatus.Success));
        var page = item.parentInventory;
        var target = new GameGridInventory();
        var linked = true;
        target.SlotSearch = moving =>
        {
            if (!ReferenceEquals(moving, item)) linked = linkStaysActive;
            return new SlotMarker(target, moving, null, moving.unitCount);
        };
        Assert.That(fixture.Storage.ExportHopperItems(machine, target, id => id == "apple", 2, () => linked, new HopperExport(), out _),
            Is.EqualTo(linkStaysActive ? 5 : 0));
        if (linkStaysActive) Assert.That(target.childItems[0].unitCount, Is.EqualTo(5));
        else Assert.That(target.childItems, Is.Empty);
        Assert.That(item.parentInventory, Is.SameAs(page));
        Assert.That(item.unitCount, Is.EqualTo(linkStaysActive ? 2 : 7));
    }

    [TestCase(true, false, 4, 2)]
    [TestCase(true, true, 0, 2)]
    [TestCase(false, false, 0, 0)]
    public void HopperSkipsBlockedRootsAndTransfersOtherMatchesUntilKeep(bool powered, bool blockApples, int movedApples, int movedPears)
    {
        using var fixture = new IoPortTransferFixture();
        var machine = fixture.AddTerminal();
        var first = new GameItem("apple") { unitCount = 2 };
        var second = new GameItem("apple") { unitCount = 4 };
        var pear = new GameItem("pear") { unitCount = 4 };
        foreach (var item in new[] { first, second, pear })
        {
            new GameGridInventory().Place(item);
            Assert.That(fixture.Store(machine, item).Status, Is.EqualTo(TerminalInsertionStatus.Success));
        }
        var target = new GameGridInventory();
        var apples = new GameItem("apple");
        var pears = new GameItem("pear");
        target.Place(apples);
        target.Place(pears);
        target.SlotSearch = item => ReferenceEquals(item, first) ? null :
            new SlotMarker(target, item, item.identifier == "pear" ? pears : apples, item.unitCount);
        fixture.Powered = powered;
        var moved = fixture.Storage.ExportHopperItems(machine, target, id => !blockApples || id != "apple", 2, () => true, new HopperExport(), out var unavailable);
        Assert.That(moved, Is.EqualTo(movedApples + movedPears));
        Assert.That(unavailable, Is.EqualTo(powered ? null : "hopper_interface_offline"));
        Assert.That(apples.unitCount, Is.EqualTo(1 + movedApples));
        Assert.That(pears.unitCount, Is.EqualTo(1 + movedPears));
        Assert.That(pear.unitCount, Is.EqualTo(4 - movedPears));
        Assert.That(first.unitCount, Is.EqualTo(2));
    }

    private static InventoryRootSink ExportSink(GameInventory target) =>
        new(target, wholeRootOnly: true, useNativeDragSearch: true, exportUnitLimit: 1);
}
