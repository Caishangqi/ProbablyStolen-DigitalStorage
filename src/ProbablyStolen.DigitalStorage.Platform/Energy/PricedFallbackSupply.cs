using System;
using ProbablyStolen.DigitalStorage.Common.Ports;

namespace ProbablyStolen.DigitalStorage.Platform.Energy;

/// <summary>
/// A Current Converter in the night pass. The game charges the price it set before the night and the converter then
/// supplies without further cost, so it only covers what was priced; a larger shortfall stays unpaid.
/// </summary>
internal sealed class PricedFallbackSupply : IFallbackSupplyPort
{
    private readonly IFallbackSupplyPort _converter;
    private readonly Func<long> _remaining;
    private readonly Action<long> _spent;

    /// <param name="converter">The converter's own supply.</param>
    /// <param name="remaining">Reads the priced amount not yet supplied this night.</param>
    /// <param name="spent">Records an amount supplied.</param>
    internal PricedFallbackSupply(IFallbackSupplyPort converter, Func<long> remaining, Action<long> spent)
    {
        _converter = converter ?? throw new ArgumentNullException(nameof(converter));
        _remaining = remaining ?? throw new ArgumentNullException(nameof(remaining));
        _spent = spent ?? throw new ArgumentNullException(nameof(spent));
    }

    public bool CanSupply(long amount) => amount <= _remaining() && _converter.CanSupply(amount);

    public bool TrySupply(long amount)
    {
        if (amount > _remaining() || !_converter.TrySupply(amount)) return false;
        _spent(amount);
        return true;
    }
}
