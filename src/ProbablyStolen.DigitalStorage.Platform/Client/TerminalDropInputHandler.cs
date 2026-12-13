using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Client.Interaction.Drag;
using ProbablyStolen.DigitalStorage.Platform.Storage;
using UnityEngine;
using UnityEngine.EventSystems;
using GestureButton = ProbablyStolen.DigitalStorage.Client.Interaction.Drag.PointerButton;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

internal enum TerminalDropHighlight { Hidden, Ready, Hover, Pending, Rejected }

internal enum TerminalDropPreviewState { Unavailable, Pending, Accepted, Rejected }

internal readonly struct TerminalDropPreview
{
    private TerminalDropPreview(TerminalDropPreviewState state, GameItem? refusedItem, string? refusal, bool canAttemptOthers = false)
    {
        State = state;
        RefusedItem = refusedItem;
        Refusal = refusal;
        CanAttemptOthers = canAttemptOthers;
    }

    internal TerminalDropPreviewState State { get; }
    internal GameItem? RefusedItem { get; }
    internal string? Refusal { get; }
    internal bool CanAttemptOthers { get; }

    internal static TerminalDropPreview Unavailable() =>
        new(TerminalDropPreviewState.Unavailable, null, null);

    internal static TerminalDropPreview Pending() =>
        new(TerminalDropPreviewState.Pending, null, null);

    internal static bool Matches(TerminalDropPreview preview, bool previewGroup, int previewAmount,
        IReadOnlyList<GameItem> previewItems, IReadOnlyList<int> previewCounts,
        IReadOnlyList<GameItem> items, IReadOnlyList<int> itemCounts, bool groupDrag, int amount)
    {
        if (preview.State == TerminalDropPreviewState.Unavailable || previewGroup != groupDrag ||
            previewAmount != amount || previewItems.Count != items.Count || previewCounts.Count != items.Count ||
            itemCounts.Count != items.Count)
            return false;

        for (var index = 0; index < items.Count; index++)
            if (!ReferenceEquals(items[index], previewItems[index]) || itemCounts[index] != previewCounts[index])
                return false;

        return true;
    }

    internal static TerminalDropPreview ForThrottledObservation(bool groupDrag,
        TerminalDropPreview preview, bool previewGroup, int previewAmount,
        IReadOnlyList<GameItem> previewItems, IReadOnlyList<int> previewCounts,
        IReadOnlyList<GameItem> items, IReadOnlyList<int> itemCounts, int amount) =>
        Matches(preview, previewGroup, previewAmount, previewItems, previewCounts, items, itemCounts, groupDrag, amount)
            ? preview : groupDrag ? Pending() : Unavailable();

    internal static TerminalDropPreview Evaluate(IReadOnlyList<GameItem> items, bool groupDrag, int amount,
        Func<IReadOnlyList<GameItem>, int?, IReadOnlyList<string?>>? storeRefusals, string unknownRefusal)
    {
        if (items == null) throw new ArgumentNullException(nameof(items));
        if (items.Count == 0) return Rejected(null, unknownRefusal);

        var refusals = storeRefusals?.Invoke(items, groupDrag ? null : amount);
        GameItem? firstRefused = null;
        string? firstRefusal = null;
        var accepted = false;
        for (var index = 0; index < items.Count; index++)
        {
            var refusal = refusals == null || index >= refusals.Count ? unknownRefusal : refusals[index];
            accepted |= refusal == null;
            if (refusal == null || firstRefused != null) continue;
            firstRefused = items[index];
            firstRefusal = refusal;
        }

        if (firstRefusal != null)
            return new TerminalDropPreview(TerminalDropPreviewState.Rejected, firstRefused, firstRefusal, groupDrag && accepted);
        return groupDrag ? Pending() : new TerminalDropPreview(TerminalDropPreviewState.Accepted, null, null);
    }

    internal static TerminalDropPreview Rejected(GameItem? item, string refusal) =>
        new(TerminalDropPreviewState.Rejected, item, refusal);
}

/// <summary>Receives native single/group releases before their ordinary inventory placement.</summary>
/// <summary>
/// The liquid side of drags over a terminal grid: a held liquid container pours on a right click, and the wheel sets how
/// much. The terminal takes the right click and the wheel from the native drag only for such a container.
/// </summary>
internal interface ITerminalFluidDrop
{
    /// <summary>
    /// Updates the liquid preview of the dragged items over the grid; returns true when a right click pours, which
    /// takes the right click and the wheel from the native drag.
    /// </summary>
    bool Hover(IReadOnlyList<GameItem> items, bool group);

    /// <summary>Drops the liquid preview once the drag leaves the grid or ends.</summary>
    void Leave();

    /// <summary>Changes the requested amount by wheel notches.</summary>
    void Wheel(float steps);

    /// <summary>Pours the items, whose native drag has already ended with each item back in place.</summary>
    void Pour(IReadOnlyList<GameItem> items, bool group);
}

internal sealed class TerminalDropInputHandler : EmptyActionHandler
{
    private ITerminalFluidDrop? _fluid;
    private bool _fluidTracking;
    private bool _fluidHover;
    private CustomUIWindow? _window;
    private InputActionManager? _manager;
    private Func<bool>? _isCurrentSession;
    private Action<IReadOnlyList<GameItem>>? _storeSelection;
    private Action<GameItem, int>? _storeSingle;
    private Func<IReadOnlyList<GameItem>, int?, IReadOnlyList<string?>>? _storeRefusals;
    private Func<long>? _sourceRevision;
    private long _previewSourceRevision;
    private const string UnknownRefusal = "terminal_storage_unsupported_item";
    private GameItemElement[] _groupSelection = Array.Empty<GameItemElement>();
    private GameItem[] _groupItems = Array.Empty<GameItem>();
    private Action<TerminalDropHighlight>? _setHighlight;
    private Func<bool>? _isOverDropArea;
    private Func<bool>? _isLoadingContent;
    private Func<bool>? _blocksIdleContentInput;
    private TerminalDiagnostics? _diagnostics;
    private Action<int, GameItem?, string?, bool, bool>? _showHint;
    private bool _hintVisible;
    private bool _consumedRelease;
    private TerminalDropPreview _preview;
    private GameItem[] _previewItems = Array.Empty<GameItem>();
    private int[] _previewCounts = Array.Empty<int>();
    private int _previewAmount;
    private bool _previewGroup;
    private int _releaseFrame = -1;
    private float _nextObservation;
    private string _lastObservation = string.Empty;
    private string _hitDetails = "none";
    private Func<PointerGesture, float?, bool>? _gesture;
    private Func<bool>? _allowsPrimaryClick;
    private readonly PrimaryClickGate _primaryClicks = new();
    private bool _ownsGesture;
    private KeyCode _gestureKey;
    private int _consumedGestureFrame = -1;

    internal bool OwnsGesture => _ownsGesture;

    internal void SetFluidDrop(ITerminalFluidDrop? fluid)
    {
        LeaveFluid();
        _fluid = fluid;
    }

    private void LeaveFluid()
    {
        _fluidHover = false;
        if (!_fluidTracking) return;
        _fluidTracking = false;
        _fluid?.Leave();
    }
    internal bool SuppressesViewInput => _ownsGesture || _consumedGestureFrame == Time.frameCount;
    internal bool SuppressesPrimaryClick => _primaryClicks.SuppressesClick(_ownsGesture,
        _ownsGesture && _allowsPrimaryClick?.Invoke() == true, _consumedGestureFrame == Time.frameCount);

    internal void SetGestureHandler(Func<PointerGesture, float?, bool>? gesture, Func<bool>? allowsPrimaryClick = null)
    {
        CancelGesture();
        _gesture = gesture;
        _allowsPrimaryClick = gesture == null ? null : allowsPrimaryClick;
    }

    public override List<KeyCode> keyListeners => new[]
    {
        ItemMultiSelectHandler.current?.key ?? KeyCode.Mouse0,
        ItemMouseDragHandler.current?.key ?? KeyCode.Mouse0,
        KeyCode.Mouse1
    }.Distinct().ToList();

    internal void Initialize(CustomUIWindow window, Func<bool> isCurrentSession,
        Action<IReadOnlyList<GameItem>> storeSelection, Action<GameItem, int> storeSingle,
        Func<IReadOnlyList<GameItem>, int?, IReadOnlyList<string?>> storeRefusals, Func<long> sourceRevision,
        TerminalDiagnostics? diagnostics, Action<int, GameItem?, string?, bool, bool> showHint,
        Action<TerminalDropHighlight> setHighlight, Func<bool> isOverDropArea, Func<bool> isLoadingContent,
        Func<bool> blocksIdleContentInput)
    {
        ResetPreview();
        _window = window;
        _isCurrentSession = isCurrentSession;
        _storeSelection = storeSelection;
        _storeSingle = storeSingle;
        _storeRefusals = storeRefusals;
        _sourceRevision = sourceRevision;
        _setHighlight = setHighlight;
        _isOverDropArea = isOverDropArea;
        _isLoadingContent = isLoadingContent;
        _blocksIdleContentInput = blocksIdleContentInput;
        _diagnostics = diagnostics;
        _showHint = showHint;
        _diagnostics?.Record("input_created", "awaiting_registration=true");
    }

    private bool IsCurrent => _window != null && _window.IsVisible && _isCurrentSession?.Invoke() == true;

    private void Start() => EnsureRegistered();

    internal void EnsureRegistered()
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
        if (manager.Add(this))
        {
            _diagnostics?.Record("input_registered", $"priority={priority} handlers={manager.actionHandlers.Count}");
        }
    }

    protected override bool OnEventInit()
    {
        var group = ItemMultiSelectHandler.current;
        var single = ItemMouseDragHandler.current;
        if (group == null && single == null) return false;
        var nativePriority = Math.Max(group?.priority ?? int.MinValue, single?.priority ?? int.MinValue);
        var tooltipPriority = ItemTooltipHandler.current?.priority ?? int.MinValue;
        priority = Math.Max(nativePriority, tooltipPriority) == int.MaxValue
            ? int.MaxValue : Math.Max(nativePriority, tooltipPriority) + 1;
        _diagnostics?.Record("input_initialized", $"priority={priority} group_priority={group?.priority} single_priority={single?.priority} tooltip_priority={tooltipPriority}");
        return true;
    }

    private void RefreshPriority()
    {
        var groupPriority = ItemMultiSelectHandler.current?.priority ?? int.MinValue;
        var singlePriority = ItemMouseDragHandler.current?.priority ?? int.MinValue;
        var tooltipPriority = ItemTooltipHandler.current?.priority ?? int.MinValue;
        var max = Math.Max(Math.Max(groupPriority, singlePriority), tooltipPriority);
        priority = max == int.MaxValue ? int.MaxValue : max + 1;
    }

    private GameItem[] DraggedItems(out bool groupDrag, out int amount)
    {
        var group = ItemMultiSelectHandler.current;
        groupDrag = group?.IsGroupDragging == true;
        amount = 0;
        if (groupDrag)
        {
            // Keep the normal grid order and include selected roots outside the shop inventory walk.
            var selection = NativeTerminalDragAccess.GetGroupItems(group!);
            if (selection.Count == 0 || !selection.SequenceEqual(_groupSelection))
            {
                _groupSelection = selection.ToArray();
                var inShop = EmporiumEntry.Instance is { } store
                    ? StoredScans.Everything(store).Where(group!.IsGroupDraggingItem) : Enumerable.Empty<GameItem>();
                _groupItems = inShop.Concat(_groupSelection).Distinct().ToArray();
            }

            return _groupItems;
        }

        if (_groupSelection.Length > 0)
        {
            _groupSelection = Array.Empty<GameItemElement>();
            _groupItems = Array.Empty<GameItem>();
        }

        var single = ItemMouseDragHandler.current;
        if (single?.IsDraggingItem == true && single.GetCurrentItem() is GameItem item)
        {
            amount = NativeTerminalDragAccess.GetAmount(single);
            return new[] { item };
        }

        return Array.Empty<GameItem>();
    }

    private static PointerGesture Gesture(PointerGesturePhase phase, GestureButton button, Vector3 position,
        Vector3 delta = default, float wheel = 0f) => new(phase, button, new PointerPoint(position.x, position.y),
        delta.x, delta.y, wheel,
        Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift),
        Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt),
        Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl));

    protected override void OnEventPress(ISet<KeyCode> keysPressed)
    {
        if (_fluidHover && keysPressed.Contains(KeyCode.Mouse1) && IsCurrent)
        {
            PourDragged();
            return;
        }
        if (_ownsGesture)
        {
            if (keysPressed.Contains(KeyCode.Mouse1))
                _gesture?.Invoke(Gesture(PointerGesturePhase.Press, GestureButton.Secondary, Input.mousePosition), null);
            return;
        }
        var key = ItemMultiSelectHandler.current?.key ?? ItemMouseDragHandler.current?.key ?? KeyCode.Mouse0;
        if (!keysPressed.Contains(key) || _gesture == null || !IsCurrent || _window == null ||
            !NativeWindowLayer.AllowsTerminalGesture(_window, Input.mousePosition) ||
            ItemMouseDragHandler.current?.GetCurrentItem() != null ||
            ItemMultiSelectHandler.current?.IsGroupDragging == true) return;
        var threshold = ItemMultiSelectHandler.current?.dragThreshold;
        _ownsGesture = _gesture(Gesture(PointerGesturePhase.Press, GestureButton.Primary, Input.mousePosition), threshold);
        if (_ownsGesture)
        {
            _primaryClicks.BeginPress();
            _gestureKey = key;
        }
    }

    protected override void OnEventMouseMove(Vector3 position, Vector3 delta)
    {
        if (_ownsGesture) _gesture?.Invoke(Gesture(PointerGesturePhase.Move, GestureButton.Primary, position, delta), null);
    }

    protected override void OnEventMouseScroll(Vector2 delta)
    {
        if (_fluidHover && !_ownsGesture && ItemMouseDragHandler.current?.IsDraggingItem == true)
        {
            DragWheel.Claim();
            _fluid?.Wheel(delta.y);
            return;
        }
        if (_ownsGesture && !TerminalContentInputShield.IsTopmostAt(Input.mousePosition))
            _gesture?.Invoke(Gesture(PointerGesturePhase.Wheel, GestureButton.Primary, Input.mousePosition,
                wheel: delta.y), null);
    }

    protected override void OnEventReset() => CancelGesture();

    private void CancelGesture()
    {
        if (_ownsGesture)
        {
            _primaryClicks.Invalidate();
            _gesture?.Invoke(Gesture(PointerGesturePhase.Cancel, GestureButton.Primary, Input.mousePosition), null);
        }
        _ownsGesture = false;
    }

    protected override void OnEventRelease(ISet<KeyCode> keysReleased)
    {
        if (!IsCurrent)
        {
            CancelGesture();
            if (_isLoadingContent?.Invoke() == true) CancelLoadingRelease(keysReleased);
            return;
        }
        if (_ownsGesture && keysReleased.Contains(_gestureKey))
        {
            _releaseFrame = Time.frameCount;
            var allowedClick = _allowsPrimaryClick?.Invoke() == true;
            _ownsGesture = false;
            var consumed = _gesture?.Invoke(Gesture(PointerGesturePhase.Release, GestureButton.Primary,
                Input.mousePosition), null) == true;
            _consumedRelease = _primaryClicks.CompleteRelease(allowedClick, consumed);
            if (_consumedRelease) _consumedGestureFrame = Time.frameCount;
            return;
        }
        var group = ItemMultiSelectHandler.current;
        var single = ItemMouseDragHandler.current;
        var items = DraggedItems(out var groupDrag, out var amount);
        var key = groupDrag ? group!.key : single?.key ?? group?.key ?? KeyCode.Mouse0;
        if (!keysReleased.Contains(key)) return;

        _releaseFrame = Time.frameCount;
        var target = PointerTarget(items);
        _diagnostics?.Record("release",
            $"mode={(groupDrag ? "group" : items.Length > 0 ? "single" : "idle")} selected={items.Length} amount={amount} target={target} current={IsCurrent} hit={_hitDetails}");
        if (!IsCurrent || items.Length == 0 || !TerminalDropRelease.IsOwned(target)) return;

        _consumedRelease = true;
        ClearHint();
        ResetPreview();
        _setHighlight?.Invoke(TerminalDropHighlight.Hidden);
        try
        {
            // Group cancellation restores ghosts; the single bridge also clears stale native placement.
            var cancelled = groupDrag ? group!.Cancel() : single != null && NativeTerminalDragAccess.CancelWithoutPlacement(single);
            _diagnostics?.Record("drop_dispatch", $"mode={(groupDrag ? "group" : "single")} selected={items.Length} amount={amount} native_cancelled={cancelled} target={target}");
            if (!cancelled || target != "terminal") return;
            if (groupDrag) _storeSelection?.Invoke(items);
            else _storeSingle?.Invoke(items[0], amount);
        }
        catch
        {
            // Do not let a failed terminal release fall through into a second native placement.
            _diagnostics?.Record("drop_failed", "native_fallback=false");
        }
    }

    /// <summary>
    /// Pours the held liquid containers. The native drag ends first, with each container back where it was, so the
    /// liquid moves the way it does for any container at rest; the right click is claimed so the drag's flip or rotation
    /// is skipped in this frame.
    /// </summary>
    private void PourDragged()
    {
        DragWheel.ClaimPress();
        var group = ItemMultiSelectHandler.current;
        var single = ItemMouseDragHandler.current;
        var items = DraggedItems(out var groupDrag, out _);
        LeaveFluid();
        ResetPreview();
        ClearHint();
        _setHighlight?.Invoke(TerminalDropHighlight.Hidden);
        if (items.Length == 0) return;
        try
        {
            var cancelled = groupDrag ? group!.Cancel() : single != null && NativeTerminalDragAccess.CancelWithoutPlacement(single);
            _diagnostics?.Record("pour_dispatch", $"mode={(groupDrag ? "group" : "single")} selected={items.Length} native_cancelled={cancelled}");
            if (cancelled) _fluid?.Pour(items, groupDrag);
        }
        catch
        {
            _diagnostics?.Record("pour_failed", "native_fallback=false");
        }
    }

    private void CancelLoadingRelease(ISet<KeyCode> keysReleased)
    {
        var group = ItemMultiSelectHandler.current;
        var single = ItemMouseDragHandler.current;
        try
        {
            if (group?.IsGroupDragging == true && keysReleased.Contains(group.key))
            {
                var target = PointerTarget(NativeTerminalDragAccess.GetGroupItems(group));
                TerminalDropRelease.CancelOwned(target, group.Cancel, ref _consumedRelease);
            }
            else if (single?.IsDraggingItem == true && keysReleased.Contains(single.key))
            {
                var dragged = single.GetCurrentItem() is GameItem item ? new[] { item } : Array.Empty<GameItem>();
                TerminalDropRelease.CancelOwned(PointerTarget(dragged),
                    () => NativeTerminalDragAccess.CancelWithoutPlacement(single), ref _consumedRelease);
            }
        }
        catch (Exception error)
        {
            _diagnostics?.Record("blocked_drop_cancel_failed", $"error={error.GetType().Name}");
        }
    }

    private string PointerTarget(IReadOnlyList<GameItem> dragged)
    {
        _hitDetails = "none";
        if (_window == null || EventSystem.current == null) return "no_event_system";
        var canvas = _window.root.GetComponentInParent<Canvas>();
        var camera = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        if (!RectTransformUtility.RectangleContainsScreenPoint(_window.Rect, Input.mousePosition, camera)) return "outside";
        var skippedGhosts = 0;
        var hits = new List<RaycastResult>();
        EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = Input.mousePosition }, hits);
        foreach (var hit in hits)
        {
            if (dragged.OfType<GameItemElement>().Any(item =>
                hit.gameObject.transform.IsChildOf(item.fakeMiddle.rectTransform)))
            {
                skippedGhosts++;
                continue;
            }

            _hitDetails = $"module:{hit.module?.GetType().Name},order:{hit.sortingOrder},layer:{hit.sortingLayer},depth:{hit.depth},ghosts:{skippedGhosts}";
            if (!hit.gameObject.transform.IsChildOf(_window.root.transform)) return "blocked";
            if (TerminalContentInputShield.Blocks(hit.gameObject.transform)) return "blocked";
            // A native inventory drawn inside the window (the embedded module bay) takes its own drops, resolved the
            // way RenderHandler.RaycastFindParentElement does: the first hit node's element chain. A native inventory
            // shown while this handler answers drops must keep its own drop.
            if (hit.gameObject.GetComponent<TreeNodeRender>()?.FindParentElement<GameInventory>() != null) return "native";
            return (_isOverDropArea?.Invoke() ??
                RectTransformUtility.RectangleContainsScreenPoint(_window.ContentRoot, Input.mousePosition, camera))
                ? "terminal" : "frame";
        }

        return "no_hit";
    }

    private void LateUpdate()
    {
        EnsureRegistered();
        RefreshPriority();
        if (!IsCurrent)
        {
            CancelGesture();
            LeaveFluid();
            ResetPreview();
            ClearHint();
            _setHighlight?.Invoke(TerminalDropHighlight.Hidden);
            return;
        }

        var items = DraggedItems(out var groupDrag, out var amount);
        var key = groupDrag ? ItemMultiSelectHandler.current!.key : ItemMouseDragHandler.current?.key ?? KeyCode.Mouse0;
        if (items.Length > 0 && _fluid != null && PointerTarget(items) == "terminal")
        {
            _fluidTracking = true;
            _fluidHover = _fluid.Hover(items, groupDrag);
        }
        else LeaveFluid();
        if (Input.GetKeyUp(key) && _releaseFrame != Time.frameCount)
        {
            _diagnostics?.Record("release_unobserved", $"registered={_manager?.actionHandlers.Contains(this)} priority={priority}");
        }

        var sourceRevision = _sourceRevision?.Invoke() ?? 0;
        if (_previewSourceRevision != sourceRevision)
        {
            _previewSourceRevision = sourceRevision;
            ResetPreview();
        }
        if (Time.unscaledTime < _nextObservation)
        {
            var throttledTarget = items.Length > 0 ? PointerTarget(items) : "idle";
            var itemCounts = GetUnitCounts(items);
            var preview = TerminalDropPreview.ForThrottledObservation(groupDrag, _preview, _previewGroup,
                _previewAmount, _previewItems, _previewCounts, items, itemCounts, amount);
            ApplyFeedback(items.Length, throttledTarget, preview);
            return;
        }

        _nextObservation = Time.unscaledTime + 0.15f;
        var target = items.Length > 0 ? PointerTarget(items) : "idle";
        var observation = $"mode={(groupDrag ? "group" : items.Length > 0 ? "single" : "idle")} selected={items.Length} amount={amount} target={target} capacity_preview={(groupDrag ? "pending" : "simulated")}";
        if (observation != _lastObservation)
        {
            _diagnostics?.Record("hover", $"{observation} hit={_hitDetails}");
            _lastObservation = observation;
        }

        if (items.Length == 0)
        {
            ResetPreview();
            ClearHint();
            _setHighlight?.Invoke(TerminalDropHighlight.Hidden);
            return;
        }

        var currentCounts = GetUnitCounts(items);
        if (target == "terminal")
        {
            // Native reconstruction can create render objects. Cache only this gesture's hint, never its commit.
            _previewItems = items;
            _previewCounts = currentCounts;
            _previewGroup = groupDrag;
            _previewAmount = amount;
            try
            {
                _preview = TerminalDropPreview.Evaluate(items, groupDrag, amount, _storeRefusals, UnknownRefusal);
            }
            catch
            {
                _preview = TerminalDropPreview.Rejected(items[0], UnknownRefusal);
                _diagnostics?.Record("preview_failed", "inventory_unchanged=true");
            }
        }

        ApplyFeedback(items.Length, target, _preview);
    }

    private void ApplyFeedback(int count, string target, TerminalDropPreview preview)
    {
        if (count == 0)
        {
            ResetPreview();
            ClearHint();
            _setHighlight?.Invoke(TerminalDropHighlight.Hidden);
            return;
        }

        if (preview.State == TerminalDropPreviewState.Unavailable)
        {
            ClearHint();
            _setHighlight?.Invoke(TerminalDropHighlight.Hidden);
            return;
        }

        var highlight = preview.State switch
        {
            TerminalDropPreviewState.Accepted => target == "terminal" ? TerminalDropHighlight.Hover : TerminalDropHighlight.Ready,
            TerminalDropPreviewState.Rejected => TerminalDropHighlight.Rejected,
            _ => target == "terminal" ? TerminalDropHighlight.Pending : TerminalDropHighlight.Ready
        };
        _setHighlight?.Invoke(highlight);
        if (target == "terminal")
        {
            _showHint?.Invoke(count, preview.RefusedItem, preview.Refusal,
                preview.State == TerminalDropPreviewState.Pending, preview.CanAttemptOthers);
            _hintVisible = true;
        }
        else ClearHint();
    }

    private static int[] GetUnitCounts(GameItem[] items)
    {
        var counts = new int[items.Length];
        for (var index = 0; index < items.Length; index++) counts[index] = items[index].unitCount;
        return counts;
    }

    private void ResetPreview()
    {
        _previewItems = Array.Empty<GameItem>();
        _previewCounts = Array.Empty<int>();
        _preview = TerminalDropPreview.Unavailable();
    }

    private void ClearHint()
    {
        if (_hintVisible)
        {
            _showHint?.Invoke(0, null, null, false, false);
            _hintVisible = false;
        }
    }

    protected override bool OnEventUpdate()
    {
        if (_consumedRelease)
        {
            _consumedRelease = false;
            return true;
        }

        if (!IsCurrent) return _blocksIdleContentInput?.Invoke() == true &&
            ItemMouseDragHandler.current?.GetCurrentItem() == null && ItemMultiSelectHandler.current?.HasSelection != true;
        if (_ownsGesture) return true;

        // Unity controls use EventSystem independently. Suppress idle native clicks/hover behind this window.
        // Active native drags keep their updates so their ghosts, rotation and quantity controls still work.
        var activeDrag = DraggedItems(out _, out _).Length > 0 ||
            ItemMouseDragHandler.current?.GetCurrentItem() != null || ItemMultiSelectHandler.current?.HasSelection == true;
        var pointerTarget = PointerTarget(Array.Empty<GameItem>());
        if (!activeDrag && !_hintVisible && (pointerTarget is "terminal" or "frame"))
        {
            OverlayHandler.current?.HideTooltip();
        }
        return IsCurrent && !activeDrag && (pointerTarget is "terminal" or "frame");
    }

    private void OnDisable()
    {
        CancelGesture();
        ResetPreview();
        ClearHint();
        _setHighlight?.Invoke(TerminalDropHighlight.Hidden);
    }

    private void OnDestroy()
    {
        OnDisable();
        _manager?.actionHandlers.Remove(this);
        _diagnostics?.Record("input_destroyed", "registered=false");
    }
}
