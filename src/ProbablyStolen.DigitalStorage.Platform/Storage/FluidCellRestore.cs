using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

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
    internal static FluidAuditFailure? Check(GameItem cell)
    {
        if (!FluidCellTags.IsFluid(cell) || !CellTags.TryReadLayout(cell, out var layout))
            return FluidAuditFailure.UnknownSchema;
        // A housing keeps no partition of its own tier; reading it with the largest slot count only proves it parses.
        var ruleSlots = CellFamily.Fluids.TierOfCell(cell.identifier) is { } tier
            ? FluidCellUsage.Of(tier).RuleSlots
            : StorageTier.All.Max(each => FluidCellUsage.Of(each).RuleSlots);
        var partition = FluidCellTags.TryReadPartition(cell, ruleSlots, out var config) ? config : null;
        var binding = FluidCellTags.TryReadBindings(cell, out var read) ? read : null;
        return FluidCellAudit.Check(FluidCellTags.ReadSchema(cell), partition, binding,
            FluidBucketPort.ReadFacts(cell, layout!));
    }
}
