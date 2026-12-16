using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

namespace ProbablyStolen.DigitalStorage.Common.Application.Storage;

/// <summary>
/// All storage of one network. Each root is offered to priority groups from high to low;
/// inside a group, preferred storage (<see cref="IRootStorage.IsPreferredStorageFor"/>) comes first, then the rest, in
/// mount order. Extraction walks priority groups from low to high, so drives with higher priority keep items longest.
/// Fluid storage is mounted apart from item storage and ordered by the same rules.
/// </summary>
public sealed class NetworkStorage : IRootStorage, IStorageMounts
{
    private readonly List<(int Priority, IRootStorage Storage)> _mounted = new();
    private readonly List<(int Priority, IFluidStorage Storage)> _fluids = new();

    /// <inheritdoc />
    public void Mount(IRootStorage inventory, int priority)
    {
        if (inventory == null) throw new ArgumentNullException(nameof(inventory));
        _mounted.Add((priority, inventory));
    }

    /// <inheritdoc />
    public void Mount(IFluidStorage storage, int priority)
    {
        if (storage == null) throw new ArgumentNullException(nameof(storage));
        _fluids.Add((priority, storage));
    }

    /// <summary>Gets the mounted storage in insertion order for one type.</summary>
    public IReadOnlyList<IRootStorage> InsertOrder(ItemKey key, IActionSource source)
    {
        if (key == null) throw new ArgumentNullException(nameof(key));
        return PreferredFirst(_mounted, storage => storage.IsPreferredStorageFor(key, source));
    }

    /// <summary>Gets the mounted storage in extraction order: lowest priority first, mount order within.</summary>
    public IReadOnlyList<IRootStorage> ExtractOrder() => Groups(_mounted, descending: false).SelectMany(group => group).ToArray();

    /// <summary>
    /// Gets the mounted fluid storage for one mixture as priority groups from high to low. Inside a group, storage
    /// with a preferred slot (<see cref="IFluidStorage.IsPreferredStorageFor"/>) comes first, then the rest in mount
    /// order. A deposit tries a whole group without mixing before it lets any slot of that group mix.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<IFluidStorage>> FluidInsertGroups(FluidMixture what, IActionSource source)
    {
        if (what == null) throw new ArgumentNullException(nameof(what));
        return Groups(_fluids, descending: true)
            .Select(group => (IReadOnlyList<IFluidStorage>)PreferredFirst(group, storage => storage.IsPreferredStorageFor(what, source)))
            .ToArray();
    }

    /// <summary>Gets the mounted fluid storage in extraction order: lowest priority first, mount order within.</summary>
    public IReadOnlyList<IFluidStorage> FluidExtractOrder() => Groups(_fluids, descending: false).SelectMany(group => group).ToArray();

    /// <inheritdoc />
    public bool IsPreferredStorageFor(ItemKey what, IActionSource source) => false;

    /// <summary>
    /// Inserts roots one at a time; each goes to the first storage in <see cref="InsertOrder"/> that takes it.
    /// Stops at the first root no storage takes, or at a failed native move.
    /// </summary>
    /// <remarks>
    /// A simulation checks each root against the current contents only; it does not account for earlier roots of the
    /// same call. Terminal checks simulate one item at a time.
    /// </remarks>
    public InsertResult Insert(IRootSource roots, Actionable mode, IActionSource source)
    {
        var mark = TransferProfile.Mark();
        try { return InsertRoots(roots, mode, source); }
        finally { TransferProfile.Add(TransferPart.NetworkInsert, mark); }
    }

    private InsertResult InsertRoots(IRootSource roots, Actionable mode, IActionSource source)
    {
        if (roots == null) throw new ArgumentNullException(nameof(roots));
        if (source == null) throw new ArgumentNullException(nameof(source));

        var changes = new StorageChangeSet();
        long inserted = 0;
        var candidates = mode == Actionable.Simulate ? roots.Snapshot() : Remaining(roots);
        foreach (var root in candidates)
        {
            var step = InsertOne(root, roots, mode, source);
            if (!step.IsMoved) return new InsertResult(inserted, step, changes);
            inserted = checked(inserted + root.Units);
            changes.Add(root.Key, root.Units);
        }

        return new InsertResult(inserted, TransferStep.SourceEmpty, changes);
    }

    /// <inheritdoc />
    public ExtractResult Extract(ItemKey what, long amount, IRootSink destination, Actionable mode, IActionSource source)
    {
        if (what == null) throw new ArgumentNullException(nameof(what));
        if (amount <= 0) throw new ArgumentOutOfRangeException(nameof(amount), amount, "Extract at least one unit.");
        if (destination == null) throw new ArgumentNullException(nameof(destination));
        if (source == null) throw new ArgumentNullException(nameof(source));

        var changes = new StorageChangeSet();
        long extracted = 0;
        var last = TransferStep.SourceEmpty;
        foreach (var storage in ExtractOrder())
        {
            var result = storage.Extract(what, checked(amount - extracted), destination, mode, source);
            extracted = checked(extracted + result.ExtractedUnits);
            changes.AddAll(result.Changes);
            last = result.StoppedBy;
            if (extracted >= amount) return new ExtractResult(extracted, TransferStep.Moved, changes);
            // A full destination or a failed move ends the whole extraction; an empty storage moves on.
            if (last.Outcome != TransferOutcome.SourceEmpty) break;
        }

        return new ExtractResult(extracted, last, changes);
    }

    /// <inheritdoc />
    public void GetAvailableStacks(KeyCounter output)
    {
        if (output == null) throw new ArgumentNullException(nameof(output));
        foreach (var (_, storage) in _mounted) storage.GetAvailableStacks(output);
    }

    /// <inheritdoc />
    public void GetAvailablePieces(KeyCounter output)
    {
        if (output == null) throw new ArgumentNullException(nameof(output));
        foreach (var (_, storage) in _mounted) storage.GetAvailablePieces(output);
    }

    /// <inheritdoc />
    public string GetDescription() => $"network storage ({_mounted.Count} mounted, {_fluids.Count} fluid)";

    private static IEnumerable<RootSnapshot> Remaining(IRootSource roots)
    {
        while (roots.TryPeekFirst(out var root)) yield return root;
    }

    private TransferStep InsertOne(RootSnapshot root, IRootSource roots, Actionable mode, IActionSource source)
    {
        StoreRejection? rejection = null;
        foreach (var storage in InsertOrder(root.Key, source))
        {
            var result = storage.Insert(new SingleRootSource(roots, root), mode, source);
            if (result.InsertedUnits > 0) return TransferStep.Moved;
            var step = result.StoppedBy;
            if (step.Outcome is TransferOutcome.Returned or TransferOutcome.Unowned) return step;
            // Prefer capacity failures over partition failures, then report the most
            // informative one: invalid, then undecidable, then excluded.
            if (step.Rejection is { } reason && (rejection == null || Rank(reason) > Rank(rejection.Value)))
                rejection = reason;
        }

        return TransferStep.Rejected(rejection ?? StoreRejection.ReadOnly);
    }

    private static int Rank(StoreRejection reason) => reason switch
    {
        StoreRejection.PartitionRejected => 0,
        StoreRejection.PartitionUnknown => 1,
        StoreRejection.PartitionInvalid => 2,
        _ => 3
    };

    private static List<T> PreferredFirst<T>(List<(int Priority, T Storage)> mounted, Func<T, bool> preferred)
    {
        var result = new List<T>();
        foreach (var group in Groups(mounted, descending: true)) result.AddRange(PreferredFirst(group, preferred));
        return result;
    }

    private static List<T> PreferredFirst<T>(IEnumerable<T> group, Func<T, bool> preferred)
    {
        var result = new List<T>();
        var others = new List<T>();
        foreach (var storage in group)
        {
            if (preferred(storage)) result.Add(storage);
            else others.Add(storage);
        }

        result.AddRange(others);
        return result;
    }

    private static IEnumerable<IEnumerable<T>> Groups<T>(List<(int Priority, T Storage)> mounted, bool descending)
    {
        // OrderBy is stable, so mount order survives inside each priority.
        var groups = mounted.GroupBy(entry => entry.Priority, entry => entry.Storage);
        return descending ? groups.OrderByDescending(group => group.Key) : groups.OrderBy(group => group.Key);
    }
}
