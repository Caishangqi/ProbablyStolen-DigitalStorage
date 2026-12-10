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
    private readonly GridPropagator _propagator = new();
    private ConditionalWeakTable<GameGridInventory, NativeMachineLayout> _layouts = new();

    internal long TopologyRevision { get; private set; }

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
        return Capture(FindMachinesInCurrentGrid(focus), layout: null);
    }

    internal NativeGridSnapshot? CapturePlacedEnergy(GameItem focus)
    {
        if (!CanAccessGrid(focus) || focus.parentInventory is not GameGridInventory grid || !_layouts.TryGetValue(grid, out var layout) ||
            !layout.Prepare(focus)) return null;
        return Capture(new List<GameItem> { focus }, layout);
    }

    internal void TrackMachine(GameItem machine)
    {
        machine.onSlotAddItemFunc += (item, inventory, _) =>
        {
            TopologyRevision++;
            if (inventory is GameGridInventory grid && !StoredItemVisibility.IsStoredInventory(grid))
                _layouts.GetValue(grid, key => new NativeMachineLayout(key)).MarkPlaced(item);
        };
        machine.onSlotRemoveItemFunc += (item, inventory, _) =>
        {
            TopologyRevision++;
            if (inventory is GameGridInventory grid && _layouts.TryGetValue(grid, out var layout)) layout.Remove(item);
        };
    }

    internal void RefreshPlacement(GameItem machine)
    {
        TopologyRevision++;
        if (machine.parentInventory is GameGridInventory grid && _layouts.TryGetValue(grid, out var layout))
            layout.MarkPlaced(machine);
    }

    internal void ResetPlacements()
    {
        TopologyRevision++;
        _layouts = new();
    }

    private NativeGridSnapshot Capture(List<GameItem> machines, NativeMachineLayout? layout)
    {
        var edges = new List<GridConnection>();
        for (var index = 0; index < machines.Count; index++)
        {
            var machine = machines[index];
            if (!CanAccessGrid(machine) || machine.parentInventory is not GameGridInventory) continue;
            var neighbors = layout?.Neighbors(machine) ?? machine.FindAdjacentType<GameItem>();
            foreach (var adjacent in neighbors)
            {
                var adjacentIndex = FindByReference(machines, adjacent);
                if (layout != null && adjacentIndex < 0 && CanAccessGrid(adjacent))
                {
                    adjacentIndex = machines.Count;
                    machines.Add(adjacent);
                }
                if (adjacentIndex > index) edges.Add(new GridConnection(index, adjacentIndex));
            }
        }

        var nodes = new GridNode[machines.Count];
        for (var index = 0; index < machines.Count; index++)
        {
            var machine = machines[index];
            var kind = FindKind(machine.identifier) ??
                throw new ArgumentException("The item is not a DigitalStorage network machine.");
            var readStorage = layout == null && kind == GridNodeKind.Drive;
            var storageCells = readStorage ? _storageCellResolver?.Invoke(machine) ?? Array.Empty<IStorageCell>()
                : Array.Empty<IStorageCell>();
            var occupied = readStorage ? NativeCellResolver.GetBays(machine).Count(slot => slot.childItem != null) : 0;
            nodes[index] = new GridNode(index, kind, _powerSettings.GetPowerUsage(kind), occupied,
                kind == GridNodeKind.Drive ? 14 : 0, storageCells);
        }

        return new NativeGridSnapshot(machines, _propagator.Propagate(nodes, edges));
    }

    private static List<GameItem> FindMachinesInCurrentGrid(GameItem focus)
    {
        var parentInventory = focus.parentInventory;
        if (parentInventory is not GameGridInventory || !CanAccessGrid(focus))
        {
            return new List<GameItem> { focus };
        }

        var result = new List<GameItem>();
        foreach (var item in parentInventory.childItems)
        {
            if (IsNetworkMachine(item) && IsLiveMachine(item) && ReferenceEquals(item.parentInventory, parentInventory) &&
                FindByReference(result, item) < 0)
            {
                result.Add(item);
            }
        }

        if (FindByReference(result, focus) < 0)
        {
            result.Add(focus);
        }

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

    internal static bool IsStoreGrid(GameGridInventory grid, EmporiumEntry entry)
    {
        // EmporiumEntry.GetAllItems uses these roots for both native periodic dispatchers.
        return new GraphNodeStorage?[] { entry.invElement, entry.backInvinvElement, entry.frontInvinvElement,
            entry.docInvElement, entry.showcaseElement, entry.trashInvElement, entry.hiddenElement,
            entry.afterhourWindow, entry.vendingFountainElement, entry.vendingMachineElement }
            .Any(root => root != null && (ReferenceEquals(grid, root) || GraphUtils.FindParentEquals(grid, root)));
    }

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
        _ => null
    };

    private static int FindByReference(IReadOnlyList<GameItem> items, GameItem target)
    {
        for (var index = 0; index < items.Count; index++)
        {
            if (ReferenceEquals(items[index], target))
            {
                return index;
            }
        }

        return -1;
    }
}
