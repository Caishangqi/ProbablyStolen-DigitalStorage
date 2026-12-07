using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Events;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class StoredItemEventsTests
{
    [Test]
    public void Store_MixedBatch_PublishesOnlyConfirmedRootsAfterTheMove()
    {
        var pending = new Queue<Action>();
        var errors = new List<string>();
        using var fixture = new IoPortTransferFixture(scheduleItemEvents: pending.Enqueue, eventError: errors.Add);
        using var faulty = fixture.OnItemStored(_ => throw new InvalidOperationException("closed window"));
        var entries = new List<ItemStored>();
        using var listener = fixture.OnItemStored(entries.Add);
        var terminal = fixture.AddTerminal();
        var workbench = new GameItem("digital_storage.cell_workbench");
        fixture.Grid.Place(workbench);
        var workbenchSlot = new GameSlotInventory { Owner = workbench, parent = workbench };
        var cell = fixture.AddCellToSlot(workbenchSlot, 80);
        var otherWorkbench = new GameItem(workbench.identifier);
        fixture.Grid.Place(otherWorkbench);
        var roots = new[] { fixture.Controller, workbench };

        fixture.Storage.StoreRefusals(terminal, roots);
        Assert.That(pending, Is.Empty);
        var result = fixture.Storage.Store(terminal, roots, null);
        Assert.That(result.StoredAmount, Is.EqualTo(1));
        Assert.That(entries, Is.Empty);
        Assert.That(pending, Has.Count.EqualTo(1));
        pending.Dequeue()();

        var entry = entries.Single();
        Assert.That(errors, Has.Count.EqualTo(1));
        Assert.That(entry.Root, Is.SameAs(workbench));
        Assert.That(entry.Cell, Is.SameAs(fixture.DriveCell));
        Assert.That(entry.Units, Is.EqualTo(1));
        Assert.That(entry.Contains(cell), Is.True);
        Assert.That(entry.Contains(otherWorkbench), Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Store_RootNoLongerInCellOrRunEnds_SkipsPendingEvent(bool endRun)
    {
        var pending = new Queue<Action>();
        var received = 0;
        using var fixture = new IoPortTransferFixture(scheduleItemEvents: pending.Enqueue);
        using var listener = fixture.OnItemStored(_ => received++);
        var terminal = fixture.AddTerminal();
        var drive = new GameItem(DriveItem.ItemId);
        fixture.Grid.Place(drive);

        var result = fixture.Storage.Store(terminal, new[] { drive }, null);
        Assert.That(result.StoredAmount, Is.EqualTo(1));
        if (endRun) fixture.ResetStoredItems();
        else
        {
            drive.parentInventory.Expel(drive);
            fixture.Grid.Place(drive);
        }

        pending.Dequeue()();
        Assert.That(received, Is.Zero);
    }

    [Test]
    public void IoPort_MoveBetweenCells_DoesNotPublishAnEntry()
    {
        var pending = new Queue<Action>();
        using var fixture = new IoPortTransferFixture(scheduleItemEvents: pending.Enqueue);
        var root = fixture.AddRoot(fixture.Left[0].childItem!, 63);
        fixture.Callback();

        Assert.That(CellPages.CellOfStored(root, out _), Is.SameAs(fixture.DriveCell));
        Assert.That(pending, Is.Empty);
    }
}
