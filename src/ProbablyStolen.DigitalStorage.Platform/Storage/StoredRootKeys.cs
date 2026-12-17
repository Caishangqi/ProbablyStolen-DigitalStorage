using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Platform.Identity;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// Keeps each stored root's type while it stays on its page, so reading a cell's pages again (after compaction, an
/// unaccounted move or any other reason the cell's loaded contents were dropped) reads only roots that are new or
/// changed. Only cell page reads use it; every check before or after a move reads the live item.
/// <para>
/// A kept type is used only while the root is still on the page it was read on and a few cheap fields (identifier,
/// feature count, descriptions) are unchanged. It is dropped when the root leaves a page, when a change to it is
/// noticed (<see cref="StoredItemChangePipeline"/>), and when its live type did not match its record.
/// </para>
/// <para>
/// Roots of one type share one key instance, so counting and finding thousands of them compares references instead of
/// kilobytes of state per root.
/// </para>
/// </summary>
internal static class StoredRootKeys
{
    private const int FirstPrune = 1024;
    private static ConditionalWeakTable<GameItem, Entry> _entries = new();
    // Weak, so a type no root, page or terminal entry uses any more is collected. Two types with one hash take turns,
    // which only costs the sharing.
    private static readonly Dictionary<int, WeakReference<ItemKey>> Shared = new();
    private static int _pruneAt = FirstPrune;

    /// <summary>Gets a stored root's type, from what was kept when it still applies.</summary>
    internal static ItemKey? Identify(GameItem root)
    {
        if (root.parentInventory is not GameGridInventory page) return StorageService.Identify(root);
        if (_entries.TryGetValue(root, out var entry) && entry.Matches(root, page))
        {
            TransferProfile.Add(TransferPart.IdentifyKept, TransferProfile.Mark());
            CellReadProfile.AddKept();
            return entry.Key;
        }
        var lookup = CellReadProfile.Mark();
        var found = CellContentsTag.TryIdentify(root, page, out var saved);
        CellReadProfile.AddSavedLookup(lookup);
        if (found)
        {
            CellReadProfile.AddSaved();
            var keep = CellReadProfile.Mark();
            saved = Keep(root, page, saved);
            CellReadProfile.AddKeep(keep);
            return saved;
        }

        var read = CellReadProfile.Mark();
        var key = StorageService.Identify(root, out var failure);
        CellReadProfile.AddFull(read);
        var kept = CellReadProfile.Mark();
        if (key != null && failure == NativeItemIdentityFailure.None) key = Keep(root, page, key);
        else _entries.Remove(root);
        CellReadProfile.AddKeep(kept);
        return key;
    }

    /// <summary>Gets the kept type of a root while it still applies, without reading the item.</summary>
    internal static bool TryGetKept(GameItem root, out ItemKey key)
    {
        if (root.parentInventory is GameGridInventory page && _entries.TryGetValue(root, out var entry) &&
            entry.Matches(root, page))
        {
            key = entry.Key;
            return true;
        }
        key = null!;
        return false;
    }

    /// <summary>Keeps the type of a root this mod just stored and confirmed, and returns its shared instance.</summary>
    internal static ItemKey Remember(GameItem root, ItemKey key) =>
        root.parentInventory is GameGridInventory page ? Keep(root, page, key) : Share(key);

    /// <summary>Gets the one instance used for a type while anything still uses it.</summary>
    internal static ItemKey Share(ItemKey key)
    {
        var hash = key.GetHashCode();
        if (Shared.TryGetValue(hash, out var reference) && reference.TryGetTarget(out var shared) && shared.Equals(key))
            return shared;
        Shared[hash] = new WeakReference<ItemKey>(key);
        if (Shared.Count >= _pruneAt) PruneShared();
        return key;
    }

    // A read can reject an identity without observing a native mutation.
    internal static void Evict(GameItem root) => _entries.Remove(root);

    /// <summary>Drops the type of a root that changed or left its page.</summary>
    internal static void Forget(GameItem? root)
    {
        if (root == null) return;
        Evict(root);
        CellContentsTag.RootChanged(root);
    }

    /// <summary>Drops the kept type of every root on a cell's pages.</summary>
    internal static void ForgetCell(GameItem cell)
    {
        CellContentsTag.Distrust(cell);
        try
        {
            foreach (var page in CellPages.Pages(cell))
                foreach (var root in page.childItems)
                    Forget(root);
        }
        catch (Exception)
        {
            // Pages that cannot be walked cannot say which roots were theirs.
            Clear();
        }
    }

    /// <summary>Drops every kept type.</summary>
    internal static void Clear()
    {
        _entries = new ConditionalWeakTable<GameItem, Entry>();
        Shared.Clear();
        _pruneAt = FirstPrune;
    }

    private static ItemKey Keep(GameItem root, GameGridInventory page, ItemKey key)
    {
        var shared = Share(key);
        _entries.Remove(root);
        _entries.Add(root, new Entry(shared, page, root));
        return shared;
    }

    private static void PruneShared()
    {
        var dead = new List<int>();
        foreach (var pair in Shared)
            if (!pair.Value.TryGetTarget(out _)) dead.Add(pair.Key);
        foreach (var hash in dead) Shared.Remove(hash);
        _pruneAt = Math.Max(FirstPrune, Shared.Count * 2);
    }

    private sealed class Entry
    {
        private readonly GameGridInventory _page;
        private readonly string _identifier;
        private readonly int _features;
        private readonly string _description;
        private readonly string _flavor;

        internal Entry(ItemKey key, GameGridInventory page, GameItem root)
        {
            Key = key;
            _page = page;
            _identifier = root.identifier;
            _features = root.itemFeatures?.Count ?? -1;
            _description = root.shortDescription;
            _flavor = root.flavorText;
        }

        internal ItemKey Key { get; }

        // Catches some changes no patch reports, such as writing the feature list directly; the rest are caught by
        // the check of every root about to leave.
        internal bool Matches(GameItem root, GameGridInventory page) =>
            ReferenceEquals(page, _page) &&
            string.Equals(root.identifier, _identifier, StringComparison.Ordinal) &&
            (root.itemFeatures?.Count ?? -1) == _features &&
            string.Equals(root.shortDescription, _description, StringComparison.Ordinal) &&
            string.Equals(root.flavorText, _flavor, StringComparison.Ordinal);
    }
}
