using System;
using System.Collections.Generic;
using System.Linq;
using ProbablyStolen.DigitalStorage.Common.Application.Transfers;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Compatibility;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.Platform.Content;

/// <summary>Displays one intake row and a shared receiving grid. Storage indices stay stable across layouts and saves.</summary>
internal sealed class HopperInterfacePorts : MachineryStack, MachineryContainer
{
    internal const string Role = "hopper_ports";
    internal const int Rows = 10;
    internal const int PairCount = 4;
    // Native saves restore CollectStorage entries by position. The expansion preview used five
    // banks of [reserve, intake slots] with 4/2/2/2/2 intakes, then the buffer and outlet row.
    // Keep those entries and decode them at their widest saved width before restoring the live
    // eight-column layout. Removing even an empty bank shifts later inventories and their cargo.
    // Only the first four pairs can route. A reserve with displaced cargo is exposed for recovery.
    private const int LegacyStages = 5;
    private const int LegacyPairsPerStage = 2;
    private const int LegacyPairs = PairCount + (LegacyStages - 1) * LegacyPairsPerStage;
    private const string PortTag = "digital_storage.hopper_interface.port";
    private const int HopperWidth = 2;
    internal const int BufferColumns = PairCount * HopperWidth;
    private const int LegacyColumns = PairCount + LegacyPairs;
    private readonly GameGridInventory _buffer = new(LegacyColumns, Rows);
    private readonly OutletRow _outletRow;
    private readonly GameGridInventory[] _reserves = new GameGridInventory[LegacyStages];
    private readonly GameSlotInventory[] _slots = new GameSlotInventory[LegacyPairs];
    private readonly MachineryButton[] _buttons = new MachineryButton[PairCount];
    private readonly GameItem?[] _outlets = new GameItem?[LegacyPairs];
    private readonly List<GraphNodeStorage> _storage = new();
    private readonly MachineryStack _recovery;
    private readonly ModText _text;
    private readonly PortSync _sync = new();
    internal bool Ready => _sync.Ready;
    internal Action? LayoutChanged;

    internal HopperInterfacePorts(GameItem machine, ModText text, Func<GameItem, Action<string>, int> export)
    {
        _text = text;
        _outletRow = new OutletRow(_buffer);
        LockOutlets(_outletRow);
        _outletRow.overrideLockInsert = true;
        var inputs = new MachineryStack(vertical: false, gap: 0);
        var tabs = new MachineryTabs();
        for (var stage = 0; stage < _reserves.Length; stage++)
        {
            // Earlier saves interleave each 8x6 receiving grid and its permanent intake slots.
            var reserve = _reserves[stage] = new GameGridInventory(LegacyColumns, Rows);
            LockOutlets(reserve);
            reserve.overrideLockInsert = true;
            _storage.Add(reserve);
            tabs.AddTab((stage + 1).ToString(), MachineHelper.WrapInIntake(reserve));
            var first = FirstLegacySlot(stage);
            for (var i = first; i < FirstLegacySlot(stage + 1); i++)
            {
                var index = i;
                var slot = _slots[i] = new GameSlotInventory(HopperWidth, HopperWidth) { overrideLockInsert = true };
                slot.mayInventoryRemoveItemFunc = (_, _) => false;
                slot.maxSlotRemoveItemFunc = (_, _, _) => 0;
                _storage.Add(slot);
                if (i >= PairCount)
                {
                    ((PixelElement)slot).SetRenderingParent(this);
                    slot.handler.gameObject.SetActive(false);
                    continue;
                }
                var button = _buttons[i] = new MachineryButton(width: 32, height: 13);
                button.SetCallback(() =>
                {
                    if (!Ready || !GeneralHelper.IsItemOwned(machine) || slot.childItem is not { } intake) return;
                    var enabled = !HopperInterfaceItem.Enabled(intake);
                    intake.ModifyTag(HopperInterfaceItem.EnabledTag, tag => tag.Enable().SetBool(enabled));
                    button.SetDescription(string.Empty);
                    RefreshButton(index);
                });
                HopperInterfaceRoutes.Register(slot, intake => Ready ? export(intake, message => button.SetDescription(message)) : 0);
                inputs.Add(MachineryStack.Vertical(button, slot.SetMachineryStyle()));
                RefreshButton(i);
            }
        }
        LockOutlets(_buffer);
        _buffer.overrideLockInsert = true;
        _buffer.mayInventoryAddItemFunc = (item, _) => Ready && GeneralHelper.IsItemOwned(machine) &&
            !HopperHelper.IsHopper(item) && StoreAdmission.Refusal(item) == null;
        _storage.Add(_buffer);
        _storage.Add(_outletRow);
        Add(new MachineryText(text.Get("hopper_interface_send")));
        Add(new HopperPortStrip(inputs, _buffer));
        Add(new MachineryText(text.Get("hopper_interface_receive")));
        var receiver = new MachineryStack(vertical: true, gap: 0);
        receiver.Add(new HopperPortStrip(_outletRow.SetMachineryStyle(), _buffer));
        receiver.Add(_buffer.SetMachineryStyle());
        Add(receiver);
        _recovery = MachineryStack.Vertical(new MachineryText(text.Get("hopper_interface_recovery")), tabs);
        Add(_recovery);
        _recovery.handler.gameObject.SetActive(false);
    }

    void MachineryContainer.CollectStorage(List<GraphNodeStorage> list) => list.AddRange(_storage);

    // Native hoppers deliver to their partner's parent inventory. The fixed header forwards native slot
    // searches to the open cargo cells directly, including overflow transfers while the window is closed.
    internal sealed class OutletRow : GameGridInventory
    {
        internal GameGridInventory Buffer { get; }
        internal OutletRow(GameGridInventory buffer) : base(LegacyPairs * HopperWidth, HopperWidth) => Buffer = buffer;
        public override SlotMarker TryFindOneValidInventorySlot(GameItem item) => Buffer.TryFindOneValidInventorySlot(item);
    }

    internal IEnumerable<GameItem> Cargo => _reserves.Append(_buffer).SelectMany(grid => grid.childItems).Where(IsCargo);
    internal IEnumerable<GameItem> EnabledIntakes => _slots.Take(PairCount).Select(slot => slot.childItem).Where(HopperInterfaceItem.Enabled);

    private static bool IsOutlet(GameItem item) => item.identifier == HopperHelper.OUTLET_ID;
    private static bool IsCargo(GameItem item) => !IsOutlet(item) && !HopperHelper.IsHopper(item);

    private static void LockOutlets(GameGridInventory grid)
    {
        grid.EnableTag(HopperHelper.NO_HOPPER_INVENTORY_TAG);
        grid.mayInventoryRemoveItemFunc = (item, _) => !IsOutlet(item);
        grid.maxSlotRemoveItemFunc = (item, _, _) => IsOutlet(item) ? 0 : item.unitCount;
    }

    private void RefreshButton(int index, bool portsRestored = false)
    {
        _buttons[index].SetText(_text.Get(HopperInterfaceItem.Enabled(_slots[index].childItem) ? "hopper_interface_on" : "hopper_interface_off"));
        if ((Ready || portsRestored) && GamePatchStatus.IsActive(GameFeature.HopperInterfaceExport)) _buttons[index].Enable();
        else _buttons[index].Disable();
    }

    internal void Sync(Action<string> report)
    {
        if (_sync.Ready) return;
        _sync.Run(RestorePorts, report);
    }

    private void RestorePorts()
    {
        _buffer.overrideLockInsert = true;
        Array.Clear(_outlets, 0, _outlets.Length);
        RestoreOutlets();
        // A loaded reserve may have grown to hold cargo displaced by a previous downgrade.
        foreach (var reserve in _reserves)
        {
            var height = reserve.childItems.Select(item => item.modifiedShape.maxY + 1).DefaultIfEmpty(0).Max();
            if (height > reserve.inventoryShape.height) reserve.SetShape(LegacyColumns, height);
        }
        foreach (var item in _buffer.childItems.Where(IsCargo).Where(item => item.modifiedShape.maxX >= BufferColumns).ToArray())
            Park(item, _reserves[0]);

        for (var i = PairCount; i < LegacyPairs; i++)
        {
            if (_outlets[i] is { } outlet)
            {
                SetRouting(outlet, HopperHelper.OUTLET_TAG, false);
                if (outlet.parentInventory == _outletRow) Park(outlet, _reserves[Stage(i)]);
            }
            if (_slots[i].childItem is { } intake) SetRouting(intake, HopperHelper.INTAKE_TAG, false);
        }
        _buffer.SetShape(BufferColumns, Rows);
        _outletRow.SetShape(PairCount * HopperWidth, HopperWidth);
        for (var i = 0; i < PairCount; i++)
        {
            if (_slots[i].childItem == null) HopperInterfaceItem.SeedIntake(_slots[i]);
            SetRouting(_slots[i].childItem, HopperHelper.INTAKE_TAG, true);
            var outlet = _outlets[i] ?? DirectoryMaster.Item(HopperHelper.OUTLET_ID)
                ?? throw new InvalidOperationException("Missing native outlet.");
            try
            {
                GeneralHelper.SetItemOwned(outlet);
                if (outlet.parentInventory != _outletRow) Move(outlet, _outletRow, i * HopperWidth, 0);
                _outlets[i] = outlet;
                SetRouting(outlet, HopperHelper.OUTLET_TAG, true);
                if (!outlet.IsTag(PortTag)) outlet.ModifyTag(PortTag, tag => tag.Enable().SetInt(i));
            }
            finally { if (outlet.parentInventory == null) outlet.Destroy(); }
        }

        RefreshRecovery();
        Validate();
        LayoutChanged?.Invoke();
        for (var i = 0; i < PairCount; i++) RefreshButton(i, portsRestored: true);
        _buffer.overrideLockInsert = false;
    }

    internal void RefreshRecovery()
    {
        var visible = _reserves.Any(grid => grid.childItems.Any(IsCargo));
        if (_recovery.handler.gameObject.activeSelf == visible) return;
        _recovery.handler.gameObject.SetActive(visible);
        Validate();
        LayoutChanged?.Invoke();
    }

    internal static int FirstLegacySlot(int stage) => stage == 0 ? 0 : PairCount + (stage - 1) * LegacyPairsPerStage;

    private static int Stage(int i) => i < PairCount ? 0 : 1 + (i - PairCount) / LegacyPairsPerStage;

    private void RestoreOutlets()
    {
        foreach (var outlet in _outletRow.childItems.Where(IsOutlet))
            _outlets[outlet.modifiedShape.minX / HopperWidth] = outlet;
        for (var stage = 0; stage < _reserves.Length; stage++)
        {
            var outlets = _reserves[stage].childItems.Where(IsOutlet).ToArray();
            foreach (var outlet in outlets.Where(item => item.IsTag(PortTag)))
                _outlets[outlet.GetTagReadonly(PortTag).GetInt()] = outlet;
            var next = FirstLegacySlot(stage);
            foreach (var outlet in outlets.Where(item => !item.IsTag(PortTag)).OrderBy(item => item.modifiedShape.minY).ThenBy(item => item.modifiedShape.minX))
            {
                while (_outlets[next] != null && _outlets[next] != outlet) next++;
                _outlets[next] = outlet;
                var index = next++;
                outlet.ModifyTag(PortTag, tag => tag.Enable().SetInt(index));
            }
        }
    }

    private static void Park(GameItem item, GameGridInventory reserve)
    {
        var height = reserve.inventoryShape.height;
        for (var y = 0; y <= height; y++)
        for (var x = 0; x + item.modifiedShape.globalWidth <= reserve.inventoryShape.width; x++)
        {
            var shape = new GridShapeBuilder(item.modifiedShape).SetPosition(x, y).Build();
            if (reserve.childItems.Any(other => shape.Intersects(other.modifiedShape))) continue;
            if (shape.maxY >= height) reserve.SetShape(reserve.inventoryShape.width, shape.maxY + 1);
            Move(item, reserve, x, y);
            return;
        }
        throw new InvalidOperationException("Cannot park displaced hopper cargo.");
    }

    private static void Move(GameItem item, GameGridInventory destination, int x, int y)
    {
        var shape = new GridShapeBuilder(item.modifiedShape).SetPosition(x, y).Build();
        var move = ItemMove.Run(NativeItemMove.Into(item, destination, shape));
        if (move.Outcome != ItemMoveOutcome.Moved) throw new InvalidOperationException("Cannot position a hopper interface item.", move.Error);
    }

    private static void SetRouting(GameItem item, string role, bool available)
    {
        if (available) GeneralHelper.SetItemOwned(item);
        var turnOffOutput = !available && role == HopperHelper.INTAKE_TAG && item.IsTag(HopperInterfaceItem.EnabledTag);
        if (item.IsTag(role) == available && !turnOffOutput) return;
        SetRoutingTags(item.state, role, available);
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

// Native inventory and window callbacks may request another sync during restoration.
internal sealed class PortSync
{
    private bool _running;
    private string? _lastError;
    internal bool Ready { get; private set; }

    internal void Run(Action restore, Action<string> report)
    {
        if (Ready || _running) return;
        _running = true;
        try
        {
            restore();
            Ready = true;
            _lastError = null;
        }
        catch (Exception error)
        {
            var message = error.ToString();
            if (_lastError != message) report(message);
            _lastError = message;
        }
        finally { _running = false; }
    }
}
