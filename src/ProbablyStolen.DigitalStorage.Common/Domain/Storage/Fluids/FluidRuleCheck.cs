using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>Why no batch can meet a rule slot's conditions.</summary>
public enum FluidRuleIssueKind
{
    /// <summary>One liquid's own conditions leave no share it may have.</summary>
    Conflict,

    /// <summary>The shares the liquids must have add up to more than the whole batch.</summary>
    MinimumsOverWhole,
}

/// <summary>One reason a rule slot can accept nothing.</summary>
public sealed class FluidRuleIssue
{
    internal FluidRuleIssue(FluidRuleIssueKind kind, FluidKey? key)
    {
        Kind = kind;
        Key = key;
    }

    /// <summary>Gets the reason.</summary>
    public FluidRuleIssueKind Kind { get; }

    /// <summary>Gets the liquid in conflict, or null for <see cref="FluidRuleIssueKind.MinimumsOverWhole"/>.</summary>
    public FluidKey? Key { get; }
}

/// <summary>
/// Finds conditions no batch can meet. Liquids the conditions do not list may fill the rest of a batch, so only the
/// lower bounds can run out of room. A slot with issues is still saved; the editor shows why it accepts nothing.
/// </summary>
public static class FluidRuleCheck
{
    /// <summary>Gets the issues of <paramref name="conditions"/>, in liquid order; empty when some batch passes.</summary>
    public static IReadOnlyList<FluidRuleIssue> Issues(IEnumerable<FluidCondition> conditions)
    {
        if (conditions == null) throw new ArgumentNullException(nameof(conditions));
        var issues = new List<FluidRuleIssue>();
        long minimum = 0;
        var anyOpenMinimum = false;
        foreach (var group in conditions.GroupBy(condition => condition.Key).OrderBy(group => group.Key))
        {
            var bounds = Bounds.Of(group);
            if (bounds.IsEmpty)
            {
                issues.Add(new FluidRuleIssue(FluidRuleIssueKind.Conflict, group.Key));
                continue;
            }

            minimum += bounds.Lower;
            anyOpenMinimum |= bounds.LowerOpen;
        }

        // Shares are real numbers: an open lower bound needs some room beyond the sum of the lower bounds.
        if (minimum > FluidCondition.Million || minimum == FluidCondition.Million && anyOpenMinimum)
            issues.Add(new FluidRuleIssue(FluidRuleIssueKind.MinimumsOverWhole, null));
        return issues;
    }

    /// <summary>Gets the issues of a slot.</summary>
    public static IReadOnlyList<FluidRuleIssue> Issues(FluidRuleSlot slot) =>
        Issues((slot ?? throw new ArgumentNullException(nameof(slot))).Conditions);

    private readonly struct Bounds
    {
        private Bounds(int lower, bool lowerOpen, int upper, bool upperOpen)
        {
            Lower = lower;
            LowerOpen = lowerOpen;
            Upper = upper;
            UpperOpen = upperOpen;
        }

        internal int Lower { get; }

        internal bool LowerOpen { get; }

        private int Upper { get; }

        private bool UpperOpen { get; }

        internal bool IsEmpty => Lower > Upper || Lower == Upper && (LowerOpen || UpperOpen);

        internal static Bounds Of(IEnumerable<FluidCondition> conditions)
        {
            var bounds = new Bounds(0, false, FluidCondition.Million, false);
            foreach (var condition in conditions)
            {
                bounds = condition.Operator switch
                {
                    PartitionOperator.Contains => bounds.AtLeast(0, true),
                    PartitionOperator.NotContains => bounds.AtMost(0, false),
                    PartitionOperator.Gt => bounds.AtLeast(condition.PartsPerMillion, true),
                    PartitionOperator.Ge => bounds.AtLeast(condition.PartsPerMillion, false),
                    PartitionOperator.Lt => bounds.AtMost(condition.PartsPerMillion, true),
                    PartitionOperator.Le => bounds.AtMost(condition.PartsPerMillion, false),
                    PartitionOperator.Range => bounds.AtLeast(condition.PartsPerMillion, false)
                        .AtMost(condition.UpperPartsPerMillion, false),
                    _ => bounds,
                };
            }

            return bounds;
        }

        private Bounds AtLeast(int value, bool open) => value > Lower || value == Lower && open
            ? new Bounds(value, open, Upper, UpperOpen)
            : this;

        private Bounds AtMost(int value, bool open) => value < Upper || value == Upper && open
            ? new Bounds(Lower, LowerOpen, value, open)
            : this;
    }
}
