using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus.Quantity;

namespace ProbablyStolen.DigitalStorage.Common.Application.Transfers;

/// <summary>One root item of a bus target grid, as read before planning.</summary>
public readonly struct BusCandidate<TItem>
{
    /// <summary>Creates a candidate.</summary>
    /// <param name="item">The native item handle.</param>
    /// <param name="uniqueId">The item's unique id, used to list it at most once.</param>
    /// <param name="itemId">The item type id that quantity limits count by.</param>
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

/// <summary>One root chosen for a store attempt: the units to take and the units of its item id the grid keeps.</summary>
public readonly struct ImportBusCandidate<TItem>
{
    internal ImportBusCandidate(TItem item, string itemId, int units, int sourceFloor)
    {
        Item = item;
        ItemId = itemId;
        Units = units;
        SourceFloor = sourceFloor;
    }

    /// <summary>Gets the root item selected for storage.</summary>
    public TItem Item { get; }

    /// <summary>Gets the item type id the quantity limits count by.</summary>
    public string ItemId { get; }

    /// <summary>Gets the units of this item to store.</summary>
    public int Units { get; }

    internal int SourceFloor { get; }
}

/// <summary>Items chosen for one store attempt, and the matching items that stay and why.</summary>
public sealed class ImportBusPlan<TItem>
{
    private readonly IReadOnlyDictionary<string, (BusQuantityPolicy Policy, long Network)> _levels;
    private readonly ImportQuantityInput? _quantities;

    internal ImportBusPlan(IReadOnlyList<ImportBusCandidate<TItem>> candidates, int refusedUnits, string? firstRefusalKey,
        int heldUnits, string? quantityReason, bool chunkCut, bool unreadable,
        IReadOnlyDictionary<string, (BusQuantityPolicy, long)>? levels = null, ImportQuantityInput? quantities = null)
    {
        _levels = levels ?? new Dictionary<string, (BusQuantityPolicy, long)>();
        _quantities = quantities;
        Candidates = candidates;
        RefusedUnits = refusedUnits;
        FirstRefusalKey = firstRefusalKey;
        HeldUnits = heldUnits;
        QuantityReason = quantityReason;
        ChunkCut = chunkCut;
        Unreadable = unreadable;
    }

    /// <summary>Gets the items to store in grid order; a root taken whole past its chunk comes last.</summary>
    public IReadOnlyList<ImportBusCandidate<TItem>> Candidates { get; }

    /// <summary>Gets the units of matching items that storage refused.</summary>
    public int RefusedUnits { get; }

    /// <summary>Gets the first refusal reason key, or null.</summary>
    public string? FirstRefusalKey { get; }

    /// <summary>Gets the units left because a quantity limit held matching items.</summary>
    public int HeldUnits { get; }

    /// <summary>Gets the localization key of the first quantity limit that held items back, or null.</summary>
    public string? QuantityReason { get; }

    /// <summary>Gets whether a transfer chunk left items that may move on the next visit.</summary>
    public bool ChunkCut { get; }

    /// <summary>Gets whether the network's units could not be read, so nothing was planned.</summary>
    public bool Unreadable { get; }

    /// <summary>Ends refilling once confirmed stored units reach the configured destination limit.</summary>
    /// <param name="storedUnits">Units confirmed stored, grouped by item id.</param>
    public void EndRefills(IReadOnlyDictionary<string, long> storedUnits)
    {
        if (storedUnits == null) throw new ArgumentNullException(nameof(storedUnits));
        if (_quantities == null) return;
        foreach (var (itemId, level) in _levels)
            if (storedUnits.TryGetValue(itemId, out var stored) && QuantityPlanner.IsFilled(level.Policy, level.Network + stored))
                _quantities.Latch.Set(_quantities.Slot, itemId, false);
    }
}

/// <summary>Quantity limits and inventory reads used to plan one import slot.</summary>
public sealed class ImportQuantityInput
{
    /// <summary>Creates an input.</summary>
    /// <param name="slot">The slot ordinal, which keys the refill state.</param>
    /// <param name="policyOf">Gets the merged quantity policy of an admitted item.</param>
    /// <param name="latch">Which item ids the slot is refilling; updated by planning.</param>
    /// <param name="networkUnits">
    /// Reads the network's units of an item id, or null when they cannot be read. Asked only for ids whose limits read
    /// the network.
    /// </param>
    public ImportQuantityInput(int slot, Func<ItemKey, BusQuantityPolicy> policyOf, RestockLatch latch,
        Func<string, long?> networkUnits)
    {
        if (slot < 0) throw new ArgumentOutOfRangeException(nameof(slot));
        Slot = slot;
        PolicyOf = policyOf ?? throw new ArgumentNullException(nameof(policyOf));
        Latch = latch ?? throw new ArgumentNullException(nameof(latch));
        NetworkUnits = networkUnits ?? throw new ArgumentNullException(nameof(networkUnits));
    }

    internal int Slot { get; }
    internal Func<ItemKey, BusQuantityPolicy> PolicyOf { get; }
    internal RestockLatch Latch { get; }
    internal Func<string, long?> NetworkUnits { get; }
}

/// <summary>Chooses which root items of a target grid one bus slot stores.</summary>
public static class ImportBusTransferPlanner
{
    /// <summary>
    /// Plans matching items by item id, applying source floors, destination limits and per-visit limits. Whole roots stay
    /// intact unless the target supports splitting; a small visit limit still allows one eligible root to move.
    /// </summary>
    public static ImportBusPlan<TItem> Plan<TItem>(IReadOnlyList<BusCandidate<TItem>> roots, BusFilter filter,
        ImportQuantityInput quantities, Func<TItem, string?> refusal)
    {
        if (roots == null) throw new ArgumentNullException(nameof(roots));
        if (filter == null) throw new ArgumentNullException(nameof(filter));
        if (quantities == null) throw new ArgumentNullException(nameof(quantities));
        if (refusal == null) throw new ArgumentNullException(nameof(refusal));

        var admitted = new List<BusCandidate<TItem>>();
        var policies = new Dictionary<string, BusQuantityPolicy>(StringComparer.Ordinal);
        var seen = new HashSet<int>();
        var refusedUnits = 0;
        string? firstRefusal = null;
        foreach (var root in roots)
        {
            if (!seen.Add(root.UniqueId) || root.Key == null || !filter.Admits(root.Key)) continue;
            if (refusal(root.Item) is { } refusalKey)
            {
                refusedUnits = Add(refusedUnits, root.UnitCount);
                firstRefusal ??= refusalKey;
                continue;
            }

            admitted.Add(root);
            var policy = quantities.PolicyOf(root.Key);
            policies[root.ItemId] = policies.TryGetValue(root.ItemId, out var merged) ? merged.Intersect(policy) : policy;
        }

        var allowances = new Dictionary<string, Allowance>(StringComparer.Ordinal);
        foreach (var (itemId, policy) in policies)
        {
            if (Allow(policy, itemId, quantities) is not { } allowance)
            {
                var waiting = admitted.Where(root => policies[root.ItemId].ReadsTarget)
                    .Aggregate(0, (total, root) => Add(total, root.UnitCount));
                return new ImportBusPlan<TItem>(Array.Empty<ImportBusCandidate<TItem>>(), refusedUnits, firstRefusal, waiting, null,
                    false, true);
            }
            allowances.Add(itemId, allowance);
        }

        foreach (var (itemId, allowance) in allowances)
            if (allowance.Policy.ReadsTarget) quantities.Latch.Set(quantities.Slot, itemId, allowance.Restocking);

        var candidates = new List<ImportBusCandidate<TItem>>();
        var kept = new Dictionary<string, int>(StringComparer.Ordinal);
        var sharedBudget = new Dictionary<string, int>(StringComparer.Ordinal);
        var fallbacks = new Dictionary<string, (BusCandidate<TItem> Root, int Units)>(StringComparer.Ordinal);
        var heldUnits = 0;
        string? quantityReason = null;
        foreach (var root in admitted)
        {
            var allowance = allowances[root.ItemId];
            if (allowance.Stop is QuantityStop.Blocked or QuantityStop.TargetLevel)
            {
                if (allowance.Stop == QuantityStop.TargetLevel) heldUnits = Add(heldUnits, root.UnitCount);
                quantityReason ??= allowance.Stop == QuantityStop.Blocked
                    ? QuantityPlanner.BlockedReason
                    : QuantityPlanner.TargetLevelReason;
                continue;
            }

            var floor = allowance.Floor;
            int budget;
            if (root.SharedStock is { } stock)
            {
                if (!sharedBudget.TryGetValue(root.ItemId, out budget)) budget = Math.Max(0, stock - floor);
            }
            else
            {
                kept.TryGetValue(root.ItemId, out var alreadyKept);
                var missing = floor - alreadyKept;
                var retained = Math.Max(0, Math.Min(root.UnitCount, missing));
                kept[root.ItemId] = alreadyKept + retained;
                budget = root.SplitLimit.HasValue || retained == 0 ? root.UnitCount - retained : 0;
            }

            var cap = (int)Math.Min(int.MaxValue, allowance.Remaining);
            int planned;
            if (root.SplitLimit is { } limit) planned = Math.Min(Math.Min(limit, cap), Math.Min(root.UnitCount, budget));
            else if (root.UnitCount > budget) planned = 0;
            else if (root.UnitCount <= cap) planned = root.UnitCount;
            else
            {
                planned = 0;
                if (root.UnitCount <= allowance.Hard - allowance.Planned)
                {
                    allowance.CutByCap = true;
                    fallbacks.TryAdd(root.ItemId, (root, root.UnitCount));
                }
            }

            if (root.SplitLimit is { } live && cap < Math.Min(live, Math.Min(root.UnitCount, budget)))
            {
                allowance.CutByCap = true;
                // A split stack can move one unit even when the per-visit limit is zero.
                if (planned == 0 && allowance.Hard > allowance.Planned) fallbacks.TryAdd(root.ItemId, (root, 1));
            }
            if (planned <= 0) continue;
            candidates.Add(new ImportBusCandidate<TItem>(root.Item, root.ItemId, planned, floor));
            allowance.Take(planned);
            if (root.SharedStock.HasValue) sharedBudget[root.ItemId] = budget - planned;
        }

        var chunkCut = false;
        foreach (var (itemId, allowance) in allowances)
        {
            if (allowance.Planned == 0 && fallbacks.TryGetValue(itemId, out var fallback))
            {
                candidates.Add(new ImportBusCandidate<TItem>(fallback.Root.Item, itemId, fallback.Units, allowance.Floor));
                allowance.Take(fallback.Units);
            }

            chunkCut |= allowance.Chunked && allowance.CutByCap && allowance.Hard > allowance.Planned;
        }

        var levels = allowances.Where(entry => entry.Value.Policy.ReadsTarget).ToDictionary(entry => entry.Key,
            entry => (entry.Value.Policy, entry.Value.Network), StringComparer.Ordinal);
        return new ImportBusPlan<TItem>(candidates.AsReadOnly(), refusedUnits, firstRefusal, heldUnits, quantityReason,
            chunkCut, false, levels, quantities);
    }

    private static Allowance? Allow(BusQuantityPolicy policy, string itemId, ImportQuantityInput quantities)
    {
        long network = 0;
        if (policy.ReadsTarget)
        {
            if (quantities.NetworkUnits(itemId) is not { } units) return null;
            network = units;
        }

        var restocking = quantities.Latch.IsRestocking(quantities.Slot, itemId);
        var plan = QuantityPlanner.Plan(policy, null, network, restocking);
        var hard = policy.TransferChunk.HasValue ? QuantityPlanner.Plan(policy.WithoutChunk(), null, network, restocking).Allowed : plan.Allowed;
        return new Allowance(policy, network, plan, hard);
    }

    private static int Add(int total, int units) => (int)Math.Min(int.MaxValue, (long)total + units);

    private sealed class Allowance
    {
        internal Allowance(BusQuantityPolicy policy, long network, QuantityPlan plan, long hard)
        {
            Policy = policy;
            Network = network;
            Stop = plan.Stop;
            Restocking = plan.Restocking;
            Remaining = plan.Allowed;
            Hard = hard;
        }

        internal bool Restocking { get; }

        internal BusQuantityPolicy Policy { get; }
        internal long Network { get; }
        internal QuantityStop Stop { get; }
        // An item limit never exceeds QuantityLimit.Max.
        internal int Floor => (int)(Policy.SourceFloor ?? 0);
        internal bool Chunked => Policy.TransferChunk.HasValue;
        internal long Remaining { get; private set; }
        internal long Hard { get; }
        internal long Planned { get; private set; }
        internal bool CutByCap { get; set; }

        internal void Take(int units)
        {
            Remaining = Math.Max(0, Remaining - units);
            Planned += units;
        }
    }
}
