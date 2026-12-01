using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class TerminalInventoryReadTests
{
    [TestCase(false)]
    [TestCase(true)]
    public void Read_ColdOrWarmCell_YieldsBeforePublishingCompleteSampleMap(bool warm)
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var cell = fixture.DriveCell!;
        var root = fixture.AddRoot(cell, 101);
        fixture.AddRoot(cell, 102);
        root.unitCount = 3;
        if (warm) Assert.That(fixture.Storage.ReadCell(cell), Is.Not.Null);
        var key = StorageService.Identify(root)!;
        using var read = fixture.Storage.BeginTerminalRead(terminal);
        long tick = 0;
        using var load = new TerminalFirstLoad(read.Read(), read.TryPublish, () => tick++, 1);
        var slices = 0;
        while (load.State == TerminalLoadState.Pending && slices++ < 100)
        {
            Assert.That(read.FindPreviewSample(key), Is.Null);
            load.Advance(() => true);
        }
        Assert.That(slices, Is.GreaterThan(4));
        Assert.That(load.State, Is.EqualTo(TerminalLoadState.Complete));
        var entry = read.Snapshot!.Entries.Single();
        Assert.That(entry.Amount, Is.EqualTo(2));
        Assert.That(entry.TotalUnits, Is.EqualTo(4));
        Assert.That(read.FindPreviewSample(key), Is.SameAs(root));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void HasNetworkChanged_PowerHintsDuringLoadingOrAfterPublish_CheckOnlyRelevantState(bool published)
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var cell = fixture.DriveCell!;
        fixture.AddRoot(cell, 107);
        using var read = fixture.Storage.BeginTerminalRead(terminal);
        using var steps = read.Read().GetEnumerator();
        Assert.That(steps.MoveNext(), Is.True);
        if (published)
        {
            while (steps.MoveNext()) { }
            Assert.That(read.TryPublish(), Is.True);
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
        using var offline = fixture.Storage.BeginTerminalRead(terminal);
        foreach (var _ in offline.Read()) { }
        Assert.That(offline.TryPublish(), Is.True);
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
    [TestCase("version")]
    [TestCase("native_event")]
    [TestCase("topology")]
    public void TryPublish_CompletedReadBecameStale_LeavesPreviousSampleMapUntouched(string change)
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var cell = fixture.DriveCell!;
        var root = fixture.AddRoot(cell, 101);
        var key = StorageService.Identify(root)!;
        using var oldRead = fixture.Storage.BeginTerminalRead(terminal);
        foreach (var _ in oldRead.Read()) { }
        Assert.That(oldRead.TryPublish(), Is.True);
        using var read = fixture.Storage.BeginTerminalRead(terminal);
        foreach (var _ in read.Read()) { }
        Assert.That(read.Snapshot!.Entries.Single().TotalUnits, Is.EqualTo(1));
        switch (change)
        {
            case "units": root.unitCount = 2; break;
            case "version": CellInventoryCache.Forget(cell); break;
            case "native_event": CellPages.NotifyLayoutWritten(cell); break;
            case "topology": fixture.Grid.Expel(fixture.Controller); break;
        }

        Assert.That(read.TryPublish(), Is.False);
        Assert.That(oldRead.FindPreviewSample(key), Is.SameAs(root));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void TryPublish_ColdReadRecordedOldIdentity_RejectsEvenAfterDeferredCheckFindsNoCache(bool inReadScope)
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var cell = fixture.DriveCell!;
        var root = fixture.AddRoot(cell, 105);
        root.shortDescription = "original";
        root.ReadIdentityComponent = () => root.shortDescription + "/" + root.GetTagReadonly("test_identity").GetString();
        var oldKey = StorageService.Identify(root)!;
        var scheduled = new Queue<Action>();
        var evictions = 0;
        using var watch = WatchChanges(scheduled, () => evictions++);
        using var read = fixture.Storage.BeginTerminalRead(terminal);
        using var steps = read.Read().GetEnumerator();
        while (read.FindSample(oldKey) == null) Assert.That(steps.MoveNext(), Is.True);
        Assert.That(read.FindSample(oldKey), Is.SameAs(root));
        Assert.That(CellInventoryCache.TryGet(cell, out _, out _), Is.False);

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
        scheduled.Dequeue()();
        Assert.That(evictions, Is.Zero);
        while (steps.MoveNext()) { }

        Assert.That(read.TryPublish(), Is.False);
        Assert.That(CellInventoryCache.TryGet(cell, out _, out _), Is.False);
        Assert.That(read.FindPreviewSample(oldKey), Is.Null);
        Assert.That(read.FindPreviewSample(newKey), Is.Null);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void TryPublish_StartedAfterMutationBeforeDeferredCheck_DoesNotAdoptUnverifiedWarmKey(bool identityChanged)
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var cell = fixture.DriveCell!;
        var root = fixture.AddRoot(cell, 106);
        ChangeTag(root, "original");
        root.ReadIdentityComponent = () => root.GetTagReadonly("test_identity").GetString();
        Assert.That(fixture.Storage.ReadCell(cell), Is.Not.Null);
        var oldKey = StorageService.Identify(root)!;
        var scheduled = new Queue<Action>();
        var evictions = 0;
        using var watch = WatchChanges(scheduled, () => evictions++);

        ChangeTag(root, identityChanged ? "updated" : "original");
        using var read = fixture.Storage.BeginTerminalRead(terminal);
        foreach (var _ in read.Read()) { }

        Assert.That(read.TryPublish(), Is.False);
        Assert.That(read.FindPreviewSample(oldKey), Is.Null);
        Assert.That(CellInventoryCache.TryGet(cell, out _, out _), Is.True, "The deferred check still owns synchronous eviction.");
        scheduled.Dequeue()();
        Assert.That(evictions, Is.EqualTo(identityChanged ? 1 : 0));
        Assert.That(CellInventoryCache.TryGet(cell, out _, out _), Is.EqualTo(!identityChanged));

        using var retry = fixture.Storage.BeginTerminalRead(terminal);
        foreach (var _ in retry.Read()) { }
        Assert.That(retry.TryPublish(), Is.True);
        Assert.That(retry.Snapshot!.Entries.Single().Key, Is.EqualTo(StorageService.Identify(root)));
    }

    [Test]
    public void TryPublish_UnrelatedCellMutates_DoesNotDiscardTheRead()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var root = fixture.AddRoot(fixture.DriveCell!, 103);
        using var read = fixture.Storage.BeginTerminalRead(terminal);
        foreach (var _ in read.Read()) { }
        CellPages.NotifyLayoutWritten(fixture.Left[0].childItem!);

        Assert.That(read.TryPublish(), Is.True);
        Assert.That(read.FindPreviewSample(StorageService.Identify(root)!), Is.SameAs(root));
    }

    [Test]
    public void Read_OnlineCellWithBrokenPageLinks_ReportsUnavailable()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var cell = fixture.DriveCell!;
        var root = fixture.AddRoot(cell, 104);
        fixture.Pages(cell)[1].parents.Clear();
        using var read = fixture.Storage.BeginTerminalRead(terminal);
        foreach (var _ in read.Read()) { }

        Assert.That(read.TryPublish(), Is.True);
        Assert.That(read.Snapshot!.Online, Is.True);
        Assert.That(read.Snapshot.StorageUnavailable, Is.True);
        Assert.That(read.Snapshot.Entries, Is.Empty);
        Assert.That(read.FindPreviewSample(StorageService.Identify(root)!), Is.Null);
    }

    [Test]
    public void Read_NetworkWithoutController_PublishesOfflineRatherThanEmptyOnlineInventory()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        fixture.Grid.Expel(fixture.Controller);
        using var read = fixture.Storage.BeginTerminalRead(terminal);
        foreach (var _ in read.Read()) { }

        Assert.That(read.TryPublish(), Is.True);
        Assert.That(read.Snapshot!.Online, Is.False);
        Assert.That(read.Snapshot.StorageUnavailable, Is.False);
    }

    private static void ChangeTag(GameItem item, string value)
    {
        item.ModifyTag("test_identity", tag => tag.Enable().SetString(value));
        StoredItemChanges.Changed(item, restorable: false);
    }

    private static IDisposable WatchChanges(Queue<Action> scheduled, Action changed)
    {
        var checks = new StoredRootChecks<GameItem, GameItem>(scheduled.Enqueue, StoredItemChanges.StillMatches,
            CellInventoryCache.ForgetWithRoots, changed);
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
