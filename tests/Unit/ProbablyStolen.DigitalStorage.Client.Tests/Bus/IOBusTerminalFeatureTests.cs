using ProbablyStolen.DigitalStorage.Api.Client;
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Client.Machines.Bus;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.AdvancedLogistics;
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

    private (TerminalRegistry Registry, UiDockModel Docks, FakePlatform Platform) Create(IOBusKind kind = IOBusKind.Import,
        FakeQuantities? quantities = null)
    {
        _log.Clear();
        var platform = new FakePlatform();
        var registry = IOBusTerminalFeature.CreateRegistry(new MemoryConfig(), _log.Add, platform, kind,
            extended => { if (quantities != null) AdvancedLogisticsFeature.Register(extended, quantities); });
        var docks = new UiDockModel(registry, new UniversalTerminalHandler(registry, new MemoryStore(), _log.Add), _log.Add);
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

        Assert.That(Rail(docks, Context(IOBusTerminalFeature.TerminalName), TerminalRailSide.Right).Entries.Select(button => button.Id),
            Is.EqualTo(expected));
        Assert.That(Rail(docks, Context(IOBusTerminalFeature.TerminalName), TerminalRailSide.Left).Entries.Select(button => button.Id),
            Is.EqualTo(new[] { ModulesFeature.ActionId, IOBusTerminalFeature.SchedulingActionId }));
    }

    [Test]
    public void SlotPage_HasBackModeAndGlobalRuleOnTheLeftAndRuleActionsOnTheRight()
    {
        var (_, docks, platform) = Create();
        platform.ListActions.Count = 1;
        var context = ScreenContext(IOBusTerminalFeature.SlotScreenId, current: IOBusTerminalFeature.TerminalName);

        Assert.That(Rail(docks, context, TerminalRailSide.Left).Entries.Select(button => button.Id), Is.EqualTo(new[]
        {
            ScreenBackButton.ActionIdFor(IOBusTerminalFeature.SlotScreenId), IOBusTerminalFeature.ModeActionId,
            IOBusTerminalFeature.AddGlobalActionId
        }));
        Assert.That(Rail(docks, context, TerminalRailSide.Right).Entries.Select(button => button.Id),
            Is.EqualTo(new[] { "import_bus.list.configure", "import_bus.list.delete", "import_bus.list.copy" }));

        docks.Press(TerminalRailSide.Left, context, IOBusTerminalFeature.ModeActionId, false);
        Assert.That(platform.Mode, Is.EqualTo(PartitionMode.Blacklist));
        Assert.That(Rail(docks, context, TerminalRailSide.Left).Entries.Single(button => button.Id == IOBusTerminalFeature.ModeActionId)
            .Appearance.IconKey, Is.EqualTo("button_blacklist"));
    }

    [TestCase(IOBusKind.Import)]
    [TestCase(IOBusKind.Export)]
    public void SlotSwitch_IsOnTheOverviewAndSlotPageButNotOnRulePages(IOBusKind kind)
    {
        var (_, docks, platform) = Create(kind);
        platform.OverviewActions.Count = platform.ListActions.Count = 1;
        platform.Switch = BusSlotSwitch.Of(new[] { BusSlotConfig.New(0) });
        var overview = Context(IOBusTerminalFeature.TerminalName);
        var slotPage = ScreenContext(IOBusTerminalFeature.SlotScreenId, current: IOBusTerminalFeature.TerminalName);

        Assert.That(_log, Is.Empty);
        Assert.That(Rail(docks, overview, TerminalRailSide.Right).Entries.Select(button => button.Id).Take(2),
            Is.EqualTo(new[] { "import_bus.overview.configure", IOBusTerminalFeature.OverviewSwitchActionId }));
        Assert.That(Rail(docks, slotPage, TerminalRailSide.Right).Entries.Select(button => button.Id).First(),
            Is.EqualTo(IOBusTerminalFeature.SlotSwitchActionId));
        foreach (var screen in new[] { IOBusTerminalFeature.RuleScreenId, IOBusTerminalFeature.FluidRuleScreenId })
            Assert.That(Rail(docks, ScreenContext(screen, current: IOBusTerminalFeature.TerminalName), TerminalRailSide.Right).Entries, Is.Empty);

        docks.Press(TerminalRailSide.Right, overview, IOBusTerminalFeature.OverviewSwitchActionId, false);
        docks.Press(TerminalRailSide.Right, slotPage, IOBusTerminalFeature.SlotSwitchActionId, false);
        Assert.That(platform.SwitchPresses, Is.EqualTo(2));
    }

    [TestCase(IOBusKind.Import)]
    [TestCase(IOBusKind.Export)]
    public void RuleDock_MultipleSelected_OffersOnlyBatchDelete(IOBusKind kind)
    {
        var (_, docks, platform) = Create(kind);
        platform.ListActions.Count = 3;
        var context = ScreenContext(IOBusTerminalFeature.SlotScreenId, current: IOBusTerminalFeature.TerminalName);

        var button = Rail(docks, context, TerminalRailSide.Right).Entries.Single();
        Assert.That(button.Id, Is.EqualTo(IOBusTerminalFeature.ListActionPrefix + ".delete"));
        Assert.That(button.Appearance.TooltipKey, Is.EqualTo("slot_quick_delete_many_tip"));
        docks.Press(TerminalRailSide.Right, context, button.Id, false);
        Assert.That(platform.ListActions.DeleteCalls, Is.EqualTo(1));
        Assert.That(platform.OverviewActions.DeleteCalls, Is.Zero);
        platform.ListActions.Count = 0;
        Assert.That(Rail(docks, context, TerminalRailSide.Right).Entries, Is.Empty);
    }

    [Test]
    public void ImportBus_OverviewSchedulingCyclesBetweenDefaultAndRoundRobin()
    {
        var (_, docks, platform) = Create();
        var overview = Context(IOBusTerminalFeature.TerminalName);

        docks.Press(TerminalRailSide.Left, overview, IOBusTerminalFeature.SchedulingActionId, false);
        Assert.That(platform.Scheduling, Is.EqualTo(BusSchedulingMode.RoundRobin));
        docks.Press(TerminalRailSide.Left, overview, IOBusTerminalFeature.SchedulingActionId, false);
        Assert.That(platform.Scheduling, Is.EqualTo(BusSchedulingMode.Default));
    }

    [Test]
    public void ExportBus_HasSchedulingOnTheOverviewAndNoModeButton()
    {
        _log.Clear();
        var platform = new FakePlatform { Kind = IOBusKind.Export };
        var registry = IOBusTerminalFeature.CreateRegistry(new MemoryConfig(), _log.Add, platform, IOBusKind.Export, _ => { });
        var docks = new UiDockModel(registry, new UniversalTerminalHandler(registry, new MemoryStore(), _log.Add), _log.Add);
        var overview = Context(IOBusTerminalFeature.TerminalName);
        var slotPage = ScreenContext(IOBusTerminalFeature.SlotScreenId, current: IOBusTerminalFeature.TerminalName);

        Assert.That(_log, Is.Empty);
        Assert.That(Rail(docks, overview, TerminalRailSide.Left).Entries.Select(button => button.Id),
            Is.EqualTo(new[] { IOBusTerminalFeature.SchedulingActionId, ModulesFeature.ActionId }).Or
                .EqualTo(new[] { ModulesFeature.ActionId, IOBusTerminalFeature.SchedulingActionId }));
        Assert.That(Rail(docks, slotPage, TerminalRailSide.Left).Entries.Select(button => button.Id), Is.EqualTo(new[]
        {
            ScreenBackButton.ActionIdFor(IOBusTerminalFeature.SlotScreenId), IOBusTerminalFeature.AddGlobalActionId
        }));

        docks.Press(TerminalRailSide.Left, overview, IOBusTerminalFeature.SchedulingActionId, false);
        Assert.That(platform.Scheduling, Is.EqualTo(BusSchedulingMode.RoundRobin));
        Assert.That(Rail(docks, overview, TerminalRailSide.Left).Entries.Single(button => button.Id == IOBusTerminalFeature.SchedulingActionId)
            .Appearance.IconKey, Is.EqualTo("button_bus_schedule_round_robin"));
    }

    [Test]
    public void UnreadableConfiguration_HidesTheSlotPageEditButtons()
    {
        var (_, docks, platform) = Create();
        platform.Editable = false;
        var context = ScreenContext(IOBusTerminalFeature.SlotScreenId, current: IOBusTerminalFeature.TerminalName);

        Assert.That(Rail(docks, context, TerminalRailSide.Left).Entries.Select(button => button.Id),
            Is.EqualTo(new[] { ScreenBackButton.ActionIdFor(IOBusTerminalFeature.SlotScreenId) }));
    }

    [TestCase(IOBusKind.Import)]
    [TestCase(IOBusKind.Export)]
    public void QuantityRules_SitOnTheRightDockOfAnEditableItemRulePage(IOBusKind kind)
    {
        var quantities = new FakeQuantities();
        var (_, docks, _) = Create(kind, quantities);
        var rulePage = ScreenContext(IOBusTerminalFeature.RuleScreenId, current: IOBusTerminalFeature.TerminalName);
        var slotPage = ScreenContext(IOBusTerminalFeature.SlotScreenId, current: IOBusTerminalFeature.TerminalName);

        Assert.That(_log, Is.Empty);
        Assert.That(Rail(docks, rulePage, TerminalRailSide.Right).Entries.Select(button => button.Id),
            Is.EqualTo(new[] { AdvancedLogisticsFeature.ActionId }));
        Assert.That(Rail(docks, rulePage, TerminalRailSide.Right).Entries.Single().Appearance.IconKey,
            Is.EqualTo(AdvancedLogisticsFeature.IconKey));
        Assert.That(Rail(docks, rulePage, TerminalRailSide.Left).Entries.Select(button => button.Id),
            Is.EqualTo(new[] { ScreenBackButton.ActionIdFor(IOBusTerminalFeature.RuleScreenId) }));
        Assert.That(Rail(docks, slotPage, TerminalRailSide.Right).Entries.Select(button => button.Id),
            Has.No.Member(AdvancedLogisticsFeature.SlotActionId));

        docks.Press(TerminalRailSide.Right, rulePage, AdvancedLogisticsFeature.ActionId, false);
        Assert.That(quantities.Opened, Is.EqualTo(1));
    }

    [TestCase(IOBusKind.Import)]
    [TestCase(IOBusKind.Export)]
    public void QuantityRulesShortcut_SingleEditableSelection_OpensFromTheRightDock(IOBusKind kind)
    {
        var quantities = new FakeQuantities { SelectedItemRule = true };
        var (_, docks, platform) = Create(kind, quantities);
        platform.ListActions.Count = 1;
        var context = ScreenContext(IOBusTerminalFeature.SlotScreenId, current: IOBusTerminalFeature.TerminalName);

        Assert.That(_log, Is.Empty);
        var entries = Rail(docks, context, TerminalRailSide.Right).Entries;
        Assert.That(entries.Select(button => button.Id), Is.EqualTo(new[]
        {
            "import_bus.list.configure", AdvancedLogisticsFeature.SlotActionId, "import_bus.list.delete", "import_bus.list.copy"
        }));
        var shortcut = entries.Single(button => button.Id == AdvancedLogisticsFeature.SlotActionId);
        Assert.That(shortcut.Appearance.IconKey, Is.EqualTo(AdvancedLogisticsFeature.IconKey));
        docks.Press(TerminalRailSide.Right, context, shortcut.Id, false);
        Assert.That(quantities.Opened, Is.EqualTo(1));
    }

    [Test]
    public void QuantityRulesShortcut_LostSelection_RejectsAStalePress()
    {
        var quantities = new FakeQuantities { SelectedItemRule = true };
        var (_, docks, _) = Create(quantities: quantities);
        var context = ScreenContext(IOBusTerminalFeature.SlotScreenId, current: IOBusTerminalFeature.TerminalName);
        var button = Rail(docks, context, TerminalRailSide.Right).Entries.Single();
        quantities.SelectedItemRule = false;

        docks.Press(TerminalRailSide.Right, context, button.Id, false);
        Assert.That(quantities.Opened, Is.Zero);
        Assert.That(Rail(docks, context, TerminalRailSide.Right).Entries, Is.Empty);
    }

    [Test]
    public void QuantityRules_HideWhenThePageCannotEditThem()
    {
        var quantities = new FakeQuantities { Editable = false, SelectedItemRule = true };
        var (_, docks, _) = Create(quantities: quantities);
        var rulePage = ScreenContext(IOBusTerminalFeature.RuleScreenId, current: IOBusTerminalFeature.TerminalName);
        var slotPage = ScreenContext(IOBusTerminalFeature.SlotScreenId, current: IOBusTerminalFeature.TerminalName);

        Assert.That(Rail(docks, rulePage, TerminalRailSide.Right).Entries, Is.Empty);
        Assert.That(Rail(docks, slotPage, TerminalRailSide.Right).Entries, Is.Empty);
    }

    [Test]
    public void QuantityRulesPage_ReturnsThroughTheLeftDock()
    {
        var (registry, docks, _) = Create(quantities: new FakeQuantities());
        var page = ScreenContext(AdvancedLogisticsFeature.ScreenId, current: IOBusTerminalFeature.TerminalName);

        Assert.That(ScreenBackButton.IsRegistered(registry, AdvancedLogisticsFeature.ScreenId), Is.True);
        Assert.That(Rail(docks, page, TerminalRailSide.Left).Entries.Select(button => button.Id),
            Is.EqualTo(new[] { AdvancedLogisticsFeature.BackActionId }));
    }

    private sealed class FakeQuantities : IAdvancedLogisticsPlatform
    {
        public bool Editable { get; set; } = true;
        public bool SelectedItemRule { get; set; }
        public int Opened { get; private set; }
        public bool CanEditQuantities(TerminalContext context) => Editable &&
            (context.ScreenId != IOBusTerminalFeature.SlotScreenId || SelectedItemRule);
        public void OpenQuantityRules(TerminalContext context) => Opened++;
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
        public void OpenModules(TerminalContext context) => context.Commands.PushScreen(new TestScreen(ModulesFeature.ScreenId));
        public PartitionMode? ReadMode(TerminalContext context) => Editable ? Mode : null;
        public void ToggleMode(TerminalContext context) =>
            Mode = Mode == PartitionMode.Whitelist ? PartitionMode.Blacklist : PartitionMode.Whitelist;
        public IOBusKind Kind { get; init; } = IOBusKind.Import;
        public BusSlotSwitch? Switch { get; set; }
        public int SwitchPresses { get; private set; }
        public BusSlotSwitch? ReadSwitch(TerminalContext context) => Switch;
        public void PressSwitch(TerminalContext context) => SwitchPresses++;
        public BusSchedulingMode Scheduling { get; private set; }
        public BusSchedulingMode? ReadScheduling(TerminalContext context) => Editable ? Scheduling : null;
        public void CycleScheduling(TerminalContext context) => Scheduling = IOBusTerminalFeature.NextScheduling(Scheduling, Kind);
        public bool EditsFluids(TerminalContext context) => Fluids;

        public bool Fluids { get; set; }

        public void AddRule(TerminalContext context)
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
