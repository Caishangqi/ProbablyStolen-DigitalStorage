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
    private bool _moduleSubscription;
    private PartitionRuleScreen? _ruleScreen;
    private PartitionRuleScreen? _buildingRuleScreen;
    private IDisposable? _sampleSink;

    /// <summary>Gets whether the rule page is the page on top.</summary>
    private bool RuleScreenShown => _ruleScreen != null && IsTopScreen(_ruleScreen);

    protected override string HostWindowId => WindowId;
    protected override string HostTitleKey => "partition_title";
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
    protected override void SubscribeHostSources()
    {
        if (_moduleSubscription) return;
        CellUpgradeInventory.ModulesChanged += OnModulesChanged;
        _moduleSubscription = true;
    }

    protected override void OnHostOpened()
    {
        if (!HasCurrentView)
        {
            CustomWindow.Close();
            return;
        }
        if (_detail == null) return;
        _ruleScreen = new PartitionRuleScreen(this);
        PushScreen(_ruleScreen);
    }

    protected override void OnHostClosed(bool actualClose)
    {
        if (actualClose && _moduleSubscription)
        {
            CellUpgradeInventory.ModulesChanged -= OnModulesChanged;
            _moduleSubscription = false;
        }
        if (actualClose)
        {
            _session.End();
            _ruleScreen = null;
            _detail = null;
            _workbenchWindow = null;
            if (ReferenceEquals(_current, this)) _current = null;
        }
        _sampleSink?.Dispose();
        _sampleSink = null;
        _window = null;
        _overview = null;
    }

    internal PartitionMode DraftMode => _draft.Mode;

    internal void ToggleMode()
    {
        if (_session.IsActive) _draft.ToggleMode();
    }

    internal void ClearPartitions()
    {
        if (!_session.IsActive || _detail != null) return;
        EndRuleDrag();
        _messageKey = null;
        _draft.Clear();
        _selection.Clear();
        _overviewRedrawRow = 0;
        Render();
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
        RefreshStatus(controls, editingRule: false);
        if (_window == null && _opened.Repaired)
            controls.Status.SetText(_text.Get("partition_repaired", _opened.DroppedRules));

        bool Active() => ReferenceEquals(_overview, controls);
        container.gameObject.AddComponent<SampleDropHandler>().Initialize(window, InputShield, OnSample, SampleTargetAt,
            OwnsWheel, activePage: Active);
        container.gameObject.AddComponent<FrameHandler>().Initialize(() => { if (Active()) Tick(); });
        controls.Tooltip.Bind(controls.Body.gameObject);
        controls.DragGhost = new DragGhostView(window.Rect, _pictures, Metrics);
        controls.Band = new TerminalSelectionBandView(window.Rect);
        controls.Dropdown = new PopupDropdown(window, _text, _search.MatchesText);
    }

    internal void PublishOverview(OverviewControls controls)
    {
        if (_window == null && _opened.Repaired)
        {
            _messageKey = "partition_repaired";
            _messageArgs = new object[] { _opened.DroppedRules };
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

    internal void ReturnFromRuleScreen()
    {
        if (IsHostClosing) return;
        _ruleScreen = null;
        ResetDetail();
        _rulePanel.Reset();
    }

    internal void RefreshDetailScreen()
    {
        if (_ruleScreen is { } screen) RefreshScreenContent(screen);
    }

    internal void RefreshActiveDetail()
    {
        PartitionViewRefreshCoordinator.Refresh(_detail != null, RuleScreenShown,
            Render, RefreshDetailScreen);
    }

    internal bool HandleOverviewBack()
    {
        var cancelledPress = _pointerBack.HasActiveGesture;
        if (cancelledPress)
        {
            _pointerBack.Cancel();
            EndRuleDrag();
        }

        if (_dropdown?.IsOpen == true)
        {
            _dropdown.Close();
            return true;
        }

        return cancelledPress;
    }

    /// <inheritdoc />
    public int SelectedCount(TerminalContext context) =>
        _session.IsActive && _detail == null && !InSubScreen ? _selection.Count : 0;

    /// <inheritdoc />
    public void Configure(TerminalContext context)
    {
        if (_session.IsActive && _selection.Single >= 0) OpenDetail(_selection.Single);
    }

    /// <inheritdoc />
    public void Delete(TerminalContext context)
    {
        if (_session.IsActive && _detail == null) DeleteSlots(_selection.Selected);
    }

    /// <inheritdoc />
    public void Duplicate(TerminalContext context)
    {
        if (_session.IsActive && _detail == null && _selection.Single >= 0) DuplicateSlot(_selection.Single);
    }

    /// <inheritdoc />
    public void ClearLink(TerminalContext context)
    {
    }

    internal bool HandleRuleScreenBack()
    {
        if (_dropdown?.IsOpen == true)
        {
            _dropdown.Close();
            return true;
        }

        PopScreen();
        return true;
    }

    internal RuleDetailPanel CreateRulePanel() => new(_ruleText, Icons, _pictures, this);

    internal PopupDropdown CreateRuleDropdown() => new(CustomWindow, _text, _search.MatchesText);

    internal void PublishRuleScreen(PartitionRuleScreen screen, RuleDetailPanel panel) => (_ruleScreen, _rulePanel) = (screen, panel);

    internal bool BuildRuleScreen(UiComposition builder, PartitionRuleScreen screen, RuleDetailPanel panel)
    {
        if (_detail == null) return false;
        _buildingRuleScreen = screen;
        try
        {
            var width = RuleDetailPanel.WidthFor(BodyWidth);
            var key = _draft.At(_detailSlot)?.DisplayKey;
            MachinerySection.BeginPanel(builder, _text.Get("partition_rule_title"), width);
            panel.Build(builder, _detail, _detailSample, key, Picture(key), width);
            builder.End();
            return true;
        }
        finally { _buildingRuleScreen = null; }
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

internal sealed class PartitionRuleScreen : SubScreen, ITerminalBackHandler
{
    private readonly PartitionWindow _owner;

    private readonly RuleDetailPanel _panel;
    private readonly float? _scroll;
    internal PopupDropdown? Dropdown { get; private set; }

    internal PartitionRuleScreen(PartitionWindow owner) : base(owner)
    {
        _owner = owner;
        _panel = owner.CreateRulePanel();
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
        Dropdown ??= _owner.CreateRuleDropdown();
        return _owner.BuildRuleScreen(builder, this, _panel);
    }

    internal override bool HasTransientInteraction => Dropdown?.IsOpen == true;

    internal override SubScreen CreateLayoutPage() => new PartitionRuleScreen(this);

    internal override void FitPrepared()
    {
        if (_scroll is { } offset) _panel.RestoreScroll(offset);
    }

    internal override void Publish() => _owner.PublishRuleScreen(this, _panel);

    internal override void OnCovered() => Dropdown?.Close();

    public override bool HandleBack() => _owner.HandleRuleScreenBack();

    internal override void DiscardCandidate()
    {
        Dropdown?.Close();
        _panel.Reset();
        base.Dispose();
    }

    internal override void Dispose()
    {
        if (!_owner.IsHostClosing) _owner.ReturnFromRuleScreen();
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
