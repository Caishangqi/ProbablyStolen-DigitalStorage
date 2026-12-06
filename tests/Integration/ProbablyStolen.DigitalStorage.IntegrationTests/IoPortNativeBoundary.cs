using System;
using System.Collections.Generic;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;

// These objects model only the in-memory shop context, battery balance and inventory calls used by the links.
internal sealed class EmporiumEntry
{
#nullable disable annotations
    internal static EmporiumEntry Instance { get; set; }
#nullable restore annotations
    internal readonly GameGridInventory invElement;
    internal readonly GameGridInventory afterhourInventory = new();
    internal readonly GameSlotInventory afterhourPocketSlotInvBackpack = new();
    internal EmporiumEntry(GameGridInventory inventory, GameGridInventory? counter = null) =>
        (invElement, backInvinvElement) = (inventory, counter!);
    internal IEnumerable<GameItem> GetAllItems() => throw new InvalidOperationException("unexpected load audit");
#nullable disable annotations
    internal readonly GameGridInventory backInvinvElement = null;
#nullable restore annotations
    internal readonly GameGridInventory? frontInvinvElement = null;
    internal readonly GameSlotInventory? docInvElement = null;
    internal GraphNodeStorage? showcaseElement = null;
    internal GameItem? selectedBackpack = null;
    internal readonly GameSlotInventory? trashInvElement = null;
    internal readonly GameSlotInventory? cassettePlayerElement = null;
    internal readonly GameInventory? swapBufferElement = null;
    internal readonly GameInventory? soldElement = null;
    internal readonly GameInventory? bazarLeftinvElement = null;
    internal readonly GameGridInventory? backInvinvElementCounter = null;
    internal readonly GameInventory? responseInventory = null;
    internal readonly GameInventory? responseInventoryClosable = null;
    internal readonly GameInventory? drainInvElement = null;
    internal readonly GameInventory? faucetElement = null;
    internal readonly GraphNodeStorage? hiddenElement = null;
    internal readonly GraphNodeStorage? afterhourWindow = null;
    internal readonly GraphNodeStorage? vendingFountainElement = null;
    internal readonly GraphNodeStorage? vendingMachineElement = null;
}

internal sealed class MapUIManager
{
    internal static MapUIManager? Instance { get; set; }
    internal bool IsOutside { get; set; }
}

internal sealed class PlayerStore
{
    internal static PlayerStore? Instance { get; set; }
    internal static bool HasInstance => Instance != null;
    internal readonly object? storeService = null;
    internal int playerCash = 0;
    internal StoreClientInstance? currentClientInstance = null;
}

internal sealed class StoreStation
{
    internal readonly object? storeEventManager = null;
}

internal static class MachineHelper
{
    internal static GameSlotInventory? GetBatterySlot(GameItem controller) => controller.BatterySlot;
    internal static GameInventory? GetModuleInv(GameItem machine) => null;
    internal static GraphNodeStorage? GetBodyStorage(GameItem machine, int index) => null;
    internal static MachineryPanel Panel(string label, MachineryTabs tabs, string role)
    {
        var panel = new MachineryPanel();
        panel.SetContent(tabs);
        return panel;
    }

    internal static MachineryIntake WrapInIntake(GameGridInventory grid) => new() { content = grid };
}

internal static class PowerHelper
{
    internal const string POWER_SOURCE_ITEM_TAG = "test_power_source";
    internal const string POWER_SOURCE_ITEM_ENERGY = "test_energy";
    internal const string POWER_SOURCE_ITEM_MAX_ENERGY = "test_max_energy";

    internal static bool DrawPowerSource(GameItem source, int units)
    {
        var energy = source.GetTagReadonly(POWER_SOURCE_ITEM_ENERGY).GetInt();
        if (energy < units) return false;
        source.ModifyTag(POWER_SOURCE_ITEM_ENERGY, tag => tag.SetInt(energy - units));
        source.AfterPowerDraw?.Invoke();
        return true;
    }

    internal static bool CanDrawPowerSource(GameItem source, int units) =>
        source.GetTagReadonly(POWER_SOURCE_ITEM_ENERGY).GetInt() >= units;

    internal static void SetPowerSourceAt(GameItem source, int energy) =>
        source.ModifyTag(POWER_SOURCE_ITEM_ENERGY, tag => tag.SetInt(energy));

    internal static int TryRemoveEnergy(GameItem source, int amount, bool useBandwidth) =>
        throw new InvalidOperationException("fixture has no receivers");

    internal static void UpdateEnergyCreditSprite(GameItem source) { }
}

internal static class CurrentConverterHelper
{
    internal const string CURRENT_CONVERTER_ON_BOOL = "test_converter_on";
    internal const string CURRENT_CONVERTER_RATE_FLOAT = "test_converter_rate";
    internal static bool IsCurrentConverter(GameItem source) => false;
    internal static bool isNightCycle => throw new InvalidOperationException("fixture has only ordinary batteries");
    internal static float GetRate(GameItem source) => throw new InvalidOperationException("fixture has only ordinary batteries");
    internal static int ToCredits(int units, float rate) => throw new InvalidOperationException("fixture has only ordinary batteries");
    internal static bool CanSupply(GameItem source, int amount) => throw new InvalidOperationException("fixture has only ordinary batteries");
}

internal static class HypertechBatteryHelper
{
    internal static bool IsHypertechBattery(GameItem source) => false;
}

internal sealed record GridShape(int minX, int minY, int globalWidth = 1, int globalHeight = 2,
    bool flipped = false, int orientation = 0, byte cell = 1)
{
    internal int width => globalWidth;
    internal int height => globalHeight;
    internal GridShape Copy() => this with { };
    internal byte GetOutsideBounds() => 0;
    internal byte GetLocal(int x, int y) => cell;
    internal bool Intersects(GridShape other) => minX < other.minX + other.width && minX + width > other.minX &&
        minY < other.minY + other.height && minY + height > other.minY;
}

internal static class GridShapeCopy
{
    internal static GridShape Clone(this GridShape shape) => shape.Copy();
}

internal sealed class GridShapeBuilder
{
    private GridShape _shape;

    internal GridShapeBuilder(GridShape shape) => _shape = shape;

    internal GridShapeBuilder SetPosition(int x, int y)
    {
        _shape = _shape with { minX = x, minY = y };
        return this;
    }

    internal GridShape Build() => _shape;
    internal GridShape shape => _shape;
}

internal sealed class SlotMarker
{
    internal SlotMarker(GameInventory owner, GameItem? source = null, GameItem? stack = null, int capacity = 1, GridShape? shape = null) =>
        (inventory, item, targetItem, numTransfer, itemGridShape) = (owner, source, stack, capacity, shape ?? new(0, 0));
    internal readonly GameInventory inventory;
    internal readonly GameItem? targetItem;
    internal readonly GameItem? item;
    internal readonly int numTransfer;
    internal readonly GridShape itemGridShape;

    internal int TryAcceptOnce(int requested)
    {
        if (item == null || item.parentInventory != null) throw new InvalidOperationException("expected a detached root");
        var accepted = Math.Min(requested, Math.Min(numTransfer, item.unitCount));
        if (targetItem != null)
        {
            targetItem.unitCount += accepted;
            item.unitCount -= accepted;
        }
        else if (accepted == item.unitCount)
        {
            item.modifiedShape = itemGridShape;
            inventory.UncheckedAccept(item);
        }
        else throw new InvalidOperationException("unexpected split into an empty slot");
        return accepted;
    }
}

namespace ProbablyStolen.DigitalStorage.Platform.Identity
{
    internal enum NativeItemIdentityFailure { None, UnsupportedGraph }
    internal enum NativeItemIdentityReadStatus { Success, Unsupported }

    internal static class NativeItemIdentityReader
    {
        internal static (NativeItemIdentityReadStatus Status, NativeItemIdentityFailure Failure, ItemKey? Identity,
            string? Rule, string? At) Read(GameItem item) =>
            item.UnreadableAt is { } at
                ? (NativeItemIdentityReadStatus.Unsupported, NativeItemIdentityFailure.UnsupportedGraph, null, null, at)
                : (NativeItemIdentityReadStatus.Success, NativeItemIdentityFailure.None,
                    item.CanonicalIdentity ?? (item.ReadIdentityComponent is { } read
                        ? ItemKey.Of(item.identifier, "test_state", read())
                        : new ItemKey(item.identifier)),
                    null, null);

        internal static (NativeItemIdentityReadStatus Status, NativeItemIdentityFailure Failure, ItemKey? Identity,
            string? Rule, string? At) ReadFromSource(GameItem item, GameInventory? source, bool exact) => Read(item);

        internal static (string Rule, string At)[] FindAnomalies(ItemKey key) => Array.Empty<(string, string)>();
    }
}

namespace ProbablyStolen.DigitalStorage.Platform.Storage
{
    internal static class CellPageRestore
    {
        internal static bool IsApplied() => true;
        internal static Exception? TakeLastFailure() => throw new InvalidOperationException("unexpected restore audit");
    }

    // The source-linked storage service also compiles its drag paths. These tests do not model drag placement.
    internal sealed class InventoryDropTarget
    {
        private static InvalidOperationException Unsupported() => new("unexpected native drag target");
        internal GameInventory Inventory => throw Unsupported();
        internal GameItemElement? HoveredItem => throw Unsupported();
        internal IReadOnlyList<GameInventory> ItemInventories => throw Unsupported();
        internal InventoryDropTarget? ForSinglePlacement(long requested) => throw Unsupported();
        internal int? CenterFor(GridShape shape) => throw Unsupported();
        internal void RecordPlacement(string phase, GridShape? shape = null, int? center = null, SlotMarker? slot = null,
            int requestedUnits = 0, int moved = 0) => throw Unsupported();
        internal static bool IsSupportedItemInventory(GameInventory inventory, IReadOnlyList<GameInventory> all) => throw Unsupported();
        internal static bool IsUsable(GameInventory inventory, GameItemElement? item) =>
            inventory.Visible && !inventory.IsInsertLocked() && GeneralHelper.MayPlayerInsertInto(inventory);
        internal static bool IsItemTargetUsable(GameItemElement item, IReadOnlyList<GameInventory> all) => throw Unsupported();
    }
}
