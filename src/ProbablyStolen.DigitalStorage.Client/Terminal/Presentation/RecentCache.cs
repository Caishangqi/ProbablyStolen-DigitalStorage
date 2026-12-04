using System;
using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

/// <summary>Keeps up to a fixed number of values; adding past it drops the value used longest ago.</summary>
internal sealed class RecentCache<TKey, TValue> where TKey : notnull
{
    private readonly int _capacity;
    private readonly Dictionary<TKey, LinkedListNode<(TKey Key, TValue Value)>> _index = new();
    private readonly LinkedList<(TKey Key, TValue Value)> _order = new();

    internal RecentCache(int capacity)
    {
        if (capacity < 1) throw new ArgumentOutOfRangeException(nameof(capacity));
        _capacity = capacity;
    }

    internal int Count => _index.Count;

    /// <summary>Gets a value and counts it as just used.</summary>
    internal bool TryGet(TKey key, out TValue value)
    {
        if (!_index.TryGetValue(key, out var node))
        {
            value = default!;
            return false;
        }

        _order.Remove(node);
        _order.AddLast(node);
        value = node.Value.Value;
        return true;
    }

    internal void Set(TKey key, TValue value)
    {
        if (_index.TryGetValue(key, out var node)) _order.Remove(node);
        _index[key] = _order.AddLast((key, value));
        while (_index.Count > _capacity)
        {
            var oldest = _order.First!;
            _order.RemoveFirst();
            _index.Remove(oldest.Value.Key);
        }
    }

    internal void Remove(TKey key)
    {
        if (!_index.TryGetValue(key, out var node)) return;
        _order.Remove(node);
        _index.Remove(key);
    }

    internal void Clear()
    {
        _index.Clear();
        _order.Clear();
    }
}
