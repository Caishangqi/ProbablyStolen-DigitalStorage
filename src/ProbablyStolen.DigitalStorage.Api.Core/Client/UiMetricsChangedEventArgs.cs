using System;

namespace ProbablyStolen.DigitalStorage.Api.Client;

/// <summary>Carries the slot measurements before and after a change.</summary>
public sealed class UiMetricsChangedEventArgs : EventArgs
{
    /// <summary>Creates the arguments of one change.</summary>
    public UiMetricsChangedEventArgs(UiMetricsSnapshot previous, UiMetricsSnapshot current)
    {
        Previous = previous ?? throw new ArgumentNullException(nameof(previous));
        Current = current ?? throw new ArgumentNullException(nameof(current));
    }

    /// <summary>Gets the measurements before the change.</summary>
    public UiMetricsSnapshot Previous { get; }

    /// <summary>Gets the measurements after the change.</summary>
    public UiMetricsSnapshot Current { get; }
}
