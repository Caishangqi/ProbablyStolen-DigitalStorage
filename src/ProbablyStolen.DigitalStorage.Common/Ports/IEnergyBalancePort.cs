namespace ProbablyStolen.DigitalStorage.Common.Ports;

/// <summary>A saved energy balance, a controller buffer or a slot battery's charge, read and written on the game thread.</summary>
public interface IEnergyBalancePort
{
    /// <summary>Reads the balance; false means it cannot be read and must not be taken as empty.</summary>
    bool TryRead(out long amount);

    /// <summary>Writes <paramref name="replacement"/> if the balance still equals <paramref name="expected"/>.</summary>
    /// <returns>False when the balance changed or could not be written; nothing was written.</returns>
    bool TryWrite(long expected, long replacement);
}
