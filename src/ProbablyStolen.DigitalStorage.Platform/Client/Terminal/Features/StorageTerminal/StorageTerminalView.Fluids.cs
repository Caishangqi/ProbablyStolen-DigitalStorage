using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Interaction.Drag;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Platform.Behaviors;
using ProbablyStolen.DigitalStorage.Platform.Client.Drag;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.Fluids;
using ProbablyStolen.DigitalStorage.Platform.Storage;
using UnityEngine;
using GestureButton = ProbablyStolen.DigitalStorage.Client.Interaction.Drag.PointerButton;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.StorageTerminal;

/// <summary>
/// Pouring and filling. Items and bucket cards share one grid. A liquid container held over it pours on a right click,
/// into the bucket card under the pointer or into one the network chooses, and the wheel sets how much; released on a
/// bucket card it is topped up from that bucket, and released anywhere else it is stored whole. A bucket card dragged
/// onto a container fills it. A bucket card dropped on a fluid rule editor is a sample of what the bucket holds, and its
/// liquid stays in the bucket.
/// </summary>
internal sealed partial class StorageTerminalView : ITerminalFluidDrop
{
    private const float FluidPreviewInterval = 0.2f;
    private readonly DragAmountModel _pourAmount = new();
    private GameItem? _pourContainer;
    private ContainerRefusal _pourRefusal;
    private long _pourMax;
    private FluidBucketKey? _hoverCard;
    private FluidDropPreview? _pourPreview;
    private FluidDropPreview? _fillPreview;
    private bool _pourPreviewed;
    private float _pourPreviewAt;
    private IReadOnlyList<GameItem>? _pourGroup;
    private int _pourGroupCount;
    private bool _fluidHintShown;
    private FluidCardDrag? _cardDrag;
    private ITerminalFluidSampleSink? _fluidSampleSink;
    private (string Key, string Detail)? _fluidMessage;
    private (FluidBucketKey Key, long Revision, RichText? Text)? _fluidTooltip;

    bool ITerminalFluidDrop.Hover(IReadOnlyList<GameItem> items, bool group)
    {
        if (_services.Fluids == null || !AcceptsContentInput() || items.Count == 0)
        {
            ResetPour();
            return false;
        }
        var card = BucketAt(Input.mousePosition, out var cardIndex, out var cardTotal);
        var now = Time.unscaledTime;
        if (group)
        {
            StrokeCard(-1);
            if (_pourContainer != null || !ReferenceEquals(items, _pourGroup) || now >= _pourPreviewAt)
            {
                ResetPour();
                _pourGroup = items;
                _pourGroupCount = items.Count(item => _services.Fluids(item).GetEmptyingAction() != null);
                _pourPreviewAt = now + FluidPreviewInterval;
            }
            return _pourGroupCount > 0;
        }

        var item = items[0];
        var port = _services.Fluids(item);
        if (!ReferenceEquals(item, _pourContainer))
        {
            ResetPour();
            _pourContainer = item;
            _pourRefusal = port.Refusal;
            _pourMax = _pourRefusal == ContainerRefusal.None ? port.GetEmptyingAction()?.MaxAmount ?? 0 : 0;
            if (_pourMax > 0) _pourAmount.Begin(_pourMax, allPieces: true);
        }
        if (_pourRefusal == ContainerRefusal.NotContainer)
        {
            StrokeCard(-1);
            return false;
        }

        StrokeCard(card != null ? cardIndex : -1);
        if (!_pourPreviewed || !Equals(card, _hoverCard) || now >= _pourPreviewAt)
        {
            _hoverCard = card;
            var ready = _pourRefusal == ContainerRefusal.None;
            _pourPreview = ready && _pourMax > 0
                ? port.Preview(InventoryAction.EmptyItem, card?.ToTarget(), _pourAmount.RequestedPieces)
                : null;
            _fillPreview = ready && card != null ? port.Preview(InventoryAction.FillItem, card.ToTarget(), cardTotal) : null;
            _pourPreviewed = true;
            _pourPreviewAt = now + FluidPreviewInterval;
        }
        // Right click belongs to the terminal only for a container that holds liquid or that it refuses.
        return _pourMax > 0 || _pourRefusal != ContainerRefusal.None;
    }

    void ITerminalFluidDrop.Leave()
    {
        ResetPour();
        StrokeCard(-1);
    }

    void ITerminalFluidDrop.Wheel(float steps)
    {
        if (_pourMax <= 0) return;
        _pourAmount.ApplyWheel(WheelNotches(steps), _pourMax, FluidAmountSteps.StepOf);
        _pourPreviewed = false;
    }

    void ITerminalFluidDrop.Pour(IReadOnlyList<GameItem> items, bool group)
    {
        try
        {
            if (!AcceptsContentCommit() || _services.Fluids == null || items.Count == 0) return;
            if (group)
            {
                var summary = _services.Fluids(null).DepositAll(items);
                _messageKey = summary.Rejected == 0 ? "fluid_result_group" : "fluid_result_group_partial";
                _fluidMessage = (_messageKey, string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0}|{1}|{2}", summary.Succeeded, summary.Rejected, FluidDropHint.Format(summary.Amount)));
                ShowOperationResult();
                return;
            }

            var item = items[0];
            var port = _services.Fluids(item);
            var amount = ReferenceEquals(item, _pourContainer) && _pourAmount.IsActive
                ? _pourAmount.RequestedPieces
                : port.GetEmptyingAction()?.MaxAmount ?? 0;
            var card = BucketAt(Input.mousePosition, out _, out _);
            if (port.Refusal is var refusal and not ContainerRefusal.None || amount <= 0) ShowFluidRefusal(port.Refusal);
            else
            {
                // A changed target makes the confirmed plan stale; the service then asks for a new preview.
                var stamp = ReferenceEquals(item, _pourContainer) && Equals(card, _hoverCard) ? _pourPreview?.Stamp : null;
                ShowFluidResult(InventoryAction.EmptyItem,
                    _menu.HandleInventoryAction(InventoryAction.EmptyItem, card, amount, port, stamp));
            }
        }
        finally
        {
            ResetPour();
            StrokeCard(-1);
        }
    }

    /// <summary>
    /// Tops a released liquid container up from the bucket card under the pointer; returns false when the release is
    /// an ordinary item store, because no card is under the pointer or the item holds no liquid at all.
    /// </summary>
    private bool TryFillSingle(GameItem item)
    {
        if (_services.Fluids == null) return false;
        var card = BucketAt(Input.mousePosition, out _, out var total);
        if (card == null) return false;
        var port = _services.Fluids(item);
        var refusal = port.Refusal;
        if (refusal == ContainerRefusal.NotContainer) return false;
        try
        {
            if (refusal != ContainerRefusal.None) ShowFluidRefusal(refusal);
            else
            {
                var stamp = ReferenceEquals(item, _pourContainer) && Equals(card, _hoverCard) ? _fillPreview?.Stamp : null;
                ShowFluidResult(InventoryAction.FillItem,
                    _menu.HandleInventoryAction(InventoryAction.FillItem, card, total, port, stamp));
            }
        }
        finally
        {
            ResetPour();
            StrokeCard(-1);
        }
        return true;
    }

    /// <summary>
    /// The lines a liquid container adds to the drop hint: the left line when a release over a bucket card fills the
    /// container instead of storing it, and the right click line that pours. Null when the drag is no liquid drag.
    /// </summary>
    private FluidDragHint? FluidHint()
    {
        if (_pourGroup != null)
            return _pourGroupCount > 0 ? new FluidDragHint(null, FluidDropHint.GroupLine(_services.Text, _pourGroupCount)) : null;
        if (_pourContainer == null || _pourRefusal == ContainerRefusal.NotContainer) return null;
        if (_pourRefusal != ContainerRefusal.None)
        {
            var refused = FluidDropHint.RefusedLine(_services.Text, _pourRefusal);
            return new FluidDragHint(_hoverCard != null ? refused : (HintLine?)null, new[] { refused });
        }
        var left = _hoverCard != null && _fillPreview != null ? FluidDropHint.FillLine(_services.Text, _fillPreview) : (HintLine?)null;
        var right = _pourMax > 0 && _pourPreview != null
            ? FluidDropHint.PourLines(_services.Text, _pourPreview, _pourAmount.RequestedPieces, _pourMax)
            : null;
        return left == null && right == null ? null : new FluidDragHint(left, right);
    }

    // Starts dragging a bucket card out; returns false for any other press.
    private bool TryPressFluidCard(PointerGesture gesture, int slotIndex, StorageScreenPage page, float? nativeThreshold)
    {
        if (_services.Fluids == null || slotIndex < 0 || slotIndex >= page.Slots.Count ||
            page.Slots[slotIndex].Group is not { } group || group.Representative.Key is not FluidBucketKey key ||
            group.Total <= 0) return false;
        _dragController?.Cancel();
        _cardDrag = new FluidCardDrag(key, group.Total, gesture.Position,
            nativeThreshold is { } threshold && threshold >= 0 && !float.IsNaN(threshold) ? threshold : 0f);
        return true;
    }

    private bool HandleFluidCardGesture(PointerGesture gesture)
    {
        var drag = _cardDrag!;
        switch (gesture.Phase)
        {
            case PointerGesturePhase.Move:
                drag.Move(gesture.Position);
                if (drag.Dragging) UpdateFillHint(drag);
                return true;
            case PointerGesturePhase.Wheel when drag.Dragging:
                drag.Amount.ApplyWheel(WheelNotches(gesture.WheelSteps), drag.Available, FluidAmountSteps.StepOf);
                drag.Preview = null;
                UpdateFillHint(drag);
                return true;
            case PointerGesturePhase.Press when gesture.Button == GestureButton.Secondary && drag.Dragging:
                drag.Amount.Halve(drag.Available);
                drag.Preview = null;
                UpdateFillHint(drag);
                return true;
            case PointerGesturePhase.Release when gesture.Button == GestureButton.Primary:
                try
                {
                    if (drag.Dragging && AcceptsContentCommit()) CommitFill(drag);
                }
                finally
                {
                    EndCardDrag();
                }
                return drag.Dragging;
            case PointerGesturePhase.Cancel:
                EndCardDrag();
                return false;
            default:
                return true;
        }
    }

    private void UpdateFillHint(FluidCardDrag drag)
    {
        // The droplet follows the pointer in the card's own color, with the requested amount beside it.
        var point = new PointerPoint(Input.mousePosition.x, Input.mousePosition.y);
        _dragGhost?.Show(_pictures.Get(drag.Key), point, EventCamera(), 0.8f);
        var sink = TerminalSampleSinks.Find<ITerminalFluidSampleSink>(point);
        if (!ReferenceEquals(sink, _fluidSampleSink)) _fluidSampleSink?.ClearHover();
        _fluidSampleSink = sink;
        if (sink != null)
        {
            // A sample takes no amount, so only the droplet follows the pointer.
            _dragAmountBadge?.Hide();
            HideFluidHint();
            sink.Hover(point);
            return;
        }

        _dragAmountBadge?.Show(FluidDropHint.Format(drag.Amount.RequestedPieces), point, EventCamera(), Time.unscaledTimeAsDouble);
        var container = ContainerAtPointer();
        if (!ReferenceEquals(container, drag.Container) || drag.Preview == null || Time.unscaledTime >= drag.PreviewAt)
        {
            drag.Container = container;
            drag.Preview = null;
            drag.Refusal = ContainerRefusal.NotContainer;
            if (container != null && _services.Fluids != null)
            {
                var port = _services.Fluids(container);
                drag.Refusal = port.Refusal;
                if (drag.Refusal == ContainerRefusal.None)
                    drag.Preview = port.Preview(InventoryAction.FillItem, drag.Key.ToTarget(), drag.Amount.RequestedPieces);
            }
            drag.PreviewAt = Time.unscaledTime + FluidPreviewInterval;
        }

        var hint = drag.Preview != null
            ? FluidDropHint.Build(_services.Text, drag.Preview, drag.Amount.RequestedPieces, drag.Available)
            : FluidDropHint.Refused(_services.Text, drag.Refusal);
        ShowFluidHint(hint);
    }

    private void CommitFill(FluidCardDrag drag)
    {
        var point = new PointerPoint(Input.mousePosition.x, Input.mousePosition.y);
        if (TerminalSampleSinks.Find<ITerminalFluidSampleSink>(point) is { } sink)
        {
            if (_services.Fluids?.Invoke(null).Describe(drag.Key)?.Bucket.Contents is { IsEmpty: false } contents)
                sink.PrepareCommit(point, contents)?.Invoke();
            return;
        }

        var container = ContainerAtPointer();
        if (container == null || _services.Fluids == null) return;
        var port = _services.Fluids(container);
        if (port.Refusal is var refusal and not ContainerRefusal.None)
        {
            ShowFluidRefusal(refusal);
            return;
        }
        var stamp = ReferenceEquals(container, drag.Container) ? drag.Preview?.Stamp : null;
        ShowFluidResult(InventoryAction.FillItem,
            _menu.HandleInventoryAction(InventoryAction.FillItem, drag.Key, drag.Amount.RequestedPieces, port, stamp));
    }

    private void EndCardDrag()
    {
        if (_cardDrag?.Dragging == true)
        {
            _dragGhost?.Hide();
            _dragAmountBadge?.Hide();
        }
        _fluidSampleSink?.ClearHover();
        _fluidSampleSink = null;
        _cardDrag = null;
        HideFluidHint();
    }

    private static GameItem? ContainerAtPointer()
    {
        var item = RenderHandler.RaycastElement<GameItem>(Input.mousePosition);
        return item is GameItemElement element && element.IsDestroyed() ? null : item;
    }

    /// <summary>Finds the bucket card under the pointer, with its slot and stored amount, or null.</summary>
    private FluidBucketKey? BucketAt(Vector3 pointer, out int index, out long total)
    {
        total = 0;
        index = -1;
        if (!IsPointerOverSlots()) return null;
        var page = _screen.GetPage();
        index = _grid.IndexAt(new Vector2(pointer.x, pointer.y), EventCamera(), page.Slots.Count);
        if (index < 0 || index >= page.Slots.Count || page.Slots[index].Group is not { } group ||
            group.Representative.Key is not FluidBucketKey card) return null;
        total = group.Total;
        return card;
    }

    private void ShowFluidResult(InventoryAction action, FluidTransferResult result)
    {
        _messageKey = result.Outcome == FluidTransferOutcome.Moved
            ? action == InventoryAction.FillItem ? "fluid_result_filled" : "fluid_result_poured"
            : FluidDropHint.ReasonKey(result.Outcome, result.Reason);
        _fluidMessage = (_messageKey, FluidDropHint.Format(result.Amount));
        ShowOperationResult();
    }

    private void ShowFluidRefusal(ContainerRefusal refusal)
    {
        _messageKey = FluidDropHint.RefusalKey(refusal);
        _fluidMessage = null;
        ShowOperationResult();
    }

    // The status line formats fluid amounts with units; other messages keep their piece counts.
    private string StatusMessage(string key) => _fluidMessage is { } message && ReferenceEquals(message.Key, key)
        ? _services.Text.Get(key, (object[])message.Detail.Split('|'))
        : _services.Text.Get(key, _messageAmount);

    // A bucket has no stored item to show a native tooltip for, so the card describes its contents itself.
    private void ShowFluidEntryTooltip(int slotIndex, TerminalEntry entry)
    {
        if (entry.Key is not FluidBucketKey key || _services.Fluids == null || OverlayHandler.current is not { } overlay)
        {
            HideHoverTooltip();
            return;
        }
        if (_fluidTooltip is not { } cached || !cached.Key.Equals(key) || cached.Revision != FluidCellTokens.Revision)
        {
            var detail = _services.Fluids(null).Describe(key);
            _fluidTooltip = (key, FluidCellTokens.Revision, detail == null ? null : FluidEntryLore.Build(_services.Text, entry, detail));
        }
        if (_fluidTooltip?.Text is not { } text)
        {
            HideHoverTooltip();
            return;
        }
        _hoverKey = null;
        _hoverSample = null;
        overlay.ShowTooltip(Input.mousePosition, new Vector2(32f, 0f), text, 60);
        _showingTooltip = true;
        ShowPanels(PanelsFor(slotIndex));
    }

    private void ShowFluidHint(RichText hint)
    {
        if (OverlayHandler.current is not { } overlay) return;
        _grid.HideTooltips();
        overlay.ShowTooltip(Input.mousePosition, new Vector2(32f, 0f), hint);
        _fluidHintShown = true;
    }

    private void HideFluidHint()
    {
        StrokeCard(-1);
        if (!_fluidHintShown) return;
        _fluidHintShown = false;
        OverlayHandler.current?.HideTooltip();
    }

    private void ResetPour()
    {
        _pourContainer = null;
        _pourRefusal = ContainerRefusal.None;
        _pourMax = 0;
        _hoverCard = null;
        _pourPreview = null;
        _fillPreview = null;
        _pourPreviewed = false;
        _pourGroup = null;
        _pourGroupCount = 0;
        _pourAmount.End();
    }

    private static int WheelNotches(float steps)
    {
        if (float.IsNaN(steps) || float.IsInfinity(steps) || steps == 0f) return 0;
        var whole = (int)Math.Round(steps);
        return whole != 0 ? whole : Math.Sign(steps);
    }

    private sealed class FluidCardDrag
    {
        private readonly PointerPoint _origin;
        private readonly float _threshold;

        internal FluidCardDrag(FluidBucketKey key, long available, PointerPoint origin, float threshold)
        {
            Key = key;
            Available = available;
            _origin = origin;
            _threshold = threshold;
        }

        internal FluidBucketKey Key { get; }
        internal long Available { get; }
        internal DragAmountModel Amount { get; } = new();
        internal bool Dragging { get; private set; }
        internal GameItem? Container { get; set; }
        internal ContainerRefusal Refusal { get; set; } = ContainerRefusal.NotContainer;
        internal FluidDropPreview? Preview { get; set; }
        internal float PreviewAt { get; set; }

        internal void Move(PointerPoint point)
        {
            if (Dragging) return;
            var dx = (double)point.X - _origin.X;
            var dy = (double)point.Y - _origin.Y;
            if (dx * dx + dy * dy < (double)_threshold * _threshold) return;
            Dragging = true;
            Amount.Begin(Available, allPieces: true);
        }
    }
}
