using System;
using System.Collections.Generic;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Storage;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Composition;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
internal sealed class StoredItemVisibilityTests
{
    [TearDown]
    public void TearDown()
    {
        StoredCellCycle.Reset();
        EmporiumEntry.Instance = null;
    }

    [Test]
    public void SimulationScan_LeavesOutItemsInFrozenCells()
    {
        var (_, stored) = StoredItem("stolen_watch");
        var loose = LooseItem("loose");
        var items = new List<GameItem> { loose, stored };

        using (StoredScan.Simulation()) StoredItemVisibility.FilterScan(items);

        Assert.That(items, Is.EqualTo(new[] { loose }));
    }

    [Test]
    public void ScanOutsideEveryScope_SeesStoredItems()
    {
        var (_, stored) = StoredItem("manual");
        var items = new List<GameItem> { stored };

        StoredItemVisibility.FilterScan(items);

        Assert.That(items, Is.EqualTo(new[] { stored }));
    }

    [Test]
    public void PresenceScopeInsideSimulation_SeesStoredItems()
    {
        var (_, stored) = StoredItem("lou_bomb");
        var items = new List<GameItem> { stored };

        using (StoredScan.Simulation())
        using (StoredScan.Presence())
            StoredItemVisibility.FilterScan(items);

        Assert.That(items, Is.EqualTo(new[] { stored }));
    }

    [Test]
    public void SimulationScan_LeavesOutItemsNestedInStoredContainers()
    {
        var (cell, _) = StoredItem("unused");
        var box = new GameItem("box");
        CellInventoryFixture.Tabs(cell).GetTabInventory(1)!.Place(box);
        var apple = new GameItem("apple");
        new GameGridInventory { Owner = box }.Place(apple);
        var items = new List<GameItem> { box, apple };

        using (StoredScan.Simulation()) StoredItemVisibility.FilterScan(items);

        Assert.That(items, Is.Empty);
    }

    [Test]
    public void FlowingCell_StaysInSimulationScans()
    {
        var (cell, stored) = StoredItem("bread");
        StoredCellCycle.Publish(new (string, Func<GameItem, bool>)[] { ("test:flow", candidate => ReferenceEquals(candidate, cell)) });
        var items = new List<GameItem> { stored };

        using (StoredScan.Simulation()) StoredItemVisibility.FilterScan(items);

        Assert.That(items, Is.EqualTo(new[] { stored }));
    }

    [Test]
    public void FlowRuleThatThrows_CountsAsFrozen()
    {
        var (_, stored) = StoredItem("bread");
        StoredCellCycle.Publish(new (string, Func<GameItem, bool>)[] { ("test:broken", _ => throw new InvalidOperationException("broken")) });
        var items = new List<GameItem> { stored };

        using (StoredScan.Simulation()) StoredItemVisibility.FilterScan(items);

        Assert.That(items, Is.Empty);
    }

    [Test]
    public void FilterThatFails_KeepsTheWholeList_AndWarns()
    {
        var (cell, stored) = StoredItem("stolen_watch");
        var loose = LooseItem("loose");
        var items = new List<GameItem> { loose, stored };
        var output = new List<string>();
        var categories = new BuiltinLogCategories();
        PlatformLogs.Activate(new PlatformLogs(new DiagnosticLogger(categories.Registry,
            _ => new LogCategorySettings(true, LogVerbosity.Warning), (_, line) => output.Add(line)), categories));
        ((MachineryPanelRow)cell.contentWindow!.childElement!).RejectPanelReads = true;
        try
        {
            using (StoredScan.Simulation()) StoredItemVisibility.FilterScan(items);
        }
        finally
        {
            PlatformLogs.Activate(null);
        }

        Assert.That(items, Is.EqualTo(new[] { loose, stored }));
        Assert.That(output, Has.Exactly(1).Contains("stored_visibility_failed"));
    }

    [Test]
    public void CollectLeftOut_ReturnsEachLeftOutItemOnce_AndEndsItsScope()
    {
        var (_, stored) = StoredItem("stolen_watch");
        var loose = LooseItem("loose");
        var store = new PlayerStore { ScanItems = _ => Scan(loose, stored) };

        var leftOut = StoredItemVisibility.CollectLeftOut(() =>
        {
            store.FindAllItem();
            store.FindAllItem();
        });

        Assert.That(leftOut, Is.EqualTo(new[] { stored }));
        Assert.That(StoredScan.Current, Is.EqualTo(StoredScanKind.Presence));
    }

    [Test]
    public void StoredScans_PlacedLeavesOutFrozenItems_EverythingDoesNot()
    {
        var (_, stored) = StoredItem("furnace");
        var loose = LooseItem("loose");
        var store = new PlayerStore { ScanItems = _ => Scan(loose, stored) };

        Assert.That(StoredScans.Placed(store), Is.EqualTo(new[] { loose }));
        Assert.That(StoredScans.FrozenOwned(store), Is.EqualTo(new[] { stored }));
        Assert.That(store.FindAllItem(), Is.EqualTo(new[] { loose, stored }), "Ownership checks still see stored items.");
    }

    [Test]
    public void StoredScans_ParkedStash_IsAuditedAndItsOwnedFrozenItemsJoinTheNightActions()
    {
        var (cell, frozen) = StoredItem("bread");
        var foreign = new GameItem("stolen_watch") { Owned = false };
        CellInventoryFixture.Tabs(cell).GetTabInventory(1)!.Place(foreign);
        var inStore = LooseItem("in_store");
        var holder = new GameGridInventory();
        holder.Place(cell);
        var player = new PlayerStore { ScanItems = _ => Scan(inStore) };
        var entry = EmporiumEntry.Instance = new EmporiumEntry(new GameGridInventory())
        {
            ScanItems = () => Scan(inStore),
            stashHolderElement = holder
        };

        Assert.That(StoredScans.Everything(entry), Is.EqualTo(new[] { inStore, cell, frozen, foreign }));
        Assert.That(StoredScans.FrozenOwned(player), Is.EqualTo(new[] { frozen }));
        Assert.That(StoredScans.Placed(player), Is.EqualTo(new[] { inStore }));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void LiquidUpdate_StoredBottle_ResumesAfterLeavingCell(bool nested)
    {
        var (cell, _) = StoredItem("unused");
        var page = CellInventoryFixture.Tabs(cell).GetTabInventory(1)!;
        var bottle = new GameItem("bottled_water");
        if (nested)
        {
            var box = new GameItem("box");
            page.Place(box);
            new GameGridInventory { Owner = box }.Place(bottle);
        }
        else
        {
            page.Place(bottle);
        }

        Assert.That(StoredItemVisibility.ShouldUpdateLiquid(bottle), Is.False);

        new GameGridInventory().Place(bottle);

        Assert.That(StoredItemVisibility.ShouldUpdateLiquid(bottle), Is.True);
    }

    [Test]
    public void LiquidUpdate_FlowingCell_RemainsEnabled()
    {
        var (cell, bottle) = StoredItem("bottled_water");
        StoredCellCycle.Publish(new (string, Func<GameItem, bool>)[] { ("test:flow", candidate => ReferenceEquals(candidate, cell)) });

        Assert.That(StoredItemVisibility.ShouldUpdateLiquid(bottle), Is.True);
    }

    [Test]
    public void LiquidUpdate_LockedNonStorageGrid_RemainsEnabled()
    {
        var cell = NativeCellResolverTests.CompleteCell();
        var accessoryGrid = new GameGridInventory { Owner = cell, overrideLockInsert = true };
        var bottle = new GameItem("bottled_water");
        accessoryGrid.Place(bottle);

        Assert.That(StoredItemVisibility.ShouldUpdateLiquid(bottle), Is.True);
    }

    // Stands in for a native scan with the scan filter patch applied to its result.
    private static List<GameItem> Scan(params GameItem[] found)
    {
        var items = new List<GameItem>(found);
        StoredItemVisibility.FilterScan(items);
        return items;
    }

    private static (GameItem Cell, GameItem Stored) StoredItem(string id)
    {
        var cell = CellInventoryFixture.Create();
        Assert.That(CellPages.TryAppendStripPage(cell, PageGeometry.Strip(new BoundingSize(1, 2), 16)), Is.True);
        var stored = new GameItem(id);
        CellInventoryFixture.Tabs(cell).GetTabInventory(1)!.Place(stored);
        return (cell, stored);
    }

    private static GameItem LooseItem(string id)
    {
        var item = new GameItem(id);
        new GameGridInventory().Place(item);
        return item;
    }
}
