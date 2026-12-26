using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>
/// Tracks live <see cref="GameInventory"/> instances, recently decoded <see cref="GameItem"/> trees, and current-session
/// identities for anonymous ownerless inventories. Event callbacks register objects in O(1); when the discovery patch
/// group is inactive, a per-frame canvas scan provides a fallback.
/// </summary>
internal sealed class LiveInventoryRegistry
{
    private readonly Func<int> _frame;
    private readonly List<WeakReference<GameInventory>> _liveInventories = new();
    private readonly ConditionalWeakTable<GameInventory, object> _seenInventories = new();
    private readonly Dictionary<long, WeakReference<GameInventory>> _sessionSlots = new();
    private ConditionalWeakTable<GameInventory, SessionSlotEntry> _sessionEntries = new();
    private int _itemScanFrame = -1;
    private int _canvasScanFrame = -1;
    private RenderHandler? _seededRenderer;
    private long _nextRuntimeId;

    internal LiveInventoryRegistry(Func<int> frame)
    {
        _frame = frame ?? throw new ArgumentNullException(nameof(frame));
        Items = new LiveItemIndex(PlacedItems, StoreItems, InventoryOwners);
        SessionToken = NewSessionToken();
    }

    internal LiveItemIndex Items { get; }

    /// <summary>Gets the 16-hex token of the currently loaded game session.</summary>
    internal string SessionToken { get; private set; }

    /// <summary>Rotates the session token before a save loads or a new game starts, expiring prior session keys.</summary>
    internal void ResetSession()
    {
        SessionToken = NewSessionToken();
        _nextRuntimeId = 0;
        _sessionSlots.Clear();
        _sessionEntries = new ConditionalWeakTable<GameInventory, SessionSlotEntry>();
        Items.Clear();
        _canvasScanFrame = -1;
        PruneDeadInventories();
    }

    /// <summary>Allows another search after an event that may bring back missing items or inventories.</summary>
    internal void Invalidate()
    {
        Items.AllowRescan();
        _canvasScanFrame = -1;
    }

    /// <summary>Registers a newly constructed or observed inventory.</summary>
    internal void RegisterInventory(GameInventory? grid)
    {
        if (grid == null) return;
        if (_seenInventories.TryGetValue(grid, out _)) return;
        _seenInventories.Add(grid, _seenInventories);
        _liveInventories.Add(new WeakReference<GameInventory>(grid));
    }

    /// <summary>Registers every item and own inventory in a newly decoded item tree.</summary>
    internal void RegisterDecodedTree(GameItem? root)
    {
        if (root == null) return;
        RegisterDecodedItem(root);
        var children = GraphUtils.FindAllChildrenType<GameItem>(root);
        if (children == null) return;
        foreach (var child in children) RegisterDecodedItem(child);
    }

    /// <summary>Gets or assigns a session-scoped target key for an anonymous ownerless inventory.</summary>
    internal BusTargetKey GetOrAssignSessionKey(GameInventory grid)
    {
        if (grid == null) throw new ArgumentNullException(nameof(grid));
        RegisterInventory(grid);
        if (!_sessionEntries.TryGetValue(grid, out var entry))
        {
            entry = new SessionSlotEntry(++_nextRuntimeId);
            _sessionEntries.Add(grid, entry);
            _sessionSlots[entry.Id] = new WeakReference<GameInventory>(grid);
        }

        return BusTargetKey.SessionInventory(SessionToken, entry.Id);
    }

    /// <summary>Resolves a session-scoped target key, distinguishing prior-session expiry from destroyed slots.</summary>
    internal bool TryResolveSession(string? token, long runtimeId, out GameInventory? grid, out BusTargetLoss loss)
    {
        grid = null;
        if (!string.Equals(token, SessionToken, StringComparison.Ordinal))
        {
            loss = BusTargetLoss.SessionExpired;
            return false;
        }

        if (!_sessionSlots.TryGetValue(runtimeId, out var weak) || !weak.TryGetTarget(out var candidate) || !IsAlive(candidate))
        {
            loss = BusTargetLoss.InventoryMissing;
            return false;
        }

        grid = candidate;
        loss = BusTargetLoss.None;
        return true;
    }

    /// <summary>Counts live ownerless inventories bearing <paramref name="identifier"/>.</summary>
    internal int CountNamedOwnerless(string identifier)
    {
        EnsureSeeded();
        var count = 0;
        foreach (var candidate in EnumerateLiveCore())
        {
            if (candidate.GetParentItem() != null) continue;
            if (string.Equals(candidate.identifier, identifier, StringComparison.Ordinal)) count++;
        }

        return count;
    }

    /// <summary>Resolves a named ownerless inventory, rejecting missing or ambiguous matches.</summary>
    internal bool TryResolveNamed(string? identifier, out GameInventory? grid, out BusTargetLoss loss)
    {
        grid = null;
        if (string.IsNullOrWhiteSpace(identifier))
        {
            loss = BusTargetLoss.InventoryMissing;
            return false;
        }

        EnsureSeeded();
        GameInventory? match = null;
        foreach (var candidate in EnumerateLiveCore())
        {
            if (candidate.GetParentItem() != null) continue;
            if (!string.Equals(candidate.identifier, identifier, StringComparison.Ordinal)) continue;
            if (match != null && !ReferenceEquals(match, candidate))
            {
                grid = null;
                loss = BusTargetLoss.AmbiguousInventory;
                return false;
            }

            match = candidate;
        }

        if (match == null)
        {
            loss = BusTargetLoss.InventoryMissing;
            return false;
        }

        grid = match;
        loss = BusTargetLoss.None;
        return true;
    }

    /// <summary>Enumerates all currently alive inventories.</summary>
    internal IEnumerable<GameInventory> EnumerateLiveInventories()
    {
        EnsureSeeded();
        return EnumerateLiveCore();
    }

    /// <summary>Finds an item by unique id, searching the store only when no known item has it.</summary>
    internal bool TryFindItem(int uniqueId, out GameItem? item)
    {
        item = null;
        if (uniqueId == 0) return false;

        if (uniqueId < 0)
        {
            var fixture = FindNativeFixture(uniqueId);
            if (IsItemAlive(fixture))
            {
                item = fixture;
                return true;
            }

            return false;
        }

        // Without the discovery patches nothing reports restored items, so missing ones are searched for every frame.
        var frame = _frame();
        if (_itemScanFrame != frame && !GamePatchStatus.IsActive(GameFeature.BusTargetDiscovery)) Items.AllowRescan();
        _itemScanFrame = frame;
        return Items.TryFind(uniqueId, out item);
    }

    /// <summary>Gets whether an inventory is an inventory whose Unity node has not been destroyed.</summary>
    internal static bool IsAlive(GameInventory? grid) =>
        grid is PixelElement { handler: var handler } && handler != null;

    /// <summary>Gets whether an item still exists and has not been destroyed.</summary>
    internal static bool IsItemAlive(GameItem? item) =>
        item != null && item.unitCount > 0 &&
        (item is not GameItemElement element || (!element.IsDestroyed() && element.handler != null));

    private void RegisterDecodedItem(GameItem? item)
    {
        if (item == null) return;
        Items.Register(item);
        foreach (var grid in BusTargetResolver.OwnGrids(item)) RegisterInventory(grid);
    }

    private static IEnumerable<GameItem?> PlacedItems() =>
        PlayerStore.HasInstance ? StoredScans.Placed(PlayerStore.Instance) : Array.Empty<GameItem>();

    private static IEnumerable<GameItem?> StoreItems() =>
        EmporiumEntry.Instance is { } store ? StoredScans.Everything(store) : Array.Empty<GameItem>();

    private IEnumerable<GameItem?> InventoryOwners()
    {
        EnsureSeeded();
        foreach (var grid in EnumerateLiveCore())
            for (var owner = grid.GetParentItem(); owner != null; owner = owner.parentInventory?.GetParentItem())
                yield return owner;
    }

    private static GameItem? FindNativeFixture(int uniqueId)
    {
        var store = EmporiumEntry.Instance;
        if (store == null) return null;
        foreach (var slot in new[] { store.docInvElement, store.trashInvElement, store.cassettePlayerElement })
        {
            var child = slot?.childItem;
            if (child != null && child.GetUniqueID() == uniqueId) return child;
        }

        return null;
    }

    private void EnsureSeeded()
    {
        var renderer = RenderHandler.current;
        if (renderer == null) return;
        var patchActive = GamePatchStatus.IsActive(GameFeature.BusTargetDiscovery);
        if (patchActive && ReferenceEquals(_seededRenderer, renderer)) return;
        var frame = _frame();
        if (!patchActive && _canvasScanFrame == frame) return;

        _seededRenderer = renderer;
        _canvasScanFrame = frame;
        ScanRoot(renderer.windowRoot);
        ScanRoot(renderer.tempRoot);
        ScanRoot(renderer.overlayRoot);
    }

    private void ScanRoot(TreeNodeRender? root)
    {
        if (root == null) return;
        var nodes = root.GetComponentsInChildren<TreeNodeRender>(includeInactive: true);
        if (nodes == null) return;
        foreach (var node in nodes)
            if (node != null && node.element is GameInventory grid) RegisterInventory(grid);
    }

    private List<GameInventory> EnumerateLiveCore()
    {
        var result = new List<GameInventory>(_liveInventories.Count);
        var write = 0;
        for (var read = 0; read < _liveInventories.Count; read++)
        {
            var entry = _liveInventories[read];
            if (!entry.TryGetTarget(out var grid) || !IsAlive(grid)) continue;
            _liveInventories[write++] = entry;
            result.Add(grid!);
        }

        if (write < _liveInventories.Count) _liveInventories.RemoveRange(write, _liveInventories.Count - write);
        return result;
    }

    private void PruneDeadInventories() => _ = EnumerateLiveCore();

    private static string NewSessionToken() => Guid.NewGuid().ToString("N").Substring(0, 16);

    private sealed class SessionSlotEntry
    {
        internal SessionSlotEntry(long id) => Id = id;
        internal long Id { get; }
    }
}
