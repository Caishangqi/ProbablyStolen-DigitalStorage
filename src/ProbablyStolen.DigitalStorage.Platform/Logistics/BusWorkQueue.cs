using System;
using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

internal readonly struct BusCountWake
{
    internal BusCountWake(GameInventory grid, long version) => (Grid, Version) = (grid, version);

    internal GameInventory? Grid { get; }
    internal long Version { get; }
}

/// <summary>
/// The dirty slots of every bus, in the order buses were first marked. A regular wake takes precedence over a wake
/// tied to a stack count change on a specific inventory.
/// </summary>
internal sealed class BusWorkQueue<TPart> where TPart : class
{
    private readonly Queue<(TPart Part, Pending Batch)> _order = new();
    private readonly Dictionary<TPart, Pending> _slots = new(ReferenceComparer.Instance);

    /// <summary>Gets whether no slot is waiting.</summary>
    internal bool IsEmpty => _slots.Count == 0;

    internal long CountWakeVersion { get; private set; }

    /// <summary>Marks a slot of a bus to run later.</summary>
    internal void Mark(TPart part, int slot, GameInventory? countSource = null) =>
        Mark(part, slot, countSource == null ? default : new BusCountWake(countSource, ++CountWakeVersion), retry: false);

    private void Mark(TPart part, int slot, BusCountWake countWake, bool retry)
    {
        if (part == null) throw new ArgumentNullException(nameof(part));
        if (!_slots.TryGetValue(part, out var batch))
        {
            _slots.Add(part, batch = new Pending());
            _order.Enqueue((part, batch));
        }

        if (!batch.Slots.Contains(slot))
        {
            batch.Slots.Add(slot);
            if (countWake.Grid != null) (batch.CountSources ??= new Dictionary<int, BusCountWake>()).Add(slot, countWake);
        }
        else if (countWake.Grid == null) batch.CountSources?.Remove(slot);
        else if (!retry && batch.CountSources?.ContainsKey(slot) == true) batch.CountSources[slot] = countWake;
    }

    /// <summary>Takes every waiting slot of a bus, in the order they were marked.</summary>
    internal IReadOnlyList<int> Take(TPart part, out IReadOnlyDictionary<int, BusCountWake>? countSources)
    {
        countSources = null;
        if (!_slots.TryGetValue(part, out var batch) || !_slots.Remove(part)) return Array.Empty<int>();
        countSources = batch.CountSources;
        batch.CountSources = null;
        return batch.Slots;
    }

    internal void RemoveCountWakes(TPart part, IEnumerable<int> coveredSlots, long throughVersion)
    {
        if (!_slots.TryGetValue(part, out var batch) || batch.CountSources is not { Count: > 0 } sources) return;
        foreach (var slot in coveredSlots)
        {
            if (!sources.TryGetValue(slot, out var wake) || wake.Version > throughVersion) continue;
            sources.Remove(slot);
            batch.Slots.Remove(slot);
        }

        if (sources.Count == 0) batch.CountSources = null;
        if (batch.Slots.Count == 0) _slots.Remove(part);
    }

    /// <summary>Forgets the waiting slots of a bus.</summary>
    internal void Remove(TPart part)
    {
        if (_slots.Remove(part, out var batch)) batch.CountSources = null;
    }

    /// <summary>Forgets every waiting slot.</summary>
    internal void Clear()
    {
        _order.Clear();
        _slots.Clear();
    }

    /// <summary>
    /// Hands each bus its waiting slots while <paramref name="hasTime"/> allows. The slots <paramref name="work"/>
    /// returns are marked again and wait behind the buses already queued.
    /// </summary>
    internal void Drain(Func<bool> hasTime,
        Func<TPart, IReadOnlyList<int>, IReadOnlyDictionary<int, BusCountWake>?, IReadOnlyList<int>> work)
    {
        if (hasTime == null) throw new ArgumentNullException(nameof(hasTime));
        if (work == null) throw new ArgumentNullException(nameof(work));
        while (_order.Count > 0 && hasTime())
        {
            var (part, batch) = _order.Dequeue();
            // A new mark after Take or Remove belongs to its new position, not this stale entry.
            if (!_slots.TryGetValue(part, out var current) || !ReferenceEquals(batch, current)) continue;
            _slots.Remove(part);
            // A retry carries its original source, but cannot override a count event raised during work.
            foreach (var slot in work(part, batch.Slots, batch.CountSources))
                Mark(part, slot, batch.CountSources?.GetValueOrDefault(slot) ?? default, retry: true);
        }
    }

    private sealed class Pending
    {
        internal List<int> Slots { get; } = new();
        internal Dictionary<int, BusCountWake>? CountSources { get; set; }
    }

    private sealed class ReferenceComparer : IEqualityComparer<TPart>
    {
        internal static ReferenceComparer Instance { get; } = new();

        public bool Equals(TPart? x, TPart? y) => ReferenceEquals(x, y);

        public int GetHashCode(TPart obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
    }
}
