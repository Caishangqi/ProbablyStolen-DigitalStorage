using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;

namespace ProbablyStolen.DigitalStorage.Common.Application.Transfers;

/// <summary>
/// Offers exactly one root of a wrapped source, and only while the wrapped source still offers it. Lets
/// <see cref="RootTransfer.MoveFirst(IRootSource, IRootSink, ProbablyStolen.DigitalStorage.Api.Networking.Security.IActionSource)"/> move a chosen root instead of whatever root comes first.
/// </summary>
internal sealed class SingleRootSource : IRootSource
{
    private readonly IRootSource _roots;
    private readonly RootSnapshot _root;

    internal SingleRootSource(IRootSource roots, RootSnapshot root)
    {
        _roots = roots ?? throw new ArgumentNullException(nameof(roots));
        _root = root;
    }

    public bool TryPeekFirst(out RootSnapshot root)
    {
        root = _root;
        return TryFind(_roots, _root.Page, _root.X, _root.Y, out var current) && current.Equals(_root);
    }

    /// <summary>Finds the root whose top-left corner is at a position.</summary>
    internal static bool TryFind(IRootSource roots, int page, int x, int y, out RootSnapshot root)
    {
        // Listing a cell's roots reads every page; a lookup reads only the position's own page.
        if (roots is IRootLookup lookup) return lookup.TryPeekAt(page, x, y, out root);
        var found = roots.Snapshot().Where(candidate => candidate.Page == page && candidate.X == x && candidate.Y == y).Take(1).ToArray();
        root = found.FirstOrDefault();
        return found.Length == 1;
    }

    public IEnumerable<RootSnapshot> Snapshot()
    {
        if (TryPeekFirst(out var root)) yield return root;
    }
}
