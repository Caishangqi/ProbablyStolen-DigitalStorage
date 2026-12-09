using ProbablyStolen.DigitalStorage.Api.Client;
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Stacks;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Diagnostics;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.DisplaySettings;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Modules;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.Partition;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.StorageTerminal;
using ProbablyStolen.DigitalStorage.Client.Terminal.Features.TerminalStyle;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Presentation;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using ProbablyStolen.DigitalStorage.Client.Workbench;
using ProbablyStolen.DigitalStorage.Common.Domain.Storage.Partition;
using static ProbablyStolen.DigitalStorage.Client.Tests.Terminal.TerminalFixtures;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Terminal;

[TestFixture]
public sealed class TerminalFeatureTests
{
    private readonly List<string> _log = new();
    private TerminalRegistry _registry = null!;
    private VerticalButtonBar _bar = null!;

    [SetUp]
    public void Build()
    {
        _log.Clear();
        _registry = new TerminalRegistry(new MemoryConfig(), _log.Add);
        StorageTerminalFeature.Register(_registry, window => "storage-view:" + window.GetHashCode());
        ModulesFeature.Register(_registry, _ => new TestScreen(ModulesFeature.ScreenId));
        TerminalStyleFeature.Register(_registry);
        DiagnosticsFeature.Register(_registry, _ => "diagnostics-view", _ => new TestScreen(DiagnosticsFeature.ScreenId), _log.Add);
        _registry.Freeze();
        _bar = new TerminalDocks(_registry, new UniversalTerminalHandler(_registry, new MemoryStore(), _log.Add), _log.Add).Find(TerminalRailSide.Left)!;
    }

    [Test]
    public void PartitionFeature_RegistersModeSizeDisplaySettingsAndItsOwnClearButton()
    {
        var registry = PartitionTerminalFeature.CreateRegistry(new MemoryConfig(), _log.Add, _ => "partition-view",
            _ => PartitionMode.Whitelist, _ => { }, _ => { }, _ => new TestScreen(DisplaySettingsFeature.ScreenId),
            new FakeSlotActions());
        var bar = new TerminalDocks(registry, new UniversalTerminalHandler(registry, new MemoryStore(), _log.Add), _log.Add).Find(TerminalRailSide.Left)!;

        Assert.That(registry.Terminals.Select(item => item.TerminalName), Is.EqualTo(new[] { "partition" }));
        Assert.That(bar.GetButtons(Context("partition")).Select(item => item.Id), Is.EqualTo(new[]
        {
            PartitionTerminalFeature.ModeActionName, PartitionTerminalFeature.SizeSettingName, DisplaySettingsFeature.ActionId,
            PartitionTerminalFeature.ClearActionName
        }));
        Assert.That(registry.Buttons.Select(item => item.Scope), Is.EqualTo(new[]
        {
            TerminalActionScope.AllViews, TerminalActionScope.AllViews, TerminalActionScope.AllViews, TerminalActionScope.Screen(DisplaySettingsFeature.ScreenId),
            TerminalActionScope.View(PartitionTerminalFeature.TerminalName), TerminalActionScope.View(PartitionTerminalFeature.TerminalName),
            TerminalActionScope.View(PartitionTerminalFeature.TerminalName), TerminalActionScope.View(PartitionTerminalFeature.TerminalName),
            TerminalActionScope.Screen(PartitionTerminalFeature.RuleScreenId)
        }));
        Assert.That(_bar.GetButtons(Context()).Select(item => item.Id), Does.Not.Contain(PartitionTerminalFeature.ClearActionName));
    }

    [Test]
    public void PartitionRuleScreen_LeftDockReturnsOnePage()
    {
        var registry = PartitionTerminalFeature.CreateRegistry(new MemoryConfig(), _log.Add, _ => "partition-view",
            _ => PartitionMode.Whitelist, _ => { }, _ => { }, _ => new TestScreen(DisplaySettingsFeature.ScreenId),
            new FakeSlotActions { Count = 1 });
        var docks = new TerminalDocks(registry, new UniversalTerminalHandler(registry, new MemoryStore(), _log.Add), _log.Add);
        var left = docks.Find(TerminalRailSide.Left)!;
        var commands = new RecordingCommands();
        var context = new TerminalContext(Array.Empty<string>(), false, PartitionTerminalFeature.TerminalName, commands,
            new object(), screenId: PartitionTerminalFeature.RuleScreenId, screenDepth: 1);
        var backId = ScreenBackButton.ActionIdFor(PartitionTerminalFeature.RuleScreenId);

        Assert.That(left.GetButtons(context).Select(item => item.Id), Is.EqualTo(new[] { backId }));
        Assert.That(docks.Find(TerminalRailSide.Right)!.GetButtons(context), Is.Empty);

        left.Press(context, backId, false);

        Assert.That(commands.Calls, Is.EqualTo(new[] { "pop" }));
    }

    [Test]
    public void PartitionModeAction_UsesTheCurrentWindowDraft()
    {
        var registry = new TerminalRegistry(new MemoryConfig(), _log.Add, PartitionTerminalFeature.TerminalName);
        registry.AddDock(TerminalRailSide.Left, "left_title");
        var modes = new Dictionary<object, Common.Domain.Storage.Partition.PartitionMode>();
        PartitionTerminalFeature.Register(registry, _ => "partition-view",
            context => modes[(object)context.Window], context =>
            {
                var window = (object)context.Window;
                modes[window] = modes[window] == Common.Domain.Storage.Partition.PartitionMode.Whitelist
                    ? Common.Domain.Storage.Partition.PartitionMode.Blacklist
                    : Common.Domain.Storage.Partition.PartitionMode.Whitelist;
            }, _ => { }, _ => new TestScreen(DisplaySettingsFeature.ScreenId), new FakeSlotActions());
        registry.Freeze();
        var firstWindow = new object();
        var secondWindow = new object();
        modes[firstWindow] = Common.Domain.Storage.Partition.PartitionMode.Whitelist;
        modes[secondWindow] = Common.Domain.Storage.Partition.PartitionMode.Blacklist;
        var action = ((ActionButton)registry.Buttons[0].Button).Action;
        var commands = new RecordingCommands();
        var first = new TerminalContext(Array.Empty<string>(), false, "partition", commands, firstWindow);
        var second = new TerminalContext(Array.Empty<string>(), false, "partition", commands, secondWindow);

        var firstAppearance = action.Appearance(first);
        var secondAppearance = action.Appearance(second);
        Assert.That((firstAppearance.IconKey, firstAppearance.TooltipArgKey),
            Is.EqualTo(("button_whitelist", "partition_mode_whitelist")));
        Assert.That((secondAppearance.IconKey, secondAppearance.TooltipArgKey),
            Is.EqualTo(("button_blacklist", "partition_mode_blacklist")));

        action.OnPress(first);

        Assert.That(modes[firstWindow], Is.EqualTo(Common.Domain.Storage.Partition.PartitionMode.Blacklist));
        Assert.That(modes[secondWindow], Is.EqualTo(Common.Domain.Storage.Partition.PartitionMode.Blacklist));
        Assert.That((action.Appearance(first).IconKey, action.Appearance(first).TooltipArgKey),
            Is.EqualTo(("button_blacklist", "partition_mode_blacklist")));
        Assert.That((action.Appearance(second).IconKey, action.Appearance(second).TooltipArgKey),
            Is.EqualTo((secondAppearance.IconKey, secondAppearance.TooltipArgKey)));
        Assert.That(action.Appearance(first).TooltipKey, Is.EqualTo("partition_mode_button"));
    }

    [TestCase(PartitionMode.Whitelist)]
    [TestCase(PartitionMode.Blacklist)]
    public void PartitionClearAction_ClearsOnlyTheCurrentWindowAndPreservesItsMode(PartitionMode mode)
    {
        var firstWindow = new object();
        var secondWindow = new object();
        var firstDraft = new PartitionDraft(new PartitionConfig(mode, Array.Empty<PartitionRule>()), 8, 4,
            () => Guid.NewGuid().ToString("N"));
        var secondDraft = new PartitionDraft(new PartitionConfig(mode, Array.Empty<PartitionRule>()), 8, 4,
            () => Guid.NewGuid().ToString("N"));
        firstDraft.AddSample(new ItemKey("item.apple"), 0, detailed: false);
        firstDraft.AddSample(new ItemKey("item.pear"), 7, detailed: false);
        secondDraft.AddSample(new ItemKey("item.plum"), 0, detailed: false);
        var firstChanges = 0;
        var secondChanges = 0;
        firstDraft.Changed += () => firstChanges++;
        secondDraft.Changed += () => secondChanges++;
        var drafts = new Dictionary<object, PartitionDraft> { [firstWindow] = firstDraft, [secondWindow] = secondDraft };
        var registry = PartitionTerminalFeature.CreateRegistry(new MemoryConfig(), _log.Add, _ => "partition-view",
            context => drafts[(object)context.Window].Mode,
            context => drafts[(object)context.Window].ToggleMode(),
            context => drafts[(object)context.Window].Clear(),
            _ => new TestScreen(DisplaySettingsFeature.ScreenId), new FakeSlotActions());
        var bar = new TerminalDocks(registry, new UniversalTerminalHandler(registry, new MemoryStore(), _log.Add), _log.Add).Find(TerminalRailSide.Left)!;
        var context = new TerminalContext(Array.Empty<string>(), false, "partition", new RecordingCommands(), firstWindow);

        var clear = bar.GetButtons(context).Single(button => button.Id == PartitionTerminalFeature.ClearActionName).Appearance;
        Assert.That(clear.IconKey, Is.EqualTo("button_clear"));
        Assert.That(clear.TooltipKey, Is.EqualTo("partition_clear"));
        bar.Press(context, PartitionTerminalFeature.ClearActionName, false);
        bar.Press(context, PartitionTerminalFeature.ClearActionName, false);

        Assert.That(firstDraft.Rules, Is.Empty);
        Assert.That(firstDraft.Mode, Is.EqualTo(mode));
        Assert.That(firstChanges, Is.EqualTo(1), "Clearing an empty partition does not notify another save.");
        Assert.That(secondDraft.Rules, Has.Count.EqualTo(1));
        Assert.That(secondDraft.Mode, Is.EqualTo(mode));
        Assert.That(secondChanges, Is.Zero);
        Assert.That(_log, Is.Empty);
    }

    [Test]
    public void StorageView_RailIsModulesSizeSortDirection()
    {
        Assert.That(_bar.GetButtons(Context()).Select(button => button.Id),
            Is.EqualTo(new[] { "modules", TerminalStyleFeature.SettingName, StorageTerminalFeature.SortByName, StorageTerminalFeature.SortDirectionName }));
        Assert.That(_log, Is.Empty);
    }

    [Test]
    public void DiagnosticsView_IsHiddenUntilTestViewEnabled()
    {
        var off = _bar.GetButtons(Context(testView: false)).Select(button => button.Id).ToArray();
        Assert.That(off, Does.Not.Contain(TerminalSelectionButton.ButtonId));
        Assert.That(off, Does.Not.Contain(DiagnosticsFeature.GroupId.ToString()));

        var storage = _bar.GetButtons(Context(testView: true)).Select(button => button.Id).ToArray();
        Assert.That(storage.Last(), Is.EqualTo(TerminalSelectionButton.ButtonId));
        Assert.That(storage, Does.Not.Contain(DiagnosticsFeature.GroupId.ToString()), "The diagnostics group stays in its view.");

        var diagnostics = _bar.GetButtons(Context(DiagnosticsFeature.TerminalName, testView: true))
            .Select(button => button.Id).ToArray();
        Assert.That(diagnostics, Is.EqualTo(new[]
        {
            "modules", TerminalStyleFeature.SettingName, DiagnosticsFeature.RailActionId, DiagnosticsFeature.GroupId.ToString(),
            TerminalSelectionButton.ButtonId
        }));
    }

    [Test]
    public void ModulesButton_OpensTheScreenForThisWindow()
    {
        var commands = new RecordingCommands();
        var modules = _bar.GetButtons(Context()).Single(button => button.Id == ModulesFeature.ActionId).Appearance;
        Assert.That(modules.IconKey, Is.EqualTo("button_modules"));
        Assert.That(modules.TooltipKey, Is.EqualTo("terminal_button_modules_tip"));
        _bar.Press(Context(commands: commands), ModulesFeature.ActionId, false);

        Assert.That(commands.Calls, Is.EqualTo(new[] { "screen:" + ModulesFeature.ScreenId }));
    }

    [Test]
    public void DiagnosticsButtons_OnlyLogOrOpenThePlaceholder()
    {
        var commands = new RecordingCommands();
        var context = Context(DiagnosticsFeature.TerminalName, testView: true, commands: commands);

        _bar.Press(context, DiagnosticsFeature.RailActionId, false);
        _bar.Press(context, DiagnosticsFeature.GroupId.ToString(), false);
        _bar.Select(context, DiagnosticsFeature.PageActionId);

        Assert.That(_log, Is.EqualTo(new[] { "diagnostics_rail pressed" }));
        Assert.That(commands.Calls, Is.EqualTo(new[] { "screen:" + DiagnosticsFeature.ScreenId }));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase(" ")]
    public void Appearance_RequiresAnIconKey(string? key)
    {
        Assert.Throws<ArgumentException>((Action)(() => _ = new ButtonAppearance(key!, "tooltip")));
    }

    [TestCase(TerminalSortOrder.Name, "button_sort_name", "terminal_sort_name")]
    [TestCase(TerminalSortOrder.Amount, "button_sort_amount", "terminal_sort_amount")]
    public void SortAppearance_UsesCurrentIconAndTooltip(TerminalSortOrder order, string iconKey, string argument)
    {
        var appearance = StorageTerminalFeature.SortBy.GetAppearance(order);

        Assert.That(appearance.IconKey, Is.EqualTo(iconKey));
        Assert.That(appearance.TooltipKey, Is.EqualTo("terminal_button_sort_tip"));
        Assert.That(appearance.TooltipArgKey, Is.EqualTo(argument));
    }

    [TestCase(TerminalSortDirection.Ascending, "button_sort_ascending", "terminal_direction_asc")]
    [TestCase(TerminalSortDirection.Descending, "button_sort_descending", "terminal_direction_desc")]
    public void DirectionAppearance_UsesCurrentIconAndTooltip(TerminalSortDirection direction, string iconKey,
        string argument)
    {
        var appearance = StorageTerminalFeature.SortDirection.GetAppearance(direction);

        Assert.That(appearance.IconKey, Is.EqualTo(iconKey));
        Assert.That(appearance.TooltipKey, Is.EqualTo("terminal_button_direction_tip"));
        Assert.That(appearance.TooltipArgKey, Is.EqualTo(argument));
    }

    [TestCase(TerminalSize.Small, "button_size_small", "terminal_size_small")]
    [TestCase(TerminalSize.Medium, "button_size_medium", "terminal_size_medium")]
    [TestCase(TerminalSize.Tall, "button_size_tall", "terminal_size_tall")]
    [TestCase(TerminalSize.Full, "button_size_full", "terminal_size_full")]
    public void SizeAppearances_UseSameIconsAndTooltipsForBothWindows(TerminalSize size, string iconKey, string argument)
    {
        foreach (var setting in new[] { TerminalStyleFeature.TerminalStyle, PartitionTerminalFeature.ViewSize })
        {
            var appearance = setting.GetAppearance(size);
            Assert.That(appearance.IconKey, Is.EqualTo(iconKey));
            Assert.That(appearance.TooltipKey, Is.EqualTo("terminal_button_size_tip"));
            Assert.That(appearance.TooltipArgKey, Is.EqualTo(argument));
        }
    }

    [Test]
    public void SizeSettings_KeepTheExistingCycle()
    {
        foreach (var setting in new[] { TerminalStyleFeature.TerminalStyle, PartitionTerminalFeature.ViewSize })
            Assert.That(setting.Values,
                Is.EqualTo(new[] { TerminalSize.Small, TerminalSize.Medium, TerminalSize.Tall, TerminalSize.Full }));
    }

    [Test]
    public void SettingNames_AreTheExistingConfigKeys()
    {
        // The rail and the settings panel must share the values players already have.
        Assert.That(StorageTerminalFeature.SortBy.Name, Is.EqualTo("terminal_view_sort"));
        Assert.That(StorageTerminalFeature.SortDirection.Name, Is.EqualTo("terminal_view_direction"));
        Assert.That(TerminalStyleFeature.TerminalStyle.Name, Is.EqualTo("terminal_view_size"));
    }

    [Test]
    public void StorageView_IsFirstAndAlwaysAvailable()
    {
        var storage = _registry.Terminals.First();

        Assert.That(storage.TerminalName, Is.EqualTo(TerminalRegistry.StorageTerminalName));
        Assert.That(storage.IsAvailable(Context()), Is.True);
        Assert.That(storage.CreateView(Window), Is.EqualTo("storage-view:" + Window.GetHashCode()));
    }

    [TestCase(0, new string[0])]
    [TestCase(1, new[] { "partition_slot.configure", "partition_slot.delete", "partition_slot.copy" })]
    [TestCase(3, new[] { "partition_slot.delete" })]
    public void PartitionRightDock_FollowsTheSelectionCount(int selected, string[] expected)
    {
        var actions = new FakeSlotActions { Count = selected };
        var registry = PartitionTerminalFeature.CreateRegistry(new MemoryConfig(), _log.Add, _ => "partition-view",
            _ => PartitionMode.Whitelist, _ => { }, _ => { }, _ => new TestScreen(DisplaySettingsFeature.ScreenId), actions);
        var right = new TerminalDocks(registry, new UniversalTerminalHandler(registry, new MemoryStore(), _log.Add), _log.Add).Find(TerminalRailSide.Right)!;
        var context = Context("partition");

        Assert.That(right.GetButtons(context).Select(item => item.Id), Is.EqualTo(expected));
        if (selected == 3)
            Assert.That(right.GetButtons(context).Single().Appearance.TooltipKey, Is.EqualTo("slot_quick_delete_many_tip"));
        foreach (var id in expected) right.Press(context, id, false);
        Assert.That(actions.Pressed, Is.EqualTo(expected.Select(id => id.Substring(id.IndexOf('.') + 1))));
    }

    private sealed class FakeSlotActions : ISlotDockActions
    {
        public int Count { get; set; }
        public List<string> Pressed { get; } = new();
        public int SelectedCount(TerminalContext context) => Count;
        public void Configure(TerminalContext context) => Pressed.Add("configure");
        public void Delete(TerminalContext context) => Pressed.Add("delete");
        public void Duplicate(TerminalContext context) => Pressed.Add("copy");
        public void ClearLink(TerminalContext context) => Pressed.Add("clear_link");
    }
}
