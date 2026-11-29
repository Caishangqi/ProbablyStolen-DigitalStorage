using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

/// <summary>One stage of a bus layout with stable slot ordinals.</summary>
public sealed class BusLayoutStage
{
    internal BusLayoutStage(int index, BusLayoutPattern pattern, IReadOnlyList<(int Ordinal, int X, int Y)> slots)
    {
        Index = index;
        Pattern = pattern;
        Slots = slots;
    }

    /// <summary>Gets the stage number, starting at zero.</summary>
    public int Index { get; }

    /// <summary>Gets the parsed pattern drawn for this stage.</summary>
    public BusLayoutPattern Pattern { get; }

    /// <summary>Gets the slots ordered by ordinal; coordinates are relative to the info area's top-left cell.</summary>
    public IReadOnlyList<(int Ordinal, int X, int Y)> Slots { get; }

    /// <summary>Gets the number of slots, which is also one more than the highest ordinal.</summary>
    public int SlotCount => Slots.Count;
}
