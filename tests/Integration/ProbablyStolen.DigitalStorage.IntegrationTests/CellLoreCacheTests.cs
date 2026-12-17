using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Application.Events;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines;
using ProbablyStolen.DigitalStorage.Common.Domain.Recipes;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
[NonParallelizable]
internal sealed class CellLoreCacheTests
{
    [Test]
    public void FluidHover_CountsFilledSlotsAndReadsPagesOnlyOnDeferredRefresh()
    {
        using var work = new CellLoreTestWork();
        var cell = CellInventoryFixture.Create();
        cell.identifier = CellFamily.Fluids.CellId(StorageTier.All[0]);
        FluidCellTags.WriteNew(cell);
        var row = (MachineryPanelRow)cell.contentWindow!.childElement!;
        var reads = row.StorageReads;
        Assert.That(work.Cache.Read(cell).Single().Key, Is.EqualTo("cell_storage_pending"));
        Assert.That(row.StorageReads, Is.EqualTo(reads));
        work.Drain();
        Assert.That(work.Cache.Read(cell).Single(line => line.Key == "cell_storage_fluid_rules").Arguments, Is.EqualTo(new[] { 0, 9 }));

        var water = FluidKey.Of("water");
        var alcohol = FluidKey.Of("alcohol");
        var mixture = FluidMixture.Of(new[] { new KeyValuePair<FluidKey, long>(water, 100_000), new(alcohol, 1) });
        var rule = FluidRuleSlot.FromSample(7, mixture, "Mixture");
        Assert.That(FluidCellTags.TryWritePartition(cell, FluidPartitionConfig.Of(9, new[] { (8, rule) }, 8)), Is.True);
        Assert.That(CellPages.TryAppendBucketPage(cell, PageGeometry.Bucket(new BoundingSize(1, 2))), Is.True);
        Assert.That(CellPages.TryAppendBucketPage(cell, PageGeometry.Bucket(new BoundingSize(1, 2))), Is.True);
        CellPages.PageAt(cell, 1)!.Place(new GameItem(FluidBucketItem.ItemId) { TestLiquid = mixture });
        CellPages.PageAt(cell, 2)!.Place(new GameItem(FluidBucketItem.ItemId));
        Assert.That(FluidCellTags.TryWriteBindings(cell, FluidBucketBinding.None.Bind(7, 1).Bind(99, 2).Release(99, out _)), Is.True);
        CellChangeEvents.Partition(cell);
        work.Drain();
        reads = row.StorageReads;
        Assert.That(work.Cache.Read(cell).Select(line => line.ToString()), Does.Contain("cell_storage_bytes(58,1024)"));
        Assert.That(work.Cache.Read(cell).Select(line => line.ToString()), Does.Contain("cell_storage_fluid_types(1,9)"));
        Assert.That(work.Cache.Read(cell).Select(line => line.ToString()), Does.Contain("cell_storage_fluid_rules(1,9)"));
        Assert.That(row.StorageReads, Is.EqualTo(reads));
    }

    [TestCase(false, 2, "cell_storage_schema(2,2)", null)]
    [TestCase(true, 1, "cell_storage_schema(1,1)", null)]
    [TestCase(true, null, "cell_storage_schema_unknown(1)", "cell_storage_unavailable()")]
    [TestCase(true, 0, "cell_storage_schema_unknown(1)", "cell_storage_unavailable()")]
    [TestCase(true, 2, "cell_storage_schema(2,1)", "cell_storage_schema_too_new(1)")]
    public void SchemaLore_ReadsTheMediumFormat(bool fluid, int? schema, string format, string? reason)
    {
        using var work = new CellLoreTestWork();
        var cell = CellInventoryFixture.Create();
        if (fluid)
        {
            cell.identifier = CellFamily.Fluids.CellId(StorageTier.All[0]);
            FluidCellTags.WriteNew(cell);
            if (schema is { } version) cell.ModifyTag(FluidCellTags.SchemaTag, state => state.SetInt(version));
            else cell.DisableTag(FluidCellTags.SchemaTag);
        }

        work.Drain();

        var status = work.Cache.ReadStatus(cell);
        var lore = work.Cache.Read(cell).Select(line => line.ToString()).ToArray();
        Assert.That(CellTags.ReadSchema(cell), Is.EqualTo(2));
        Assert.That(status.Schema, Is.EqualTo(schema));
        Assert.That(lore, Does.Contain(format));
        if (reason == null)
        {
            Assert.That(status.Status, Is.EqualTo(CellStatusSnapshot.ReadStatus.Ready));
            Assert.That(lore, Does.Contain("cell_storage_bytes(0,1024)"));
        }
        else
        {
            Assert.That(status.Status, Is.EqualTo(CellStatusSnapshot.ReadStatus.Unavailable));
            Assert.That(lore, Is.EqualTo(new[] { format, reason }));
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public void LegacyRestore_PreservesRootPagesAndLocksTheCell(bool mixed)
    {
        var cell = CellInventoryFixture.Create();
        cell.DisableTag(CellTags.SchemaTag);
        if (mixed)
            cell.ModifyTag(CellTags.LayoutTag, state => state.SetString("A;L;S2x2x16;L"));
        else
        {
            cell.DisableTag(CellTags.LayoutTag);
            cell.ModifyTag(CellTags.PageCountTag, state => state.SetInt(3));
        }
        var tagWrites = cell.TagWrites;
        CellPages.RestorePages(cell);
        var pages = CellPages.Pages(cell);
        var lastPage = mixed ? 3 : 2;
        Assert.That(pages, Has.Count.EqualTo(lastPage + 1));
        Assert.That(pages[1].inventoryShape.width, Is.EqualTo(12));
        Assert.That(pages[1].inventoryShape.height, Is.EqualTo(12));
        if (mixed) Assert.That(pages[2].inventoryShape.width, Is.EqualTo(32));
        // Model native child reattachment by its recorded page index after the restore hook.
        var root = new GameItem("legacy-root") { modifiedShape = new GridShape(5, 6), unitCount = 4 };
        pages[lastPage].Place(root);
        Assert.That(CellHealth.Get(cell).Status, Is.EqualTo(CellHealthStatus.Locked));
        Assert.That(CellHealth.Get(cell).IsMountable, Is.False);
        var categories = new LogCategories();
        var category = categories.Register("log_cell", null, "cell", LogVerbosity.Warning, true);
        categories.Freeze();
        var diagnostics = new CellDiagnostics(new DiagnosticLogger(categories,
            _ => new LogCategorySettings(false, LogVerbosity.Warning), (_, _) => { }), category);
        Assert.That(BasicCellHandler.Instance.GetItemInventory(cell, new CellMountContext(diagnostics)), Is.Null);
        Assert.That(CellPages.RemoveEmptyPages(cell, diagnostics), Is.Null);
        Assert.That(CellPages.Pages(cell), Is.EqualTo(pages));
        Assert.That(CellPages.Roots(cell).Single(), Is.SameAs(root));
        Assert.That(root.parentInventory, Is.SameAs(pages[lastPage]));
        Assert.That((root.unitCount, root.modifiedShape.minX, root.modifiedShape.minY), Is.EqualTo((4, 5, 6)));
        Assert.That(cell.TagWrites, Is.EqualTo(tagWrites));
    }

    [TestCase("A;L;broken", false, CellUnavailableReason.InvalidLayout)]
    [TestCase("A;L;S2x2x16", false, CellUnavailableReason.RestoreFailed)]
    [TestCase("A", true, CellUnavailableReason.RestoreFailed)]
    public void LegacyRestore_UnverifiedPagesWarnAgainstSaving(string layout, bool restoreThrew, CellUnavailableReason reason)
    {
        using var work = new CellLoreTestWork();
        var cell = CellInventoryFixture.Create();
        cell.DisableTag(CellTags.SchemaTag);
        cell.ModifyTag(CellTags.LayoutTag, state => state.SetString(layout));
        if (restoreThrew) CellHealth.RecordRestoreFailure(cell);
        var tagWrites = cell.TagWrites;

        work.Cache.Enqueue(cell);
        work.Drain();

        var health = CellHealth.Get(cell);
        Assert.That((health.Status, health.Reason, health.IsMountable),
            Is.EqualTo((CellHealthStatus.Unavailable, reason, false)));
        Assert.That(work.Cache.Read(cell).Select(line => line.Key),
            Is.EqualTo(new[] { "cell_storage_schema", "cell_storage_restore_failed" }));
        Assert.That(cell.TagWrites, Is.EqualTo(tagWrites));
    }

    [TestCase(false, "cell_storage_schema_too_new")]
    [TestCase(true, "cell_storage_layout_too_new")]
    public void RestorePages_NewerLayoutSkipsRestoreAndPreservesUpdateNotice(bool fluid, string notice)
    {
        using var work = new CellLoreTestWork();
        var cell = CellInventoryFixture.Create();
        if (fluid)
        {
            cell.identifier = CellFamily.Fluids.CellId(StorageTier.All[0]);
            FluidCellTags.WriteNew(cell);
        }
        cell.ModifyTag(CellTags.SchemaTag, state => state.SetInt(CellSchema.Current + 1));
        cell.ModifyTag(CellTags.LayoutTag, state => state.SetString("A;L"));
        var tagWrites = cell.TagWrites;

        CellPages.RestorePages(cell);
        work.Cache.Enqueue(cell);
        work.Drain();

        Assert.That(CellPages.Pages(cell), Has.Count.EqualTo(1));
        var health = CellHealth.Get(cell);
        Assert.That((health.Status, health.Reason, health.IsMountable),
            Is.EqualTo((CellHealthStatus.Unavailable, CellUnavailableReason.SchemaTooNew, false)));
        Assert.That(work.Cache.Read(cell).Select(line => line.Key),
            Is.EqualTo(new[] { "cell_storage_schema", notice }));
        Assert.That(cell.TagWrites, Is.EqualTo(tagWrites));
    }

    [Test]
    public void OwnMoveRefreshesCommittedUsageWithoutReadingThePagesAgain()
    {
        using var work = new CellLoreTestWork();
        var cell = CellInventoryFixture.Create();
        var footprint = new BoundingSize(1, 2);
        Assert.That(CellPages.TryAppendStripPage(cell, PageGeometry.Strip(footprint, 16)), Is.True);
        work.Drain();
        Assert.That(work.StoredTypes(cell), Is.Zero);
        var page = CellPages.PageAt(cell, 1)!;
        var view = BasicCellHandler.Instance.LoadView(cell, CellWriteState.Writable);
        var root = new GameItem("bread");
        var reads = page.childItems.SnapshotReads;

        NativeItemMove.Mutate(page, root, () => page.UncheckedAccept(root));
        Assert.That(work.StoredTypes(cell), Is.Zero);
        Assert.That(work.Pending, Has.Count.EqualTo(1));
        view.RecordStored(1, 0, new ItemKey(root.identifier), root.unitCount, footprint);
        BasicCellHandler.Instance.Keep(cell, view);
        work.Drain();

        Assert.That(work.StoredTypes(cell), Is.EqualTo(1));
        Assert.That(page.childItems.SnapshotReads, Is.EqualTo(reads));

        Assert.That(page.Expel(root), Is.True);
        work.Drain();
        Assert.That(work.StoredTypes(cell), Is.Zero, "An outside change is rebuilt from the actual page.");
    }

    [Test]
    public void SettingsAndHealthChangesReplaceTheSummaryOnTheNextTurn()
    {
        using var work = new CellLoreTestWork();
        var cell = CellInventoryFixture.Create();
        work.Drain();
        var pages = (MachineryPanelRow)cell.contentWindow!.childElement!;
        var checks = pages.StorageReads;
        var module = new GameItem(CellUpgradeInventory.EqualDistributionId);
        CellUpgradeInventory.Bay(cell)!.Place(module);
        CellChangeEvents.Modules(cell);
        CellHealth.Set(cell, new CellHealthState(CellHealthStatus.CompactionBlocked));
        Assert.That(work.Pending, Has.Count.EqualTo(1));
        work.Drain();

        Assert.That(work.Cache.Read(cell).Select(line => line.Key), Does.Contain("cell_storage_equal_distribution"));
        Assert.That(work.Cache.Read(cell).Select(line => line.Key), Does.Contain("cell_storage_compaction_blocked"));
        Assert.That(pages.StorageReads, Is.EqualTo(checks));
    }

    [Test]
    public void ClearDropsPreviousWorkAndUnreadableCellsNeverLookEmpty()
    {
        using var work = new CellLoreTestWork();
        var previous = CellInventoryFixture.Create();
        work.Cache.Reset();
        var broken = new GameItem(StorageTier.All[0].CellId);
        work.Cache.Enqueue(broken);
        work.Drain();

        Assert.That(work.Cache.Read(previous).Single().Key, Is.EqualTo("cell_storage_pending"));
        Assert.That(BasicCellHandler.Instance.TryGetContents(previous, out _, out _), Is.False);
        Assert.That(work.Cache.Read(broken).Single().Key, Is.EqualTo("cell_storage_unavailable"));
    }

    [TestCase(IoPortDirection.Forward)]
    [TestCase(IoPortDirection.Reverse)]
    public void ContinuousIoPortTransfersRefreshBothCellsBeforeWorkEnds(IoPortDirection direction)
    {
        using var work = new CellLoreTestWork();
        using var port = new IoPortTransferFixture(direction, frameBudget: TimeSpan.FromTicks(1));
        var local = port.Left[0].childItem!;
        var drive = port.DriveCell!;
        var (source, target) = direction == IoPortDirection.Forward ? (local, drive) : (drive, local);
        for (var i = 0; i < 6; i++) port.AddRoot(source, 200 + i, new GameItem("material" + i));
        work.Drain();

        var sourcePage = port.Pages(source)[1];
        var targetPage = port.Pages(target)[1];
        work.NextFrame(() => port.SecondWithoutFrames());
        Assert.That((work.StoredTypes(source), work.StoredTypes(target)), Is.EqualTo((6, 0)));

        for (var moved = 2; moved <= 4; moved++)
        {
            (int Source, int Target) reads = default;
            work.NextFrame(() =>
            {
                port.Frame();
                reads = (sourcePage.childItems.SnapshotReads, targetPage.childItems.SnapshotReads);
            });

            Assert.That(port.State.CommittedRoots(0, local.uniqueId), Is.EqualTo(moved));
            Assert.That(work.StoredTypes(source), Is.InRange(6 - moved, 6));
            Assert.That(work.StoredTypes(target), Is.InRange(0, moved));
            Assert.That((sourcePage.childItems.SnapshotReads, targetPage.childItems.SnapshotReads), Is.EqualTo(reads));
        }

        Assert.That(work.StoredTypes(source), Is.LessThan(6));
        Assert.That(work.StoredTypes(target), Is.GreaterThan(0));
        Assert.That(port.State.Settings.Running, Is.True);
    }

    [Test]
    public void QueuedChangesWaitForTheNextFrameAndDecodeToFinish()
    {
        using var work = new CellLoreTestWork();
        var first = CellInventoryFixture.Create();
        work.NextFrame();
        SaveManager.IsDecoding = true;
        GameItem decoded;
        try
        {
            decoded = CellInventoryFixture.Create();
            work.NextFrame();
            Assert.That(BasicCellHandler.Instance.TryGetContents(first, out _, out _), Is.False);
            Assert.That(BasicCellHandler.Instance.TryGetContents(decoded, out _, out _), Is.False);
        }
        finally { SaveManager.IsDecoding = false; }
        var latest = CellInventoryFixture.Create();
        work.Advance();
        Assert.That(BasicCellHandler.Instance.TryGetContents(latest, out _, out _), Is.False);
        work.Drain();
        Assert.That(work.StoredTypes(first), Is.Zero);
        Assert.That(work.Cache.Read(decoded).Single().Key, Is.EqualTo("cell_storage_pending"));
        work.Drain();
        Assert.That(work.StoredTypes(decoded), Is.Zero);
        Assert.That(work.StoredTypes(latest), Is.Zero);
    }

    [Test]
    public void ConservativeStorageInvalidationDefersReadUntilHover()
    {
        using var work = new CellLoreTestWork();
        var cell = CellInventoryFixture.Create();
        work.Drain();
        BasicCellHandler.Instance.Invalidate(cell);
        Assert.That(work.Pending, Is.Empty);
        Assert.That(work.Cache.Read(cell).Single().Key, Is.EqualTo("cell_storage_pending"));
        work.Drain();
        Assert.That(work.StoredTypes(cell), Is.Zero);
    }

    [Test]
    public void SeveralRejectedRootsAreHandledInOneColdRead()
    {
        using var work = new CellLoreTestWork();
        var cell = CellInventoryFixture.Create();
        Assert.That(CellPages.TryAppendStripPage(cell, PageGeometry.Strip(new BoundingSize(1, 2), 16)), Is.True);
        var page = CellPages.PageAt(cell, 1)!;
        var first = new GameItem("first") { modifiedShape = new GridShape(0, 0), unitCount = 0 };
        var second = new GameItem("second") { modifiedShape = new GridShape(1, 0), unitCount = 0 };
        page.Place(first);
        page.Place(second);
        var before = CellReadProfile.Take();
        work.Drain();

        Assert.That((CellReadProfile.Take() - before).Pages, Is.EqualTo(2));
        Assert.That(CellPages.IsExcludedRoot(cell, first), Is.True);
        Assert.That(CellPages.IsExcludedRoot(cell, second), Is.True);
        Assert.That(work.Cache.Read(cell).Select(line => line.Key), Does.Contain("cell_storage_page_protected"));
    }

    [Test]
    public void LoreExclusionDoesNotRegisterASaveRecordUpdateUntilStorageReadsTheCell()
    {
        CellContentsTag.Clear();
        try
        {
            using var work = new CellLoreTestWork();
            var cell = CellInventoryFixture.Create();
            Assert.That(CellPages.TryAppendStripPage(cell, PageGeometry.Strip(new BoundingSize(1, 2), 16)), Is.True);
            var page = CellPages.PageAt(cell, 1)!;
            var rejected = new GameItem("broken") { modifiedShape = new GridShape(0, 0), unitCount = 0 };
            page.Place(rejected);
            cell.ModifyTag(CellContentsTag.Tag, state => state.Enable().SetString("old record"));
            var tagWrites = cell.TagWrites;

            work.Drain();
            Assert.That(CellPages.IsExcludedRoot(cell, rejected), Is.True);
            CellContentsTag.BeforeSave();
            Assert.That(cell.TagWrites, Is.EqualTo(tagWrites));
            Assert.That(cell.GetTagReadonly(CellContentsTag.Tag).GetString(), Is.EqualTo("old record"));

            BasicCellHandler.Instance.LoadView(cell, CellWriteState.Writable);
            CellContentsTag.BeforeSave();
            Assert.That(cell.IsTag(CellContentsTag.Tag), Is.False);
        }
        finally { CellContentsTag.Clear(); }
    }

    [Test]
    public void AssemblyAuditChecksTheHostAndItsComponentWithoutReadingPageContents()
    {
        var cell = CellInventoryFixture.Create();
        var page = CellPages.PageAt(cell, 0)!;
        var reads = page.childItems.SnapshotReads;
        Assert.That(BasicCellHandler.Instance.IsAssemblyConsistent(cell), Is.True);
        var component = CellContentWindow.Component(cell)!;
        component.unitCount = 2;
        Assert.That(BasicCellHandler.Instance.IsAssemblyConsistent(cell), Is.False);
        Assert.That(component.parentInventory.Expel(component), Is.True);
        cell.identifier = StorageCellDisassemblyRecipe.HousingId;
        Assert.That(BasicCellHandler.Instance.IsAssemblyConsistent(cell), Is.True);
        Assert.That(page.childItems.SnapshotReads, Is.EqualTo(reads));
    }
}

internal sealed class CellLoreTestWork : IDisposable
{
    internal readonly Queue<IEnumerator> Pending = new();
    internal readonly CellLoreCache Cache;
    private readonly List<Exception> _errors = new();
    private int _frame;
    private readonly StorageEventBus _events = new(Assert.Fail);

    internal CellLoreTestWork()
    {
        CellChangeEvents.Bus = _events;
        Cache = new CellLoreCache(_events, routine => { Pending.Enqueue(routine); return true; }, () => _frame, _errors.Add);
        Cache.Enable();
    }

    internal int StoredTypes(GameItem cell) =>
        (int)Cache.Read(cell).Single(line => line.Key == "cell_storage_types").Arguments[0];

    internal void Advance()
    {
        if (Pending.TryPeek(out var work) && !work.MoveNext()) Pending.Dequeue();
    }

    internal void NextFrame(Action? update = null)
    {
        _frame++;
        update?.Invoke();
        Advance();
    }

    internal void Drain()
    {
        while (Pending.Count != 0) NextFrame();
        Assert.That(_errors, Is.Empty);
    }

    public void Dispose()
    {
        Cache.Dispose();
        if (CellChangeEvents.Bus == _events) CellChangeEvents.Bus = null;
        _events.Dispose();
    }
}
