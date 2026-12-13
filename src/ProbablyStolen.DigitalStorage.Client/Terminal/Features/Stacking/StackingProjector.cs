using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Domain.Terminal.Stacking;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.Stacking;

/// <summary>
/// Groups the storage view by the terminal's item stacking rules while the module is installed and at least one rule is
/// active. A group whose piece count would overflow is shown as its separate entries.
/// </summary>
public sealed class StackingProjector : IProjectionStage, IPrecomputedProjection, IItemScopedProjection
{
    /// <summary>The projector id.</summary>
    public const string ProjectorId = "stacking";

    private const int CachedConfigs = 4;

    private static readonly ConditionalWeakTable<ITerminalFeatureData, StackingConfigStore> Stores = new();

    private readonly Action<string> _diagnostic;
    private readonly Func<bool> _explainSplits;
    private readonly HashSet<(StackingItemRule Rule, bool Advanced)> _explained = new();
    // Group keys by configuration, most recently used last. A terminal window gets a new store each time it opens, so
    // keys are kept with the projector: opening the window again regroups without decoding every identity again.
    private readonly List<(StackingConfig Config, KeyCache Cache)> _caches = new();

    /// <summary>Creates the projector.</summary>
    /// <param name="diagnostic">Receives split explanations.</param>
    /// <param name="explainSplits">Whether to explain why entries of one item stay in separate groups.</param>
    public StackingProjector(Action<string> diagnostic, Func<bool> explainSplits)
    {
        _diagnostic = diagnostic ?? throw new ArgumentNullException(nameof(diagnostic));
        _explainSplits = explainSplits ?? throw new ArgumentNullException(nameof(explainSplits));
    }

    /// <summary>Gets the values the projector compares beside the identity.</summary>
    public static IReadOnlyCollection<string> AttributeNames { get; } = new[] { StackingFieldCatalog.AppraisedValue };

    /// <inheritdoc />
    public IReadOnlyCollection<string> RequiredAttributes => AttributeNames;

    /// <summary>Gets the store of a terminal's data, shared by everything reading it during one window's life.</summary>
    public static StackingConfigStore StoreOf(ITerminalFeatureData data) =>
        Stores.GetValue(data ?? throw new ArgumentNullException(nameof(data)), key => new StackingConfigStore(key));

    /// <inheritdoc />
    public bool IsActive(TerminalContext context)
    {
        if (!StackingModule.IsInstalled(context)) return false;
        return StoreOf(context.FeatureData).Effective()?.HasActiveRule == true;
    }

    /// <inheritdoc />
    public IReadOnlyList<ProjectedGroup> Project(IReadOnlyList<TerminalEntry> entries, TerminalContext context,
        EntryAttributes attributes) => Project(entries, context, attributes, full: true)!;

    IReadOnlyList<ProjectedGroup>? IItemScopedProjection.ProjectChangedItems(IReadOnlyList<TerminalEntry> entries,
        TerminalContext context, EntryAttributes attributes, int totalEntries) =>
        Project(entries, context, attributes, full: false, totalEntries);

    private IReadOnlyList<ProjectedGroup>? Project(IReadOnlyList<TerminalEntry> entries, TerminalContext context,
        EntryAttributes attributes, bool full, int totalEntries = 0)
    {
        var config = StoreOf(context.FeatureData).Effective() ?? StackingConfig.Default;
        var cache = CacheFor(config);
        // Only a full projection knows which keys to keep when the cache needs trimming.
        if (!full && cache.NeedsTrim(totalEntries)) return null;
        var buckets = Bucket(entries, entry => cache.Get(entry.Item, attributes.For(entry.Item),
            values => StackingProjection.Compute(entry.Item, config, new StackingAttributes(values)), full));
        if (full) cache.Trim(entries.Count);
        else if (cache.NeedsTrim(totalEntries)) return null;
        if (_explainSplits()) ExplainSplits(buckets, config, attributes);
        return Groups(buckets);
    }

    /// <inheritdoc />
    Func<IReadOnlyList<TerminalEntry>, IReadOnlyList<ProjectedGroup>>? IPrecomputedProjection.Detach(
        IReadOnlyList<TerminalEntry> entries, TerminalContext context, EntryAttributes attributes)
    {
        var config = StoreOf(context.FeatureData).Effective() ?? StackingConfig.Default;
        var cache = CacheFor(config);
        var keys = new Dictionary<ItemKey, StackingGroupKey>();
        foreach (var entry in entries)
        {
            if (!cache.TryGet(entry.Item, attributes.For(entry.Item), out var key)) return null;
            keys[entry.Item] = key;
        }

        cache.Trim(entries.Count);
        if (_explainSplits()) ExplainSplits(Bucket(entries, entry => keys[entry.Item]), config, attributes);
        return items => Groups(Bucket(items, entry => keys[entry.Item]));
    }

    /// <inheritdoc />
    IProjectionWork? IPrecomputedProjection.Prepare(IReadOnlyList<TerminalEntry> entries, TerminalContext context,
        EntryAttributes attributes)
    {
        var config = StoreOf(context.FeatureData).Effective() ?? StackingConfig.Default;
        var cache = CacheFor(config);
        var keys = new List<ItemKey>();
        var values = new List<IReadOnlyDictionary<string, long>>();
        var seen = new HashSet<ItemKey>();
        foreach (var entry in entries)
        {
            var read = attributes.For(entry.Item);
            if (!seen.Add(entry.Item) || cache.Has(entry.Item, read)) continue;
            keys.Add(entry.Item);
            values.Add(read);
        }

        return keys.Count == 0 ? null : new KeyWork(cache, config, keys, values);
    }

    // Every window shares this stage; a window letting it go leaves nothing to release.
    void IDisposable.Dispose()
    {
    }

    private KeyCache CacheFor(StackingConfig config)
    {
        var index = _caches.FindIndex(pair => pair.Config.Equals(config));
        var entry = index >= 0 ? _caches[index] : (Config: config, Cache: new KeyCache());
        if (index >= 0) _caches.RemoveAt(index);
        else if (_caches.Count == CachedConfigs) _caches.RemoveAt(0);
        _caches.Add(entry);
        return entry.Cache;
    }

    /// <summary>
    /// Group keys under one configuration. Decoding identities is the costly part of grouping, and the view regroups on
    /// every refresh, sort change, Shift press and window opening, so a key is computed again only when its read values
    /// change.
    /// </summary>
    private sealed class KeyCache
    {
        private const int Spare = 1024;
        private readonly Dictionary<ItemKey, (IReadOnlyDictionary<string, long> Values, StackingGroupKey Key)> _keys = new();
        private readonly HashSet<ItemKey> _used = new();

        internal bool Has(ItemKey key, IReadOnlyDictionary<string, long> values) =>
            _keys.TryGetValue(key, out var cached) && SameValues(cached.Values, values);

        // Gets a kept key for these values without computing one; a key found counts as used.
        internal bool TryGet(ItemKey key, IReadOnlyDictionary<string, long> values, out StackingGroupKey found,
            bool markUsed = true)
        {
            found = null!;
            if (!_keys.TryGetValue(key, out var cached) || !SameValues(cached.Values, values)) return false;
            if (markUsed) _used.Add(key);
            found = cached.Key;
            return true;
        }

        // Adds a key computed elsewhere; only a later grouping that uses it counts as using it.
        internal void Put(ItemKey key, IReadOnlyDictionary<string, long> values, StackingGroupKey computed) =>
            _keys[key] = (values, computed);

        internal StackingGroupKey Get(ItemKey key, IReadOnlyDictionary<string, long> values,
            Func<IReadOnlyDictionary<string, long>, StackingGroupKey> compute, bool markUsed)
        {
            if (TryGet(key, values, out var found, markUsed)) return found;
            if (markUsed) _used.Add(key);
            var computed = compute(values);
            _keys[key] = (values, computed);
            return computed;
        }

        internal bool NeedsTrim(int entries) => _keys.Count > 2L * entries + Spare;

        // Keeps the keys of the last full grouping, and others while they stay few next to it.
        internal void Trim(int entries)
        {
            if (NeedsTrim(entries))
                foreach (var key in _keys.Keys.Where(key => !_used.Contains(key)).ToArray()) _keys.Remove(key);
            _used.Clear();
        }

        private static bool SameValues(IReadOnlyDictionary<string, long> left, IReadOnlyDictionary<string, long> right) =>
            left.Count == right.Count && left.All(pair => right.TryGetValue(pair.Key, out var value) && value == pair.Value);
    }

    // Group keys computed away from the main thread. Inputs are copied when the work is taken and never change; each
    // item writes only its own result, and the cache is written on the main thread alone.
    private sealed class KeyWork : IProjectionWork
    {
        private readonly KeyCache _cache;
        private readonly StackingConfig _config;
        private readonly ItemKey[] _keys;
        private readonly IReadOnlyDictionary<string, long>[] _values;
        private readonly StackingAttributes[] _attributes;
        private readonly StackingGroupKey?[] _results;

        internal KeyWork(KeyCache cache, StackingConfig config, IReadOnlyList<ItemKey> keys,
            IReadOnlyList<IReadOnlyDictionary<string, long>> values)
        {
            _cache = cache;
            _config = config;
            _keys = keys.ToArray();
            _values = values.ToArray();
            _attributes = values.Select(read => new StackingAttributes(read)).ToArray();
            _results = new StackingGroupKey?[_keys.Length];
        }

        private int _computed;

        public int Count => _keys.Length;

        public int Computed => Volatile.Read(ref _computed);

        public void Compute(int index)
        {
            Volatile.Write(ref _results[index], StackingProjection.Compute(_keys[index], _config, _attributes[index]));
            Interlocked.Increment(ref _computed);
        }

        public int Apply()
        {
            var taken = 0;
            for (var index = 0; index < _keys.Length; index++)
            {
                if (Volatile.Read(ref _results[index]) is not { } key) continue;
                _cache.Put(_keys[index], _values[index], key);
                taken++;
            }

            return taken;
        }
    }

    // Entries by group key, in the order each key first appears.
    private static List<(StackingGroupKey Key, List<TerminalEntry> Members)> Bucket(IEnumerable<TerminalEntry> entries,
        Func<TerminalEntry, StackingGroupKey> keyOf)
    {
        var index = new Dictionary<StackingGroupKey, int>();
        var buckets = new List<(StackingGroupKey Key, List<TerminalEntry> Members)>();
        foreach (var entry in entries)
        {
            var key = keyOf(entry);
            if (!index.TryGetValue(key, out var position))
            {
                position = buckets.Count;
                index.Add(key, position);
                buckets.Add((key, new List<TerminalEntry>()));
            }

            buckets[position].Members.Add(entry);
        }

        return buckets;
    }

    // A group whose piece count would overflow is shown as its separate entries.
    private static IReadOnlyList<ProjectedGroup> Groups(IEnumerable<(StackingGroupKey Key, List<TerminalEntry> Members)> buckets)
    {
        var groups = new List<ProjectedGroup>();
        foreach (var (key, members) in buckets)
        {
            if (members.Count == 1 || !FitsCount(members))
                groups.AddRange(members.Select(member => new ProjectedGroup(IdentityProjection.IdOf(member), new[] { member })));
            else
                groups.Add(new ProjectedGroup(key.ToStableId(), members));
        }

        return groups;
    }

    // Logs the fields that keep an item apart under its active rule. Unrelated rule edits leave this log alone.
    private void ExplainSplits(IReadOnlyList<(StackingGroupKey Key, List<TerminalEntry> Members)> buckets,
        StackingConfig config, EntryAttributes attributes)
    {
        foreach (var item in buckets.GroupBy(bucket => bucket.Key.Identifier).Where(group => group.Count() > 1))
        {
            var rule = config.EffectiveRule(item.Key);
            if (rule?.IsActive != true || !_explained.Add((rule, config.Advanced))) continue;
            var first = item.First().Members[0];
            var second = item.Skip(1).First().Members[0];
            var reason = StackingProjection.Explain(first.Item, new StackingAttributes(attributes.For(first.Item)),
                second.Item, new StackingAttributes(attributes.For(second.Item)), config);
            _diagnostic($"stacking_split item={item.Key} groups={item.Count()} differs={reason}");
        }
    }

    private static bool FitsCount(IEnumerable<TerminalEntry> members)
    {
        long pieces = 0;
        long units = 0;
        foreach (var member in members)
        {
            if (pieces > long.MaxValue - member.Amount || units > long.MaxValue - member.TotalUnits) return false;
            pieces += member.Amount;
            units += member.TotalUnits;
        }

        return true;
    }
}
