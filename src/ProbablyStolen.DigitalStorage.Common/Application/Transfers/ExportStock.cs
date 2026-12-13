using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;

namespace ProbablyStolen.DigitalStorage.Common.Application.Transfers;

/// <summary>
/// The network's units as one export run sees them. Keys are grouped by item id for rules that require an id.
/// What the run takes is booked at once, so a later entry of the same run sees what is left.
/// </summary>
public sealed class ExportStock
{
    private readonly Dictionary<ItemKey, long> _units = new();
    private readonly Dictionary<string, List<ItemKey>> _byId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _unitsById = new(StringComparer.Ordinal);

    /// <summary>Indexes the units of each key; keys without units are left out.</summary>
    public ExportStock(KeyCounter available)
    {
        if (available == null) throw new ArgumentNullException(nameof(available));
        foreach (var (key, units) in available.ItemSnapshot().OrderBy(entry => entry.Key))
        {
            if (units <= 0) continue;
            _units.Add(key, units);
            if (!_byId.TryGetValue(key.Identifier, out var keys)) _byId.Add(key.Identifier, keys = new List<ItemKey>());
            keys.Add(key);
            _unitsById[key.Identifier] = (_unitsById.TryGetValue(key.Identifier, out var total) ? total : 0) + units;
        }

        AllKeys = _units.Keys.ToArray();
    }

    /// <summary>Gets every key in a fixed order, for rules that may match any item.</summary>
    public IReadOnlyList<ItemKey> AllKeys { get; }

    /// <summary>Gets the units of one key left for this run.</summary>
    public long UnitsOf(ItemKey key) => key != null && _units.TryGetValue(key, out var units) ? units : 0;

    /// <summary>Gets the units of every key of one item id left for this run.</summary>
    public long UnitsOfId(string identifier) =>
        identifier != null && _unitsById.TryGetValue(identifier, out var units) ? units : 0;

    /// <summary>Gets the keys of one item id in a fixed order.</summary>
    public IReadOnlyList<ItemKey> KeysWithId(string identifier) =>
        identifier != null && _byId.TryGetValue(identifier, out var keys) ? keys : Array.Empty<ItemKey>();

    /// <summary>Books units the run moved out of the network.</summary>
    public void Take(ItemKey key, long units)
    {
        if (key == null) throw new ArgumentNullException(nameof(key));
        if (units <= 0 || !_units.TryGetValue(key, out var held)) return;
        var taken = Math.Min(held, units);
        _units[key] = held - taken;
        _unitsById[key.Identifier] -= taken;
    }
}
