using System;
using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>
/// The dirty slots of every bus, in the order buses were first marked. Marking a slot that is already waiting does
/// nothing, so several events in one frame run the slot once.
/// </summary>
internal sealed class BusWorkQueue<TPart> where TPart : class
{
    private readonly Queue<(TPart Part, List<int> Slots)> _order = new();
    private readonly Dictionary<TPart, List<int>> _slots = new(ReferenceComparer.Instance);

    /// <summary>Gets whether no slot is waiting.</summary>
    internal bool IsEmpty => _slots.Count == 0;

    /// <summary>Marks a slot of a bus to run later.</summary>
    internal void Mark(TPart part, int slot)
    {
        if (part == null) throw new ArgumentNullException(nameof(part));
        if (!_slots.TryGetValue(part, out var slots))
        {
            _slots.Add(part, slots = new List<int>());
            _order.Enqueue((part, slots));
        }

        if (!slots.Contains(slot)) slots.Add(slot);
    }

    /// <summary>Takes every waiting slot of a bus, in the order they were marked.</summary>
    internal IReadOnlyList<int> Take(TPart part) =>
        _slots.TryGetValue(part, out var slots) && _slots.Remove(part) ? slots : Array.Empty<int>();

    /// <summary>Forgets the waiting slots of a bus.</summary>
    internal void Remove(TPart part) => _slots.Remove(part);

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
    internal void Drain(Func<bool> hasTime, Func<TPart, IReadOnlyList<int>, IReadOnlyList<int>> work)
    {
        if (hasTime == null) throw new ArgumentNullException(nameof(hasTime));
        if (work == null) throw new ArgumentNullException(nameof(work));
        while (_order.Count > 0 && hasTime())
        {
            var (part, slots) = _order.Dequeue();
            // A new mark after Take or Remove belongs to its new position, not this stale entry.
            if (!_slots.TryGetValue(part, out var current) || !ReferenceEquals(slots, current)) continue;
            _slots.Remove(part);
            foreach (var slot in work(part, slots)) Mark(part, slot);
        }
    }

    private sealed class ReferenceComparer : IEqualityComparer<TPart>
    {
        internal static ReferenceComparer Instance { get; } = new();

        public bool Equals(TPart? x, TPart? y) => ReferenceEquals(x, y);

        public int GetHashCode(TPart obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
    }
}
