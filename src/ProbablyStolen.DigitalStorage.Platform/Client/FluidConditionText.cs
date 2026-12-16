using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Native;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

/// <summary>Player-facing text of fluid conditions: operators, percentages, one-line summaries and why a rule fails.</summary>
internal static class FluidConditionText
{
    /// <summary>Gets the operator's label, shared with item rule conditions.</summary>
    internal static string Operator(ModText text, PartitionOperator op) =>
        text.Get("partition_op_" + op.ToString().ToLowerInvariant());

    /// <summary>Formats parts per million as a percentage without trailing zeros.</summary>
    internal static string Percent(int ppm) =>
        (ppm * 100m / FluidCondition.Million).ToString("0.####", CultureInfo.InvariantCulture);

    /// <summary>Reads a percentage from 0 to 100, with or without a percent sign.</summary>
    internal static bool TryPartsPerMillion(string? typed, out int ppm)
    {
        ppm = 0;
        if (!decimal.TryParse(typed?.Trim().TrimEnd('%'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite,
            CultureInfo.InvariantCulture, out var percent) ||
            percent < 0 || percent > 100) return false;
        ppm = (int)Math.Round(percent * FluidCondition.Million / 100m);
        return true;
    }

    /// <summary>Gets a one-line summary such as "Water ≥ 20%".</summary>
    internal static string Describe(ModText text, FluidCondition condition)
    {
        var line = NativeLiquid.DisplayName(condition.Key) + " " + Operator(text, condition.Operator);
        if (condition.Operator == PartitionOperator.Range)
            return line + " " + Percent(condition.PartsPerMillion) + "% ~ " + Percent(condition.UpperPartsPerMillion) + "%";
        return condition.HasThreshold ? line + " " + Percent(condition.PartsPerMillion) + "%" : line;
    }

    /// <summary>Gets one line per reason a rule accepts nothing.</summary>
    internal static IReadOnlyList<string> Issues(ModText text, IEnumerable<FluidRuleIssue> issues) => issues.Select(issue =>
        issue.Kind == FluidRuleIssueKind.Conflict
            ? text.Get("fluid_partition_issue_conflict", NativeLiquid.DisplayName(issue.Key!))
            : text.Get("fluid_partition_issue_minimums")).ToArray();

    /// <summary>Gets a sample's liquids with their shares, largest first.</summary>
    internal static string Sample(ModText text, FluidMixture sample) => text.Get("fluid_partition_sample", string.Join(", ",
        FluidNaming.Leading(sample, int.MaxValue).Select(key => NativeLiquid.DisplayName(key) + " " +
            (FluidCondition.PartsPerMillionOf(sample.Get(key), sample.Total) / 10_000m).ToString("0.#", CultureInfo.InvariantCulture) + "%")));
}
