using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// A storage drive as a priority host and storage provider: the drive owns the priority, and every cell inventory
/// opened from its bays is mounted at that priority. Cells themselves carry no priority.
/// </summary>
internal sealed class DriveHost : IPriorityHost, IStorageProvider
{
    private readonly GameItem _drive;
    private readonly IReadOnlyList<IRootStorage> _inventories;
    private readonly IReadOnlyList<IFluidStorage> _fluids;

    /// <summary>Creates the host of a drive.</summary>
    /// <param name="drive">The drive item.</param>
    /// <param name="inventories">
    /// The inventories opened from the drive's cells, in bay order; none for a host that only reads or sets the priority.
    /// </param>
    /// <param name="fluids">The fluid cells opened from the drive's bays, in bay order.</param>
    internal DriveHost(GameItem drive, IReadOnlyList<IRootStorage>? inventories = null, IReadOnlyList<IFluidStorage>? fluids = null)
    {
        _drive = drive ?? throw new ArgumentNullException(nameof(drive));
        _inventories = inventories ?? Array.Empty<IRootStorage>();
        _fluids = fluids ?? Array.Empty<IFluidStorage>();
    }

    /// <summary>Gets the drive item.</summary>
    internal GameItem Drive => _drive;

    /// <inheritdoc />
    public int GetPriority() => PriorityTag.Read(_drive);

    /// <inheritdoc />
    public void SetPriority(int newValue) => PriorityTag.Write(_drive, newValue);

    /// <inheritdoc />
    public void MountInventories(IStorageMounts storageMounts)
    {
        if (storageMounts == null) throw new ArgumentNullException(nameof(storageMounts));
        var priority = GetPriority();
        foreach (var inventory in _inventories) storageMounts.Mount(inventory, priority);
        foreach (var fluid in _fluids) storageMounts.Mount(fluid, priority);
    }
}
