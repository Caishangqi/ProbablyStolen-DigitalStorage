using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;

namespace ProbablyStolen.DigitalStorage.Client.Terminal.Extensions;

/// <summary>A projection whose costly part can be computed ahead of <see cref="IProjectionStage.Project"/>.</summary>
internal interface IItemScopedProjection : IProjectionStage
{
    /// <summary>
    /// Projects all listed entries for the affected item identifiers, with globally stable group IDs.
    /// Returns null when the caller needs to project the full inventory instead.
    /// </summary>
    IReadOnlyList<ProjectedGroup>? ProjectChangedItems(IReadOnlyList<TerminalEntry> entries, TerminalContext context,
        EntryAttributes attributes, int totalEntries);
}

internal interface IPrecomputedProjection : IProjectionStage
{
    /// <summary>
    /// Takes, on the main thread, what grouping these entries still needs computed; null when nothing is missing.
    /// </summary>
    IProjectionWork? Prepare(IReadOnlyList<TerminalEntry> entries, TerminalContext context, EntryAttributes attributes);

    /// <summary>
    /// Gives, on the main thread, this grouping of these entries as a function that needs neither the window nor the
    /// game, so a view can be built from it on any thread; null while some of it is not computed yet. The function
    /// accepts these entries or some of them and groups them as <see cref="IProjectionStage.Project"/> would.
    /// </summary>
    Func<IReadOnlyList<TerminalEntry>, IReadOnlyList<ProjectedGroup>>? Detach(IReadOnlyList<TerminalEntry> entries,
        TerminalContext context, EntryAttributes attributes);
}

/// <summary>
/// Work detached from the game and the window: items can be computed on any thread, each touching only its own
/// result, and whatever was computed is handed back on the main thread. Projecting afterwards gives the same groups
/// as projecting without it; items left uncomputed are computed by the projection itself.
/// </summary>
internal interface IProjectionWork
{
    int Count { get; }

    /// <summary>Gets how many items are computed so far; safe to read from the main thread while work runs.</summary>
    int Computed { get; }

    /// <summary>Computes one item; safe on any thread, alongside other items.</summary>
    void Compute(int index);

    /// <summary>Hands the computed items back to the projection; main thread only. Returns how many were taken.</summary>
    int Apply();
}
