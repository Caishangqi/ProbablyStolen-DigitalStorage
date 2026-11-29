using System;
using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

/// <summary>
/// One parsed connection-slot pattern: <c>#</c> slot, <c>.</c> empty, <c>I</c> info area. Slot coordinates are relative
/// to the top-left cell of the info area, so stages with different outer frames can be compared directly.
/// </summary>
public sealed class BusLayoutPattern
{
    /// <summary>Maximum width or height of a pattern.</summary>
    public const int MaximumDimension = 32;

    private BusLayoutPattern(int width, int height, int infoX, int infoY, int infoWidth, int infoHeight,
        IReadOnlyList<(int X, int Y)> slots)
    {
        Width = width;
        Height = height;
        InfoX = infoX;
        InfoY = infoY;
        InfoWidth = infoWidth;
        InfoHeight = infoHeight;
        Slots = slots;
    }

    /// <summary>Gets the pattern width in cells.</summary>
    public int Width { get; }

    /// <summary>Gets the pattern height in cells.</summary>
    public int Height { get; }

    /// <summary>Gets the column of the info area's top-left cell inside the pattern.</summary>
    public int InfoX { get; }

    /// <summary>Gets the row of the info area's top-left cell inside the pattern.</summary>
    public int InfoY { get; }

    /// <summary>Gets the info area width in cells.</summary>
    public int InfoWidth { get; }

    /// <summary>Gets the info area height in cells.</summary>
    public int InfoHeight { get; }

    /// <summary>Gets slot coordinates relative to the info area's top-left cell, in row-major order.</summary>
    public IReadOnlyList<(int X, int Y)> Slots { get; }

    /// <summary>Parses equal-width rows; throws when a character is unknown or the info area is not one full rectangle.</summary>
    public static BusLayoutPattern Parse(IReadOnlyList<string> rows)
    {
        if (rows == null) throw new ArgumentNullException(nameof(rows));
        if (rows.Count == 0 || rows.Count > MaximumDimension)
            throw new ArgumentException("A bus pattern needs between one and the maximum number of rows.", nameof(rows));
        var width = rows[0]?.Length ?? 0;
        if (width == 0 || width > MaximumDimension)
            throw new ArgumentException("A bus pattern needs a valid width.", nameof(rows));

        int minX = int.MaxValue, minY = int.MaxValue, maxX = -1, maxY = -1, infoCells = 0;
        for (var y = 0; y < rows.Count; y++)
        {
            var row = rows[y];
            if (row == null || row.Length != width) throw new ArgumentException("Bus pattern rows must have equal width.", nameof(rows));
            for (var x = 0; x < width; x++)
            {
                switch (row[x])
                {
                    case '#':
                    case '.':
                        break;
                    case 'I':
                        infoCells++;
                        minX = Math.Min(minX, x);
                        minY = Math.Min(minY, y);
                        maxX = Math.Max(maxX, x);
                        maxY = Math.Max(maxY, y);
                        break;
                    default:
                        throw new ArgumentException($"Unknown bus pattern character '{row[x]}'.", nameof(rows));
                }
            }
        }

        if (infoCells == 0) throw new ArgumentException("A bus pattern needs an info area.", nameof(rows));
        var infoWidth = maxX - minX + 1;
        var infoHeight = maxY - minY + 1;
        if (infoCells != infoWidth * infoHeight)
            throw new ArgumentException("The info area of a bus pattern must be one full rectangle.", nameof(rows));

        var slots = new List<(int X, int Y)>();
        for (var y = 0; y < rows.Count; y++)
            for (var x = 0; x < width; x++)
                if (rows[y][x] == '#') slots.Add((x - minX, y - minY));
        if (slots.Count == 0) throw new ArgumentException("A bus pattern needs at least one slot.", nameof(rows));

        return new BusLayoutPattern(width, rows.Count, minX, minY, infoWidth, infoHeight, slots);
    }
}
