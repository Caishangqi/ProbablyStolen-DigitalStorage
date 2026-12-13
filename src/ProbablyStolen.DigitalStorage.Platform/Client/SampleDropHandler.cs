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
    private Func<bool>? _activePage;
    private InputActionManager? _manager;
    private ItemMouseDragHandler? _quarantinedDrag;
    private Action<GameItem, Vector2, Func<bool>>? _sample;
    private Func<Vector2, SampleDropTarget?>? _targetAt;
    private int _binding;
    private Action<string>? _report;

    internal bool HasNativeRelease => _consumedRelease || _quarantinedDrag != null;

    public override List<KeyCode> keyListeners => new List<KeyCode> { ItemMouseDragHandler.current?.key ?? KeyCode.Mouse0 };

    internal void Initialize(CustomUIWindow window, TreeNodeRender shield, Action<GameItem, Vector2, Func<bool>> sample,
        Func<Vector2, SampleDropTarget?> targetAt, Func<bool>? ownsWheel = null, Action<string>? report = null, Func<bool>? activePage = null)
    {
        _binding++;
        _report = report;
        _window = window;
        _shield = shield;
        _sample = sample;
        _targetAt = targetAt;
        _ownsWheel = ownsWheel;
        _activePage = activePage;
    }

    // This handler outranks the native drag (RefreshPriority) and InputActionManager hands every handler the same
    // wheel delta in priority order, so the claim is set before the native drag reads the wheel in the same frame.
    protected override void OnEventMouseScroll(Vector2 scrollDelta)
    {
        var drag = ItemMouseDragHandler.current;
        if (drag == null || !drag.IsDraggingItem || _activePage?.Invoke() == false || _ownsWheel?.Invoke() != true) return;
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
        if (drag == null || _activePage?.Invoke() == false) return;
        if (!keysReleased.Contains(drag.key) || !drag.IsDraggingItem) return;
        var point = (Vector2)Input.mousePosition;
        var item = drag.GetCurrentItem();
        var window = _window;
        var shield = _shield;
        GameObject? blocker = null;
        if (window == null || shield == null || !IsPointerOverWindow(window, shield, point, out blocker))
        {
            if (_report != null && window != null && window.IsVisible && _targetAt?.Invoke(point) != null)
                _report($"Release over the sample area was taken by {Describe(blocker)}.");
            return;
        }

        _consumedRelease = true;
        var binding = _binding;
        var sample = _sample;
        var targetAt = _targetAt;
        var report = _report;
        var source = item?.parentInventory;
        var count = item?.unitCount ?? 0;
        var position = PositionOf(item);
        SampleDropTarget? target = null;
        try { target = targetAt?.Invoke(point); }
        catch (Exception error) { report?.Invoke($"Sample target unavailable ({error.GetType().Name})."); }

        bool CancelPlacement()
        {
            try { return NativeTerminalDragAccess.CancelWithoutPlacement(drag); }
            catch { return false; }
        }

        bool SourceStillValid() => item != null && source != null && count > 0 && position != null &&
            ReferenceEquals(item.parentInventory, source) && (item is not GameItemElement element || !element.IsDestroyed()) &&
            item.unitCount == count && PositionOf(item) == position && source.childItems.Contains(item);

        bool TargetStillValid() => target is { } original && _binding == binding && isActiveAndEnabled &&
            IsPointerOverWindow(window, shield, point, out _) && original.Matches(targetAt?.Invoke(point));

        try
        {
            if (!SampleDropTarget.CompleteRelease(CancelPlacement, SourceStillValid, TargetStillValid,
                    stillValid => sample?.Invoke(item!, point, stillValid))) Quarantine(drag);
        }
        catch (Exception error)
        {
            report?.Invoke($"Sampling failed ({error.GetType().Name}: {error.Message}) at {FirstFrame(error)}.");
        }
    }

    private static (int X, int Y, int Rotation, bool Flip)? PositionOf(GameItem? item) =>
        item?.modifiedShape is { } shape ? (shape.minX, shape.minY, shape.orientation, shape.flipped) : null;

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
        IsPointerOverWindow(window, shield, Input.mousePosition, out _);

    internal static bool IsPointerOverWindow(CustomUIWindow window, TreeNodeRender shield, Vector2 point) =>
        IsPointerOverWindow(window, shield, point, out _);

    private static bool IsPointerOverWindow(CustomUIWindow window, TreeNodeRender shield, Vector2 point, out GameObject? blocker)
    {
        blocker = null;
        var eventSystem = EventSystem.current;
        if (window == null || shield == null || !window.IsVisible || eventSystem == null) return false;
        var dragItem = ItemMouseDragHandler.current?.GetCurrentItem() as GameItemElement;
        var hits = new List<RaycastResult>();
        eventSystem.RaycastAll(new PointerEventData(eventSystem) { position = point }, hits);
        foreach (var hit in hits)
        {
            if (dragItem != null ? hit.gameObject.transform.IsChildOf(dragItem.fakeMiddle.rectTransform)
                    : hit.gameObject.GetComponentInParent<GameItemElement>() != null) continue;
            var transform = hit.gameObject.transform;
            if (!TerminalContentInputShield.Blocks(transform) && (ReferenceEquals(hit.gameObject, shield.gameObject) ||
                transform.IsChildOf(shield.transform) || transform.IsChildOf(window.root.transform))) return true;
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
        _binding++;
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
    private static int _pressClaimedFrame = -1;

    /// <summary>Gets whether a sample window claimed the wheel in this frame.</summary>
    public static bool IsClaimed => _claimedFrame == Time.frameCount;

    /// <summary>Gets whether a terminal claimed the drag's button presses, such as right click, in this frame.</summary>
    public static bool IsPressClaimed => _pressClaimedFrame == Time.frameCount;

    internal static void Claim() => _claimedFrame = Time.frameCount;

    internal static void ClaimPress() => _pressClaimedFrame = Time.frameCount;
}
