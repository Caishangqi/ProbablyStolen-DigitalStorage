using System;

namespace ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;

/// <summary>
/// Outcome of the latest run of one bus slot. It is kept only while the game runs and is empty after loading.
/// </summary>
public sealed class BusRunResult : IEquatable<BusRunResult>
{
    /// <summary>Creates a result.</summary>
    public BusRunResult(long movedUnits, long stuckUnits, string? reasonKey, BusWait wait = BusWait.None)
    {
        if (!Enum.IsDefined(typeof(BusWait), wait)) throw new ArgumentOutOfRangeException(nameof(wait));
        MovedUnits = movedUnits < 0 ? 0 : movedUnits;
        StuckUnits = stuckUnits < 0 ? 0 : stuckUnits;
        ReasonKey = reasonKey;
        Wait = wait;
    }

    /// <summary>Gets a run that found nothing to move; the target stays connected.</summary>
    public static BusRunResult Nothing { get; } = new(0, 0, null);

    /// <summary>Gets the units moved in this run, or microlitres for a fluid slot.</summary>
    public long MovedUnits { get; }

    /// <summary>Gets the units or microlitres that matched but could not be moved.</summary>
    public long StuckUnits { get; }

    /// <summary>Gets the localization key of the first reason items stayed, or null.</summary>
    public string? ReasonKey { get; }

    /// <summary>Gets what the slot waits for before another run can move something.</summary>
    public BusWait Wait { get; }

    /// <summary>Gets whether matching items stayed in the target; a later change to the network may admit them.</summary>
    public bool HasStuck => StuckUnits > 0;

    /// <inheritdoc />
    public bool Equals(BusRunResult? other) =>
        other != null && MovedUnits == other.MovedUnits && StuckUnits == other.StuckUnits &&
        string.Equals(ReasonKey, other.ReasonKey, StringComparison.Ordinal) && Wait == other.Wait;

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as BusRunResult);

    /// <inheritdoc />
    public override int GetHashCode() => (MovedUnits, StuckUnits, ReasonKey, Wait).GetHashCode();
}
