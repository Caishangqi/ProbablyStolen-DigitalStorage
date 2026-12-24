using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;

/// <summary>
/// Decides which liquid one fluid slot moves, with the same list meaning as <see cref="BusFilter"/>: an import slot
/// without rules moves everything and honours its list mode, and an export slot only sends what a rule names.
/// </summary>
public sealed class BusFluidFilter
{
    private readonly IOBusKind _kind;
    private readonly PartitionMode _mode;

    /// <summary>Creates the filter of one slot configuration.</summary>
    public BusFluidFilter(IOBusKind kind, BusSlotConfig slot)
    {
        if (!Enum.IsDefined(typeof(IOBusKind), kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        if (slot == null) throw new ArgumentNullException(nameof(slot));
        _kind = kind;
        _mode = slot.Mode;
        Rules = slot.FluidRules;
    }

    /// <summary>Gets the rules in grid order.</summary>
    public IReadOnlyList<BusFluidRule> Rules { get; }

    /// <summary>Gets whether the slot has no rules.</summary>
    public bool IsEmpty => Rules.Count == 0;

    /// <summary>Gets whether the slot moves every liquid: an import slot without rules.</summary>
    public bool AdmitsEverything => _kind == IOBusKind.Import && IsEmpty;

    /// <summary>
    /// Gets whether the slot moves the batch, and the rules whose quantity limits apply to it. A blacklist moves what no
    /// rule matches, so its rules never limit anything.
    /// </summary>
    public bool Admits(FluidMixture batch, out IReadOnlyList<BusFluidRule> rules)
    {
        if (batch == null) throw new ArgumentNullException(nameof(batch));
        rules = Array.Empty<BusFluidRule>();
        if (batch.IsEmpty) return false;
        if (IsEmpty) return _kind == IOBusKind.Import;
        var matched = Rules.Where(rule => rule.Accepts(batch)).ToArray();
        if (_kind == IOBusKind.Import && _mode == PartitionMode.Blacklist) return matched.Length == 0;
        rules = matched;
        return matched.Length > 0;
    }

    /// <summary>
    /// Gets whether an import and an export slot on the same container may pass liquid back and forth. It only decides a
    /// warning, so only two lists that name different liquids rule it out.
    /// </summary>
    public static bool MayLoop(BusFluidFilter import, BusFluidFilter export)
    {
        if (import == null) throw new ArgumentNullException(nameof(import));
        if (export == null) throw new ArgumentNullException(nameof(export));
        if (export.IsEmpty) return false;
        if (import.IsEmpty || import._mode == PartitionMode.Blacklist) return true;
        var taken = import.Rules.Select(rule => rule.ListedLiquids).ToArray();
        return export.Rules.Any(sent => sent.ListedLiquids.Count == 0 ||
            taken.Any(listed => listed.Count == 0 || listed.Intersect(sent.ListedLiquids).Any()));
    }
}
