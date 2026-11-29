using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.ImportBus;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Modules;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using ProbablyStolen.DigitalStorage.Client.Tests.Terminal;
using static ProbablyStolen.DigitalStorage.Client.Tests.Terminal.TerminalFixtures;

namespace ProbablyStolen.DigitalStorage.Client.Tests.ImportBus;

[TestFixture]
public sealed class ImportBusTerminalFeatureTests
{
    private readonly List<string> _log = new();

    private (TerminalRegistry Registry, TerminalDocks Docks, FakePlatform Platform) Create()
    {
        _log.Clear();
        var platform = new FakePlatform();
        var registry = ImportBusTerminalFeature.CreateRegistry(new MemoryConfig(), _log.Add, platform);
        var docks = new TerminalDocks(registry, new UniversalTerminalHandler(registry, new MemoryStore(), _log.Add), _log.Add);
        return (registry, docks, platform);
    }

    [Test]
    public void Registry_FreezesWithoutRefusedRegistrations()
    {
        var (registry, _, _) = Create();

        Assert.That(registry.Terminals.Select(terminal => terminal.TerminalName), Is.EqualTo(new[] { ImportBusTerminalFeature.TerminalName }));
        Assert.That(_log, Is.Empty);
    }

    [TestCase(0, new string[0])]
    [TestCase(1, new[] { "import_bus.overview.configure", "import_bus.overview.clear_link", "import_bus.overview.delete", "import_bus.overview.copy" })]
    [TestCase(2, new[] { "import_bus.overview.clear_link", "import_bus.overview.delete" })]
    public void OverviewRightDock_FollowsTheSelection(int selected, string[] expected)
    {
        var (_, docks, platform) = Create();
        platform.OverviewActions.Count = selected;

        Assert.That(docks.Find(DockSide.Right)!.GetButtons(Context(ImportBusTerminalFeature.TerminalName)).Select(button => button.Id),
            Is.EqualTo(expected));
        Assert.That(docks.Find(DockSide.Left)!.GetButtons(Context(ImportBusTerminalFeature.TerminalName)).Select(button => button.Id),
            Is.EqualTo(new[] { ModulesFeature.ActionId }));
    }

    [Test]
    public void SlotPage_HasBackModeAndGlobalRuleOnTheLeftAndRuleActionsOnTheRight()
    {
        var (_, docks, platform) = Create();
        platform.ListActions.Count = 1;
        var context = ScreenContext(ImportBusTerminalFeature.SlotScreenId, current: ImportBusTerminalFeature.TerminalName);

        Assert.That(docks.Find(DockSide.Left)!.GetButtons(context).Select(button => button.Id), Is.EqualTo(new[]
        {
            ScreenBackButton.ActionIdFor(ImportBusTerminalFeature.SlotScreenId), ImportBusTerminalFeature.ModeActionId,
            ImportBusTerminalFeature.AddGlobalActionId
        }));
        Assert.That(docks.Find(DockSide.Right)!.GetButtons(context).Select(button => button.Id),
            Is.EqualTo(new[] { "import_bus.list.configure", "import_bus.list.delete", "import_bus.list.copy" }));

        docks.Find(DockSide.Left)!.Press(context, ImportBusTerminalFeature.ModeActionId, false);
        Assert.That(platform.Mode, Is.EqualTo(PartitionMode.Blacklist));
        Assert.That(docks.Find(DockSide.Left)!.GetButtons(context).Single(button => button.Id == ImportBusTerminalFeature.ModeActionId)
            .Appearance.IconKey, Is.EqualTo("button_blacklist"));
    }

    [Test]
    public void UnreadableConfiguration_HidesTheSlotPageEditButtons()
    {
        var (_, docks, platform) = Create();
        platform.Editable = false;
        var context = ScreenContext(ImportBusTerminalFeature.SlotScreenId, current: ImportBusTerminalFeature.TerminalName);

        Assert.That(docks.Find(DockSide.Left)!.GetButtons(context).Select(button => button.Id),
            Is.EqualTo(new[] { ScreenBackButton.ActionIdFor(ImportBusTerminalFeature.SlotScreenId) }));
    }

    private sealed class FakePlatform : IImportBusTerminalPlatform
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
        public void AddGlobalRule(TerminalContext context)
        {
        }
    }

    private sealed class FakeActions : ISlotDockActions
    {
        public int Count { get; set; }
        public int SelectedCount(TerminalContext context) => Count;
        public void Configure(TerminalContext context)
        {
        }
        public void Delete(TerminalContext context)
        {
        }
        public void Duplicate(TerminalContext context)
        {
        }
        public void ClearLink(TerminalContext context)
        {
        }
    }
}
