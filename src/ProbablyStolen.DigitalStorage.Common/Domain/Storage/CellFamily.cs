using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage;

/// <summary>
/// A kind of storage cell: the housing it is built from and the cell each tier assembles into. The storage components
/// are shared, so the housing alone decides what a component becomes.
/// </summary>
public sealed class CellFamily
{
    /// <summary>Item cells.</summary>
    public static readonly CellFamily Items = new("digital_storage.item_cell_housing", KeyType.Items(), tier => tier.CellId);

    /// <summary>Fluid cells.</summary>
    public static readonly CellFamily Fluids = new(FluidCellUsage.HousingId, KeyType.Fluids(),
        tier => FluidCellUsage.Of(tier).CellId);

    private static readonly ReadOnlyCollection<CellFamily> Families = Array.AsReadOnly(new[] { Items, Fluids });

    private readonly Func<StorageTier, string> _cellId;

    private CellFamily(string housingId, KeyType keyType, Func<StorageTier, string> cellId)
    {
        HousingId = housingId;
        KeyType = keyType;
        _cellId = cellId;
    }

    /// <summary>Gets every family.</summary>
    public static IReadOnlyList<CellFamily> All => Families;

    /// <summary>Gets the native identity of the empty housing.</summary>
    public string HousingId { get; }

    /// <summary>Gets the kind of key the family's cells store.</summary>
    public KeyType KeyType { get; }

    /// <summary>Gets the native identity of the cell <paramref name="tier"/> assembles into.</summary>
    public string CellId(StorageTier tier) => _cellId(tier ?? throw new ArgumentNullException(nameof(tier)));

    /// <summary>Gets the tier of an assembled cell of this family, or null.</summary>
    public StorageTier? TierOfCell(string? identifier)
    {
        foreach (var tier in StorageTier.All)
            if (string.Equals(CellId(tier), identifier, StringComparison.Ordinal)) return tier;
        return null;
    }

    /// <summary>Finds the family whose empty housing has this identity, or null.</summary>
    public static CellFamily? OfHousing(string? identifier)
    {
        foreach (var family in Families)
            if (string.Equals(family.HousingId, identifier, StringComparison.Ordinal)) return family;
        return null;
    }

    /// <summary>Finds the family of an assembled cell, or null.</summary>
    public static CellFamily? OfCell(string? identifier)
    {
        foreach (var family in Families)
            if (family.TierOfCell(identifier) != null) return family;
        return null;
    }

    /// <summary>Finds the family of a housing or an assembled cell, or null.</summary>
    public static CellFamily? Of(string? identifier) => OfHousing(identifier) ?? OfCell(identifier);
}
