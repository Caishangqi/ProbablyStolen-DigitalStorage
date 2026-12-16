using System;
using System.Collections.Generic;
using System.Linq;

namespace ProbablyStolen.DigitalStorage.Client.Tooltips;

/// <summary>
/// Sizes a row of badge chips and places it on the top edge of a tooltip, in the layout's top-left coordinates.
/// The row sits just above the tooltip's left corner, steps right past anything already drawn there, such as another
/// mod's badges, and drops below the tooltip when the screen has no room above it.
/// </summary>
internal static class TooltipBadgeLayout
{
    /// <summary>The space between a chip's frame and its label, left and right.</summary>
    internal const double PadX = 6;

    /// <summary>The space between a chip's frame and its label, top and bottom.</summary>
    internal const double PadY = 2;

    /// <summary>The space between chips, and between the row and the tooltip.</summary>
    internal const double Gap = 4;

    /// <summary>The label size relative to the tooltip text.</summary>
    internal const double TextScale = 0.85;

    /// <summary>The smallest label size.</summary>
    internal const double MinTextSize = 10;

    /// <summary>Gets the chips' left offsets and widths in the row, and the row's size.</summary>
    /// <param name="labels">The preferred width and height of each label.</param>
    internal static TooltipBadgeRowSize Measure(IReadOnlyList<(double Width, double Height)> labels)
    {
        if (labels == null) throw new ArgumentNullException(nameof(labels));
        var chips = new (double X, double Width)[labels.Count];
        var x = 0d;
        for (var index = 0; index < labels.Count; index++)
        {
            var width = Math.Ceiling(labels[index].Width) + 2 * PadX;
            chips[index] = (x, width);
            x += width + Gap;
        }

        var height = labels.Count == 0 ? 0 : labels.Max(label => Math.Ceiling(label.Height)) + 2 * PadY;
        return new TooltipBadgeRowSize(chips, labels.Count == 0 ? 0 : x - Gap, height);
    }

    /// <summary>Places a row of <paramref name="width"/> by <paramref name="height"/> on <paramref name="anchor"/>.</summary>
    internal static TooltipRect Place(TooltipRect anchor, double width, double height, IEnumerable<TooltipRect> obstacles,
        TooltipRect viewport)
    {
        if (obstacles == null) throw new ArgumentNullException(nameof(obstacles));
        var y = anchor.Y - Gap - height;
        if (y < viewport.Y) y = anchor.Bottom + Gap;
        var row = new TooltipRect(Math.Max(viewport.X, anchor.X), y, width, height);
        foreach (var obstacle in obstacles.Where(obstacle => obstacle.Width > 0 && obstacle.Height > 0).OrderBy(obstacle => obstacle.X))
            if (row.Intersects(obstacle)) row = row.Translate(obstacle.Right + Gap, row.Y);
        return row.Right > viewport.Right ? row.Translate(Math.Max(viewport.X, viewport.Right - width), row.Y) : row;
    }
}

/// <summary>The chips of a badge row, left to right, and the row's size.</summary>
internal sealed class TooltipBadgeRowSize
{
    internal TooltipBadgeRowSize(IReadOnlyList<(double X, double Width)> chips, double width, double height)
    {
        Chips = chips;
        Width = width;
        Height = height;
    }

    internal IReadOnlyList<(double X, double Width)> Chips { get; }

    internal double Width { get; }

    internal double Height { get; }
}
