using System;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.CategoryTerminal;

/// <summary>
/// Rows, scrolling and hit testing of the category column. Only whole rows show; the wheel moves one row per notch and
/// stops at either end. Positions are in the list's local units, measured down from its top edge.
/// </summary>
public sealed class CategoryColumnModel
{
    private readonly int _rowHeight;

    /// <summary>Gets the column width: three slots and the two gaps between them.</summary>
    public static int GetWidth(UiMetricsSnapshot slots) =>
        3 * (slots ?? throw new ArgumentNullException(nameof(slots))).SlotPixels + 2 * TerminalWindowMetrics.CellSpacing;

    /// <summary>Gets the height of one row: half a slot plus room for the check mark's border.</summary>
    public static int GetRowHeight(UiMetricsSnapshot slots) =>
        (slots ?? throw new ArgumentNullException(nameof(slots))).SlotPixels / 2 + 4;

    /// <summary>
    /// Gets a row height that fills <paramref name="listHeight"/> with whole rows: as many rows as fit at
    /// <paramref name="rowHeight"/>, each stretched by an equal share of the rest, so no partial row's space stays empty
    /// at the bottom.
    /// </summary>
    public static int FitRowHeight(int listHeight, int rowHeight)
    {
        if (rowHeight <= 0) throw new ArgumentOutOfRangeException(nameof(rowHeight));
        var rows = listHeight / rowHeight;
        return rows > 0 ? listHeight / rows : rowHeight;
    }

    /// <summary>Creates a model with a fixed row height.</summary>
    public CategoryColumnModel(int rowHeight) =>
        _rowHeight = rowHeight > 0 ? rowHeight : throw new ArgumentOutOfRangeException(nameof(rowHeight));

    /// <summary>Gets the first shown row.</summary>
    public int ScrollRow { get; private set; }

    /// <summary>Gets how many whole rows fit.</summary>
    public int VisibleRows { get; private set; }

    /// <summary>Gets the number of categories.</summary>
    public int Count { get; private set; }

    /// <summary>Gets whether some rows are out of view, so the column shows its scrollbar.</summary>
    public bool Overflows => Count > VisibleRows;

    /// <summary>Gets the last valid first row.</summary>
    public int MaxScrollRow => Math.Max(0, Count - VisibleRows);

    /// <summary>Sets the height the list may use and keeps the scroll position valid.</summary>
    public void SetLayout(float listHeight)
    {
        VisibleRows = listHeight > 0 && !float.IsInfinity(listHeight) ? (int)(listHeight / _rowHeight) : 0;
        Clamp();
    }

    /// <summary>Sets the number of categories and keeps the scroll position valid.</summary>
    public void SetCount(int count)
    {
        Count = Math.Max(0, count);
        Clamp();
    }

    /// <summary>Moves to a first row, clamped; returns whether it moved.</summary>
    public bool ScrollTo(int row)
    {
        var target = Math.Max(0, Math.Min(MaxScrollRow, row));
        if (target == ScrollRow) return false;
        ScrollRow = target;
        return true;
    }

    /// <summary>Scrolls one row per notch, positive downwards; returns whether it moved.</summary>
    public bool Scroll(int notches) => ScrollTo(ScrollRow + notches);

    /// <summary>Gets the category under a point, or null outside the shown rows.</summary>
    public int? RowAt(float localY)
    {
        if (localY < 0 || float.IsNaN(localY)) return null;
        var offset = (int)(localY / _rowHeight);
        if (offset >= VisibleRows) return null;
        var row = ScrollRow + offset;
        return row < Count ? row : null;
    }

    /// <summary>Gets the shown category nearest a dragged point, or null without categories.</summary>
    public int? DragRowAt(float localY)
    {
        var last = Math.Min(Count, ScrollRow + VisibleRows) - 1;
        if (last < ScrollRow) return null;
        if (float.IsNaN(localY) || localY < 0) return ScrollRow;
        return Math.Min(last, ScrollRow + (int)(localY / _rowHeight));
    }

    /// <summary>Gets which way a dragged point lies outside the shown rows: -1 above, 1 below, 0 inside.</summary>
    public int EdgeDirection(float localY) => localY < 0 ? -1 : localY >= VisibleRows * _rowHeight ? 1 : 0;

    private void Clamp() => ScrollRow = Math.Max(0, Math.Min(MaxScrollRow, ScrollRow));
}
