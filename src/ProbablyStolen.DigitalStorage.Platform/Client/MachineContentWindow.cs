using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Application.Events;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Common.Ports;
using ProbablyStolen.DigitalStorage.Platform.Energy;
using ProbablyStolen.DigitalStorage.Platform.Events;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Network;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Client;

internal sealed class MachineContentWindow
{
    /// <summary>The role of the cell bay panel, shown on the drive home page.</summary>
    internal const string CellsPanelRole = "cells";
    internal const string ModuleNoticeRole = "module_unavailable";

    private readonly ModText _text;
    private readonly GridNetworkPowerCoordinator _networkPower;
    private readonly NativeNetworkEvents _events;
    private readonly NativeItemWindows _windows;

    internal MachineContentWindow(ModText text, GridNetworkPowerCoordinator networkPower, NativeNetworkEvents events, NativeItemWindows windows)
    {
        _text = text;
        _networkPower = networkPower;
        _events = events ?? throw new ArgumentNullException(nameof(events));
        _windows = windows;
    }

    internal void Attach(GameItem machine, GridPixelElement? cellBays = null,
        bool acceptsBattery = false, bool consumesNetworkPower = false,
        string[]? moduleTypes = null, IReadOnlyList<MachineryPanel>? additionalPanels = null, int[]? displayOrder = null)
    {
        var battery = new GameSlotInventory();
        var modules = new GameGridInventory(MachineHelper.DEFAULT_MODULE_BAY_CONFIG, MachineHelper.DEFAULT_MODULE_BAY_WIDTH);
        var power = MachineHelper.PowerPanel(battery);
        var panels = new List<MachineryPanel>
        {
            power,
            MachineHelper.Panel(_text.Get("modules_panel"), modules, NativeMachinePage.ModuleRole)
        };
        if (cellBays != null)
        {
            panels.Add(MachineHelper.Panel(_text.Get("cells_panel"), cellBays, CellsPanelRole));
        }
        if (additionalPanels != null) panels.AddRange(additionalPanels);
        var nativePanels = new HashSet<MachineryPanel>(panels.Where(panel => !panel.isHidden));
        var moduleNotice = NativeControlFactory.Text(_text.Get("terminal_modules_unavailable"));
        panels.Add(MachineHelper.Panel(null, moduleNotice, ModuleNoticeRole).SetHidden(true));
        var row = new MachineryPanelRow(panels.ToArray());
        var window = new MachinePixelWindow(_windows, row, displayOrder, panel => nativePanels.Contains(panel) &&
            panel.role != ModuleNoticeRole && (panel != power || acceptsBattery || battery.childItem != null));
        machine.SetContentWindow(window);
        window.RestoreInitialPanels();
        MachineryHelper.InitMachinery(machine);
        machine.EnableTag(MachineHelper.STANDARD_MACHINE_TAG);
        // Classified like vanilla machines: no nesting in containers, counted as machinery when bought.
        machine.SetGameItemType("MACHINE");
        if (acceptsBattery)
        {
            MachineHelper.SetupBatterySlot(battery, machine);
            _events.AttachSlot(battery, NetworkChangeReason.BatteryChanged, NetworkChangeReason.BatteryChanged);
            battery.onSlotAddItemEndFunc += (_, _, _) => _networkPower.OnBatteryAttached(machine);
            battery.onToggleSlotItemFunc += (source, _, _) =>
            {
                if (NativeControllerSlot.IsConverter(source) && CurrentConverterHelper.IsOn(source))
                    _networkPower.QueueRefill(machine);
            };
            battery.onSlotRemoveItemEndFunc += (_, _, _) =>
            {
                _networkPower.CancelRefill(machine);
                _networkPower.ForgetCharge(machine);
            };
        }
        else
        {
            // Saves restore child items by breadth-first inventory position and MachineHelper reads the battery at
            // position 0 and modules at 1 (SaveManager.EncodeNode/MachineHelper.GetModuleInv),
            // so the slot stays and is only hidden. A legacy battery keeps it visible until the player removes it.
            battery.mayInventoryAddItemFunc = (_, _) => false;
            battery.maxSlotAddItemFunc = (_, _, _) => 0;
            battery.maxSlotAmountItemFunc = (_, _, _) => 0;
            void SyncPowerPanel()
            {
                if (!NativeMachinePageHost.IsPage(window)) power.SetHidden(battery.childItem == null);
            }
            machine.contentWindow.openCallback += SyncPowerPanel;
            battery.onSlotRemoveItemEndFunc += (_, _, _) => SyncPowerPanel();
            SyncPowerPanel();
        }

        // Null keeps the native default, which accepts universal modules only.
        MachineHelper.SetupModuleBay(modules, machine, null, moduleTypes);
        // The game recalculates the machine's draw when a module moves, so the signal follows its callbacks.
        if (acceptsBattery)
            _events.AttachSlot(modules, NetworkChangeReason.ModulesChanged, NetworkChangeReason.ModulesChanged);
        ModuleBayExpansionHooks.Initialize(machine);
        machine.mayStackItemFunc = (_, _) => false;
        machine.maxSlotAmountItemFunc = (_, _, _) => 1;
        if (NativeNetworkScanner.IsNetworkMachine(machine))
        {
            _networkPower.TrackMachine(machine);
            foreach (var inventory in GraphUtils.FindChildrenType<GameInventory>(machine))
            {
                // Shape validation follows these callbacks, so the next lookup reads the settled footprint.
                inventory.onSlotAddItemEndFunc += (_, _, _) => _networkPower.RefreshPlacement(machine);
                inventory.onSlotRemoveItemEndFunc += (_, _, _) => _networkPower.RefreshPlacement(machine);
            }
        }
        _events.AttachMachine(machine);
        if (acceptsBattery)
        {
            machine.onSlotAddItemFunc += (item, _, _) => _networkPower.QueueRefill(item);
            machine.onSlotRemoveItemFunc += (item, _, _) => _networkPower.CancelRefill(item);
        }
        if (consumesNetworkPower)
        {
            // The same callback native shop machines draw their nightly power in (MachineHelper.TryDrawCyclePower).
            machine.onCycleEndSlotItemFunc += (_, _, _) => _networkPower.OnControllerCycleEnd(machine);
            // Multicast delegates run in subscription order, so the signal follows this night's settlement.
            machine.onCycleEndSlotItemFunc += (_, _, _) =>
            {
                if (NativeNetworkScanner.CanAccessGrid(machine)) _events.Post(NetworkChangeReason.PowerCycle);
            };
        }

        var lifecycle = new MachineContentLifecycle(new NativeMachineContents(machine));
        void RestoreModules() => lifecycle.RestoreIfReady(SaveManager.IsDecoding);
        machine.contentWindow.openCallback += RestoreModules;
        window.ModUiDisabled += () => window.openCallback -= RestoreModules;
        machine.onOneSecondItemFunc += (_, _, _) =>
        {
            if (NativeNetworkScanner.CanAccessGrid(machine)) lifecycle.RestoreIfReady(SaveManager.IsDecoding);
        };

        // Loading restores the saved name. The content callback updates it on load, while this callback keeps the
        // currently displayed title aligned with the localized name and preserves CUSTOM_NAME_TAG precedence.
        machine.contentWindow.openCallback += () =>
        {
            machine.contentWindow.SetTitle(machine.GetDisplayName(preferCustomName: true));
            MachineryTitleFit.Fit(machine.contentWindow, Array.Empty<int>());
        };
    }

    private sealed class NativeMachineContents : IMachineContentsPort
    {
        private readonly GameItem _machine;

        internal NativeMachineContents(GameItem machine)
        {
            _machine = machine;
        }

        public void RestoreModules()
        {
            MachineHelper.LoadUpgrade(_machine);
            MachineHelper.OnLoad(_machine);
        }
    }
}
