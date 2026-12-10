using System;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Client.Tooltips;

namespace ProbablyStolen.DigitalStorage.Api.Tests;

[TestFixture]
public sealed class UiTooltipStyleTests
{
    [TestCase(-1)]
    [TestCase(0x1000000)]
    public void Rgb_RejectsColorsOutside24BitRange(int rgb)
    {
        Assert.Throws<ArgumentOutOfRangeException>((Action)(() => UiTooltipStyle.Rgb(borderRgb: rgb)));
        Assert.Throws<ArgumentOutOfRangeException>((Action)(() => UiTooltipStyle.Rgb(backgroundRgb: rgb)));
        Assert.Throws<ArgumentOutOfRangeException>((Action)(() => UiTooltipStyle.Rgb(textRgb: rgb)));
    }

    [Test]
    public void Rgb_PreservesOptionalColorsAndNativeStyle()
    {
        var style = UiTooltipStyle.Rgb(borderRgb: 0, textRgb: 0xffffff);

        Assert.That(style.IsNative, Is.False);
        Assert.That(style.BorderRgb, Is.Zero);
        Assert.That(style.BackgroundRgb, Is.Null);
        Assert.That(style.TextRgb, Is.EqualTo(0xffffff));
        Assert.That(UiTooltipStyle.Native.IsNative, Is.True);
    }
}
