using System;
using System.Collections.Generic;
using System.Linq;
using AutomationCore;
using HarmonyLib;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Networking;
using ProbablyStolen.DigitalStorage.Api.Storage;
using ProbablyStolen.DigitalStorage.Compat.AutomationCore;
using ProbablyStolen.DigitalStorage.Platform.Integration;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class AutomationCoreStackTests
{
    private readonly List<GameItem> _created = new();

    [SetUp]
    public void SetUp() => DirectoryMaster.CreateItem = id =>
    {
        var unit = new GameItemElement(id) { uniqueId = 500 + _created.Count, AllowDetachedDestroy = true };
        _created.Add(unit);
        return unit;
    };

    [TearDown]
    public void TearDown()
    {
        DirectoryMaster.CreateItem = null;
        ItemMouseDragHandler.current = null;
        _created.Clear();
    }

    [TestCase("wine_automation.brewer", null, 4)]
    [TestCase("wine_automation.brewer", 1, 1)]
    [TestCase("automatic_chemistry_machine.synthesizer", null, 4)]
    [TestCase("ha_hydroponic_machine", 3, 3)]
    public void TerminalStore_SplitsTheStackIntoSingles(string machine, int? amount, int stored)
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        Activate(fixture.Storage.InventoryPolicies);
        var (grid, root) = Warehouse(machine, units: 4);
        var notified = 0;
        grid.onSlotChangeAmountItemFunc += (_, _, _) => notified++;

        Assert.That(fixture.Storage.StoreRefusals(terminal, new[] { root }, amount), Is.EqualTo(new string?[] { null }));
        var result = fixture.Storage.Store(terminal, new[] { root }, operation: null, amount: amount);

        Assert.That(result.StoredAmount, Is.EqualTo(stored));
        Assert.That(fixture.Roots(fixture.DriveCell!).Select(item => item.unitCount), Is.EqualTo(Enumerable.Repeat(1, stored)));
        Assert.That(grid.childItems.Sum(item => item.unitCount), Is.EqualTo(4 - stored));
        Assert.That(notified, Is.EqualTo(stored < 4 ? 1 : 0), "a root that left raises the native removal callback instead");
    }

    [Test]
    public void ImportBus_StoresSinglesUpToItsBudget()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var policies = fixture.Storage.InventoryPolicies;
        Activate(policies);
        var (grid, root) = Warehouse("wine_automation.brewer", units: 5);
        var match = policies.Inspect(root, automated: true);
        var requests = new Dictionary<GameItem, StorageService.ImportRequest>
        {
            [root] = new(2, match, grid, StorageService.ImportIdentity(root, match))
        };

        Assert.That(fixture.Storage.Store(terminal, new[] { root }, operation: null, imports: requests).StoredAmount, Is.EqualTo(2));
        Assert.That(root.unitCount, Is.EqualTo(3));
        Assert.That(fixture.Roots(fixture.DriveCell!).Select(item => item.unitCount), Is.All.EqualTo(1));
    }

    [Test]
    public void WithoutTheRunningPlugin_TheMachineRefusesInsteadOfStoringAWholeStack()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var policies = fixture.Storage.InventoryPolicies;
        var plugin = Activate(policies);
        policies.Withdraw(plugin.PluginUid);
        var (_, root) = Warehouse("wine_automation.brewer", units: 4);

        Assert.That(fixture.Storage.Store(terminal, new[] { root }, operation: null).StoredAmount, Is.Zero);
        Assert.That(root.unitCount, Is.EqualTo(4));
        Assert.That(fixture.Roots(fixture.DriveCell!), Is.Empty);
    }

    [Test]
    public void Rules_LeaveOtherInventoriesExportsAndNativeStacksAlone()
    {
        var policies = new InventoryPolicies();
        Activate(policies);
        var (grid, root) = Warehouse("wine_automation.brewer", units: 4);
        var other = new GameGridScrollableInventory { Owner = grid.Owner };
        var (_, seeds) = Warehouse("ha_hydroponic_machine", units: 4, hydro: true);

        Assert.That(policies.Classify(other, InventoryUse.TerminalStore).Decision, Is.EqualTo(InventoryTargetDecision.Native));
        Assert.That(policies.Classify(grid, InventoryUse.BusExport).Decision, Is.EqualTo(InventoryTargetDecision.Native));
        Assert.That(policies.Inspect(root, automated: false).Transfer, Is.EqualTo(InventoryTransferMode.Singles));
        root.mayStackItemFunc = seeds.mayStackItemFunc = (_, _) => true;
        Assert.That(policies.Inspect(root, automated: false).Transfer, Is.EqualTo(InventoryTransferMode.Whole));
        Assert.That(policies.Inspect(seeds, automated: false).Transfer, Is.EqualTo(InventoryTransferMode.Singles));
    }

    [Test]
    public void ImportBus_LeavesTheStackThePlayerIsDragging()
    {
        var policies = new InventoryPolicies();
        Activate(policies);
        var (_, root) = Warehouse("wine_automation.brewer", units: 4);
        ItemMouseDragHandler.current = new ItemMouseDragHandler { Dragged = root };

        Assert.That(policies.Inspect(root, automated: true).Transfer, Is.EqualTo(InventoryTransferMode.Refused));
        Assert.That(policies.Inspect(root, automated: false).Transfer, Is.EqualTo(InventoryTransferMode.Singles));
    }

    [Test]
    public void Unit_CopiesTheWholeStateWithoutSharingIt()
    {
        var (_, root) = Warehouse("wine_automation.brewer", units: 4);
        root.name = "Red";
        root.customText = "label";
        root.unitValue = 70;
        root.lateUnitValue = 9;
        root.itemTypes = new[] { "WINE" };
        root.state.GetTag("QUALITY").SetInt(88);
        root.SyncModifiedState();
        var feature = new ItemFeature("quality")
        {
            parentItemUniqueId = root.uniqueId,
            useCondition = true,
            realCondition = new ItemCondition { identifier = "good", modValue = 12 }
        };
        // Exposed without a pre-exposure value: rebuilding this through the public setters changes it.
        AccessTools.Field(typeof(ItemFeature), "isFeatureExposed")!.SetValue(feature, true);
        AccessTools.Field(typeof(ItemFeature), "publicDisplay")!.SetValue(feature, "raw");
        root.itemFeatures.Add(feature);

        var unit = SingleUnitFactory.Create(root);

        Assert.That((unit.unitCount, unit.name, unit.customText, unit.unitValue, unit.lateUnitValue),
            Is.EqualTo((1, "Red", "label", 70L, 9L)));
        Assert.That(unit.itemTypes, Is.EqualTo(new[] { "WINE" }));
        var copy = unit.itemFeatures.Single();
        Assert.That(copy.parentItemUniqueId, Is.EqualTo(unit.uniqueId));
        Assert.That(copy.realCondition, Is.Not.SameAs(feature.realCondition));
        foreach (var field in typeof(ItemFeature).GetFields(System.Reflection.BindingFlags.Instance |
                     System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic))
        {
            if (field.Name is nameof(ItemFeature.parentItemUniqueId) or nameof(ItemFeature.realCondition)) continue;
            Assert.That(field.GetValue(copy), Is.EqualTo(field.GetValue(feature)), field.Name);
        }
        Assert.That(copy.realCondition!.modValue, Is.EqualTo(12));
        unit.state.GetTag("QUALITY").SetInt(1);
        Assert.That(root.state.GetTag("QUALITY").GetInt(), Is.EqualTo(88));
        Assert.That(root.unitCount, Is.EqualTo(4));
    }

    private static (GameGridScrollableInventory Grid, GameItem Root) Warehouse(string machine, int units, bool hydro = false)
    {
        var grid = new GameGridScrollableInventory { Owner = new GameItem(machine) { uniqueId = 42 } };
        var root = new GameItemElement("wine_bottle") { uniqueId = 50, unitCount = units };
        grid.Place(root);
        AutomationStacking.Register(grid, hydro);
        return (grid, root);
    }

    private static AutomationCorePlugin Activate(InventoryPolicies policies)
    {
        var plugin = new AutomationCorePlugin();
        var registration = new IntegrationRegistration("0.2.8", new Runtime(), plugin.PluginUid);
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
