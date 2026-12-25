using System;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

/// <summary>What a bus slot moves, decided when the player links it.</summary>
public enum BusSlotContent
{
    /// <summary>Items of the linked inventory.</summary>
    Items,

    /// <summary>Liquid of the linked container, or of whichever container sits in the linked slot.</summary>
    Fluids,
}

/// <summary>
/// Which saved parts of a slot cannot be read and would make it move more than the player asked for. Such a slot is
/// paused until the player replaces or discards the part.
/// </summary>
[Flags]
public enum BusSlotFault
{
    /// <summary>The slot can run.</summary>
    None = 0,

    /// <summary>What the slot moves is not known.</summary>
    Content = 1,

    /// <summary>Whether the list is a whitelist or a blacklist is not known.</summary>
    Mode = 2,

    /// <summary>Rules are missing from a blacklist, or no rule of a list is left.</summary>
    Rules = 4,

    /// <summary>Whether the player turned the slot off is not known.</summary>
    Switch = 8,
}
