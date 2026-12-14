using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Upgrades;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage;

/// <summary>One localized lore line: a text key and its arguments.</summary>
public readonly struct LoreLine
{
    /// <summary>Creates a line.</summary>
    public LoreLine(string key, params object[] arguments)
    {
        Key = key ?? throw new ArgumentNullException(nameof(key));
        Arguments = arguments ?? Array.Empty<object>();
    }

    /// <summary>Gets the text key.</summary>
    public string Key { get; }

    /// <summary>Gets the arguments.</summary>
    public object[] Arguments { get; }

    /// <inheritdoc />
    public override string ToString() => Key + "(" + string.Join(",", Arguments) + ")";
}

/// <summary>What a cell's lore shows.</summary>
public sealed class CellStatusSnapshot
{
    /// <summary>Gets or sets the recorded schema.</summary>
    public int? Schema { get; set; }

    /// <summary>Gets or sets the session state.</summary>
    public CellHealthState Health { get; set; } = CellHealthState.Available;

    /// <summary>Gets or sets the cell's tier.</summary>
    public StorageTier? Tier { get; set; }

    /// <summary>Gets the status of the usage read.</summary>
    public enum ReadStatus
    {
        /// <summary>The read is scheduled.</summary>
        Pending,
        /// <summary>The usage is verified.</summary>
        Ready,
        /// <summary>The usage could not be verified.</summary>
        Unavailable
    }

    /// <summary>Gets or sets whether the usage is ready.</summary>
    public ReadStatus Status { get; set; }

    /// <summary>Gets or sets the medium.</summary>
    public KeyType Medium { get; set; } = KeyType.Items();

    /// <summary>Gets or sets the verified number of stored types.</summary>
    public int StoredTypes { get; set; }

    /// <summary>Gets or sets the verified area units or microlitres.</summary>
    public long StoredAmount { get; set; }

    /// <summary>Gets or sets the verified fluid partition.</summary>
    public FluidPartitionConfig? FluidPartition { get; set; }

    /// <summary>Gets or sets the cell's partition configuration.</summary>
    public CellPartition? Partition { get; set; }

    /// <summary>Gets or sets the cell's installed modules.</summary>
    public IUpgradeInventory Upgrades { get; set; } = UpgradeInventory.Empty;

    /// <summary>Gets or sets the module bay expansion stage.</summary>
    public int ExpansionStage { get; set; }
}

/// <summary>
/// Builds cell lore in a fixed order: bytes, types, partition, storage format, then any status line.
/// Upgrade guidance appears in the lore instead of a dialog.
/// </summary>
public static class CellLore
{
    /// <summary>Gets the lore lines.</summary>
    public static IReadOnlyList<LoreLine> Lines(CellStatusSnapshot input)
    {
        if (input == null) throw new ArgumentNullException(nameof(input));
        if (input.Status == CellStatusSnapshot.ReadStatus.Pending) return new[] { new LoreLine("cell_storage_pending") };
        var lines = new List<LoreLine>();
        var fluid = input.Medium == KeyType.Fluids();
        var supportedSchema = fluid ? FluidCellSchema.Current : CellSchema.Current;
        if (input.Tier is { } tier && input.Status == CellStatusSnapshot.ReadStatus.Ready)
        {
            var limits = CellTypeLimit.Calculate(tier, input.Upgrades, input.Medium);
            var bytes = fluid ? FluidCellUsage.Of(tier).UsedBytes(input.StoredTypes, input.StoredAmount, limits.StorageTypeLimit)
                : CellView.UsedBytes(input.StoredTypes, input.StoredAmount, tier.GetTypeBudget(), limits.StorageTypeLimit);
            lines.Add(new LoreLine("cell_storage_bytes", bytes, tier.GetBytes()));
            lines.Add(new LoreLine(fluid ? "cell_storage_fluid_types" : "cell_storage_types", input.StoredTypes, limits.StorageTypeLimit));
            if (input.FluidPartition is { } fluidPartition)
                lines.Add(new LoreLine("cell_storage_fluid_rules", fluidPartition.Slots.Count, limits.PartitionRuleLimit));
            else if (input.Partition is { } partition)
                lines.Add(partition.IsValid ? new LoreLine(PartitionKey(partition), partition.RuleCount, limits.PartitionRuleLimit)
                    : new LoreLine("cell_storage_partition_invalid"));
            var typeModules = input.Upgrades.GetInstalledUpgrades(CellModuleKind.TypeLimit);
            if (typeModules > 0) lines.Add(new LoreLine("cell_storage_type_modules", typeModules));
            if (input.Upgrades.IsInstalled(CellModuleKind.EqualDistribution))
                lines.Add(new LoreLine("cell_storage_equal_distribution"));
            if (input.ExpansionStage > 0)
                lines.Add(new LoreLine("cell_storage_expansion", input.ExpansionStage, ModuleBayExpansion.MaxStage(tier)));
        }

        lines.Add(input.Schema is > 0 and { } schema
            ? new LoreLine("cell_storage_schema", schema, supportedSchema)
            : new LoreLine("cell_storage_schema_unknown", supportedSchema));
        if (StatusLine(input, fluid, supportedSchema) is { } status) lines.Add(status);
        else if (input.Status != CellStatusSnapshot.ReadStatus.Ready)
            lines.Add(new LoreLine("cell_storage_unavailable"));
        return lines;
    }

    private static string PartitionKey(CellPartition partition) =>
        partition.Mode == PartitionMode.Blacklist ? "cell_storage_partition_exclude" : "cell_storage_partition_include";

    private static LoreLine? StatusLine(CellStatusSnapshot input, bool fluid, int supportedSchema)
    {
        var health = input.Health;
        switch (health.Status)
        {
            case CellHealthStatus.Protected:
                return new LoreLine(input.Medium == KeyType.Fluids() ? "cell_storage_unavailable" : "cell_storage_page_protected");
            case CellHealthStatus.CompactionBlocked:
                return new LoreLine("cell_storage_compaction_blocked");
            case CellHealthStatus.Locked:
                return !fluid && input.Schema is { } schema && CellSchema.UpgradePath.TryGetValue(schema, out var version)
                    ? new LoreLine("cell_storage_locked", version)
                    : new LoreLine("cell_storage_unavailable");
            case CellHealthStatus.Unavailable:
                return health.Reason switch
                {
                    CellUnavailableReason.SchemaTooNew when input.Schema > supportedSchema =>
                        new LoreLine("cell_storage_schema_too_new", supportedSchema),
                    CellUnavailableReason.SchemaTooNew => new LoreLine("cell_storage_layout_too_new"),
                    CellUnavailableReason.RestoreFailed or CellUnavailableReason.InvalidLayout =>
                        new LoreLine("cell_storage_restore_failed"),
                    CellUnavailableReason.RollbackFailed => new LoreLine("cell_storage_rollback_failed"),
                    CellUnavailableReason.InvalidTypeLimit => new LoreLine("cell_storage_type_limit_invalid"),
                    _ => new LoreLine("cell_storage_unavailable")
                };
            default:
                return null;
        }
    }
}
