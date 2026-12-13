using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage;

/// <summary>The fixed specification of a storage cell kind: what it holds and how its bytes are spent.</summary>
public interface IBasicCellItem
{
    /// <summary>Gets the key type the cell holds.</summary>
    KeyType GetKeyType();

    /// <summary>Gets the tier the cell was assembled from.</summary>
    StorageTier GetTier();

    /// <summary>Gets the byte capacity.</summary>
    long GetBytes();

    /// <summary>Gets the bytes each stored type costs.</summary>
    long GetBytesPerType();

    /// <summary>Gets the number of types the cell can hold.</summary>
    int GetTotalTypes();
}
