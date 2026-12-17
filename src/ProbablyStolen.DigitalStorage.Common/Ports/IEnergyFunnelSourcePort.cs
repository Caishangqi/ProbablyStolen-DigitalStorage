namespace ProbablyStolen.DigitalStorage.Common.Ports;

/// <summary>
/// A controller slot source that holds no charge of its own, such as a wireless receiver or a Hypertech battery, and feeds the buffer; read and
/// changed on the game thread.
/// </summary>
public interface IEnergyFunnelSourcePort
{
    /// <summary>Takes up to <paramref name="maximum"/> and returns the amount actually taken.</summary>
    long Take(long maximum);

    /// <summary>Puts back an amount taken in the same call; false when the source cannot take it back.</summary>
    bool TryReturn(long amount);
}
