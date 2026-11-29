using System;
using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Client.Interaction.Slots;

/// <summary>Placement helpers shared by slot grids.</summary>
public static class SlotGridOps
{
    /// <summary>
    /// Gets the free slot nearest to <paramref name="origin"/> in a row-major grid by grid distance (rows plus columns),
    /// the smaller slot on a tie, or -1 when every slot below <paramref name="capacity"/> is taken.
    /// </summary>
    public static int NearestFree(int origin, ISet<int> occupied, int capacity, int columns)
    {
        if (occupied == null) throw new ArgumentNullException(nameof(occupied));
        if (columns < 1) throw new ArgumentOutOfRangeException(nameof(columns), columns, "A grid has at least one column.");
        var best = -1;
        var bestDistance = int.MaxValue;
        for (var slot = 0; slot < capacity; slot++)
        {
            if (occupied.Contains(slot)) continue;
            var distance = Math.Abs(slot / columns - origin / columns) + Math.Abs(slot % columns - origin % columns);
            if (distance < bestDistance)
            {
                best = slot;
                bestDistance = distance;
            }
        }

        return best;
    }

    /// <summary>
    /// Gets the free slot nearest to a position by coordinate distance (rows plus columns), the smaller ordinal on a
    /// tie, or -1 when no slot is free. Used by grids whose slots are not laid out in ordinal order.
    /// </summary>
    public static int NearestFree((int X, int Y) origin, IEnumerable<(int Ordinal, int X, int Y)> slots, ISet<int> occupied)
    {
        if (slots == null) throw new ArgumentNullException(nameof(slots));
        if (occupied == null) throw new ArgumentNullException(nameof(occupied));
        var best = -1;
        var bestDistance = int.MaxValue;
        foreach (var slot in slots)
        {
            if (occupied.Contains(slot.Ordinal)) continue;
            var distance = Math.Abs(slot.X - origin.X) + Math.Abs(slot.Y - origin.Y);
            if (distance < bestDistance || (distance == bestDistance && slot.Ordinal < best))
            {
                best = slot.Ordinal;
                bestDistance = distance;
            }
        }

        return best;
    }
}
