using System;
using System.Collections.Generic;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Registries;
using ProbablyStolen.DigitalStorage.Common.Domain.Network;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage;
using ProbablyStolen.DigitalStorage.Common.Ports;
using ProbablyStolen.DigitalStorage.Platform.Client;
using ProbablyStolen.DigitalStorage.Platform.Composition;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Network;
using ProbablyStolen.DigitalStorage.Platform.Storage;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

[TestFixture]
[NonParallelizable]
public sealed class NativeTooltipDispatcherTests
{
    [SetUp]
    public void ResetHookFailure() => ModHook.ThrowAfterTooltipSubscription = false;

    [TearDown]
    public void ResetCompositionState()
    {
        ModHook.Reset();
        ModHook.ThrowAfterTooltipSubscription = false;
    }

    [Test]
    public void Composition_RegistersAndDispatchesCompleteNetworkOutputInOrder()
    {
        var settings = new Settings();
        var power = new GridNetworkPowerCoordinator();
        var errors = new List<string>();
        using var composition = Create(settings, power, errors);
        composition.Enable();
        composition.Enable();
        Assert.That(ModHook.TooltipSubscriberCount, Is.EqualTo(1));

        var item = new GameItem(ControllerItem.ItemId) { ReceivingModuleBonus = true };
        var builder = new RichTextBuilder();
        ModHook.RaiseTooltip(builder, item);
        Assert.That(builder.Lines, Is.EqualTo(new[]
        {
            "network_tooltip_state", "controller_energy_stored:0:500", "controller_energy_idle:3", " mech_container_tooltip"
        }));
        Assert.That(settings.Calls, Is.EqualTo(1));
        Assert.That(power.Calls, Is.EqualTo(1));
        Assert.That(errors, Is.Empty);
    }

    [Test]
    public void Composition_SelectsCellModuleNetworkAndUnrelatedWithoutUnneededScans()
    {
        var settings = new Settings();
        using var composition = Create(settings, new GridNetworkPowerCoordinator(), new List<string>());
        composition.Enable();
        Assert.That(ModHook.TooltipSubscriberCount, Is.EqualTo(1));

        var cell = new RichTextBuilder();
        ModHook.RaiseTooltip(cell, new GameItem(StorageTier.All[0].CellId));
        Assert.That(cell.Lines, Is.EqualTo(new[] { "cell_storage_pending" }), string.Join("|", cell.Lines));

        var component = new RichTextBuilder();
        ModHook.RaiseTooltip(component, new GameItem(StorageTier.All[0].ComponentId));
        Assert.That(component.Lines, Is.Empty);

        var module = new RichTextBuilder();
        ModHook.RaiseTooltip(module, new GameItem(CellUpgradeInventory.TypeLimitId));
        Assert.That(module.Lines, Is.Empty);

        var unrelated = new RichTextBuilder();
        ModHook.RaiseTooltip(unrelated, new GameItem("unrelated"));
        Assert.That(unrelated.Lines, Is.Empty);
        Assert.That(settings.Calls, Is.Zero);
    }

    [Test]
    public void Composition_CapturesFreshlyOncePerControllerTooltip()
    {
        var settings = new Settings();
        using var composition = Create(settings, new GridNetworkPowerCoordinator(), new List<string>());
        composition.Enable();
        Assert.That(ModHook.TooltipSubscriberCount, Is.EqualTo(1));
        var item = new GameItemElement(ControllerItem.ItemId);
        var grid = new GameGridInventory();
        grid.Place(item);
        var builder = new RichTextBuilder();
        ModHook.RaiseTooltip(builder, item);
        Assert.That(settings.Calls, Is.EqualTo(1));
        Assert.That(builder.Lines, Is.EqualTo(new[] { "network_tooltip_state", "controller_energy_stored:0:500", "controller_energy_idle:3", " mech_container_tooltip" }));

        ModHook.RaiseTooltip(new RichTextBuilder(), item);
        Assert.That(settings.Calls, Is.EqualTo(2));
    }

    [Test]
    public void ControllerDetail_ShowsStoredEnergyOrWarnsWhenUnreadable()
    {
        var power = new GridNetworkPowerCoordinator { Stored = 120 };
        using var composition = Create(new Settings(), power, new List<string>());
        composition.Enable();
        var item = new GameItem(ControllerItem.ItemId);

        var builder = new RichTextBuilder();
        ModHook.RaiseTooltip(builder, item);
        Assert.That(builder.Lines, Is.EqualTo(new[]
        {
            "network_tooltip_state", "controller_energy_stored:120:500", "controller_energy_idle:3", " mech_container_tooltip"
        }));

        power.Unreadable = true;
        builder = new RichTextBuilder();
        ModHook.RaiseTooltip(builder, item);
        Assert.That(builder.Lines, Is.EqualTo(new[]
        {
            "network_tooltip_state", "controller_energy_unreadable", "controller_energy_idle:3", " mech_container_tooltip"
        }));
    }

    [Test]
    public void Composition_HoverReadsOnlyTheEventPublishedCellSummary()
    {
        using var work = new CellLoreTestWork();
        using var composition = Create(new Settings(), new GridNetworkPowerCoordinator(), new List<string>(), work.Cache);
        composition.Enable();
        var cell = CellInventoryFixture.Create();
        var row = (MachineryPanelRow)cell.contentWindow!.childElement!;
        var before = row.StorageReads;

        var builder = new RichTextBuilder();
        ModHook.RaiseTooltip(builder, cell);
        Assert.That(builder.Lines, Is.EqualTo(new[] { "cell_storage_pending" }));
        Assert.That(row.StorageReads, Is.EqualTo(before));
        Assert.That(BasicCellHandler.Instance.TryGetContents(cell, out _, out _), Is.False);

        work.Drain();
        before = row.StorageReads;
        builder = new RichTextBuilder();
        ModHook.RaiseTooltip(builder, cell);
        Assert.That(builder.Lines, Is.EqualTo(new[] { "cell_storage_bytes", "cell_storage_types", "cell_storage_partition_include", "cell_storage_schema" }));
        Assert.That(row.StorageReads, Is.EqualTo(before));
        Assert.That(work.Pending, Is.Empty);
    }

    [Test]
    public void Composition_DisposalDuringContributionStopsRetainedCallbackAndFollowingHandlers()
    {
        using var work = new CellLoreTestWork();
        using var composition = Create(new Settings(), new GridNetworkPowerCoordinator(), new List<string>(), work.Cache);
        composition.Enable();
        var cell = CellInventoryFixture.Create();
        work.Drain();
        var builder = new RichTextBuilder { OnAdd = _ => composition.Dispose() };
        ModHook.RaiseTooltip(builder, cell);
        Assert.That(builder.Lines, Is.EqualTo(new[] { "cell_storage_bytes" }));
        Assert.That(ModHook.TooltipSubscriberCount, Is.Zero);
        ModHook.RaiseTooltip(new RichTextBuilder(), new GameItem(ControllerItem.ItemId));
        Assert.That(TypeLimitModuleTooltipBridge.Begin(new GameItem(CellUpgradeInventory.TypeLimitId)), Is.Null);
        composition.Dispose();
    }

    [Test]
    public void Composition_DisposalDuringNetworkStatusSkipsDetailsAndPostlude()
    {
        var composition = Create(new Settings(), new GridNetworkPowerCoordinator(), new List<string>());
        composition.Enable();
        var builder = new RichTextBuilder { OnAdd = _ => composition.Dispose() };
        ModHook.RaiseTooltip(builder, new GameItem(ControllerItem.ItemId));
        Assert.That(builder.Lines, Is.EqualTo(new[] { "network_tooltip_state" }));
        Assert.That(ModHook.TooltipSubscriberCount, Is.Zero);
    }

    [Test]
    public void Composition_CapturesConnectedNetworkOnceForSeveralMachineContributors()
    {
        var settings = new Settings();
        var power = new GridNetworkPowerCoordinator();
        using var composition = Create(settings, power, new List<string>());
        composition.Enable();
        var grid = new GameGridInventory();
        var controller = new GameItem(ControllerItem.ItemId);
        var drive = new GameItem(DriveItem.ItemId);
        var terminal = new GameItem(TerminalItem.ItemId);
        grid.Place(controller);
        grid.Place(drive);
        grid.Place(terminal);
        grid.Touch(controller, drive);
        grid.Touch(drive, terminal);

        var builder = new RichTextBuilder();
        ModHook.RaiseTooltip(builder, drive);
        Assert.That(settings.Calls, Is.EqualTo(3));
        Assert.That(power.Calls, Is.EqualTo(1));
        Assert.That(builder.Lines, Is.EqualTo(new[]
        {
            "network_tooltip_state", "network_tooltip_device_power:2", "network_tooltip_drive_slots", " mech_container_tooltip"
        }));

        terminal.modifiedState.GetTag(MachineryHelper.MACHINERY_DRAWN_POWER).Enable().SetInt(19);
        builder = new RichTextBuilder();
        ModHook.RaiseTooltip(builder, terminal);
        Assert.That(builder.Lines, Is.EqualTo(new[] { "network_tooltip_state", "network_tooltip_device_power:1", " mech_container_tooltip" }));

        controller.modifiedState.GetTag(MachineryHelper.MACHINERY_DRAWN_POWER).Enable().SetInt(19);
        builder = new RichTextBuilder();
        ModHook.RaiseTooltip(builder, controller);
        Assert.That(builder.Lines, Is.EqualTo(new[]
        {
            "network_tooltip_state", "controller_energy_stored:0:500", "controller_energy_idle:6", " mech_container_tooltip"
        }));
    }

    [TestCase(IOBusDefinition.ImportItemId)]
    [TestCase(IOBusDefinition.ExportItemId)]
    public void BusTooltip_SwitchesWithGridPowerEvenWithPositiveLocalDraw(string id)
    {
        var text = new ModText { Translation = key => key == "network_tooltip_state" ? "Network: {0}" : null };
        var scanner = new NativeNetworkScanner(new Settings());
        var power = new GridNetworkPowerCoordinator { Powered = true };
        var presenter = new GridNetworkTooltipPresenter(power, text, Array.Empty<INetworkTooltipDetail>(),
            (_, error) => Assert.Fail(error.ToString()));
        var grid = new GameGridInventory();
        var controller = new GameItem(ControllerItem.ItemId);
        var bus = new GameItem(id);
        bus.modifiedState.GetTag(MachineryHelper.MACHINERY_DRAWN_POWER).Enable().SetInt(1);
        grid.Place(controller);
        grid.Place(bus);
        grid.Touch(controller, bus);

        var online = new RichTextBuilder();
        presenter.Append(new NativeTooltipContext(online, bus, scanner));
        Assert.That(online.Lines[0], Is.EqualTo("Network: network_status_online"));

        power.Powered = false;
        var unpowered = new RichTextBuilder();
        presenter.Append(new NativeTooltipContext(unpowered, bus, scanner));
        Assert.That(unpowered.Lines[0], Is.EqualTo("Network: network_status_unpowered"));
    }

    [Test]
    public void Composition_DisposalDuringDetailStopsRemainingDetailRowsAndPostlude()
    {
        var composition = Create(new Settings(), new GridNetworkPowerCoordinator(), new List<string>());
        composition.Enable();
        var builder = new RichTextBuilder
        {
            OnAdd = value => { if (value == "controller_energy_stored:0:500") composition.Dispose(); }
        };
        ModHook.RaiseTooltip(builder, new GameItem(ControllerItem.ItemId));
        Assert.That(builder.Lines, Is.EqualTo(new[] { "network_tooltip_state", "controller_energy_stored:0:500" }));
        Assert.That(ModHook.TooltipSubscriberCount, Is.Zero);
    }

    [Test]
    public void Composition_DisposalDuringScanPreventsNetworkOutput()
    {
        var settings = new Settings();
        using var composition = Create(settings, new GridNetworkPowerCoordinator(), new List<string>());
        settings.OnRead = composition.Dispose;
        composition.Enable();
        var builder = new RichTextBuilder();
        ModHook.RaiseTooltip(builder, new GameItem(ControllerItem.ItemId));
        Assert.That(builder.Lines, Is.Empty);
        Assert.That(ModHook.TooltipSubscriberCount, Is.Zero);
    }

    [Test]
    public void Composition_RetainedCallbackCannotRenderAfterDispose()
    {
        var composition = Create(new Settings(), new GridNetworkPowerCoordinator(), new List<string>());
        composition.Enable();
        var callback = ModHook.TooltipCallback!;
        composition.Dispose();
        var builder = new RichTextBuilder();
        callback(builder, new GameItem(ControllerItem.ItemId));
        Assert.That(builder.Lines, Is.Empty);
    }

    [Test]
    public void Composition_FailedSubscriptionRollsBackProjectionAndHook()
    {
        var composition = Create(new Settings(), new GridNetworkPowerCoordinator(), new List<string>());
        ModHook.ThrowAfterTooltipSubscription = true;
        Assert.Throws<InvalidOperationException>((Action)composition.Enable);
        Assert.That(ModHook.TooltipSubscriberCount, Is.Zero);
        Assert.That(TypeLimitModuleTooltipBridge.Begin(new GameItem(CellUpgradeInventory.TypeLimitId)), Is.Null);
        Assert.Throws<ObjectDisposedException>((Action)composition.Enable);
        composition.Dispose();
    }

    [Test]
    public void Composition_ReportsFailuresOncePerRegisteredIdentity()
    {
        var errors = new List<string>();
        using var composition = Create(new Settings(), new GridNetworkPowerCoordinator(), errors);
        composition.Enable();
        var cell = new GameItem(StorageTier.All[0].CellId);
        ModHook.RaiseTooltip(new RichTextBuilder { ThrowOn = "cell_storage_pending" }, cell);
        ModHook.RaiseTooltip(new RichTextBuilder { ThrowOn = "cell_storage_pending" }, cell);

        var item = new GameItem(ControllerItem.ItemId);
        var builder = new RichTextBuilder { ThrowOn = "controller_energy_idle:3" };
        ModHook.RaiseTooltip(builder, item);
        builder = new RichTextBuilder { ThrowOn = "controller_energy_idle:3" };
        ModHook.RaiseTooltip(builder, item);

        Assert.That(errors, Has.Count.EqualTo(2), string.Join("|", errors));
        Assert.That(errors[0], Does.Contain("digital_storage:cell"));
        Assert.That(errors[1], Does.Contain("digital_storage:controller"));
    }

    [Test]
    public void Dispatcher_StopsBetweenContributorsWhenDisabledReentrantly()
    {
        var calls = 0;
        NativeTooltipDispatcher? dispatcher = null;
        var contributors = new INativeTooltipContributor[]
        {
            new TestContributor("first", _ => dispatcher!.Disable()),
            new TestContributor("second", _ => calls++)
        };
        dispatcher = new NativeTooltipDispatcher(new NativeNetworkScanner(new Settings()), contributors,
            (_, _) => Assert.Fail("unexpected failure"));
        dispatcher.OnCreateTooltipLate(new RichTextBuilder(), new GameItem("unrelated"));
        Assert.That(calls, Is.Zero);
    }

    private static TooltipComposition Create(Settings settings, GridNetworkPowerCoordinator power, List<string> errors,
        CellLoreCache? lore = null) => new(new NativeNetworkScanner(settings), power, new ModText(),
        lore ?? new CellLoreCache(new ProbablyStolen.DigitalStorage.Common.Application.Events.StorageEventBus(errors.Add), _ => false, () => 0, error => errors.Add(error.Message)), _ => null, errors.Add, item => "at " + item.identifier);

    private sealed class TestContributor : INativeTooltipContributor
    {
        private readonly Action<NativeTooltipContext> _append;
        internal TestContributor(string path, Action<NativeTooltipContext> append)
        {
            Identity = new Identifier("test", path);
            _append = append;
        }
        public Identifier Identity { get; }
        public void Append(NativeTooltipContext context) => _append(context);
    }

    private sealed class Settings : IGridPowerSettingsPort
    {
        internal int Calls;
        internal Action? OnRead;
        public int GetPowerUsage(GridNodeKind kind)
        {
            Calls++;
            OnRead?.Invoke();
            return kind switch
            {
                GridNodeKind.Terminal => 1,
                GridNodeKind.Drive => 2,
                _ => 3
            };
        }
    }
}
