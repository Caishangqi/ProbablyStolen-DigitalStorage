using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests
{
    [TestFixture]
    internal sealed class StoredItemPresenceTests
    {
        [TestCase(false)]
        [TestCase(true)]
        public void LiquidUpdate_StoredBottle_ResumesAfterLeavingCell(bool nested)
        {
            var cell = CellInventoryFixture.Create();
            Assert.That(CellPages.TryAppendStripPage(cell, PageGeometry.Strip(new BoundingSize(1, 2), 16)), Is.True);
            var page = CellInventoryFixture.Tabs(cell).GetTabInventory(1)!;
            var bottle = new GameItem("bottled_water");
            if (nested)
            {
                var box = new GameItem("box");
                page.Place(box);
                new GameGridInventory { Owner = box }.Place(bottle);
            }
            else
            {
                page.Place(bottle);
            }

            Assert.That(StoredItemPresence.ShouldUpdateLiquid(bottle), Is.False);

            var warehouse = new GameGridInventory();
            warehouse.Place(bottle);

            Assert.That(StoredItemPresence.ShouldUpdateLiquid(bottle), Is.True);
        }

        [Test]
        public void HideStored_HandsTheItemsItLeavesOutToTheCollector()
        {
            var cell = CellInventoryFixture.Create();
            Assert.That(CellPages.TryAppendStripPage(cell, PageGeometry.Strip(new BoundingSize(1, 2), 16)), Is.True);
            var stored = new GameItem("stolen_watch");
            CellInventoryFixture.Tabs(cell).GetTabInventory(1)!.Place(stored);
            var loose = new GameItem("loose");
            new GameGridInventory().Place(loose);
            var items = new System.Collections.Generic.List<GameItem> { loose, stored };
            var leftOut = new System.Collections.Generic.List<GameItem>();

            StoredItemPresence.HideStored(items, leftOut);

            Assert.That(items, Is.EqualTo(new[] { loose }));
            Assert.That(leftOut, Is.EqualTo(new[] { stored }));
        }

        [Test]
        public void LiquidUpdate_LockedNonStorageGrid_RemainsEnabled()
        {
            var cell = NativeCellResolverTests.CompleteCell();
            var accessoryGrid = new GameGridInventory { Owner = cell, overrideLockInsert = true };
            var bottle = new GameItem("bottled_water");
            accessoryGrid.Place(bottle);

            Assert.That(StoredItemPresence.ShouldUpdateLiquid(bottle), Is.True);
        }
    }
}
