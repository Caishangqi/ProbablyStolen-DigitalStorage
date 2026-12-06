using ProbablyStolen.DigitalStorage.Api.Config;

namespace ProbablyStolen.DigitalStorage.Api.Networking.Energy;

/// <summary>Something energy can be taken from.</summary>
/// <remarks>Amounts are in <see cref="PowerUnit.Native"/>. Call on the game thread.</remarks>
public interface IEnergySource
{
    /// <summary>Takes up to <paramref name="amount"/> and returns how much was taken.</summary>
    /// <param name="amount">The requested amount before <paramref name="multiplier"/> is applied.</param>
    /// <param name="mode"><see cref="Actionable.Simulate"/> only reports the amount and changes nothing.</param>
    /// <param name="multiplier">Converts the request into the network amount.</param>
    /// <returns>The amount taken, in the caller's terms; never more than requested.</returns>
    double ExtractPower(double amount, Actionable mode, PowerMultiplier multiplier);
}

/// <summary>Shared energy sources.</summary>
public static class EnergySource
{
    /// <summary>Gets a source that never has energy.</summary>
    public static IEnergySource Empty { get; } = new EmptySource();

    private sealed class EmptySource : IEnergySource
    {
        public double ExtractPower(double amount, Actionable mode, PowerMultiplier multiplier) => 0;
    }
}
