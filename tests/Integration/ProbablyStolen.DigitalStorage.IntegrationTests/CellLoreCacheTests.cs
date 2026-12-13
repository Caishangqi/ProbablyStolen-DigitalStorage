using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines;
using ProbablyStolen.DigitalStorage.Common.Domain.Recipes;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
[NonParallelizable]
internal sealed class CellLoreCacheTests
{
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

        NativeItemMove.Mutate(page, () => page.UncheckedAccept(root));
        Assert.That(work.StoredTypes(cell), Is.Zero, "Keep the last committed value until the move settles.");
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
        CellUpgradeInventory.RaiseModulesChanged(cell);
        CellHealth.Set(cell, new CellHealthState(CellHealthStatus.ReadOnly));
        Assert.That(work.Pending, Has.Count.EqualTo(1));
        work.Drain();

        Assert.That(work.Cache.Read(cell).Select(line => line.Key), Does.Contain("cell_storage_equal_distribution"));
        Assert.That(work.Cache.Read(cell).Select(line => line.Key), Does.Contain("cell_storage_migration_refused"));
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
        Assert.That(work.StoredTypes(decoded), Is.Zero);
        Assert.That(work.StoredTypes(latest), Is.Zero);
    }

    [Test]
    public void ConservativeStorageInvalidationDoesNotStartAnotherRead()
    {
        using var work = new CellLoreTestWork();
        var cell = CellInventoryFixture.Create();
        work.Drain();
        BasicCellHandler.Instance.Invalidate(cell);
        Assert.That(work.Pending, Is.Empty);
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

    internal CellLoreTestWork()
    {
        Cache = new CellLoreCache(routine => { Pending.Enqueue(routine); return true; }, () => _frame, _errors.Add);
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

    public void Dispose() => Cache.Dispose();
}
