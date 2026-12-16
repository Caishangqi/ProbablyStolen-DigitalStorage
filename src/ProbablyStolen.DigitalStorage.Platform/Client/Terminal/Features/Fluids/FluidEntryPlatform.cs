using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Fluids;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Contracts.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Client.Terminal.Features.Fluids;

/// <summary>
/// The storage terminal side of the fluid feature. A bucket is described and drained through the storage services of
/// the window it shows in, and the tooltip parts follow that window's view settings.
/// </summary>
internal sealed class FluidEntryPlatform : IFluidEntryPlatform
{
    /// <summary>Gets the shared instance.</summary>
    internal static FluidEntryPlatform Instance { get; } = new();

    private FluidEntryPlatform()
    {
    }

    /// <inheritdoc />
    public FluidTooltipOptions TooltipOptions(object window) =>
        window is TerminalWindow { Storage: { } services } ? services.Settings.FluidTooltip : FluidTooltipOptions.All;

    /// <inheritdoc />
    public FluidBucketSummary? Describe(object window, FluidBucketKey key)
    {
        if (key == null) throw new ArgumentNullException(nameof(key));
        if (window is not TerminalWindow { Storage: { Fluids: { } fluids } services } ||
            fluids(null).Describe(key) is not { } detail) return null;
        var text = services.Text;
        var bucket = detail.Bucket;
        return new FluidBucketSummary(detail.DriveName, detail.Bay, bucket.Buckets, FluidDropHint.Format(bucket.Contents.Total),
            FluidDropHint.Format(bucket.Capacity), bucket.Rule.Conditions.Select(condition => FluidConditionText.Describe(text, condition)).ToArray(),
            FluidConditionText.Issues(text, FluidRuleCheck.Issues(bucket.Rule.Conditions)));
    }

    /// <inheritdoc />
    public FluidDrainCount Drain(object window, IReadOnlyList<FluidBucketKey> buckets)
    {
        if (buckets == null) throw new ArgumentNullException(nameof(buckets));
        if (window is not TerminalWindow { Storage.Fluids: { } fluids })
            throw new InvalidOperationException("The window has no fluid storage.");
        var result = fluids(null).Drain(buckets.Select(key => key.ToTarget()).ToArray());
        var entries = result.Entries;
        return new FluidDrainCount(result.Outcome == FluidTransferOutcome.Moved, result.Drained,
            entries.Count(entry => entry.Outcome is not (FluidTransferOutcome.Moved or FluidTransferOutcome.Uncertain) &&
                entry.Reason != FluidStoreReason.Empty),
            entries.Count(entry => entry.Outcome == FluidTransferOutcome.Uncertain));
    }
}
