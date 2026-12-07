using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Api.Storage;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Ports;
using ProbablyStolen.DigitalStorage.Platform.Identity;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

internal sealed class DirectWholeRootSink : IRootSink
{
    private readonly GameItem _root;
    private readonly GameGridInventory _destination;
    private readonly GameInventory? _source;
    private readonly GameItem? _mergeTarget;
    private readonly int _mergeUnits;
    private readonly GridShape? _mergeShape;
    private ItemKey? _mergeIdentity;
    private readonly bool _budgeted;
    private readonly int _units;
    private readonly GridShape? _shape;
    private readonly bool _direct;
    private readonly GridShape _original;
    private readonly string _identifier;
    private readonly int _nativeId;
    private readonly Func<bool, bool> _stillAuthorized;
    private readonly Func<GameItem, bool> _canMerge;
    private readonly Func<GameItem, bool> _acceptPlaced;
    private readonly Func<bool> _sameContents;
    private bool _attempted;
    private ItemKey? _sourceKey;
    private bool _hasCanonicalSourceKey;
    private Func<bool>? _pageLinked;
    private Func<bool>? _sourceAvailable;

    internal DirectWholeRootSink(GameItem root, int units, GameGridInventory destination, SlotMarker slot,
        Func<bool, bool> stillAuthorized, Func<GameItem, bool> canMerge, Func<GameItem, bool> acceptPlaced,
        bool budgeted, Func<bool> sameContents)
    {
        (_root, _units, _destination, _stillAuthorized, _canMerge) = (root, units, destination, stillAuthorized, canMerge);
        _source = root.parentInventory;
        _original = new GridShapeBuilder(root.modifiedShape).shape;
        (_identifier, _nativeId) = (root.identifier, root.uniqueId);
        (_acceptPlaced, _budgeted, _sameContents) = (acceptPlaced, budgeted, sameContents);
        _direct = ReferenceEquals(slot.inventory, destination) && ReferenceEquals(slot.item, root) &&
            InventoryRootSink.AcceptsWhole(slot.numTransfer, units) &&
            (slot.targetItem != null || DirectInventorySlot.PreservesTransform(_original, slot.itemGridShape));
        _mergeTarget = slot.targetItem;
        _mergeUnits = _mergeTarget?.unitCount ?? 0;
        if (_mergeTarget != null) _mergeShape = new GridShapeBuilder(_mergeTarget.modifiedShape).shape;
        _shape = slot.itemGridShape == null ? null : new GridShapeBuilder(slot.itemGridShape).shape;
    }

    internal DirectRootOutcome Outcome { get; private set; }

    internal bool TouchedSource { get; private set; }

    internal void BindSource(ItemKey key, bool canonical, Func<bool> pageLinked, Func<bool> sourceAvailable) =>
        (_sourceKey, _hasCanonicalSourceKey, _pageLinked, _sourceAvailable) = (key, canonical, pageLinked, sourceAvailable);

    internal bool Restored() => (Outcome != DirectRootOutcome.Uncertain || _hasCanonicalSourceKey) && AtSource();

    internal bool AtSource() => _source is { } page && _pageLinked?.Invoke() != false && Owns(page, _root) &&
        SameRoot() && SameShape(_original, _root.modifiedShape) && HasSourceKey() &&
        (_mergeTarget == null || IsMergeTargetCurrent() && (_mergeIdentity == null || _mergeIdentity.Equals(ReadMergeKey(_mergeTarget))));

    public TransferStep Accept(RootSnapshot root, Actionable mode, IActionSource source)
    {
        if (_attempted) return TransferStep.Rejected(StoreRejection.PhysicalLimit);
        if (mode == Actionable.Modulate) _attempted = true;
        if (!_direct || _source is not { } page || root.Units != _units ||
            !ReferenceEquals((root.Origin as INativeRootSource)?.Resolve(root), _root) ||
            !Owns(page, _root) || !GeneralHelper.IsItemEffectivelyOwned(_root) || !InventoryDropTarget.IsUsable(_destination, null) ||
            _root.unitCount != _units || !SameShape(_original, _root.modifiedShape) ||
            !NetworkStoreAdmission.HasValidParent(_root, _destination) ||
            (_mergeTarget == null ? _shape == null : _mergeUnits <= 0 || !Owns(_destination, _mergeTarget)))
            return TransferStep.Rejected(StoreRejection.PhysicalLimit);

        // The native grid search sorts the inventory and invokes callbacks, so preflight only reads the plan and ownership.
        if (mode == Actionable.Simulate) return TransferStep.Moved;
        var ready = IsReady(out var mergeKey);
        if (ready) _mergeIdentity = mergeKey;
        var authorized = ready && _stillAuthorized(false) && GeneralHelper.IsItemEffectivelyOwned(_root) &&
            _sourceAvailable?.Invoke() != false;
        if (!AtSource())
        {
            Outcome = DirectRootOutcome.Uncertain;
            return TransferStep.Unowned;
        }
        if (!authorized) return TransferStep.Rejected(StoreRejection.PhysicalLimit);

        Exception? error = null;
        var attemptedPlacement = false;
        Outcome = DirectRootOutcome.Uncertain;
        TouchedSource = true;
        try
        {
            if (NativeItemMove.Mutate(page, () => page.Expel(_root)) && IsDetached(page))
            {
                var slot = DirectInventorySlot.Find(_destination, _root, _units);
                if (Matches(slot) && IsReady(out var currentKey) && Equals(currentKey, mergeKey) &&
                    _stillAuthorized(true) && _sourceAvailable?.Invoke() != false && Matches(slot) &&
                    IsDetached(page) && SameRoot() && SameShape(_original, _root.modifiedShape) && HasSourceKey() &&
                    IsTargetCurrent() && NetworkStoreAdmission.HasValidParent(_root, _destination))
                {
                    attemptedPlacement = true;
                    slot!.TryAcceptOnce(_units);
                    if (ReachedTarget(mergeKey) && _acceptPlaced(_mergeTarget ?? _root) && ReachedTarget(mergeKey))
                    {
                        Outcome = DirectRootOutcome.Moved;
                        return TransferStep.Moved;
                    }
                }
            }
        }
        catch (Exception exception)
        {
            error = exception;
        }

        try
        {
            // A native add can change the negotiated value. Undo only an intact new placement in the planned slot.
            // A merged root is consumed and must never be reconstructed from the target stack.
            if (attemptedPlacement && _mergeTarget == null && ReachedTarget(null) && _root.MayRemove() &&
                _root.MaxNumRemove() >= _units && CanReturn(page) && ReachedTarget(null))
                NativeItemMove.Mutate(_destination, () => _destination.Expel(_root));
        }
        catch (Exception exception)
        {
            error ??= exception;
        }

        var recovery = ItemMove.Recover(NativeItemMove.ReturnTo(_root, page, _original,
            new NativeItemMove.Checks(approveReturn: () => _pageLinked?.Invoke() != false && _root.unitCount > 0)), error);
        NativeItemMove.Report(recovery, _root, "direct_extract");
        if (AtSource())
        {
            Outcome = DirectRootOutcome.Refused;
            return TransferStep.Rejected(StoreRejection.PhysicalLimit);
        }

        return TransferStep.Unowned;
    }

    private bool CanReturn(GameInventory page) => _pageLinked?.Invoke() != false && page is GameGridInventory grid &&
        grid.CheckShapePlacement(_root, _original, new List<GameItem>());

    private bool IsDetached(GameInventory page) => _root.parentInventory == null &&
        !page.childItems.Any(item => ReferenceEquals(item, _root));

    private bool SameRoot() => _root.unitCount == _units && _root.identifier == _identifier && _root.uniqueId == _nativeId &&
        (_root is not GameItemElement element || !element.IsDestroyed()) && _sameContents();

    private bool HasSourceKey() => _sourceKey == null || _sourceKey.Equals(StorageService.Identify(_root));

    private bool IsTargetCurrent() => InventoryDropTarget.IsUsable(_destination, null) && (_mergeTarget != null
        ? IsMergeTargetCurrent() && IsMergePredictable() && _mergeIdentity != null && _mergeIdentity.Equals(ReadMergeKey(_mergeTarget)) &&
            (!_budgeted || _mergeTarget.GetNegociatedValue() == _root.GetNegociatedValue())
        : _shape != null && !_destination.childItems.Any(item => item.modifiedShape.Intersects(_shape)));

    private bool IsMergeTargetCurrent() => _mergeTarget != null && Owns(_destination, _mergeTarget) &&
        _mergeTarget.unitCount == _mergeUnits && SameShape(_mergeShape, _mergeTarget.modifiedShape);

    private bool IsMergePredictable() => !_budgeted || _root.GetType() == typeof(GameItemElement) &&
        _mergeTarget!.GetType() == typeof(GameItemElement) && _root.onChangeAmountItemFunc == null &&
        _mergeTarget.onChangeAmountItemFunc == null && _mergeTarget.onSlotChangeAmountItemFunc == null &&
        _destination.onSlotChangeAmountItemFunc == null;

    private bool IsReady(out ItemKey? mergeKey)
    {
        mergeKey = null;
        if (_root.unitCount != _units || !InventoryDropTarget.IsUsable(_destination, null)) return false;
        if (_mergeTarget == null) return _shape != null;
        if (ReferenceEquals(_mergeTarget, _root) || !IsMergeTargetCurrent() || _mergeUnits <= 0 || _mergeUnits > int.MaxValue - _units ||
            !IsMergePredictable() || _root.uniqueId != 0 || !GeneralHelper.IsItemEffectivelyOwned(_mergeTarget) ||
            ItemPinHelper.IsPinned(_root) || ItemPinHelper.IsPinned(_mergeTarget) || !_root.MayStack(_mergeTarget) ||
            _mergeTarget.MaxNumAdd() < _units || !_canMerge(_mergeTarget)) return false;
        mergeKey = ReadMergeKey(_root);
        return mergeKey != null && mergeKey.Equals(ReadMergeKey(_mergeTarget));
    }

    private static ItemKey? ReadMergeKey(GameItem item)
    {
        var key = StorageService.Identify(item, out var failure);
        return failure == NativeItemIdentityFailure.None ? key : null;
    }

    private bool ReachedTarget(ItemKey? mergeKey) => _mergeTarget == null
        ? Owns(_destination, _root) && GeneralHelper.IsItemEffectivelyOwned(_root) && SameRoot() && SameShape(_shape, _root.modifiedShape)
        : _root.unitCount == 0 && _root.parentInventory == null && Owns(_destination, _mergeTarget) &&
            SameShape(_mergeShape, _mergeTarget.modifiedShape) && (long)_mergeTarget.unitCount - _mergeUnits == _units && mergeKey != null && mergeKey.Equals(ReadMergeKey(_mergeTarget));

    private bool Matches(SlotMarker? slot) => slot != null && ReferenceEquals(slot.item, _root) &&
        ReferenceEquals(slot.inventory, _destination) && ReferenceEquals(slot.targetItem, _mergeTarget) &&
        InventoryRootSink.AcceptsWhole(slot.numTransfer, _units) &&
        (_mergeTarget != null || SameShape(_shape, slot.itemGridShape));

    private static bool Owns(GameInventory inventory, GameItem item) => ReferenceEquals(item.parentInventory, inventory) &&
        inventory.childItems.Any(child => ReferenceEquals(child, item)) && NativeItemMove.IsSafe(item);

    private static bool SameShape(GridShape? left, GridShape? right)
    {
        if (left == null || right == null || left.minX != right.minX || left.minY != right.minY ||
            left.orientation != right.orientation || left.flipped != right.flipped ||
            left.width != right.width || left.height != right.height) return false;
        for (var y = 0; y < left.height; y++)
            for (var x = 0; x < left.width; x++)
                if (left.GetLocal(x, y) != right.GetLocal(x, y)) return false;
        return true;
    }
}
