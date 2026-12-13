using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

namespace ProbablyStolen.DigitalStorage.Common.Contracts.Storage;

/// <summary>
/// Storage of liquid mixtures in rule slots. A transfer moves a component vector, not one key, because a native
/// container holds a mixture. Amounts are microlitres. Main thread only.
/// </summary>
/// <remarks>
/// The storage changes only its own buckets: the caller takes the returned mixture out of the source and restores
/// the bucket when that fails.
/// </remarks>
public interface IFluidStorage
{
    /// <summary>Gets whether a slot whose rule accepts the mixture already holds liquid.</summary>
    bool IsPreferredStorageFor(FluidMixture what, IActionSource source);

    /// <summary>
    /// Takes up to <paramref name="maxAmount"/> of the offered mixture, in its proportions, into one slot. With a
    /// target only that slot is tried; otherwise the first slot that accepts any amount receives it and nothing spills
    /// into another slot.
    /// </summary>
    FluidInsertResult Insert(FluidMixture offered, long maxAmount, FluidSlotRef? target, Actionable mode,
        IActionSource source);

    /// <summary>Takes up to <paramref name="amount"/> out of one slot in its current proportions.</summary>
    FluidExtractResult Extract(FluidSlotRef slot, long amount, Actionable mode, IActionSource source);

    /// <summary>Adds every slot that holds liquid, in panel order.</summary>
    void GetAvailableBuckets(ICollection<FluidBucketView> output);

    /// <summary>Gets a short description for logs.</summary>
    string GetDescription();
}
