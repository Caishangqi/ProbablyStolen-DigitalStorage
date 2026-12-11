namespace ProbablyStolen.DigitalStorage.Common.Contracts.Storage;

/// <summary>A machine that contributes storage to its network, each at the machine's own priority.</summary>
public interface IStorageProvider
{
    /// <summary>Mounts every storage the machine currently holds.</summary>
    void MountInventories(IStorageMounts storageMounts);
}
