using System;
using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Client.Ui;

/// <summary>What turns one ordered list of keys into another: the rows to remove, to create and whether to reorder.</summary>
public sealed class KeyedListDiff<TKey> where TKey : notnull
{
    private KeyedListDiff(IReadOnlyList<TKey> removed, IReadOnlyList<int> added, bool orderChanged) =>
        (Removed, Added, OrderChanged) = (removed, added, orderChanged);

    /// <summary>Gets the keys that are gone, in their old order.</summary>
    public IReadOnlyList<TKey> Removed { get; }

    /// <summary>Gets the new positions of keys that were not there, ascending.</summary>
    public IReadOnlyList<int> Added { get; }

    /// <summary>Gets whether appending the added rows after the kept ones gives the wrong order.</summary>
    public bool OrderChanged { get; }

    /// <summary>Compares two lists of unique keys.</summary>
    /// <exception cref="ArgumentException">A key appears twice.</exception>
    public static KeyedListDiff<TKey> Compare(IReadOnlyList<TKey> current, IReadOnlyList<TKey> next)
    {
        if (current == null) throw new ArgumentNullException(nameof(current));
        if (next == null) throw new ArgumentNullException(nameof(next));
        var before = Positions(current, nameof(current));
        var after = Positions(next, nameof(next));
        var removed = new List<TKey>();
        foreach (var key in current)
            if (!after.ContainsKey(key)) removed.Add(key);

        var added = new List<int>();
        var orderChanged = false;
        var last = -1;
        for (var index = 0; index < next.Count; index++)
        {
            if (!before.TryGetValue(next[index], out var position))
            {
                added.Add(index);
                continue;
            }

            orderChanged |= added.Count > 0 || position < last;
            last = position;
        }

        return new KeyedListDiff<TKey>(removed, added, orderChanged);
    }

    private static Dictionary<TKey, int> Positions(IReadOnlyList<TKey> keys, string name)
    {
        var positions = new Dictionary<TKey, int>(keys.Count);
        for (var index = 0; index < keys.Count; index++)
            if (!positions.TryAdd(keys[index], index)) throw new ArgumentException($"The key '{keys[index]}' appears twice.", name);
        return positions;
    }
}
