namespace ProbablyStolen.DigitalStorage.Common.Ports;

/// <summary>
/// The controller slot item that pays the part of a night's standby draw the stored balance cannot, by the game's own
/// rules (a Current Converter, a Hypertech battery or a wireless receiver). It holds no balance of its own.
/// </summary>
public interface IFallbackSupplyPort
{
    /// <summary>Checks whether the item would pay the whole amount, without paying.</summary>
    bool CanSupply(long amount);

    /// <summary>Pays the whole amount or nothing.</summary>
    bool TrySupply(long amount);
}
