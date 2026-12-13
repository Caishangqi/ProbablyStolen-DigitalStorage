using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>Why a batch did or did not match a rule slot.</summary>
public sealed class FluidMatchResult
{
    internal FluidMatchResult(IReadOnlyList<FluidKey> extra, IReadOnlyList<FluidKey> missing,
        IReadOnlyList<FluidCondition> failed, bool empty)
    {
        ExtraComponents = extra;
        MissingComponents = missing;
        FailedConditions = failed;
        IsEmptyBatch = empty;
    }

    /// <summary>Gets whether the batch matches.</summary>
    public bool Accepted => !IsEmptyBatch && ExtraComponents.Count == 0 && MissingComponents.Count == 0 && FailedConditions.Count == 0;

    /// <summary>Gets whether the batch held no liquid.</summary>
    public bool IsEmptyBatch { get; }

    /// <summary>Gets liquids the batch holds that the recipe does not list.</summary>
    public IReadOnlyList<FluidKey> ExtraComponents { get; }

    /// <summary>Gets recipe liquids the batch lacks.</summary>
    public IReadOnlyList<FluidKey> MissingComponents { get; }

    /// <summary>Gets conditions the batch does not meet.</summary>
    public IReadOnlyList<FluidCondition> FailedConditions { get; }

    internal static readonly IReadOnlyList<FluidKey> NoKeys = Array.Empty<FluidKey>();
}
