using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Controller;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Client.Tooltips;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.Modules;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Common.Application.Events;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Events;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Network;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>
/// The controller window, which replaces the machine's native window like the storage terminal's does: the left dock
/// holds the module page, and the body shows the stored energy beside the borrowed battery slot and the machines of
/// the network.
/// </summary>
internal sealed class ControllerWindow : TerminalWindowHost
{
    private const string HostId = "digital_storage_controller";
    private readonly MemoryTerminalStore _currentView = new();

    private ControllerWindow(TerminalRegistry registry, ModText text, ITerminalViewSettings settings, ButtonIcons icons,
        SlotMetricsService slotMetrics, GridNetworkPowerCoordinator power, NativeNetworkEvents events, CategoryLog log)
        : base(registry, text, settings, () => false, log, null, icons, slotMetrics)
    {
        Power = power ?? throw new ArgumentNullException(nameof(power));
        Events = events ?? throw new ArgumentNullException(nameof(events));
        Pictures = new ItemPictureCapture(new PictureSourceChain<GameItem>(_ => null),
            log.Sink(LogVerbosity.Warning, "controller_picture"), "controller");
    }

    /// <summary>Creates the window of one controller with its own registry.</summary>
    internal static ControllerWindow Create(ModText text, ITerminalViewSettings settings, ButtonIcons icons,
        SlotMetricsService slotMetrics, GridNetworkPowerCoordinator power, NativeNetworkEvents events, CategoryLog log)
    {
        var registry = ControllerTerminalFeature.CreateRegistry((IConfigManager)settings,
            log.Sink(LogVerbosity.Verbose, "terminal_trace"),
            owner => new ControllerStatusView((ControllerWindow)owner),
            owner => new TerminalModulesScreen((ControllerWindow)owner));
        return new ControllerWindow(registry, text, settings, icons, slotMetrics, power, events, log);
    }

    internal GridNetworkPowerCoordinator Power { get; }

    internal NativeNetworkEvents Events { get; }

    internal ItemPictureCapture Pictures { get; }

    /// <summary>The shown status view, which sizes the window once it is visible.</summary>
    internal ControllerStatusView? View { get; set; }

    protected override string HostWindowId => HostId;
    protected override string HostTitleKey => "controller_name";
    protected override float HostWidth => 380f;
    protected override int HostHeight => 320;
    protected override ICurrentTerminalStore CreateCurrentTerminalStore() => _currentView;
    protected override ITerminalFeatureData CreateFeatureData() => NoTerminalFeatureData.Instance;

    // The game sends no notice when a battery is charged, so the slot battery is drawn whenever the window opens and
    // the view starts from the new balance.
    internal override void Open()
    {
        Power.Funnel(Terminal);
        base.Open();
    }

    protected override void OnHostShown() => View?.Fit();
}

/// <summary>
/// The controller body: a panel with the borrowed battery slot and the stored energy, and a panel listing the
/// network's machines by kind with a search, then the status line.
/// </summary>
internal sealed class ControllerStatusView : ITerminalView
{
    private const float BodyWidth = 320f;
    private const float Gap = 4f;
    private const float CountWidth = 64f;
    // The list keeps this many rows of height whatever it holds, like the other list pages; more rows scroll.
    private const int VisibleRows = 4;
    private const string BatteryPanelRole = "power";

    private readonly ControllerWindow _owner;
    private readonly MachineryPanelHost _battery;
    private readonly SlotLoreTooltip _lore = new("controller_machine");
    private readonly List<(RectTransform Row, MachineGroup Group)> _rows = new();
    private RectTransform? _container;
    private RectTransform? _rowHost;
    private RectTransform? _viewport;
    private CustomUIElement? _stored;
    private CustomUIElement? _idle;
    private CustomUIElement? _status;
    private CustomUIElement? _warning;
    private RectTransform? _fill;
    private NetworkReading? _reading;
    private IDisposable? _networkSubscription;
    private IDisposable? _energySubscription;
    private bool _rescan;
    private bool _reread;
    private MachineGroup? _hovered;
    private string _query = string.Empty;
    private bool _suspended;

    internal ControllerStatusView(ControllerWindow owner)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _battery = new MachineryPanelHost(owner.WriteDiagnostic, "Digital Storage Controller Battery Host",
            "controller_battery_embed", "controller_battery_restore");
        owner.View = this;
    }

    /// <summary>Sizes the window to the body; called once the window is visible.</summary>
    internal void Fit()
    {
        if (_container != null) _owner.FitBodyTo(_container);
    }

    public void Build(RectTransform container)
    {
        _container = container ?? throw new ArgumentNullException(nameof(container));
        var text = _owner.Text;
        var builder = new CustomUIBuilder(CustomUIManager.Instance, _owner.CustomWindow, container);
        Subscribe();
        _reading ??= Read(rescan: true);
        if (_reading == null)
        {
            // The next network signal tries again.
            builder.BeginColumn(spacing: 6f);
            builder.AddWarning(text.Get("controller_network_unreadable"));
            builder.CurrentContainer.gameObject.AddComponent<TerminalInventoryRefreshHandler>().Initialize(OnFrame);
            builder.End();
            return;
        }

        var status = _reading.Status;
        builder.BeginColumn(spacing: 6f);
        var body = builder.CurrentContainer;

        BuildEnergy(builder);
        MachinerySection.BeginPanel(builder, text.Get("controller_network_title"), BodyWidth,
            text.Get("controller_network_count", status.MachineCount));
        builder.AddInput(text.Get("controller_network_search"), _query, onTyping: typed =>
        {
            _query = typed ?? string.Empty;
            RebuildRows();
        });
        SearchInputs.AttachPlain(builder.Last, text, text.Get("controller_network_search_tip"));
        RuleCardWidgets.SetSize(builder.Last, BodyWidth, RuleCardWidgets.ControlHeight);
        builder.BeginColumn(Gap);
        _rowHost = builder.CurrentContainer;
        RebuildRows();
        builder.End();
        builder.End();

        builder.AddLabel(string.Empty, "controller_status");
        _status = builder.Last;
        builder.AddWarning(string.Empty, "controller_warning");
        _warning = builder.Last;
        builder.End();

        ShowFigures(status, fit: false);
        _lore.Bind(body.gameObject);
        body.gameObject.AddComponent<TerminalInventoryRefreshHandler>().Initialize(OnFrame);
    }

    // The battery slot is the native panel, lent only while this body is shown, beside the stored energy.
    private void BuildEnergy(CustomUIBuilder builder)
    {
        var text = _owner.Text;
        MachinerySection.BeginPanel(builder, text.Get("controller_energy_title"), BodyWidth);
        builder.BeginRow(Gap, TextAnchor.MiddleLeft);
        var holder = new GameObject(BatteryPanelRole, typeof(RectTransform)).GetComponent<RectTransform>();
        holder.SetParent(builder.CurrentContainer, false);
        var batteryWidth = 0f;
        if (_battery.Lend(_owner.Terminal, BatteryPanelRole, holder))
            batteryWidth = holder.GetComponent<LayoutElement>().preferredWidth + Gap;
        else
        {
            UnityEngine.Object.Destroy(holder.gameObject);
            _owner.WriteWarning("controller_battery result=missing");
        }

        MachinerySection.BeginIntake(builder, BodyWidth - batteryWidth);
        builder.AddLabel(string.Empty, "controller_stored");
        _stored = builder.Last;
        _fill = ProgressBar.Add(builder.CurrentContainer, "controller_energy_bar");
        builder.AddLabel(string.Empty, "controller_idle");
        _idle = builder.Last;
        Muted(_idle);
        builder.End();
        builder.End();
        builder.End();
    }

    private void RebuildRows()
    {
        if (_rowHost == null || _reading == null) return;
        HideLore();
        CustomUIBuilder.ClearContainer(_rowHost);
        _rows.Clear();
        _viewport = null;
        var groups = _reading.Status.Filter(_query);
        var builder = new CustomUIBuilder(CustomUIManager.Instance, _owner.CustomWindow, _rowHost);
        var slots = _owner.SlotMetrics;
        var rowHeight = slots.SlotPixels + 2 * RuleCardWidgets.CardPadding;
        RuleCardWidgets.BeginListBox(builder, Gap, BodyWidth);
        var parent = builder.CurrentContainer;
        builder.BeginScroll(VisibleRows * (rowHeight + Gap) - Gap);
        var view = parent.GetChild(parent.childCount - 1).gameObject;
        var width = RuleCardWidgets.ConfigureListScroll(view, BodyWidth - 2 * RuleCardWidgets.ListPadding, Gap,
            groups.Count > VisibleRows);
        _viewport = view.GetComponentInChildren<ScrollRect>(true)?.viewport;
        for (var index = 0; index < groups.Count; index++) BuildRow(builder, groups[index], index, width);
        if (groups.Count == 0)
        {
            builder.AddLabel(_owner.Text.Get(_query.Trim().Length != 0 ? "controller_network_search_empty" : "controller_network_empty"));
            RuleCardWidgets.FixWidth(builder.Last.root, width);
            Muted(builder.Last);
        }

        builder.End();
        builder.End();
    }

    // Laid out as [icon] [count] [draw]; the machine's name is in the row's tooltip.
    private void BuildRow(CustomUIBuilder builder, MachineGroup group, int index, float width)
    {
        var text = _owner.Text;
        var slots = _owner.SlotMetrics;
        RuleCardWidgets.BeginCard(builder, Gap, width);
        var row = builder.CurrentContainer;
        if (index % 2 == 1) RuleCardWidgets.Fill(row.gameObject, RuleCardWidgets.StripeFill);
        builder.BeginGrid(1, slots.SlotPixels, slots.SlotPixels, spacing: 0f);
        var icon = new ItemSlotGrid(_owner.Pictures, showBadge: false, slots);
        icon.Build(builder, 1, _ => { });
        icon.DisableClickTint();
        if (icon.Button(0) is { } button) NativeWindowLayer.BlockWindowDrag(button.root);
        var picture = _reading!.Samples.TryGetValue(group.Key, out var sample) ? _owner.Pictures.Capture(sample) : null;
        icon.SetEntry(0, picture, picture != null, interactable: false, badgeText: null);
        builder.End();
        builder.AddLabel(text.Get("controller_row_count", NetworkStatus.FormatAmount(group.Count)));
        RuleCardWidgets.FixWidth(builder.Last.root, CountWidth);
        RuleCardWidgets.Ellipsis(builder.Last);
        builder.AddLabel(text.Get("controller_power", NetworkStatus.FormatAmount(group.IdlePowerUsage)));
        if (builder.Last.text != null) builder.Last.text.alignment = TextAlignmentOptions.MidlineRight;
        builder.Last.root.AddComponent<LayoutElement>().flexibleWidth = 1f;
        builder.End();
        _rows.Add((row, group));
    }

    // Signals only mark the view stale; it is read once in the next frame, after the item that raised a removal has
    // left its inventory, and several signals in one frame cost one read.
    private void Subscribe()
    {
        _networkSubscription ??= _owner.Events.Subscribe(change =>
        {
            if (change.Reason is NetworkChangeReason.MachineAdded or NetworkChangeReason.MachineRemoved
                or NetworkChangeReason.BatteryChanged or NetworkChangeReason.PowerCycle
                or NetworkChangeReason.PowerRestored or NetworkChangeReason.PowerLost or NetworkChangeReason.ConfigChanged)
                _rescan = true;
        });
        _energySubscription ??= _owner.Events.SubscribeEnergyChanged(() => _reread = true);
    }

    private void OnFrame()
    {
        if (_suspended) return;
        if (_rescan || _reread) Refresh();
        TrackPointer();
    }

    private void Refresh()
    {
        var rescan = _rescan || _reading == null;
        _rescan = _reread = false;
        var previous = _reading;
        var reading = Read(rescan);
        if (reading == null) return;
        _reading = reading;
        if (!reading.Status.SameGroups(previous?.Status))
        {
            Rebuild();
            return;
        }

        ShowFigures(reading.Status, fit: true);
    }

    private void ShowFigures(NetworkStatus status, bool fit)
    {
        var text = _owner.Text;
        SetText(_stored, status.StoredPower is { } stored
            ? text.Get("controller_energy_stored", NetworkStatus.FormatAmount(stored), NetworkStatus.FormatAmount(status.MaxStoredPower))
            : text.Get("controller_energy_unreadable"));
        ProgressBar.Set(_fill, status.FillRatio);
        SetText(_idle, text.Get("controller_energy_idle", NetworkStatus.FormatAmount(status.IdlePowerUsage)));
        SetText(_status, text.Get("network_tooltip_state", text.Get(GridNetworkTooltipPresenter.GetStatusKey(status.State))));
        var warning = status.DrawExceedsCapacity
            ? text.Get("controller_draw_exceeds_capacity")
            : string.Empty;
        SetText(_warning, warning);
        if (_warning != null && _warning.root.activeSelf != (warning.Length > 0))
        {
            _warning.root.SetActive(warning.Length > 0);
            if (fit) Fit();
        }
    }

    // The name, count and draw of the hovered row, in the slot lore style.
    private void TrackPointer()
    {
        var camera = CameraOf(_owner.CustomWindow);
        var pointer = (Vector2)Input.mousePosition;
        MachineGroup? hovered = null;
        // Rows scrolled out of the list are masked but still have bounds, so the pointer must also be in the list.
        var inList = _viewport != null && RectTransformUtility.RectangleContainsScreenPoint(_viewport, pointer, camera);
        foreach (var (row, group) in _rows)
        {
            if (!inList) break;
            if (row == null || !row.gameObject.activeInHierarchy ||
                !RectTransformUtility.RectangleContainsScreenPoint(row, pointer, camera)) continue;
            hovered = group;
            break;
        }

        if (hovered == null)
        {
            HideLore();
            return;
        }

        if (!ReferenceEquals(hovered, _hovered))
        {
            _hovered = hovered;
            var text = _owner.Text;
            _lore.SetContent(new RichTextBuilder(40)
                .Title(TooltipLiteralText.ForRichText(hovered.Display))
                .Detail(text.Get("controller_lore_count", NetworkStatus.FormatAmount(hovered.Count)))
                .Detail(text.Get("controller_lore_unit", NetworkStatus.FormatAmount(hovered.UnitIdlePowerUsage)))
                .Detail(text.Get("controller_lore_total", NetworkStatus.FormatAmount(hovered.IdlePowerUsage))));
        }

        _lore.FollowPointer();
    }

    private void HideLore()
    {
        _hovered = null;
        _lore.Hide();
    }

    private NetworkReading? Read(bool rescan)
    {
        try
        {
            return rescan || _reading == null ? _owner.Power.ReadNetwork(_owner.Terminal) : _owner.Power.ReadEnergy(_reading);
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            _owner.WriteWarning($"controller_status result=unreadable error={error.GetType().Name}");
            return null;
        }
    }

    // Groups changed: the count note and the list are laid out again, with the battery handed back first.
    private void Rebuild()
    {
        if (_container == null) return;
        var container = _container;
        Release("controller_rebuild");
        Build(container);
        Fit();
    }

    private void Release(string reason)
    {
        HideLore();
        _battery.Restore(reason);
        _rows.Clear();
        _rowHost = null;
        _viewport = null;
        _stored = _idle = _status = _warning = null;
        _fill = null;
        if (_container != null) CustomUIBuilder.ClearContainer(_container);
    }

    private static void Muted(CustomUIElement label)
    {
        if (label.text != null) label.text.color = MachineryStyle.BUTTON_TEXT_DISABLED;
    }

    private static void SetText(CustomUIElement? element, string value)
    {
        if (element?.text != null && element.text.text != value) element.text.text = value;
    }

    private static Camera? CameraOf(CustomUIWindow window)
    {
        var canvas = window.root.GetComponentInParent<Canvas>();
        return canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
    }

    public void Resume()
    {
    }

    // A sub-page covers the body, so the battery slot goes back to the native window until the body is shown again.
    public void Suspend()
    {
        _suspended = true;
        HideLore();
        _battery.Restore("controller_sub_screen");
    }

    public IReadOnlyList<DisplayEntry> Selection => Array.Empty<DisplayEntry>();

    public void ClearSelection()
    {
    }

    // Signals were not read while the sub-page was open, so the network is scanned again.
    public void OnReturnFromSubScreen()
    {
        _suspended = false;
        _reading = null;
        Rebuild();
    }

    public object? StoreState() => null;

    public void RestoreState(object? state)
    {
    }

    public void SettingChanged(string settingName)
    {
    }

    public void ShowMessage(string textKey) => SetText(_status, _owner.Text.Get(textKey));

    public void Dispose()
    {
        if (ReferenceEquals(_owner.View, this)) _owner.View = null;
        Release("controller_view_closed");
        _networkSubscription?.Dispose();
        _energySubscription?.Dispose();
        _networkSubscription = _energySubscription = null;
        _reading = null;
        _battery.Dispose("controller_view_closed");
        _lore.Dispose();
        _container = null;
    }
}
