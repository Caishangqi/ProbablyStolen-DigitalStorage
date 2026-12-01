using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Platform.Content;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>
/// Keeps each bus's decoded configuration and slot filters while its tags stay the same. The tags remain the only
/// record: every use reads them again and decodes only when their raw values changed, so a change made some other
/// way, such as loading or another mod rewriting the tags, is never served from a stale copy.
/// </summary>
internal sealed class BusConfigCache
{
    private readonly Dictionary<GameItem, Entry> _entries = new();

    /// <summary>Creates a cache for the buses of one kind.</summary>
    internal BusConfigCache(IBusTagFormat format, IOBusKind kind)
    {
        Format = format ?? throw new ArgumentNullException(nameof(format));
        if (!Enum.IsDefined(typeof(IOBusKind), kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        Kind = kind;
    }

    /// <summary>Gets the tag format of the buses this cache reads.</summary>
    internal IBusTagFormat Format { get; }

    /// <summary>Gets which kind of bus this cache reads.</summary>
    internal IOBusKind Kind { get; }

    /// <summary>Reads a bus's configuration, decoding it only when its tags changed.</summary>
    internal BusReadResult Read(GameItem bus) => EntryOf(bus).Read;

    internal BusReadResult Read(GameItem bus, out BusTags tags)
    {
        var entry = EntryOf(bus);
        tags = entry.Tags;
        return entry.Read;
    }

    /// <summary>Gets the filter of one slot of the current configuration.</summary>
    internal BusFilter Filter(GameItem bus, BusSlotConfig slot)
    {
        if (slot == null) throw new ArgumentNullException(nameof(slot));
        var entry = EntryOf(bus);
        // A slot from an older decode would key a filter onto the wrong rules.
        if (!entry.Read.Config.TryGet(slot.Ordinal, out var current) || !ReferenceEquals(current, slot))
            return new BusFilter(Kind, slot, CanonicalAttributeSource.Instance);
        if (!entry.Filters.TryGetValue(slot.Ordinal, out var filter))
            entry.Filters.Add(slot.Ordinal, filter = new BusFilter(Kind, slot, CanonicalAttributeSource.Instance));
        return filter;
    }

    internal void Forget(GameItem bus) => _entries.Remove(bus);

    internal void Clear() => _entries.Clear();

    private Entry EntryOf(GameItem bus)
    {
        var tags = BusNativeState.ReadTags(bus, Format);
        if (!_entries.TryGetValue(bus, out var entry) || !entry.Tags.Equals(tags))
        {
            entry = new Entry(tags, Format.Decode(tags));
            _entries[bus] = entry;
        }

        return entry;
    }

    private sealed class Entry
    {
        internal Entry(BusTags tags, BusReadResult read) => (Tags, Read) = (tags, read);

        internal BusTags Tags { get; }

        internal BusReadResult Read { get; }

        internal Dictionary<int, BusFilter> Filters { get; } = new();
    }
}
