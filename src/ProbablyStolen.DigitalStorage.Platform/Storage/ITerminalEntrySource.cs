using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// Entries a cell family lists in the terminal besides stored items. The terminal read leaves the family's cells to
/// it and asks again whenever <see cref="Revision"/> moves.
/// </summary>
internal interface ITerminalEntrySource
{
    /// <summary>Gets whether the cell belongs to this source rather than to the item read.</summary>
    bool OwnsCell(GameItem cell);

    /// <summary>Gets a number that moves whenever the source's entries may have changed.</summary>
    long Revision { get; }

    /// <summary>Reads the entries of the terminal's network.</summary>
    IReadOnlyList<TerminalEntry> Read(GameItem terminal);
}
