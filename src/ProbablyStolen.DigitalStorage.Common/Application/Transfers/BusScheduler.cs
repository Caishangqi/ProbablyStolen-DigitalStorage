using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

namespace ProbablyStolen.DigitalStorage.Common.Application.Transfers;

/// <summary>
/// Where a round-robin bus starts its next run: one position over its slots and one per slot over the slot's list
/// entries. It lives only while the game runs; after loading every bus starts from its first slot again.
/// </summary>
public sealed class BusScheduleCursor
{
    private readonly Dictionary<int, int> _entries = new();

    /// <summary>Gets or sets the position over the bus's slots.</summary>
    public int Slot { get; set; }

    /// <summary>Gets the position over one slot's list entries.</summary>
    public int EntryOf(int ordinal) => _entries.TryGetValue(ordinal, out var position) ? position : 0;

    /// <summary>Sets the position over one slot's list entries.</summary>
    public void SetEntry(int ordinal, int position)
    {
        if (position == 0) _entries.Remove(ordinal);
        else _entries[ordinal] = position;
    }

    /// <summary>Starts every position over from the first.</summary>
    public void Reset()
    {
        Slot = 0;
        _entries.Clear();
    }
}

/// <summary>The order in which a bus visits its slots, and the entries of one slot, under each scheduling mode.</summary>
public static class BusScheduler
{
    /// <summary>
    /// Gets the indices <c>0..count-1</c> in visiting order. Each index appears once, so with any mode every entry gets
    /// its turn within one run.
    /// </summary>
    /// <param name="mode">The scheduling mode.</param>
    /// <param name="count">The number of slots or entries.</param>
    /// <param name="position">The cursor position a round-robin run starts from.</param>
    /// <param name="random">Picks the start of a random run.</param>
    public static IReadOnlyList<int> Order(BusSchedulingMode mode, int count, int position, Random random)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        if (random == null) throw new ArgumentNullException(nameof(random));
        if (count == 0) return Array.Empty<int>();
        var start = mode switch
        {
            BusSchedulingMode.Default => 0,
            BusSchedulingMode.RoundRobin => Wrap(position, count),
            BusSchedulingMode.Random => random.Next(count),
            _ => throw new ArgumentOutOfRangeException(nameof(mode)),
        };
        return Ring(count, start);
    }

    /// <summary>Visits stable slot ordinals in ring order starting at the saved position.</summary>
    public static IReadOnlyList<int> RoundRobinOrder(int count, int position)
    {
        if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
        return count == 0 ? Array.Empty<int>() : Ring(count, Wrap(position, count));
    }

    private static IReadOnlyList<int> Ring(int count, int start)
    {
        var order = new int[count];
        for (var step = 0; step < count; step++) order[step] = (start + step) % count;
        return order;
    }

    /// <summary>
    /// Gets the cursor position after a run. Only a round-robin run that moved something moves on, past the entries it
    /// visited; the position is kept inside the current count when the number of entries changed.
    /// </summary>
    public static int Advance(BusSchedulingMode mode, int position, int visited, int count, bool didWork)
    {
        if (count <= 0) return 0;
        if (mode != BusSchedulingMode.RoundRobin || !didWork) return Wrap(position, count);
        return Wrap(position + Math.Max(0, visited), count);
    }

    private static int Wrap(int position, int count)
    {
        var wrapped = position % count;
        return wrapped < 0 ? wrapped + count : wrapped;
    }
}
