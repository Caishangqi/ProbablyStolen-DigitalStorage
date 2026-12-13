using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;

namespace ProbablyStolen.DigitalStorage.Common.Application.Transfers;

/// <summary>A confirmed request to destroy the liquid in some buckets; the id runs at most once.</summary>
public sealed class FluidDrainRequest
{
    /// <summary>Creates a request.</summary>
    public FluidDrainRequest(long requestId, IEnumerable<FluidBucketTarget> targets)
    {
        RequestId = requestId;
        Targets = (targets ?? throw new ArgumentNullException(nameof(targets))).Distinct().ToArray();
        if (Targets.Count == 0) throw new ArgumentException("A drain names at least one bucket.", nameof(targets));
    }

    /// <summary>Gets the request id.</summary>
    public long RequestId { get; }

    /// <summary>Gets the buckets, each once, in the order chosen.</summary>
    public IReadOnlyList<FluidBucketTarget> Targets { get; }
}

/// <summary>What happened to one bucket of a drain.</summary>
public sealed class FluidDrainEntry
{
    internal FluidDrainEntry(FluidBucketTarget target, FluidTransferOutcome outcome,
        FluidStoreReason reason, long volume)
    {
        Target = target;
        Outcome = outcome;
        Reason = reason;
        Volume = volume;
    }

    /// <summary>Gets the bucket.</summary>
    public FluidBucketTarget Target { get; }

    /// <summary>Gets <see cref="FluidTransferOutcome.Moved"/> when the bucket read back empty, otherwise why not.</summary>
    public FluidTransferOutcome Outcome { get; }

    /// <summary>Gets the reason a bucket was skipped.</summary>
    public FluidStoreReason Reason { get; }

    /// <summary>Gets the microlitres destroyed.</summary>
    public long Volume { get; }

    internal static FluidDrainEntry Skipped(FluidBucketTarget target, FluidTransferOutcome outcome,
        FluidStoreReason reason) => new(target, outcome, reason, 0);
}

/// <summary>The summary of a drain.</summary>
public sealed class FluidDrainResult
{
    internal FluidDrainResult(FluidTransferOutcome outcome, IReadOnlyList<FluidDrainEntry> entries)
    {
        Outcome = outcome;
        Entries = entries;
    }

    /// <summary>Gets <see cref="FluidTransferOutcome.Moved"/> when the request ran, or why it did not.</summary>
    public FluidTransferOutcome Outcome { get; }

    /// <summary>Gets one entry per bucket, in request order.</summary>
    public IReadOnlyList<FluidDrainEntry> Entries { get; }

    /// <summary>Gets the buckets that read back empty.</summary>
    public int Drained => Entries.Count(entry => entry.Outcome == FluidTransferOutcome.Moved);

    /// <summary>Gets the buckets that were skipped or not confirmed.</summary>
    public int Failed => Entries.Count - Drained;

    /// <summary>Gets the microlitres destroyed.</summary>
    public long Volume => Entries.Aggregate(0L, (sum, entry) => checked(sum + entry.Volume));

    internal static FluidDrainResult Refused(FluidTransferOutcome outcome) => new(outcome, Array.Empty<FluidDrainEntry>());
}
