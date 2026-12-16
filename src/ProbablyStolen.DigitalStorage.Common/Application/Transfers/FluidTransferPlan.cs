using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Ports;

namespace ProbablyStolen.DigitalStorage.Common.Application.Transfers;

/// <summary>How a fluid request ended.</summary>
public enum FluidTransferOutcome
{
    /// <summary>Liquid moved; the reason says why it was less than requested.</summary>
    Moved = 0,

    /// <summary>Nothing moved and nothing changed.</summary>
    Rejected = 1,

    /// <summary>The state differs from the confirmed preview; nothing changed.</summary>
    Replan = 2,

    /// <summary>The request id already ran; nothing changed.</summary>
    Duplicate = 3,

    /// <summary>The network, its power, the container or the cell is not available; nothing changed.</summary>
    Unavailable = 4,

    /// <summary>A write failed part way and the container was restored; nothing moved.</summary>
    Restored = 5,

    /// <summary>The state could not be confirmed; the cell is protected and the request is not replayed.</summary>
    Uncertain = 6,

    /// <summary>Another fluid request is still committing; nothing changed.</summary>
    Busy = 7
}

/// <summary>The state a preview saw; a request that carries it runs only while the state is the same.</summary>
public sealed class FluidPreviewStamp : IEquatable<FluidPreviewStamp>
{
    internal FluidPreviewStamp(FluidBucketTarget target, FluidMixture giver, FluidMixture receiver, long amount,
        string receiveToken = "")
    {
        Target = target;
        Giver = giver;
        Receiver = receiver;
        Amount = amount;
        ReceiveToken = receiveToken;
    }

    /// <summary>Gets the bucket.</summary>
    public FluidBucketTarget Target { get; }

    /// <summary>Gets the contents liquid leaves.</summary>
    public FluidMixture Giver { get; }

    /// <summary>Gets the contents liquid joins.</summary>
    public FluidMixture Receiver { get; }

    /// <summary>Gets the microlitres the preview moves.</summary>
    public long Amount { get; }

    /// <summary>Gets the receiver endpoint's state token for native receive effects.</summary>
    public string ReceiveToken { get; }

    /// <inheritdoc />
    public bool Equals(FluidPreviewStamp? other) => other != null && Target.Equals(other.Target) &&
        Amount == other.Amount && string.Equals(ReceiveToken, other.ReceiveToken, StringComparison.Ordinal) &&
        Giver.Equals(other.Giver) && Receiver.Equals(other.Receiver);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as FluidPreviewStamp);

    /// <inheritdoc />
    public override int GetHashCode() => unchecked(Target.GetHashCode() * 31 + Amount.GetHashCode());
}

/// <summary>What a drop would do, shown before the player lets go.</summary>
public sealed class FluidDropPreview
{
    private FluidDropPreview(FluidTransferOutcome outcome, FluidStoreReason reason, FluidBucketTarget? target,
        FluidMixture moved, long remaining, FluidMixture after, IReadOnlyList<FluidDilutionWarning> warnings,
        FluidPreviewStamp? stamp)
    {
        Outcome = outcome;
        Reason = reason;
        Target = target;
        Moved = moved;
        Remaining = remaining;
        After = after;
        Warnings = warnings;
        Stamp = stamp;
    }

    /// <summary>Gets <see cref="FluidTransferOutcome.Moved"/> when liquid would move, otherwise why not.</summary>
    public FluidTransferOutcome Outcome { get; }

    /// <summary>Gets the limit that applies; <see cref="FluidStoreReason.None"/> when the request is met in full.</summary>
    public FluidStoreReason Reason { get; }

    /// <summary>Gets the bucket.</summary>
    public FluidBucketTarget? Target { get; }

    /// <summary>Gets the components that would move.</summary>
    public FluidMixture Moved { get; }

    /// <summary>Gets the microlitres that would move.</summary>
    public long Amount => Moved.Total;

    /// <summary>Gets the microlitres left in the giving side.</summary>
    public long Remaining { get; }

    /// <summary>Gets the receiving side afterwards: components, temperature and labels.</summary>
    public FluidMixture After { get; }

    /// <summary>Gets the share shifts a deposit causes in a bucket that already holds liquid.</summary>
    public IReadOnlyList<FluidDilutionWarning> Warnings { get; }

    /// <summary>Gets the stamp a confirming request carries.</summary>
    public FluidPreviewStamp? Stamp { get; }

    internal static FluidDropPreview Blocked(FluidTransferOutcome outcome, FluidStoreReason reason, FluidBucketTarget? target) =>
        new(outcome, reason, target, FluidMixture.Empty, 0, FluidMixture.Empty, Array.Empty<FluidDilutionWarning>(), null);

    internal static FluidDropPreview Of(FluidTransferPlan plan) => new(FluidTransferOutcome.Moved, plan.Reason,
        plan.Target, plan.Moved, plan.Giver.Total - plan.Moved.Total, plan.ReceiverAfter, plan.Warnings, plan.Stamp);
}

/// <summary>What a request did.</summary>
public sealed class FluidTransferResult
{
    internal FluidTransferResult(FluidTransferOutcome outcome, FluidStoreReason reason, FluidBucketTarget? target,
        FluidMixture moved, bool cellChanged = false)
    {
        Outcome = outcome;
        Reason = reason;
        Target = target;
        Moved = moved;
        CellChanged = cellChanged;
    }

    /// <summary>Gets how the request ended.</summary>
    public FluidTransferOutcome Outcome { get; }

    /// <summary>Gets why less than requested moved.</summary>
    public FluidStoreReason Reason { get; }

    /// <summary>Gets the bucket involved.</summary>
    public FluidBucketTarget? Target { get; }

    /// <summary>Gets the components that moved; empty unless <see cref="FluidTransferOutcome.Moved"/> or uncertain.</summary>
    public FluidMixture Moved { get; }

    /// <summary>Gets the microlitres that moved.</summary>
    public long Amount => Moved.Total;

    /// <summary>Gets whether a cell mutation settled or the cell had to be protected.</summary>
    public bool CellChanged { get; }

    internal static FluidTransferResult Nothing(FluidTransferOutcome outcome, FluidStoreReason reason, FluidBucketTarget? target) =>
        new(outcome, reason, target, FluidMixture.Empty);
}

/// <summary>A planned move between the container and one bucket.</summary>
internal sealed class FluidTransferPlan
{
    internal FluidTransferPlan(FluidCellMount cell, FluidSlotRef slot, FluidMixture giver, FluidMixture receiver,
        FluidMixture moved, FluidMixture receiverAfter, FluidStoreReason reason, IReadOnlyList<FluidDilutionWarning> warnings,
        FluidReceivePreview? receivePreview = null)
    {
        Cell = cell;
        Target = new FluidBucketTarget(cell.CellToken, slot);
        Giver = giver;
        Receiver = receiver;
        Moved = moved;
        ReceiverAfter = receiverAfter;
        Reason = reason;
        Warnings = warnings;
        ReceivePreview = receivePreview;
        Stamp = new FluidPreviewStamp(Target, giver, receiver, moved.Total, receivePreview?.StateToken ?? string.Empty);
    }

    internal FluidCellMount Cell { get; }

    internal FluidBucketTarget Target { get; }

    internal FluidSlotRef Slot => Target.Slot;

    /// <summary>The container for a deposit, the bucket for a fill.</summary>
    internal FluidMixture Giver { get; }

    /// <summary>The bucket for a deposit, the container for a fill.</summary>
    internal FluidMixture Receiver { get; }

    internal FluidMixture Moved { get; }

    internal FluidMixture ReceiverAfter { get; }

    internal FluidStoreReason Reason { get; }

    internal IReadOnlyList<FluidDilutionWarning> Warnings { get; }

    internal FluidReceivePreview? ReceivePreview { get; }

    internal FluidPreviewStamp Stamp { get; }
}
