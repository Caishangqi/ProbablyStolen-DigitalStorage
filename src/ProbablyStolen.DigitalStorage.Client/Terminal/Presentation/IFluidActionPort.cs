using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

/// <summary>
/// Carries a terminal's fluid intents to the game thread. The terminal never changes containers or buckets itself.
/// </summary>
public interface IFluidActionPort
{
    /// <summary>Gets what the carried container would offer, or null when the player carries no fluid container.</summary>
    EmptyingAction? GetEmptyingAction();

    /// <summary>Plans a fill or pour for display; the plan is not a promise.</summary>
    FluidDropPreview Preview(InventoryAction action, FluidBucketTarget? target, long amount);

    /// <summary>Runs a fill or pour. A stamp from a confirmed preview makes the request refuse a changed state.</summary>
    FluidTransferResult Transfer(InventoryAction action, FluidBucketTarget? target, long amount, FluidPreviewStamp? stamp);

    /// <summary>Empties the buckets for good.</summary>
    FluidDrainResult Drain(IReadOnlyList<FluidBucketTarget> targets);
}
