using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Platform.Client.Highlight;
using ProbablyStolen.DigitalStorage.Api.Client.Tooltips;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Interaction.Drag;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Search;
using ProbablyStolen.DigitalStorage.Common.Application.Events;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Platform.Client.Drag;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Identity;
using ProbablyStolen.DigitalStorage.Platform.Storage;
using GestureButton = ProbablyStolen.DigitalStorage.Client.Interaction.Drag.PointerButton;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.StorageTerminal;

/// <summary>
/// The storage view: search, item grid, scrollbar and status line over display snapshots, without inserting display
/// items into native storage. One instance serves one window; the search text lives in
/// <see cref="StorageTerminalServices.SearchText"/>, so it survives reopening.
/// </summary>
internal sealed partial class StorageTerminalView : ITerminalView
{
    private const int Columns = TerminalWindowMetrics.Columns;
    private const float PreviewRefreshInterval = 0.2f;
    private const float Gap = 4f;
    // Between the search, grid and status rows; part of TerminalWindowMetrics.GetChrome.
    private const int RowGap = 6;

    private readonly StorageTerminalServices _services;
    private readonly ITerminalViewHost _host;
    private StorageScreen _screen;
    private readonly ItemPictureCapture _pictureCapture;
    private readonly TerminalSnapshotCache<ItemPicture> _pictures;
    private readonly UiItemGrid _grid;
    private readonly SlotDecorationLayer _decorations;
    private readonly TerminalDecorationRefresh _decorationRefresh;
    private StorageMenu _menu = new();
    private readonly TerminalPotentialTargetHighlightView _potentialTargetHighlight;
    private const int MaxDumpedMembers = 4;
    private readonly EntryAttributeReader _attributes;
    private long _pipelineRevision = -1;
    private long _filterRevision = -1;
    private readonly List<IStorageSidePanelView> _sidePanels = new();
    private DisplayEntry? _hoverHintGroup;
    private long _hoverHintRevision = -1;
    private IReadOnlyList<string>? _hoverSelectionIds;
    private IReadOnlyList<string> _notifiedSelectionIds = Array.Empty<string>();
    private bool _notifiedSelectionKept;
    private IReadOnlyList<PanelText>? _hoverPanels;
    private IReadOnlyList<PanelText>? _hintPanels;
    private IUiTooltip? _hoverTooltip;
    private IReadOnlyList<PanelText>? _submittedPanels;
    private ItemKey? _submittedPanelSource;
    private RectTransform? _container;
    private TMP_InputField? _searchInput;
    private TerminalInputHighlighter? _inputHighlighter;
    private TerminalScrollbar? _scrollbar;
    private UiText? _status;
    private Image? _dropHighlight;
    private TerminalDropInputHandler? _dropInput;
    private TerminalDragController? _dragController;
    private TerminalDragTargetResolver? _dragTargetResolver;
    private readonly NativeHighlightView _targetHover = new();
    private DragGhostView? _dragGhost;
    private DragAmountBadgeView? _dragAmountBadge;
    private TerminalDragBatch? _previewBatch;
    private InventoryDropTarget? _previewTarget;
    private ITerminalSampleSink? _sampleSink;
    private ItemPicture? _dragRepresentative;
    private GridDropAnchor? _previewAnchor;
    private bool? _previewAdmission;
    private float _previewCheckedAt;
    private OverlayHandler? _targetTooltipOverlay;
    private RichText? _targetTooltip;
    private Vector2 _targetTooltipOffset;
    private bool _multiGhostPrepared;
    private bool _potentialTargetsPrepared;
    private TerminalSelectionBandView? _selectionBand;
    // Where the band was pressed and the first visible row then; a scroll moves the band's fixed corner with the rows.
    private PointerPoint _bandOrigin;
    private int _bandScroll;
    private TerminalInventoryRefreshHandler? _refreshHandler;
    private IDisposable? _networkSubscription;
    private long _searchRevision;
    // Prepared search documents per raw document. The platform reuses an entry's raw document while its type stays
    // stored, so only new types are prepared; a search configuration change prepares all of them again.
    private ConditionalWeakTable<SearchDocument, SearchDocument> _prepared = new();
    private long _preparedRevision = -1;
    private ItemKey? _hoverKey;
    private GameItemElement? _hoverSample;
    private bool _showingTooltip;
    private string? _messageKey;
    private long _messageAmount;
    private bool _storageUnavailable;
    private bool _suspended = true;
    private string? _preparedSearch;
    private IReadOnlyList<string>? _layoutSelection;

    internal StorageTerminalView(StorageTerminalServices services, ITerminalViewHost host)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _host = host ?? throw new ArgumentNullException(nameof(host));
        _hoverTooltip = TerminalTooltipPresenter.Service?.CreateSupplementalTooltip(this);
        _screen = new StorageScreen(Columns, TerminalWindowMetrics.Rows, services.Search);
        _pictureCapture = new ItemPictureCapture(new PictureSourceChain<GameItem>(FindPresentationSample),
            message => services.WriteWarning(message), "terminal");
        _pictures = new TerminalSnapshotCache<ItemPicture>(KeptPicture,
            (entry, error) => _pictureCapture.Failed(entry.Key, entry.SpriteKey, error));
        _grid = new UiItemGrid(_pictureCapture, showBadge: true, host.Metrics);
        _decorations = new SlotDecorationLayer(_grid, key => _host.Icons.Overlay(key), services.WriteDiagnostic);
        _potentialTargetHighlight = new TerminalPotentialTargetHighlightView(services.WriteDiagnostic);
        _attributes = new EntryAttributeReader(services.AttributeCaptures, FindPresentationSample, services.WriteDiagnostic);
        _decorationRefresh = new TerminalDecorationRefresh(services.Decorations, ScheduleDecorationRefresh,
            DrawDecorations, _decorations.Clear);
    }

    private CustomUIWindow Window => _host.Window;

    private TerminalDiagnostics? Diagnostics => _host.Diagnostics;

    private void BuildSidePanel(IStorageSidePanel panel, UiComposition builder, StorageSidePanelLayout layout)
    {
        try
        {
            _sidePanels.Add(panel.Build(builder, _host, layout));
        }
        catch (Exception error)
        {
            // The grid stays usable without the column.
            _services.WriteWarning($"storage side panel failed to build ({error.GetType().Name})");
        }
    }

    private void ForEachSidePanel(Action<IStorageSidePanelView> action, string step)
    {
        foreach (var panel in _sidePanels)
        {
            try
            {
                action(panel);
            }
            catch (Exception error)
            {
                _services.WriteWarning($"storage side panel failed to {step} ({error.GetType().Name})");
            }
        }
    }

    /// <inheritdoc />
    public void Build(RectTransform container)
    {
        if (_container != null) throw new InvalidOperationException("The storage view is already built.");
        _container = container ?? throw new ArgumentNullException(nameof(container));
        var rows = _host.Rows;
        _screen.SetRows(rows);
        var text = _services.Text;
        var slots = _host.Metrics;
        var gridWidth = TerminalWindowMetrics.GetGridWidth(slots);
        var gridHeight = TerminalWindowMetrics.GetGridHeight(slots, rows);
        var bodyWidth = gridWidth + Gap + TerminalWindowMetrics.ScrollbarWidth;
        var searchHeight = TerminalWindowMetrics.GetSearchHeight(slots);
        var builder = new UiComposition(Window, container);
        builder.BeginColumn(spacing: RowGap);

        _screen.SetSearchText(_services.SearchText);
        // Side panels are read once per build; showing another view builds a new storage view. They stand beside both
        // the search box and the grid, so no space is left empty above them.
        var sidePanels = StorageSidePanels.Active(_host.Pipeline, _host.Context);
        var sideSpan = StorageSidePanels.Span(sidePanels, slots);
        if (sideSpan > 0)
        {
            builder.BeginRow(spacing: StorageSidePanels.Gap);
            var layout = new StorageSidePanelLayout(searchHeight, searchHeight + RowGap, gridHeight);
            foreach (var panel in sidePanels) BuildSidePanel(panel, builder, layout);
            builder.BeginColumn(spacing: RowGap);
        }

        // As wide as the grid, not over the scrollbar, so the search box and the grid share their edges.
        var searchField = builder.AddInput(text.Get("terminal_storage_search_placeholder"), _services.SearchText,
            onTyping: query =>
            {
                if (!AcceptsContentInput()) return;
                _services.SearchText = query ?? string.Empty;
                CancelDrag();
                _screen.SetSearchText(query);
                Refresh();
            });
        SearchInputs.Attach(searchField, text, "terminal_search_tip_title", _services.Search, syntax: true);
        _searchInput = searchField.Input;
        _inputHighlighter = _searchInput == null ? null : new TerminalInputHighlighter(_searchInput, _services.Search,
            query => _ready && _screen.HasSearchResults(query));
        TerminalControls.SetSize(searchField, gridWidth, searchHeight);
        TerminalControls.GrowText(searchField, TerminalWindowMetrics.TextStep(slots));

        builder.BeginRow(spacing: Gap);
        builder.BeginGrid(Columns, slots.SlotPixels, slots.SlotPixels, spacing: TerminalWindowMetrics.CellSpacing);
        // New slot panels hold no overlays yet, whatever the layer drew on the previous ones.
        _decorations.Reset();
        _grid.Build(builder, Columns * rows,
            index =>
            {
                Extract(index, IsShiftHeld() ? TerminalClick.All : TerminalClick.Stack);
            },
            index =>
            {
                if (_dropInput?.SuppressesViewInput == true) return;
                Extract(index, TerminalClick.Half);
            });
        _grid.DisableClickTint();
        builder.End();
        _scrollbar = TerminalScrollbar.Create(builder.CurrentContainer, TerminalWindowMetrics.ScrollbarWidth,
            gridHeight, TerminalWindowMetrics.ScrollbarHandle, row =>
            {
                if (!AcceptsContentInput()) return;
                // A band in progress and a kept selection both span rows, so scrolling keeps them.
                if (_dragController?.Phase is not (TerminalDragPhase.Selecting or TerminalDragPhase.Selected)) CancelDrag();
                _screen.SetScroll(row);
                Refresh();
                FollowBandScroll();
            });
        builder.End();
        if (sideSpan > 0)
        {
            builder.End();
            builder.End();
        }

        _status = builder.AddLabel(string.Empty);
        // One line; the full text stays in the tooltip. Part of TerminalWindowMetrics.GetChrome.
        TerminalControls.SetSize(_status, bodyWidth + sideSpan, TerminalWindowMetrics.GetStatusHeight(slots));
        if (_status.Text != null)
        {
            _status.Text.fontSize = TerminalWindowMetrics.GetStatusFontSize(slots);
            _status.Text.overflowMode = TextOverflowModes.Ellipsis;
        }

        builder.End();

        _loadOverlay = new TerminalLoadOverlay(container, Window, text);
        _offlineOverlay = _grid.Root is { } slotArea ? new TerminalOfflineOverlay(slotArea, Window) : null;
        SetContentInput(false);
        _dropHighlight = _grid.CreateDropHighlight(gridWidth, gridHeight);
        // The drop handler sits on the window root: its raycast treats every hit under that root as the terminal or
        // its frame. It answers only while this view is shown.
        _dropInput = Window.root.AddComponent<TerminalDropInputHandler>();
        _dropInput.Initialize(Window, AcceptsContentInput, StoreSelection, StoreSingle,
            (items, amount) => _services.StoreRefusals(items, amount, amount.HasValue),
            () => _services.InventoryPolicies.Revision, Diagnostics, ShowDragHint, SetDropHighlight, IsPointerOverSlots,
            IsLoadingContent, BlocksIdleContentInput);
        var dragLayer = Window.root.transform as RectTransform ?? throw new InvalidOperationException(
            "The terminal window root must be a RectTransform.");
        _dragGhost = new DragGhostView(dragLayer, _pictureCapture, slots);
        _dragAmountBadge = new DragAmountBadgeView(dragLayer, slots, _services.ReadDragBadgeStyle);
        _selectionBand = new TerminalSelectionBandView(dragLayer);
        _dragTargetResolver = new TerminalDragTargetResolver(Window, AcceptsContentInput,
            _dragGhostTransform(), _selectionBandTransform(), Diagnostics);
        _dragController = new TerminalDragController(() => IsDragSessionCurrent(),
            CurrentDragPage, () => _host.Pipeline.Revision,
            (shown, current, ids, revision, amount) => _menu.CreateDragBatch(shown, current, ids, revision, amount),
            ResolveDragTarget, ExtractDragBatch, CompleteDragBatch, HighlightGroups,
            ShowSelectionBand, ShowDragGhost, HideDragGhost, SetDragTargetFeedback, IsDragPointCurrent);
        _dropInput.SetGestureHandler(HandleDragGesture, () => _dragController?.AllowsPrimaryClick == true);
        // On the root as well, so the per-frame session check keeps running while the view is hidden.
        _refreshHandler = Window.root.AddComponent<TerminalInventoryRefreshHandler>();
        _refreshHandler.Initialize(PollInventory, ContentShown, ContentHidden);
    }

    /// <inheritdoc />
    public void Resume()
    {
        if (_container == null) return;
        CancelDrag();
        if (_ready) _loadScrollRow = _screen.ScrollRow;
        _suspended = false;
        ForEachSidePanel(panel => panel.Resume(), "resume");
        _networkSubscription?.Dispose();
        _networkSubscription = _services.SubscribeNetwork(change =>
        {
            if (!_host.IsCurrentSession()) return;
            if (change.Reason is NetworkChangeReason.ConfigChanged or NetworkChangeReason.ItemMetadataChanged)
            {
                _inventoryRevision++;
                _resetInventory = true;
            }
            else _checkNetwork = true;
        });
        BeginFirstLoad();
    }

    /// <inheritdoc />
    public void Suspend()
    {
        _suspended = true;
        ForEachSidePanel(panel => panel.Suspend(), "suspend");
        ContentHidden();
        CancelDrag();
        _hoverTooltip?.Dispose();
        _hoverTooltip = null;
        _submittedPanels = null;
        _submittedPanelSource = null;
        _networkSubscription?.Dispose();
        _networkSubscription = null;
        HideHoverTooltip();
        SetDropHighlight(TerminalDropHighlight.Hidden);
    }

    /// <inheritdoc />
    public ITerminalView CreateReturnView() => new StorageTerminalView(_services, _host)
    {
        _messageKey = _messageKey,
        _messageAmount = _messageAmount
    };

    public ITerminalView CreateLayoutView() => new StorageTerminalView(_services, _host)
    {
        _messageKey = _messageKey,
        _messageAmount = _messageAmount,
        _layoutSelection = _layoutSelection ?? Selection.Select(entry => entry.Id).ToArray()
    };

    public bool HasLayoutGesture => _dragController?.Phase is TerminalDragPhase.Waiting or TerminalDragPhase.Selecting
        or TerminalDragPhase.DraggingSingle or TerminalDragPhase.DraggingSelection;

    /// <inheritdoc />
    public IReadOnlyList<DisplayEntry> Selection
    {
        get
        {
            var controller = _dragController;
            if (!_ready || _suspended || controller == null || controller.Phase != TerminalDragPhase.Selected)
                return Array.Empty<DisplayEntry>();
            var selected = new HashSet<string>(controller.SelectedIds, StringComparer.Ordinal);
            return _screen.GetPage().Entries.Where(group => selected.Contains(group.Id)).ToArray();
        }
    }

    /// <inheritdoc />
    public void ClearSelection() => CancelDrag();

    /// <inheritdoc />
    public object? StoreState() => new StorageTerminalViewState(_services.SearchText, _ready ? _screen.ScrollRow : _loadScrollRow);

    /// <inheritdoc />
    public void RestoreState(object? state)
    {
        PrepareState(state);
        Publish();
    }

    public void Publish()
    {
        if (_preparedSearch == null) return;
        _services.SearchText = _preparedSearch;
        _preparedSearch = null;
    }

    internal void PrepareState(object? state)
    {
        if (state is not StorageTerminalViewState stored) return;
        CancelDrag();
        _preparedSearch = stored.SearchText;
        _screen.SetSearchText(stored.SearchText);
        _searchInput?.SetTextWithoutNotify(stored.SearchText);
        _loadScrollRow = stored.ScrollRow;
        if (_ready)
        {
            _screen.SetScroll(stored.ScrollRow);
            Refresh();
        }
    }

    /// <inheritdoc />
    public void SettingChanged(string settingName)
    {
        if (_ready && (settingName == StorageTerminalFeature.SortByName || settingName == StorageTerminalFeature.SortDirectionName))
            ApplySort();
    }

    /// <inheritdoc />
    public void ShowMessage(string textKey)
    {
        _messageKey = textKey;
        _messageAmount = 0;
        if (_ready) Refresh();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _suspended = true;
        ForEachSidePanel(panel => panel.Dispose(), "dispose");
        _sidePanels.Clear();
        ContentHidden();
        CancelDrag();
        _hoverTooltip?.Dispose();
        _hoverTooltip = null;
        _submittedPanels = null;
        _submittedPanelSource = null;
        HideHoverTooltip();
        _networkSubscription?.Dispose();
        _networkSubscription = null;
        if (_dropInput != null)
        {
            _dropInput.SetGestureHandler(null);
            UnityEngine.Object.Destroy(_dropInput);
        }
        if (_refreshHandler != null)
        {
            _refreshHandler.Detach();
            UnityEngine.Object.Destroy(_refreshHandler);
        }
        _dragGhost?.Dispose();
        _dragAmountBadge?.Dispose();
        _selectionBand?.Dispose();
        _targetHover.Dispose();
        _potentialTargetHighlight.Dispose();
        _dragController = null;
        _dragTargetResolver = null;
        _dragGhost = null;
        _dragAmountBadge = null;
        _selectionBand = null;
        _dropInput = null;
        _refreshHandler = null;
        _inputHighlighter?.Dispose();
        _inputHighlighter = null;
        _searchInput = null;
        _loadOverlay = null;
        _offlineOverlay = null;
        _pictures.Clear();
        _pictureCapture.ResetDiagnostics();
        _dropHighlight = null;
        _status = null;
        _scrollbar = null;
        _menu.Reset();
        _storageUnavailable = false;
        _grid.Reset();
        _decorations.Reset();
        _messageKey = null;
        _hintPanels = null;
        _hoverPanels = null;
        if (_container != null) UiComposition.Clear(_container);
        _container = null;
    }

    private void ApplySort()
    {
        CancelDrag();
        _menu.SetSort(_services.Settings.SortOrder, _services.Settings.SortDirection);
        ApplyMenuView(preserveView: true);
    }

    private bool IsPointerOverSlots()
    {
        if (_dropHighlight == null || _suspended) return false;
        return RectTransformUtility.RectangleContainsScreenPoint(_dropHighlight.rectTransform, Input.mousePosition,
            EventCamera());
    }

    private Camera? EventCamera()
    {
        var canvas = Window.root.GetComponentInParent<Canvas>();
        return canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
    }

    private void SetDropHighlight(TerminalDropHighlight state) => UiItemGrid.SetDropHighlight(_dropHighlight, state);

    private bool HandleDragGesture(PointerGesture gesture, float? nativeThreshold)
    {
        var controller = _dragController;
        if (!AcceptsContentInput() || controller == null || !gesture.IsValid) return false;
        switch (gesture.Phase)
        {
            case PointerGesturePhase.Press when gesture.Button == GestureButton.Primary:
                var page = CurrentDragPage();
                var candidates = BuildDragCandidates(page);
                var slotIndex = _grid.IndexAt(new Vector2(gesture.Position.X, gesture.Position.Y), EventCamera(), page.Slots.Count);
                var region = DragRegionAt(gesture.Position, slotIndex, page);
                var slotId = slotIndex >= 0 ? page.Slots[slotIndex].Group?.Id : null;
                var pressed = controller.Press(gesture.Position, region, slotId, page, candidates, nativeThreshold,
                    allPieces: gesture.Shift);
                if (pressed && controller.Phase == TerminalDragPhase.Selecting)
                {
                    _bandOrigin = gesture.Position;
                    _bandScroll = page.ScrollRow;
                }
                return pressed;
            case PointerGesturePhase.Press when gesture.Button == GestureButton.Secondary:
                controller.Halve(gesture.Position);
                return controller.OwnsGesture;
            case PointerGesturePhase.Move:
                controller.Move(gesture.Position);
                return controller.OwnsGesture;
            case PointerGesturePhase.Wheel:
                controller.Wheel(gesture.WheelSteps, gesture.Position);
                return controller.OwnsGesture;
            case PointerGesturePhase.Release when gesture.Button == GestureButton.Primary:
                if (!AcceptsContentCommit())
                {
                    controller.Cancel();
                    NotifySelectionChanged();
                    return true;
                }
                if (controller.Phase is TerminalDragPhase.DraggingSingle or TerminalDragPhase.DraggingSelection &&
                    TerminalSampleSinks.Find(gesture.Position) is { } sink)
                {
                    controller.CancelAndCommitSample(() =>
                    {
                        var samples = DraggedSamples().Select(key => new TerminalRuleSample(key, _pictures.Get(key))).ToArray();
                        var commit = sink.PrepareCommit(gesture.Position, samples, _dragRepresentative);
                        return commit == null ? null : () =>
                        {
                            if (AcceptsContentCommit()) commit();
                        };
                    });
                    NotifySelectionChanged();
                    return true;
                }
                return controller.Release(gesture.Position);
            case PointerGesturePhase.Cancel:
                controller.Cancel();
                return false;
            default:
                return false;
        }
    }

    private IReadOnlyList<DragSelectionCandidate<string>> BuildDragCandidates(StorageScreenPage page)
    {
        var candidates = new List<DragSelectionCandidate<string>>();
        for (var index = 0; index < page.Slots.Count; index++)
        {
            var group = page.Slots[index].Group;
            if (group == null || group.Total <= 0 ||
                !_grid.TryGetScreenBounds(index, EventCamera(), out var bounds) || !bounds.HasArea) continue;
            candidates.Add(new DragSelectionCandidate<string>(group.Id, bounds, index));
        }
        return candidates;
    }

    private TerminalDragRegion DragRegionAt(PointerPoint point, int slotIndex, StorageScreenPage page)
    {
        var container = _container;
        var screenPoint = new Vector2(point.X, point.Y);
        var camera = EventCamera();
        if (container == null || !NativeWindowLayer.AllowsTerminalContentGesture(Window, container, screenPoint, camera) ||
            IsControlArea(_searchInput?.transform as RectTransform, screenPoint, camera) ||
            IsControlArea(_scrollbar?.transform as RectTransform, screenPoint, camera))
            return TerminalDragRegion.Other;
        if (slotIndex >= 0 && slotIndex < page.Slots.Count)
        {
            var group = page.Slots[slotIndex].Group;
            return group != null && group.Total > 0 ? TerminalDragRegion.Slot : TerminalDragRegion.Content;
        }

        return TerminalDragRegion.Content;
    }

    private static bool IsControlArea(RectTransform? rect, Vector2 point, Camera? camera) =>
        rect != null && RectTransformUtility.RectangleContainsScreenPoint(rect, point, camera);

    private bool ResolveDragTarget(PointerPoint point, out InventoryDropTarget? target,
        out TerminalDragTargetState state)
    {
        // A mod page that takes samples, such as a bus item list, comes before native targets: it only reads keys.
        var sink = TerminalSampleSinks.Find(point);
        if (!ReferenceEquals(sink, _sampleSink)) _sampleSink?.ClearHover();
        _sampleSink = sink;
        if (sink != null)
        {
            sink.Hover(point, DraggedSamples());
            target = null;
            state = TerminalDragTargetState.None;
            return false;
        }

        if (_dragTargetResolver != null) return _dragTargetResolver.TryResolveCandidate(point, out target, out state);
        target = null;
        state = TerminalDragTargetState.Rejected;
        return false;
    }

    private TerminalExtractionResult ExtractDragBatch(TerminalDragBatch batch, InventoryDropTarget target)
    {
        var operation = _services.Transfers.Begin("drag", batch.RequestedPieces);
        try
        {
            var result = _services.ExtractBatch(batch, target, operation);
            _services.Transfers.Extracted(operation, result);
            return result;
        }
        catch (Exception error)
        {
            operation.Record(error);
            _services.Transfers.Failed(operation, extraction: true);
            throw;
        }
    }

    private void CompleteDragBatch(TerminalExtractionResult? result, Exception? error)
    {
        if (!IsDragSessionCurrent()) return;
        if (error != null)
        {
            _messageKey = "terminal_storage_no_items";
            _messageAmount = 0;
        }
        else if (result != null)
        {
            _messageKey = result.MessageKey;
            _messageAmount = result.ExtractedAmount;
        }
        ShowOperationResult();
    }

    private void HighlightGroups(IReadOnlyList<string> selectedIds)
    {
        var selected = new HashSet<string>(selectedIds, StringComparer.Ordinal);
        var slots = _screen.GetPage().Slots;
        for (var index = 0; index < slots.Count; index++)
        {
            var group = slots[index].Group;
            _grid.SetSelected(index, group != null && selected.Contains(group.Id));
        }
    }

    private void ShowSelectionBand(PointerRectangle? bounds)
    {
        // After a scroll the fixed corner can lie beyond the window; the frame is drawn only within the window.
        if (bounds.HasValue && TryClipToWindow(bounds.Value, out var shown)) _selectionBand?.Show(shown, EventCamera());
        else _selectionBand?.Hide();
    }

    private bool TryClipToWindow(PointerRectangle bounds, out PointerRectangle clipped)
    {
        var camera = EventCamera();
        var (min, max) = ScreenCorners(Window.Rect, camera);
        // Once the rows scrolled, the fixed corner stands for a row outside the view: the frame stops at the grid's
        // top or bottom edge instead of running over the search box or the status line.
        if (_dragController?.Phase == TerminalDragPhase.Selecting && _dropHighlight != null &&
            CurrentDragPage().ScrollRow != _bandScroll)
        {
            var (gridMin, gridMax) = ScreenCorners(_dropHighlight.rectTransform, camera);
            min.y = Mathf.Max(min.y, gridMin.y);
            max.y = Mathf.Min(max.y, gridMax.y);
        }
        clipped = new PointerRectangle(Mathf.Max(bounds.MinX, min.x), Mathf.Max(bounds.MinY, min.y),
            Mathf.Min(bounds.MaxX, max.x), Mathf.Min(bounds.MaxY, max.y));
        return clipped.MinX <= clipped.MaxX && clipped.MinY <= clipped.MaxY;
    }

    private static (Vector2 Min, Vector2 Max) ScreenCorners(RectTransform rect, Camera? camera)
    {
        var corners = new Vector3[4];
        rect.GetWorldCorners(corners);
        return (RectTransformUtility.WorldToScreenPoint(camera, corners[0]),
            RectTransformUtility.WorldToScreenPoint(camera, corners[2]));
    }

    /// <summary>
    /// Keeps a band in progress on the rows it was pressed on after the view scrolled. Its candidates are the rows
    /// between the press view and the current view, placed where they would be drawn, so rows that scrolled away stay
    /// selected while rows beyond the current view are not selected before they are seen.
    /// </summary>
    private void FollowBandScroll()
    {
        var controller = _dragController;
        if (controller?.Phase != TerminalDragPhase.Selecting) return;
        var page = CurrentDragPage();
        var camera = EventCamera();
        var rows = _host.Rows;
        var top = new PointerRectangle[Columns];
        for (var column = 0; column < Columns; column++)
        {
            if (!_grid.TryGetScreenBounds(column, camera, out top[column]))
            {
                CancelDrag();
                return;
            }
        }
        if (rows < 2 || !_grid.TryGetScreenBounds(Columns, camera, out var second))
        {
            CancelDrag();
            return;
        }
        var pitch = top[0].MaxY - second.MaxY;
        var candidates = new List<DragSelectionCandidate<string>>();
        var last = Math.Max(_bandScroll, page.ScrollRow) + rows - 1;
        for (var row = Math.Min(_bandScroll, page.ScrollRow); row <= last; row++)
        {
            var shift = (row - page.ScrollRow) * pitch;
            for (var column = 0; column < Columns; column++)
            {
                var index = row * Columns + column;
                if (index >= page.Entries.Count) break;
                var group = page.Entries[index];
                if (group.Total <= 0) continue;
                var cell = top[column];
                candidates.Add(new DragSelectionCandidate<string>(group.Id,
                    new PointerRectangle(cell.MinX, cell.MinY - shift, cell.MaxX, cell.MaxY - shift), index));
            }
        }
        var origin = new PointerPoint(_bandOrigin.X, _bandOrigin.Y + (page.ScrollRow - _bandScroll) * pitch);
        controller.ScrollSelection(origin, candidates);
    }

    private void ShowDragGhost(PointerPoint point, string? amount)
    {
        var controller = _dragController;
        if (controller == null || _dragGhost == null) return;
        if (controller.Phase == TerminalDragPhase.DraggingSelection)
        {
            if (!_multiGhostPrepared)
            {
                var selected = new HashSet<string>(controller.SelectedIds, StringComparer.Ordinal);
                var groups = _screen.GetPage().Slots.Select(slot => slot.Group)
                    .Where(group => group != null && selected.Contains(group.Id))
                    .ToDictionary(group => group!.Id, group => group!, StringComparer.Ordinal);
                var pictures = new List<ItemPicture?>();
                var offsets = new List<DragGhostOffset>();
                foreach (var candidate in controller.Candidates)
                {
                    if (!groups.TryGetValue(candidate.Id, out var group)) continue;
                    pictures.Add(_pictures.Get(group.Representative.Key));
                    offsets.Add(new DragGhostOffset(candidate.Bounds, controller.Origin));
                }
                _dragRepresentative = pictures.FirstOrDefault();
                _dragGhost.BeginMultiple(pictures, offsets);
                _multiGhostPrepared = true;
            }
            _dragGhost.MoveMultiple(point, EventCamera());
            return;
        }
        var selectedId = controller.SelectedIds.FirstOrDefault();
        if (!_potentialTargetsPrepared)
        {
            var batch = controller.CreatePreviewBatch();
            var source = batch?.Steps.FirstOrDefault().Key;
            if (source != null && FindPreviewSample(source) is { } root) _potentialTargetHighlight.Show(root);
            _potentialTargetsPrepared = true;
        }
        var singleGroup = _screen.GetPage().Slots.Select(slot => slot.Group)
            .FirstOrDefault(candidate => candidate != null && candidate.Id == selectedId);
        _dragRepresentative = singleGroup == null ? null : _pictures.Get(singleGroup.Representative.Key);
        var camera = EventCamera();
        _dragGhost.Show(_dragRepresentative, point, camera, 0.8f);
        if (amount != null) _dragAmountBadge?.Show(amount, point, camera, Time.unscaledTimeAsDouble);
    }

    private IReadOnlyList<ItemKey> DraggedSamples()
    {
        var batch = _dragController?.CreatePreviewBatch();
        if (batch == null) return Array.Empty<ItemKey>();
        var keys = new List<ItemKey>();
        foreach (var step in batch.Steps)
            if (!keys.Contains(step.Key)) keys.Add(step.Key);
        return keys;
    }

    private void HideDragGhost()
    {
        _sampleSink?.ClearHover();
        _sampleSink = null;
        _multiGhostPrepared = false;
        _dragRepresentative = null;
        _potentialTargetsPrepared = false;
        _potentialTargetHighlight.Hide();
        _dragGhost?.Hide();
        _dragAmountBadge?.Hide();
    }

    private void SetDragTargetFeedback(TerminalDragTargetState state, InventoryDropTarget? target)
    {
        if (state == TerminalDragTargetState.None || target == null)
        {
            ClearTargetPreview();
            _potentialTargetHighlight.SetCovered(null, null, _targetHover);
            _targetHover.Hide();
            HideTargetTooltip();
            return;
        }

        var batch = _dragController?.CreatePreviewBatch();
        var useAnchor = _dragController?.PreviewUsesAnchor == true && target.Anchor.HasValue;
        if (state == TerminalDragTargetState.Rejected) ClearTargetPreview();
        else if (batch != null) UpdateTargetPreview(batch, target, useAnchor);
        else ClearTargetPreview();

        var admission = state == TerminalDragTargetState.Rejected ? false : _previewAdmission;
        var color = admission.HasValue
            ? admission.Value ? RenderHandler.BackgroundColor.Green : RenderHandler.BackgroundColor.Red
            : RenderHandler.BackgroundColor.Blue;
        _potentialTargetHighlight.SetCovered(target.HoveredItem,
            target.HoveredItem == null && !useAnchor ? target.Inventory : null, _targetHover);
        _targetHover.Show(target, useAnchor, color);
        ShowTargetTooltip();
    }

    private void UpdateTargetPreview(TerminalDragBatch batch, InventoryDropTarget target, bool useAnchor)
    {
        var anchor = useAnchor ? target.Anchor : null;
        if (ReferenceEquals(_previewBatch, batch) && SameTarget(_previewTarget, target) &&
            Nullable.Equals(_previewAnchor, anchor) && Time.unscaledTime - _previewCheckedAt < PreviewRefreshInterval)
            return;

        _previewTarget = target;
        _previewAnchor = anchor;
        _previewBatch = batch;
        _previewCheckedAt = Time.unscaledTime;
        _previewAdmission = null;
        _targetTooltip = null;

        if (_dragController?.Phase == TerminalDragPhase.DraggingSelection)
        {
            var checkedKeys = new HashSet<ItemKey>();
            foreach (var step in batch.Steps)
            {
                if (!checkedKeys.Add(step.Key)) continue;
                var eligible = ProbeTarget(target, step.Key, false, out _);
                if (eligible == true)
                {
                    _previewAdmission = true;
                    return;
                }
                if (eligible == false) _previewAdmission = false;
            }
            return;
        }

        _previewAdmission = ProbeTarget(target, batch.Steps[0].Key, useAnchor, out var source, single: true);
        if (source == null || target.HoveredItem is not { } item || UISettings.current == null) return;
        try
        {
            var builder = new RichTextBuilder(60);
            if (_previewAdmission is { } admission)
            {
                _targetTooltip = RichTextGenerator.InsertItemInOtherItem(source, item, admission, builder);
            }
            else
            {
                // Auto-placement is decided on release. Show the native action text in a neutral color.
                var sourceName = source.GetDisplayName(preferCustomName: true);
                var targetName = item.GetDisplayName(preferCustomName: true);
                _targetTooltip = builder.Add(LocHelper.GetLocalizedMechanic("mech_drag_insert_into", sourceName,
                    $"<u>{targetName}</u>"), RenderHandler.ColorPalette.LightGray).Build();
            }
            _targetTooltipOffset = new Vector2(32f + source.modifiedShape.globalWidth * UISettings.current.gridSize / 2f, 0f);
        }
        catch (Exception error) when (error is not OutOfMemoryException && error is not StackOverflowException &&
                                      error is not AccessViolationException)
        {
            Diagnostics?.Record("terminal_drop_tooltip_failed", $"error={error.GetType().Name}");
        }
    }

    private bool? ProbeTarget(InventoryDropTarget target, ItemKey key, bool useAnchor, out GameItem? root,
        bool single = false)
    {
        root = null;
        try
        {
            root = FindPreviewSample(key);
            if (root == null) return null;
            return single ? target.PreviewWholeAcceptance(root, useAnchor) : target.MayAccept(root);
        }
        catch (Exception error) when (error is not OutOfMemoryException && error is not StackOverflowException &&
                                      error is not AccessViolationException)
        {
            root = null;
            Diagnostics?.Record("terminal_drop_preview_failed", $"error={error.GetType().Name}");
            return null;
        }
    }

    private void ShowTargetTooltip()
    {
        var overlay = OverlayHandler.current;
        if (_targetTooltip == null || overlay == null)
        {
            HideTargetTooltip();
            return;
        }
        if (_showingTooltip) HideHoverTooltip();
        overlay.ShowTooltip(Input.mousePosition, _targetTooltipOffset, _targetTooltip);
        _targetTooltipOverlay = overlay;
    }

    private static bool SameTarget(InventoryDropTarget? left, InventoryDropTarget right) =>
        left != null && ReferenceEquals(left.Inventory, right.Inventory) &&
        ReferenceEquals(left.HoveredItem, right.HoveredItem);

    private void ClearTargetPreview()
    {
        _previewTarget = null;
        _previewAnchor = null;
        _previewBatch = null;
        _previewAdmission = null;
        _targetTooltip = null;
    }

    private void HideTargetTooltip()
    {
        var overlay = _targetTooltipOverlay;
        _targetTooltipOverlay = null;
        if (overlay != null && ReferenceEquals(overlay, OverlayHandler.current)) overlay.HideTooltip();
    }

    private bool IsDragSessionCurrent() => AcceptsContentInput() && Application.isFocused &&
        (NativeWindowLayer.IsFocused(Window) || NativeWindowLayer.IsPressedOnTop(Window));

    private bool IsDragPointCurrent(PointerPoint point) => IsDragSessionCurrent() &&
        RectTransformUtility.RectangleContainsScreenPoint(Window.Rect, new Vector2(point.X, point.Y), EventCamera());

    // Only the revision actually projected into the screen may label its groups.
    private StorageScreenPage CurrentDragPage() => _screen.GetPage(_pipelineRevision);

    private void CancelDrag()
    {
        _dragController?.Cancel();
        NotifySelectionChanged();
    }

    /// <summary>Lets the docks re-evaluate actions that read the kept selection once it changes.</summary>
    private void NotifySelectionChanged()
    {
        var controller = _dragController;
        var kept = controller != null && controller.Phase == TerminalDragPhase.Selected;
        var ids = kept ? controller!.SelectedIds : Array.Empty<string>();
        if (kept == _notifiedSelectionKept && ReferenceEquals(ids, _notifiedSelectionIds)) return;
        _notifiedSelectionKept = kept;
        _notifiedSelectionIds = ids;
        _host.RefreshButtons();
    }

    private Transform? _dragGhostTransform() => Window.root.transform.Find("drag_ghost");

    private Transform? _selectionBandTransform() => Window.root.transform.Find("terminal_selection_band");

    private void SyncSlotPicture(int index, TerminalEntry? entry)
    {
        _grid.ShowPicture(index, entry == null ? null : _pictures.GetOrCapture(entry), entry != null);
    }

    /// <summary>
    /// Shows the drop hint over the terminal, or hides it when <paramref name="count"/> is zero. A null
    /// <paramref name="refusal"/> accepts a single-item preview unless <paramref name="pending"/> is true.
    /// </summary>
    private void ShowDragHint(int count, GameItem? refused, string? refusal, bool pending, bool canAttemptOthers)
    {
        var overlay = OverlayHandler.current;
        if (overlay == null)
        {
            return;
        }

        if (count == 0)
        {
            overlay.HideTooltip();
            return;
        }

        _grid.HideTooltips();

        overlay.ShowTooltip(Input.mousePosition, new Vector2(32f, 0f),
            TerminalDropHint.Build(_services.Text, count, refused, refusal, pending, canAttemptOthers));
    }

    private void StoreSelection(IReadOnlyList<GameItem> items)
    {
        if (!AcceptsContentCommit()) return;

        var operation = _services.Transfers.Begin("store_selection", items.Count);
        var result = Store(operation, () => _menu.HandleInsertion(() => _services.StoreSelection(items, operation)));
        ShowStoreResult(result);
    }

    private void StoreSingle(GameItem item, int amount)
    {
        if (!AcceptsContentCommit()) return;
        var operation = _services.Transfers.Begin("store_single", 1);
        var result = Store(operation, () => _menu.HandleInsertion(() => _services.StoreSingle(item, amount, operation)));
        ShowStoreResult(result);
    }

    private void ShowStoreResult(TerminalInsertionResult result)
    {
        _messageKey = result.MessageKey;
        _messageAmount = result.StoredAmount;
        ShowOperationResult();
    }

    private TerminalInsertionResult Store(TransferOperation operation, Func<TerminalInsertionResult> store)
    {
        try
        {
            var result = store();
            _services.Transfers.Stored(operation, result);
            return result;
        }
        catch (Exception error)
        {
            operation.Record(error);
            _services.Transfers.Failed(operation, extraction: false);
            throw;
        }
    }

    private void ShowOperationResult()
    {
        DrawPageControls(_screen.GetPage(), _storageUnavailable, _screen.PageSize);
    }

    private GameItem? FindPreviewSample(ItemKey key) => _inventory?.FindPreviewSample(key);

    private void PollInventory()
    {
        if (_container == null || !_host.IsCurrentSession() || _suspended || !Window.IsVisible) return;
        CheckNetwork();
        if (_resetInventory)
        {
            if (_ready) _loadScrollRow = _screen.ScrollRow;
            CancelDrag();
            BeginFirstLoad();
        }
        if (!_ready)
        {
            StepFirstLoad();
            return;
        }
        if (_dragController?.Phase != TerminalDragPhase.Idle && !IsDragSessionCurrent()) CancelDrag();
        NotifySelectionChanged();
        _dragAmountBadge?.Tick(Time.unscaledTimeAsDouble);
        _targetHover.RetryIncompleteHighlight();
        var search = _services.Search;
        if (_searchRevision != search.ConfigurationRevision)
        {
            CancelDrag();
            _searchRevision = search.ConfigurationRevision;
            Refresh();
        }
        if (_pipelineRevision != _host.Pipeline.Revision) Regroup();
        else if (_filterRevision != _host.Pipeline.FilterRevision) Refilter();
        ApplyWheel();
        // Releasing Shift during a drag must not reorder its source slot.
        var viewChanged = _menu.SetPaused(IsShiftHeld() || _dragController?.PausesResort == true);
        try
        {
            if (_inventory == null || !_inventory.TryDrain(out var changes))
            {
                _resetInventory = true;
                return;
            }
            CheckNetwork();
            if (!AcceptsContentInput()) return;
            var inventoryChanged = ApplyInventoryChanges(changes, out var samplesChanged);
            CheckNetwork();
            if (!AcceptsContentInput()) return;
            if (viewChanged) ApplyMenuView(preserveView: true);
            else if (inventoryChanged || samplesChanged)
            {
                if (!inventoryChanged) _decorationRefresh.SamplesChanged();
                _screen.ApplyInventoryChanges(_menu.GetEntries());
                Refresh();
            }
            UpdateHoverTooltip();
        }
        catch (Exception error)
        {
            _resetInventory = true;
            _services.WriteWarning($"terminal_inventory_update failed={error.GetType().Name}");
        }
    }

    /// <summary>
    /// Scrolls one page per wheel notch while the pointer is over the window, also while a band is drawn. During a
    /// native drag the wheel belongs to the game (rotation and drag amount), so it is left alone.
    /// </summary>
    private void ApplyWheel()
    {
        if (_dropInput?.SuppressesViewInput == true && _dragController?.Phase != TerminalDragPhase.Selecting) return;
        var delta = Input.mouseScrollDelta.y;
        if (delta == 0f || TerminalContentInputShield.IsTopmostAt(Input.mousePosition)) return;
        if (TerminalTooltipPresenter.ConsumeScroll(Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt), delta, Time.frameCount)) return;
        if (_scrollbar == null || !Window.IsVisible || _suspended || _host.Shield == null) return;
        if (ItemMouseDragHandler.current?.IsDraggingItem == true ||
            ItemMultiSelectHandler.current?.IsGroupDragging == true)
        {
            return;
        }

        if (RectTransformUtility.RectangleContainsScreenPoint(Window.Rect, Input.mousePosition, EventCamera()) &&
            SampleDropHandler.IsPointerOverWindow(Window, _host.Shield))
        {
            _scrollbar.Wheel(delta);
        }
    }

    private bool ApplyInventoryChanges(IReadOnlyList<StorageService.SupplierStorage.Change> changes, out bool samplesChanged)
    {
        samplesChanged = false;
        if (changes.Count == 0) return false;
        var entries = new TerminalEntry[changes.Count];
        for (var index = 0; index < changes.Count; index++)
        {
            var change = changes[index];
            var entry = change.Entry;
            if (change.SampleChanged)
            {
                samplesChanged = true;
                _pictures.Forget(entry.Key);
                TerminalPictures.Forget(entry.Key);
                _attributes.Forget(entry.Key);
            }
            if (entry.Key.Equals(_hoverKey))
            {
                _hoverKey = null;
                _hoverSample = null;
                _hoverPanels = null;
            }
            entries[index] = new TerminalEntry(entry.Key, entry.Amount, entry.DisplayName, entry.SpriteKey,
                entry.SpriteWidth, entry.SpriteHeight, entry.Serial, Prepared(entry.Document), entry.TotalUnits);
        }
        var updated = _menu.ApplyChanges(entries);
        if (updated || !samplesChanged || _host.Pipeline.ActiveProjection(_host.Context) == null) return updated;
        _menu.Reproject();
        return true;
    }

    private SearchDocument Prepared(SearchDocument document)
    {
        var search = _services.Search;
        if (_preparedRevision != search.ConfigurationRevision)
        {
            _prepared = new ConditionalWeakTable<SearchDocument, SearchDocument>();
            _preparedRevision = search.ConfigurationRevision;
        }

        return _prepared.GetValue(document, search.PrepareDocument);
    }

    private void ApplyMenuView(bool preserveView, bool refresh = true)
    {
        if (!_menu.GetLinkState().IsConnected) _screen.SetOffline();
        else if (preserveView) _screen.UpdateEntriesInOrder(_menu.GetEntries());
        else _screen.SetEntriesInOrder(_menu.GetEntries());
        if (refresh) Refresh();
    }

    private static bool IsShiftHeld() => Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

    /// <summary>Takes from a slot: left click one piece, right click half of its pieces, Shift + left click all.</summary>
    private void Extract(int index, TerminalClick click)
    {
        if (!AcceptsContentCommit()) return;
        var suppressed = click == TerminalClick.Half
            ? _dropInput?.SuppressesViewInput
            : _dropInput?.SuppressesPrimaryClick;
        if (suppressed == true)
        {
            Diagnostics?.Record("extract_click_suppressed", $"click={click} phase={_dragController?.Phase}");
            return;
        }
        if (!_host.IsCurrentSession()) return;

        var page = _screen.GetPage();
        if (index < 0 || index >= page.Slots.Count) return;
        var group = page.Slots[index].Group;
        if (group == null || group.Total <= 0) return;
        var pieces = TerminalClickAmount.For(click, group.Total);
        RecordIdentities(group);
        var mode = click == TerminalClick.Half ? "half" : click == TerminalClick.All ? "all" : "single";
        var operation = _services.Transfers.Begin(mode, pieces);
        TerminalExtractionResult result;
        try
        {
            result = _menu.HandleGroupInteraction(group, pieces, (entry, count) => _services.Extract(entry, count, operation));
        }
        catch (Exception error)
        {
            operation.Record(error);
            _services.Transfers.Failed(operation, extraction: true);
            throw;
        }
        _services.Transfers.Extracted(operation, result);
        _messageKey = result.MessageKey;
        _messageAmount = result.ExtractedAmount;
        ShowOperationResult();
    }

    // With the item identity log on, writes the full identity of the clicked slot's members before they move, so the
    // log shows exactly which data keeps entries apart. Values are included; ordinary logs never get this.
    private void RecordIdentities(DisplayEntry group)
    {
        if (!_services.IdentityLogEnabled()) return;
        foreach (var member in group.Members.Take(MaxDumpedMembers))
            _services.WriteIdentity($"pieces={member.Amount} units={member.TotalUnits}\n{ItemIdentityDump.ToJson(member.Key)}");
    }

    private IReadOnlyList<ProjectedGroup> Project(IReadOnlyList<TerminalEntry> entries)
    {
        if (entries.Count == 0) return Array.Empty<ProjectedGroup>();
        var context = _host.Context;
        var projector = _host.Pipeline.ActiveProjection(context);
        var start = Stopwatch.GetTimestamp();
        var attributes = projector == null ? EntryAttributes.Empty : _attributes.Read(entries, projector.RequiredAttributes);
        var read = Stopwatch.GetTimestamp();
        var groups = _host.Pipeline.Project(entries, context, attributes);
        if (_layoutParts is { } parts)
        {
            parts.Attributes += read - start;
            parts.Project += Stopwatch.GetTimestamp() - read;
        }
        return groups;
    }

    /// <summary>The plan of the main thread: the pipeline's guarded filter and the projection through this view.</summary>
    private StorageViewPlan MainPlan()
    {
        var context = _host.Context;
        return new StorageViewPlan(_host.Pipeline.CreateFilter(context),
            _host.Pipeline.ActiveProjection(context) == null ? null : Project);
    }

    /// <summary>Filters, groups and sorts again, for example after the stacking rules or the installed modules changed.</summary>
    private void Regroup()
    {
        if (_container == null) return;
        CancelDrag();
        _pipelineRevision = _host.Pipeline.Revision;
        _filterRevision = _host.Pipeline.FilterRevision;
        _attributes.Clear();
        _hoverPanels = null;
        _menu.SetPlan(MainPlan());
        _screen.InvalidatePage();
        ApplyMenuView(preserveView: true);
    }

    /// <summary>
    /// Lists entries again after a filter stage changed what it lists. Read attributes stay valid; the page starts over
    /// because the player chose another set of entries.
    /// </summary>
    private void Refilter()
    {
        if (_container == null) return;
        CancelDrag();
        _filterRevision = _host.Pipeline.FilterRevision;
        _menu.SetPlan(MainPlan());
        _screen.InvalidatePage();
        ApplyMenuView(preserveView: false);
    }

    /// <summary>
    /// Shows the native tooltip of a stored item of the hovered entry's type. The quantity stays on the slot badge
    /// and is never written to the sample. Only a tooltip this view showed is hidden again.
    /// </summary>
    private void UpdateHoverTooltip()
    {
        // The drag hint shares the overlay tooltip while an item is being dragged over the terminal.
        var dragging = ItemMouseDragHandler.current?.IsDraggingItem == true ||
            ItemMultiSelectHandler.current?.IsGroupDragging == true;
        var slotIndex = -1;
        var entry = Window.IsVisible && !dragging ? HoveredEntry(out slotIndex) : null;
        if (entry == null || entry.Amount <= 0)
        {
            HideHoverTooltip();
            return;
        }

        // Keep the hovered picture live (animation frames, growing crops); other slots update on each refresh.
        SyncSlotPicture(slotIndex, entry);

        if (!entry.Key.Equals(_hoverKey))
        {
            _hoverKey = entry.Key;
            _hoverSample = FindPresentationSample(entry.Key) as GameItemElement;
        }

        var overlay = OverlayHandler.current;
        if (_hoverSample == null || _hoverSample.IsDestroyed() || overlay == null)
        {
            HideHoverTooltip();
            return;
        }

        if (!_grid.MirrorLive(slotIndex, _hoverSample)) SyncSlotPicture(slotIndex, entry);

        // Rebuild every frame like ItemTooltipHandler: GetTooltip fires ModHook.OnCreateTooltip*, and mods that add
        // side panels (for example a contents preview) keep them only while the tooltip keeps being created.
        overlay.ShowTooltip(Input.mousePosition, new Vector2(32f, 0f), _services.RenderStoredTooltip(_hoverSample),
            NativeTooltipWidth(_hoverSample));
        _showingTooltip = true;
        ShowPanels(PanelsFor(slotIndex));
    }

    /// <summary>Uses the same maximum width rules as the native ItemTooltipHandler.</summary>
    private static int NativeTooltipWidth(GameItem item) =>
        item.IsTag("FEED_DISPENSER_TAG") ? 90
        : item.IsGameItemType("MACHINE") ? 72
        : item.IsTag("MACHINE_MANUAL_TAG") ? 120
        : 60;

    private TerminalEntry? HoveredEntry(out int slotIndex)
    {
        slotIndex = -1;
        // A hidden grid keeps its geometry, so its slots must not answer hovers while the view is suspended.
        if (!_ready || !Window.IsVisible || _host.Shield == null || _suspended ||
            !SampleDropHandler.IsPointerOverWindow(Window, _host.Shield))
        {
            return null;
        }

        var page = _screen.GetPage();
        var hovered = _grid.IndexAt(Input.mousePosition, EventCamera(), page.Slots.Count);
        if (hovered >= 0)
        {
            slotIndex = hovered;
            return page.Slots[hovered].Entry;
        }

        return null;
    }

    /// <summary>
    /// Shows the panels of the hovered slot below the native tooltip: the view's own hint panel first, then the panels
    /// features registered, each in the colors its feature chose. The native tooltip stays untouched.
    /// </summary>
    private void ShowPanels(IReadOnlyList<PanelText> panels)
    {
        if (_hoverTooltip == null) _hoverTooltip = TerminalTooltipPresenter.Service?.CreateSupplementalTooltip(this);
        if (_hoverTooltip == null) return;
        if (!ReferenceEquals(_submittedPanels, panels) || !Equals(_submittedPanelSource, _hoverKey))
        {
            if (_hoverTooltip is NativeTooltipService.TooltipGroup group)
            {
                group.SetSource(_hoverKey?.ToString() ?? string.Empty);
                group.HidePanelsExcept(panels.Select(panel => panel.Id));
            }
            foreach (var panel in panels)
            {
                var target = _hoverTooltip.AddPanel(panel.Id, panel.Order);
                if (target is NativeTooltipService.TooltipPanel native) native.SetExpandToContent(panel.ExpandToContent);
                target.SetRichText(panel.Builder);
                target.SetStyle(panel.Style);
            }
            _submittedPanels = panels;
            _submittedPanelSource = _hoverKey;
        }
        if (_hoverSample != null) _hoverTooltip.Show(Input.mousePosition);
    }

    private IReadOnlyList<PanelText> PanelsFor(int slotIndex)
    {
        var page = _screen.GetPage();
        var group = slotIndex >= 0 && slotIndex < page.Slots.Count ? page.Slots[slotIndex].Group : null;
        if (group == null)
            return _hintPanels ??= new[] { new PanelText(TooltipPanelDefinition.HintId, 0, BuildHint(null), _host.Pipeline.HintPanel.BorderRgb) };

        var selection = SelectedGroupsFor(group, page);
        var selectionIds = selection?.Select(selected => selected.Id).ToArray() ?? Array.Empty<string>();
        if (_hoverPanels != null && ReferenceEquals(_hoverHintGroup, group) &&
            _hoverHintRevision == _host.Pipeline.Revision && _hoverSelectionIds!.SequenceEqual(selectionIds))
            return _hoverPanels;

        _hoverHintGroup = group;
        _hoverHintRevision = _host.Pipeline.Revision;
        _hoverSelectionIds = selectionIds;
        var attributes = EntryAttributes.Empty;
        if ((selection != null || group.IsMixed) && _host.Pipeline.ActiveProjection(_host.Context) is { } projector)
        {
            var members = selection == null ? group.Members : selection.SelectMany(selected => selected.Members);
            attributes = _attributes.Read(members, projector.RequiredAttributes);
        }
        _hoverPanels = BuildPanels(group, selection, attributes);
        return _hoverPanels;
    }

    private IReadOnlyList<DisplayEntry>? SelectedGroupsFor(DisplayEntry hovered, StorageScreenPage page)
    {
        var controller = _dragController;
        if (controller?.Phase != TerminalDragPhase.Selected || controller.SelectedIds.Count < 2 ||
            !controller.SelectedIds.Contains(hovered.Id, StringComparer.Ordinal)) return null;
        var selected = new HashSet<string>(controller.SelectedIds, StringComparer.Ordinal);
        var groups = page.Slots.Select(slot => slot.Group)
            .Where(group => group != null && selected.Contains(group.Id) &&
                            group.Representative.Key.Identifier == hovered.Representative.Key.Identifier)
            .Select(group => group!).ToArray();
        return groups.Length > 1 ? groups : null;
    }

    private IReadOnlyList<PanelText> BuildPanels(DisplayEntry group, IReadOnlyList<DisplayEntry>? selection,
        EntryAttributes attributes)
    {
        var panels = selection == null
            ? _host.Pipeline.Tooltip(group, _host.Context, attributes)
            : _host.Pipeline.TooltipForSelection(group, _host.Context, selection, attributes);
        var result = new List<PanelText>
        {
            new(TooltipPanelDefinition.HintId, 0,
                BuildHint(panels.FirstOrDefault(panel => panel.Definition.Id == TooltipPanelDefinition.HintId)),
                _host.Pipeline.HintPanel.BorderRgb)
        };
        foreach (var panel in panels)
        {
            if (panel.Definition.Id == TooltipPanelDefinition.HintId) continue;
            result.Add(new PanelText(panel.Definition.Id, panel.Definition.Order,
                AddLines(new RichTextBuilder(), panel), panel.Definition.BorderRgb, panel.Definition.ExpandToContent));
        }

        return result;
    }

    /// <summary>The view's own panel: lines extensions added to it, then the usage hints.</summary>
    private RichTextBuilder BuildHint(TooltipPanel? added)
    {
        var builder = new RichTextBuilder(60);
        if (added != null) AddLines(builder, added).AddLine(string.Empty);
        var text = _services.Text;
        return builder
            .Section(text.Get("terminal_hint_title"))
            .Hint(text.Get("terminal_hint_left"))
            .Hint(text.Get("terminal_hint_right"))
            .Hint(text.Get("terminal_hint_shift"))
            .Hint(text.Get("terminal_hint_drag"))
            .Hint(text.Get("terminal_hint_drag_amount"));
    }

    private RichTextBuilder AddLines(RichTextBuilder builder, TooltipPanel panel)
    {
        foreach (var line in panel.Lines)
        {
            var value = Localize(line.TextKey, line.Args);
            _ = line.Role switch
            {
                TooltipRole.Title => builder.Title(value),
                TooltipRole.Label => builder.Section(value),
                _ => builder.Detail(value)
            };
        }
        return builder;
    }

    private string Localize(string key, IReadOnlyList<object> args) =>
        _services.Text.Get(key, args.Select(arg => arg is LocalizedText inner ? Localize(inner.TextKey, inner.Args) : arg).ToArray());

    private sealed class PanelText
    {
        internal PanelText(string id, int order, RichTextBuilder builder, int? borderRgb, bool expandToContent = false)
        {
            Id = id;
            Order = order;
            Builder = builder;
            ExpandToContent = expandToContent;
            Style = borderRgb.HasValue
                ? UiTooltipStyle.Rgb(borderRgb)
                : UiTooltipStyle.Native;
        }

        internal string Id { get; }
        internal int Order { get; }
        internal RichTextBuilder Builder { get; }
        internal UiTooltipStyle Style { get; }
        internal bool ExpandToContent { get; }
    }

    private void HideHoverTooltip()
    {
        if (_showingTooltip) OverlayHandler.current?.HideTooltip();
        _hoverTooltip?.Hide();

        _showingTooltip = false;
        _hoverKey = null;
        _hoverSample = null;
    }

    private void ShowDecorations()
    {
        if (CanShowDecorations()) _decorationRefresh.Show();
    }

    private bool CanShowDecorations() => _ready && !_suspended && _container != null && _refreshHandler != null &&
        _refreshHandler.isActiveAndEnabled && _host.IsCurrentSession();

    private Action? ScheduleDecorationRefresh(Action refresh)
    {
        var handle = ModHelper.StartCoroutine(_services.ModId, NextFrame(refresh));
        return handle == null ? null : () => StopDecorationRefresh(handle);
    }

    private void StopDecorationRefresh(Coroutine handle)
    {
        try { ModHelper.StopCoroutine(_services.ModId, handle); }
        catch (Exception error) { _services.WriteWarning($"terminal_decoration_cancel failed={error.GetType().Name}"); }
    }

    private static IEnumerator NextFrame(Action refresh)
    {
        yield return null;
        refresh();
    }

    private void DrawDecorations(StorageScreenPage page, bool storageAvailable)
    {
        if (!CanShowDecorations()) return;
        var external = _services.Decorations.EvaluatePage(page, storageAvailable, FindOwnedPreviewSample);
        var decorations = _host.Pipeline.DecoratePage(page, _host.Context, external);
        for (var index = 0; index < decorations.Count; index++) _decorations.Set(index, decorations[index]);
    }

    private GameItem? FindOwnedPreviewSample(ItemKey key)
    {
        var sample = FindPreviewSample(key);
        return sample != null && GeneralHelper.IsItemOwned(sample) ? sample : null;
    }

    private void Refresh()
    {
        if (_container == null) return;
        var page = _screen.GetPage();
        for (var index = 0; index < page.Slots.Count; index++)
        {
            var slot = page.Slots[index];
            var previous = _drawnPage != null && index < _drawnPage.Slots.Count ? _drawnPage.Slots[index] : null;
            if (previous != null && SameSlot(previous, slot) &&
                (slot.Amount == 0 || _pictures.Get(slot.Entry!.Key) != null)) continue;
            DrawSlot(index, slot, slot.Entry == null ? null : _pictures.GetOrCapture(slot.Entry));
        }
        _drawnPage = page;
        FinishPage(page);
    }

    private static bool SameSlot(TerminalSlotView left, TerminalSlotView right) =>
        left.Amount == right.Amount && Equals(left.Entry?.Key, right.Entry?.Key) && left.Group?.Id == right.Group?.Id;

    private ItemPicture KeptPicture(TerminalEntry entry)
    {
        if (TerminalPictures.TryGet(entry.Key, out var kept)) return kept;
        var picture = _pictureCapture.Capture(entry.Key, entry.SpriteKey);
        TerminalPictures.Keep(entry.Key, picture);
        return picture;
    }

    private void DrawSlot(int index, TerminalSlotView slot, ItemPicture? picture)
    {
        if (slot.Entry == null) _grid.SetEmpty(index);
        else
        {
            var available = slot.Amount > 0;
            _grid.SetEntry(index, available ? picture : null, available, available, slot.QuantityBadge);
        }
    }

    private void FinishPage(StorageScreenPage page)
    {
        _decorationRefresh.SetDisplayedPage(page, !_storageUnavailable);
        _dragController?.SynchronizePage();
        DrawPageControls(page, _storageUnavailable, _screen.PageSize);
        _messageKey = null;
        _inputHighlighter?.Refresh();
    }

    private void DrawPageControls(StorageScreenPage page, bool storageUnavailable, int pageSize)
    {
        var text = _services.Text;
        // An offline network lists nothing; the slots are dimmed and say why, as the status line does.
        var offlineKey = _menu.GetLinkState().StatusDescription ?? "terminal_storage_offline";
        if (page.State == TerminalDisplayState.Offline) _offlineOverlay?.Show(text.Get(offlineKey));
        else _offlineOverlay?.Hide();
        _status?.SetText(_messageKey == null && storageUnavailable
            ? text.Get("terminal_storage_unavailable")
            : _messageKey == null ? page.State switch
            {
                TerminalDisplayState.Loading => text.Get("terminal_storage_loading"),
                TerminalDisplayState.Offline => text.Get(offlineKey),
                TerminalDisplayState.Empty => text.Get("terminal_storage_empty"),
                _ => string.Empty
            }
            : text.Get(_messageKey, _messageAmount));
        if (_status != null)
        {
            TerminalTooltipPresenter.SetText(_status, _status.GetText());
        }

        _scrollbar?.SetRange(page.MaxScroll, pageSize, page.ScrollRow);
    }
}

/// <summary>What a rebuilt storage view restores: the search text and the first visible row.</summary>
internal sealed class StorageTerminalViewState
{
    internal StorageTerminalViewState(string searchText, int scrollRow)
    {
        SearchText = searchText ?? string.Empty;
        ScrollRow = scrollRow;
    }

    internal string SearchText { get; }

    internal int ScrollRow { get; }
}
