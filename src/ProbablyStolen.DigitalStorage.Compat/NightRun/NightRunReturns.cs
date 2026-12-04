using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Api;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Integration;
using ProbablyStolen.DigitalStorage.Api.Networking;
using ProbablyStolen.DigitalStorage.Api.Networking.Security;
using ProbablyStolen.DigitalStorage.Api.Storage;

namespace ProbablyStolen.DigitalStorage.Compat.NightRun;

internal sealed class NightRunReturns
{
    private static readonly IActionSource Source = ActionSource.OfMod(NightRunPlugin.ModId);
    private readonly Dictionary<GameItem, Origin> _origins = new(RootIdentity.Instance);
    private readonly HashSet<GameItem> _held = new(RootIdentity.Instance);
    private readonly IGridHelper _grids;
    private readonly IIntegrationLog _log;

    internal NightRunReturns(IDigitalStorageRuntime runtime, IIntegrationLog log)
    {
        _grids = runtime.Grids;
        _log = log;
    }

    internal void Remember(GameItem? root)
    {
        if (root == null || _held.Contains(root)) return;
        _origins.Remove(root);
        try
        {
            if (!Placement.TryRead(root, out var home) || !CellPageIdentity.IsPage(home.Inventory)) return;
            var cell = home.Inventory.GetParentItem();
            if (cell == null || !_grids.TryGetNodeOfStored(root, out var node) || node == null ||
                ControllerOf(node) is not { } controller || !MountedIn(cell, node.Owner) || !home.StillOwns(root)) return;
            _origins[root] = new Origin(home, cell, node.Owner, controller);
        }
        catch (Exception error)
        {
            _log.Warning("nightrun_origin_unavailable", $"NightRun could not read a digital storage origin ({error.GetType().Name}).");
        }
    }

    internal void Forget(GameItem? root)
    {
        if (root == null) return;
        _origins.Remove(root);
        _held.Remove(root);
    }

    internal void Clear()
    {
        _origins.Clear();
        _held.Clear();
    }

    internal bool IsHeld(GameItem? root) => root != null && _held.Contains(root);

    internal OriginResult TryReturn(GameItem? root, out string? where)
    {
        where = null;
        if (root == null) return OriginResult.Native;
        if (IsHeld(root) || CellPageIdentity.IsAtOrUnderPage(root.parentInventory)) return OriginResult.Stop;
        if (!_origins.TryGetValue(root, out var origin)) return OriginResult.Native;

        Placement source;
        IStorage storage;
        try
        {
            if (root.unitCount != origin.Home.Units || !Placement.TryRead(root, out source) ||
                !IsStableSource(source.Inventory) || !MountedIn(origin.Cell, origin.Drive) ||
                !_grids.TryGetNode(origin.Drive, out var node) ||
                node?.IsOnline != true || !ReferenceEquals(node.Owner, origin.Drive) ||
                !ReferenceEquals(ControllerOf(node), origin.Controller)) return OriginResult.Fallback;
            storage = node.Grid.GetStorageService().GetInventory();
            if (!source.StillOwns(root)) return OriginResult.Fallback;
        }
        catch (Exception error)
        {
            _log.Warning("nightrun_network_unavailable", $"NightRun could not check the original digital network ({error.GetType().Name}).");
            return OriginResult.Fallback;
        }

        _held.Add(root);
        StorageResult result;
        try
        {
            result = storage.Insert(root, source.Units, Actionable.Modulate, Source);
        }
        catch (Exception error)
        {
            if (IsUnchanged(root, source))
            {
                _held.Remove(root);
                _log.Warning("nightrun_return_refused", $"NightRun's network return failed before changing the item's placement ({error.GetType().Name}).");
                return OriginResult.Fallback;
            }
            return StopUncertain(error.GetType().Name);
        }

        try
        {
            if (result.Status == StorageStatus.Done && result.Units == source.Units &&
                Placement.TryRead(root, out var destination) && destination.Units == source.Units &&
                CellPageIdentity.IsPage(destination.Inventory) && !source.Contains(root) &&
                _grids.TryGetNodeOfStored(root, out var destinationNode) && destinationNode != null &&
                ReferenceEquals(ControllerOf(destinationNode), origin.Controller) &&
                destination.Inventory.GetParentItem() is { } cell && MountedIn(cell, destinationNode.Owner) && destination.StillOwns(root))
            {
                where = string.IsNullOrEmpty(cell.name) ? origin.Cell.name : cell.name;
                Forget(root);
                return OriginResult.Done;
            }

            if (result.Units == 0 && (result.Status is StorageStatus.Rejected or StorageStatus.Unavailable or StorageStatus.WrongThread) &&
                source.StillOwns(root))
            {
                _held.Remove(root);
                return OriginResult.Fallback;
            }
        }
        catch (Exception error)
        {
            return StopUncertain(error.GetType().Name);
        }
        return StopUncertain(result.Status.ToString());
    }

    private OriginResult StopUncertain(string reason)
    {
        _log.Warning("nightrun_return_uncertain", $"NightRun stopped automatic return because the network transfer could not be confirmed ({reason}).");
        return OriginResult.Stop;
    }

    private static bool IsUnchanged(GameItem root, Placement source)
    {
        try { return source.StillOwns(root); }
        catch (Exception) { return false; }
    }

    private static GameItem? ControllerOf(IGridNode node) => (node.Grid as IGridControllerIdentity)?.Controller;

    private static bool IsStableSource(GameInventory inventory)
    {
        var store = EmporiumEntry.Instance;
        if (store == null) return false;
        if (CellPageIdentity.IsAtOrUnder(inventory, store.invElement)) return true;
        // NightRun moves the pocket roots themselves on exit. Only items inside the equipped backpack qualify.
        var backpackSlot = store.afterhourPocketSlotInvBackpack;
        return backpackSlot?.childItem is { } backpack && ReferenceEquals(backpack.parentInventory, backpackSlot) &&
            !ReferenceEquals(inventory, backpackSlot) && CellPageIdentity.IsAtOrUnder(inventory, backpackSlot);
    }

    private static bool MountedIn(GameItem cell, GameItem drive) =>
        cell.parentInventory is GameSlotInventory bay && ReferenceEquals(bay.childItem, cell) &&
        ReferenceEquals(bay.GetParentItem(), drive);

    internal enum OriginResult { Native, Fallback, Done, Stop }

    private readonly struct Origin
    {
        internal Origin(Placement home, GameItem cell, GameItem drive, GameItem controller)
        {
            Home = home;
            Cell = cell;
            Drive = drive;
            Controller = controller;
        }

        internal Placement Home { get; }
        internal GameItem Cell { get; }
        internal GameItem Drive { get; }
        internal GameItem Controller { get; }
    }

    private readonly struct Placement
    {
        private readonly (int X, int Y, int Rotation, bool Flipped) _position;

        private Placement(GameInventory inventory, int units, GridShape shape)
        {
            Inventory = inventory;
            Units = units;
            _position = Position(shape);
        }

        internal GameInventory Inventory { get; }
        internal int Units { get; }

        internal static bool TryRead(GameItem root, out Placement placement)
        {
            placement = default;
            if (root.parentInventory is not { } inventory || root.modifiedShape is not { } shape || root.unitCount <= 0) return false;
            placement = new Placement(inventory, root.unitCount, shape);
            return placement.StillOwns(root);
        }

        internal bool StillOwns(GameItem root) => root.unitCount == Units && ReferenceEquals(root.parentInventory, Inventory) &&
            (root is not GameItemElement element || !element.IsDestroyed()) && root.modifiedShape is { } shape &&
            Position(shape) == _position && OwnsExactlyOnce(root);

        internal bool Contains(GameItem root) => Inventory.childItems.Exists(item => ReferenceEquals(root, item));

        private bool OwnsExactlyOnce(GameItem root)
        {
            var roots = Inventory.childItems;
            var first = roots.FindIndex(item => ReferenceEquals(root, item));
            return first >= 0 && roots.FindIndex(first + 1, item => ReferenceEquals(root, item)) < 0;
        }

        private static (int, int, int, bool) Position(GridShape shape) => (shape.minX, shape.minY, shape.orientation, shape.flipped);
    }

    private sealed class RootIdentity : IEqualityComparer<GameItem>
    {
        internal static readonly RootIdentity Instance = new();
        public bool Equals(GameItem? x, GameItem? y) => ReferenceEquals(x, y);
        public int GetHashCode(GameItem obj) => RuntimeHelpers.GetHashCode(obj);
    }
}
