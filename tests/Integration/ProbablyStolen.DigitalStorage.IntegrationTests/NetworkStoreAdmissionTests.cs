using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Storage;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Platform.Api;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Energy;
using ProbablyStolen.DigitalStorage.Platform.Network;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class NetworkStoreAdmissionTests
{
    [Test]
    public void Store_MachineInAnotherComponent_IsListedAsTheSameRoot()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var drive = new GameItem(DriveItem.ItemId) { uniqueId = 45 };
        fixture.Grid.Place(drive);
        var cell = fixture.AddCellToSlot(fixture.AddDriveNamedBay(drive), 64);
        var content = fixture.AddRoot(cell, 83);

        Assert.That(fixture.Storage.StoreRefusals(terminal, new[] { drive }), Is.EqualTo(new string?[] { null }));
        var result = fixture.Storage.Store(terminal, new[] { drive }, null);

        Assert.That(result.Status, Is.EqualTo(TerminalInsertionStatus.Success));
        Assert.That(CellPages.CellOfStored(drive, out _), Is.SameAs(fixture.DriveCell));
        Assert.That(CellPages.CellOfStored(content, out _), Is.SameAs(cell));
        Assert.That(NativeCellResolver.GetCellItems(drive), Is.EqualTo(new[] { cell }));
        Assert.That(NativeNetworkScanner.CanAccessGrid(drive), Is.False);
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.EqualTo(new[] { drive }));

        var target = new GameGridInventory { Visible = true };
        target.SlotSearch = item => new SlotMarker(target, item, capacity: item.unitCount);
        var api = Facade(fixture, terminal);

        Assert.That(api.ExtractRoot(drive, 1, target, Actionable.Modulate, new PlayerSource("test")).Status, Is.EqualTo(StorageStatus.Done));
        Assert.That(target.childItems, Is.EqualTo(new[] { drive }));
        Assert.That(NativeCellResolver.GetCellItems(drive), Is.EqualTo(new[] { cell }));
        Assert.That(fixture.Roots(cell), Is.EqualTo(new[] { content }));
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.Empty);
    }

    [Test]
    public void Store_ControllerRetainsItsCacheThroughStorageAndExtraction()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var controller = new GameItem(ControllerItem.ItemId) { uniqueId = 45 };
        fixture.Grid.Place(controller);
        var balance = new NativeEnergyBalance(controller);
        Assert.That(balance.TryWrite(0, 37), Is.True);

        Assert.That(fixture.Storage.Store(terminal, new[] { controller }, null).Status, Is.EqualTo(TerminalInsertionStatus.Success));
        Assert.That(CellPages.CellOfStored(controller, out _), Is.SameAs(fixture.DriveCell));
        Assert.That(NativeNetworkScanner.CanAccessGrid(controller), Is.False);
        Assert.That(balance.TryRead(out var stored), Is.True);
        Assert.That(stored, Is.EqualTo(37));

        var target = new GameGridInventory { Visible = true };
        target.SlotSearch = item => new SlotMarker(target, item, capacity: item.unitCount);
        var result = Facade(fixture, terminal).ExtractRoot(controller, 1, target, Actionable.Modulate, new PlayerSource("test"));
        Assert.That(result.Status, Is.EqualTo(StorageStatus.Done));
        Assert.That(target.childItems, Is.EqualTo(new[] { controller }));
        Assert.That(balance.TryRead(out stored), Is.True);
        Assert.That(stored, Is.EqualTo(37));
    }

    [Test]
    public void Store_MachineNowInTargetComponent_KeepsItInTheOriginalGrid()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var machine = new GameItem(TerminalItem.ItemId);
        fixture.Grid.Place(machine);
        Assert.That(fixture.Storage.StoreRefusals(terminal, new[] { machine }), Is.EqualTo(new string?[] { null }));
        fixture.Grid.Touch(terminal, machine);

        Assert.That(fixture.Storage.StoreRefusals(terminal, new[] { machine }, checkCapacity: false),
            Is.EqualTo(new[] { NetworkStoreAdmission.NetworkMemberKey }));
        var result = fixture.Storage.Store(terminal, new[] { machine }, null);

        Assert.That(result.MessageKey, Is.EqualTo(NetworkStoreAdmission.NetworkMemberKey));
        Assert.That(machine.parentInventory, Is.SameAs(fixture.Grid));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Store_CellFromDriveBay_RequiresRemovingItFirst(bool sameComponent)
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var drive = new GameItem(DriveItem.ItemId);
        fixture.Grid.Place(drive);
        if (sameComponent) fixture.Grid.Touch(terminal, drive);
        var bay = fixture.AddDriveNamedBay(drive);
        var cell = fixture.AddCellToSlot(bay, 108);
        var content = fixture.AddRoot(cell, 109);

        Assert.That(fixture.Storage.StoreRefusals(terminal, new[] { cell }), Is.EqualTo(new[] { NetworkStoreAdmission.DriveBayKey }));
        Assert.That(fixture.Storage.Store(terminal, new[] { cell }, null).MessageKey, Is.EqualTo(NetworkStoreAdmission.DriveBayKey));
        Assert.That(bay.childItem, Is.SameAs(cell));
        bay.Expel(cell);
        fixture.Grid.Place(cell);

        Assert.That(fixture.Storage.Store(terminal, new[] { cell }, null).Status, Is.EqualTo(TerminalInsertionStatus.Success));
        Assert.That(CellPages.CellOfStored(cell, out _), Is.SameAs(fixture.DriveCell));
        Assert.That(CellPages.CellOfStored(content, out _), Is.SameAs(cell));
    }

    [Test]
    public void ApiInsert_UsesTheSameAdmissionAndRefusesAStoredAnchor()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var module = new GameItem("digital_storage.module_equal_distribution");
        fixture.Grid.Place(module);
        var api = Facade(fixture, terminal);
        var caller = new PlayerSource("test");

        Assert.That(api.Insert(fixture.Machine, 1, Actionable.Simulate, caller).Status, Is.EqualTo(StorageStatus.Rejected));
        Assert.That(api.Insert(fixture.DriveCell!, 1, Actionable.Modulate, caller).Status, Is.EqualTo(StorageStatus.Rejected));
        Assert.That(api.Insert(module, 1, Actionable.Simulate, caller).Status, Is.EqualTo(StorageStatus.Done));
        Assert.That(module.parentInventory, Is.SameAs(fixture.Grid));
        Assert.That(api.Insert(module, 1, Actionable.Modulate, caller).Status, Is.EqualTo(StorageStatus.Done));
        Assert.That(CellPages.CellOfStored(module, out _), Is.SameAs(fixture.DriveCell));
        fixture.AddRoot(fixture.DriveCell!, 498, terminal);
        Assert.That(api.Insert(fixture.Machine, 1, Actionable.Modulate, caller).Status, Is.EqualTo(StorageStatus.Unavailable));
    }

    [Test]
    public void Store_DestinationCellRemovedDuringDetach_ReturnsRootToItsOriginalGrid()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var source = new GameGridInventory();
        var item = new GameItem("digital_storage.cell_workbench");
        source.Place(item);
        var destination = fixture.DriveCell!;
        source.AfterExpel = _ => destination.parentInventory.Expel(destination);

        var result = fixture.Storage.Store(terminal, new[] { item }, null);

        Assert.That(result.StoredAmount, Is.Zero);
        Assert.That(item.parentInventory, Is.SameAs(source));
        Assert.That(source.childItems, Is.EqualTo(new[] { item }));
        Assert.That(fixture.Roots(destination), Is.Empty);
    }

    [Test]
    public void Insert_FixedComponentStaysWithPopulatedCellInEveryMode()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var fullCell = fixture.Left[0].childItem!;
        var content = fixture.AddRoot(fullCell, 123);
        var slot = fullCell.Slots[0];
        var component = slot.childItem!;
        component.RemovalProbe = () => false;
        var api = Facade(fixture, terminal);
        var caller = new PlayerSource("test");

        Assert.That(fixture.Storage.StoreRefusals(terminal, new[] { component }), Is.EqualTo(new[] { NetworkStoreAdmission.LockedSourceKey }));
        Assert.That(api.Insert(component, 1, Actionable.Simulate, caller).Status, Is.EqualTo(StorageStatus.Rejected));
        Assert.That(api.Insert(component, 1, Actionable.Modulate, caller).Status, Is.EqualTo(StorageStatus.Rejected));
        Assert.That(slot.childItem, Is.SameAs(component));
        Assert.That(fixture.Roots(fullCell), Is.EqualTo(new[] { content }));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Store_NativeCallbackChangesQuantity_DoesNotConfirmOriginalAmount(bool duringAttach)
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var source = new GameGridInventory();
        var root = new GameItem("digital_storage.module_equal_distribution") { unitCount = 2 };
        source.Place(root);
        if (duringAttach) root.onSlotAddItemFunc = (item, _, _) => item.unitCount = 1;
        else source.AfterExpel = item => item.unitCount = 1;

        var result = fixture.Storage.Store(terminal, new[] { root }, null);

        Assert.That(result.Status, Is.EqualTo(TerminalInsertionStatus.Failed));
        Assert.That(result.StoredAmount, Is.Zero);
        Assert.That(root.unitCount, Is.EqualTo(1));
        Assert.That(root.parentInventory, Is.SameAs(duringAttach ? CellPages.PageAt(fixture.DriveCell!, 1) : source));
        Assert.That(NativeItemMove.IsSafe(root), Is.True);
    }

    [Test]
    public void Store_DetachCallbackReturnsTheRoot_LeavesItsOriginalShape()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var source = new GameGridInventory();
        var shape = new GridShape(4, 3);
        var item = new GameItem("digital_storage.cell_workbench") { modifiedShape = shape };
        source.Place(item);
        source.AfterExpel = source.Place;

        var result = fixture.Storage.Store(terminal, new[] { item }, null);

        Assert.That(result.StoredAmount, Is.Zero);
        Assert.That(item.parentInventory, Is.SameAs(source));
        Assert.That(item.modifiedShape, Is.EqualTo(shape));
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.Empty);
    }

    [Test]
    public void Store_SourceBecomesChildOfDetachedRoot_DoesNotCreateParentCycleDuringRecovery()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var source = new GameGridInventory();
        var root = new GameItem("digital_storage.cell_workbench");
        source.Place(root);
        source.AfterExpel = _ =>
        {
            source.parent = root;
            fixture.DriveCell!.parentInventory.Expel(fixture.DriveCell);
        };

        var result = fixture.Storage.Store(terminal, new[] { root }, null);

        Assert.That(result.Status, Is.EqualTo(TerminalInsertionStatus.Failed));
        Assert.That(result.StoredAmount, Is.Zero);
        Assert.That(source.childItems, Is.Empty);
        Assert.That(root.parentInventory, Is.Null);
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.Empty);
    }

    private static NetworkStorageFacade Facade(IoPortTransferFixture fixture, GameItem terminal)
    {
        var access = new ExternalAccessScope(item => CellPages.CellOfStored(item, out _), _ => true,
            fixture.Storage.Compact, () => 0, () => true, _ => { });
        return new NetworkStorageFacade(fixture.Storage, terminal, access, new ApiThread(), _ => { }, () => { }, () => true);
    }

    [Test]
    public void Store_ModItems_StillRequireOwnershipOfTheRoot()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var module = new GameItem("digital_storage.module_equal_distribution");
        var unowned = new GameItem("digital_storage.cell_workbench") { Owned = false };
        fixture.Grid.Place(module);
        fixture.Grid.Place(unowned);
        var result = fixture.Storage.Store(terminal, new[] { unowned, module }, null);

        Assert.That(result.StoredAmount, Is.EqualTo(1));
        Assert.That(CellPages.CellOfStored(module, out _), Is.SameAs(fixture.DriveCell));
        Assert.That(unowned.parentInventory, Is.SameAs(fixture.Grid));
        Assert.That(fixture.Storage.CheckStoreAdmission(terminal, new[] { unowned }), Is.EqualTo(new[] { NetworkStoreAdmission.NotOwnedKey }));
    }
}
