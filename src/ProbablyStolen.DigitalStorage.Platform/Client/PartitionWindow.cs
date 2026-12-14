using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Interaction.Drag;
using ProbablyStolen.DigitalStorage.Client.Interaction.Slots;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Partition;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Client.Terminal.Search;
using ProbablyStolen.DigitalStorage.Client.Workbench;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Platform.Client.Drag;
using ProbablyStolen.DigitalStorage.Platform.Client.Rules;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.DisplaySettings;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using UnityEngine;
using UnityEngine.UI;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>
/// Edits the rule slots of the workbench cell on one grid, for item and fluid cells alike: samples dropped on a cell,
/// selection, marquee, dragging to move, right click to delete, middle click to duplicate, and a double click that
/// opens the slot's own page. What a cell holds and how a change is stored belong to the cell's board.
/// </summary>
internal sealed partial class PartitionWindow : TerminalWindowHost, ISlotDockActions, ITerminalSampleSink, ITerminalFluidSampleSink
{
    private const int Columns = TerminalWindowMetrics.Columns;
    private const float Gap = 3f;
    private const float CountWidth = 110f;
    private static PartitionWindow? _current;
    private readonly ModText _text;
    private readonly TerminalSearchService _search;
    private readonly GameItem _cell;
    private readonly Action<string> _log;
    private readonly PartitionSession _session;
    private readonly IPartitionBoard _board;
    private readonly SlotGestureArbiter _pointer = new();
    private readonly SlotSelection _selection = new();
    private readonly SlotPointerBackCoordinator _pointerBack;
    private readonly SlotHoverHintCoordinator _hoverHint;
    private SlotLoreTooltip? RuleTooltip => _overview?.Tooltip;
    private CustomUIWindow? _window;
    private OverviewControls? _overview;
    private RectTransform? _body => _overview?.Body;
    private UiItemGrid? _grid => _overview?.Slots?.Grid;
    private Image? _gridRange => _overview?.Slots?.GridRange;
    private TerminalScrollbar? _scrollbar => _overview?.Slots?.Scrollbar;
    private int _scrollRow => _overview?.ScrollRow ?? 0;
    private int _refused = -1;
    // The landing of a terminal sample held over the grid, for a target cell and the detail modifier.
    private (Func<int, bool, int> Landing, bool Detailed)? _terminalSampleHover;
    private DragGhostView? _ghost => _overview?.DragGhost;
    private TerminalSelectionBandView? _band => _overview?.Band;
    private PointerPoint _marqueeOrigin;
    private bool _rendering;
    private bool _overviewRedrawPending;
    private float _retryOverviewAt;
    private int? _overviewRedrawRow;
    private PixelWindow? _workbenchWindow;
    private readonly GameItem? _workbench;
    private int _target = -1;
    private int _generation;
    private string? _messageKey;
    private object[] _messageArgs = Array.Empty<object>();

    private PartitionWindow(TerminalRegistry registry, ModText text, GameItem cell, ITerminalViewSettings view,
        TerminalSearchService search, CategoryLog log, ButtonIcons icons, UiMetricsService slotMetrics,
        Func<PartitionWindow, IPartitionBoard> createBoard)
        : base(registry, text, view, () => false, log, null, icons, slotMetrics)
    {
        _text = text;
        _search = search;
        _cell = cell;
        _log = log.Sink(LogVerbosity.Warning, "partition_window");
        _session = new PartitionSession(cell);
        _pointerBack = new SlotPointerBackCoordinator(_pointer, _selection);
        _hoverHint = new SlotHoverHintCoordinator(ShowRuleHint, HideRuleHint);
        _workbench = cell.parentInventory?.GetParentItem();
        _workbenchWindow = _workbench?.contentWindow;
        _board = createBoard(this);
    }

    /// <summary>Opens the editor for a cell, closing any other partition editor first.</summary>
    /// <remarks>A fluid cell keeps rule slots tied to its buckets, so it opens with the fluid board.</remarks>
    internal static void Open(ModText text, GameItem cell, ITerminalViewSettings view, TerminalSearchService search,
        CategoryLog log, ButtonIcons icons, UiMetricsService slotMetrics)
    {
        if (CustomUIManager.Instance == null) return;
        if (!icons.Ready)
        {
            icons.ShowUnavailable(text);
            return;
        }
        CloseCurrent();
        var trace = log.Sink(LogVerbosity.Verbose, "terminal_trace");
        PartitionWindow window;
        if (ReferenceEquals(CellFamily.Of(cell.identifier), CellFamily.Fluids))
        {
            var registry = FluidPartitionTerminalFeature.CreateRegistry((IConfigManager)view, trace,
                owner => new PartitionTerminalView((PartitionWindow)owner),
                context => ((PartitionWindow)context.Window).ClearSlots(),
                owner => new DisplaySettingsScreen((PartitionWindow)owner), PartitionSlotActions.Instance);
            window = new PartitionWindow(registry, text, cell, view, search, log, icons, slotMetrics,
                owner => new FluidPartitionBoard(owner, text, cell, log));
        }
        else
        {
            var registry = PartitionTerminalFeature.CreateRegistry((IConfigManager)view, trace,
                owner => new PartitionTerminalView((PartitionWindow)owner),
                context => ItemBoardOf(context).Mode,
                context => ItemBoardOf(context).ToggleMode(),
                context => ((PartitionWindow)context.Window).ClearSlots(),
                owner => new DisplaySettingsScreen((PartitionWindow)owner), PartitionSlotActions.Instance);
            window = new PartitionWindow(registry, text, cell, view, search, log, icons, slotMetrics,
                owner => new ItemPartitionBoard(owner, text, cell, icons, log));
        }
        _current = window;
        window.Open();
    }

    private static ItemPartitionBoard ItemBoardOf(TerminalContext context) =>
        (ItemPartitionBoard)((PartitionWindow)context.Window)._board;

    /// <summary>Closes the editor when it edits this cell, discarding its draft; used when the cell leaves the workbench.</summary>
    internal static void CloseFor(GameItem cell)
    {
        if (_current != null && _current._session.Accepts(cell)) _current.Close();
    }

    internal static void CloseForStored(ProbablyStolen.DigitalStorage.Platform.Events.ItemStored entry)
    {
        if (_current is { } current && (entry.Contains(current._cell) ||
            current._workbench is { } workbench && entry.Contains(workbench))) current.Close();
    }

    /// <summary>Closes any open editor, discarding its draft.</summary>
    internal static new void CloseCurrent() => _current?.Close();

    internal static void InvalidateSamples()
    {
        if (_current?._board is not ItemPartitionBoard board) return;
        board.InvalidateSamples();
        _current.Render();
    }

    /// <summary>
    /// Closes the editor when its workbench window hides (PixelWindow.Hide, the single path of the close button,
    /// WindowsHandler, a drag of the workbench and Destroy; reported by a Harmony postfix).
    /// </summary>
    internal static void OnWindowHidden(PixelWindow window)
    {
        if (_current is { } current && current._session.IsActive && ReferenceEquals(current._workbenchWindow, window))
            current.Close();
    }

    /// <summary>
    /// Closes the editor when its cell is picked up. A native drag keeps the item in its slot until it is dropped
    /// (ItemMouseDragHandler.StartDrag), so the slot's removal callback fires only then; reported by a Harmony postfix.
    /// </summary>
    internal static void OnDragStarted(ItemMouseDragHandler drag)
    {
        if (_current is { } current && current._session.IsActive && drag.IsDraggingItem &&
            ReferenceEquals(drag.GetCurrentItem(), current._cell))
            current.Close();
    }

    /// <summary>Gets whether the editor still edits its cell.</summary>
    internal bool SessionActive => _session.IsActive;

    /// <summary>Gets the search that filters the window's dropdowns.</summary>
    internal TerminalSearchService Search => _search;

    /// <summary>Gets the dropdown of the grid page, or null.</summary>
    internal PopupDropdown? OverviewDropdown => _overview?.Dropdown;

    /// <summary>Gets the width of the grid with its scrollbar, which slot pages use too.</summary>
    internal float BodyWidth => GridWidth + TerminalWindowMetrics.ScrollbarGap + TerminalWindowMetrics.ScrollbarWidth;

    /// <summary>Gets the shown window, or null while it is closed.</summary>
    internal CustomUIWindow? ShownWindow => _window;

    /// <summary>Gets whether the grid is being redrawn.</summary>
    internal bool IsRendering => _rendering;

    private bool EditingSlot => _board.SlotScreen != null;

    private bool SlotScreenShown => _board.SlotScreen is { } screen && IsTopScreen(screen);

    internal void Close()
    {
        if (_window != null && _window.IsAlive) _window.Close();
        else if (_session.IsActive)
        {
            _session.End();
            if (ReferenceEquals(_current, this)) _current = null;
        }
    }

    /// <summary>Redraws the slot page while it is shown, otherwise the grid.</summary>
    internal void Render()
    {
        if (_window == null || _rendering) return;
        PartitionViewRefreshCoordinator.Refresh(EditingSlot, SlotScreenShown, RenderOverview, RefreshDetailScreen);
    }

    private void RenderOverview()
    {
        if (_window == null || _rendering) return;
        _overviewRedrawPending = true;
        if (_body == null || !_window.IsVisible || InSubScreen || Time.unscaledTime < _retryOverviewAt ||
            HasOverviewGesture || IsContentPress(_body) || _terminalSampleHover != null ||
            ItemMouseDragHandler.current?.IsDraggingItem == true || ItemMultiSelectHandler.current?.IsGroupDragging == true) return;

        _rendering = true;
        try
        {
            if (!RenderBody()) _retryOverviewAt = Time.unscaledTime + 0.25f;
        }
        finally { _rendering = false; }
    }

    private bool RenderBody()
    {
        if (_window == null || _overview is not { Body: { } body, Slots: { } previous } controls) return false;
        var window = _window;
        OverviewGrid? candidate = null;
        var closePopup = controls.Dropdown?.IsAnchoredIn(previous.Root) == true;
        var replaced = UiStaging.TryReplace(body, previous.Root, "partition_grid", root =>
        {
            candidate = new OverviewGrid(root, _overviewRedrawRow ?? previous.ScrollRow);
            BuildOverview(new UiComposition(window, root), controls, candidate);
        }, () => LayoutRebuilder.ForceRebuildLayoutImmediate(body), _ => controls.Slots = candidate, _log);
        if (!replaced) return false;
        _overviewRedrawPending = false;
        _overviewRedrawRow = null;
        _generation++;
        if (closePopup) controls.Dropdown?.Close();
        _selection.Retain(slot => _board.IdAt(slot) != null);
        EndRuleDrag();
        ApplyTones();
        RefreshStatus();
        RefreshButtons();
        return true;
    }

    /// <summary>Updates the slot count and the status line without redrawing the grid.</summary>
    internal void RefreshStatus() => RefreshStatus(_overview, EditingSlot);

    private void RefreshStatus(OverviewControls? controls, bool editingSlot)
    {
        controls?.Count?.SetText(_board.CountText());
        controls?.Status?.SetText(_messageKey != null ? _text.Get(_messageKey, _messageArgs)
            : !editingSlot ? _board.IdleNote() ?? string.Empty
            : string.Empty);
    }

    private static void SetWidth(UiControl control, float width)
    {
        var layout = control.Root.GetComponent<LayoutElement>() ?? control.Root.AddComponent<LayoutElement>();
        // Outranks a text's own preferred width (TMP layout priority 1), so long text wraps or is cut instead.
        layout.layoutPriority = 2;
        layout.minWidth = layout.preferredWidth = width;
        layout.flexibleWidth = 0f;
    }

    /// <summary>Shows a message on the status line.</summary>
    internal void Message(string key, params object[] args)
    {
        _messageKey = key;
        _messageArgs = args;
        RefreshStatus();
    }

    /// <summary>Clears the status line message without redrawing.</summary>
    internal void ClearMessage() => _messageKey = null;

    private int VisibleRows => _overview?.Slots?.Rows ?? TerminalWindowMetrics.Rows;

    private float GridWidth => TerminalWindowMetrics.GetGridWidth(Metrics);

    private int Visible => Columns * VisibleRows;

    private int MaxScroll => MaxScrollFor(VisibleRows);

    private int MaxScrollFor(int rows) => Math.Max(0, (_board.Capacity + Columns - 1) / Columns - rows);

    private void BuildOverview(UiComposition builder, OverviewControls owner, OverviewGrid controls)
    {
        controls.Rows = Rows;
        controls.ScrollRow = Math.Max(0, Math.Min(MaxScrollFor(controls.Rows), controls.ScrollRow));
        var visible = Columns * controls.Rows;
        builder.BeginRow(TerminalWindowMetrics.ScrollbarGap);

        var slot = Metrics.SlotPixels;
        builder.BeginGrid(Columns, slot, slot, spacing: TerminalWindowMetrics.CellSpacing);
        var grid = new UiItemGrid(_board.Pictures, showBadge: false, Metrics);
        controls.Grid = grid;
        // Presses, drags and releases are read every frame (Tick); a button click alone cannot tell a drag apart.
        grid.Build(builder, visible, _ => { }, clickTint: false);
        // Slot drags must not reach the window's drag handler.
        for (var index = 0; index < visible; index++)
            if (grid.Button(index) is { } button) NativeWindowLayer.BlockWindowDrag(button.Root);
        builder.End();
        controls.Scrollbar = TerminalScrollbar.Create(builder.CurrentContainer, TerminalWindowMetrics.ScrollbarWidth,
            TerminalWindowMetrics.GetGridHeight(Metrics, controls.Rows), TerminalWindowMetrics.ScrollbarHandle, row =>
            {
                if (!ReferenceEquals(_overview, owner) || !ReferenceEquals(owner.Slots, controls)) return;
                _pointer.Cancel();
                EndRuleDrag();
                controls.ScrollRow = row;
                _overviewRedrawRow = null;
                FillGrid();
            });
        builder.End();
        controls.GridRange = grid.CreateDropHighlight(GridWidth, TerminalWindowMetrics.GetGridHeight(Metrics, controls.Rows));
        FillGrid(controls);
    }

    private void FillGrid()
    {
        if (_overview?.Slots is not { } slots) return;
        _hoverHint.Hide();
        FillGrid(slots);
    }

    private void FillGrid(OverviewGrid controls)
    {
        if (controls.Grid is not { } grid) return;
        controls.Hints.Clear();
        controls.HintBuilders.Clear();
        controls.RuleIds.Clear();
        controls.Scrollbar?.SetRange(MaxScrollFor(controls.Rows), controls.Rows, controls.ScrollRow);
        for (var index = 0; index < Columns * controls.Rows; index++)
        {
            var slot = controls.ScrollRow * Columns + index;
            var id = _board.IdAt(slot);
            if (id == null)
            {
                grid.SetEmpty(index, interactable: slot < _board.Capacity);
            }
            else
            {
                var picture = _board.PictureAt(slot);
                grid.SetEntry(index, picture, showPicture: picture != null, interactable: true, badgeText: null);
                var tip = _board.TipAt(slot);
                tip.Section(_text.Get("partition_hint_title"))
                    .Hint(_text.Get("partition_hint_left"))
                    .Hint(_text.Get("slot_hint_double"))
                    .Hint(_text.Get("partition_hint_right"));
                if (_board.CanAdd) tip.Hint(_text.Get("partition_hint_middle"));
                controls.RuleIds[slot] = id;
                controls.HintBuilders[index] = tip;
                controls.Hints[index] = tip.Build();
            }
        }

        if (ReferenceEquals(_overview?.Slots, controls)) ApplyTones();
    }

    private int SlotOf(int index) => _scrollRow * Columns + index;

    private void ApplyTones()
    {
        if (_grid == null) return;
        var source = _pointer.IsDragging ? _pointer.SourceSlot : -1;
        for (var index = 0; index < Visible; index++)
        {
            var slot = SlotOf(index);
            _grid.SetTone(index, slot == source ? SlotTone.Source
                : slot == _target ? SlotTone.Target
                : slot == _refused ? SlotTone.Refused
                : _selection.Contains(slot) ? SlotTone.Selected
                : SlotTone.Normal);
        }
    }

    private void ScrollTo(int slot)
    {
        if (slot < 0) return;
        var row = slot / Columns;
        var scroll = _overviewRedrawRow ?? _scrollRow;
        if (row < scroll) scroll = row;
        else if (row >= scroll + VisibleRows) scroll = row - VisibleRows + 1;
        _overviewRedrawRow = Math.Max(0, Math.Min(MaxScroll, scroll));
    }

    /// <summary>
    /// Reads pointer input every frame for the wheel, rule dragging and native drag highlights.
    /// </summary>
    private void Tick()
    {
        if (_window == null || !_window.IsVisible || !_session.IsActive || EditingSlot || _grid == null)
        {
            _hoverHint.Hide();
            _pointer.Cancel();
            return;
        }
        if (_overviewRedrawPending) RenderOverview();
        if (_terminalSampleHover is { } sample)
        {
            var detailed = SampleDropModifier.Detailed;
            if (sample.Detailed != detailed) PreviewTerminalSample(Input.mousePosition, sample.Landing, detailed);
            return;
        }
        var camera = CameraOf(_window);
        var mouse = (Vector2)Input.mousePosition;
        // Geometry alone is not enough: a focused native window, such as the workbench, can lie over the editor on the
        // same raised layer, and the pointer then belongs to it.
        var overWindow = IsTopmost();
        var nativeDrag = ItemMouseDragHandler.current?.IsDraggingItem == true ||
            ItemMultiSelectHandler.current?.IsGroupDragging == true;

        // The wheel scrolls the grid, also under a held rule so it can reach any row. During a native drag it does so
        // only over the highlighted grid, where SampleDropHandler stops the held item from rotating (OwnsWheel);
        // elsewhere the wheel keeps its native rotation and amount.
        var wheel = Input.mouseScrollDelta.y;
        if (wheel != 0f && _scrollbar != null && (nativeDrag ? OwnsWheel() : overWindow)) _scrollbar.Wheel(wheel);
        var hovered = overWindow ? _grid.IndexAt(mouse, camera, Visible) : -1;
        var slot = hovered < 0 ? -1 : SlotOf(hovered);

        if (nativeDrag)
        {
            _pointer.Cancel();
            EndRuleDrag();
            TrackSampleDrag(slot);
            return;
        }

        if (!overWindow)
        {
            _pointer.Cancel();
            EndRuleDrag();
            return;
        }

        TrackRuleDrag(slot, mouse, camera);
        RefreshRuleHint(overWindow);
    }

    /// <summary>Gets whether a native drag's wheel scrolls the grid: the pointer is over the grid range.</summary>
    private bool OwnsWheel()
    {
        if (_window == null || !_session.IsActive || EditingSlot || _gridRange == null || !_window.IsVisible)
            return false;
        return RectTransformUtility.RectangleContainsScreenPoint(_gridRange.rectTransform, Input.mousePosition,
            CameraOf(_window)) && IsTopmost();
    }

    /// <summary>Gets whether the topmost thing under the pointer, past a dragged item's ghost, is this window.</summary>
    private bool IsTopmost() => _window != null && SampleDropHandler.IsPointerOverWindow(_window, InputShield);

    private void TrackSampleDrag(int slot)
    {
        // Only the slot the sample lands in, or the slot it cannot land in, changes colour.
        var landing = slot < 0 ? -1 : _board.LandingSlot(slot);
        var refused = slot >= 0 && landing < 0 ? slot : -1;
        SetTarget(landing, refused: refused);
    }

    private void TrackRuleDrag(int slot, Vector2 mouse, Camera? camera)
    {
        var down = new[] { Input.GetMouseButtonDown(0), Input.GetMouseButtonDown(1), Input.GetMouseButtonDown(2) };
        var downCount = down.Count(value => value);
        if (downCount > 1 || (_pointer.IsPressed && ConflictingButtons(_pointer.Button)) ||
            (_selection.IsMarqueeActive && (Input.GetMouseButton(1) || Input.GetMouseButton(2))))
        {
            EndRuleDrag();
            return;
        }

        if (downCount == 1)
        {
            if (_window is not { } window || _grid?.Root is not { } grid ||
                !NativeWindowLayer.AllowsTerminalContentGesture(window, grid, mouse, camera) ||
                (_scrollbar?.transform is RectTransform scrollbar &&
                    RectTransformUtility.RectangleContainsScreenPoint(scrollbar, mouse, camera)))
            {
                EndRuleDrag();
                return;
            }

            var button = (SlotPointerButton)Array.FindIndex(down, value => value);
            var id = slot < 0 ? null : _board.IdAt(slot);
            if (slot >= 0 && !IsDisplayedRule(slot, id)) return;
            // A left press on grid whitespace starts a marquee; presses on slots become slot gestures.
            if (button == SlotPointerButton.Left && id == null)
            {
                _pointer.Cancel();
                _marqueeOrigin = new PointerPoint(mouse.x, mouse.y);
                _selection.BeginMarquee(_marqueeOrigin, _generation);
                ApplyTones();
                RefreshButtons();
            }
            else _pointer.Press(button, slot, id, _generation, Gate(button));
        }

        if (_selection.IsMarqueeActive)
        {
            TrackMarquee(mouse, camera);
            return;
        }

        if (!_pointer.IsPressed) return;
        var pointerButton = _pointer.Button;
        var held = Input.GetMouseButton((int)pointerButton);
        if (pointerButton == SlotPointerButton.Left && held)
        {
            // Several selected slots are not dragged together; a drag only moves a single slot.
            if (!_selection.IsMultiple || !_selection.Contains(_pointer.SourceSlot)) _pointer.Move(slot);
            if (_pointer.IsDragging)
            {
                ShowGhost(mouse, camera);
                SetTarget(slot >= 0 && slot < _board.Capacity && slot != _pointer.SourceSlot ? slot : -1, force: true);
            }
            return;
        }

        if (!Input.GetMouseButtonUp((int)pointerButton)) return;
        var source = _pointer.SourceSlot;
        var currentSlot = _pointer.IsDragging ? source : slot;
        var currentId = currentSlot < 0 ? null : _board.IdAt(currentSlot);
        var shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        var displayed = IsDisplayedRule(currentSlot, currentId) &&
            (!_pointer.IsDragging || IsDisplayedRule(slot, _board.IdAt(slot)));
        var gesture = _pointer.Release(pointerButton, slot, displayed ? currentId : null, _generation,
            Gate(pointerButton), shift, Time.unscaledTime);
        EndRuleDrag();
        if (currentId == null) return;
        switch (gesture)
        {
            case SlotGesture.Select:
                _selection.Select(slot);
                ApplyTones();
                RefreshButtons();
                break;
            case SlotGesture.Configure:
                OpenDetail(slot);
                break;
            case SlotGesture.Delete:
                DeleteSlots(_selection.IsMultiple && _selection.Contains(slot) ? _selection.Selected : new[] { slot });
                break;
            case SlotGesture.Duplicate when !_selection.IsMultiple:
                DuplicateSlot(slot);
                break;
            case SlotGesture.Move when slot >= 0 && slot < _board.Capacity && source != slot:
                var from = source;
                Apply(() => _board.Move(from, slot), afterAdd: false);
                break;
        }
    }

    private bool IsDisplayedRule(int slot, string? id) =>
        _overview?.Slots is { } slots && slots.RuleIds.TryGetValue(slot, out var drawn) ? drawn == id : id == null;

    private static bool ConflictingButtons(SlotPointerButton pressed) =>
        Input.GetMouseButton(0) && pressed != SlotPointerButton.Left ||
        Input.GetMouseButton(1) && pressed != SlotPointerButton.Right ||
        Input.GetMouseButton(2) && pressed != SlotPointerButton.Middle;

    private SlotInputGate Gate(SlotPointerButton pressed) => new(IsTopmost(), _session.IsActive,
        ItemMouseDragHandler.current?.IsDraggingItem == true || ItemMultiSelectHandler.current?.IsGroupDragging == true,
        ConflictingButtons(pressed));

    private void TrackMarquee(Vector2 mouse, Camera? camera)
    {
        var current = new PointerPoint(mouse.x, mouse.y);
        if (Input.GetMouseButton(0))
        {
            _selection.UpdateMarquee(current, MarqueeCandidates(camera), _generation);
            if (_selection.IsMarqueeActive && PointerRectangle.TryCreate(_marqueeOrigin, current, out var area))
                _band?.Show(area, camera);
            else _band?.Hide();
            ApplyTones();
            return;
        }

        _selection.CompleteMarquee(current, MarqueeCandidates(camera), _generation);
        _band?.Hide();
        ApplyTones();
        RefreshButtons();
    }

    // Only slots can be selected, so a marquee over gaps selects nothing.
    private IReadOnlyList<DragSelectionCandidate<int>> MarqueeCandidates(Camera? camera)
    {
        var candidates = new List<DragSelectionCandidate<int>>();
        if (_grid == null) return candidates;
        for (var index = 0; index < Visible; index++)
        {
            var slot = SlotOf(index);
            if (_board.IdAt(slot) == null || !_grid.TryGetScreenBounds(index, camera, out var bounds) || !bounds.HasArea) continue;
            candidates.Add(new DragSelectionCandidate<int>(slot, bounds, slot));
        }

        return candidates;
    }

    private void DeleteSlots(IReadOnlyList<int> slots) => Apply(() => _board.Delete(slots), afterAdd: false);

    private void DuplicateSlot(int slot)
    {
        if (_board.IdAt(slot) == null) return;
        Apply(() => _board.Duplicate(slot), afterAdd: true);
    }

    /// <summary>
    /// Runs a grid change and shows its result. A change clears the selection; an add always does, so the next click
    /// selects instead of acting on the new slot.
    /// </summary>
    private void Apply(Func<PartitionChange> change, bool afterAdd)
    {
        _messageKey = null;
        var result = change();
        if (result.MessageKey != null) Message(result.MessageKey, result.Args);
        if (result.Changed || afterAdd) _selection.Clear();
        ScrollTo(result.Landed);
        if (!result.Changed && !afterAdd && result.MessageKey == null) return;
        RefreshButtons();
        Render();
    }

    private void RefreshRuleHint(bool overWindow)
    {
        var canShow = overWindow && CustomUIManager.Instance != null && _window != null && _window.IsVisible &&
            _session.IsActive && !EditingSlot && !InSubScreen && _body != null && _body.gameObject.activeInHierarchy &&
            _grid != null && !_pointer.IsPressed && !_selection.IsMarqueeActive &&
            !Input.GetMouseButton(0) && !Input.GetMouseButton(1) && !Input.GetMouseButton(2) &&
            ItemMouseDragHandler.current?.IsDraggingItem != true && ItemMultiSelectHandler.current?.IsGroupDragging != true;
        var index = canShow ? _grid!.IndexAt(Input.mousePosition, CameraOf(_window!), Visible) : -1;
        var hint = RuleHint(index);
        _hoverHint.Refresh(index, hint?.nakedText, canShow);
        RuleTooltip?.FollowPointer();
    }

    private RichText? RuleHint(int index) => _overview?.Slots?.Hints.TryGetValue(index, out var hint) == true ? hint : null;

    private RichTextBuilder? RuleHintBuilder(int index) => _overview?.Slots?.HintBuilders.TryGetValue(index, out var hint) == true ? hint : null;

    private void ShowRuleHint(int index)
    {
        var builder = RuleHintBuilder(index);
        if (builder != null) RuleTooltip?.SetContent(builder);
    }

    private void HideRuleHint()
    {
        RuleTooltip?.Hide();
        _grid?.HideTooltips();
    }

    private void EndRuleDrag()
    {
        _pointer.Cancel();
        if (_selection.CancelMarquee()) RefreshButtons();
        _band?.Hide();
        _ghost?.Hide();
        SetTarget(-1);
        _hoverHint.Hide();
    }

    private void SetTarget(int slot, bool force = false, int refused = -1)
    {
        if (_target == slot && _refused == refused && !force) return;
        _target = slot;
        _refused = refused;
        ApplyTones();
    }

    private void ShowGhost(Vector2 mouse, Camera? camera)
    {
        _ghost?.Show(_board.PictureAt(_pointer.SourceSlot), new PointerPoint(mouse.x, mouse.y), camera, 0.8f);
    }

    private static Camera? CameraOf(CustomUIWindow window)
    {
        var canvas = window.root.GetComponentInParent<Canvas>();
        return canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
    }

    private SampleDropTarget? SampleTargetAt(Vector2 pointer)
    {
        if (_window == null || _gridRange == null || _grid == null || !_session.IsActive || EditingSlot || InSubScreen) return null;
        var camera = CameraOf(_window);
        if (!RectTransformUtility.RectangleContainsScreenPoint(_gridRange.rectTransform, pointer, camera)) return null;
        var index = _grid.IndexAt(pointer, camera, Visible);
        return new SampleDropTarget(_grid, _board.Revision, index < 0 ? -1 : SlotOf(index));
    }

    bool ISampleSink.Accepts(PointerPoint point)
    {
        if (IsHostClosing || !SessionIsCurrent() || _window is not { IsAlive: true, IsVisible: true } window) return false;
        var pointer = new Vector2(point.X, point.Y);
        return SampleTargetAt(pointer) != null && SampleDropHandler.IsPointerOverWindow(window, InputShield, pointer);
    }

    void ITerminalSampleSink.Hover(PointerPoint point, IReadOnlyList<ItemKey> samples)
    {
        var key = samples.Count > 0 ? samples[0] : null;
        PreviewTerminalSample(new Vector2(point.X, point.Y),
            (slot, detailed) => key is { IsCanonical: true } ? _board.PreviewItem(key, slot, detailed) : -1,
            SampleDropModifier.Detailed);
    }

    void ITerminalFluidSampleSink.Hover(PointerPoint point) =>
        PreviewTerminalSample(new Vector2(point.X, point.Y), (slot, _) => _board.PreviewFluid(slot), detailed: false);

    private void PreviewTerminalSample(Vector2 pointer, Func<int, bool, int> landingOf, bool detailed)
    {
        if (SampleTargetAt(pointer) is not { } target)
        {
            ClearTerminalSamplePreview();
            return;
        }
        if (_terminalSampleHover == null) EndRuleDrag();
        _terminalSampleHover = (landingOf, detailed);
        // A gap between cells has no origin. The board would search from slot zero if given a negative origin.
        var landing = target.Position < 0 ? -1 : landingOf(target.Position, detailed);
        SetTarget(landing, refused: landing < 0 ? target.Position : -1);
    }

    void ISampleSink.ClearHover() => ClearTerminalSamplePreview();

    private void ClearTerminalSamplePreview()
    {
        if (_terminalSampleHover == null) return;
        _terminalSampleHover = null;
        SetTarget(-1);
    }

    Action? ITerminalSampleSink.PrepareCommit(PointerPoint point, IReadOnlyList<TerminalRuleSample> samples, ItemPicture? representative)
    {
        if (samples.Count == 0) return null;
        var sample = samples[0];
        var detailed = SampleDropModifier.Detailed;
        return PrepareSample<ITerminalSampleSink>(point, slot => sample.Key.IsCanonical
            ? _board.AddItem(sample.Key, sample.Picture, sample.Item, slot, detailed)
            : PartitionChange.Refused("partition_sample_unsupported"));
    }

    Action? ITerminalFluidSampleSink.PrepareCommit(PointerPoint point, FluidMixture sample) =>
        PrepareSample<ITerminalFluidSampleSink>(point, slot => _board.AddFluid(sample, slot));

    private Action? PrepareSample<TSink>(PointerPoint point, Func<int, PartitionChange> add) where TSink : class, ISampleSink
    {
        var pointer = new Vector2(point.X, point.Y);
        if (SampleTargetAt(pointer) is not { Position: >= 0 } target) return null;
        return () =>
        {
            if (!ReferenceEquals(TerminalSampleSinks.Find<TSink>(point), this) || !target.Matches(SampleTargetAt(pointer))) return;
            Apply(() => add(target.Position), afterAdd: true);
        };
    }

    private void OnSample(GameItem item, Vector2 point, Func<bool> stillValid)
    {
        var add = _board.ReadDropped(item);
        if (!stillValid() || SampleTargetAt(point) is not { } target) return;
        var detailed = SampleDropModifier.Detailed;
        Apply(() => add(target.Position, detailed), afterAdd: true);
    }

    private void OpenDetail(int slot)
    {
        var id = _board.IdAt(slot);
        if (id == null || !IsDisplayedRule(slot, id)) return;
        var message = _messageKey;
        _messageKey = null;
        _board.Configure(slot);
        if (_board.SlotScreen == null) _messageKey = message;
    }

    private sealed class FrameHandler : MonoBehaviour
    {
        private Action? _tick;

        internal void Initialize(Action tick) => _tick = tick;

        private void Update() => _tick?.Invoke();
    }
}
