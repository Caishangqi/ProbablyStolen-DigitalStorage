using System;
using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

// The legacy initializer can wrap its callbacks. Keep their counterparts available for source-owned gestures.
internal sealed class TerminalDropCallbacks<TItem>
{
    internal TerminalDropCallbacks(Action<IReadOnlyList<TItem>>? selection, Action<TItem, int>? single,
        Func<IReadOnlyList<TItem>, int?, IReadOnlyList<string?>>? refusals) =>
        (Selection, Single, Refusals) = (selection, single, refusals);

    internal Action<IReadOnlyList<TItem>>? Selection { get; }
    internal Action<TItem, int>? Single { get; }
    internal Func<IReadOnlyList<TItem>, int?, IReadOnlyList<string?>>? Refusals { get; }

    internal static TerminalDropCallbacks<TItem>? Select(TerminalDropCallbacks<TItem>? legacy,
        TerminalDropCallbacks<TItem>? managed, bool? managedSelection) => managedSelection switch
        {
            true => managed,
            false => legacy,
            null => null
        };
}
