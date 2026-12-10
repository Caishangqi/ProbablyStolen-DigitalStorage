using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Client.Ui;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal;
using ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using UnityEngine;
using TMPro;
using UnityEngine.EventSystems;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

internal sealed class NativeMachineHomeHost : ITerminalPagePresenter, IUiLayoutWindow
{
    private readonly GameItem _owner;
    private readonly MachinePixelWindow _window;
    private readonly TerminalHost _host;
    private readonly ModText _text;
    private readonly ButtonIcons _icons;
    private readonly UiMetricsService _metrics;
    private readonly Action<string> _diagnostic;
    private readonly Action _present;
    private readonly Action<UiBuildTransaction, bool>? _prepareHome;
    private readonly Action? _hidden;
    private readonly TerminalInventoryRefreshHandler _lifetime;
    private DockRailCache? _dockRails;
    private DockPresentation? _docks;
    private NativeMachinePageHost? _page;
    private bool _open;
    private (TerminalSize Size, UiMetricsSnapshot Metrics) _layout = (TerminalSize.Tall, UiMetricsSnapshot.Default);

    internal NativeMachineHomeHost(GameItem owner, TerminalRegistry registry, ModText text, ButtonIcons icons,
        UiMetricsService metrics, Action<string> diagnostic, object coordinator, Action present,
        Action<UiBuildTransaction, bool>? prepareHome = null, Action? hidden = null)
    {
        _owner = owner;
        _diagnostic = diagnostic;
        _window = (MachinePixelWindow)owner.contentWindow;
        (_text, _icons, _metrics, _present, _prepareHome, _hidden) = (text, icons, metrics, present, prepareHome, hidden);
        var handler = new UniversalTerminalHandler(registry, new MemoryTerminalStore(), diagnostic);
        _host = new TerminalHost(registry, handler, new UiDockModel(registry, handler, diagnostic), this,
            () => Array.Empty<string>(), () => false, diagnostic, coordinator, initialSize: metrics.ReadSize(this),
            changeViewSize: (size, save) => metrics.SetViewSize(this, size, save));
        _lifetime = _window.handler.gameObject.AddComponent<TerminalInventoryRefreshHandler>();
        _lifetime.Initialize(() => { if (!IsSessionCurrent) _window.Hide(); }, hidden: OnHidden);
        _window.openCallback += OnShown;
        _window.ModUiDisabled += Detach;
    }

    public bool IsSessionCurrent => _window.handler != null && _window.CanUse(_owner);

    private void Detach()
    {
        _window.openCallback -= OnShown;
        if (_lifetime != null) _lifetime.Detach();
        Close();
    }

    private void OnShown()
    {
        if (_open || !IsSessionCurrent || !_icons.Ready) return;
        _open = true;
        _dockRails = new DockRailCache();
        if (_host.Open())
        {
            _metrics.Register(this);
            return;
        }
        // The failed transaction has already restored the visible native surface.
        _open = false;
        _host.Close();
        _dockRails?.Dispose();
        _dockRails = null;
    }

    private void OnHidden()
    {
        if (_page == null && !_window.ChangingPresentation) Close();
    }

    private void Close()
    {
        if (!_open) return;
        _open = false;
        _metrics.Unregister(this);
        _host.Close();
        _dockRails?.Dispose();
        _dockRails = null;
        _docks = null;
        _page?.Dispose();
        _page = null;
        _hidden?.Invoke();
        if (_window.handler != null) _window.RestoreInitialPanels();
    }

    public IUiPreparedPage? Prepare(UiPageSnapshot? current, UiPageSnapshot proposed, object? state)
    {
        if (proposed.Screens.Count > 1 || !_icons.Ready || !IsSessionCurrent || _dockRails is not { } cache) return null;
        if (proposed.LayoutMetrics is { } metrics)
            return DockPresentation.StageLayout(cache, new NativeWindowSurface(_window), _host, proposed, _text, _icons, metrics,
                () => _open && IsSessionCurrent && _window.IsVisible(), _diagnostic, _page == null ? null : _page.RequestBack, _docks,
                _metrics.RetryPending, docks => (_docks, _layout) = (docks, (proposed.Context.ViewSize ?? _layout.Size, metrics)));
        var previous = _page;
        var previousDocks = _docks;
        var native = proposed.TopScreen as NativeMachinePage;
        var page = native == null ? null : NativeMachinePageHost.Prepare(_owner, native, Back, Close, _diagnostic);
        if (proposed.TopScreen != null && page == null)
        {
            if (native != null) _icons.ShowUnavailable(_text, native.PanelRole == NativeMachinePage.ModuleRole ?
                "terminal_modules_unavailable" : "terminal_page_unavailable");
            return null;
        }

        var transaction = new UiBuildTransaction(proposed.Identity, _diagnostic);
        try
        {
            if (page != null) transaction.Abandon(page.Dispose);
            var layout = _layout.Metrics;
            if (current == null) layout = _metrics.Refresh();
            var models = proposed.ProjectDocks(_host.Docks);
            var docks = DockPresentation.Stage(transaction, cache, new NativeWindowSurface(_window), _host, proposed,
                models, _text, _icons, layout, () => _open && IsSessionCurrent && _window.IsVisible(), _diagnostic,
                page == null ? null : page.RequestBack, retryLayout: _metrics.RetryPending);
            UiStaging? windowStaging = null;
            transaction.Ready(() =>
            {
                var restorePresentation = _window.CapturePresentation();
                windowStaging = new UiStaging(_window.handler.gameObject);
                transaction.Abandon(windowStaging.Remove);
                transaction.Apply(() =>
                {
                    if (page != null) page.Apply();
                    else _present();
                }, restorePresentation);
                if (!_window.IsVisible())
                {
                    transaction.Apply(() =>
                    {
                        var position = _window.rectTransform.position;
                        _window.Show(position);
                        if (!_window.IsVisible() || !IsSessionCurrent) throw new InvalidOperationException("The native home window could not return.");
                        _owner.RestoreContentWindowPosition();
                        _present();
                    }, () => { if (IsSessionCurrent && _window.IsVisible()) _window.HidePresentation(); });
                }
                if (page == null) _prepareHome?.Invoke(transaction, current == null);
                docks.Measure(models);
                if (previousDocks != null) transaction.Apply(previousDocks.Hide, previousDocks.Publish);
                transaction.Apply(docks.Publish, docks.Hide);
                transaction.Apply(windowStaging.Show, windowStaging.Hide);
            }, () =>
            {
                _page = page;
                _docks = docks;
                _layout = (proposed.Context.ViewSize ?? _layout.Size, layout);
                try { previous?.Dispose(); }
                finally { windowStaging?.Remove(); }
            });
            return transaction;
        }
        catch
        {
            transaction.Dispose();
            throw;
        }
    }

    bool IUiLayoutWindow.IsLayoutSessionCurrent => _open && IsSessionCurrent;

    bool IUiLayoutWindow.UsesPartitionSize => false;
    TerminalSize IUiLayoutWindow.PresentedSize => _layout.Size;

    UiBuildContext IUiLayoutWindow.LayoutIdentity => _host.ReadPage()?.Identity ?? default;

    bool IUiLayoutWindow.CanRefreshLayoutNow
    {
        get
        {
            var selected = EventSystem.current?.currentSelectedGameObject;
            return _open && IsSessionCurrent && _window.IsVisible() && !Input.GetMouseButton(0) &&
                !Input.GetMouseButton(1) && !Input.GetMouseButton(2) &&
                selected?.GetComponent<TMP_InputField>() is not { isFocused: true };
        }
    }

    bool IUiLayoutWindow.TryRefreshLayout(TerminalSize size, UiMetricsSnapshot metrics, Action? save)
    {
        if (_layout.Equals((size, metrics))) { save?.Invoke(); return true; }
        if (!_window.IsVisible() || !((IUiLayoutWindow)this).CanRefreshLayoutNow) return false;
        return _host.RefreshLayout(size, metrics, save);
    }

    private bool Back()
    {
        if (!IsSessionCurrent) return false;
        var previous = _host.TopScreen;
        _host.PopScreen();
        return !ReferenceEquals(_host.TopScreen, previous);
    }

    public object? StoreState() => null;
    public IReadOnlyList<DisplayEntry> Selection => Array.Empty<DisplayEntry>();
    public void ClearSelection() { }
    public void ShowMessage(string textKey) { }
    public void SettingChanged(string settingName) { }
    public void RefreshButtons() => _docks?.MarkDirty();
}
