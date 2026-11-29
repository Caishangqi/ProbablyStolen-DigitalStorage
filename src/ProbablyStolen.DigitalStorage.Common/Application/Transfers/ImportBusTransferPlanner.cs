using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

namespace ProbablyStolen.DigitalStorage.Common.Application.Transfers;

/// <summary>One root item of a bus target grid, as read before planning.</summary>
public readonly struct BusCandidate<TItem>
{
    /// <summary>Creates a candidate.</summary>
    /// <param name="item">The native item handle.</param>
    /// <param name="uniqueId">The item's unique id, used to list it at most once.</param>
    /// <param name="itemId">The item type id that the keep amount counts by.</param>
    /// <param name="key">The storage identity, or null when the item has none.</param>
    /// <param name="unitCount">The number of units the item stands for.</param>
    public BusCandidate(TItem item, int uniqueId, string itemId, ItemKey? key, int unitCount)
    {
        Item = item;
        UniqueId = uniqueId;
        ItemId = itemId ?? throw new ArgumentNullException(nameof(itemId));
        Key = key;
        UnitCount = Math.Max(0, unitCount);
    }

    /// <summary>Gets the native item handle.</summary>
    public TItem Item { get; }

    /// <summary>Gets the item's unique id.</summary>
    public int UniqueId { get; }

    /// <summary>Gets the item type id.</summary>
    public string ItemId { get; }

    /// <summary>Gets the storage identity, or null.</summary>
    public ItemKey? Key { get; }

    /// <summary>Gets the number of units.</summary>
    public int UnitCount { get; }
}

/// <summary>Items chosen for one store attempt, and the matching items that storage refused before trying.</summary>
public sealed class ImportBusPlan<TItem>
{
    internal ImportBusPlan(IReadOnlyList<TItem> candidates, int refusedUnits, string? firstRefusalKey)
    {
        Candidates = candidates;
        RefusedUnits = refusedUnits;
        FirstRefusalKey = firstRefusalKey;
    }

    /// <summary>Gets the items to store, in grid order.</summary>
    public IReadOnlyList<TItem> Candidates { get; }

    /// <summary>Gets the units of matching items that storage refused.</summary>
    public int RefusedUnits { get; }

    /// <summary>Gets the first refusal reason key, or null.</summary>
    public string? FirstRefusalKey { get; }
}

/// <summary>Chooses which root items of a target grid one bus slot stores.</summary>
public static class ImportBusTransferPlanner
{
    /// <summary>
    /// Filters the roots and applies the keep amount per item type. Items are kept whole in grid order until at least
    /// <paramref name="keep"/> units of that type stay behind; a stack is never split, so the amount left may exceed it.
    /// <paramref name="refusal"/> gives why storage refuses an item, or null. It is asked only about items the filter
    /// admits: the check is costly, and a large target grid is mostly items the slot does not move.
    /// </summary>
    public static ImportBusPlan<TItem> Plan<TItem>(IReadOnlyList<BusCandidate<TItem>> roots, BusFilter filter, int keep,
        Func<TItem, string?> refusal)
    {
        if (roots == null) throw new ArgumentNullException(nameof(roots));
        if (filter == null) throw new ArgumentNullException(nameof(filter));
        if (refusal == null) throw new ArgumentNullException(nameof(refusal));
        if (keep < 0) throw new ArgumentOutOfRangeException(nameof(keep));

        var candidates = new List<TItem>();
        var seen = new HashSet<int>();
        var kept = new Dictionary<string, int>(StringComparer.Ordinal);
        var refusedUnits = 0;
        string? firstRefusal = null;
        foreach (var root in roots)
        {
            if (!seen.Add(root.UniqueId) || root.Key == null || !filter.Admits(root.Key)) continue;
            if (refusal(root.Item) is { } refusalKey)
            {
                refusedUnits += root.UnitCount;
                firstRefusal ??= refusalKey;
                continue;
            }

            kept.TryGetValue(root.ItemId, out var alreadyKept);
            if (alreadyKept < keep)
            {
                kept[root.ItemId] = alreadyKept + root.UnitCount;
                continue;
            }

            candidates.Add(root.Item);
        }

        return new ImportBusPlan<TItem>(candidates.AsReadOnly(), refusedUnits, firstRefusal);
    }
}
