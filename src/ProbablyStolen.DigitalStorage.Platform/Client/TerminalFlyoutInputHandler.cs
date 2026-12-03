using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>Intercepts native polling over a named flyout for the lifetime of the window.</summary>
internal sealed class TerminalFlyoutInputHandler : EmptyActionHandler
{
    private CustomUIWindow? _window;
    private Func<bool>? _canInteract;
    private TerminalDiagnostics? _diagnostics;
    private InputActionManager? _manager;
    private int _consumedReleaseFrame = -1;

    public override List<KeyCode> keyListeners => new[]
    {
        ItemMultiSelectHandler.current?.key ?? KeyCode.Mouse0,
        ItemMouseDragHandler.current?.key ?? KeyCode.Mouse0
    }.Distinct().ToList();

    internal void Initialize(CustomUIWindow window, Func<bool> canInteract, TerminalDiagnostics? diagnostics)
    {
        (_window, _canInteract, _diagnostics) = (window, canInteract, diagnostics);
        EnsureRegistered();
    }

    private void LateUpdate() => EnsureRegistered();

    private void EnsureRegistered()
    {
        var manager = InputActionManager.current;
        if (manager == null) return;
        var highest = Math.Max(ItemTooltipHandler.current?.priority ?? int.MinValue,
            Math.Max(ItemMouseDragHandler.current?.priority ?? int.MinValue,
                ItemMultiSelectHandler.current?.priority ?? int.MinValue));
        priority = highest == int.MaxValue ? int.MaxValue : highest + 1;
        if (!ReferenceEquals(_manager, manager))
        {
            _manager?.actionHandlers.Remove(this);
            _manager = manager;
        }
        Check();
        manager.Add(this);
    }

    private bool OverFlyout(ItemMultiSelectHandler? group = null) =>
        _window is { IsVisible: true } && _canInteract?.Invoke() == true &&
        TerminalContentInputShield.IsTopmostAt(Input.mousePosition, _window, group);

    protected override void OnEventMouseScroll(Vector2 scrollDelta)
    {
        // Native mouse movement can start dragging before native scroll runs in the same frame.
        if (OverFlyout()) DragWheel.Claim();
    }

    protected override void OnEventRelease(ISet<KeyCode> keysReleased)
    {
        var group = ItemMultiSelectHandler.current;
        var single = ItemMouseDragHandler.current;
        if (group?.IsGroupDragging == true)
        {
            if (keysReleased.Contains(group.key) && OverFlyout(group)) CancelRelease(group.Cancel);
        }
        else if (single?.IsDraggingItem == true && keysReleased.Contains(single.key) && OverFlyout())
        {
            // In both builds Cancel resets the cached item and inventory before clearing the drag.
            CancelRelease(single.Cancel);
        }
    }

    private void CancelRelease(Func<bool> cancel)
    {
        _consumedReleaseFrame = Time.frameCount;
        try { cancel(); }
        catch (Exception error)
        {
            _diagnostics?.Record("flyout_drop_cancel_failed", $"error={error.GetType().Name}");
        }
    }

    protected override bool OnEventUpdate()
    {
        if (_consumedReleaseFrame == Time.frameCount) return true;
        // An active drag still needs the native motion update over the overlay.
        if (ItemMouseDragHandler.current?.GetCurrentItem() != null ||
            ItemMultiSelectHandler.current?.IsGroupDragging == true || !OverFlyout()) return false;
        OverlayHandler.current?.HideTooltip();
        return true;
    }

    internal void Release()
    {
        enabled = false;
        _manager?.actionHandlers.Remove(this);
        _manager = null;
        _window = null;
        _canInteract = null;
        _diagnostics = null;
    }

    private void OnDestroy() => Release();
}
