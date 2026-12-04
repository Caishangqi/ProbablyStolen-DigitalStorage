using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.CompilerServices;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Events;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Logistics;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

internal sealed partial class HopperInterfaceItem
{
    internal const string SpriteKey = "hopper_interface";
    internal const string EnabledTag = "digital_storage.hopper_interface.output_enabled";
    private readonly ItemAppearance _appearance;
    private readonly MachineContentWindow _windows;
    private readonly ModText _text;
    private readonly StorageService _storage;
    private readonly NativeNetworkEvents _events;
    private readonly CategoryLog _log;
    private readonly Func<HopperInterfaceWindow> _createWindow;
    private long _operations;

    internal HopperInterfaceItem(ItemAppearance appearance, MachineContentWindow windows, ModText text,
        StorageService storage, NativeNetworkEvents events, CategoryLog log, Func<HopperInterfaceWindow> createWindow) =>
        (_appearance, _windows, _text, _storage, _events, _log, _createWindow) = (appearance, windows, text, storage, events, log, createWindow);

    internal GameItem Create()
    {
        _appearance.EnsureReady(SpriteKey);
        var machine = ItemDirectory.CreateEmptyItem(ItemId);
        try
        {
            _appearance.Apply(machine, SpriteKey, IoPortItem.Width, IoPortItem.Height);
            var ports = new HopperInterfacePorts(machine, _text, (intake, report) => Export(machine, intake, report));
            _windows.Attach(machine, additionalPanels: new[]
            {
                MachineHelper.Panel(_text.Get("hopper_interface_ports"), ports, HopperInterfacePorts.Role)
            });
            var window = _createWindow();
            ports.LayoutChanged = window.RefreshPanel;
            Action<string> reportSyncError = message => _log.Error("hopper_ports_sync_failed", message);
            void SyncPorts()
            {
                if (SaveManager.IsDecoding || machine.parentInventory == null || !GeneralHelper.IsItemOwned(machine)) return;
                if (machine.spritePath == IoPortItem.SpriteKey) _appearance.SetPreparedSprite(machine, SpriteKey);
                ports.Sync(reportSyncError);
            }
            var lastDeposit = CellRootPort.DepositSequence;
            var placed = false;
            machine.onSlotAddItemFunc += (_, _, _) =>
            {
                lastDeposit = CellRootPort.DepositSequence;
                placed = !SaveManager.IsDecoding;
                SyncPorts();
            };
            machine.contentWindow.openCallback += SyncPorts;
            window.BeforeOpen = SyncPorts;
            window.Attach(machine);
            machine.onOneSecondItemFunc += (_, _, _) =>
            {
                if (SaveManager.IsDecoding || !GeneralHelper.IsItemOwned(machine) || MapUIManager.Instance?.IsOutside == true) return;
                SyncPorts();
                if (!ports.Ready) return;
                var intakes = ports.EnabledIntakes.ToArray();
                var onAdd = lastDeposit != CellRootPort.DepositSequence && intakes.Any(HopperHelper.IsOnAdd) &&
                    _storage.ReceivedDepositSince(machine, lastDeposit);
                var pending = ports.Cargo.Where(item => BusItemExtractionGuard.Refusal(item) == null).ToList();
                var stored = pending.Count > 0 && _storage.Store(machine, pending,
                    new TransferOperation(++_operations, "hopper_interface", pending.Count)).StoredAmount > 0;
                // Consume our own deposit before notifying other machines. Their subsequent writes count next tick.
                lastDeposit = CellRootPort.DepositSequence;
                if (stored) _events.PostTransferRetry();
                ports.RefreshRecovery();
                var onMove = placed;
                placed = false;
                if (!onAdd && !onMove) return;
                foreach (var intake in intakes)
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

    internal static void SeedIntake(GameSlotInventory slot)
    {
        var intake = DirectoryMaster.Item(HopperHelper.INTAKE_ID) ?? throw new InvalidOperationException("Missing native intake.");
        try
        {
            GeneralHelper.SetItemOwned(intake);
            intake.ModifyTag(HopperHelper.FILTER_MODE_INT, tag => tag.Enable().SetInt(HopperHelper.FILTER_ALLOW));
            if (!slot.UncheckedAccept(intake)) throw new InvalidOperationException("Cannot place the built-in intake.");
        }
        finally { if (intake.parentInventory == null) intake.Destroy(); }
    }

    internal static bool Enabled(GameItem? intake) => intake?.IsTag(EnabledTag) == true && intake.GetTagReadonly(EnabledTag).GetBool();

    internal static Func<string, bool>? ReadExportFilter(GameItem intake)
    {
        if (!Enabled(intake)) return null;
        var mode = HopperHelper.GetFilterMode(intake);
        if (mode == HopperHelper.FILTER_ALL) return IsCargoId;

        var listed = new HashSet<string>(HopperHelper.GetFilterList(intake).Where(IsCargoId), StringComparer.Ordinal);
        return mode switch
        {
            HopperHelper.FILTER_BLOCK => id => IsCargoId(id) && !listed.Contains(id),
            HopperHelper.FILTER_ALLOW when listed.Count > 0 => listed.Contains,
            _ => null
        };

        static bool IsCargoId(string id) => id != HopperHelper.INTAKE_ID && id != HopperHelper.OUTLET_ID;
    }

    private int Export(GameItem machine, GameItem intake, Action<string> report)
    {
        if (SaveManager.IsDecoding || !GeneralHelper.IsItemOwned(machine, intake) || !Enabled(intake)) return 0;
        var timer = Stopwatch.StartNew();
        var operation = new TransferOperation(++_operations, "hopper_export", HopperExport.MaxUnitsPerActivation);
        long lookupMs = 0;
        try
        {
            if (ReadExportFilter(intake) is not { } matches) return Skipped("hopper_interface_need_allowlist");
            // Pairing belongs to the native hopper UI. HopperHelper.Link writes outlet.GetUniqueID()
            // to the intake's LINK_INT, Unlink clears it, and FindOutlet resolves it in the player's store.
            // Recheck that same link during delivery in case a native callback unpairs or redirects the intake.
            var outlet = HopperHelper.FindOutlet(intake);
            lookupMs = timer.ElapsedMilliseconds;
            if (outlet?.parentInventory is not { } target ||
                GraphUtils.FindParentEquals(target, machine)) return Skipped("hopper_interface_need_outlet");
            var destination = target is HopperInterfacePorts.OutletRow row ? row.Buffer : target;
            var moved = _storage.ExportHopperItems(machine, destination, matches, HopperHelper.GetKeep(intake),
                () => ReferenceEquals(outlet.parentInventory, target) && HopperHelper.IsOutlet(outlet) && Enabled(intake) &&
                    intake.GetTagReadonly(HopperHelper.LINK_INT).GetInt() == outlet.uniqueId &&
                    GeneralHelper.IsItemOwned(machine, intake) && GeneralHelper.IsItemOwned(outlet),
                out var unavailable, operation);
            if (moved == 0) return Skipped(unavailable ?? "hopper_interface_no_transfer");
            _events.PostTransferRetry();
            report(_text.Get("hopper_interface_moved", moved));
            _log.Verbose("hopper_export", $"intake={intake.uniqueId} outlet={outlet.uniqueId} moved={moved}");
            return moved;
        }
        catch (Exception error)
        {
            _log.Error("hopper_export_failed", $"operation={operation.Id} unowned={operation.Unowned} error={operation.ExceptionType ?? error.GetType().Name} {error.Message}");
            report(_text.Get("hopper_interface_failed"));
            return 0;
        }
        finally
        {
            if (timer.ElapsedMilliseconds >= 1000)
                _log.Warning("hopper_export_slow", $"intake={intake.uniqueId} outlet_lookup_ms={lookupMs} total_ms={timer.ElapsedMilliseconds}");
        }

        int Skipped(string reason)
        {
            report(_text.Get(reason));
            _log.Verbose("hopper_export", $"intake={intake.uniqueId} reason={reason}");
            return 0;
        }
    }
}

/// <summary>Routes native hopper activations for the fixed export slots of each live interface.</summary>
public static class HopperInterfaceRoutes
{
    private static readonly ConditionalWeakTable<GameInventory, Func<GameItem, int>> Routes = new();
    internal static void Register(GameInventory slot, Func<GameItem, int> export) => Routes.Add(slot, export);

    /// <summary>Handles the native manual, scheduled and outlet-triggered entry point using the game's transfer guard.</summary>
    public static bool TryRun(GameItem intake, ref bool transferring, out int moved)
    {
        moved = 0;
        if (intake?.parentInventory is not GameSlotInventory slot || !ReferenceEquals(slot.childItem, intake) ||
            !Routes.TryGetValue(slot, out var export)) return false;
        if (transferring || MapUIManager.Instance?.IsOutside == true) return true;
        transferring = true;
        try { moved = export(intake); }
        finally { transferring = false; }
        return true;
    }
}
