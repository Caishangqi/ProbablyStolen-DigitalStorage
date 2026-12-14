using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>
/// Routes drops on the terminal icon to network storage and previews storage and module installation.
/// </summary>
public static class TerminalItemDropRouter
{
    private static GameItem? _paintedSource;
    private static GameItem? _paintedTerminal;
    private static bool _paintedAccepted;
    private static GameItem? _groupPainted;
    private static bool _groupHintVisible;
    private static float _nextGroupPreview;
    private static RenderHandler.BackgroundColor? _groupColor;
    [ThreadStatic] private static int _groupDropDepth;

    internal static bool IsGroupDropInProgress => _groupDropDepth > 0;

    /// <summary>Checks native automatic placement while dragging over a device icon.</summary>
    public static bool MayInsertIntoItem(GameItem item) =>
        TerminalItemDrop.Find(item) == null && GeneralHelper.MayPlayerInsertInto(item);

    /// <summary>Called before <c>ItemMouseDragHandler.EndDrag</c>; returns the pending store, or null.</summary>
    public static object? BeginSingleDrop(ItemMouseDragHandler drag, bool cancelled)
    {
        try
        {
            ClearPaint();
            if (cancelled || drag == null || !drag.IsDraggingItem) return null;
            var source = drag.GetCurrentItem();
            if (source == null) return null;
            var target = source is GameItemElement element && TerminalItemDrop.IsModule(source)
                ? NativeTerminalDragAccess.ResolveModuleRelease(drag, element)
                : NativeTerminalDragAccess.GetDropItem(drag);
            var drop = TerminalItemDrop.Find(target);
            if (drop == null || !drop.NeedsFallback(source)) return null;
            var amount = NativeTerminalDragAccess.GetAmount(drag);
            return amount > 0 ? new PendingDrop(drop, new[] { new PendingItem(source, amount) }) : null;
        }
        catch (Exception error)
        {
            Report("single drop check", error);
            return null;
        }
    }

    /// <summary>Called before <c>ItemMultiSelectHandler.EndGroupDrag</c>; opens release-only capacity gating and captures fallbacks.</summary>
    public static object? BeginGroupDrop(ItemMultiSelectHandler group)
    {
        if (group == null || !group.IsGroupDragging) return null;
        var scope = new GroupDropScope();
        try
        {
            // The same raycast the native group drop makes first, in the same frame.
            var drop = TerminalItemDrop.Find(RenderHandler.RaycastElement<GameItem>(Input.mousePosition));
            if (drop == null) return scope;
            var items = NativeTerminalDragAccess.GetGroupItems(group);
            var pending = new List<PendingItem>();
            foreach (var item in items)
            {
                if (ReferenceEquals(item, drop.Terminal)) return scope;
                // The native group drop skips these items before trying any step.
                if (item.IsDestroyed() || item.parentInventory == null || !item.MayRemove() || item.MaxNumRemove() < 1) continue;
                if (drop.NeedsFallback(item)) pending.Add(new PendingItem(item, item.unitCount));
            }

            scope.PendingState = pending.Count == 0 ? null : new PendingDrop(drop, pending);
            return scope;
        }
        catch (Exception error)
        {
            Report("group drop check", error);
            return scope;
        }
    }

    /// <summary>Completes pending fallbacks and closes only the group release scope that owns this state.</summary>
    public static void CompleteDrop(object? pending)
    {
        if (pending is GroupDropScope groupScope)
        {
            try
            {
                CompletePendingDrop(groupScope.PendingState as PendingDrop);
            }
            finally
            {
                groupScope.Dispose();
            }
            return;
        }

        CompletePendingDrop(pending as PendingDrop);
    }

    internal sealed class GroupDropScope : IDisposable
    {
        private bool _disposed;
        internal object? PendingState { get; set; }

        internal GroupDropScope() => _groupDropDepth++;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _groupDropDepth--;
        }
    }

    private static void CompletePendingDrop(PendingDrop? drop)
    {
        if (drop == null) return;
        RichText? firstRefusal = null;
        foreach (var item in drop.Items)
        {
            try
            {
                if (!item.StillInPlace()) continue;
                var refusal = drop.Drop.StoreFallback(item.Item, item.Amount);
                if (firstRefusal == null && refusal != null) firstRefusal = drop.Drop.HoverHint(item.Item, refusal);
            }
            catch (Exception error)
            {
                Report("drop fallback", error);
            }
        }

        if (firstRefusal == null) return;
        try
        {
            TerminalDropNotice.Show(firstRefusal);
        }
        catch (Exception error)
        {
            Report("drop refusal notice", error);
        }
    }

    internal static bool ShouldPaintGroupStoreFeedback(bool nativeAction, bool storageCandidate) =>
        !nativeAction && storageCandidate;

    /// <summary>
    /// Called after <c>ItemMouseDragHandler.Drag</c>. Over a terminal where the drop would store, shows the store
    /// tooltip and, for an item whose own use the native hover rejected, the matching slot colour.
    /// </summary>
    public static void AfterSingleHover(ItemMouseDragHandler drag)
    {
        try
        {
            var terminal = NativeTerminalDragAccess.GetDropItem(drag);
            var drop = TerminalItemDrop.Find(terminal);
            var source = drag.GetCurrentItem();
            if (!drag.IsDraggingItem || source == null)
            {
                ClearPaint();
                return;
            }

            if (drop == null || !drop.EndsInStore(source))
            {
                ClearPaint();
                var workbench = ModuleChangeTooltipPresenter.PreviewInstallation(source, NativeTerminalDragAccess.GetDropInventory(drag));
                if (workbench is { } preview)
                {
                    ShowSingleHint(drag, source, preview);
                    return;
                }
                var inventory = NativeTerminalDragAccess.GetValidDropInventory(drag, source);
                var ownerDrop = TerminalItemDrop.Find(inventory?.GetParentItem());
                if (ownerDrop != null && NativeMachinePage.TryFindBay(ownerDrop.Terminal, out var bay) && ReferenceEquals(bay, inventory))
                    ShowSingleHint(drag, source, ownerDrop.ModuleInstallHint());
                return;
            }

            var amount = NativeTerminalDragAccess.GetAmount(drag);
            var refusal = drop.Refusal(source, amount);
            if (drop.NeedsFallback(source) || refusal != null)
            {
                var accepted = refusal == null;
                if (!ReferenceEquals(_paintedSource, source) || !ReferenceEquals(_paintedTerminal, terminal) ||
                    _paintedAccepted != accepted)
                {
                    NativeTerminalDragAccess.Highlight(drag, terminal!.GetIncompleteSlotInInventory(),
                        accepted ? RenderHandler.BackgroundColor.Green : RenderHandler.BackgroundColor.Red);
                    _paintedSource = source;
                    _paintedTerminal = terminal;
                    _paintedAccepted = accepted;
                }
            }

            ShowSingleHint(drag, source, drop.HoverHint(source, refusal));
        }
        catch (Exception error)
        {
            Report("single hover", error);
        }
    }

    /// <summary>
    /// Called after <c>ItemMultiSelectHandler.UpdateDropTarget</c>. Native insertion, stacking, or use stays green;
    /// blue marks a storage-only candidate whose capacity will be checked on release.
    /// </summary>
    public static void AfterGroupHover(ItemMultiSelectHandler group)
    {
        try
        {
            var target = NativeTerminalDragAccess.GetGroupHoverItem(group);
            var changed = !ReferenceEquals(_groupPainted, target);
            if (changed) ClearGroupHover();
            var drop = TerminalItemDrop.Find(target);
            if (drop == null || !changed && Time.unscaledTime < _nextGroupPreview) return;

            _groupPainted = target;
            _nextGroupPreview = Time.unscaledTime + 0.15f;
            var items = NativeTerminalDragAccess.GetGroupItems(group);
            var candidates = items.Where(drop.EndsInStore).ToArray();
            if (candidates.Length == 0) return;
            var preview = drop.GroupPreview(candidates);
            var nativeAction = drop.HasNativeAction(items);
            if (target != null && (ShouldPaintGroupStoreFeedback(nativeAction, storageCandidate: true) || _groupColor != null))
            {
                var color = nativeAction ? RenderHandler.BackgroundColor.Green :
                    preview.State == TerminalDropPreviewState.Rejected ? RenderHandler.BackgroundColor.Red : RenderHandler.BackgroundColor.Blue;
                if (_groupColor != color)
                {
                    NativeTerminalDragAccess.HighlightGroupTarget(group, target, color);
                    _groupColor = color;
                }
            }
            if (OverlayHandler.current is { } overlay)
            {
                overlay.ShowTooltip(Input.mousePosition, new Vector2(24f, 0f), drop.GroupHint(candidates.Length, preview));
                _groupHintVisible = true;
            }
        }
        catch (Exception error)
        {
            Report("group hover", error);
        }
    }

    /// <summary>Clears the storage hint when a native group drag leaves its target or finishes.</summary>
    public static void ClearGroupHover()
    {
        _groupPainted = null;
        _groupColor = null;
        if (!_groupHintVisible) return;
        _groupHintVisible = false;
        try
        {
            OverlayHandler.current?.HideTooltip();
        }
        catch (Exception error)
        {
            Report("group hover cleanup", error);
        }
    }

    private static void ShowSingleHint(ItemMouseDragHandler drag, GameItem source, RichText hint)
    {
        var width = source is GameItemElement element ? element.tempShape.globalWidth : 0;
        var offset = drag.tooltipTranslation + new Vector2(width * UISettings.current.gridSize / 2f, 0f);
        OverlayHandler.current?.ShowTooltip(Input.mousePosition, offset, hint);
    }

    private static void ClearPaint()
    {
        _paintedSource = null;
        _paintedTerminal = null;
    }

    private static void Report(string step, Exception error) =>
        PlatformLogs.Current?.Ui.Warning("terminal_drop_skipped", $"terminal {step} skipped ({error.GetType().Name}).");

    private sealed class PendingDrop
    {
        internal PendingDrop(TerminalItemDrop drop, IReadOnlyList<PendingItem> items)
        {
            Drop = drop;
            Items = items;
        }

        internal TerminalItemDrop Drop { get; }
        internal IReadOnlyList<PendingItem> Items { get; }
    }

    private sealed class PendingItem
    {
        private readonly GameInventory? _parent;
        private readonly int _units;

        internal PendingItem(GameItem item, int amount)
        {
            Item = item;
            Amount = amount;
            _parent = item.parentInventory;
            _units = item.unitCount;
        }

        internal GameItem Item { get; }
        internal int Amount { get; }

        // The native drop did nothing with the item exactly when it is still whole in its old inventory.
        internal bool StillInPlace() =>
            !(Item is GameItemElement element && element.IsDestroyed()) && _parent != null &&
            ReferenceEquals(Item.parentInventory, _parent) && Item.unitCount == _units;
    }
}
