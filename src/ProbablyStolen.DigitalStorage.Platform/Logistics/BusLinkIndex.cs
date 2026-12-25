using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>
/// Which saved target each slot of each tracked bus links to, so a bus window can find slots of the other kind of bus
/// on the same target; slots that are off are left out. It only feeds a warning and never decides what moves.
/// </summary>
internal sealed class BusLinkIndex<TBus> where TBus : class
{
    private readonly Dictionary<TBus, (IOBusKind Kind, Dictionary<int, BusTargetKey> Links)> _buses = new(ReferenceComparer.Instance);

    /// <summary>Records the links of a bus's configuration, replacing what was recorded before.</summary>
    internal void Set(TBus bus, IOBusKind kind, BusConfig config)
    {
        if (bus == null) throw new ArgumentNullException(nameof(bus));
        if (config == null) throw new ArgumentNullException(nameof(config));
        var links = new Dictionary<int, BusTargetKey>();
        foreach (var slot in config.Slots)
            if (slot.Enabled && slot.Target is { } target) links[slot.Ordinal] = target;
        if (links.Count == 0) _buses.Remove(bus);
        else _buses[bus] = (kind, links);
    }

    /// <summary>Forgets a bus.</summary>
    internal void Remove(TBus bus) => _buses.Remove(bus);

    /// <summary>Forgets every bus.</summary>
    internal void Clear() => _buses.Clear();

    /// <summary>Gets the slots of buses of <paramref name="kind"/> linked to <paramref name="target"/>.</summary>
    internal IReadOnlyList<(TBus Bus, int Ordinal)> LinkedTo(BusTargetKey target, IOBusKind kind) =>
        _buses.Where(entry => entry.Value.Kind == kind)
            .SelectMany(entry => entry.Value.Links.Where(link => link.Value.Equals(target)).Select(link => (entry.Key, link.Key)))
            .ToArray();

    private sealed class ReferenceComparer : IEqualityComparer<TBus>
    {
        internal static ReferenceComparer Instance { get; } = new();

        public bool Equals(TBus? x, TBus? y) => ReferenceEquals(x, y);

        public int GetHashCode(TBus obj) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(obj);
    }
}
