using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;

namespace ProbablyStolen.DigitalStorage.Common.Ports;

/// <summary>The native page operations of one cell; Platform <c>CellPages</c> implements it.</summary>
public interface ICellPagesPort
{
    /// <summary>
    /// Appends a strip page and writes the matching layout descriptor. On failure nothing changes and the result is
    /// false.
    /// </summary>
    bool TryAppendStripPage(PageGeometry page);

    /// <summary>
    /// Moves a root, resolved through its <see cref="RootSnapshot.Origin"/>, into a strip slot of this cell with
    /// <c>ItemMove</c>, and verifies it arrived. Returns <see cref="TransferOutcome.Returned"/> or
    /// <see cref="TransferOutcome.Unowned"/> when the native move failed.
    /// </summary>
    /// <param name="root">The root to move.</param>
    /// <param name="page">The target page.</param>
    /// <param name="slot">The target slot.</param>
    /// <param name="stored">
    /// The root's type once stored, which the slot records. Callbacks of the native move can change an item, so it can
    /// differ from the type the root was offered as.
    /// </param>
    TransferStep MoveInto(RootSnapshot root, int page, int slot, out ItemKey stored);

    /// <summary>Gets this cell's strip-page roots of one type, ordered by page, row and column.</summary>
    IRootSource StoredRoots(ItemKey key);
}
