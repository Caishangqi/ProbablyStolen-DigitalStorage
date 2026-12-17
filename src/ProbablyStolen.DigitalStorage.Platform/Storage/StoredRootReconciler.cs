using System;
using System.Collections.Generic;

namespace ProbablyStolen.DigitalStorage.Platform.Storage;

/// <summary>
/// Brings one cell's loaded contents up to date with its changed roots, slot by slot. Only when the contents do not
/// record a root where it is are they dropped; the kept types of the other roots stay, so the next read identifies
/// only roots whose type is unknown.
/// </summary>
internal sealed class StoredRootReconciler
{
    private readonly Func<GameItem, GameItem, BasicCellHandler.RootUpdate> _updateRoot;
    private readonly Action<GameItem> _dropContents;

    /// <param name="updateRoot">Updates the slot of one root from the live root.</param>
    /// <param name="dropContents">Drops a cell's contents that could not be updated.</param>
    internal StoredRootReconciler(Func<GameItem, GameItem, BasicCellHandler.RootUpdate> updateRoot, Action<GameItem> dropContents)
    {
        _updateRoot = updateRoot ?? throw new ArgumentNullException(nameof(updateRoot));
        _dropContents = dropContents ?? throw new ArgumentNullException(nameof(dropContents));
    }

    /// <summary>Binds the reconciler to the cells' loaded contents.</summary>
    internal static StoredRootReconciler ForCells() =>
        new(BasicCellHandler.Instance.UpdateRoot, BasicCellHandler.Instance.Invalidate);

    /// <summary>Checks one cell's changed roots. Returns whether its contents changed or were dropped.</summary>
    internal bool Reconcile(GameItem cell, IReadOnlyCollection<GameItem> roots)
    {
        var changed = false;
        try
        {
            foreach (var root in roots)
            {
                switch (_updateRoot(cell, root))
                {
                    case BasicCellHandler.RootUpdate.Updated:
                        changed = true;
                        break;
                    case BasicCellHandler.RootUpdate.Failed:
                        _dropContents(cell);
                        return true;
                }
            }
        }
        catch (Exception)
        {
            // An update that stopped halfway leaves totals that cannot be trusted.
            _dropContents(cell);
            return true;
        }

        return changed;
    }
}
