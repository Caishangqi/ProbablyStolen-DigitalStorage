using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Network;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class DrivePriorityMountTests
{
    [Test]
    public void PriorityTag_DefaultsWithoutTagAndRemovesTheDefault()
    {
        var drive = new GameItem(DriveItem.ItemId) { uniqueId = 1 };
        Assert.That(PriorityTag.Read(drive), Is.EqualTo(IStorageMounts.DefaultPriority));
        Assert.That(PriorityTag.Read(null), Is.EqualTo(IStorageMounts.DefaultPriority));

        PriorityTag.Write(drive, 5);
        Assert.That(PriorityTag.Read(drive), Is.EqualTo(5));

        PriorityTag.Write(drive, IStorageMounts.DefaultPriority);
        Assert.That(drive.IsTag(PriorityTag.Tag), Is.False);
        Assert.That(PriorityTag.Read(drive), Is.EqualTo(IStorageMounts.DefaultPriority));
    }

    [Test]
    public void PriorityTag_ClampsOnWriteAndOnRead()
    {
        var drive = new GameItem(DriveItem.ItemId) { uniqueId = 1 };
        PriorityTag.Write(drive, 5000);
        Assert.That(PriorityTag.Read(drive), Is.EqualTo(PriorityBounds.Max));

        // A stored value outside the range, as written by hand, reads clamped and is not rewritten.
        drive.ModifyTag(PriorityTag.Tag, state => state.Enable().SetInt(-4000));
        Assert.That(PriorityTag.Read(drive), Is.EqualTo(PriorityBounds.Min));
        Assert.That(drive.GetTagReadonly(PriorityTag.Tag).GetInt(), Is.EqualTo(-4000));
    }

    [Test]
    public void DriveHost_ReadsAndWritesTheDrivePriority()
    {
        var drive = new GameItem(DriveItem.ItemId) { uniqueId = 1 };
        var host = new DriveHost(drive);
        host.SetPriority(-7);

        Assert.That(host.GetPriority(), Is.EqualTo(-7));
        Assert.That(PriorityTag.Read(drive), Is.EqualTo(-7));
    }

    [Test]
    public void Mount_EqualPrioritiesKeepDriveAndBayOrder()
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var firstCell = fixture.DriveCell!;
        var firstDrive = firstCell.parentInventory!.GetParentItem();
        var tiedDrive = new GameItem(DriveItem.ItemId) { uniqueId = 71 };
        var firstBay = new GameSlotInventory { identifier = CellContentWindow.BayPrefix + "0", Owner = tiedDrive };
        var secondBay = new GameSlotInventory { identifier = CellContentWindow.BayPrefix + "1", Owner = tiedDrive };
        tiedDrive.Slots.AddRange(new[] { firstBay, secondBay });
        NativeCellResolver.RegisterBays(tiedDrive, new[] { firstBay, secondBay });
        fixture.Grid.Place(tiedDrive);
        fixture.Grid.Touch(fixture.Controller, tiedDrive);
        var tiedFirstCell = fixture.AddCellToSlot(firstBay, 73);
        var tiedSecondCell = fixture.AddCellToSlot(secondBay, 74);

        var lastDrive = new GameItem(DriveItem.ItemId) { uniqueId = 72 };
        fixture.Grid.Place(lastDrive);
        fixture.Grid.Touch(fixture.Controller, lastDrive);
        var lastCell = fixture.AddCellToSlot(fixture.AddDriveNamedBay(lastDrive), 75);
        PriorityTag.Write(firstDrive, 5);
        PriorityTag.Write(tiedDrive, 5);
        PriorityTag.Write(lastDrive, 5);

        var mounted = fixture.Storage.Mount(terminal);
        var inventoryOf = mounted.Inventories.ToDictionary(pair => pair.Cell, pair => pair.Inventory);

        Assert.That(mounted.ExtractOrder(), Is.EqualTo(new[]
        {
            inventoryOf[firstCell], inventoryOf[tiedFirstCell], inventoryOf[tiedSecondCell], inventoryOf[lastCell]
        }));
    }

    [TestCase(5, -5)]
    [TestCase(-5, 5)]
    public void Mount_EachDriveMountsItsCellsAtItsOwnPriority(int firstPriority, int secondPriority)
    {
        using var fixture = new IoPortTransferFixture();
        var terminal = fixture.AddTerminal();
        var firstCell = fixture.DriveCell!;
        var firstDrive = firstCell.parentInventory!.GetParentItem();
        var secondDrive = new GameItem(DriveItem.ItemId) { uniqueId = 71 };
        fixture.Grid.Place(secondDrive);
        fixture.Grid.Touch(fixture.Controller, secondDrive);
        var secondCell = fixture.AddCellToSlot(fixture.AddDriveNamedBay(secondDrive), 72);
        PriorityTag.Write(firstDrive, firstPriority);
        PriorityTag.Write(secondDrive, secondPriority);

        var mounted = fixture.Storage.Mount(terminal);
        var inventoryOf = mounted.Inventories.ToDictionary(pair => pair.Cell, pair => pair.Inventory);
        var low = firstPriority < secondPriority ? firstCell : secondCell;
        var high = ReferenceEquals(low, firstCell) ? secondCell : firstCell;

        Assert.That(mounted.ExtractOrder(), Is.EqualTo(new[] { inventoryOf[low], inventoryOf[high] }),
            "Extraction takes from the lower priority drive first, whatever the mount order.");
        Assert.That(mounted.Storage.ExtractOrder().Count, Is.EqualTo(2));
    }
}
