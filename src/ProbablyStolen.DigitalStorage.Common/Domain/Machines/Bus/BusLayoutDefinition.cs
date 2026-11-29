using System;
using System.Collections.Generic;
using System.Linq;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

/// <summary>
/// A validated sequence of bus layout stages. Each stage keeps every slot of the previous one in place, so adding a
/// slot expansion module never moves or renumbers a configured slot and removing one only drops the highest ordinals.
/// </summary>
public sealed class BusLayoutDefinition
{
    /// <summary>Creates a definition from stage patterns ordered from the lowest stage.</summary>
    public BusLayoutDefinition(string id, IReadOnlyList<BusLayoutPattern> patterns)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("A bus layout needs an id.", nameof(id));
        if (patterns == null) throw new ArgumentNullException(nameof(patterns));
        if (patterns.Count == 0) throw new ArgumentException("A bus layout needs at least one stage.", nameof(patterns));

        var stages = new List<BusLayoutStage>(patterns.Count);
        var assigned = new List<(int Ordinal, int X, int Y)>();
        HashSet<(int, int)>? previous = null;
        for (var index = 0; index < patterns.Count; index++)
        {
            var pattern = patterns[index] ?? throw new ArgumentException("Bus layout stages cannot be null.", nameof(patterns));
            var first = patterns[0];
            if (pattern.InfoWidth != first.InfoWidth || pattern.InfoHeight != first.InfoHeight)
                throw new ArgumentException("Every bus layout stage needs the same info area size.", nameof(patterns));

            var current = new HashSet<(int, int)>(pattern.Slots);
            if (previous != null)
            {
                if (!previous.IsSubsetOf(current))
                    throw new ArgumentException($"Bus layout stage {index} drops a slot of the previous stage.", nameof(patterns));
                if (current.Count <= previous.Count)
                    throw new ArgumentException($"Bus layout stage {index} must add slots.", nameof(patterns));
            }

            var added = pattern.Slots
                .Where(slot => previous == null || !previous.Contains(slot))
                .OrderBy(slot => Ring(slot, pattern))
                .ThenBy(slot => Clockwise(slot, pattern))
                .ToList();
            foreach (var slot in added) assigned.Add((assigned.Count, slot.X, slot.Y));
            stages.Add(new BusLayoutStage(index, pattern, assigned.ToArray()));
            previous = current;
        }

        Id = id;
        Stages = stages;
    }

    /// <summary>Gets the stable layout id.</summary>
    public string Id { get; }

    /// <summary>Gets the stages from zero to <see cref="MaxStage"/>.</summary>
    public IReadOnlyList<BusLayoutStage> Stages { get; }

    /// <summary>Gets the highest stage number.</summary>
    public int MaxStage => Stages.Count - 1;

    /// <summary>Gets the stage reached with the given number of installed slot expansion modules.</summary>
    public BusLayoutStage StageFor(int moduleCount) => Stages[Math.Max(0, Math.Min(moduleCount, MaxStage))];

    /// <summary>Gets the lowest stage that contains the ordinal, or -1 when no stage does.</summary>
    public int LowestStageCovering(int ordinal)
    {
        if (ordinal < 0) return -1;
        foreach (var stage in Stages)
            if (ordinal < stage.SlotCount) return stage.Index;
        return -1;
    }

    // Rings are counted by Chebyshev distance from the info area, so a thick ring splits into inner and outer rings.
    private static int Ring((int X, int Y) slot, BusLayoutPattern pattern) =>
        Math.Max(Outside(slot.X, pattern.InfoWidth), Outside(slot.Y, pattern.InfoHeight));

    private static int Outside(int value, int size) => value < 0 ? -value : value >= size ? value - size + 1 : 0;

    // Position along the ring perimeter, clockwise from its top-left corner.
    private static int Clockwise((int X, int Y) slot, BusLayoutPattern pattern)
    {
        var d = Ring(slot, pattern);
        int left = -d, top = -d, right = pattern.InfoWidth - 1 + d, bottom = pattern.InfoHeight - 1 + d;
        int across = right - left, down = bottom - top;
        if (slot.Y == top) return slot.X - left;
        if (slot.X == right) return across + (slot.Y - top);
        if (slot.Y == bottom) return across + down + (right - slot.X);
        return 2 * across + down + (bottom - slot.Y);
    }
}
