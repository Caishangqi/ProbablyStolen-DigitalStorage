using System;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Upgrades;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage;

/// <summary>Computes the storage and retained partition limits from one module snapshot.</summary>
public static class CellTypeLimit
{
    /// <summary>The retained base for item partition rules and tierless display.</summary>
    public const int BasePartitionRuleLimit = 128;

    /// <summary>Gets both limits, applying the summed percentage after the flat bonuses and rounding down.</summary>
    public static (int StorageTypeLimit, int PartitionRuleLimit) Calculate(StorageTier tier, IUpgradeInventory modules,
        KeyType? medium = null)
    {
        if (tier == null) throw new ArgumentNullException(nameof(tier));
        if (modules == null) throw new ArgumentNullException(nameof(modules));

        long rawAdd = 0, percent = 0;
        foreach (var module in modules.Modules)
        {
            if (module.Kind != CellModuleKind.TypeLimit || !module.IsValid) continue;
            var roll = module.Roll!;
            rawAdd = checked(rawAdd + roll.Add);
            percent = checked(percent + roll.Percent);
        }

        ICellCapacityPolicy policy = medium == KeyType.Fluids() ? FluidCellCapacityPolicy.Instance : ItemCellCapacityPolicy.Instance;
        return policy.Limits(tier, new TypeLimitBonuses(rawAdd, percent));
    }
}

internal readonly struct TypeLimitBonuses
{
    internal TypeLimitBonuses(long fixedBonus, long percent) => (Fixed, Percent) = (fixedBonus, percent);

    internal long Fixed { get; }
    private long Percent { get; }

    internal int Apply(int baseLimit, long add)
    {
        var total = checked((baseLimit + add) * (100 + Percent) / 100);
        return (int)Math.Max(1, Math.Min(total, int.MaxValue));
    }
}
