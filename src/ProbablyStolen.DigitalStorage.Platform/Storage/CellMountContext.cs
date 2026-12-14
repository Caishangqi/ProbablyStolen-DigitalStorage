using System;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Events;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>What one storage operation tells a cell handler when it opens a cell.</summary>
internal sealed class CellMountContext
{
    /// <summary>Creates a context.</summary>
    /// <param name="diagnostics">Receives the cell's read and mount diagnostics.</param>
    /// <param name="operation">The operation the moves belong to, or null for a read.</param>
    /// <param name="stillMounted">Tells whether the cell is still in its bay, or null for a read.</param>
    /// <param name="itemStored">Receives each item the operation stores, or null.</param>
    /// <param name="protectInvalidFluidRecord">Whether a fluid commit may publish a failed mount audit.</param>
    internal CellMountContext(CellDiagnostics diagnostics, TransferOperation? operation = null,
        Func<bool>? stillMounted = null, Action<ItemStored>? itemStored = null, bool protectInvalidFluidRecord = false)
    {
        Diagnostics = diagnostics ?? throw new ArgumentNullException(nameof(diagnostics));
        Operation = operation;
        StillMounted = stillMounted;
        ItemStored = itemStored;
        ProtectInvalidFluidRecord = protectInvalidFluidRecord;
    }

    /// <summary>Gets the diagnostics sink.</summary>
    internal CellDiagnostics Diagnostics { get; }

    /// <summary>Gets the operation, or null for a read.</summary>
    internal TransferOperation? Operation { get; }

    /// <summary>Gets the mount check, or null for a read.</summary>
    internal Func<bool>? StillMounted { get; }

    /// <summary>Gets the stored item sink, or null.</summary>
    internal Action<ItemStored>? ItemStored { get; }

    internal bool ProtectInvalidFluidRecord { get; }
}
