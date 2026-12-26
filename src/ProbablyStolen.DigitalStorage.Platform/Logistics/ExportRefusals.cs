using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>
/// Remembers which items a target had no room for. An export bus leaves them in their cell until the target changes.
/// Items are told apart by type, size and units, so a smaller stack of a refused type is still tried.
/// </summary>
internal sealed class ExportRefusals
{
    private ConditionalWeakTable<GameInventory, Entry> _targets = new();

    internal bool Contains(GameInventory target, RootSnapshot root) =>
        _targets.TryGetValue(target, out var entry) && entry.Roots.Contains((root.Key, root.Size, root.Units)) &&
        entry.State == StateOf(target);

    internal void Add(GameInventory target, RootSnapshot root)
    {
        var entry = _targets.GetOrCreateValue(target);
        var state = StateOf(target);
        if (entry.State != state) entry.Roots.Clear();
        entry.State = state;
        entry.Roots.Add((root.Key, root.Size, root.Units));
    }

    /// <summary>
    /// Forgets every refusal. A machine can start accepting an item while its contents stay the same, so a full run of
    /// the bus tries everything again.
    /// </summary>
    internal void Clear() => _targets = new ConditionalWeakTable<GameInventory, Entry>();

    // The game sorts a target's items while it looks for room, so their order does not count as a change.
    private static (int Shape, int Count, long Items) StateOf(GameInventory target)
    {
        var items = target.childItems;
        long sum = 0;
        foreach (var item in items)
        {
            var shape = item.modifiedShape;
            sum += HashCode.Combine(RuntimeHelpers.GetHashCode(item), item.unitCount, shape.minX, shape.minY,
                shape.globalWidth, shape.globalHeight, shape.orientation, shape.flipped);
        }

        return (target is GameGridInventory grid ? RuntimeHelpers.GetHashCode(grid.inventoryShape) : 0, items.Count, sum);
    }

    private sealed class Entry
    {
        internal (int Shape, int Count, long Items) State { get; set; }
        internal HashSet<(ItemKey Key, BoundingSize Size, long Units)> Roots { get; } = new();
    }
}
