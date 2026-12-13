using ProbablyStolen.DigitalStorage.Api.Stacks;

namespace ProbablyStolen.DigitalStorage.Common.Domain.Storage;

/// <summary>
/// A storage cell mounted in a drive. Item cells also implement the root storage contract and fluid cells the fluid
/// storage contract, so the grid can read status without knowing what a cell holds.
/// </summary>
public interface IStorageCell
{
    /// <summary>Gets the current cell state.</summary>
    CellState GetStatus();

    /// <summary>Gets the kind of key this cell stores.</summary>
    KeyType GetKeyType();

    /// <summary>
    /// Writes state the cell keeps outside the native item graph. Contents live in native items and tags that are
    /// written when they change, so cells without such state do nothing.
    /// </summary>
    void Persist();
}
