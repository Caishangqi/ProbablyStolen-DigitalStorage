using System;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.CategoryTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Categories;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Terminal.CategoryTerminal;

[TestFixture]
public sealed class CategoryColumnModelTests
{
    private CategoryColumnModel _model = null!;

    [SetUp]
    public void Build()
    {
        _model = new CategoryColumnModel(24);
        _model.SetCount(10);
        _model.SetLayout(100);
    }

    [TestCase(SizeTier.Default, 126, 24)]
    [TestCase(SizeTier.Small, 150, 28)]
    [TestCase(SizeTier.Medium, 174, 32)]
    [TestCase(SizeTier.Large, 198, 36)]
    public void Column_IsThreeSlotsWideWithHalfSlotRows(SizeTier tier, int column, int row)
    {
        var slots = UiMetricsSnapshot.Create(tier, tier, IconMarginTier.Standard, SizeTier.Default);

        Assert.That(CategoryColumnModel.GetWidth(slots), Is.EqualTo(column));
        Assert.That(CategoryColumnModel.GetRowHeight(slots), Is.EqualTo(row));
    }

    [Test]
    public void VisibleRows_CountOnlyWholeRows()
    {
        Assert.That(_model.VisibleRows, Is.EqualTo(4));
        Assert.That(_model.Overflows, Is.True);
        _model.SetLayout(23);
        Assert.That(_model.VisibleRows, Is.Zero);
    }

    [Test]
    public void Scroll_MovesOneRowPerNotchAndStopsAtTheEnds()
    {
        Assert.That(_model.Scroll(-1), Is.False);
        Assert.That(_model.Scroll(2), Is.True);
        Assert.That(_model.ScrollRow, Is.EqualTo(2));
        Assert.That(_model.Scroll(100), Is.True);
        Assert.That(_model.ScrollRow, Is.EqualTo(6));
        Assert.That(_model.Scroll(1), Is.False);
    }

    [Test]
    public void LayoutOrCountChanges_ClampTheScrollPosition()
    {
        _model.Scroll(6);
        _model.SetLayout(24 * 7);
        Assert.That(_model.ScrollRow, Is.EqualTo(3), "No empty rows show below the last category.");
        _model.SetCount(2);
        Assert.That(_model.ScrollRow, Is.Zero);
        Assert.That(_model.Overflows, Is.False);
    }

    [Test]
    public void RowAt_FindsTheShownCategory()
    {
        _model.Scroll(3);

        Assert.That(_model.RowAt(0), Is.EqualTo(3));
        Assert.That(_model.RowAt(47.9f), Is.EqualTo(4));
        Assert.That(_model.RowAt(-1), Is.Null);
        Assert.That(_model.RowAt(96), Is.Null, "The partial row below the last whole row is not a row.");
        _model.SetCount(2);
        Assert.That(_model.RowAt(30), Is.EqualTo(1));
        Assert.That(_model.RowAt(50), Is.Null, "Below the last category.");
    }

    [Test]
    public void DragRowAt_ClampsToShownRowsAndEdgeDirectionPointsOutward()
    {
        _model.Scroll(2);

        Assert.That(_model.DragRowAt(-50), Is.EqualTo(2));
        Assert.That(_model.DragRowAt(500), Is.EqualTo(5));
        Assert.That(_model.EdgeDirection(-1), Is.EqualTo(-1));
        Assert.That(_model.EdgeDirection(50), Is.EqualTo(0));
        Assert.That(_model.EdgeDirection(96), Is.EqualTo(1));
        _model.SetCount(0);
        Assert.That(_model.DragRowAt(10), Is.Null);
    }

    [TestCase(100, 24, 25)]
    [TestCase(96, 24, 24)]
    [TestCase(119, 24, 29)]
    [TestCase(20, 24, 24)]
    public void FitRowHeight_StretchesWholeRowsOverTheRest(int listHeight, int rowHeight, int fitted)
    {
        Assert.That(CategoryColumnModel.FitRowHeight(listHeight, rowHeight), Is.EqualTo(fitted));
        var model = new CategoryColumnModel(fitted);
        model.SetLayout(listHeight);
        Assert.That(model.VisibleRows, Is.EqualTo(listHeight / rowHeight));
    }

    [Test]
    public void Tooltip_FollowsTheNativeLoreOrder()
    {
        var none = Array.Empty<string>();
        var builtIn = CategoryTooltip.Build(TerminalCategory.BuiltIn("FOOD"), "Food", none);
        var custom = CategoryTooltip.Build(TerminalCategory.Custom("c1", "Mine", 0x4CD964, Array.Empty<PartitionRule>()), "Mine",
            new[] { "Type has Food", "Name has Bread" });
        var empty = CategoryTooltip.Build(TerminalCategory.Custom("c1", "Mine", 0x4CD964, Array.Empty<PartitionRule>()), "Mine", none);
        var broken = CategoryTooltip.Build(TerminalCategory.Unreadable("c2", "Future", 0x4CD964), "Future", none);
        var controls = new[] { CategoryTooltip.ControlsKey }.Concat(CategoryTooltip.HintKeys);

        Assert.That(builtIn.Select(line => line.Key),
            Is.EqualTo(new[] { CategoryTooltip.NameKey, CategoryTooltip.BuiltInKey }.Concat(controls)));
        Assert.That(builtIn[0].Tone, Is.EqualTo(PanelTone.Title));
        Assert.That(builtIn[0].Args, Is.EqualTo(new object[] { "Food" }));
        Assert.That(builtIn[1].Tone, Is.EqualTo(PanelTone.Normal));
        Assert.That(builtIn[2].Tone, Is.EqualTo(PanelTone.Muted));
        Assert.That(builtIn.Skip(3).All(line => line.Tone == PanelTone.Hint), Is.True);
        Assert.That(custom.Skip(2).Take(2).Select(line => line.Args[0]), Is.EqualTo(new object[] { "Type has Food", "Name has Bread" }));
        Assert.That(custom.Skip(2).Take(2).All(line => line.Key == CategoryTooltip.RuleKey && line.Indented), Is.True);
        Assert.That(empty[2].Key, Is.EqualTo(CategoryTooltip.NoRulesKey));
        Assert.That(empty[2].Tone, Is.EqualTo(PanelTone.Warning));
        Assert.That(broken[2].Key, Is.EqualTo(CategoryTooltip.UnavailableKey));
        Assert.That(broken[2].Tone, Is.EqualTo(PanelTone.Warning));
    }
}
