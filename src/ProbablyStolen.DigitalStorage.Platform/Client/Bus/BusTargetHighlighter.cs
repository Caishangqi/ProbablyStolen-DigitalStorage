using System;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Platform.Client.Highlight;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Bus;

/// <summary>
/// Shows where a hovered slot is linked, in the slot's color, through the native highlight nodes. An open target grid
/// is highlighted whole; a closed one is shown by the footprint of the nearest visible item that contains it. When
/// nothing on the way is visible, or the target is lost, only the tooltip tells the path.
/// </summary>
internal sealed class BusTargetHighlighter : IDisposable
{
    private readonly ImportBusWindow _owner;
    private readonly NativeHighlightView _view = new();
    private ImportBusSlotConfig? _shown;

    internal BusTargetHighlighter(ImportBusWindow owner) => _owner = owner ?? throw new ArgumentNullException(nameof(owner));

    /// <summary>Highlights a slot's target, or hides the highlight for an empty, unlinked or lost slot.</summary>
    internal void ShowSlot(ImportBusSlotConfig? slot)
    {
        if (ReferenceEquals(slot, _shown))
        {
            _view.RetryIncompleteHighlight();
            return;
        }

        _shown = slot;
        if (slot?.Target is not { } key || !_owner.Resolver.TryResolve(key, out var grid, out _) || grid == null)
        {
            _view.Hide();
            return;
        }

        var color = (Color)new Color32(slot.Color.R, slot.Color.G, slot.Color.B, 255);
        if (IsVisible(grid))
        {
            _view.ShowTinted(grid, color);
            return;
        }

        for (var item = grid.GetParentItem(); item != null; item = item.parentInventory?.GetParentItem())
        {
            if (item is not GameItemElement element || item.parentInventory == null || !IsVisible(item.parentInventory)) continue;
            _view.ShowTinted(element, color);
            return;
        }

        _view.Hide();
    }

    internal void Hide()
    {
        _shown = null;
        _view.Hide();
    }

    public void Dispose() => Hide();

    private static bool IsVisible(GameInventory grid) =>
        grid is PixelElement element && element.handler != null && element.handler.gameObject.activeInHierarchy;
}
