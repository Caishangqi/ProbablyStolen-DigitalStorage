using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Client.Ui;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Host;

/// <summary>Owns the committed navigation state of one terminal and the identity of each page proposal.</summary>
public sealed class TerminalHost : ITerminalCommands
{
    private readonly TerminalRegistry _registry;
    private readonly UniversalTerminalHandler _handler;
    private readonly ITerminalPagePresenter _presenter;
    private readonly Func<IReadOnlyCollection<string>> _installedModules;
    private readonly Func<bool> _testViewEnabled;
    private readonly Action<string> _diagnostic;
    private readonly object _window;
    private readonly ITerminalFeatureData? _featureData;
    private readonly Func<ITerminalScreen, bool>? _canReveal;
    private readonly Dictionary<string, object?> _states = new(StringComparer.Ordinal);
    private readonly Guid _windowId = Guid.NewGuid();
    private readonly UiFrameCommitCoordinator _commits;
    private readonly Action<TerminalSize, Action>? _changeViewSize;
    private TerminalSize? _viewSize;
    private UiPageSnapshot? _active;
    private long _session;
    private long _generation;
    private bool _open;
    private bool _preparing;
    private bool _invalidated;
    private bool _processingInvalidation;
    private bool _fallbackOnReturn;
    private bool _completing;
    private bool _returnRequested;

    /// <summary>Creates the navigation host for a single window.</summary>
    public TerminalHost(TerminalRegistry registry, UniversalTerminalHandler handler, UiDockModel docks,
        ITerminalPagePresenter presenter, Func<IReadOnlyCollection<string>> installedModules, Func<bool> testViewEnabled,
        Action<string> diagnostic, object window, ITerminalFeatureData? featureData = null,
        Func<ITerminalScreen, bool>? canReveal = null, TerminalSize? initialSize = null,
        Action<TerminalSize, Action>? changeViewSize = null)
    {
        _featureData = featureData;
        _viewSize = initialSize;
        _changeViewSize = changeViewSize;
        _canReveal = canReveal;
        _window = window ?? throw new ArgumentNullException(nameof(window));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _handler = handler ?? throw new ArgumentNullException(nameof(handler));
        Docks = docks ?? throw new ArgumentNullException(nameof(docks));
        _presenter = presenter ?? throw new ArgumentNullException(nameof(presenter));
        _installedModules = installedModules ?? throw new ArgumentNullException(nameof(installedModules));
        _testViewEnabled = testViewEnabled ?? throw new ArgumentNullException(nameof(testViewEnabled));
        _diagnostic = diagnostic ?? throw new ArgumentNullException(nameof(diagnostic));
        _commits = new UiFrameCommitCoordinator(() => _open && _presenter.IsSessionCurrent ? Identity : default);
    }

    /// <summary>The window's dock models.</summary>
    public UiDockModel Docks { get; }
    /// <summary>The active view name, including when a screen covers it.</summary>
    public string CurrentTerminal => _active?.Terminal.TerminalName ?? _registry.DefaultTerminalName;
    /// <summary>Whether the host has published a page in this window session.</summary>
    public bool HasPublishedPage => _active != null;

    /// <summary>The top screen, or null over the terminal view.</summary>
    public ITerminalScreen? TopScreen => _active?.TopScreen;
    /// <summary>The committed screen stack, bottom first.</summary>
    public IReadOnlyList<ITerminalScreen> Screens => _active?.Screens ?? Array.Empty<ITerminalScreen>();
    /// <summary>Whether a screen covers the view.</summary>
    public bool InSubScreen => TopScreen != null;
    /// <summary>A fresh context for dispatching commands on the active page.</summary>
    public TerminalContext Context => ReadContext(CurrentTerminal, Screens);
    /// <summary>Samples the committed page with current action inputs for an ordinary refresh.</summary>
    public UiPageSnapshot? ReadPage() => _active is { } page ? new UiPageSnapshot(page.Identity, page.Terminal, Screens, Context) : null;

    /// <summary>Whether a drawn page can still dispatch commands.</summary>
    public bool IsCurrentPage(UiBuildContext identity) => _open && _presenter.IsSessionCurrent &&
        _active is { } page && page.Identity.Equals(identity);

    /// <summary>Publishes the stored view or an available default.</summary>
    public bool Open()
    {
        if (_open) return _active != null;
        _open = true;
        var terminal = _handler.GetCurrentTerminal(Context);
        return TryPresent(terminal, Screens, null) ||
            _open && _active == null && terminal != _registry.DefaultTerminal && TryPresent(_registry.DefaultTerminal, Screens, null);
    }

    /// <inheritdoc />
    public void StoreState()
    {
        if (_active != null && !InSubScreen) _states[CurrentTerminal] = _presenter.StoreState();
    }

    /// <inheritdoc />
    public void Switch(string terminalName)
    {
        if (_active == null || InSubScreen || terminalName == CurrentTerminal) return;
        var terminal = _registry.Find(terminalName);
        if (terminal == null || !_handler.HasTerminal(Context, terminalName)) return;
        var previous = CurrentTerminal;
        var previousState = _presenter.StoreState();
        _states.TryGetValue(terminalName, out var state);
        if (!TryPresent(terminal, Screens, state)) return;
        _states[previous] = previousState;
        _handler.SetCurrentTerminal(terminal);
    }

    /// <inheritdoc />
    public void PushScreen(ITerminalScreen screen)
    {
        if (screen == null) throw new ArgumentNullException(nameof(screen));
        if (_active == null) return;
        if (Screens.Any(open => ReferenceEquals(open, screen))) throw new InvalidOperationException("The sub-screen is already open.");
        TryPresent(_active.Terminal, Screens.Append(screen).ToArray(), null);
    }

    /// <inheritdoc />
    public void PopScreen()
    {
        if (_completing) { _returnRequested = true; return; }
        if (!InSubScreen) return;
        var count = Screens.Count - 1;
        try
        {
            while (count > 0 && _canReveal?.Invoke(Screens[count - 1]) == false) count--;
        }
        catch (Exception error)
        {
            _diagnostic($"terminal_page reveal=failed error={error.GetType().Name}");
            return;
        }
        ReturnTo(Screens.Take(count).ToArray());
    }

    /// <inheritdoc />
    public void PopToView()
    {
        if (InSubScreen) ReturnTo(Array.Empty<ITerminalScreen>());
    }

    private void ReturnTo(IReadOnlyList<ITerminalScreen> screens)
    {
        if (_active == null) return;
        var terminal = _active.Terminal;
        if (screens.Count == 0 && (_fallbackOnReturn || !_handler.HasTerminal(Context, terminal.TerminalName)))
            terminal = _registry.DefaultTerminal;
        var previousName = CurrentTerminal;
        if (TryPresent(terminal, screens, null) && previousName != CurrentTerminal) _states.Remove(previousName);
    }

    /// <inheritdoc />
    public void ClearSelection()
    {
        if (_active == null || InSubScreen) return;
        _presenter.ClearSelection();
        _presenter.RefreshButtons();
    }

    /// <inheritdoc />
    public void ShowMessage(string textKey)
    {
        if (string.IsNullOrEmpty(textKey)) throw new ArgumentException("A message key is required.", nameof(textKey));
        if (!InSubScreen) _presenter.ShowMessage(textKey);
    }

    /// <summary>Consumes back on a screen, even if preparing its parent fails.</summary>
    public bool HandleBack()
    {
        if (!InSubScreen) return false;
        PopScreen();
        return true;
    }

    /// <summary>Rechecks view availability and refreshes the docks.</summary>
    public void Invalidate()
    {
        if (_preparing)
        {
            _generation++;
            _invalidated = true;
            return;
        }
        if (_active != null && CurrentTerminal != _registry.DefaultTerminalName && !_handler.HasTerminal(Context, CurrentTerminal))
        {
            // Keep the committed screen stack and its terminal until the player returns to the view.
            if (InSubScreen) _fallbackOnReturn = true;
            else
            {
                var unavailable = CurrentTerminal;
                if (TryPresent(_registry.DefaultTerminal, Screens, null))
                {
                    _states.Remove(unavailable);
                    return;
                }
            }
        }
        _presenter.RefreshButtons();
    }

    /// <inheritdoc />
    public void ChangeViewSize(TerminalSize size, Action save) => _changeViewSize?.Invoke(size, save);

    /// <summary>Re-presents the committed view and logical screen stack with new layout inputs.</summary>
    public bool RefreshLayout(TerminalSize size, UiMetricsSnapshot metrics, Action? save = null)
    {
        if (_active == null || !TryPresent(_active.Terminal, Screens, null, size, metrics)) return false;
        save?.Invoke();
        return true;
    }

    /// <inheritdoc />
    public void NotifySettingChanged(string settingName)
    {
        if (_preparing) _generation++;
        _presenter.SettingChanged(settingName);
        _presenter.RefreshButtons();
    }

    /// <summary>Invalidates candidates and releases the active page without navigating.</summary>
    public void Close()
    {
        _open = false;
        _session++;
        _active = null;
        _fallbackOnReturn = _invalidated = _returnRequested = false;
        Docks.CloseFlyout();
        _commits.Close();
        _states.Clear();
    }

    private UiBuildContext Identity => new(_windowId, _session, _generation);

    private TerminalContext ReadContext(string terminal, IReadOnlyList<ITerminalScreen> screens, bool includeSelection = true,
        TerminalSize? size = null) =>
        new(_installedModules().ToArray(), _testViewEnabled(), terminal, this, _window, _featureData,
            screens.Count == 0 ? null : screens[screens.Count - 1].ScreenId, screens.Count,
            includeSelection && screens.Count == 0 ? _presenter.Selection : null, size ?? _viewSize);

    private bool TryPresent(TerminalDefinition terminal, IReadOnlyList<ITerminalScreen> screens, object? state,
        TerminalSize? layoutSize = null, UiMetricsSnapshot? layoutMetrics = null)
    {
        if (!_open || _preparing || !_presenter.IsSessionCurrent) return false;
        _preparing = true;
        _generation++;
        var previous = _active;
        try
        {
            var refreshLayout = layoutSize.HasValue;
            var proposed = new UiPageSnapshot(Identity, terminal, screens,
                ReadContext(terminal.TerminalName, screens, includeSelection: refreshLayout, size: layoutSize), layoutMetrics);
            var candidate = _presenter.Prepare(previous, proposed, refreshLayout ? _presenter.StoreState() : state);
            if (candidate != null && _commits.TryCommit(candidate, () =>
            {
                _completing = true;
                _active = proposed;
                if (refreshLayout) _viewSize = layoutSize;
                else
                {
                    if (screens.Count == 0) _fallbackOnReturn = false;
                    Docks.CloseFlyout();
                }
            })) return ReferenceEquals(_active, proposed);
            if (screens.Count > (previous?.Screens.Count ?? 0))
                _diagnostic($"terminal_screen open=failed id={proposed.TopScreen?.ScreenId}");
            else
                _diagnostic($"terminal_view build=failed name={terminal.TerminalName}");
            return false;
        }
        catch (Exception error)
        {
            _diagnostic($"terminal_page failed name={terminal.TerminalName} error={error.GetType().Name}");
            return false;
        }
        finally
        {
            _completing = _preparing = false;
            var invalidated = _invalidated;
            _invalidated = false;
            if (invalidated && !_processingInvalidation)
            {
                _processingInvalidation = true;
                try { Invalidate(); }
                finally { _processingInvalidation = false; }
            }
            if (_returnRequested)
            {
                _returnRequested = false;
                PopScreen();
            }
        }
    }
}
