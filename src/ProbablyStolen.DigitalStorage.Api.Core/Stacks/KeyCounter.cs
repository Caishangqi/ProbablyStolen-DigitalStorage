using System;
using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Api.Stacks;

/// <summary>Counts immutable keys of any type without owning physical items or liquid.</summary>
/// <remarks>Amounts never go below zero: a counter reports what exists, not a balance of changes.</remarks>
public sealed class KeyCounter
{
    private readonly Dictionary<Key, long> _amounts = new();

    /// <summary>Adds a non-negative amount to a key.</summary>
    public void Add(Key key, long amount)
    {
        if (key == null)
        {
            throw new ArgumentNullException(nameof(key));
        }

        if (amount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount));
        }

        if (amount == 0)
        {
            return;
        }

        _amounts[key] = _amounts.TryGetValue(key, out var current) ? checked(current + amount) : amount;
    }

    /// <summary>Adds every amount of <paramref name="other"/>.</summary>
    public void AddAll(KeyCounter other)
    {
        if (other == null) throw new ArgumentNullException(nameof(other));
        foreach (var entry in other._amounts) Add(entry.Key, entry.Value);
    }

    /// <summary>Gets the amount for a key, or zero when absent.</summary>
    public long Get(Key key) => key != null && _amounts.TryGetValue(key, out var amount) ? amount : 0;

    /// <summary>Gets a read-only snapshot of all positive amounts.</summary>
    public IReadOnlyDictionary<Key, long> Snapshot() => new Dictionary<Key, long>(_amounts);

    /// <summary>Gets a snapshot of the keys with positive amounts.</summary>
    public IReadOnlyCollection<Key> KeySet() => new List<Key>(_amounts.Keys);

    /// <summary>Gets whether no key has a positive amount.</summary>
    public bool IsEmpty() => _amounts.Count == 0;

    /// <summary>Gets the number of keys with positive amounts.</summary>
    public int Size() => _amounts.Count;

    /// <summary>Clears this counter.</summary>
    public void Clear() => _amounts.Clear();
}
