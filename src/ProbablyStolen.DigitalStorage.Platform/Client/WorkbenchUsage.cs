using System;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>Owns the usage previews of this composition's workbench slots.</summary>
internal sealed class WorkbenchUsage
{
    private readonly Func<GameItem, CellStatusSnapshot> _read;
    private readonly ConditionalWeakTable<GameSlotInventory, Slot> _slots = new();

    internal WorkbenchUsage(Func<GameItem, CellStatusSnapshot> read) => _read = read;

    internal Slot Register(GameSlotInventory inventory, GameItem workbench, PixelWindow window,
        Func<bool> isVisible, Action refreshSummary)
    {
        var slot = new Slot(inventory, workbench, window, isVisible, refreshSummary, _read);
        _slots.Add(inventory, slot);
        return slot;
    }

    internal void Detach()
    {
        foreach (var entry in _slots) entry.Value.Detach(redrawVisible: true);
    }

    internal CellStatusSnapshot? Find(GameItem cell) => FindSlot(cell)?.Get(cell);

    internal void RefreshSummary(GameItem cell) => FindSlot(cell)?.RefreshSummary();

    internal void InvalidateContents(GameItem cell)
    {
        if (FindSlot(cell) is not { } slot) return;
        slot.Invalidate();
    }

    private Slot? FindSlot(GameItem cell) =>
        cell.parentInventory is GameSlotInventory inventory && ReferenceEquals(inventory.childItem, cell) &&
        _slots.TryGetValue(inventory, out var slot) && !slot.IsDetached ? slot : null;

    internal sealed class Slot
    {
        private readonly GameSlotInventory _inventory;
        private readonly GameItem _workbench;
        private readonly PixelWindow _window;
        private readonly Func<bool> _isVisible;
        private readonly Action _refreshSummary;
        private readonly Func<GameItem, CellStatusSnapshot> _read;
        private GameItem? _cell;
        private CellStatusSnapshot? _usage;
        private int _revision;

        internal Slot(GameSlotInventory inventory, GameItem workbench, PixelWindow window, Func<bool> isVisible,
            Action refreshSummary, Func<GameItem, CellStatusSnapshot> read)
        {
            _inventory = inventory;
            _workbench = workbench;
            _window = window;
            _isVisible = isVisible;
            _refreshSummary = refreshSummary;
            _read = read;
        }

        internal bool IsDetached { get; private set; }

        internal void RefreshSummary() => _refreshSummary();

        internal void Invalidate()
        {
            _cell = null;
            _usage = default;
            _revision++;
        }

        internal void Detach(bool redrawVisible = false)
        {
            if (IsDetached) return;
            var redraw = redrawVisible && VisibleCell != null;
            IsDetached = true;
            Invalidate();
            // A live stop can leave the native window open after the preview is detached.
            if (redraw) _refreshSummary();
        }

        private GameItem? VisibleCell
        {
            get
            {
                if (IsDetached || !_isVisible() || !ReferenceEquals(_workbench.contentWindow, _window)) return null;
                // Machinery inventories are linked to the panel row, which is attached to the window.
                if (_inventory.parent is not MachineryPanelRow row || !ReferenceEquals(_window.childElement, row) ||
                    !ReferenceEquals(row.parent, _window)) return null;
                return _inventory.childItem is { } cell && ReferenceEquals(cell.parentInventory, _inventory) ? cell : null;
            }
        }

        internal CellStatusSnapshot? Get(GameItem cell)
        {
            if (SaveManager.IsDecoding || !ReferenceEquals(VisibleCell, cell)) return null;
            return _read(cell);
        }

        internal bool Refresh()
        {
            var cell = VisibleCell;
            if (cell == null || SaveManager.IsDecoding)
            {
                if (_cell == null) return false;
                Invalidate();
                return true;
            }
            var revision = _revision;
            var usage = _read(cell);
            if (ReferenceEquals(_cell, cell) && ReferenceEquals(_usage, usage)) return false;
            if (_revision != revision || SaveManager.IsDecoding || !ReferenceEquals(VisibleCell, cell)) return false;
            _cell = cell;
            _usage = usage;
            return true;
        }

    }
}
