using System;
using System.Collections.Generic;
using System.Linq;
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
        : this(item, uniqueId, itemId, key, unitCount, null, null) { }

    /// <summary>Describes a live removal limit for splittable stock and the total represented by a shared port.</summary>
    public BusCandidate(TItem item, int uniqueId, string itemId, ItemKey? key, int unitCount,
        int? splitLimit, int? sharedStock)
    {
        Item = item;
        UniqueId = uniqueId;
        ItemId = itemId ?? throw new ArgumentNullException(nameof(itemId));
        Key = key;
        UnitCount = Math.Max(0, unitCount);
        SplitLimit = splitLimit.HasValue ? Math.Max(0, splitLimit.Value) : null;
        SharedStock = sharedStock.HasValue ? Math.Max(0, sharedStock.Value) : null;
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

    internal int? SplitLimit { get; }

    internal int? SharedStock { get; }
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
        var plan = PlanQuantities(roots, filter, keep, refusal);
        return new ImportBusPlan<TItem>(plan.Candidates.Select(entry => entry.Item).ToArray(), plan.RefusedUnits, plan.FirstRefusalKey);
    }

    /// <summary>Returns planned quantities for whole roots, splittable roots and shared-stock offers.</summary>
    public static ImportBusPlan<(TItem Item, int Units)> PlanQuantities<TItem>(IReadOnlyList<BusCandidate<TItem>> roots,
        BusFilter filter, int keep, Func<TItem, string?> refusal)
    {
        if (roots == null) throw new ArgumentNullException(nameof(roots));
        if (filter == null) throw new ArgumentNullException(nameof(filter));
        if (refusal == null) throw new ArgumentNullException(nameof(refusal));
        if (keep < 0) throw new ArgumentOutOfRangeException(nameof(keep));

        var candidates = new List<(TItem, int)>();
        var seen = new HashSet<int>();
        var kept = new Dictionary<string, int>(StringComparer.Ordinal);
        var sharedBudget = new Dictionary<string, int>(StringComparer.Ordinal);
        var refusedUnits = 0;
        string? firstRefusal = null;
        foreach (var root in roots)
        {
            if (!seen.Add(root.UniqueId) || root.Key == null || !filter.Admits(root.Key)) continue;
            if (refusal(root.Item) is { } refusalKey)
            {
                refusedUnits = (int)Math.Min(int.MaxValue, (long)refusedUnits + root.UnitCount);
                firstRefusal ??= refusalKey;
                continue;
            }

            int budget;
            if (root.SharedStock is { } stock)
            {
                if (!sharedBudget.TryGetValue(root.ItemId, out budget)) budget = Math.Max(0, stock - keep);
            }
            else
            {
                kept.TryGetValue(root.ItemId, out var alreadyKept);
                var missing = keep - alreadyKept;
                var retained = Math.Min(root.UnitCount, missing);
                kept[root.ItemId] = alreadyKept + retained;
                budget = root.SplitLimit.HasValue || retained == 0 ? root.UnitCount - retained : 0;
            }

            var planned = root.SplitLimit is { } limit ? Math.Min(limit, Math.Min(root.UnitCount, budget))
                : root.UnitCount <= budget ? root.UnitCount : 0;
            if (planned <= 0) continue;
            candidates.Add((root.Item, planned));
            if (root.SharedStock.HasValue) sharedBudget[root.ItemId] = budget - planned;
        }

        return new ImportBusPlan<(TItem, int)>(candidates.AsReadOnly(), refusedUnits, firstRefusal);
    }
}
