using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

/// <summary>
/// One fluid rule of a bus slot: conditions a whole batch meets together, at a cell of the rule grid. A rule has at
/// least one condition, so losing or removing conditions can never turn it into one that matches every liquid.
/// </summary>
public sealed class BusFluidRule : IEquatable<BusFluidRule>
{
    /// <summary>Creates a rule.</summary>
    /// <param name="ruleId">The stable identifier quantity limits are stored under.</param>
    /// <param name="slot">The cell of the 9 × 2 rule grid.</param>
    /// <param name="conditions">The conditions; at least one.</param>
    /// <param name="name">The player-given name, or null.</param>
    /// <param name="sampleRgb">The mixed color of the sample the rule was made from, or null.</param>
    /// <param name="sample">The liquids of that sample, or null.</param>
    public BusFluidRule(string ruleId, int slot, IEnumerable<FluidCondition> conditions, string? name = null, int? sampleRgb = null,
        FluidMixture? sample = null)
    {
        if (string.IsNullOrEmpty(ruleId)) throw new ArgumentException("A rule needs an identifier.", nameof(ruleId));
        if (slot < 0 || slot >= BusSlotConfig.ItemRuleCapacity) throw new ArgumentOutOfRangeException(nameof(slot));
        var list = (conditions ?? throw new ArgumentNullException(nameof(conditions))).ToArray();
        if (list.Length == 0 || list.Any(condition => condition == null))
            throw new ArgumentException("A fluid rule needs at least one condition.", nameof(conditions));
        if (name?.Length > FluidRuleSlot.MaxNameLength) throw new ArgumentException("A name is at most 64 characters.", nameof(name));
        if (sampleRgb is < 0 or > 0xFFFFFF) throw new ArgumentOutOfRangeException(nameof(sampleRgb));
        RuleId = ruleId;
        Slot = slot;
        Conditions = Array.AsReadOnly(list);
        Name = string.IsNullOrWhiteSpace(name) ? null : name;
        SampleRgb = sampleRgb;
        // Only the liquids describe a sample; its temperature and labels belong to the container it came from.
        Sample = sample == null || sample.IsEmpty ? null : FluidMixture.Of(sample.Components);
    }

    /// <summary>Creates a rule from a sample: one presence condition per liquid the sample holds.</summary>
    public static BusFluidRule FromSample(string ruleId, int slot, FluidMixture sample, int? sampleRgb)
    {
        if (sample == null) throw new ArgumentNullException(nameof(sample));
        if (sample.IsEmpty) throw new ArgumentException("An empty sample has no liquids.", nameof(sample));
        return new BusFluidRule(ruleId, slot, sample.Keys.OrderBy(key => key)
            .Select(key => new FluidCondition(key, PartitionOperator.Contains)), null, sampleRgb, sample);
    }

    /// <summary>Gets the stable identifier.</summary>
    public string RuleId { get; }

    /// <summary>Gets the grid cell.</summary>
    public int Slot { get; }

    /// <summary>Gets the conditions, all of which a matching batch meets.</summary>
    public IReadOnlyList<FluidCondition> Conditions { get; }

    /// <summary>Gets the player-given name.</summary>
    public string? Name { get; }

    /// <summary>Gets the mixed color of the sample the rule was made from, while it still names the same liquids.</summary>
    public int? SampleRgb { get; }

    /// <summary>Gets the liquids of the sample the rule was made from, whatever its conditions became, or null.</summary>
    public FluidMixture? Sample { get; }

    /// <summary>Gets the liquids the conditions name, except those they exclude, in liquid order.</summary>
    public IReadOnlyList<FluidKey> ListedLiquids => Listed(Conditions);

    /// <summary>Gets whether a batch meets every condition; an empty batch never does.</summary>
    public bool Accepts(FluidMixture batch) => FluidRuleMatcher.Accepts(Conditions, batch);

    /// <summary>Gets a copy with new conditions; the sample color goes once other liquids are named.</summary>
    public BusFluidRule WithConditions(IEnumerable<FluidCondition> conditions)
    {
        var list = (conditions ?? throw new ArgumentNullException(nameof(conditions))).ToArray();
        return new BusFluidRule(RuleId, Slot, list, Name, Listed(list).SequenceEqual(ListedLiquids) ? SampleRgb : null, Sample);
    }

    /// <summary>Gets a copy with another name.</summary>
    public BusFluidRule WithName(string? name) => new(RuleId, Slot, Conditions, name, SampleRgb, Sample);

    /// <summary>Gets a copy at another cell, or under another identifier as when a rule is copied.</summary>
    public BusFluidRule At(int slot, string? ruleId = null) => new(ruleId ?? RuleId, slot, Conditions, Name, SampleRgb, Sample);

    /// <inheritdoc />
    public bool Equals(BusFluidRule? other) => other != null && string.Equals(RuleId, other.RuleId, StringComparison.Ordinal) &&
        Slot == other.Slot && string.Equals(Name, other.Name, StringComparison.Ordinal) && SampleRgb == other.SampleRgb &&
        Equals(Sample, other.Sample) &&
        Conditions.SequenceEqual(other.Conditions);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as BusFluidRule);

    /// <inheritdoc />
    public override int GetHashCode() => StringComparer.Ordinal.GetHashCode(RuleId);

    private static IReadOnlyList<FluidKey> Listed(IEnumerable<FluidCondition> conditions) => conditions
        .Where(condition => condition.Operator != PartitionOperator.NotContains)
        .Select(condition => condition.Key).Distinct().OrderBy(key => key).ToArray();
}
