using ProbablyStolen.DigitalStorage.Api.Config;

namespace ProbablyStolen.DigitalStorage.Api.Networking.Energy;

/// <summary>The energy of one network: its stored balance, its standby draw and whether it is powered.</summary>
/// <remarks>
/// Amounts are in <see cref="PowerUnit.Native"/>; power is per night cycle, so 1 kW of standby draw costs 1 kJ each
/// night. A service describes the network when it was looked up; look it up again instead of keeping it across frames.
/// Stored amounts are estimates for display; extract or inject to change balances.
/// </remarks>
public interface IEnergyService : IEnergySource
{
    /// <summary>Gets the standby draw of every machine on the network.</summary>
    double GetIdlePowerUsage();

    /// <summary>Gets the draw of channels; networks have no channels, so it is always 0.</summary>
    double GetChannelPowerUsage();

    /// <summary>Gets the energy the network paid in its last settled night.</summary>
    double GetAvgPowerUsage();

    /// <summary>Gets the energy batteries fed into the network since its last settled night.</summary>
    double GetAvgPowerInjection();

    /// <summary>Gets whether the network has exactly one controller and its standby draw is paid.</summary>
    bool IsNetworkPowered();

    /// <summary>Stores up to <paramref name="amount"/> and returns the part that did not fit.</summary>
    double InjectPower(double amount, Actionable mode);

    /// <summary>Gets the stored energy of the network.</summary>
    double GetStoredPower();

    /// <summary>Gets the capacity of the network.</summary>
    double GetMaxStoredPower();

    /// <summary>Gets how much of <paramref name="maxRequired"/> the network could still store.</summary>
    double GetEnergyDemand(double maxRequired);
}
