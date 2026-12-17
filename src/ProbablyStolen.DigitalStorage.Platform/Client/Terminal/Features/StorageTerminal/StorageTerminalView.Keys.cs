using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Interaction.Drag;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Platform.Client.Drag;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Keys;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.StorageTerminal;

/// <summary>
/// The key types other than items. Their handlers describe and move their own entries, and the container handlers among
/// them let held containers pour into the grid and fill from it; this view lends them its grid, drag visuals and status
/// line, and asks them by key type.
/// </summary>
internal sealed partial class StorageTerminalView : ITerminalKeyHost, ITerminalContainerHandler
{
    private readonly TerminalKeyHandlers _keyHandlers;
    private ITerminalKeyHandler? _gestureHandler;
    private ITerminalContainerHandler? _pourHandler;
    private (string Key, object[] Args)? _messageArgs;

    ModText ITerminalKeyHost.Text => _services.Text;

    StorageMenu ITerminalKeyHost.Menu => _menu;

    Camera? ITerminalKeyHost.EventCamera => EventCamera();

    DragGhostView? ITerminalKeyHost.Ghost => _dragGhost;

    DragAmountBadgeView? ITerminalKeyHost.AmountBadge => _dragAmountBadge;

    bool ITerminalKeyHost.AcceptsInput() => AcceptsContentInput();

    bool ITerminalKeyHost.AcceptsCommit() => AcceptsContentCommit();

    DisplayEntry? ITerminalKeyHost.GroupAt(Vector3 pointer, out int slotIndex)
    {
        slotIndex = -1;
        if (!IsPointerOverSlots()) return null;
        var page = _screen.GetPage();
        slotIndex = _grid.IndexAt(new Vector2(pointer.x, pointer.y), EventCamera(), page.Slots.Count);
        return slotIndex >= 0 && slotIndex < page.Slots.Count ? page.Slots[slotIndex].Group : null;
    }

    void ITerminalKeyHost.StrokeSlot(int slotIndex) => _grid.ShowSlotStroke(_cardStroke, slotIndex);

    void ITerminalKeyHost.HideGridTooltips() => _grid.HideTooltips();

    ItemPicture? ITerminalKeyHost.Picture(Key key) => _pictures.Get(key);

    void ITerminalKeyHost.ShowCandidateTargets(Func<GameItemElement, bool> accepts) =>
        _potentialTargetHighlight.Show(accepts, null);

    void ITerminalKeyHost.HoverCandidateTarget(GameItemElement? item, bool? accepted)
    {
        _potentialTargetHighlight.SetCovered(item, null, _targetHover);
        if (item == null) return;
        _targetHover.Show(item, accepted switch
        {
            true => RenderHandler.BackgroundColor.Green,
            false => RenderHandler.BackgroundColor.Red,
            null => RenderHandler.BackgroundColor.Blue,
        });
    }

    void ITerminalKeyHost.HideCandidateTargets()
    {
        _potentialTargetHighlight.SetCovered(null, null, _targetHover);
        _potentialTargetHighlight.Hide();
    }

    void ITerminalKeyHost.ShowResult(string textKey, params object[] args)
    {
        _messageKey = textKey;
        _messageAmount = 0;
        _messageArgs = args.Length == 0 ? null : (textKey, args);
        ShowOperationResult();
    }

    // The status line formats a handler's own arguments; other messages keep their piece counts.
    private string StatusMessage(string key) => _messageArgs is { } message && ReferenceEquals(message.Key, key)
        ? _services.Text.Get(key, message.Args)
        : _services.Text.Get(key, _messageAmount);

    // Offers a primary press on a shown entry to the handler of its key type; items keep the item drag.
    private bool TryPressKeyHandler(PointerGesture gesture, int slotIndex, StorageScreenPage page, float? nativeThreshold)
    {
        if (slotIndex < 0 || slotIndex >= page.Slots.Count || page.Slots[slotIndex].Group is not { } group ||
            _keyHandlers.Find(group.Representative.Key) is not { } handler ||
            !handler.TryPress(gesture, group, nativeThreshold)) return false;
        _dragController?.Cancel();
        _gestureHandler = handler;
        return true;
    }

    private bool HandleKeyGesture(ITerminalKeyHandler handler, PointerGesture gesture)
    {
        var consumed = handler.HandleGesture(gesture);
        if (!handler.OwnsGesture) _gestureHandler = null;
        return consumed;
    }

    private void EndKeyGesture()
    {
        _gestureHandler?.EndGesture();
        _gestureHandler = null;
    }

    // An entry of another key type has no stored item to show a native tooltip for; its handler describes it.
    private void ShowKeyTooltip(int slotIndex, TerminalEntry entry)
    {
        if (_keyHandlers.Find(entry.Key)?.Tooltip(entry) is not { } text || OverlayHandler.current is not { } overlay)
        {
            HideHoverTooltip();
            return;
        }
        _hoverKey = null;
        _hoverSample = null;
        overlay.ShowTooltip(Input.mousePosition, new Vector2(32f, 0f), text, 60);
        _showingTooltip = true;
        ShowPanels(HoverContentFor(slotIndex));
    }

    /// <summary>Asks every container handler; the first that pours takes the right click and the wheel.</summary>
    bool ITerminalContainerHandler.Hover(IReadOnlyList<GameItem> items, bool group)
    {
        _pourHandler = null;
        foreach (var handler in _keyHandlers.Containers)
            if (handler.Hover(items, group)) _pourHandler ??= handler;
        return _pourHandler != null;
    }

    void ITerminalContainerHandler.Leave()
    {
        foreach (var handler in _keyHandlers.Containers) handler.Leave();
    }

    void ITerminalContainerHandler.Wheel(float steps) => _pourHandler?.Wheel(steps);

    // The pour arrives after the drag has left the grid, so it goes to the handler that took the last hover.
    void ITerminalContainerHandler.Pour(IReadOnlyList<GameItem> items, bool group)
    {
        var handler = _pourHandler;
        _pourHandler = null;
        handler?.Pour(items, group);
    }

    bool ITerminalContainerHandler.TryRelease(GameItem item) => TryReleaseContainer(item);

    ContainerDragHint? ITerminalContainerHandler.Hint() => ContainerHint();

    private bool TryReleaseContainer(GameItem item)
    {
        foreach (var handler in _keyHandlers.Containers)
            if (handler.TryRelease(item)) return true;
        return false;
    }

    private ContainerDragHint? ContainerHint()
    {
        foreach (var handler in _keyHandlers.Containers)
            if (handler.Hint() is { } hint) return hint;
        return null;
    }
}
