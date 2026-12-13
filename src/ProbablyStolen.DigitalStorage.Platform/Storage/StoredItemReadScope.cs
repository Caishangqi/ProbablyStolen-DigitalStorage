using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Platform.Identity;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// Undoes the changes game code makes to a stored item while this mod reads it, for example whenever an item's price
/// is read. Stored items keep the state they were stored with. Features and lore are put back when the read ends; a
/// change that cannot be put back, such as a tag or the root's unit count, makes the root be checked like any other
/// change (<see cref="StoredItemChangePipeline"/>).
/// </summary>
public static class StoredItemReadScope
{
    private static Scope? _innermost;

    /// <summary>Gets whether a read is putting items back; that is not a change to notice.</summary>
    internal static bool IsRestoring { get; private set; }

    /// <summary>
    /// Undoes, when disposed, the changes made to the stored root of <paramref name="item"/> and the items inside it.
    /// Does nothing for an item that is not stored or already being read.
    /// </summary>
    internal static IDisposable Read(GameItem? item)
    {
        if (item == null || !StoredItemChangePipeline.IsActive) return Scope.None;
        if (StoredItemChangePipeline.Locate(item) is not { } located || Covering(located.Root) != null) return Scope.None;
        var scope = new Scope(located.Cell, located.Root, _innermost);
        scope.Keep(located.Root);
        _innermost = scope;
        return scope;
    }

    /// <summary>Called before a native member may change an item's features or lore.</summary>
    public static void Changing(GameItem? item)
    {
        if (_innermost == null || item == null || !StoredItemChangePipeline.IsWatching) return;
        if (StoredItemChangePipeline.Locate(item) is { } located) Covering(located.Root)?.Keep(item);
    }

    /// <summary>
    /// Takes a change to a root that is being read: the read puts it back or, when it cannot, reports the root once
    /// it ends. Returns false when no read covers the root.
    /// </summary>
    internal static bool Absorb(GameItem root, bool restorable)
    {
        if (Covering(root) is not { } scope) return false;
        if (!restorable) scope.Unrestorable = true;
        return true;
    }

    private static Scope? Covering(GameItem root)
    {
        for (var scope = _innermost; scope != null; scope = scope.Parent)
            if (ReferenceEquals(scope.Root, root)) return scope;
        return null;
    }

    private sealed class Scope : IDisposable
    {
        internal static readonly IDisposable None = new Nothing();
        private readonly GameItem _cell;
        private readonly CountedUnits _counted;
        private readonly Dictionary<GameItem, ItemState> _kept = new(ReferenceEquality<GameItem>.Instance);
        private bool _disposed;

        internal Scope(GameItem cell, GameItem root, Scope? parent)
        {
            _cell = cell;
            _counted = BasicCellHandler.Instance.Count(cell, root.unitCount);
            Root = root;
            Parent = parent;
        }

        internal GameItem Root { get; }

        internal Scope? Parent { get; }

        internal bool Unrestorable { get; set; }

        internal void Keep(GameItem item)
        {
            if (!_kept.ContainsKey(item)) _kept[item] = ItemState.Of(item);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _innermost = Parent;
            var restored = true;
            IsRestoring = true;
            try
            {
                foreach (var pair in _kept)
                {
                    try
                    {
                        pair.Value.Restore(pair.Key, VolatileFeatureRules.Current);
                    }
                    catch (Exception)
                    {
                        restored = false;
                    }
                }
            }
            finally
            {
                IsRestoring = false;
            }

            // A count is left as the read changed it: the root then holds what the game says it holds.
            var countChanged = Root.unitCount != _counted.Units;
            if (!Unrestorable && restored && !countChanged) return;
            StoredItemChangePipeline.ReportAfterRead(_cell, Root, countChanged ? _counted : null);
        }

        private sealed class Nothing : IDisposable
        {
            public void Dispose()
            {
            }
        }
    }

    private sealed class ItemState
    {
        private readonly string _description;
        private readonly string _flavor;
        private readonly ItemFeature[]? _features;
        private readonly int[]? _owners;

        private ItemState(string description, string flavor, ItemFeature[]? features, int[]? owners)
        {
            _description = description;
            _flavor = flavor;
            _features = features;
            _owners = owners;
        }

        internal static ItemState Of(GameItem item)
        {
            var features = item.itemFeatures?.ToArray();
            int[]? owners = null;
            if (features != null)
            {
                owners = new int[features.Length];
                for (var index = 0; index < features.Length; index++) owners[index] = features[index].parentItemUniqueId;
            }

            return new ItemState(item.shortDescription, item.flavorText, features, owners);
        }

        // Features go back into the list directly: adding them through the game would run their activation actions.
        // Volatile features are not part of the type, so they stay as the read left them: their owner may rewrite
        // them only now and then, and undoing them would make it show them only every so often.
        internal void Restore(GameItem item, VolatileFeatureRules rules)
        {
            if (!string.Equals(item.shortDescription, _description, StringComparison.Ordinal)) item.shortDescription = _description;
            if (!string.Equals(item.flavorText, _flavor, StringComparison.Ordinal)) item.flavorText = _flavor;
            var list = item.itemFeatures;
            if (list == null || _features == null || SameKept(list, _features, rules)) return;
            var restored = new List<ItemFeature>(_features.Length);
            for (var index = 0; index < _features.Length; index++)
            {
                if (rules.IsVolatile(_features[index].identifier)) continue;
                _features[index].parentItemUniqueId = _owners![index];
                restored.Add(_features[index]);
            }

            foreach (var feature in list)
            {
                if (rules.IsVolatile(feature.identifier)) restored.Add(feature);
                else if (Array.IndexOf(_features, feature) < 0) feature.parentItemUniqueId = -1;
            }

            list.Clear();
            list.AddRange(restored);
        }

        private static bool SameKept(List<ItemFeature> list, ItemFeature[] features, VolatileFeatureRules rules)
        {
            var index = 0;
            foreach (var feature in list)
            {
                if (rules.IsVolatile(feature.identifier)) continue;
                while (index < features.Length && rules.IsVolatile(features[index].identifier)) index++;
                if (index == features.Length || !ReferenceEquals(feature, features[index])) return false;
                index++;
            }

            while (index < features.Length && rules.IsVolatile(features[index].identifier)) index++;
            return index == features.Length;
        }
    }
}
