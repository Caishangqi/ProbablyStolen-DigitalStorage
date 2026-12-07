using System;
using System.Collections.Generic;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Platform.Client;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
public sealed class CellTooltipValuationTests
{
    [Test]
    public void DisplayedPricesOmitStorageAndOrdinaryReadsOfTheSameCellStillIncludeIt()
    {
        var cell = CellInventoryFixture.Create();
        var other = CellInventoryFixture.Create();
        var component = new GameItem("component");
        var module = new GameItem("module");
        var stored = new GameItem("stored");
        var tabs = CellInventoryFixture.Tabs(cell);
        var otherTabs = CellInventoryFixture.Tabs(other);
        cell.ReadChildrenForValue = () =>
        {
            Assert.That(CellTooltipValuation.CollectPages(otherTabs), Is.True);
            return CellTooltipValuation.CollectPages(tabs) ? new() { component, module, stored } : new() { component, module };
        };
        cell.ReadPrice = () => CellTooltipValuation.FindChildren(cell).Count;

        Assert.That(CellTooltipValuation.CurrentValue(cell, false, true, true, false, 0), Is.EqualTo(2));
        Assert.That(cell.GetBaseValue(), Is.EqualTo(3), "An extension callback can read the original price.");
        Assert.That(CellTooltipValuation.BaseValue(cell), Is.EqualTo(2));
        Assert.That(cell.GetBaseValue(), Is.EqualTo(3));
    }

    [Test]
    public void NestedPricesAndFailedWalksRestoreTheEnclosingState()
    {
        var cell = CellInventoryFixture.Create();
        var tabs = CellInventoryFixture.Tabs(cell);
        var toolbox = new GameItem("toolbox");
        cell.ReadChildrenForValue = () => new List<GameItem> { new(CellTooltipValuation.CollectPages(tabs) ? "visible" : "excluded") };
        toolbox.ReadPrice = () =>
        {
            Assert.That(CellTooltipValuation.FindChildren(cell)[0].identifier, Is.EqualTo("visible"));
            return 1;
        };
        cell.ReadPrice = () =>
        {
            CellTooltipValuation.BaseValue(toolbox);
            Assert.That(CellTooltipValuation.FindChildren(cell)[0].identifier, Is.EqualTo("excluded"));
            cell.ReadChildrenForValue = () => throw new InvalidOperationException("child walk failed");
            return CellTooltipValuation.FindChildren(cell).Count;
        };

        Assert.Throws<InvalidOperationException>((Action)(() => CellTooltipValuation.BaseValue(cell)));
        Assert.That(CellTooltipValuation.CollectPages(tabs), Is.True);
        cell.ReadChildrenForValue = () => new List<GameItem> { new(CellTooltipValuation.CollectPages(tabs) ? "visible" : "excluded") };
        Assert.That(CellTooltipValuation.FindChildren(cell)[0].identifier, Is.EqualTo("visible"));
    }
}
