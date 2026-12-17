using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// Native steps for <see cref="ItemMove"/>. Source return checks the original placement before bypassing locks.
/// </summary>
internal sealed class NativeItemMove : IItemMovePort
{
    private readonly GameItem _item;
    private readonly GameInventory? _source;
    private readonly GridShape _originalShape;
    private readonly GameInventory? _target;
    private readonly GridShape? _targetShape;
    private readonly Func<GridShape?>? _checkedPlacement;
    private readonly Checks _checks;
    private readonly Func<GridShape?>? _checkedReturnPlacement;
    private GridShape? _checkedShape;

    private NativeItemMove(GameItem item, GameInventory? source, GridShape originalShape, GameInventory? target,
        GridShape? targetShape, Func<GridShape?>? checkedPlacement = null, Func<GridShape?>? checkedReturnPlacement = null,
        Checks checks = default)
    {
        _item = item ?? throw new ArgumentNullException(nameof(item));
        _source = source;
        _originalShape = originalShape;
        _target = target;
        _targetShape = targetShape;
        _checkedPlacement = checkedPlacement;
        _checks = checks;
        _checkedReturnPlacement = checkedReturnPlacement;
    }

    /// <summary>A move of an item from its current inventory into a target at a planned shape.</summary>
    internal static NativeItemMove Into(GameItem item, GameInventory target, GridShape targetShape, Checks checks = default) =>
        new(item, item.parentInventory, item.modifiedShape, target, targetShape, checks: checks);

    internal static NativeItemMove IntoCheckedSlot(GameItem item, GameSlotInventory target,
        Func<GridShape?> checkedPlacement, Func<GridShape?> checkedReturnPlacement) =>
        new(item, item.parentInventory, item.modifiedShape, target, null, checkedPlacement, checkedReturnPlacement);

    /// <summary>Recovery for an item that left <paramref name="source"/> at <paramref name="originalShape"/>.</summary>
    internal static NativeItemMove ReturnTo(GameItem item, GameInventory? source, GridShape originalShape, Checks checks = default) =>
        new(item, source, originalShape, null, null, checks: checks);

    // Callbacks of this mod's own moves can change the moved item; the move confirms that root itself.
    public bool Detach()
    {
        using var quiet = StoredItemChangePipeline.Silence();
        try { return Mutate(_source, _item, () => _source == null || _source.Expel(_item)); }
        finally { _checks.ObserveDetach?.Invoke(); }
    }

    public bool CanAttach() => _item.parentInventory == null && (_checks.ApproveAttach?.Invoke() ?? true) &&
        (_checkedPlacement == null || (_checkedShape = _checkedPlacement()) != null) && _item.parentInventory == null &&
        (_target == null || NetworkStoreAdmission.HasValidParent(_item, _target));

    public void Attach()
    {
        if (_target == null || _item.parentInventory != null || (_checkedShape ?? _targetShape) is not { } shape) return;
        using var quiet = StoredItemChangePipeline.Silence();
        _item.modifiedShape = shape;
        Mutate(_target, _item, () => _target.UncheckedAccept(_item));
    }

    public bool IsAtTarget() => _target != null && IsOwnedBy(_item, _target);

    public bool IsSafe() => IsSafe(_item);

    internal static bool IsSafe(GameItem item) => item.unitCount <= 0 ||
        (!(item is GameItemElement element) || !element.IsDestroyed()) &&
        item.parentInventory != null && IsOwnedBy(item, item.parentInventory);

    private static bool IsOwnedBy(GameItem item, GameInventory inventory) =>
        (!(item is GameItemElement element) || !element.IsDestroyed()) &&
        item.parentInventory == inventory && inventory.childItems.Contains(item);

    public void ReturnToSource()
    {
        if (_source == null || _item.parentInventory != null || _item is GameItemElement element && element.IsDestroyed()) return;
        var shape = _originalShape;
        if (_checkedReturnPlacement != null)
        {
            if (_checkedReturnPlacement() is not { } accepted) return;
            shape = accepted;
        }
        else if (_source is GameGridInventory grid)
        {
            if (!grid.CheckShapePlacement(_item, _originalShape, new List<GameItem>())) return;
        }
        else if (_source is GameSlotInventory slot)
        {
            if (slot.childItem != null) return;
        }
        else return;
        if (_checks.ApproveReturn?.Invoke() == false || _item.parentInventory != null ||
            !NetworkStoreAdmission.HasValidParent(_item, _source)) return;
        using var quiet = StoredItemChangePipeline.Silence();
        _item.modifiedShape = shape;
        Mutate(_source, _item, () => _source.UncheckedAccept(_item));
    }

    internal readonly struct Checks
    {
        internal Checks(Func<bool>? beforeDetach = null, Action? observeDetach = null,
            Func<bool>? approveAttach = null, Func<bool>? approveReturn = null) =>
            (BeforeDetach, ObserveDetach, ApproveAttach, ApproveReturn) = (beforeDetach, observeDetach, approveAttach, approveReturn);

        internal Func<bool>? BeforeDetach { get; }
        internal Action? ObserveDetach { get; }
        internal Func<bool>? ApproveAttach { get; }
        internal Func<bool>? ApproveReturn { get; }
    }

    private static readonly List<(GameItem Cell, GameItem Item)> Moving = new();

    /// <summary>
    /// Gets whether one of this mod's own native moves is taking <paramref name="item"/> off or onto a page of
    /// <paramref name="cell"/>. The operation updates the cell's view for that item itself. Callbacks raised meanwhile
    /// for any other item or cell are outside changes, made by code that the move's native callbacks ran.
    /// </summary>
    internal static bool IsMoving(GameItem cell, GameItem item)
    {
        foreach (var move in Moving)
            if (ReferenceEquals(move.Cell, cell) && ReferenceEquals(move.Item, item)) return true;
        return false;
    }

    internal static bool Mutate(GameInventory? inventory, GameItem item, Func<bool> move)
    {
        var cell = CellPages.OwnerOfPage(inventory);
        if (cell == null) return move();
        Moving.Add((cell, item));
        try { return move(); }
        catch (Exception)
        {
            // An item callback can throw after the native list changed but before the page's End callback runs.
            CellPages.QueueInventoryChange(cell);
            throw;
        }
        finally { Moving.RemoveAt(Moving.Count - 1); }
    }

    /// <summary>Logs a move that did not end cleanly; identifiers and counts only.</summary>
    internal static void Report(ItemMoveResult result, GameItem item, string operation, TransferOperation? aggregate = null)
    {
        if (result.Error == null && result.Outcome is ItemMoveOutcome.Moved or ItemMoveOutcome.Unchanged
                or ItemMoveOutcome.Returned or ItemMoveOutcome.AlreadySafe)
        {
            return;
        }

        if (aggregate != null)
        {
            if (result.Error != null) aggregate.Record(result.Error);
            if (result.Outcome == ItemMoveOutcome.Unowned) aggregate.RecordUnowned();
            return;
        }

        var message = $"{operation} item={item.identifier} units={item.unitCount} " +
            $"outcome={result.Outcome} error={result.Error?.GetType().Name ?? "none"}";
        PlatformLogs.Current?.Transfer.Write(result.Outcome == ItemMoveOutcome.Unowned ? LogVerbosity.Error : LogVerbosity.Warning,
            "native_move_failed", message);
    }
}
