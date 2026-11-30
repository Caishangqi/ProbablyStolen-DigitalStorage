using System;

namespace ProbablyStolen.DigitalStorage.Client.Ui.Animation;

internal sealed class ScalePulse
{
    private const float RiseFraction = 0.2f;
    private readonly double _durationSeconds;
    private readonly float _peakScale;
    private double? _start;

    internal ScalePulse(double durationSeconds, float peakScale)
    {
        _durationSeconds = durationSeconds;
        _peakScale = peakScale;
    }

    internal void Trigger(double now)
    {
        if (_start is not { } start || now >= start + _durationSeconds) _start = now;
    }

    internal float Sample(double now)
    {
        if (_start is not { } start || now <= start || now >= start + _durationSeconds) return 1f;
        var progress = (float)((now - start) / _durationSeconds);
        var strength = progress < RiseFraction
            ? Easing.OutQuadratic(progress / RiseFraction)
            : 1f - Easing.OutQuadratic(Math.Min(1f, (progress - RiseFraction) / (1f - RiseFraction)));
        return 1f + (_peakScale - 1f) * strength;
    }

    internal void Reset() => _start = null;
}
