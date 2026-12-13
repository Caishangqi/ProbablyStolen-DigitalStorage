using System;
using System.Collections.Generic;
using System.Diagnostics;
using ProbablyStolen.DigitalStorage.Client.Interaction.Drag;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Platform.Client.Drag;
using ProbablyStolen.DigitalStorage.Platform.Storage;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.StorageTerminal;

internal sealed partial class StorageTerminalView
{
    private RectTransform? _shell;
    private TerminalFirstLoad? _bodyLoad;
    private int? _bodyShownFrame;
    private bool _bodyReady;
    private bool _bodyFailed;

    internal bool IsBuildingBody => !_suspended && !_bodyReady && !_bodyFailed && _shell != null;
    internal int SideSpan { get; private set; }

    /// <inheritdoc />
    public void Build(RectTransform container)
    {
        if (_shell != null) throw new InvalidOperationException("The storage view is already built.");
        _shell = container != null ? container : throw new ArgumentNullException(nameof(container));
        var slots = _host.Metrics;
        SideSpan = StorageSidePanels.Span(StorageSidePanels.Active(_host.Pipeline, _host.Context), slots);
        var layout = container.GetComponent<LayoutElement>();
        layout.preferredWidth = TerminalWindowMetrics.GetWidth(slots, SideSpan) - TerminalWindowMetrics.HorizontalChrome;
        layout.preferredHeight = TerminalWindowMetrics.GetGridHeight(slots, _host.Rows) +
            TerminalWindowMetrics.GetSearchHeight(slots) + TerminalWindowMetrics.GetStatusHeight(slots) + 2 * RowGap;
        _loadOverlay = new TerminalLoadOverlay(container, _services.Text);
        _loadOverlay.Show(new TerminalLoadProgress(TerminalLoadStage.Slots, 0, Columns * _host.Rows));
        InstallDropInput();
        _refreshHandler = Window.root.AddComponent<TerminalInventoryRefreshHandler>();
        _refreshHandler.Initialize(PollInventory, ContentShown, ContentHidden);
    }

    internal void PrepareLayoutBody()
    {
        // Display settings save only after the transaction validates the replacement controls and their geometry.
        var shell = _shell ?? throw new InvalidOperationException("The storage shell has not been built.");
        var (container, staging) = CreateBodyContainer(shell);
        foreach (var _ in BuildBodyControls(container)) { }
        MeasureBody(shell, container);
        staging.Remove();
        _bodyReady = true;
    }

    private void AdvanceBodyBuild()
    {
        // The published shell and docks get a frame before any slot controls are built.
        if (_bodyFailed || _bodyShownFrame is not { } frame || frame == Time.frameCount) return;
        var load = _bodyLoad ??= CreateBodyBuild(_shell!);
        load.Advance(() => ReferenceEquals(_bodyLoad, load) && CanBuildBody());
        if (!ReferenceEquals(_bodyLoad, load)) return;
        if (load.State == TerminalLoadState.Pending)
        {
            _loadOverlay?.Present(load.Progress);
            return;
        }

        _bodyLoad = null;
        Diagnostics?.Record("terminal_body_build", $"result={load.State} slots_built={load.Progress.Completed} " +
            $"slices={load.Slices} busy_ms={Milliseconds(load.BusyTicks):F2} longest_slice_ms={Milliseconds(load.LongestSlice):F2}");
        if (load.State == TerminalLoadState.Complete) return;
        ReleaseBodyControls();
        if (load.State == TerminalLoadState.Cancelled) return;
        _bodyFailed = true;
        _loadOverlay?.Failed("terminal_load_slots_failed");
        _services.WriteWarning($"terminal_body_build failed={load.Error?.GetType().Name ?? load.State.ToString()}");
    }

    private TerminalFirstLoad CreateBodyBuild(RectTransform shell)
    {
        UiStaging? bodyStaging = null;
        return new TerminalFirstLoad(Steps(), PublishBody, Stopwatch.GetTimestamp,
            () => TerminalFirstLoad.BudgetFor(Time.unscaledDeltaTime, Stopwatch.Frequency));

        IEnumerable<TerminalLoadProgress> Steps()
        {
            var (container, staging) = CreateBodyContainer(shell);
            bodyStaging = staging;
            foreach (var progress in BuildBodyControls(container)) yield return progress;
        }

        bool PublishBody()
        {
            if (!CanBuildBody() || _container is not { } container || bodyStaging == null) return false;
            MeasureBody(shell, container);
            if (!CanBuildBody()) return false;
            NativeWindowLayer.RebindTerminalDrag(Window);
            StartInventory();
            if (!CanBuildBody()) return false;
            bodyStaging.Remove();
            _bodyReady = true;
            return true;
        }
    }

    private (RectTransform Container, UiStaging Staging) CreateBodyContainer(RectTransform shell)
    {
        var (container, staging) = UiStaging.CreateColumn(shell, "terminal_storage_body");
        _container = container;
        return (container, staging);
    }

    private void MeasureBody(RectTransform shell, RectTransform container)
    {
        container.GetComponent<LayoutElement>().ignoreLayout = false;
        LayoutRebuilder.ForceRebuildLayoutImmediate(shell);
        _loadOverlay?.BringToFront();
    }

    private IEnumerable<TerminalLoadProgress> BuildBodyControls(RectTransform container)
    {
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
        // Keep the incomplete grid out of Unity's layout queue and drag scan between slices.
        var gridRoot = builder.CurrentContainer.gameObject;
        gridRoot.SetActive(false);
        _decorations.Reset();
        var count = Columns * rows;
        foreach (var built in _grid.BuildSlots(builder, count,
            index => Extract(index, IsShiftHeld() ? TerminalClick.All : TerminalClick.Stack),
            index =>
            {
                if (_dropInput?.SuppressesViewInput == true) return;
                Extract(index, TerminalClick.Half);
            }, clickTint: false))
            yield return new TerminalLoadProgress(TerminalLoadStage.Slots, built, count, yieldFrame: built == count);
        gridRoot.SetActive(true);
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

        _offlineOverlay = _grid.Root is { } slotArea ? new TerminalOfflineOverlay(slotArea, Window) : null;
        _cardStroke = _grid.CreateSlotStroke();
        SetContentInput(false);
        _dropHighlight = _grid.CreateDropHighlight(gridWidth, gridHeight);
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
        _dropInput!.SetGestureHandler(HandleDragGesture, () => _dragController?.AllowsPrimaryClick == true);
    }

    private bool CanBuildBody() => !_suspended && _shell != null && Window.IsVisible && _host.IsCurrentSession();

    private bool CancelBodyBuild()
    {
        var load = _bodyLoad;
        _bodyLoad = null;
        load?.Dispose();
        return load != null;
    }
}
