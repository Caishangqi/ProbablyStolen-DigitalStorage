using System;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Energy;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Network.Energy;

/// <summary>
/// Takes energy from outside the network and stores it in the network. It holds nothing itself and is not counted
/// as network storage.
/// </summary>
public sealed class ExternalPowerSink : IExternalPowerSink
{
    private readonly Func<IEnergyService?> _network;

    /// <param name="network">Reads the energy of the network the sink belongs to, or null when it has none.</param>
    public ExternalPowerSink(Func<IEnergyService?> network)
    {
        _network = network ?? throw new ArgumentNullException(nameof(network));
    }

    /// <inheritdoc />
    public double InjectExternalPower(PowerUnit unit, double amount, Actionable mode)
    {
        if (unit == null) throw new ArgumentNullException(nameof(unit));
        var native = unit.ConvertTo(PowerUnit.Native, amount);
        return PowerUnit.Native.ConvertTo(unit, InjectPower(native, mode));
    }

    /// <inheritdoc />
    public double GetExternalPowerDemand(PowerUnit unit, double maxPowerRequired)
    {
        if (unit == null) throw new ArgumentNullException(nameof(unit));
        var native = unit.ConvertTo(PowerUnit.Native, maxPowerRequired);
        return PowerUnit.Native.ConvertTo(unit, _network()?.GetEnergyDemand(native) ?? 0);
    }

    /// <inheritdoc />
    public double InjectPower(double amount, Actionable mode) => _network() is { } network ? network.InjectPower(amount, mode) : amount;

    /// <inheritdoc />
    public double ExtractPower(double amount, Actionable mode, PowerMultiplier multiplier) => 0;

    /// <inheritdoc />
    public double GetMaxPower() => 0;

    /// <inheritdoc />
    public double GetCurrentPower() => 0;

    /// <inheritdoc />
    public bool IsPublicPowerStorage() => false;

    /// <inheritdoc />
    public AccessRestriction GetPowerFlow() => AccessRestriction.Write;

    /// <inheritdoc />
    public int GetPriority() => 0;
}
