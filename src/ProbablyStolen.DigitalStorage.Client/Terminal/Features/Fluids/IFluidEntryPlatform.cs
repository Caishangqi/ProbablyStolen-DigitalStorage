using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Features.Fluids;

/// <summary>Where a bucket sits in the network, as the player sees it.</summary>
public sealed class FluidBucketPlace
{
    /// <summary>Creates a place.</summary>
    public FluidBucketPlace(string driveName, int bay)
    {
        DriveName = driveName ?? throw new ArgumentNullException(nameof(driveName));
        Bay = bay;
    }

    /// <summary>Gets the drive's display name.</summary>
    public string DriveName { get; }

    /// <summary>Gets the bay, counted from one.</summary>
    public int Bay { get; }
}

/// <summary>What the fluid feature asks of the platform window.</summary>
public interface IFluidEntryPlatform
{
    /// <summary>Gets where the bucket sits, or null when its cell is no longer mounted.</summary>
    FluidBucketPlace? Describe(FluidBucketKey key);

    /// <summary>Creates the page confirming a drain of <paramref name="buckets"/>.</summary>
    ITerminalScreen CreateDrainScreen(object window, IReadOnlyList<FluidBucketKey> buckets);
}
