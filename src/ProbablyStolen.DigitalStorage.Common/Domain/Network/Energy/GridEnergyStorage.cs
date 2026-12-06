using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Energy;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Network.Energy;

/// <summary>
/// A pool of balances that counts as one storage: a controller's own buffer, or the battery in its slot. Energy fills
/// and drains the balances in their stable network order.
/// </summary>
internal sealed class GridEnergyStorage : IPowerStorage
{
    private readonly IReadOnlyList<EnergyBalance> _balances;
    private readonly int _priority;

    internal GridEnergyStorage(IReadOnlyList<EnergyBalance> balances, int priority)
    {
        _balances = balances ?? throw new ArgumentNullException(nameof(balances));
        _priority = priority;
    }

    /// <summary>Gets whether every balance in the pool was read.</summary>
    public bool IsReadable => _balances.All(balance => balance.IsReadable);

    internal long Stored => _balances.Sum(balance => balance.Available);

    internal long Capacity => _balances.Sum(balance => balance.Capacity);

    internal long Room => IsReadable ? _balances.Sum(balance => balance.Room) : 0;

    /// <inheritdoc />
    public double ExtractPower(double amount, Actionable mode, PowerMultiplier multiplier)
    {
        if (multiplier == null) throw new ArgumentNullException(nameof(multiplier));
        var writes = new List<(EnergyBalance, long)>();
        var taken = PlanDrain(EnergyAmounts.Request(multiplier.Multiply(amount)), writes);
        if (mode == Actionable.Modulate && !BalanceWrites.TryApply(writes)) return 0;
        return multiplier.Divide(taken);
    }

    /// <inheritdoc />
    public double InjectPower(double amount, Actionable mode)
    {
        var writes = new List<(EnergyBalance, long)>();
        var stored = PlanFill(EnergyAmounts.Request(amount), writes);
        if (mode == Actionable.Modulate && !BalanceWrites.TryApply(writes)) return amount;
        return amount - stored;
    }

    /// <inheritdoc />
    public double GetMaxPower() => Capacity;

    /// <inheritdoc />
    public double GetCurrentPower() => Stored;

    /// <inheritdoc />
    public bool IsPublicPowerStorage() => true;

    /// <inheritdoc />
    public AccessRestriction GetPowerFlow() => IsReadable ? AccessRestriction.ReadWrite : AccessRestriction.NoAccess;

    /// <inheritdoc />
    public int GetPriority() => _priority;

    /// <summary>Adds the writes that take up to <paramref name="amount"/> and returns the planned amount.</summary>
    internal long PlanDrain(long amount, List<(EnergyBalance Balance, long Amount)> writes)
    {
        if (!IsReadable) return 0;
        var remaining = amount;
        foreach (var balance in _balances)
        {
            if (remaining == 0) break;
            var take = Math.Min(remaining, balance.Available);
            if (take == 0) continue;
            writes.Add((balance, balance.Amount - take));
            remaining -= take;
        }

        return amount - remaining;
    }

    /// <summary>Adds the writes that store up to <paramref name="amount"/> and returns the planned amount.</summary>
    internal long PlanFill(long amount, List<(EnergyBalance Balance, long Amount)> writes)
    {
        if (!IsReadable) return 0;
        var remaining = amount;
        foreach (var balance in _balances)
        {
            if (remaining == 0) break;
            var put = Math.Min(remaining, balance.Room);
            if (put == 0) continue;
            writes.Add((balance, balance.Amount + put));
            remaining -= put;
        }

        return amount - remaining;
    }
}
