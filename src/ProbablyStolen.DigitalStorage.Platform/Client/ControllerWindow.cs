using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Controller;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Client.Tooltips;
using ProbablyStolen.DigitalStorage.Client.Ui;
using ProbablyStolen.DigitalStorage.Common.Application.Events;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Events;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Network;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

internal sealed class ControllerWindow
{
    private const int BodyWidth = 320;
    private const float Gap = 4f;
    private const int PanelWidth = BodyWidth + 2 * MachineryBox.Padding;
    private const float CountWidth = 64f;
    private const int VisibleRows = 4;
    private const string StatusRole = "controller_status";
    private readonly ModText _text;
    private readonly ITerminalViewSettings _settings;
    private readonly ButtonIcons _icons;
    private readonly UiMetricsService _metrics;
    private readonly GridNetworkPowerCoordinator _power;
    private readonly NativeNetworkEvents _events;
    private readonly CategoryLog _log;
    private readonly ItemPictureCapture _pictures;
    private readonly SlotLoreTooltip _lore = new("controller_machine");
    private List<(RectTransform Row, MachineGroup Group)> _rows = new();
    private GameItem? _machine;
    private MachineryPanel? _battery;
    private (LayoutElement Slot, RectTransform Readout)? _batteryLayout;
    private Action? _restoreBattery;
    private EmptyPixelElement? _body;
    private RectTransform? _container;
    private GameObject? _content;
    private RectTransform? _rowHost;
    private UiScrollView? _list;
    private UiText? _stored;
    private UiText? _idle;
    private UiText? _status;
    private UiText? _warning;
    private UiText? _count;
    private RectTransform? _fill;
    private NetworkReading? _reading;
    private IDisposable? _networkSubscription;
    private IDisposable? _energySubscription;
    private bool _rescan;
    private bool _reread;
    private float _retryRowsAt;
    private (TMP_InputField Input, string Query)? _pendingSearch;
    private bool _funnelAttempted;
    private MachineGroup? _hovered;
    private string _query = string.Empty;

    internal ControllerWindow(ModText text, ITerminalViewSettings settings, ButtonIcons icons, UiMetricsService metrics,
        GridNetworkPowerCoordinator power, NativeNetworkEvents events, CategoryLog log)
    {
        (_text, _settings, _icons, _metrics, _power, _events, _log) = (text, settings, icons, metrics, power, events, log);
        _pictures = new ItemPictureCapture(new PictureSourceChain<GameItem>(_ => null),
            log.Sink(LogVerbosity.Warning, "controller_picture"), "controller");
    }

    internal void Attach(GameItem machine)
    {
        _machine = machine;
        var window = (MachinePixelWindow)machine.contentWindow;
        _battery = window.Row.GetPanel("power");
        var diagnostic = _log.Sink(LogVerbosity.Verbose, "terminal_trace");
        var registry = ControllerTerminalFeature.CreateRegistry((IConfigManager)_settings, diagnostic,
            context => context.Commands.PushScreen(NativeMachinePage.Modules()));
        _body = new EmptyPixelElement(PanelWidth / 2, 1, canResize: true);
        var panel = MachineHelper.Panel(null, _body, StatusRole);
        window.Row.Add(panel);
        _container = UiComponentFactory.CreateRect("controller_controls");
        _container.SetParent(_body.rectTransform, false);
        _container.anchorMin = _container.anchorMax = _container.pivot = new Vector2(0f, 1f);
        _container.localScale = new Vector3(0.5f, 0.5f, 1f);
        _container.sizeDelta = new Vector2(PanelWidth, 0);
        _container.anchoredPosition = Vector2.zero;
        var group = _container.gameObject.AddComponent<VerticalLayoutGroup>();
        group.childControlWidth = group.childControlHeight = true;
        group.childForceExpandWidth = group.childForceExpandHeight = false;
        _lore.Bind(_container.gameObject);
        UiPointerPress.Attach(_container.gameObject);
        var refresh = _container.gameObject.AddComponent<TerminalInventoryRefreshHandler>();
        refresh.Initialize(OnFrame, hidden: HideLore);
        window.ModUiDisabled += () =>
        {
            if (refresh != null) refresh.Detach();
        };
        _ = new NativeMachineHomeHost(machine, registry, _text, _icons, _metrics, diagnostic, this,
            () => window.Present(candidate => candidate.role == StatusRole), PrepareHome, Close);
    }

    private void PrepareHome(UiBuildTransaction transaction, bool opening)
    {
        transaction.OnPublished(StageContent(transaction, Read(rescan: true), preserveScroll: !opening));
        if (!opening) return;
        transaction.Abandon(ReleaseSubscriptions);
        Subscribe();
        transaction.OnPublished(FunnelOnOpen);
    }

    private void FunnelOnOpen()
    {
        if (_funnelAttempted || _energySubscription == null) return;
        _funnelAttempted = true;
        try { _power.Funnel(_machine!); }
        catch (Exception error)
        {
            _log.Warning("controller_open_funnel_failed", $"Controller energy refill failed ({error.GetType().Name}).");
        }
        finally
        {
            if (_energySubscription != null) _reread = true;
        }
    }

    private Action StageContent(UiBuildTransaction transaction, NetworkReading? reading, bool preserveScroll)
    {
        if (_container == null || _body == null || _battery == null) throw new InvalidOperationException("The controller body is unavailable.");
        var oldContent = _content;
        var previous = (_stored, _idle, _status, _warning, _count, _fill, _rowHost, _list, _reading, _batteryLayout);
        var previousContainerSize = _container.sizeDelta;
        var previousBodySize = (_body.widthPixels, _body.heightPixels);
        var previousRows = _rows;
        var previousPosition = (_machine?.contentWindow as MachinePixelWindow)?.rectTransform.localPosition;
        var scrollOffset = preserveScroll ? _rowHost?.anchoredPosition.y ?? 0f : 0f;
        var previousLayout = oldContent != null ? oldContent.GetComponent<LayoutElement>() : null;
        var previousIgnoreLayout = previousLayout != null && previousLayout.ignoreLayout;
        var candidate = UiComponentFactory.CreateRect("controller_content_candidate").gameObject;
        transaction.Abandon(() => UiStaging.Destroy(candidate));
        var staging = new UiStaging(candidate);
        transaction.Apply(() =>
        {
            candidate.transform.SetParent(_container, false);
            var candidateLayout = candidate.AddComponent<LayoutElement>();
            candidateLayout.minWidth = candidateLayout.preferredWidth = PanelWidth;
            if (previousLayout != null) previousLayout.ignoreLayout = true;
            var column = candidate.AddComponent<VerticalLayoutGroup>();
            column.spacing = 6f;
            ConfigureLayout(column);
            var factory = new UiComponentFactory();
            _reading = reading;
            _rows = new();
            _stored = _idle = _status = _warning = _count = null;
            _fill = null;
            _rowHost = null;
            _list = null;
            var builder = new UiComposition(null, (RectTransform)candidate.transform);
            var batteryHolder = BuildEnergy(builder, reading != null);
            if (reading != null)
            {
                var network = MachinerySection.BeginPanel(builder, _text.Get("controller_network_title"), BodyWidth,
                    _text.Get("controller_network_count", reading.Status.MachineCount), out _count);
                network.gameObject.AddComponent<NativeMarqueeBlocker>();
                CreateSearch(factory, network, candidate);
                CreateScrollHost(factory, builder);
                builder.End();
                _status = builder.AddLabel(string.Empty);
                _status.SetFixedWidth(PanelWidth);
                _warning = builder.AddWarning(string.Empty);
                _warning.SetFixedWidth(PanelWidth);
                _warning.SetVisible(false);
                ShowFigures(reading.Status);
                if (!RebuildRows(_query, buildingContent: true))
                    throw new InvalidOperationException("The controller rows cannot be published.");
            }
            Fit((RectTransform)candidate.transform);
            if (_rowHost != null && _list != null) RestoreRowOffset(_rowHost, _list.Viewport, scrollOffset);
            StageBattery(transaction, batteryHolder);
            staging.Show();
        }, () =>
        {
            staging.Hide();
            candidate.SetActive(false);
            if (previousLayout != null) previousLayout.ignoreLayout = previousIgnoreLayout;
            (_stored, _idle, _status, _warning, _count, _fill, _rowHost, _list, _reading, _batteryLayout) = previous;
            _rows = previousRows;
            if (_container == null || _machine?.contentWindow is not MachinePixelWindow window ||
                window.handler == null || !window.IsCurrentSession) return;
            _container.sizeDelta = previousContainerSize;
            try { ResizeBody(previousBodySize.Item1, previousBodySize.Item2); }
            finally
            {
                if (previousPosition is { } position) window.rectTransform.localPosition = position;
            }
        });
        return () =>
        {
            _content = candidate;
            _pendingSearch = null;
            if (oldContent != null) UiStaging.Destroy(oldContent);
            candidate.name = "controller_content";
            staging.Remove();
            HideLore();
        };
    }

    private void CreateSearch(UiComponentFactory factory, Transform parent, GameObject content)
    {
        UiInput? search = null;
        search = factory.CreateInlineInput(parent, "controller_search", _text.Get("controller_network_search"), _query, typed =>
        {
            if (_content != content || !content.activeInHierarchy || _rowHost == null ||
                !_rowHost.IsChildOf(content.transform)) return;
            if (search != null) _pendingSearch = (search.Input, typed ?? string.Empty);
        }).Require();
        RuleCardWidgets.SetSize(search, BodyWidth, RuleCardWidgets.ControlHeight);
        SearchInputs.AttachPlain(search, _text, _text.Get("controller_network_search_tip"));
    }

    private RectTransform BuildEnergy(UiComposition builder, bool readable)
    {
        MachinerySection.BeginPanel(builder, _text.Get("controller_energy_title"), BodyWidth);
        var row = builder.BeginRow(Gap, TextAnchor.MiddleLeft);
        RuleCardWidgets.FixWidth(row.gameObject, BodyWidth);

        var holder = UiComponentFactory.CreateRect("controller_battery", row);
        var slot = holder.gameObject.AddComponent<LayoutElement>();
        var readout = MachinerySection.BeginIntake(builder, EnergyReadoutWidth(BatterySize().x));
        _batteryLayout = (slot, readout);
        SizeEnergyRow(slot, readout, BatterySize());
        readout.GetComponent<VerticalLayoutGroup>().childForceExpandWidth = true;
        if (readable)
        {
            _stored = builder.AddLabel(string.Empty);
            _fill = ProgressBar.Add(readout, "controller_energy_bar");
            _idle = builder.AddLabel(string.Empty);
            Muted(_idle);
        }
        else builder.AddWarning(_text.Get("controller_network_unreadable"));
        builder.End();
        builder.End();
        builder.End();
        return holder;
    }

    private Vector2 BatterySize() => new(_battery!.widthPixels, _battery.heightPixels);

    private static float EnergyReadoutWidth(float nativeBatteryWidth) =>
        Mathf.Max(0f, BodyWidth - nativeBatteryWidth * CustomUIMachineryStyle.SCALE - Gap);

    private static void SizeEnergyRow(LayoutElement slot, RectTransform readout, Vector2 nativeSize)
    {
        var size = nativeSize * CustomUIMachineryStyle.SCALE;
        slot.minWidth = slot.preferredWidth = size.x;
        slot.minHeight = slot.preferredHeight = size.y;
        RuleCardWidgets.FixWidth(readout.gameObject, EnergyReadoutWidth(nativeSize.x));
    }

    private void RefreshBatteryLayout()
    {
        if (_battery == null || _batteryLayout is not { } layout || _battery.rectTransform.parent != layout.Slot.transform) return;
        // The native row skips the power panel while the controller body presents it.
        MachineryContainerUtils.TryResize(_battery.content, 0, 0);
        _battery.ResizePixels(0, 0);
        var size = BatterySize();
        if (_battery.rectTransform.sizeDelta == size) return;
        _battery.rectTransform.sizeDelta = size;
        SizeEnergyRow(layout.Slot, layout.Readout, size);
        Fit();
    }

    private void StageBattery(UiBuildTransaction transaction, RectTransform holder)
    {
        var battery = _battery!;
        var rect = battery.rectTransform;
        var parent = rect.parent;
        var index = rect.GetSiblingIndex();
        var geometry = (rect.anchorMin, rect.anchorMax, rect.pivot, rect.anchoredPosition, rect.sizeDelta, rect.localScale);
        var active = rect.gameObject.activeSelf;
        void Restore()
        {
            if (rect == null || parent == null) return;
            rect.SetParent(parent, false);
            rect.SetSiblingIndex(index);
            (rect.anchorMin, rect.anchorMax, rect.pivot, rect.anchoredPosition, rect.sizeDelta, rect.localScale) = geometry;
            rect.gameObject.SetActive(active);
        }

        // Keep the battery in the native row and render it beside the readout in the same window.
        transaction.Apply(() =>
        {
            rect.SetParent(holder, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = BatterySize();
            rect.localScale = new Vector3(CustomUIMachineryStyle.SCALE, CustomUIMachineryStyle.SCALE, 1f);
            rect.gameObject.SetActive(true);
        }, Restore);
        transaction.OnPublished(() => _restoreBattery ??= Restore);
    }

    private static UiText AddText(UiComponentFactory factory, Transform parent, string value, string name)
    {
        var result = factory.CreateText(parent, value, name);
        if (result.Value == null) throw new InvalidOperationException(result.Error!.Message);
        return result.Value;
    }

    private void CreateScrollHost(UiComponentFactory factory, UiComposition builder)
    {
        RuleCardWidgets.BeginListBox(builder, Gap, BodyWidth);
        var view = factory.CreateClippedScrollView(builder.CurrentContainer, "controller_list", "controller_rows").Require();
        RuleCardWidgets.ConfigureListScroll(view, MachinerySection.IntakeInner(BodyWidth), Gap, overflows: false);
        builder.End();
        _rowHost = view.Content;
        _list = view;
    }

    private static void ConfigureLayout(HorizontalOrVerticalLayoutGroup group)
    {
        group.childControlWidth = group.childControlHeight = true;
        group.childForceExpandWidth = group.childForceExpandHeight = false;
    }

    private void RefreshCount(NetworkStatus status) =>
        SetText(_count, _text.Get("controller_network_count", status.MachineCount));

    private void Fit()
    {
        if (_content != null) Fit(_content.transform as RectTransform);
    }

    private void Fit(RectTransform? body)
    {
        if (_container == null || _body == null || body == null) return;
        body.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, PanelWidth);
        LayoutRebuilder.ForceRebuildLayoutImmediate(body);
        var height = Mathf.CeilToInt(LayoutUtility.GetPreferredHeight(body) / 2f);
        body.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, height * 2f);
        LayoutRebuilder.ForceRebuildLayoutImmediate(body);
        _container.sizeDelta = new Vector2(PanelWidth, height * 2f);
        ResizeBody(PanelWidth / 2, height);
    }

    private void ResizeBody(int width, int height)
    {
        _body!.ResizePixels(width, height);
        if (_machine?.contentWindow is MachinePixelWindow window)
        {
            if (window.Row.GetPanel(StatusRole) is { } panel)
            {
                MachineryContainerUtils.TryResize(panel.content, 0, 0);
                panel.ResizePixels(0, 0);
            }
            window.Row.Validate();
            if (window.IsVisible())
            {
                MachineryTitleFit.Fit(window);
                window.FixBounds();
            }
        }
    }

    private bool RebuildRows(string query, bool buildingContent = false, NetworkReading? proposed = null)
    {
        var previous = _rowHost;
        var list = _list;
        var previousReading = _reading;
        var reading = proposed ?? previousReading;
        if (previous == null || list == null || reading == null) return false;
        var viewport = list.Viewport;
        var scroll = list.Scroll;
        var offset = previous.anchoredPosition.y;
        using var transaction = new UiBuildTransaction(default, _log.Sink(LogVerbosity.Warning, "controller_ui"));
        RectTransform candidate;
        UiStaging staging;
        var rows = new List<(RectTransform Row, MachineGroup Group)>();
        try
        {
            candidate = UiComponentFactory.CreateRect(previous.name);
            transaction.Abandon(() => UiStaging.Destroy(candidate.gameObject));
            staging = new UiStaging(candidate.gameObject);
            candidate.SetParent(viewport, false);
            candidate.anchorMin = previous.anchorMin;
            candidate.anchorMax = previous.anchorMax;
            candidate.pivot = previous.pivot;
            candidate.sizeDelta = previous.sizeDelta;
            candidate.anchoredPosition = previous.anchoredPosition;
            var layout = candidate.gameObject.AddComponent<VerticalLayoutGroup>();
            ConfigureLayout(layout);
            layout.childForceExpandWidth = true;
            layout.spacing = Gap;
            var fitter = candidate.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var groups = reading.Status.Filter(query);
            var metrics = _metrics.Current;
            for (var index = 0; index < groups.Count; index++)
            {
                var group = groups[index];
                rows.Add((BuildRow(candidate, reading, group, index, metrics), group));
            }
            if (groups.Count == 0)
            {
                var empty = AddText(new UiComponentFactory(), candidate, _text.Get(query.Trim().Length != 0
                    ? "controller_network_search_empty" : "controller_network_empty"), "controller_empty");
                empty.Layout.preferredHeight = RuleCardWidgets.ControlHeight;
                Muted(empty);
            }
            if (_rowHost != previous || _list != list || !ReferenceEquals(_reading, previousReading)) return false;
            var listLayout = list.Layout;
            var previousHeight = (listLayout.minHeight, listLayout.preferredHeight);
            var height = VisibleRows * (RowHeight(metrics) + Gap) - Gap;
            var previousViewportOffset = viewport.offsetMax;
            var figuresChanged = proposed != null && previousReading != null;
            var refit = !buildingContent && (figuresChanged || previousHeight.preferredHeight != height);
            var restoreGeometry = refit ? CaptureRowGeometry() : null;
            transaction.Apply(() =>
            {
                listLayout.minHeight = listLayout.preferredHeight = height;
                RuleCardWidgets.SetListGutter(scroll, viewport, groups.Count > VisibleRows);
                if (figuresChanged) ShowFigures(reading.Status);
                if (refit) Fit();
                RestoreRowOffset(candidate, viewport, offset);
            }, () =>
            {
                (listLayout.minHeight, listLayout.preferredHeight) = previousHeight;
                viewport.offsetMax = previousViewportOffset;
                try { if (figuresChanged) ShowFigures(previousReading!.Status); }
                finally { restoreGeometry?.Invoke(); }
            });
            var velocity = scroll.velocity;
            candidate.SetSiblingIndex(previous.GetSiblingIndex());
            transaction.Apply(() =>
            {
                scroll.content = candidate;
                scroll.StopMovement();
            }, () =>
            {
                scroll.content = previous;
                scroll.velocity = velocity;
            });
            transaction.Apply(staging.Show, staging.Hide);
        }
        catch (Exception error)
        {
            transaction.Rollback();
            if (buildingContent) throw;
            _log.Warning("controller_ui_build_failed", $"Controller row rebuild failed ({error.GetType().Name}): {error.Message}");
            return false;
        }

        (_query, _reading, _rowHost, _rows) = (query, reading, candidate, rows);
        transaction.Complete();
        if (!buildingContent) HideLore();
        UiStaging.Destroy(previous.gameObject);
        staging.Remove();
        return true;
    }

    private Action CaptureRowGeometry()
    {
        var containerSize = _container!.sizeDelta;
        var content = (RectTransform)_content!.transform;
        var contentSize = content.sizeDelta;
        var bodySize = (_body!.widthPixels, _body.heightPixels);
        var window = _machine?.contentWindow as MachinePixelWindow;
        var position = window?.rectTransform.localPosition;
        return () =>
        {
            _container!.sizeDelta = containerSize;
            content.sizeDelta = contentSize;
            try { ResizeBody(bodySize.Item1, bodySize.Item2); }
            finally
            {
                if (window?.handler != null && position is { } previous) window.rectTransform.localPosition = previous;
                LayoutRebuilder.ForceRebuildLayoutImmediate(content);
            }
        };
    }

    private static void RestoreRowOffset(RectTransform content, RectTransform viewport, float offset)
    {
        LayoutRebuilder.ForceRebuildLayoutImmediate(content);
        var maxOffset = Mathf.Max(0f, content.rect.height - viewport.rect.height);
        content.anchoredPosition = new Vector2(content.anchoredPosition.x, Mathf.Clamp(offset, 0f, maxOffset));
    }

    private static float RowHeight(UiMetricsSnapshot metrics) => metrics.SlotPixels + 2 * RuleCardWidgets.CardPadding;

    // Laid out as [icon] [count] [draw]; the machine's name is in the row's tooltip.
    private RectTransform BuildRow(RectTransform parent, NetworkReading reading, MachineGroup group, int index, UiMetricsSnapshot metrics)
    {
        var row = UiComponentFactory.CreateRect("controller_machine_row", parent);
        var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
        ConfigureLayout(layout);
        layout.childAlignment = TextAnchor.MiddleLeft;
        layout.spacing = Gap;
        layout.padding = new RectOffset((int)RuleCardWidgets.CardPadding, (int)RuleCardWidgets.CardPadding,
            (int)RuleCardWidgets.CardPadding, (int)RuleCardWidgets.CardPadding);
        var element = row.gameObject.AddComponent<LayoutElement>();
        element.minHeight = element.preferredHeight = RowHeight(metrics);
        RuleCardWidgets.Fill(row.gameObject, index % 2 == 1 ? RuleCardWidgets.StripeFill : RuleCardWidgets.CardFill);
        var preview = UiItemPreview.Create(row, _pictures, metrics, "controller_item_preview").Require();
        var picture = reading.Samples.TryGetValue(group.Key, out var sample) ? _pictures.Capture(sample) : null;
        preview.Show(picture, picture != null);
        var factory = new UiComponentFactory();
        var count = AddText(factory, row, _text.Get("controller_row_count", NetworkStatus.FormatAmount(group.Count)), "controller_row_count");
        count.SetFixedWidth(CountWidth);
        RuleCardWidgets.Ellipsis(count);
        var draw = AddText(factory, row, _text.Get("controller_power", NetworkStatus.FormatAmount(group.IdlePowerUsage)), "controller_row_power");
        draw.Text.alignment = TextAlignmentOptions.MidlineRight;
        draw.Layout.flexibleWidth = 1f;
        RuleCardWidgets.Ellipsis(draw);
        return row;
    }

    // Signals only mark the view stale; it is read once in the next frame, after the item that raised a removal has
    // left its inventory, and several signals in one frame cost one read.
    private void Subscribe()
    {
        _networkSubscription ??= _events.Subscribe(change =>
        {
            if (change.Reason is NetworkChangeReason.MachineAdded or NetworkChangeReason.MachineRemoved or NetworkChangeReason.LinkChanged
                or NetworkChangeReason.BatteryChanged or NetworkChangeReason.PowerCycle
                or NetworkChangeReason.PowerRestored or NetworkChangeReason.PowerLost or NetworkChangeReason.ConfigChanged)
                _rescan = true;
        });
        _energySubscription ??= _events.SubscribeEnergyChanged(() => _reread = true);
    }

    private void OnFrame()
    {
        if (_networkSubscription == null) return;
        var listPressed = HasListPress;
        if (_pendingSearch is { } search && !listPressed)
        {
            _pendingSearch = null;
            if (!RebuildRows(search.Query)) search.Input.SetTextWithoutNotify(_query);
        }
        if ((_rescan || _reread) && Time.unscaledTime >= _retryRowsAt && !listPressed && !HasNativeDrag) Refresh();
        TrackPointer();
    }

    private static bool HasNativeDrag => ItemMouseDragHandler.current?.IsDraggingItem == true ||
        ItemMultiSelectHandler.current?.IsGroupDragging == true;

    private bool HasListPress => _list != null && _container != null &&
        UiPointerPress.Attach(_container.gameObject).Blocks(_list.Rect);

    private void Refresh()
    {
        var rescan = _rescan || _reading == null;
        _rescan = _reread = false;
        if (rescan) RefreshBatteryLayout();
        var previous = _reading;
        var reading = Read(rescan);
        if (reading == null)
        {
            RetryRows();
            return;
        }
        if (!reading.Status.SameGroups(previous?.Status))
        {
            if (_rowHost == null)
            {
                if (!Rebuild(reading)) RetryRows();
                return;
            }
            if (!RebuildRows(_query, proposed: reading)) RetryRows();
            return;
        }

        _reading = reading;
        ShowFigures(reading.Status);
        Fit();
    }

    private void RetryRows()
    {
        _rescan = true;
        _retryRowsAt = Time.unscaledTime + 0.25f;
    }

    private void ShowFigures(NetworkStatus status)
    {
        var text = _text;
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
        RefreshCount(status);
        if (_warning != null && _warning.Root.activeSelf != (warning.Length > 0))
        {
            _warning.Root.SetActive(warning.Length > 0);
        }
    }

    // The name, count and draw of the hovered row, in the slot lore style.
    private void TrackPointer()
    {
        var canvas = _container?.GetComponentInParent<Canvas>();
        var camera = canvas == null || canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
        var pointer = (Vector2)Input.mousePosition;
        MachineGroup? hovered = null;
        // Rows scrolled out of the list are masked but still have bounds, so the pointer must also be in the list.
        var inList = _list != null && RectTransformUtility.RectangleContainsScreenPoint(_list.Viewport, pointer, camera);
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
            var text = _text;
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
            return rescan || _reading == null ? _power.ReadNetwork(_machine!) : _power.ReadEnergy(_reading);
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            _log.Warning("controller_status", $"result=unreadable error={error.GetType().Name}");
            return null;
        }
    }

    private bool Rebuild(NetworkReading reading)
    {
        if (_container == null) return false;
        using var transaction = new UiBuildTransaction(default, _log.Sink(LogVerbosity.Warning, "controller_ui"));
        try
        {
            transaction.OnPublished(StageContent(transaction, reading, preserveScroll: true));
            transaction.Complete();
            return true;
        }
        catch (Exception error)
        {
            transaction.Rollback();
            _log.Warning("controller_ui_build_failed", $"Controller UI build failed ({error.GetType().Name}): {error.Message}");
            return false;
        }
    }

    private static void Muted(UiText label)
    {
        label.Text.color = MachineryStyle.BUTTON_TEXT_DISABLED;
    }

    private static void SetText(UiText? element, string value)
    {
        if (element != null && element.Text.text != value) element.Text.text = value;
    }

    private void Close()
    {
        _restoreBattery?.Invoke();
        _restoreBattery = null;
        _batteryLayout = null;
        HideLore();
        ReleaseSubscriptions();
        _funnelAttempted = false;
        _pendingSearch = null;
        _retryRowsAt = 0f;
        _reading = null;
    }

    private void ReleaseSubscriptions()
    {
        _networkSubscription?.Dispose();
        _energySubscription?.Dispose();
        _networkSubscription = _energySubscription = null;
    }
}
