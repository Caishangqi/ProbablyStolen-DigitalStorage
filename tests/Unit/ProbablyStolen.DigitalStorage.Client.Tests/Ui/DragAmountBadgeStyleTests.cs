using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Client.Ui;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Ui;

public sealed class DragAmountBadgeStyleTests
{
    [TestCase("#aabbcc", 0xAABBCCFFu)]
    [TestCase(" #aabbcc20 ", 0xAABBCC20u)]
    [TestCase("#FFFFFFFF", 0xFFFFFFFFu)]
    [TestCase("#00000000", 0u)]
    public void ReadColor_ParsesRgbAndRgba(string value, uint expected)
    {
        var style = new DragAmountBadgeStyle(16, 4, 155, 25, value, value);

        Assert.That(style.TextRgba, Is.EqualTo(expected));
        Assert.That(style.BackgroundRgba, Is.EqualTo(expected));
    }

    [TestCase(null)]
    [TestCase("#123")]
    [TestCase("##00aabb")]
    [TestCase("AABBCC")]
    [TestCase("#00000X80")]
    public void ReadColor_InvalidInput_UsesTheFieldDefault(string? value)
    {
        var style = new DragAmountBadgeStyle(16, 4, 155, 25, value, value);

        Assert.That(style.TextRgba, Is.EqualTo(0xFFFFFFFFu));
        Assert.That(style.BackgroundRgba, Is.EqualTo(0x00000099u));
    }

    [TestCase(-1, -200, 0, -42, 8, -32, 0.75f, 1f)]
    [TestCase(200, 200, 500, 100, 64, 48, 2.5f, 1.75f)]
    [TestCase(16, 4, 155, 25, 16, 4, 1.55f, 1.25f)]
    public void ReadNumbers_ClampsOffsetsAndScales(int x, int y, int font, int pulse, int expectedX, int expectedY,
        float expectedFont, float expectedPeak)
    {
        var style = new DragAmountBadgeStyle(x, y, font, pulse, null, null);

        Assert.That(style.OffsetX, Is.EqualTo(expectedX));
        Assert.That(style.OffsetY, Is.EqualTo(expectedY));
        Assert.That(style.FontScale, Is.EqualTo(expectedFont));
        Assert.That(style.PeakScale, Is.EqualTo(expectedPeak));
    }
}
