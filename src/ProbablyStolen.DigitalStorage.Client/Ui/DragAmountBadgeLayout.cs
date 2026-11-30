using System;
using ProbablyStolen.DigitalStorage.Client.Interaction.Drag;

namespace ProbablyStolen.DigitalStorage.Client.Ui;

internal static class DragAmountBadgeLayout
{
    internal static PointerRectangle ClipToCanvas(PointerRectangle safeArea, PointerRectangle canvas) =>
        new(Math.Max(safeArea.MinX, canvas.MinX), Math.Max(safeArea.MinY, canvas.MinY),
            Math.Min(safeArea.MaxX, canvas.MaxX), Math.Min(safeArea.MaxY, canvas.MaxY));

    // Clamp vertically while the badge can sit beside the ghost. In a narrow viewport, use the space above or below it.
    internal static (PointerPoint BottomLeft, bool OnLeft) Place(PointerPoint pointer, PointerRectangle viewport,
        float horizontalOffset, float verticalOffset, float verticalClearance, float hysteresis, float width, float height,
        bool wasOnLeft)
    {
        var left = pointer.X - horizontalOffset;
        var right = pointer.X + horizontalOffset;
        var fitsLeft = left - width >= viewport.MinX;
        var fitsRight = right + width <= viewport.MaxX;
        if (fitsLeft || fitsRight)
        {
            // Keep the current side until the right has enough spare room to avoid flicker at the threshold.
            var onLeft = fitsLeft && (!fitsRight || wasOnLeft && right + width + hysteresis > viewport.MaxX);
            var sideX = Fit(onLeft ? left - width : right, viewport.MinX, viewport.MaxX - width);
            var bottom = Fit(pointer.Y + verticalOffset, viewport.MinY, viewport.MaxY - height);
            return (new PointerPoint(sideX, bottom), onLeft);
        }

        var above = pointer.Y + verticalClearance;
        var below = pointer.Y - verticalClearance;
        var preferAbove = above + height <= viewport.MaxY || viewport.MaxY - above >= below - viewport.MinY;
        var x = Fit(pointer.X - width / 2f, viewport.MinX, viewport.MaxX - width);
        var y = Fit(preferAbove ? above : below - height, viewport.MinY, viewport.MaxY - height);
        return (new PointerPoint(x, y), wasOnLeft);
    }

    private static float Fit(float value, float min, float max) => Math.Max(min, Math.Min(value, max));
}
