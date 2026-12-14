using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using ProbablyIndustrial;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Networking;
using ProbablyStolen.DigitalStorage.Api.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Compat.ProbablyIndustrial;
using ProbablyStolen.DigitalStorage.Platform.Integration;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Logistics;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class ProbablyIndustrialBusTests
{
    [TestCase(IOBusKind.Import)]
    [TestCase(IOBusKind.Export)]
    public void FurnaceFeedGrid_LinksAndResolvesTheSameOrdinalAfterOwnerIsRecreated(IOBusKind kind)
    {
        var (plugin, sources) = ActivatePlugin();
        var resolver = new BusTargetResolver(new ModText(), () => 0, sources);
        var machine = new FurnaceItem(42);
        var feed = new ChainFurnace.FeedGrid { Owner = machine };
        var manualStock = new ChainFurnace.ManualStock { Owner = machine };
        var unregisteredFeed = new ChainFurnace.FeedGrid { Owner = machine };
        machine.children.AddRange(new GameInventory[] { feed, manualStock, unregisteredFeed });
        FurnaceStacks.RegisterInput(feed);
        FurnaceStacks.RegisterStock(manualStock);

        Assert.That(resolver.TryCreateKey(feed, kind, out var key, out _), Is.True);
        Assert.That(key, Is.EqualTo(BusTargetKey.Item(42, 0)));
        resolver.RegisterDecodedTree(machine);
        Assert.That(resolver.IsStackWatchTarget(key, kind, feed), Is.True);
        Assert.That(resolver.TryCreateKey(unregisteredFeed, kind, out _, out var refusal), Is.False);
        Assert.That(refusal, Is.EqualTo("bus_refuse_inventory_unavailable"));
        Assert.That(resolver.TryCreateKey(manualStock, kind, out _, out _), Is.EqualTo(kind == IOBusKind.Import));

        var restored = new FurnaceItem(42);
        var restoredFeed = new ChainFurnace.FeedGrid { Owner = restored };
        restored.children.Add(restoredFeed);
        FurnaceStacks.RegisterInput(restoredFeed);
        resolver.RegisterDecodedTree(restored);
        Assert.That(resolver.TryResolve(key, kind, out var grid, out _), Is.True);
        Assert.That(grid, Is.SameAs(restoredFeed));
        Assert.That(resolver.IsStackWatchTarget(key, kind, feed), Is.False);
        Assert.That(resolver.IsStackWatchTarget(key, kind, restoredFeed), Is.True);

        sources.Withdraw(plugin.PluginUid);
        Assert.That(resolver.TryResolve(key, kind, out _, out var loss), Is.False);
        Assert.That(loss, Is.EqualTo(BusTargetLoss.TargetInaccessible));
    }

    [Test]
    public void RobotRepairMetal_OnlyExportsToItsRegisteredPanelInventory()
    {
        var (plugin, sources) = ActivatePlugin();
        var resolver = new BusTargetResolver(new ModText(), () => 0, sources);
        var unloader = new FurnaceItem(52, "taotie.probably_industrial.robot_unloader");
        var repair = new GameGridInventory { Owner = unloader };
        var otherInput = new GameGridInventory { Owner = unloader };
        var stock = new RobotUnloader.StockGrid { Owner = unloader };
        var panel = new MachineryPanel { content = new MachineryIntake { content = repair } };
        unloader.contentWindow = new PixelWindow { childElement = new MachineryPanelRow { RepairMetal = panel } };
        unloader.children.AddRange(new GameInventory[] { otherInput, repair, stock });
        resolver.RegisterDecodedTree(unloader);

        Assert.That(resolver.TryCreateKey(repair, IOBusKind.Export, out _, out _), Is.False);
        FurnaceStacks.RegisterInput(repair);
        FurnaceStacks.RegisterInput(otherInput);
        FurnaceStacks.RegisterStock(stock);

        Assert.That(resolver.TryCreateKey(repair, IOBusKind.Export, out var key, out _), Is.True);
        Assert.That(resolver.TryResolve(key, IOBusKind.Export, out var target, out _), Is.True);
        Assert.That(target, Is.SameAs(repair));
        Assert.That(BusInventoryEligibility.CanReceiveExport(repair, sources), Is.True);
        repair.InsertLocked = true;
        Assert.That(BusInventoryEligibility.CanReceiveExport(repair, sources), Is.False);
        Assert.That(resolver.TryCreateKey(repair, IOBusKind.Import, out _, out _), Is.False);
        Assert.That(sources.Classify(repair, InventoryUse.TerminalStore).Decision, Is.EqualTo(InventoryTargetDecision.Denied));
        Assert.That(resolver.TryCreateKey(otherInput, IOBusKind.Export, out _, out _), Is.False);
        Assert.That(resolver.TryCreateKey(stock, IOBusKind.Import, out _, out _), Is.True);
        Assert.That(resolver.TryCreateKey(stock, IOBusKind.Export, out _, out _), Is.False);
        sources.Withdraw(plugin.PluginUid);
        Assert.That(resolver.TryResolve(key, IOBusKind.Export, out _, out var loss), Is.False);
        Assert.That(loss, Is.EqualTo(BusTargetLoss.TargetInaccessible));
    }

    [Test]
    public void InventoryOrdinals_AppendOtherInventoriesWithoutEnteringThemOrChildItems()
    {
        var resolver = new BusTargetResolver(new ModText(), () => 0);
        var machine = new FurnaceItem(42);
        var first = new GameInventory { Owner = machine };
        var nested = new FurnaceItem(1);
        first.Place(nested);
        nested.children.Add(new GameGridInventory { Owner = nested });
        var oldGrid = new ChainFurnace.FeedGrid { Owner = machine };
        var slot = new GameSlotInventory { Owner = machine };
        var scroll = new GameGridScrollableInventory { Owner = machine };
        machine.children.AddRange(new GameInventory[] { first, oldGrid, scroll, slot });
        resolver.RegisterDecodedTree(machine);

        Assert.That(BusTargetResolver.OwnGrids(machine), Is.EqualTo(new[] { oldGrid, slot, first, scroll }));
        Assert.That(resolver.TryResolve(BusTargetKey.Item(42, 0), IOBusKind.Import, out var previous, out _), Is.True);
        Assert.That(previous, Is.SameAs(oldGrid));
        Assert.That(resolver.TryCreateKey(scroll, IOBusKind.Export, out var key, out _), Is.True);
        Assert.That(key, Is.EqualTo(BusTargetKey.Item(42, 3)));
        Assert.That(resolver.TryResolve(key, IOBusKind.Export, out var current, out _), Is.True);
        Assert.That(current, Is.SameAs(scroll));
    }

    [Test]
    public void IndustrialRules_ClassifiesSharedPortAndCountsBackingStockOnlyOnce()
    {
        var port = new GameGridInventory();
        var stock = new ChainFurnace.ManualStock();
        var backing = new GameItem("ore") { unitCount = 8 };
        var offer = new GameItem("ore");
        stock.Place(backing);
        port.Place(offer);
        var ports = new ConditionalWeakTable<GameInventory, GameGridInventory[]>();
        ports.Add(port, new GameGridInventory[] { stock, stock });
        var allowExpel = true;
        var rules = new IndustrialInventoryRules(typeof(RobotUnloader.StockGrid), typeof(ChainFurnace.ManualStock),
            inventory => ReferenceEquals(inventory, stock), inventory => ReferenceEquals(inventory, stock),
            root => new GameItem(root.identifier), root => ReferenceEquals(root, backing), root => ReferenceEquals(root, offer),
            root => ReferenceEquals(root, offer), (_, _) => allowExpel, ports, typeof(ChainFurnace.FeedGrid), _ => false);

        Assert.That(rules.Classify(port, InventoryUse.BusImport), Is.EqualTo(InventoryTargetDecision.Managed));
        Assert.That(rules.Classify(port, InventoryUse.BusExport), Is.EqualTo(InventoryTargetDecision.Denied));
        Assert.That(rules.GetTransfer(offer, automated: true), Is.EqualTo(InventoryTransferMode.Refused));
        Assert.That(rules.GetImportStock(port, "ore"), Is.EqualTo(8));
        Assert.That(rules.GetTransfer(backing, automated: true), Is.EqualTo(InventoryTransferMode.Refused));
        Assert.That(rules.GetTransfer(backing, automated: false), Is.EqualTo(InventoryTransferMode.Singles));
        using var reservation = rules.Reserve(backing);
        Assert.That(reservation, Is.Not.Null);
        Assert.That(rules.Reserve(backing), Is.Null);
        Assert.That(rules.CreateUnit(backing)?.parentInventory, Is.Null);
        Assert.That(backing.unitCount, Is.EqualTo(8));
        allowExpel = false;
        Assert.That(rules.TryReadOffer(offer, out _), Is.False);
    }

    internal static (ProbablyIndustrialPlugin Plugin, InventoryPolicies Policies) ActivatePlugin(InventoryPolicies? policies = null)
    {
        var plugin = new ProbablyIndustrialPlugin();
        var registration = new IntegrationRegistration("0.1.219", new Runtime(), plugin.PluginUid);
        plugin.Register(registration);
        Assert.That(registration.Failure, Is.Null);
        policies ??= new InventoryPolicies();
        InventoryPolicyFixture.Freeze(policies, plugin.RegisterContent, plugin.RequiredModId, plugin.PluginUid);
        policies.Activate(plugin.PluginUid, () => true);
        return (plugin, policies);
    }

    internal sealed class FurnaceItem : GameItem
    {
        internal FurnaceItem(int id, string itemId = "taotie.probably_industrial.chain_furnace") : base(itemId) => uniqueId = id;
        public override List<GraphNodeStorage> children { get; } = new();
    }

    private sealed class Runtime : IDigitalStorageRuntime
    {
        public IGridHelper Grids => throw new InvalidOperationException();
        public IExternalAccess ExternalAccess => throw new InvalidOperationException();
    }
}
