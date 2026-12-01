using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Api.Storage;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Platform.Api;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class TerminalInventoryChangesTests
{
    [Test]
    public void TryDrain_PerformedStoreUsesThePageHook_AndUnrelatedCellsAreNeverRead()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var source = new GameGridInventory();
        var item = new GameItem("apple") { unitCount = 4 };
        source.Place(item);
        var secondDrive = new GameItem(DriveItem.ItemId) { uniqueId = 71 };
        fixture.Grid.Place(secondDrive);
        fixture.Grid.Touch(fixture.Controller, secondDrive);
        var secondBay = fixture.AddDriveNamedBay(secondDrive);
        var untouched = fixture.AddCellToSlot(secondBay, 72);
        using var read = Open(fixture, terminal);
        var unrelated = fixture.Left[0].childItem!;
        var otherPage = fixture.Pages(unrelated)[0];
        var otherReads = otherPage.childItems.SnapshotReads;
        var page = fixture.Pages(fixture.DriveCell!)[0];
        var pageReads = page.childItems.SnapshotReads;
        var untouchedPage = fixture.Pages(untouched)[0];
        var untouchedReads = untouchedPage.childItems.SnapshotReads;
        Assert.That(fixture.Storage.StoreRefusals(terminal, new[] { item }), Is.EqualTo(new string?[] { null }));
        Assert.That(Drain(read), Is.Empty);

        Assert.That(fixture.Store(terminal, item).Status, Is.EqualTo(TerminalInsertionStatus.Success));
        CellPages.NotifyLayoutWritten(unrelated);
        var scanCount = fixture.Grid.NeighborScans;
        var change = Drain(read).Single();
        Assert.That(fixture.Grid.NeighborScans, Is.EqualTo(scanCount));
        Assert.That(change.Entry.Amount, Is.EqualTo(1));
        Assert.That(change.Entry.TotalUnits, Is.EqualTo(4));
        Assert.That(change.SampleChanged, Is.True);
        Assert.That(read.FindPreviewSample(change.Entry.Key), Is.SameAs(item));
        Assert.That(page.childItems.SnapshotReads, Is.GreaterThan(pageReads));
        var readsAfter = page.childItems.SnapshotReads;
        Assert.That(Drain(read), Is.Empty);
        Assert.That(page.childItems.SnapshotReads, Is.EqualTo(readsAfter));
        Assert.That(otherPage.childItems.SnapshotReads, Is.EqualTo(otherReads));
        Assert.That(untouchedPage.childItems.SnapshotReads, Is.EqualTo(untouchedReads));
    }

    [Test]
    public void TryDrain_RollbackAndAmountChanges_PublishOnlySettledAbsoluteAmountsAndSampleReplacement()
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
    public void GetAvailableStacks_UnhookedUnitEdit_QueuesOneAbsoluteUpdateForTheReadCell()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var cell = fixture.DriveCell!;
        var root = fixture.AddRoot(cell, 311);
        root.unitCount = 2;
        var unrelated = fixture.Pages(fixture.Left[0].childItem!)[1].childItems;
        var secondDrive = new GameItem(DriveItem.ItemId) { uniqueId = 73 };
        fixture.Grid.Place(secondDrive);
        fixture.Grid.Touch(fixture.Controller, secondDrive);
        var other = fixture.AddCellToSlot(fixture.AddDriveNamedBay(secondDrive), 74);
        var otherRoots = fixture.Pages(other)[1].childItems;
        using var read = Open(fixture, terminal);
        var key = read.Snapshot!.Entries.Single().Key;
        var storedRoots = fixture.Pages(cell)[1].childItems;
        var access = new ExternalAccessScope(item => CellPages.CellOfStored(item, out _), _ => true,
            fixture.Storage.Compact, () => 0, () => true, _ => { });
        var api = new NetworkStorageFacade(fixture.Storage, terminal, access, new ApiThread(), _ => { }, () => { });
        var remoteReads = unrelated.SnapshotReads;

        root.unitCount = 3;
        var beforeRead = storedRoots.SnapshotReads;
        Assert.That(Drain(read), Is.Empty);
        Assert.That(storedRoots.SnapshotReads, Is.EqualTo(beforeRead));
        var counts = new KeyCounter();
        Assert.That(api.GetAvailableStacks(counts), Is.EqualTo(StorageStatus.Done));
        Assert.That(counts.Get(key), Is.EqualTo(3));
        var mountedReads = otherRoots.SnapshotReads;
        var scanCount = fixture.Grid.NeighborScans;
        var change = Drain(read).Single();
        Assert.That(change.Entry.Key, Is.EqualTo(key));
        Assert.That(change.Entry.Amount, Is.EqualTo(1));
        Assert.That(change.Entry.TotalUnits, Is.EqualTo(3));
        Assert.That(change.SampleChanged, Is.False);
        var afterUpdate = storedRoots.SnapshotReads;
        Assert.That(Drain(read), Is.Empty);
        Assert.That(storedRoots.SnapshotReads, Is.EqualTo(afterUpdate));
        Assert.That(otherRoots.SnapshotReads, Is.EqualTo(mountedReads));
        Assert.That(unrelated.SnapshotReads, Is.EqualTo(remoteReads));
        Assert.That(fixture.Grid.NeighborScans, Is.EqualTo(scanCount));
    }

    [Test]
    public void TryPublish_DifferentReaderFindsAnUnhookedEdit_NotifiesTheExistingBaseline()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var root = fixture.AddRoot(fixture.DriveCell!, 312);
        using var read = Open(fixture, terminal);
        root.unitCount = 3;
        using var newer = Open(fixture, terminal);

        Assert.That(newer.Snapshot!.Entries.Single().TotalUnits, Is.EqualTo(3));
        Assert.That(Drain(newer), Is.Empty);
        Assert.That(Drain(read).Single().Entry.TotalUnits, Is.EqualTo(3));
        Assert.That(Drain(read), Is.Empty);
    }

    [Test]
    public void TryDrain_ApiAndIoPortMoves_ShareCommittedCellNotification()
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
        var api = new NetworkStorageFacade(fixture.Storage, terminal, access, new ApiThread(), _ => { }, () => apiRetry++);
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
    public void TryDrain_InvalidatedOrDisposedScope_DoesNotPublishAFalseEmptyInventory()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var cell = fixture.DriveCell!;
        var root = fixture.AddRoot(cell, 501);
        using var read = Open(fixture, terminal);
        fixture.Pages(cell)[1].parents.Clear();
        CellPages.QueueInventoryChange(cell);
        Assert.That(read.TryDrain(out var rejected), Is.False);
        Assert.That(rejected, Is.Empty);
        Assert.That(read.Snapshot!.Entries.Single().Key, Is.EqualTo(StorageService.Identify(root)));
        read.Dispose();
        CellPages.QueueInventoryChange(cell);
        Assert.That(read.TryDrain(out var disposed), Is.False);
        Assert.That(disposed, Is.Empty);
    }

    private static StorageService.TerminalInventoryRead Open(IoPortTransferFixture fixture, GameItem terminal)
    {
        var read = fixture.Storage.BeginTerminalRead(terminal);
        foreach (var _ in read.Read()) { }
        Assert.That(read.TryPublish(), Is.True);
        return read;
    }

    private static StorageService.TerminalInventoryRead.Change[] Drain(StorageService.TerminalInventoryRead read)
    {
        Assert.That(read.TryDrain(out var changes), Is.True);
        return changes.ToArray();
    }
}
