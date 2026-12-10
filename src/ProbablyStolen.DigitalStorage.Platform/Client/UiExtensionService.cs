using System;
using System.Collections.Generic;
using UnityEngine;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Client.Tooltips;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

internal sealed class UiExtensionService : IUiExtensionService, IDisposable
{
    private readonly UiMetricsService _metrics;
    private readonly NativeTooltipService _tooltips;
    private readonly List<MetricsSubscription> _subscriptions = new();
    private bool _disposed;

    internal UiExtensionService(UiMetricsService metrics, NativeTooltipService tooltips)
    {
        _metrics = metrics;
        _tooltips = tooltips;
        _tooltips.SweepDestroyedOwners += RemoveDestroyedSubscriptions;
    }

    public UiMetricsSnapshot CurrentMetrics
    {
        get
        {
            EnsureAccess();
            return _metrics.Current;
        }
    }

    public IDisposable SubscribeMetrics(object owner, Action<UiMetricsChangedEventArgs> onChanged)
    {
        EnsureAccess();
        if (owner == null || NativeTooltipService.IsOwnerDestroyed(owner)) throw new ArgumentNullException(nameof(owner));
        if (onChanged == null) throw new ArgumentNullException(nameof(onChanged));
        if (owner is UnityEngine.Object) _tooltips.EnsureDriver();
        var subscription = new MetricsSubscription(this, owner, onChanged);
        _subscriptions.Add(subscription);
        _metrics.Changed += subscription.OnChanged;
        return subscription;
    }

    public IUiTooltip CreateTooltip(RectTransform owner)
    {
        EnsureAccess();
        return _tooltips.CreateAnchoredTooltip(owner);
    }

    public IUiTooltip CreateTooltip(GameObject owner)
    {
        EnsureAccess();
        return _tooltips.CreateAnchoredTooltip(owner);
    }

    public IDisposable BindTooltip(RectTransform target, string text)
    {
        EnsureAccess();
        if (target == null) throw new ArgumentNullException(nameof(target));
        return _tooltips.BindTooltip(target.gameObject, text);
    }

    public IDisposable BindTooltip(GameObject target, string text)
    {
        EnsureAccess();
        return _tooltips.BindTooltip(target, text);
    }

    public IDisposable RegisterObstacle(string id, object owner, Func<IReadOnlyList<RectTransform>> provider)
    {
        EnsureAccess();
        return _tooltips.RegisterObstacle(id, owner, provider);
    }

    public void Dispose()
    {
        _tooltips.ThrowIfWrongThread();
        if (_disposed) return;
        _disposed = true;
        _tooltips.SweepDestroyedOwners -= RemoveDestroyedSubscriptions;
        while (_subscriptions.Count > 0) _subscriptions[_subscriptions.Count - 1].Dispose();
        _tooltips.Dispose();
    }

    private void EnsureAccess()
    {
        _tooltips.ThrowIfWrongThread();
        if (_disposed) throw new ObjectDisposedException(nameof(UiExtensionService));
    }

    private void RemoveDestroyedSubscriptions()
    {
        for (var index = _subscriptions.Count - 1; index >= 0; index--)
            if (_subscriptions[index].OwnerDestroyed) _subscriptions[index].Dispose();
    }

    private sealed class MetricsSubscription : IDisposable
    {
        private readonly UiExtensionService _service;
        private object? _owner;
        private Action<UiMetricsChangedEventArgs>? _onChanged;

        internal MetricsSubscription(UiExtensionService service, object owner, Action<UiMetricsChangedEventArgs> onChanged)
        {
            _service = service;
            _owner = owner;
            _onChanged = onChanged;
        }

        internal bool OwnerDestroyed => NativeTooltipService.IsOwnerDestroyed(_owner);

        internal void OnChanged(object? sender, UiMetricsChangedEventArgs change)
        {
            if (OwnerDestroyed) Dispose();
            else _onChanged?.Invoke(change);
        }

        public void Dispose()
        {
            _service._tooltips.ThrowIfWrongThread();
            if (_onChanged == null) return;
            _onChanged = null;
            _owner = null;
            _service._metrics.Changed -= OnChanged;
            _service._subscriptions.Remove(this);
        }
    }
}
