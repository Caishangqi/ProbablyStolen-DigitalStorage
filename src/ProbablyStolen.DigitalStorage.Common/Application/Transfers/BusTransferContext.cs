using System;

namespace ProbablyStolen.DigitalStorage.Common.Application.Transfers;

/// <summary>
/// The number of root items one bus run may still move. One operation is one root item, the unit of the native
/// hopper batch.
/// </summary>
public sealed class BusTransferContext
{
    private readonly int _initial;

    /// <summary>Creates a context allowing <paramref name="operations"/> root items.</summary>
    public BusTransferContext(int operations)
    {
        if (operations < 0) throw new ArgumentOutOfRangeException(nameof(operations));
        _initial = operations;
        OperationsRemaining = operations;
    }

    /// <summary>Gets how many more root items the run may move.</summary>
    public int OperationsRemaining { get; private set; }

    /// <summary>Gets whether the run may move another root item.</summary>
    public bool HasOperationsLeft => OperationsRemaining > 0;

    /// <summary>Gets whether the run moved anything.</summary>
    public bool HasDoneWork => OperationsRemaining < _initial;

    /// <summary>
    /// Spends operations for moved root items. Every confirmed move spends at least one, so a run that keeps moving
    /// always ends.
    /// </summary>
    public void ReduceOperations(int pieces) => OperationsRemaining = Math.Max(0, OperationsRemaining - Math.Max(1, pieces));
}
