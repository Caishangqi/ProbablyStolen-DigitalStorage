using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Config;
using ProbablyStolen.DigitalStorage.Api.Networking.Energy;
using ProbablyStolen.DigitalStorage.Common.Application.Events;
using ProbablyStolen.DigitalStorage.Common.Domain.Network;
using ProbablyStolen.DigitalStorage.Common.Domain.Network.Energy;
using ProbablyStolen.DigitalStorage.Common.Ports;
using ProbablyStolen.DigitalStorage.Platform.Api;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Energy;
using ProbablyStolen.DigitalStorage.Platform.Events;
using ProbablyStolen.DigitalStorage.Platform.Network;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

/// <summary>
/// Checks the declared controller draw and its pricing, controller updates, the night and charge signals, the slot battery, the public energy service and
/// fee refunds against doubles of the native tag and inventory types. No game assembly or saved item is involved.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class EnergyHookTests
{
    private static readonly Action<Exception> NoFailure = error => Assert.Fail(error.ToString());

    [Test]
    public void DrawnPower_Declare_WritesTheConfiguredDrawAndBase()
    {
        var controller = new GameItem(ControllerItem.ItemId);
        var configured = 3;
        var power = new ControllerDrawnPower(() => configured);

        power.Declare(controller);
        Assert.That(Drawn(controller), Is.EqualTo((3, 3)));
        Assert.That(controller.IsTag(MachineryHelper.MACHINERY_DRAWN_POWER), Is.True);

        configured = 5;
        controller.ModifyTag(MachineryHelper.MACHINERY_DRAWN_POWER, tag => tag.SetInt(1));
        power.Declare(controller);
        Assert.That(Drawn(controller), Is.EqualTo((5, 5)));
    }

    [Test]
    public void DrawnPower_Pricing_IsNotOverwrittenAndEndsAtTheCurrentDraw()
    {
        var controller = new GameItem(ControllerItem.ItemId);
        var configured = 3;
        var power = new ControllerDrawnPower(() => configured);
        power.Declare(controller);

        power.Bill(controller, 8);
        power.Bill(controller, 9);
        configured = 4;
        power.Declare(controller);
        Assert.That(Drawn(controller), Is.EqualTo((9, 3)));
        Assert.That(power.Billed(controller), Is.EqualTo(9));

        power.ReleaseAll(NoFailure);
        Assert.That(Drawn(controller), Is.EqualTo((4, 4)));
        Assert.That(power.Billed(controller), Is.Zero);
    }

    [Test]
    public void DrawnPower_ReleaseExcept_KeepsThePricedControllers()
    {
        var kept = new GameItem(ControllerItem.ItemId);
        var dropped = new GameItem(ControllerItem.ItemId);
        var power = new ControllerDrawnPower(() => 3);
        power.Bill(kept, 0);
        power.Bill(dropped, 7);

        power.ReleaseExcept(new[] { kept }, NoFailure);

        Assert.That(kept.GetTagReadonly(MachineryHelper.MACHINERY_DRAWN_POWER).GetInt(), Is.Zero);
        Assert.That(dropped.GetTagReadonly(MachineryHelper.MACHINERY_DRAWN_POWER).GetInt(), Is.EqualTo(3));
    }

    [Test]
    public void DrawnPower_FailingRelease_DoesNotStopTheOthers()
    {
        var broken = new GameItem(ControllerItem.ItemId);
        var healthy = new GameItem(ControllerItem.ItemId);
        var power = new ControllerDrawnPower(() => 3);
        power.Bill(broken, 5);
        power.Bill(healthy, 5);
        broken.state = null!;
        var failures = 0;

        power.ReleaseAll(_ => failures++);

        Assert.That(failures, Is.EqualTo(1));
        Assert.That(healthy.GetTagReadonly(MachineryHelper.MACHINERY_DRAWN_POWER).GetInt(), Is.EqualTo(3));
    }

    [Test]
    public void DrawnPower_NegativeAmount_IsRefused()
    {
        var controller = new GameItem(ControllerItem.ItemId);
        var power = new ControllerDrawnPower(() => 3);

        Assert.Throws<ArgumentOutOfRangeException>(new Action(() => power.Bill(controller, -1)));
        Assert.That(controller.state.dict.ContainsKey(MachineryHelper.MACHINERY_DRAWN_POWER), Is.False);
    }

    [Test]
    public void ControllerUpdates_ShareOneScheduledRunAndIgnoreOtherChanges()
    {
        using var bus = new StorageEventBus(error => Assert.Fail(error));
        var events = new NativeNetworkEvents(bus);
        var scheduled = new Queue<Action>();
        var runs = 0;
        using var updates = new ControllerUpdates(events, scheduled.Enqueue, () => runs++);

        events.Post(NetworkChangeReason.CellInserted);
        events.Post(NetworkChangeReason.PowerCycle);
        Assert.That(scheduled, Is.Empty);

        events.Post(NetworkChangeReason.MachineRemoved);
        events.Post(NetworkChangeReason.MachineAdded);
        events.Post(NetworkChangeReason.BatteryChanged);
        Assert.That(scheduled, Has.Count.EqualTo(1));
        Assert.That(runs, Is.Zero);
        scheduled.Dequeue()();
        Assert.That(runs, Is.EqualTo(1));

        events.Post(NetworkChangeReason.ModulesChanged);
        scheduled.Dequeue()();
        events.Post(NetworkChangeReason.ConfigChanged);
        scheduled.Dequeue()();
        Assert.That(runs, Is.EqualTo(3));

        events.Post(NetworkChangeReason.MachineAdded);
        updates.Reset();
        scheduled.Dequeue()();
        Assert.That(runs, Is.EqualTo(3));
    }

    [Test]
    public void PricedSupply_CoversOnlyThePricedAmount()
    {
        var converter = new Supply();
        long supplied = 0;
        var supply = new PricedFallbackSupply(converter, () => 10 - supplied, amount => supplied += amount);

        Assert.That(supply.CanSupply(11), Is.False);
        Assert.That(supply.TrySupply(11), Is.False);
        Assert.That(converter.Supplied, Is.Zero);

        Assert.That(supply.TrySupply(6), Is.True);
        Assert.That(supply.CanSupply(5), Is.False);
        Assert.That(supply.TrySupply(4), Is.True);
        Assert.That(supplied, Is.EqualTo(10));
        Assert.That(converter.Supplied, Is.EqualTo(10));
    }

    [Test]
    public void PricedSupply_ConverterRefusal_RecordsNothing()
    {
        var converter = new Supply { Refuses = true };
        long supplied = 0;
        var supply = new PricedFallbackSupply(converter, () => 10 - supplied, amount => supplied += amount);

        Assert.That(supply.CanSupply(5), Is.False);
        Assert.That(supply.TrySupply(5), Is.False);
        Assert.That(supplied, Is.Zero);
    }

    [Test]
    public void ChargeSignals_SameCharge_ScansNothing()
    {
        var signals = new SlotChargeSignals();
        signals.Remember(1, 40, powered: true);

        Assert.That(signals.Observe(1, 40, () => throw new InvalidOperationException("scan"), out _),
            Is.EqualTo(SlotChargeChange.Unchanged));
    }

    [Test]
    public void ChargeSignals_ReportOnlyFlips()
    {
        var signals = new SlotChargeSignals();
        signals.Remember(1, 40, powered: true);

        Assert.That(signals.Observe(1, 30, () => true, out _), Is.EqualTo(SlotChargeChange.Changed));
        Assert.That(signals.Observe(1, 2, () => false, out _), Is.EqualTo(SlotChargeChange.Lost));
        Assert.That(signals.Observe(1, 20, () => true, out _), Is.EqualTo(SlotChargeChange.Restored));
    }

    [Test]
    public void ChargeSignals_FirstSighting_ReportsOnlyARestore()
    {
        var signals = new SlotChargeSignals();

        Assert.That(signals.Observe(1, 0, () => false, out _), Is.EqualTo(SlotChargeChange.Changed));
        signals.Forget(1);
        Assert.That(signals.Observe(1, 50, () => true, out _), Is.EqualTo(SlotChargeChange.Restored));
    }

    [TestCase("ordinary_battery", 50, true, false, false, true, false)]
    [TestCase("receiver", 0, false, true, true, true, false)]
    [TestCase("hypertech_battery", 0, false, true, false, true, true)]
    [TestCase("current_converter", 0, false, false, true, true, false)]
    public void ControllerSlot_SeparatesBalancesReceiversAndInfiniteSupply(string identifier, int capacity,
        bool hasBalance, bool pulls, bool fallback, bool refills, bool infinite)
    {
        var controller = new GameItem(ControllerItem.ItemId);
        var slot = new GameSlotInventory { Owner = controller };
        controller.BatterySlot = slot;
        var source = new GameItem(identifier);
        source.ModifyTag(PowerHelper.POWER_SOURCE_ITEM_TAG, tag => tag.Enable());
        source.ModifyTag(PowerHelper.POWER_SOURCE_ITEM_MAX_ENERGY, tag => tag.Enable().SetInt(capacity));
        slot.Place(source);

        Assert.That(NativeControllerSlot.Battery(controller).HasValue, Is.EqualTo(hasBalance));
        Assert.That(NativeControllerSlot.FunnelSource(controller) != null, Is.EqualTo(pulls));
        Assert.That(NativeControllerSlot.Fallback(controller) != null, Is.EqualTo(fallback));
        Assert.That(NativeControllerSlot.RefillSource(controller) != null, Is.EqualTo(refills));
        Assert.That(NativeControllerSlot.Infinite(controller) != null, Is.EqualTo(infinite));
    }

    [Test]
    public void SlotCharge_AfterCommittedDrain_RecognizesRechargeToTheOriginalAmount()
    {
        var (controller, battery) = ControllerWithSlotItem(maximum: 50);
        battery.ModifyTag(PowerHelper.POWER_SOURCE_ITEM_TAG, tag => tag.Enable());
        battery.ModifyTag(PowerHelper.POWER_SOURCE_ITEM_ENERGY, tag => tag.Enable().SetInt(4));
        var signals = new SlotChargeSignals();
        signals.Remember(controller, () => true);

        PowerHelper.SetPowerSourceAt(battery, 0);
        signals.Remember(controller, () => false);
        PowerHelper.SetPowerSourceAt(battery, 4);

        Assert.That(signals.Observe(controller.GetUniqueID(), 4, () => true, out var restored),
            Is.EqualTo(SlotChargeChange.Restored));
        Assert.That(restored, Is.True);
    }

    [Test]
    public void SlotBattery_UnreadableCharge_IsNotAnEmptyBattery()
    {
        var (controller, battery) = ControllerWithSlotItem(maximum: 50);
        battery.ModifyTag(PowerHelper.POWER_SOURCE_ITEM_TAG, tag => tag.Enable());
        Assert.That(NativeControllerSlot.ChargeOf(controller), Is.Null, "missing");

        battery.ModifyTag(PowerHelper.POWER_SOURCE_ITEM_ENERGY, tag => tag.SetInt(20));
        Assert.That(NativeControllerSlot.ChargeOf(controller), Is.Null, "disabled");

        battery.ModifyTag(PowerHelper.POWER_SOURCE_ITEM_ENERGY, tag => tag.Enable().SetInt(-1));
        Assert.That(NativeControllerSlot.ChargeOf(controller), Is.Null, "negative");
        Assert.That(NativeControllerSlot.Battery(controller)!.Value.Port.TryRead(out _), Is.False);

        battery.ModifyTag(PowerHelper.POWER_SOURCE_ITEM_ENERGY, tag => tag.SetInt(20));
        Assert.That(NativeControllerSlot.ChargeOf(controller), Is.EqualTo(20));
    }

    [Test]
    public void SlotBattery_Write_ComparesAndStaysSilent()
    {
        var (controller, battery) = ControllerWithSlotItem(maximum: 50);
        battery.ModifyTag(PowerHelper.POWER_SOURCE_ITEM_TAG, tag => tag.Enable());
        battery.ModifyTag(PowerHelper.POWER_SOURCE_ITEM_ENERGY, tag => tag.Enable().SetInt(20));
        var port = NativeControllerSlot.Battery(controller)!.Value.Port;
        var reports = 0;

        using (EnergyChargeHooks.Attach(_ => reports++, NoFailure))
        {
            Assert.That(port.TryWrite(19, 5), Is.False);
            Assert.That(port.TryWrite(20, 51), Is.False);
            Assert.That(port.TryWrite(20, 5), Is.True);
        }

        Assert.That(NativeControllerSlot.ChargeOf(controller), Is.EqualTo(5));
        Assert.That(reports, Is.Zero);
    }

    [Test]
    public void ApiEnergy_Modulate_ReportsTheChangeAndThePoweredFlip()
    {
        var balance = new Balance(6);
        var grid = ControllerAndDrive();
        var reports = new List<(bool, bool, bool)>();
        var energy = new ApiEnergyService(EnergyService.Create(grid, _ => balance, 100), new ApiThread(), () => true,
            (was, now, increased) => reports.Add((was, now, increased)));

        Assert.That(energy.ExtractPower(2, Actionable.Simulate, PowerMultiplier.One), Is.EqualTo(2));
        Assert.That(reports, Is.Empty);

        Assert.That(energy.ExtractPower(2, Actionable.Modulate, PowerMultiplier.One), Is.EqualTo(2));
        Assert.That(balance.Amount, Is.EqualTo(4));
        Assert.That(reports, Is.EqualTo(new[] { (true, false, false) }));

        Assert.That(energy.InjectPower(3, Actionable.Modulate), Is.Zero);
        Assert.That(reports[1], Is.EqualTo((false, true, true)));
    }

    [Test]
    public void ApiEnergy_OffTheGameThreadOrWhileLoading_IsRefused()
    {
        var balance = new Balance(50);
        var grid = ControllerAndDrive();
        var reports = 0;
        var energy = new ApiEnergyService(EnergyService.Create(grid, _ => balance, 100), new ApiThread(), () => true,
            (_, _, _) => reports++);

        var offThread = Task.Run(() => (energy.ExtractPower(5, Actionable.Modulate, PowerMultiplier.One),
            energy.InjectPower(5, Actionable.Modulate), energy.GetEnergyDemand(5))).Result;
        Assert.That(offThread, Is.EqualTo((0d, 5d, 0d)));

        SaveManager.IsDecoding = true;
        try
        {
            Assert.That(energy.ExtractPower(5, Actionable.Modulate, PowerMultiplier.One), Is.Zero);
            Assert.That(energy.InjectPower(5, Actionable.Modulate), Is.EqualTo(5));
        }
        finally { SaveManager.IsDecoding = false; }

        Assert.That(balance.Amount, Is.EqualTo(50));
        Assert.That(reports, Is.Zero);
    }

    [Test]
    public void NightCycle_FailingHandlers_AreReportedAndTheNightStillEnds()
    {
        var failures = 0;
        var ends = 0;
        using (EnergyCycleHooks.Attach(() => throw new InvalidOperationException("pricing"),
                   () => throw new InvalidOperationException("begin"),
                   () => { ends++; throw new InvalidOperationException("end"); },
                   _ => failures++))
        {
            var cycle = EnergyCycleHooks.Cycle;

            Assert.DoesNotThrow(new Action(EnergyCycleHooks.OnServicePricing));
            Assert.DoesNotThrow(new Action(EnergyCycleHooks.OnNightBegin));
            Assert.That(EnergyCycleHooks.InNight, Is.True);
            Assert.That(EnergyCycleHooks.Cycle, Is.EqualTo(cycle + 1));

            Assert.DoesNotThrow(new Action(EnergyCycleHooks.OnNightEnd));
            Assert.DoesNotThrow(new Action(EnergyCycleHooks.OnNightEnd));
            Assert.That(EnergyCycleHooks.InNight, Is.False);
            Assert.That(ends, Is.EqualTo(1));
            Assert.That(failures, Is.EqualTo(3));
        }
    }

    [Test]
    public void NightCycle_FailingFailureReport_IsSwallowed()
    {
        using (EnergyCycleHooks.Attach(() => throw new InvalidOperationException("pricing"), () => { }, () => { },
                   _ => throw new InvalidOperationException("report")))
            Assert.DoesNotThrow(new Action(EnergyCycleHooks.OnServicePricing));
    }

    [Test]
    public void Charge_BatteryInControllerSlot_ReportsTheController()
    {
        var (controller, battery) = ControllerWithSlotItem(maximum: 50);
        GameItem? reported = null;
        using (EnergyChargeHooks.Attach(item => reported = item, NoFailure))
            EnergyChargeHooks.OnSpriteUpdated(battery);

        Assert.That(reported, Is.SameAs(controller));
    }

    [Test]
    public void Charge_SuppressedReceiverOrForeignSlot_ReportsNothing()
    {
        var (_, battery) = ControllerWithSlotItem(maximum: 50);
        var (_, receiver) = ControllerWithSlotItem(maximum: 0);
        var drive = new GameItem(DriveItem.ItemId);
        var foreign = new GameItem("battery");
        foreign.ModifyTag(PowerHelper.POWER_SOURCE_ITEM_MAX_ENERGY, tag => tag.Enable().SetInt(50));
        var slot = new GameSlotInventory { Owner = drive, childItem = foreign };
        foreign.parentInventory = slot;
        var reports = 0;

        using (EnergyChargeHooks.Attach(_ => reports++, NoFailure))
        {
            using (EnergyChargeHooks.Suppress()) EnergyChargeHooks.OnSpriteUpdated(battery);
            EnergyChargeHooks.OnSpriteUpdated(receiver);
            EnergyChargeHooks.OnSpriteUpdated(foreign);
            EnergyChargeHooks.OnSpriteUpdated(null);
            SaveManager.IsDecoding = true;
            try { EnergyChargeHooks.OnSpriteUpdated(battery); }
            finally { SaveManager.IsDecoding = false; }
        }

        Assert.That(reports, Is.Zero);
    }

    [Test]
    public void Charge_FailingHandler_IsReported()
    {
        var (_, battery) = ControllerWithSlotItem(maximum: 50);
        Exception? reported = null;

        using (EnergyChargeHooks.Attach(_ => throw new InvalidOperationException("read"), error => reported = error))
            Assert.DoesNotThrow(new Action(() => EnergyChargeHooks.OnSpriteUpdated(battery)));

        Assert.That(reported, Is.TypeOf<InvalidOperationException>());
    }

    [Test]
    public void Fee_PartialRefund_IsReportedButFails()
    {
        var balance = new Balance(100);
        var grid = ControllerAndDrive();
        var changes = 0;
        var port = new GridTransferEnergyPort(() => (EnergyService.Create(grid, _ => balance, 100), null), () => changes++);

        Assert.That(port.TryReserve(5, out var reservation), Is.True);
        Assert.That(balance.Amount, Is.EqualTo(95));
        Assert.That(changes, Is.EqualTo(1));

        balance.Amount = 98;
        Assert.That(reservation!.Cancel(), Is.False);
        Assert.That(balance.Amount, Is.EqualTo(100));
        Assert.That(changes, Is.EqualTo(2));
    }

    [Test]
    public void Fee_RefundIntoFullBuffer_ReportsNothing()
    {
        var balance = new Balance(100);
        var grid = ControllerAndDrive();
        var changes = 0;
        var port = new GridTransferEnergyPort(() => (EnergyService.Create(grid, _ => balance, 100), null), () => changes++);

        Assert.That(port.TryReserve(5, out var reservation), Is.True);
        balance.Amount = 100;
        Assert.That(reservation!.Cancel(), Is.False);
        Assert.That(changes, Is.EqualTo(1));
    }

    [Test]
    public void Fee_OnlyCommitRequestsRefillOnce()
    {
        var balance = new Balance(10);
        var grid = ControllerAndDrive();
        var commits = 0;
        var changes = 0;
        var port = new GridTransferEnergyPort(() => (EnergyService.Create(grid, _ => balance, 10), () => commits++),
            () => changes++);

        Assert.That(port.TryReserve(6, out _), Is.False, "standby reserve");
        Assert.That(port.TryReserve(5, out var cancelled), Is.True);
        Assert.That(cancelled!.Cancel(), Is.True);
        cancelled.Commit();
        Assert.That(balance.Amount, Is.EqualTo(10));
        Assert.That(changes, Is.EqualTo(2));
        Assert.That(commits, Is.Zero);

        Assert.That(port.TryReserve(5, out var committed), Is.True);
        Assert.That(commits, Is.Zero);
        committed!.Commit();
        committed.Commit();
        Assert.That(committed.Cancel(), Is.False);
        Assert.That(balance.Amount, Is.EqualTo(5));
        Assert.That(commits, Is.EqualTo(1));
    }

    [Test]
    public void Fee_InfiniteSource_PaysFromAnEmptyBufferAndTakesTheRefund()
    {
        var balance = new Balance(0);
        var grid = ControllerAndDrive();
        var port = new GridTransferEnergyPort(() => (EnergyService.Create(grid, _ => balance, 100,
            infinite: new InfiniteEnergyStorage()), null), () => { });

        Assert.That(port.GetFeeSourceBlock(500), Is.Null);
        Assert.That(port.TryReserve(500, out var reservation), Is.True);
        Assert.That(balance.Amount, Is.Zero);
        Assert.That(reservation!.Cancel(), Is.True);
    }

    private static (int Draw, int Base) Drawn(GameItem controller) =>
        (controller.GetTagReadonly(MachineryHelper.MACHINERY_DRAWN_POWER).GetInt(),
            controller.GetTagReadonly(MachineryHelper.MACHINERY_DRAWN_POWER_BASE).GetInt());

    private static (GameItem Controller, GameItem Item) ControllerWithSlotItem(int maximum)
    {
        var controller = new GameItem(ControllerItem.ItemId);
        var slot = new GameSlotInventory { Owner = controller };
        controller.BatterySlot = slot;
        var item = new GameItem("battery");
        item.ModifyTag(PowerHelper.POWER_SOURCE_ITEM_MAX_ENERGY, tag => tag.Enable().SetInt(maximum));
        slot.childItem = item;
        item.parentInventory = slot;
        return (controller, item);
    }

    private static Grid ControllerAndDrive()
    {
        var inventory = new GameGridInventory();
        var controller = new GameItem(ControllerItem.ItemId);
        var drive = new GameItem(DriveItem.ItemId);
        inventory.Place(controller);
        inventory.Place(drive);
        inventory.Touch(controller, drive);
        var scanner = new NativeNetworkScanner(new PowerSettings(), null, NativeCellResolver.Get);
        return scanner.Capture(drive).FindGrid(drive);
    }

    private sealed class PowerSettings : IGridPowerSettingsPort
    {
        public int GetPowerUsage(GridNodeKind kind) => kind switch
        {
            GridNodeKind.Controller => 3,
            GridNodeKind.Drive => 2,
            _ => 1
        };
    }

    private sealed class Supply : IFallbackSupplyPort
    {
        internal bool Refuses { get; set; }

        internal long Supplied { get; private set; }

        public bool CanSupply(long amount) => !Refuses;

        public bool TrySupply(long amount)
        {
            if (Refuses) return false;
            Supplied += amount;
            return true;
        }
    }

    private sealed class Balance : IEnergyBalancePort
    {
        internal Balance(long amount) => Amount = amount;

        internal long Amount { get; set; }

        public bool TryRead(out long amount)
        {
            amount = Amount;
            return true;
        }

        public bool TryWrite(long expected, long replacement)
        {
            if (expected != Amount) return false;
            Amount = replacement;
            return true;
        }
    }
}
