using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>Omits digital storage pages at any depth of the native child walk used for tooltip prices.</summary>
public static class CellTooltipValuation
{
    [ThreadStatic] private static GameItem? _pricedItem;
    [ThreadStatic] private static bool _skipStoragePages;

    /// <summary>Gets the displayed current value using the game's regular pricing rules.</summary>
    public static long CurrentValue(GameItem item, bool useMarkup, bool withChild, bool includeEvents, bool forceMarkup, long extraMarketMod)
    {
        var previous = EnterPricing(item);
        try { return item.GetCurrentValue(useMarkup, withChild, includeEvents, forceMarkup, extraMarketMod); }
        finally { _pricedItem = previous; }
    }

    /// <summary>Gets the displayed base value using the game's regular pricing rules.</summary>
    public static long BaseValue(GameItem item)
    {
        var previous = EnterPricing(item);
        try { return item.GetBaseValue(); }
        finally { _pricedItem = previous; }
    }

    private static GameItem? EnterPricing(GameItem item)
    {
        var previous = _pricedItem;
        _pricedItem = item;
        return previous;
    }

    /// <summary>Runs the native child walk, skipping digital storage panels while pricing the tooltip's item.</summary>
    public static List<GameItem> FindChildren(GameItem item)
    {
        var previous = _skipStoragePages;
        _skipStoragePages = ReferenceEquals(item, _pricedItem);
        try { return item.FindAllChildItems(); }
        finally { _skipStoragePages = previous; }
    }

    /// <summary>Lets native collection skip an entire storage panel before enumerating any of its pages.</summary>
    public static bool ShouldCollectPanel(string? role) => !_skipStoragePages || role != CellPages.PanelRole;
}
