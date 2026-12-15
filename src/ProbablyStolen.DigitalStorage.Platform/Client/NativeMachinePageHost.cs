using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Storage;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

internal sealed class NativeMachinePageHost : IDisposable
{
    private static readonly Dictionary<MachinePixelWindow, NativeMachinePageHost> Active = new();
    private readonly GameItem _owner;
    private readonly MachinePixelWindow _window;
    private readonly MachineryPanel _panel;
    private readonly bool _modules;
    private readonly Func<bool> _back;
    private readonly Action _close;
    private readonly Action<string> _diagnostic;
    private readonly Action? _previousClose;
    private readonly NativeMachineNavigation _navigation = new();
    private Action? _restoreFocus;
    private Vector2 _backPosition;
    private bool _retireAfterBack;
    private string? _backTabs;
    private IDisposable? _layout;
    private TerminalInventoryRefreshHandler? _lifetime;
    private bool _disposed;

    private NativeMachinePageHost(GameItem owner, MachinePixelWindow window, MachineryPanel panel, bool modules,
        Func<bool> back, Action close, Action<string> diagnostic)
    {
        (_owner, _window, _panel, _modules, _back, _close) = (owner, window, panel, modules, back, close);
        _diagnostic = diagnostic;
        _previousClose = window.closeCallback;
    }

    internal MachinePixelWindow Window => _window;

    internal void RequestBack()
    {
        if (_disposed || !_window.IsVisible()) return;
        WindowsHandler.CloseWindow(_window);
    }

    private void OnCloseRequested()
    {
        _backPosition = _window.rectTransform.anchoredPosition;
        _backTabs = _owner.GetContentTabsSelection();
        _restoreFocus = UiStaging.CaptureFocus(_window.rectTransform);
        _navigation.RequestBack();
    }

    internal static bool IsPage(MachinePixelWindow window) => Active.ContainsKey(window);

    internal static NativeMachinePageHost? Prepare(GameItem owner, NativeMachinePage screen,
        Func<bool> back, Action close, Action<string> diagnostic)
    {
        if (!GamePatchStatus.IsActive(GameFeature.NativeMachinePages) || owner.contentWindow is not MachinePixelWindow window ||
            !window.CanUse(owner) || Active.ContainsKey(window) || window.Row.GetPanel(screen.PanelRole) is not { } panel) return null;
        return new NativeMachinePageHost(owner, window, panel, screen.PanelRole == NativeMachinePage.ModuleRole, back, close, diagnostic);
    }

    internal void Apply()
    {
        if (!_window.CanUse(_owner)) throw new InvalidOperationException("The native page session is no longer current.");
        Active.Add(_window, this);
        _window.closeCallback = OnCloseRequested;
        Present();
        if (_modules)
            _layout = ModuleBayExpansionHooks.Api?.SubscribeLayoutChanged((item, _) =>
            {
                if (ReferenceEquals(item, _owner) && _window.CanUse(_owner)) Present();
            });
        else PriorityPanel.Of(_owner)?.Refresh();
        // Track the actual native window. A scene unload can deactivate its root without going through Hide.
        _lifetime = _window.handler.gameObject.AddComponent<TerminalInventoryRefreshHandler>();
        _lifetime.Initialize(() => { if (!_window.CanUse(_owner)) _window.Hide(); },
            hidden: () =>
            {
                if (_window.handler == null || !_window.handler.gameObject.scene.isLoaded) _navigation.Hidden(Dispose, _close);
            });
    }

    internal void Show()
    {
        if (_window.IsVisible()) return;
        _window.Show(Input.mousePosition);
        if (!_window.IsVisible() || !_window.CanUse(_owner)) throw new InvalidOperationException("The native page window could not open.");
        _owner.RestoreContentWindowPosition();
    }

    private void Present()
    {
        var unavailable = _modules && ModuleBayExpansionHooks.Api?.GetState(_owner)?.Available != true;
        _window.Present(candidate => ReferenceEquals(candidate, _panel) ||
            unavailable && candidate.role == MachineContentWindow.ModuleNoticeRole);
    }

    // The native close callback identifies Back before Hide. Keep the old native surface visible while the
    // destination is prepared; native position and tab memory requires a visible owner window in both builds.
    private bool BeforeHide(bool allowBack) => !_disposed && _window.IsVisible() && _window.CanUse(_owner) &&
        _navigation.HandleBack(allowBack, _back, RememberSuccessfulBack, RestoreAfterFailedBack);

    internal bool DeferRetirementForBack()
    {
        if (!_navigation.HandlingBack) return false;
        _retireAfterBack = true;
        return true;
    }

    private void RememberSuccessfulBack()
    {
        var rect = _window.rectTransform;
        var position = rect.anchoredPosition;
        try
        {
            if (!_window.CanUse(_owner)) return;
            if (_backTabs != null && _owner.GetContentTabsSelection() != _backTabs) _owner.ApplyContentTabsSelection(_backTabs);
            rect.anchoredPosition = _backPosition;
            _owner.RememberContentWindowPositionIfMine(_window);
        }
        catch (Exception error)
        {
            _diagnostic($"native_page remember=failed error={error.GetType().Name}");
        }
        finally
        {
            if (rect != null) rect.anchoredPosition = position;
            if (_retireAfterBack)
            {
                Dispose();
                if (_window.handler != null)
                {
                    _window.HidePresentation();
                    _window.RestoreInitialPanels();
                }
            }
        }
    }

    private void RestoreAfterFailedBack()
    {
        if (_disposed || !_window.CanUse(_owner)) return;
        try
        {
            if (_backTabs != null && _owner.GetContentTabsSelection() != _backTabs) _owner.ApplyContentTabsSelection(_backTabs);
        }
        finally
        {
            _window.rectTransform.anchoredPosition = _backPosition;
            _restoreFocus?.Invoke();
        }
    }

    internal static bool HandleBackBeforeHide(PixelWindow window, bool allowBack) => window is MachinePixelWindow machine &&
        !machine.ChangingPresentation && Active.TryGetValue(machine, out var host) && host.BeforeHide(allowBack);

    internal static void Hidden(PixelWindow window)
    {
        if (window is not MachinePixelWindow machine || machine.ChangingPresentation ||
            !Active.TryGetValue(machine, out var host)) return;
        // Scene unload can destroy the handler before the managed window is retired.
        if (machine.handler != null && machine.IsVisible()) return;
        host._navigation.Hidden(host.Dispose, host._close);
    }

    public static bool CanRememberPosition(PixelWindow window) => window is not NativeItemPixelWindow native ||
        native.IsCurrentSession && (native is not MachinePixelWindow machine || !machine.ChangingPresentation);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (Active.TryGetValue(_window, out var active) && ReferenceEquals(active, this))
        {
            Active.Remove(_window);
            _window.closeCallback = _previousClose;
        }
        try { _layout?.Dispose(); }
        catch (Exception error) { _diagnostic($"native_page detach=failed error={error.GetType().Name}"); }
        if (_lifetime == null) return;
        _lifetime.Detach();
        UnityEngine.Object.Destroy(_lifetime);
    }
}
