using System;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// Brings one cell's loaded contents up to date with its changed roots, slot by slot. Only when a slot cannot be
/// updated safely are the cell's contents dropped; the kept types of its other roots stay, so the next read
/// identifies only roots whose type is unknown.
/// </summary>
internal sealed class StoredRootReconciler
{
    private readonly Func<GameItem, CountedUnits, bool> _stillCounted;
    private readonly Func<GameItem, GameItem, CountedUnits?, BasicCellHandler.RootUpdate> _updateRoot;
    private readonly Action<GameItem> _dropContents;

    /// <param name="stillCounted">Whether a cell's contents still hold a count taken from them.</param>
    /// <param name="updateRoot">Updates the slot of one root from the live root.</param>
    /// <param name="dropContents">Drops a cell's contents that could not be updated.</param>
    internal StoredRootReconciler(Func<GameItem, CountedUnits, bool> stillCounted,
        Func<GameItem, GameItem, CountedUnits?, BasicCellHandler.RootUpdate> updateRoot, Action<GameItem> dropContents)
    {
        _stillCounted = stillCounted ?? throw new ArgumentNullException(nameof(stillCounted));
        _updateRoot = updateRoot ?? throw new ArgumentNullException(nameof(updateRoot));
        _dropContents = dropContents ?? throw new ArgumentNullException(nameof(dropContents));
    }

    /// <summary>Binds the reconciler to the cells' loaded contents.</summary>
    internal static StoredRootReconciler ForCells() =>
        new(BasicCellHandler.Instance.StillCounted, BasicCellHandler.Instance.UpdateRoot, BasicCellHandler.Instance.Invalidate);

    /// <summary>Checks one cell's changed roots. Returns whether its contents changed or were dropped.</summary>
    internal bool Reconcile(PendingCell pending)
    {
        var changed = false;
        try
        {
            // Every count is checked before any slot is updated: the updates change the usage the counts came from.
            foreach (var pair in pending.Roots)
            {
                if (pair.Value is not { } counted || _stillCounted(pending.Cell, counted)) continue;
                _dropContents(pending.Cell);
                return true;
            }

            foreach (var pair in pending.Roots)
            {
                switch (_updateRoot(pending.Cell, pair.Key, pair.Value))
                {
                    case BasicCellHandler.RootUpdate.Updated:
                        changed = true;
                        break;
                    case BasicCellHandler.RootUpdate.Failed:
                        _dropContents(pending.Cell);
                        return true;
                }
            }
        }
        catch (Exception)
        {
            // A root that cannot be read cannot confirm what the contents record for it.
            _dropContents(pending.Cell);
            return true;
        }

        return changed;
    }
}
