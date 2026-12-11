using System;
using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Common.Application.Transfers;

/// <summary>
/// Remembers, per bus slot and item id, whether a target is being refilled between its refill threshold and its
/// ceiling. It lives only as long as the bus part: after loading, a target between the two waits until it drops below
/// the threshold again.
/// </summary>
public sealed class RestockLatch
{
    private readonly HashSet<(int Slot, string ItemId)> _restocking = new();

    /// <summary>Gets whether a slot is refilling an item id.</summary>
    public bool IsRestocking(int slot, string itemId) =>
        _restocking.Contains((slot, itemId ?? throw new ArgumentNullException(nameof(itemId))));

    /// <summary>Records whether a slot is refilling an item id.</summary>
    public void Set(int slot, string itemId, bool restocking)
    {
        if (itemId == null) throw new ArgumentNullException(nameof(itemId));
        if (restocking) _restocking.Add((slot, itemId));
        else _restocking.Remove((slot, itemId));
    }

    /// <summary>Forgets every slot, as when the slot layout changes.</summary>
    public void Clear() => _restocking.Clear();
}
