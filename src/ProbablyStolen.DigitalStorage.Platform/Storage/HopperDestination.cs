using System;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>Uses native stacking and slot search after releasing the locked cell root. Any remainder goes home.</summary>
internal sealed class HopperDestination : IRootSink
{
    private const int MaxPlacementsPerStack = 4;
    private const int MaxContainerDepth = 16;
    private const int MaxContainerVisits = 32;
    [ThreadStatic] private static HopperDestination? _search;
    private GameItem? _searchItem;
    private int _visits;
    private readonly GameInventory _target;
    private readonly GameItem _machine;
    private readonly Func<bool> _route;
    private readonly long _limit;

    internal HopperDestination(GameItem machine, GameInventory target, Func<bool> route, long limit) =>
        (_machine, _target, _route, _limit) = (machine, target, route, limit);

    public TransferStep Accept(RootSnapshot root, Actionable mode, IActionSource source)
    {
        if (_target.IsInsertLocked() || !_route()) return TransferStep.Rejected(StoreRejection.PhysicalLimit);
        if (mode == Actionable.Simulate) return TransferStep.Moved;
        var item = (root.Origin as INativeRootSource)?.Resolve(root);
        if (item?.parentInventory is not { } page || item.unitCount != root.Units) return TransferStep.Unowned;
        var original = item.modifiedShape;
        var moved = 0;
        GameInventory? placedIn = null;
        Exception? error = null;
        ItemMoveResult recovery;
        try
        {
            using var quiet = StoredItemChanges.Silence();
            if (NativeItemMove.Mutate(page, () => page.Expel(item)))
            {
                for (var attempt = 0; attempt < MaxPlacementsPerStack && moved < _limit &&
                    item.parentInventory == null && item.unitCount > 0 && _route() && !_target.IsInsertLocked(); attempt++)
                {
                    var slot = FindSlot(item);
                    if (slot == null || slot.numTransfer <= 0 || !IsReachable(slot.inventory) ||
                        !ReferenceEquals(slot.item, item) || !_route() || _target.IsInsertLocked()) break;
                    var units = (int)Math.Min(_limit - moved, slot.numTransfer);
                    var taken = slot.targetItem == null && units < item.unitCount
                        ? PlacePartialStack(item, root, slot, units) : slot.TryAcceptOnce(units);
                    if (taken <= 0) break;
                    placedIn = slot.inventory;
                    moved += taken;
                }
            }
        }
        catch (Exception failure) { error = failure; }
        finally
        {
            recovery = ItemMove.Recover(NativeItemMove.ReturnTo(item, page, original), error);
            NativeItemMove.Report(recovery, item, "hopper_export");
        }
        if (recovery.Error != null || !NativeItemMove.IsSafe(item)) return TransferStep.Unowned;
        if (moved == root.Units && (item.unitCount == 0 || ReferenceEquals(item.parentInventory, placedIn))) return TransferStep.Moved;
        if (!ReferenceEquals(item.parentInventory, page) || item.unitCount != root.Units - moved) return TransferStep.Unowned;
        return moved > 0 ? TransferStep.Returned : TransferStep.Rejected(StoreRejection.PhysicalLimit);
    }

    // Native searches may select a slot in a container inside the outlet's inventory.
    private bool IsReachable(GameInventory? destination, int maxDepth = MaxContainerDepth)
    {
        var inventory = destination;
        for (var depth = 0; inventory != null && depth <= maxDepth; depth++)
        {
            if (inventory.IsInsertLocked()) return false;
            if (ReferenceEquals(inventory, _target)) return true;
            var owner = inventory.GetParentItem();
            if (owner == null || ReferenceEquals(owner, _machine)) return false;
            inventory = owner.parentInventory;
        }
        return false;
    }

    private SlotMarker? FindSlot(GameItem item)
    {
        var previous = _search;
        _search = this;
        _searchItem = item;
        _visits = 0;
        try { return _target.TryFindOneValidInventorySlot(item); }
        finally
        {
            _searchItem = null;
            _search = previous;
        }
    }

    internal static bool CanSearchContainer(GameItem container, GameItem moving)
    {
        var search = _search;
        return search == null || !ReferenceEquals(search._searchItem, moving) ||
            search._visits++ < MaxContainerVisits && !ReferenceEquals(container, search._machine) &&
            search.IsReachable(container.parentInventory, MaxContainerDepth - 1);
    }

    // Vanilla splits create a fresh item from its factory. Keep the source's tags and only release a
    // split with the same storage identity. A refusal restores the original stack before it goes home.
    private int PlacePartialStack(GameItem item, RootSnapshot root, SlotMarker slot, int units)
    {
        var originalCount = item.unitCount;
        GameItem? part = null;
        try
        {
            part = item.GetSplitItem(units);
            part.name = item.name;
            part.shortDescription = item.shortDescription;
            part.flavorText = item.flavorText;
            part.unitBaseValue = item.unitBaseValue;
            part.unitValue = item.unitValue;
            part.lateUnitValue = item.lateUnitValue;
            part.backupUnitValue = item.backupUnitValue;
            part.state = item.state.Clone();
            part.modifiedState = item.modifiedState.Clone();
            if (!root.Key.Equals(StorageService.Identify(part))) return 0;
            var placement = slot.inventory.TryInventorySlot(part, units, slot.itemGridShape, part.modifiedState);
            if (placement == null || placement.numTransfer < units || placement.targetItem != null ||
                !ReferenceEquals(placement.inventory, slot.inventory) || !IsReachable(placement.inventory) || !_route()) return 0;
            return placement.TryAcceptOnce(units);
        }
        finally
        {
            if (part?.parentInventory == null)
            {
                item.SetUnitCount(originalCount);
                part?.Destroy();
            }
        }
    }
}
