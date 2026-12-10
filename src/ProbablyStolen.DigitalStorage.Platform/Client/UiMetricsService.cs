using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Ui;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>Resolves shared layout settings and updates open terminal hosts in registration order.</summary>
internal sealed class UiMetricsService
{
    private readonly ITerminalViewSettings _settings;
    private readonly UiMetricsTracker _tracker;
    private readonly List<IUiLayoutWindow> _windows = new();
    private readonly List<IUiLayoutWindow> _pendingWindows = new();
    private readonly Func<(float Width, float Height, float Scale)> _viewport;
    private readonly Func<float> _time;
    private bool _updating;
    private float _retryAt;
    private float _initiatorRetryAt;
    private PendingInitiator? _pendingInitiator;

    internal UiMetricsService(ITerminalViewSettings settings, Action<string> diagnostic,
        Func<(float Width, float Height, float Scale)> viewport, Func<float> time)
    {
        _viewport = viewport;
        _time = time;
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _tracker = new UiMetricsTracker(diagnostic ?? throw new ArgumentNullException(nameof(diagnostic)));
    }

    internal UiMetricsSnapshot Current => _tracker.Current;

    internal event EventHandler<UiMetricsChangedEventArgs>? Changed
    {
        add => _tracker.Changed += value;
        remove => _tracker.Changed -= value;
    }

    internal void Register(IUiLayoutWindow window) => _windows.Add(window);

    internal void Unregister(IUiLayoutWindow window) => _windows.Remove(window);

    /// <summary>Brings open hosts up to date with settings the game has already applied.</summary>
    internal UiMetricsSnapshot Refresh()
    {
        if (_updating) return Current;
        _updating = true;
        try { RefreshWindows(); }
        finally { _updating = false; }
        return Current;
    }

    internal void RetryPending()
    {
        if (_updating) return;
        _updating = true;
        try
        {
            if (_pendingInitiator is { } pending && _time() >= _initiatorRetryAt)
            {
                if (!_windows.Contains(pending.Window) || !pending.Window.IsLayoutSessionCurrent ||
                    !pending.Window.LayoutIdentity.Equals(pending.Identity))
                {
                    _pendingInitiator = null;
                }
                else if (!pending.Window.CanRefreshLayoutNow)
                {
                    _initiatorRetryAt = _time() + 0.05f;
                }
                else
                {
                    _pendingInitiator = null;
                    if (pending.Window.TryRefreshLayout(pending.Size, pending.Metrics, pending.Save))
                        RefreshWindows(pending.Window);
                }
            }

            if (_pendingWindows.Count != 0 && _time() >= _retryAt) RefreshWindows(retry: true);
        }
        finally { _updating = false; }
    }

    internal void SetViewSize(IUiLayoutWindow window, TerminalSize size, Action save) =>
        Apply(window, size, Resolve(), save);

    internal void SetSlotSize(IUiLayoutWindow window, SizeTier tier) =>
        Apply(window, ReadSize(window), Resolve(slot: tier), () => _settings.SlotSize = tier);

    internal void SetDockButtonSize(IUiLayoutWindow window, SizeTier tier) =>
        Apply(window, ReadSize(window), Resolve(dock: tier), () => _settings.DockButtonSize = tier);

    internal void SetIconMargin(IUiLayoutWindow window, IconMarginTier margin) =>
        Apply(window, ReadSize(window), Resolve(margin: margin), () => _settings.IconMargin = margin);

    private void Apply(IUiLayoutWindow window, TerminalSize size, UiMetricsSnapshot metrics, Action save)
    {
        if (_updating || !_windows.Contains(window) || !window.IsLayoutSessionCurrent) return;
        _updating = true;
        try
        {
            _pendingInitiator = null;
            if (!window.CanRefreshLayoutNow)
            {
                _pendingInitiator = new PendingInitiator(window, window.LayoutIdentity, size, metrics, save);
                _initiatorRetryAt = _time();
                return;
            }
            if (window.TryRefreshLayout(size, metrics, save)) RefreshWindows(window);
        }
        finally { _updating = false; }
    }

    private void RefreshWindows(IUiLayoutWindow? initiator = null, bool retry = false)
    {
        var metrics = Resolve();
        var terminalSize = _settings.Size;
        var partitionSize = _settings.PartitionSize;
        var windows = (retry ? _pendingWindows : _windows).ToArray();
        _pendingWindows.Clear();
        _retryAt = _time() + 0.5f;
        foreach (var window in windows)
        {
            if (ReferenceEquals(window, initiator) || !_windows.Contains(window) || !window.IsLayoutSessionCurrent) continue;
            var size = window.UsesPartitionSize ? partitionSize : terminalSize;
            if (!window.TryRefreshLayout(size, metrics)) _pendingWindows.Add(window);
        }
        _tracker.Update(metrics);
    }

    internal TerminalSize ReadSize(IUiLayoutWindow window) => window.UsesPartitionSize ? _settings.PartitionSize : _settings.Size;

    internal int ResolveRows(TerminalSize size, UiMetricsSnapshot metrics)
    {
        var (_, height, scale) = _viewport();
        return TerminalWindowMetrics.GetRows(size, metrics, height, scale);
    }

    private sealed class PendingInitiator
    {
        internal PendingInitiator(IUiLayoutWindow window, UiBuildContext identity, TerminalSize size,
            UiMetricsSnapshot metrics, Action save) =>
            (Window, Identity, Size, Metrics, Save) = (window, identity, size, metrics, save);

        internal IUiLayoutWindow Window { get; }
        internal UiBuildContext Identity { get; }
        internal TerminalSize Size { get; }
        internal UiMetricsSnapshot Metrics { get; }
        internal Action Save { get; }
    }

    private UiMetricsSnapshot Resolve(SizeTier? slot = null, IconMarginTier? margin = null, SizeTier? dock = null)
    {
        var (width, height, scale) = _viewport();
        return TerminalWindowMetrics.Resolve(slot ?? _settings.SlotSize, margin ?? _settings.IconMargin,
            dock ?? _settings.DockButtonSize, width, height, scale);
    }
}
