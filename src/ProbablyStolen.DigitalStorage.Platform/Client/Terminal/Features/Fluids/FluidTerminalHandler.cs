using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Interaction.Drag;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Platform.Behaviors;
using ProbablyStolen.DigitalStorage.Platform.Client.Drag;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Keys;
using ProbablyStolen.DigitalStorage.Platform.Storage;
using UnityEngine;
using GestureButton = ProbablyStolen.DigitalStorage.Client.Interaction.Drag.PointerButton;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.Fluids;

/// <summary>
/// Bucket cards and liquid containers in a storage view. Items and bucket cards share one grid. A liquid container held
/// over it pours on a right click, into the bucket card under the pointer or into one the network chooses, and the
/// wheel sets how much; released on a bucket card it is topped up from that bucket, and released anywhere else it is
/// stored whole. A bucket card dragged onto a container fills it. A bucket card dropped on a fluid rule editor is a
/// sample of what the bucket holds, and its liquid stays in the bucket.
/// </summary>
internal sealed class FluidTerminalHandler : ITerminalKeyHandler, ITerminalContainerHandler
{
    private const float PreviewInterval = 0.2f;
    private readonly ITerminalKeyHost _host;
    private readonly Func<GameItem?, FluidActionPort> _fluids;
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
    private bool _hintShown;
    private CardDrag? _cardDrag;
    private bool _targetsShown;
    private ITerminalFluidSampleSink? _sampleSink;
    private (FluidBucketKey Key, long Revision, RichText? Text)? _tooltip;

    /// <summary>Creates the handler of one view.</summary>
    /// <param name="host">The view.</param>
    /// <param name="fluids">Opens the terminal's fluid port for a player container, or for none.</param>
    internal FluidTerminalHandler(ITerminalKeyHost host, Func<GameItem?, FluidActionPort> fluids)
    {
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _fluids = fluids ?? throw new ArgumentNullException(nameof(fluids));
    }

    /// <inheritdoc />
    public KeyType KeyType => KeyType.Fluids();

    /// <inheritdoc />
    public bool OwnsGesture => _cardDrag != null;

    /// <inheritdoc />
    /// <remarks>A bucket has no stored item to show a native tooltip for, so the card describes its contents itself.</remarks>
    public RichText? Tooltip(TerminalEntry entry)
    {
        if (entry == null) throw new ArgumentNullException(nameof(entry));
        if (entry.Key is not FluidBucketKey key) return null;
        if (_tooltip is not { } cached || !cached.Key.Equals(key) || cached.Revision != FluidCellTokens.Revision)
        {
            var detail = _fluids(null).Describe(key);
            _tooltip = (key, FluidCellTokens.Revision, detail == null ? null : FluidEntryLore.Build(_host.Text, entry, detail));
        }
        return _tooltip?.Text;
    }

    /// <inheritdoc />
    public bool TryPress(PointerGesture gesture, DisplayEntry group, float? nativeThreshold)
    {
        if (group == null) throw new ArgumentNullException(nameof(group));
        if (group.Representative.Key is not FluidBucketKey key || group.Total <= 0) return false;
        _cardDrag = new CardDrag(key, group.Total, gesture.Position,
            nativeThreshold is { } threshold && threshold >= 0 && !float.IsNaN(threshold) ? threshold : 0f);
        return true;
    }

    /// <inheritdoc />
    public bool HandleGesture(PointerGesture gesture)
    {
        if (_cardDrag is not { } drag) return false;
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
                    if (drag.Dragging && _host.AcceptsCommit()) CommitFill(drag);
                }
                finally
                {
                    EndGesture();
                }
                return drag.Dragging;
            case PointerGesturePhase.Cancel:
                EndGesture();
                return false;
            default:
                return true;
        }
    }

    /// <inheritdoc />
    public void EndGesture()
    {
        if (_cardDrag?.Dragging == true)
        {
            _host.Ghost?.Hide();
            _host.AmountBadge?.Hide();
        }
        if (_targetsShown) _host.HideCandidateTargets();
        _targetsShown = false;
        _sampleSink?.ClearHover();
        _sampleSink = null;
        _cardDrag = null;
        HideHint();
    }

    /// <inheritdoc />
    public bool Hover(IReadOnlyList<GameItem> items, bool group)
    {
        if (!_host.AcceptsInput() || items.Count == 0)
        {
            ResetPour();
            return false;
        }
        var card = BucketAt(Input.mousePosition, out var cardIndex, out var cardTotal);
        var now = Time.unscaledTime;
        if (group)
        {
            _host.StrokeSlot(-1);
            if (_pourContainer != null || !ReferenceEquals(items, _pourGroup) || now >= _pourPreviewAt)
            {
                ResetPour();
                _pourGroup = items;
                _pourGroupCount = items.Count(item => _fluids(item).GetEmptyingAction() != null);
                _pourPreviewAt = now + PreviewInterval;
            }
            return _pourGroupCount > 0;
        }

        var item = items[0];
        var port = _fluids(item);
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
            _host.StrokeSlot(-1);
            return false;
        }

        _host.StrokeSlot(card != null ? cardIndex : -1);
        if (!_pourPreviewed || !Equals(card, _hoverCard) || now >= _pourPreviewAt)
        {
            _hoverCard = card;
            var ready = _pourRefusal == ContainerRefusal.None;
            _pourPreview = ready && _pourMax > 0
                ? port.Preview(InventoryAction.EmptyItem, card?.ToTarget(), _pourAmount.RequestedPieces)
                : null;
            _fillPreview = ready && card != null ? port.Preview(InventoryAction.FillItem, card.ToTarget(), cardTotal) : null;
            _pourPreviewed = true;
            _pourPreviewAt = now + PreviewInterval;
        }
        // Right click belongs to the terminal only for a container that holds liquid or that it refuses.
        return _pourMax > 0 || _pourRefusal != ContainerRefusal.None;
    }

    /// <inheritdoc />
    public void Leave()
    {
        ResetPour();
        _host.StrokeSlot(-1);
    }

    /// <inheritdoc />
    public void Wheel(float steps)
    {
        if (_pourMax <= 0) return;
        _pourAmount.ApplyWheel(WheelNotches(steps), _pourMax, FluidAmountSteps.StepOf);
        _pourPreviewed = false;
    }

    /// <inheritdoc />
    public void Pour(IReadOnlyList<GameItem> items, bool group)
    {
        try
        {
            if (!_host.AcceptsCommit() || items.Count == 0) return;
            if (group)
            {
                var summary = _fluids(null).DepositAll(items);
                _host.ShowResult(summary.Rejected == 0 ? "fluid_result_group" : "fluid_result_group_partial",
                    summary.Succeeded.ToString(CultureInfo.InvariantCulture),
                    summary.Rejected.ToString(CultureInfo.InvariantCulture), FluidDropHint.Format(summary.Amount));
                return;
            }

            var item = items[0];
            var port = _fluids(item);
            var amount = ReferenceEquals(item, _pourContainer) && _pourAmount.IsActive
                ? _pourAmount.RequestedPieces
                : port.GetEmptyingAction()?.MaxAmount ?? 0;
            var card = BucketAt(Input.mousePosition, out _, out _);
            if (port.Refusal is not ContainerRefusal.None || amount <= 0) ShowRefusal(port.Refusal);
            else
            {
                // A changed target makes the confirmed plan stale; the service then asks for a new preview.
                var stamp = ReferenceEquals(item, _pourContainer) && Equals(card, _hoverCard) ? _pourPreview?.Stamp : null;
                ShowResult(InventoryAction.EmptyItem,
                    _host.Menu.HandleInventoryAction(InventoryAction.EmptyItem, card, amount, port, stamp));
            }
        }
        finally
        {
            ResetPour();
            _host.StrokeSlot(-1);
        }
    }

    /// <inheritdoc />
    /// <remarks>
    /// Tops a released liquid container up from the bucket card under the pointer; the release stays an ordinary item
    /// store when no card is under the pointer or the item holds no liquid at all.
    /// </remarks>
    public bool TryRelease(GameItem item)
    {
        var card = BucketAt(Input.mousePosition, out _, out var total);
        if (card == null) return false;
        var port = _fluids(item);
        var refusal = port.Refusal;
        if (refusal == ContainerRefusal.NotContainer) return false;
        try
        {
            if (refusal != ContainerRefusal.None) ShowRefusal(refusal);
            else
            {
                var stamp = ReferenceEquals(item, _pourContainer) && Equals(card, _hoverCard) ? _fillPreview?.Stamp : null;
                ShowResult(InventoryAction.FillItem,
                    _host.Menu.HandleInventoryAction(InventoryAction.FillItem, card, total, port, stamp));
            }
        }
        finally
        {
            ResetPour();
            _host.StrokeSlot(-1);
        }
        return true;
    }

    /// <inheritdoc />
    /// <remarks>
    /// The left line when a release over a bucket card fills the container instead of storing it, and the right click
    /// line that pours.
    /// </remarks>
    public ContainerDragHint? Hint()
    {
        var text = _host.Text;
        if (_pourGroup != null)
            return _pourGroupCount > 0 ? new ContainerDragHint(null, FluidDropHint.GroupLine(text, _pourGroupCount)) : null;
        if (_pourContainer == null || _pourRefusal == ContainerRefusal.NotContainer) return null;
        if (_pourRefusal != ContainerRefusal.None)
        {
            var refused = FluidDropHint.RefusedLine(text, _pourRefusal);
            return new ContainerDragHint(_hoverCard != null ? refused : (HintLine?)null, new[] { refused });
        }
        var left = _hoverCard != null && _fillPreview != null ? FluidDropHint.FillLine(text, _fillPreview) : (HintLine?)null;
        var right = _pourMax > 0 && _pourPreview != null
            ? FluidDropHint.PourLines(text, _pourPreview, _pourAmount.RequestedPieces, _pourMax)
            : null;
        return left == null && right == null ? null : new ContainerDragHint(left, right);
    }

    private void UpdateFillHint(CardDrag drag)
    {
        // The droplet follows the pointer in the card's own color, with the requested amount beside it.
        var point = new PointerPoint(Input.mousePosition.x, Input.mousePosition.y);
        var camera = _host.EventCamera;
        _host.Ghost?.Show(_host.Picture(drag.Key), point, camera, 0.8f);
        if (!_targetsShown)
        {
            // Like an item drag, the containers the card may fill light up once when the drag begins.
            _targetsShown = true;
            if (_fluids(null).Describe(drag.Key)?.Bucket.Rule is { } rule)
                _host.ShowCandidateTargets(candidate => _fluids(candidate).MayFillFrom(rule));
        }
        var sink = TerminalSampleSinks.Find<ITerminalFluidSampleSink>(point);
        if (!ReferenceEquals(sink, _sampleSink)) _sampleSink?.ClearHover();
        _sampleSink = sink;
        if (sink != null)
        {
            // A sample takes no amount, so only the droplet follows the pointer.
            _host.AmountBadge?.Hide();
            _host.HoverCandidateTarget(null, null);
            HideHint();
            sink.Hover(point);
            return;
        }

        _host.AmountBadge?.Show(FluidDropHint.Format(drag.Amount.RequestedPieces), point, camera, Time.unscaledTimeAsDouble);
        var container = ContainerAtPointer();
        if (!ReferenceEquals(container, drag.Container) || drag.Preview == null || Time.unscaledTime >= drag.PreviewAt)
        {
            drag.Container = container;
            drag.Preview = null;
            drag.Refusal = ContainerRefusal.NotContainer;
            if (container != null)
            {
                var port = _fluids(container);
                drag.Refusal = port.Refusal;
                if (drag.Refusal == ContainerRefusal.None)
                    drag.Preview = port.Preview(InventoryAction.FillItem, drag.Key.ToTarget(), drag.Amount.RequestedPieces);
            }
            drag.PreviewAt = Time.unscaledTime + PreviewInterval;
        }

        // Only liquid containers are marked; any other item under the pointer is no target at all.
        var target = drag.Refusal == ContainerRefusal.NotContainer ? null : container as GameItemElement;
        _host.HoverCandidateTarget(target, target == null ? null : drag.Preview != null && FluidDropHint.Moved(drag.Preview));
        var hint = drag.Preview != null
            ? FluidDropHint.Build(_host.Text, drag.Preview, drag.Amount.RequestedPieces, drag.Available)
            : FluidDropHint.Refused(_host.Text, drag.Refusal);
        ShowHint(hint);
    }

    private void CommitFill(CardDrag drag)
    {
        var point = new PointerPoint(Input.mousePosition.x, Input.mousePosition.y);
        if (TerminalSampleSinks.Find<ITerminalFluidSampleSink>(point) is { } sink)
        {
            if (_fluids(null).Describe(drag.Key)?.Bucket.Contents is { IsEmpty: false } contents)
                sink.PrepareCommit(point, contents)?.Invoke();
            return;
        }

        var container = ContainerAtPointer();
        if (container == null) return;
        var port = _fluids(container);
        if (port.Refusal is var refusal and not ContainerRefusal.None)
        {
            ShowRefusal(refusal);
            return;
        }
        var stamp = ReferenceEquals(container, drag.Container) ? drag.Preview?.Stamp : null;
        ShowResult(InventoryAction.FillItem,
            _host.Menu.HandleInventoryAction(InventoryAction.FillItem, drag.Key, drag.Amount.RequestedPieces, port, stamp));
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
        if (_host.GroupAt(pointer, out index) is not { } group || group.Representative.Key is not FluidBucketKey card)
            return null;
        total = group.Total;
        return card;
    }

    private void ShowResult(InventoryAction action, FluidTransferResult result) => _host.ShowResult(
        result.Outcome == FluidTransferOutcome.Moved
            ? action == InventoryAction.FillItem ? "fluid_result_filled" : "fluid_result_poured"
            : FluidDropHint.ReasonKey(result.Outcome, result.Reason),
        FluidDropHint.Format(result.Amount));

    private void ShowRefusal(ContainerRefusal refusal) => _host.ShowResult(FluidDropHint.RefusalKey(refusal));

    private void ShowHint(RichText hint)
    {
        if (OverlayHandler.current is not { } overlay) return;
        _host.HideGridTooltips();
        overlay.ShowTooltip(Input.mousePosition, new Vector2(32f, 0f), hint);
        _hintShown = true;
    }

    private void HideHint()
    {
        _host.StrokeSlot(-1);
        if (!_hintShown) return;
        _hintShown = false;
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

    private sealed class CardDrag
    {
        private readonly PointerPoint _origin;
        private readonly float _threshold;

        internal CardDrag(FluidBucketKey key, long available, PointerPoint origin, float threshold)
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
