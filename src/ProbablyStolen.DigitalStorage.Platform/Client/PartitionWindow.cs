using System;
using System.Collections.Generic;
using System.Globalization;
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
using ProbablyStolen.DigitalStorage.Common.Application.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Platform.Client.Drag;
using ProbablyStolen.DigitalStorage.Platform.Client.Rules;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.DisplaySettings;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Storage;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>
/// Edits the workbench cell's partition. Overview changes save immediately; detail edits save when valid.
/// The rule limit follows module changes while the editor is open.
/// </summary>
internal sealed partial class PartitionWindow : TerminalWindowHost, ISlotDockActions, IRuleDetailHost, ITerminalSampleSink
{
    private new const string WindowId = "digital_storage_partition";
    private const int Columns = TerminalWindowMetrics.Columns;
    private const float Gap = 3f;
    private const float CountWidth = 110f;
    private static PartitionWindow? _current;
    private readonly ModText _text;
    private readonly TerminalSearchService _search;
    private readonly GameItem _cell;
    private readonly CellView? _sampleView;
    private readonly Action<string> _log;
    private readonly PartitionSession _session;
    private readonly PartitionDraft _draft;
    private readonly PartitionReadResult _opened;
    private readonly ItemPictureCapture _pictures;
    private readonly Dictionary<ItemKey, ItemPicture> _pictureCache = new();
    private readonly SlotGestureArbiter _pointer = new();
    private readonly SlotSelection _selection = new();
    private readonly SlotPointerBackCoordinator _pointerBack;
    private readonly SlotHoverHintCoordinator _hoverHint;
    private SlotLoreTooltip? RuleTooltip => _overview?.Tooltip;
    private readonly RuleText _ruleText;
    private RuleDetailPanel _rulePanel;
    private PopupDropdown? _dropdown => _buildingRuleScreen?.Dropdown ?? _ruleScreen?.Dropdown ?? _overview?.Dropdown;
    private CustomUIWindow? _window;
    private OverviewControls? _overview;
    private RectTransform? _body => _overview?.Body;
    private UiItemGrid? _grid => _overview?.Slots?.Grid;
    private Image? _gridRange => _overview?.Slots?.GridRange;
    private TerminalScrollbar? _scrollbar => _overview?.Slots?.Scrollbar;
    private int _scrollRow => _overview?.ScrollRow ?? 0;
    private int _refused = -1;
    private (ItemKey? Key, bool Detailed)? _terminalSampleHover;
    private DragGhostView? _ghost => _overview?.DragGhost;
    private TerminalSelectionBandView? _band => _overview?.Band;
    private PointerPoint _marqueeOrigin;
    private RuleDraft? _detail;
    private ItemAttributeSet? _detailSample;
    private bool _rendering;
    private bool _overviewRedrawPending;
    private float _retryOverviewAt;
    private int? _overviewRedrawRow;
    private PixelWindow? _workbenchWindow;
    private readonly GameItem? _workbench;
    private int _target = -1;
    private int _detailSlot = -1;
    private int _generation;
    private string? _messageKey;
    private object[] _messageArgs = Array.Empty<object>();

    private PartitionWindow(TerminalRegistry registry, ModText text, GameItem cell, ITerminalViewSettings view,
        TerminalSearchService search, CategoryLog log, ButtonIcons icons, UiMetricsService slotMetrics)
        : base(registry, text, view, () => false, log, null, icons, slotMetrics)
    {
        _text = text;
        _search = search;
        _cell = cell;
        _log = log.Sink(LogVerbosity.Warning, "partition_window");
        try
        {
            _sampleView = BasicCellHandler.LoadView(cell, CellWriteState.ExtractOnly);
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            _sampleView = null;
        }
        _session = new PartitionSession(cell);
        _opened = new CellPartitionTags(cell).Capture().Interpret();
        _draft = new PartitionDraft(_opened.Config, CellTypeLimitSource.ReadOrBase(cell).PartitionRuleLimit, Columns,
            () => Guid.NewGuid().ToString("N"));
        _pictures = new ItemPictureCapture(new PictureSourceChain<GameItem>(FindInCell), _log, "partition");
        _pointerBack = new SlotPointerBackCoordinator(_pointer, _selection);
        _hoverHint = new SlotHoverHintCoordinator(ShowRuleHint, HideRuleHint);
        _ruleText = new RuleText(text);
        _rulePanel = new RuleDetailPanel(_ruleText, icons, _pictures, this);
        _draft.Changed += Save;
        _workbench = cell.parentInventory?.GetParentItem();
        _workbenchWindow = _workbench?.contentWindow;
    }

    /// <summary>Opens the editor for a cell, closing any other partition editor first.</summary>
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
        var registry = PartitionTerminalFeature.CreateRegistry((IConfigManager)view, log.Sink(LogVerbosity.Verbose, "terminal_trace"),
            owner => new PartitionTerminalView((PartitionWindow)owner),
            context => ((PartitionWindow)context.Window).DraftMode,
            context => ((PartitionWindow)context.Window).ToggleMode(),
            context => ((PartitionWindow)context.Window).ClearPartitions(),
            owner => new DisplaySettingsScreen((PartitionWindow)owner), PartitionSlotActions.Instance);
        var window = new PartitionWindow(registry, text, cell, view, search, log, icons, slotMetrics);
        _current = window;
        window.Open();
    }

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
        if (_current == null) return;
        // The open RuleDraft may contain invalid or incomplete edits that have not been applied to the cell. Keep those
        // rows and values, while ensuring any future row uses no stale sample data.
        _current._detailSample = null;
        _current._detail?.ClearSample();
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

    private void Close()
    {
        if (_window != null && _window.IsAlive) _window.Close();
        else if (_session.IsActive)
        {
            _session.End();
            if (ReferenceEquals(_current, this)) _current = null;
        }
    }

    private void Render()
    {
        if (_window == null || _rendering) return;
        PartitionViewRefreshCoordinator.Refresh(_detail != null, RuleScreenShown,
            RenderOverview, RefreshDetailScreen);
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
        _selection.Retain(slot => _draft.At(slot) != null);
        EndRuleDrag();
        ApplyTones();
        RefreshStatus();
        RefreshButtons();
        return true;
    }

    private void RefreshStatus() => RefreshStatus(_overview, _detail != null);

    private void RefreshStatus(OverviewControls? controls, bool editingRule)
    {
        controls?.Count?.SetText(_text.Get("partition_status", _draft.Rules.Count, _draft.RuleLimit));
        controls?.Status?.SetText(_messageKey != null ? _text.Get(_messageKey, _messageArgs)
            : !editingRule && _draft.Rules.Count == 0 ? _text.Get("partition_empty_list_note")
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

    private void Message(string key, params object[] args)
    {
        _messageKey = key;
        _messageArgs = args;
        RefreshStatus();
    }

    private int VisibleRows => _overview?.Slots?.Rows ?? TerminalWindowMetrics.Rows;

    private float GridWidth => TerminalWindowMetrics.GetGridWidth(Metrics);

    private float BodyWidth => GridWidth + TerminalWindowMetrics.ScrollbarGap + TerminalWindowMetrics.ScrollbarWidth;

    private int Visible => Columns * VisibleRows;

    private int MaxScroll => MaxScrollFor(VisibleRows);

    private int MaxScrollFor(int rows) => Math.Max(0, (_draft.Capacity + Columns - 1) / Columns - rows);

    private void BuildOverview(UiComposition builder, OverviewControls owner, OverviewGrid controls)
    {
        controls.Rows = Rows;
        controls.ScrollRow = Math.Max(0, Math.Min(MaxScrollFor(controls.Rows), controls.ScrollRow));
        var visible = Columns * controls.Rows;
        builder.BeginRow(TerminalWindowMetrics.ScrollbarGap);

        var slot = Metrics.SlotPixels;
        builder.BeginGrid(Columns, slot, slot, spacing: TerminalWindowMetrics.CellSpacing);
        var grid = new UiItemGrid(_pictures, showBadge: false, Metrics);
        controls.Grid = grid;
        // Presses, drags and releases are read every frame (Tick); a button click alone cannot tell a drag apart.
        grid.Build(builder, visible, _ => { });
        // Slot drags must not reach the window's drag handler. Disable the button's press tint because slot tones
        // already show selection and drop targets.
        for (var index = 0; index < visible; index++)
            if (grid.Button(index) is { } button) NativeWindowLayer.BlockWindowDrag(button.Root);
        grid.DisableClickTint();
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
        var warnings = PartitionLint.Check(_draft.Rules).ToLookup(warning => warning.RuleId);
        for (var index = 0; index < Columns * controls.Rows; index++)
        {
            var slot = controls.ScrollRow * Columns + index;
            var rule = _draft.At(slot);
            if (rule == null)
            {
                grid.SetEmpty(index, interactable: slot < _draft.Capacity);
            }
            else
            {
                var picture = Picture(rule.DisplayKey);
                grid.SetEntry(index, picture, showPicture: picture != null, interactable: true, badgeText: null);
                var tip = new RichTextBuilder(40).Title(rule.Name ?? _ruleText.Summary(rule));
                foreach (var warning in warnings[rule.RuleId])
                    tip.Warning(_text.Get("partition_warning_" + warning.Kind.ToString().ToLowerInvariant()));
                tip.Section(_text.Get("partition_hint_title"))
                    .Hint(_text.Get("partition_hint_left"))
                    .Hint(_text.Get("slot_hint_double"))
                    .Hint(_text.Get("partition_hint_right"));
                if (_draft.CanAdd) tip.Hint(_text.Get("partition_hint_middle"));
                controls.RuleIds[slot] = rule.RuleId;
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
        if (_window == null || !_window.IsVisible || !_session.IsActive || _detail != null || _grid == null)
        {
            _hoverHint.Hide();
            _pointer.Cancel();
            return;
        }
        if (_overviewRedrawPending) RenderOverview();
        if (_terminalSampleHover is { } sample)
        {
            var detailed = SampleDropModifier.Detailed;
            if (sample.Detailed != detailed) PreviewTerminalSample(Input.mousePosition, sample.Key, detailed);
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
        if (_window == null || !_session.IsActive || _detail != null || _gridRange == null || !_window.IsVisible)
            return false;
        return RectTransformUtility.RectangleContainsScreenPoint(_gridRange.rectTransform, Input.mousePosition,
            CameraOf(_window)) && IsTopmost();
    }

    /// <summary>Gets whether the topmost thing under the pointer, past a dragged item's ghost, is this window.</summary>
    private bool IsTopmost() => _window != null && SampleDropHandler.IsPointerOverWindow(_window, InputShield);

    private void TrackSampleDrag(int slot)
    {
        // Only the slot the sample lands in, or the slot it cannot land in, changes colour.
        var landing = slot < 0 ? -1 : _draft.LandingSlot(slot);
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
            var rule = slot < 0 ? null : _draft.At(slot);
            if (slot >= 0 && !IsDisplayedRule(slot, rule?.RuleId)) return;
            // A left press on grid whitespace starts a marquee; presses on rules become slot gestures.
            if (button == SlotPointerButton.Left && rule == null)
            {
                _pointer.Cancel();
                _marqueeOrigin = new PointerPoint(mouse.x, mouse.y);
                _selection.BeginMarquee(_marqueeOrigin, _generation);
                ApplyTones();
                RefreshButtons();
            }
            else _pointer.Press(button, slot, rule?.RuleId, _generation, Gate(button));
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
            // Several selected rules are not dragged together; a drag only moves a single rule.
            if (!_selection.IsMultiple || !_selection.Contains(_pointer.SourceSlot)) _pointer.Move(slot);
            if (_pointer.IsDragging)
            {
                ShowGhost(mouse, camera);
                SetTarget(slot >= 0 && slot < _draft.Capacity && slot != _pointer.SourceSlot ? slot : -1, force: true);
            }
            return;
        }

        if (!Input.GetMouseButtonUp((int)pointerButton)) return;
        var source = _pointer.SourceSlot;
        var currentSlot = _pointer.IsDragging ? source : slot;
        var currentRule = currentSlot < 0 ? null : _draft.At(currentSlot);
        var shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        var displayed = IsDisplayedRule(currentSlot, currentRule?.RuleId) &&
            (!_pointer.IsDragging || IsDisplayedRule(slot, _draft.At(slot)?.RuleId));
        var gesture = _pointer.Release(pointerButton, slot, displayed ? currentRule?.RuleId : null, _generation,
            Gate(pointerButton), shift, Time.unscaledTime);
        EndRuleDrag();
        if (currentRule == null) return;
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
            case SlotGesture.Move when slot >= 0 && slot < _draft.Capacity && source != slot:
                _messageKey = null;
                if (_draft.Move(source, slot))
                {
                    _selection.Clear();
                    FillGrid();
                    RefreshStatus();
                    RefreshButtons();
                }
                break;
        }
    }

    private bool IsDisplayedRule(int slot, string? ruleId) =>
        _overview?.Slots is { } slots && slots.RuleIds.TryGetValue(slot, out var drawn) ? drawn == ruleId : ruleId == null;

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

    // Only rules can be selected, so a marquee over gaps selects nothing.
    private IReadOnlyList<DragSelectionCandidate<int>> MarqueeCandidates(Camera? camera)
    {
        var candidates = new List<DragSelectionCandidate<int>>();
        if (_grid == null) return candidates;
        for (var index = 0; index < Visible; index++)
        {
            var slot = SlotOf(index);
            if (_draft.At(slot) == null || !_grid.TryGetScreenBounds(index, camera, out var bounds) || !bounds.HasArea) continue;
            candidates.Add(new DragSelectionCandidate<int>(slot, bounds, slot));
        }

        return candidates;
    }

    private void DeleteSlots(IReadOnlyList<int> slots)
    {
        _messageKey = null;
        if (!_draft.RemoveMany(slots)) return;
        _selection.Clear();
        Render();
    }

    private void DuplicateSlot(int slot)
    {
        if (_draft.At(slot) == null) return;
        _messageKey = null;
        AddResult(_draft.Duplicate(slot));
        Render();
    }

    private void RefreshRuleHint(bool overWindow)
    {
        var canShow = overWindow && CustomUIManager.Instance != null && _window != null && _window.IsVisible &&
            _session.IsActive && _detail == null && !InSubScreen && _body != null && _body.gameObject.activeInHierarchy &&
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

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(4f, 4f);
        rect.offsetMax = new Vector2(-4f, -4f);
    }

    private void ShowGhost(Vector2 mouse, Camera? camera)
    {
        _ghost?.Show(Picture(_draft.At(_pointer.SourceSlot)?.DisplayKey), new PointerPoint(mouse.x, mouse.y), camera, 0.8f);
    }

    private static Camera? CameraOf(CustomUIWindow window)
    {
        var canvas = window.root.GetComponentInParent<Canvas>();
        return canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
    }

    private void AddResult(DraftAddResult result)
    {
        // Nothing is selected after an add, so the next click selects instead of acting on the new rule.
        _selection.Clear();
        RefreshButtons();
        switch (result.Status)
        {
            case DraftAddStatus.Added:
                ScrollTo(result.Slot);
                break;
            case DraftAddStatus.Duplicate:
                ScrollTo(result.Slot);
                Message("partition_duplicate_found");
                break;
            default:
                Message("partition_full", _draft.RuleLimit);
                break;
        }
    }

    private SampleDropTarget? SampleTargetAt(Vector2 pointer)
    {
        if (_window == null || _gridRange == null || _grid == null || !_session.IsActive || _detail != null || InSubScreen) return null;
        var camera = CameraOf(_window);
        if (!RectTransformUtility.RectangleContainsScreenPoint(_gridRange.rectTransform, pointer, camera)) return null;
        var index = _grid.IndexAt(pointer, camera, Visible);
        return new SampleDropTarget(_grid, _draft.Baseline, index < 0 ? -1 : SlotOf(index));
    }

    bool ITerminalSampleSink.Accepts(PointerPoint point)
    {
        if (IsHostClosing || !SessionIsCurrent() || _window is not { IsAlive: true, IsVisible: true } window) return false;
        var pointer = new Vector2(point.X, point.Y);
        return SampleTargetAt(pointer) != null && SampleDropHandler.IsPointerOverWindow(window, InputShield, pointer);
    }

    void ITerminalSampleSink.Hover(PointerPoint point, IReadOnlyList<ItemKey> samples) =>
        PreviewTerminalSample(new Vector2(point.X, point.Y), samples.Count > 0 ? samples[0] : null,
            SampleDropModifier.Detailed);

    private void PreviewTerminalSample(Vector2 pointer, ItemKey? key, bool detailed)
    {
        if (SampleTargetAt(pointer) is not { } target)
        {
            ClearTerminalSamplePreview();
            return;
        }
        if (_terminalSampleHover == null) EndRuleDrag();
        _terminalSampleHover = (key, detailed);
        var landing = key is { IsCanonical: true } ? _draft.PreviewSample(key, target.Position, detailed).Slot : -1;
        SetTarget(landing, refused: landing < 0 ? target.Position : -1);
    }

    void ITerminalSampleSink.ClearHover() => ClearTerminalSamplePreview();

    private void ClearTerminalSamplePreview()
    {
        if (_terminalSampleHover == null) return;
        _terminalSampleHover = null;
        SetTarget(-1);
    }

    Action? ITerminalSampleSink.PrepareCommit(PointerPoint point, IReadOnlyList<TerminalRuleSample> samples, ItemPicture? representative)
    {
        var pointer = new Vector2(point.X, point.Y);
        if (samples.Count == 0 || SampleTargetAt(pointer) is not { } target) return null;
        var sample = samples[0];
        var detailed = SampleDropModifier.Detailed;
        return () =>
        {
            if (!ReferenceEquals(TerminalSampleSinks.Find(point), this) || !target.Matches(SampleTargetAt(pointer))) return;
            if (!sample.Key.IsCanonical)
            {
                Message("partition_sample_unsupported");
                return;
            }

            AddSampleRule(sample.Key, sample.Picture, target.Position, detailed);
        };
    }

    private void OnSample(GameItem item, Vector2 point, Func<bool> stillValid)
    {
        var key = StorageService.Identify(item);
        if (key == null || !key.IsCanonical)
        {
            if (stillValid()) Message("partition_sample_unsupported");
            return;
        }

        var picture = _pictures.Capture(item);
        if (!stillValid() || SampleTargetAt(point) is not { } target) return;
        AddSampleRule(key, picture, target.Position, SampleDropModifier.Detailed);
    }

    private void AddSampleRule(ItemKey key, ItemPicture? picture, int slot, bool detailed)
    {
        if (picture != null) _pictureCache[key] = picture;
        _messageKey = null;
        AddResult(_draft.AddSample(key, slot, detailed));
        Render();
    }

    /// <summary>
    /// Saves each draft change with revision validation and one atomic state replacement. Failed changes are reverted
    /// in both editor views.
    /// </summary>
    private void Save()
    {
        if (!_session.IsActive) return;
        var store = new CellPartitionTags(_cell);
        var result = PartitionCommit.Apply(store, _draft.ToConfig(), _draft.Baseline.Revision);
        switch (result.Status)
        {
            case PartitionCommitStatus.Applied:
                _draft.MarkSaved(result.Applied!);
                store.NotifyCommitted(_log);
                return;
            case PartitionCommitStatus.Conflict:
                Reload("partition_conflict");
                return;
            case PartitionCommitStatus.Invalid:
                Revert("partition_invalid_draft");
                return;
            default:
                Revert("partition_failed");
                return;
        }
    }

    /// <summary>Shows the stored partition again after a failed save; the previous configuration is still in force.</summary>
    private void Revert(string messageKey)
    {
        _draft.Rebase(_draft.Baseline);
        var wasInDetail = _detail != null && RuleScreenShown;
        ResetDetail();
        if (wasInDetail) PopScreen();
        Message(messageKey);
    }

    private void ResetDetail()
    {
        _detail = null;
        _detailSample = null;
    }

    /// <summary>Takes the partition stored on the cell, which changed outside this editor.</summary>
    private void Reload(string messageKey)
    {
        _draft.Rebase(new CellPartitionTags(_cell).Capture().Interpret().Config);
        var wasInDetail = _detail != null && RuleScreenShown;
        ResetDetail();
        if (wasInDetail) PopScreen();
        Message(messageKey);
    }

    private void OnModulesChanged(GameItem cell)
    {
        if (!_session.IsActive || !ReferenceEquals(cell, _cell)) return;
        int limit;
        try { limit = CellTypeLimitSource.ReadOrBase(_cell).PartitionRuleLimit; }
        catch (ArgumentException) { return; }
        if (limit == _draft.RuleLimit || limit < 1) return;
        _draft.SetRuleLimit(limit);
        if (_detail == null) Render();
        else RefreshStatus();
    }

    private void OpenDetail(int slot)
    {
        var rule = _draft.At(slot);
        if (rule == null || !IsDisplayedRule(slot, rule.RuleId)) return;
        var previous = (_detailSlot, _detailSample, _detail, _messageKey, _ruleScreen);
        _detailSlot = slot;
        _detailSample = rule.DisplayKey == null ? null : CanonicalAttributeSource.Instance.Read(rule.DisplayKey);
        _detail = new RuleDraft(rule, _detailSample);
        _messageKey = null;
        _ruleScreen = new PartitionRuleScreen(this);
        if (!PushScreen(_ruleScreen))
            (_detailSlot, _detailSample, _detail, _messageKey, _ruleScreen) = previous;
    }

    /// <summary>
    /// Saves the edited rule when it is valid and differs from the stored one; an invalid rule keeps the last valid
    /// version on the cell until it is fixed.
    /// </summary>
    private void SaveDetail()
    {
        if (_detail == null || !_session.IsActive || _detail.Validate() != null) return;
        var edited = _detail.Complete();
        var stored = _draft.Rules.FirstOrDefault(rule => rule.RuleId == edited.RuleId);
        if (stored == null) return;
        if (PartitionRuleCodec.Encode(new[] { edited.With(slot: stored.Slot) }) == PartitionRuleCodec.Encode(new[] { stored })) return;
        _draft.Replace(edited);
    }

    private ItemPicture? Picture(ItemKey? key)
    {
        if (key == null) return null;
        if (_pictureCache.TryGetValue(key, out var cached)) return cached;
        var picture = CapturePicture(key);
        _pictureCache[key] = picture;
        return picture;
    }

    private ItemPicture CapturePicture(ItemKey key)
    {
        var summary = key.ReadSummary();
        var sprite = summary?.SpriteAtlasPath != null && summary.SpritePath != null
            ? summary.SpriteAtlasPath + "|" + summary.SpritePath
            : string.Empty;
        try { return _pictures.Capture(key, sprite); }
        catch (Exception error) { return _pictures.Failed(key, sprite, error); }
    }

    private GameItem? FindInCell(ItemKey key)
    {
        if (_sampleView == null) return null;
        var pages = CellPages.Pages(_cell);
        for (var index = 0; index < pages.Count && index < _sampleView.Pages.Count; index++)
        {
            if (_sampleView.Pages[index].IsProtected) continue;
            foreach (var root in pages[index].childItems)
                if (Equals(StorageService.Identify(root), key)) return root;
        }

        return null;
    }

    RuleDraft? IRuleDetailHost.Detail => _detail;

    bool IRuleDetailHost.IsActive => _session.IsActive;

    bool IRuleDetailHost.IsRendering => _rendering || !RuleScreenShown;

    CustomUIWindow? IRuleDetailHost.Window => _window;

    PopupDropdown? IRuleDetailHost.Dropdown => _dropdown;

    void IRuleDetailHost.Save() => SaveDetail();

    void IRuleDetailHost.Refresh() => RefreshActiveDetail();

    void IRuleDetailHost.Rerender() => Render();

    Action IRuleDetailHost.CaptureGeometry() => CaptureGeometry();

    void IRuleDetailHost.WarnRedraw(string warning) => WriteWarning(warning);

    void IRuleDetailHost.FitContent()
    {
        if (_ruleScreen is { } screen) FitSubScreenContent(screen);
    }

    private sealed class FrameHandler : MonoBehaviour
    {
        private Action? _tick;

        internal void Initialize(Action tick) => _tick = tick;

        private void Update() => _tick?.Invoke();
    }
}
