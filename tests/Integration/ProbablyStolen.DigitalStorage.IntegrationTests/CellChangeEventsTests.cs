using System;
using System.Collections.Generic;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Application.Events;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
[NonParallelizable]
internal sealed class CellChangeEventsTests
{
    [Test]
    public void VersionsAdvanceBeforeDeliveryAndDecodePublishesNothing()
    {
        var errors = new List<string>();
        using var bus = new StorageEventBus(errors.Add);
        var previous = CellChangeEvents.Bus;
        CellChangeEvents.Bus = bus;
        try
        {
            var cell = new GameItem(CellFamily.Fluids.CellId(StorageTier.All[0]));
            var other = new GameItem(cell.identifier);
            var revision = FluidCellTokens.Revision;
            var delivered = new List<(GameItem Cell, long Version, long Revision, bool Usage)>();
            using var throwing = bus.Subscribe<CellContentsChanged>(_ => throw new InvalidOperationException());
            void Record(GameItem owner, bool usage) => delivered.Add((owner, BasicCellHandler.Instance.Version(owner), FluidCellTokens.Revision, usage));
            using var contents = bus.Subscribe<CellContentsChanged>(change => Record(change.Cell, change.UsageChanged));
            using var partition = bus.Subscribe<CellPartitionCommitted>(change => Record(change.Cell, false));
            using var modules = bus.Subscribe<CellModulesChanged>(change => Record(change.Cell, false));
            SaveManager.IsDecoding = true;
            CellPages.NotifyContentsChanged(cell);
            CellChangeEvents.Partition(cell);
            CellChangeEvents.Modules(cell);
            Assert.That(delivered, Is.Empty);
            SaveManager.IsDecoding = false;
            FluidCellTokens.BeginSettlement(cell);
            try { CellPages.NotifyLayoutWritten(cell, contentsFollow: true); }
            finally { FluidCellTokens.EndSettlement(cell); }
            Assert.That(delivered, Is.Empty);
            CellPages.NotifyContentsChanged(cell);
            CellChangeEvents.Partition(cell);
            CellChangeEvents.Modules(cell);
            Assert.That(delivered, Is.EqualTo(new[] { (cell, 1L, revision + 1, true), (cell, 2L, revision + 2, false),
                (cell, 3L, revision + 3, false) }));
            Assert.That(BasicCellHandler.Instance.Version(other), Is.Zero);
            Assert.That(errors, Has.Count.EqualTo(1));
        }
        finally
        {
            SaveManager.IsDecoding = false;
            CellChangeEvents.Bus = previous;
        }
    }
}
