using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using ProbablyStolen.DigitalStorage.Api.Client;
using ProbablyStolen.DigitalStorage.Api.Registries;
using ProbablyStolen.DigitalStorage.Client.Terminal.Host;
using ProbablyStolen.DigitalStorage.Client.Terminal.Widgets;
using static ProbablyStolen.DigitalStorage.Client.Tests.Terminal.TerminalFixtures;

namespace ProbablyStolen.DigitalStorage.Client.Tests.Terminal;

[TestFixture]
public sealed class TerminalContentTests
{
    private const string Module = "tool_mod.scanner";
    private static readonly Identifier Group = Identifier.Parse("tools:inspect");
    private static readonly Identifier Member = Identifier.Parse("tool_mod:scan");
    private static readonly TerminalActionAppearance Inspect = new(TerminalActionIcon.Edit, "Inspect the terminal");
    private static readonly TerminalActionScope StorageView = TerminalActionScope.View(TerminalRegistry.StorageTerminalName);

    [Test]
    public void RailAndGroup_UseOrderAndIdsWithinTheApplicableScope()
    {
        var registry = RegistryWithStorage();
        TerminalContent.AddGroup(registry, Group, new TerminalActionGroupDefinition(TerminalRailSide.Right, StorageView,
            10, _ => Inspect), _ => true);
        Add(registry, "tools:a", TerminalActionPlacement.Rail(TerminalRailSide.Right), StorageView, 10);
        Add(registry, "tools:z", TerminalActionPlacement.Rail(TerminalRailSide.Right), StorageView, 10);
        Add(registry, "tools:left", TerminalActionPlacement.Rail(TerminalRailSide.Left), StorageView, 10);
        Add(registry, "tool_mod:late", TerminalActionPlacement.Group(Group), TerminalActionScope.AllViews, 20);
        Add(registry, "tools:early", TerminalActionPlacement.Group(Group), StorageView, -1);
        Add(registry, "tool_mod:early", TerminalActionPlacement.Group(Group), TerminalActionScope.AllViews, -1);
        var docks = Freeze(registry);
        var left = docks.Find(TerminalRailSide.Left)!;
        var right = docks.Find(TerminalRailSide.Right)!;

        Assert.That(left.GetButtons(Context()).Select(button => button.Id), Is.EqualTo(new[] { "tools:left" }));
        Assert.That(right.GetButtons(Context()).Select(button => button.Id),
            Is.EqualTo(new[] { "tools:a", Group.ToString(), "tools:z" }));
        right.Press(Context(), Group.ToString(), false);
        Assert.That(right.GetOpenEntries(Context()).Select(button => button.Id),
            Is.EqualTo(new[] { "tool_mod:early", "tools:early", "tool_mod:late" }));
    }

    [TestCase(false, TerminalActionGroupLayout.Default, 124f)]
    [TestCase(true, TerminalActionGroupLayout.InwardHorizontalFirst, 236f)]
    public void GroupLayout_ResolvesApiPreferenceFromTheOpenGroup(bool overrideLayout, TerminalActionGroupLayout expected, float x)
    {
        var registry = RegistryWithStorage();
        var definition = overrideLayout
            ? new TerminalActionGroupDefinition(TerminalRailSide.Left, StorageView, 0, _ => Inspect,
                layout: TerminalActionGroupLayout.InwardHorizontalFirst)
            : new TerminalActionGroupDefinition(TerminalRailSide.Left, StorageView, 0, _ => Inspect);
        TerminalContent.AddGroup(registry, Group, definition, _ => true);
        Add(registry, Member.ToString(), TerminalActionPlacement.Group(Group), StorageView, 0);
        Add(registry, "tools:details", TerminalActionPlacement.Group(Group), StorageView, 1);
        var bar = Freeze(registry).Find(TerminalRailSide.Left)!;
        var context = Context();
        bar.Press(context, Group.ToString(), false);

        Assert.That(bar.OpenSelection, Is.TypeOf<ActionGroupButton>());
        var group = (ActionGroupButton)bar.OpenSelection!;
        Assert.That(group.Layout, Is.EqualTo(expected));
        var result = SelectionPanelLayout.PlaceGroup(bar.GetOpenEntries(context).Count, bar.Side, group.Layout,
            40, 3, 6, dockLeft: 180, dockRight: 232, triggerY: 124,
            viewportLeft: 0, viewportRight: 360, viewportTop: 0, viewportBottom: 600, panelGap: 4)!.Value;
        Assert.That(result.Placement.X, Is.EqualTo(x));
    }

    [Test]
    public void GroupAndMember_RecheckOwnerModuleAndScreenOnStaleClick()
    {
        var running = new HashSet<string>(StringComparer.Ordinal) { Group.Namespace, Member.Namespace };
        var registry = RegistryWithStorage();
        var screen = TerminalActionScope.Screen("inspect.page");
        var pressed = new List<TerminalActionContext>();
        TerminalContent.AddGroup(registry, Group, new TerminalActionGroupDefinition(TerminalRailSide.Right, screen, 0,
            _ => Inspect, requiredModuleId: Module), running.Contains);
        TerminalContent.AddAction(registry, Member, new TerminalActionDefinition(TerminalActionPlacement.Group(Group),
            screen, 0, _ => Inspect, pressed.Add, requiredModuleId: Module), running.Contains);
        var bar = Freeze(registry).Find(TerminalRailSide.Right)!;
        var context = new TerminalContext(new[] { Module }, false, "storage", new RecordingCommands(), Window,
            screenId: "inspect.page", screenDepth: 1);

        Assert.That(bar.GetButtons(Context(modules: new[] { Module })), Is.Empty);
        bar.Press(context, Group.ToString(), false);
        bar.Press(context, Member.ToString(), false);
        Assert.That(pressed, Is.Empty, "A direct rail press does not execute a group member.");
        running.Remove(Member.Namespace);
        bar.Select(context, Member.ToString());
        Assert.That(bar.GetOpenEntries(context), Is.Empty);
        Assert.That(bar.OpenSelection, Is.Null);
        Assert.That(pressed, Is.Empty);

        running.Add(Member.Namespace);
        bar.Press(context, Group.ToString(), false);
        bar.Select(ScreenContext("inspect.page"), Member.ToString());
        Assert.That(pressed, Is.Empty);
        Assert.That(bar.OpenSelection, Is.Null);

        bar.Press(context, Group.ToString(), false);
        running.Remove(Group.Namespace);
        bar.Select(context, Member.ToString());
        Assert.That(pressed, Is.Empty);
        Assert.That(bar.OpenSelection, Is.Null);

        running.Add(Group.Namespace);
        bar.Press(context, Group.ToString(), false);
        bar.Select(context, Member.ToString());
        Assert.That(pressed.Single().ViewId, Is.EqualTo("storage"));
        Assert.That(pressed.Single().ScreenId, Is.EqualTo("inspect.page"));
        Assert.That(pressed.Single().InstalledModuleIds, Is.EqualTo(new[] { Module }));
    }

    [Test]
    public void ExternalVisibility_RemovesAndRestoresTheTriggerWithoutReopeningTheGroup()
    {
        var registry = RegistryWithStorage();
        var visible = true;
        TerminalContent.AddGroup(registry, Group, new TerminalActionGroupDefinition(TerminalRailSide.Right,
            StorageView, 0, _ => Inspect), _ => true);
        TerminalContent.AddAction(registry, Member, new TerminalActionDefinition(TerminalActionPlacement.Group(Group),
            StorageView, 0, _ => Inspect, _ => { }, isVisible: _ => visible), _ => true);
        var bar = Freeze(registry).Find(TerminalRailSide.Right)!;
        var context = Context();
        bar.Press(context, Group.ToString(), false);
        var shown = bar.GetButtons(context);
        Assert.That(bar.HasContentActions, Is.True);
        Assert.That(ButtonState.SamePresentation(shown, bar.GetButtons(context)), Is.True);
        Assert.That(bar.GetOpenEntries(context).Single().Id, Is.EqualTo(Member.ToString()));

        visible = false;
        var hidden = bar.GetButtons(context);
        Assert.That(hidden, Is.Empty);
        Assert.That(ButtonState.SamePresentation(shown, hidden), Is.False);
        Assert.That(bar.OpenSelection, Is.Null);

        visible = true;
        var restored = bar.GetButtons(context).Single();
        Assert.That(restored.Id, Is.EqualTo(Group.ToString()));
        Assert.That(restored.Selected, Is.False);
        Assert.That(bar.GetOpenEntries(context), Is.Empty);
    }

    [Test]
    public void ExternalAction_UpdatesLiteralTooltipAndRejectsRemovedModule()
    {
        var registry = RegistryWithStorage();
        var clicks = 0;
        TerminalContent.AddAction(registry, Member, new TerminalActionDefinition(TerminalActionPlacement.Rail(TerminalRailSide.Left),
            StorageView, 0, _ => new TerminalActionAppearance(clicks == 0 ? TerminalActionIcon.ToggleOff : TerminalActionIcon.ToggleOn,
                $"Scans: {clicks}"), _ => clicks++, requiredModuleId: Module), _ => true);
        var bar = Freeze(registry).Find(TerminalRailSide.Left)!;
        var context = Context(modules: new[] { Module });
        var before = bar.GetButtons(context);
        Assert.That(before.Single().Appearance.TooltipKey, Is.EqualTo("Scans: 0"));

        bar.Press(Context(), Member.ToString(), false);
        Assert.That(clicks, Is.Zero);
        bar.Press(context, Member.ToString(), false);

        var after = bar.GetButtons(context);
        Assert.That(ButtonState.SamePresentation(before, after), Is.False);
        var appearance = after.Single().Appearance;
        Assert.That((appearance.IconKey, appearance.TooltipKey, appearance.LiteralTooltip),
            Is.EqualTo(("button_keep_open_on", "Scans: 1", true)));
    }

    [Test]
    public void SettingInGroup_CyclesAndUsesSharedOpenSelection()
    {
        var registry = RegistryWithStorage();
        TerminalContent.AddGroup(registry, Group, new TerminalActionGroupDefinition(TerminalRailSide.Left, StorageView,
            0, _ => Inspect), _ => true);
        var settings = ShadeSetting();
        registry.AddSetting(settings, 0, TerminalActionPlacement.Group(Group), TerminalActionScope.AllViews);
        var rightGroup = Identifier.Parse("tools:right");
        TerminalContent.AddGroup(registry, rightGroup, new TerminalActionGroupDefinition(TerminalRailSide.Right, StorageView,
            0, _ => Inspect), _ => true);
        registry.AddAction(Action("right.member", target: TerminalActionPlacement.Group(rightGroup)));
        var docks = Freeze(registry);
        var left = docks.Find(TerminalRailSide.Left)!;
        var right = docks.Find(TerminalRailSide.Right)!;

        left.Press(Context(), Group.ToString(), false);
        left.Select(Context(), settings.Name);
        Assert.That(left.GetOpenEntries(Context()).Single().Appearance.IconKey, Is.EqualTo("shade_medium"));
        right.Press(Context(), rightGroup.ToString(), false);
        Assert.That(docks.OpenSelection?.Id, Is.EqualTo(rightGroup.ToString()));
        Assert.That(left.OpenSelection, Is.Null);
    }

    [Test]
    public void Selection_OpensOnlyNamedGroupAndDoesNotRunAnotherGroupsMember()
    {
        var registry = RegistryWithStorage();
        var secondGroup = Identifier.Parse("tools:search");
        var definition = new TerminalActionGroupDefinition(TerminalRailSide.Left, StorageView, 0, _ => Inspect);
        TerminalContent.AddGroup(registry, secondGroup, definition, _ => true);
        TerminalContent.AddGroup(registry, Group, definition, _ => true);
        var presses = 0;
        TerminalContent.AddAction(registry, Member, new TerminalActionDefinition(TerminalActionPlacement.Group(Group),
            StorageView, 0, _ => Inspect, _ => presses++), _ => true);
        Add(registry, "tools:query", TerminalActionPlacement.Group(secondGroup), StorageView, 0);
        var bar = Freeze(registry).Find(TerminalRailSide.Left)!;

        Assert.That(bar.GetButtons(Context()).Select(button => button.Id), Is.EqualTo(new[] { Group.ToString(), secondGroup.ToString() }));
        bar.Press(Context(), Group.ToString(), false);
        bar.Press(Context(), secondGroup.ToString(), false);
        bar.Select(Context(), Member.ToString());

        Assert.That(presses, Is.Zero);
        Assert.That(bar.OpenSelection?.Id, Is.EqualTo(secondGroup.ToString()));
        Assert.That(bar.GetOpenEntries(Context()).Single().Id, Is.EqualTo("tools:query"));
    }

    private static void Add(TerminalRegistry registry, string id, TerminalActionPlacement placement, TerminalActionScope scope, int order) =>
        TerminalContent.AddAction(registry, Identifier.Parse(id), new TerminalActionDefinition(placement, scope, order,
            _ => Inspect, _ => { }), _ => true);

    private static TerminalRegistry RegistryWithStorage()
    {
        var registry = Registry();
        registry.AddTerminal(Storage());
        return registry;
    }

    private static TerminalDocks Freeze(TerminalRegistry registry)
    {
        registry.Freeze();
        return new TerminalDocks(registry, new UniversalTerminalHandler(registry, new MemoryStore(), _ => { }), _ => { });
    }
}
