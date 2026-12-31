using System;
using System.Collections.Generic;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Application.Events;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Network;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Upgrades;
using ProbablyStolen.DigitalStorage.Common.Ports;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Composition;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Network;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
[NonParallelizable]
internal sealed class WorkbenchUsageTests
{
    private const string Unavailable = "module_refusal_cellunavailable";

    [TestCase(129, 4096L, null)]
    [TestCase(256, 4096L, null)]
    [TestCase(259, 0L, "module_refusal_typesexceedlimit:3")]
    [TestCase(256, 4113L, "module_refusal_bytesexceedcapacity:3")]
    public void Tooltip_UsesReadyUsageWithoutProbingPages(int types, long area, string? refusal)
    {
        using var fixture = new Fixture();
        var bench = fixture.Workbench(types, area);
        Assert.That(fixture.Lines(bench.Module), Is.EqualTo(new[] { "cell_storage_pending" }));
        Assert.That(bench.Refresh.Refresh(), Is.True);
        for (var frame = 0; frame < 100; frame++)
        {
            Assert.That(fixture.Lines(bench.Module), Is.EqualTo(refusal == null ? Array.Empty<string>() : new[] { refusal }));
            Assert.That(bench.Refresh.Refresh(), Is.False);
        }
        Assert.That((bench.LayoutChecks, bench.RootReads), Is.EqualTo((1, 1)));
        Assert.That(fixture.Errors, Is.Empty);
    }

    [Test]
    public void Summary_ShowsTheStorageAndRuleLimitsFromOneBayRead()
    {
        using var fixture = new Fixture();
        var bench = fixture.Workbench(129);
        bench.Refresh.Refresh();
        var summary = WorkbenchCellSummary.Render(bench.Cell, null, new ModText
        {
            Translation = key => key is "cell_storage_partition_include" or "cell_storage_types" ? key + ":{0}/{1}" : null
        }, fixture.Usage.Find,
            error => throw new InvalidOperationException("summary failed", error));
        Assert.That(summary, Does.Contain("cell_storage_partition_include:0/142"));
        Assert.That(summary, Does.Contain("cell_storage_types:129/352"));
        Assert.That(bench.RootReads, Is.EqualTo(1));
    }

    [Test]
    public void MalformedFluidCell_DisplaysUnavailable()
    {
        using var fixture = new Fixture();
        var bench = fixture.Workbench(0);
        var tier = StorageTier.All[0];
        bench.Cell.identifier = CellFamily.Fluids.CellId(tier);
        var reads = bench.RootReads;

        Assert.That(bench.Refresh.Refresh(), Is.True);
        Assert.That(fixture.Usage.Find(bench.Cell)?.Status, Is.EqualTo(CellStatusSnapshot.ReadStatus.Unavailable));
        Assert.That(bench.RootReads, Is.EqualTo(reads));
        var summary = WorkbenchCellSummary.Render(bench.Cell, null, new ModText(), fixture.Usage.Find,
            error => throw new InvalidOperationException("summary failed", error));
        Assert.That(summary, Does.Contain("cell_storage_unavailable"));
        Assert.That(summary, Does.Not.Contain("workbench_info_types"));
        Assert.That(fixture.Errors, Is.Empty);
    }

    [Test]
    public void ViewOf_ReusesThePageContentsAndReadsTheCurrentModulesOncePerProjection()
    {
        using var fixture = new Fixture();
        var bench = fixture.Workbench(129);
        var row = (MachineryPanelRow)bench.Cell.contentWindow!.childElement!;
        var before = row.ModulePanelReads;
        var withModule = BasicCellHandler.Instance.LoadView(bench.Cell, CellWriteState.Writable);
        Assert.That((withModule.StorageTypeLimit, withModule.PartitionRuleLimit), Is.EqualTo((352, 142)));
        Assert.That(withModule.Upgrades.GetInstalledUpgrades(CellModuleKind.TypeLimit), Is.EqualTo(1));
        Assert.That(row.ModulePanelReads - before, Is.EqualTo(1));

        bench.Bay.childItems.Clear();
        before = row.ModulePanelReads;
        var withoutModule = BasicCellHandler.Instance.LoadView(bench.Cell, CellWriteState.Writable);
        Assert.That((withoutModule.StorageTypeLimit, withoutModule.PartitionRuleLimit), Is.EqualTo((256, 128)));
        Assert.That(withoutModule.Upgrades.GetInstalledUpgrades(CellModuleKind.TypeLimit), Is.Zero);
        Assert.That(withoutModule.Usage, Is.SameAs(withModule.Usage));
        Assert.That(withoutModule.Pages[0], Is.SameAs(withModule.Pages[0]));
        Assert.That(row.ModulePanelReads - before, Is.EqualTo(1));
    }

    [Test]
    public void LoadView_ReadsModulesWhenAnotherModWrapsTheModulesPanel()
    {
        using var fixture = new Fixture();
        var bench = fixture.Workbench(129);
        var row = (MachineryPanelRow)bench.Cell.contentWindow!.childElement!;
        var wrapper = new MachineryStack();
        wrapper.elements.Add((PixelElement)row.Modules!.content!);
        wrapper.elements.Add(new PixelElement());
        row.Modules.content = wrapper;

        var view = BasicCellHandler.Instance.LoadView(bench.Cell, CellWriteState.Writable);

        Assert.That(CellUpgradeInventory.Bay(bench.Cell), Is.SameAs(bench.Bay));
        Assert.That(view.Upgrades.GetInstalledUpgrades(CellModuleKind.TypeLimit), Is.EqualTo(1));
        Assert.That(CellPages.IsComplete(bench.Cell), Is.True);
    }

    [Test]
    public void Refresh_UsesNativePanelRowToDisplayStoredTypesAndRejectsDetachedRows()
    {
        using var fixture = new Fixture();
        var bench = fixture.Workbench(124);
        fixture.Usage.RefreshSummary(bench.Cell);
        Assert.That(bench.SummaryCounts, Is.EqualTo(new int?[] { null }));

        Assert.That(bench.Refresh.Refresh(), Is.True);
        fixture.Usage.RefreshSummary(bench.Cell);
        Assert.That(bench.SummaryCounts, Is.EqualTo(new int?[] { null, 124 }));
        Assert.That(bench.Refresh.Refresh(), Is.False);
        Assert.That(bench.RootReads, Is.EqualTo(1));

        var row = (MachineryPanelRow)bench.Inventory.parent!;
        row.parent = null;
        Assert.That(fixture.Usage.Find(bench.Cell), Is.Null);
        Assert.That(bench.Refresh.Refresh(), Is.True);
        Assert.That(bench.Refresh.Refresh(), Is.False);
        Assert.That(bench.RootReads, Is.EqualTo(1));
    }

    [Test]
    public void PageAndLayoutEvents_InvalidateOnlyTheSeatedCellAndCoalesceUntilRefresh()
    {
        using var fixture = new Fixture();
        var bench = fixture.Workbench(259);
        var other = fixture.Workbench(260);
        bench.Refresh.Refresh();
        other.Refresh.Refresh();
        var page = CellInventoryFixture.Tabs(bench.Cell).GetTabInventory(1)!;
        var root = new GameItem("temporary_root");
        var oldSeatedVersion = BasicCellHandler.Instance.Version(bench.Cell);
        var otherVersion = BasicCellHandler.Instance.Version(other.Cell);

        page.Place(root);
        page.onSlotAddItemEndFunc?.Invoke(root, page, null);
        var addedVersion = BasicCellHandler.Instance.Version(bench.Cell);
        Assert.That(addedVersion, Is.Not.EqualTo(oldSeatedVersion));
        Assert.That(fixture.Lines(bench.Module), Is.EqualTo(new[] { "cell_storage_pending" }));
        Assert.That(fixture.Usage.Find(bench.Cell)?.Status, Is.EqualTo(CellStatusSnapshot.ReadStatus.Pending));
        Assert.That(fixture.Lines(other.Module), Is.EqualTo(new[] { "module_refusal_typesexceedlimit:4" }));
        Assert.That(page.Expel(root), Is.True);
        page.onSlotRemoveItemEndFunc?.Invoke(root, page, null);
        var removedVersion = BasicCellHandler.Instance.Version(bench.Cell);
        Assert.That(removedVersion, Is.Not.EqualTo(addedVersion));
        bench.SetContents(268);
        CellPages.NotifyLayoutWritten(bench.Cell, contentsFollow: false);
        Assert.That(BasicCellHandler.Instance.Version(bench.Cell), Is.Not.EqualTo(removedVersion));
        var unseated = new GameItem(StorageTier.All[0].CellId) { parentInventory = bench.Inventory };
        CellPages.NotifyLayoutWritten(unseated, contentsFollow: false);

        Assert.That((bench.LayoutChecks, bench.RootReads), Is.EqualTo((1, 1)));
        Assert.That(BasicCellHandler.Instance.Version(other.Cell), Is.EqualTo(otherVersion));
        Assert.That(bench.Refresh.Refresh(), Is.True);
        Assert.That(bench.Refresh.Refresh(), Is.False);
        Assert.That(other.Refresh.Refresh(), Is.False);
        Assert.That(fixture.Lines(bench.Module), Is.EqualTo(new[] { "module_refusal_typesexceedlimit:12" }));
        Assert.That((bench.RootReads, other.RootReads), Is.EqualTo((2, 1)));
    }

    [Test]
    public void ModuleAndSummaryChanges_UseCurrentBayAndReuseUsage()
    {
        using var fixture = new Fixture();
        var bench = fixture.Workbench(261);
        bench.Refresh.Refresh();
        Assert.That(fixture.Lines(bench.Module), Is.EqualTo(new[] { "module_refusal_typesexceedlimit:5" }));

        var added = TypeModule();
        bench.Bay.Place(added);
        CellChangeEvents.Modules(bench.Cell);
        fixture.Usage.RefreshSummary(bench.Cell); // Same summary handler used for partition commits.
        Assert.That(bench.SummaryCounts, Is.EqualTo(new int?[] { null, null }));
        Assert.That(bench.Refresh.Refresh(), Is.True);
        Assert.That(fixture.Lines(bench.Module), Is.Empty);

        bench.Bay.childItems.Remove(added);
        CellChangeEvents.Modules(bench.Cell);
        Assert.That(fixture.Lines(added), Is.Empty, "A stale parent alone is insufficient for membership.");
        Assert.That(bench.Refresh.Refresh(), Is.True);
        Assert.That(fixture.Lines(bench.Module), Is.EqualTo(new[] { "module_refusal_typesexceedlimit:5" }));
        Assert.That(bench.RootReads, Is.EqualTo(1));
    }

    [Test]
    public void VisibilityAndReplacement_InvalidateOldUsageAcrossCloseReopenAndDetach()
    {
        using var fixture = new Fixture();
        var bench = fixture.Workbench(259);
        bench.Refresh.Refresh();
        bench.Visible = false;
        bench.Refresh.Invalidate(); // WorkbenchUsageRefresh.OnDisable, including PixelWindow.Hide.
        Assert.That(bench.Refresh.Refresh(), Is.False);
        Assert.That(fixture.Lines(bench.Module), Is.Empty);
        bench.Visible = true;
        Assert.That(fixture.Lines(bench.Module), Is.EqualTo(new[] { "module_refusal_typesexceedlimit:3" }));
        Assert.That(bench.Refresh.Refresh(), Is.True);
        Assert.That(fixture.Lines(bench.Module), Is.EqualTo(new[] { "module_refusal_typesexceedlimit:3" }));

        var oldCell = bench.Cell;
        var oldModule = bench.Module;
        bench.SeatNewCell(263);
        Assert.That(fixture.Usage.Find(oldCell), Is.Null);
        Assert.That(fixture.Lines(oldModule), Is.Empty);
        Assert.That(fixture.Lines(bench.Module), Is.EqualTo(new[] { "cell_storage_pending" }));
        bench.Refresh.Refresh();
        Assert.That(fixture.Lines(bench.Module), Is.EqualTo(new[] { "module_refusal_typesexceedlimit:7" }));

        bench.Refresh.Detach(); // Window destruction.
        Assert.That(fixture.Lines(bench.Module), Is.Empty);
        var other = fixture.Workbench(258);
        Assert.That(other.Refresh.Refresh(), Is.True);
        fixture.Usage.RefreshSummary(other.Cell);
        fixture.Usage.Detach();
        Assert.That(other.SummaryCounts, Is.EqualTo(new int?[] { 258, null }));
        Assert.That(fixture.Lines(other.Module), Is.Empty);
        Assert.That(other.Refresh.Refresh(), Is.False);
        Assert.That((other.LayoutChecks, other.RootReads), Is.EqualTo((1, 1)));
    }

    [Test]
    public void Decode_SuppressesPreviewAndDefersNewSeatRead()
    {
        using var fixture = new Fixture();
        var bench = fixture.Workbench(259);
        bench.Refresh.Refresh();
        SaveManager.IsDecoding = true;
        Assert.That(fixture.Lines(bench.Module), Is.Empty);
        Assert.That(bench.Refresh.Refresh(), Is.True);
        bench.SeatNewCell(265);
        CellPages.NotifyLayoutWritten(bench.Cell, contentsFollow: false);
        Assert.That(bench.Refresh.Refresh(), Is.False);
        Assert.That(fixture.Lines(bench.Module), Is.Empty);
        Assert.That(bench.RootReads, Is.Zero);

        SaveManager.IsDecoding = false;
        Assert.That(bench.Refresh.Refresh(), Is.True);
        Assert.That(fixture.Lines(bench.Module), Is.EqualTo(new[] { "module_refusal_typesexceedlimit:9" }));
    }

    [TestCase("incomplete")]
    [TestCase("unreadable")]
    [TestCase("protected")]
    public void FailedRefresh_BlocksModuleChangesForUnreadableCells(string failure)
    {
        using var fixture = new Fixture();
        var bench = fixture.Workbench(259);
        var equal = new GameItem(CellUpgradeInventory.EqualDistributionId);
        bench.Bay.Place(equal);
        bench.Refresh.Refresh();
        CellPages.NotifyLayoutWritten(bench.Cell, contentsFollow: false);
        Assert.That(fixture.Lines(equal), Is.EqualTo(new[] { "cell_storage_pending" }));
        Assert.That(fixture.Lines(bench.Module), Is.EqualTo(new[] { "cell_storage_pending" }));
        bench.FailRead(failure);

        Assert.That(bench.Refresh.Refresh(), Is.True);
        Assert.That(fixture.Usage.Find(bench.Cell)?.Status, Is.EqualTo(CellStatusSnapshot.ReadStatus.Unavailable));
        Assert.That(fixture.Lines(bench.Module), Is.EqualTo(new[] { Unavailable }));
        Assert.That(fixture.Lines(equal), Is.EqualTo(new[] { Unavailable }));
        Assert.That(bench.Refresh.Refresh(), Is.False);
        Assert.That(fixture.Errors, Is.Empty);

        bench.SeatNewCell(128);
        CellPages.NotifyLayoutWritten(bench.Cell, contentsFollow: false);
        Assert.That(bench.Refresh.Refresh(), Is.True);
        Assert.That(fixture.Lines(bench.Module), Is.Empty);
    }

    [Test]
    public void PassiveHighlight_SkipsLiveReadOnlyForInstalledWorkbenchCapacityModules()
    {
        using var fixture = new Fixture();
        var bench = fixture.Workbench(259);
        var module = bench.Module;
        module.RemovalProbe = () => CellUpgradeInventory.CanRemove(bench.Cell, bench.Bay, module);

        Assert.That(WorkbenchModuleHighlight.MayRemove(module, null), Is.False);
        Assert.That((bench.LayoutChecks, bench.RootReads), Is.EqualTo((0, 0)));
        Assert.That(WorkbenchModuleHighlight.MayRemove(module, module), Is.False);
        Assert.That((bench.LayoutChecks, bench.RootReads), Is.EqualTo((1, 1)));

        var equal = new GameItem(CellUpgradeInventory.EqualDistributionId) { RemovalProbe = () => true };
        bench.Bay.Place(equal);
        Assert.That(WorkbenchModuleHighlight.MayRemove(equal, null), Is.False);
        Assert.That(WorkbenchModuleHighlight.MayRemove(equal, equal), Is.True);
        module.RemovalProbe = () => true;
        bench.Bay.childItems.Remove(module);
        Assert.That(WorkbenchModuleHighlight.MayRemove(module, null), Is.True);
        bench.Bay.Place(module);
        bench.Inventory.identifier = "not_a_workbench";
        Assert.That(WorkbenchModuleHighlight.MayRemove(module, null), Is.True);
    }

    [Test]
    public void Removal_UsesLiveUsageIndependentlyOfAnAllowedPreview()
    {
        using var fixture = new Fixture();
        var bench = fixture.Workbench(256, 4096);
        bench.Refresh.Refresh();
        Assert.That(fixture.Lines(bench.Module), Is.Empty);
        Assert.That(CellUpgradeInventory.CanRemove(bench.Cell, bench.Bay, bench.Module), Is.True);
        bench.SetContents(256, 4097);
        Assert.That(CellUpgradeInventory.CanRemove(bench.Cell, bench.Bay, bench.Module), Is.False);
        bench.SetContents(257);
        Assert.That(CellUpgradeInventory.CanRemove(bench.Cell, bench.Bay, bench.Module), Is.False);
        Assert.That(fixture.Lines(bench.Module), Is.EqualTo(new[] { "cell_storage_pending" }));
        Assert.That(bench.RootReads, Is.EqualTo(4));
    }

    [TestCase("incomplete", 0, false)]
    [TestCase("unavailable", 0, false)]
    [TestCase("unreadable", 1, false)]
    [TestCase("protected", 1, false)]
    public void Removal_ValidReductionUsesOnlyVerifiedUsage(string failure, int expectedReads, bool expectedAllowed)
    {
        using var fixture = new Fixture();
        var bench = fixture.Workbench(0);
        bench.Refresh.Refresh();
        bench.FailRead(failure);
        Assert.That(CellUpgradeInventory.CanRemove(bench.Cell, bench.Bay, bench.Module), Is.EqualTo(expectedAllowed));
        Assert.That(bench.RootReads, Is.EqualTo(1 + expectedReads));
    }

    [Test]
    public void InstallationAndEqualDistributionRemoval_RequireLiveReadableContents()
    {
        using var fixture = new Fixture();
        var bench = fixture.Workbench(259);
        var equal = new GameItem(CellUpgradeInventory.EqualDistributionId);
        bench.Bay.Place(equal);
        Assert.That(CellUpgradeCallbacks.CanInstall(CellUpgradeInventory.InstallationState(bench.Cell), CellModuleKind.TypeLimit).IsAllowed, Is.True);
        Assert.That(CellUpgradeInventory.CanRemove(bench.Cell, bench.Bay, equal), Is.True);
        Assert.That(bench.RootReads, Is.EqualTo(2));
        bench.FailRead("unreadable");
        Assert.That(CellUpgradeCallbacks.CanInstall(CellUpgradeInventory.InstallationState(bench.Cell), CellModuleKind.TypeLimit).IsAllowed, Is.False);
        Assert.That(CellUpgradeInventory.CanRemove(bench.Cell, bench.Bay, equal), Is.False);
    }

    private static GameItem TypeModule()
    {
        var item = new GameItem(CellUpgradeInventory.TypeLimitId);
        ModuleTags.Write(item, new TypeLimitRoll(ModuleQuality.Common, 8, 5));
        return item;
    }

    private sealed class Fixture : IDisposable
    {
        internal readonly List<string> Errors = new();
        internal readonly WorkbenchUsage Usage;
        private readonly TooltipComposition _composition;
        private readonly StorageEventBus _events;
        private readonly List<IDisposable> _subscriptions = new();
        private readonly Dictionary<GameItem, (long Version, CellStatusSnapshot Status)> _snapshots = new();

        internal Fixture()
        {
            var text = new ModText();
            _events = new StorageEventBus(Errors.Add);
            CellChangeEvents.Bus = _events;
            Usage = new WorkbenchUsage(cell => _snapshots.TryGetValue(cell, out var entry) &&
                entry.Version == BasicCellHandler.Instance.Version(cell) ? entry.Status : Pending);
            _subscriptions.Add(_events.Subscribe<CellContentsChanged>(change => Usage.InvalidateContents(change.Cell)));
            _subscriptions.Add(_events.Subscribe<CellModulesChanged>(change => Usage.RefreshSummary(change.Cell)));
            _composition = new TooltipComposition(new NativeNetworkScanner(new Settings()), new GridNetworkPowerCoordinator(),
                text, new CellLoreCache(_events, _ => false, () => 0, error => Errors.Add(error.Message)), Usage.Find, Errors.Add, _ => string.Empty);
            _composition.Enable();
        }

        private static readonly CellStatusSnapshot Pending = new();

        internal Bench Workbench(int types, long area = 0) => new(Usage, types, area, EarlyRead);

        private void EarlyRead(GameItem cell)
        {
            if (SaveManager.IsDecoding) return;
            var version = BasicCellHandler.Instance.Version(cell);
            if (_snapshots.TryGetValue(cell, out var cached) && cached.Version == version) return;
            var family = CellFamily.OfCell(cell.identifier)!;
            var status = CellUpgradeInventory.ReadStatus(cell, family, family.TierOfCell(cell.identifier)!,
                CellUpgradeInventory.Read(cell), item => BasicCellHandler.Instance.LoadView(item, CellWriteState.ExtractOnly),
                error => Errors.Add(error.Message));
            _snapshots[cell] = (version, status);
        }

        internal List<string> Lines(GameItem item)
        {
            var builder = new RichTextBuilder();
            ModHook.RaiseTooltip(builder, item);
            return builder.Lines;
        }

        public void Dispose()
        {
            _composition.Dispose();
            foreach (var subscription in _subscriptions) subscription.Dispose();
            if (CellChangeEvents.Bus == _events) CellChangeEvents.Bus = null;
            _events.Dispose();
            Usage.Detach();
            SaveManager.IsDecoding = false;
        }
    }

    private sealed class Bench
    {
        internal readonly GameSlotInventory Inventory = new() { identifier = CellUpgradeInventory.WorkbenchSlotId };
        private readonly WorkbenchUsage.Slot _refresh;
        private readonly Action<GameItem> _read;
        internal RefreshFixture Refresh { get; }
        internal readonly List<int?> SummaryCounts = new();
        internal bool Visible = true;
        internal GameItem Cell => Inventory.childItem!;
        internal GameGridInventory Bay => CellUpgradeInventory.Bay(Cell)!;
        internal GameItem Module => Bay.childItems[0];
        internal int RootReads => CellInventoryFixture.Tabs(Cell).GetTabInventory(0)!.childItems.SnapshotReads;
        internal int LayoutChecks => ((MachineryPanelRow)Cell.contentWindow!.childElement!).StorageReads;

        internal Bench(WorkbenchUsage usage, int types, long area, Action<GameItem> read)
        {
            _read = read;
            SeatNewCell(types, area);
            var window = new PixelWindow();
            var workbench = new GameItem("digital_storage.cell_workbench") { contentWindow = window };
            window.parentItems.Add(workbench);
            window.childElement = new MachineryPanelRow { parent = window };
            Inventory.parent = window.childElement;
            _refresh = usage.Register(Inventory, workbench, window, () => Visible,
                () => SummaryCounts.Add(usage.Find(Cell) is { Status: CellStatusSnapshot.ReadStatus.Ready } snapshot
                    ? snapshot.StoredTypes : null));
            Refresh = new RefreshFixture(this);
        }

        internal sealed class RefreshFixture
        {
            private readonly Bench _bench;
            internal RefreshFixture(Bench bench) => _bench = bench;
            internal bool Refresh()
            {
                if (_bench.Visible && !_bench._refresh.IsDetached) _bench._read(_bench.Cell);
                return _bench._refresh.Refresh();
            }
            internal void Invalidate() => _bench._refresh.Invalidate();
            internal void Detach() => _bench._refresh.Detach();
        }

        internal void SeatNewCell(int types, long area = 0)
        {
            if (Inventory.childItem is { } previous) Inventory.Expel(previous);
            var cell = CellInventoryFixture.Create();
            var tabs = CellInventoryFixture.Tabs(cell);
            var layout = LayoutDescriptor.AnchorOnly();
            var strip = PageGeometry.Strip(new BoundingSize(1, 1), 16);
            // Leave one spare strip so live inventory changes do not require a layout event.
            var pageCount = (types + strip.SlotCount - 1) / strip.SlotCount + 1;
            for (var index = 0; index < pageCount; index++)
            {
                CellPages.AddPage(tabs, strip);
                layout = layout.WithAppended(strip);
            }
            CellTags.WriteLayout(cell, layout);
            Inventory.Place(cell);
            Bay.Place(TypeModule());
            SetContents(types, area);
        }

        internal void SetContents(int types, long area = 0)
        {
            var tabs = CellInventoryFixture.Tabs(Cell);
            var nextType = 0;
            for (var index = 1; index < tabs.count; index++)
            {
                var page = tabs.GetTabInventory(index)!;
                while (page.childItems.Count > 0) page.Expel(page.childItems[^1]);
                for (var x = 0; x < page.inventoryShape.width && nextType < types; x++, nextType++)
                {
                    var units = nextType == 0 ? checked((int)Math.Max(1, area - types + 1)) : 1;
                    page.Place(new GameItem($"fixture_{nextType}")
                    {
                        modifiedShape = new GridShape(x, 0, 1, 1),
                        unitCount = units
                    });
                }
            }
            if (nextType != types) throw new InvalidOperationException("Not enough fixture slots.");
        }

        internal void FailRead(string failure)
        {
            var page = CellInventoryFixture.Tabs(Cell).GetTabInventory(1)!;
            switch (failure)
            {
                case "incomplete":
                    page.inventoryShape.width--;
                    break;
                case "unavailable":
                    CellHealth.Set(Cell, new CellHealthState(CellHealthStatus.Unavailable, CellUnavailableReason.InvalidLayout));
                    break;
                case "unreadable":
                    page.childItems.Add(new GameItem("unowned_root"));
                    break;
                case "protected":
                    page.Place(new GameItem("off_grid_root") { modifiedShape = new GridShape(0, 1, 1, 1) });
                    break;
                default:
                    throw new ArgumentException("Unknown fixture failure.", nameof(failure));
            }
        }

        internal void RestoreLayout()
        {
            var page = CellInventoryFixture.Tabs(Cell).GetTabInventory(1)!;
            page.inventoryShape.width = 16;
            page.childItems.RemoveAll(root => root.parentInventory != page);
            CellHealth.Set(Cell, CellHealthState.Available);
        }
    }

    private sealed class Settings : IGridPowerSettingsPort
    {
        public int GetPowerUsage(GridNodeKind kind) => throw new InvalidOperationException("unexpected network scan");
    }
}
