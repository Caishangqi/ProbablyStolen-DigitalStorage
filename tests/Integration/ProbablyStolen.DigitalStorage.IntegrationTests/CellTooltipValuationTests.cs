using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class CellTooltipValuationTests
{
    [TestCase("cell")]
    [TestCase("drive")]
    [TestCase("box")]
    public void DisplayedPricesPruneStorageBeforeReadingItsContents(string hovered)
    {
        var cell = CellInventoryFixture.Create();
        var secondCell = CellInventoryFixture.Create();
        var drive = new GameItem(DriveItem.ItemId);
        var box = new GameItem("box");
        var component = new GameItem("component");
        var module = new GameItem("module");
        var cargo = new GameItem("cargo");
        var stored = new GameItem("stored");
        var secondStored = new GameItem("second_stored");
        var storageVisits = 0;

        IEnumerable<GameItem> Children(GameItem item)
        {
            if (ReferenceEquals(item, box)) return Panel("cargo", cargo, drive);
            if (ReferenceEquals(item, drive)) return Panel("cells", cell, secondCell);
            if (ReferenceEquals(item, cell))
                return Panel("component", component).Concat(Panel("cell_modules", module)).Concat(Storage(stored));
            return ReferenceEquals(item, secondCell) ? Storage(secondStored) : Array.Empty<GameItem>();
        }

        IEnumerable<GameItem> Storage(GameItem item)
        {
            if (!CellTooltipValuation.ShouldCollectPanel(CellPages.PanelRole)) yield break;
            storageVisits++;
            yield return item;
        }

        IEnumerable<GameItem> Descendants(GameItem item) =>
            Children(item).SelectMany(child => Descendants(child).Prepend(child));

        var root = hovered switch { "cell" => cell, "drive" => drive, _ => box };
        var expected = hovered switch
        {
            "cell" => new[] { component, module },
            "drive" => new[] { cell, secondCell, component, module },
            _ => new[] { cargo, drive, cell, secondCell, component, module }
        };
        List<GameItem>? priced = null;
        root.ReadChildrenForValue = () => Descendants(root).ToList();
        root.ReadPrice = () => (priced = CellTooltipValuation.FindChildren(root)).Count;

        CellTooltipValuation.CurrentValue(root, false, true, true, false, 0);
        Assert.That(priced, Is.EquivalentTo(expected));
        CellTooltipValuation.BaseValue(root);
        Assert.That(priced, Is.EquivalentTo(expected));
        Assert.That(storageVisits, Is.Zero);

        root.GetBaseValue();
        var normallyPriced = ReferenceEquals(root, cell) ? expected.Append(stored) : expected.Concat(new[] { stored, secondStored });
        Assert.That(priced, Is.EquivalentTo(normallyPriced));
        Assert.That(storageVisits, Is.EqualTo(ReferenceEquals(root, cell) ? 1 : 2));
    }

    [Test]
    public void NestedPricesAndFailedWalksRestoreTheEnclosingState()
    {
        var box = new GameItem("box");
        var toolbox = new GameItem("toolbox");
        var cargo = new GameItem("cargo");
        box.ReadChildrenForValue = () => CellTooltipValuation.ShouldCollectPanel(CellPages.PanelRole) ? new() { cargo } : new();
        toolbox.ReadPrice = () =>
        {
            Assert.That(CellTooltipValuation.FindChildren(box), Does.Contain(cargo));
            return 1;
        };
        box.ReadPrice = () =>
        {
            CellTooltipValuation.BaseValue(toolbox);
            Assert.That(CellTooltipValuation.FindChildren(box), Is.Empty);
            box.ReadChildrenForValue = () => throw new InvalidOperationException("child walk failed");
            return CellTooltipValuation.FindChildren(box).Count;
        };

        Assert.Throws<InvalidOperationException>((Action)(() => CellTooltipValuation.BaseValue(box)));
        Assert.That(CellTooltipValuation.ShouldCollectPanel(CellPages.PanelRole), Is.True);
    }

    private static IEnumerable<GameItem> Panel(string role, params GameItem[] items) =>
        CellTooltipValuation.ShouldCollectPanel(role) ? items : Array.Empty<GameItem>();
}
