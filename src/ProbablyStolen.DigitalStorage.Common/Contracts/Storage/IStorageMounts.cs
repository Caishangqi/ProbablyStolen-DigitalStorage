namespace ProbablyStolen.DigitalStorage.Common.Contracts.Storage;

/// <summary>Receives the storage a provider contributes to its network.</summary>
public interface IStorageMounts
{
    /// <summary>The priority of storage whose host never had one set.</summary>
    const int DefaultPriority = 0;

    /// <summary>Mounts a storage at a priority; mount order breaks ties between equal priorities.</summary>
    void Mount(IRootStorage inventory, int priority);

    /// <summary>Mounts a fluid storage at a priority; mount order breaks ties between equal priorities.</summary>
    void Mount(IFluidStorage storage, int priority);
}
