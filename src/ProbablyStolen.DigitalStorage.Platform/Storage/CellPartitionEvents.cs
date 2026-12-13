using System;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>Announces that a cell's partition, item rules or fluid rule slots, was saved.</summary>
internal static class CellPartitionEvents
{
    /// <summary>Raised after a partition change is saved on a cell.</summary>
    internal static event Action<GameItem>? Committed;

    internal static void Raise(GameItem cell) => Committed?.Invoke(cell);
}
