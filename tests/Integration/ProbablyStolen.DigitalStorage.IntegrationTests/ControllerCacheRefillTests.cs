using System;
using System.Collections.Generic;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Common.Application.Events;
using ProbablyStolen.DigitalStorage.Common.Domain.Network;
using ProbablyStolen.DigitalStorage.Common.Domain.Network.Energy;
using ProbablyStolen.DigitalStorage.Common.Ports;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Energy;
using ProbablyStolen.DigitalStorage.Platform.Events;
using ProbablyStolen.DigitalStorage.Platform.Network;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
[NonParallelizable]
public sealed class ControllerCacheRefillTests
{
    [Test]
    public void CacheRefill_ReadingAnEmptyCacheDoesNotQueueOrPurchase()
    {
        using var run = new PaidRefillRun();
        Assert.That(run.ReadEnergy(run.Controller)!.GetStoredPower(), Is.Zero);
        Assert.That(run.Pending, Is.Empty);
        Assert.That(run.Store.playerCash, Is.EqualTo(100));
    }

    [Test]
    public void CacheRefill_FoldsChangesAndUsesTheLatestRoomWithoutReentering()
    {
        using var run = new PaidRefillRun();
        run.Refill.Queue(run.Controller);
        run.Refill.Queue(run.Controller);
        Assert.That(run.Pending.Count, Is.EqualTo(1));
        Assert.That(run.Store.playerCash, Is.EqualTo(100));
        Assert.That(run.Balance.TryWrite(0, 3), Is.True);
        Assert.That(run.Balance.TryWrite(3, 7), Is.True);
        run.Source.AfterPowerDraw = () =>
        {
            Assert.That(run.ReadEnergy(run.Controller)!.IsAvailable, Is.False);
            run.Refill.Queue(run.Controller);
        };
        run.Finish();

        Assert.That(run.Stored, Is.EqualTo(10));
        Assert.That(run.Store.playerCash, Is.EqualTo(95), "a 3 kJ top-up rounds to 5 credits");
        Assert.That(run.Filled, Is.EqualTo(new[] { 3L }));
        Assert.That(run.Pending, Is.Empty);
    }

    [TestCase("ordinary_battery", 20, 0)]
    [TestCase("receiver", 0, 8)]
    public void CacheRefill_UsesCurrentSlotSourceAfterACommittedDrain(string identifier, int capacity, int injection)
    {
        using var run = new PaidRefillRun();
        var slot = run.Controller.BatterySlot!;
        slot.Expel(run.Source);
        var source = new GameItem(identifier);
        source.ModifyTag(PowerHelper.POWER_SOURCE_ITEM_TAG, tag => tag.Enable());
        source.ModifyTag(PowerHelper.POWER_SOURCE_ITEM_MAX_ENERGY, tag => tag.Enable().SetInt(capacity));
        source.ModifyTag(PowerHelper.POWER_SOURCE_ITEM_ENERGY, tag => tag.Enable().SetInt(12));
        slot.Place(source);
        Assert.That(run.Balance.TryWrite(0, 3), Is.True);
        Assert.That(run.Balance.TryWrite(3, 2), Is.True);
        EndOfDayUIManager.Instance = new EndOfDayUIManager { IsOpen = true };
        run.Grid.RejectChildItemsReads = true;
        run.Refill.Queue(run.Controller);
        run.Finish();

        Assert.That(run.Stored, Is.EqualTo(10));
        Assert.That(source.GetTagReadonly(PowerHelper.POWER_SOURCE_ITEM_ENERGY).GetInt(), Is.EqualTo(4));
        Assert.That(run.Store.playerCash, Is.EqualTo(100));
        Assert.That(run.Filled, Is.EqualTo(new[] { (long)injection }));
        Assert.That(run.Failures, Is.Empty);
        Assert.That(run.Grid.NeighborScans, Is.Zero);
    }

    [Test]
    public void CacheRefill_UsesLocalGeometryWithoutReadingTheParentInventory()
    {
        using var run = new PaidRefillRun();
        run.PlaceMachine(new GameItem(ControllerItem.ItemId), new GridShape(20, 0));
        run.Grid.RejectChildItemsReads = true;
        run.Refill.Queue(run.Controller);
        run.Finish();

        Assert.That(run.Stored, Is.EqualTo(10));
        Assert.That(run.Grid.NeighborScans, Is.Zero);
        Assert.That(run.Failures, Is.Empty);
    }

    [Test]
    public void CacheRefill_SeesConflictThroughAnEdgeAndClearsItWhenMachineMoves()
    {
        using var run = new PaidRefillRun();
        var bridge = new GameItem(DriveItem.ItemId);
        var other = new GameItem(ControllerItem.ItemId);
        run.PlaceMachine(bridge, new GridShape(1, 0));
        run.PlaceMachine(other, new GridShape(2, 0));
        run.Refill.Queue(run.Controller);
        run.Finish();
        Assert.That(run.Stored, Is.Zero);
        Assert.That(run.Store.playerCash, Is.EqualTo(100));

        Assert.That(run.Grid.Expel(other), Is.True);
        other.modifiedShape = new GridShape(2, 2);
        Assert.That(run.Grid.UncheckedAccept(other), Is.True);
        run.Refill.Queue(run.Controller);
        run.Finish();
        Assert.That(run.Stored, Is.EqualTo(10));
        Assert.That(run.Store.playerCash, Is.EqualTo(85));
    }

    [Test]
    public void CacheRefill_PreservesBalanceWhileAControllerIsInTheTrash()
    {
        using var run = new PaidRefillRun();
        Assert.That(run.Balance.TryWrite(0, 6), Is.True);
        var trashcan = new GameItem("trashcan");
        var window = new PixelWindow();
        window.parentItems.Add(trashcan);
        var root = new GameSlotInventory();
        root.Place(trashcan);
        EmporiumEntry.Instance.trashInvElement = root;
        var trash = new GameGridInventory { parent = root };
        Assert.That(run.Grid.Expel(run.Controller), Is.True);
        Assert.That(trash.UncheckedAccept(run.Controller), Is.True);
        run.Refill.Queue(run.Controller);
        Assert.That(run.Pending, Has.Count.EqualTo(1));

        trash.parent = window;
        Assert.That(NativeNetworkScanner.IsStoreGrid(trash, EmporiumEntry.Instance), Is.True);
        run.Finish();
        run.Refill.Queue(run.Controller);
        Assert.That(run.Pending, Is.Empty);
        Assert.That(run.Stored, Is.EqualTo(6));
        Assert.That(run.Store.playerCash, Is.EqualTo(100));

        Assert.That(trash.Expel(run.Controller), Is.True);
        Assert.That(run.Grid.UncheckedAccept(run.Controller), Is.True);
        Assert.That(run.ReadEnergy(run.Controller)!.GetStoredPower(), Is.EqualTo(6));
    }

    [Test]
    public void CacheRefill_PublishesRetryWhenTheGridWasAlreadyOnline()
    {
        using var run = new PaidRefillRun();
        Assert.That(run.Balance.TryWrite(0, 3), Is.True);
        Assert.That(run.ReadEnergy(run.Controller)!.IsNetworkPowered(), Is.True);
        var views = 0;
        var retries = 0;
        var networkChanges = 0;
        using var view = run.Events.SubscribeEnergyChanged(() => views++);
        using var retry = run.Events.SubscribeTransferRetry(() => retries++);
        using var network = run.Events.Subscribe(_ => networkChanges++);
        run.Refill.Queue(run.Controller);
        run.Finish();

        Assert.That(run.Stored, Is.EqualTo(10));
        Assert.That((views, retries, networkChanges), Is.EqualTo((1, 1, 0)));
    }

    [Test]
    public void CacheRefill_CommittedChangeDuringPublicationGetsItsOwnAttempt()
    {
        using var run = new PaidRefillRun();
        var changed = false;
        using var subscription = run.Events.SubscribeEnergyChanged(() =>
        {
            if (changed) return;
            changed = true;
            Assert.That(run.Balance.TryWrite(10, 8), Is.True);
            run.Refill.Queue(run.Controller);
        });
        run.Refill.Queue(run.Controller);
        run.Finish();

        Assert.That(run.Stored, Is.EqualTo(10));
        Assert.That(run.Store.playerCash, Is.EqualTo(82));
        Assert.That(run.Filled, Is.EqualTo(new[] { 10L, 2L }));
    }

    [Test]
    public void CacheRefill_RejectsStaleSlotAndOnlyNewSourceCanPurchase()
    {
        using var run = new PaidRefillRun();
        run.Refill.Queue(run.Controller);
        var replacement = new GameItem("current_converter");
        replacement.ModifyTag(CurrentConverterHelper.CURRENT_CONVERTER_ON_BOOL, tag => tag.Enable());
        run.Controller.BatterySlot!.Expel(run.Source);
        run.Controller.BatterySlot.Place(replacement);
        run.Refill.Queue(run.Controller);
        run.Pending.Dequeue()();

        Assert.That(run.Stored, Is.Zero);
        Assert.That(run.Store.playerCash, Is.EqualTo(100));
        run.Finish();
        Assert.That(run.Stored, Is.EqualTo(10));
        Assert.That(run.Store.playerCash, Is.EqualTo(85));
    }

    [TestCase("detached")]
    [TestCase("conflict")]
    [TestCase("other run")]
    [TestCase("decode")]
    [TestCase("bad balance")]
    [TestCase("empty source")]
    public void CacheRefill_RequiresACurrentReadableController(string invalid)
    {
        using var run = new PaidRefillRun();
        run.Refill.Queue(run.Controller);
        switch (invalid)
        {
            case "detached":
                run.Grid.Expel(run.Controller);
                break;
            case "conflict":
                run.PlaceMachine(new GameItem(ControllerItem.ItemId), new GridShape(1, 0));
                break;
            case "other run":
                PlayerStore.Instance = new PlayerStore();
                break;
            case "decode":
                SaveManager.IsDecoding = true;
                break;
            case "bad balance":
                run.Controller.ModifyTag(NativeEnergyBalance.Tag, tag => tag.Enable().SetString("bad"), skipValidate: true);
                break;
            case "empty source":
                run.Source.unitCount = 0;
                break;
        }
        run.Finish();

        Assert.That(run.Store.playerCash, Is.EqualTo(100));
        Assert.That(run.Filled, Is.Empty);
        Assert.That(run.Failures, Is.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void CacheRefill_DefersDuringNativeNightOrEndOfDayQuote(bool nativeNight)
    {
        using var run = new PaidRefillRun();
        CurrentConverterHelper.isNightCycle = nativeNight;
        EndOfDayUIManager.Instance = new EndOfDayUIManager { IsOpen = !nativeNight };
        run.Refill.Queue(run.Controller);
        run.Finish();

        Assert.That(run.Store.playerCash, Is.EqualTo(100));
        Assert.That(run.Stored, Is.Zero);
        Assert.That(run.Pending, Is.Empty);
        CurrentConverterHelper.isNightCycle = false;
        EndOfDayUIManager.Instance.IsOpen = false;
        run.Refill.Resume();
        run.Finish();
        Assert.That(run.Stored, Is.EqualTo(10));
        Assert.That(run.Store.playerCash, Is.EqualTo(85));
    }

    [Test]
    public void CacheRefill_WaitsForConfirmedDayEndEvenWhenTheTabletCloses()
    {
        using var run = new PaidRefillRun();
        EndOfDayUIManager.Instance = new EndOfDayUIManager { IsOpen = false };
        StoreUIManager.Instance = new StoreUIManager();
        StoreUIManager.Instance.savingTMP.gameObject.activeSelf = true;
        ReactorHelper.Actual = 3;
        run.Refill.Queue(run.Controller);
        run.Finish();

        Assert.That(run.Stored, Is.Zero);
        Assert.That(run.Store.playerCash, Is.EqualTo(100));
        Assert.That(ReactorHelper.Actual, Is.EqualTo(3));
        StoreUIManager.Instance.savingTMP.gameObject.activeSelf = false;
        run.Refill.Resume();
        run.Finish();
        Assert.That(run.Stored, Is.EqualTo(10));
        Assert.That(run.Store.playerCash, Is.EqualTo(89));
        Assert.That(ReactorHelper.Actual, Is.Zero);
    }

    [Test]
    public void ConverterFallback_RequiresTheNativeAndMeteredNightToBeActive()
    {
        using var run = new PaidRefillRun();
        var fallback = NativeControllerSlot.Fallback(run.Controller)!;
        Assert.That(fallback.TrySupply(5), Is.False);
        CurrentConverterHelper.isNightCycle = true;
        Assert.That(fallback.TrySupply(5), Is.False);
        EnergyCycleHooks.OnNightBegin();
        try { Assert.That(fallback.TrySupply(5), Is.True); }
        finally { EnergyCycleHooks.OnNightEnd(); }
        Assert.That(run.Store.playerCash, Is.EqualTo(100));
    }

    [Test]
    public void CacheRefill_ConverterTurnedOnCanFillAnEmptyCache()
    {
        using var run = new PaidRefillRun();
        run.Source.ModifyTag(CurrentConverterHelper.CURRENT_CONVERTER_ON_BOOL, tag => tag.Disable());
        run.Refill.Queue(run.Controller);
        run.Finish();
        Assert.That(run.Stored, Is.Zero);
        Assert.That(run.Store.playerCash, Is.EqualTo(100));

        run.Source.ModifyTag(CurrentConverterHelper.CURRENT_CONVERTER_ON_BOOL, tag => tag.Enable());
        run.Refill.Queue(run.Controller);
        run.Finish();
        Assert.That(run.Stored, Is.EqualTo(10));
        Assert.That(run.Store.playerCash, Is.EqualTo(85));
    }

    [Test]
    public void CacheRefill_RefusedPurchaseRestoresCacheAndLaterChangeCanRetry()
    {
        using var run = new PaidRefillRun();
        run.Store.playerCash = 1;
        Assert.That(run.Balance.TryWrite(0, 4), Is.True);
        run.Refill.Queue(run.Controller);
        run.Finish();

        Assert.That(run.Filled, Is.Empty);
        Assert.That(run.Stored, Is.EqualTo(4));
        Assert.That(run.Store.playerCash, Is.EqualTo(1));
        run.Store.playerCash = 100;
        run.Refill.Queue(run.Controller);
        run.Finish();
        Assert.That(run.Stored, Is.EqualTo(10));
        Assert.That(run.Store.playerCash, Is.EqualTo(91));
    }

    [Test]
    public void CacheRefill_BetaVerifiesActualReactorAndCashDebitsAgainstFreshQuote()
    {
        using var run = new PaidRefillRun();
        ReactorHelper.Actual = 10;
        Assert.That(ReactorHelper.GetStoreEnergy(), Is.EqualTo(10));
        ReactorHelper.Actual = 3;
        run.Refill.Queue(run.Controller);
        run.Finish();

        Assert.That(run.Stored, Is.EqualTo(10));
        Assert.That(run.Store.playerCash, Is.EqualTo(89));
        Assert.That(ReactorHelper.Actual, Is.Zero);
        Assert.That(run.Failures, Is.Empty);
    }

    [Test]
    public void CacheRefill_UncertainDeliveryRollsBackCacheAndQuarantinesPurchases()
    {
        using var run = new PaidRefillRun();
        Assert.That(run.Balance.TryWrite(0, 2), Is.True);
        ReactorHelper.Actual = 6;
        ReactorHelper.DrawLimit = 1;
        run.Refill.Queue(run.Controller);
        run.Finish();

        Assert.That(run.Stored, Is.EqualTo(2));
        Assert.That(run.Filled, Is.Empty);
        Assert.That(run.Failures, Has.Count.EqualTo(1));
        Assert.That(run.Store.playerCash, Is.EqualTo(97));
        Assert.That(ReactorHelper.Actual, Is.EqualTo(5));
        run.Refill.Queue(run.Controller);
        run.Refill.Resume();
        Assert.That(run.Pending, Is.Empty);
    }

    [Test]
    public void CacheRefill_HypertechBattery_FillsTheCacheForFree()
    {
        using var run = new PaidRefillRun("hypertech_battery");
        run.Refill.Queue(run.Controller);
        run.Finish();

        Assert.That(run.Stored, Is.EqualTo(10));
        Assert.That(run.Filled, Is.EqualTo(new[] { 10L }));
        Assert.That(run.Store.playerCash, Is.EqualTo(100));

        Assert.That(run.Balance.TryWrite(10, 4), Is.True);
        run.Refill.Queue(run.Controller);
        run.Finish();
        Assert.That(run.Stored, Is.EqualTo(10));
        Assert.That(run.Failures, Is.Empty);
    }

    private sealed class PaidRefillRun : IDisposable
    {
        private readonly NativeNetworkScanner _scanner = new(new PowerSettings());
        internal GameGridInventory Grid { get; } = new();
        internal GameItem Controller { get; }
        internal GameItem Source { get; }
        internal PlayerStore Store { get; } = new() { playerCash = 100 };
        internal Queue<Action> Pending { get; } = new();
        internal List<long> Filled { get; } = new();
        internal NativeNetworkEvents Events { get; }
        private readonly StorageEventBus _bus = new(error => Assert.Fail(error));
        internal List<string> Failures { get; } = new();
        internal NativeEnergyBalance Balance => new(Controller);
        internal long Stored => Balance.TryRead(out var amount) ? amount : -1;
        internal ControllerCacheRefill Refill { get; }

        internal PaidRefillRun(string source = "current_converter")
        {
            Source = new GameItem(source);
            PlayerStore.Instance = Store;
            EmporiumEntry.Instance = new EmporiumEntry(Grid);
            Controller = new GameItem(ControllerItem.ItemId) { uniqueId = 73 };
            var slot = new GameSlotInventory { Owner = Controller };
            Controller.BatterySlot = slot;
            Source.ModifyTag(CurrentConverterHelper.CURRENT_CONVERTER_ON_BOOL, tag => tag.Enable());
            slot.Place(Source);
            PlaceMachine(Controller, new GridShape(0, 0));
            Events = new NativeNetworkEvents(_bus);
            Refill = new ControllerCacheRefill(Pending.Enqueue, () => 10, ReadEnergy, (_, stored, _) => Filled.Add(stored),
                Events, Failures.Add);
        }

        internal void PlaceMachine(GameItem item, GridShape shape)
        {
            item.modifiedShape = shape;
            _scanner.TrackMachine(item);
            Assert.That(Grid.UncheckedAccept(item), Is.True);
        }

        internal EnergyService? ReadEnergy(GameItem controller)
        {
            var snapshot = _scanner.CapturePlacedEnergy(controller);
            return snapshot == null ? null : EnergyService.Create(snapshot.FindGrid(controller), node =>
                new NativeEnergyBalance(snapshot.FindMachine(node), Refill.IsBalanceBlocked), 10,
                NativeControllerSlot.Battery(controller), infinite: NativeControllerSlot.Infinite(controller));
        }

        internal void Finish()
        {
            while (Pending.TryDequeue(out var request)) request();
        }

        public void Dispose()
        {
            Refill.Close();
            _bus.Dispose();
            CurrentConverterHelper.isNightCycle = false;
            EndOfDayUIManager.Instance = null;
            StoreUIManager.Instance = null;
            SaveManager.IsDecoding = false;
            PlayerStore.Instance = null;
            EmporiumEntry.Instance = null;
            ReactorHelper.Reset();
        }
    }

    private sealed class PowerSettings : IGridPowerSettingsPort
    {
        public int GetPowerUsage(GridNodeKind kind) => kind == GridNodeKind.Controller ? 3 : 0;
    }
}
