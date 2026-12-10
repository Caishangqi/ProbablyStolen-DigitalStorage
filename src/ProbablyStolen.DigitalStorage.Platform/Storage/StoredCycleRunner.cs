using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Content;
using ProbablyStolen.DigitalStorage.Common.Application.Events;
using ProbablyStolen.DigitalStorage.Platform.Events;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// Runs the registered nightly changes on items the game's night pass leaves out because they lie in frozen cells.
/// Each phase runs just before its hopper window, so buses at window 1 see the items before the main changes and buses
/// at window 3 see them after. Before the last window every stored item change is checked, so those buses read the
/// settled contents. Items in flowing cells go through the game's own passes and are not touched here; nights that
/// passed before are not made up for.
/// </summary>
internal sealed class StoredCycleRunner : IDisposable
{
    private const int LastWindow = 3;
    private readonly Func<IReadOnlyList<GameItem>> _frozenOwned;
    private readonly Action<GameItem> _report;
    private readonly Action _reconcile;
    private readonly Action<string, Exception> _failed;
    private readonly IDisposable[] _subscriptions;
    private Entry[] _actions = Array.Empty<Entry>();
    private bool _night;

    /// <param name="events">The bus that carries the night pass and hopper window events.</param>
    /// <param name="frozenOwned">Gets the owned items the night pass leaves out because they lie in frozen cells.</param>
    /// <param name="report">Reports a changed item, whether or not a patch noticed the change.</param>
    /// <param name="reconcile">Checks every changed stored item.</param>
    /// <param name="failed">Reports a failed step with the action id, or null for the walk. The night goes on.</param>
    internal StoredCycleRunner(StorageEventBus events, Func<IReadOnlyList<GameItem>> frozenOwned, Action<GameItem> report,
        Action reconcile, Action<string, Exception> failed)
    {
        if (events == null) throw new ArgumentNullException(nameof(events));
        _frozenOwned = frozenOwned ?? throw new ArgumentNullException(nameof(frozenOwned));
        _report = report ?? throw new ArgumentNullException(nameof(report));
        _reconcile = reconcile ?? throw new ArgumentNullException(nameof(reconcile));
        _failed = failed ?? throw new ArgumentNullException(nameof(failed));
        _subscriptions = new[]
        {
            events.Subscribe<NightPassStarted>(_ => _night = true),
            events.Subscribe<NightPassEnded>(_ => _night = false),
            events.Subscribe<HopperWindowStarting>(OnWindowStarting)
        };
    }

    /// <summary>Replaces the actions, ordered by entry id within each phase.</summary>
    internal void Publish(IEnumerable<KeyValuePair<string, StoredCycleAction>> actions)
    {
        if (actions == null) throw new ArgumentNullException(nameof(actions));
        _actions = actions.OrderBy(action => action.Key, StringComparer.Ordinal)
            .Select(action => new Entry(action.Key, action.Value)).ToArray();
    }

    public void Dispose()
    {
        foreach (var subscription in _subscriptions) subscription.Dispose();
    }

    private void OnWindowStarting(HopperWindowStarting window)
    {
        if (!_night || !window.DuringNight || window.Window is < 1 or > LastWindow) return;
        RunPhase((StoredCyclePhase)(window.Window - 1));
        if (window.Window == LastWindow) Run(null, _reconcile);
    }

    private void RunPhase(StoredCyclePhase phase)
    {
        var actions = _actions.Where(action => action.Action.Phase == phase).ToArray();
        if (actions.Length == 0) return;
        IReadOnlyList<GameItem> items = Array.Empty<GameItem>();
        if (!Run(null, () => items = _frozenOwned())) return;

        foreach (var item in items)
        {
            var changed = false;
            foreach (var action in actions)
            {
                Run(action.Id, () =>
                {
                    if (action.Action.Applies != null && !action.Action.Applies(item)) return;
                    // Marked before the change, so an action that fails halfway still has the item checked.
                    changed = true;
                    action.Action.Run(item);
                });
            }

            if (changed) Run(null, () => _report(item));
        }
    }

    // The night pass is the game's: a failure here must not stop it.
    private bool Run(string? actionId, Action step)
    {
        try
        {
            step();
            return true;
        }
        catch (Exception error)
        {
            _failed(actionId ?? string.Empty, error);
            return false;
        }
    }

    private sealed class Entry
    {
        internal Entry(string id, StoredCycleAction action)
        {
            Id = id;
            Action = action;
        }

        internal string Id { get; }
        internal StoredCycleAction Action { get; }
    }
}
