namespace ProbablyStolen.DigitalStorage.Api.Networking.Energy;

/// <summary>The stored-energy levels one watcher node is told about when the network's stored energy passes them.</summary>
public interface IEnergyWatcher
{
    /// <summary>Watches <paramref name="amount"/>; false when it is already watched.</summary>
    bool Add(double amount);

    /// <summary>Stops watching <paramref name="amount"/>; false when it was not watched.</summary>
    bool Remove(double amount);

    /// <summary>Stops watching every level.</summary>
    void Reset();
}
