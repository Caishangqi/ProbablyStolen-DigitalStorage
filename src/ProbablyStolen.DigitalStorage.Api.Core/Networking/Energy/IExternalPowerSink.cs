using ProbablyStolen.DigitalStorage.Api.Config;

namespace ProbablyStolen.DigitalStorage.Api.Networking.Energy;

/// <summary>A storage that takes energy from outside the network in a given unit and passes it on to the network.</summary>
/// <remarks>Call on the game thread. Units other than <see cref="PowerUnit.Native"/> are refused, not converted.</remarks>
public interface IExternalPowerSink : IPowerStorage
{
    /// <summary>Takes up to <paramref name="amount"/> of <paramref name="unit"/> and returns the part not taken, in the same unit.</summary>
    double InjectExternalPower(PowerUnit unit, double amount, Actionable mode);

    /// <summary>Gets how much of <paramref name="unit"/> would be taken, at most <paramref name="maxPowerRequired"/>.</summary>
    double GetExternalPowerDemand(PowerUnit unit, double maxPowerRequired);
}
