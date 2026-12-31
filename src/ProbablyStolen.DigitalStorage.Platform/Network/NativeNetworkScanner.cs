using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Common.Domain.Network;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Ports;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Network;

internal sealed class NativeNetworkScanner
{
    private readonly IGridPowerSettingsPort _powerSettings;
    private readonly Action<string>? _reportError;
    private readonly Func<GameItem, IReadOnlyList<IStorageCell>>? _storageCellResolver;
    private readonly GridPartitioner _partitioner = new();
    private ConditionalWeakTable<GameGridInventory, NativeMachineLayout> _layouts = new();

    private readonly NetworkBridgeIndex _bridges = new();
    private long _topologyRevision;
    private bool _linksChanged;

    /// <summary>
    /// Gets a number that changes whenever the machines of a network may have changed. Reading it checks the wireless
    /// links first, because a container can carry a bridge or controller away without any callback on the machine.
    /// </summary>
    internal long TopologyRevision
    {
        get
        {
            UpdateLinks();
            return _topologyRevision;
        }
    }

    internal NativeNetworkScanner(IGridPowerSettingsPort powerSettings,
        Action<string>? reportError = null,
        Func<GameItem, IReadOnlyList<IStorageCell>>? storageCellResolver = null)
    {
        _powerSettings = powerSettings ?? throw new ArgumentNullException(nameof(powerSettings));
        _reportError = reportError;
        _storageCellResolver = storageCellResolver;
    }

    internal NativeGridSnapshot Capture(GameItem focus)
    {
        if (focus == null) throw new ArgumentNullException(nameof(focus));
        return Capture(focus, placedOnly: false)!;
    }

    /// <summary>
    /// Reads the network of a placed machine from the kept placements, without its storage. Null when a placement on the
    /// way is not known.
    /// </summary>
    internal NativeGridSnapshot? CapturePlacedEnergy(GameItem focus) =>
        CanAccessGrid(focus) ? Capture(focus, placedOnly: true) : null;

    internal void TrackMachine(GameItem machine)
    {
        machine.onSlotAddItemFunc += (item, inventory, _) =>
        {
            _topologyRevision++;
            _bridges.Track(item);
            if (inventory is GameGridInventory grid && !StoredItemVisibility.IsStoredInventory(grid))
                _layouts.GetValue(grid, key => new NativeMachineLayout(key)).MarkPlaced(item);
        };
        machine.onSlotRemoveItemFunc += (item, inventory, _) =>
        {
            _topologyRevision++;
            if (inventory is GameGridInventory grid && _layouts.TryGetValue(grid, out var layout)) layout.Remove(item);
        };
    }

    internal void RefreshPlacement(GameItem machine)
    {
        _topologyRevision++;
        if (machine.parentInventory is GameGridInventory grid && _layouts.TryGetValue(grid, out var layout))
            layout.MarkPlaced(machine);
    }

    internal void ResetPlacements()
    {
        _topologyRevision++;
        _layouts = new();
        _bridges.Clear();
        _linksChanged = false;
    }

    internal NetworkBridge? FindBridge(GameItem item)
    {
        UpdateLinks();
        return _bridges.Find(item);
    }

    internal IReadOnlyList<GameItem> ConnectedMachines(GameItem machine)
    {
        UpdateLinks();
        return _bridges.Connected(machine).ToArray();
    }

    /// <summary>Gets whether a wireless connection changed since the last call.</summary>
    internal bool TakeLinkChange()
    {
        UpdateLinks();
        var changed = _linksChanged;
        _linksChanged = false;
        return changed;
    }

    private void UpdateLinks()
    {
        if (!_bridges.UpdateStatus()) return;
        _topologyRevision++;
        _linksChanged = true;
    }

    private NativeGridSnapshot? Capture(GameItem focus, bool placedOnly)
    {
        UpdateLinks();
        var machines = new List<GameItem>();
        var ids = new Dictionary<GameItem, int>(ReferenceEquality<GameItem>.Instance);
        var edges = new List<GridConnection>();
        var connected = new HashSet<GridConnection>();
        if (!AddPlace(focus)) return null;
        for (var index = 0; index < machines.Count; index++)
        {
            var machine = machines[index];
            if (!CanAccessGrid(machine) || machine.parentInventory is not GameGridInventory) continue;
            foreach (var adjacent in placedOnly ? Layout(machine)!.Neighbors(machine) : machine.FindAdjacentType<GameItem>())
            {
                if (placedOnly && CanAccessGrid(adjacent)) Add(adjacent);
                CreateConnection(index, adjacent);
            }

            foreach (var remote in _bridges.Connected(machine))
            {
                if (!ids.ContainsKey(remote) && !AddPlace(remote)) return null;
                CreateConnection(index, remote);
            }
        }

        var nodes = new GridNode[machines.Count];
        for (var index = 0; index < machines.Count; index++)
        {
            var machine = machines[index];
            var kind = FindKind(machine.identifier) ??
                throw new ArgumentException("The item is not a DigitalStorage network machine.");
            var readStorage = !placedOnly && kind == GridNodeKind.Drive;
            var storageCells = readStorage ? _storageCellResolver?.Invoke(machine) ?? Array.Empty<IStorageCell>()
                : Array.Empty<IStorageCell>();
            var occupied = readStorage ? NativeCellResolver.GetBays(machine).Count(slot => slot.childItem != null) : 0;
            nodes[index] = new GridNode(index, kind, _powerSettings.GetPowerUsage(kind), occupied,
                kind == GridNodeKind.Drive ? 14 : 0, storageCells);
        }

        return new NativeGridSnapshot(machines, _partitioner.Partition(nodes, edges));

        void Add(GameItem machine)
        {
            if (ids.TryAdd(machine, machines.Count)) machines.Add(machine);
        }

        bool AddPlace(GameItem machine)
        {
            if (!placedOnly)
            {
                foreach (var item in FindMachinesInCurrentGrid(machine)) Add(item);
                return true;
            }

            if (Layout(machine)?.Prepare(machine) != true) return false;
            Add(machine);
            return true;
        }

        // Every connection is seen from both ends and added from the lower one. A bridge standing next to its own
        // controller is already connected to it.
        void CreateConnection(int from, GameItem other)
        {
            if (!ids.TryGetValue(other, out var to) || to <= from) return;
            var edge = new GridConnection(from, to);
            if (connected.Add(edge)) edges.Add(edge);
        }
    }

    private NativeMachineLayout? Layout(GameItem machine) =>
        machine.parentInventory is GameGridInventory grid && _layouts.TryGetValue(grid, out var layout) ? layout : null;

    private static List<GameItem> FindMachinesInCurrentGrid(GameItem focus)
    {
        var parentInventory = focus.parentInventory;
        if (parentInventory is not GameGridInventory || !CanAccessGrid(focus))
        {
            return new List<GameItem> { focus };
        }

        var result = new List<GameItem>();
        var listed = false;
        foreach (var item in parentInventory.childItems)
        {
            if (!IsNetworkMachine(item) || !IsLiveMachine(item) || !ReferenceEquals(item.parentInventory, parentInventory)) continue;
            result.Add(item);
            listed |= ReferenceEquals(item, focus);
        }

        if (!listed) result.Add(focus);
        return result;
    }

    internal static bool IsOnStoreGrid(GameItem machine, EmporiumEntry entry) =>
        CanAccessGrid(machine) && machine.parentInventory is GameGridInventory grid && grid.childItems.Contains(machine) &&
        IsStoreGrid(grid, entry);

    internal static bool CanAccessGrid(GameItem machine) => IsLiveMachine(machine) &&
        !StoredItemVisibility.IsStoredInventory(machine.parentInventory);

    internal static bool IsLiveMachine(GameItem machine) => machine.unitCount > 0 &&
        (machine is not GameItemElement element || !element.IsDestroyed());

    internal static bool IsFloorInventory(GameInventory? inventory) =>
        inventory is GameGridInventory && GraphUtils.FindParentType<GameItem>(inventory) == null;

    internal static bool IsStoreGrid(GameGridInventory grid, EmporiumEntry entry) =>
        // EmporiumEntry.GetAllItems uses these roots for both native periodic dispatchers.
        StoreRoots(entry).Append(entry.afterhourWindow)
            .Any(root => root != null && (ReferenceEquals(grid, root) || GraphUtils.FindParentEquals(grid, root)));

    /// <summary>Lists the inventories of the store itself; the after-hours ground and pockets are not among them.</summary>
    internal static IEnumerable<GraphNodeStorage?> StoreRoots(EmporiumEntry entry) => new GraphNodeStorage?[]
    {
        entry.invElement, entry.backInvinvElement, entry.frontInvinvElement, entry.docInvElement, entry.showcaseElement,
        entry.trashInvElement, entry.hiddenElement, entry.vendingFountainElement, entry.vendingMachineElement
    };

    /// <summary>Gets whether an item participates in a DigitalStorage grid.</summary>
    internal static bool IsNetworkMachine(GameItem item) => FindKind(item.identifier) != null;

    private static GridNodeKind? FindKind(string? identifier) => identifier switch
    {
        ControllerItem.ItemId => GridNodeKind.Controller,
        DriveItem.ItemId => GridNodeKind.Drive,
        TerminalItem.ItemId => GridNodeKind.Terminal,
        IoPortItem.ItemId => GridNodeKind.IoPort,
        IOBusDefinition.ImportItemId => GridNodeKind.ImportBus,
        IOBusDefinition.ExportItemId => GridNodeKind.ExportBus,
        NetworkBridgeItem.ItemId => GridNodeKind.NetworkBridge,
        _ => null
    };
}
