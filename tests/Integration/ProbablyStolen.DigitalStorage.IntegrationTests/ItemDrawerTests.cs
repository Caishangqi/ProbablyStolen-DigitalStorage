using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Networking;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Storage;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Compat.ItemDrawer;
using ProbablyStolen.DigitalStorage.Platform.Api;
using ProbablyStolen.DigitalStorage.Platform.Integration;
using ProbablyStolen.DigitalStorage.Platform.Logistics;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class ItemDrawerTests
{
    private int _nextId;
    private bool _depositWorks;
    private bool _debits;
    private bool _depositFails;
    private bool _losesUnits;
    private bool _stockUnreadable;
    private int _withdrawals;

    [SetUp]
    public void SetUp()
    {
        (_nextId, _depositWorks, _debits, _withdrawals) = (700, true, true, 0);
        (_depositFails, _losesUnits, _stockUnreadable) = (false, false, false);
        ModHelper.Exposed["item_drawer:stored"] = (Func<GameItem, GameItem>)(drawer => _stockUnreadable && _withdrawals == 1
            ? throw new InvalidOperationException("Synthetic read failure.") : Stock(drawer)!);
        ModHelper.Exposed["item_drawer:withdraw"] = (Func<GameItem, int, (GameItem item, bool stays)>)((drawer, amount) =>
        {
            _withdrawals++;
            var stock = Stock(drawer);
            if (stock == null) return (null!, false);
            if (stock.unitCount <= amount && _debits)
            {
                stock.parentInventory.Expel(stock);
                return (stock, false);
            }
            if (_debits) stock.unitCount -= amount;
            if (_losesUnits) return (null!, false);
            return (new GameItemElement(stock.identifier) { uniqueId = _nextId++, unitCount = amount, AllowDetachedDestroy = true }, true);
        });
        ModHelper.Exposed["item_drawer:deposit"] = (Func<GameItem, GameItem, bool>)((drawer, unit) =>
        {
            if (_depositFails) throw new InvalidOperationException("Synthetic deposit failure.");
            if (!_depositWorks) return false;
            if (Stock(drawer) is { } stock)
            {
                stock.unitCount += unit.unitCount;
                unit.unitCount = 0;
            }
            else drawer.Slots[0].Place(unit);
            return true;
        });
    }

    [TearDown]
    public void TearDown()
    {
        ModHelper.Exposed.Clear();
        ItemMouseDragHandler.current = null;
    }

    [Test]
    public void TerminalStore_TakesEveryItemOutOfTheDrawer()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        Activate(fixture.Storage.InventoryPolicies);
        var (shelf, drawer) = Drawer(units: 5);

        Assert.That(fixture.Storage.StoreRefusals(terminal, new[] { drawer }, amount: 1), Is.EqualTo(new string?[] { null }));
        Assert.That(_withdrawals, Is.Zero, "hovering must not change the drawer");
        var result = fixture.Storage.Store(terminal, new[] { drawer }, operation: null, amount: 1);

        Assert.That((result.Status, result.StoredAmount), Is.EqualTo((TerminalInsertionStatus.Success, 5L)));
        Assert.That(fixture.Roots(fixture.DriveCell!).Select(item => (item.identifier, item.unitCount)),
            Is.EqualTo(Enumerable.Repeat(("ore", 1), 5)));
        Assert.That(Stock(drawer), Is.Null);
        Assert.That(drawer.parentInventory, Is.SameAs(shelf), "the drawer mod removes its own empty drawer");
    }

    [Test]
    public void TerminalStore_FromTheDrawerWindowTakesTheDraggedAmount()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        Activate(fixture.Storage.InventoryPolicies);
        var (_, drawer) = Drawer(units: 5);

        var result = fixture.Storage.Store(terminal, new[] { Stock(drawer)! }, operation: null, amount: 2);

        Assert.That(result.StoredAmount, Is.EqualTo(2));
        Assert.That(Stock(drawer)!.unitCount, Is.EqualTo(3));
        Assert.That(fixture.Roots(fixture.DriveCell!).Select(item => item.unitCount), Is.EqualTo(new[] { 1, 1 }));
    }

    [Test]
    public void ItemsWithoutRoom_StayInTheDrawer()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        Activate(fixture.Storage.InventoryPolicies);
        var (_, drawer) = Drawer(units: 9, id: "test.material");
        fixture.AddRoot(fixture.DriveCell!, 52).unitCount = 4087;

        var result = fixture.Storage.Store(terminal, new[] { drawer }, operation: null);

        Assert.That((result.StoredAmount, result.MessageKey), Is.EqualTo((1L, "terminal_storage_inserted_partial")));
        Assert.That(Stock(drawer)!.unitCount, Is.EqualTo(8));

        var taken = _withdrawals;
        Assert.That(fixture.Storage.Store(terminal, new[] { drawer }, operation: null).StoredAmount, Is.Zero);
        Assert.That(_withdrawals, Is.EqualTo(taken), "a full network must not take items out and back");
    }

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void AUnitNeitherSideTakes_GoesToTheStoreAndStopsTheIntegration(bool outside, bool throws)
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var policies = fixture.Storage.InventoryPolicies;
        Activate(policies);
        var (_, drawer) = Drawer(units: 3);
        var existing = fixture.AddRoot(fixture.DriveCell!, 52);
        ((GameGridInventory)existing.parentInventory).PlacementProbe = _ => _withdrawals == 0;
        (_depositWorks, _depositFails) = (false, throws);
        var spilled = new List<GameItem>();
        GameInventory? target = null;
        GraphUtils.EmporiumAdded = (inventory, item) =>
        {
            target = inventory;
            spilled.Add(item);
        };
        MapUIManager.Instance = new MapUIManager { IsOutside = outside };
        try
        {
            var result = fixture.Storage.Store(terminal, new[] { drawer }, operation: null);

            Assert.That((result.Status, result.StoredAmount), Is.EqualTo((TerminalInsertionStatus.Failed, 0L)));
            Assert.That(spilled.Select(item => item.unitCount), Is.EqualTo(new[] { 1 }));
            Assert.That(Stock(drawer)!.unitCount, Is.EqualTo(2));
            Assert.That(policies.IsContainer(drawer), Is.False);
            Assert.That(target, Is.SameAs(outside ? EmporiumEntry.Instance.invElement : EmporiumEntry.Instance.backInvinvElement));
        }
        finally { (GraphUtils.EmporiumAdded, MapUIManager.Instance) = (null, null!); }
    }

    [Test]
    public void AUnitTheDrawerDidNotPayFor_IsNotStored()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        Activate(fixture.Storage.InventoryPolicies);
        var (_, drawer) = Drawer(units: 3);
        _debits = false;

        var result = fixture.Storage.Store(terminal, new[] { drawer }, operation: null);

        Assert.That((result.Status, result.StoredAmount), Is.EqualTo((TerminalInsertionStatus.Failed, 0L)));
        Assert.That(Stock(drawer)!.unitCount, Is.EqualTo(3));
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.Empty);
    }

    [Test]
    public void AUnitLostWhileTakingIt_StopsAfterTheFirst()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var policies = fixture.Storage.InventoryPolicies;
        Activate(policies);
        var (_, drawer) = Drawer(units: 5);
        _losesUnits = true;

        var result = fixture.Storage.Store(terminal, new[] { drawer }, operation: null);

        Assert.That((result.Status, result.StoredAmount), Is.EqualTo((TerminalInsertionStatus.Failed, 0L)));
        Assert.That(_withdrawals, Is.EqualTo(1));
        Assert.That(policies.IsContainer(drawer), Is.False);
    }

    [Test]
    public void AFailureAfterTakingAUnit_PutsItBack()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        Activate(fixture.Storage.InventoryPolicies);
        var (_, drawer) = Drawer(units: 5);
        _stockUnreadable = true;

        var result = fixture.Storage.Store(terminal, new[] { drawer }, operation: null);

        Assert.That((result.Status, result.StoredAmount), Is.EqualTo((TerminalInsertionStatus.Failed, 0L)));
        Assert.That(Stock(drawer)!.unitCount, Is.EqualTo(5));
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.Empty);
    }

    [Test]
    public void AUnitOutsideTheBusFilter_ReturnsToTheDrawer()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var policies = fixture.Storage.InventoryPolicies;
        Activate(policies);
        var (shelf, drawer) = Drawer(units: 3);
        var match = policies.Inspect(drawer, automated: true);
        var request = new StorageService.ImportRequest(3, match, shelf, StorageService.ImportIdentity(drawer, match), admits: _ => false);

        var result = fixture.Storage.Store(terminal, new[] { drawer }, operation: null,
            imports: new Dictionary<GameItem, StorageService.ImportRequest> { [drawer] = request });

        Assert.That((result.Status, result.StoredAmount), Is.EqualTo((TerminalInsertionStatus.Rejected, 0L)));
        Assert.That((_withdrawals, Stock(drawer)!.unitCount), Is.EqualTo((1, 3)));
        Assert.That(policies.IsContainer(drawer), Is.True);
    }

    [Test]
    public void TheFloor_CountsLooseItemsAndDrawersTogether()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var policies = fixture.Storage.InventoryPolicies;
        Activate(policies);
        var (shelf, drawer) = Drawer(units: 4);
        shelf.Place(new GameItemElement("ore") { uniqueId = _nextId++, unitCount = 2 });
        var match = policies.Inspect(drawer, automated: true);
        var request = new StorageService.ImportRequest(4, match, shelf, StorageService.ImportIdentity(drawer, match), sourceFloor: 3);

        var result = fixture.Storage.Store(terminal, new[] { drawer }, operation: null,
            imports: new Dictionary<GameItem, StorageService.ImportRequest> { [drawer] = request });

        Assert.That(result.StoredAmount, Is.EqualTo(3));
        Assert.That(Stock(drawer)!.unitCount, Is.EqualTo(1));
    }

    [Test]
    public void ApiInsert_StoresTheDrawerItselfAndReportsItAfterAListenerFails()
    {
        using var fixture = new IoPortTransferFixture();
        Activate(fixture.Storage.InventoryPolicies);
        var access = new ExternalAccessScope(item => CellPages.CellOfStored(item, out _), _ => true,
            fixture.Storage.QueuePageCleanup, () => 0, () => true, _ => { });
        var api = new NetworkStorageFacade(fixture.Storage, fixture.AddTerminal(), access, new ApiThread(), _ => { }, () => true);
        var caller = ActionSource.OfMod("test");
        var (_, drawer) = Drawer(units: 5);
        fixture.Storage.Stored += (_, _) => throw new InvalidOperationException("Synthetic listener failure.");

        Assert.That(api.Insert(drawer, 1, Actionable.Simulate, caller), Is.EqualTo(new StorageResult(1, StorageStatus.Done)));
        Assert.That(api.Insert(drawer, 1, Actionable.Modulate, caller), Is.EqualTo(new StorageResult(1, StorageStatus.Done)));

        Assert.That(fixture.Roots(fixture.DriveCell!), Is.EqualTo(new[] { drawer }));
        Assert.That((_withdrawals, Stock(drawer)!.unitCount), Is.EqualTo((0, 5)));
    }

    [Test]
    public void ImportBus_StoresItsBudgetAndKeepsTheFloor()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var policies = fixture.Storage.InventoryPolicies;
        Activate(policies);
        var (shelf, drawer) = Drawer(units: 6);
        var match = policies.Inspect(drawer, automated: true);

        StorageService.ImportRequest Request(int amount, int floor) => new(amount, match, shelf,
            StorageService.ImportIdentity(drawer, match), sourceFloor: floor);
        TerminalInsertionResult Import(int amount, int floor) => fixture.Storage.Store(terminal, new[] { drawer }, operation: null,
            imports: new Dictionary<GameItem, StorageService.ImportRequest> { [drawer] = Request(amount, floor) });

        Assert.That(Import(2, 0).StoredAmount, Is.EqualTo(2));
        Assert.That(Import(4, 3).StoredAmount, Is.EqualTo(1));
        Assert.That(Stock(drawer)!.unitCount, Is.EqualTo(3));
        Assert.That(fixture.Roots(fixture.DriveCell!).Select(item => item.unitCount), Is.All.EqualTo(1));
    }

    [Test]
    public void Inspect_LeavesEmptyDraggedAndForeignPartsAlone()
    {
        var policies = new InventoryPolicies();
        Activate(policies);
        var (_, empty) = Drawer(units: 0);
        var (_, drawer) = Drawer(units: 3);
        var linkPart = new GameItemElement("hopper") { uniqueId = 90 };
        drawer.Slots[0].childItems.Add(linkPart);
        linkPart.parentInventory = drawer.Slots[0];

        Assert.That(policies.Inspect(empty, automated: true).Transfer, Is.EqualTo(InventoryTransferMode.Refused));
        Assert.That(policies.Inspect(linkPart, automated: false).Transfer, Is.EqualTo(InventoryTransferMode.Refused));
        Assert.That(policies.Inspect(drawer, automated: true).Stock, Is.SameAs(Stock(drawer)));
        ItemMouseDragHandler.current = new ItemMouseDragHandler { Dragged = drawer };
        Assert.That(policies.Inspect(drawer, automated: true).Transfer, Is.EqualTo(InventoryTransferMode.Refused));
    }

    [Test]
    public void ADrawerInAProtectedInventory_IsLeftAlone()
    {
        var policies = new InventoryPolicies();
        var plugin = Activate(policies);
        InventoryPolicyFixture.Freeze(policies, batch =>
        {
            plugin.RegisterContent(batch);
            InventoryPolicyFixture.Register(batch, "vault", new InventoryScope("test:vault", owningItemIds: new[] { "vault" }));
        });
        policies.Activate(plugin.PluginUid, () => true);
        var (shelf, drawer) = Drawer(units: 3);
        Assert.That(policies.Inspect(drawer, automated: true).Stock, Is.SameAs(Stock(drawer)));

        shelf.Expel(drawer);
        var vault = new GameSlotInventory { Owner = new GameItemElement("vault") { uniqueId = 91 } };
        vault.Place(drawer);

        Assert.That(policies.Inspect(drawer, automated: true).Decision, Is.EqualTo(InventoryTargetDecision.Denied));
        Assert.That(policies.Inspect(drawer, automated: false).Decision, Is.EqualTo(InventoryTargetDecision.Denied));
    }

    [Test]
    public void WhileTheSwitchIsOff_TheDrawerIsStoredWholeAndItsWindowIsProtected()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var policies = fixture.Storage.InventoryPolicies;
        policies.Withdraw(Activate(policies).PluginUid);
        var (_, drawer) = Drawer(units: 5);

        Assert.That(fixture.Storage.Store(terminal, new[] { Stock(drawer)! }, operation: null).StoredAmount, Is.Zero);
        Assert.That(fixture.Storage.Store(terminal, new[] { drawer }, operation: null).StoredAmount, Is.EqualTo(1));
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.EqualTo(new[] { drawer }));
        Assert.That(Stock(drawer)!.unitCount, Is.EqualTo(5));
    }

    [Test]
    public void AfterAFailure_BusesSkipTheDrawerAndThePlayerStoresItWhole()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var policies = fixture.Storage.InventoryPolicies;
        Activate(policies);
        var (_, drawer) = Drawer(units: 5);
        _losesUnits = true;
        fixture.Storage.Store(terminal, new[] { drawer }, operation: null);
        policies.AdvanceRun();

        Assert.That(policies.Inspect(drawer, automated: true).Decision, Is.EqualTo(InventoryTargetDecision.Denied));
        Assert.That(policies.Inspect(new GameItemElement("ore") { uniqueId = 92 }, automated: true).Claimed, Is.False);
        Assert.That(fixture.Storage.Store(terminal, new[] { drawer }, operation: null).StoredAmount, Is.EqualTo(1));
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.EqualTo(new[] { drawer }));
    }

    [Test]
    public void WhileTheSwitchIsOff_BusesTreatTheDrawerAsAnOrdinaryItem()
    {
        var policies = new InventoryPolicies();
        policies.Withdraw(Activate(policies).PluginUid);

        Assert.That(policies.Inspect(Drawer(units: 5).Drawer, automated: true).Claimed, Is.False);
    }

    [Test]
    public void MissingService_TurnsTheIntegrationOff()
    {
        ModHelper.Exposed.Remove("item_drawer:deposit");
        var plugin = new ItemDrawerPlugin();
        var registration = new IntegrationRegistration("0.11.3", new Runtime(), plugin.PluginUid);

        plugin.Register(registration);

        Assert.That(registration.Failure, Is.EqualTo("item_drawer_services_missing"));
    }

    [Test]
    public void ItemsAddedInsideAContainer_WakeTheImportSlotOfItsShelf()
    {
        var marked = new List<int>();
        var subscriptions = new BusTargetSubscriptions((_, slot, _) => marked.Add(slot), new BusTransferScope());
        const BusWatchEvents events = BusWatchEvents.Add | BusWatchEvents.ChangeAmount;
        var bus = new GameItem("bus");
        var (shelf, inside) = (new GameGridInventory(), new GameGridInventory());
        subscriptions.Ensure(shelf, bus, 1, events, IOBusKind.Import);
        subscriptions.EnsureContents(bus, 1, new[] { inside }, events, IOBusKind.Import);

        inside.onSlotChangeAmountItemFunc!(new GameItem("ore"), inside, null);
        Assert.That(marked, Is.EqualTo(new[] { 1 }));

        subscriptions.EnsureContents(bus, 1, Array.Empty<GameInventory>(), events, IOBusKind.Import);
        Assert.That(inside.onSlotChangeAmountItemFunc, Is.Null);
        subscriptions.EnsureContents(bus, 1, new[] { inside }, events, IOBusKind.Import);
        subscriptions.Release(bus, 1);
        Assert.That(inside.onSlotChangeAmountItemFunc, Is.Null);
        Assert.That(shelf.onSlotChangeAmountItemFunc, Is.Null);
    }

    private static GameItem? Stock(GameItem drawer) => drawer.identifier == "item_drawer"
        ? drawer.Slots[0].childItems.FirstOrDefault(item => item.identifier != "hopper") : null;

    private (GameGridInventory Shelf, GameItem Drawer) Drawer(int units, string id = "ore")
    {
        var shelf = new GameGridInventory();
        var drawer = new GameItemElement("item_drawer") { uniqueId = _nextId++ };
        var inside = new GameSlotInventory { Owner = drawer };
        drawer.Slots.Add(inside);
        shelf.Place(drawer);
        if (units > 0) inside.Place(new GameItemElement(id) { uniqueId = _nextId++, unitCount = units, AllowDetachedDestroy = true });
        return (shelf, drawer);
    }

    private static ItemDrawerPlugin Activate(InventoryPolicies policies)
    {
        var plugin = new ItemDrawerPlugin();
        var registration = new IntegrationRegistration("0.11.3", new Runtime(), plugin.PluginUid);
        plugin.Register(registration);
        Assert.That(registration.Failure, Is.Null);
        InventoryPolicyFixture.Freeze(policies, plugin.RegisterContent, plugin.RequiredModId, plugin.PluginUid);
        policies.Activate(plugin.PluginUid, () => true);
        return plugin;
    }

    private sealed class Runtime : IDigitalStorageRuntime
    {
        public IGridLookup Grids => throw new InvalidOperationException();
        public IExternalAccess ExternalAccess => throw new InvalidOperationException();
    }
}
