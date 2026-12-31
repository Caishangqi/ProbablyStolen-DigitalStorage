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
    internal readonly GameSlotInventory afterhourPocketSlotInvLeft = new();
    internal readonly GameSlotInventory afterhourPocketSlotInvRight = new();
    internal GameGridInventory? stashHolderElement { get; set; }
    internal GameInventory? hirelingInv => null;
    internal EmporiumEntry(GameGridInventory inventory, GameGridInventory? counter = null) =>
        (invElement, backInvinvElement) = (inventory, counter!);
    internal Func<List<GameItem>>? ScanItems { get; set; }
    internal List<GameItem> GetAllItems() =>
        (ScanItems ?? throw new InvalidOperationException("unexpected load audit"))();
#nullable disable annotations
    internal readonly GameGridInventory backInvinvElement = null;
#nullable restore annotations
    internal readonly GameGridInventory? frontInvinvElement = null;
    internal readonly GameSlotInventory? docInvElement = null;
    internal GameInventory? showcaseElement;
    internal GameInventory? hiddenElement = null;
    internal GameItem? selectedBackpack = null;
    internal GameSlotInventory? trashInvElement { get; set; }
    internal readonly GameSlotInventory? cassettePlayerElement = null;
    internal readonly GameInventory? swapBufferElement = null;
    internal readonly GameInventory? soldElement = null;
    internal readonly GameInventory? bazarLeftinvElement = null;
    internal readonly GameGridInventory? backInvinvElementCounter = null;
    internal readonly GameInventory? responseInventory = null;
    internal readonly GameInventory? responseInventoryClosable = null;
    internal readonly GameInventory? drainInvElement = null;
    internal readonly GameInventory? faucetElement = null;
    internal GraphNodeStorage? afterhourWindow = null;
    internal readonly GraphNodeStorage? vendingFountainElement = null;
    internal readonly GraphNodeStorage? vendingMachineElement = null;
}

internal sealed class MapUIManager
{
    internal static MapUIManager? Instance { get; set; }
    internal bool IsOutside { get; set; }
}

public sealed class PlayerStore
{
    internal static PlayerStore? Instance { get; set; }
    internal static bool HasInstance => Instance != null;
    internal Func<bool, List<GameItem>>? ScanItems { get; set; }
    internal List<GameItem> FindAllItem(bool isOwn = true) =>
        (ScanItems ?? throw new InvalidOperationException("unexpected owned-item scan"))(isOwn);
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
    internal static GameInventory? GetModuleInv(GameItem machine) => machine.ModuleInventory;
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
        if (CurrentConverterHelper.IsCurrentConverter(source)) return CurrentConverterHelper.Supply(source, units);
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

    internal static int TryRemoveEnergy(GameItem source, int amount, bool useBandwidth)
    {
        if (source.identifier != "receiver" || useBandwidth) throw new InvalidOperationException("unexpected fixture draw");
        var tag = source.GetTagReadonly(POWER_SOURCE_ITEM_ENERGY);
        var taken = Math.Min(amount, tag.GetInt());
        return DrawPowerSource(source, taken) ? taken : 0;
    }

    internal static void UpdateEnergyCreditSprite(GameItem source) { }
}

internal sealed class EndOfDayUIManager
{
    internal static EndOfDayUIManager? Instance { get; set; }
    internal bool IsOpen { get; set; }
}

internal sealed class StoreUIManager
{
    internal static StoreUIManager? Instance { get; set; }
    internal List<string> Notices { get; } = new();
    internal void Notify(string message) => Notices.Add(message);
    internal SavingText savingTMP { get; } = new();

    internal sealed class SavingText
    {
        internal SavingObject gameObject { get; } = new();
    }

    internal sealed class SavingObject
    {
        internal bool activeSelf { get; set; }
    }
}

public static class ReactorHelper
{
    private static int storeEnergyFrame = -1;
    private static int _quoted;

    internal static int Actual { get; set; }
    internal static int DrawLimit { get; set; } = int.MaxValue;

    public static int GetStoreEnergy()
    {
        if (storeEnergyFrame == 1) return _quoted;
        storeEnergyFrame = 1;
        return _quoted = Actual;
    }

    internal static void Draw(int amount)
    {
        var drawn = Math.Min(Math.Min(Actual, amount), DrawLimit);
        if (drawn == 0) return;
        Actual -= drawn;
        storeEnergyFrame = -1;
    }

    internal static void Reset()
    {
        (Actual, DrawLimit, storeEnergyFrame) = (0, int.MaxValue, -1);
    }
}

internal static class CurrentConverterHelper
{
    internal const string CURRENT_CONVERTER_ON_BOOL = "test_converter_on";
    internal const string CURRENT_CONVERTER_RATE_FLOAT = "test_converter_rate";
    internal static bool IsCurrentConverter(GameItem source) => source.identifier == "current_converter";
    internal static bool isNightCycle { get; set; }
    internal static float GetRate(GameItem source) => 1.5f;
    internal static int ToCredits(int units, float rate) => (int)Math.Ceiling(units * rate);
    internal static bool CanSupply(GameItem source, int amount) => source.GetTagReadonly(CURRENT_CONVERTER_ON_BOOL).GetBool() &&
        (isNightCycle || PlayerStore.Instance!.playerCash >= ToCredits(Math.Max(0, amount - ReactorHelper.GetStoreEnergy()), GetRate(source)));

    internal static bool Supply(GameItem source, int amount)
    {
        if (!CanSupply(source, amount)) return false;
        if (isNightCycle) return true;
        var billed = Math.Max(0, amount - ReactorHelper.GetStoreEnergy());
        ReactorHelper.Draw(amount - billed);
        PlayerStore.Instance!.playerCash -= ToCredits(billed, GetRate(source));
        source.AfterPowerDraw?.Invoke();
        return true;
    }
}

internal static class HypertechBatteryHelper
{
    internal static bool IsHypertechBattery(GameItem source) => source.identifier == "hypertech_battery";
}

internal sealed record GridShape(int minX, int minY, int globalWidth = 1, int globalHeight = 2,
    bool flipped = false, int orientation = 0, byte cell = 1)
{
    internal int width => globalWidth;
    internal int height => globalHeight;
    internal int maxX => minX + globalWidth - 1;
    internal int maxY => minY + globalHeight - 1;
    internal GridShape Copy() => this with { };
    internal byte GetOutsideBounds() => 0;
    internal byte Get(int x, int y) => x < minX || x > maxX || y < minY || y > maxY ? (byte)0 : cell;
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
    internal Action<GameItem, int>? SetUnitCount { get; set; }

    internal int TryAcceptOnce(int requested)
    {
        if (item == null || item.parentInventory != null) throw new InvalidOperationException("expected a detached root");
        var accepted = Math.Min(requested, Math.Min(numTransfer, item.unitCount));
        if (targetItem != null)
        {
            if (SetUnitCount is { } setUnits) setUnits(targetItem, targetItem.unitCount + accepted);
            else targetItem.unitCount += accepted;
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
            string? Rule, string? At) ReadExact(GameItem item) => Read(item);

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
