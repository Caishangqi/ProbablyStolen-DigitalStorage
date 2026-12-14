using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage;

internal interface ICellCapacityPolicy
{
    int AmountPerByte { get; }
    (int StorageTypeLimit, int PartitionRuleLimit) Limits(StorageTier tier, TypeLimitBonuses bonuses);
    long TypeBytes(StorageTier tier, int types, int effectiveTypes);
}

internal sealed class ItemCellCapacityPolicy : ICellCapacityPolicy
{
    internal static readonly ItemCellCapacityPolicy Instance = new();

    public int AmountPerByte => CellView.AreaUnitsPerByte;

    public (int StorageTypeLimit, int PartitionRuleLimit) Limits(StorageTier tier, TypeLimitBonuses bonuses) =>
        (bonuses.Apply(tier.GetTotalTypes(), 10 * bonuses.Fixed), bonuses.Apply(CellTypeLimit.BasePartitionRuleLimit, bonuses.Fixed));

    public long TypeBytes(StorageTier tier, int types, int effectiveTypes) => CellView.TypeBytes(types, tier.GetTypeBudget(), effectiveTypes);
}

internal sealed class FluidCellCapacityPolicy : ICellCapacityPolicy
{
    internal static readonly FluidCellCapacityPolicy Instance = new();

    public int AmountPerByte => KeyType.Fluids().GetAmountPerByte();

    public (int StorageTypeLimit, int PartitionRuleLimit) Limits(StorageTier tier, TypeLimitBonuses bonuses)
    {
        var slots = bonuses.Apply(FluidCellUsage.Of(tier).RuleSlots, bonuses.Fixed);
        return (slots, slots);
    }

    public long TypeBytes(StorageTier tier, int types, int effectiveTypes) => checked(types * (tier.GetBytes() / 2 / effectiveTypes));
}
