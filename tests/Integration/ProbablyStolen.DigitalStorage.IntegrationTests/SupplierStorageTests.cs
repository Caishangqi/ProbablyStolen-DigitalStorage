using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Api.Storage;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Api;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class SupplierStorageTests
{
    [Test]
    public void Load_ColdCell_LoadsInStepsAndShowsNoSampleBeforeCommit()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var cell = fixture.DriveCell!;
        var root = fixture.AddRoot(cell, 101);
        fixture.AddRoot(cell, 102);
        root.unitCount = 3;
        BasicCellHandler.Invalidate(cell);
        var key = StorageService.Identify(root)!;
        using var read = fixture.Storage.BeginTerminalRead(terminal);
        long tick = 0;
        using var load = new TerminalFirstLoad(read.Load(), read.TryCommit, () => tick++, () => 1);
        var slices = 0;
        while (load.State == TerminalLoadState.Pending && slices++ < 100)
        {
            Assert.That(read.FindPreviewSample(key), Is.Null);
            load.Advance(() => true);
        }

        Assert.That(slices, Is.GreaterThan(4));
        Assert.That(load.State, Is.EqualTo(TerminalLoadState.Complete));
        Assert.That(BasicCellHandler.IsLoaded(cell), Is.True);
        var entry = read.Snapshot!.Entries.Single();
        Assert.That(entry.Amount, Is.EqualTo(2));
        Assert.That(entry.TotalUnits, Is.EqualTo(4));
        Assert.That(read.FindPreviewSample(key), Is.SameAs(root));
        Assert.That(read.Report.CellsRead, Is.EqualTo(1));
        Assert.That(read.Report.Reads.Roots, Is.EqualTo(2));
        Assert.That(read.Report.Reads.Pages, Is.EqualTo(fixture.Pages(cell).Length));
    }

    [Test]
    public void Load_LoadedCell_SumsItsContentsWithoutReadingRoots()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var cell = fixture.DriveCell!;
        fixture.AddRoot(cell, 103);
        fixture.AddRoot(cell, 104);
        Assert.That(fixture.Storage.ReadCell(cell), Is.Not.Null);
        var roots = fixture.Pages(cell)[1].childItems;
        var reads = roots.SnapshotReads;

        using var read = Open(fixture, terminal);

        Assert.That(read.Snapshot!.Entries.Single().Amount, Is.EqualTo(2));
        Assert.That(roots.SnapshotReads, Is.EqualTo(reads));
        Assert.That(read.Report.CellsRead, Is.Zero);
        Assert.That(read.Report.Reads.Roots, Is.Zero);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void HasNetworkChanged_PowerHintsDuringLoadingOrAfterCommit_CheckOnlyRelevantState(bool committed)
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var cell = fixture.DriveCell!;
        fixture.AddRoot(cell, 107);
        using var read = fixture.Storage.BeginTerminalRead(terminal);
        using var steps = read.Load().GetEnumerator();
        Assert.That(steps.MoveNext(), Is.True);
        if (committed)
        {
            while (steps.MoveNext()) { }
            Assert.That(read.TryCommit(), Is.True);
        }
        var roots = fixture.Pages(cell)[1].childItems;
        var reads = roots.SnapshotReads;

        // The battery draw does not turn the local network off.
        Assert.That(read.HasNetworkChanged(), Is.False);
        var remote = new GameItem(ControllerItem.ItemId) { uniqueId = 80 };
        fixture.Grid.Place(remote);
        Assert.That(read.HasNetworkChanged(), Is.False);
        fixture.Grid.Expel(remote);
        Assert.That(read.HasNetworkChanged(), Is.False);
        Assert.That(roots.SnapshotReads, Is.EqualTo(reads));

        fixture.Powered = false;
        Assert.That(read.HasNetworkChanged(), Is.True);
        using var offline = Open(fixture, terminal);
        Assert.That(offline.Snapshot!.Online, Is.False);
        Assert.That(offline.HasNetworkChanged(), Is.False);
        fixture.Powered = true;
        Assert.That(offline.HasNetworkChanged(), Is.True);
        Assert.That(roots.SnapshotReads, Is.EqualTo(reads));

        var drive = new GameItem(DriveItem.ItemId) { uniqueId = 81 };
        fixture.Grid.Place(drive);
        fixture.Grid.Touch(fixture.Controller, drive);
        fixture.AddCellToSlot(fixture.AddDriveNamedBay(drive), 82);
        Assert.That(read.HasNetworkChanged(), Is.True);
        Assert.That(roots.SnapshotReads, Is.EqualTo(reads));
    }

    [TestCase("units")]
    [TestCase("invalidated")]
    [TestCase("layout")]
    public void TryCommit_CellChangedAfterLoad_CommitsAndTheNextDrainReportsTheChange(string change)
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var cell = fixture.DriveCell!;
        var root = fixture.AddRoot(cell, 108);
        var page = fixture.Pages(cell)[1];
        using var read = fixture.Storage.BeginTerminalRead(terminal);
        foreach (var _ in read.Load()) { }
        Assert.That(read.Snapshot!.Entries.Single().TotalUnits, Is.EqualTo(1));
        switch (change)
        {
            case "units":
                root.unitCount = 2;
                page.onSlotChangeAmountItemFunc!.Invoke(root, page, null);
                break;
            case "invalidated":
                root.unitCount = 2;
                BasicCellHandler.Invalidate(cell);
                break;
            case "layout":
                root.unitCount = 2;
                CellPages.NotifyLayoutWritten(cell, contentsFollow: false);
                break;
        }

        Assert.That(read.TryCommit(), Is.True);
        var update = Drain(read).Single();
        Assert.That(update.Entry.TotalUnits, Is.EqualTo(2));
        Assert.That(update.SampleChanged, Is.False);
        Assert.That(Drain(read), Is.Empty);
    }

    [Test]
    public void TryCommit_TopologyChangedAfterLoad_IsObsolete()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        fixture.AddRoot(fixture.DriveCell!, 109);
        using var read = fixture.Storage.BeginTerminalRead(terminal);
        foreach (var _ in read.Load()) { }
        fixture.Grid.Expel(fixture.Controller);

        Assert.That(read.TryCommit(), Is.False);
    }

    [Test]
    public void TryDrain_PerformedStore_SumsOnlyTheChangedCellFromItsContents()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var source = new GameGridInventory();
        var item = new GameItem("apple") { unitCount = 4 };
        source.Place(item);
        var secondDrive = new GameItem(DriveItem.ItemId) { uniqueId = 71 };
        fixture.Grid.Place(secondDrive);
        fixture.Grid.Touch(fixture.Controller, secondDrive);
        var untouched = fixture.AddCellToSlot(fixture.AddDriveNamedBay(secondDrive), 72);
        using var read = Open(fixture, terminal);
        var unrelated = fixture.Left[0].childItem!;
        var otherReads = fixture.Pages(unrelated)[0].childItems.SnapshotReads;
        var untouchedReads = fixture.Pages(untouched)[0].childItems.SnapshotReads;
        Assert.That(fixture.Storage.StoreRefusals(terminal, new[] { item }), Is.EqualTo(new string?[] { null }));
        Assert.That(Drain(read), Is.Empty);

        Assert.That(fixture.Store(terminal, item).Status, Is.EqualTo(TerminalInsertionStatus.Success));
        Assert.That(BasicCellHandler.IsLoaded(fixture.DriveCell!), Is.True, "This mod's own move keeps the contents loaded.");
        var page = (GameGridInventory)item.parentInventory!;
        var pageReads = page.childItems.SnapshotReads;
        var scanCount = fixture.Grid.NeighborScans;
        var change = Drain(read).Single();

        Assert.That(fixture.Grid.NeighborScans, Is.EqualTo(scanCount));
        Assert.That(change.Entry.Amount, Is.EqualTo(1));
        Assert.That(change.Entry.TotalUnits, Is.EqualTo(4));
        Assert.That(change.SampleChanged, Is.True);
        Assert.That(read.FindPreviewSample(change.Entry.Key), Is.SameAs(item));
        Assert.That(page.childItems.SnapshotReads, Is.EqualTo(pageReads), "Sums come from the loaded contents.");
        Assert.That(Drain(read), Is.Empty);
        Assert.That(fixture.Pages(unrelated)[0].childItems.SnapshotReads, Is.EqualTo(otherReads));
        Assert.That(fixture.Pages(untouched)[0].childItems.SnapshotReads, Is.EqualTo(untouchedReads));
    }

    [Test]
    public void TryDrain_OutsideRootChanges_ReloadTheCellAndPublishAbsoluteAmountsAndSampleReplacement()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var cell = fixture.DriveCell!;
        var first = fixture.AddRoot(cell, 201);
        var second = fixture.AddRoot(cell, 202);
        var page = fixture.Pages(cell)[1];
        using var read = Open(fixture, terminal);
        var key = read.Snapshot!.Entries.Single().Key;
        Assert.That(page.Expel(first), Is.True);
        Assert.That(BasicCellHandler.IsLoaded(cell), Is.False, "An outside page change drops the contents.");
        page.UncheckedAccept(first);
        Assert.That(Drain(read), Is.Empty);
        Assert.That(read.FindPreviewSample(key), Is.SameAs(first));

        second.unitCount = 3;
        page.onSlotChangeAmountItemFunc!.Invoke(second, page, null);
        var unitsOnly = Drain(read).Single();
        Assert.That(unitsOnly.Entry.Amount, Is.EqualTo(2));
        Assert.That(unitsOnly.Entry.TotalUnits, Is.EqualTo(4));
        Assert.That(unitsOnly.SampleChanged, Is.False);

        Assert.That(page.Expel(first), Is.True);
        var replacement = Drain(read).Single();
        Assert.That(replacement.SampleChanged, Is.True);
        Assert.That(replacement.Entry.Amount, Is.EqualTo(1));
        Assert.That(read.FindPreviewSample(key), Is.SameAs(second));
        Assert.That(page.Expel(second), Is.True);
        var gone = Drain(read).Single();
        Assert.That(gone.Entry.Amount, Is.Zero);
        Assert.That(gone.Entry.TotalUnits, Is.Zero);
        Assert.That(read.FindPreviewSample(key), Is.Null);
    }

    [Test]
    public void TryDrain_UnhookedUnitEdit_IsNotScannedFor()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var cell = fixture.DriveCell!;
        var root = fixture.AddRoot(cell, 311);
        root.unitCount = 2;
        using var read = Open(fixture, terminal);
        var roots = fixture.Pages(cell)[1].childItems;
        var reads = roots.SnapshotReads;

        // Writes no callback reports are not searched for; the loaded contents stay the record until the cell changes.
        root.unitCount = 3;
        Assert.That(Drain(read), Is.Empty);
        var counts = new KeyCounter();
        fixture.Storage.Mount(terminal).Storage.GetAvailableStacks(counts);
        Assert.That(counts.Get(read.Snapshot!.Entries.Single().Key), Is.EqualTo(2));
        Assert.That(roots.SnapshotReads, Is.EqualTo(reads));
    }

    [Test]
    public void Checkpoint_ViewDroppedDuringTheStep_IsNotCertain()
    {
        using var fixture = new IoPortTransferFixture();
        var cell = fixture.DriveCell!;
        fixture.AddRoot(cell, 401);
        var inventory = fixture.Storage.ReadCell(cell)!;

        BasicCellHandler.Invalidate(cell);

        Assert.That(fixture.Storage.Checkpoint(new[] { (cell, inventory) }), Is.False);
        Assert.That(BasicCellHandler.IsLoaded(cell), Is.False);
    }

    [Test]
    public void TryDrain_ApiAndIoPortMoves_ReportTheirCells()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        using var read = Open(fixture, terminal);
        var fromPort = fixture.AddRoot(fixture.Left[0].childItem!, 601);
        fixture.Callback();
        var portUpdate = Drain(read).Single();
        Assert.That(read.FindPreviewSample(portUpdate.Entry.Key), Is.SameAs(fromPort));
        var apiRetry = 0;
        var access = new ExternalAccessScope(item => CellPages.CellOfStored(item, out _), _ => true,
            fixture.Storage.Compact, () => 0, () => true, _ => { });
        var api = new NetworkStorageFacade(fixture.Storage, terminal, access, new ApiThread(), _ => { }, () => apiRetry++, () => true);
        var fromApi = new GameItem("carrot") { unitCount = 5 };
        new GameGridInventory().Place(fromApi);
        var player = new PlayerSource("test");
        Assert.That(api.Insert(fromApi, 5, Actionable.Simulate, player).Status, Is.EqualTo(StorageStatus.Done));
        Assert.That(Drain(read), Is.Empty);
        Assert.That(apiRetry, Is.Zero);
        Assert.That(api.Insert(fromApi, 5, Actionable.Modulate, player).Status, Is.EqualTo(StorageStatus.Done));
        var apiUpdate = Drain(read).Single();
        Assert.That(apiUpdate.Entry.TotalUnits, Is.EqualTo(5));
        Assert.That(read.FindPreviewSample(apiUpdate.Entry.Key), Is.SameAs(fromApi));
        Assert.That(apiRetry, Is.EqualTo(1));
    }

    [Test]
    public void TryDrain_PreEndCallbackFault_StillReadsTheVerifiedOwner()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var item = new GameItem("apple") { unitCount = 2 };
        new GameGridInventory().Place(item);
        Assert.That(fixture.Store(terminal, item).Status, Is.EqualTo(TerminalInsertionStatus.Success));
        var page = (GameGridInventory)item.parentInventory!;
        var second = new GameItem("apple") { unitCount = 5 };
        new GameGridInventory().Place(second);
        second.onSlotAddItemFunc = (_, _, _) => throw new InvalidOperationException("Synthetic callback failure.");
        var ended = 0;
        page.onSlotAddItemEndFunc += (_, _, _) => ended++;
        using var read = Open(fixture, terminal);

        Assert.That(fixture.Store(terminal, second).Status, Is.EqualTo(TerminalInsertionStatus.Success));
        Assert.That(ended, Is.Zero);
        Assert.That(second.parentInventory, Is.SameAs(page));
        var change = Drain(read).Single();
        Assert.That(change.Entry.Amount, Is.EqualTo(2));
        Assert.That(change.Entry.TotalUnits, Is.EqualTo(7));
    }

    [Test]
    public void TryDrain_DroppedCellCannotBeRead_OrDisposed_DoesNotPublishAFalseEmptyInventory()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var cell = fixture.DriveCell!;
        var root = fixture.AddRoot(cell, 501);
        using var read = Open(fixture, terminal);
        fixture.Pages(cell)[1].parents.Clear();
        BasicCellHandler.Invalidate(cell);
        Assert.That(read.TryDrain(out var rejected), Is.False);
        Assert.That(rejected, Is.Empty);
        Assert.That(read.Snapshot!.Entries.Single().Key, Is.EqualTo(StorageService.Identify(root)));
        read.Dispose();
        CellPages.QueueInventoryChange(cell);
        Assert.That(read.TryDrain(out var disposed), Is.False);
        Assert.That(disposed, Is.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void TryDrain_StoredRootIdentityChanges_WaitsForTheDeferredCheckThenReportsBothTypes(bool inReadScope)
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var cell = fixture.DriveCell!;
        var root = fixture.AddRoot(cell, 105);
        root.shortDescription = "original";
        root.ReadIdentityComponent = () => root.shortDescription + "/" + root.GetTagReadonly("test_identity").GetString();
        BasicCellHandler.InvalidateWithRoots(cell);
        var oldKey = StorageService.Identify(root)!;
        var scheduled = new Queue<Action>();
        var evictions = 0;
        using var watch = WatchChanges(scheduled, () => evictions++);
        using var read = Open(fixture, terminal);
        Assert.That(read.FindPreviewSample(oldKey), Is.SameAs(root));

        if (inReadScope)
        {
            using (StoredItemChanges.Read(root)) ChangeTag(root, "updated");
        }
        else
        {
            StoredItemChanges.Changing(root);
            root.shortDescription = "updated";
            StoredItemChanges.Changed(root, restorable: true);
        }
        var newKey = StorageService.Identify(root)!;
        Assert.That(newKey, Is.Not.EqualTo(oldKey));
        Assert.That(Drain(read), Is.Empty, "The changed cell waits for its deferred check.");

        scheduled.Dequeue()();
        Assert.That(evictions, Is.EqualTo(1));
        Assert.That(BasicCellHandler.IsLoaded(cell), Is.False);
        var changes = Drain(read);
        Assert.That(changes.Single(change => change.Entry.Key.Equals(oldKey)).Entry.Amount, Is.Zero);
        Assert.That(changes.Single(change => change.Entry.Key.Equals(newKey)).Entry.Amount, Is.EqualTo(1));
        Assert.That(read.FindPreviewSample(newKey), Is.SameAs(root));
    }

    [Test]
    public void Load_WithOneBrokenPage_ContinuesUsingOtherVerifiedPages()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var cell = fixture.DriveCell!;
        fixture.AddRoot(cell, 104);
        Assert.That(CellPages.TryAppendStripPage(cell, PageGeometry.Strip(new BoundingSize(1, 2), 16)), Is.True);
        var verifiedRoot = new GameItem("test.material")
        {
            uniqueId = 105,
            shape = new GameItemShape { width = 1, height = 2 },
            modifiedShape = new GridShape(0, 0)
        };
        var verifiedPage = fixture.Pages(cell)[2];
        verifiedPage.Place(verifiedRoot);
        verifiedPage.onSlotAddItemEndFunc?.Invoke(verifiedRoot, verifiedPage, null);
        fixture.Pages(cell)[1].parents.Clear();
        BasicCellHandler.Invalidate(cell);
        using var read = Open(fixture, terminal);

        Assert.That(read.Snapshot!.Online, Is.True);
        Assert.That(read.Snapshot.StorageUnavailable, Is.False);
        var key = StorageService.Identify(verifiedRoot)!;
        Assert.That(read.Snapshot.Entries.Select(entry => entry.Key), Does.Contain(key));
        Assert.That(read.Snapshot.Entries.Single(entry => entry.Key.Equals(key)).Amount, Is.EqualTo(1));
        Assert.That(read.Snapshot.Entries.Sum(entry => entry.Amount), Is.EqualTo(1));
        Assert.That(read.FindPreviewSample(key), Is.SameAs(verifiedRoot));
    }

    [Test]
    public void Load_NetworkWithoutController_CommitsOfflineRatherThanEmptyOnlineInventory()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        fixture.Grid.Expel(fixture.Controller);
        using var read = Open(fixture, terminal);

        Assert.That(read.Snapshot!.Online, Is.False);
        Assert.That(read.Snapshot.StorageUnavailable, Is.False);
    }

    private static StorageService.SupplierStorage Open(IoPortTransferFixture fixture, GameItem terminal)
    {
        var read = fixture.Storage.BeginTerminalRead(terminal);
        foreach (var _ in read.Load()) { }
        Assert.That(read.TryCommit(), Is.True);
        return read;
    }

    private static StorageService.SupplierStorage.Change[] Drain(StorageService.SupplierStorage read)
    {
        Assert.That(read.TryDrain(out var changes), Is.True);
        return changes.ToArray();
    }

    private static void ChangeTag(GameItem item, string value)
    {
        item.ModifyTag("test_identity", tag => tag.Enable().SetString(value));
        StoredItemChanges.Changed(item, restorable: false);
    }

    private static IDisposable WatchChanges(Queue<Action> scheduled, Action changed)
    {
        var checks = new StoredRootChecks<GameItem, GameItem>(scheduled.Enqueue, StoredItemChanges.StillMatches,
            BasicCellHandler.InvalidateWithRoots, changed);
        StoredItemChanges.Activate(new StoredItemChanges(StoredItemChanges.Locate, () => false, checks));
        return new ChangeWatch(checks);
    }

    private sealed class ChangeWatch : IDisposable
    {
        private readonly StoredRootChecks<GameItem, GameItem> _checks;

        internal ChangeWatch(StoredRootChecks<GameItem, GameItem> checks) => _checks = checks;

        public void Dispose()
        {
            StoredItemChanges.Activate(null);
            _checks.Close();
        }
    }
}
