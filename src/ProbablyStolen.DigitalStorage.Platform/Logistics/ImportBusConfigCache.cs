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
internal sealed class ImportBusConfigCache
{
    private readonly Dictionary<GameItem, Entry> _entries = new();

    /// <summary>Reads a bus's configuration, decoding it only when its tags changed.</summary>
    internal ImportBusReadResult Read(GameItem bus) => EntryOf(bus).Read;

    internal ImportBusReadResult Read(GameItem bus, out ImportBusTags tags)
    {
        var entry = EntryOf(bus);
        tags = entry.Tags;
        return entry.Read;
    }

    /// <summary>Gets the filter of one slot of the current configuration.</summary>
    internal BusFilter Filter(GameItem bus, ImportBusSlotConfig slot)
    {
        if (slot == null) throw new ArgumentNullException(nameof(slot));
        var entry = EntryOf(bus);
        // A slot from an older decode would key a filter onto the wrong rules.
        if (!entry.Read.Config.TryGet(slot.Ordinal, out var current) || !ReferenceEquals(current, slot))
            return new BusFilter(slot, CanonicalAttributeSource.Instance);
        if (!entry.Filters.TryGetValue(slot.Ordinal, out var filter))
            entry.Filters.Add(slot.Ordinal, filter = new BusFilter(slot, CanonicalAttributeSource.Instance));
        return filter;
    }

    internal void Forget(GameItem bus) => _entries.Remove(bus);

    internal void Clear() => _entries.Clear();

    private Entry EntryOf(GameItem bus)
    {
        var tags = ImportBusNativeState.ReadTags(bus);
        if (!_entries.TryGetValue(bus, out var entry) || !entry.Tags.Equals(tags))
        {
            entry = new Entry(tags, ImportBusNativeState.Decode(tags));
            _entries[bus] = entry;
        }

        return entry;
    }

    private sealed class Entry
    {
        internal Entry(ImportBusTags tags, ImportBusReadResult read) => (Tags, Read) = (tags, read);

        internal ImportBusTags Tags { get; }

        internal ImportBusReadResult Read { get; }

        internal Dictionary<int, BusFilter> Filters { get; } = new();
    }
}
