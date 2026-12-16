using System;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Client.Tooltips;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Tooltips;

[TestFixture]
public sealed class TooltipBadgeLayoutTests
{
    private static readonly TooltipRect Viewport = new(0, 0, 400, 300);

    [Test]
    public void Measure_PadsEachLabelAndSpacesTheChips()
    {
        var row = TooltipBadgeLayout.Measure(new[] { (30.2, 14.0), (20.0, 15.5) });

        Assert.That(row.Chips, Is.EqualTo(new[] { (0d, 43d), (47d, 32d) }));
        Assert.That((row.Width, row.Height), Is.EqualTo((79d, 20d)));
    }

    [Test]
    public void Measure_NoLabelsIsAnEmptyRow()
    {
        var row = TooltipBadgeLayout.Measure(Array.Empty<(double, double)>());

        Assert.That((row.Chips.Count, row.Width, row.Height), Is.EqualTo((0, 0d, 0d)));
    }

    [Test]
    public void Place_SitsJustAboveTheTooltipsLeftCorner()
    {
        var row = TooltipBadgeLayout.Place(new TooltipRect(100, 120, 150, 80), 60, 20, Array.Empty<TooltipRect>(), Viewport);

        Assert.That(row, Is.EqualTo(new TooltipRect(100, 96, 60, 20)));
    }

    [Test]
    public void Place_StepsRightOfBadgesAlreadyThere()
    {
        var other = new TooltipRect(100, 96, 50, 20);
        var unrelated = new TooltipRect(0, 250, 400, 20);

        var row = TooltipBadgeLayout.Place(new TooltipRect(100, 120, 150, 80), 60, 20, new[] { unrelated, other }, Viewport);

        Assert.That(row, Is.EqualTo(new TooltipRect(154, 96, 60, 20)));
    }

    [Test]
    public void Place_DropsBelowWhenTheScreenHasNoRoomAbove()
    {
        var row = TooltipBadgeLayout.Place(new TooltipRect(10, 8, 150, 80), 60, 20, Array.Empty<TooltipRect>(), Viewport);

        Assert.That(row, Is.EqualTo(new TooltipRect(10, 92, 60, 20)));
    }

    [Test]
    public void Place_StaysInsideTheRightEdge()
    {
        var row = TooltipBadgeLayout.Place(new TooltipRect(370, 120, 30, 80), 60, 20, Array.Empty<TooltipRect>(), Viewport);

        Assert.That(row.Right, Is.EqualTo(Viewport.Right));
    }
}
