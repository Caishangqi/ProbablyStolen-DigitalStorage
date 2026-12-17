using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Identity;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

internal enum OverflowOutcome { PendingFallback, Stored, StoppedUnsafe }

/// <summary>The native caller owns this detached remainder until a cell takes it. This source lives only in that call.</summary>
internal sealed class DetachedOverflowRoot : INativeRootSource
{
    private readonly int _units;
    private readonly int _uniqueId;
    private readonly string? _identifier;
    private readonly GridShape _original;
    private readonly Func<GameItem, ItemKey?> _identify;
    private readonly Func<bool>? _approvePlacement;
    private GameItem? _cell;
    private GameGridInventory? _target;
    private GridShape? _placedShape;
    private GridShape? _assignedShape;
    private bool _unsafe;
    private bool _identityUnreadable;

    internal DetachedOverflowRoot(GameItem item, Func<GameItem, ItemKey?> identify, Func<bool>? approvePlacement = null)
    {
        Item = item;
        _identify = identify;
        _approvePlacement = approvePlacement;
        _units = item.unitCount;
        _uniqueId = item.uniqueId;
        _identifier = item.identifier;
        _original = item.modifiedShape.Clone();
    }

    internal GameItem Item { get; }

    internal ItemKey? Key { get; private set; }

    internal Exception? Error { get; private set; }

    internal bool IsPlacementInventory(GameInventory inventory) => ReferenceEquals(inventory, _target);

    internal bool CanOffer => !_identityUnreadable && Key != null;

    internal static ItemKey? ReadIdentity(GameItem item) => NativeItemIdentityReader.Read(item).Identity;

    internal ItemKey? Identify() => _identityUnreadable ? null : Key ??= ReadVerifiedIdentity();

    internal static bool IsLive(GameItem? item) => item != null && item.unitCount > 0 &&
        !(item is GameItemElement element && element.IsDestroyed());

    public bool TryPeekFirst(out RootSnapshot root)
    {
        if (CanOffer && Observe() == OverflowOutcome.PendingFallback && CanOffer)
        {
            root = new RootSnapshot(0, 0, 0, CellPages.SizeOf(Item), Key!, _units, this);
            return true;
        }

        root = default;
        return false;
    }

    public IEnumerable<RootSnapshot> Snapshot()
    {
        if (TryPeekFirst(out var root)) yield return root;
    }

    public GameItem? Resolve(RootSnapshot root) =>
        ReferenceEquals(root.Origin, this) && Observe() == OverflowOutcome.PendingFallback ? Item : null;

    internal TransferStep Place(GameItem cell, GameGridInventory target, GridShape shape, Func<bool> canPlace)
    {
        if (Observe() != OverflowOutcome.PendingFallback) return TransferStep.Unowned;
        // The inventory hook runs after the native parent check but before list insertion. The item's own hook
        // runs after the parent is set and is covered by the post-placement checks.
        if (!CanOffer || target.onSlotAddItemFunc != null)
            return TransferStep.Rejected(StoreRejection.PhysicalLimit);
        _cell = cell;
        _target = target;
        try
        {
            var placeable = target.CheckShapePlacement(Item, shape, new List<GameItem>());
            if (Observe() != OverflowOutcome.PendingFallback) return TransferStep.Unowned;
            if (!placeable || !CanOffer || target.onSlotAddItemFunc != null)
                return TransferStep.Rejected(StoreRejection.PhysicalLimit);
            if (_approvePlacement != null)
            {
                var approved = _approvePlacement();
                if (Observe() != OverflowOutcome.PendingFallback) return TransferStep.Unowned;
                if (!approved || !CanOffer || target.onSlotAddItemFunc != null)
                    return TransferStep.Rejected(StoreRejection.PhysicalLimit);
            }

            if (!canPlace()) return TransferStep.Rejected(StoreRejection.PhysicalLimit);
            _cell = cell;
            _target = target;
            _placedShape = shape.Clone();
            using var quiet = StoredItemChangePipeline.Silence();
            Item.modifiedShape = _assignedShape = shape;
            NativeItemMove.Mutate(target, Item, () => target.UncheckedAccept(Item));
        }
        catch (Exception error)
        {
            Record(error);
        }

        return Observe() switch
        {
            OverflowOutcome.Stored => TransferStep.Moved,
            OverflowOutcome.PendingFallback => TransferStep.Rejected(StoreRejection.PhysicalLimit),
            _ => TransferStep.Unowned
        };
    }

    // A funded draft can leave the target through a callback. Refund only the exact surviving unit.
    internal bool IsExactDraft(ItemKey identity, GameInventory? owner) =>
        IsLive(Item) && Item.unitCount == _units && Item.uniqueId == _uniqueId && Item.identifier == _identifier &&
        ReferenceEquals(Item.parentInventory, owner) &&
        (owner == null || owner.childItems.Count(candidate => ReferenceEquals(candidate, Item)) == 1) &&
        (_target == null || ReferenceEquals(owner, _target) || !_target.childItems.Any(candidate => ReferenceEquals(candidate, Item))) &&
        identity.Equals(NativeItemIdentityReader.ReadFromSource(Item, owner, exact: true).Identity);

    internal void Record(Exception error) => Error ??= error;

    internal OverflowOutcome Observe()
    {
        if (_unsafe || !IsLive(Item) || Item.unitCount != _units || Item.uniqueId != _uniqueId || Item.identifier != _identifier)
            return Stop();

        var currentShape = Item.modifiedShape;
        if (currentShape == null) return Stop();
        var parent = Item.parentInventory;
        var inTarget = _target != null && _target.childItems.Any(candidate => ReferenceEquals(candidate, Item));
        if (parent != null || inTarget)
        {
            if (!inTarget || !ReferenceEquals(parent, _target) || _placedShape == null ||
                !ShapesEqual(currentShape, _placedShape) || !CanOffer || !Key!.Equals(ReadVerifiedIdentity()) || _cell == null ||
                !CellPages.Pages(_cell).Any(page => ReferenceEquals(page, _target))) return Stop();
            return OverflowOutcome.Stored;
        }

        // Only undo the placement shape we assigned. Never repair a shape changed by a callback.
        if (ReferenceEquals(currentShape, _assignedShape) && _placedShape != null && ShapesEqual(currentShape, _placedShape))
            Item.modifiedShape = currentShape = _original.Clone();
        if (!ShapesEqual(currentShape, _original)) return Stop();
        // On a failed identity read a still-detached root goes back to the native caller, but is no longer offered
        // to a cell. If it already has an owner, the branch above prevents returning it to vanilla.
        if (CanOffer && ReadVerifiedIdentity() is { } liveKey && !Key!.Equals(liveKey)) return Stop();

        _cell = null;
        _target = null;
        _placedShape = null;
        _assignedShape = null;
        return OverflowOutcome.PendingFallback;
    }

    private ItemKey? ReadVerifiedIdentity()
    {
        try
        {
            if (_identify(Item) is { } liveKey) return liveKey;
            Record(new InvalidOperationException("Native item identity could not be verified."));
        }
        catch (Exception error)
        {
            Record(error);
        }
        _identityUnreadable = true;
        return null;
    }

    private OverflowOutcome Stop()
    {
        _unsafe = true;
        return OverflowOutcome.StoppedUnsafe;
    }

    private static bool ShapesEqual(GridShape shape, GridShape original)
    {
        if (shape.width != original.width || shape.height != original.height || shape.minX != original.minX ||
            shape.minY != original.minY || shape.flipped != original.flipped || shape.orientation != original.orientation ||
            shape.GetOutsideBounds() != original.GetOutsideBounds()) return false;
        for (var y = 0; y < original.height; y++)
        {
            for (var x = 0; x < original.width; x++)
                if (shape.GetLocal(x, y) != original.GetLocal(x, y)) return false;
        }
        return true;
    }
}
