using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Fluids;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.Fluids;

/// <summary>
/// The storage terminal side of the fluid feature. Bucket keys carry the session token of their cell, so a place is
/// read from the cell itself; the drain page uses the storage services of the window that opened it.
/// </summary>
internal sealed class FluidEntryPlatform : IFluidEntryPlatform
{
    /// <summary>Gets the shared instance.</summary>
    internal static FluidEntryPlatform Instance { get; } = new();

    private FluidEntryPlatform()
    {
    }

    /// <inheritdoc />
    public FluidBucketPlace? Describe(FluidBucketKey key)
    {
        if (key == null) throw new ArgumentNullException(nameof(key));
        if (FluidCellTokens.Find(key.CellToken) is not { } cell) return null;
        var place = StorageService.PlaceOf(cell);
        return place.Bay > 0 ? new FluidBucketPlace(place.DriveName, place.Bay) : null;
    }

    /// <inheritdoc />
    public ITerminalScreen CreateDrainScreen(object window, IReadOnlyList<FluidBucketKey> buckets)
    {
        if (window is not TerminalWindow { Storage.Fluids: { } fluids } terminal)
            throw new InvalidOperationException("The window has no fluid storage.");
        return new FluidDrainConfirmScreen(terminal, fluids(null), buckets);
    }
}
