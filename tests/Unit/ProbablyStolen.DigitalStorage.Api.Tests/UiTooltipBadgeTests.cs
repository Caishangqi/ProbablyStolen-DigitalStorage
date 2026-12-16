using System;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Client.Tooltips;

namespace ProbablyStolen.DigitalStorage.Api.Tests;

[TestFixture]
public sealed class UiTooltipBadgeTests
{
    [TestCase(-1)]
    [TestCase(0x1000000)]
    public void Badge_RejectsColorsOutside24BitRange(int rgb)
    {
        Assert.Throws<ArgumentOutOfRangeException>((Action)(() => _ = new UiTooltipBadge("Fluid", rgb, 0)));
        Assert.Throws<ArgumentOutOfRangeException>((Action)(() => _ = new UiTooltipBadge("Fluid", 0, rgb)));
        Assert.Throws<ArgumentOutOfRangeException>((Action)(() => _ = new UiTooltipBadge("Fluid", 0, 0, rgb)));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("  ")]
    public void Badge_RequiresALabel(string? text)
    {
        Assert.Throws<ArgumentException>((Action)(() => _ = new UiTooltipBadge(text!, 0, 0)));
    }

    [Test]
    public void Badge_ComparesByLabelAndColors()
    {
        var fluid = new UiTooltipBadge("Fluid", 0x2B6F8F, 0x9FDBFF);

        Assert.That(fluid.TextRgb, Is.EqualTo(0xFFFFFF));
        Assert.That(fluid, Is.EqualTo(new UiTooltipBadge("Fluid", 0x2B6F8F, 0x9FDBFF, 0xFFFFFF)));
        Assert.That(fluid.GetHashCode(), Is.EqualTo(new UiTooltipBadge("Fluid", 0x2B6F8F, 0x9FDBFF).GetHashCode()));
        Assert.That(fluid, Is.Not.EqualTo(new UiTooltipBadge("Liquid", 0x2B6F8F, 0x9FDBFF)));
        Assert.That(fluid, Is.Not.EqualTo(new UiTooltipBadge("Fluid", 0x2B6F8F, 0x9FDBFE)));
    }
}
