using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Integration;

namespace ProbablyStolen.DigitalStorage.Compat.AutomationCore;

/// <summary>Splits stacks from managed warehouses; every other inventory of the machines keeps the native rules.</summary>
internal sealed class AutomationInventoryRules : IInventoryTargetPolicy, IInventoryTransferPolicy
{
    private readonly Func<GameInventory, bool> _registered;
    private readonly Func<GameInventory, bool> _shared;
    private readonly Func<GameItem, GameItem> _create;
    private readonly HashSet<GameItem> _reserved = new();

    internal AutomationInventoryRules(Func<GameInventory, bool> registered, Func<GameInventory, bool> shared,
        Func<GameItem, GameItem> create) => (_registered, _shared, _create) = (registered, shared, create);

    public InventoryTargetDecision Classify(GameInventory inventory, InventoryUse use) =>
        use != InventoryUse.BusExport && _registered(inventory) ? InventoryTargetDecision.Managed : InventoryTargetDecision.Native;

    public InventoryTransferMode GetTransfer(GameItem root, bool automated)
    {
        if (root.parentInventory is not { } grid || !_registered(grid) || _reserved.Contains(root) || automated && IsHeld(root))
            return InventoryTransferMode.Refused;
        return root.unitCount <= 1 || IsNativeStack(root, grid) ? InventoryTransferMode.Whole : InventoryTransferMode.Singles;
    }

    public IDisposable? Reserve(GameItem root) =>
        root.parentInventory is { } grid && _reserved.Add(root) ? new Reservation(_reserved, root, grid) : null;

    public GameItem? CreateUnit(GameItem root) =>
        root.unitCount > 1 && root.parentInventory is { } grid && _registered(grid) ? _create(root) : null;

    // Shared warehouses never merge items with stacking rules of their own, so such a stack is the game's and can leave
    // storage whole. The hydroponic stores do merge them, past the native limit.
    private bool IsNativeStack(GameItem root, GameInventory grid) =>
        (root.mayStackItemFunc != null || root.maxSlotAmountItemFunc != null) && _shared(grid);

    private static bool IsHeld(GameItem root) =>
        ItemMouseDragHandler.current is { IsDraggingItem: true } drag && ReferenceEquals(drag.GetCurrentItem(), root) ||
        ItemMultiSelectHandler.current?.IsGroupDraggingItem(root) == true;

    private sealed class Reservation : IDisposable
    {
        private readonly HashSet<GameItem> _reserved;
        private readonly GameItem _root;
        private readonly GameInventory _grid;
        private readonly int _units;

        internal Reservation(HashSet<GameItem> reserved, GameItem root, GameInventory grid) =>
            (_reserved, _root, _grid, _units) = (reserved, root, grid, root.unitCount);

        // The transfer lowers the count directly. The machines refresh their ingredient, capacity and tooltip caches from
        // the callbacks a native split raises, so raise them once when the transfer is over.
        public void Dispose()
        {
            _reserved.Remove(_root);
            if (_root.unitCount == _units || !ReferenceEquals(_root.parentInventory, _grid)) return;
            var slot = _grid.GetIncompleteItemInventorySlot(_root);
            _root.onChangeAmountItemFunc?.Invoke(_root);
            _root.onSlotChangeAmountItemFunc?.Invoke(_root, _grid, slot);
            _grid.onSlotChangeAmountItemFunc?.Invoke(_root, _grid, slot);
        }
    }
}
