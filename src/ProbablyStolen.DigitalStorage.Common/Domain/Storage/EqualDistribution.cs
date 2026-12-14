using System;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage;

internal static class EqualDistribution
{
    internal static long Quota(ICellCapacityPolicy policy, StorageTier tier, int shares, int effectiveTypes)
    {
        var bytes = Math.Max(0, tier.GetBytes() - policy.TypeBytes(tier, shares, effectiveTypes));
        return checked((bytes * policy.AmountPerByte + shares - 1) / shares);
    }
}
