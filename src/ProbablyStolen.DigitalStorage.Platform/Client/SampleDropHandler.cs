using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>
/// Samples a dragged item released over a window without moving it. The native drag is cancelled without placing
/// the item, so it stays exactly where it was; only its identity and picture are read. When the cancellation cannot
/// be confirmed, the native drag handler is held back until the drag has ended, so the release can never also drop
/// the item into the window.
/// </summary>
internal sealed class SampleDropHandler : EmptyActionHandler
{
    private CustomUIWindow? _window;
    private TreeNodeRender? _shield;
    private bool _consumedRelease;
    private Func<bool>? _ownsWheel;
    private InputActionManager? _manager;
    private ItemMouseDragHandler? _quarantinedDrag;
    private Action<GameItem>? _sample;
    private Func<Vector2, bool>? _isSampleTarget;
    private Action<string>? _report;

    public override List<KeyCode> keyListeners => new List<KeyCode> { ItemMouseDragHandler.current?.key ?? KeyCode.Mouse0 };

    /// <summary>Binds the handler; <paramref name="sample"/> receives the dragged item while it is still held.</summary>
    /// <param name="window">The window that takes samples.</param>
    /// <param name="shield">The window's native input shield.</param>
    /// <param name="sample">Receives the released item.</param>
    /// <param name="isSampleTarget">Checks that the release landed on the rule grid.</param>
    /// <param name="ownsWheel">Whether the window uses the wheel while the pointer is over its grid.</param>
    /// <param name="report">Receives why a release over the sample area took no sample.</param>
    internal void Initialize(CustomUIWindow window, TreeNodeRender shield, Action<GameItem> sample,
        Func<Vector2, bool> isSampleTarget, Func<bool>? ownsWheel = null, Action<string>? report = null)
    {
        _report = report;
        _window = window;
        _shield = shield;
        _sample = sample;
        _isSampleTarget = isSampleTarget;
        _ownsWheel = ownsWheel;
    }

    // This handler outranks the native drag (RefreshPriority) and InputActionManager hands every handler the same
    // wheel delta in priority order, so the claim is set before the native drag reads the wheel in the same frame.
    protected override void OnEventMouseScroll(Vector2 scrollDelta)
    {
        var drag = ItemMouseDragHandler.current;
        if (drag == null || !drag.IsDraggingItem || _ownsWheel?.Invoke() != true) return;
        DragWheel.Claim();
    }

    private void Start() => EnsureRegistered();

    private void EnsureRegistered()
    {
        var manager = InputActionManager.current;
        if (manager == null) return;
        RefreshPriority();
        if (!ReferenceEquals(_manager, manager))
        {
            _manager?.actionHandlers.Remove(this);
            _manager = manager;
        }

        Check();
        manager.Add(this);
    }

    private void RefreshPriority()
    {
        var nativePriority = ItemMouseDragHandler.current?.priority ?? int.MinValue;
        var tooltipPriority = ItemTooltipHandler.current?.priority ?? int.MinValue;
        var highest = Math.Max(nativePriority, tooltipPriority);
        priority = highest == int.MaxValue ? int.MaxValue : highest + 1;
    }

    private void LateUpdate()
    {
        if (_quarantinedDrag != null)
        {
            var drag = _quarantinedDrag;
            var ended = !drag.IsDraggingItem;
            if (!ended)
            {
                try { ended = NativeTerminalDragAccess.CancelWithoutPlacement(drag); }
                catch { /* Retried next frame; the drag handler stays held back meanwhile. */ }
            }

            if (ended && InputActionManager.current != null)
            {
                InputActionManager.current.Add(drag);
                _quarantinedDrag = null;
            }

            return;
        }

        EnsureRegistered();
        RefreshPriority();
    }

    protected override void OnEventRelease(ISet<KeyCode> keysReleased)
    {
        var drag = ItemMouseDragHandler.current;
        if (drag == null) return;
        if (!keysReleased.Contains(drag.key) || !drag.IsDraggingItem) return;
        var item = drag.GetCurrentItem() as GameItem;
        GameObject? blocker = null;
        if (_window == null || _shield == null || !IsPointerOverWindow(_window, _shield, out blocker))
        {
            if (_report != null && _window != null && _window.IsVisible && _isSampleTarget?.Invoke(Input.mousePosition) == true)
                _report($"Release of {item?.identifier ?? "an item"} over the sample area was taken by {Describe(blocker)}.");
            return;
        }

        _consumedRelease = true;
        try
        {
            if (item != null && _isSampleTarget?.Invoke(Input.mousePosition) == true) _sample?.Invoke(item);
        }
        catch (Exception error)
        {
            // A failed sample read leaves the draft unchanged; the item is still released below without placing it.
            _report?.Invoke($"Sampling {item?.identifier ?? "an item"} failed ({error.GetType().Name}: {error.Message}) " +
                $"at {FirstFrame(error)}.");
        }

        var cancelled = false;
        try { cancelled = NativeTerminalDragAccess.CancelWithoutPlacement(drag); }
        catch { /* Treated as unconfirmed below. */ }
        if (!cancelled) Quarantine(drag);
    }

    protected override bool OnEventUpdate()
    {
        if (_consumedRelease)
        {
            _consumedRelease = false;
            return true;
        }

        return false;
    }

    private void Quarantine(ItemMouseDragHandler drag)
    {
        // Release handlers all run before InputActionManager checks update consumption.
        InputActionManager.current?.actionHandlers.Remove(drag);
        _quarantinedDrag = drag;
    }

    /// <summary>
    /// Gets whether the topmost hit under the pointer, past a dragged item's own ghost, belongs to the window or its
    /// shield. Another window lying over it, such as a focused native window, wins the hit.
    /// </summary>
    internal static bool IsPointerOverWindow(CustomUIWindow window, TreeNodeRender shield) =>
        IsPointerOverWindow(window, shield, out _);

    private static bool IsPointerOverWindow(CustomUIWindow window, TreeNodeRender shield, out GameObject? blocker)
    {
        blocker = null;
        var eventSystem = EventSystem.current;
        if (window == null || shield == null || !window.IsVisible || eventSystem == null) return false;
        var dragItem = ItemMouseDragHandler.current?.GetCurrentItem() as GameItemElement;
        var hits = new List<RaycastResult>();
        eventSystem.RaycastAll(new PointerEventData(eventSystem) { position = Input.mousePosition }, hits);
        foreach (var hit in hits)
        {
            if (dragItem != null ? hit.gameObject.transform.IsChildOf(dragItem.fakeMiddle.rectTransform)
                    : hit.gameObject.GetComponentInParent<GameItemElement>() != null) continue;
            var transform = hit.gameObject.transform;
            if (ReferenceEquals(hit.gameObject, shield.gameObject) || transform.IsChildOf(shield.transform) ||
                transform.IsChildOf(window.root.transform)) return true;
            blocker = hit.gameObject;
            return false;
        }

        return false;
    }

    // Names the hit and a few parents, enough to tell which window or overlay lay on top.
    private static string Describe(GameObject? hit)
    {
        if (hit == null) return "nothing under the pointer";
        var parts = new List<string>();
        for (var current = hit.transform; current != null && parts.Count < 5; current = current.parent) parts.Add(current.name);
        return string.Join(" < ", parts);
    }

    private static string FirstFrame(Exception error)
    {
        var trace = error.StackTrace;
        if (string.IsNullOrEmpty(trace)) return "an unknown frame";
        var end = trace.IndexOf('\n');
        return (end < 0 ? trace : trace.Substring(0, end)).Trim();
    }

    private void OnDisable()
    {
        _manager?.actionHandlers.Remove(this);
    }

    private void OnDestroy()
    {
        OnDisable();
        if (_quarantinedDrag != null)
        {
            var drag = _quarantinedDrag;
            try
            {
                if (!drag.IsDraggingItem || NativeTerminalDragAccess.CancelWithoutPlacement(drag)) _manager?.Add(drag);
            }
            catch { /* The native handler is lost only if the game itself is shutting down. */ }
        }

        _quarantinedDrag = null;
    }
}

/// <summary>
/// The wheel over a sample window adjusts that window, not the held item: the native drag skips its wheel handling in
/// a frame the window claimed the wheel.
/// </summary>
public static class DragWheel
{
    private static int _claimedFrame = -1;

    /// <summary>Gets whether a sample window claimed the wheel in this frame.</summary>
    public static bool IsClaimed => _claimedFrame == Time.frameCount;

    internal static void Claim() => _claimedFrame = Time.frameCount;
}
