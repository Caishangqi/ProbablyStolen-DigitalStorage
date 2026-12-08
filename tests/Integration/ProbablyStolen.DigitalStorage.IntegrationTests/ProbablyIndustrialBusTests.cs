using System;
using System.Collections.Generic;
using NUnit.Framework;
using ProbablyIndustrial;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Client;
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
        var plugin = new ProbablyIndustrialPlugin();
        var registration = new IntegrationRegistration("0.1.174", new Runtime(), plugin.PluginUid);
        plugin.Register(registration);
        Assert.That(registration.Failure, Is.Null);
        Assert.That(registration.InventorySource, Is.Not.Null);
        var sources = new NativeInventorySources();
        sources.Activate(plugin.PluginUid, registration.InventorySource!);
        var resolver = new BusTargetResolver(new ModText(), () => 0, sources);
        var machine = new FurnaceItem(42);
        var legacyFeed = new GameGridInventory { Owner = machine };
        var feed = new ChainFurnace.FeedGrid { Owner = machine };
        var manualStock = new ChainFurnace.ManualStock { Owner = machine };
        var unregisteredFeed = new ChainFurnace.FeedGrid { Owner = machine };
        var unloaderStock = new RobotUnloader.StockGrid { Owner = machine };
        machine.children.AddRange(new GameInventory[] { legacyFeed, feed, manualStock, unregisteredFeed, unloaderStock });
        FurnaceStacks.RegisterInput(feed);
        FurnaceStacks.RegisterStock(manualStock);
        FurnaceStacks.RegisterStock(unloaderStock);

        Assert.That(resolver.TryCreateKey(feed, kind, out var key, out _), Is.True);
        Assert.That(key, Is.EqualTo(BusTargetKey.Item(42, 1)));
        Assert.That(resolver.TryCreateKey(unregisteredFeed, kind, out _, out var refusal), Is.False);
        Assert.That(refusal, Is.EqualTo("bus_refuse_proxy_grid"));
        Assert.That(resolver.TryCreateKey(legacyFeed, kind, out _, out _), Is.True);
        Assert.That(resolver.TryCreateKey(manualStock, kind, out _, out _), Is.EqualTo(kind == IOBusKind.Import));
        Assert.That(resolver.TryCreateKey(unloaderStock, kind, out _, out _), Is.EqualTo(kind == IOBusKind.Import));

        var restored = new FurnaceItem(42);
        var restoredFeed = new ChainFurnace.FeedGrid { Owner = restored };
        restored.children.Add(new GameGridInventory { Owner = restored });
        restored.children.Add(restoredFeed);
        FurnaceStacks.RegisterInput(restoredFeed);
        resolver.RegisterDecodedTree(restored);
        Assert.That(resolver.TryResolve(key, kind, out var grid, out _), Is.True);
        Assert.That(grid, Is.SameAs(restoredFeed));

        sources.Withdraw(plugin.PluginUid);
        Assert.That(resolver.TryResolve(key, kind, out _, out var loss), Is.False);
        Assert.That(loss, Is.EqualTo(BusTargetLoss.NotGrid));
    }

    private sealed class FurnaceItem : GameItem
    {
        internal FurnaceItem(int id) : base("furnace") => uniqueId = id;
        public override List<GraphNodeStorage> children { get; } = new();
    }

    private sealed class Runtime : IDigitalStorageRuntime
    {
        public IGridHelper Grids => throw new InvalidOperationException();
        public IExternalAccess ExternalAccess => throw new InvalidOperationException();
        public ISlotMetricsProvider SlotMetrics => throw new InvalidOperationException();
    }
}
