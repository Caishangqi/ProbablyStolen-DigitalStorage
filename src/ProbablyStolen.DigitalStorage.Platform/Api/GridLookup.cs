using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Api.Networking;
using ProbablyStolen.DigitalStorage.Api.Networking.Storage;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Api.Storage;
using ProbablyStolen.DigitalStorage.Common.Application.Queries;
using ProbablyStolen.DigitalStorage.Common.Domain.Network;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Network;
using ProbablyStolen.DigitalStorage.Platform.Storage;
using ProbablyStolen.DigitalStorage.Api.Networking.Energy;

namespace ProbablyStolen.DigitalStorage.Platform.Api;

/// <summary>
/// The public <see cref="IGridLookup"/>. Networks are found the same way as for terminals: one scan of the machines in
/// the native grid that holds the asked machine. Views record the online state at lookup time.
/// </summary>
internal sealed class GridLookup : IGridLookup
{
    private readonly NativeNetworkScanner _scanner;
    private readonly Func<NativeGridSnapshot, Grid, IEnergyService> _energyOf;
    private readonly Func<GameItem, IStorage> _storageOf;

    /// <param name="scanner">The network scanner.</param>
    /// <param name="energyOf">Reads the energy of a scanned grid.</param>
    /// <param name="storageOf">Creates the public storage of the network a machine belongs to.</param>
    internal GridLookup(NativeNetworkScanner scanner, Func<NativeGridSnapshot, Grid, IEnergyService> energyOf,
        Func<GameItem, IStorage> storageOf)
    {
        _scanner = scanner ?? throw new ArgumentNullException(nameof(scanner));
        _energyOf = energyOf ?? throw new ArgumentNullException(nameof(energyOf));
        _storageOf = storageOf ?? throw new ArgumentNullException(nameof(storageOf));
    }

    /// <inheritdoc />
    public bool TryGetNode(GameItem item, out IGridNode? node)
    {
        node = null;
        if (item == null || !NativeNetworkScanner.IsNetworkMachine(item) || !NativeNetworkScanner.CanAccessGrid(item)) return false;
        var snapshot = _scanner.Capture(item);
        var grid = snapshot.FindGrid(item);
        node = new NodeView(item, View(snapshot, grid, item));
        return true;
    }

    /// <inheritdoc />
    public bool TryGetNodeOfStored(GameItem storedRoot, out IGridNode? node)
    {
        node = null;
        var cell = CellPages.CellOfStored(storedRoot, out _);
        // A mounted cell sits directly in a drive bay; the bay's parent item is the drive.
        var drive = cell?.parentInventory?.GetParentItem();
        return drive != null && drive.identifier == DriveItem.ItemId && NativeCellResolver.IsInDriveBay(cell!) &&
            TryGetNode(drive, out node);
    }

    /// <inheritdoc />
    public IReadOnlyList<IGrid> FindOnlineGrids(GraphNodeStorage scope)
    {
        if (scope == null) throw new ArgumentNullException(nameof(scope));
        var result = new List<IGrid>();
        var covered = new HashSet<GameItem>();
        foreach (var machine in GraphUtils.FindAllChildrenType<GameItem>(scope, NativeNetworkScanner.IsNetworkMachine))
        {
            if (covered.Contains(machine) || !NativeNetworkScanner.CanAccessGrid(machine)) continue;
            var snapshot = _scanner.Capture(machine);
            var grid = snapshot.FindGrid(machine);
            foreach (var member in grid.Nodes.Select(snapshot.FindMachine)) covered.Add(member);
            var view = View(snapshot, grid, machine);
            if (view.IsOnline) result.Add(view);
        }

        return result;
    }

    private GridView View(NativeGridSnapshot snapshot, Grid grid, GameItem machine)
    {
        var energy = _energyOf(snapshot, grid);
        return new GridView(machine, new GridStorage(grid, energy.IsNetworkPowered()).GetStatus() == GridStorageStatus.Online,
            grid.ControllerCount == 1 ? snapshot.FindController(grid) : null, energy, _storageOf);
    }

    private sealed class GridView : IGrid, IStorageService, IGridControllerIdentity
    {
        private readonly GameItem _machine;
        private readonly Func<GameItem, IStorage> _storageOf;
        private readonly IEnergyService _energy;

        internal GridView(GameItem machine, bool online, GameItem? controller, IEnergyService energy,
            Func<GameItem, IStorage> storageOf)
        {
            _machine = machine;
            _energy = energy;
            IsOnline = online;
            Controller = controller;
            _storageOf = storageOf;
        }

        public bool IsOnline { get; }

        public GameItem? Controller { get; }

        public IStorageService GetStorageService() => this;

        public IEnergyService GetEnergyService() => _energy;

        public IStorage GetInventory() => _storageOf(_machine);

        public KeyCounter? GetCachedInventory()
        {
            var counter = new KeyCounter();
            return GetInventory().GetAvailableStacks(counter) == StorageStatus.Done ? counter : null;
        }
    }

    private sealed class NodeView : IGridNode
    {
        internal NodeView(GameItem owner, IGrid grid)
        {
            Owner = owner;
            Grid = grid;
        }

        public IGrid Grid { get; }

        public GameItem Owner { get; }

        public bool IsOnline => Grid.IsOnline;
    }
}
