using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Integration;

namespace ProbablyStolen.DigitalStorage.Platform.Integration;

internal sealed class NativeInventorySources
{
    private readonly Dictionary<string, Activation> _active = new(StringComparer.Ordinal);
    private Action<string, string, string?>? _fault;

    internal void Bind(Action<string, string, string?> fault) => _fault = fault;

    internal event Action? Changed;

    internal long Revision { get; private set; }

    internal long Run { get; private set; }

    internal void AdvanceRun() => Run++;

    internal void Activate(string pluginId, INativeInventorySource source)
    {
        _active.Add(pluginId, new Activation(source));
        Revision++;
        Changed?.Invoke();
    }

    internal void Withdraw(string pluginId)
    {
        if (!_active.Remove(pluginId)) return;
        Revision++;
        Changed?.Invoke();
    }

    internal bool AdmitsInventory(GameInventory inventory)
    {
        if (_active.Count == 0) return false;
        foreach (var (id, activation) in _active.ToArray())
        {
            if (!IsCurrent(id, activation)) continue;
            try
            {
                if (activation.Source.IsImportInventory(inventory) && IsCurrent(id, activation)) return true;
            }
            catch (Exception error)
            {
                if (IsCurrent(id, activation)) _fault?.Invoke(id, "inventory_source_classification_failed", error.GetType().Name);
                return false;
            }
        }
        return false;
    }

    internal Match Inspect(GameItem item, bool automated)
    {
        var match = default(Match);
        if (_active.Count == 0) return match;
        foreach (var (id, activation) in _active.ToArray())
        {
            if (!IsCurrent(id, activation)) continue;
            try
            {
                var transfer = activation.Source.GetTransfer(item, automated);
                if (!IsCurrent(id, activation)) return new Match(id, activation, NativeSourceTransfer.Refused);
                if (transfer == NativeSourceTransfer.NoMatch) continue;
                if (transfer is not (NativeSourceTransfer.Refused or NativeSourceTransfer.Whole or NativeSourceTransfer.Singles))
                {
                    _fault?.Invoke(id, "inventory_source_invalid_transfer", null);
                    return new Match(id, activation, NativeSourceTransfer.Refused);
                }
                if (match.Claimed) return new Match(id, activation, NativeSourceTransfer.Refused);
                match = new Match(id, activation, transfer);
            }
            catch (Exception error)
            {
                if (IsCurrent(id, activation)) _fault?.Invoke(id, "inventory_source_inspection_failed", error.GetType().Name);
                return new Match(id, activation, NativeSourceTransfer.Refused);
            }
        }
        return match;
    }

    internal bool? SelectTerminalDrop(IReadOnlyList<GameItem> items)
    {
        if (_active.Count == 0) return false;
        var revision = Revision;
        foreach (var item in items)
        {
            var match = Inspect(item, automated: false);
            if (Revision != revision) return null;
            if (match.Claimed) return true;
        }
        return false;
    }

    private bool IsCurrent(string id, Activation activation) =>
        _active.TryGetValue(id, out var current) && ReferenceEquals(current, activation);

    internal bool IsActive(Match match) => match.Id != null && match.Registration != null && IsCurrent(match.Id, match.Registration);

    internal void Fault(Match match, string reason, Exception? error = null)
    {
        if (IsActive(match)) _fault?.Invoke(match.Id!, reason, error?.GetType().Name);
    }

    internal sealed class Activation
    {
        internal Activation(INativeInventorySource source) => Source = source;
        internal INativeInventorySource Source { get; }
    }

    internal readonly struct Match
    {
        internal Match(string id, Activation registration, NativeSourceTransfer transfer) =>
            (Id, Registration, Transfer) = (id, registration, transfer);

        internal string? Id { get; }
        internal Activation? Registration { get; }
        internal INativeInventorySource? Source => Registration?.Source;
        internal NativeSourceTransfer Transfer { get; }
        internal bool Claimed => Transfer != NativeSourceTransfer.NoMatch;
    }
}
