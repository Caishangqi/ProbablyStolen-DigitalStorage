using System;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>Uses native stacking and slot search after releasing the locked cell root. Any remainder goes home.</summary>
internal sealed class HopperDestination : IRootSink
{
    private readonly GameInventory _target;
    private readonly GameItem _machine;
    private readonly Func<bool> _route;
    private readonly long _limit;
    private readonly TransferOperation? _operation;

    internal HopperDestination(GameItem machine, GameInventory target, Func<bool> route, long limit, TransferOperation? operation) =>
        (_machine, _target, _route, _limit, _operation) = (machine, target, route, limit, operation);

    public TransferStep Accept(RootSnapshot root, Actionable mode, IActionSource source)
    {
        if (_target.IsInsertLocked() || !_route()) return TransferStep.Rejected(StoreRejection.PhysicalLimit);
        if (mode == Actionable.Simulate) return TransferStep.Moved;
        var item = (root.Origin as INativeRootSource)?.Resolve(root);
        if (item?.parentInventory is not { } page || !Owns(page, item) || item.unitCount != root.Units) return Unowned();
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
                while (moved < _limit && item.parentInventory == null && item.unitCount > 0 && _route() && !_target.IsInsertLocked())
                {
                    var slot = _target.TryFindOneValidInventorySlot(item);
                    if (slot == null || slot.numTransfer <= 0 || !IsReachable(slot.inventory) ||
                        !ReferenceEquals(slot.item, item) || !_route() || _target.IsInsertLocked()) break;
                    var units = (int)Math.Min(_limit - moved, slot.numTransfer);
                    var merge = slot.targetItem;
                    var before = item.unitCount;
                    var targetUnits = merge?.unitCount ?? 0;
                    if (merge != null && (!Owns(slot.inventory, merge) || ReferenceEquals(item, merge) || targetUnits <= 0))
                        throw new InvalidOperationException("Hopper merge target changed before placement.");
                    var taken = slot.targetItem == null && units < item.unitCount
                        ? PlacePartialStack(item, root, slot, units) : slot.TryAcceptOnce(units);
                    if (taken < 0 || taken > units || (merge != null &&
                        (!Owns(slot.inventory, merge) || (long)merge.unitCount - targetUnits != taken ||
                         before - item.unitCount != taken)))
                        throw new InvalidOperationException("Hopper placement counts disagree with inventory contents.");
                    if (merge == null && taken > 0 && before == units &&
                        (!Owns(slot.inventory, item) || item.unitCount != taken))
                        throw new InvalidOperationException("Hopper stack changed during placement.");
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
            NativeItemMove.Report(recovery, item, "hopper_export", _operation);
        }
        if (recovery.Error != null || recovery.Outcome == ItemMoveOutcome.Unowned || !NativeItemMove.IsSafe(item)) return Unowned();
        if (moved == root.Units)
            return !page.childItems.Contains(item) && (item.unitCount == 0 && item.parentInventory == null ||
                placedIn != null && Owns(placedIn, item) && root.Key.Equals(StorageService.Identify(item)))
                ? TransferStep.Moved : Unowned();
        if (!Owns(page, item) || item.unitCount != root.Units - moved ||
            item.modifiedShape.minX != original.minX || item.modifiedShape.minY != original.minY ||
            !root.Size.Equals(CellPages.SizeOf(item)) || !root.Key.Equals(StorageService.Identify(item))) return Unowned();
        return moved > 0 ? TransferStep.Returned : TransferStep.Rejected(StoreRejection.PhysicalLimit);
    }

    private static bool Owns(GameInventory inventory, GameItem item) =>
        ReferenceEquals(inventory, item.parentInventory) && inventory.childItems.Contains(item) && NativeItemMove.IsSafe(item);

    private TransferStep Unowned()
    {
        _operation?.RecordUnowned();
        return TransferStep.Unowned;
    }

    // Native searches may select a slot in a container inside the outlet's inventory.
    private bool IsReachable(GameInventory? destination)
    {
        for (var inventory = destination; inventory != null;)
        {
            if (inventory.IsInsertLocked()) return false;
            if (ReferenceEquals(inventory, _target)) return true;
            var owner = inventory.GetParentItem();
            if (owner == null || ReferenceEquals(owner, _machine)) return false;
            inventory = owner.parentInventory;
        }
        return false;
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
            var taken = placement.TryAcceptOnce(units);
            if (taken != 0 && (taken != units || !Owns(placement.inventory, part) || part.unitCount != taken ||
                item.unitCount != originalCount - taken || !root.Key.Equals(StorageService.Identify(part))) ||
                taken == 0 && part.parentInventory != null)
                throw new InvalidOperationException("Hopper split placement could not be accounted for.");
            return taken;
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
