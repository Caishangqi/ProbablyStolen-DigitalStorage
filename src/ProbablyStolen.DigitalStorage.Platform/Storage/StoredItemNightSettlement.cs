using System;
using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// Runs the nightly item settlement the game skips for stored items, in the game's own order. The game cools stolen
/// items while it walks its owned items between the first and second hopper windows; stored items are left out of that
/// walk (<see cref="StoredItemPresence"/>). Just before the second window, the same owned-item walk runs once more and
/// the stored items it leaves out are cooled, so the game's own scope and ownership rules decide which items settle.
/// Before the last window every stored item change is checked, so the buses that run in that window read the settled
/// contents.
/// <para>
/// Only stolen heat is settled. Machines, hoppers and other cycle callbacks of stored items stay off, and nights that
/// passed before are not made up for.
/// </para>
/// </summary>
internal sealed class StoredItemNightSettlement
{
    private const int SettleWindow = 2;
    private const int LastWindow = 3;
    private readonly Action _walkOwnedItems;
    private readonly Action<GameItem> _settle;
    private readonly Action<GameItem> _report;
    private readonly Action _reconcile;
    private readonly Action<Exception> _failed;
    private bool _night;
    private List<GameItem>? _leftOut;

    /// <param name="walkOwnedItems">Runs the game's owned-item walk, which leaves stored items out.</param>
    /// <param name="settle">Settles one item the way the game's walk does.</param>
    /// <param name="report">Reports a settled item as changed, whether or not a patch noticed the change.</param>
    /// <param name="reconcile">Checks every changed stored item.</param>
    /// <param name="failed">Reports a step that failed. The game's night goes on; a failed item does not stop the others.</param>
    internal StoredItemNightSettlement(Action walkOwnedItems, Action<GameItem> settle, Action<GameItem> report,
        Action reconcile, Action<Exception> failed)
    {
        _walkOwnedItems = walkOwnedItems ?? throw new ArgumentNullException(nameof(walkOwnedItems));
        _settle = settle ?? throw new ArgumentNullException(nameof(settle));
        _report = report ?? throw new ArgumentNullException(nameof(report));
        _reconcile = reconcile ?? throw new ArgumentNullException(nameof(reconcile));
        _failed = failed ?? throw new ArgumentNullException(nameof(failed));
    }

    internal void OnNightBegin() => _night = true;

    internal void OnNightEnd()
    {
        _night = false;
        _leftOut = null;
    }

    /// <summary>Called before a native hopper window runs.</summary>
    internal void OnWindowStarting(int window)
    {
        if (!_night) return;
        if (window == SettleWindow) Settle();
        else if (window == LastWindow) Run(_reconcile);
    }

    /// <summary>
    /// Gets the list that collects the stored items an owned-item walk leaves out while the settlement walks, or null
    /// for every other walk.
    /// </summary>
    internal List<GameItem>? LeftOutCollector() => _leftOut;

    private void Settle()
    {
        var leftOut = new List<GameItem>();
        _leftOut = leftOut;
        var walked = Run(_walkOwnedItems);
        _leftOut = null;
        if (!walked) return;

        // A walk nested in the settlement walk, such as from another mod's patch, may hand over the same items.
        var settled = new HashSet<GameItem>(ReferenceEquality<GameItem>.Instance);
        foreach (var item in leftOut)
        {
            if (!settled.Add(item)) continue;
            Run(() =>
            {
                _settle(item);
                _report(item);
            });
        }
    }

    // The night pass is the game's: a failure here must not stop it.
    private bool Run(Action step)
    {
        try
        {
            step();
            return true;
        }
        catch (Exception error)
        {
            _failed(error);
            return false;
        }
    }
}
