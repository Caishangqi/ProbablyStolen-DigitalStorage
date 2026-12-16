using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Upgrades;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// Checks a fluid cell or housing once its pages are back after a load. <see cref="CellPageRestore"/> rebuilds the
/// bucket pages from the layout like any other page, before native decoding puts the buckets back; this check runs
/// afterwards, on what was actually restored. A cell that fails is protected with its tags and buckets left as they are.
/// </summary>
internal static class FluidCellRestore
{
    /// <summary>The load audit check: why a fluid cell or housing fails; null when it checks out or is another item.</summary>
    internal static string? Audit(GameItem cell) =>
        ReferenceEquals(CellFamily.Of(cell.identifier), CellFamily.Fluids) ? Check(cell)?.ToString() : null;

    /// <summary>Gets why the cell fails its check, or null when it checks out.</summary>
    internal static FluidAuditFailure? Check(GameItem cell) => Read(cell, CellUpgradeInventory.Read(cell), out _, out _, out _);

    internal static FluidAuditFailure? Read(GameItem cell, IUpgradeInventory modules,
        out FluidPartitionConfig? partition, out int filled, out long volume)
    {
        partition = null;
        filled = 0;
        volume = 0;
        if (!FluidCellTags.IsFluid(cell) || !CellTags.TryReadLayout(cell, out var layout))
            return FluidAuditFailure.UnknownSchema;
        // A housing keeps no partition of its own tier; reading it with the largest slot count only proves it parses.
        var ruleSlots = CellFamily.Fluids.TierOfCell(cell.identifier) is { } tier
            ? CellTypeLimit.Calculate(tier, modules, CellFamily.Fluids.KeyType).PartitionRuleLimit
            : StorageTier.All.Max(each => FluidCellUsage.Of(each).RuleSlots);
        var schema = FluidCellTags.ReadSchema(cell);
        if (schema is not { } version || !FluidCellSchema.IsReadable(version)) return FluidAuditFailure.UnknownSchema;
        if (!FluidCellTags.TryReadPartition(cell, ruleSlots, out partition)) return FluidAuditFailure.PartitionUnreadable;
        if (!FluidCellTags.TryReadBindings(cell, out var binding)) return FluidAuditFailure.BindingsUnreadable;
        var pages = FluidBucketPort.ReadFacts(cell, layout!);
        var failure = FluidCellAudit.Check(schema, partition, binding, pages);
        if (failure != null) return failure;
        foreach (var slotPages in binding!.SlotPages.Values)
        {
            var amount = slotPages.Aggregate(0L, (sum, page) => checked(sum + pages[page].Volume));
            if (amount == 0) continue;
            filled++;
            volume = checked(volume + amount);
        }

        return null;
    }
}
