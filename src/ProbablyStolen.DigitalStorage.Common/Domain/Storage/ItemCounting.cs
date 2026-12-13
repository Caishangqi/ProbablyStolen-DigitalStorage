using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage;

/// <summary>Reads the item amounts of a counter that item storage filled.</summary>
public static class ItemCounting
{
    /// <summary>
    /// Gets the positive item amounts of <paramref name="counter"/>. Item storage only counts item keys, so keys of
    /// other types are left out.
    /// </summary>
    public static IReadOnlyDictionary<ItemKey, long> ItemSnapshot(this KeyCounter counter)
    {
        if (counter == null) throw new ArgumentNullException(nameof(counter));
        var items = new Dictionary<ItemKey, long>();
        foreach (var entry in counter.Snapshot())
            if (entry.Key is ItemKey item) items.Add(item, entry.Value);
        return items;
    }
}
