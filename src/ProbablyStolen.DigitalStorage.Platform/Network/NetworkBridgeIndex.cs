using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Platform.Content;

namespace ProbablyStolen.DigitalStorage.Platform.Network;

/// <summary>
/// The bridges and controllers placed in this run. Links are looked up here in both directions, so a network scan does
/// not search the store.
/// </summary>
internal sealed class NetworkBridgeIndex
{
    private readonly List<NetworkBridge> _bridges = new();
    private readonly List<GameItem> _controllers = new();

    internal void Track(GameItem machine)
    {
        if (machine.identifier == NetworkBridgeItem.ItemId)
        {
            if (Find(machine) == null) _bridges.Add(new NetworkBridge(machine));
        }
        else if (machine.identifier == ControllerItem.ItemId && !_controllers.Any(known => ReferenceEquals(known, machine)))
        {
            _controllers.Add(machine);
        }
    }

    internal void Clear()
    {
        _bridges.Clear();
        _controllers.Clear();
    }

    /// <summary>Reads every link again; items holding a bridge or controller move without any signal from it.</summary>
    /// <returns>True when a connection appeared, disappeared or changed its controller.</returns>
    internal bool UpdateStatus()
    {
        if (_bridges.Count == 0) return false;
        _controllers.RemoveAll(controller => !NativeNetworkScanner.IsLiveMachine(controller));
        var changed = false;
        for (var index = _bridges.Count - 1; index >= 0; index--)
        {
            var bridge = _bridges[index];
            if (NativeNetworkScanner.IsLiveMachine(bridge.Item))
            {
                changed |= bridge.UpdateStatus(FindController);
                continue;
            }

            changed |= bridge.IsActive;
            _bridges.RemoveAt(index);
        }

        return changed;
    }

    internal NetworkBridge? Find(GameItem item)
    {
        foreach (var bridge in _bridges)
            if (ReferenceEquals(bridge.Item, item)) return bridge;
        return null;
    }

    internal IEnumerable<GameItem> Connected(GameItem machine)
    {
        foreach (var bridge in _bridges)
        {
            if (!bridge.IsActive) continue;
            if (ReferenceEquals(bridge.Item, machine)) yield return bridge.Controller!;
            else if (ReferenceEquals(bridge.Controller, machine)) yield return bridge.Item;
        }
    }

    // A copy made by another mod can carry the same id. The controller that was placed first keeps the link.
    private GameItem? FindController(int uniqueId)
    {
        GameItem? detached = null;
        foreach (var controller in _controllers)
        {
            if (controller.uniqueId != uniqueId) continue;
            if (controller.parentInventory != null) return controller;
            detached ??= controller;
        }

        return detached;
    }
}
