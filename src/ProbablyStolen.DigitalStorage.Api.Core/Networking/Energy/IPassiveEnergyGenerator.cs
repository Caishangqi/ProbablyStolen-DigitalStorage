namespace ProbablyStolen.DigitalStorage.Api.Networking.Energy;

/// <summary>
/// A network machine that adds energy every cycle without fuel. Only the strongest generator of a network counts; the
/// others are suppressed.
/// </summary>
public interface IPassiveEnergyGenerator : IGridNodeService
{
    /// <summary>Gets the energy added per cycle, in <see cref="PowerUnit.Native"/>.</summary>
    double GetRate();

    /// <summary>Marks whether another generator of the network counts instead of this one.</summary>
    void SetSuppressed(bool suppressed);

    /// <summary>Gets whether another generator of the network counts instead of this one.</summary>
    bool IsSuppressed();
}
