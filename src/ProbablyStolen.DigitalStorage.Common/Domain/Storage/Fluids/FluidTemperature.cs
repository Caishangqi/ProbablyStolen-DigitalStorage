namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;

/// <summary>
/// Mixes temperatures the way the game does when liquid is poured: weighted by volume. The game applies its formula
/// per poured liquid while the receiver grows, which adds up to the same single weighted average.
/// </summary>
public static class FluidTemperature
{
    /// <summary>Gets the temperature after <paramref name="incomingVolume"/> at <paramref name="incomingTemperature"/> joins the receiver.</summary>
    /// <returns>The weighted temperature; 0 when both volumes are zero, as in the game.</returns>
    public static double Mix(long receiverVolume, double receiverTemperature, long incomingVolume, double incomingTemperature)
    {
        var total = (double)receiverVolume + incomingVolume;
        if (total == 0) return 0.0;
        return (receiverVolume * receiverTemperature + incomingVolume * incomingTemperature) / total;
    }

    /// <summary>Gets the receiver's temperature after <paramref name="incoming"/> was poured into <paramref name="receiver"/>.</summary>
    public static double Mix(FluidMixture receiver, FluidMixture incoming) =>
        incoming.IsEmpty ? receiver.TemperatureC : Mix(receiver.Total, receiver.TemperatureC, incoming.Total, incoming.TemperatureC);
}
