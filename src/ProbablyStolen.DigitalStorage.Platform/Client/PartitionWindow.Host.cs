using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Partition;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Client.Workbench;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Platform.Client.Drag;
using ProbablyStolen.DigitalStorage.Platform.Client.Rules;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Platform.Storage;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

internal sealed partial class PartitionWindow
{
    private readonly MemoryTerminalStore _currentViewStore = new();
    private IDisposable? _sampleSink;

    protected override string HostWindowId => _board.WindowId;
    protected override string HostTitleKey => _board.TitleKey;
    protected override bool UsesPartitionSize => true;

    internal bool HasOverviewGesture => _pointerBack.HasActiveGesture;
    // The partition overview has no search row.
    protected override int HostHeight =>
        TerminalWindowMetrics.GetHeight(Metrics, Rows) - TerminalWindowMetrics.GetSearchHeight(Metrics) - 6;
    protected override GameItem? PositionOwner => _workbench;
    protected override ICurrentTerminalStore CreateCurrentTerminalStore() => _currentViewStore;

    // The partition window edits cell tags; it keeps no feature data on the item it was opened from.
    protected override ProbablyStolen.DigitalStorage.Client.Terminal.Extensions.ITerminalFeatureData CreateFeatureData() =>
        ProbablyStolen.DigitalStorage.Client.Terminal.Extensions.NoTerminalFeatureData.Instance;
    protected override bool SessionIsCurrent() => _session.IsActive && !SaveManager.IsDecoding;
    protected override void SubscribeHostSources() => _board.Subscribe();

    protected override void OnHostOpened()
    {
        if (!HasCurrentView)
        {
            CustomWindow.Close();
            return;
        }
        _board.Reopen();
    }

    protected override void OnHostClosed(bool actualClose)
    {
        if (actualClose)
        {
            _board.Closed();
            _session.End();
            _workbenchWindow = null;
            if (ReferenceEquals(_current, this)) _current = null;
        }
        _sampleSink?.Dispose();
        _sampleSink = null;
        _window = null;
        _overview = null;
    }

    internal void ClearSlots()
    {
        if (!_session.IsActive || EditingSlot) return;
        EndRuleDrag();
        _overviewRedrawRow = 0;
        Apply(_board.Clear, afterAdd: false);
    }

    internal void BuildOverview(RectTransform container, OverviewControls controls)
    {
        var window = CustomWindow;
        var root = new UiComposition(window, container);
        root.BeginColumn(spacing: 0f);
        controls.Body = root.CurrentContainer;
        var (gridRoot, staging) = UiStaging.CreateColumn(controls.Body, "partition_grid");
        var grid = new OverviewGrid(gridRoot, _overviewRedrawRow ?? controls.ScrollRow);
        BuildOverview(new UiComposition(window, gridRoot), controls, grid);
        gridRoot.GetComponent<LayoutElement>().ignoreLayout = false;
        controls.Slots = grid;
        staging.Remove();
        root.End();
        root.BeginRow(Gap);
        var textStep = TerminalWindowMetrics.TextStep(Metrics);
        var status = root.AddLabel(string.Empty);
        SetWidth(status, BodyWidth - Gap - CountWidth);
        TerminalControls.GrowText(status, textStep);
        controls.Status = status;
        var count = root.AddLabel(string.Empty);
        SetWidth(count, CountWidth);
        TerminalControls.GrowText(count, textStep);
        controls.Count = count;
        if (count.Text != null) count.Text.alignment = TextAlignmentOptions.TopRight;
        root.End();
        RefreshStatus(controls, editingSlot: false);
        if (_window == null && _board.OpeningMessage is { } opening)
            controls.Status.SetText(_text.Get(opening.Key, opening.Args));

        bool Active() => ReferenceEquals(_overview, controls);
        container.gameObject.AddComponent<SampleDropHandler>().Initialize(window, InputShield, OnSample, SampleTargetAt,
            OwnsWheel, activePage: Active);
        container.gameObject.AddComponent<FrameHandler>().Initialize(() => { if (Active()) Tick(); });
        controls.Tooltip.Bind(controls.Body.gameObject);
        controls.DragGhost = new DragGhostView(window.Rect, _board.Pictures, Metrics);
        controls.Band = new TerminalSelectionBandView(window.Rect);
        controls.Dropdown = new PopupDropdown(window, _text, _search.MatchesText);
    }

    internal void PublishOverview(OverviewControls controls)
    {
        if (_window == null && _board.OpeningMessage is { } opening)
        {
            _messageKey = opening.Key;
            _messageArgs = opening.Args;
        }
        _window = CustomWindow;
        _overview = controls;
        _overviewRedrawPending = false;
        _overviewRedrawRow = null;
        ApplyTones();
        _sampleSink ??= TerminalSampleSinks.Register(this);
        _generation++;
    }

    internal bool IsPublishedOverview(OverviewControls controls) => ReferenceEquals(_overview, controls);

    // A selection belongs to the shown overview; another page or a closed window starts without one.
    internal void SuspendOverview(OverviewControls controls)
    {
        if (!ReferenceEquals(_overview, controls)) return;
        _terminalSampleHover = null;
        EndRuleDrag();
        _selection.Clear();
    }

    internal void RestoreOverview() => Render();

    internal PartitionViewState StoreOverviewState() => new(_overviewRedrawRow ?? _scrollRow);

    internal void RestoreOverviewState(PartitionViewState state)
    {
        _overviewRedrawRow = state.ScrollRow;
        Render();
    }

    internal void RefreshDetailScreen()
    {
        if (_board.SlotScreen is { } screen) RefreshScreenContent(screen);
    }

    internal bool HandleOverviewBack()
    {
        var cancelledPress = _pointerBack.HasActiveGesture;
        if (cancelledPress)
        {
            _pointerBack.Cancel();
            EndRuleDrag();
        }

        if (OverviewDropdown?.IsOpen == true)
        {
            OverviewDropdown.Close();
            return true;
        }

        return cancelledPress;
    }

    /// <inheritdoc />
    public int SelectedCount(TerminalContext context) =>
        _session.IsActive && !EditingSlot && !InSubScreen ? _selection.Count : 0;

    /// <inheritdoc />
    public void Configure(TerminalContext context)
    {
        if (_session.IsActive && _selection.Single >= 0) OpenDetail(_selection.Single);
    }

    /// <inheritdoc />
    public void Delete(TerminalContext context)
    {
        if (_session.IsActive && !EditingSlot) DeleteSlots(_selection.Selected);
    }

    /// <inheritdoc />
    public void Duplicate(TerminalContext context)
    {
        if (_session.IsActive && !EditingSlot && _selection.Single >= 0) DuplicateSlot(_selection.Single);
    }

    /// <inheritdoc />
    public void ClearLink(TerminalContext context)
    {
    }

    internal sealed class OverviewGrid
    {
        internal OverviewGrid(RectTransform root, int scrollRow) => (Root, ScrollRow) = (root, scrollRow);

        internal RectTransform Root { get; }
        internal UiItemGrid? Grid;
        internal TerminalScrollbar? Scrollbar;
        internal Image? GridRange;
        internal int Rows;
        internal int ScrollRow;
        internal readonly Dictionary<int, string> RuleIds = new();
        internal readonly Dictionary<int, RichText> Hints = new();
        internal readonly Dictionary<int, RichTextBuilder> HintBuilders = new();
    }

    internal sealed class OverviewControls : IDisposable
    {
        internal RectTransform? Body;
        internal UiText? Status;
        internal UiText? Count;
        internal OverviewGrid? Slots;
        private int _initialRow;
        internal int ScrollRow
        {
            get => Slots?.ScrollRow ?? _initialRow;
            set { if (Slots != null) Slots.ScrollRow = value; else _initialRow = value; }
        }
        internal readonly SlotLoreTooltip Tooltip = new("partition_rule");
        internal PopupDropdown? Dropdown;
        internal DragGhostView? DragGhost;
        internal TerminalSelectionBandView? Band;

        public void Dispose()
        {
            Tooltip.Dispose();
            Dropdown?.Close();
            DragGhost?.Dispose();
            Band?.Dispose();
        }
    }
}

internal readonly struct PartitionViewState
{
    internal PartitionViewState(int scrollRow) => ScrollRow = scrollRow;
    internal int ScrollRow { get; }
}

internal sealed class PartitionTerminalView : ITerminalView, ITerminalBackHandler
{
    private readonly PartitionWindow _owner;
    private readonly PartitionWindow.OverviewControls _controls = new();
    private RectTransform? _container;

    internal PartitionTerminalView(PartitionWindow owner) => _owner = owner ?? throw new ArgumentNullException(nameof(owner));

    public void Build(RectTransform container)
    {
        _container = container ?? throw new ArgumentNullException(nameof(container));
        _owner.BuildOverview(container, _controls);
    }

    public void Resume()
    {
    }

    public void Suspend()
    {
        _owner.SuspendOverview(_controls);
    }

    public IReadOnlyList<DisplayEntry> Selection => Array.Empty<DisplayEntry>();

    public void ClearSelection()
    {
    }

    public ITerminalView CreateReturnView()
    {
        var candidate = new PartitionTerminalView(_owner);
        candidate._controls.ScrollRow = _controls.ScrollRow;
        return candidate;
    }

    public ITerminalView CreateLayoutView() => CreateReturnView();

    public bool HasLayoutGesture => _owner.IsPublishedOverview(_controls) && _owner.HasOverviewGesture;

    public void Publish() => _owner.PublishOverview(_controls);

    public object StoreState() => _owner.StoreOverviewState();

    public void RestoreState(object? state)
    {
        if (state is not PartitionViewState value) return;
        _controls.ScrollRow = value.ScrollRow;
        if (_owner.IsPublishedOverview(_controls)) _owner.RestoreOverviewState(value);
    }

    public void SettingChanged(string settingName) => _owner.RestoreOverview();

    public void ShowMessage(string textKey)
    {
    }

    public bool HandleBack() => _owner.HandleOverviewBack();

    public void Dispose()
    {
        _controls.Dispose();
        if (_container != null) UiComposition.Clear(_container);
        _container = null;
    }
}

/// <summary>The page that configures one item partition rule.</summary>
internal sealed class PartitionRuleScreen : SubScreen, IRuleDetailHost
{
    private readonly ItemPartitionBoard _owner;
    private readonly RuleDetailPanel _panel;
    private readonly float? _scroll;
    private PopupDropdown? _dropdown;

    internal PartitionRuleScreen(ItemPartitionBoard owner) : base(owner.Window)
    {
        _owner = owner;
        _panel = owner.CreateRulePanel(this);
    }

    private PartitionRuleScreen(PartitionRuleScreen source) : this(source._owner)
    {
        _panel.ShowSample = source._panel.ShowSample;
        _scroll = source._panel.ScrollOffset;
    }

    /// <inheritdoc />
    public override string ScreenId => PartitionTerminalFeature.RuleScreenId;

    internal override bool FitsContentHeight => true;

    protected override bool BuildContent(UiComposition builder)
    {
        _dropdown ??= _owner.CreateRuleDropdown();
        return _owner.BuildRuleScreen(builder, _panel);
    }

    internal override bool HasTransientInteraction => _dropdown?.IsOpen == true;

    internal override SubScreen CreateLayoutPage() => new PartitionRuleScreen(this);

    internal override void FitPrepared()
    {
        if (_scroll is { } offset) _panel.RestoreScroll(offset);
    }

    internal override void Publish() => _owner.PublishRuleScreen(this);

    internal override void OnCovered() => _dropdown?.Close();

    public override bool HandleBack()
    {
        if (_dropdown?.IsOpen == true) _dropdown.Close();
        else Window.PopScreen();
        return true;
    }

    RuleDraft? IRuleDetailModel.Detail => _owner.Detail;

    bool IRuleDetailModel.CanEdit => _owner.Window.SessionActive && Window.IsTopScreen(this);

    PopupDropdown? IRuleDetailHost.Dropdown => _dropdown;

    RuleSaveResult IRuleDetailModel.Save() => _owner.SaveDetail();

    void IRuleDetailHost.RebuildPage() => _owner.Window.Render();

    internal override void DiscardCandidate()
    {
        _dropdown?.Close();
        base.Dispose();
    }

    internal override void Dispose()
    {
        if (!_owner.Window.IsHostClosing) _owner.ReturnFromRuleScreen();
        DiscardCandidate();
    }
}

/// <summary>Sends dock presses to the partition window that owns the evaluated context.</summary>
internal sealed class PartitionSlotActions : ISlotDockActions
{
    internal static PartitionSlotActions Instance { get; } = new();

    public int SelectedCount(TerminalContext context) => ((ISlotDockActions)context.Window).SelectedCount(context);

    public void Configure(TerminalContext context) => ((ISlotDockActions)context.Window).Configure(context);

    public void Delete(TerminalContext context) => ((ISlotDockActions)context.Window).Delete(context);

    public void Duplicate(TerminalContext context) => ((ISlotDockActions)context.Window).Duplicate(context);

    public void ClearLink(TerminalContext context)
    {
    }
}
