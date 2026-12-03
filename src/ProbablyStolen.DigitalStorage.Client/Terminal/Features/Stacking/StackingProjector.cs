using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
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
public sealed class StackingProjector : IStorageEntryProjector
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

    /// <inheritdoc />
    public string Id => ProjectorId;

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
        EntryAttributes attributes)
    {
        var store = StoreOf(context.FeatureData);
        var config = store.Effective() ?? StackingConfig.Default;
        var cache = CacheFor(config);
        var buckets = new Dictionary<StackingGroupKey, List<TerminalEntry>>();
        var order = new List<StackingGroupKey>();
        foreach (var entry in entries)
        {
            var key = cache.Get(entry.Key, attributes.For(entry.Key),
                values => StackingProjection.Compute(entry.Key, config, new StackingAttributes(values)));
            if (!buckets.TryGetValue(key, out var members))
            {
                members = new List<TerminalEntry>();
                buckets.Add(key, members);
                order.Add(key);
            }

            members.Add(entry);
        }

        cache.Trim(entries.Count);
        if (_explainSplits()) ExplainSplits(order, buckets, config, attributes);
        var groups = new List<ProjectedGroup>();
        foreach (var key in order)
        {
            var members = buckets[key];
            if (members.Count == 1 || !FitsCount(members))
                groups.AddRange(members.Select(member => new ProjectedGroup(IdentityProjection.IdOf(member), new[] { member })));
            else
                groups.Add(new ProjectedGroup(key.ToStableId(), members));
        }

        return groups;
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

        internal StackingGroupKey Get(ItemKey key, IReadOnlyDictionary<string, long> values,
            Func<IReadOnlyDictionary<string, long>, StackingGroupKey> compute)
        {
            _used.Add(key);
            if (_keys.TryGetValue(key, out var cached) && SameValues(cached.Values, values)) return cached.Key;
            var computed = compute(values);
            _keys[key] = (values, computed);
            return computed;
        }

        // Keeps the keys of the last grouping, and others while they stay few next to it.
        internal void Trim(int entries)
        {
            if (_keys.Count > 2 * entries + Spare)
                foreach (var key in _keys.Keys.Where(key => !_used.Contains(key)).ToArray()) _keys.Remove(key);
            _used.Clear();
        }

        private static bool SameValues(IReadOnlyDictionary<string, long> left, IReadOnlyDictionary<string, long> right) =>
            left.Count == right.Count && left.All(pair => right.TryGetValue(pair.Key, out var value) && value == pair.Value);
    }

    // Logs the fields that keep an item apart under its active rule. Unrelated rule edits leave this log alone.
    private void ExplainSplits(IReadOnlyList<StackingGroupKey> order,
        IReadOnlyDictionary<StackingGroupKey, List<TerminalEntry>> buckets, StackingConfig config, EntryAttributes attributes)
    {
        foreach (var item in order.GroupBy(key => key.Identifier).Where(group => group.Count() > 1))
        {
            var rule = config.EffectiveRule(item.Key);
            if (rule?.IsActive != true || !_explained.Add((rule, config.Advanced))) continue;
            var first = buckets[item.First()][0];
            var second = buckets[item.Skip(1).First()][0];
            var reason = StackingProjection.Explain(first.Key, new StackingAttributes(attributes.For(first.Key)),
                second.Key, new StackingAttributes(attributes.For(second.Key)), config);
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
