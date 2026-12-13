using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// Session numbers for fluid cells, which terminal entries and transfer requests name buckets by, and a revision that
/// moves whenever a terminal changes bucket contents. Bucket liquid only changes through the terminal, so the revision
/// is enough for open windows to notice changes; tokens are never saved.
/// </summary>
internal static class FluidCellTokens
{
    private static readonly ConditionalWeakTable<GameItem, object> Tokens = new();
    private static readonly Dictionary<int, WeakReference<GameItem>> Cells = new();
    private static int _next;

    /// <summary>Gets the revision of bucket contents and settings.</summary>
    internal static long Revision { get; private set; }

    /// <summary>Gets the cell's token, giving it one on first use.</summary>
    internal static int Of(GameItem cell)
    {
        if (cell == null) throw new ArgumentNullException(nameof(cell));
        if (Tokens.TryGetValue(cell, out var known)) return (int)known;
        var token = ++_next;
        Tokens.Add(cell, token);
        Cells[token] = new WeakReference<GameItem>(cell);
        return token;
    }

    /// <summary>Finds the cell a token was given to, or null when it is gone.</summary>
    internal static GameItem? Find(int token) =>
        Cells.TryGetValue(token, out var reference) && reference.TryGetTarget(out var cell) ? cell : null;

    /// <summary>Records that bucket contents or settings may have changed.</summary>
    internal static void Touch() => Revision++;
}
