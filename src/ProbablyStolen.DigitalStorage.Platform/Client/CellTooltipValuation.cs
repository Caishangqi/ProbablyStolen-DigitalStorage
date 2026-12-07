using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>Omits a cell's storage pages from the native child walk used to price its tooltip.</summary>
public static class CellTooltipValuation
{
    [ThreadStatic] private static GameItem? _pricedCell;
    [ThreadStatic] private static MachineryTabs? _excludedPages;

    /// <summary>Gets the displayed current value using the game's regular pricing rules.</summary>
    public static long CurrentValue(GameItem item, bool useMarkup, bool withChild, bool includeEvents, bool forceMarkup, long extraMarketMod)
    {
        var previous = EnterPricing(item);
        try { return item.GetCurrentValue(useMarkup, withChild, includeEvents, forceMarkup, extraMarketMod); }
        finally { _pricedCell = previous; }
    }

    /// <summary>Gets the displayed base value using the game's regular pricing rules.</summary>
    public static long BaseValue(GameItem item)
    {
        var previous = EnterPricing(item);
        try { return item.GetBaseValue(); }
        finally { _pricedCell = previous; }
    }

    private static GameItem? EnterPricing(GameItem item)
    {
        var previous = _pricedCell;
        _pricedCell = StorageCellTier.FromCellId(item.identifier) != null ? item : null;
        return previous;
    }

    /// <summary>Runs the native child walk with the storage page branch excluded for this valuation alone.</summary>
    public static List<GameItem> FindChildren(GameItem item)
    {
        var previous = _excludedPages;
        var excluded = ReferenceEquals(item, _pricedCell) ? CellPages.Tabs(item) : null;
        if (excluded == null && previous == null) return item.FindAllChildItems();

        _excludedPages = excluded;
        try { return item.FindAllChildItems(); }
        finally { _excludedPages = previous; }
    }

    /// <summary>Allows native collection of every tab set except the current valuation's storage pages.</summary>
    public static bool CollectPages(object tabs) => !ReferenceEquals(tabs, _excludedPages);
}
