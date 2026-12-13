using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>
/// The fluid cell of one tier. Bytes follow the item cells: 1024 per tier step, half of them spread over the types.
/// A type is a rule slot whose bucket holds liquid; each byte holds 100 mL. Rule slots grow by nine per tier.
/// </summary>
public sealed class FluidCellUsage : IBasicCellItem
{
    private static readonly Dictionary<StorageTier, FluidCellUsage> ByTier = new();

    private readonly StorageTier _tier;

    private FluidCellUsage(StorageTier tier, int ruleSlots)
    {
        _tier = tier;
        RuleSlots = ruleSlots;
        CellId = "digital_storage.item_fluid_storage_cell_" + tier.Name;
    }

    static FluidCellUsage()
    {
        for (var index = 0; index < StorageTier.All.Count; index++)
        {
            var tier = StorageTier.All[index];
            ByTier[tier] = new FluidCellUsage(tier, 9 * (index + 1));
        }
    }

    /// <summary>The native identity of the empty fluid cell housing.</summary>
    public const string HousingId = "digital_storage.item_fluid_cell_housing";

    /// <summary>Gets the fluid cell of <paramref name="tier"/>.</summary>
    public static FluidCellUsage Of(StorageTier tier) =>
        ByTier.TryGetValue(tier ?? throw new ArgumentNullException(nameof(tier)), out var cell) ? cell : throw new ArgumentException("Unknown tier.", nameof(tier));

    /// <summary>Finds a fluid cell by exact native identity, or null.</summary>
    public static FluidCellUsage? FromCellId(string? id)
    {
        foreach (var cell in ByTier.Values)
            if (string.Equals(cell.CellId, id, StringComparison.Ordinal)) return cell;
        return null;
    }

    /// <summary>Gets the native identity of the assembled cell.</summary>
    public string CellId { get; }

    /// <summary>Gets the number of rule slots.</summary>
    public int RuleSlots { get; }

    /// <inheritdoc />
    public KeyType GetKeyType() => KeyType.Fluids();

    /// <inheritdoc />
    public StorageTier GetTier() => _tier;

    /// <inheritdoc />
    public long GetBytes() => _tier.GetBytes();

    /// <inheritdoc />
    public long GetBytesPerType() => GetBytes() / 2 / RuleSlots;

    /// <inheritdoc />
    public int GetTotalTypes() => RuleSlots;

    /// <summary>Gets the bytes used by <paramref name="filledSlots"/> types holding <paramref name="microlitres"/> in total.</summary>
    public long UsedBytes(int filledSlots, long microlitres)
    {
        if (filledSlots < 0 || microlitres < 0) throw new ArgumentOutOfRangeException(nameof(microlitres));
        long perByte = KeyType.Fluids().GetAmountPerByte();
        return checked(filledSlots * GetBytesPerType() + (microlitres + perByte - 1) / perByte);
    }

    /// <summary>
    /// Gets how many more microlitres the cell can take into one slot, given what it holds; a slot that is still
    /// empty first pays its type cost.
    /// </summary>
    public long FreeMicrolitres(int filledSlots, long microlitres, bool slotIsNew)
    {
        if (slotIsNew && filledSlots >= RuleSlots) return 0;
        long perByte = KeyType.Fluids().GetAmountPerByte();
        var bytesLeft = GetBytes() - UsedBytes(filledSlots + (slotIsNew ? 1 : 0), microlitres);
        if (bytesLeft < 0) return 0;
        // Bytes are charged on the cell total rounded up, so the unused part of the last byte is free too.
        var slack = microlitres % perByte == 0 ? 0 : perByte - microlitres % perByte;
        return checked(bytesLeft * perByte + slack);
    }
}
