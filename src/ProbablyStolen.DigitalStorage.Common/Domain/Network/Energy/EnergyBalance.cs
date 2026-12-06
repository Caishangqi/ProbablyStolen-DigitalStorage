using System;
using ProbablyStolen.DigitalStorage.Common.Ports;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Network.Energy;

/// <summary>
/// One machine's saved balance with its capacity, read once when the network's energy is looked up. A balance above
/// the capacity, left after the capacity dropped, is kept and only drains.
/// </summary>
internal sealed class EnergyBalance
{
    private readonly IEnergyBalancePort _port;

    internal EnergyBalance(IEnergyBalancePort port, long capacity)
    {
        _port = port ?? throw new ArgumentNullException(nameof(port));
        if (capacity < 0) throw new ArgumentOutOfRangeException(nameof(capacity));
        Capacity = capacity;
        IsReadable = port.TryRead(out var amount) && amount >= 0;
        Amount = IsReadable ? amount : 0;
    }

    /// <summary>Gets whether the balance was read; an unreadable balance is neither filled nor drained.</summary>
    internal bool IsReadable { get; }

    internal long Capacity { get; }

    internal long Amount { get; private set; }

    /// <summary>Gets how much more fits.</summary>
    internal long Room => IsReadable ? Math.Max(0, Capacity - Amount) : 0;

    /// <summary>Gets how much can be taken.</summary>
    internal long Available => IsReadable ? Amount : 0;

    /// <summary>Writes <paramref name="replacement"/> if the saved balance is still the one read.</summary>
    internal bool TryWrite(long replacement)
    {
        if (!IsReadable || replacement < 0) return false;
        if (replacement == Amount) return true;
        if (!_port.TryWrite(Amount, replacement)) return false;
        Amount = replacement;
        return true;
    }
}
