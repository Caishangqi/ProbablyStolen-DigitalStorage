using System;
using ProbablyStolen.DigitalStorage.Api.Client;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

/// <summary>
/// Holds the slot measurements in use and tells subscribers when they change. A subscriber that throws is reported and
/// skipped, so one broken listener never stops the others or the window rebuilds that follow a change.
/// </summary>
public sealed class UiMetricsTracker
{
    private readonly Action<string> _diagnostic;

    /// <summary>Creates a tracker that starts at <see cref="UiMetricsSnapshot.Default"/>.</summary>
    /// <param name="diagnostic">Writes one line when a subscriber throws.</param>
    public UiMetricsTracker(Action<string> diagnostic) =>
        _diagnostic = diagnostic ?? throw new ArgumentNullException(nameof(diagnostic));

    /// <summary>Gets the current measurements.</summary>
    public UiMetricsSnapshot Current { get; private set; } = UiMetricsSnapshot.Default;

    /// <summary>Raised after the current measurements change.</summary>
    public event EventHandler<UiMetricsChangedEventArgs>? Changed;

    /// <summary>Stores <paramref name="next"/>; raises <see cref="Changed"/> only when it differs from the current value.</summary>
    /// <returns>Whether the measurements changed.</returns>
    public bool Update(UiMetricsSnapshot next)
    {
        if (next == null) throw new ArgumentNullException(nameof(next));
        if (next.Equals(Current)) return false;
        var args = new UiMetricsChangedEventArgs(Current, next);
        Current = next;
        var handlers = Changed;
        if (handlers == null) return true;
        foreach (var handler in handlers.GetInvocationList())
        {
            try
            {
                ((EventHandler<UiMetricsChangedEventArgs>)handler)(this, args);
            }
            catch (Exception error)
            {
                _diagnostic($"slot_metrics listener=failed error={error.GetType().Name}");
            }
        }

        return true;
    }
}
