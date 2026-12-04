using System;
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
        var sink = new InventoryRootSink(target, wholeRootOnly: true, useNativeDragSearch: true);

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

    private sealed class ScrollableMachineInput : GameGridScrollableInventory
    {
        internal Func<GameItem, SlotMarker?> Search { get; set; } = null!;
        internal override SlotMarker? TryFindOneValidInventorySlot(GameItem item) => Search(item);
    }

    private static TransferStep ProbeExport(GameInventory target) => ExportSink(target).Accept(Root, Actionable.Simulate, Player);

    [TestCase(HopperHelper.FILTER_ALLOW, 5, 0)]
    [TestCase(HopperHelper.FILTER_BLOCK, 0, 3)]
    [TestCase(HopperHelper.FILTER_ALL, 5, 3)]
    public void InterfaceDepositsBufferCargoThenWithdrawsUsingTheIntakeSettings(int mode, int apples, int pears)
    {
        using var fixture = new IoPortTransferFixture();
        var machine = new GameItem(HopperInterfaceItem.ItemId);
        fixture.Grid.Place(machine);
        fixture.Grid.Touch(machine, fixture.Controller);
        var buffer = new GameGridInventory();
        var apple = new GameItem("apple") { unitCount = 7 };
        var pear = new GameItem("pear") { unitCount = 5 };
        buffer.Place(apple);
        buffer.Place(pear);
        Assert.That(fixture.Storage.Store(machine, buffer.childItems.ToArray(), null).StoredAmount, Is.EqualTo(12));
        Assert.That(buffer.childItems, Is.Empty);

        var intake = new GameItem(HopperHelper.INTAKE_ID);
        intake.modifiedState.GetTag("HOPPER_FILTER_MODE_INT").Enable().SetInt(mode);
        intake.modifiedState.GetTag("HOPPER_FILTER_STRING").Enable().SetString("apple");
        intake.modifiedState.GetTag("HOPPER_KEEP_INT").Enable().SetInt(2);
        Assert.That(HopperInterfaceItem.ReadExportFilter(intake), Is.Null);
        intake.modifiedState.GetTag(HopperInterfaceItem.EnabledTag).Enable();
        var output = new GameGridInventory();
        output.SlotSearch = item => new SlotMarker(output, item, null, item.unitCount);
        var moved = fixture.Storage.ExportHopperItems(machine, output, HopperInterfaceItem.ReadExportFilter(intake)!,
            HopperHelper.GetKeep(intake), () => true, out _);
        Assert.That(moved, Is.EqualTo(apples + pears));
        Assert.That(output.childItems.Where(i => i.identifier == "apple").Sum(i => i.unitCount), Is.EqualTo(apples));
        Assert.That(output.childItems.Where(i => i.identifier == "pear").Sum(i => i.unitCount), Is.EqualTo(pears));
        Assert.That(apple.unitCount, Is.EqualTo(7 - apples));
        Assert.That(pear.unitCount, Is.EqualTo(5 - pears));
    }

    [Test]
    public void HopperDetectsAnUnaccountedCountChangeDuringNativePlacement()
    {
        using var fixture = new IoPortTransferFixture();
        var machine = fixture.AddTerminal();
        var item = new GameItem("apple") { unitCount = 3 };
        new GameGridInventory().Place(item);
        Assert.That(fixture.Store(machine, item).Status, Is.EqualTo(TerminalInsertionStatus.Success));
        var target = new GameGridInventory { AfterAccept = accepted => accepted.unitCount++ };
        target.SlotSearch = moving => new SlotMarker(target, moving, null, moving.unitCount);
        var operation = new TransferOperation(1, "hopper_export", 63);
        Action export = () => fixture.Storage.ExportHopperItems(machine, target, _ => true, 0, () => true, out _, operation);
        Assert.Throws<InvalidOperationException>(export);
        Assert.That(operation.Unowned, Is.True);
        Assert.That(operation.ExceptionType, Is.EqualTo(nameof(InvalidOperationException)));
    }

    [Test]
    public void MoveAllStopsWhenTheOutletFillsAndCanUseNewSpaceOnTheNextClick()
    {
        using var fixture = new IoPortTransferFixture();
        var machine = fixture.AddTerminal();
        for (var i = 0; i < 96; i++)
        {
            var item = new GameItem("apple");
            new GameGridInventory().Place(item);
            Assert.That(fixture.Store(machine, item).Status, Is.EqualTo(TerminalInsertionStatus.Success));
        }
        var target = new GameGridInventory();
        var capacity = 12;
        var attempts = 0;
        target.CapacityProbe = () => target.childItems.Count < capacity;
        target.SlotSearch = item =>
        {
            attempts++;
            Assert.That(target.childItems.Count, Is.LessThan(capacity));
            return new SlotMarker(target, item);
        };
        int Run() => fixture.Storage.ExportHopperItems(machine, target, _ => true, 0, () => true, out _);
        Assert.That(Run(), Is.EqualTo(12));
        Assert.That(Run(), Is.Zero);
        capacity = 100;
        Assert.That(Run(), Is.EqualTo(63));
        Assert.That(Run(), Is.EqualTo(21));
        Assert.That(attempts, Is.EqualTo(96));
        Assert.That(target.childItems.Count, Is.EqualTo(96));
    }

    [TestCase(127, 0)]
    [TestCase(40, 87)]
    public void HopperSharesThe63UnitLimitAcrossStacksAndResetsItOnTheNextActivation(int apples, int pears)
    {
        using var fixture = new IoPortTransferFixture();
        var machine = fixture.AddTerminal();
        foreach (var (id, count) in new[] { ("apple", apples), ("pear", pears) })
        {
            if (count == 0) continue;
            var item = new GameItem(id) { unitCount = count };
            new GameGridInventory().Place(item);
            Assert.That(fixture.Store(machine, item).Status, Is.EqualTo(TerminalInsertionStatus.Success));
        }
        var target = new GameGridInventory();
        target.SlotSearch = item => new SlotMarker(target, item, null, item.unitCount);
        foreach (var expected in new[] { 63, 63, 1, 0 })
            Assert.That(fixture.Storage.ExportHopperItems(machine, target, _ => true, 0, () => true, out _), Is.EqualTo(expected));
        Assert.That(target.childItems.Where(item => item.identifier == "apple").Sum(item => item.unitCount), Is.EqualTo(apples));
        Assert.That(target.childItems.Where(item => item.identifier == "pear").Sum(item => item.unitCount), Is.EqualTo(pears));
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

        var moved = fixture.Storage.ExportHopperItems(machine, target, id => id == "apple", keep, () => true, out _);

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
        Assert.That(fixture.Storage.ExportHopperItems(machine, target, id => id == "apple", 0, () => true, out _), Is.EqualTo(1));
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
        Assert.That(fixture.Storage.ExportHopperItems(machine, target, id => id == "apple", 2, () => linked, out _),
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
        var moved = fixture.Storage.ExportHopperItems(machine, target, id => !blockApples || id != "apple", 2, () => true, out var unavailable);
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
