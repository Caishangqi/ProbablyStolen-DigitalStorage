using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Integration;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>
/// Tracks live <see cref="GameInventory"/> instances, recently decoded <see cref="GameItem"/> trees, and current-session
/// identities for anonymous ownerless inventories. Event callbacks register objects in O(1); when the discovery patch
/// group is inactive, a per-frame canvas scan provides a fallback.
/// </summary>
internal sealed class LiveInventoryRegistry
{
    private readonly Func<int> _frame;
    private readonly NativeInventorySources? _sources;
    private readonly List<WeakReference<GameInventory>> _liveInventories = new();
    private readonly ConditionalWeakTable<GameInventory, object> _seenInventories = new();
    private readonly Dictionary<int, WeakReference<GameItem>> _decodedItems = new();
    private readonly Dictionary<long, WeakReference<GameInventory>> _sessionSlots = new();
    private ConditionalWeakTable<GameInventory, SessionSlotEntry> _sessionEntries = new();
    private Dictionary<int, GameItem>? _shopItems;
    private int _shopItemsFrame = -1;
    private int _canvasScanFrame = -1;
    private RenderHandler? _seededRenderer;
    private long _nextRuntimeId;

    internal LiveInventoryRegistry(Func<int> frame, NativeInventorySources? sources = null)
    {
        _frame = frame ?? throw new ArgumentNullException(nameof(frame));
        _sources = sources;
        SessionToken = NewSessionToken();
    }

    internal bool SupportsInventory(GameInventory grid, bool allowSourceInventory) =>
        BusInventoryEligibility.IsSupportedInventory(grid, allowSourceInventory ? _sources : null);

    /// <summary>Gets the 16-hex token of the currently loaded game session.</summary>
    internal string SessionToken { get; private set; }

    /// <summary>Rotates the session token before a save loads or a new game starts, expiring prior session keys.</summary>
    internal void ResetSession()
    {
        SessionToken = NewSessionToken();
        _nextRuntimeId = 0;
        _sessionSlots.Clear();
        _sessionEntries = new ConditionalWeakTable<GameInventory, SessionSlotEntry>();
        _decodedItems.Clear();
        _shopItemsFrame = -1;
        _canvasScanFrame = -1;
        PruneDeadInventories();
    }

    /// <summary>Invalidates per-frame lookup caches after items move or topology changes.</summary>
    internal void Invalidate()
    {
        _shopItemsFrame = -1;
        _canvasScanFrame = -1;
    }

    /// <summary>Registers a newly constructed or observed inventory.</summary>
    internal void RegisterInventory(GameInventory? grid)
    {
        if (grid is not (GameGridInventory or GameSlotInventory)) return;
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
    internal int CountNamedOwnerless(string identifier, bool allowSourceInventory)
    {
        EnsureSeeded();
        var count = 0;
        foreach (var candidate in EnumerateLiveCore())
        {
            if (!SupportsInventory(candidate, allowSourceInventory)) continue;
            if (candidate.GetParentItem() != null) continue;
            if (string.Equals(candidate.identifier, identifier, StringComparison.Ordinal)) count++;
        }

        return count;
    }

    /// <summary>Resolves a named ownerless inventory, rejecting missing or ambiguous matches.</summary>
    internal bool TryResolveNamed(string? identifier, out GameInventory? grid, out BusTargetLoss loss,
        bool allowSourceInventory)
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
            if (!SupportsInventory(candidate, allowSourceInventory)) continue;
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

    /// <summary>Enumerates all currently alive <see cref="GameGridInventory"/> and <see cref="GameSlotInventory"/> objects.</summary>
    internal IEnumerable<GameInventory> EnumerateLiveInventories()
    {
        EnsureSeeded();
        return EnumerateLiveCore();
    }

    /// <summary>Finds a live item by unique id across the shop, <c>EmporiumEntry</c>, decoded trees and live inventories.</summary>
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

        if (ShopItems().TryGetValue(uniqueId, out var inShop) && IsItemAlive(inShop))
        {
            item = inShop;
            return true;
        }

        var fromStore = EmporiumEntry.Instance?.FindItemByUniqueID(uniqueId);
        if (IsItemAlive(fromStore) && fromStore!.GetUniqueID() == uniqueId)
        {
            item = fromStore;
            return true;
        }

        if (_decodedItems.TryGetValue(uniqueId, out var decodedWeak) &&
            decodedWeak.TryGetTarget(out var decoded) && IsItemAlive(decoded) && decoded.GetUniqueID() == uniqueId)
        {
            item = decoded;
            return true;
        }

        EnsureSeeded();
        foreach (var grid in EnumerateLiveCore())
        {
            for (var owner = grid.GetParentItem(); owner != null; owner = owner.parentInventory?.GetParentItem())
            {
                if (!IsItemAlive(owner) || owner.GetUniqueID() != uniqueId) continue;
                _decodedItems[uniqueId] = new WeakReference<GameItem>(owner);
                item = owner;
                return true;
            }
        }

        return false;
    }

    /// <summary>Gets whether an inventory is a supported grid or slot whose Unity node has not been destroyed.</summary>
    internal static bool IsAlive(GameInventory? grid) =>
        grid is (GameGridInventory or GameSlotInventory) and PixelElement { handler: var handler } && handler != null;

    /// <summary>Gets whether an item still exists and has not been destroyed.</summary>
    internal static bool IsItemAlive(GameItem? item) =>
        item != null && item.unitCount > 0 &&
        (item is not GameItemElement element || (!element.IsDestroyed() && element.handler != null));

    private void RegisterDecodedItem(GameItem? item)
    {
        if (item == null) return;
        var id = item.GetUniqueID();
        if (id > 0) _decodedItems[id] = new WeakReference<GameItem>(item);
        foreach (var grid in BusTargetResolver.OwnGrids(item)) RegisterInventory(grid);
    }

    private Dictionary<int, GameItem> ShopItems()
    {
        var frame = _frame();
        if (_shopItems != null && _shopItemsFrame == frame) return _shopItems;
        var items = new Dictionary<int, GameItem>();
        if (PlayerStore.HasInstance)
        {
            foreach (var item in PlayerStore.Instance.FindAllItem())
            {
                if (item == null || item.uniqueId <= 0 || items.ContainsKey(item.uniqueId)) continue;
                items.Add(item.uniqueId, item);
            }
        }

        _shopItems = items;
        _shopItemsFrame = frame;
        return items;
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
