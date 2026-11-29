using System;

namespace ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;

/// <summary>
/// Outcome of the latest run of one bus slot. It is kept only while the game runs and is empty after loading.
/// </summary>
public sealed class ImportBusRunResult : IEquatable<ImportBusRunResult>
{
    /// <summary>Creates a result.</summary>
    public ImportBusRunResult(int movedUnits, int stuckUnits, string? reasonKey)
    {
        MovedUnits = movedUnits < 0 ? 0 : movedUnits;
        StuckUnits = stuckUnits < 0 ? 0 : stuckUnits;
        ReasonKey = reasonKey;
    }

    /// <summary>Gets a run that found nothing to move; the target stays connected.</summary>
    public static ImportBusRunResult Nothing { get; } = new(0, 0, null);

    /// <summary>Gets the units stored in this run.</summary>
    public int MovedUnits { get; }

    /// <summary>Gets the units that matched but stayed in the target.</summary>
    public int StuckUnits { get; }

    /// <summary>Gets the localization key of the first reason items stayed, or null.</summary>
    public string? ReasonKey { get; }

    /// <summary>Gets whether matching items stayed in the target; a later change to the network may admit them.</summary>
    public bool HasStuck => StuckUnits > 0;

    /// <inheritdoc />
    public bool Equals(ImportBusRunResult? other) =>
        other != null && MovedUnits == other.MovedUnits && StuckUnits == other.StuckUnits &&
        string.Equals(ReasonKey, other.ReasonKey, StringComparison.Ordinal);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as ImportBusRunResult);

    /// <inheritdoc />
    public override int GetHashCode() => (MovedUnits, StuckUnits, ReasonKey).GetHashCode();
}
