using System;
using ProbablyStolen.DigitalStorage.Common.Application.Events;

namespace ProbablyStolen.DigitalStorage.Platform.Events;

/// <summary>
/// Runs one controller update after network changes that can alter a controller's draw or supply. A signal can arrive
/// while a machine is still leaving its inventory, so the update runs scheduled; signals until then share it.
/// </summary>
internal sealed class ControllerUpdates : IDisposable
{
    private readonly Action<Action> _schedule;
    private readonly Action _update;
    private readonly IDisposable _subscription;
    private bool _pending;

    internal ControllerUpdates(NativeNetworkEvents events, Action<Action> schedule, Action update)
    {
        if (events == null) throw new ArgumentNullException(nameof(events));
        _schedule = schedule ?? throw new ArgumentNullException(nameof(schedule));
        _update = update ?? throw new ArgumentNullException(nameof(update));
        _subscription = events.Subscribe(OnNetworkChanged);
    }

    /// <summary>Drops a pending update; for a game that was left.</summary>
    internal void Reset() => _pending = false;

    public void Dispose()
    {
        _subscription.Dispose();
        Reset();
    }

    private void OnNetworkChanged(NetworkChanged change)
    {
        if (_pending || change.Reason is not (NetworkChangeReason.MachineAdded or NetworkChangeReason.MachineRemoved or NetworkChangeReason.LinkChanged
                or NetworkChangeReason.BatteryChanged or NetworkChangeReason.ModulesChanged
                or NetworkChangeReason.ConfigChanged)) return;
        _pending = true;
        try { _schedule(Run); }
        catch (Exception)
        {
            _pending = false;
            throw;
        }
    }

    private void Run()
    {
        if (!_pending) return;
        _pending = false;
        _update();
    }
}
