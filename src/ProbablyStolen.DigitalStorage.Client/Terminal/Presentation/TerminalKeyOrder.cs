using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

/// <summary>
/// The stable order of terminal keys: items keep their own order, other kinds follow in key type order, then by id.
/// </summary>
public sealed class TerminalKeyOrder : IComparer<Key>
{
    private TerminalKeyOrder()
    {
    }

    /// <summary>Gets the comparer.</summary>
    public static TerminalKeyOrder Instance { get; } = new();

    /// <inheritdoc />
    public int Compare(Key? left, Key? right)
    {
        if (ReferenceEquals(left, right)) return 0;
        if (left is null) return -1;
        if (right is null) return 1;
        if (left is ItemKey leftItem && right is ItemKey rightItem) return leftItem.CompareTo(rightItem);
        var byType = SectionOf(left.GetKeyType()).CompareTo(SectionOf(right.GetKeyType()));
        return byType != 0 ? byType : StringComparer.Ordinal.Compare(left.GetId(), right.GetId());
    }

    /// <summary>Gets the terminal section of a key type: its place in <see cref="KeyTypes.GetAll"/>.</summary>
    public static int SectionOf(KeyType type)
    {
        var types = KeyTypes.GetAll();
        for (var index = 0; index < types.Count; index++)
            if (ReferenceEquals(types[index], type)) return index;
        return types.Count;
    }
}
