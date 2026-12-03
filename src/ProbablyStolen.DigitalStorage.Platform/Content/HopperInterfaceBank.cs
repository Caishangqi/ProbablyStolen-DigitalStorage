using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

/// <summary>One permanent save page. Four pairs are standard; each later page holds two expansion pairs.</summary>
internal sealed class HopperInterfaceBank
{
    private readonly ModText _text;
    private readonly GameGridInventory _buffer = new(8, 6);
    private readonly GameSlotInventory[] _slots;
    private readonly MachineryButton[] _buttons;
    private bool _seeding;
    private bool _initialized;

    internal HopperInterfaceBank(GameItem machine, int first, int count, ModText text, Func<GameItem, int> export)
    {
        (First, _text) = (first, text);
        _buffer.EnableTag(HopperHelper.NO_HOPPER_INVENTORY_TAG);
        _buffer.overrideLockInsert = true;
        _buffer.mayInventoryAddItemFunc = (item, _) => _seeding || (Available && GeneralHelper.IsItemOwned(machine) &&
            !HopperHelper.IsHopper(item) && StoreAdmission.Refusal(item) == null);
        // An inactive outlet loses its native routing tag, but is still a fixed part of the machine.
        _buffer.mayInventoryRemoveItemFunc = (item, _) => !IsFixedOutlet(item);
        _buffer.maxSlotRemoveItemFunc = (item, _, _) => IsFixedOutlet(item) ? 0 : item.unitCount;
        _slots = new GameSlotInventory[count];
        _buttons = new MachineryButton[count];
        var rows = new PixelElement[count + 1];
        rows[0] = new MachineryText(text.Get("hopper_interface_send"));
        for (var i = 0; i < count; i++)
        {
            var slot = _slots[i] = new GameSlotInventory(2, 2) { overrideLockInsert = true };
            slot.mayInventoryRemoveItemFunc = (_, _) => false;
            slot.maxSlotRemoveItemFunc = (_, _, _) => 0;
            var button = _buttons[i] = new MachineryButton();
            button.SetCallback(() =>
            {
                if (Available && GeneralHelper.IsItemOwned(machine) && slot.childItem is { } intake)
                {
                    var enable = !HopperInterfaceItem.Enabled(intake);
                    intake.ModifyTag(HopperInterfaceItem.EnabledTag, t => t.Enable().SetBool(enable));
                    RefreshButtons();
                }
            });
            HopperInterfaceRoutes.Register(slot, intake => Available ? export(intake) : 0);
            rows[i + 1] = MachineryStack.Horizontal(MachineHelper.WrapInIntake(slot), button);
        }

        // CollectStorage visits the buffer before the output slots, as in the original four-pair machine.
        Page = MachineryStack.Horizontal(
            MachineryStack.Vertical(new MachineryText(text.Get("hopper_interface_receive")), MachineHelper.WrapInIntake(_buffer)),
            MachineryStack.Vertical(rows));
        RefreshButtons();
    }

    internal PixelElement Page { get; }
    internal int First { get; }
    internal bool Available { get; private set; }
    internal IEnumerable<GameItem> Cargo => _buffer.childItems.Where(item => !IsFixedOutlet(item) && !HopperHelper.IsHopper(item));
    internal IEnumerable<GameItem> EnabledIntakes => _slots.Select(slot => slot.childItem).Where(HopperInterfaceItem.Enabled);

    internal string Caption(bool available)
    {
        var range = $"{First + 1}–{First + _slots.Length}";
        return available ? range : _text.Get("hopper_interface_locked", range);
    }

    internal void RefreshButtons()
    {
        for (var i = 0; i < _slots.Length; i++)
        {
            var enabled = Available && HopperInterfaceItem.Enabled(_slots[i].childItem);
            _buttons[i].SetText(_text.Get(enabled ? "hopper_interface_on" : "hopper_interface_off", First + i + 1));
            if (Available && GamePatchStatus.IsActive(GameFeature.HopperInterfaceExport)) _buttons[i].Enable();
            else _buttons[i].Disable();
        }
    }

    internal void SetAvailable(bool available)
    {
        if (_initialized && Available == available) return;
        _initialized = false;
        Available = false;
        _buffer.overrideLockInsert = !available;
        var outlets = _buffer.childItems.Where(IsFixedOutlet).ToArray();
        foreach (var outlet in outlets) SetRouting(outlet, HopperHelper.OUTLET_TAG, available);
        foreach (var slot in _slots)
        {
            if (slot.childItem is not { } intake) continue;
            SetRouting(intake, HopperHelper.INTAKE_TAG, available);
        }
        if (available)
        {
            _seeding = true;
            try
            {
                for (var n = outlets.Length; n < _slots.Length; n++) HopperInterfaceItem.Seed(HopperHelper.OUTLET_ID, _buffer);
                foreach (var slot in _slots)
                    if (slot.childItem == null) HopperInterfaceItem.Seed(HopperHelper.INTAKE_ID, slot);
            }
            catch
            {
                _buffer.overrideLockInsert = true;
                throw;
            }
            finally { _seeding = false; }
        }
        Available = available;
        _initialized = true;
        RefreshButtons();
    }

    private static bool IsFixedOutlet(GameItem item) => item.identifier == HopperHelper.OUTLET_ID;

    private static void SetRouting(GameItem item, string tag, bool available)
    {
        if (available) GeneralHelper.SetItemOwned(item);
        SetRoutingTags(item.state, tag, available);
        item.ValidateShapeState();
    }

    internal static void SetRoutingTags(TagSystem state, string role, bool available)
    {
        if (available) state.EnableTag(role);
        else
        {
            state.DisableTag(role);
            if (role == HopperHelper.INTAKE_TAG) state.DisableTag(HopperInterfaceItem.EnabledTag);
        }
    }
}
