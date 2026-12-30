using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace ProbablyIndustrial
{
    internal static class ChainFurnace
    {
        internal sealed class FeedGrid : GameGridInventory { }
        internal sealed class FutureInputGrid : GameGridInventory { }
        internal sealed class ManualStock : GameGridInventory { }

        private static readonly ConditionalWeakTable<GameInventory, GameGridInventory[]> portOwners = new();

        internal static bool IsHeld(GameItem item) => throw new InvalidOperationException();
        internal static bool IsProtectedExportItem(GameItem item) => throw new InvalidOperationException();
    }

    internal static class RobotUnloader
    {
        internal sealed class StockGrid : GameGridInventory { }
    }

    internal static class FurnaceStacks
    {
        private static readonly ConditionalWeakTable<GameInventory, object> Inputs = new();
        private static readonly ConditionalWeakTable<GameInventory, object> Stock = new();

        internal static void RegisterInput(GameInventory grid) => Inputs.Add(grid, new object());
        internal static void RegisterStock(GameInventory grid) => Stock.Add(grid, new object());
        internal static bool IsInput(GameInventory grid) => Inputs.TryGetValue(grid, out _);
        internal static bool IsPickup(GameInventory grid) => Stock.TryGetValue(grid, out _);
        internal static bool IsRegion(GameInventory grid) => IsInput(grid) || IsPickup(grid);
        internal static GameItem CreateUnit(GameItem source) => throw new InvalidOperationException();
    }

    internal static class FurnaceTerminalBridge
    {
        internal static bool Reserved(GameItem item) => throw new InvalidOperationException();
    }

    internal sealed class SharedStock
    {
        private readonly GameGridInventory stock = new();
        private readonly GameGridInventory port = new();
        private readonly Dictionary<GameItem, GameItem> offers = new();
        private readonly ConditionalWeakTable<GameItem, GameItem> returned = new();

        internal static bool IsOffer(GameItem item) => throw new InvalidOperationException();
        internal static bool CanExpel(GameInventory grid, GameItem item) => throw new InvalidOperationException();
        private bool CanWithdraw(GameItem item) => throw new InvalidOperationException();
        private void Withdraw(GameItem item) => throw new InvalidOperationException();
    }
}

internal static class HopperHelper
{
    internal static bool IsIntake(GameItem item) => false;
}

internal sealed class ItemMouseDragHandler
{
    internal static ItemMouseDragHandler? current { get; set; }
    internal GameItem? Dragged;
    internal bool IsDraggingItem => Dragged != null;
    internal GameItem? GetCurrentItem() => Dragged;
}

internal sealed class ItemMultiSelectHandler
{
    internal static ItemMultiSelectHandler? current => null;
    internal bool IsGroupDragging => throw new InvalidOperationException();
    internal bool IsGroupDraggingItem(GameItem item) => throw new InvalidOperationException();
}
