using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Common.Contracts.Transfers;
using ProbablyStolen.DigitalStorage.Common.Diagnostics;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Fluids;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Platform.Behaviors;
using ProbablyStolen.DigitalStorage.Platform.Content;
using ProbablyStolen.DigitalStorage.Platform.Diagnostics;
using ProbablyStolen.DigitalStorage.Platform.Events;
using ProbablyStolen.DigitalStorage.Platform.Localization;
using ProbablyStolen.DigitalStorage.Platform.Logistics;
using ProbablyStolen.DigitalStorage.Platform.Network;

namespace ProbablyStolen.DigitalStorage.IntegrationTests;

/// <summary>What a dropped target button links, and which native changes make a fluid slot run again.</summary>
[TestFixture]
public sealed class FluidBusLinkTests
{
    private static readonly BusTargetKey Target = BusTargetKey.NamedInventory("fluid-target");
    private IoPortTransferFixture _fixture = null!;
    private BusTargetResolver _targets = null!;
    private FakeFluidBusStrategy _fluids = null!;
    private BusTickManagerService _buses = null!;

    [SetUp]
    public void SetUp()
    {
        _fixture = new IoPortTransferFixture();
        _targets = new BusTargetResolver(new ModText(), () => 0, containers: new Bottles());
        _targets.Registry.NamedOwnerless = _ => 1;
        _fluids = new FakeFluidBusStrategy();
        var categories = new LogCategories();
        var category = categories.Register("log_bus_test", null, "bus test", LogVerbosity.Warning, true);
        categories.Freeze();
        var logger = new DiagnosticLogger(categories, _ => new LogCategorySettings(true, LogVerbosity.Warning), (_, line) => Assert.Fail(line));
        _buses = new BusTickManagerService(new GridNetworkPowerCoordinator { Storage = _fixture.Storage }, _fixture.Scanner, _targets,
            BuiltinBusLayouts.Create(), new CategoryLog(logger, category), _fixture.NetworkEvents, _fixture.Events, _fluids,
            TimeSpan.FromMinutes(1));
    }

    [TearDown]
    public void TearDown()
    {
        _buses.Dispose();
        _fixture.Dispose();
    }

    [Test]
    public void Drop_OnAMachineSlot_LinksLiquidOnlyWhileItHoldsAContainer()
    {
        var slot = new GameSlotInventory { identifier = "fluid-target" };

        Assert.That(_targets.TryPlanLink(slot, null, IOBusKind.Export, out var empty, out _), Is.True);
        Assert.That((empty.Content, empty.Key), Is.EqualTo((BusSlotContent.Items, Target)));

        slot.Place(new GameItem("wine"));
        Assert.That(_targets.TryPlanLink(slot, null, IOBusKind.Export, out var wine, out _), Is.True);
        Assert.That(wine.Content, Is.EqualTo(BusSlotContent.Items));

        slot.childItem!.parentInventory!.Expel(slot.childItem);
        var bottle = new GameItem("bottle");
        slot.Place(bottle);
        Assert.That(_targets.TryPlanLink(slot, bottle, IOBusKind.Export, out var filled, out _), Is.True);
        Assert.That((filled.Content, filled.Key), Is.EqualTo((BusSlotContent.Fluids, Target)), "the slot is linked, not the bottle in it");
    }

    [Test]
    public void Drop_InAGrid_LinksTheContainerUnderThePointerOrTheWholeGrid()
    {
        var grid = new GameGridInventory { identifier = "fluid-target" };
        var bottle = new GameItem("bottle") { uniqueId = 71 };
        var apple = new GameItem("apple") { uniqueId = 72 };
        var foreign = new GameItem("foreign") { uniqueId = 73 };
        grid.Place(bottle);
        grid.Place(apple);
        grid.Place(foreign);

        Assert.That(_targets.TryPlanLink(grid, bottle, IOBusKind.Import, out var liquid, out _), Is.True);
        Assert.That((liquid.Content, liquid.Key), Is.EqualTo((BusSlotContent.Fluids, BusTargetKey.Container(71))));
        Assert.That(liquid.Container, Is.SameAs(bottle));
        foreach (var under in new[] { null, apple })
        {
            Assert.That(_targets.TryPlanLink(grid, under, IOBusKind.Import, out var items, out _), Is.True);
            Assert.That((items.Content, items.Key), Is.EqualTo((BusSlotContent.Items, Target)));
        }

        Assert.That(_targets.TryPlanLink(grid, foreign, IOBusKind.Import, out _, out var refusal), Is.False);
        Assert.That(refusal, Is.EqualTo("bus_refuse_not_owned"));
    }

    [Test]
    public void SlotLink_FollowsWhicheverContainerIsPutInAndWaitsWithoutOne()
    {
        var slot = new GameSlotInventory();
        _targets.Registry.Targets.Add(Target, slot);
        var part = Attach(IOBusKind.Import, Target);

        Run(part);
        Assert.That(part.Targets[0], Is.EqualTo(BusTargetStatus.Connected));
        Assert.That(_fluids.Imports, Is.Empty);

        var first = new GameItem("bottle");
        slot.UncheckedAccept(first);
        _buses.OnFrame();
        slot.Expel(first);
        _buses.OnFrame();
        var second = new GameItem("bottle");
        slot.UncheckedAccept(second);
        _buses.OnFrame();

        Assert.That(_fluids.Imports.Select(run => run.Container), Is.EqualTo(new[] { first, second }));
        Assert.That(_fluids.Imports.All(run => run.Current), Is.True);
    }

    [TestCase(IOBusKind.Import)]
    [TestCase(IOBusKind.Export)]
    public void LiquidChange_WakesTheSlotOnceAndItsOwnMovesDoNot(IOBusKind kind)
    {
        var slot = new GameSlotInventory();
        var bottle = new GameItem("bottle");
        slot.Place(bottle);
        _targets.Registry.Targets.Add(Target, slot);
        var part = Attach(kind, Target);
        // Every move changes the bottle, which must not queue the slot again.
        _fluids.OnImport = container =>
        {
            _fixture.Events.Post(new FluidContentsChanged(container));
            return (new BusRunResult(5, 0, null), false);
        };
        _fluids.OnExport = target =>
        {
            _fixture.Events.Post(new FluidContentsChanged(target.Container));
            return new BusRunResult(0, 0, "bus_export_target_full", BusWait.Room);
        };
        Run(part);
        _buses.OnFrame();
        Assert.That(Runs(kind), Is.EqualTo(1));

        _fixture.Events.Post(new FluidContentsChanged(new GameItem("bottle")));
        _buses.OnFrame();
        Assert.That(Runs(kind), Is.EqualTo(1), "another container is not this slot's");

        _fixture.Events.Post(new FluidContentsChanged(bottle));
        _buses.OnFrame();
        Assert.That(Runs(kind), Is.EqualTo(2));
    }

    [Test]
    public void ContainerLink_IsLostWhileCarriedAndResumesWhereverItIsPutDown()
    {
        var shelf = new GameGridInventory();
        var bottle = new GameItem("bottle") { uniqueId = 71 };
        shelf.Place(bottle);
        _targets.Registry.Shop.Add(bottle);
        var part = Attach(IOBusKind.Import, BusTargetKey.Container(71));
        Run(part);
        Assert.That(_fluids.Imports, Has.Count.EqualTo(1));

        shelf.Expel(bottle);
        Run(part);
        Assert.That(part.Targets[0], Is.EqualTo(BusTargetStatus.Lost));
        Assert.That(_fluids.Imports, Has.Count.EqualTo(1));

        new GameGridInventory().UncheckedAccept(bottle);
        _buses.OnFrame();
        Assert.That(part.Targets[0], Is.EqualTo(BusTargetStatus.Connected));
        Assert.That(_fluids.Imports, Has.Count.EqualTo(2));
    }

    [Test]
    public void MissingContainer_IsNotScannedForAgainUntilItMayHaveReturned()
    {
        var part = Attach(IOBusKind.Import, BusTargetKey.Container(71));
        Run(part);
        Assert.That(part.Targets[0], Is.EqualTo(BusTargetStatus.Lost));
        for (var frame = 0; frame < 5; frame++)
        {
            _fixture.NetworkEvents.PostTransferRetry();
            Run(part);
        }
        Assert.That(_targets.Registry.Items.ScanCount, Is.EqualTo(1));

        var bottle = new GameItem("bottle") { uniqueId = 71 };
        new GameGridInventory().Place(bottle);
        _targets.Registry.Shop.Add(bottle);
        _buses.NotifyTargetsMayRecover();
        _buses.OnFrame();

        Assert.That(part.Targets[0], Is.EqualTo(BusTargetStatus.Connected));
        Assert.That(_targets.Registry.Items.ScanCount, Is.EqualTo(2));
    }

    [Test]
    public void SlotWithUnreadableContent_IsPausedAndMovesNeitherItemsNorLiquid()
    {
        var slot = new GameSlotInventory();
        slot.Place(new GameItem("bottle"));
        _targets.Registry.Targets.Add(Target, slot);
        var part = Attach(IOBusKind.Import, Target, text =>
        {
            var lines = text.Split('\n');
            var content = Array.FindIndex(lines, line => line.StartsWith("slot:0\ttype", StringComparison.Ordinal));
            Assert.That(content, Is.GreaterThan(0));
            lines[content] = "slot:0\ttype\t9\tgas";
            return string.Join("\n", lines);
        });

        Run(part);

        Assert.That(_fluids.Imports, Is.Empty);
        Assert.That(slot.childItem, Is.Not.Null);
        Assert.That(part.Results[0].ReasonKey, Is.EqualTo(IOBusPart.PausedReason));
    }

    [TestCase(IOBusKind.Import)]
    [TestCase(IOBusKind.Export)]
    public void SlotTurnedOff_IgnoresLiquidChangesUntilItIsTurnedOn(IOBusKind kind)
    {
        var slot = new GameSlotInventory();
        var bottle = new GameItem("bottle");
        slot.Place(bottle);
        _targets.Registry.Targets.Add(Target, slot);
        var part = Attach(kind, Target);
        Run(part);
        Assert.That(Runs(kind), Is.EqualTo(1));

        Switch(false);
        _buses.OnFrame();
        _fixture.Events.Post(new FluidContentsChanged(bottle));
        _buses.OnFrame();
        _buses.OnNightWindow(1);
        _buses.OnNightWindow(3);
        Assert.That(Runs(kind), Is.EqualTo(1));

        Switch(true);
        _buses.OnFrame();
        Assert.That(Runs(kind), Is.EqualTo(2));

        void Switch(bool enabled)
        {
            var config = part.ReadConfig(out var tags).Config;
            Assert.That(part.Save(tags, config.With(config.Slots.Single().With(enabled: enabled))), Is.True);
        }
    }

    [Test]
    public void ItemAndFluidSlots_OfOneExportBus_BothRun()
    {
        var bottles = new GameSlotInventory();
        bottles.Place(new GameItem("bottle"));
        _targets.Registry.Targets.Add(Target, bottles);
        var itemKey = BusTargetKey.NamedInventory("items");
        _targets.Registry.Targets.Add(itemKey, new GameGridInventory());
        _fluids.OnExport = _ => new BusRunResult(0, 0, null, BusWait.Items);
        var items = BusSlotConfig.New(1).With(target: itemKey, itemRules: new[] { PartitionRule.ForSample("a", 0, new ItemKey("apple")) });
        var part = Attach(IOBusKind.Export, Target, other: items);

        Run(part);

        Assert.That(part.Results.Keys, Is.EquivalentTo(new[] { 0, 1 }));
        Assert.That(_fluids.Exports.Single().Select(target => target.Ordinal), Is.EqualTo(new[] { 0 }));
    }

    private int Runs(IOBusKind kind) => kind == IOBusKind.Import ? _fluids.Imports.Count : _fluids.Exports.Count;

    private void Run(IOBusPart part)
    {
        _buses.MarkAll(part.Bus);
        _buses.OnFrame();
    }

    private IOBusPart Attach(IOBusKind kind, BusTargetKey target, Func<string, string>? edit = null, BusSlotConfig? other = null)
    {
        var import = kind == IOBusKind.Import;
        var definition = import ? IOBusDefinition.Import : IOBusDefinition.Export;
        IBusTagFormat format = import ? ImportBusTagFormat.Instance : ExportBusTagFormat.Instance;
        var bus = new GameItem(definition.ItemId) { uniqueId = 50 };
        _fixture.Grid.Place(bus);
        _fixture.Grid.Touch(_fixture.AddTerminal(), bus);
        var rule = new BusFluidRule("w", 0, new[] { new FluidCondition(FluidKey.Of("water"), PartitionOperator.Contains) });
        var slots = new List<BusSlotConfig> { BusSlotConfig.New(0).With(target: target, content: BusSlotContent.Fluids, fluidRules: new[] { rule }) };
        if (other != null) slots.Add(other);
        var text = format.Encode(BusConfig.Of(slots));
        bus.ModifyTag(format.RecordsTag, tag => tag.SetString(edit?.Invoke(text) ?? text).Enable());
        SaveManager.IsDecoding = true;
        try { _buses.Attach(bus, definition); }
        finally { SaveManager.IsDecoding = false; }
        return _buses.Find(bus)!;
    }

    private sealed class Bottles : IContainerItemStrategy
    {
        public KeyType KeyType => KeyType.Fluids();

        public ContainerRefusal Judge(GameItem item) => item.identifier switch
        {
            "bottle" => ContainerRefusal.None,
            "foreign" => ContainerRefusal.NotOwned,
            "wine" => ContainerRefusal.Wine,
            _ => ContainerRefusal.NotContainer,
        };

        public void PlayFillSound(GameItem item)
        {
        }

        public void PlayEmptySound(GameItem item)
        {
        }
    }
}
