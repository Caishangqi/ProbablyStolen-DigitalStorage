using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Client.Interaction.Drag;
using ProbablyStolen.DigitalStorage.Client.Ui;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Ui;

public sealed class DragAmountBadgeLayoutTests
{
    private static readonly PointerRectangle Viewport = new(12, 20, 312, 220);

    [TestCase(100, 80, 128, 88, false)]
    [TestCase(310, 80, 202, 88, true)]
    [TestCase(100, 218, 128, 196, false)]
    public void Place_NearScreenEdges_KeepsTheBadgeBesideThePointer(float x, float y, float expectedX,
        float expectedY, bool onLeft)
    {
        var result = DragAmountBadgeLayout.Place(new PointerPoint(x, y), Viewport, 28, 8, 28, 8, 80, 24, false);

        Assert.That(result, Is.EqualTo((new PointerPoint(expectedX, expectedY), onLeft)));
    }

    [TestCase(2220, 2112)]
    [TestCase(2550, 2160)]
    public void Place_AtABorderedCanvasEdge_MirrorsInsideTheDrawnArea(float x, float expectedX)
    {
        var viewport = DragAmountBadgeLayout.ClipToCanvas(new PointerRectangle(0, 12, 2560, 1080),
            new PointerRectangle(320, 0, 2240, 1080));

        var result = DragAmountBadgeLayout.Place(new PointerPoint(x, 5), viewport, 28, 8, 28, 8, 80, 24, false);

        Assert.That(result, Is.EqualTo((new PointerPoint(expectedX, 13), true)));
    }

    [Test]
    public void Place_SmallMovesNearTheRightEdge_KeepTheMirroredSideUntilThereIsSpareRoom()
    {
        var mirrored = DragAmountBadgeLayout.Place(new PointerPoint(205, 80), Viewport, 28, 8, 28, 8, 80, 24, false);
        var held = DragAmountBadgeLayout.Place(new PointerPoint(200, 80), Viewport, 28, 8, 28, 8, 80, 24, mirrored.OnLeft);
        var restored = DragAmountBadgeLayout.Place(new PointerPoint(195, 80), Viewport, 28, 8, 28, 8, 80, 24, held.OnLeft);

        Assert.That(mirrored.OnLeft, Is.True);
        Assert.That(held.OnLeft, Is.True);
        Assert.That(restored.OnLeft, Is.False);
    }

    [TestCase(100, 116, false)]
    [TestCase(310, 214, true)]
    public void Place_WithNegativeVerticalOffset_MirrorsOnlyTheHorizontalOffset(float x, float expectedX, bool onLeft)
    {
        var result = DragAmountBadgeLayout.Place(new PointerPoint(x, 80), Viewport, 16, -12, 24, 8, 80, 24, false);

        Assert.That(result, Is.EqualTo((new PointerPoint(expectedX, 68), onLeft)));
    }

    [TestCase(80, 108)]
    [TestCase(215, 163)]
    public void Place_WhenNeitherSideFits_UsesVerticalClearance(float y, float expectedY)
    {
        var viewport = new PointerRectangle(12, 20, 192, 220);

        var result = DragAmountBadgeLayout.Place(new PointerPoint(100, y), viewport, 28, 8, 28, 8, 120, 24, false);

        Assert.That(result.BottomLeft, Is.EqualTo(new PointerPoint(40, expectedY)));
    }
}
