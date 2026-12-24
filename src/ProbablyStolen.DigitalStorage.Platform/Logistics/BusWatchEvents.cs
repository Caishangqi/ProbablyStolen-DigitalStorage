using System;

namespace ProbablyStolen.DigitalStorage.Platform.Logistics;

/// <summary>The target inventory callbacks a bus slot reacts to.</summary>
[Flags]
internal enum BusWatchEvents
{
    /// <summary>No callback.</summary>
    None = 0,

    /// <summary>A root item finished arriving in the target.</summary>
    Add = 1,

    /// <summary>A root item finished leaving the target.</summary>
    RemoveEnd = 2,

    /// <summary>
    /// The count of a root item in the target changed: part of it was taken, or another stack merged into it. Neither
    /// adds nor removes a root, so the other two callbacks stay silent.
    /// </summary>
    ChangeAmount = 4,

    /// <summary>
    /// The liquid of a container in the target changed. The inventory has no callback for it; it arrives through
    /// <see cref="Events.FluidContentsChanged"/>. A slot watching this moves liquid and ignores item tags and counts.
    /// </summary>
    Fluids = 8,
}
