using System;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// Reads and writes the tags that make a cell a fluid cell: the content marker, the fluid format version, the
/// partition and the slot-to-bucket bindings. The page layout stays in <see cref="CellTags"/>. Like those tags they are
/// part of the native <c>itemState</c> and saved with the cell. Values that cannot be read are reported, never
/// rewritten, so a damaged cell becomes unavailable instead of empty.
/// </summary>
internal static class FluidCellTags
{
    internal const string ContentTag = "digital_storage.content";
    internal const string SchemaTag = "digital_storage.fluid_schema";
    internal const string PartitionTag = "digital_storage.fluid_partition.records";
    // Written up to 1.4.7. It is read until the cell has the tag above and never changed.
    internal const string PreviousPartitionTag = "digital_storage.fluid_partition";
    internal const string BindingsTag = "digital_storage.fluid_bindings";

    /// <summary>Gets whether the item carries the fluid content marker.</summary>
    internal static bool IsFluid(GameItem cell) =>
        cell.IsTag(ContentTag) && cell.GetTagReadonly(ContentTag).GetString() == FluidCellSchema.ContentValue;

    /// <summary>Gets the fluid format version, or null when the tag is missing.</summary>
    internal static int? ReadSchema(GameItem cell) =>
        cell.IsTag(SchemaTag) ? cell.GetTagReadonly(SchemaTag).GetInt() : null;

    /// <summary>
    /// Marks a new fluid cell or housing with the current format, no partition and no buckets. Loading replaces the
    /// factory's item state with the saved one, so saved cells keep their own values.
    /// </summary>
    internal static void WriteNew(GameItem cell)
    {
        cell.ModifyTag(ContentTag, state => state.Enable().SetString(FluidCellSchema.ContentValue));
        cell.ModifyTag(SchemaTag, state => state.Enable().SetInt(FluidCellSchema.Current));
        TryWriteBindings(cell, FluidBucketBinding.None);
    }

    /// <summary>
    /// Reads the partition for a cell with <paramref name="capacity"/> rule slots. A missing tag is an empty partition;
    /// text without any readable record gives false. When saved lines were lost, slots that still own buckets are
    /// included as unreadable, so their liquid can be taken out.
    /// </summary>
    internal static bool TryReadPartition(GameItem cell, int capacity, out FluidPartitionConfig? config)
    {
        if (PartitionText(cell) is not { } text)
        {
            config = FluidPartitionConfig.Empty(capacity);
            return true;
        }

        if (!FluidPartitionCodec.TryParse(text, capacity, out config)) return false;
        if (TryReadBindings(cell, out var binding)) config = config!.WithBoundSlots(binding!.SlotPages.Keys);
        return true;
    }

    internal static string? PartitionText(GameItem cell) =>
        cell.IsTag(PartitionTag) ? cell.GetTagReadonly(PartitionTag).GetString()
        : cell.IsTag(PreviousPartitionTag) ? cell.GetTagReadonly(PreviousPartitionTag).GetString() : null;

    internal static bool TryWritePartition(GameItem cell, FluidPartitionConfig config)
    {
        if (config == null) throw new ArgumentNullException(nameof(config));
        if (!FluidPartitionCodec.TryFormat(config, out var text)) return false;
        cell.ModifyTag(PartitionTag, state => state.Enable().SetString(text!));
        return cell.IsTag(PartitionTag) && cell.GetTagReadonly(PartitionTag).GetString() == text;
    }

    /// <summary>Gets whether the cell has a partition tag with at least one rule slot, readable or not.</summary>
    internal static bool HasPartition(GameItem cell) =>
        PartitionText(cell) is { } text &&
        !(FluidPartitionCodec.TryParse(text, int.MaxValue, out var config) &&
          config is { IsEmpty: true, HasLostLines: false });

    /// <summary>Reads the bucket bindings; a missing or malformed tag gives false.</summary>
    internal static bool TryReadBindings(GameItem cell, out FluidBucketBinding? binding)
    {
        binding = null;
        return cell.IsTag(BindingsTag) && FluidBucketBinding.TryParse(cell.GetTagReadonly(BindingsTag).GetString(), out binding);
    }

    internal static bool TryWriteBindings(GameItem cell, FluidBucketBinding binding)
    {
        if (binding == null) throw new ArgumentNullException(nameof(binding));
        if (!binding.TryFormat(out var text)) return false;
        cell.ModifyTag(BindingsTag, state => state.Enable().SetString(text!));
        return TryReadBindings(cell, out var read) && binding.Equals(read);
    }
}
