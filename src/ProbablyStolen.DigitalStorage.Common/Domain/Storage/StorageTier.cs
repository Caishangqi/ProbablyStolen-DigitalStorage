using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage;

/// <summary>A supported storage cell tier and its exact native identities.</summary>
public sealed class StorageTier
{
    private static readonly ReadOnlyCollection<StorageTier> Tiers = Array.AsReadOnly(new[]
    {
        new StorageTier("1k", 1, 100, 50),
        new StorageTier("4k", 4, 200, 25),
        new StorageTier("16k", 16, 400, 15),
        new StorageTier("64k", 64, 800, 8),
        new StorageTier("256k", 256, 1600, 2)
    });

    private StorageTier(string name, int multiplier, int componentValue, int merchantWeight)
    {
        Name = name;
        Multiplier = multiplier;
        ComponentValue = componentValue;
        MerchantWeight = merchantWeight;
        ComponentId = "digital_storage.cell_component_" + name;
        CellId = "digital_storage.item_storage_cell_" + name;
    }

    /// <summary>Gets the immutable ordered catalog.</summary>
    public static IReadOnlyList<StorageTier> All => Tiers;
    /// <summary>Selects a merchant tier from an inclusive 1..100 draw.</summary>
    public static StorageTier FromMerchantRoll(int roll)
    {
        if (roll < 1 || roll > 100) throw new ArgumentOutOfRangeException(nameof(roll));
        foreach (var tier in Tiers)
        {
            roll -= tier.MerchantWeight;
            if (roll <= 0) return tier;
        }
        throw new InvalidOperationException("Merchant tier weights must total 100.");
    }
    /// <summary>Selects a merchant tier using only tiers up to <paramref name="maximumMultiplier"/>.</summary>
    internal static StorageTier FromMerchantRoll(int roll, int maximumMultiplier)
    {
        var totalWeight = 0;
        foreach (var tier in Tiers)
            if (tier.Multiplier <= maximumMultiplier) totalWeight += tier.MerchantWeight;
        if (roll < 1 || roll > totalWeight) throw new ArgumentOutOfRangeException(nameof(roll));
        foreach (var tier in Tiers)
        {
            if (tier.Multiplier > maximumMultiplier) continue;
            roll -= tier.MerchantWeight;
            if (roll <= 0) return tier;
        }

        throw new InvalidOperationException("Eligible merchant tier weights must be positive.");
    }

    /// <summary>Gets the tier suffix.</summary>
    public string Name { get; }
    /// <summary>Gets the multiplier applied to 1k capacity.</summary>
    public int Multiplier { get; }
    /// <summary>Gets the component base value.</summary>
    public int ComponentValue { get; }
    /// <summary>Gets the merchant selection weight.</summary>
    public int MerchantWeight { get; }
    /// <summary>Gets the exact component identity.</summary>
    public string ComponentId { get; }
    /// <summary>Gets the exact assembled cell identity.</summary>
    public string CellId { get; }

    /// <summary>Finds a tier by exact component identity, or null.</summary>
    public static StorageTier? FromComponentId(string? id)
    {
        foreach (var tier in Tiers)
            if (string.Equals(tier.ComponentId, id, StringComparison.Ordinal)) return tier;
        return null;
    }

    /// <summary>Finds a tier by exact cell identity, or null.</summary>
    public static StorageTier? FromCellId(string? id)
    {
        foreach (var tier in Tiers)
            if (string.Equals(tier.CellId, id, StringComparison.Ordinal)) return tier;
        return null;
    }

    /// <summary>Gets the byte capacity: 1024 per multiplier step.</summary>
    public long GetBytes() => 1024L * Multiplier;

    /// <summary>Gets the bytes each stored type costs at the base type limit.</summary>
    public long GetBytesPerType() => GetTypeBudget() / GetTotalTypes();

    /// <summary>
    /// Gets the bytes all types together cost when the cell holds as many types as its effective limit: half the
    /// capacity. Each stored type costs <c>budget / limit</c>, so raising the limit spreads the same budget thinner.
    /// </summary>
    public long GetTypeBudget() => GetBytes() / 2;

    /// <summary>Gets the base type limit before extensions.</summary>
    public int GetTotalTypes() => checked((int)(GetBytes() / 4));
}
