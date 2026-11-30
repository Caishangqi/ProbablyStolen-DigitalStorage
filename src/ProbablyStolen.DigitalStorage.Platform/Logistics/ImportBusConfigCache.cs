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

    private readonly Action _reportUpgradeFailure;

    internal ImportBusConfigCache(Action reportUpgradeFailure) => _reportUpgradeFailure = reportUpgradeFailure;

    /// <summary>Reads a bus's configuration, decoding it only when its tags changed.</summary>
    internal ImportBusReadResult Read(GameItem bus) => EntryOf(bus).Read;

    /// <summary>Gets the filter of one slot of the configuration <see cref="Read"/> returned.</summary>
    internal BusFilter Filter(GameItem bus, ImportBusSlotConfig slot)
    {
        if (slot == null) throw new ArgumentNullException(nameof(slot));
        var entry = EntryOf(bus, upgrade: false);
        // A slot from an older decode would key a filter onto the wrong rules.
        if (!entry.Read.Config.TryGet(slot.Ordinal, out var current) || !ReferenceEquals(current, slot))
            return new BusFilter(slot, CanonicalAttributeSource.Instance);
        if (!entry.Filters.TryGetValue(slot.Ordinal, out var filter))
            entry.Filters.Add(slot.Ordinal, filter = new BusFilter(slot, CanonicalAttributeSource.Instance));
        return filter;
    }

    internal bool TryWrite(GameItem bus, ImportBusConfig config)
    {
        var entry = EntryOf(bus, upgrade: false);
        return entry.Read.Usable && ImportBusNativeState.TryWrite(bus, entry.Tags, config);
    }

    internal void Forget(GameItem bus) => _entries.Remove(bus);

    internal void Clear() => _entries.Clear();

    private Entry EntryOf(GameItem bus, bool upgrade = true)
    {
        var tags = ImportBusNativeState.ReadTags(bus);
        if (!_entries.TryGetValue(bus, out var entry) || !entry.Tags.Equals(tags))
        {
            entry = new Entry(tags, ImportBusNativeState.Decode(tags));
            _entries[bus] = entry;
        }

        if (!upgrade || !entry.TryBeginUpgrade(SaveManager.IsDecoding)) return entry;
        var committed = ImportBusNativeState.TryWrite(bus, tags, entry.Read.Config);
        var actual = ImportBusNativeState.ReadTags(bus);
        if (!committed && entry.IsFirstUpgradeAttempt) _reportUpgradeFailure();
        if (!actual.Equals(tags))
        {
            entry = new Entry(actual, ImportBusNativeState.Decode(actual));
            _entries[bus] = entry;
        }
        return entry;
    }

    internal sealed class Entry
    {
        private int _upgradeAttempts;

        internal Entry(ImportBusTags tags, ImportBusReadResult read) => (Tags, Read) = (tags, read);

        internal ImportBusTags Tags { get; }

        internal ImportBusReadResult Read { get; }

        internal bool IsFirstUpgradeAttempt => _upgradeAttempts == 1;

        internal bool TryBeginUpgrade(bool isDecoding)
        {
            if (!Read.NeedsUpgrade || isDecoding || _upgradeAttempts >= 2) return false;
            _upgradeAttempts++;
            return true;
        }

        internal Dictionary<int, BusFilter> Filters { get; } = new();
    }
}
