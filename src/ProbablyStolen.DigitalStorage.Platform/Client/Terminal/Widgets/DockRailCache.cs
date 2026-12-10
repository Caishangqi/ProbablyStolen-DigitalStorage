using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Platform.Localization;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;

/// <summary>Owns inactive rails for one window session. A presentation owns each rail while it is rented.</summary>
internal sealed class DockRailCache : IDisposable
{
    private const int Capacity = 8;
    private readonly LinkedList<DockRenderer> _parked = new();
    private bool _disposed;

    internal DockRenderer Rent(UiSurface window, ModText text, ButtonIcons icons, UiMetricsSnapshot slots,
        UiDockSnapshot model, string locale)
    {
        if (_disposed) throw new ObjectDisposedException(nameof(DockRailCache));
        for (var node = _parked.Last; node != null; node = node.Previous)
        {
            var rail = node.Value;
            if (!rail.Matches(window, slots, model, locale)) continue;
            _parked.Remove(node);
            try
            {
                rail.Stage();
                return rail;
            }
            catch
            {
                rail.Release();
                throw;
            }
        }
        return new DockRenderer(window, text, icons, slots, model, locale);
    }

    internal void Return(DockRenderer rail)
    {
        if (_disposed || !rail.Cacheable || !rail.IsAlive)
        {
            rail.Release();
            return;
        }
        rail.Park();
        _parked.AddLast(rail);
        if (_parked.Count <= Capacity) return;
        var oldest = _parked.First!;
        _parked.RemoveFirst();
        oldest.Value.Release();
    }

    public void Dispose()
    {
        _disposed = true;
        foreach (var rail in _parked) rail.Release();
        _parked.Clear();
    }
}
