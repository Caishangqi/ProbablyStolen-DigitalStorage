namespace ProbablyStolen.DigitalStorage.Api.Networking.Energy;

/// <summary>A network machine told when the stored energy passes the levels it watches.</summary>
public interface IEnergyWatcherNode : IGridNodeService
{
    /// <summary>Gives the node the watcher of the network it joined; the previous watcher no longer reports.</summary>
    void UpdateWatcher(IEnergyWatcher watcher);

    /// <summary>Called once per check in which the stored energy passed at least one watched level.</summary>
    void OnThresholdPass(IEnergyService energy);
}
