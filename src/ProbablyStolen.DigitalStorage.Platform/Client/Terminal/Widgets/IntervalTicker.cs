using System;
using UnityEngine;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Widgets;

/// <summary>Calls back a few times a second while its object is active, for views that show live machine state.</summary>
internal sealed class IntervalTicker : MonoBehaviour
{
    private Action? _tick;
    private float _interval;
    private float _next;

    internal void Initialize(Action tick, float interval)
    {
        _tick = tick ?? throw new ArgumentNullException(nameof(tick));
        _interval = interval > 0f ? interval : throw new ArgumentOutOfRangeException(nameof(interval));
    }

    private void LateUpdate()
    {
        if (Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + _interval;
        _tick?.Invoke();
    }
}
