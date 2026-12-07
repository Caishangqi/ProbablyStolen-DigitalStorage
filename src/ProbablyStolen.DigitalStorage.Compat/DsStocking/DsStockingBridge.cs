using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Networking;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Storage;

namespace ProbablyStolen.DigitalStorage.Compat.DsStocking;

/// <summary>
/// The DS Stocking Helper side of the public API. A stocking run is one synchronous call, so it runs inside one
/// external access scope: stored roots pass DS Stocking Helper's removal checks, and the cells that changed are compacted
/// when the run ends. Bottle preparation temporarily closes removal access. The run offers stored roots of online networks
/// in the store (<see cref="StoredGoods"/>).
/// Those roots replace any candidates already found by the native scan. Their moves are redirected here during a run:
/// <list type="bullet">
/// <item>a stored root goes to the counter whole through <see cref="IWholeRootExtraction"/>, even when one unit was
/// asked for, so a short acceptance cannot split off a unit with different state;</item>
/// <item>a root taken this run that is sent back goes home whole through <see cref="IStorage.Insert"/>.</item>
/// </list>
/// Every other call goes to <see cref="GraphUtils.TryAcceptAll"/> unchanged.
/// </summary>
/// <remarks>Main thread only, like the stocking button and hotkey that run it.</remarks>
public static class DsStockingBridge
{
    private static readonly IActionSource Source = ActionSource.OfMod(DsStockingTargets.ModId);
    internal static IEqualityComparer<GameItem> RootIdentity { get; } = new RootReferenceComparer();
    private static readonly HashSet<GameItem> OfferedRoots = new(RootIdentity);

    // Roots taken this run and their network, and the pages they left: a send-back never moves anything natively onto
    // a cell page.
    private static readonly Dictionary<GameItem, IGridNode> Taken = new(RootIdentity);
    private static readonly HashSet<GameInventory> SourcePages = new();
    private static IDigitalStorageRuntime? _runtime;
    private static IDisposable? _scope;
    private static IDisposable? _batch;
    private static bool _deferCompaction;
    private static bool _running;

    internal static bool IsRunning => _running;

    /// <summary>Gets the compatibility log the bridge writes to, once the plugin registered.</summary>
    internal static IIntegrationLog? Log { get; private set; }

    /// <summary>Sets the runtime and log the bridge uses; null detaches it and ends a run.</summary>
    internal static void Attach(IDigitalStorageRuntime? runtime, IIntegrationLog? log = null)
    {
        EndRun();
        _runtime = runtime;
        if (log != null) Log = log;
    }

    /// <summary>Starts a run; without a runtime every move stays native.</summary>
    internal static void BeginRun(bool deferCompaction = false)
    {
        EndRun();
        _running = _runtime != null;
        _deferCompaction = deferCompaction;
    }

    /// <summary>Opens cell removal checks after the run reaches the scan for actual stocking.</summary>
    internal static bool OpenStockingAccess()
    {
        var runtime = _runtime;
        if (!_running || runtime == null) return false;
        if (_scope != null) return true;
        try
        {
            var access = runtime.ExternalAccess;
            if (_deferCompaction && _batch == null && !access.IsBatching) _batch = access.Batch(Source);
            _scope = access.Open(Source);
            return true;
        }
        catch (Exception error)
        {
            Log?.Warning("ds_stocking_scan_failed", $"DS Stocking Helper run could not see the network ({error.GetType().Name}).");
            return false;
        }
    }

    /// <summary>Closes this run's native removal access while the upstream code prepares bottles.</summary>
    internal static bool CloseStockingAccess()
    {
        var scope = _scope;
        _scope = null;
        DisposeAccess(scope);
        return scope != null;
    }

    /// <summary>Ends the run, drops its candidates, and releases removal access and deferred compaction.</summary>
    internal static void EndRun()
    {
        _running = false;
        _deferCompaction = false;
        OfferedRoots.Clear();
        Taken.Clear();
        SourcePages.Clear();
        CloseStockingAccess();
        var batch = _batch;
        _batch = null;
        DisposeAccess(batch);
    }

    private static void DisposeAccess(IDisposable? access)
    {
        try
        {
            access?.Dispose();
        }
        catch (Exception error)
        {
            Log?.Warning("ds_stocking_run_unclean", $"DS Stocking Helper run did not end cleanly ({error.GetType().Name}).");
        }
    }

    internal static void RecordOfferedRoot(GameItem root)
    {
        if (_running) OfferedRoots.Add(root);
    }

    internal static bool WasOfferedThisRun(GameItem root) => _running && OfferedRoots.Contains(root);

    /// <summary>
    /// Lists the stored roots of the online networks that have a machine in <paramref name="store"/>, each with the
    /// item that holds it for display and container rules: the drive, or the cell when it is not in a drive. A network
    /// that cannot be read adds nothing. Empty outside a run.
    /// </summary>
    /// <param name="store">The store inventory DS Stocking Helper scans.</param>
    internal static List<(GameItem Root, GameItem? Holder)> StoredGoods(GraphNodeStorage? store)
    {
        var goods = new List<(GameItem, GameItem?)>();
        var runtime = _runtime;
        if (!_running || runtime == null || store == null) return goods;
        var seen = new HashSet<GameItem>(RootIdentity);
        var roots = new List<GameItem>();
        try
        {
            foreach (var grid in runtime.Grids.FindOnlineGrids(store))
            {
                roots.Clear();
                var status = grid.GetStorageService().GetInventory().GetStoredRoots(roots);
                if (status != StorageStatus.Done)
                {
                    Log?.Info("ds_stocking_network_skipped", $"DS Stocking Helper skipped a network ({status}).");
                    continue;
                }

                foreach (var root in roots)
                {
                    if (root == null || !seen.Add(root)) continue;
                    goods.Add((root, HolderOf(root)));
                }
            }
        }
        catch (Exception error)
        {
            Log?.Warning("ds_stocking_list_failed", $"DS Stocking Helper could not list network goods ({error.GetType().Name}).");
        }

        return goods;
    }

    /// <summary>
    /// Replaces <see cref="GraphUtils.TryAcceptAll"/> inside DS Stocking Helper's stocking methods, with the same
    /// contract: moves up to <paramref name="amount"/> units (all units when negative) and returns the units that did
    /// NOT move. A stored root moves whole, so more units than asked can move; the result is then 0.
    /// </summary>
    public static int TryAcceptAll(GraphNodeStorage currentNode, GameItem item, int amount) =>
        Move(currentNode, item, amount, int.MaxValue);

    /// <summary>Moves a network root only when the entire stack fits the candidate's stock reserve allowance.</summary>
    public static int TryAcceptPurchase(GraphNodeStorage currentNode, GameItem item, int amount, int maxSellUnits) =>
        Move(currentNode, item, amount, maxSellUnits);

    /// <summary>Moves at most one network unit for one barter condition.</summary>
    public static int TryAcceptBarter(GraphNodeStorage currentNode, GameItem item, int amount) =>
        Move(currentNode, item, amount, 1);

    private static int Move(GraphNodeStorage currentNode, GameItem item, int amount, int maxNetworkUnits)
    {
        var runtime = _runtime;
        if (runtime == null || item == null || currentNode == null || !_running)
            return GraphUtils.TryAcceptAll(currentNode, item, amount);

        var requested = amount < 0 ? item.unitCount : amount;
        if (requested <= 0) return GraphUtils.TryAcceptAll(currentNode, item, amount);
        try
        {
            if (Taken.TryGetValue(item, out var home))
            {
                // Only whole roots return; part of one stays on the counter, still owned by the player.
                return requested < item.unitCount ? requested : Math.Max(0, requested - Return(home, item));
            }

            var offered = WasOfferedThisRun(item);
            if (runtime.Grids.TryGetNodeOfStored(item, out var node) && node != null)
                return offered && item.unitCount <= maxNetworkUnits
                    ? Math.Max(0, requested - Extract(node, item, currentNode)) : requested;
            if (offered) return requested;
            // Part of a merged counter stack sent back to the page its root left: it stays on the counter.
            if (currentNode is GameInventory page && SourcePages.Contains(page)) return requested;
        }
        catch (Exception error)
        {
            // Nothing moved through the API when it threw before its transfer, and a transfer never half-moves a unit.
            Log?.Warning("ds_stocking_move_failed", $"DS Stocking Helper move of {item.identifier} failed ({error.GetType().Name}).");
            return requested;
        }

        return GraphUtils.TryAcceptAll(currentNode, item, amount);
    }

    /// <summary>
    /// Sends a whole root taken this run back to its network, in place of DS Stocking Helper's return to the old slot.
    /// </summary>
    /// <returns>False when the root was not taken this run, so the original return runs.</returns>
    internal static bool TryPutBack(GameItem item, out bool returned)
    {
        returned = false;
        if (!_running || item == null || !Taken.TryGetValue(item, out var home)) return false;
        try
        {
            returned = Return(home, item) > 0;
        }
        catch (Exception error)
        {
            Log?.Warning("ds_stocking_return_failed", $"DS Stocking Helper return of {item.identifier} failed ({error.GetType().Name}).");
        }

        return true;
    }

    private static int Extract(IGridNode node, GameItem item, GraphNodeStorage target)
    {
        // The counter is a grid inventory; anything else is not a stocking target this bridge knows.
        if (target is not GameGridInventory destination) return 0;
        if (node.Grid.GetStorageService().GetInventory() is not IWholeRootExtraction storage) return 0;
        var page = item.parentInventory;
        var units = item.unitCount;
        var result = storage.ExtractWholeRoot(item, destination, Actionable.Modulate, Source);
        if (result.Status == StorageStatus.Done && result.Units == units)
        {
            Taken[item] = node;
            if (page != null) SourcePages.Add(page);
            return units;
        }

        Log?.Info("ds_stocking_take_refused", $"DS Stocking Helper could not take {item.identifier} ({result.Status}).");
        return 0;
    }

    private static int Return(IGridNode home, GameItem item)
    {
        var units = item.unitCount;
        var result = home.Grid.GetStorageService().GetInventory().Insert(item, units, Actionable.Modulate, Source);
        if (result.Status == StorageStatus.Done)
        {
            Taken.Remove(item);
            return units;
        }

        // The root stays on the counter, still owned by the player; DS Stocking Helper reports it as put up.
        Log?.Info("ds_stocking_return_refused", $"DS Stocking Helper could not return {item.identifier} to the network ({result.Status}).");
        return 0;
    }

    private sealed class RootReferenceComparer : IEqualityComparer<GameItem>
    {
        public bool Equals(GameItem? left, GameItem? right) => ReferenceEquals(left, right);

        public int GetHashCode(GameItem item) => RuntimeHelpers.GetHashCode(item);
    }

    private static GameItem? HolderOf(GameItem root)
    {
        // Pages sit in the cell's window; a mounted cell sits in a drive bay.
        var cell = root.parentInventory?.GetParentItem();
        return cell?.parentInventory?.GetParentItem() ?? cell;
    }
}
