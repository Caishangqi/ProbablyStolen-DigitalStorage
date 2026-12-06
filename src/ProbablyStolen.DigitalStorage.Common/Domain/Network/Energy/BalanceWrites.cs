using System;
using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Network.Energy;

/// <summary>The saved balances no longer match what was written or restored; the energy of the network is unknown.</summary>
public sealed class EnergyLedgerException : InvalidOperationException
{
    internal EnergyLedgerException(string message) : base(message)
    {
    }
}

/// <summary>Writes several machine balances as one change.</summary>
internal static class BalanceWrites
{
    /// <summary>
    /// Applies every write in order. When one is refused the applied ones are restored and false is returned; if a
    /// restore is refused too, the balances are in an unknown state and <see cref="EnergyLedgerException"/> is thrown.
    /// </summary>
    internal static bool TryApply(IReadOnlyList<(EnergyBalance Balance, long Amount)> writes)
    {
        var previous = new long[writes.Count];
        for (var index = 0; index < writes.Count; index++)
        {
            previous[index] = writes[index].Balance.Amount;
            if (writes[index].Balance.TryWrite(writes[index].Amount)) continue;
            for (var undo = index - 1; undo >= 0; undo--)
            {
                if (!writes[undo].Balance.TryWrite(previous[undo]))
                    throw new EnergyLedgerException("A balance could not be restored after a refused write.");
            }

            return false;
        }

        return true;
    }
}

/// <summary>Converts public energy amounts into whole kJ.</summary>
internal static class EnergyAmounts
{
    /// <summary>Gets the whole kJ a request can move; fractions and invalid amounts move nothing.</summary>
    internal static long Request(double amount) =>
        double.IsNaN(amount) || amount <= 0 ? 0 : amount >= long.MaxValue ? long.MaxValue : (long)Math.Floor(amount);
}
