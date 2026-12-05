using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.CategoryTerminal;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Categories;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Terminal.CategoryTerminal;

[TestFixture]
public sealed class CategorySelectionTests
{
    private CategorySelection _selection = null!;

    [SetUp]
    public void Build()
    {
        _selection = new CategorySelection();
        _selection.SetCategories(new[]
        {
            TerminalCategory.Custom("c1", "Food", 0x4CD964, Array.Empty<PartitionRule>()),
            TerminalCategory.Unreadable("c2", "Future", 0x4CD964),
            TerminalCategory.BuiltIn("FOOD"),
            TerminalCategory.BuiltIn("TOOL"),
            TerminalCategory.BuiltIn("DRUG")
        });
    }

    [Test]
    public void LeftClick_TogglesTheRow()
    {
        Assert.That(Click(2), Is.True);
        Assert.That(_selection.Selected, Is.EquivalentTo(new[] { "type:FOOD" }));
        Assert.That(Click(2), Is.True);
        Assert.That(_selection.Selected, Is.Empty);
    }

    [Test]
    public void UnavailableCategories_CannotBeSelected()
    {
        Assert.That(Click(1), Is.False);
        Assert.That(_selection.Selected, Is.Empty);
    }

    [Test]
    public void RightClick_RemovesOnlyASelectedRow()
    {
        Click(2);
        Click(3);

        Assert.That(RightClick(4, 0), Is.False, "An unselected row is not affected.");
        Assert.That(RightClick(2, 1), Is.True);
        Assert.That(_selection.Selected, Is.EquivalentTo(new[] { "type:TOOL" }));
    }

    [Test]
    public void DoubleRightClick_WithinTheThresholdClearsEverything()
    {
        Click(2);
        Click(3);
        Click(4);

        RightClick(2, 10.0);
        Assert.That(_selection.Selected, Has.Count.EqualTo(2), "The first click removes the row under the pointer.");
        Assert.That(RightClick(0, 10.0 + CategorySelection.DoubleClickSeconds), Is.True);
        Assert.That(_selection.Selected, Is.Empty);
    }

    [Test]
    public void SlowRightClicks_OnlyRemoveTheirRows()
    {
        Click(2);
        Click(3);

        RightClick(2, 10.0);
        RightClick(4, 10.5);

        Assert.That(_selection.Selected, Is.EquivalentTo(new[] { "type:TOOL" }));
    }

    [Test]
    public void ADragBetweenRightClicks_DoesNotCountAsADoubleClick()
    {
        Click(2);
        Click(3);
        Click(4);

        RightClick(2, 10.0);
        _selection.PressRight(0, 10.1);
        _selection.DragTo(1);
        _selection.Release();
        RightClick(0, 10.2);

        Assert.That(_selection.Selected, Is.EquivalentTo(new[] { "type:TOOL", "type:DRUG" }));
    }

    [Test]
    public void LeftDrag_AddsAvailableRowsInTheBandAndKeepsOthers()
    {
        Click(4);
        _selection.PressLeft(0);
        _selection.DragTo(2);

        Assert.That(_selection.Band, Is.Not.Null);
        Assert.That(_selection.ShowsSelected(0), Is.True);
        Assert.That(_selection.ShowsSelected(1), Is.False, "Unavailable rows are skipped.");
        Assert.That(_selection.ShowsSelected(3), Is.False);
        Assert.That(_selection.Release(), Is.True);
        Assert.That(_selection.Selected, Is.EquivalentTo(new[] { "c1", "type:FOOD", "type:DRUG" }));
        Assert.That(_selection.Band, Is.Null);
    }

    [Test]
    public void BackwardRightDrag_RemovesTheBand()
    {
        foreach (var row in new[] { 0, 2, 3, 4 }) Click(row);
        _selection.PressRight(4, 0);
        _selection.DragTo(3);
        _selection.DragTo(2);

        Assert.That(_selection.Band!.Value.First, Is.EqualTo(2));
        Assert.That(_selection.Band!.Value.Last, Is.EqualTo(4));
        Assert.That(_selection.ShowsSelected(3), Is.False);
        _selection.Release();
        Assert.That(_selection.Selected, Is.EquivalentTo(new[] { "c1" }));
    }

    [Test]
    public void DragBackToThePressedRow_KeepsTheBand()
    {
        _selection.PressLeft(2);
        _selection.DragTo(3);
        _selection.DragTo(2);
        _selection.Release();

        Assert.That(_selection.Selected, Is.EquivalentTo(new[] { "type:FOOD" }), "A band of one row adds it instead of toggling.");
        Click(2);
        _selection.PressLeft(2);
        _selection.DragTo(2);
        _selection.Release();
        Assert.That(_selection.Selected, Is.EquivalentTo(new[] { "type:FOOD" }), "Staying on the row is a click.");
    }

    [Test]
    public void Cancel_DropsTheGesture()
    {
        _selection.PressLeft(2);
        _selection.DragTo(4);
        _selection.Cancel();

        Assert.That(_selection.Release(), Is.False);
        Assert.That(_selection.Selected, Is.Empty);
    }

    [Test]
    public void Clear_ReportsWhetherAnythingWasSelected()
    {
        Assert.That(_selection.Clear(), Is.False);
        Click(2);
        Assert.That(_selection.Clear(), Is.True);
        Assert.That(_selection.Selected, Is.Empty);
    }

    [Test]
    public void SetCategories_DropsGoneAndUnavailableSelections()
    {
        Click(0);
        Click(2);

        var changed = _selection.SetCategories(new[]
        {
            TerminalCategory.Unreadable("c1", "Food", 0x4CD964), TerminalCategory.BuiltIn("TOOL")
        });

        Assert.That(changed, Is.True);
        Assert.That(_selection.Selected, Is.Empty);
    }

    [Test]
    public void Restore_KeepsOnlyKnownAvailableIds()
    {
        _selection.Restore(new[] { "c1", "c2", "type:DRUG", "missing" });

        Assert.That(_selection.Selected, Is.EquivalentTo(new[] { "c1", "type:DRUG" }));
        Assert.That(_selection.IsSelected(4), Is.True);
    }

    private bool Click(int row)
    {
        _selection.PressLeft(row);
        return _selection.Release();
    }

    private bool RightClick(int row, double time)
    {
        _selection.PressRight(row, time);
        return _selection.Release();
    }
}
