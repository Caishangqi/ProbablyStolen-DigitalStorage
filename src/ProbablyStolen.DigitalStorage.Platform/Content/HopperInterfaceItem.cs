using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Events;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Logistics;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

internal sealed partial class HopperInterfaceItem
{
    internal const int BasePairs = 4;
    internal const int PairsPerModule = 2;
    internal const int MaximumModules = 4;
    internal static int ActivePairs(int moduleCount) =>
        BasePairs + PairsPerModule * Math.Clamp(moduleCount, 0, MaximumModules);
    internal const string EnabledTag = "digital_storage.hopper_interface.output_enabled";
    private readonly ItemAppearance _appearance;
    private readonly MachineContentWindow _windows;
    private readonly ModText _text;
    private readonly StorageService _storage;
    private readonly NativeNetworkEvents _events;
    private readonly CategoryLog _log;
    private long _operations;

    internal HopperInterfaceItem(ItemAppearance appearance, MachineContentWindow windows, ModText text,
        StorageService storage, NativeNetworkEvents events, CategoryLog log) =>
        (_appearance, _windows, _text, _storage, _events, _log) = (appearance, windows, text, storage, events, log);

    internal GameItem Create()
    {
        _appearance.EnsureReady(IoPortItem.SpriteKey);
        var machine = ItemDirectory.CreateEmptyItem(ItemId);
        try
        {
            // The IO Port sprite is the placeholder for the interface.
            _appearance.Apply(machine, IoPortItem.SpriteKey, IoPortItem.Width, IoPortItem.Height);
            // Native save indexes follow tab order. The first tab exposes the original buffer and four slots
            // in their original order. All expansion inventories exist during decoding, even when offline.
            var tabs = new MachineryTabs();
            var banks = new List<HopperInterfaceBank>();
            for (var stage = 0; stage <= MaximumModules; stage++)
            {
                var first = stage == 0 ? 0 : ActivePairs(stage - 1);
                var count = ActivePairs(stage) - first;
                var bank = new HopperInterfaceBank(machine, first, count, _text, intake => Export(machine, intake));
                banks.Add(bank);
                tabs.AddTab(bank.Caption(false), bank.Page);
            }
            _windows.Attach(machine, moduleTypes: IOBusItem.ModuleTypes, additionalPanels: new[]
            {
                MachineHelper.Panel(_text.Get("hopper_interface_ports"), tabs, "hopper_ports")
            });
            var modules = MachineHelper.GetModuleInv(machine) ?? throw new InvalidOperationException("Missing interface module bay.");
            var active = -1;
            void SyncBanks()
            {
                if (SaveManager.IsDecoding || machine.parentInventory == null || !GeneralHelper.IsItemOwned(machine)) return;
                var pairs = ActivePairs(BusModuleFactory.SlotExpansionCount(machine));
                if (pairs == active) return;
                active = -1;
                for (var stage = 0; stage < banks.Count; stage++)
                {
                    var bank = banks[stage];
                    var available = bank.First < pairs;
                    bank.SetAvailable(available);
                    tabs.SetCaption(stage, bank.Caption(available));
                }
                active = pairs;
            }
            modules.onSlotAddItemEndFunc += (_, _, _) => SyncBanks();
            modules.onSlotRemoveItemEndFunc += (_, _, _) => SyncBanks();
            var lastDeposit = CellRootPort.DepositSequence;
            var placed = false;
            machine.onSlotAddItemFunc += (_, _, _) =>
            {
                lastDeposit = CellRootPort.DepositSequence;
                placed = !SaveManager.IsDecoding;
                SyncBanks();
            };
            machine.contentWindow.openCallback += () =>
            {
                SyncBanks();
                foreach (var bank in banks) bank.RefreshButtons();
            };
            machine.onOneSecondItemFunc += (_, _, _) =>
            {
                if (SaveManager.IsDecoding || !GeneralHelper.IsItemOwned(machine) || MapUIManager.Instance?.IsOutside == true) return;
                SyncBanks();
                var pending = banks.SelectMany(bank => bank.Cargo).Where(item => BusItemExtractionGuard.Refusal(item) == null).ToList();
                if (pending.Count > 0 && _storage.Store(machine, pending,
                    new TransferOperation(++_operations, "hopper_interface", pending.Count)).StoredAmount > 0)
                    _events.PostTransferRetry();

                var sequence = CellRootPort.DepositSequence;
                var intakes = banks.Where(bank => bank.Available).SelectMany(bank => bank.EnabledIntakes);
                var onAdd = lastDeposit != sequence && intakes.Any(HopperHelper.IsOnAdd) &&
                    _storage.ReceivedDepositSince(machine, lastDeposit);
                lastDeposit = sequence;
                var onMove = placed;
                placed = false;
                if (!onAdd && !onMove) return;
                foreach (var intake in intakes.ToArray())
                    if ((onAdd && HopperHelper.IsOnAdd(intake)) || (onMove && HopperHelper.IsOnMove(intake)))
                        HopperHelper.RunAndRecord(intake);
            };
            return machine;
        }
        catch
        {
            machine.Destroy();
            throw;
        }
    }

    internal static void Seed(string id, GameInventory inventory)
    {
        var hopper = DirectoryMaster.Item(id) ?? throw new InvalidOperationException("Missing native hopper: " + id);
        try
        {
            GeneralHelper.SetItemOwned(hopper);
            if (inventory is GameGridInventory grid)
            {
                if (grid.TryFindOneValidInventorySlot(hopper)?.TryAcceptOnce(1) != 1)
                    throw new InvalidOperationException("Cannot place the built-in outlet.");
            }
            else
            {
                hopper.ModifyTag(HopperHelper.FILTER_MODE_INT, t => t.Enable().SetInt(HopperHelper.FILTER_ALLOW));
                if (!inventory.UncheckedAccept(hopper)) throw new InvalidOperationException("Cannot place the built-in intake.");
            }
        }
        finally { if (hopper.parentInventory == null) hopper.Destroy(); }
    }

    internal static bool Enabled(GameItem? intake) => intake?.IsTag(EnabledTag) == true && intake.GetTagReadonly(EnabledTag).GetBool();

    internal static HashSet<string>? ReadExportFilter(GameItem intake)
    {
        if (!Enabled(intake) || HopperHelper.GetFilterMode(intake) != HopperHelper.FILTER_ALLOW) return null;
        var allowed = new HashSet<string>(HopperHelper.GetFilterList(intake), StringComparer.Ordinal);
        allowed.Remove(HopperHelper.INTAKE_ID);
        allowed.Remove(HopperHelper.OUTLET_ID);
        return allowed.Count == 0 ? null : allowed;
    }

    private int Export(GameItem machine, GameItem intake)
    {
        if (SaveManager.IsDecoding || !GeneralHelper.IsItemOwned(machine, intake) || ReadExportFilter(intake) is not { } allowed ||
            HopperHelper.FindOutlet(intake) is not { } outlet ||
            outlet.parentInventory is not { } target || GraphUtils.FindParentEquals(target, machine)) return 0;
        try
        {
            var moved = _storage.ExportHopperStack(machine, target, allowed, HopperHelper.GetKeep(intake),
                () => ReferenceEquals(outlet.parentInventory, target) && HopperHelper.IsOutlet(outlet) && Enabled(intake) &&
                    GeneralHelper.IsItemOwned(machine, intake) && GeneralHelper.IsItemOwned(outlet));
            if (moved > 0) _events.PostTransferRetry();
            return moved;
        }
        catch (Exception error)
        {
            _log.Error("hopper_export_failed", $"Hopper interface transfer failed ({error.GetType().Name}: {error.Message}).");
            return 0;
        }
    }
}

/// <summary>Routes native hopper activations for the fixed export slots of each live interface.</summary>
public static class HopperInterfaceRoutes
{
    private static readonly ConditionalWeakTable<GameInventory, Func<GameItem, int>> Routes = new();
    internal static void Register(GameInventory slot, Func<GameItem, int> export) => Routes.Add(slot, export);

    /// <summary>Handles an interface intake inside the native transfer guard. Other hoppers follow the game's route.</summary>
    public static bool TryExport(GameItem intake, out int moved)
    {
        moved = 0;
        if (intake?.parentInventory is not GameSlotInventory slot || !ReferenceEquals(slot.childItem, intake) ||
            !Routes.TryGetValue(slot, out var export)) return false;
        moved = export(intake);
        return true;
    }
}
