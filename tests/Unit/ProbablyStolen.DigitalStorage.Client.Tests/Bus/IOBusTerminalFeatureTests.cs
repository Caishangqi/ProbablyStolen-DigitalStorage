using ProbablyStolen.DigitalStorage.Api.Client;
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.IOBus;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Modules;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Common.Domain.Machines.Bus;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Client.Tests.Terminal;
using static ProbablyStolen.DigitalStorage.Client.Tests.Terminal.TerminalFixtures;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Bus;

[TestFixture]
public sealed class IOBusTerminalFeatureTests
{
    private readonly List<string> _log = new();

    private (TerminalRegistry Registry, TerminalDocks Docks, FakePlatform Platform) Create(IOBusKind kind = IOBusKind.Import)
    {
        _log.Clear();
        var platform = new FakePlatform();
        var registry = IOBusTerminalFeature.CreateRegistry(new MemoryConfig(), _log.Add, platform, kind);
        var docks = new TerminalDocks(registry, new UniversalTerminalHandler(registry, new MemoryStore(), _log.Add), _log.Add);
        return (registry, docks, platform);
    }

    [Test]
    public void Registry_FreezesWithoutRefusedRegistrations()
    {
        var (registry, _, _) = Create();

        Assert.That(registry.Terminals.Select(terminal => terminal.TerminalName), Is.EqualTo(new[] { IOBusTerminalFeature.TerminalName }));
        Assert.That(_log, Is.Empty);
    }

    [TestCase(0, new string[0])]
    [TestCase(1, new[] { "import_bus.overview.configure", "import_bus.overview.clear_link", "import_bus.overview.delete", "import_bus.overview.copy" })]
    [TestCase(2, new[] { "import_bus.overview.clear_link", "import_bus.overview.delete" })]
    public void OverviewRightDock_FollowsTheSelection(int selected, string[] expected)
    {
        var (_, docks, platform) = Create();
        platform.OverviewActions.Count = selected;

        Assert.That(docks.Find(TerminalRailSide.Right)!.GetButtons(Context(IOBusTerminalFeature.TerminalName)).Select(button => button.Id),
            Is.EqualTo(expected));
        Assert.That(docks.Find(TerminalRailSide.Left)!.GetButtons(Context(IOBusTerminalFeature.TerminalName)).Select(button => button.Id),
            Is.EqualTo(new[] { ModulesFeature.ActionId }));
    }

    [Test]
    public void SlotPage_HasBackModeAndGlobalRuleOnTheLeftAndRuleActionsOnTheRight()
    {
        var (_, docks, platform) = Create();
        platform.ListActions.Count = 1;
        var context = ScreenContext(IOBusTerminalFeature.SlotScreenId, current: IOBusTerminalFeature.TerminalName);

        Assert.That(docks.Find(TerminalRailSide.Left)!.GetButtons(context).Select(button => button.Id), Is.EqualTo(new[]
        {
            ScreenBackButton.ActionIdFor(IOBusTerminalFeature.SlotScreenId), IOBusTerminalFeature.ModeActionId,
            IOBusTerminalFeature.AddGlobalActionId
        }));
        Assert.That(docks.Find(TerminalRailSide.Right)!.GetButtons(context).Select(button => button.Id),
            Is.EqualTo(new[] { "import_bus.list.configure", "import_bus.list.delete", "import_bus.list.copy" }));

        docks.Find(TerminalRailSide.Left)!.Press(context, IOBusTerminalFeature.ModeActionId, false);
        Assert.That(platform.Mode, Is.EqualTo(PartitionMode.Blacklist));
        Assert.That(docks.Find(TerminalRailSide.Left)!.GetButtons(context).Single(button => button.Id == IOBusTerminalFeature.ModeActionId)
            .Appearance.IconKey, Is.EqualTo("button_blacklist"));
    }

    [TestCase(IOBusKind.Import)]
    [TestCase(IOBusKind.Export)]
    public void RuleDock_MultipleSelected_OffersOnlyBatchDelete(IOBusKind kind)
    {
        var (_, docks, platform) = Create(kind);
        platform.ListActions.Count = 3;
        var context = ScreenContext(IOBusTerminalFeature.SlotScreenId, current: IOBusTerminalFeature.TerminalName);
        var right = docks.Find(TerminalRailSide.Right)!;

        var button = right.GetButtons(context).Single();
        Assert.That(button.Id, Is.EqualTo(IOBusTerminalFeature.ListActionPrefix + ".delete"));
        Assert.That(button.Appearance.TooltipKey, Is.EqualTo("slot_quick_delete_many_tip"));
        right.Press(context, button.Id, false);
        Assert.That(platform.ListActions.DeleteCalls, Is.EqualTo(1));
        Assert.That(platform.OverviewActions.DeleteCalls, Is.Zero);
        platform.ListActions.Count = 0;
        Assert.That(right.GetButtons(context), Is.Empty);
    }

    [Test]
    public void ExportBus_HasSchedulingOnTheOverviewAndNoModeButton()
    {
        _log.Clear();
        var platform = new FakePlatform();
        var registry = IOBusTerminalFeature.CreateRegistry(new MemoryConfig(), _log.Add, platform, IOBusKind.Export);
        var docks = new TerminalDocks(registry, new UniversalTerminalHandler(registry, new MemoryStore(), _log.Add), _log.Add);
        var overview = Context(IOBusTerminalFeature.TerminalName);
        var slotPage = ScreenContext(IOBusTerminalFeature.SlotScreenId, current: IOBusTerminalFeature.TerminalName);

        Assert.That(_log, Is.Empty);
        Assert.That(docks.Find(TerminalRailSide.Left)!.GetButtons(overview).Select(button => button.Id),
            Is.EqualTo(new[] { IOBusTerminalFeature.SchedulingActionId, ModulesFeature.ActionId }).Or
                .EqualTo(new[] { ModulesFeature.ActionId, IOBusTerminalFeature.SchedulingActionId }));
        Assert.That(docks.Find(TerminalRailSide.Left)!.GetButtons(slotPage).Select(button => button.Id), Is.EqualTo(new[]
        {
            ScreenBackButton.ActionIdFor(IOBusTerminalFeature.SlotScreenId), IOBusTerminalFeature.AddGlobalActionId
        }));

        docks.Find(TerminalRailSide.Left)!.Press(overview, IOBusTerminalFeature.SchedulingActionId, false);
        Assert.That(platform.Scheduling, Is.EqualTo(BusSchedulingMode.RoundRobin));
        Assert.That(docks.Find(TerminalRailSide.Left)!.GetButtons(overview).Single(button => button.Id == IOBusTerminalFeature.SchedulingActionId)
            .Appearance.IconKey, Is.EqualTo("button_bus_schedule_round_robin"));
    }

    [Test]
    public void UnreadableConfiguration_HidesTheSlotPageEditButtons()
    {
        var (_, docks, platform) = Create();
        platform.Editable = false;
        var context = ScreenContext(IOBusTerminalFeature.SlotScreenId, current: IOBusTerminalFeature.TerminalName);

        Assert.That(docks.Find(TerminalRailSide.Left)!.GetButtons(context).Select(button => button.Id),
            Is.EqualTo(new[] { ScreenBackButton.ActionIdFor(IOBusTerminalFeature.SlotScreenId) }));
    }

    private sealed class FakePlatform : IIOBusTerminalPlatform
    {
        public PartitionMode Mode { get; private set; } = PartitionMode.Whitelist;
        public bool Editable { get; set; } = true;
        public FakeActions OverviewActions { get; } = new();
        public FakeActions ListActions { get; } = new();
        public ISlotDockActions Overview => OverviewActions;
        public ISlotDockActions List => ListActions;
        public object CreateView(object window) => "overview";
        public ITerminalScreen CreateModulesScreen(object window) => new TestScreen(ModulesFeature.ScreenId);
        public PartitionMode? ReadMode(TerminalContext context) => Editable ? Mode : null;
        public void ToggleMode(TerminalContext context) =>
            Mode = Mode == PartitionMode.Whitelist ? PartitionMode.Blacklist : PartitionMode.Whitelist;
        public BusSchedulingMode Scheduling { get; private set; }
        public BusSchedulingMode? ReadScheduling(TerminalContext context) => Editable ? Scheduling : null;
        public void CycleScheduling(TerminalContext context) => Scheduling = IOBusTerminalFeature.NextScheduling(Scheduling);
        public void AddGlobalRule(TerminalContext context)
        {
        }
    }

    private sealed class FakeActions : ISlotDockActions
    {
        public int Count { get; set; }
        public int DeleteCalls { get; private set; }
        public int SelectedCount(TerminalContext context) => Count;
        public void Configure(TerminalContext context)
        {
        }
        public void Delete(TerminalContext context) => DeleteCalls++;
        public void Duplicate(TerminalContext context)
        {
        }
        public void ClearLink(TerminalContext context)
        {
        }
    }
}
