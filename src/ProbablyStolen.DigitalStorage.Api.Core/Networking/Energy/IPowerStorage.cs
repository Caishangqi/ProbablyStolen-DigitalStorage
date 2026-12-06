using ProbablyStolen.DigitalStorage.Api.Config;

namespace ProbablyStolen.DigitalStorage.Api.Networking.Energy;

/// <summary>A balance on the network that energy can be stored in and taken from.</summary>
/// <remarks>Amounts are in <see cref="PowerUnit.Native"/>. Call on the game thread.</remarks>
public interface IPowerStorage : IEnergySource, IGridNodeService
{
    /// <summary>Stores up to <paramref name="amount"/> and returns the part that did not fit.</summary>
    double InjectPower(double amount, Actionable mode);

    /// <summary>Gets the capacity.</summary>
    double GetMaxPower();

    /// <summary>Gets the stored amount. It can exceed the capacity after the capacity drops; such a balance only drains.</summary>
    double GetCurrentPower();

    /// <summary>Gets whether the balance counts toward the network's stored and maximum power.</summary>
    bool IsPublicPowerStorage();

    /// <summary>Gets the directions energy may flow.</summary>
    AccessRestriction GetPowerFlow();

    /// <summary>Gets the order among storages: higher priority is drained first and filled last.</summary>
    int GetPriority();
}
