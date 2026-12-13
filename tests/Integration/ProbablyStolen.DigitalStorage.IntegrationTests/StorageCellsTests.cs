using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Network;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

/// <summary>Checks handler dispatch over synthetic items; native cell contents are not simulated.</summary>
[TestFixture]
public sealed class StorageCellsTests
{
    [Test]
    public void ItemCells_AreAlwaysHandled()
    {
        var cell = NativeCellResolverTests.CompleteCell();

        Assert.That(StorageCells.GetHandler(cell), Is.SameAs(BasicCellHandler.Instance));
        Assert.That(StorageCells.IsCellHandled(new GameItem("apple")), Is.False);
        Assert.That(StorageCells.IsCellHandled(null), Is.False);
        Assert.That(StorageCells.RemoveCellHandler(BasicCellHandler.Instance), Is.False);
    }

    [Test]
    public void ARegisteredHandler_OpensItsCellsAndDrivesListThem()
    {
        var handler = new FakeHandler("test.fluid_cell");
        StorageCells.AddCellHandler(handler);
        StorageCells.AddCellHandler(handler);
        try
        {
            var cell = new GameItem("test.fluid_cell");
            var drive = new GameItem("digital_storage.storage_drive");
            var bay = NativeCellResolverTests.Bay();
            bay.childItem = cell;
            bay.Owner = drive;
            drive.Slots.Add(bay);
            NativeCellResolver.RegisterBays(drive, new[] { bay });

            Assert.That(StorageCells.GetCellInventory(cell, null!), Is.SameAs(handler.Opened));
            Assert.That(NativeCellResolver.GetCellItems(drive), Is.EqualTo(new[] { cell }));
            Assert.That(handler.Asked, Is.EqualTo(1), "A handler added twice is asked once.");
        }
        finally
        {
            Assert.That(StorageCells.RemoveCellHandler(handler), Is.True);
        }
        Assert.That(StorageCells.IsCellHandled(new GameItem("test.fluid_cell")), Is.False);
    }

    private sealed class FakeHandler : ICellHandler
    {
        private readonly string _id;

        internal FakeHandler(string id) => _id = id;

        internal IStorageCell Opened { get; } = new FakeCell();

        internal int Asked { get; private set; }

        public bool IsCell(GameItem? cell) => cell?.identifier == _id;

        public IStorageCell? GetCellInventory(GameItem cell, CellMountContext context)
        {
            Asked++;
            return Opened;
        }
    }

    private sealed class FakeCell : IStorageCell
    {
        public CellState GetStatus() => CellState.Empty;

        public KeyType GetKeyType() => KeyType.Fluids();

        public void Persist()
        {
        }
    }
}
